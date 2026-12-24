# Deployment Overview

Three GitHub Actions workflows in `.github/workflows/` each build and deploy the API independently; there is no shared build artifact reused between them, and none of them run tests. A separate workflow provides automated PR review.

| Workflow | Trigger | Target | What it does |
|---|---|---|---|
| `main_gamaedtechv2.yml` | push to `main` (+ manual `workflow_dispatch`) | Azure Web App (`gamacoreapp`, `Production` slot) | `dotnet build` + `dotnet publish` → upload artifact → `azure/login` + `azure/webapps-deploy@v3`. |
| `staging.yml` | push to `staging` (+ manual `workflow_dispatch`) | VPS via SSH (`SANDBOX_VPS_*` secrets), path `/var/www/stagegamacoreapp` | `dotnet build` + `dotnet publish` → `scp-action` copies the publish output to the VPS → `ssh-action` restarts `stagegamacoreapp.service`. |
| `vps-deploy-dotnet.yml` | push to `main` (+ manual `workflow_dispatch`) | A second VPS target via SSH (`VPS_*` secrets), path `/var/www/gamaapp` | Same build/publish pattern → `scp-action` → `ssh-action` restarts `gamaapp.service`. |
| `ai-review` | `pull_request_target` (opened/reopened/synchronize) against `staging` | N/A (review only) | Diffs the PR against its base, calls the OpenAI API (`gpt-6.2-sol`) to produce a structured code review, and posts it as a PR comment. Does not gate merges. |

Notes:
- A push to `main` triggers **both** `main_gamaedtechv2.yml` (Azure) and `vps-deploy-dotnet.yml` (a VPS) — two independent deploy targets fire from the same push.
- `staging.yml` deploys to a VPS, not a separate cloud "staging" App Service — despite the workflow name, there is no Azure staging slot involved.
- No workflow runs `dotnet test`, `dotnet format`, or any static analysis/security scan as a merge or deploy gate. See `docs/deployment/ci-cd.md` for per-workflow detail and gaps.

## New native dependency: headless Chromium (exam Pdf/Word export)

`HeadlessBrowserRenderProvider` (used by both the `Pdf` and `Word` branches of `POST
/exams/export`, see `docs/business/exams-and-content.md`) launches `chrome-headless-shell` via
PuppeteerSharp — to render exam formulas via MathJax for both formats, and additionally to print
the whole page to PDF (Chromium's native print engine) for the `Pdf` format specifically.
PuppeteerSharp downloads the browser binary itself on first use (no separate install step, ~262 MB
unpacked) into `HeadlessBrowser:DownloadPath`, or, when that's unset, the system temp folder
(`<temp>/gamaedtech-chrome`). **Not the app's own directory** (fixed 2026-09-28): that was
PuppeteerSharp's default, and on the production VPS the app folder is owned by the deploy user
(`ubuntu`, mode 755) while the service runs as `www-data`, so every Pdf/Word/PowerPoint export
failed with `Access to the path '/var/www/gamaapp/chrome-headless-shell-linux64.zip' is denied`.
Production's `/tmp` is a tmpfs (RAM-backed, cleared on reboot -- Chrome is then downloaded again
on the next export); to keep it on disk instead, create a folder owned by the service user (e.g.
`/var/lib/gamaapp/chrome`, `chown www-data`) and set `HeadlessBrowser__DownloadPath` to it. The
binary still needs these native shared libraries present on the **host OS** (all present on the
production VPS as of 2026-09-28; the other targets aren't confirmed):

```
libatk1.0-0 libatk-bridge2.0-0 libcups2 libxcomposite1 libxdamage1 libxfixes3 libxrandr2
libgbm1 libxkbcommon0 libasound2 libpango-1.0-0 libpangocairo-1.0-0 libcairo2 libxrender1
libdrm2 libglib2.0-0 libatspi2.0-0 libxi6 libxtst6 libnspr4 libxss1 libxcursor1 libxres1
```

(Package names above are Debian/Ubuntu; exact names/availability vary by distro and version — e.g.
newer Ubuntu suffixes several of these with `t64`.) If a library is missing, `chrome-headless-shell`
fails to launch. For `Word`, this fails **silently**: formula rendering falls back to raw
unrendered `$...$` text rather than crashing the export. For `Pdf`, since the whole document now
depends on Chromium (not just formulas), a launch failure fails the **entire export** — there is no
fallback PDF path anymore. Verify these libraries are installed (or bake them into the deploy
image/VM) on Azure Web App and both VPS targets before relying on Pdf/Word exports in production.

### Second, separate requirement: actual fonts + fontconfig (Pdf only, and worse when missing)

Confirmed by direct reproduction: even with every library above present, `chrome-headless-shell`
still needs **real font files registered with fontconfig** to render ordinary HTML text at all. A
minimal host has none by default (no `fontconfig` package, no `/etc/fonts`, nothing under
`/usr/share/fonts`). MathJax-rendered formulas are unaffected — MathJax draws its own vector glyph
paths, not system fonts — but **every other piece of text in the PDF renders as nothing**: not a
fallback font, not a visible error, just blank space where the text should be. Borders, background
colors, and images (including the formula images) still render fine, so the resulting PDF looks
like an empty template with the right layout and colors but no readable content — a much more
confusing failure than the native-library case above, and easy to mistake for a data/template bug
rather than a missing-font one.

Minimum fix: install `fontconfig` and a metric-compatible font set (`fonts-liberation` — Liberation
Sans/Serif/Mono are drop-in substitutes for Arial/Times New Roman/Courier New) on the host, and
make sure fontconfig actually maps `Arial`/`Helvetica`/etc. to the installed font — a bare
`fontconfig` install without any alias rules can still pick the wrong (e.g. monospace) font for a
`font-family: Arial` request. The Pdf export (`ExamPdfHtmlBuilder`, 2026-09-24) asks for
`'Times New Roman', 'Liberation Serif', serif` (matching the Word export's default font), and its
watermark for `Calibri, Carlito, sans-serif`, so at minimum `Times New Roman`/`serif` need a working
substitution (`fonts-liberation`; `fonts-crosextra-carlito` for the watermark's Calibri). This has
**not been verified on any of the three deploy targets** — Word is unaffected (rendered by whatever
Word/LibreOffice the reader already has installed, not this server), but Pdf export should be
treated as unverified until this is checked.

## MCP connector: paths the reverse proxy must pass (2026-10-08)

The MCP exam import is served outside `api/v1`: `/mcp` (the MCP endpoint), `/oauth/*` (its OAuth server),
`/.well-known/oauth-authorization-server`, `/.well-known/oauth-protected-resource/mcp` and `/mcp/figures/*`. The
proxy must send them to the app like any other path and must not buffer `/mcp` answers (they are Server-Sent Events;
e.g. nginx `proxy_buffering off` for that location). A `save_questions` call saves up to 40 questions on gama-api in
one request, so keep `proxy_read_timeout` at nginx's default 60 s or more. Set `Mcp:PublicUrl` to the https origin (see
`configuration.md`). A teacher then adds the connector in ChatGPT (Settings → Apps & Connectors → Advanced, developer
mode → Create, URL `https://<host>/mcp`, authentication OAuth) or in Claude Code (`claude mcp add --transport http
gamatrain https://<host>/mcp`, or `http://localhost:<port>/mcp` against a local run) and signs in with a Gamatrain
teacher account.

The proxy must also send `X-Forwarded-Proto` (nginx: `proxy_set_header X-Forwarded-Proto $scheme;`). The MCP SDK
serves `/.well-known/oauth-protected-resource/mcp` only when the request's scheme and host match `Mcp:PublicUrl`, and
behind the proxy Kestrel sees plain http. `Startup<TUser,TRole>.Configure` therefore runs `UseForwardedHeaders` for
`XForwardedProto` only (trusted from the loopback proxy; `X-Forwarded-For` is left to `GetClientIpAddress`). Until
2026-10-09 it didn't, so that document answered 404 behind the proxy (log: "Resource metadata request scheme did not match
configured scheme").

Give the connector its own host in each environment, with a proxy site that forwards only the paths above (the OAuth
ones as exact locations: `/oauth/authorize`, `/oauth/token`, `/oauth/register`, so a bare `/oauth/` can't reach the MVC
fallback route), `/mcp` unbuffered with a read timeout above 60 s (a 40-question `save_questions` can take about a
minute), and 404 for everything else, so the REST API and Swagger aren't served on it. Set `Mcp:PublicUrl` to that host
in the environment's server-side settings, not in the tracked `appsettings.json`, which every deploy replaces. The
concrete hosts and server setup are kept with the team's infrastructure notes, not in this repository.

## Runtime-created directories need write access for `www-data`, not just the deploy user - found broken twice on the `gamaapp` VPS (`logs/` fixed 2026-09-09, `wwwroot/sitemap` fixed 2026-09-15)

The `vps-deploy-dotnet.yml` target (`/var/www/gamaapp`, `gamaapp.service`) deploys as `VPS_USER`
(`ubuntu`) but the service itself runs as `www-data` (`systemctl show gamaapp.service -p User`) -
`ubuntu` has no write access to `www-data`-owned paths and vice versa. Any directory the app
creates at runtime, rather than the repo shipping it pre-created, silently fails there. Two
instances of the same root cause found so far:

- **`Serilog`'s file sink** (`appsettings.json`'s `Serilog:WriteTo`, a `File` sink writing to
  `logs/log_.log` relative to the working directory) - `logs/` was owned by `ubuntu:ubuntu`, so the
  sink silently failed at startup (Serilog swallows its own sink errors by design, so this never
  crashed anything) and **the app ran with zero file logging for at least 5+ days** before this was
  noticed. This gap is also why the inbound-email logging added in
  `docs/business/support-and-social.md` ("Silent inbound-email loss") has no historical data to
  look back on before 2026-09-09.
- **`GlobalService.GenerateSiteMapAsync`'s `wwwroot/sitemap` directory** - same shape, `wwwroot/`
  owned by `ubuntu:ubuntu`. `Directory.CreateDirectory` isn't silent like Serilog's sink, though:
  it throws `UnauthorizedAccessException`, caught by the method's own `try`/`catch` and logged as
  an `[ERR]` on every single run of the daily `GenerateSiteMap` Hangfire job (`Cron.Daily(0, 30)`)
  - so **the sitemap was never generated at all on this VPS**, for as long as the job has existed,
    with a visible (if easy to overlook among other daily log noise) error every single day rather
    than a silent gap. `staging.yml`'s target (`stagegamacoreapp`) doesn't share this bug - checked
    live: that service runs as the same user (`sandbox`) that owns its files, so no mismatch there.

Neither directory is part of the deploy artifact (nothing in the repo creates them), so a fresh VPS,
or anyone re-`chown`ing `/var/www/gamaapp` back to `ubuntu`, silently regresses both again with no
error for the log sink and a recurring daily error for the sitemap job. **Fixed at the
deploy-workflow level 2026-09-15**: `vps-deploy-dotnet.yml`'s restart step now runs
`mkdir -p logs wwwroot/sitemap && chown -R www-data:www-data logs wwwroot/sitemap` before every
restart, so this can no longer regress silently on a future deploy. The one-time fix for whichever
of these is already broken on a given box before that step first runs:

```bash
sudo mkdir -p /var/www/gamaapp/logs /var/www/gamaapp/wwwroot/sitemap
sudo chown -R www-data:www-data /var/www/gamaapp/logs /var/www/gamaapp/wwwroot/sitemap
sudo systemctl restart gamaapp.service   # Serilog only initializes its file sink once, at startup
```

### The log file sink is not `shared` (since 2026-10-21)

A third instance of the same "the service user can't write where the runtime wants to" problem: from the .NET
10.0.13 runtime (installed by the OS's automatic updates, which also restart the service), a named mutex keeps its
lock file under the **service user's home directory** (`~/.dotnet/corefx/Runtime/SharedMemory`) instead of `/tmp`.
On the production VPS that home directory belongs to the deploy user, so the mutex couldn't be created. Serilog's file
sink with `"shared": true` takes exactly such a mutex, failed silently, and **production wrote no log file at all from
2026-10-20 until this fix** (the staging box, whose service user owns its home, kept logging on the same runtime).

`Serilog:WriteTo`'s `File` sink now has `"shared": false`: only the app's own process writes the file, so it needs no
cross-process lock. Don't turn it back on unless a second process really writes the same file, and if it does, give
the service user a writable home first. A missing log file after an OS update or restart means a sink error, never "no
errors happened": Serilog swallows its own failures by design.

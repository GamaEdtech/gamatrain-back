# Configuration

## Structure

Configuration follows the standard ASP.NET Core layered-JSON pattern, loaded explicitly in `src/Core/Common/Hosting/Host.cs:38-43`:

1. `src/Presentation/Api/appsettings.json` — base configuration, **tracked in git**.
2. `appsettings.{ASPNETCORE_ENVIRONMENT}.json` (e.g. `appsettings.Development.json`) — optional environment override, loaded from the current working directory at run time. `src/Presentation/Api/appsettings.Development.json` is listed in `.gitignore` and is not tracked — it is the correct place for any developer-local values (connection strings, local Redis endpoint, local API keys).
3. Environment variables — loaded last, so they win over both JSON layers.

If `ASPNETCORE_ENVIRONMENT` is unset, `Host.cs:41` falls back to `"Production"` and looks for `appsettings.Production.json` (optional).

## Section names present in `appsettings.json`

(Names only — see the secrets callout below for why no values are reproduced here.)

- `Connection` — `ConnectionString`, `DefaultSchema`, `SensitiveDataLoggingEnabled`, `DetailedErrorsEnabled`, `ProviderType`, `License`.
- `EnableAudit`, `AutoConfirmComments`, `AutoConfirmPosts`, `DaysDistanceForRemoveOldRejectedSchoolImages` — top-level feature flags/settings.
- `FileProvider` — `Type` (switch) + `Azure`, `Local`, `AmazonS3` sub-sections. `PrivateUrlLifetimeMinutes` (default 5,
  1-60) is how long a private file's signed link works. `AmazonS3:PrivateBucketName` is the one bucket for every private
  container (any sold or owned file; past papers are the first): empty in the tracked file, so until a server sets it every private upload/link fails rather than landing
  in the public bucket. Create it with no public access (no `r2.dev` URL, no custom domain). `Local:PrivatePath` (default
  `PrivateFiles`) is the local folder for private files, under the content root, outside `wwwroot`. See
  `docs/architecture/cross-cutting-concerns.md`, "File storage: public and private".
- `EmailProvider` — `Type`, `Emails` (list of named mailboxes), `SupportEmail`, `NoReplyEmail`, `Resend` sub-section (`ApiToken`, `Secret`).
- `Captcha` — `Type`, `Google` sub-section (`Uri`, `SecretKey`).
- `Ai` — `Type` (provider switch, `OpenAi`), `OpenAi` sub-section (`Uri`, `Model`, `MaxTokens`, `MinCompletionTokens`, `SupportsTemperature`, `ReasoningEffort`, `ApiKey`). `Model` is `gpt-6.2-sol` since 2026-12-24 (was `gpt-4o`, which OpenAI's API shuts down on 2027-01-14). Models from gpt-5 on refuse the old `max_tokens` field and any temperature but the default, and count their reasoning inside the output limit, so the provider always sends the limit as `max_completion_tokens`; `SupportsTemperature` (default `true`) must be `false` for such a model, or every call fails with HTTP 400; `ReasoningEffort` (`none`/`low`/`medium`/`high`, left out when empty) keeps reasoning short; `MinCompletionTokens` raises a feature's small limit (paper detection asks for 300) so reasoning can't use it all up. Changing to another model is a settings change once these three match what that model accepts: check it with one real call first. `ApiKey` is empty in the tracked file and must be supplied by the deployment (environment variable `Ai__OpenAi__ApiKey` or the server's own settings file); without it `IAiService` answers `AiProviderNotConfigured` and the admin contact-us AI buttons fail. Never commit the key.
- `Authentication` — `Google` sub-section (`ClientId`, `ClientSecret`). `ClientId` is required for `identities/tokens/google`: it is the audience every Google ID token is checked against, and without it all Google sign-ins are rejected. It must be the same OAuth client ID the frontend uses to get the token.
- `Serilog` — standard Serilog configuration schema (`Using`, `LevelSwitches`, `MinimumLevel`, `WriteTo`, `Enrich`).
- `IdentityOptions` — `Lockout`, `Password`, `SignIn`, `User`, `Tokens.ApiDataProtectorTokenProviderOptions`, `SecurityStampValidator`, `DataProtection` (password/lockout policy and custom token provider settings).
- `Cache` — `InstanceName`, `Configuration` (Redis connection string).
- `PaymentGateway` — `Stripe` (`ApiKey`, `WebhookSecret` - Stripe's webhook signing secret from the Dashboard's webhook endpoint config, required to verify `POST payments/webhooks/stripe` events for native recurring billing; empty by default in the tracked file, every recurring-webhook code path fails closed until it's set, same pattern the removed `Core:JwtSigningSecret` followed). The Stripe Dashboard's webhook endpoint must be subscribed to `invoice.paid`, `invoice.payment_failed`, `customer.subscription.deleted`, `checkout.session.completed`, `checkout.session.async_payment_succeeded`, `checkout.session.async_payment_failed` and `checkout.session.expired` (the four checkout events since 2026-10-18 - Stripe sends only the events selected there, so without them a checkout the customer never returns from stays unconfirmed until the hourly `CompletePendingPayments` sweep), `GamaTrain` (`Uri`, `ApiKey`), plus `ConvertUri`, mint/wallet addresses, `CallbackBaseUrl` for the Solana-based gateway. `Stripe:ApiKey` is also the platform key for **Stripe Connect commission payouts** (2026-10-07): Connect must be enabled on that Stripe account (separately in test and live mode), and the platform's available USD balance must cover approved payouts. No extra key or webhook secret. If `ApiKey` is a **restricted** key (`rk_...`), it also needs the Connect permissions: Accounts (write), Account Links (write), Transfers (write) and connected-account read (`connected_account_read`); otherwise onboarding fails with a permission error (seen on sandbox 2026-10-07). Since 2026-10-19 a restricted key also needs **Coupons (write)**: a checkout recovery offer creates a `checkout-recovery-{percent}-once` coupon the first time each discount percent is used (the sandbox test key already had it). Since 2026-11-24 a sale campaign also creates one, `campaign-{id}-{percent}-once` (see `docs/business/campaigns.md`). The onboarding return URL is checked against `CorsUrls`, so each frontend origin that starts Stripe onboarding must be listed there. See `docs/business/content-delivery.md`, "Stripe Connect payouts".
- `Core` — `Cdn`: this backend's public CDN origin, which permanent file links are built on (`FileProviderBase`). Every
  other `Core` key (gama-api's URLs and `JwtSigningSecret`) and the `Migration` switch (`Routes`, `WriteRoutes`,
  `ShadowSamplePercent`) were removed on 2026-12-01 with gama-api's code; an environment's own settings file may still
  hold them, and they are ignored (see `docs/architecture/legacy-migration.md`).
- `Migration:PastPapers:FallbackOwnerUserId` (2026-11-16, optional) — the user shown as owner of the copied papers whose
  gama-api owner has no account here (production and sandbox: 56). Display only, never used for ownership or
  commissions; unset or a missing user means such papers show no owner. See `docs/business/past-papers.md`.
- `Migration:LegacyDatabase` (gama-api's MySQL, for the copies from it) — removed on 2026-12-01 with the copy jobs. Remove
  the connection string from the servers' own settings: it is a secret that nothing reads any more.
- Past paper uploads (2026-11-16) — `PastPapers/mine/uploads` (and the admin's) takes files up to 50 MB, so the reverse
  proxy in front of the API must allow request bodies a little larger than that (sandbox and production allow 100 MB,
  which is also Cloudflare's limit on its Free and Pro plans). Thumbnails of uploaded PDFs are rendered with PDFium (the
  `PDFtoImage` package ships its native library), with no extra setup. Since 2026-11-25 an uploaded PDF's text is read with `PdfPig`
  (pure .NET, no setup) to fill in the form; a question PDF without a known code is sent to the `Ai` provider (its
  existing settings), so without an AI key only the printed-code reading works.
- `Mcp` (2026-10-08, the MCP exam import and its OAuth server) — `PublicUrl`: the public https origin MCP clients reach this API at (the OAuth issuer, the `/mcp` resource, the signed figure upload link). **Set it in every deployed environment** (in the environment's server-side settings, not the tracked `appsettings.json`, which each deploy replaces; see `overview.md`): behind the reverse proxy the request looks like `http`, and an empty value falls back to the request's origin, which is only right for local development. The proxy must send `X-Forwarded-Proto`. `ExamUrl`, `ExamDraftUrl` and `ExamPreviewUrl` (gamatrain.com's exam page, exam builder and the builder's full-screen preview; `{0}` = the gama-api exam id). Everything it encrypts (access tokens, the upload link, client ids) uses Data Protection, whose keys are in the database, so there is no new secret.
- `Referral` (2026-10-21) — `DashboardUrl`: the frontend page where a teacher joins the invite program (`https://gamatrain.com/user/invite`), used as `[JOIN_LINK]` in the offer email. Without it no offer emails are sent. Not a secret. The program's percent, offer days and email template are admin settings in the database, not config. See `docs/business/referrals.md`.
- `AiMarking` (2026-12-24) — `Enabled` (**false** in the tracked file: AI marking of written exam answers stays off until the
  accuracy test passes and the frontend is ready; turn it on in a server's own settings). It uses the `Ai:OpenAi` model like the
  other AI features. See `docs/business/exams-and-content.md`, "AI marking".
- `WeeklyReport` (2026-11-13) — `Enabled` (**false** in the tracked file and in code: only production's own
  `appsettings.Production.json` sets it to `true`, so sandbox/staging never email real users), `MaxSendsPerRun` (default
  500 per hourly run), `TestRecipients` (user ids; when set, the job sends only to them, for QA on sandbox with `Enabled`
  on), `SiteUrl` (the frontend origin the email links to). See `docs/business/notifications.md`, "Weekly report".
- `PracticeReminders` (2026-12-07) — the practice game's evening reminder: `Enabled` (**false** in the tracked file and in
  code, like `WeeklyReport`: only production's own settings turn it on), `MaxSendsPerRun` (default 500 per hourly run),
  `TestRecipients` (user ids; when set, only they get it), `SiteUrl` (the frontend origin the email links to). Uses
  `Notifications:UnsubscribeBaseUrl` for the stop link. See `docs/business/practice-game.md`, "Reminder email".
- `ContentReports` (2026-11-26) — `SiteUrl`: the frontend origin the "your report was closed" email links to. Optional;
  without it the production site. Not in the tracked file. See `docs/business/support-and-social.md`, "Content reports".
- `UserActivity` (2026-11-15) — `RetentionDays` (default 365): how long reads and podcast listens are kept before the daily
  `DeleteOldUserActivities` job deletes them. Optional. See `docs/business/exams-and-content.md`, "Reads and listens".
- `VideoHost:YouTube` (2026-12-13) — the tutorial videos' YouTube channel: `ClientId`, `ClientSecret` (an OAuth client of
  the Google Cloud project with the YouTube Data API v3 on) and `RefreshToken` (from the channel owner's one-time consent
  for the `youtube` scope), plus `MaxUploadsPerDay` (default 5). **Secrets: only in a server's own settings, never in a
  tracked file.** Without them the `PublishTutorialVideos` job does nothing and approved videos wait. Until Google audits
  the API project, every upload stays private on YouTube. Uploads of up to 300 MB go to `admin/tutorialvideos`, so the
  reverse proxy in front of the API must allow request bodies a little larger than that for that route (the video bot's
  files are about 50 MB today). See `docs/business/tutorials.md`, "Videos".
- `ApiKey` — root API key used by the ApiKey auth scheme.
- `CorsUrls` — allow-listed CORS origins.
- `HeadlessBrowser` — `DownloadPath` (optional): where PuppeteerSharp downloads `chrome-headless-shell` for the exam
  exports. Must be writable by the service user; unset means `<temp>/gamaedtech-chrome`. Not in the tracked file. See
  `docs/deployment/overview.md`.
- `AllowedHosts`.

## Database connection pool

Production's `Connection:ConnectionString` sets `Min Pool Size=100` (since 2026-12-26). The maximum is the driver's default,
also 100. The setting lives only in the server's own settings; the tracked file leaves it out, so a local run and the
sandbox use the default minimum of 0.

- **Why:** with a minimum of 0, connections idle for about 4-8 minutes are closed, and a burst has to open them again. The
  driver adds them about one at a time, and SQL Server 2025's stronger password hashing makes each login slower (0.1-0.2
  seconds on the sandbox), so getting back to 100 takes about 12 seconds. A request that waits 15 seconds fails.
- **Measured** on the sandbox, 1,000 requests at once with 6 queries of 0.4 seconds each: the longest wait for a connection
  was 14.8 seconds with a minimum of 0 and 5.0 seconds with 100.
- **Two pools:** EF Core appends `Connection:License` to the string while Hangfire and the health check use it as it is, and
  the driver keeps one pool per distinct string. With a license set, expect about 200 open connections, not 100.
  Keep the `;` at the end of the string, because the license is appended directly to it.
- **Limit:** it doesn't help a burst that needs more than 100 connections at once for longer than 15 seconds.

## Secrets — do not propagate

**`src/Presentation/Api/appsettings.json` currently contains committed secret-looking values** in several of the sections listed above. Treat every value currently in that tracked file as untrustworthy/compromised — they must be rotated and moved to environment variables, `dotnet user-secrets` (local dev), or a proper secret store (e.g. Azure Key Vault) for any environment beyond a throwaway local dev database. Git history retains current values even after they are edited or removed, so rotation (not just removal) is required. This is a standing P0 action item, independent of any documentation change.

**Do not commit real secret values into any new configuration file or documentation.** When adding a new configuration section:
- Use empty strings or obviously-fake placeholders (as several sections in `appsettings.json` already do, e.g. `FileProvider.Azure.ConnectionString`, `Captcha.Google.SecretKey`) in the tracked base file.
- Put real values in `appsettings.Development.json` (gitignored, local only) or environment-specific secret storage, never in a tracked file.
- Do not reference actual key/token/connection-string values in markdown docs, code comments, or commit messages.

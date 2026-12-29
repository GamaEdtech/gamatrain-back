# Cross-Cutting Concerns

## Authentication

Three authentication schemes are registered (plus a fourth, `McpToken`, used only by the MCP endpoint `/mcp`); there is **no JWT** anywhere in the codebase (verified: no
`Jwt`/`JsonWebToken` usage in `src/Presentation/Api` or `src/Core/Common/Identity`, despite the README's
claims to the contrary — see `ANALYZE.md` §2).

| Scheme | Registration | Handler | How the client authenticates |
|---|---|---|---|
| ASP.NET Core Identity cookie | `services.AddIdentity<TUser, TRole>(...)` in `src/Core/Common/Startup/Startup{TUser,TRole}.cs:455-462` (Identity's default cookie scheme, `IdentityConstants.ApplicationScheme`); cookie options in `src/Presentation/Api/Startup.cs:150-182` | ASP.NET Core Identity middleware | Browser session cookie (`HttpOnly`, `SameSite=None`, `Secure=Always`) |
| Custom opaque token | `services.AddAuthentication().AddScheme<TokenAuthenticationSchemeOptions, TokenAuthenticationHandler>(PermissionConstants.TokenAuthenticationScheme, ...)` — `src/Core/Common/Startup/Startup{TUser,TRole}.cs:346-348` | `TokenAuthenticationHandler` — `src/Core/Common/Identity/TokenAuthenticationHandler.cs:17-62` | `Authorization: Bearer {userId}:{dataProtectorToken}` header. The handler splits the header value on `:` into `userId` + opaque token (line 38), then calls `ITokenService.VerifyTokenAsync` with `TokenProvider = ApiDataProtectorTokenProvider`. |
| API key | `.AddScheme<ApiKeyAuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(PermissionConstants.ApiKeyAuthenticationScheme, ...)` — same line as above | `ApiKeyAuthenticationHandler` — `src/Core/Common/Identity/ApiKey/ApiKeyAuthenticationHandler.cs:26-44` | `Authorization: ApiKey {key}` header, compared against the root `ApiKey` config value (line 34); on match, issues a claim `PermissionConstants.ApiKeyPolicy = key`. |
| MCP access token (`McpToken`, 2026-10-08) | `AddGamaMcp` (`src/Presentation/Mcp/McpServiceCollectionExtensions.cs`), with the MCP SDK's `AddMcp` scheme as its challenge | `McpTokenAuthenticationHandler` — `src/Presentation/Mcp/` | `Authorization: Bearer {token}` on `/mcp` only: an OAuth access token this API issued (Data-Protection-protected gama-api JWT). See `docs/api/authentication.md`, "MCP connector (OAuth)". |

### Opaque token mechanics
- Token issuance: `IdentityService.GenerateUserTokenAsync` (`src/Application/Service/IdentityService.cs:549-582`)
  calls `UserManager.GenerateUserTokenAsync` + `SetAuthenticationTokenAsync` (ASP.NET Core Identity's
  per-user authentication-token store) and returns `Token = $"{userId}:{token}"` (line 571) with an
  expiration computed from `ApiDataProtectorTokenProviderOptions.GetTokenLifespan(configuration)` (line 572).
- The token provider itself is `ApiDataProtectorTokenProvider<TUser>`
  (`src/Core/Common/Identity/ApiDataProtectorTokenProvider{TUser}.cs:8`), a thin subclass of ASP.NET Core
  Identity's built-in `DataProtectorTokenProvider<TUser>` — i.e. it's `IDataProtector`-encrypted opaque
  data, not a signed/self-describing JWT. It's registered as the provider for the custom purpose
  `ApiDataProtectorTokenProviderAccessToken` (`src/Core/Common/Startup/Startup{TUser,TRole}.cs:350`).
- Because `SetAuthenticationTokenAsync` is called with the same `(provider, purpose)` pair every time
  (`src/Application/Service/IdentityService.cs:563`), Identity's authentication-token store keeps **one**
  token per user for that purpose — logging in again (e.g. from a second device) overwrites the previous
  token's backing store entry. Whether that invalidates the prior token depends on how verification reads
  the store; confirm intent before relying on multi-device sessions.

### Authorization
- `PermissionAttribute` (`src/Core/Common/Identity/PermissionAttribute.cs:7-16`) extends `AuthorizeAttribute`,
  forces `AuthenticationSchemes = "{IdentityConstants.ApplicationScheme},{TokenAuthenticationScheme}"` (i.e.
  either the cookie or the opaque-token scheme can satisfy it — the API-key scheme is authorized under a
  separate policy), and adds a `Roles` property.
- The `Permission` policy (`src/Core/Common/Startup/Startup{TUser,TRole}.cs:301-327`) is a
  `RequireAssertion` that succeeds if either (a) the current user is in one of `PermissionAttribute.Roles`,
  or (b) the user has a claim of type `PermissionPolicy` whose value matches the endpoint's `DisplayName` —
  i.e. a fine-grained per-endpoint permission claim, independent of role membership.
- A second policy, `ApiKeyPolicy` (`src/Core/Common/Startup/Startup{TUser,TRole}.cs:329-344`), succeeds only
  if the endpoint carries an `ApiKeyAttribute` and the user has the `ApiKeyPolicy` claim from
  `ApiKeyAuthenticationHandler`.
- Convention: admin controllers live in `Presentation/Api/Areas/Admin/Controllers` and carry
  `[Permission(Roles = [nameof(Role.Admin)])]` at the class level, e.g.
  `src/Presentation/Api/Areas/Admin/Controllers/SchoolsController.cs:36-37`. Public controllers carry
  `[Permission(policy: null)]` at the class level (auth scheme still required, but no policy check) and
  `[AllowAnonymous]` per action that should skip auth entirely, e.g.
  `src/Presentation/Api/Controllers/SchoolsController.cs:34` and `:40`. A third area, `Areas/Finance`, holds
  finance-scoped controllers (`src/Presentation/Api/Areas/Finance/Controllers/PaymentsController.cs`).
- Cookie 401/403 responses manually set CORS headers from the request `Origin`
  (`src/Presentation/Api/Startup.cs:157-176`) instead of letting ASP.NET Core's CORS middleware handle it —
  this bypasses the configured origin allowlist (`CorsUrls` config, line 142-148) for those two response
  paths.
- **Step-up two-factor for sensitive admin actions** (2026-10-07): an action that moves money or weakens
  security takes the caller's current authenticator (TOTP) code in its request and calls
  `ITwoFactorService.VerifyCodeAsync` first, which refuses callers without 2FA set up, reused codes and
  brute force. It is per action, not part of sign-in. See `docs/business/identity-and-access.md`,
  "Authenticator two-factor for admin actions".
- `SecurityStampValidator` runs `IIdentityService.ValidatePrincipalAsync` on every request
  (`OnValidatePrincipal`, `src/Presentation/Api/Startup.cs:177-181`), i.e. a DB check per authenticated
  request for immediate revocation — a deliberate but non-trivial per-request cost.

## Background jobs (Hangfire)

- Storage: SQL Server, same connection string as the app DB —
  `services.AddHangfire(t => t.UseSqlServerStorage(Configuration.GetValue<string>("Connection:ConnectionString")))`,
  `src/Presentation/Api/Startup.cs:52-57`.
- Dashboard: `app.UseHangfireDashboard("/hangfire", new DashboardOptions { AsyncAuthorization = [...] })`
  (`src/Presentation/Api/Startup.cs`), gated by `HangfireDashboardAuthorizationFilter`
  (`src/Presentation/Api/HangfireDashboardAuthorizationFilter.cs`) — re-authenticates against the Identity
  cookie scheme and requires the `Admin` role. **Fixed 2026-08-22**, found live: this previously ran with no
  `DashboardOptions` at all, so Hangfire fell back to its own default, `LocalRequestsOnlyAuthorizationFilter`
  — meaningless behind this app's reverse-proxy topology (nginx forwarding to `http://127.0.0.1:5000`), since
  every request Kestrel sees arrives from `127.0.0.1` regardless of the real external client. Confirmed live:
  `/hangfire` was fully reachable, no login, from the public internet on both production and the sandbox —
  full job history plus the ability to trigger/requeue any job, open to anyone who found the URL.
  Until 2026-10-19 the cookie it checks was rejected right after sign-in behind Cloudflare, so the dashboard
  answered 401 even to a signed-in admin; see `docs/api/authentication.md`, "The cookie is bound to the device".
- `CheckPastPaperFiles` (`IPastPaperFileCheckService.CheckAsync`, since 2026-11-15) is registered with `Cron.Never()`: it
  lists the private bucket's `PastPaper` container and records each paper file's size. See `docs/business/past-papers.md`.
- `SizeTutorialImages` (`ITutorialImageSizeService.FillAsync`, since 2026-12-15) is registered with `Cron.Never()`: run once
  after release, it writes each image's width/height into old tutorials' HTML. See `docs/business/tutorials.md`, "Image sizes".
- `LinkPastPaperPurchases` (daily 01:15) only reads this database and turns the purchases copied from gama-api into
  ownership once their buyer has an account. See `docs/business/past-papers.md`.
- The copies from gama-api (`ImportPastPapers`, `ImportPastPaperPurchases`, `ImportTutorials`, `ImportTopicMatches`,
  `ImportExams`, `SyncLegacyTaxonomy`), `CopyCurriculum` and `SyncCoreBoards` (boards come from the curriculum) were
  removed on 2026-12-01; start-up removes their Hangfire
  entries. See `docs/architecture/legacy-migration.md`.
- Recurring jobs registered in `ConfigureCore` (`src/Presentation/Api/Startup.cs:226-234`):

  | Job ID | Service method | Schedule |
  |---|---|---|
  | `UpdateSchoolScore` | `ISchoolService.UpdateSchoolScoreAsync()` | Weekly, Sunday 02:00 |
  | `UpdateSchoolCommentReactions` | `ISchoolService.UpdateSchoolCommentReactionsAsync(null)` | Daily 00:05 |
  | `UpdatePostReactions` | `IPostService.UpdatePostReactionsAsync(null)` | Daily 00:10 |
  | `RemoveOldRejectedSchoolImages` | `ISchoolService.RemoveOldRejectedSchoolImagesAsync()` | Daily 00:15 |
  | `UpdateOrphanUsers` | `IIdentityService.UpdateOrphanUsersAsync()` | Daily 00:25 |
  | `GenerateSiteMap` | `IGlobalService.GenerateSiteMapAsync()` | Daily 00:30 |
  | `UpdatePostCommentReactions` | `IPostService.UpdatePostCommentReactionsAsync(null)` | Daily 00:35 |
  | `ExpireOverdueSubscriptions` | `ISubscriptionQuotaService.ExpireOverdueSubscriptionsAsync()` | Daily 00:40 |
  | `SyncCurriculumPlacements` | `ICurriculumAdminService.SyncContentPlacementsAsync()` | Daily 00:50 — rebuilds the linked lists' rows (`CurriculumContentPlacements`) that differ from the links and content topics; the save hook keeps them current, this repairs a write it missed. See `docs/business/curriculum.md`, "Linked lists" |
  | `CompletePendingPayments` | `IPaymentService.CompletePendingPaymentsAsync()` | Hourly at :50 — safety net for the checkout webhook, see `docs/business/payments-and-points.md`, "Who confirms a payment" |
  | `EnrichCheckouts` | `ICheckoutInsightService.EnrichCheckoutsAsync()` | Hourly at :55 — asks the gateway how closed checkouts ended (card tried, decline code), see `docs/business/purchase-funnel.md` |
  | `AccrueReferralCommissions` | `IReferralService.AccrueSubscriptionCommissionsAsync()` | Every 15 minutes — teacher invite share of new paid subscription payments, see `docs/business/referrals.md` |
  | `SendReferralOfferEmails` | `IReferralService.SendPendingOfferEmailsAsync()` | Every 10 minutes — invite offer emails for new teachers |
  | `EvaluateAndSendNudges` | `INudgeService.EvaluateAndSendNudgesAsync()` | Daily 01:00 — see `docs/business/notifications.md`, "Nudge system" |
  | `SendWeeklyReports` | `IWeeklyReportService.SendWeeklyReportsAsync()` | Hourly on Mondays 06:00–23:00 UTC; does nothing unless `WeeklyReport:Enabled` — see `docs/business/notifications.md`, "Weekly report" |
  | `DeleteOldUserActivities` | `IUserActivityService.DeleteOldAsync()` | Daily 03:30 — deletes reads/listens older than `UserActivity:RetentionDays`, see `docs/business/exams-and-content.md`, "Reads and listens" |
  | `PublishTutorialVideos` | `ITutorialVideoService.PublishApprovedAsync()` | Every 10 minutes — uploads approved tutorial videos to YouTube within `VideoHost:YouTube:MaxUploadsPerDay`; nothing until the credentials are set, see `docs/business/tutorials.md`, "Videos" |

  The MCP exam import uses no job: it saves into the draft exam on gama-api within each tool call (see
  `docs/business/exams-and-content.md`, "Exam import through the MCP connector").

  A former one-off job here, `IIdentityService.ConvertAvatarsAsync()` (converting legacy base64
  `ApplicationUser.Avatar` values to real files), has been fully removed (2026-08-22) - the backfill it
  existed for is done (confirmed live: every remaining legacy row already had `AvatarId` set too, nothing
  left unconverted), and the `Avatar` column itself was dropped in the same cleanup
  (`RemoveLegacyAvatarColumn` migration).
- **Scheduling from a service** (since 2026-11-23): an application service that needs a call run later takes
  `IJobScheduler` (`Application/Interface`), never Hangfire itself; the API registers its Hangfire implementation
  (`HangfireJobScheduler`, `Startup`). The call is stored, so pass plain values (ids), not entities or request state.
  First use: the exam review reminder, 30 minutes after an exam is finished (`docs/business/notifications.md`).
- Health check: `AddHangfire(t => t.MaximumJobsFailed = 5)` (`src/Presentation/Api/Startup.cs:187`).

## Caching

- **Redis**: registered via `services.AddStackExchangeRedisCache(...)` (`src/Presentation/Api/Startup.cs`),
  configured from `Cache:InstanceName` / `Cache:Configuration`. This registers `IDistributedCache` in DI;
  no direct `IDistributedCache` consumption was found in `Application/Service` or
  `Infrastructure/Infrastructure` — services go through `ICacheProvider` (`DistributedCacheProvider`), and the
  Hangfire/Redis health check uses it too (`AddRedis(...)`). One `IConnectionMultiplexer` singleton is shared by the
  cache and `ICacheProvider.GetAndRemoveAsync`, which reads and removes a single-use value in one step (only the
  caller whose Redis `DEL` removed the key gets it; used for the MCP OAuth authorization codes) - something
  `IDistributedCache` can't do. `ICacheProvider.LockAsync` is a lock across instances (StackExchange.Redis `LockTake`/`LockRelease`:
  `SET NX` with an expiry, released only by its holder through a `WATCH`/`MULTI` transaction instead of a script, so
  it also works where scripting is unavailable); the MCP exam import takes one per draft while it changes the draft's question list.
  `RedisCache` keeps each entry as a hash. If a key holds another type, `DistributedCacheProvider` deletes it: a read
  treats it as a miss, and a write deletes it and writes again. So one bad key repairs itself on its next use instead of
  failing every call. (Since 2026-12-17: on 2026-12-16 the cache server dropped connections during writes, and afterwards
  its entries held strings. Every cache read then failed with `WRONGTYPE`, including the admin dashboard, the last-seen
  update and school view counting, until the cache was flushed.) Any other cache server error is still thrown as before.
- **Cached proxy for gama-api's public reads** (`SearchService` + `SearchController`, since 2026-11-01): gama-api's
  search, the subject directory's paper list and a paper's public data are forwarded anonymously, cached in Redis for
  5 minutes under versioned keys (`Search:v1:...`), and sent with `s-maxage=300` so Cloudflare caches them too. Only
  allow-listed query parameters reach the cache key; failures are never cached; a cache outage only costs the gama-api
  call. Anything per user (e.g. which paper files a user owns, `Downloads/papers/{id}/owned`) is a separate,
  uncached call. See `docs/api/endpoints.md`, SearchController.
- **ASP.NET Core output caching**: `services.AddOutputCache()` + `app.UseOutputCache()`
  (`src/Presentation/Api/Startup.cs:64,211`) is wired into the pipeline, but no controller/action currently
  carries an `[OutputCache]` attribute (verified by search) — the middleware is present but not yet applied
  to any endpoint, and there is no Redis-backed `IOutputCacheStore` registration, so if/when it is applied
  it will cache in-process only.
- **Active languages, in memory** (`ActiveLanguageCache`, since 2026-12-26): `RouteValueRequestCultureProvider` needs the
  active language codes on *every* request, before routing, the exception handler and any cached answer. They are kept in
  the process for a minute (so an admin's language change shows within a minute); one request at a time refreshes them and
  the others keep the known ones. If the database can't answer, the last known codes are used, or the default language
  right after a start. Before this, each request opened a database connection just for them, and a failure there was an
  unhandled 500 even for requests that needed nothing else from the database: all 251 of the 500s on 2026-12-26, when no
  connection came free from the pool for 15 seconds. Don't add a database or cache-server call to a step every request
  runs without the same protection.

## Outbound HTTP to user-given links (SSRF)

A link a user (or an AI assistant acting for one) hands over is fetched only through `IWebDownloadProvider`
(`Infrastructure/Provider/WebDownload`), which uses the named `HttpClient` `PublicNetworkHttpClient.Name`
(`Core/Common/HttpProvider/PublicNetworkHttpClient.cs`, registered through `IHttpClientFactory` in the base
`Startup`). That client connects only to public addresses, checked on the address actually connected to (its
`SocketsHttpHandler.ConnectCallback`), so neither DNS nor a redirect can reach this server's own network; no proxy,
at most 3 redirects, 30 s. The provider caps the size. Used today by the MCP exam import's `add_figure`. Never fetch a
user-given URL with another client.

## File storage: public and private

Files go through `IFileProvider` (`FileProvider:Type`: Local, Azure or AmazonS3; R2 is used through the S3 one), one
folder per `ContainerType`. A container is either public or private (`ContainerType.IsPrivate()`):

| | Public (School, Post, Ticket, User, Default, Thumbnail, SubjectPicture, Tutorial, EditorImage, ExamImage, BoardLogo) | Private (PastPaper, TutorialVideo) |
|---|---|---|
| S3/R2 bucket | `AmazonS3:BucketName` | `AmazonS3:PrivateBucketName`; never the public bucket, a missing setting fails the call |
| Permanent link (`GetStaticFileUrl`, `Core:Cdn`) | yes | never (`null`) |
| Signed link (`GetFileUrlAsync`) | 10 minutes | `PrivateUrlLifetimeMinutes` (default 5), optional `DownloadName` for the saved file name |
| Local provider | `wwwroot/<Local:Path>/<container>` | `<content root>/<Local:PrivatePath>/<container>`, never served; no link |

The private bucket is for every private file in the project (anything sold or owned), not for one feature: each kind
gets its own private container (folder) in it. Hand out a private file's signed link only after the access check and
the charge, and let the browser download straight from the bucket (the file never passes through the API). A container
is made private where it is declared (`new(nameof(X), n, isPrivate: true)`); add it to `PrivateFileStorageTests`. PastPaper
is the first; nothing writes to it until paper files move from gama-api.

### Rich editor images

Images inserted in any rich editor (CKEditor's `RichEditor` on the website: posts and the blog, tickets, contact mails,
tutorials) are uploaded to `POST EditorImages` and linked from the HTML by their CDN address; they are **never embedded
as base64** (until 2026-11-17 the editor used `Base64UploadAdapter`, which put every image inside the stored HTML).
`EditorImageService`:

- any signed-in user (anyone can write a post), **at most 60 images an hour** per user (a counter in the cache under
  its lock, one for every instance of the app);
- only JPG, PNG, GIF or WebP, **by the file's content** (a renamed file is refused; no SVG, it can carry scripts), at
  most 5 MB;
- re-encoded as **WebP** (since 2026-11-17, smaller pages and better for search ranking), which also **drops the
  metadata** (EXIF, a phone's GPS location) and proves it is an image: a JPG or WebP photo as lossy WebP (quality 85), a
  PNG (usually a screenshot or a diagram with text) as lossless WebP, so no detail is lost. A GIF is kept as it is (an
  animation would lose its frames);
- stored in the public `EditorImage` container **under a new name the server picks**: the user's file name or path is
  never the key, so nothing can be overwritten. The endpoint only adds: there is no way through it to list, read back,
  replace or delete anything in the bucket.

## Logging

- Serilog is configured directly against `IConfiguration`, not via `UseSerilog()` in `ConfigureWebHostDefaults`:
  `src/Core/Common/Hosting/Host.cs:46-51`
  ```csharp
  Log.Logger = new LoggerConfiguration()
      .ReadFrom.Configuration(config)
      .Destructure.UsingAttributes()
      .Enrich.FromLogContext()
      .Enrich.WithCorrelationId()
      .CreateLogger();
  ```
  and `ConfigureLogging(logging => { logging.ClearProviders(); logging.AddFilelog(); })` (lines 54-58) hooks
  it into the generic host's logging pipeline.
- Config (`src/Presentation/Api/appsettings.json:57-104`): async file sink (`Serilog.Sinks.Async` wrapping
  `Serilog.Sinks.File`, path `logs/log_.log`, daily rolling, size-limited roll), minimum level `Warning`
  (with per-namespace overrides, e.g. `Hangfire: Information`), and enrichers `WithMachineName`,
  `WithExceptionDetails`, `WithCorrelationId`, `WithCorrelationIdHeader`, `WithClientAgent`, `WithClientIp`
  (reading `X-Forwarded-For`).
- A last-resort `IExceptionHandler` is registered — `services.AddExceptionHandler<GlobalExceptionHandler>()`
  (`src/Core/Common/Startup/Startup{TUser,TRole}.cs:213`) — implemented at
  `src/Core/Common/Logging/GlobalExceptionHandler.cs:15-29`: it logs via `logger.LogException(exception)`,
  then still returns HTTP 200 with `{ Errors: [{ Message: exception.Message }] }`. In practice this handler
  is rarely reached because nearly every controller action and service method already wraps its body in its
  own `try/catch` and returns a `ResultData<T>`/`ApiResponse<T>` with `exc.Message` — see
  `docs/architecture/design-patterns.md` §2. `DetailedErrorsEnabled: true` is also set in the tracked
  `appsettings.json` (`src/Presentation/Api/appsettings.json:6`).

## API versioning

- `Asp.Versioning` with **URL-segment** versioning:
  `config.ApiVersionReader = new UrlSegmentApiVersionReader()` (`src/Presentation/Api/Startup.cs:71`),
  `DefaultApiVersion = 1.0`, `AssumeDefaultVersionWhenUnspecified = true`, `ReportApiVersions = true`
  (lines 68-70).
- Route templates: `api/v{version:apiVersion}/[controller]` (public,
  `src/Presentation/Api/Controllers/SchoolsController.cs:32`) and
  `api/v{version:apiVersion}/[area]/[controller]` (admin,
  `src/Presentation/Api/Areas/Admin/Controllers/SchoolsController.cs:34`); each controller also carries an
  explicit `[ApiVersion("1.0")]`.
- Swagger groups are generated per API version (`setup.GroupNameFormat = "'v'VVV"`,
  `src/Presentation/Api/Startup.cs:74`) and one `SwaggerDoc` is registered per
  `IApiVersionDescriptionProvider.ApiVersionDescriptions` entry (lines 124-139), with deprecated versions
  flagged in the description text (lines 133-136).

## Health checks

Registered in `ConfigureServicesCore` (`src/Presentation/Api/Startup.cs:184-190`):
`AddSqlServer(...)`, `AddPrivateMemoryHealthCheck(long.MaxValue)`, `AddHangfire(t => t.MaximumJobsFailed = 5)`,
`AddRedis(...)`, plus `AddHealthChecksUI(...).AddInMemoryStorage()`.

Endpoints (`ConfigureCore`, `src/Presentation/Api/Startup.cs:212-224`):

| Path | Purpose |
|---|---|
| `/health` | Plain health check endpoint (`UseHealthChecks("/health")`). |
| `/healthz` | Health check with the HealthChecks-UI JSON response writer (`UIResponseWriter.WriteHealthCheckUIResponse`), feeding... |
| `/health/details` | ...the HealthChecks UI dashboard (`MapHealthChecksUI`, `UIPath = "/health/details"`), which `.RequireAuthorization()`. |

## HTML sanitization

User-written HTML is cleaned **once, on write**, by `HtmlSanitization` (`src/Core/Common/Security/HtmlSanitization.cs`,
built on the `HtmlSanitizer` / Ganss.Xss package). Reading it back costs nothing, and the frontend's many `v-html`
sinks then receive already-safe markup. It is a set of extension methods:

- `SanitizeHtml()` — rich content (post bodies and translations, ticket and ticket-reply bodies): keeps formatting,
  tables, images, inline SVG diagrams (`svg`, `rect`, `circle`, `polyline`, `text`, … with `viewBox`), `style`, the
  editor's classes (`table`, `media`, `image-style-*`, `text-*`, `marker-*`, …) and the `math-tex` formula marker.
  Removes `<script>`, `<iframe>`/`<object>`/`<embed>`, all form controls, event handlers (`on*`), `javascript:` and
  non-image `data:` URLs, `id`/`name`/`target`, and positioning/animation CSS (`position`, `z-index`, `animation`, …) that
  could paint a fake overlay. `data:image/png|jpeg|gif|webp|avif|bmp;base64` is allowed on `<img>` only (the editor stores
  pasted images inline). `mailto:`/`tel:` links are allowed.
- `SanitizePlainText()` — titles, summaries, keywords, slugs, subjects, full names: strips every tag and returns text with
  no angle brackets, so it is safe whether printed escaped or through `v-html`.

Applied in `PostService.ManagePostAsync` (title, slug, summary, keywords, body, translations) and `TicketService`
(`CreateTicketAsync`, `ReplyTicketAsync`). **Post comments are deliberately not sanitized**: the frontend prints them with
`{{ }}`, which Vue escapes, and HTML-sanitizing plain text would store `&amp;` and display it literally.

Performance: one configured sanitizer instance is built once and shared (the library's `Sanitize` is thread-safe when the
configuration is not changed afterwards); input with no `<` cannot contain a tag and is returned without parsing. A 32 KB
body takes roughly 100 ms in a Debug build, paid once per save.

Limits to know: content stored **before** this existed is not rewritten (the frontend sanitizes at render for the
user-authored sinks); a new user-authored HTML field needs `SanitizeHtml()`/`SanitizePlainText()` added where it is saved;
and the allow-list is a deliberate whitelist — a tag/attribute/class the editor starts producing must be added there or it
is stripped on save (`src/Test/Security/HtmlSanitizationTests.cs` covers the real exam layout).

## Localization / content localization

- General localization: `Startup<TUser,TRole>` conditionally adds `IStringLocalizerFactory` +
  `services.AddLocalization()` when `StartupOption.Localization = true` (set for this app,
  `src/Presentation/Api/Startup.cs:28`); services resolve `Lazy<IStringLocalizer<TService>>` (e.g.
  `LocalizableServiceBase<T>.Localizer`, `src/Core/Common/Service/LocalizableServiceBase.cs:15`) and read
  keys via `Localizer.Value["Key"]`, backed by `.resx` files under `Core/Resource/Application/<Service>.resx`.
- Identity errors are localized through a custom `IdentityErrorDescriber`:
  `.AddErrorDescriber<LocalizedIdentityErrorDescriber>()`
  (`src/Core/Common/Startup/Startup{TUser,TRole}.cs:462`).
- **Content localization** (translating user-facing *data*, not UI strings) is a separate feature/service:
  `IContentLocalizationService` (`src/Application/Interface/IContentLocalizationService.cs:12-19`) backed by
  the `ContentLocalization` entity (`src/Domain/Entity/ContentLocalization.cs`), with CRUD exposed through
  `Areas/Admin/Controllers/ContentLocalizationsController.cs` and a `GetLocalizedValuesAsync` lookup used to
  resolve localized field values for arbitrary content (e.g. school names) at read time.

## Configuration & secrets note

`src/Presentation/Api/appsettings.json` is tracked in git and contains what look like live credentials
(Resend API token, GamaTrain payment-gateway API key, root `ApiKey`, connection string with
`Trusted_Connection=True`). See `ANALYZE.md` §5.1 for the full list and remediation guidance — this is a
security issue, not an architecture pattern, but any new contributor reading config should know the tracked
file is not a safe source of real secrets and rotation is a P0 action item.

## Sitemap

`GlobalService.GenerateSiteMapAsync` (Hangfire `GenerateSiteMap`, daily 00:30) writes `wwwroot/sitemap/sitemap.xml` (an index)
and one `sitemap-{type}{n}.xml` per 50,000 URLs, from every `ISiteMapHandler`: schools, posts, profiles, and since
2026-11-23 past papers (published, not deleted), exams (status 1, 5 or 7, not deleted) and tutorials (confirmed), from
this backend's copy (`ContentSiteMapHandlers.cs`). An admin-set `SiteMaps` row gives an item its priority and change
frequency. Each URL is `https://gamatrain.com/{type}/{id}/{slug}` and must be the page's canonical URL, or it is a
redirect Google won't index: a handler's `Slug` makes the last segment (`Slugify` by default; papers, exams and tutorials
use gama-api's `title_url`, `PastPaperOutput.TitleUrl`, which their pages redirect to). The website serves the files at
`/sitemap/...` and `robots.txt` lists them; until the website switches, its `/sitemap/paper`, `/sitemap/exam` and
`/sitemap/tutorial` still proxy gama-api's own files, which don't list content made here.

Since 2026-12-04 the search's lists are in it too (`SearchSiteMapHandler`, `sitemap-search{n}.xml`). The website's search
URL names a list by type and curriculum, `/search/{type}/{board}/{level}/{subject}` (type `past-papers`, `study-materials`,
`exam` or `tutorial`, then the board's, level's and subject's slugs), and for a subject's past papers
`/{year}` or `/{year}-{session}` (`/search/past-papers/cambridge/igcse/0625-physics/2024-may-june`; until 2026-12-14 the
past papers' segment was `paper`, which the website now redirects with a 301); every other filter stays
in the query and is not a page of its own (the website's canonical drops it). A list is in the sitemap only when it has
content of its own (a published paper, a public exam, a confirmed tutorial on that subject); a list's linked content from
other boards doesn't count. A session's URL name comes from the month papers store (`EduMonth` 6 is `may-june`,
11 `oct-nov`, 3 `feb-march`, others the month's name): `SearchSessionSlugs`, which must stay the same as the website's
`SEARCH_SESSION_SLUGS` (`utils/searchPath.ts`). The URLs use the slugs the admin sets on boards, levels and syllabi, so
changing a slug moves the list's URL: the website redirects (301) an unknown slug to the nearest list it can find.


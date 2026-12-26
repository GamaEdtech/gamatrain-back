# Testing

## Current state

The `src/Test` project (`GamaEdtech.Test.csproj`) contains 2 test classes across ~174 lines total:

- `src/Test/Application/IdentityServiceUnitTest.cs` — class `IdentityControllerUnitTest` (136 lines), 6 test methods covering registration: success, empty email/password, password-too-short, duplicate email.
- `src/Test/Core/EnumerationExtensionsTests.cs` — pure in-memory tests of `TryGetFromNameOrValue` (name, numeric value, out-of-range/unknown input) for a byte-keyed smart enum; no database needed.
- `src/Test/Application/SubscriptionPaymentRefundTests.cs` — the admin refund of one subscription payment: wrong code, only the chosen
  payment, cancelling or not, a refused refund, a failed cancellation, refunding twice, the dashboard overview keeping a refund out of revenue. In-memory database and a fake gateway; the
  Stripe calls themselves are not covered.
- `src/Test/Core/ActiveLanguageCacheTests.cs` — the active languages every request reads: many requests at once cause one
  database read, a failed or slow refresh keeps the last known ones and holds up only one request, no error reaches the
  request; in memory, no database needed.
- `src/Test/Core/DistributedCacheProviderWrongTypeTests.cs` — a cache key of the wrong type (`WRONGTYPE`) is deleted and read as a miss, or deleted and written again; other cache server errors still throw. A fake cache and connection, no Redis needed.
- `src/Test/Application/ReferralTermsTests.cs` — pure tests of the teacher invite program rules (2026-10-21): admin percent clamping and defaults, offer expiry (0 = never), the percent locked on join (offer's while open, current setting after), payment USD value, the share, invited-user short names and code/identity normalization; no database needed.
- `src/Test/Application/ExamPageSamplesTests.cs` — pure tests of the public exam page's sample questions (2026-10-24): the correct option and worked answer are never copied, HTML is sanitized, locked/empty/unidentified questions are skipped, exam order is kept, and question/paper ids are read from gama-api's strings or numbers; no database or gama-api call.
- `src/Test/Application/AccountDeletionCodeTests.cs` — pure tests of the emailed account-deletion code (2026-11-17): valid once, spaces ignored, bound to the user, thrown away after 5 wrong tries, one send per minute, and which address it goes to; uses an in-memory `ICacheProvider` proxy, no database needed.
- `src/Test/Application/EmailCodeTests.cs` — pure tests of the sign-up / password reset email code (2026-11-18): bound to the purpose and the address (any case), the code screen doesn't use it up and the last step does, a new code waits a minute, wrong tries on the code screen count. `IdentityControllerUnitTest` (the registration endpoint) needs the container's Redis and database, so it only runs where they are up.
- `src/Test/Application/DashboardRangeTests.cs` — pure tests of the admin dashboard date range (default last 30 days, swapped and over-long ranges, whole-month buckets) and the self-invite IP hashing; no database needed.
- `src/Test/Application/TicketAiReplyServiceTests.cs` — pure in-memory tests of the contact-us AI reply prompt helpers (editor HTML to text, code-fence stripping, ticket context, handbook embedded); no database or AI call.
- `src/Test/Application/TicketAccessTests.cs` — pure in-memory tests of `ClaimsPrincipal.ConfirmedEmail()` and the customer ticket/reply ownership specifications (match by `UserId`, or by email only when confirmed); no database needed.
- `src/Test/Infrastructure/GoogleAuthenticationProviderTests.cs` — forged Google ID tokens (`alg: none`, HS256 with a fake signature, garbage, empty) and a missing `ClientId` must all be rejected before any user lookup; no network or database needed.
- `src/Test/Core/FilterListAsyncTests.cs` — `FilterListAsync` keeps a pre-ordered query's order (with paging and a search filter), an explicit `SortFilter` still wins, and an unordered query defaults to `Id desc`; in memory, no database needed.
- `src/Test/ExamImport/ExamImportTextTests.cs` — the MCP import's text-to-HTML conversion: a caret power outside TeX
  becomes inline TeX, TeX itself is untouched, a caret that isn't a power stays literal; in memory, no database
  needed. `ExamImportText` is `internal`, so `GamaEdtech.Application.Service` declares `InternalsVisibleTo
  GamaEdtech.Test`.
- `src/Test/ExamImport/ExamImportOptionCheckTests.cs` — the MCP import's `lettersOnlyOptions` review flag (2026-11-12):
  a choice question saved with the letters as options (`A`, `(A)`, `A.`, `Graph A`, any case) and a figure is flagged for review,
  not blocked; `Row A`-style table options, text options, words around the letter, letters out of order, no figure and option figures are not.
  Pure, no database or gama-api call.
- `src/Test/Infrastructure/StripeCheckoutWebhookTests.cs` — Stripe's checkout events (`checkout.session.completed`/
  `async_payment_succeeded`/`expired`/`async_payment_failed`) map onto the payment named by the session's
  `client_reference_id`, a completed-but-unpaid session is ignored, and a payload signed with the wrong secret is
  rejected. Payloads are signed in the test the way Stripe signs them; no network or database needed.
- `src/Test/Infrastructure/StripeConnectPayoutProviderTests.cs` — the Stripe payout-account idempotency key stays the
  same within a 10-minute slot and changes in the next one (so a failed attempt isn't replayed for 24 hours), and the
  "not signed up for Connect" error gets its own message while unknown errors stay generic. No network needed.
- `src/Test/Application/ExamExportImageLayoutTests.cs` — how the Word, Pdf and PowerPoint exam exports size
  question and option images: a question image at its own size and capped at `MaxQuestionImageHeightPx` with its
  aspect ratio kept, image options in a readable grid, and in PowerPoint a long question with a tall diagram (and a
  diagram with four image options) kept on one slide, no picture stretched. Built in memory from generated PNGs; no
  network or database needed.
- `src/Test/Application/ExamExportFullAnswersTests.cs` — the exports' "Full Answers": in Word and Pdf every question's
  full answer (multiple-choice included) comes after the Answer Key, starting on a new page; in PowerPoint a
  multiple-choice answer slide leads on to a "FULL ANSWER" slide. In memory; no network or database needed.
- `src/Test/Application/ExamWordEquationTests.cs` — the Word export's equation runs are split between adjacent letters
  (so LibreOffice doesn't read `It` as its italic command and crash), normal-text runs left alone. In memory.
- `src/Test/Application/XpRulesTests.cs` and `BadgeRulesTests.cs` (2026-12-17) — the leaderboard's pure rules: Monday-UTC
  weeks, the level curve, which ledger entries are XP, the badge zone, percentiles, aliases and the names boards show;
  badge tiers, goals and the next badge. `XpService` writes with raw SQL, which the in-memory database can't run:
  `PracticeServiceTests` records its calls with a fake, and the SQL itself was checked on a real SQL Server (see
  `docs/business/leaderboard.md`).
- `src/Test/Application/LeaderboardRankedTests.cs` (2026-12-18) — who is on the boards: students and accounts with no role;
  no teacher, parent, staff, disabled or excluded account. In memory.
- `src/Test/Application/WeeklyReportTests.cs` — the weekly report's rules and email: the last full week and the week of a
  day (UTC), what counts as activity, a reminder at most every 4 weeks and only with something left in the plan, the
  subject, every text from data HTML-encoded, the numbers, links and unsubscribe URL in the email, no money amount in the
  teacher part, the school compared on the public rating, and the reminder's content. Pure, no database or email.
- `src/Test/Application/ProfileProgressRulesTests.cs` — the profile level (`UserRateLevel.Score`/`Calculate`: a missing
  photo or name adds nothing, 60-79 is Advanced) and the progress rules: quests match the score and add up to 100, the
  next level, the school's next review goal, and the practice streak (today or yesterday keeps it, a gap ends it, the
  best run, future days ignored). Pure, no database.
- `src/Test/Application/GameServiceTests.cs` — `games/spends` refuses `ContentType.Multimedia` (removed in 2026-12) before
  any quota or wallet work; every dependency throws if touched. Pure, no database.
- `src/Test/Application/BookmarkServiceTests.cs` — bookmarks (2026-12-05): only a published paper or exam can be saved,
  saving twice keeps one row, the list is the caller's own, newest first, with titles only while the item is published,
  removing answers whether there was one, and the website's route names (`papers`, `exams`) are read. In-memory database.
- `src/Test/Application/PostPodcastRulesTests.cs` — when an edit drops a post's podcast (2026-12-05): a new title, summary
  or body does; the same text, a field the edit doesn't send, or a post stored before sanitizing re-saved cleaned doesn't. Pure.
- `src/Test/TestBase.cs` — shared base class.

These are **integration-style tests that require a live SQL Server database**, not isolated unit tests, despite the "UnitTest" naming:

- `TestBase.Services` (`src/Test/TestBase.cs:7`) is `Startup.Services`, a static `Lazy<IServiceProvider>` that builds a **real, second application host** via `Common.Hosting.Host.CreateHost<Startup>([])` (`src/Presentation/Api/Startup.cs:48`, `src/Core/Common/Hosting/Host.cs:35-63`).
- Test classes resolve real services from that host (`Services.Value!.GetRequiredService<...>()`, e.g. `IdentityServiceUnitTest.cs:24-25`) and call real controller/service methods, which go through the real `ApplicationDBContext` against whatever SQL Server the test process's `appsettings.json`/`appsettings.Development.json` points to. `GamaEdtech.Test.csproj` copies `Presentation/Api/appsettings.json` as its own config (`src/Test/GamaEdtech.Test.csproj:4-6`), so a test run needs a reachable SQL Server (and Redis, since the same `Startup` wires up `AddStackExchangeRedisCache`) exactly like running the API itself.
- Tests are **not repeatable**: `RegisterDuplicateUsernameShouldFail` (`IdentityServiceUnitTest.cs:107-134`) permanently registers `duplicate@example.com` on first run; a second run of `RegisterNormalUserShouldSucceed` (registers `testuser@example.com`) will fail on re-run because the user already exists from the prior run. There is no teardown/reset between runs.

## Running tests locally

Prerequisites: a running SQL Server reachable via the connection string in `appsettings.json`/`appsettings.Development.json` (same as for running the API — see `docs/development/setup.md`), and Redis reachable for the same reason.

```bash
cd src
dotnet test
```

Because of the non-repeatable duplicate-email test, a second consecutive `dotnet test` run against the same database may fail on `RegisterNormalUserShouldSucceed`/`RegisterDuplicateUsernameShouldFail` even with no code changes — this is a property of the current tests, not a regression.

## Known gap

None of the three deployment workflows (`main_gamaedtechv2.yml`, `staging.yml`, `vps-deploy-dotnet.yml`) run `dotnet test` — there is no automated test gate before merge or deploy today (see `docs/deployment/ci-cd.md`). Code can reach `main`/`staging` without the test project having been executed at all. Test coverage is also very small relative to the codebase (2 test classes covering registration and one core-provider call; no coverage of payments, transactions, schools, or most other services).

## Known issue: the test suite currently does not pass as documented (found 2026-07-10)

While adding tests for the subscription feature, two problems surfaced that make `dotnet test`
unreliable in its *current* form — worth knowing before spending time debugging a "why does my new
test fail" mystery that turns out to be pre-existing:

1. **`ApplicationDBContext` is registered `[ServiceLifetime(ServiceLifetime.Transient, ...)]`**
   (`src/Infrastructure/Infrastructure/EntityFramework/Context/ApplicationDBContext.cs:16`), and its
   `OnConfiguring` branches on `Environment.GetEnvironmentVariable("Test") == "True"` (set
   unconditionally by `TestBase`'s constructor) to call
   `optionsBuilder.UseInMemoryDatabase(Guid.NewGuid().ToString(), ...)` — **a fresh, randomly-named
   in-memory database on every single resolution**, not the live SQL Server this document otherwise
   describes. Because `UnitOfWorkProvider.CreateUnitOfWork()` resolves a new `IEntityContext` from the
   scope on every call, **every separate service call within one test gets its own empty in-memory
   database** — nothing written by one call is visible to a later call in the same test. Any test
   whose assertion depends on cross-call state (e.g. create-then-read-back, or two calls checking a
   duplicate) cannot pass as a result — this is not something a test author can work around by
   creating an explicit DI scope; the context itself is Transient regardless of scope.
2. **Resolving a `Lazy<T>`-wrapped scoped dependency directly from the root `IServiceProvider`
   (exactly what every existing test does, e.g. `Services.Value!.GetRequiredService<Lazy<IIdentityService>>()`)
   throws `InvalidOperationException: Cannot resolve '...' from root provider because it requires
   scoped service 'IUnitOfWorkProvider'`** whenever `ASPNETCORE_ENVIRONMENT=Development` is set (this
   environment enables .NET's strict DI scope validation by default). The tests still don't need this
   env var for the DB connection string, per point 1 — but the environment matters for this reason
   instead, and is easy to reach for by accident when a connection error looks like it needs an
   explicit `Development` environment.

**Verified concretely**: running the documented `cd src && dotnet test` command exactly as written,
with no other changes, currently fails `IdentityControllerUnitTest.RegisterNormalUserShouldSucceed`
(a pre-existing, unmodified test) — so this is not new breakage from any particular feature branch,
it reflects the test project's current baseline state. Treat any `dotnet test` "pass" you see as
suspect until this is fixed; a red run is the current normal, not a regression signal.

This is why the subscription-quota feature (`docs/business/subscriptions.md`) does not ship with
`dotnet test` coverage for its purchase/activate/consume flow — an attempt was made
(create-plan-then-purchase-then-activate, exactly the kind of cross-call flow described above) and
it failed for the reasons above, not because of a defect in the feature. That flow was instead
verified manually against the real dev SQL Server via direct API calls (admin CRUD, purchase
creation, pending-vs-active `GET me` distinction, quota-then-points fallback and upgrade-suggestion
surfacing on `games/spends`).

# CLAUDE.md — instructions for AI coding agents

Concise operating instructions for any AI agent (Claude Code or otherwise) working in this repo.
For narrative/reference documentation, don't duplicate it here — read `docs/` and
[`PROJECT_SNAPSHOT.md`](PROJECT_SNAPSHOT.md) instead. This file is about *how to work*, not *what
the system is*.

## Start here

1. [`PROJECT_SNAPSHOT.md`](PROJECT_SNAPSHOT.md) — current state, known risks, open discussions.
2. [`docs/architecture/overview.md`](docs/architecture/overview.md) — solution structure, request flow.
3. [`docs/architecture/design-patterns.md`](docs/architecture/design-patterns.md) — patterns you must follow.
4. The rest of `docs/` (`business/`, `database/`, `api/`, `development/`, `deployment/`) as needed
   for the specific area you're touching.

Full documentation map: [`README.md`](README.md#documentation-map).

## Conventions cheat sheet

When adding a feature, mirror the existing pattern (detail in
[`docs/development/coding-standards.md`](docs/development/coding-standards.md)):

1. Entity in `Domain/Entity` + EF configuration; new migration in `Infrastructure/Infrastructure/Migrations`.
2. Specifications in `Domain/Specification/<Feature>/`.
3. DTOs in `Core/Data/Dto/<Feature>/`.
4. Service contract in `Application/Interface/I<Feature>Service.cs`, implementation in
   `Application/Service` (extends `LocalizableServiceBase<T>`); all deps `Lazy<T>`; return
   `ResultData<T>`; never throw to the caller.
5. View models in `Presentation/ViewModel/<Feature>/`.
6. Controller in `Presentation/Api/Controllers` (public) or `Areas/Admin`/`Areas/Finance`
   (role-gated), routed `api/v{version:apiVersion}/[controller]`, extends `ApiControllerBase<T>`.
7. External integrations go through a provider interface in `Infrastructure/Interface` +
   `IGenericFactory<TProvider, TEnum>`, never called directly.
8. Content a user pays for once and then owns (the exam export today, e.g. a premium post later)
   goes through `IContentPurchaseService` and the one `ContentPurchases` table -- add a
   `PurchasableContentType` member, never a new per-feature purchase table. See
   `docs/business/exams-and-content.md`, "Pay-once content".

Non-negotiable build hygiene: `TreatWarningsAsErrors` + full analyzer set is on solution-wide
(`src/Directory.Build.props`). Package versions are centrally managed
(`src/Directory.Packages.props`) — never pin a version in an individual `.csproj`.

## Sharp edges to know before you touch related code

- **HTTP status is not the success signal.** Nearly every endpoint returns `200 OK` regardless of
  outcome; check `succeeded`/`errors` in the JSON body. Don't "fix" this as a drive-by — it's a
  known, repo-wide behavior (see `docs/api/overview.md#known-limitations`); changing it is a
  breaking API change requiring explicit sign-off.
- **The MCP connector is the exception to the envelope rule.** `McpController` (`/oauth/*`, `/.well-known/*`,
  `/mcp/figures/*`) and the MCP endpoint `/mcp` answer in OAuth/MCP's own formats with real HTTP
  status codes, because OAuth and MCP clients require that. Don't move them onto `ApiControllerBase`/`ApiResponse<T>`.
  The MCP access token wraps the teacher's bearer token of this backend (Data Protection; since 2026-11-23, before that a
  gama-api JWT); only `McpTokenAuthenticationHandler` may accept it, and never log it. See `docs/api/authentication.md`, "MCP connector (OAuth)".
- **`result.Data` can be null on failure.** Check `result.OperationResult`/`result.Errors` before
  dereferencing `result.Data` in a controller — this NRE bug already exists in ~20 places; don't
  add a 21st.
- **`appsettings.json` has committed secret-looking values.** Never add a new real secret to any
  tracked file. Never copy existing secret values out of that file into documentation, logs, PR
  descriptions, or anywhere else — describe config sections by name only.
- **Every `IUnitOfWorkProvider.CreateUnitOfWork()` call gets its own `DbContext`** (`ApplicationDBContext` is
  registered transient). Load, change and save an entity through one `IUnitOfWork`: `SaveChangesAsync` on another
  one saves nothing, and an entity tracked by one context is seen as new by another. `trackChanges: false` only
  affects that call's context. The contexts are disposed with the request (or job) scope; don't dispose a
  `UnitOfWork` yourself. (Corrected 2026-10-08: this used to say all calls in a request share one scoped context,
  and the MCP exam import lost its writes until it kept one unit of work per operation.)
- **`Lazy<T>` does not break a dependency cycle.** The container registers `AddTransient(typeof(Lazy<>))`, so the wrapped
  service is built with the `Lazy`. Two services that depend on each other (even through `Lazy<T>`) crash the app at
  startup in Development and fail every request that resolves them in Production; unit tests that construct services by
  hand don't see it. Put code that combines several services into its own service (see `PublicProfileContentService`)
  and add the new service to a container-resolve test (`PublicProfileContentWiringTests`).
- **The school "ranking `RankScore`" and the public "`Rating`" are deliberately separate concepts**
  (fixed 2026-07-10, see `docs/business/school-scoring-analysis.md`): `RankScore`/`CountryRank`/
  `StateRank`/`CityRank` (`SchoolService.UpdateSchoolScoreAsync`) are the internal ranking signal
  and are **not exposed via the public API**; `Rating` is the public 0-5 rating,
  the average of approved `SchoolComments.AverageRate` -- kept as running totals on the school
  (`CommentsRatingSum`/`CommentsRatingCount`, bumped per approved comment, `NULL` for a school with
  none; any update to them must treat `NULL` as 0, see the 2026-09-27 follow-up in that doc). Don't reintroduce a derivation between them, and don't add
  `RankScore` back to a public response. (`RankScore` was renamed from plain `Score`, and the
  `hasScore` list filter went `hasScore` → `hasRate` → `hasRating` as naming settled — `Score`/
  `HasScore`/`Rate`/`HasRate` were all ambiguous or mislabeled at some point; don't reintroduce any
  of the old names. `Rating`/`hasRating` are final.)
- **PRs target `staging`, not `main`.** `main` deploys straight to production.
- **Subscription quota is never derived from payment amount.** A plan's `SubscriptionPlanFeature`
  limits are fixed regardless of which regional `SubscriptionPlanPrice` was paid; buying a
  subscription never runs the amount through `ICurrencyConverterProvider` (that conversion is only
  for the unrelated points-top-up flow). This rule is about `Price`/`Currency` specifically, not
  about `BillingInterval`: since 2026-08-13, `SubscriptionPlanFeature.Limit` **does** vary by
  `BillingInterval` (Monthly vs. Annual of the same plan can carry different explicit limits, set
  per-interval by an admin, no automatic multiplier) — that's a deliberate, separate axis (which
  interval SKU was bought), not a reintroduction of price-derived quota. Two regional prices for the
  same plan+interval must still grant identical quota; never key a limit off `Price`/`Currency`/
  `ICurrencyConverterProvider`. See `docs/business/subscriptions.md`. `Feature.Code` values
  must stay in sync with the `FeatureCodes` constants — the catalog is data-driven but call sites
  that consume quota (e.g. `GameService.SpendPointsAsync`) reference the code as a compile-time
  constant. This rule is about the *limit* (never derived from the subscription's own payment); it
  does **not** forbid how much of that limit one action draws down. Since 2026-08-14,
  `GameService.SpendPointsAsync`'s `ConsumeQuotaAsync` call for content downloads consumes an
  amount equal to the downloaded item's own gama-api-reported price (`SpendPointsRequestDto.
  QuotaAmount`, set by `ContentDeliveryService`), not a flat `1` — a separate, deliberate axis (the
  content's price, not the subscription's). The client-supplied-`Points` `games/spends` endpoint
  still consumes a flat `1`, on purpose: its `Points` is never verified against gama-api, so wiring
  it into quota too would let a caller drain a feature's whole allowance in one call. Since
  2026-09-27, the exam export (`GET exams/export`) also charges through the same `SpendPointsAsync`
  (`ExamDownload` quota; points until 2026-12-17), for an amount of the exam's question count x the format's
  admin-set multiplier (`ExamExportPricing`) -- again a price of the content, never of the
  subscription. See `docs/business/subscriptions.md` ("Quota consumption and the points fallback"),
  `docs/business/content-delivery.md` ("Charge: quota-then-points") and
  `docs/business/exams-and-content.md` ("Paid export").
- **The bearer `Authorization` value is only `{userId}|{token}`.** Until 2026-12-01 `TokenAuthenticationHandler` also
  accepted a raw gama-api JWT (the legacy-auth bridge, matched to a local user by `CoreId`); gama-api is shut down and
  that path is removed. Don't bring back a second token shape or a `CoreId` match for sign-in (see `docs/api/authentication.md`).
- **Never accept a Google ID token without full verification.** `identities/tokens/google` must go through
  `GoogleJsonWebSignature.ValidateAsync` with `Audience = Authentication:Google:ClientId` (signature, issuer, expiry,
  audience) and require `email_verified`. Until 2026-10-05 it checked only the issuer, so any hand-written token
  signed in as any email (see `docs/api/authentication.md`).
- **`StripePaymentGatewayProvider`'s `RequestOptions` property mints a fresh `IdempotencyKey =
  Guid.NewGuid().ToString("N")` on every single access — it provides zero duplicate-request
  protection.** Every Stripe-mutating call in that file (`CreateAsync`, `CancelSubscriptionAsync`,
  `ResumeSubscriptionAsync`, `TerminateSubscriptionAsync`, `SwitchSubscriptionPlanAsync`,
  `ReleaseScheduleIfAttachedAsync`) reads this property fresh, so Stripe cannot recognize a retried or
  double-submitted request as the same logical operation — the entire point of an idempotency key.
  Fixed 2026-08-16 for the one call where this was a real, live financial risk
  (`SwitchSubscriptionPlanAsync`'s immediate-upgrade path, which bills the card synchronously via
  `ProrationBehavior = "always_invoice"`): guarded with a `UserSubscription.SwitchLockedUntil` claim
  taken *before* the gateway call — see `docs/business/subscriptions.md`, "Plan upgrade/downgrade
  with proration". The other methods on this list still share the same underlying weakness and
  haven't been individually audited/fixed — don't assume any of them are protected against a
  duplicate request just because one sibling method now is. The Stripe Connect payout provider
  (`StripeConnectPayoutProvider`, 2026-10-07) does **not** use that property: its transfer takes a fixed key per payout
  (`commission-payout-{id}`) and first looks up an existing transfer by transfer group - follow that pattern for any new
  money-moving Stripe call.
- **A recurring-gateway API call reporting success is not the same as its payment succeeding.**
  Found live in production 2026-09-20: `StripePaymentGatewayProvider.SwitchSubscriptionPlanAsync`'s
  immediate-upgrade path reports overall success as soon as Stripe accepts the subscription's price
  change — a separate, earlier outcome from whether the resulting prorated invoice's charge actually
  collects. `SubscriptionService.SwitchSubscriptionPlanAsync` used to call `ApplyPlanSwitchAsync`
  (granting the new plan's quota/access) unconditionally on that first success, so a declined card
  still got the higher tier, indefinitely, with no rollback. Fixed by returning a
  `SwitchSubscriptionPlanResultDto` (`PaymentConfirmed`/`FailureReason`) instead of a bare `bool`,
  gating the grant on `Invoice.Status == "paid"` — see `docs/business/subscriptions.md`, "Immediate
  upgrade granted access before payment was confirmed". Before trusting any gateway call's own
  success/failure result as the *payment* outcome, check whether that call's real effect (a charge,
  a subscription price change) and its billing confirmation are actually the same synchronous step —
  Stripe's API frequently reports the former before the latter resolves. The same goes for a subscription's
  own state: Stripe reports a subscription `active` with its *new* period's end as soon as the renewal invoice
  is finalized, before the charge collects (found live 2026-10-05: reconciliation recorded a pending charge as a
  `$0` renewal and granted the month). Check the invoice's own `Status == "paid"` (`LatestInvoiceIsPaid`), never
  `Subscription.Status`/`CurrentPeriodEnd` alone. An unpaid invoice is not always a decline either: its PaymentIntent can be `requires_action` (the bank wants
  3-D Secure / OTP; RBI rules make this common for Indian cards, and an off-session charge can't do it) or still
  `processing`. The plan-switch path returns the hosted invoice link (`PaymentActionUrl`) or `PaymentProcessing`
  for these instead of "check your card".
- **A checkout is confirmed by whichever of three paths comes first, all through `PaymentService.VerifyPaymentAsync`.**
  (Since 2026-10-18.) The browser's `/payments/{id}/verify` redirect, Stripe's `checkout.session.completed` webhook and
  the hourly `CompletePendingPayments` sweep. Before that only the redirect did, so a customer who paid and closed the
  tab was charged and got nothing. Any grant on that path must flip the row with an update guarded on
  `Status == Pending` and grant only when it affected a row (the top-up path credited points twice without it); a
  payment already `Paid` answers success without granting again. A redirect caller must own the payment, and the
  submitted transaction id must be the one the gateway issued for it (Stripe: the session's `ClientReferenceId`).
  See `docs/business/payments-and-points.md`, "Who confirms a payment".
- **Smart enums (`Enumeration<TEnum,TKey>` subclasses) don't "just work" with Swagger/JSON in two
  specific spots — both silent, not compile errors.** (1) A smart-enum field in a JSON *body*-bound
  ViewModel needs an explicit `[JsonConverter(typeof(EnumerationConverter<T, byte>))]` attribute
  per property — the globally-registered `EnumerationConverterFactory` only matches the literal
  open generic `Enumeration<,>`, never a concrete subclass, so it silently never fires; every
  existing body-bound smart-enum field already carries this attribute, follow the same pattern.
  (2) A smart enum used as a bare `[FromQuery]` action parameter binds correctly at runtime (a
  dedicated `EnumerationQueryStringModelBinderProvider` handles it) but Swashbuckle documents it
  wrong — it expands the type into its internal properties (`Name`, `Value`,
  `LocalizedDisplayName`, ...) instead of one named parameter, because `EnumerationParameterFilter`
  (`src/Core/Common/Swagger/`) only rewrites the schema for *route-constrained* parameters
  (`{id:someConstraint}`), not query ones. Workaround used so far: declare the parameter as
  `string?`, parse with `.TryGetFromNameOrValue<TEnum, TKey>()` inside the action — see
  `ConnectionsController`'s `idType` parameters. (Until 2026-09-28 that helper threw
  `InvalidCastException` for a *numeric* string on any non-`int`-keyed enum, which silently broke the
  Stripe plan-switch webhook — fixed in the helper, see `EnumerationExtensionsTests`.) A *flags* smart enum
  (`FlagsEnumeration<T>`, e.g. `Role`) in a query string binds through `FlagsEnumerationQueryStringModelBinderProvider`;
  until 2026-11-09 it matched nothing (`Type.IsSubclassOf` against the open generic), so `admin/identities?Roles=...`
  was silently ignored. Use `Globals.IsSubclassOf` for any open-generic base check (`FlagsEnumerationQueryBinderTests`).
- **An *optional* `[FromQuery]` smart-enum (or any reference-typed) property on a ViewModel must be
  declared with `?`, or ASP.NET Core silently makes it required.** Nullable Reference Types are
  enabled solution-wide (`Directory.Build.props`) and `SuppressImplicitRequiredAttributeForNonNullable
  ReferenceTypes` is never set, so a non-nullable reference-typed property (e.g. `Status Status`,
  missing the `?`) is implicitly required by MVC's model validation — the request 400s (well, per
  the sharp edge below, actually `200`s with `succeeded:false` and `"The <Prop> field is required."`)
  before the action method ever runs, even though `EnumerationQueryStringModelBinder` itself
  correctly leaves the property `null` when the query key is absent. This is easy to introduce
  without noticing: the controller can have a perfectly correct `if (request.Foo is not null)` guard
  that looks like it handles "omitted", compiles fine, and is simply never reached in practice.
  Fixed 2026-08-15 in `PostContributionListRequestViewModel.Status` (was non-nullable, silently
  blocking the "no filter" case `PostsController.GetPostContributionList` was written to support) —
  its sibling contribution-list request ViewModels (`SchoolContributionListRequestViewModel` etc.)
  already used `Status?` correctly; this was an isolated miss, not a repo-wide pattern, but check any
  new optional `[FromQuery]` property against this before assuming a null-check downstream will ever
  run.

- **Points are leaderboard XP and never pay for anything.** (Since 2026-12-17; see `docs/business/leaderboard.md`.) Every
  paid feature goes through `GameService.SpendPointsAsync`, which charges the plan's quota or refuses with the reason and
  the upgrade suggestions; never add a points debit, a points price, a points top-up or a points-to-token withdraw
  back, and never let a charge without a `ContentType` through (it used to fall to a default quota). Earned XP is booked by
  `IXpService.AddAsync` on the caller's own `IUnitOfWork` (one SQL batch, so it joins the caller's transaction): a new way
  to earn goes through `TransactionService` with an earned `TransactionType` mapped in `XpRules.ForTransaction`, or calls
  `AddAsync` itself. Boards show the `@handle` of a public profile or an alias, never a real name, email, school or id, and
  rank only `LeaderboardService.Ranked` users (students only since 2026-12-18; an account with no role counts as a
  student): never put teachers, staff, bots or a name back on a public board, and use it for any new board.

- **Posts/comments are moderated by `Status` on the entity, not by `Contribution`.** (Since
  2026-09-21; see `docs/business/exams-and-content.md`, "Posts".) Anything public must filter on
  `Status = Confirmed` — use `PublishedPostSpecification` for posts and `StatusEqualsSpecification<PostComment>`
  for comments; a new public read path that forgets this leaks drafts/rejected content. `Post.Status` /
  `PostComment.Status` default to `Confirmed` in C# and in the migration on purpose (legacy rows are live),
  so a *new* row must set its status explicitly. Contribution points for post content are awarded by
  `PostService.ConfirmPostAsync`/`ConfirmPostCommentAsync`, not `ContributionService`; don't route post
  content back through `ContributionService`.

- **EF migrations run at app startup (`Host.cs`, `MigrateAsync`), so a data migration that throws crash-loops the
  whole service — nginx then answers 502.** Found 2026-09-21: `AddStatusToPostAndPostComment` called `JSON_VALUE`/
  `OPENJSON` on `Contributions.Data`, and the sandbox held a non-JSON value, so the sandbox restarted ~570 times
  until fixed. Any migration that parses free-form column data must guard it (`ISJSON`, `TRY_CAST`, `JSON_QUERY`
  before `OPENJSON`), and must be run against messy data, not just well-formed seed rows. A sized column must fit SQL
  Server's limits too: `[StringLength(n)]` on a `UnicodeString` property becomes `nvarchar(n)`, and above 4000 that is refused
  (use `UnicodeMaxString`); the build and the in-memory tests don't catch it, and `AddTutorialVideos` took production down
  this way on 2026-12-13. Also: `JSON_VALUE`
  silently returns NULL for values over 4000 characters — read long text through `OPENJSON ... WITH (nvarchar(max))`.

- **User-written HTML must go through `HtmlSanitization` (`SanitizeHtml()` / `SanitizePlainText()`) where it is saved.**
  (Since 2026-09-21; see `docs/architecture/cross-cutting-concerns.md`, "HTML sanitization".) Nothing sanitized on the way in
  before that, and the frontend renders a lot of it with `v-html`, so a script in a post body or a contact ticket ran in
  readers'/admins' browsers. The allow-list is a whitelist tuned to the editor and the exam layout: a new tag, attribute or
  CSS class the editor produces must be added to it (and to `HtmlSanitizationTests`), or it is silently stripped on save.
  Don't sanitize plain text that the frontend prints with `{{ }}` (post comments) — it would store `&amp;`.
  Images in that HTML are uploaded through `POST EditorImages` and linked, never embedded as base64 (since 2026-11-17); keep
  that endpoint add-only (no list, read-back, replace or delete) and the key server-chosen, since any signed-in user can call it.

- **Sensitive admin actions require a step-up authenticator code.** (Since 2026-10-07.) Anything that moves
  money, gives value back or weakens security (today: payout approve/reject/mark-paid, refunding a subscription payment, disabling/resetting 2FA, deleting/enabling/disabling a user, changing a
  user's roles/permissions/system claims, plan
  feature sync, usage refund, editing a user's exam review comment) takes the caller's current TOTP code in the request and calls `ITwoFactorService.VerifyCodeAsync` before acting -- a new action of
  that kind must do the same. Never turn 2FA on/off or replace the key with `UserManager.ResetAuthenticatorKeyAsync`/
  `SetTwoFactorEnabledAsync`: they rotate the security stamp, which invalidates all of that user's bearer tokens.
  See `docs/business/identity-and-access.md`, "Authenticator two-factor for admin actions".

- **A sale campaign's discount is decided by the server at checkout, never sent by the client.** (Since 2026-11-24.)
  `PurchaseSubscriptionAsync` looks up the live campaign itself (`ICampaignService.GetCheckoutCampaignAsync`); the plans list
  and upgrade suggestions use the same lookup for `campaignPrice`, so shown = charged. First payment only (Stripe `once`
  coupon), never for a plan switch, never stacked with a recovery offer (larger wins, `CampaignRules.PickDiscount`), quota
  untouched. Enabling one or changing an enabled one's terms needs the step-up code; the admin endpoint is never delegable.
  See `docs/business/campaigns.md`.

- **`CheckoutInsights` is analytics only, and most of it comes from the browser.** (Since 2026-12-29.) Never grant, charge, price or
  refuse anything from it, never let recording it fail a purchase, and never store an IP, a query string or card details beyond
  the card's country in it. An unpaid Stripe checkout's reason is read from the *charge*: once the checkout expires,
  `PaymentIntent.last_payment_error` is erased. See `docs/business/purchase-funnel.md`.

- **Every quota refund goes through `SubscriptionQuotaService.RefundQuotaAsync`, and a charge is refunded once.**
  (Since 2026-11-07.) The refund row links the charge it reverses (`SubscriptionQuotaConsumptionLog.RefundOfLogId`,
  filtered unique index) and is inserted before the credit, in one transaction with it. Don't credit `Used` back
  anywhere else, and don't move the log write after the credit: the index is what stops a double refund. The first
  admin refund endpoint had no link and could refund the same charge repeatedly. See `docs/business/subscriptions.md`,
  "Admin refund of a usage event".

- **A cookie sign-in is bound to the device by IP + User-Agent, and the IP must be `GetDeviceBindingIpAddress`.**
  Behind Cloudflare, `GetClientIpAddress` (the last `X-Forwarded-For` entry) is the edge server, which changes
  between requests; using it for the device hash rejected every cookie right after sign-in, which is why `/hangfire`
  answered 401 to signed-in admins until 2026-10-19. Don't switch `GetClientIpAddress` itself to `CF-Connecting-IP`
  as a drive-by: login history, audit and the gama-api call read it. See `docs/api/authentication.md`.

- **The email claim is not proof the caller owns that address.** Since 2026-11-18 `identities/register` needs an emailed
  code and confirms the address, but older local accounts, legacy-bridge accounts and Google sign-ins were made without that
  check, so `EmailConfirmed` can still be false on a signed-in user. Anything that grants access by matching an email (the
  customer ticket list does: `UserTicketsSpecification`) must go through `ClaimsPrincipal.ConfirmedEmail()`, which is
  null unless the `EmailConfirmed` claim is `"True"`. Never match on the raw `ClaimTypes.Email` claim. Fixed 2026-10-05,
  see `docs/business/support-and-social.md`.

- **A required smart-enum column must be set by the code that creates the row.** EF writes the converted value, so a
  smart-enum property left `null` on a new entity is inserted as `NULL` and the column's database default never applies.
  `ApplicationUser.ProfileVisibility` had no starting value, and every new Google sign-in failed to save from 2026-11-18 to
  2026-12-10 (issue #1267); it now starts as `Private` on the entity. Give a new required smart enum a starting value on the
  entity, not only in one creation path (`ApplicationUserDefaultsTests`).

- **`FilterListAsync` re-orders the query whenever the request carries a `SortFilter`.** A second `OrderBy`
  replaces the first, so a service's own `OrderBy`/`ThenBy` before the call is discarded. With no `SortFilter`
  the pre-ordered query is kept (since 2026-10-05; before that the `Id desc` default overwrote it too, which is
  why `/admin/contact-us` never showed the latest activity first). For a list whose order is a business rule,
  pass the paging through `WithoutSort` (see `TicketService`) so a client sort can't override it.

- **A teacher's invite (referral) percent is locked when they join, never re-read from settings.** (Since 2026-10-21.)
  `ReferralCommissionPercent` is what a teacher is *offered* (and emailed); `ReferralMemberships.Percent` is what they
  locked by joining, and accrual must only use that, or an admin change would break the emailed promise. The share is
  added by the `AccrueReferralCommissions` job, keyed by a unique `ContentOwnerCommissions.PaymentId`: don't add a second
  accrual in the payment code (the checkout verify runs inside a transaction scope). An invite code links an account only
  in the request that creates it, and the legacy password login takes no code from the request. Invite links use
  `?invite=`, read in the browser only, because public pages are cached by Cloudflare. See `docs/business/referrals.md`.

- **To give a non-admin one admin job, grant endpoint permissions, don't add a role.** (Since 2026-11-09.)
  `admin/identities/{userId}/permissions` stores `"Permission"` claims, one per endpoint, checked by
  `PermissionAuthorization.IsAuthorized`, and a claim only opens an endpoint marked `[DelegablePermission]` (today the
  Admin `PostsController`, `LocationsController`, `PastPapersController`, `TutorialsController`, `TopicMatchesController`, `ExamsController`, `ExamQuestionsController` and `PracticeScenariosController`). Never mark an endpoint that manages users, roles, tokens, passwords, 2FA, money or settings
  delegable: the permissions endpoint can set roles and the token endpoints sign in as anyone, so one such grant is a
  full takeover. Bearer-token sessions get them only through `IdentityService.BuildUserClaimsAsync`,
  so a new token/claims path must load them too, or grants silently do nothing (they did until 2026-11-09). The admin
  panel shows menus from `GET identities/permissions`; that is presentation only, each endpoint stays the real check.
  See `docs/business/identity-and-access.md`, "Delegated admin permissions".

- **A school membership is the user's own claim, and so is the account role it adds.** (Since 2026-11-11.) Joining a
  school as Teacher/Student/Parent adds that `Role` (`SchoolMemberService`); anyone can do it. Per-school questions read
  `SchoolMembers`, never the account role, and nothing that exposes another user's data (e.g. a parent seeing a child's
  results) may rest on `Role.Parent` or a membership alone: it needs a link the other side or an admin confirms. Only
  teachers/staff who opted in are named on a school page; students, parents and alumni are only counted. See
  `docs/business/schools-directory.md`, "School members".

- **Self marks never count.** (Since 2026-12-24.) A written exam answer the student marks themselves (`marked_by: self`) is
  added on the result only (`marks.self`, `markedPercent`); `ExamAttempt.ResultScore`, `answerStats.total.percent`/`true`
  (what XP and "beat your best" read) and the leaderboard only see what code marked (`ExamMarking`). Don't fold self marks
  into any of them: a student can give themselves full marks. Choice-only exams keep gama-api's sheet and score exactly. See
  `docs/business/exams-and-content.md`, "Written questions".

- **`WeeklyReport:Enabled` defaults to false, on purpose.** (Since 2026-11-13.) Unlike `Nudges:Enabled`, the weekly report
  email is off unless a server's own settings file turns it on, so sandbox/staging never email real users; don't flip the
  default. Admins pause it with `WeeklyReportPaused` (its own endpoint, never the general settings form). It is a plan
  feature (`FeatureCodes.WeeklyReport`): on while the subscription's plan has it now (no sync needed) or its own features hold
  it; it uses no quota, its limit is ignored, and its
  `WeeklyReportLog` row is written before sending so a rerun can't send a week twice. See `docs/business/notifications.md`,
  "Weekly report".

- **A past paper keeps its gama-api id, forever.** (Since 2026-11-15.) `PastPapers.Id` is gama-api's `tests.id`, set by the
  copy from gama-api and never generated: paper URLs, search ranking, purchases and download records depend on it.
  Never renumber, re-key or regenerate it; papers created here get ids above the highest copied one. See
  `docs/business/past-papers.md`. Paper files bought on gama-api are owned through `ContentPurchases` (`PastPaper`,
  `PaidBy = GamaApi`); `LegacyPastPaperPurchases` only holds that history and the buyers not linked yet (the daily
  `LinkPastPaperPurchases`); it is temporary (removal steps in that doc), so never read it outside that service.
  An owner's edit of a *published* paper never writes the paper or its `PastPaperFiles` (since 2026-11-25): it waits in
  `PendingDescription`/`PastPaperPendingFiles` until an admin approves it, so the website keeps the published version. Nothing
  that serves papers may read the pending rows, and storage removal of a replaced file goes through
  `NativePastPaperSource.RemoveUnusedFilesAsync` (after the save, only when no row names the key). See `docs/business/past-papers.md`.
  A paper file is addressed by its own id (`PastPaperFiles.Id`) and a role (question/word/answer/extra) everywhere in the
  API (since 2026-11-25); don't bring back gama-api's `pdf`/`word`/`answer`/`extra`+`extraId` names outside the legacy
  route, and keep ownership per role (`ContentPurchases.Variant`), never per file id, so a replaced file stays owned.

- **Paid files live in the private bucket, never the public one.** (Since 2026-11-15.) A `ContainerType` with
  `IsPrivate()` (today `PastPaper`) is stored in `FileProvider:AmazonS3:PrivateBucketName`, gets no `GetStaticFileUrl`
  (permanent CDN link) and only a short signed link from `GetFileUrlAsync`, given after the access check and charge. Don't
  add a fallback to the public bucket when the private one isn't set: failing is the point. The private bucket is for every
  private file, not only papers: a new paid file kind gets its own container declared `isPrivate: true`, never a public one. See `docs/architecture/cross-cutting-concerns.md`, "File storage".

- **Deleting an account is confirmed by an emailed code, never by a password.** (Since 2026-11-17.)
  `profiles/delete-code` emails the code, `DELETE profiles` checks it with `AccountDeletionCode` against the caller's
  own `User.UserId()`. Don't bring back a username/password body: it checked *some* account's password and then
  deleted the caller's, and Google users have no password. Recover needs only the session. See
  `docs/business/identity-and-access.md`, "Account deletion".

- **The contact-us AI gets account findings, never account data or personal details.** (Since 2026-11-19.)
  `TicketCustomerSnapshotService` checks the customer's subscriptions, payments and quota in code; the model gets only
  each finding's plain `Text` (no ids, amounts, names or emails), only in Generate, and the ids go to the admin as `notes`.
  The customer's name and email are not in the prompt either: the server writes the greeting. Don't add raw rows, ids or
  personal fields to the prompt, and don't let the model query data itself. See `docs/business/support-and-social.md`.

- **The save hook does not stamp `LastModifyDate` on most entities.** `IdentityEntityContext.PrepareShadowProperties`
  checks `IVersionableEntity<TUser, TKey, TKey>`, but entities such as `Post` and `School` are
  `VersionableEntity<ApplicationUser, long, long?>` (nullable modify-user key), so the check never matches, and even
  when it does it only fills an empty date (`!LastModifyDate.HasValue`), never a later edit. Code that relies on
  `LastModifyDate` sets it explicitly (school activity updates, post confirm/reject/feature, and since 2026-11-09 the
  post edit in `ManagePostAsync`). Fixing the hook changes every entity's `LastModifyDate` at once, so it needs its
  own review; until then, set it where you need it.

- **gama-api is gone, and so is every path to it.** (Since 2026-12-01; see `docs/architecture/legacy-migration.md`.)
  It was shut down on 2026-11-26; the migration switch (`IMigrationRouter`, `Migration:Routes`), `CoreProvider`, the
  gama-api database reader and its copy jobs were removed. Services call their source (`IPastPaperSource`,
  `IExamSource`, `ITutorialSource`, `ITaxonomySource`) directly. Never add code that calls gama-api, reads its database
  or "keeps in sync" with it; data copied from it is owned here. `CoreId`/`CoreOwnerId` mean nothing for ownership
  (that is `OwnerUserId`): never match, index or backfill on them in new code.

- **Content's curriculum keys are written by the database context, from the save's input.** (Since 2026-12-02; input since
  2026-12-03.) A save of a paper, tutorial, exam or question gives its place as the API's old ids in `PlaceInput` (board,
  grade, subject, and a paper's type and variant or an exam's type; the whole place, a missing field is cleared), its topics
  in `TopicsInput`, an extra file's type in `TypeInput`; none is stored. `CurriculumKeys` (Infrastructure, called from
  `ApplicationDBContext.SaveChanges`) turns them into the `Curriculum*Id` keys and `CurriculumContentTopics` (a row given
  only an input is placed too). Don't set the curriculum keys by hand, and don't bring back a background linking job (the
  old one left thousands of keys stale). The keys are foreign keys: deleting a curriculum row content uses fails, and the
  curriculum admin answers `inUse`. Old ids live only at the API edge: requests are translated by `CurriculumLinking`,
  answers by `CurriculumLegacyIds`, saves by the input above; the old lookup tables and `Core*` columns were dropped on
  2026-12-03 (backups in `Backup_*_20261203`), so never add a column or table that stores old ids again. A curriculum row
  made here gets its old id on save from the `CurriculumLegacyIds` sequence (`CurriculumLegacyIdAssigner`): never pick or
  reuse one by hand, a reused id points old links and tags at the wrong item. See `docs/business/curriculum.md`, "The write
  switch".

- **Linked lists read `CurriculumContentPlacements`, never the links per request.** (Since 2026-12-04.) What exact topic
  links bring into a list is stored, kept by the save hook (`CurriculumPlacements`, after `CurriculumKeys`) and repaired by
  the daily `SyncCurriculumPlacements` job; a list is its own rows `UNION ALL` the linked ones (`CurriculumLinking.LinkAsync`).
  Don't go back to resolving links into id lists and `OR`ed `EXISTS` in a list query: that took 75 s per count on production.
  Write links and content topics through the context: one written with raw SQL or `ExecuteUpdate` is missing from lists
  until the nightly job. See `docs/business/curriculum.md`, "Linked lists".

- **The practice game checks answers on the server, and its theme ids are permanent.** (Since 2026-12-07; see
  `docs/business/practice-game.md`.) A round's questions never carry `TrueAnswer`/`AnswerFull`; the client sends only a
  choice and seconds, never XP or a score, and each question is answered once per round (unique index). Game XP is not
  points: never let it be spent or bought. `PracticeRules.Themes` ids are what a theme purchase records
  (`ContentPurchases.ContentId`): never renumber or reuse one. The reminder email is opt-in per player and
  `PracticeReminders:Enabled` defaults to false, like `WeeklyReport:Enabled`; don't flip that default.

## Living documentation — this is a hard requirement, not a suggestion

Documentation under `docs/`, plus `README.md`, `PROJECT_SNAPSHOT.md`, and this file, is part of
the source code. Any change that affects architecture, database structure, APIs, business rules,
infrastructure, deployment, workflows, project structure, or development conventions **must**
update the relevant documentation file(s) in the same change.

Before considering any task complete, explicitly check:

- Does this change affect **architecture**? → update `docs/architecture/`.
- Does this change affect **database structure**? → update `docs/database/`.
- Does this change affect **APIs**? → update `docs/api/`.
- Does this change affect **business rules**? → update `docs/business/`.
- Does this change affect **deployment or configuration**? → update `docs/deployment/`.
- Does this change affect **developer onboarding**? → update `docs/development/`.

If yes to any of the above:
- Update the corresponding documentation file(s) — don't just note it, actually edit them.
- Update [`PROJECT_SNAPSHOT.md`](PROJECT_SNAPSHOT.md) if the current state of the system changed
  significantly (new major feature, resolved/introduced known risk, changed architecture decision).
- Keep [`README.md`](README.md) accurate (tech stack, structure, getting-started steps).
- Keep this file (`CLAUDE.md`) synchronized if the change alters a convention or sharp edge listed
  above.

## Task completion rule

A task is **not** complete until:

1. Code changes are finished.
2. Tests pass, when applicable (see `docs/development/testing.md` for the current, limited state
   of the test suite — don't claim coverage that doesn't exist).
3. Relevant documentation has been reviewed and updated per the checklist above.

If you skip a documentation update because you judged it unaffected, that judgment should be
correct — re-read the checklist before saying a task is done, not after.

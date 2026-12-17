# Notifications

## Nudge system

Business logic: `src/Application/Service/NudgeService.cs`, contract:
`src/Application/Interface/INudgeService.cs`. Entities: `src/Domain/Entity/NudgeTemplate.cs`,
`src/Domain/Entity/UserNudgeLog.cs`. Smart enum: `src/Domain/Enumeration/NudgeType.cs`. Admin CRUD:
`src/Presentation/Api/Areas/Admin/Controllers/NudgesController.cs` (`api/v1/admin/nudges`).

A **proactive, scheduled** email nudge system — "you haven't done X yet, here's a reminder" —
evaluated twice a day, 12h apart, by one Hangfire `RecurringJob` (`EvaluateAndSendNudges`,
`Startup.cs`, raw cron `"0 1,13 * * *"` — `01:00`/`13:00 UTC` — rather than the `Cron.Daily(hour,
minute)` helper, which only takes one hour/minute pair; increased from once daily 2026-09-15 to
raise the daily send ceiling and clear a large eligible backlog faster — see
`Nudges:MaxSendsPerRun` below, which applies per run, so two runs roughly double the daily
throughput), not triggered by a single user action. Running twice within the same calendar day is
safe: a user nudged in the first run has their `UserNudgeLog.LastSentDate` set to "now", which
excludes them from the second run's own `MinDaysBetweenAnyNudge` (7 days) check - no double-send
risk. First use case: profile-completion
prompts (added 2026-09-02). Deliberately designed to be reused for future, unrelated invite types
(e.g. "invite a teacher to create an exam") without re-architecting — adding a new nudge means
adding a `NudgeType` value, its eligibility check (`NudgeService.ApplyEligibilityFilter`), and its
`NudgeTemplate` row (admin-editable, no deploy needed for that part).

### Environment kill switch, `Nudges:Enabled` (added 2026-09-05)

Requested to keep this job from ever sending real emails to real users from a non-production
environment (sandbox/staging) during testing/QA - before this, the daily job ran identically
everywhere the app was deployed, with no way to turn it off for one environment without either a
code change or disabling the whole Hangfire job registration (which would also silence every
other daily job registered alongside it in `Startup.cs`).

`EvaluateAndSendNudgesAsync` now reads `configuration.Value.GetValue("Nudges:Enabled",
defaultValue: true)` as its very first step and returns `Succeeded` immediately (not an error) if
`false` — a plain `appsettings.json` boolean, same `IConfiguration`-read-at-point-of-use pattern
`SubscriptionService.PurchaseSubscriptionAsync` already uses for
`Subscription:RegionalPricingEnabled`, **not** `IApplicationSettingsService` (that's the separate,
DB-backed, admin-editable dynamic settings mechanism — unrelated to this static, per-environment
flag). Defaults to `true` when the key is missing entirely, so this is opt-out, not opt-in: an
environment with no explicit override (the checked-in `appsettings.json` sets it to `true`)
behaves exactly as before this flag existed.

**The checked-in `appsettings.json` sets `Nudges:Enabled: true`** (production's behavior,
unchanged). Turning it off for a given environment is an ops step outside version control - set
`"Nudges": { "Enabled": false }` in that environment's own deployed `appsettings.{Environment}.json`
(e.g. sandbox/staging's, which lives only on that server, never committed - see `CLAUDE.md`'s
"never add a new real secret to any tracked file" sharp edge; this isn't a secret, but the
per-environment override file it would live in is the same kind of server-only file).

### Deliberately separate from `ApplicationSettingsDto`'s email templates

`ApplicationSettingsDto` already holds ~19 flat string properties for **reactive/transactional**
emails (ticket confirmations, contribution confirmations, subscription lifecycle,
account-deletion) — each fires once, immediately, off one specific action. The nudge system is a
genuinely different kind of thing: a real entity (`NudgeTemplate`), evaluated on a recurring
schedule, that can resend up to a cap. Forcing both into one shape would either bloat the simple 19
with unused cooldown/CTA fields, or bloat the nudge system with concepts it doesn't need. **Do not
merge these two systems** — this was discussed and deliberately rejected; see git history
(2026-09-02) if revisiting.

### Schema

- **`NudgeTemplate`** (`NudgeTemplates` table, admin-managed via `NudgesController`): `Id`,
  `NudgeType` (unique), `Subject`, `Body` (placeholders `[RECEIVER_NAME]`, `[CTA_URL]`),
  `CtaLabel`, `CtaUrl`, `IsActive`, `CreationDate`. Turning `IsActive` off stops that nudge type
  entirely (skipped by `EvaluateAndSendNudgesAsync`) without a deploy.
  - **`[RECEIVER_NAME]` falls back to "there" when the user has neither `FirstName` nor
    `LastName`** (fixed 2026-09-15, live-reported: a real send rendered as "Hi ,"). Both columns
    are plain nullable - never guaranteed to be set (OAuth signup without a name scope, the legacy
    gama-api bridge, ...), and `NameMissing` is itself a separate nudge type, so a user can
    genuinely still have neither when e.g. the `RoleMissing` nudge sends. Applies uniformly to
    every `NudgeType`'s template - the substitution is one shared step in `EvaluateAndSendNudgesAsync`'s
    send loop, not per-template code.
- **`UserNudgeLog`** (`UserNudgeLogs` table, internal — no CRUD endpoint): `Id`, `UserId`,
  `NudgeType`, `LastSentDate`, `SendCount`. Unique on `(UserId, NudgeType)`. This is what makes
  repeated runs safe.

### `NudgeType` values (first batch, profile-completion)

`RoleMissing`, `AvatarMissing`, `NameMissing`, `BioMissing`, `SkillsMissing`, `ExperienceMissing`. (A seventh
type, `CheckoutAbandoned`, is not a profile field and has its own section below, "Checkout recovery".)

Deliberately **not** included in this batch: a school-photo nudge. Every type above is "one profile
field, set or not" — a clean completion state. School-photo contribution is "contribute to *any*
school," not a single yes/no state on the user's own profile, so it doesn't have a natural
"missing" trigger or a single CTA URL the way the others do. Left for a later, separate nudge type
once a genuine trigger shape for it (e.g. zero `SchoolImage` contributions after N days) is
designed - not scoped in this pass.

Eligibility per type (`NudgeService.ApplyEligibilityFilter`) deliberately matches the same
underlying signals `UserRateLevel.Calculate` and `IdentityService.BuildDashboardProfileCompletionAsync`
already use (`docs/business/identity-and-access.md`, "User dashboard") — including the same
length thresholds (bio > 49 chars, etc.) — so a field counted "complete" on the dashboard is never
still nudged for here, and vice versa:

| NudgeType | Condition |
|---|---|
| `RoleMissing` | `ApplicationUser.Group == null` |
| `AvatarMissing` | `AvatarId` empty |
| `NameMissing` | `FirstName` or `LastName` empty |
| `BioMissing` | `Biography` empty or ≤ 49 chars |
| `SkillsMissing` | `Skills` empty |
| `ExperienceMissing` | zero `Experience` rows |

### Candidate pool and `AllNudgesCompletedAt`

Before evaluating any `NudgeType`, `EvaluateAndSendNudgesAsync` builds one candidate pool:
`RegistrationDate` at least **7 days** ago, a non-null `Email`, `AllNudgesCompletedAt == null`, and
`NudgesOptedOutAt == null` (see "Unsubscribing" below). **Added 2026-09-02, before this ever ran
against real data**: without the `AllNudgesCompletedAt` filter, every run would re-scan the *entire*
eligible user population against all six per-field text-column conditions, forever — including
users who completed their profile years ago and will never match again. `ApplicationUser
.AllNudgesCompletedAt` is a one-way latch: the first time a user has zero remaining gaps across
every currently-defined `NudgeType`, it's set, and the candidate-pool query excludes them via one
indexed null-check from then on, without ever re-deriving completeness from the live columns again.

**Deliberately not self-correcting**: if a field this depends on is ever cleared again after being
set (an admin edit, a future data migration, a `NudgeType` being re-enabled after a user was
already latched while it was disabled), this column does not detect that — the user simply stops
being evaluated for anything, permanently. Accepted deliberately: a cheap fix for a real, growing
cost (this app has ~30k production users as of 2026-09-02), not worth automatic re-detection for how
rare that case is. Distinct from the dashboard's own, always-freshly-computed completeness
(`IdentityService.BuildDashboardProfileCompletionAsync`, `docs/business/identity-and-access.md`) —
that one includes `CurrentStatusSentence` (no `NudgeType` covers it) and excludes `Group` (which
`RoleMissing` does cover); the two are related concepts, not the same signal, and the dashboard
never reads this column.

### Eligibility, cooldown, and send cap

`NudgeService.EvaluateAndSendNudgesAsync` iterates `NudgeType`s in a fixed order (`AllNudgeTypes` —
`RoleMissing, NameMissing, AvatarMissing, BioMissing, SkillsMissing, ExperienceMissing`), acting as
an implicit priority when a user qualifies for more than one. The order also decides which types get sent at
all: once the run's send cap (point 4) is reached, later types send nothing that run. Until 2026-11-07
`NameMissing` came after `AvatarMissing` and had never been sent to anyone on production, because `RoleMissing`
and `AvatarMissing` always used up the cap. It moved up then, because a teacher with no name is left out of the
public teacher directory (`docs/business/support-and-social.md`). For each type with an `Active`
`NudgeTemplate`:

1. Within the candidate pool above, checks the type's own condition (table above) — re-checked on
   every run, so a user who resolves the condition between runs (e.g. sets their avatar) is simply
   no longer selected and never gets nudged for it again. This check always runs for every enabled
   type, every run, regardless of the send cap below (point 4) — skipping it once the cap is hit
   would let a user whose only remaining gap is a type this run never got to wrongly get latched as
   `AllNudgesCompletedAt`.
2. Excludes anyone with a `UserNudgeLog` row for that specific `(UserId, NudgeType)` where
   `SendCount >= 3` (max sends of that exact type, ever) or `LastSentDate` is within the last
   **14 days** (same-type resend cooldown).
3. **Excludes anyone nudged at all (any `NudgeType`) within the last 7 days** —
   `MinDaysBetweenAnyNudge`, checked globally, not per type. **Bug fixed 2026-09-02, found live in
   sandbox**: without this, a user eligible for several `NudgeType`s at once (a long-registered
   account that never completed *any* profile field — exactly the oldest accounts, since they've
   had the most time to accumulate missing fields without ever filling one in) got one email per
   type, all in the same run — read as spam. The exclusion set starts from `UserNudgeLog`'s most
   recent send per user across every type, then grows live as sends happen within the same run —
   so it also naturally caps a single run to at most one send per user (a second send 0 days later
   would violate the same 7-day floor), with no separate "already sent this run" mechanism needed.
   Whichever type a user doesn't get nudged for today waits for a later run, still subject to its
   own per-type cooldown/cap (point 2) once it does fire.
4. **`Nudges:MaxSendsPerRun` (config, default 100 — `DefaultMaxSendsPerRun` in code)** — a hard cap
   on total emails actually sent in one run, across every `NudgeType` combined. Same
   `IConfiguration`-read-at-point-of-use pattern as `Nudges:Enabled` (moved from a plain `const` to
   a config key 2026-09-15, so it can be tuned per environment - e.g. after the job started running
   twice a day, below - without a deploy). **Added 2026-09-02, before first production run**: with
   ~30k existing users, a first run (or any run with a large backlog) could otherwise try to send
   thousands of emails in one job execution. Reuses the same number `ResendEmailProvider` already
   chunks recipient lists at (`Chunk(100)`, Resend's own per-call limit) for consistency, though the
   mechanism differs — each nudge send is already its own single-recipient call, so this bounds the
   *count* of sequential calls a run makes, not a batch size. Once hit, the run stops sending
   entirely for the rest of that run (point 1's completeness check keeps running regardless, see
   above); anyone not reached is picked up on a later run, since none of their state
   (`UserNudgeLog`, `AllNudgesCompletedAt`) changes until they're actually sent to.
5. Sends via `IEmailService.SendEmailAsync` (body always gets an unsubscribe footer appended, see
   below — not dependent on the template author remembering a placeholder), then upserts the
   `UserNudgeLog` row (`SendCount++`, `LastSentDate = now`). Sent `From = EmailService
   .GetNoReplyEmail()` (`Gamatrain <noreply@gamatrain.com>`) — explicitly set, same convention as
   `SubscriptionService`/`IdentityService`'s other automated/system emails. **Fixed 2026-09-03**:
   originally left unset, which made `EmailService.SendEmailAsync` fall back to
   `GetSupportEmail()` — an automated, cyclical, up-to-3-times-per-type email arriving from the
   support inbox reads as a person emailing you, and any reply lands in the support queue with
   nothing there set up to handle it.

Net effect: a user missing every profile field gets nudged about **one field at a time**, at most
once every 7 days, cycling through `RoleMissing → AvatarMissing → … → ExperienceMissing` one per
run — never a burst of several emails in one night, and never more than 100 emails total leave this
app in one run regardless of how large the backlog is.

Never fails the whole run for one bad email/user - `NudgeService`'s own outer `try/catch` covers
the method as a whole (matching the "never throw to the caller" convention), so a single failure
during evaluation surfaces as a `Failed` `ResultData` from the job rather than crashing Hangfire;
per-user send failures are not currently individually isolated (a future hardening item, not done
in this first pass - `UpdateOrphanUsersAsync`'s per-user isolation, see
`PROJECT_SNAPSHOT.md`'s 2026-08-22 entry, is the pattern to follow if this needs it later).

### Unsubscribing

Two paths, both landing on `ApplicationUser.NudgesOptedOutAt` (null = subscribed; set = opted out).
Unlike `AllNudgesCompletedAt`, this one is meant to be reversible.

- **`GET api/v1/nudges/unsubscribe?userId=&token=`** (`NudgesController`, anonymous) — the link every
  nudge email carries, appended to the body by `NudgeService.BuildUnsubscribeFooter` regardless of
  what the admin wrote in the template (never relies on a `[UNSUBSCRIBE_URL]`-style placeholder
  being remembered). No login required — the token itself is the credential, since a viewer clicking
  a link from their inbox isn't expected to also be signed in. The token is minted with
  `IDataProtectionProvider.CreateProtector("NudgeUnsubscribe").Protect(userId)` and verified the same
  way on click — deliberately **not** Identity's `UserManager` token provider
  (`ApiDataProtectorTokenProviderOptions.TokenLifespan`, 10 days by default, is one setting shared by
  every purpose that provider mints for — wrong for a link that must still work whenever an unread
  email finally gets opened, weeks later). This token never expires by design. `CtaUrl`-style base:
  `Notifications:UnsubscribeBaseUrl` config (`https://gamatrain.com/unsubscribe`) — the frontend page
  at that route (not yet built) is expected to call this endpoint and show a confirmation; the
  backend endpoint itself works today independent of that.
- **`PUT api/v1/nudges/subscription?subscribed={bool}`** (`NudgesController`, `[Permission(policy:
  null)]`) — authenticated toggle for the caller's own subscription. The counterpart the one-way
  email link can't offer: a logged-in user opting back in (`subscribed=true` clears
  `NudgesOptedOutAt`).

Opted-out users are excluded from the candidate pool entirely (same as `AllNudgesCompletedAt`) — no
`NudgeType` is ever evaluated for them until they resubscribe.

### Checkout recovery (`CheckoutAbandoned`, added 2026-10-19)

**Held during a sale campaign (since 2026-11-24):** while a live campaign gives at least the recovery percent, this pass
sends nothing; checkouts left in the campaign's last 3 days get their email after it ends. See `docs/business/campaigns.md`.

A seventh `NudgeType`, and the first that isn't a profile field: an email to a user whose **first subscription
checkout expired unpaid**, with a one-time **first-payment discount**. It reuses the nudge machinery (admin-editable
`NudgeTemplate`, `UserNudgeLog`, the unsubscribe footer and `NudgesOptedOutAt`, `Nudges:Enabled`,
`Nudges:MaxSendsPerRun`) but has its own pass, `NudgeService.SendCheckoutRecoveryNudgesAsync`, run **first** in
`EvaluateAndSendNudgesAsync`. It deliberately does not use the profile candidate pool: registration age and the
`AllNudgesCompletedAt` latch have nothing to do with abandoning a checkout. It is not in `AllNudgeTypes`, so it never
affects the latch either.

**Who gets one.** A `Payment` with `Status = Failed`, `Kind = NewSubscription`, `Gateway = Stripe`, a `TransactionId`
(the Stripe session was really opened; a payment that failed before reaching Stripe is our error, not the customer
leaving) and `CreationDate` within the last **3 days** (so the first run after deploy doesn't mail everyone who ever left
a checkout). The payment turns `Failed` when Stripe's `checkout.session.expired` arrives, about 24 hours after the
checkout opened (see `docs/business/payments-and-points.md`, "Who confirms a payment"). Skipped when the user:

- has an `Active` subscription, or **any** `Paid` `NewSubscription` payment, ever (the offer is for a first payment only,
  so this is also what stops the emails once they buy from the site instead),
- has a newer checkout still `Pending` (they are mid-checkout; re-evaluated on a later run),
- has no email or opted out (`NudgesOptedOutAt`),
- was already sent this nudge twice, or once in the last **30 days** (`UserNudgeLog`, own constants
  `CheckoutRecoveryMaxSendCount`/`CheckoutRecoveryCooldownDays`), or
- the abandoned plan was deactivated, or the payment already has an offer (unique `AbandonedPaymentId`).

A user who clicked Pay several times is **one** candidate: they get one email, for their latest abandoned checkout.
Whoever gets a recovery email is excluded from the profile nudges in the same run, and their `UserNudgeLog` row then
holds them off for `MinDaysBetweenAnyNudge` like any other nudge. A profile nudge sent earlier does **not** delay a
recovery email: its offer is time-sensitive.

**The offer.** Each send records a `CheckoutRecoveryOffer` (`SubscriptionService.CreateCheckoutRecoveryOfferAsync`):
the user, the abandoned payment, its plan and billing interval, the discount and an expiry, both taken from admin
settings at send time (`CheckoutRecoveryDiscountPercent`, default 20, clamped 1-90; `CheckoutRecoveryOfferDays`,
default 7, clamped 1-30; `CheckoutRecoveryPricing`). The percent is stored on the offer, so changing the setting
later never changes what an email already promised. The link is the template's `CtaUrl` (the frontend `/offer` page)
plus `?token=`, a Data Protection token of the offer id (purpose `CheckoutRecoveryOffer`, no time limit in the token
itself; the offer's `ExpirationDate` decides, so the page can say "expired" instead of "invalid").

**Template placeholders** (subject and body): `[RECEIVER_NAME]`, `[PLAN_TITLE]`, `[DISCOUNT]` (the number, write the
`%` yourself), `[EXPIRY_DATE]` (e.g. "October 26, 2026") and `[CTA_URL]` (the per-user offer link). The
`AddCheckoutRecoveryOffer` migration seeds the template **inactive**: it sends discounts to real customers, so an admin
turns it on (admin "Nudge email" page, or `PUT api/v1/admin/nudges/templates/{id}` with `IsActive = true`) after checking the wording and the discount.

**Redeeming.** The `/offer` page requires sign-in and calls `POST subscriptions/checkout-offers/details` (what to show)
and `POST subscriptions/checkout-offers/redeem` (see `docs/api/endpoints.md`). Both refuse someone else's offer and a
bad token alike (`CheckoutRecoveryOfferNotFound`), an expired one (`CheckoutRecoveryOfferExpired`), and an offer whose
user has subscribed since (`CheckoutRecoveryOfferNotAvailable`). Redeem opens a new Stripe checkout for the offer's
plan and interval with the coupon already applied, so Stripe's page shows the discounted price and the customer types
nothing; each click opens a fresh checkout (the offer's `PaymentId` points at the latest). How the discount is charged
and recorded: `docs/business/subscriptions.md`, "Checkout recovery discount".

### Exam review reminder (`ExamReview`, added 2026-11-23)

One email asking a participant to review an exam they finished, linking to the exam page's reviews (`#reviews`).

- **When.** Finishing an exam (`GameService.EndExamAsync`, on success) schedules one job 30 minutes later
  (`IJobScheduler` → `INudgeService.SendExamReviewNudgeAsync(userId, examId)`): time to see the result first. Nothing
  polls; one finished exam is one scheduled check.
- **Who gets it.** The job sends nothing if, by then, the user reviewed that exam, skipped the review step before its result
  (since 2026-12-13, see `docs/business/exams-and-content.md`, "Review step before the result"), already got a reminder for it, got one
  for another exam in the last day (several exams in a day give one email; the others are not reminded later), opted
  out of nudges (`NudgesOptedOutAt`), has no email, or the exam is no longer public (status 1, 5 or 7). Off everywhere
  with `Nudges:Enabled` or the template's `IsActive`.
- **Once per exam.** `ExamReviewReminders` holds one row per user and exam (unique), written before the email goes, so a
  job that runs twice sends once. It is not a `UserNudgeLog` row: that log is one row per user and type, and this one is
  per exam.
- **Template.** Seeded active by `AddExamReviewReminders`. Placeholders: `[RECEIVER_NAME]` (first name, or "there"),
  `[EXAM_TITLE]`, `[CTA_URL]` in the subject and body; `[EXAM_ID]` and `[EXAM_SLUG]` in its `CtaUrl`
  (`https://gamatrain.com/exam/[EXAM_ID]/[EXAM_SLUG]#reviews`). The body's values are HTML-encoded. The unsubscribe link
  is added as on every nudge.

### Admin endpoints (`api/v1/admin/nudges`, `[Permission(Roles = [nameof(Role.Admin)])]`)

| Verb | Route | Purpose |
|---|---|---|
| GET | `templates` | List all `NudgeTemplate`s (paged) |
| GET | `templates/{id}` | Get one |
| POST | `templates` | Create |
| PUT | `templates/{id}` | Update (partial - only non-null fields overwrite) |
| DELETE | `templates/{id}` | Remove |

### Seed data

The `AddNudgeSystem` migration seeds the 6 profile `NudgeType`s with a default, `Active` template pointing
at `https://gamatrain.com/user/type` (role) or `https://gamatrain.com/user/profile` (the other
five) - the feature works immediately after deploy without requiring manual admin setup first, but
every seeded template's copy/links can be edited or deactivated via the CRUD endpoints above like
any other row. The `CheckoutAbandoned` template is seeded later and inactive, see "Checkout recovery" above; the
`ExamReview` one later still and active, see "Exam review reminder". Admins
edit them on the frontend's admin "Nudge email" page (`/admin/nudge-email`), which calls these endpoints. Its type
list is hard-coded (`NudgeType` in the frontend), so a new `NudgeType` must be added there too.

## Practice reminder (2026-12-07)

The practice game's evening email (streak at risk / daily goal / come back) is opt-in per player, off unless
`PracticeReminders:Enabled`, paused by admins with `PracticeRemindersPaused`, sent once a day at 18:00 in the player's
time zone with a log row written before sending, and carries its own stop link (`type=practice-reminder`). It is
separate from nudges and the weekly report. Detail: `docs/business/practice-game.md`, "Reminder email".

## Weekly report (2026-11-13)

Business logic: `src/Application/Service/WeeklyReportService.cs`, with its rules in `WeeklyReportRules.cs` and the email in
`WeeklyReportEmailBuilder.cs` (both pure, tested in `WeeklyReportTests`). Entity: `WeeklyReportLog`; opt-out column
`ApplicationUser.WeeklyReportOptedOutAt`. Endpoints: `weeklyreports/settings`, `weeklyreports/unsubscribe` and the admin
`admin/weeklyreports/preview` (`docs/api/endpoints.md`).

**A plan feature.** The report is `FeatureCodes.WeeklyReport`, a `Features` row like `ExamDownload` (seeded by the
`AddWeeklyReport` migration). Only users whose plan includes it get the report. No plan has it on deploy.

**On the plan means on: no feature sync needed.** A user gets the report while their active subscription's plan has the
feature now (for the subscription's billing interval), or the subscription already has it in its own features (its quota
buckets, e.g. after a sync). The report has no quota to copy, so reading the live plan is safe, and it saves admins
from pressing "Apply to current subscribers" for it. So:

- **Adding** it to a plan reaches everyone on that plan from the next Monday run.
- **Removing** it from a plan stops it for subscribers who had it only from the plan. A subscriber whose own features
  already hold it (synced earlier) keeps it, like any synced feature, until they change plan or the subscription ends.
- **Stopping it for everyone now** is the admin switch below, not a plan edit.

The plan's feature is per billing interval: add it to every interval that should get it.

**Off unless configured, and an admin can pause it.** Two switches, both must allow it:

- `WeeklyReport:Enabled` (server config) decides whether this environment may send at all. It defaults to **false** in
  code and in the tracked `appsettings.json`; only production's own server file turns it on.
- `WeeklyReportPaused` (an admin setting, stored with the other application settings) pauses it for everyone without a
  deploy, from the admin Weekly Report page (`PUT admin/weeklyreports/status?paused=`). It is written only by that endpoint,
  through `IApplicationSettingsService.SetSettingAsync` (one key, clears the settings cache), and is not part of the
  general settings form, whose save rewrites every value it sends; the job reads it straight from the database, so a
  stale settings cache can't let a paused report out. Unset means running.

The server switch defaulting to off is the opposite of `Nudges:Enabled` on purpose: a forgotten override on
sandbox must not email real users. For QA on sandbox, turn it on with `WeeklyReport:TestRecipients` (user ids): the job
then only considers those users. The admin preview works regardless of the switch and sends nothing.

**When and which week.** Hangfire job `SendWeeklyReports`, every hour of Monday from 06:00 UTC (`0 6-23 * * 1`). Each run
handles the last full week (Monday 00:00 to Monday 00:00 UTC) for up to `WeeklyReport:MaxSendsPerRun` users (default 500),
and the next run carries on. Candidates: enabled users with an email address, not opted out, whose active, unexpired
subscription includes `WeeklyReport` (see above), and who have no `WeeklyReportLog` row for that week.

**No "email confirmed" requirement** (since 2026-11-15). Accounts made through the gama-api sign-in (almost every account)
were verified by gama-api's own OTP at sign-up but never get `EmailConfirmed` in this backend, and the frontend has no way to
confirm an address, so requiring it skipped nearly every subscriber. The report only goes to paying subscribers of a plan
that includes it, and every email can be stopped with one click. (The public `identities/register` endpoint does leave an
unproven address; the report doesn't gate on it, the same trade-off as above.)

**What each user gets** (one row per user and week, unique `(UserId, WeekStart)`, written *before* the email goes out, so
a rerun or a second instance can't send the same week twice):

- **Report** when the week had activity: practice answers, finished exams, posts read or podcasts played, plan usage,
  contributions, or (teachers) downloads of their papers, sign-ups with their invite link, published posts, readers of their
  posts, plans bought by people they invited.
- **Reminder** after a week with no activity, when the plan still has something left to use and no reminder went
  in the last 4 weeks: a short challenge email (students: a 10-question practice goal; teachers: upload one paper) with
  what is still waiting in the plan.
- **Skipped** otherwise; recorded so the week's later runs don't evaluate the user again.

A failed send deletes the row, so the next run retries that user; one user's failure never stops
the run.

**What the report shows** (built only from data this backend stores):
practice questions answered and correct (`TestSubmission`) and the streak at the end of the week (`ProfileProgressRules`);
XP earned (the week's `LeaderboardWeeks` row, since 2026-12-17; before, non-debit `Transaction`s), and **"Your place"**
(since 2026-12-17): the final place in the weekly group and the badge zone, the week against the week before, a best week
ever, the level and the badges earned that week (from Monday 06:00 UTC to the next, so a badge the Monday close job gives
lands in the report of the week it was won); only the user's own numbers, nobody else in the group is named (see
`docs/business/leaderboard.md`). The job records badges the user has reached before building each report; the preview
doesn't. Then the plan with each quota bucket's use (the report's own entry left out) and what
was used this week (consumption log events, refunds netted out, counted as events, not amounts, since downloads charge
their price); the user's contributions submitted this week by kind and outcome (draft and in review read "waiting for a
check"); their school (profile school, else the latest membership) with its public rating against the average of the
city's rated schools (only with at least 3 rated) and this week's new reviews, photos and members — never the internal
ranking; the online exams finished this week (since 2026-11-18 from `ExamAttempts`, where every result is kept, also
gama-api's copied ones: finished attempts by the user or their gama-api id, dated by when they started, with the exam's
title, the score and the time taken (the countdown's, `TimeSpentSeconds`, when the submit recorded it, else the
wall-clock one), at most 5 listed, the best score as a badge; until then from `ExamSubmission`, which
only has exams whose points were recorded); posts read, podcasts played and heard
to the end (`UserActivity`, different posts each); and for teachers, downloads of their papers (download commissions),
sign-ups with their invite link, posts published, **readers of their posts** (different signed-in users who read any of
them, the teacher left out), **plans bought by people they invited** (referral commissions, a count) and, since
2026-11-18, **people who took their exams** (different people, the teacher left out, who finished one of the teacher's
exams this week; "Took your exams"). **No money amount is ever put in the email**: teachers get a link to their earnings page. A user with no school
gets an "add your school" line in their first 3 reports only. All text from data is HTML-encoded.

**How it reads** (`WeeklyReportRules`, `WeeklyReportEmailBuilder`):

- **Subjects lead with the week's strongest real number and an emoji badge**, e.g. "🔥 5-day streak! 42 questions this
  week", "📈 Your papers were downloaded 18 times this week", "⭐ You earned 1,250 XP this week". The reminder's subject
  is a nudge back ("🎯 Ready for a comeback? Start a new streak today"; teachers: "📄 Students are looking for papers").
  Every email also carries a hidden preview line (preheader) that inboxes show after the subject.
- **Subject order** (2026-11-15; leaderboard news since 2026-12-17): a teacher's paper downloads (with their post readers
  when any), then a group win ("🥇 You won your Nova group this week!") or the badge zone ("🏅 Top 3 in your Nova group this
  week!"), a best week ever ("📈 Your best week ever: 1,250 XP"), then the best exam score
  ("📝 You scored 85% on Algebra. Beat it next week?"), a teacher's post readers, the practice streak or score, plans bought
  by people a teacher invited, a new badge, XP, articles read, approved contributions. The headline follows the same news. The preview line sums up the rest ("2 exams,
  3 articles and a 5-day streak this week."; a teacher's invite purchases first).
- **Only what happened**: tiles that would show 0 are left out (the practice tiles, a teacher's tiles, the reading tiles), and
  a teacher who published no post that week gets "write a post" as next week's challenge (with their readers count when any).
- **Never a renewal or end date** in the subject or body: in a weekly email it reads as a reminder to cancel.
- **Features by readable names**: the built-in codes map to "exam downloads", "past papers" and so on (the catalog's own
  names are code-like); quota numbers are shown with thousands separators.
- **The logo** is the website's own header/footer logo (`gamatrain-logo-black.svg`) as a PNG,
  `{WeeklyReport:SiteUrl}/images/gamatrain-logo-email.png` (email clients don't show SVG), with "GamaTrain" as alt text. The
  weekly report and the practice reminder emails both draw it through `EmailLogo`, so they can't drift apart.
- Changing the text or layout is a code change in `WeeklyReportEmailBuilder`; check it with the admin preview.

**Unsubscribing.** Every email carries `{Notifications:UnsubscribeBaseUrl}?type=weekly-report&userId=..&token=..`; the
frontend's `/unsubscribe` page calls `GET weeklyreports/unsubscribe`. The token is a Data Protection token (purpose
`WeeklyReportUnsubscribe`) of the user id and never expires. It sets `WeeklyReportOptedOutAt`; nudges are separate and keep
their own flag. A signed-in user turns it back on (or off) on the settings page (`PUT weeklyreports/settings`).

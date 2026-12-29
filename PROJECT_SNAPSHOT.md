# Project Snapshot

> High-level, point-in-time view of the system's current state. Update this file whenever
> architecture, database structure, APIs, business rules, infrastructure, or major workflows
> change significantly — see the "Living documentation" section of [`CLAUDE.md`](CLAUDE.md).
>
> Last updated: 2026-10-22, branch `feat/admin-dashboard`.

## What this system is

GamaEdtech Backend is a layered ASP.NET Core (.NET 10) REST API for the Gamatrain ed-tech
platform. It serves: a crowdsourced school directory with multi-dimension parent reviews, user-authored posts,
a curriculum/exam content model, a gamified points ledger, crypto (Solana) + Stripe payments, a
quota-based subscription system (separate from the points ledger — see
[`docs/business/subscriptions.md`](docs/business/subscriptions.md)), a support-ticket system, and a
proactive email nudge system (see [`docs/business/notifications.md`](docs/business/notifications.md)).
Full domain detail: [`docs/business/`](docs/business/).

## Architecture at a glance

Clean/onion-style layering: `Domain` (entities, smart enums, specifications) ← `Application`
(interfaces + services, `ResultData<T>` everywhere) ← `Infrastructure` (EF Core DbContext,
providers) ← `Presentation` (view models + ASP.NET Core API). A large in-house framework lives in
`Core/Common` (DI-by-attribute, generic `Startup<TUser,TRole>`, specification base classes,
`ApiResponse<T>` envelope). Full detail: [`docs/architecture/`](docs/architecture/).

Key conventions every contributor (human or AI) should already know before touching code:
- Services never throw to callers — they return `ResultData<T>` with an `OperationResult`.
- Query filtering is via composable `ISpecification<T>` classes, not ad-hoc LINQ in controllers.
- Dependencies are injected as `Lazy<T>` almost everywhere.
- External integrations (email, file storage, payment gateways, currency conversion) go through a
  provider interface + `IGenericFactory<TProvider, TEnum>`, keyed by a smart enum.
- **HTTP status codes do not reflect success/failure** — nearly everything returns `200 OK`; check
  the `succeeded`/`errors` fields in the JSON body. See
  [`docs/api/overview.md`](docs/api/overview.md#known-limitations).

## Data

~109 EF Core migrations, no baseline/squash yet. Migrations apply automatically at process
startup. Full entity catalog: [`docs/database/schema.md`](docs/database/schema.md). Notable
recent fix: the `ImportLocations` migration (bulk-seeds ~156k location rows from an embedded
resource) now runs in 1000-line SQL batches instead of one giant batch, to avoid SQL Server
"insufficient memory to compile" errors (701) on memory-constrained instances — see
[`docs/database/migrations.md`](docs/database/migrations.md).

## API

Versioned URL-segment routing (`api/v1/...`), three auth schemes (Identity cookie, custom opaque
bearer token, API key — no JWT), `ApiResponse<T>` JSON envelope on every action. Separately, the MCP server at
`/mcp` and its OAuth endpoints (`/oauth/*`, `/.well-known/*`) use their protocols' own formats and an MCP-only token
scheme. Full endpoint
catalog: [`docs/api/endpoints.md`](docs/api/endpoints.md).

## Known risks / open issues (carried from a 2026-07-07 deep static review, `ANALYZE.md`, untracked)

These are real, current issues a new contributor should be aware of, not hypothetical:

- **Database connection pool runs dry in short request bursts** (seen 2026-12-02, -04, -07, -08 and -26): requests wait
  15 seconds for a connection and fail. Likely cause, measured on the sandbox but not proven in production: SQL Server 2025
  makes each new login slow, so a pool that shrank while idle refills too slowly. Production has `Min Pool Size=100` since
  2026-12-26 (see `docs/deployment/configuration.md`, "Database connection pool"); watch the log for "max pool size" errors
  to confirm it. The language lookup no longer turns it into a 500 for every request (`ActiveLanguageCache`, see
  `docs/architecture/cross-cutting-concerns.md`), but a burst that needs more than 100 connections at once can still fail.
- **Secrets are committed** in `src/Presentation/Api/appsettings.json` (email provider token,
  payment gateway API key, root API key). They need rotating and moving to environment
  variables/Key Vault; this has not been done yet. Never add new secrets to a tracked file.
- **Exception messages leak to API clients** — most controllers/services return raw
  `exception.Message` in the error response body.
- **Payment verification needs concurrency/authorization hardening** before it should be
  considered a stable, audited path for high-value transactions — see
  [`docs/business/payments-and-points.md`](docs/business/payments-and-points.md) (mechanism
  details intentionally kept out of this public repo; see the internal review). Partly addressed 2026-10-18
  (owner check, transaction-to-payment binding, guarded top-up grant; see "Recent notable changes").
- **Near-zero real test coverage, and the test suite doesn't currently pass as documented** — beyond
  being small and requiring a live database, `ApplicationDBContext` is registered `Transient` and
  swaps in a fresh random in-memory database on every resolution under the test harness, so no
  cross-call test assertion can pass; the documented `dotnet test` command currently fails even a
  pre-existing, unmodified test. See [`docs/development/testing.md`](docs/development/testing.md).
- **No CI test/lint gate** — all three deploy workflows build and deploy directly with no
  `dotnet test` step. See [`docs/deployment/ci-cd.md`](docs/deployment/ci-cd.md).
- **Pdf/Word exam export needs Chromium native libraries on the deploy target, not yet confirmed
  present on Azure Web App or either VPS** (2026-07-16, extended 2026-07-17 to Pdf — see
  `docs/business/exams-and-content.md` and `docs/deployment/overview.md`):
  `HeadlessBrowserRenderProvider` launches a headless Chromium (`chrome-headless-shell` via
  PuppeteerSharp) to render exam formulas (both Pdf/Word) and, as of 2026-07-17, to print the whole
  Pdf export via Chromium's native print engine too — needs ~20 native shared libraries (`libatk`,
  `libcups`, `libgbm`, `libasound`, etc. — see `docs/deployment/overview.md` for the full list) that
  a bare Linux App Service/VPS typically doesn't have preinstalled. If missing: **Word** formula
  rendering falls back to unrendered raw `$...$` text rather than crashing (degrades silently); but
  **Pdf now fails entirely** if Chromium can't launch, since Pdf generation itself depends on it, not
  just formulas. Needs verifying/installing on all three deploy targets before this is
  production-ready — more urgent now than when only Word formulas depended on it.
- **No crash-recovery for the shared headless-browser singleton**: if the one Chromium process
  `HeadlessBrowserRenderProvider` keeps alive for the app's lifetime dies (OOM-killed, crashes), it
  stays dead — no disconnect detection or auto-relaunch exists yet. Every Pdf/Word export (formula
  rendering, and now Pdf printing) would fail until the whole app restarts. Flagged, not yet built.
- **Pdf export needs real fonts + fontconfig on the deploy target too, not yet confirmed present,
  and the failure mode is worse than the missing-library case above** (2026-07-17, found by direct
  reproduction — see `docs/deployment/overview.md`): a minimal host has no fontconfig/fonts by
  default. MathJax formulas still render fine (they're drawn as vector paths, not real fonts), but
  **all other text renders as nothing** — no error, no fallback font, just blank space — while
  borders/colors/images still render normally. The resulting Pdf looks like an empty, correctly
  laid-out template with no readable content, which reads as a data or template bug, not a missing-
  font one, unless you already know to suspect fonts. Minimum fix: install `fontconfig` +
  `fonts-liberation` and confirm `Arial`/`Helvetica`/`sans-serif` actually resolve to it (a bare
  fontconfig install with no alias rules can still pick an unrelated, e.g. monospace, font). Word is
  unaffected (rendered by the reader's own Word/LibreOffice, not this server).

None of the above block day-to-day feature work, but they should inform priorities and should not
be treated as "someone already fixed this."

## Recent notable changes

- **Refund of a subscription payment (2026-12-26).** An admin gives one payment back in full and, if they choose, ends the
  subscription at once, with the authenticator code; the customer gets an email (`SubscriptionRefundedEmailTemplate`). New
  `PaymentStatus.Refunded`. See `docs/business/subscriptions.md`, "Refund of a payment".

- **AI marking of written answers, built switched off (2026-12-24).** A subscriber's written answers with mark points are marked
  by the AI after the submit, or later with "Mark this exam with AI" (`POST exams/{id}/result/ai-mark`): one AI call per result,
  marks worked out in code from the points the AI says were met, one unit of the new `AiMarking` plan feature per answer, refunds
  on failure, and an answer cache (`ExamAnswerMarkCaches`) trusted once two markings agree. Off until `AiMarking:Enabled`, after
  the accuracy test and the frontend. See `docs/business/exams-and-content.md`, "AI marking".
- **Free exam export for admins (2026-12-24).** Admins, and users given the new `FreeExamExport` system claim in user
  management, export exams (Pdf, Word, PowerPoint) without a charge or a purchase row; `exams/export/prices` shows them every
  format as owned. See `docs/business/exams-and-content.md`, "Paid export".
- **Right-to-left questions (2026-12-24).** Questions in Arabic, Persian or Urdu get `Direction = rtl`, worked out from their
  text on every save and on read (older rows all said `ltr`). The Word, Pdf and PowerPoint exports mirror such a question (number
  on the right, options from the right); the Pdf embeds Noto Naskh Arabic because the printing servers have no Arabic-script
  font. English papers' exports are unchanged. See `docs/business/exams-and-content.md`, "Right-to-left questions".

- **Written questions in online exams, phase 1 (2026-12-24).** Descriptive, short-answer and fill-in-the-blank questions can
  be answered online: a short answer equal to its worked answer is marked by code, other written answers are marked by the
  student against the mark points (`POST exams/{id}/result/self-mark`), and drawing questions (`NotMarkedOnline`) aren't
  marked. Exams with written questions keep a JSON answer sheet and score marks earned by code over marks available;
  choice-only exams keep gama-api's sheet and score unchanged. Self marks never reach `ResultScore`, XP or the leaderboard.
  New question columns `Marks`, `MarkPoints`, `NotMarkedOnline` (MCP import and admin editor). No AI yet; AI marking will be
  its own `AiMarking` plan feature. The Word/Pdf/PowerPoint exports print marks, answer lines sized by the marks and the
  mark scheme for papers with written questions (choice-only exports unchanged). See `docs/business/exams-and-content.md`,
  "Written questions".

- **Leaderboard, XP and badges; points pay for nothing (2026-12-17).** Points are now leaderboard XP only: every paid
  feature is the plan's quota or refused with the plan to get (`GameService.SpendPointsAsync` lost its points fallback),
  points top-ups are refused, and wrong answers no longer cost points. XP comes from practice (per answer, plus +5 for
  fixing a past mistake), exams (+15 for beating your best) and approved contributions, booked in the earning
  transaction (`XpService`, raw SQL on the caller's connection). Weekly groups of 30 (top 5 earn a badge, no demotion),
  the Everyone board (week/all-time; global/school/country/grade; all/practice) with percentile and neighbours, schools
  by average XP, six badge families of three tiers (`UserBadges`), a "Your place" section in the weekly report, and the
  Monday `CloseLeaderboardWeeks` job. Boards never show a real name (`@handle` of a public profile, else an alias).
  Only students are ranked (since 2026-12-18; an account with no role counts as one), never teachers, parents, staff or
  accounts an admin flags (`ExcludedFromLeaderboards`, `admin/leaderboard/accounts`: the content bots). New tables
  `LeaderboardWeeks`, `LeaderboardGroups`, `UserBadges`; migration `AddLeaderboard` backfills XP from the ledger. The old
  `identities/leader-board` now follows the same privacy rules. Also: a long gateway refusal no longer breaks the
  payment save (`Payment.Comment` is cut to its 100 characters). See `docs/business/leaderboard.md`.

- **Tutorial video series (2026-12-15).** A long tutorial can be one short video per part: the bot uploads each part with
  its number, count, name and the heading it ends after; parts go up to YouTube in order, into the series' own public
  playlist (linked from every part's description), and the tutorial page's answer gets `videos` (the parts in order) next
  to `video`. New `TutorialVideos` columns `PartNumber`, `PartCount`, `PartTitle`, `AfterHeading`, `SeriesPlaylistId`,
  `SeriesPlaylistItemId`, `SeriesAttemptDate`. See `docs/business/tutorials.md`, "Video series".
- **Tutorial video playlists (2026-12-14).** The publish job puts each public video in its subject's YouTube playlist
  ("{level} · {subject}", public from 3 videos) and keeps one channel-page section per level with its public playlists;
  earlier videos are picked up too. A refusal is kept and retried a day later, never undoing the publish. New tables
  `TutorialVideoPlaylists`, `TutorialVideoChannelSections`. See `docs/business/tutorials.md`, "Videos".
- **Tutorial video covers (2026-12-14).** The video bot sends a cover with each video; the admin sees and can replace it,
  and it becomes the YouTube thumbnail when the video is published (needs a verified channel; a refusal is shown, the
  video stays published). New columns `TutorialVideos.ThumbnailFileId`/`ThumbnailError`. See `docs/business/tutorials.md`, "Videos".
- **Tutorial videos to YouTube (2026-12-13).** The video bot uploads a tutorial's video into private storage
  (`admin/tutorialvideos`, new `TutorialVideos` table); an admin watches it, edits its YouTube title, description, tags and
  settings and approves it; the `PublishTutorialVideos` job uploads it to the channel and the tutorial page's API answer
  gets `video` for the embed and its `VideoObject` data. Off until a server holds the channel's credentials
  (`VideoHost:YouTube`), and YouTube keeps API uploads private until Google audits the project. See
  `docs/business/tutorials.md`, "Videos".
- **New Google sign-ins work again (2026-12-10).** From 2026-11-18 every new account made by Google sign-in (and by the
  admin create-user action) failed to save: `ApplicationUser.ProfileVisibility` was left unset and inserted as `NULL`. It
  now starts as `Private` on the entity (issue #1267). See `docs/business/identity-and-access.md`.
- **Password change with an emailed code (2026-12-08).** `identities/password/code` emails the signed-in user a code, and
  `PUT identities/password` takes it instead of the old password (still accepted until the website sends the code).
  Google sign-ups can now set a password this way. New admin setting `ChangePasswordCodeEmailTemplate`. See
  `docs/business/identity-and-access.md`, "Changing the password with an emailed code".
- **Practice game (2026-12-07).** A daily 5-minute practice game on the exam question bank (`api/v1/practice`): rounds of 10
  playable questions (review of past mistakes + fresh, boss questions last), answers checked on the server, game XP and
  levels separate from points, daily goal + streak with freezes, badges, weekly leaderboard, themes (premium ones are
  pay-once content through `IContentPurchaseService`, free with any active plan), an opt-in evening reminder email
  (**off unless `PracticeReminders:Enabled`**) and admin statistics (`api/v1/admin/practice/stats`). Five new tables
  (migration `AddPracticeGame`). The frontend page isn't linked from anywhere yet. See `docs/business/practice-game.md`.
- **Multimedia and Q&A removed (2026-12-05).** Both ran only on gama-api; the website dropped their pages (old links 301 to
  the search). Here: `DownloadContentType.Multimedia` is gone, `games/spends` refuses `ContentType.Multimedia`, new content
  reports of multimedia or Q&A are refused (old ones stay readable), and the support AI's handbook no longer mentions them.
  The stored enum values (`ContentType.Multimedia`, `FeatureCodes.MultimediaDownload`, `TransactionType.DownloadMultimedia`,
  `ReportedContentType.Multimedia`/`Question`) stay for existing rows. Plans may still list the `MultimediaDownload`
  feature: taking it off is an admin plan change. See `docs/business/content-delivery.md`.
- **Curriculum slugs keep their old URLs (2026-12-04).** A board's, level's or subject's slug that changes is kept in
  `CurriculumSlugHistories` by the save hook; the public lists give `previousSlugs` and `landing/...` finds a page by an
  old slug, so the website can 301 old URLs to the new ones. Made so long board slugs can move to their short names'
  (`bise-barishal`). See `docs/business/curriculum.md`, "Slugs".
- **2026-12-04: search lists in the sitemap.** The website's search moved to readable URLs
  (`/search/paper/cambridge/igcse/0625-physics/2024-may-june`; every old `/search?type=...&section=...` URL redirects with a
  301). `SearchSiteMapHandler` lists each type's board, level and subject list with content of its own, and each subject's
  past papers per year and session, so Google finds them. Session names (`SearchSessionSlugs`) must match the website's.
  See `docs/architecture/cross-cutting-concerns.md`, "Sitemap".
- **Linked lists read stored rows (2026-12-04).** What a topic's exact links bring into the past paper, study material,
  exam and tutorial lists is stored in `CurriculumContentPlacements` (kept by the save hook, checked by a daily job), and a
  list is its own rows `UNION ALL` the linked rows. Before, every request worked the links out into hundreds of topic ids
  and an `OR` of `EXISTS` per group: Cambridge's past papers count averaged 75 s on production (up to 289 s), so the board
  was set to `Own` as a stopgap. Measured on production with the new query shape: about 0.5 s cold for Cambridge's whole
  board. The board index of `PastPapers` now carries the list's sort keys. See `docs/business/curriculum.md`, "Linked lists".
- **Old lookup lists and columns dropped (2026-12-03).** Route 1, phase 6 (migration `DropLookupLists`): the lookup lists
  (`LegacyTaxonomy*`), the content's old id columns (`Core*` board/grade/subject/course/topics/paper type/exam type,
  `Variant`, a file's `CoreTypeId`, `CurriculumLinkDate`), the copy's review list, the native `Boards`/`SchoolBoards`
  (schools use `SchoolQualifications` only, by old id) and the empty `Grades`/`Subjects`/`Topics`/`Questions` tables are
  gone, with their services, `boards`/`grades`/`subjects`/`topics`/`questions` endpoints, `admin/types`, the curriculum
  copy and its check, and `CurriculumMirror`. Everything dropped was copied to `Backup_*_20261203` tables first. A
  curriculum row made in the admin gets its old id from the `CurriculumLegacyIds` sequence (never reused). Old ids live
  only at the API edge. Tests seed the curriculum directly (`CurriculumTestData`, `CurriculumFixture`).
- **Saves give old ids as input, not columns (2026-12-03).** Every save (admin exams/questions/tutorials, the exam builder
  and MCP, teacher papers and files, pending edits) sets `PlaceInput`/`TopicsInput`/`TypeInput`; the context writes the
  curriculum keys. The `Core*` columns are no longer written or read. Route 1, phase 5b part 3 (phase 6 dropped them).
- **Exam builder and MCP on curriculum keys (2026-12-03).** The question bank, question and exam forms, MCP paper search
  and the last readers (SEO file labels, download pricing, detection counts, topic matching) read the curriculum keys; only
  saves still use the old columns. Route 1, phase 5b part 2b.
- **Admin and teacher lists on curriculum keys (2026-12-03).** The admin exam, question and tutorial lists (filters,
  names, forms) and the teacher's/admin's paper list read content's curriculum keys. Route 1, phase 5b part 2b.
- **Landing pages, exam results and dashboard on curriculum keys (2026-12-03).** The curriculum filter panel counts,
  landing papers, paper SEO, lesson tree, exam results and dashboard suggestions read content's curriculum keys. Route 1,
  phase 5b part 2b.
- **Pages print from curriculum keys (2026-12-02).** Paper, tutorial and exam pages, search items, questions and related
  content print their old ids from the curriculum keys (`CurriculumLegacyIds`), topics in saved order. Route 1, phase 5b
  part 2a.
- **Search filters on curriculum keys (2026-12-02).** Paper, tutorial and exam searches filter on the curriculum keys and
  `CurriculumContentTopics`, with the request's old ids translated once; no more text matching on topic fields (board-wide
  tutorial/exam searches took over 90 s on the sandbox that way). Route 1, phase 5b part 1.
- **Content's curriculum keys are foreign keys, written on save (2026-12-02).** Papers, tutorials, exams, exam questions
  and extra files get their curriculum keys and topics on every save (`CurriculumKeys` in the database context), with
  foreign keys so a curriculum row in use can't be deleted; the 15-minute `LinkCurriculumContent` job is retired. It had
  left thousands of keys stale on production, recomputed by the migration. Route 1, phase 5a.
- **Admin checks, detection and pricing from the curriculum (2026-12-02).** Exam/tutorial admin validation and names,
  the teacher paper save, paper detection and file pricing read only the curriculum; tutorials' `TopicOrder` renumbered
  to curriculum places. Route 1, phase 4.
- **Topic links only from the curriculum (2026-12-02).** Paper, exam and tutorial searches always follow
  `CurriculumTopicLinks`; topic matching (admin and the matcher bot) reads the curriculum and writes only its links;
  `LegacyTaxonomyRelations` is no longer used. Route 1, phase 3.
- **Website lists from the curriculum (2026-12-02).** `Search/types` (boards, grades, subjects, topics, classifications,
  exam types, extra file types, variants), the tutorial lesson tree and the dashboard's subjects read the curriculum by old
  id; a board's resource types are a new link table (`CurriculumBoardResourceTypes`); "nv" papers have no variant. Route 1,
  phase 2; released with the other phases after a sandbox check. See `docs/architecture/legacy-migration.md`.
- **Page titles from the curriculum, second attempt (2026-12-02).** After the content was moved off deleted topics and the
  last unplaced content got curriculum rows, paper, exam and tutorial pages and download pricing read titles, pictures and
  topics from the curriculum (`CurriculumLookup`) again; units by `IsUnit`. Part of the move off the lookup lists, released
  together with the later phases after a sandbox check.
- **Content moved off deleted old-edition topics (2026-12-02).** 646 topics deleted on gama-api with old textbook editions
  were still on 418 tutorials, 73 exams, 37 papers and 368 questions; the migration `RetagContentOffDeletedTopics` moves them
  to today's curriculum topics by an approved mapping, or to the subject alone where the new edition has no equivalent.
  This unblocks reading page titles from the curriculum.
- **Unplaced content is linked to the curriculum again (2026-12-02).** `LinkCurriculumContent` only revisited changed rows, so
  content linked before its subject existed in the curriculum stayed unplaced (and was stored as 0, not null). It now
  retries unplaced rows once a day and stores null. See `docs/business/curriculum.md`, "The write switch".
- **Curriculum exam types, and content moved off deleted subjects (2026-12-01).** First part of dropping the lookup lists:
  `CurriculumExamTypes` holds gama-api's exam types (the one lookup list never copied; 10 types, keeping their ids), and
  290 papers on three deleted duplicate subjects (Environmental Management 0680, ICT 0983, POA) moved to the live ones,
  so they get their curriculum place back. Courses are used by no content and are dropped with the lookup lists; the
  few items left unplaced (IB, Kangaroo, three deleted paper types) are listed in `docs/business/curriculum.md`.
- **gama-api's code removed (2026-12-01).** gama-api was shut down for good on 2026-11-26; this change removes every path
  to it: the migration switch (`IMigrationRouter`, `Migration:Routes`/`WriteRoutes`, the shadow comparison),
  `CoreProvider` and the gama-api download provider, the MySQL reader of gama-api's database and its copy jobs
  (`ImportPastPapers`, `ImportPastPaperPurchases`, `ImportTutorials`, `ImportTopicMatches`, `ImportExams`,
  `SyncLegacyTaxonomy`, `SyncCoreBoards`), the `CopyCurriculum` job and button, and the acceptance of gama-api JWTs as bearer tokens.
  Services call their native source directly, and every admin screen writes here (no more `notNative`). A search of a
  type only gama-api had (multimedia, Q&A) answers no rows; downloads serve past papers only. Kept on purpose: the lookup
  lists (`LegacyTaxonomy*`, then what content stored ids of; dropped 2026-12-03), the daily purchase link
  (`LinkPastPaperPurchases`) and the `CoreId` columns. See `docs/architecture/legacy-migration.md`.

- **Past paper form fills itself from the PDF (2026-11-25).** An uploaded PDF's first pages are read (PdfPig): its printed
  headings say what file it is (mark scheme, insert, confidential instructions, transcript, pre-release material), and
  the question paper's Cambridge codes give the board, grade, subject, paper, variant, session and title, mapped to the
  lookup ids; other covers go to the configured AI model. The upload answer carries it as `detected`; the form asks the
  user to confirm. See `docs/business/past-papers.md`, "Filling the form from the paper".
- **Past paper files are one list, each by its id (2026-11-25).** The paper page, directory, edit form, admin review and MCP
  get `files: [{id, role, ...}]` (roles question/word/answer/extra) instead of gama-api's `{pdf, word, answer, extra[]}`;
  downloads take `fileId`, ownership answers `fileIds`, and add/edit take one `files` list of changes (add, replace,
  remove, change type) instead of `file_pdf`/`file_word`/`file_answer`/`file_extra` and per-file deletes. Purchases and
  download names are unchanged (ownership stays per role). Breaking for the frontend, shipped together with it. See
  `docs/business/past-papers.md`, "Files".
- **Edits to a published past paper wait for review (2026-11-25).** The owner's edit of a published paper (description,
  files, file removals) is kept apart (`PastPapers.PendingDescription`, `PastPaperPendingFiles`) and the paper stays on
  the website as published until an admin approves the edit; rejecting it keeps the published version and shows the notes
  to the owner. gama-api instead hid the paper (`Edited`) until the review. A file an edit replaces or removes is now also
  removed from storage. See `docs/business/past-papers.md`, "Edits to a published paper".
- **Exam reviews (2026-11-23).** People who finished an exam rate it (1-5) and may comment, one review each, public at
  once like school comments; an admin (or delegated exam staff) hides a bad one. `GET exams/{id}/reviews` gives the page
  its average, count, breakdown and comments (and the structured data's `aggregateRating`). Table `ExamReviews`. See
  `docs/business/exams-and-content.md`, "Exam reviews".
- **Sale campaigns (2026-11-24).** Black Friday, Christmas, New Year or any event: an admin creates a campaign (title,
  theme, 1-90% off, dates, optionally yearly) and enables it once with the authenticator code. Between its dates a new
  subscription's first payment is discounted by a Stripe coupon the server applies itself (never client input, never for a
  plan switch, never stacked with a recovery offer). Plans and upgrade suggestions show `campaignPrice`, and the site
  shows the theme from anonymous `GET campaigns/current`. Recovery emails are held while a campaign gives at least as much.
  Table `Campaigns`, `Payments.CampaignId`. See `docs/business/campaigns.md`.
- **Purchase funnel (2026-12-29).** `GET admin/dashboard/purchase-funnel`: people who opened a first-subscription checkout,
  tried a card, paid or could not, by country, device, website/installed app, channel, plan and source content, with the
  decline reasons. Table `CheckoutInsights`, hourly job `EnrichCheckouts` (also fills in older payments). Steps before the
  checkout are Google Analytics ecommerce events. See `docs/business/purchase-funnel.md`.
- **Bookmarks moved here (2026-12-05).** The paper/exam bookmark button posted to gama-api's add-only `bookmarks`. Now
  `api/v1/bookmarks` (signed in, the caller's own): save (published items only, once per item), remove, saved state and a
  "My bookmarks" list. Table `Bookmarks`; old bookmarks not copied. See `docs/business/support-and-social.md`, "Bookmarks".
- **"Report a problem" moved here (2026-11-23).** It posted to gama-api's `reports`, which goes with gama-api. Now
  `POST reports` (signed in; one open report per person and item) and `admin/reports` (delegable) to resolve or dismiss,
  with a Needs attention queue. Table `ContentReports`. Since 2026-11-26 the reporter is emailed the outcome (fixed or
  dismissed, admin-editable templates; the staff note is never sent). See `docs/business/support-and-social.md`, "Content reports".
- **Exam builder API (2026-11-23).** `api/v1/examBuilder` (teachers and admins): a draft, its questions, publishing,
  questions, images and the question bank over REST, for the website's test maker and the exam bots, routed as
  `Exams.TestMaker` onto the native exam building. See `docs/api/endpoints.md`, "ExamBuilderController".
- **Native exam building and the MCP on this backend's accounts (2026-11-23, not switched).** The MCP signs in with this
  backend's own password (teachers and admins) and its access token carries this backend's bearer token, so nothing signs
  in to gama-api any more (`LegacyLoginAsync`/`LegacyLogoutAsync` and `Core:Login`/`Logout` removed). The exam-builder
  calls are native (`NativeExamSource.Builder.cs`: drafts, questions, images to `ExamImage`, publish, delete) and so are
  the MCP's paper reads (`NativePastPaperSource.Mcp.cs`, file links only when free for the caller). An admin confirming an
  exam now publishes its owner's own questions (on gama-api a teacher's stayed "personal use", so batch exam samples
  answered 404). After the write switch `ImportExams` only adds rows gama-api made later, under new ids with
  `LegacyId` (migration `AddExamLegacyId`; settings `Migration:LegacyDatabase:AddOnlyAfter:*`). The MCP routes must be
  switched with this deploy, and accounts that only had a gama-api password set one here. See
  `docs/business/exams-migration.md`, "Native exam building" and "After the switch".
- **VotingPowers API removed (2026-11-23).** `GET`/`POST api/v1/votingpowers` (a Solana governance weight list and an
  anonymous bulk import checked by an Ed25519 signature) had no callers. Removed with `VotingPowerService`, its DTOs,
  specifications, view models and the BouncyCastle package it alone used. The `VotingPowers` table and entity are kept
  for now. See `docs/business/payments-and-points.md`, "Voting power".
- **`legacy-auth/*` routes removed (2026-11-23).** `LegacyAuthBridgeController` (`login`, `google`, `register`,
  `recovery`, `logout`, `group`) had no callers left: the website signs in, registers, resets passwords, signs in with
  Google and sets its user type on `identities/*` and `profiles/role`. Removed with the gama-api proxies only it used
  (`LegacyGoogleAuthAsync`, `LegacyRegisterAsync`, `LegacyRecoveryAsync`, `LegacyUpdateGroupAsync`) and their
  `Core:*` settings. Still there until the MCP signs in with this backend's accounts: `LegacyLoginAsync`/
  `LegacyLogoutAsync` (the MCP sign-in; removed with the native MCP sign-in, entry above) and the raw gama-api JWT
  accepted as a bearer token. See
  `docs/api/authentication.md`, "Legacy-auth bridge".
- **The exam copy sees panel status changes (2026-11-21).** gama-api's admin panel confirms, hides or deletes an exam
  (and reviews a question) without a new `up_date`, and `ImportExams` re-read only rows with a new date, so an exam
  confirmed after its first copy stayed at status 7 and was missing from the website's exam list (2543, 2547). Exam
  `status`/`bit_delete` and question `status` are now compared on every run, like the participant count. See
  `docs/business/exams-migration.md`.
- **Exam page samples take every question of the exam (2026-11-18).** The native samples left out question status 2, and
  imported exams' questions are all at 2, so the samples were still empty; the status filter is gone. Cache key
  `ExamPageExtras:v4`. See `docs/business/exams-and-content.md`.
- **Sign-in never calls gama-api (2026-11-18).** `tokens` no longer retries a failed password on gama-api: that made
  gama-api email its own code (two emails per wrong password, and a gama-api "activation code" to an address with no account
  there). A password only gama-api knows signs in with an emailed code (`login/code`). See
  `docs/business/identity-and-access.md`.
- **Sign-in with an emailed code; sign-in finds accounts by email (2026-11-18).** `identities/login/code` + `tokens/code`
  (gama-api's `loginByOTP`; template `LoginCodeEmailTemplate`); the website offers it after a wrong password. Password,
  Google and code sign-in find the account by email first. Failed password sign-in answers "Wrong email or password." with
  `reference: wrongPassword` / `lockedOut` / `disabled` instead of raw keys. See `docs/business/identity-and-access.md`.
- **Native sign-up and password reset with an emailed code (2026-11-18).** `identities/register/code` →
  `register/code/verify` → `register` and `password/reset-code` → `password/reset-code/verify` → `password/reset`, gama-api's
  three steps on this backend; both last steps sign the person in. `register` now needs the code and confirms the email
  (breaking: it used to take any email). (`tokens` briefly retried a failed password on gama-api; removed the same day, see below.)
  New admin settings `RegistrationCodeEmailTemplate`, `PasswordResetCodeEmailTemplate`. See
  `docs/business/identity-and-access.md`, "Sign-up and password reset with an emailed code".
- **Subject directory years facet (2026-11-18).** `Search/papers?directory=true&is_paper=true&facet=years` answers each year
  with its paper count (native only; gama-api ignores `facet`), so the directory page lists years first and loads one year's
  papers when it is opened. See `docs/business/past-papers.md`.
- **Exam points on the attempt (2026-12-09).** `ExamSubmissions` is dropped: a finished attempt's points are given once
  through `ExamAttempts.PointsDate` (a concurrency token), with the countdown's `TimeSpentSeconds` beside it. See
  `docs/business/exams-and-content.md`, "Exam points".
- **Weekly report exams from `ExamAttempts` (2026-11-18).** The exams finished this week come from the attempts (every
  result, also gama-api's copied ones) instead of `ExamSubmission` (only exams whose points were recorded). Teachers get a
  new "Took your exams" tile: different people who finished one of their exams this week. See
  `docs/business/notifications.md`, "Weekly report".
- **Exam participation in admin (2026-11-18).** `GET admin/exam-participations` lists who took which exam (filters: exam,
  user, status, dates, name/email; totals of attempts, finished, participants), admins only. The admin dashboard's
  overview adds exam attempts, finished, participants, top 10 exams and daily attempts/finished. See
  `docs/business/exams-and-content.md`, "Exam participation (admin)".
- **`PUT identities/profiles/role` (2026-11-18).** A user picks Teacher or Student on this backend only (`Group` 5/6, the
  role, a new teacher's public profile, the referral offer); gama-api isn't told. Replaces `legacy-auth/group` for the
  frontend; the legacy action is unchanged and goes with the legacy routes. See `docs/business/identity-and-access.md`,
  "User type".
- **Exam page samples read natively in one query (2026-11-18).** `GET exams/{id}` showed no sample questions for recent
  exams: the native source used the stand-alone question rule (confirmed only), and exam questions usually wait
  unconfirmed. `IExamSource.GetExamSampleTestsAsync` (replaces `GetPublicExamTestAsync`) takes every question of the exam
  but rejected ones, in one query; cache key now `ExamPageExtras:v3`. See `docs/business/exams-and-content.md`.
- **User dashboard fully native (2026-11-18).** `identities/dashboard` no longer calls gama-api or reads the caller's
  token: `stats` (papers and exams the user owns) and `examSuggestions` (published online exams per subject of the
  user's grade, and how many the user finished) come from `PastPapers`, `Exams`, `ExamAttempts` and
  `LegacyTaxonomyItems`. Removed: `legacyDataAvailable`, `legacyAuthRejected`, `user.scoreCheckInfo`,
  `stats.file`/`stats.question`, the dashboard's 401, `CoreProvider.GetDashboardAsync` and the
  `Core:TeacherDashboard`/`StudentDashboard` settings. Added `stats.exam`. See `docs/business/identity-and-access.md`,
  "User dashboard".
- **Account deletion confirmed by an emailed code (2026-11-17).** `DELETE identities/profiles` takes a 6-digit code from
  the new `POST identities/profiles/delete-code` instead of username + password; `PATCH identities/profiles/recover`
  takes no body. The old check never tied the password to the signed-in account, and Google users couldn't delete at
  all. New admin setting `DeleteAccountCodeEmailTemplate`. Breaking for the frontend's delete/recover screens: ship
  together with the gamatrain-front change. See `docs/business/identity-and-access.md`, "Account deletion".
- **Past paper pictures here (2026-11-16).** gama-api's paper thumbnails and subject pictures are copied into our public
  buckets (new public containers `Thumbnail` and `SubjectPicture`), and
  the types copy resolves each subject's picture from gama-api's `lessons_pic`. The native paper page serves them from our
  CDN. See `docs/business/past-papers.md`, "Pictures".
- **Past paper owners shown, variants and board links copied (2026-11-16).** `PastPapers.DisplayOwnerUserId` is the owner
  shown on a paper: the real owner (`OwnerUserId`, our user) or, for the papers whose owner has no account here, a fallback
  user from `Migration:PastPapers:FallbackOwnerUserId` (display only; commissions keep using `OwnerUserId`). The types
  copy now also copies variants and mirrors gama-api's links between boards (`LegacyTaxonomyRelations`), which the
  native paper list needs. See `docs/business/past-papers.md`.
- **Types copied from gama-api's database (2026-11-16).** `SyncLegacyTaxonomy` now reads gama-api's `type_slave` table
  (read only, a column list) instead of crawling its public `types/list`, which hid deleted items and every item's
  metadata and missed some items and two lists. The copy now has every copied list, extra-file types included (their
  metadata holds each extra file's price multiplier), deleted items flagged, and titles up to 1000 characters. See
  `docs/architecture/legacy-migration.md`, "Types".
- **Copy of gama-api's lookup lists (2026-11-15).** `LegacyTaxonomyItems`/`LegacyTaxonomyItemParents` hold gama-api's
  boards, grades, courses, subjects, topics and paper types with their ids, filled by the manual `SyncLegacyTaxonomy` job
  (reads gama-api's public `types/list`, read only; a failed read changes nothing). The past paper page needs them for its
  titles, pictures and extra-file prices. `NativeTaxonomySource` answers from the copy but gets no traffic
  (`Migration:Routes:Types` stays `Legacy`). See `docs/architecture/legacy-migration.md`, "Types".
- **Migration switch for moving off gama-api (2026-11-15).** First step of moving the remaining gama-api domains
  here. New `IMigrationRouter` picks, per domain (`MigrationDomain`) and per calling feature, whether gama-api or this
  backend's own code answers (`MigrationRoute`: `Legacy`, `Shadow`, `Native`), from the `Migration:Routes` settings.
  `Shadow` returns gama-api's answer and compares the native one off the request, logging only where they differ.
  Writes have their own route (`Migration:WriteRoutes`, `RunWriteAsync`) and are never compared. The types, past paper
  and exam calls moved from `ICoreProvider` to `ITaxonomySource`, `IPastPaperSource` and `IExamSource`, and every caller
  (board sync, search, exam page, export, analysis, points, the exam submit proxy, MCP exam import) goes through the
  router; `ICoreProvider`
  keeps only the cross-type search and the sign-in bridge. Every route is `Legacy` and no native source exists yet, so
  nothing changes for users. See `docs/architecture/legacy-migration.md`.
- **Tutorial image sizes (2026-12-15).** Saving a tutorial writes each of its own images' width/height into the HTML, and
  the manual job `SizeTutorialImages` does the same for old tutorials, so the page no longer jumps while images load (CLS).
  See `docs/business/tutorials.md`, "Image sizes".
- **Past paper file check (2026-11-15).** `CheckPastPaperFiles` (manual) lists the private bucket and matches every
  `PastPaperFiles` row to its stored file, recording its `Size` (the paper page shows it) and reporting missing and unused
  files. File providers gained `ListFilesAsync`. See `docs/business/past-papers.md`, "Checking the copy".
- **Private file bucket (2026-11-15).** A container can now be private (`isPrivate: true`), for any sold or owned file;
  `ContainerType.PastPaper` is the first. Private files go to a separate private bucket (`FileProvider:AmazonS3:PrivateBucketName`), never get a permanent CDN link, and are reached only
  by a short signed link (`PrivateUrlLifetimeMinutes`, default 5). Groundwork for moving paper files off gama-api; nothing
  writes to it yet. See `docs/architecture/cross-cutting-concerns.md`, "File storage: public and private".
- **Past paper prices (2026-11-15).** gama-api's base price list (`files_price`) was copied into `PastPaperFilePrices` by
  `ImportPastPapers`, and its price rule is reproduced exactly in `PastPaperPricing` (tested against live prices),
  so papers cost the same after the move. See `docs/business/past-papers.md`, "Prices". Since 2026-11-29 a file's base
  price and multiplier are its document type's (Admin › Curriculum › Document types). Since 2026-12-09 every type has a
  base price and the format price list (`PastPaperFilePrices`) is dropped.
- **Native past paper downloads (2026-11-16).** Behind `Migration:WriteRoutes:PastPapers.Downloads` (`Legacy` until set):
  the file and price from the copy (gama-api's rules: owner and admins free, published papers only for others), charged
  once through `IContentPurchaseService`, a signed private-bucket link, the commission to `OwnerUserId`. `ContentSource.Native`
  added. See `docs/business/past-papers.md`, "Downloads".
- **Rich editor images uploaded (2026-11-17).** New `POST EditorImages`: the website's editors upload images (JPG/PNG/GIF/WebP by
  content, 5 MB, stored as WebP except a GIF, metadata removed, 60 an hour per user) into the public `EditorImage` container instead of embedding them
  as base64. Add-only by design. See `docs/architecture/cross-cutting-concerns.md`, "Rich editor images".
- **Exams copy (2026-11-17).** The exams move started, reads first: tables `Exams`/`ExamQuestions`/`ExamAttempts`/
  `ExamAnswerSheets` and the `ImportExams` job, which repeats every 15 minutes (only changed rows) while the content team
  still writes exams on gama-api; writes move last, after a final copy. The website's exam reads from the copy are built (`NativeExamSource`, not
  switched), and so are native exam taking and results (start, submit and grading, result pages; switched with
  `Exams.Games`/`Exams.ExamAnalysis`), and the exam and question bank admin (`admin/exams`, `admin/examquestions`,
  delegable; changes refused until `WriteRoutes:Exams` is `Native`). Plan: `docs/business/exams-migration.md`.
- **Tutorials copy (2026-11-17).** The tutorials move started: tables `Tutorials`/`TutorialImages` and the `ImportTutorials`
  job (by hand, read-only on gama-api, stops once tutorials are edited here), copied with their images in production.
  The website's tutorial page, lesson tree, and the search's tutorials tab and counts are built from the copy
  (`NativeTutorialSource`, `Migration:Routes:Tutorials.Website`, not switched yet; `Search/tutorials/...`). Plan and
  decisions: `docs/business/tutorials.md`. The admin's tutorial editing is built too (`admin/tutorials`, delegable,
  AI keywords with this backend's provider; changes refused until `WriteRoutes:Tutorials` is `Native`), and the topic match review (`ImportTopicMatches`,
  `admin/topicmatches`, AI suggestions; changes refused until `WriteRoutes:Types.TopicMatches` is `Native`).
- **Type lists through our proxy (2026-11-16).** New cached `Search/types` (gama-api's `types/list` for the copied
  lists), routed by `Migration:Routes:Types.Website`; natively answered from `LegacyTaxonomyItems` in gama-api's exact
  shape. See `docs/architecture/legacy-migration.md`, "Types".
- **Related rows native (2026-11-23).** A paper, exam or tutorial page's related papers, exams and tutorials each come from
  their own source on their route (no gama-api call once routed); the multimedia/Q&A rows are always empty. See
  `docs/business/exams-and-content.md`, "Related content".
- **Related papers through our proxy (2026-11-16).** New cached `Search/related` (gama-api's `recommendations/related`);
  a paper page's related papers follow `PastPapers.Website` (gama-api's rule without its trend picks). The website moves
  to it in its own change.
- **Admin past papers and lists (2026-11-16).** `admin/pastpapers` (every paper, review with notes, score, add for a
  teacher) and `admin/types` (the copied lookup lists), both delegable. Reads work now; changes wait for
  `Migration:WriteRoutes:PastPapers.Teacher` / `Migration:WriteRoutes:Types` = `Native`, and `SyncLegacyTaxonomy`
  stops once the lists are edited here. See `docs/business/past-papers.md`, "Admin review".
- **A teacher's paper writes (2026-11-16).** `PastPapers/mine/uploads` and add/edit/delete on `PastPapers/mine`,
  forwarded to gama-api until `Migration:WriteRoutes:PastPapers.Teacher` is `Native`, then done here by gama-api's rules
  (uploads signed for the uploader, new ids after the highest, PDF pages and thumbnail via PDFium). `ImportPastPapers`
  stops once that route is `Native`. See `docs/business/past-papers.md`, "Uploading, adding, editing and deleting".
- **A teacher's own papers (2026-11-16).** New `PastPapers/mine` and `PastPapers/mine/{id}` (the "My papers" list and
  the edit form's paper), forwarded to gama-api with the caller's token until `Migration:Routes:PastPapers.Teacher` is
  switched, then read from the copy. The copy now keeps a review's notes as text (gama-api keeps them in a ticket). Submit,
  edit and delete come next. See `docs/business/past-papers.md`, "A teacher's own papers".
- **Search page papers routed (2026-11-16).** The search page's Past Papers and Study Materials tabs and every
  `papers` count in it follow `PastPapers.Website` inside the same cached search proxy; gama-api answers it all while the
  route is `Legacy`. See `docs/business/past-papers.md`, "Native paper page and lists".
- **Past paper copy flags fixed; home paper counts routed (2026-11-16).** The gama-api reader read `tinyint(1)` flags
  as booleans, so every copied paper had `IsPaper`, `IsDeleted` and `FreeAgreement` false; it now reads numbers (re-run
  `ImportPastPapers` and `SyncLegacyTaxonomy`). The home page's paper and study material counts follow the past papers'
  route. Native paper output fixed after a sandbox comparison (exams with status via the exams route, `ownerIdentity`
  from our `Handle`, UTC dates only, season rule, description as written).
- **Native past paper page and lists (2026-11-16).** `NativePastPaperSource` answers the paper page, `tests/search`
  lists (subject and resources directories) and the exam page's paper link from `PastPapers`, in gama-api's exact
  output (`PastPaperOutput`: slugs, sizes, Jalali dates, sort, filters, prices, owner from our users). Off until a
  server sets `Migration:Routes:PastPapers.Website` (`Shadow`, then `Native`); the MCP reads stay `Legacy`. A shadow
  call skips side effects through `MigrationRouter.InShadowCall`. See `docs/business/past-papers.md`, "Native paper
  page and lists".
- **Past paper purchases copied (2026-11-15).** The paper files users bought on gama-api (its `payments`, type 1/2/8/12)
  are copied into `LegacyPastPaperPurchases` and become `ContentPurchases` rows (`PastPaper`, paid by `GamaApi`) once the
  buyer has an account here, so nobody pays twice after the switch. Card, IP and bank columns are never read. Manual
  `ImportPastPaperPurchases` job, daily `LinkPastPaperPurchases`. See `docs/business/past-papers.md`.
- **Past paper tables (2026-11-15).** New `PastPapers`/`PastPaperFiles` tables and a manual Hangfire job
  (`ImportPastPapers`) that copies gama-api's papers into them, read-only on gama-api, keeping every paper's gama-api
  id (links and search ranking depend on it). Nothing reads the tables yet: past papers still come through the proxy
  until a separate switch. Needs `Migration:LegacyDatabase:ConnectionString`. See `docs/business/past-papers.md`.
- **Weekly report (2026-11-13).** A weekly email of the user's practice, plan usage, contributions, school and (teachers)
  downloads and invites, as a plan feature (`FeatureCodes.WeeklyReport`, on when the plan includes it, no quota). Monday
  Hangfire job, one `WeeklyReportLog` row per user and week, a quiet-week reminder at most every 4 weeks, its own opt-out.
  **Off unless `WeeklyReport:Enabled`** (only production sets it). See `docs/business/notifications.md`, "Weekly report".
- **Profile progress and a level fix (2026-11-13).** New `GET identities/profiles/progress` gives the profile page's
  "level up" panel: profile level and quests, points and leaderboard rank, practice streak, and the user's school with a
  shared review goal (counts only, nobody named). Read-only, from data already stored (`ProfileProgressService`). The
  profile level itself was wrong until now: a missing photo or name added score, and Advanced was never reached. See
  `docs/business/identity-and-access.md`, "Profile progress".
- **School members (2026-11-11).** A user can join schools as Teacher, Staff, Student, Parent or Alumni (new
  `SchoolMembers` table, several schools and roles per user), replacing the single `ApplicationUser.SchoolId` (copied
  over by the migration, now legacy). Joining as Teacher/Student/Parent adds that account role (new `Role.Parent`);
  leaving keeps it. School pages list named teachers/staff who opted in and count the rest. Endpoints under
  `schools/member-roles`, `schools/memberships`, `schools/{id}/members`. See `docs/business/schools-directory.md`,
  "School members".
- **School finder API (2026-11-10).** The public school list gained school-type and facility (tag) filters, a map-box
  filter, `rating`/`reviewCount` sorts and `schoolType`/`reviewCount`/`tagIds` on each item, plus three anonymous,
  edge-cached endpoints: `schools/facets` (filter counts and child regions), `schools/map/{z}/{x}/{y}` (tile-based map
  search with exact totals and server-side clusters, replacing the 200-schools-around-a-centre map query that silently
  dropped schools) and `schools/compare` (up to 4 schools with per-topic ratings). See
  `docs/business/schools-directory.md`, "School finder".
- **Delegated admin permissions work for bearer-token users (2026-11-09).** Per-endpoint grants from
  `admin/identities/{userId}/permissions` were saved but only loaded for a cookie sign-in, so a teacher signed in through
  the frontend never got them. `BuildUserClaimsAsync` now loads them on every request, and `GET identities/permissions`
  returns the caller's own area endpoints as `Area.Controller.Action` keys so the admin panel can show only what they
  may open. A grant opens only endpoints marked `[DelegablePermission]` (today the Admin posts and locations controllers), so it can't
  reach user/role/token management. Deleting, enabling/disabling a user and changing their roles/permissions now need the
  admin's authenticator code (step-up), like payouts and refunds. First use: a teacher who manages (fully edits) everyone's posts without being an Admin. See
  `docs/business/identity-and-access.md`, "Delegated admin permissions".
- **Admin usage refund made safe (2026-11-07).** `POST admin/subscriptions/usage/{id}/refund` (PRs #839/#841) broke the
  `staging` build and could refund the same charge any number of times. It now needs a step-up 2FA code, refunds only a
  charge on an active subscription, and goes through the same `RefundQuotaAsync` as the failed-download refund, which
  links each refund row to its charge (`RefundOfLogId`, unique) in one transaction with the credit. See
  `docs/business/subscriptions.md`, "Admin refund of a usage event".
- **Cached proxy for gama-api's public reads (2026-11-01/02).** gama-api can't take a cache, so `SearchController` forwards
  its public reads anonymously and caches them (Redis 5 min, then Cloudflare via `s-maxage=300`, any-origin CORS without
  credentials): search, then the subject directory's paper list (`Search/papers`, 1.4-2.2s uncached, ~10ms cached) and a
  paper's public data (`Search/papers/{id}`). Only allow-listed query parameters reach the cache key; failures are never
  cached. Per-user state stays out of it: `Downloads/papers/{id}/owned` tells a signed-in user which paper files they
  already own, uncached. Trade-off: gama-api counts a view on `tests/{id}`, so only cache misses count views from the
  paper page. See `docs/api/endpoints.md` (SearchController) and `docs/business/content-delivery.md`.
- **Paid AI exam analysis (2026-10-26).** `POST exams/{id}/analysis` gives a student plain-text feedback on their own
  result, paid once (`ExamAnalysis` feature quota, then points; price `ExamAnalysisPoints`, default 100) through
  `IContentPurchaseService`, refunded if the AI fails. The prompt is built only from gama-api's `exams/result/{id}` for
  the caller (new `ICoreProvider.GetExamResultDetailAsync`); the client sends only the exam id. New `ExamAnalysis` table.
  The results page loads `GET exams/{id}/result` (gama-api's result unchanged, plus the saved analysis or its price)
  instead of gama-api directly, so a saved analysis shows without asking again.
  See `docs/business/exams-and-content.md`, "Paid exam analysis".

- **Public exam page data in one call (2026-10-24).** `GET api/v1/exams/{id}` returns gama-api's exam details plus
  the first 5 questions without answers and the source past paper, for the exam page's SEO (most exam pages weren't
  indexed). Samples and paper are cached 6h per exam; the exam itself stays live. See
  `docs/business/exams-and-content.md`, "Public exam page data".
- **Admin dashboard (2026-10-22).** `api/v1/admin/dashboard`: `summary` (what waits for an admin: unread contact us, school
  contributions/images/issues/removals/comments, posts, post comments, payouts; count, new this week, oldest; cached a
  minute, also feeds the admin menu badges), `overview` (sign-ups, paid revenue by kind in USD, subscriptions, daily
  series for a UTC date range) and `referrals` (invite program funnel, top teachers, recent invited sign-ups with a
  possible self-invite flag from hashed networks in `ReferralIpSightings`). Filtered indexes keep the counts to a few
  milliseconds. See `docs/business/admin-dashboard.md`.

- **Teacher invite program: referral commission on subscriptions (2026-10-21).** A teacher joins (`POST referral/join`),
  shares any page with `?invite=CODE`, and earns a percent of every paid new subscription, renewal and plan switch of
  the users who sign up through it, for life. The percent is admin-set (`ReferralCommissionPercent`, default 15) but
  **locked per teacher when they join** (`ReferralMemberships.Percent`): a new teacher is emailed an offer at the current
  percent (`ReferralOfferEmailTemplate`, open `ReferralOfferValidDays`), and a later admin change never touches a teacher
  who already joined. All sign-up endpoints take an optional `referralCode`; the new account is linked once
  (`ApplicationUser.ReferredByUserId`). Earnings go into the existing commission ledger (`Reason = ReferralSubscription`,
  unique `PaymentId`) via a 15-minute job, so the payment code is untouched, and are paid out through the existing payout
  flow. Not handled: refunds (none exist). See `docs/business/referrals.md`.

- **Shared AI provider and a handbook-grounded contact-us reply assistant (2026-10-20).** Text generation now goes
  through one backend entry point, `IAiService.CompleteAsync` (provider `IAiProvider`/`OpenAiProvider`, chosen by
  `Ai:Type`; key in deployment config, never committed). Its first user is `POST admin/tickets/{id}/ai-replies`
  (Generate / Polish), which replaces the frontend's own OpenAI call and sends the support handbook
  (`SupportHandbook.md`) with every prompt so replies can explain real website flows. Other frontend AI features
  still call OpenAI from the Nuxt server and can move onto `IAiService`. See `docs/business/support-and-social.md`.
- **Checkout recovery email with a first-payment discount (2026-10-19).** A user whose first subscription checkout
  expired unpaid gets one email (a new `CheckoutAbandoned` nudge, run first in the nudge job) with a link to a
  frontend `/offer` page; redeeming opens a Stripe checkout for the same plan and interval with a `duration=once`
  coupon already applied, so renewals stay full price and quota is unchanged. Stopped for anyone who has subscribed
  since (an Active subscription or any paid first payment), who is mid-checkout, or who opted out; at most 2 per user,
  30 days apart, one per user however many checkouts they abandoned. New `CheckoutRecoveryOffers` table, two admin
  settings (`CheckoutRecoveryDiscountPercent`, `CheckoutRecoveryOfferDays`), two endpoints
  (`subscriptions/checkout-offers/details`/`redeem`). The template is seeded **inactive**; an admin turns it on. A
  restricted Stripe key needs Coupons (write). See `docs/business/notifications.md`, "Checkout recovery", and
  `docs/business/subscriptions.md`, "Checkout recovery discount".
- **A paid checkout no longer depends on the customer coming back (2026-10-18).** Only the browser's
  `/payments/{id}/verify` redirect used to complete a Stripe checkout, so a customer who paid and left before it
  loaded was charged and got nothing. Stripe's `checkout.session.completed` webhook and an hourly
  `CompletePendingPayments` sweep now complete it through the same `VerifyPaymentAsync` (first arrival wins,
  later ones answer success without granting again), and `checkout.session.expired` closes abandoned checkouts as
  `Failed`. Verify also now checks the payment's owner and that the Stripe session is the one created for it, and
  the points top-up grant is guarded against a concurrent confirmation. The Stripe webhook endpoint must be
  subscribed to the four checkout events (`docs/deployment/configuration.md`). See
  `docs/business/payments-and-points.md`, "Who confirms a payment".
- **MCP exam import: PR review fixes for the guided prompts (2026-10-10).** Sign-out reports `logoutFailed` when
  gama-api doesn't confirm the logout, and deny-lists the connection's gama-api token (`IsSignedOutAsync`, fails
  closed), so its figure upload links stop working too. My exams refuses a token without a readable `user_id`
  instead of listing everyone's exams to staff. The directory search matches the paper's own session and year,
  takes the last year-like number (a syllabus code such as 2058 comes first) and retries without it, searches titles
  by a word that isn't a paper type and refuses a query of paper types only (`searchTooBroad`); paper ID or search
  is decided in `SearchPapersAsync` (`ExamImportPaperSearchDto`). The review carries the AI-written answer count
  (`aiAnswers`) and sends the remaining list once (`remaining`, `<remaining>`). `set_exam_details` answers a detail
  to pick or an existing draft as a typed `ExamImportDetailsResultDto`, not a failure; an exam's status comes as a
  word (`state`) and the statuses, issue codes and sessions are shared DTO constants. Unit tests in
  `src/Test/ExamImport`. See `docs/business/exams-and-content.md`.
- **MCP exam import: guided prompts, "gamatrain exams" (2026-10-10).** The connector now runs the conversation the
  same way in every assistant: the user types "gamatrain exams" (or the MCP prompt `exams`, a slash command in Claude
  Code), and every flow tool's answer ends with the next step, an `ask` (question, options, at most one field, each
  option's tool call) or the AI's own work (`next`), built in `Presentation/Mcp/ExamImportFlow.cs`; the guide was
  rewritten so the AI shows an ask word for word and never makes up options. New tools: `open_exams` (the entry and
  Home; replaces `session_status`), `search_papers` (every user since 2026-10-14, staff only before: a paper ID, or every word of the title through gama-api's
  paper search, `Core:Search`), `open_review` (one flagged question at a time; the AI passes back the save rows, nothing
  is stored), `list_my_exams` (`GET exams`, `Core:Exams`, with the caller's gama-api `uid`, new
  `IIdentityService.GetLegacyJwtUserIdAsync`) and `sign_out` (`IMcpAuthorizationService.SignOutAsync`: the connection
  goes on a deny-list in the cache until it expires and its gama-api session ends; `/mcp` then answers 401).
  `set_exam_details` checks the details without saving (`confirmed=false`, the details card) and asks the user to pick
  a missing or invalid one from gama-api's list (`pick` + `options`, a typed `ExamImportDetailsResultDto`); `publish_exam`, `discard_draft` and `sign_out` ask
  when called without `confirmed`. See `docs/business/exams-and-content.md`, "Guided prompts".
- **MCP exam import: new AI instructions and a paper type filter (2026-10-10).** The import guide
  (`ExamImportGuide.md`) and the tool descriptions now have the AI write a worked solution for every question
  (solving it itself, flagged for review, where the mark scheme has none, instead of asking), read the duration
  from the cover or estimate it without asking, always look for the matching past paper of a user's file, move
  the text of a picture into the question text, remove watermarks and size every figure of a paper to one scale.
  `find_past_papers` takes the paper type (`paperId`, turned into gama-api's `test_type` classification with the
  same title) and a `page`. See `docs/business/exams-and-content.md`, "Exam import through the MCP connector".
- **MCP is its own presentation layer (2026-10-09, PR review).** The MCP tools, widget, pages, `McpToken` handler and
  OAuth `McpController` moved from `Presentation/Api` to the new project `Presentation/Mcp` (references
  `Application/Interface` and the view models only, like the REST API). The API's `Startup` calls `AddGamaMcp()` and
  `MapGamaMcp()`; nothing else about the API changed.
- **MCP exam import saves straight into the gama-api draft (2026-10-09, PR review).** The import no longer keeps a
  copy of the draft here: `set_exam_details` creates (or changes) the draft exam on gama-api and returns its `examId`,
  `save_questions` creates/changes the questions on gama-api and adds them to that draft within the tool call,
  `add_figure` uploads the image to gama-api and returns its file key, and the preview reads the draft back. Removed:
  the `ExamImports`/`ExamImportFigures` tables and their migration (never deployed), the stored gama-api token, the
  Hangfire upload job with its 21 s/61 s waits (gama-api's rate limits are handled on its side), the daily
  `RemoveStaleExamImports` job, `Mcp:ImportRetentionDays`, the `/mcp/preview` pages and the tools `start_new_import`,
  `review_summary`, `submit`, `submission_status`, `retry_failed` (14 tools now). The second copy is what caused the
  review's correctness bugs (an edited question never re-uploaded, a skipped one still published, a discard that
  could delete a published exam, retried non-idempotent creates, lost parallel batches); each now acts on gama-api
  directly, and every tool checks the exam is the caller's unpublished draft. Exam details are given whole every time,
  so a changed board, grade or course can't keep a stale subject. See `docs/business/exams-and-content.md`, "Exam
  import through the MCP connector".
- **MCP exam import from a paper on gamatrain, for staff (2026-10-08).** gama-api admins and sub-admins (JWT group 1/7,
  reported as `staff` by `session_status`) sign in like teachers and get two more tools (19 in all):
  `list_recent_papers` (the latest papers; the directory's since 2026-10-14, `GET tests` before) and `load_paper`, which sets the exam details from the paper
  (no confirmation with the user, unlike a file the user hands over) and gives gama-api's temporary download link to
  each of its files (question paper PDF/Word, mark scheme, extras) for the AI to read. A file gets a link only when it
  is free for the caller or they manage the paper, because gama-api treats a download from this API's address as a
  purchase this API already charged. Staff also skip the one-unpublished-draft question (gama-api limits only teachers
  and students). Run end to end against the local gama-api stand-in. See `docs/business/exams-and-content.md`, "From
  a paper on gamatrain".
- **MCP exam import, with its own OAuth server (2026-10-08).** Teachers import a past paper (PDF/Word) and its mark
  scheme into gama-api as questions and a draft exam by talking to an AI assistant (ChatGPT, Claude, Codex) connected
  to the new MCP server at `/mcp` (`ModelContextProtocol.AspNetCore` 2.2.0, stateless Streamable HTTP, 17 tools in
  `Presentation/Api/Mcp/ExamImportTools.cs`). It replaces the separate Python service `gamatrain-exam-tools`. The AI
  reads the paper and cuts the figures; this backend only stores what it hands over, checks it against gama-api's
  rules, previews it and uploads it in a Hangfire job (rate limited to gama-api's one question per 20 s, resumable
  after a restart, stoppable by a discard). MCP clients sign in through new OAuth 2.1 endpoints (`McpController`:
  RFC 8414 metadata, dynamic registration, PKCE) whose sign-in page uses the gama-api login; the access token is the
  teacher's gama-api JWT protected with Data Protection and accepted on `/mcp` only (new `McpToken` scheme). New
  tables `ExamImports`, `ExamImportFigures` (migration `AddExamImports`), config `Mcp:*` and eight `Core:*` URLs,
  daily job `RemoveStaleExamImports`. Run end to end (including the official MCP Python SDK client) against a local
  stand-in for gama-api only; a real create/publish on core.gamatrain.com still needs a teacher account to test. See
  `docs/business/exams-and-content.md`, "Exam import through the MCP connector", and `docs/api/authentication.md`,
  "MCP connector (OAuth)". Found on the way: `CreateUnitOfWork()` gives a new `DbContext` per call (corrected in
  `CLAUDE.md` and the architecture docs, which said one scoped context is shared).
- **Admin 2FA setup needs an emailed code (2026-10-07).** `POST admin/twofactor/setup` now takes a 6-digit code sent by
  `POST admin/twofactor/setup/email-code` to the admin's confirmed email, so a stolen password alone can't enrol an
  attacker's authenticator. See `docs/business/identity-and-access.md`.
- **Commission payouts through Stripe Connect (2026-10-07).** Owners can set up a Stripe Express account
  (`POST commissions/payout-account/onboarding`, Stripe-hosted onboarding, cross-border via the `recipient` agreement)
  and request a `StripeConnect` payout. It still needs an admin: approving it (with the admin's authenticator code)
  sends a Stripe Transfer from the platform balance and marks it Paid. Fixed per-payout idempotency key plus a
  lookup by transfer group, so a retry can't pay twice. Manual payouts stay as the fallback. New table
  `UserPayoutAccounts`, `CommissionPayouts.Method` (migration `StripeConnectPayouts`). Requires Connect enabled on the
  Stripe account. See `docs/business/content-delivery.md`, "Stripe Connect payouts".
- **Commission payouts (2026-10-07).** Content owners can now be paid their commission: `GET commissions/balance`,
  `POST commissions/payouts` (amount ≥ the payout threshold, one open request at a time), then an admin approves
  and later confirms the transfer with its reference (`PATCH admin/commissions/payouts/{id}/approve|reject|paid`).
  Every admin decision needs the admin's authenticator code, and the row records which admin approved, paid or
  rejected it and when. The transfer itself is manual. The minimum request can't go below $100. The owner gets an email
  when the request is received and when the transfer is confirmed (two admin-editable templates). New table
  `CommissionPayouts` (migration `CommissionPayouts`).
  See `docs/business/content-delivery.md`, "Payouts".
- **Authenticator (TOTP) two-factor for sensitive admin actions (2026-10-07).** Admins can link Google
  Authenticator (or any TOTP app) via `api/v1/admin/twofactor` (setup → enable, disable, another admin's reset).
  A protected action requires the caller's current code (`ITwoFactorService.VerifyCodeAsync`); codes are single-use
  and wrong codes are capped (5 per 15 min). Not a login factor. Built on Identity's authenticator provider, no
  schema change. First user: commission payout decisions. See `docs/business/identity-and-access.md`.
- **Admin ticket list: filters, and no more unread-first sort (2026-10-06).** Opening a ticket marked it read and dropped
  it below every unread one (often to another page), so an admin who left to check something came back to a list where
  the ticket had moved. The list is now plain latest-activity-first; `GET admin/tickets` gained `unread` (true/false), `search`
  (subject/name/email, or a ticket number), `email` and a `startDate`/`endDate` range. Index swapped to
  `IX_Tickets_LastActivityDate` (migration `TicketLastActivityIndex`). See `docs/business/support-and-social.md`.
- **Admin ticket list really sorts by latest activity now (2026-10-05, follow-up to #724).** `FilterListAsync` re-ordered
  every query by `Id desc` when no sort was requested, discarding the service's own `OrderBy`. So `/admin/contact-us`
  showed the newest *created* ticket first, not the one with the newest reply, and #724's sort never took effect in
  production. `FilterListAsync` now keeps a pre-ordered query when no `SortFilter` is sent, and the ticket lists ignore
  client sorts. Only the two ticket lists pre-order before `FilterListAsync` today, so no other endpoint's order changes.
- **Google sign-in token is now verified (2026-10-05, security).** `POST identities/tokens/google` accepted any token
  whose issuer claim said Google: no signature, audience or expiry check, so a hand-written token signed in as (or
  created) any email, a full account takeover. It now uses `GoogleJsonWebSignature.ValidateAsync` against
  `Authentication:Google:ClientId` and requires `email_verified`. Google-created users are `EmailConfirmed`. The
  legacy `legacy-auth/google` path was not affected. See [`docs/api/authentication.md`](docs/api/authentication.md).
- **Ticket system review fixes (2026-10-05, PR #724).** Security: a customer could reply into any ticket (no
  ownership check on `POST tickets/{id}/replys`); an account with an unconfirmed email could read every anonymous/emailed
  ticket from that address (tickets now match by email only when it's confirmed, via a new `EmailConfirmed` claim); the
  confirmation email put the sender's raw HTML into a mail from our domain (now sanitized); the inbound-email sender check
  was a substring match. Also fixed: viewing a ticket *toggled* the admin read flag (now marks it read, and only on the admin
  side), the admin list's new index direction now matches its sort, reply + ticket activity are saved together, ticket delete
  wasn't awaited and left reply files behind, replies had no order, and inbound attachments were downloaded then dropped.
  See [`docs/business/support-and-social.md`](docs/business/support-and-social.md).
- **User HTML is sanitized on write (2026-09-21).** Before this nothing cleaned post bodies or contact tickets on the way
  in, while the frontend renders them with `v-html` in many places (stored XSS, including into admin sessions via the
  contact-us modal). `HtmlSanitization` now cleans post title/summary/body/translations and ticket/reply content with a
  whitelist tuned to the editor and exam layout (SVG diagrams, `math-tex` formulas, styled tables kept; scripts, event
  handlers, forms, `javascript:`/non-image `data:` URLs, overlay CSS removed). Adds the `HtmlSanitizer` package and bumps
  `AngleSharp` 1.4.0 → 1.7.2 (needed by it; also used by the exam export code — re-check exports). Content stored before this
  is not rewritten. See [`docs/architecture/cross-cutting-concerns.md`](docs/architecture/cross-cutting-concerns.md).
- **Post moderation simplified + "blog" renamed to "post" (2026-09-21)** — **breaking API change, signed off by
  the owner.** There is no "blog" concept in this system, so every blog-named code element is now "post"
  (`PostsController` ×2, `IPostService`/`PostService`, `Dto.Post`/`ViewModel.Post`, `ItemType.Post`) and the
  routes moved: `api/v1/blogs/**` → `api/v1/posts/**` (no doubled `posts/posts`), `api/v1/admin/blogs/**` →
  `api/v1/admin/posts/**`. Posts/comments no longer use the `Contribution` workflow: `Post`/`PostComment` carry a
  `Status` (Draft/Review/Confirmed/Rejected) and `RejectionComment`; anyone can post, admins approve/reject.
  Removed all `contributions*` post/comment routes; added `posts/mine`, `POST/PUT posts`, admin post
  list/detail/confirm/reject and admin `posts/comments` list/confirm/reject. The admin application-settings
  fields `PostContributionConfirmationEmailTemplate`/`PostCommentContributionConfirmationEmailTemplate` became
  `PostConfirmationEmailTemplate`/`PostCommentConfirmationEmailTemplate` (migration
  `RenamePostConfirmationEmailTemplateSettings` renames the stored rows so nothing resets to the default).
  Migration `AddStatusToPostAndPostComment` folds pending post Contributions into the new tables without deleting
  anything (pending *edits* of already-live posts are the one thing not carried over). A user's edit of their own
  `Confirmed` post now sends it back to review (hidden until re-approved). `ItemType.Post`'s public identifier is now `"post"`, which the sitemap generator (`GlobalService.GenerateSiteMapAsync`,
  daily) uses for both the URL (`https://gamatrain.com/post/{id}/{slug}`) and the file name (`sitemap-post{n}.xml`,
  was `blog`); the generator wipes and rewrites the sitemap folder on each run, so old `sitemap-blog*` files
  disappear at the next run — redirect the old `/blog/**` URLs (Cloudflare) to `/post/**`.
  The frontend must migrate. See [`docs/business/exams-and-content.md`](docs/business/exams-and-content.md), "Posts".
- Fixed `ImportLocations` migration batching (SQL Server error 701 on constrained instances).
- Full documentation system created (this file, `docs/`, `CLAUDE.md`, updated `README.md`/`CONTRIBUTING.md`) — 2026-07-10.
- **Resolved** the school "rate vs. rank" conflation: the schools list/details APIs now expose a
  genuine `Rating` field (0-5, `null` if no reviews) computed live from
  `AVG(SchoolComments.AverageRate)`, replacing the removed, mis-scaled `reviewScore` field.
  `Score`/`CountryRank`/`StateRank`/`CityRank` (internal ranking) are unchanged. See
  [`docs/business/school-scoring-analysis.md`](docs/business/school-scoring-analysis.md) — 2026-07-10.
- **Fixed** a school's first approved comment not setting its `Rating`: the running totals it's
  computed from start `NULL`, and `NULL + x` stayed `NULL` until the next app restart's recompute.
  Now coalesced to 0 — 2026-09-27.
- **Follow-up**: the internal ranking value (previously named `Score`) was renamed to `RankScore`
  (DB column + entity property, via migration `RenameScoreToRankScore`) since the shared "Score"
  word had become ambiguous next to `Rating`. It's no longer exposed via the public API at all (the
  school list previously still returned it as `score`). The `hasScore` list filter, which never
  actually checked `Score`/`RankScore` (it filtered by whether a school has reviews), was renamed to
  `hasRating`. See `docs/business/school-scoring-analysis.md` — 2026-07-10.
- **Follow-up 2**: the public rating field itself was renamed `Rate` → `Rating` (and `hasRate` →
  `hasRating`) — "rate" reads as a ratio/frequency (interest rate, conversion rate) in English,
  whereas "rating" is the standard term for a user-given star value (matches Google/Yelp/Amazon
  convention); no migration needed since it's computed live, not a DB column. — 2026-07-10.
- **Connections API fixes and CoreId-aware resolution** (2026-07-11 — see
  `docs/business/support-and-social.md`'s Connections section): `ConfirmFollowRequestAsync` no
  longer silently rejects a follow request it's supposed to confirm (was setting `Rejected` instead
  of `Confirmed`). All `users/{id}/...` connection endpoints accept an optional `idType` query
  param (`Id` default or `CoreId`, resolved via `IIdentityService.ResolveUserIdAsync`/
  `ResolveUserIdsAsync`) so a caller that only knows a legacy gama-api `CoreId` doesn't need a
  separate lookup first. New `POST connections/status` bulk-checks follow state for a list of
  users, for correct Follow/Following button UX.
- **Temporary legacy-auth bridge added** (2026-07-11 — see
  [`docs/api/authentication.md`](docs/api/authentication.md)'s "Legacy-auth bridge" section and
  [`docs/business/identity-and-access.md`](docs/business/identity-and-access.md)'s matching
  section): `LegacyAuthBridgeController` (`api/v1/legacy-auth`) proxies gama-api's
  login/register/recovery/googleAuth so the frontend can migrate off the old backend incrementally.
  `login`/`google` sync/link the local user (by `CoreId` → email → phone) and hand gama-api's own
  token back to the frontend **unchanged** — no gamatrain-back token is minted for this flow.
  `TokenAuthenticationHandler` now accepts that same gama-api JWT directly as an alternate
  `Authorization` credential (`ITokenService.VerifyLegacyTokenAsync`, resolved via `CoreId`), so the
  frontend holds exactly one token, identical to what it already gets from gama-api today, and
  gama-api needs zero code changes. Every code path accepting a gama-api JWT (this bridge, and the
  pre-existing `tokens/old`) now **cryptographically verifies its HS256 signature** against a new
  `Core:JwtSigningSecret` (real key, obtained from the gama-api team, not yet populated anywhere) —
  closing a real forgeable-token gap that existed in `tokens/old` before this change and that an
  earlier revision of this bridge would have inherited/widened. Trade-off: `tokens/revoke` (this
  backend's own store) can't touch a legacy-bridge session, since JWTs are stateless here — use
  the bridge's own `GET logout` instead (added 2026-07-13, see below) to end one early. Session
  lifetime is otherwise governed by gama-api's own token expiry, not this app's configurable token
  lifespan. `register`/`recovery` are pure passthroughs (gama-api never returns a token for those
  flows). Entirely temporary — this whole bridge, plus the pre-existing `tokens/old`, is meant to
  be deleted once the frontend fully migrates off gama-api.
- **Legacy-auth bridge logout added** (2026-07-13 — see
  [`docs/api/authentication.md`](docs/api/authentication.md)'s "Legacy-auth bridge" section):
  `GET legacy-auth/logout` proxies gama-api's own `GET /users/logout` (`Core:Logout` config,
  bearer-auth), relaying the caller's raw legacy JWT straight from the `Authorization` header. Pure
  passthrough like `register`/`recovery` — this backend never stored the token, so gama-api is the
  one actually invalidating the session; this is the one legacy-bridge operation that *does* end a
  session early, closing the gap called out in the entry above.
- **Content delivery & owner commissions added** (2026-07-13 — see
  [`docs/business/content-delivery.md`](docs/business/content-delivery.md)): new `POST downloads`
  resolves a download URL from one of gama-api's three legacy endpoints, selected by a new,
  dedicated `DownloadContentType` enum (exactly `PastPaper` → `/tests/download`, `Multimedia` →
  `/files/download`, `Exam` → `/exams/download`) — deliberately separate from the broader
  `ContentType` (which also has a `Test` member relevant only to the unrelated `games/spends`
  endpoint), so this feature's Swagger schema only ever advertises the 3 values it actually
  supports, via a new `IContentDeliveryProvider`/`ContentSource`-keyed provider, mirroring the
  payment-gateway provider pattern. Only `PastPaper` reports a price/owner — that charges the
  existing quota-then-points path only if gama-api hasn't already marked the download as paid, and,
  only if that charge succeeds, accrues a commission to the content's owner (resolved from
  gama-api's `CoreId`) in a new `ContentOwnerCommission` ledger, deliberately separate from both the
  points wallet and subscription quota. `Multimedia`/`Exam` report neither, so they're
  unconditionally free through this endpoint. Commission percent and a payout-eligibility threshold
  are admin-configurable via `ApplicationSettings`; the points-to-USD rate is a fixed first-phase
  constant (100 points = $1). Payout itself (crossing the threshold) is explicitly out of scope for
  this phase — no payout mechanism or paid-status column exists yet (Stripe is the intended rail
  per 2026-07-14 direction, likely alongside other methods, but not built).
- **Content-owner commission report added** (2026-07-14 — see
  [`docs/business/content-delivery.md`](docs/business/content-delivery.md)'s "Commission report"
  section): two read-only list endpoints over the `ContentOwnerCommission` ledger above, on a
  dedicated `CommissionsController` (deliberately not nested under `DownloadsController` — a
  commission's `Reason` is meant to outlive "download" as the only event that earns one) —
  `GET commissions` (`User`, forced to the caller's own rows via `OwnerUserIdEqualsSpecification`,
  no `ownerUserId` field exists on this endpoint's request model at all) and `GET admin/commissions`
  (`Admin`, any/all owners, optional `ownerUserId` filter). Both share
  `IContentDeliveryService.GetContentOwnerCommissionsAsync` and
  `ContentOwnerCommissionListResponseViewModel`; filterable by `startDate`/`endDate`. Still no
  paid/payout state — this is reporting only, ahead of the payout phase noted above.
  `CommissionReason.LegacyContentDownload` was also renamed to `ContentDownload` same day — the
  "Legacy" prefix mislabeled intent, since gama-api is meant to stay as one of potentially several
  permanent content sources, not be retired like the temporary legacy-auth bridge.
- **Quota-based subscription system built** (2026-07-10, phase 1 — see
  [`docs/business/subscriptions.md`](docs/business/subscriptions.md)): `SubscriptionPlan` no
  longer carries a price — pricing moved to `SubscriptionPlanPrice` (regional-pricing-ready,
  gated dormant behind `Subscription:RegionalPricingEnabled`, default `false`) and quotas moved to
  a new `Feature`/`SubscriptionPlanFeature` catalog. Purchasing a plan reuses the existing
  Payment/gateway checkout flow (never the currency→points conversion); `games/spends` now tries
  subscription quota before falling back to wallet points, unchanged for non-subscribers.
  Deliberately deferred: PayPal, native recurring billing, a real FX source for base-currency
  reporting, and in-house pastpaper file serving.
- **Inbound ticket emails no longer degraded to mangled plain text** (2026-07-14 — see
  [`docs/business/support-and-social.md`](docs/business/support-and-social.md)):
  `ResendEmailProvider.ProccessInboundEmailAsync` was reading the received email's `TextBody` —
  Resend's auto-generated plain-text fallback for an HTML email, which flattens `<img>`/`<a>` tags
  to `[url]text` — instead of `HtmlBody`, the actual message. Every inbound HTML email (the normal
  case for anyone using a real email client) arrived in the ticket system already mangled. Now takes
  `HtmlBody`, falling back to `TextBody` only when the sender's email genuinely had no HTML part.
- **Legacy-auth bridge forwards the real client IP to gama-api** (2026-07-17 — see
  [`docs/api/authentication.md`](docs/api/authentication.md)'s "Legacy-auth bridge" section):
  `login`/`google`/`register`/`recovery` were proxied straight through, so gama-api's own
  rate-limiting/fraud checks only ever saw this server's IP, never the actual end user's.
  `IdentityService` now reads the caller's IP off the inbound request and `CoreProvider` sends it as
  a `TRUSTED_FORWARDED_IP` header on those four outgoing calls (`logout` unaffected — gama-api didn't
  ask for it there).
- **Word and PowerPoint exam export rewritten as fully native OOXML; Spire and HtmlToOpenXml both
  fully removed from the solution** (2026-07-16 to 2026-07-17 — see
  [`docs/business/exams-and-content.md`](docs/business/exams-and-content.md)): the `Word` branch of
  `ExamSerivce.ExportExamAsync` builds a `.docx` by hand-emitting `DocumentFormat.OpenXml` elements
  directly (`ExamWordDocumentBuilder.cs`/`ExamWordRichText.cs`) — no HTML-to-OOXML conversion layer
  at all, after HtmlToOpenXml.dll (an earlier intermediate step) proved unable to produce genuinely
  native-quality Word tables (silently applied its own default `TableGrid` style, mishandled
  bare-pixel widths). The `PowerPoint` branch (`ExamPresentationBuilder.cs`) got the same treatment,
  replacing paid Spire.Presentation's `AddFromHtml` — one slide per question after a title/summary
  slide, PresentationML's own `ThemePart`/`SlideMasterPart`/`SlideLayoutPart` hierarchy built from
  scratch, absolutely-positioned shapes instead of flowing tables, options grid as a native DrawingML
  table. Known PowerPoint gap: slides use plain-text runs only (`BuildRichParagraphs`) — no bold/
  italic/color formatting (formulas are handled, see below). Both `Spire.Officefor.NETStandard` and
  `HtmlToOpenXml.dll` package references are
  gone from every `.csproj` and `Directory.Packages.props`. Two OOXML schema traps worth remembering:
  every `w:tbl` needs an explicit `w:tblGrid` right after `w:tblPr` (its absence makes Word silently
  repair/collapse the table on open) and a table cell's content must end with a paragraph, not a
  table (a cell whose last child is a nested `w:tbl` renders as if it broke out of the cell).
  Question/option text can contain MathJax-style `$...$` LaTeX (confirmed from real Core exam data,
  including non-trivial `\begin{gathered}...\end{gathered}` constructs) — a singleton headless-browser
  provider renders these to PNGs using the real MathJax engine inside a headless Chromium tab
  (PuppeteerSharp), since partial-LaTeX .NET parsers failed on the messier real-world formulas; at
  this point Word embedded the resulting PNGs natively and PowerPoint didn't call formula rendering
  at all — both superseded by native `m:oMath` for Word/PowerPoint, see the OMML bullet below.
  Concurrent renders are capped at `Environment.ProcessorCount` via a semaphore so a
  burst of simultaneous export requests queues instead of overwhelming the shared browser process.
  Also fixed in passing: `CoreExamInformationResponse.RemainedSeconds` was typed `bool` but Core
  actually returns a signed integer (broke deserialization for any exam); the QR code data URI had
  an invalid MIME type (`img/png` instead of `image/png`); embedded images were being encoded at
  full source resolution regardless of declared display size, needlessly bloating every export.
- **Pdf exam export rewritten off Spire, reusing the Word pipeline's Chromium instance**
  (2026-07-17): `IMathFormulaRenderProvider`/`MathJaxFormulaRenderProvider` renamed to
  `IHeadlessBrowserRenderProvider`/`HeadlessBrowserRenderProvider` to reflect its now-broader
  responsibility, and gained `RenderPdfAsync` — prints formula-rendered HTML to PDF via Chromium's
  own native print engine (`PrintBackground: true`, A4, 0.5in left/right margins), reusing the same
  singleton browser/concurrency-limiter rather than adding a second Chromium instance or a separate
  PDF library. Pdf is deliberately the one format that still renders from real HTML (originally the
  `exam.word.html` Handlebars template; replaced 2026-09-24 by `ExamPdfHtmlBuilder`, see below) instead of native OOXML —
  PDF is painted pixels, not an editable document, so the "HTML can't produce a genuinely native
  table" problem that motivated the Word/PowerPoint rewrites doesn't apply to it. Watermark for Pdf
  is a `position:fixed` (deliberately, not `absolute` — Chromium's print engine repeats fixed-position
  elements on every printed page) diagonal `<div>` injected before printing, HTML-encoded. See the
  deployment risk noted above — Chromium native libraries are required for Pdf exports (and Word/
  PowerPoint's MathJax formula rendering) to work at all.
- **Word/PowerPoint formulas switched from rasterized PNG to native OOXML Math (`m:oMath`)**
  (2026-07-18, see [`docs/business/exams-and-content.md`](docs/business/exams-and-content.md)):
  motivated by Word/PowerPoint's actual audience being teachers who edit/reuse the export (unlike
  Pdf, read by students) — a raster formula can't be edited, and PowerPoint previously dropped
  formulas entirely (the known gap above). MathJax's existing `tex-svg.js` already emits a hidden
  MathML annotation by default (`assistiveMml:!0`) alongside the SVG it renders, so no separate
  MathJax bundle/render pass was needed; that MathML is converted to OOXML Math via a newly-vendored
  `wwwroot/lib/mathml2omml/mathml2omml.js` (npm `mathml2omml` 0.5.0, LGPL-3.0-or-later, a
  from-scratch reimplementation — deliberately not Microsoft's own `MML2OMML.xsl`, which isn't
  safely redistributable), running in the same headless Chromium page as MathJax, so no new .NET
  dependency. Three real bugs found and patched in the vendored copy by validating against
  `DocumentFormat.OpenXml`'s `OpenXmlValidator` (not just "is this well-formed XML," a materially
  weaker check that missed both): (1) the library's `stringify()` wrote text node content with zero
  XML escaping, producing invalid XML for any formula whose text contained a literal `<`/`&`; (2)
  `addScriptlevel()` added a duplicate, schema-invalid `<m:argPr><m:scrLvl>` for every invisible-
  spacing `mstyle` MathJax emits inside `\begin{gathered}` piecewise constructs; (3) (2026-09-24)
  `textContainer()`'s `mathvariant` branch wrote `w:rPr` before `m:rPr`, combined `m:nor` with
  `m:sty`, and emitted `m:sty m:val="undefined"` for `mathvariant="normal"` (27 validator errors on
  exam 1061) — now `m:rPr` (only `m:nor`) first, then `w:rPr`; exports validate at 0 errors; (4)
  (2026-09-24) content like `37 ms$^{-1}$` (only the script inside the delimiters) produced a
  superscript with an empty base — a dotted placeholder box in Word, exponent detached from "ms".
  `RenderToOmmlScript` now moves the glued word into the formula as its base
  (`$\mathrm{ms}^{-1}$`); any slot still empty gets a zero-width space in the converter. Word inserts
  `m:oMath` as a direct sibling of `w:r` runs, inline with text, same as Word's own equation editor.
  PowerPoint has no such direct slot in DrawingML's `a:p` schema — equations there require the
  `mc:AlternateContent`/`a14:m` markup-compatibility wrapper (PowerPoint 2010+), and each formula
  becomes its own dedicated paragraph rather than staying inline mid-sentence, since AlternateContent
  isn't valid mixed into one paragraph alongside plain runs. Both paths fall back to the previous
  rendered-PNG `<img>` per formula if the MathML→OMML conversion throws. Pdf is unchanged (still
  images, via `RenderFormulasAsync`) since its HTML+Chromium-print pipeline has no OOXML to insert
  native math into anyway.
- **Native recurring billing added for Stripe** (2026-08-10, see
  [`docs/business/subscriptions.md`](docs/business/subscriptions.md)'s "Native recurring billing
  (Stripe)" section): a Stripe subscription purchase now auto-renews by default via a real Stripe
  Subscription (Checkout `Mode = "subscription"`) instead of staying a one-time charge —
  `SubscriptionPlanGatewayMapping` (built 2026-07-10, unread until now) is finally consumed. A new
  `IRecurringPaymentGatewayProvider` capability (gateway-parameterized, only Stripe implements it —
  GamaTrain's crypto wallet has no saved-payment-method concept and never will) backs a new
  `[AllowAnonymous]` `POST payments/webhooks/{gateway}` receiving Stripe's `invoice.paid`/
  `customer.subscription.deleted` events, signature-verified against a new
  `PaymentGateway:Stripe:WebhookSecret` secret. Renewal extends the *same* `UserSubscription` row
  (no new row per period) and resets its quota; idempotency against webhook redelivery reuses
  `Payment`'s existing `(TransactionId, Gateway)` unique index. Dunning relies entirely on Stripe's
  own Smart Retries — no hand-rolled retry logic. This phase only reacted to the gateway's own
  end-of-subscription event — user-initiated cancellation was a separate follow-up (below).
- **User-facing subscription cancellation added** (2026-08-11, issue #536, see
  [`docs/business/subscriptions.md`](docs/business/subscriptions.md)'s "User-facing subscription
  cancellation" section): `POST subscriptions/me/cancel` / `POST subscriptions/me/resume` —
  cancel-at-period-end (not immediate; no refund needed, quota stays usable until `ExpirationDate`).
  Two new `UserSubscription` columns, `ExternalSubscriptionId` (the gateway's own recurring-subscription
  id, captured at activation time — closes the earlier gap where nothing stored it) and
  `CancelAtPeriodEnd`, both now also exposed as `autoRenews`/`cancelAtPeriodEnd` on `GET
  subscriptions/me`. Both actions send a confirmation email (two new `ApplicationSettingsDto`
  templates, admin-editable) via the same Hangfire `BackgroundJob.Enqueue` pattern used everywhere
  else in this codebase — enqueued from `SubscriptionsController`, not `SubscriptionService`, keeping
  Hangfire out of the Application layer.
- **Admin visibility/management of user subscriptions added** (2026-08-12, see
  [`docs/business/subscriptions.md`](docs/business/subscriptions.md)'s "Admin visibility/management
  of user subscriptions" section): before this, the admin `SubscriptionsController` only managed the
  catalog (plans/features/prices/gateway-mappings) — zero way to look up a user's subscription(s) or
  act on one for a support case. New `api/v1/admin/subscriptions/users` endpoints: list/detail
  (read-only, exposes `externalSubscriptionId`/`gateway` unlike the self-service response), a comped
  `grant` (creates+activates a subscription immediately, bypassing payment), an immediate `revoke`
  (distinct from the user-facing cancel-at-period-end flow — terminates the gateway-side subscription
  first via a new `IRecurringPaymentGatewayProvider.TerminateSubscriptionAsync`, Stripe:
  `SubscriptionService().CancelAsync`), and `extend` (pushes `ExpirationDate` forward, local-only).
- **Plan upgrade/downgrade with proration added** (2026-08-12, issue #554, see
  [`docs/business/subscriptions.md`](docs/business/subscriptions.md)'s "Plan upgrade/downgrade with
  proration" section): `POST subscriptions/me/switch` (Stripe-recurring only). Backend decides
  upgrade-vs-downgrade by price comparison — an upgrade applies immediately (Stripe invoices the
  prorated difference now); a downgrade is deferred to the current period's end via a Stripe
  **Subscription Schedule** (a bare `ProrationBehavior=none` update does not defer *when* a price
  change applies, only whether a proration invoice line is generated — verified against Stripe's
  docs). Two new `UserSubscription` columns, `PendingSwitchSubscriptionPlanId`/
  `PendingSwitchPricePaid`, applied by `RenewSubscriptionAsync` at the next renewal boundary.
  `CancelSubscriptionAsync`/`ResumeSubscriptionAsync`/`TerminateSubscriptionAsync` were retrofitted
  to be schedule-aware; live verification against real Stripe test-mode objects caught and fixed a
  real bug where an early version of `ResumeSubscriptionAsync` unconditionally released any attached
  schedule, silently destroying a legitimately-pending downgrade. A pending downgrade is exposed on
  `GET subscriptions/me` and the admin equivalent as `pendingSwitchPlanId`/`pendingSwitchPlanTitle`
  (added right after initial ship, once frontend work surfaced needing it for a status badge).
- **Self-service subscription history added** (2026-08-13, see
  [`docs/business/subscriptions.md`](docs/business/subscriptions.md)'s "Self-service subscription
  history" section): `GET subscriptions/me/history` (paged, newest first) — the caller's own past
  `UserSubscription` rows, `Status` Expired or Cancelled only (`Pending`/`Active` excluded, the
  latter already being `GET subscriptions/me`'s job). No new entity/migration — reuses the existing
  `UserIdEqualsSpecification`/`UserSubscriptionStatusEqualsSpecification` composition already used
  by the admin listing, projected into a new self-service-only `UserSubscriptionHistoryDto` (no
  `UserId`/`UserEmail`/`ExternalSubscriptionId`/`Gateway`, same admin-only fields excluded from
  `subscriptions/me`).
- **Consumption history & admin usage reporting added** (2026-08-13, see
  [`docs/business/subscriptions.md`](docs/business/subscriptions.md)'s "Consumption history & admin
  usage reporting" section): new `SubscriptionQuotaConsumptionLog` table, one row per successful
  `ConsumeQuotaAsync` call (deliberately no FK to `UserSubscriptionQuota`, since plan switches
  delete/re-snapshot that table's rows and would otherwise wipe history). Log write is best-effort,
  isolated in its own `try`/`catch` so a logging failure can never turn an already-committed quota
  decrement into a reported failure. Two new admin endpoints: `GET admin/subscriptions/usage` (raw
  event log, filterable) and `GET admin/subscriptions/usage/aggregate` (per-feature totals for a date
  range, per-user or global depending on whether `userId` is supplied). Self-service surfaces
  (`subscriptions/me`, `subscriptions/me/history`) are unaffected — this is admin-only reporting.
- **Resolved gap: subscription quota now scales with billing interval** (2026-08-13, see
  [`docs/business/subscriptions.md`](docs/business/subscriptions.md)'s `SubscriptionPlanFeature`
  section): previously `SubscriptionPlanFeature.Limit` was plan-wide only — buying the Annual
  variant of a plan granted the exact same per-feature limit as Monthly, just for a longer period,
  under-rewarding longer commitments. `SubscriptionPlanFeature` now carries a `BillingInterval`
  column (unique on `SubscriptionPlanId, FeatureId, BillingInterval`), so an admin can set a
  different explicit limit per interval a plan is sold at — no automatic multiplier, and still never
  keyed by `Price`/`Currency` (that invariant is unchanged, see CLAUDE.md). Ripples through
  `SubscriptionQuotaService.CreateQuotasAsync` (now resolves the snapshot at the subscription's own
  interval) and the upgrade-suggestion response (`Limit`/`Description`/`PooledFeatureCodes`/
  `FeatureGroups` moved from the top-level suggestion down into each `Prices` entry, since a plan's
  quota can now differ per interval) — a public response shape change for
  `games/spends`/downloads' `upgradeSuggestions` payload, plus the admin `plans/{id}/features`
  request/response shape (`limit` → `limits: [{ billingInterval, limit }]`). Migration
  `AddBillingIntervalToSubscriptionPlanFeature` backfills every existing row across each plan's
  currently-sold intervals with its existing flat limit, so there's no behavior change until an
  admin edits per-interval numbers going forward.
- **Follow-up**: `GET subscriptions/me` now also surfaces each quota bucket's `planLimits: [{
  billingInterval, limit }]` — the current plan's own limit at every interval it's sold at, fetched
  live (not snapshotted), alongside the subscriber's own `limit`/`used`/`remaining`. Lets a client
  show "you're on Monthly: 50, this plan's Annual: 600" directly on the subscription screen.
  Also added an optional `subscriptionPlanId` filter to `GET admin/subscriptions/prices`, wiring up
  a `PlanIdEqualsSpecification` that already existed but was unused.
- **Fixed bug: content downloads consumed a flat 1 unit of subscription quota regardless of the
  file's price** (2026-08-14, see
  [`docs/business/content-delivery.md`](docs/business/content-delivery.md)'s "Charge:
  quota-then-points" section and [`docs/business/subscriptions.md`](docs/business/subscriptions.md)'s
  "Quota consumption and the points fallback" section). `GameService.SpendPointsAsync` hardcoded
  `Amount = 1` on every `ConsumeQuotaAsync` call, so a subscriber's monthly download allowance
  drained by exactly 1 per download no matter whether the file cost 1 point or 500.
  `SpendPointsRequestDto` now carries a separate `QuotaAmount` (default `1`) alongside `Points`;
  `ContentDeliveryService` sets it to the same gama-api-reported price already used for the wallet
  fallback. `games/spends` deliberately keeps the flat-1 behavior (its `Points` is client-supplied,
  never verified against gama-api, so trusting it for quota too would let a caller drain a feature's
  whole allowance in one call). Not a reintroduction of "quota never derived from payment amount" —
  that rule covers the plan's own `Limit` vs. the subscription's paid price; this is how much of that
  fixed limit one action draws down, scaled by the *content's* price (see CLAUDE.md).
- **Added: dunning visibility via `invoice.payment_failed`** (2026-08-14, see
  [`docs/business/subscriptions.md`](docs/business/subscriptions.md)'s "Dunning visibility"
  section). Found while auditing which subscription lifecycle actions (cancel, resume, admin revoke,
  upgrade, downgrade) actually depend on a webhook to complete — cancel and downgrade both correctly
  do (by design); the one genuine gap was `invoice.payment_failed`, which wasn't recognized at all
  (not even an enum member), so a failed renewal charge was completely invisible locally for the
  entire length of Stripe's retry window (can run for weeks). Fixed as visibility-only, not an
  access-control change: new `UserSubscription.LastPaymentFailedDate` column (migration
  `AddLastPaymentFailedDateToUserSubscription`), stamped by a new `RecurringWebhookEventType.
  PaymentFailed` → `PaymentService.HandlePaymentFailedAsync`, cleared back to `null` on the next
  successful `RenewSubscriptionAsync`. Exposed on `GET subscriptions/me` and the admin subscription
  endpoints. `Status`/`ExpirationDate`/quota are completely unaffected — "Dunning is entirely
  Stripe's" (no hand-rolled retry/grace-period logic) is unchanged. Verified live against a local SQL
  Server and the real running API using a Stripe.net-signed synthetic webhook event (no real Stripe
  account involved). Also documented a previously-dangling "Trial periods backlog item" code-comment
  reference (still out of scope, just now actually written down in the "Deliberately out of scope"
  list).
- **Fixed bug: a user could end up with two simultaneously Active, independently-billed
  subscriptions** (2026-08-15, found live in production - a user with both Alpha and Beta
  Active at once, both real, auto-renewing Stripe subscriptions each charging the card on
  its own schedule). See
  [`docs/business/subscriptions.md`](docs/business/subscriptions.md)'s "Purchase → verify →
  activate lifecycle" and "Quota consumption and the points fallback" sections.
  `PurchaseSubscriptionAsync` now rejects (`OperationResult.Duplicate`) if the caller
  already has an Active subscription - a server-side backstop, not just a frontend
  convention, since nothing previously stopped a second purchase while one was already
  Active. (Superseded 2026-08-16, same PR #575 - see the "merged purchase/switch" entry
  below: this outright rejection was the first cut, later changed to delegate to a switch
  instead of just rejecting.) Root cause: the quota-exhausted/insufficient-balance response
  (`ConsumeQuotaResponseDto`/`SpendPointsResponseDto`/`DownloadContentResponseDto` and their
  ViewModels) gave a client acting on `UpgradeSuggestions` no way to tell "I already have a
  subscription, route this as a switch" from "I have nothing, this should be a fresh
  purchase" - especially risky since the upgrade-suggestion card is deliberately
  schema-compatible with the general "subscribe to this plan" card, inviting shared-component
  reuse. Fixed by adding `Reason`/`CurrentSubscriptionId`/`CurrentPlanId`/`CurrentPlanTitle`
  to that response, threaded through `GameService.SpendPointsAsync`,
  `ContentDeliveryService`'s two download paths, `POST v2/games/spends`, and
  `POST downloads`. Verified live: the purchase guard rejects with zero side effects (no
  duplicate row created), and the new response fields correctly resolve for both the
  `NoActiveSubscription` and `QuotaExhausted` cases against a real local SQL Server.
- **Fixed bug: a genuine duplicate/concurrent plan-switch request could double-charge a card**
  (2026-08-16, same PR #575 as the item above - found while reasoning through the upgrade billing
  math with the user). `SwitchSubscriptionPlanAsync`'s immediate-upgrade path bills synchronously
  (`ProrationBehavior = "always_invoice"`), but `StripePaymentGatewayProvider.RequestOptions` mints a
  fresh idempotency key on every access, so Stripe had no way to recognize a double-click/retry as the
  same operation - and the gateway call happened before any local write, so even a correct DB-level
  check couldn't have prevented the second real charge. Fixed with a new
  `UserSubscription.SwitchLockedUntil` column, claimed via a guarded conditional `UPDATE` *before* the
  gateway call, so a concurrent duplicate request is rejected locally and never reaches Stripe at all.
  See [`docs/business/subscriptions.md`](docs/business/subscriptions.md)'s "Plan upgrade/downgrade
  with proration" and `CLAUDE.md`'s new sharp edge - the same underlying weak-idempotency-key pattern
  exists on this provider's other Stripe-mutating calls (cancel/resume/terminate) and hasn't been
  individually audited yet. Verified live: a claim taken while a lock is already held is rejected with
  zero gateway calls made.
- **Added: `subscriptions/me/switch` can now move billing interval, not just plan - upgrade direction
  only** (2026-08-16, same PR #575). Previously a user on Alpha-Monthly wanting Alpha-Annual had no
  supported path at all - `switch` rejected same-plan requests outright regardless of interval, and
  (after the duplicate-active-subscriptions fix above) `purchase` correctly rejects it too since
  they're already Active. Worth fixing because per-interval quota limits (2026-08-13) mean a bigger
  interval can grant meaningfully more quota, not just a different price - a real quota upgrade, the
  same category `switch` already exists to handle for plan tiers. `billingInterval` is now an optional
  field on the switch request; the existing immediate/deferred price-comparison rule is reused
  unchanged (a bigger interval's price is always numerically greater, so it already classifies
  correctly as immediate); a move to a *smaller* interval is rejected outright
  (`IntervalDowngradeNotSupported`) rather than silently mishandled, since the deferred path has no
  field to carry an interval change through to renewal and unused paid-for time raises a refund-policy
  question out of scope for this fix. See
  [`docs/business/subscriptions.md`](docs/business/subscriptions.md), "Switching billing interval (not
  just plan), for a bigger interval only". Verified live against a real local SQL Server + running API
  without calling real Stripe: same-plan-same-interval and same-plan-smaller-interval both correctly
  rejected; same-plan-bigger-interval correctly passes every guard through to the `SwitchLockedUntil`
  claim.
- **Changed: `plans/{id}/purchase` now delegates to a switch instead of just rejecting, with a
  preview-then-confirm step for upgrades that charge immediately** (2026-08-16, issue #576, PR
  #577, requested directly: "why do we need an extra endpoint for buy and upgrade/downgrade -
  can purchase handle switch under the hood?"). (Pushed to the same branch as #575 after #575
  had already merged, so it shipped as a separate PR rather than landing in #575 itself.) The 2026-08-15 fix above stopped the double-billing
  bug but pushed the burden onto the client - it had to check `CurrentSubscriptionId` and
  branch between `purchase` and `me/switch` itself. Now `purchase` detects an existing Active
  subscription and calls the same switch logic internally, so one "buy this plan" button works
  whether the caller is new or already subscribed; all of `me/switch`'s own rejections
  (`SubscriptionNotRecurring`, `SamePlanSwitchNotAllowed`, `IntervalDowngradeNotSupported`) are
  reachable through `purchase` too, unchanged. Because an immediate upgrade bills the card
  synchronously, both endpoints gained a `Confirm` flag (default `false`): an upgrade attempt
  without it returns a no-op preview (`requiresConfirmation: true`, `previewAmount`,
  `previewCurrency`, via a new `IRecurringPaymentGatewayProvider.
  PreviewSwitchSubscriptionPlanAsync` wrapping Stripe's own `InvoiceService.
  CreatePreviewAsync` - a real proration calculation with zero side effects, no
  `SwitchLockedUntil` claim taken); resubmitting identically with `Confirm: true` applies it and
  charges. `me/switch` is kept as a separate endpoint, deliberately - better fit for a dedicated
  manage-subscription screen; `purchase` is now the recommended single entry point for a
  generic buy/upgrade UI. See [`docs/business/subscriptions.md`](docs/business/subscriptions.md),
  "Purchase now also performs switches, with a confirm step for real charges", and
  [`docs/api/endpoints.md`](docs/api/endpoints.md)'s `SubscriptionsController` section. Verified
  live against a real local SQL Server + running API without calling real Stripe: delegation
  routing confirmed correct for a non-recurring existing subscription
  (`SubscriptionNotRecurring`), an identical plan+interval (`SamePlanSwitchNotAllowed`), and a
  smaller-interval request (`IntervalDowngradeNotSupported`), each with the response correctly
  carrying the *existing* subscription's id and no stray rows created.
- **Added: `IsCurrent`/`CanUpgrade` flags on every `UpgradeSuggestions` price entry, and the
  list is no longer filtered or capped** (2026-08-16, requested directly: "I need a flag so
  frontend can detect upgrade to these plans impossible"). Before this, a (plan, interval) pair
  only appeared in the quota-exhausted response (`v2/games/spends`, `POST downloads`) if its
  `Limit` genuinely beat the caller's current one - up to the 3 cheapest qualifying prices per
  interval; the caller's own current plan+interval was never included, and neither was any
  plan/interval offering equal-or-less quota. A client wanting to render a fixed, complete plan
  grid (every plan × every interval, non-upgradeable ones greyed out) had no way to do that from
  this response alone. Now every (plan, interval) pair offering the failed feature on an active
  plan is always returned, each flagged: `IsCurrent` (the exact plan+interval the caller is
  already on - compared by id, not by limit value, so a live admin limit change can't make
  "switching" to the identical subscription look selectable) and `CanUpgrade` (`false` for
  `IsCurrent` and for anything that doesn't actually exceed the caller's current limit, `true`
  otherwise). Scoped deliberately to just this response, not the general `GET subscriptions/plans`
  catalog - see [`docs/business/subscriptions.md`](docs/business/subscriptions.md), "Quota
  consumption and the points fallback." Verified live against a real local SQL Server + running
  API: a subscription active on Alpha/Monthly with `PastpaperDownload` exhausted returned every
  plan offering that feature at every interval each is actually sold at; Alpha/Monthly itself
  came back `isCurrent:true, canUpgrade:false`; Alpha's other intervals and a same-limit plan
  (Pro) came back `canUpgrade:false` without being current; a lower-limit plan (GamaTest) also
  came back `canUpgrade:false`; every higher-limit plan/interval came back `canUpgrade:true`.
- **Fixed bug: an immediate plan-switch charge never showed up in the admin `payments` report**
  (2026-08-16, found live in the sandbox: buy a plan, upgrade it, the upgrade's proration charge
  is missing from the report even though Stripe genuinely charged the card). Root cause:
  `StripePaymentGatewayProvider.ParseWebhookEventAsync`'s `invoice.paid` match only recognized
  `BillingReason == "subscription_cycle"` (an ordinary renewal); Stripe's proration invoice for
  an immediate switch carries `BillingReason == "subscription_update"` instead, a third case the
  original two-way `subscription_create`/`subscription_cycle` split never accounted for -
  unmatched, it silently fell to `Ignored`, so no `Payment` row was ever created for it. Fixed
  with a new `RecurringWebhookEventType.PlanChangeInvoicePaid`, recorded using the invoice's own
  `AmountPaid` (never `UserSubscription.PricePaid`, which by webhook-arrival time has already
  been overwritten to the new plan's full price by `ApplyPlanSwitchAsync` - would have recorded
  the wrong amount), and deliberately never calling `RenewSubscriptionAsync` (a plan-change
  invoice isn't a new billing period - Renew would incorrectly extend `ExpirationDate` and reset
  quota `Used` to 0 as a side effect of a mid-cycle upgrade). See
  [`docs/business/subscriptions.md`](docs/business/subscriptions.md), "Immediate plan-switch
  charges weren't recorded as Payments." Verified live using a Stripe.net-signed synthetic
  webhook event (no real Stripe account involved): a `Payment` row was correctly recorded with
  the invoice's own $4 amount, `ExpirationDate`/quota `Used` both confirmed unchanged, and
  redelivering the identical event produced no second row.
- **Added: `GET admin/subscriptions/users/{id}` now returns `featureGroups` - live quota status
  (`Limit`/`Used`/`Remaining` per feature group)** (2026-08-17, found live: a support case needed
  to know whether a real customer could still use their remaining subscription after an admin
  `revoke` on a duplicate one, and no admin endpoint anywhere exposed the actual live quota state -
  the closest existing tool, `usage/aggregate`, gives consumption totals but never the plan's own
  `Limit` to compare against). New `SubscriptionQuotaStatusDto`/`ViewModel`, populated only on the
  single-subscription detail call (not the paged list, to avoid an extra query per row on every
  page). See [`docs/business/subscriptions.md`](docs/business/subscriptions.md), "Admin
  visibility/management of user subscriptions." Also documented a real sharp edge found while
  debugging a live customer case: `{id}` on every `admin/subscriptions/users/{id}/...` route is the
  `UserSubscriptionId`, not the `UserId`, despite the `users/` path segment - easy to get wrong
  when the admin UI's own list can show the same `UserId` twice (one user, two subscriptions) with
  no visible subscription id in the table. Verified live against a local SQL Server + running API:
  a capped bucket (`Limit: 300, Used: 45`) correctly returned `Remaining: 255`; an unlimited bucket
  (`Limit: null, Used: 5`) correctly returned `Remaining: null` rather than erroring; the paged list
  confirmed to leave `featureGroups` unset.
- **Fixed bug: `subscriptions/me/switch` rejected every interval downgrade outright**
  (2026-08-19, live-reported: "its incorrect behavior in this endpoint allow user downgrade"). The
  2026-08-16 interval-switch work only supported moving to a *bigger* interval; a smaller one always
  hit `IntervalDowngradeNotSupported`, even for a plain plan-tier downgrade that happened to also
  request a smaller interval - the endpoint is supposed to allow downgrades. Fixed by giving the
  deferred/schedule downgrade path a new nullable `UserSubscription.PendingSwitchBillingInterval`
  column (migration `AddPendingSwitchBillingIntervalToUserSubscription`), so an interval downgrade
  now defers to the current period's end exactly like a plan-only downgrade already did - the
  refund/credit question the original rejection worried about never actually arises, since nothing
  is billed differently until the deferred switch applies at the next renewal. No gateway-side
  change was needed: Stripe's own deferred-switch mechanism (a 2-phase Subscription Schedule) was
  already keyed only by the new Price id, interval-agnostic from the start. Also exposed as
  `pendingSwitchBillingInterval` on `GET subscriptions/me`/`GET admin/subscriptions/users(/{id})`,
  alongside the existing `pendingSwitchPlanId`/`pendingSwitchPlanTitle`. See
  [`docs/business/subscriptions.md`](docs/business/subscriptions.md), "Interval downgrade now
  supported, deferred to period end."
- **Renamed `BillingInterval.Seasonally` → `Quarterly` and `BillingInterval.Yearly` → `Annual`**
  (2026-08-19) to match conventional billing terminology (`Daily`/`Weekly`/`Monthly` unchanged).
  Pure symbol rename — underlying `Value`/`Days` unchanged, so existing purchased subscriptions
  need no data migration — but it **is** a breaking JSON wire-contract change (the enum
  serializes as its `Name` string), so the frontend/mobile clients must be updated in the same
  release. See [`docs/business/subscriptions.md`](docs/business/subscriptions.md)'s `Entities`
  section for detail.
- **Fixed security gap: the Hangfire dashboard (`/hangfire`) was fully public with no authentication**
  (2026-08-22, found live). `app.UseHangfireDashboard()` ran with no `DashboardOptions` at all, so it fell
  back to Hangfire's own default, `LocalRequestsOnlyAuthorizationFilter` - meaningless behind this app's
  reverse-proxy topology (nginx forwarding to `http://127.0.0.1:5000`), since every request Kestrel sees
  arrives from `127.0.0.1` regardless of the real external client. Confirmed live on both production and
  the sandbox: full job history plus the ability to trigger/requeue any registered job, open to anyone who
  found the URL. Fixed with a new `HangfireDashboardAuthorizationFilter`
  (`IDashboardAsyncAuthorizationFilter`) requiring the Identity cookie scheme + `Admin` role. This was
  already flagged as a hardening item in `docs/architecture/cross-cutting-concerns.md` before this fix -
  see that file's "Background jobs (Hangfire)" section for the corrected detail.
- **Also found while fixing the above**: separately, `ConvertAvatarsAsync` (the one-time backfill
  converting legacy base64 `ApplicationUser.Avatar` values to real files) had its whole loop in a single
  try/catch - one corrupt legacy row aborted the entire batch silently. Fixed with per-user isolation, real
  counts (`Converted`/`Skipped`/`Failed`), and a new admin-only trigger, `POST
  admin/identities/convert-avatars`, enqueuing a Hangfire background job rather than running inline -
  checked against real production data live (22,451 of 28,914 users still on the legacy column), running
  that inline would take 7-11+ minutes, well past any realistic HTTP timeout. See PR #591/#594.
- **Found live while chasing the above: the `wwwroot/Files/user` permission bug kept reverting on every
  deploy** (2026-08-22). Root cause: 4 files had been accidentally committed to git under
  `wwwroot/Files/user/` (stray local-testing artifacts from the original avatar-file-provider work). Every
  `dotnet publish` on the GitHub Actions runner picked them up, owned there by the runner's own default
  account - Ubuntu GitHub-hosted runners use UID **1001** for this (not 1000), and `scp-action` carried
  that ownership through unchanged to the VPS, recreating the directory with a UID that maps to no local
  account, blocking `www-data` (the app's own service user) from writing new uploads. Fixed by removing
  the 4 files from git and adding `/src/Presentation/Api/wwwroot/Files/` to `.gitignore` - it's purely a
  runtime upload target, was never meant to carry tracked content. See PR #598.
- **Avatar migration completed, legacy column removed** (2026-08-22). Once the background-job backfill
  (above) ran against production: 22,451 of 28,914 users converted; the only remaining 322 rows with a
  non-null `Avatar` all already had `AvatarId` set too (stale leftovers from a normal avatar update that
  happened before the backfill ran and never cleared the old column - `ManageAvatarAsync` only ever sets
  `AvatarId`, it doesn't touch `Avatar`) - confirmed live, zero rows were left with `Avatar` set and
  `AvatarId` still null. With every real avatar now safely represented by `AvatarId`, removed the whole
  one-time-backfill machinery (`ConvertAvatarsAsync`, its DTO, and the admin endpoint - job's done, no
  longer needed) and the `Avatar` column itself via a real `dotnet ef migrations add`
  (`RemoveLegacyAvatarColumn`) rather than hand-authoring the migration files.
- **New `GET identities/dashboard` proxy, Phase 0** (2026-09-01 — see
  [`docs/business/identity-and-access.md`](docs/business/identity-and-access.md)'s "User dashboard
  proxy" section): gives gamatrain-front's user dashboard page one merged payload from this
  backend, replacing its previous direct calls to gama-api's `GET /teachers/dashboard` / `GET
  /students/dashboard`. Phase 0 is a deliberately staged first step - a field-for-field passthrough
  of gama-api's response only, nothing new added yet. The server now picks teacher vs. student
  itself from the caller's local `ApplicationUser.Group` (previously a client-side choice), and a
  failed/unreachable legacy call degrades to `DashboardResponseDto.LegacyDataAvailable = false`
  (every other field null) rather than failing the whole request. Two dashboard widgets -
  subscription banner and achievements/badges - are deliberately untouched by this phase: real
  subscription data is planned as a later, separate step (the domain already exists in this
  backend); badges/achievements has no domain in *either* backend and is out of scope for this
  proxy entirely, treated as its own future feature rather than bundled in.
- **`identities/dashboard` Phase 2: mostly local data now, same day** (2026-09-01, immediately after
  Phase 0 above — see [`docs/business/identity-and-access.md`](docs/business/identity-and-access.md)'s
  "User dashboard proxy" section for the full field-by-field table): `user`/`profileCompletion`/
  `unreadMessages` are now built entirely from this backend's own data - always populated,
  independent of gama-api - using `CoreId`/`Role` names/`AvatarUri`/`Handle`/`Gender`/`CurrentBalance`
  (as `points`)/City·School titles/`Board`·`Grade`/a repackaged `UserRateLevel`-based
  profile-completion score/the local `Message` entity's unread count. The subscription banner now
  has real data too (`user.subscription`, via `ISubscriptionQuotaService`) - `null` on the free
  tier. `Board`/`Grade` replaced gama-api's `section`/`course` (same curriculum-board/grade-level
  concept, different scale) and `area` was dropped entirely (no local equivalent) - added just after
  the rest of this rework, once it was clear `ApplicationUser` already carried that data. Only
  `stats`/`examSuggestions` and one `user` field with no local equivalent (`scoreCheckInfo`) still
  proxy gama-api, since no local content domain (past papers/multimedia/forum) exists yet;
  `legacyDataAvailable`/`legacyAuthRejected` now govern only that remainder. Two bugs found via live
  local testing during this same work and fixed before
  merge: (1) a native/local-token account's own token was being forwarded to gama-api as garbage,
  misread as a revoked session; (2) teacher/student endpoint selection trusted a possibly-stale local
  `Group` column instead of the live `group_id` claim already inside the forwarded JWT, causing the
  same false-401 for a real, valid session whose local `Group` had never synced.
- **Found while testing the above locally: `wwwroot/sitemap/` had the same tracked-runtime-output
  bug as `wwwroot/Files/`** (2026-09-02). `GlobalService.GenerateSiteMapAsync` (a daily Hangfire
  `RecurringJob`) deletes and regenerates every file under `wwwroot/sitemap/` at runtime - 16 files
  were committed there, so every run/deploy produced a spurious diff reflecting whichever
  local/dev database happened to be attached, not real content. Untracked and added to
  `.gitignore`, same fix as the `wwwroot/Files/` issue from 2026-08-22.
- **New proactive nudge system, first use case profile-completion prompts** (2026-09-02 — see
  [`docs/business/notifications.md`](docs/business/notifications.md), "Nudge system"): a daily
  Hangfire `RecurringJob` (`EvaluateAndSendNudges`) emails users who registered ≥7 days ago and are
  still missing a profile field (role, avatar, name, bio, skills, or experience), up to 3 times, 2
  weeks apart, always re-checking the condition before resending. New `NudgeTemplate` table
  (admin-editable via `api/v1/admin/nudges`, seeded with defaults by the migration) and
  `UserNudgeLog` (cooldown/cap tracking) - deliberately a separate system from the existing 19
  reactive/transactional email templates on `ApplicationSettingsDto` (ticket confirmations,
  subscription lifecycle, etc.), not a merge of the two; see the doc for why. School-photo nudging
  was considered and deliberately left out of this first batch - it doesn't fit the same
  "one field, set or not" shape as the others.
- **Nudge system: fixed a real spam complaint from sandbox, one day after the feature merged**
  (2026-09-02 - see `docs/business/notifications.md`, "Eligibility, cooldown, and send cap"): a
  long-registered user who'd never completed *any* profile field was getting one nudge email per
  missing field, all in the same nightly run - exactly the oldest sandbox accounts, since they'd
  had the most time to accumulate gaps without ever filling one in. Fixed with a new **global**
  cooldown (`MinDaysBetweenAnyNudge = 7`, `NudgeService`) checked across all `NudgeType`s together,
  not just the existing per-type one (14 days, same type only) - any two nudges to the same user,
  whatever their type, are now at least a week apart, so a user missing everything gets nudged
  about one field at a time instead of all of them at once.
- **Nudge system: candidate-pool caching, unsubscribe, and a per-run send cap** (2026-09-02, same
  day - see `docs/business/notifications.md`): three more additions before/just after this feature's
  first real production exposure. (1) `ApplicationUser.AllNudgesCompletedAt` - a one-way latch set
  the first time a user has zero remaining gaps, so the nightly job's candidate-pool query excludes
  already-complete users via one indexed null-check instead of re-scanning all six per-field text
  columns against them forever; added ahead of this app's ~30k production users making that scan
  cost real. (2) Unsubscribe: `ApplicationUser.NudgesOptedOutAt` (reversible, unlike the flag above),
  a one-click anonymous link (`GET nudges/unsubscribe`, token via `IDataProtectionProvider`,
  deliberately not Identity's own 10-day-default token provider - this link must keep working
  whenever an unread email finally gets opened) appended to every nudge email regardless of template
  content, plus an authenticated toggle (`PUT nudges/subscription`) so a user can opt back in. (3)
  `MaxSendsPerRun = 100` - a hard cap on total emails sent in one run, across every `NudgeType`
  combined, added before the very first production run against the existing ~30k users to avoid
  trying to send thousands of emails (and likely hitting the Resend email provider's own rate
  limits) in a single job execution; reuses the same 100 `ResendEmailProvider` already chunks
  recipient lists at, for consistency. The completeness check (1) deliberately still runs for every
  `NudgeType` even once the send cap is hit, so it stays accurate regardless of how much of the
  backlog a given run actually got to.
- **Nudge system: sent from the support inbox by mistake, fixed** (2026-09-03 - see
  `docs/business/notifications.md`, "Eligibility, cooldown, and send cap" point 5): `NudgeService`
  never set `From` on its `SendEmailRequestDto`, so `EmailService.SendEmailAsync` fell back to
  `GetSupportEmail()` - an automated, cyclical, up-to-3-times-per-type email arriving from Support
  reads as a person emailing you, and any reply would land in the support queue unhandled. Now
  explicitly `From = EmailService.GetNoReplyEmail()`, matching `SubscriptionService`/
  `IdentityService`'s existing convention for other automated/system emails.
- **`identities/profiles/list`'s `onlineStatus` was stale off login recency, and never set at all
  for legacy-bridge users - fixed** (2026-09-03 - see `docs/business/support-and-social.md`,
  `OnlineStatus`): `ApplicationUser.LastLoginDate` had exactly one write site in the whole codebase
  (`AddLoginHistoryAsync`, only called from the native login/token-issuing actions), so (1) a
  native-auth user's status decayed purely off time-since-login regardless of ongoing activity
  (10-day token lifespan), and (2) a legacy-auth-bridge user - still the frontend's primary auth
  path during the gama-api migration - never got `LastLoginDate` set at all and showed `NewUser`
  forever. Fixed with `IdentityService.TouchLastSeenAsync`, called from both `VerifyTokenAsync` and
  `VerifyLegacyTokenAsync` (the one chokepoint, `TokenAuthenticationHandler`, every authenticated
  request of either auth shape passes through), throttled via the Redis-backed `ICacheProvider` to
  roughly one SQL write per active user per 4-minute window rather than one per request.
- **Removed `POST identities/tokens/old`** (2026-09-03 - see `docs/api/authentication.md`): a
  temporary token-exchange endpoint explicitly commented `// this is temporary, must delete`,
  superseded by the legacy-auth-bridge and with no remaining callers. Removed along with its
  now-dead supporting code (`GenerateTokenByCoreTokenAsync`, `ICoreProvider.GetUserInformationAsync`,
  four DTOs/one ViewModel, the unused `Core:UserInfo` config key).
- **Removed `POST admin/identities/backfill-teacher-student-roles`** (2026-09-03 - see
  `docs/business/identity-and-access.md`, "One-time backfill for existing users"): a one-time-style
  Hangfire-backed backfill (added 2026-08-22) for the ~28,900 users who predated the automatic
  Role/ProfileVisibility sync now applied on every legacy login - already run to completion in
  production, following the same remove-after-completion pattern as the earlier avatar-conversion
  backfill.
- **Two subscription bugs found live in sandbox, fixed** (2026-09-03 - see
  `docs/business/subscriptions.md`, "Gateway cleanup on batch expiry" and "Quota preserved (not
  reset) across an immediate plan switch"): (1) the daily `ExpireOverdueSubscriptions` job only
  ever flipped the local `Status` to `Expired`, never telling the gateway to stop - a recurring
  subscription reaching this job at all means its `invoice.paid` renewal webhook was missed, so
  Stripe kept auto-charging indefinitely, completely decoupled from the local "Expired" status;
  now best-effort terminates the gateway-side subscription too. (2) `ApplyPlanSwitchAsync`
  (immediate/upgrade path) reset every quota bucket's `Used` to 0 on the switch itself, even
  though an immediate switch only bills the prorated remaining-period difference, not a new
  period - a user could reset consumption by upgrading mid-cycle without paying for a fresh
  period. `CreateQuotasAsync` now carries `Used` forward (capped to the new limit) when called
  from an immediate switch; `ActivateSubscriptionAsync`/`GrantSubscriptionAsync`/the
  deferred-switch-at-renewal path are unaffected - those are genuine new periods.
- **Downloads: charge-but-never-deliver refunded; gama-api auth rejection now a real 401** (2026-09-03
  - see `docs/business/content-delivery.md`, "Charged but never delivered..."): (1)
  `DownloadWithPriceCheckAsync` charges the user before calling gama-api's own download endpoint (by
  design, to close an earlier free-retry exploit - see "Two gama-api calls per content type" above),
  but that download call can still fail afterwards (gama-api downtime, content removed, or the
  caller's own gama-api token expiring/being revoked in the gap between the two calls) - previously
  with nothing charged back. New `ISubscriptionQuotaService.RefundQuotaAsync`/`IGameService.
  RefundPointsAsync` reverse the specific charge (quota or wallet points, whichever paid) best-effort
  when this happens. (2) Separately, gama-api rejecting the caller's token for this call is now
  detected (HTTP 401/403, same `postCallHandler` status-capture pattern
  `CoreProvider.GetDashboardAsync` already uses) and propagated as a real HTTP `401` from
  `DownloadsController` - the same narrow, already-shipped exception to this API's usual "always 200"
  convention that `IdentitiesController.GetDashboard` uses for the identical failure shape, not a new
  one.
- **Reconcile against the gateway before expiring a recurring subscription, instead of trusting local
  state alone** (2026-09-05 - see `docs/business/subscriptions.md`, "Follow-up: reconciling against the
  gateway before expiring"): the 2026-09-03 gateway-cleanup fix above closed "still billing after local
  expiry" but its own unconditional "overdue means terminate" opened a smaller gap the other way -
  found live the same day, a perfectly healthy Daily subscription's renewal webhook arrived
  consistently ~1 hour after the naive expectation every cycle (the gateway's own real billing anchor
  simply differs slightly from what activation assumed), which a long enough delay could have made this
  job wrongly cancel. Now: (1) a 6-hour grace period before a subscription is even considered a
  candidate (`SubscriptionQuotaService.OverdueGracePeriod`) - filtered at the DB level, so this adds no
  load for the (should-be near-zero) common case; (2) for a recurring subscription still overdue past
  that, the job asks the gateway directly (new `IRecurringPaymentGatewayProvider.
  GetSubscriptionStatusAsync`) before deciding anything - confirmed-active-with-future-period-end
  self-heals (`ISubscriptionQuotaService.SyncExpirationFromGatewayAsync`, syncing directly to the
  gateway's real value rather than "+1 interval" from a stale one, so a multi-cycle-behind gap catches
  up in one pass - and recording the recovered cycle's `Payment` keyed by the gateway's own current
  invoice id, the same idempotency guard `HandleInvoicePaidAsync` uses, so a delayed webhook retry that
  later arrives for real can't double-extend/double-reset a cycle reconciliation already caught up)
  instead of expiring; confirmed-over proceeds to terminate+expire as before; an
  unconfirmed/failed check leaves it `Active` for the next run rather than guessing; (3) new admin
  action `POST admin/subscriptions/users/{id}/resync` runs the same check on demand for a support case,
  the source-of-truth counterpart to the existing day-count-guessing `extend`.
- **`Nudges:Enabled` environment kill switch** (2026-09-05 - see `docs/business/notifications.md`,
  "Environment kill switch"): the daily nudge job ran identically in every environment with no way to
  disable it for one (e.g. sandbox/staging) without a code change - `EvaluateAndSendNudgesAsync` now
  reads a plain `appsettings.json` boolean (`Subscription:RegionalPricingEnabled`'s same
  `IConfiguration`-read-at-point-of-use pattern, not `IApplicationSettingsService`) and no-ops if
  `false`. Defaults `true` (opt-out); the checked-in `appsettings.json` sets it `true` (production
  unchanged) - disabling it for staging/sandbox is a per-environment ops step in that server's own
  deployed config file, outside version control.
- **Nightly reconciliation recorded a plan-switch charge as a full-price renewal, fixed (2026-09-28 - see
  `docs/business/subscriptions.md`, "Reconciliation recorded a plan switch as a renewal"):** a real $89.88
  upgrade proration was stored as a $199 `Renewal`. `SyncExpirationFromGatewayAsync` now records a `Payment`
  only for a genuine `subscription_cycle` invoice (`LatestInvoiceIsRenewal`, replacing
  `LatestInvoiceIsFirstPeriod`) and at the invoice's own `AmountPaid`; the renewal webhook also records
  `AmountPaid` now.
- **Nightly reconciliation renewed a subscription whose renewal invoice was still unpaid, fixed (2026-10-05 -
  see `docs/business/subscriptions.md`, "Reconciliation renewed a subscription whose invoice was still
  unpaid"):** Stripe reports the new period as soon as the invoice is finalized, so a pending card charge was
  recorded as a `$0` Paid `Renewal` and granted a month plus fresh quota; the real `invoice.paid` would then have
  been skipped as a duplicate. `SyncExpirationFromGatewayAsync` now syncs nothing unless
  `SubscriptionStatusResponseDto.LatestInvoiceIsPaid`. One production row from before the fix needs a manual
  correction once Stripe settles its invoice.
- **Plan-switch webhook threw on every event from 2026-09-20, fixed (2026-09-28 - see
  `docs/business/subscriptions.md`, "Plan-switch webhook silently failed to parse"):**
  `EnumerationExtensions.TryGetFromNameOrValue` unboxed an `int` as the enum's key type, throwing
  `InvalidCastException` for any byte-keyed smart enum given a numeric string - including the numeric
  `targetBillingInterval` Stripe metadata. No `PlanSwitch` `Payment` was recorded for those invoices, and since
  the webhook always answers `200`, Stripe didn't retry. **Still to do:** backfill the missed invoices from
  Stripe (production log: 2 on 2026-09-22, 2 on 2026-09-27 - the latter already backfilled by hand).
- **Two renewal-`Payment`-recording bugs found live in production, both fixed (2026-09-14/15 - see
  `docs/business/subscriptions.md`):** (1) a renewal landing exactly on a pending downgrade's
  boundary recorded `Payment.Amount` at the *old*, pre-downgrade price - `HandleInvoicePaidAsync`
  snapshotted `PricePaid` before `RenewSubscriptionAsync` applied the pending downgrade; now reads
  `PendingSwitchPricePaid ?? PricePaid`, matching what the gateway actually billed. (2) the nightly
  `ExpireOverdueSubscriptionsAsync` self-heal could double-record a subscription's very first period
  as a phantom `Payment` when local `ExpirationDate` drifted stale while still on that period (most
  commonly a subscription cancelling at period end, which never reaches a second invoice) - the
  original charge was already recorded under the Checkout Session id, not the invoice id the
  reconciliation path looks up, so the uniqueness guard never saw the collision. Fixed two ways:
  `SubscriptionStatusResponseDto.LatestInvoiceIsFirstPeriod` gates the reconciliation insert for
  every subscription regardless of age, and `PaymentService.VerifyAsync` now persists the gateway's
  own invoice id (not the Checkout Session id) as a new subscription's first-period
  `Payment.TransactionId`, so future subscriptions are protected by the plain uniqueness guard alone.
  Neither bug ever affected quota or `ExpirationDate` - both are gated independently of `Payment`
  recording.
- **Nudge emails rendered "Hi ," for a user with no name on file, fixed** (2026-09-15 - see
  `docs/business/notifications.md`): `FirstName`/`LastName` are both plain nullable columns, never
  guaranteed to be set - `[RECEIVER_NAME]` now falls back to `"there"` when both are empty, applied
  uniformly to every `NudgeType`'s template.
- **Nudge job now runs twice a day; its send cap is now configurable** (2026-09-15 - see
  `docs/business/notifications.md`): one Hangfire job on raw cron `"0 1,13 * * *"` (01:00/13:00 UTC)
  instead of once daily, roughly doubling the daily send ceiling to clear a large eligible backlog
  faster - safe within the same day, since a user nudged in the first run is excluded from the
  second by the existing 7-day `MinDaysBetweenAnyNudge` check. `MaxSendsPerRun` moved from a `const`
  to the `Nudges:MaxSendsPerRun` config key (default 100, same pattern as `Nudges:Enabled`).
- **`GenerateSiteMapAsync` was silently failing every day on the `gamaapp` VPS - the sitemap was
  never generated there at all** (2026-09-15 - see `docs/deployment/overview.md`, "Runtime-created
  directories need write access for `www-data`..."): same root cause as the 2026-09-09 `logs/`
  directory bug - `wwwroot/` is owned by `ubuntu:ubuntu`, the service runs as `www-data`, and
  `wwwroot/sitemap` is deliberately gitignored (not part of the deploy artifact, see the
  2026-09-02 entry above), so `Directory.CreateDirectory` threw `UnauthorizedAccessException` on
  every single run since the job existed - logged as a daily `[ERR]`, unlike the log sink's fully
  silent failure. `vps-deploy-dotnet.yml` now creates and `chown`s both `logs` and `wwwroot/sitemap`
  to `www-data` before every restart, closing the deploy-workflow gap the 2026-09-09 fix left open.
  `staging.yml`'s target doesn't share this bug - checked live, that service runs as the same user
  that owns its files.
- **Word exam export: question/options rendering redesigned into four per-question-type layouts,
  now driven by Core's real fields** (2026-09-22 - see `docs/business/exams-and-content.md`, "Word
  question/options layout"): `ExamWordDocumentBuilder` normalizes every question onto one of four
  `QuestionLayoutType` values (`TextHorizontal`, `Text2x2`, `TextVertical`, `ImageOptionsHorizontal`)
  via `ClassifyLayout`, each rendered by its own dedicated method instead of one general-purpose grid
  builder. Initially shipped as a content-shape heuristic (guessing from option text length/blankness),
  then same-day corrected after live-querying `GET Core:ExamInfo` for exams 831/832/1061/2037 (64 real
  questions, using a real bearer token) confirmed Core's `answer_view_type`/`testImgAnswers`/`type`
  per-test fields **are** populated in production and now drive the classification directly (`answer_view_type`
  "4"/"2"/"1" = options column count -> `TextHorizontal`/`Text2x2`/`TextVertical`; `testImgAnswers` = all-image
  options; `type` "fourchoice"/"descriptive" = `HasOptions`), with the old heuristic kept only as a fallback.
  A question's own shared image (`QuestionFile`) turned out live to commonly accompany *any* of the three
  text layouts, not just the stacked one, so it's now an orthogonal `w:vMerge`-merged column any of the three
  renderers can attach, rather than a fifth dedicated layout. PDF and PowerPoint export are unchanged.
- **Word exam export: every question moved into one shared table** (2026-09-22, same day as the layout
  redesign above - see `docs/business/exams-and-content.md`, "Word question layout - one shared table for
  the whole exam"): reading the reference template's real `document.xml` cell-by-cell showed it puts every
  question as rows in **one continuous table**, not a separate table per question the way this codebase's
  own export did (a claim in this file's own prior doc comment that the separate-table approach was
  "verified against a genuine Word document" as necessary did not hold up against the reference's actual
  file). `ExamWordDocumentBuilder` was restructured to match: one shared `tblGrid` (a narrow number column +
  16 equal fine columns), every layout expressed via `w:gridSpan` over those same columns, and the
  per-question navy separator moved from a table-level border to a dedicated thin spacer row's own bottom
  border - closer to the reference and, as a side effect, lets a question that lands on a page boundary
  split and flow onto the next page the way ordinary table rows do (confirmed live against a real
  40-question, 9-page exam). Badge fill and separator colors were also corrected to the reference's real
  measured values (`#EDEDED`, `#002060`). PDF and PowerPoint export are unchanged.
- **Exam export: Answer Key layout/measurements corrected, embedded images always kept at native
  resolution** (2026-09-23 - see `docs/business/exams-and-content.md`, "Answer Key page" and "Embedded
  images always keep their source's native resolution"): the Answer Key's 10-question blocks now render
  4-per-row side by side like the reference (a missing trailing paragraph after the nested block table
  was making LibreOffice stack them vertically instead), with column widths/borders/fill/font size
  matched to the reference's own measured values, and its own spacer/heading spacing tuned from user
  visual feedback. Separately, `BuildImageGraphic` (shared by every image path in both Word/PowerPoint
  export) no longer resamples a decoded bitmap down to its displayed pixel size before encoding — found
  live on exam 1061's Q10, whose real source image is a crisp 657x154 PNG but was being baked down to
  150x35 (a quarter of native resolution) to match its small display box, then upscaled back up by
  Word/LibreOffice, compounding the blur. Costs some `.docx` file size (exam 1061: ~121KB -> ~364KB) but
  never costs sharpness at any zoom/print level. PDF export (headless-browser HTML-to-PDF) is unaffected.
- **PowerPoint exam export restyled + answer slides** (2026-09-25 - see `docs/business/exams-and-content.md`):
  matches the Word/Pdf design; pictures full-resolution and undistorted; formulas inline and left-aligned
  (with a readable fallback; namespaces declared the way PowerPoint needs to use the equation, not the
  fallback); each question with an answer gets hidden answer slide(s) reached by "Show Answer" and left by
  "Back to Question"; long content continues on extra slides instead of overflowing.
- **Exam export thumbnail + sharp logo** (2026-09-25 - see `docs/business/exams-and-content.md`): `fileType=
  Thumbnail` returns a 496x792 WebP of the Pdf's first page (Chromium screenshot of that page, no PDF-raster
  library). The header logo is now vector-based (`exam-gama-wordmark.svg` from the frontend's
  `gamatrain-logo.svg`; Pdf uses the SVG, Word a 4x PNG rendered from it) instead of a soft 540px PNG.
- **Exam export: descriptive answers in the answer section** (2026-09-25 - see
  `docs/business/exams-and-content.md`, "Descriptive answers"): gama-api's `answer_full`/`answer_full_file`
  are shown for descriptive questions after the Answer Key grid (Word and PDF). The grid itself only appears
  when the exam has multiple-choice questions, and the page is omitted when there's nothing to show.
- **Exam export data source switched; Answer Key now filled** (2026-09-24 - see
  `docs/business/exams-and-content.md`, "Where the exam data comes from"): `CoreProvider` reads
  `exams/{id}` + one `examTests?id=` per question (parallel, retried; since 2026-10-01 a single
  `examTests?exam_id=` call per exam, now that gama-api honors that filter) instead of `exams/start`, which never
  returned correct answers and appears to start an exam attempt. The Answer Key is marked for every caller
  (product decision). Header shows Level as Easy/Medium/Hard and the author, taken from our own user
  matched by `CoreId` (name + circular avatar) with gama-api's name as fallback.
- **Pdf exam export now matches the Word export's design** (2026-09-24 - see
  `docs/business/exams-and-content.md`, "Pdf matches the Word export's design"): the old
  `exam.word.html` Handlebars template (a separate, older design) and the `Handlebars.Net` package are
  gone. `ExamPdfHtmlBuilder` lays the PDF out like `ExamWordDocumentBuilder` (header, question grid,
  badges, separators, answer key, footer, watermark), reusing its constants, `ClassifyLayout` and
  `HeaderBackgroundShapes` instead of copies, and Chromium still prints it (~1–3s). Converting the .docx
  with LibreOffice was rejected (~8s per export, and not installable on the Azure Web App). Also fixed:
  gama-api's `"0"` file value is now treated as "no image" (`CoreProvider.FileUrlOrNull`), which removed a
  phantom blank image row from the Word export.
- **Word exam export: a question never splits across a page break** (fixed 2026-09-24 - see
  `docs/business/exams-and-content.md`'s pagination note under "Word question layout"): each question is
  now one `w:cantSplit` wrapper row in the shared table, holding a nested table with the same grid and
  the question's real rows, so it moves to the next page as a whole in Word, LibreOffice and Google Docs.
  Previously a question's rows sat directly in the shared table and relied on `w:keepNext` chaining,
  which LibreOffice ignores inside tables (exam 1061 Q7, exam 1000 Q4 split between their number/text
  row and their image/options); one-table-per-question and the earlier `w:vMerge` text cell didn't help
  either. Only a question taller than a whole page can still split.
- **Word exam export header, 2026-09-24**: the header table's row heights are derived from the fixed
  background drawing, so the table ends flush with it (it used to end ~1.5mm short); its bottom corners
  are rounded via a background "Header Outline" shape replacing the table's outer borders (square
  borders kept in the `googleDocsCompatible` export, whose shapes are stripped). Footer icon
  vertically centered with the URL (since 2026-09-26 the Gama logo instead of a globe, and the link is
  `gamatrain.com` without `www`, in Word/Pdf/PowerPoint).
- **Exam export header Topics row, 2026-09-26**: Word/Pdf headers get a "Topics:" row when gama-api's
  `exams/{id}` has topics (its `topics` is an array or a string -- `""` for none -- read by
  `CoreExamTopicsConverter`); the header background and top margin grow with it. PowerPoint shows it on
  the title slide.
- **Paid exam export, 2026-09-27**: `exams/export` charges Pdf/Word/PowerPoint at question count x an
  admin-set per-format multiplier (defaults 1/2/2.5), from `ExamDownload` quota then points, once per
  user+exam+format; `GET exams/export/prices` shows prices. The purchase record is generic
  (`ContentPurchases` + `IContentPurchaseService`, generalized from `ExamExportPurchases` the same day), so
  other pay-once content (e.g. a premium `Post`) reuses it instead of adding a table.
- **Exam export on production, 2026-09-28**: every Pdf/Word/PowerPoint export failed -- PuppeteerSharp downloaded
  Chrome into the app folder, which `www-data` can't write. Chrome now goes to `HeadlessBrowser:DownloadPath` or the
  temp folder (see `docs/deployment/overview.md`).
- **Exam export footer, 2026-09-26**: bottom margin cut to 30pt; the footer is two fixed lines (logo + link,
  then the wave with "page / pages" on it) that always fit it, in Word and Pdf.
- **Exam export full answers and QR link, 2026-10-20**: every question's full answer (gama-api `answer_full`,
  multiple-choice included; only descriptive ones before) is exported, in Word/Pdf as "Full Answers" starting on a new
  page after the Answer Key, in PowerPoint as "FULL ANSWER" slides behind each answer slide. The QR code now opens
  `gamatrain.com/exam/{id}/{slug}` instead of gama-api's `azmoon/detail` page. See
  `docs/business/exams-and-content.md`.
- **Exam export image fit, 2026-10-20**: a question's own image is at most 300px tall in Word/Pdf (a tall
  diagram filled a page); the PowerPoint export picks, per question, the picture placement and text size that
  fits one slide and shows the picture largest, and keeps the question's picture for image options (exam 2327:
  8 questions split over slides before, 1 after). Pictures are only ever shrunk proportionally. See
  `docs/business/exams-and-content.md`, "One slide per question".

## Documentation completeness

All six `docs/` subfolders (`architecture`, `business`, `database`, `api`, `development`,
`deployment`) are populated as of 2026-07-10. Treat this documentation as source of truth over
memory or assumption — but if you find it wrong, fix it in the same change, per `CLAUDE.md`.

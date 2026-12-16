# Migrations

## Inventory

- **140 migrations** (counted 2026-10-08) in `src/Infrastructure/Infrastructure/Migrations/` (one `<Timestamp>_<Name>.cs` + one matching `<Timestamp>_<Name>.Designer.cs` per migration, plus one shared `ApplicationDBContextModelSnapshot.cs`).
- `20261216085651_AddSchoolViewCountIndex` — adds the index `IX_Schools_ViewCount` (`ViewCount` DESC, filtered on `IsDeleted = 0`) for the admin's school
  list, most viewed first. Index only, no data changes. See `docs/business/schools-directory.md`, "Page views".
- `20261215075733_AddTutorialVideoSeries` — adds `TutorialVideos.PartNumber`, `PartCount` (`int`), `PartTitle` (`nvarchar(100)`),
  `AfterHeading` (`nvarchar(300)`), `SeriesPlaylistId`, `SeriesPlaylistItemId` (`varchar(100)`) and `SeriesAttemptDate`, all
  nullable. Only new columns. See `docs/business/tutorials.md`, "Video series".
- `20261214092115_AddTutorialVideoPlaylists` — creates `TutorialVideoPlaylists` (unique `CurriculumSyllabusId`) and
  `TutorialVideoChannelSections` (unique `CurriculumQualificationId`), FKs to the curriculum (NoAction), and adds
  `TutorialVideos.YouTubePlaylistItemId` (`varchar(100)`), `PlaylistError` (`nvarchar(1000)`), `PlaylistAttemptDate`, all
  nullable. No data changes; checked against the sandbox SQL Server in a rolled-back transaction (2026-12-14).
- `20261214072251_AddTutorialVideoThumbnail` — adds `TutorialVideos.ThumbnailFileId` (`varchar(200)`) and `ThumbnailError` (`nvarchar(1000)`), both nullable. Only new columns; run against a real SQL Server (in a rolled-back transaction) before release.
- `20261213131732_AddTutorialVideos` — creates `TutorialVideos` (identity id; FK `TutorialId` → `Tutorials` Cascade; indexes
  `TutorialId`+`Status` and `Status`+`CreationDate`). Only a new table. See `docs/business/tutorials.md`, "Videos".
  As first released (2026-12-13) it declared `Description` as `nvarchar(5000)`, which SQL Server refuses (a sized
  `nvarchar` stops at 4000): the migration failed at startup and production and the sandbox crash-looped for a few
  minutes. The table was created by hand on both with `Description nvarchar(max)` and the migration recorded as applied;
  the migration was then corrected in place (same id) so a fresh database gets the same table.
- `20261213113847_AddExamReviewPromptSkips` — creates `ExamReviewPromptSkips` (identity id; unique `UserId`+`ExamId`; index `UserId`+`CreationDate`; FK `UserId` Cascade). Only a new table. See `docs/business/exams-and-content.md`, "Review step before the result".
- `20261209144503_MoveExamSubmissionIntoAttempt` — adds nullable `ExamAttempts.PointsDate` and `TimeSpentSeconds`, copies each `ExamSubmissions` row's
  `CreationDate` and `TimeTakenSeconds` onto its attempt (the submission's `ExamId` is the attempt's id), points the exam
  points' `Transactions` (types 3 and 10) at the attempt instead of the submission row, and drops `ExamSubmissions`. Its
  `Down` recreates the table empty. See `docs/business/exams-and-content.md`, "Exam points".
- `20261209143511_DropPastPaperFilePrices` — gives each `CurriculumDocumentTypes` row still without a `BasePrice` today's
  price of its files' format (as `AddDocumentTypeBasePrice` did; a type with no files the PDF price), makes `BasePrice`
  NOT NULL and drops `PastPaperFilePrices`. Its `Down` recreates the table empty. See `docs/business/past-papers.md`, "Prices".
- `20261207111200_AddPracticeScenarioFeedback` — adds the nullable rewrite-comment columns `Feedback`, `FeedbackPriority`,
  `FeedbackUserId`, `FeedbackDate` to `PracticeScenarios` and the filtered rewrite-queue index. No data changes.
- `20261207095518_AddPracticeScenario` — creates `PracticeScenarios` (a question told as a mission, see
  `docs/business/practice-game.md`, "Scenarios"). New table only.
- `20261207063647_AddPracticeGame` — creates `PracticePlayers`, `PracticeRounds`, `PracticeAnswers`, `PracticeDays` and `PracticeReminderLogs` (see `docs/business/practice-game.md`) and inserts the `PracticeTheme` row into `Features` (`IF NOT EXISTS`, like `AddWeeklyReport`); `Down()` removes that feature from plans and subscriptions first. No existing data changes.
- `20261205073842_AddPostPodcastRequestDate` — adds nullable `Posts.PodcastRequestDate` (`datetimeoffset`): set when an edit of the text dropped the podcast, read by the podcast bot's list order. No data change.
- `20261205065456_AddBookmarks` — creates `Bookmarks` (identity id; unique `UserId`+`ContentType`+`ContentId`; index `UserId`+`CreationDate`; FK `UserId` Cascade). No data change: gama-api's bookmarks are not copied.
- `20261204114647_AddCurriculumSlugHistory` — creates the empty `CurriculumSlugHistories` (see `docs/business/curriculum.md`, "Slugs"); the save hook fills it when a slug changes.
- `20261204064911_AddCurriculumContentPlacements` — creates `CurriculumContentPlacements` (see `docs/business/curriculum.md`, "Linked lists") and fills it from the exact `CurriculumTopicLinks` and `CurriculumContentTopics` in one statement (about 3,900 rows, 0.1 s on production, checked read-only 2026-12-04). Rebuilds `IX_PastPapers_CurriculumBoardId_CurriculumQualificationId_Status_IsDeleted` to include what a paper list reads of every matching paper (`IsPaper`, `CurriculumSyllabusId`, the sort keys), so a whole board's list never reads the papers table.
- `20261203115300_DropLookupLists` — route 1, phase 6. Creates the `CurriculumLegacyIds` sequence (old ids for curriculum rows made here, starting above the highest id of `LegacyTaxonomyItems` and every curriculum `LegacyId`; dynamic SQL, made before the lookup list goes). Copies everything it drops into `Backup_{table}_20261203` tables (whole tables) and `Backup_{table}_Lookups_20261203` (the dropped columns with the row `Id`), then drops `LegacyTaxonomyItems`, `LegacyTaxonomyItemParents`, `LegacyTaxonomyRelations`, `CurriculumCopyIssues`, `Boards`, `SchoolBoards`, `Grades`, `Subjects`, `Topics`, `SubjectGrades`, `SubjectTopics`, `Questions`; the content's `Core*` place/topic columns (`PastPapers`, `Tutorials`, `Exams`, `ExamQuestions`), `PastPapers.Variant`, `PastPaperFiles.CoreTypeId`, `CurriculumLinkDate`, `SchoolQualifications.LegacySchoolBoardId` and `CurriculumTopicLinks.LegacyRelationId`; and replaces the old `Core*` list indexes with `(CurriculumBoardId, CurriculumQualificationId, Status[, IsDeleted])`. `Down` brings the tables and columns back empty (the data is in the backups) and drops the sequence. Dry-run on the sandbox in a rolled-back transaction (2026-12-03).
- `20261203105128_RemoveTopicStarMarks` — data only: takes gama-api's "**" unit marks off `CurriculumTopics.Name` (367 topics on production, all at the start of the name). A unit is `IsUnit` (every starred top-level topic already is); the curriculum lesson tree was the one page that still showed the marks. See `docs/business/curriculum.md`, "The model".
- `20261203075531_AddMissingSyllabusPaperTypes` — data only: gives each syllabus the paper types its papers are filed under but it lacked (copied from the board's first row of that type) and keys those papers to them. 0 on production, 5 papers (3 paper types) on the sandbox. See `docs/business/curriculum.md`, "The write switch".
- `20261202141138_AddContentTopicPosition` — adds `CurriculumContentTopics.Position` (int, not null, default 0) and fills it from the order of each content row's `CoreTopicIds` (first occurrence), so the "+"-joined topic field can be printed from the curriculum. See `docs/architecture/legacy-migration.md`.
- `20261202131801_EnforceCurriculumContentKeys` — adds nullable `PastPapers.CurriculumResourceTypeId`, `Exams.CurriculumExamTypeId`, `ExamQuestions.CurriculumBoardId`/`CurriculumQualificationId`/`CurriculumSyllabusId` and `PastPaperFiles.CurriculumDocumentTypeId` (indexed); recomputes every content curriculum key from the lookup ids, drops topic ids with no curriculum row from `CoreTopicIds` of papers, tutorials, exams and questions, rebuilds `CurriculumContentTopics` (exam questions' too, kind 3); then adds foreign keys (no action) from every content curriculum key to its curriculum table. About 6 seconds on production (dry run). See `docs/business/curriculum.md`, "The write switch".
- `20261202123552_RemoveJunkCambridgePaperTypes` — data only: soft-deletes two junk test papers (36457, 36459) filed under Cambridge with Edexcel's "Unit 1" and AQA's "Paper 2", and removes the two paper rows the curriculum copy made for them under a Cambridge syllabus (they showed in Cambridge's paper filter once lists came from the curriculum).
- `20261202120105_RenumberTutorialTopicOrder` — data only: sets every tutorial's `TopicOrder` to its last topic's place in the curriculum list of its subject (a unit, then its chapters, from 1), the value a save now writes (1,689 tutorials on production; 43 of 57 subjects keep their order, the 14 others had stale values). See `docs/business/tutorials.md`, "Admin".
- `20261202113843_LinkResourceTypesToBoards` — creates `CurriculumBoardResourceTypes` (board + resource type, unique, both FKs cascade) and fills it from the old classification list's parents and from the boards whose papers use each type (the same lists as before on production); sets `PastPapers.Variant` to `NULL` where it was 7813 ("nv", no variant; 6,262 papers on production). See `docs/business/curriculum.md`, "The model".
- `20261202111519_PlaceLeftoverContent` — data only: IB papers to the existing IB board (Diploma Programme, Physics, Biology added), a hidden Kangaroo board with its level and subjects, Coursebook papers to the Coursebooks resource type, End Term and Mid Term added as resource types, the 2 tutorials on a deleted subject lose it; all kept on their old ids and linked again. See `docs/business/curriculum.md`.
- `20261202093737_RetagContentOffDeletedTopics` — data only: rewrites `CoreTopicIds` of `PastPapers`, `Tutorials`, `Exams` and `ExamQuestions` that use any of 646 deleted old-edition topic ids, by the approved mapping (each id to its new topic, or removed; order kept, no repeats, `NULL` when none is left), and clears `CurriculumLinkDate` of the papers, tutorials and exams it changes. On production: 418 tutorials, 73 exams, 37 papers, 368 questions. See `docs/business/curriculum.md`, "Content on deleted topics".
- `20261201184653_MoveContentOffDeletedSubjects` — data only: moves papers, exams, tutorials and questions off three deleted duplicate subjects onto the live ones (6046 → 6446, 6603 → 6394 with grade 22 → 6374, 8678 → 8687; 290 papers on production) and clears their `CurriculumLinkDate`. Runs only where the live subject is in the curriculum. See `docs/business/curriculum.md`, "Content on deleted duplicates".
- `20261201184503_AddCurriculumExamTypes` — creates `CurriculumExamTypes` (unique filtered `LegacyId`) and fills it from lookup list 22 (10 types on production). Only a new table. See `docs/business/curriculum.md`, "The model".
- `20261128163703_AddTopicMatchKind` — adds `TopicMatches.Kind` (`tinyint`, NOT NULL, default 0 = Exact; metadata-only on SQL Server). See `docs/business/curriculum.md`, "Topic matching on the model".
- `20261128155641_AddCurriculumContentKeys` — adds nullable curriculum key columns and `CurriculumLinkDate` to `PastPapers`, `Tutorials` and `Exams` (with indexes on the syllabus and link date) and creates `CurriculumContentTopics`. New columns are nullable (metadata-only on SQL Server); filled by `LinkCurriculumContent`. See `docs/business/curriculum.md`, "The write switch".
- `20261128150403_AddCurriculumCopy` — creates `CurriculumResourceTypes`, `SchoolQualifications` (FK `SchoolId` cascade; unique school + board + qualification, NULL counted as a value) and `CurriculumCopyIssues`, and adds nullable `CurriculumSeriesTypes.SeoName`. Only new tables and a nullable column. Filled by `CopyCurriculum`. See `docs/business/curriculum.md`, "The copy".
- `20261128142141_AddCurriculumModel` — creates the 15 `Curriculum*` tables of the curriculum model (boards and their profile, qualifications, subjects, syllabi, papers, series types, variant kinds/options, document types, topics, topic links, SEO templates; filtered unique `LegacyId` indexes for the copied rows) and seeds the 11 default `CurriculumSeoTemplates` (ids 1-11). Only new tables, safe on a running site. See `docs/business/curriculum.md`.
- `20261125075411_AddPastPaperPendingEdits` — adds nullable `PastPapers.PendingEditDate`, `PendingDescription`, `PendingEditNote` and creates `PastPaperPendingFiles` (identity id; FK to `PastPapers`, Cascade; index `PastPaperId`). No data change.
- `20261124072321_AddCampaigns` — creates `Campaigns` (identity id; index `IsEnabled`+`EndsAt`) and adds nullable `Payments.CampaignId` (FK to `Campaigns`, NoAction; index). No data change.
- `20261123155935_AddExamReviewPoints` — adds `ExamReviews.AwardedPoints` (`bigint`, default 0: reviews posted before it were not paid).
- `20261123154933_AddExamReviewReminders` — creates `ExamReviewReminders` (identity id; unique `UserId`+`ExamId`; index `UserId`+`SentDate`; FK `UserId` Cascade) and seeds the active `NudgeTemplates` row for `NudgeType` 7 (`ExamReview`); its Down removes that row.
- `20261123110447_AddContentReports` — creates `ContentReports` (identity id; indexes on `ContentType`+`ContentId` and `UserId`+`ContentType`+`ContentId`; filtered `IX_ContentReports_Open_CreationDate` on `Status = 0` for the dashboard; FK `UserId` Cascade).
- `20261123105503_AddExamReviews` — creates `ExamReviews` (identity id; unique `ExamId`+`UserId`; index `ExamId`+`Status`; FKs to `Exams` NoAction and `ApplicationUsers` Cascade).
- `20261123101503_AddReviewQueueIndexes` — filtered indexes for the admin dashboard's review queues: `IX_PastPapers_Review_CreationDate` (`Status IN (0, 6) AND IsDeleted = 0`), `IX_Exams_Review_CreationDate` (`Status IN (0, 7) AND IsDeleted = 0`), `IX_ExamQuestions_Review_CreationDate` and `IX_Tutorials_Review_CreationDate` (`Status = 0`). No data change.
- `20261123062418_AddExamLegacyId` — adds nullable `Exams.LegacyId` and `ExamQuestions.LegacyId` (`bigint`) with filtered unique indexes (`IS NOT NULL`): gama-api's id of a row the add-only copy brought after the exam write switch under a new id here.
- `20261117164400_MakeExamAttemptStatusConcurrencyToken` — no schema change: `ExamAttempts.Status` becomes an EF concurrency token, so of two submits of one attempt only one is saved.
- `20261117115313_AddExamCopy` — creates `Exams`, `ExamQuestions`, `ExamAttempts` and `ExamAnswerSheets` (gama-api's ids, not generated; user FKs NoAction). Filled by the repeating `ImportExams` copy.
- `20261117102531_AddTopicMatches` — creates `TopicMatches` (gama-api's ids, not generated; unique pair of topics; FK `ReviewedByUserId` to `ApplicationUsers`, NoAction). Filled by `ImportTopicMatches`.
- `20261117100746_AddTutorialKeywords` — adds nullable `Tutorials.Keywords` (`nvarchar(2000)`, keywords joined by " | "). Filled by `ImportTutorials` from gama-api's `content_keywords`, or by the admin's AI keywords.
- `20261117043206_AddTutorials` — creates `Tutorials` (gama-api's ids, not generated; owner and display owner FKs to `ApplicationUsers`, NoAction) and `TutorialImages` (FK to `Tutorials`, cascade; unique `CoreFileId`). Schema only; filled by `ImportTutorials`.
- `20261116084813_AddLegacyTaxonomyItemPicture` — adds nullable `LegacyTaxonomyItems.Picture` (a subject's picture file). Filled by the next `SyncLegacyTaxonomy`.
- `20261116083433_AddPastPaperDisplayOwnerAndTypeRelations` — adds nullable `PastPapers.DisplayOwnerUserId` (index, FK to `ApplicationUsers`) and creates `LegacyTaxonomyRelations`. Filled by the next `ImportPastPapers` / `SyncLegacyTaxonomy` runs.
- `20261116071923_WidenLegacyTaxonomyItemTitle` — widens `LegacyTaxonomyItems.Title` from 500 to 1000 characters (gama-api's titles reach 736); no index on it, so metadata-only. See `docs/architecture/legacy-migration.md`, "Types".
- `20261116064209_AddLegacyTaxonomyItems` — creates `LegacyTaxonomyItems` (id not generated: gama-api's) and `LegacyTaxonomyItemParents`. Only new tables; empty until `SyncLegacyTaxonomy` runs. See `docs/architecture/legacy-migration.md`, "Types".
- `20261115151827_AddPastPaperFileSize` — adds nullable `Size` and `CheckDate` to `PastPaperFiles` (metadata-only on SQL Server). Filled by `CheckPastPaperFiles`. See `docs/business/past-papers.md`, "Checking the copy".
- `20261115131602_AddPastPaperFilePrices` — creates `PastPaperFilePrices` (id not generated: gama-api's). Only a new table; filled by the next `ImportPastPapers` run. See `docs/business/past-papers.md`, "Prices".
- `20261115124059_AddLegacyPastPaperPurchases` — creates `LegacyPastPaperPurchases` (id not generated: gama-api's payment id). Only a new table; it stays empty until `ImportPastPaperPurchases` runs. See `docs/business/past-papers.md`, "Purchases made on gama-api".
- `20261115115845_AddPastPapers` — creates `PastPapers` (id not generated: it is gama-api's paper id) and `PastPaperFiles`. Only new tables, no change to existing ones; they stay empty until the `ImportPastPapers` job is run. See `docs/business/past-papers.md`.
- `20261107105242_LinkQuotaRefundToCharge` — adds `SubscriptionQuotaConsumptionLogs.RefundOfLogId` (self FK, filtered unique index) and `RefundedByUserId`. Before creating the index it links each refund already logged to the latest earlier charge on the same subscription, feature and content item, then unlinks all but the first refund pointing at the same charge, so the unique index can always be built (checked against duplicate refunds, NULL content ids and refunds with no charge).
- Most recent described before that (several migrations in between are not described here yet): `20260901120019_AddProfileVisibilityLastLoginDateIndex` — adds a composite `(ProfileVisibility, LastLoginDate DESC)` index on `ApplicationUsers`, backing the `profiles/list` endpoint's hard `ProfileVisibility.Public` filter and its `LastLoginDate`-based default sort (see `docs/business/support-and-social.md`, "Default sort order for `profiles/list`"). Five migrations back (`20260822095650_RemoveLegacyAvatarColumn` through `20260814115036_AddLastPaymentFailedDateToUserSubscription`) predate this doc's last full pass and aren't individually described here yet. Earlier: `20260813102440_AddBillingIntervalToSubscriptionPlanFeature` — adds `SubscriptionPlanFeature.BillingInterval`, widening its unique index to `(SubscriptionPlanId, FeatureId, BillingInterval)` so a plan's feature limits can differ per billing interval (previously plan-wide/interval-agnostic); backfills by duplicating each existing row across every interval its plan is sold at, preserving today's flat limit until an admin edits it per interval (see `docs/business/subscriptions.md`). Preceded by `20260813063621_AddSubscriptionQuotaConsumptionLog` — adds the `SubscriptionQuotaConsumptionLogs` table (one row per successful `ConsumeQuotaAsync` call, no FK to `UserSubscriptionQuota` since plan switches delete/re-snapshot that table). Preceded by `20260803123347_AddFeatureGroupDescriptionAndFeatureDescriptionFields` — adds `SubscriptionPlanFeature.FeatureGroupDescription` and `UserSubscriptionQuota.Description` (both nullable, purely additive, no backfill needed). Preceded by `20260803115827_AddFeatureQuotaGrouping` — adds `SubscriptionPlanFeature.FeatureGroupKey` and a new `UserSubscriptionQuotaFeature` join table so several features can pool onto one shared `UserSubscriptionQuota` bucket instead of each getting its own, backfilling the join table from the old `UserSubscriptionQuotas.FeatureId` column before dropping it. Preceded by `20260803084223_MoveBillingIntervalToSubscriptionPlanPrice` — moves `BillingInterval` off `SubscriptionPlan` onto `SubscriptionPlanPrice` (and adds a snapshot copy on `UserSubscription`), backfilling both from the old column before dropping it.
- Span: `20250130092339_Init` (2025-01-30) → `20261008135146_AddExamImports` (2026-10-08).
- **DbContext:** `GamaEdtech.Infrastructure.EntityFramework.Context.ApplicationDBContext` (`src/Infrastructure/Infrastructure/EntityFramework/Context/ApplicationDBContext.cs`) — the only context type declared in this solution, but `dotnet ef` still needs an explicit `--context ApplicationDBContext` (confirmed 2026-08-13, see `docs/development/setup.md`) — without it the CLI reports more than one `DbContext` found, something pulled in by the API host's DI at design time.

## Naming convention

Migration names are timestamp-prefixed (`yyyyMMddHHmmss_Name`), auto-generated by `dotnet ef migrations add <Name>`. In practice `<Name>` is usually PascalCase and describes the change (`SchoolFields`, `TransactionIdIndex`, `GenderType`, `SchoolRank`), but this is **not strictly enforced** — a handful of migrations were added with free-text, space-containing, lowercase-first names, e.g.:

- `20250720173644_add SchoolId to user.cs`
- `20250726201406_set schoolId & cityId nullable.cs`
- `20250810155344_add ReferralId To ApplicationUsers Table.cs`
- `20250912071909_Edit Gender Column in ApplicationUser.cs`

These still work (EF only cares about the timestamp prefix for ordering), but new migrations should follow the tighter PascalCase style (`AddSchoolIdToUser`, not `add SchoolId to user`) for consistency with the majority of the history.

## No squashing/baselining

The project does **not** squash or baseline old migrations — every migration since `Init` (`20250130092339_Init.cs`) is still present and gets replayed in order on a fresh database. `ANALYZE.md` (§7.5) flags this as a build/analyzer-speed cost worth addressing (EF supports resetting to a single baseline migration for new environments while keeping full history in git), but as of this writing no such squash has happened — treat every migration in the folder as load-bearing for anyone provisioning a database from scratch.

## Adding a new migration

From the `src/` directory (the solution root, `src/GamaEdtech.sln`):

```bash
dotnet ef migrations add <Name> \
  --project Infrastructure/Infrastructure/GamaEdtech.Infrastructure.csproj \
  --startup-project Presentation/Api/GamaEdtech.Presentation.Api.csproj \
  --context ApplicationDBContext

dotnet ef database update \
  --project Infrastructure/Infrastructure/GamaEdtech.Infrastructure.csproj \
  --startup-project Presentation/Api/GamaEdtech.Presentation.Api.csproj \
  --context ApplicationDBContext
```

Notes:

- **`--project`** must point at the Infrastructure project (that's where `Migrations/` lives and where the new files get written); **`--startup-project`** must point at the API project, because there is no `IDesignTimeDbContextFactory` in the repo — `dotnet-ef` builds and boots the API's own host/DI at design time to resolve `ApplicationDBContext` and its configuration (connection string, etc.). The startup project must therefore compile cleanly. `migrations add` only diffs the compiled model against `ApplicationDBContextModelSnapshot.cs` and does **not** need a reachable database; `database update` does, since it actually applies SQL — its configuration (`appsettings.json` / `appsettings.Development.json`) must point at a reachable SQL Server instance for that command specifically.
- **`--context ApplicationDBContext` is required** (confirmed 2026-08-13) — `ApplicationDBContext` is the only `DbContext` type declared in this solution, but omitting `--context` still fails with "More than one DbContext was found," something the API host's DI container also registers as a `DbContext` at design time. Always pass it explicitly.
- Requires a **.NET 10 SDK** (the solution targets `net10.0`) and a `dotnet-ef` tool version matching the EF Core packages pinned in `Directory.Packages.props` (currently `10.0.9`). A local tool manifest pinning that exact version is committed at `src/.config/dotnet-tools.json` — run `dotnet tool restore` from `src/` once, then invoke `dotnet ef` as normal (it resolves to the pinned local tool automatically); no need to touch/rely on whatever `dotnet-ef` version is installed globally.
- **Migrations also apply automatically at process startup** — `Host.RunInternalAsync` calls `context.Database.MigrateAsync()` before the web host starts listening whenever the generic `Startup<TUser, TRole>` is used (`src/Core/Common/Hosting/Host.cs:63-83`). This means in normal local dev you often don't need to run `dotnet ef database update` by hand at all: just `dotnet run --project Presentation/Api --launch-profile GamaEdtech` against a behind-schema database. Manual `database update` is mainly useful for inspecting/generating SQL ahead of time (`dotnet ef migrations script`) or applying migrations without booting the full app.
- CI does **not** run migrations as a deploy step — the migration-related lines in `.github/workflows/main_gamaedtechv2.yml` (`dotnet ef database update`, `migrations bundle`) are present but commented out. In deployed environments, migrations are presumably applied by the auto-migrate-on-startup behavior above; there is no documented separate migration-bundle deploy step currently in use.

## Notable migrations

### `ImportLocations` — the one bulk-data-seeding example

`20250203080130_ImportLocations.cs` (`src/Infrastructure/Infrastructure/Migrations/20250203080130_ImportLocations.cs`) is the only migration in the project that bulk-seeds data via an embedded resource rather than `migrationBuilder.HasData(...)` or a handful of inline `InsertData` calls:

1. A `.resx` resource (`src/Infrastructure/Infrastructure/Resource1.resx`, generated accessor `Resource1.Designer.cs`) embeds a large text blob under the key `"Locations"` — a raw SQL script of roughly **156,000 single-line `INSERT` statements** into `Locations`, wrapped in `SET IDENTITY_INSERT ... ON` / `OFF`.
2. The migration reads the resource as bytes, decodes it as UTF-8, and originally executed the entire script as one `migrationBuilder.Sql(...)` call.
3. **The bug (now fixed):** submitting ~156k statements as a single batch exhausts SQL Server's query-compile memory on memory-constrained instances — **SQL error 701** ("There is insufficient system memory in resource pool 'default' to run this query"). This is a real operational risk for anyone running SQL Server with a small buffer pool (e.g. a dev container, a small VM, or the user-mode/proot SQL Server used for local dev in this environment).
4. **The fix:** the script is split on newlines and re-batched into **1000-line chunks**, each issued as its own `migrationBuilder.Sql(...)` call (`ImportLocations.cs:27-32`):

   ```csharp
   const int batchSize = 1000;
   var lines = sql.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
   for (var i = 0; i < lines.Length; i += batchSize)
   {
       migrationBuilder.Sql(string.Join(Environment.NewLine, lines[i..Math.Min(i + batchSize, lines.Length)]));
   }
   ```

   All chunks run over the same migration connection/transaction, so the `SET IDENTITY_INSERT Locations ON` at the top of the script and the corresponding `OFF` at the end still bracket every chunk correctly — chunking only changes how many statements SQL Server compiles per network round-trip, not the transactional/identity-insert semantics.

**Takeaway for future bulk-seed migrations:** if you ever need to embed a large generated SQL script in a migration again (large lookup-table imports, data backfills, etc.), follow this same pattern — chunk into batches of roughly 1000 lines/statements via repeated `migrationBuilder.Sql(...)` calls — rather than emitting the whole script as a single `Sql(...)` call, which does not scale past a few thousand statements on constrained SQL Server instances.

### `SchoolRank` — ranking system

`20260518191839_SchoolRank.cs` adds three plain nullable `int` columns to `Schools`: `CountryRank`, `StateRank`, `CityRank`. The migration itself is a trivial `AddColumn`/`DropColumn` pair — the actual ranking logic lives entirely in application code, not in the migration:

- `SchoolService.UpdateSchoolScoreAsync()` (`src/Application/Service/SchoolService.cs:1898-1975`) runs a single raw-SQL `UPDATE ... FROM` statement (via `uow.ExecuteSqlCommandAsync`) that:
  1. Computes a `RankScore` per school from comment ratings, presence of coordinates/website/email/phone/address, and image count (CTEs `CommentAgg`, `ImageAgg`, `RankScoreCalc`).
  2. Computes `CountryRank`/`StateRank`/`CityRank` as `DENSE_RANK() OVER (PARTITION BY ... ORDER BY RankScore DESC)`, partitioned by country, then country+state, then country+state+city (CTE `RankCalc`).
  3. Writes `CountryRank`/`StateRank`/`CityRank` back onto `Schools` only for rows where a value actually changed (the score itself is not stored; the `RankScore` column was renamed to `Rating` in `RenameRankScoreToRating` and later replaced).

  The column was originally named plain `Score`; renamed to `RankScore` on 2026-07-10
  (`20260710090320_RenameScoreToRankScore.cs`, a hand-written `RenameColumn`/`RenameIndex` pair —
  same shape as `20250913191122_Change Section To Board.cs`) once a separate, differently-purposed
  `Rating` field existed and the shared "Score" word became ambiguous between the two. See
  `docs/business/school-scoring-analysis.md` for the full history.
- This runs on a **weekly Hangfire recurring job** (`RecurringJob.AddOrUpdate<ISchoolService>("UpdateSchoolScore", t => t.UpdateSchoolScoreAsync(), Cron.Weekly(DayOfWeek.Sunday, 2, 0))`, registered in `src/Presentation/Api/Startup.cs:226`), i.e. ranks are a weekly batch recomputation, not maintained live on every write to `SchoolComments`/`SchoolImages`.
- Similar "add columns, then a Hangfire job maintains them" pattern applies to the denormalized `LikeCount`/`DislikeCount` counters on `Post`/`PostComment`/`SchoolComment`, kept in sync by `UpdatePostReactionsAsync`, `UpdatePostCommentReactionsAsync`, and `UpdateSchoolCommentReactionsAsync` (also registered in `Startup.cs:227-234`) — worth knowing when debugging "stale count" reports, since these are eventually-consistent, not transactional side effects of `Reaction` inserts.

### `SchoolListSortIndexes` — computed sort columns (2026-11-09)

Adds `Schools.LastActivityDate` and `Schools.HasImage` as non-stored computed columns (adding them is metadata-only, no
table rewrite) and three indexes filtered on `IsDeleted = 0`. Building them on 500k schools took about one second
locally. Indexes on computed columns and filtered indexes need `QUOTED_IDENTIFIER`/`ANSI_NULLS`/`ARITHABORT` ON in any
session that writes `Schools`; EF/SqlClient sessions have that, but an ad-hoc `sqlcmd` session needs `-I` or
`SET QUOTED_IDENTIFIER ON`, or its `UPDATE`/`DELETE` fails.

### Other operationally relevant migrations

| Migration | What it does |
|---|---|
| `20250130092339_Init.cs` | Baseline schema: ASP.NET Core Identity tables (`ApplicationRoles`, `ApplicationUsers`, claims/logins/roles/tokens) plus the earliest app tables. |
| `20250423190125_IsDeleted.cs` | Introduces the `IsDeleted` soft-delete column (on `Schools`) — the only entity using the `IDeletable` pattern to date. |
| `20260330211703_ContentLocalization.cs` | Introduces the `ContentLocalizations` table backing `IContentLocalizeable` (preceded by `20260324060613_Languages.cs` and `20260324201522_DefaultLanguage.cs`, which set up the `Languages` lookup table first). |
| `20260618212534_UserPasskey.cs` | Adds `ApplicationUserPasskeys` (WebAuthn/passkey support) — the newest Identity-adjacent table, and the only Identity FK using `Cascade` delete. |
| `20260625082807_ConvertPointsAndAvatar.cs` | Converts/adjusts points and avatar-related columns. |
| `20260710140837_AddSubscriptionQuotaEntities.cs` | Adds `Features`, `SubscriptionPlanFeatures`, `SubscriptionPlanPrices`, `SubscriptionPlanGatewayMappings`, `UserSubscriptions`, `UserSubscriptionQuotas`, plus `Payments.UserSubscriptionId`/`BaseCurrencyAmount`/`ExchangeRate`. `SubscriptionPlans.Price`/`Currency` still exist at this point — the hand-appended tail of `Up()` copies each plan's price into a default (`CountryCode = NULL`) `SubscriptionPlanPrices` row and seeds the `Features` catalog (see `docs/business/subscriptions.md`) before those columns are dropped in the next migration. |
| `20260710163756_RemoveSubscriptionPlanPricingColumns.cs` | Drops `SubscriptionPlans.Price`/`Currency`/`Point` now that pricing lives in `SubscriptionPlanPrices` and quotas in `SubscriptionPlanFeatures`. **`Down()` is lossy** — EF scaffolds the columns back with `defaultValue`, it does not restore the original per-row data (that only exists in `SubscriptionPlanPrices` after this point). |
| `20260713121347_AddContentOwnerCommission.cs` | Adds `ContentOwnerCommissions` (see `docs/business/content-delivery.md`). |
| `20260916061307_AddKindToPayment.cs` | Adds nullable `Payments.Kind` (see `docs/business/payments-and-points.md`, "`Payment.Kind`"). Backfills only the two provably-correct cases (`PointsTopUp`, `NewSubscription` via the `cs_...` `TransactionId` prefix) via raw SQL in `Up()` — deliberately leaves ambiguous existing rows (`Renewal` vs. `PlanSwitch`, indistinguishable from stored data alone) `NULL` rather than guessing. |
| `20260927113323_AddExamExportPurchase.cs` | Creates `ExamExportPurchases` (a user's paid `exams/export` of one exam in one format), with a unique index on (`UserId`, `ExamId`, `FileType`) and an FK to `ApplicationUsers`. Additive only, no data changes. See `docs/business/exams-and-content.md`, "Paid export". |
| `20260927151329_GeneralizeContentPurchases.cs` | Generalizes `ExamExportPurchases` into `ContentPurchases` (any pay-once content). **Hand-written**, not EF's scaffold (a drop-and-recreate that would lose the rows): renames the table and `ExamId` → `ContentId`, adds `ContentType` (existing rows = `ExamExport`, 1) and `Variant` (from the old `FileType`: 0 Pdf, 1 Word, 2 PowerPoint) as nullable, backfills, makes them NOT NULL (no default constraints left behind), drops `FileType`, and swaps the unique index. `Down()` reverses it, dropping any non-exam rows. Verified on a local database: existing rows kept with the right variants. |
| `20261007125356_StripeConnectPayouts.cs` | Stripe Connect payouts: adds `CommissionPayouts.Method` (tinyint, NOT NULL, default 0 = Manual for existing rows) and the `UserPayoutAccounts` table with a unique (`UserId`, `Method`) index. EF scaffold. |
| `20261019145252_AddCheckoutRecoveryOffer.cs` | Creates `CheckoutRecoveryOffers` (unique `AbandonedPaymentId`, FKs to `ApplicationUsers`, `Payments` twice and `SubscriptionPlans`) and seeds the `CheckoutAbandoned` (6) `NudgeTemplates` row **inactive**; `Down()` deletes that row and drops the table. EF scaffold plus the hand-added seed. Applied to a local database 2026-10-19. |
| `20261113124415_AddWeeklyReport.cs` | Weekly report (`docs/business/notifications.md`): adds `ApplicationUsers.WeeklyReportOptedOutAt` (nullable) and the `WeeklyReportLogs` table (unique `(UserId, WeekStart)`, index `(WeekStart, Kind)`, FK to `ApplicationUsers`), and inserts the `WeeklyReport` row into `Features` (hand-added SQL, `IF NOT EXISTS`, like `AddExamAnalysisFeature`). `Down()` removes that feature from plans and subscriptions first. Schema plus that one row; existing data untouched. Applied to a local database 2026-11-13. |
| `20261115065547_AddExamSubmissionDetails.cs` | Exam results recorded by the result proxy (`docs/business/exams-and-content.md`): adds nullable `ExamSubmissions.Percent` (`numeric(6,2)`), `ExamTitle` (`nvarchar(500)`) and `TimeTakenSeconds` (`int`), and index `(UserId, CreationDate)`. Schema only; existing rows keep null in the new columns. Applied to a local database 2026-11-15. |
| `20261115070456_AddUserActivity.cs` | Reads and listens (`docs/business/exams-and-content.md`): adds the `UserActivities` table (unique `(UserId, Type, ContentId, Day)`, indexes `(UserId, Day)`, `(ContentId, Type, Day)`, `(Day)`, FK to `ApplicationUsers` with cascade delete). Schema only. Applied to a local database 2026-11-15. |
| `20261021084458_AddTeacherReferralProgram.cs` | Teacher invite program (`docs/business/referrals.md`): adds `ApplicationUsers.ReferredByUserId` (FK to itself, indexed) and `ReferredDate`; makes `ContentOwnerCommissions.Source`/`ContentType`/`ExternalContentId`/`ExternalFileType` nullable and adds `PaymentId` (FK to `Payments`, unique filtered index); creates `ReferralMemberships` (unique `UserId`) and `PendingReferrals` (unique `Identity`). Schema only, no data change, existing rows untouched. `Down()` makes the commission columns required again, which fails if referral rows exist (delete them first). Applied to a local database 2026-10-21. |
| `20261022121110_AddAdminDashboardIndexes.cs` | Admin dashboard (`docs/business/admin-dashboard.md`): filtered indexes for the "needs attention" counts, `IX_Tickets_Unread_LastActivityDate` (`IsReadByAdmin = 0`) and `IX_Contributions_CategoryType_CreationDate` (`Status = 1`), plus `IX_PostComments_Status`; creates `ReferralIpSightings` (unique `UserId`+`IpHash`). Index and table creation only. Applied to a local database 2026-10-22. Most recent migration at the time of writing. |
| `20261202075244_MoveAddedBoardsToListEnd.cs` | Data only: curriculum boards the school bots created (`CreationUserId` set, created from 2026-12-01) still at `ListOrder` 0; boards an admin added before that keep their place. They get the orders after the last board, oldest first, and their board lookup items (`LegacyTaxonomyItems`, kind 1) the same order. A new board with order 0 now gets that itself (`CurriculumAdminService.SaveBoardAsync`). |
| `20261007115733_CommissionPayouts.cs` | Adds `CommissionPayouts` (payout requests against `ContentOwnerCommissions`, see `docs/business/content-delivery.md`, "Payouts") with the filtered unique index `IX_CommissionPayout_UserId_Open` (`[Status] IN (0, 1)`). EF scaffold, new table only. |
| `20261006085339_TicketLastActivityIndex.cs` | Replaces `IX_Tickets_IsReadByAdmin_LastActivityDate` with `IX_Tickets_LastActivityDate` (DESC): the admin ticket list no longer sorts unread-first. Index only, no data changes. |
| `20261005093412_TicketLastActivityDate.cs` | Adds `Tickets.LastActivityDate` (NOT NULL `datetimeoffset`) and index `IX_Tickets_IsReadByAdmin_LastActivityDate` (`IsReadByAdmin` ASC, `LastActivityDate` DESC, matching the sort) for the admin ticket list sort. EF scaffold plus a hand-added backfill (`OUTER APPLY` over `TicketReplies`: newest reply date, else `CreationDate`) between the column and the index. Not yet applied to a database at the time of writing. |

Several migrations exist purely to correct earlier ones in-place (`20250210062903_Size.cs` → `20250213211600_NewSize.cs`; `20250222200927_SchoolLocation.cs` → `20250223161813_SchoolLocation2.cs`; `20250506161939_SchoolCoverImage.cs` → `20250508110618_RemoveCoverImage.cs`) — normal iteration during active schema design, not a sign of a broken process, but a reminder that the full history (not just the latest state) must be replayed for a from-scratch database per the no-squashing note above.

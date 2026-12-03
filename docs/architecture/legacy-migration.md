# Moving off gama-api (finished)

gama-api, the legacy backend, was shut down for good on 2026-11-26. Every domain it served (past papers, exams,
tutorials, the lookup lists, the curriculum, sign-in) is answered from this backend's own tables, and on 2026-12-01 the
code that read from it or switched between it and this backend was removed. Nothing here calls gama-api any more, and
nothing may: data copied from it is owned and edited here.

## What was removed on 2026-12-01

- **The migration switch**: `IMigrationRouter`, its `Migration:Routes`/`Migration:WriteRoutes` settings, the `Shadow`
  comparison and the `MigrationRoute`/`MigrationDomain` enums. Each service now calls its source directly
  (`IPastPaperSource`, `IExamSource`, `ITutorialSource`, `ITaxonomySource`, one implementation each: the `Native*`
  classes). The "refused until … is Native" checks (`notNative`) went with it: every admin screen writes here.
- **The gama-api proxy**: `CoreProvider`/`ICoreProvider` and its `Core:*` URLs (only `Core:Cdn`, this backend's own CDN,
  is left), the gama-api download provider (`GamaApiContentDeliveryProvider`), and the search's fallbacks to gama-api.
  A search of a type only gama-api had (multimedia, Q&A, blogs) answers no rows with the counts of the others; the
  related rows of such a page are refused.
- **The copies from gama-api's database**: `ILegacyDatabaseReader` (MySQL, `Migration:LegacyDatabase`) and the jobs
  that used it: `ImportPastPapers`, `ImportPastPaperPurchases`, `ImportTutorials`, `ImportTopicMatches`, `ImportExams`
  and `SyncLegacyTaxonomy`, and `SyncCoreBoards` (it copied gama-api's boards into `Boards`; boards come from the
  curriculum). On start-up their Hangfire entries are removed (`RecurringJob.RemoveIfExists`).
- **The curriculum copy's job and button**: `CopyCurriculum` (daily) and `POST admin/curriculum/copy`. They were already
  refused once the curriculum was edited here; running the copy now would overwrite those edits. The copy itself
  (`ICurriculumCopyService.CopyAsync`) went on 2026-12-03 with the lookup lists (route 1, phase 6, below).
- **gama-api sign-in**: a raw gama-api JWT is no longer accepted as a bearer token (`VerifyLegacyTokenAsync`,
  `ValidateLegacyJwtAsync`, `Core:JwtSigningSecret`). Only this backend's `{userId}|{token}` shape is.
- **Forwarding the caller's token** on downloads and the "legacy session rejected" (401) answers of
  `Downloads` and `Downloads/papers/{id}/owned`.

## What is left from gama-api, on purpose

- **Old ids at the API edge** (route 1, done 2026-12-03). The lookup lists (`LegacyTaxonomyItems`,
  `LegacyTaxonomyItemParents`, `LegacyTaxonomyRelations`) were this backend's own tables, not gama-api's, and every paper,
  exam, tutorial and school row stored their ids. Phase 6 (2026-12-03, migration `DropLookupLists`) dropped them, with
  the content's old id columns (`Core*`, `Variant`, `CurriculumLinkDate`), the copy's review list
  (`CurriculumCopyIssues`), the native board lists (`Boards`, `SchoolBoards`; schools use `SchoolQualifications` only) and
  the unused `Grades`/`Subjects`/`Topics`/`Questions` tables and their services and endpoints, the mirror
  (`CurriculumMirror`), the copy and `admin/types`. Everything dropped was copied to `Backup_*_20261203` tables first.
  Content refers to curriculum rows by foreign keys only; the API, URLs and forms still speak the old ids, which are
  each curriculum row's `LegacyId` and are translated at the API edge only (`CurriculumLinking` for requests,
  `CurriculumLegacyIds` for answers, the save's `PlaceInput`/`TopicsInput`/`TypeInput`). A row made in the admin gets a
  fresh old id from the `CurriculumLegacyIds` sequence (`CurriculumLegacyIdAssigner`), never one used before. How it got
  there, phase by phase: the first part (2026-12-01): exam types, the one list never copied, got `CurriculumExamTypes`, and
  content on three deleted duplicate subjects moved to the live ones (`docs/business/curriculum.md`, "Content on deleted
  duplicates"), so every id content uses for a board, grade, subject or paper type has a curriculum row, apart from the
  few left unplaced on purpose. Reading page titles from the curriculum (#1168, #1169) was released on 2026-12-02 and
  reverted the same day: topics deleted in the lookup lists still appear on many pages (on production 552 topic ids, on
  418 published tutorials, 57 exams, 31 papers and 344 questions), and the curriculum has no rows for them, so their
  titles disappeared. Those topics need a curriculum home (or the content cleaned of them) before the pages can move.
  Done on 2026-12-02 by re-tagging the content to today's topics (`docs/business/curriculum.md`, "Content on deleted
  topics").
  Then put back (second attempt): pages take every title, subject picture, topic unit flag and order from the curriculum
  by `LegacyId` (`CurriculumLookup`). A topic is a unit by the curriculum's `IsUnit` (gama-api's `**` mark and metadata test
  missed some units, so a few more topics show as units than before); titles lose the leading space many lookup titles had;
  "nv" (no variant) is no longer sent as a variant title; topics have no page range (none had one).
  Phase 5b, pages (2026-12-02): paper, tutorial and exam pages, search items, exam questions and related content print
  their board, grade, subject, paper type, variant, exam type and topics from the content's curriculum keys, turned into
  old ids once per answer (`CurriculumLegacyIds`); the "+"-joined topic field comes from `CurriculumContentTopics` in its
  saved order (`Position`). Related content, the exam-type filter, the random question and the lesson tree's tutorials
  per topic also use the keys. Since 2026-12-03 the curriculum landing pages (filter panel counts, landing papers, paper
  SEO, lesson tree), exam results and the dashboard's exam suggestions do too, and the admin exam, question and tutorial
  lists and forms and the teacher's and admin's paper lists, and the exam builder (question bank, question and exam
  forms), the MCP past paper search, a paper's SEO file labels, download pricing, detection's paper type counts and topic
  matching's first tutorials. Phase 5b part 3 (2026-12-03): saves give the API's old ids as a non-stored input
  (`PlaceInput`, `TopicsInput`, `TypeInput`), which the database context turns into the curriculum keys; no production
  code writes or reads the `Core*` columns any more. Phase 6 (2026-12-03) dropped them, as above.
  Phase 5b, search (2026-12-02): paper, tutorial and exam searches translate the request's old ids to curriculum rows once
  (`CurriculumLinking.PlaceAsync`, `RowsOfAsync`) and filter on the content's curriculum keys; topics and linked topics
  match through `CurriculumContentTopics` (`TopicMatching.OnTopics`) instead of text matching on the "+"-joined field. An
  old id the curriculum doesn't know matches nothing (no content carries one since the 5a migration); a course matches
  nothing (none exist). Pages still print the old ids; they move next.
  Phase 5a (2026-12-02): content's curriculum keys are real foreign keys, written on every save by the database context
  (`CurriculumKeys`), so a curriculum row in use can't be deleted and the `LinkCurriculumContent` job is gone (migration
  `EnforceCurriculumContentKeys`). Readers still filter and print by the lookup ids; moving them onto the keys is 5b.
  Phase 4 (2026-12-02): writes and checks read the curriculum too. Exam and tutorial admin check that a board, grade,
  subject and topic exist (and name them) by old id in the curriculum, a teacher's paper takes `IsPaper` from the
  curriculum's paper or resource type, paper detection matches boards, grades, subjects, paper types, variants and extra
  file types against the curriculum's lists, and pricing no longer falls back to an old lookup item's
  `price_multiplier` (every extra file type has its own on production). A tutorial's `TopicOrder` is its last topic's
  place in the curriculum list (migration `RenumberTutorialTopicOrder`).
  Phase 3 (2026-12-02): topic links are the curriculum's only. Searches always follow `CurriculumTopicLinks` (the
  `_curriculum` query flag is gone), a place the curriculum doesn't know is only itself, and topic matching reads topics,
  subjects and titles from the curriculum and writes only `CurriculumTopicLinks`; `LegacyTaxonomyRelations` is no longer
  read or written.
  Phase 2 (2026-12-02): the website's lists come from the curriculum too ("Lookup lists" below); the papers on "nv" (7813,
  6,262 on production) are stored as having no variant (migration `LinkResourceTypesToBoards`).
- **Purchases made on gama-api** (`LegacyPastPaperPurchases`): copied before the shutdown, for buyers who don't have an
  account here yet. The daily `LinkPastPaperPurchases` job turns each into a `ContentPurchases` row once its buyer signs
  up (matched by `CoreId`). See `docs/business/past-papers.md`.
- **gama-api's ids and answer shapes.** Copied rows keep gama-api's ids (`PastPapers.Id` is gama-api's `tests.id`
  forever), and the content endpoints still answer in gama-api's JSON shape, which the website reads.
- **`CoreId`/`CoreOwnerId` columns.** Kept as data; ownership is `OwnerUserId` only. Only the purchase link above still
  matches on `CoreId`.
- **`ContentSource.GamaApiLegacy`** marks commission rows recorded while downloads went through gama-api.

## Lookup lists: what the native source does

`NativeTaxonomySource` answers `types/list` (the website's dropdowns, `GET Search/types`). Since 2026-12-02 (route 1,
phase 2) it reads the curriculum, listing only rows with an old id (`LegacyId`), which is still the id content and the
website use: `section` the boards, `base` a board's qualifications, `lesson` a qualification's syllabuses ("Name (Code)",
under the key `0,grade`; a course other than 0 has none, since courses are gone), `topic` a syllabus's topics in tree order
(a unit, then its chapters; `season` is the curriculum's `IsUnit`), `test_type` a board's papers (one per old id, however
many of its subjects have it) then the resource types it offers (`CurriculumBoardResourceTypes`), `exam_type` the exam
types, `test_extra_file` the document types with an old id, `variant` the variant options (one per old id). gama-api's
fields and rules are kept: every column as text, a subject's `parent2`/`metadata` (now always `"0"`/`""`), a
classification's `is_paper`, a list that needs a parent fails without one, `is_paper`/`is_school` filters. Differences from
the old lists: items under deleted boards, grades and subjects are gone (only reachable by id, never from the menus),
`list_order` of a topic is its place in the list, a classification's `parent` lists the boards that have it, and
`is_paper=0` keeps every resource type the board offers (gama-api kept only those whose first parent was that board).
The tutorial lesson tree and the dashboard's subject list use the same rows. Answers are cached like the search (5
minutes, Redis and Cloudflare).

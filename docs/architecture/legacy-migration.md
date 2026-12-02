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
  (`ICurriculumCopyService.CopyAsync`) is kept only because the tests fill the model with it.
- **gama-api sign-in**: a raw gama-api JWT is no longer accepted as a bearer token (`VerifyLegacyTokenAsync`,
  `ValidateLegacyJwtAsync`, `Core:JwtSigningSecret`). Only this backend's `{userId}|{token}` shape is.
- **Forwarding the caller's token** on downloads and the "legacy session rejected" (401) answers of
  `Downloads` and `Downloads/papers/{id}/owned`.

## What is left from gama-api, on purpose

- **The lookup lists** (`LegacyTaxonomyItems`, `LegacyTaxonomyItemParents`, `LegacyTaxonomyRelations`). Despite the
  name they are this backend's own tables, not gama-api's: every paper, exam, tutorial and school row stores their ids
  (board, grade, subject, topic, paper type, extra file type), the API answers and filters use those ids, and pricing,
  detection, topic matching and search read them. They are edited only through Admin › Curriculum, which writes each
  change into them too (`CurriculumMirror`); `admin/types` reads them and refuses changes (`curriculumNative`). Moving
  the content onto the curriculum's own rows (looking them up by `LegacyId`), then dropping these tables and the mirror,
  is the next step. Its first part (2026-12-01): exam types, the one list never copied, got `CurriculumExamTypes`, and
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
- **Purchases made on gama-api** (`LegacyPastPaperPurchases`): copied before the shutdown, for buyers who don't have an
  account here yet. The daily `LinkPastPaperPurchases` job turns each into a `ContentPurchases` row once its buyer signs
  up (matched by `CoreId`). See `docs/business/past-papers.md`.
- **gama-api's ids and answer shapes.** Copied rows keep gama-api's ids (`PastPapers.Id` is gama-api's `tests.id`
  forever), and the content endpoints still answer in gama-api's JSON shape, which the website reads.
- **`CoreId`/`CoreOwnerId` columns.** Kept as data; ownership is `OwnerUserId` only. Only the purchase link above still
  matches on `CoreId`.
- **`ContentSource.GamaApiLegacy`** marks commission rows recorded while downloads went through gama-api.

## Lookup lists: what the native source does

`NativeTaxonomySource` answers `types/list` (the website's dropdowns, `GET Search/types`) with gama-api's old rules:
deleted items are left out; a list is ordered by its list order (then id); "under a parent" means the parent is one of
the item's parent keys; a subject's key is `course,grade` with course 0 when none is given; a list that needs a parent
fails without one. Each item is sent as gama-api sent it: its columns as text, a subject's `parent2`/`metadata`, a
topic's `season` (its `**` marks taken off the title), a classification's `is_paper`. The lists it holds are `section`,
`base`, `course`, `lesson`, `topic`, `test_type`, `exam_type`, `test_extra_file` and `variant`; any other list name is
refused. Answers are cached like the search (5 minutes, Redis and Cloudflare).

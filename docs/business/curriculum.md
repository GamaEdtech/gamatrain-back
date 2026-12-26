# Curriculum model (any exam board, defined as data)

Since 2026-11-28 (phase 1 of the curriculum proposal). Boards, levels, subjects, papers, sessions and variants were a
copy of gama-api's lookup lists (`LegacyTaxonomyItems`, dropped on 2026-12-03) plus board details written into the website (Cambridge ids,
sessions per grade, variants 1-3, years, code regexes, Cambridge-only SEO). The curriculum model replaces both with data
an admin edits: define a board, and its filter panel, paper codes, topic links and SEO texts follow.

## Phases and the switch (no downtime)

Each phase is its own PR. Nothing visitors see changes before phase 4, and every step can be undone with a setting.

| Phase | What | Visitors |
|---|---|---|
| P1 (this) | Tables, the admin API (`admin/curriculum`), the link rules, the SEO templates | no change |
| P2 | A rerunnable copy job fills the tables from the lookup lists (each row keeps its old id in `LegacyId`), schools are linked, counts are checked | no change |
| P3 | Filters and search answer from the model (checked against the old answers first) | no change |
| P4 | The website reads the model; board, qualification and syllabus pages | changes |
| P5 | Edits are made here only; the old lists are dropped later | — |
| P6 | Paper detection as data, new boards added by admins | — |
| P9 | Schools pick and list boards from the model (by code); the boards list comes from the model | changes after the switch |

Phases 3 to 5 were switched with the same router as the move off gama-api. Since 2026-12-01 the switch is gone and the
model is always on: the website reads it and edits are made here only (see `docs/architecture/legacy-migration.md`).

**Copied rows** (`LegacyId` set) are edited like any other. A row is kept while something uses it: content placed on
it (papers, tutorials, exams, questions), a school teaching the board, a paper file of the document type, content
tagged with the topic, or its own child rows; the admin answers `inUse`. The old id alone doesn't keep a row: since
2026-12-03 every new row gets one, so a row added by mistake can still be deleted (until then any row with an old id was
refused). The question paper, its Word file and the mark scheme document types are built in and never deleted.

## The model

| Table | Holds |
|---|---|
| `CurriculumBoards` | A board: slug (the board's name in URLs: its landing page `/boards/{slug}` and since 2026-12-04 its search lists `/search/{type}/{slug}/...`, so a long-named board's slug should be its short name's, `bise-dhaka`, not `board-intermediate-secondary-education-dhaka`; changing a slug moves those URLs, and the old ones redirect to the new ones, see "Slugs"), names (since 2026-12-03 a name or short name may not match another board's name or short name, case, spaces and punctuation ignored: the admin answers `Duplicate` on `name`/`shortName`, so a bot that misses a board can't make it again), country (ISO 3166-1 alpha-2, null = international), parent board, logo, website, `IsMaster` (GAMA, at most one), `IsDefault` (at most one), `IsEnabled` (hidden until on), `ListOrder` (boards are listed by it, then by name; a board created with order 0, as the admin form and the school bots send, goes after the last one, so new boards end the list), the paper `CodeTemplate`, default language |
| `CurriculumBoardFilters` | The filters its panel shows (`CurriculumFilterKeys`: level, subject, year, series, paper, tier, `variant.{kind}`, language), each with the board's label ("Exam" for NSC's series), chips or dropdown, order, on/off |
| `CurriculumBoardTabs` | A tab's link scope when it differs from the default (see "Topic links") |
| `CurriculumBoardLinkOrders` | The order of the other boards' items in its lists |
| `CurriculumQualifications` | IGCSE, IB Diploma, CSEE (Form 4), Class 12... (the copied grades) |
| `CurriculumSubjects` | A subject across boards ("Mathematics") |
| `CurriculumSyllabus` | A qualification's subject with the board's code: 0580 Mathematics, 031 Physics (the copied subjects) |
| `CurriculumPapers` | A syllabus's components: "Paper 4" (chip "4"), tier |
| `CurriculumSeriesTypes` | When exams are sat: May/June (code M/J, file letter s, months 5,6), per board or one qualification |
| `CurriculumVariantKinds` / `CurriculumVariantOptions` | Zone 1/2/3, time zone TZ1/TZ2, set 65/2/3... A board with none shows no variant filter |
| `CurriculumDocumentTypes` | qp, ms, insert, audio... with label and icon |
| `CurriculumExamTypes` | What kind of exam an exam is: Paper 1, Topical, Multiple Choice, Olympiad... (gama-api's `exam_type`, lookup list 22, which the copy never brought over; filled on 2026-12-01 with each type's old id in `LegacyId`, the id the API speaks; exams point at it by `CurriculumExamTypeId`) |
| `CurriculumBoardResourceTypes` | The resource types a board offers (Worksheets for Cambridge, Edexcel, AQA, OCR and GAMA; Student Books for Edexcel only): the board's classification list on the website after its papers. Since 2026-12-02, filled from the old list's parents and the boards whose papers use each type; not editable in the admin yet |
| `CurriculumTopics` | A syllabus's units and chapters, in order (two levels). A unit is `IsUnit`; gama-api marked it by starting the title with "**", which the copy kept in the name until 2026-12-03 (migration `RemoveTopicStarMarks`) |
| `CurriculumTopicLinks` | A reviewed link between a GAMA topic and another board's topic, `Exact` or `Partial` |
| `CurriculumSeoTemplates` | Title and description templates per page kind, default (no board) or a board's own |
| `CurriculumSlugHistories` | The slugs a board, qualification or syllabus had before (see "Slugs") |

Names in other languages use the existing `ContentLocalizations` (`admin/contentlocalizations`), with the entity name as
content type (`CurriculumBoard`, `CurriculumSyllabus`...) and the `Languages` table.

## Slugs

A board's, qualification's (level's) and syllabus's (subject's) `Slug` is its URL name on the website: the landing pages
(`/boards/{board}/{level}/{subject}`) and the search lists (`/search/{type}/{board}/{level}/{subject}`). The admin sets it
(lowercase letters, digits and dashes); renaming a name or short name never changes it.

Since 2026-12-04 a slug can change without breaking links. When a save changes one, from the admin or a bot, the save hook
(`CurriculumSlugs`, Infrastructure) keeps the old one in `CurriculumSlugHistories` in the same save; a slug changed back to
one it had is taken out of the history again (it is current). The public lists (`boards`, the levels and subjects, the
`types` lists) give each item its `previousSlugs`, newest first, and `landing/...` finds a page by an earlier slug too,
answering with the current slugs. The website redirects (301) a URL with an earlier slug to the same page under the
current one, so search rankings carry over. A current slug always wins over another item's earlier one.

## Topic links

Decided 2026-11-28 (`CurriculumLinkRules`):

- Links go **through GAMA only, one hop**: Cambridge reaches Edexcel through the GAMA topic both are linked to, never
  further (today's links chain without limit). A link joins a GAMA topic and another board's topic; the admin refuses
  anything else.
- Only **exact** links bring content into lists. **Partial** ones are only "related" on a detail page.
- Each tab of a board has a **scope**: `Own`, `OwnAndMaster` (own, then GAMA's) or `All` (own, GAMA's, then the other
  linked boards'). Default: **`All` for every tab** (since 2026-12-04; before, past papers were `Own`, so a new board's
  past papers list stayed empty even with its topics linked). An admin changes it per board and tab; a scope set back to
  its default is not stored, so a board that should keep its past papers to its own needs `Own` set on that tab.
  The paper list is the study materials tab when it is asked with `is_paper` `0` or `false` (the website's list sends
  `false`, the counts `0`), else the past papers tab. Until 2026-12-04 only `0` was, so a board's study materials count
  included other boards' linked materials but its list didn't show them.
- The **order** is always own, GAMA, then the other boards: first those in the board's `CurriculumBoardLinkOrders`, then
  the rest by their list order.
- **Matching** (since 2026-12-02): a list's own place is matched on the content's curriculum keys (syllabus, else board and
  level), a topic's on its topics (the topic and its chapters) through `CurriculumContentTopics`; paper type and variant
  filters by the curriculum rows of that old id. The API still takes old ids; they are translated once per request. What
  the links bring in is read from `CurriculumContentPlacements` (since 2026-12-04, see "Linked lists" below).
- Each group carries its `source` (`own`, `gama`, `otherBoard`), so the website shows "From GAMA" and "Same topic in
  other boards" without knowing any board. A unit's list includes its chapters. The lesson tree follows the tutorials tab.

## Linked lists

What a topic's exact links bring into a list is **stored**, not worked out per request (since 2026-12-04). Until then each
list request resolved the links into lists of hundreds of topic ids and matched content with one `EXISTS` per group,
`OR`ed with the board's own rows; on production a Cambridge past papers count averaged 75 s (up to 289 s, 3.5M reads), and
a list ran that count, the list and one query per group. Cambridge's past papers tab was set to `Own` as a stopgap.

- **`CurriculumContentPlacements`**: one row per (content, the topic whose list shows it, the GAMA topic the link goes
  through, source, source board), past papers, tutorials and exams only (exam questions are never listed by board). For a
  GAMA topic M and the topics exactly linked to it: content on M is in each linked topic's list as `Master`; content on a
  linked topic Y is in M's list and in the lists of the other linked topics of another board than Y's, as `OtherBoard`
  (`CurriculumPlacementSync.Build`, the same rules as `CurriculumLinkRules.Resolve`). The board's own content is **not**
  stored: it is found on the content's own keys or topics. Each row also keeps its view topic's board, so a whole board's
  list needs no topic join. About 3,900 rows on production (2026-12-04).
- **Reading** (`CurriculumLinking.LinkAsync`): the list is the board's own rows `UNION ALL` the rows the placements bring
  in that are not own, so each half uses its index (an `OR` made SQL Server read every paper); the SQL has a few fixed
  parameters, never a list of ids. The tab's scope picks the sources (`Own`: none; `OwnAndMaster`: `Master`, or for GAMA
  `OtherBoard`; `All`: both). The order (own 0, GAMA 1, then each other board from 2 in the board's order) is worked out
  per request; the labels of a page come from one query (`RanksAsync`).
- **Kept current** by the save hook (`CurriculumPlacements`, after `CurriculumKeys` in `ApplicationDBContext.SaveChanges`):
  the rows of the content whose topics a save wrote, of the GAMA topics whose links it added, removed or changed, of the
  GAMA topics a moved topic is linked to, and all of them when a board becomes or stops being GAMA or a level or syllabus
  moves. A daily Hangfire job (`SyncCurriculumPlacements`, 00:50, `ICurriculumAdminService.SyncContentPlacementsAsync`)
  rebuilds anything that differs and logs a warning when it had to: a link or content topic written outside the context
  (raw SQL, `ExecuteUpdate`) is only picked up by it. The migration fills the table (about 0.1 s on production).

## SEO titles and descriptions

Written by the backend (`CurriculumTemplate`, `ICurriculumService.GetSeoAsync`), so the website, the sitemaps and the
MCP say the same thing and an admin changes them without a deploy. The migration seeds the defaults (`CurriculumSeoDefaults`):
the website's own texts as of 2026-11-28 (search tabs, paper, study material, exam and tutorial pages), plus new ones
for the board, qualification and syllabus landing pages. A board's own template wins over the default. Phase 2 attaches
Cambridge's paper texts (`CambridgePastPaper`, code `{syllabusCode}/{paperVariant}/{seriesCode}/{yy}`) and GAMA's
tutorial title to those boards.

Template syntax:

- `{name}` is a value; outside brackets it is required.
- `[...]` is optional, dropped when a value in it is empty.
- `a || b` are alternatives: the first whose required values are all there is used; the last can be plain text (the
  fallback when no board is chosen).
- Spaces are collapsed, a space before `. , ; :` is removed, and a phrase of up to four words repeated back to back is
  said once ("Cambridge Cambridge IGCSE" → "Cambridge IGCSE").
- Only the exam page's description is cut (155 characters at a word, as the website did).
- The admin's preview (`POST admin/curriculum/seo-preview`) warns when a title is over 60 characters or a description
  outside 70-160, what search results show.

### A paper's texts name its real files (since 2026-12-26)

`PaperSeoText` works these values out from the paper's files, so a text never promises a file the paper doesn't have (the
earlier default said "with mark scheme" on every paper):

| Value | Example | Empty when |
|---|---|---|
| `{name}` | the paper's title; a comma in the code becomes a slash (`9700,42` → `9700/42`), and a mark scheme it doesn't have is taken out | the paper has no title |
| `{fileTags}` | `QP & MS + Insert`, `QP with Answers` (answers inside the question file) | no files, the title already says what the file is (mark scheme, answers, insert, notes, PDF), or the paper is outside the title test |
| `{fileWords}` | `question paper, mark scheme and insert` | no files |

`{files}` is the earlier name of `{fileWords}`, kept for templates that use it. It no longer lists file codes such as
`0580_s23_qp_42`: they brought no clicks.

- Cambridge papers: `Chemistry 0620/43/M/J/22 QP & MS – May June 2022 Cambridge IGCSE`. People search for the full code, "QP" and "MS".
- Other boards: `Physics WPH14/01 January 2025 QP & MS – Edexcel IAS/IAL`.
- Books and study materials keep the uploader's wording, "PDF" included: that is how they are searched for.

**Title test.** Only papers with an even id get the new title (`PaperSeoText.HasNewTitle` leaves `{fileTags}` empty for the
others, so their template falls back to the earlier title). The descriptions are new for every paper. Compare clicks per
impression of even and odd ids after four weeks, then use the better title for all and remove the switch.

The migration `UpdatePaperSeoTemplates` changes a template only where it is still the seeded one; an admin's text is kept.

## The copy (phase 2)

History: the copy (`ICurriculumCopyService.CopyAsync`) filled the model once, before it was edited here. Its job
(`CopyCurriculum`) and admin button were removed on 2026-12-01, since running it again would overwrite those edits, and
its code, review list (`CurriculumCopyIssues`) and check (`admin/curriculum/copy/check`, `copy/issues`) on 2026-12-03,
with the tables it read (`LegacyTaxonomyItems`, `LegacyTaxonomyRelations`, `SchoolBoards`; kept as `Backup_*_20261203`
tables). The tests now seed the curriculum directly (`CurriculumTestData`, `CurriculumFixture`). What it made of each
source:

| Source | Becomes |
|---|---|
| Boards (list 1) | `CurriculumBoards`; GAMA (7131) the master board, Cambridge (6627) the default with its paper code template, the website's short names (CIE, IB...) |
| Grades (2) | `CurriculumQualifications`, under their board; a grade under several boards is placed under the first and reported |
| Subjects (4) | `CurriculumSyllabus`, under their grade; the code from the metadata or the title ("Mathematics (0580)" → Mathematics, 0580); the subject across boards from `GamaSubjects`' named groups (Biology, Chemistry, Physics, Geology, Mathematics, Further Mathematics, Statistics, Decision Mathematics) |
| Topics (11) | `CurriculumTopics`; gama-api lists them flat, so a unit (`season`) and the chapters after it in list order become a unit with its chapters (a chapter before any unit stays at the top) |
| Classifications (6) that are papers | `CurriculumPapers` of each syllabus whose past papers use them ("Paper 4", chip "4") |
| Classifications that are not papers | `CurriculumResourceTypes` (Worksheets, Predicted Papers...) |
| Variants (29) | Each board's `variant` kind with the values its papers use; `nv` is no variant |
| Extra file types (20) | `CurriculumDocumentTypes` with the website's codes (in, sf, ci, tn, qr, i2, pm), plus qp and ms |
| Links between topics | `CurriculumTopicLinks` (exact) when they join a GAMA topic and another board's; any other link is reported. A link removed at the source is removed here |
| `SchoolBoards` | `SchoolQualifications` (school → board), through the native board's code; mirrored the same way |

Set **once** per board or level (an admin's later edits are kept): the sessions per level the website's search showed
(`SEARCH_MONTHS_BY_LEVEL`, with Cambridge's codes, file letters and title words such as "May June"), else one per month
its papers were sat in; the search panel's filters (Level, Subject, Year, Session, Paper, and Variant where the board has
variants); Cambridge's past paper SEO texts and GAMA's tutorial title.

What couldn't be placed without guessing went to a review list, and a check counted each list against its source (missing
had to be 0 before phase 3) and how much content found its place in the model.

**Orphans counted as deleted** (since 2026-12-01). A level, subject or topic that isn't deleted
itself but has no live parent (every board, level or subject above it is deleted, missing or itself an orphan) is skipped
by the copy without a review row, and is not a source row in the check. On production the first check showed 21 levels,
29 subjects and 163 topics "missing", all under deleted boards (Kangaroo, Türkiye, IB, an old "Lower Secondary" board),
deleted levels or subjects, or an empty parent. They held 12 papers, no exam or tutorial, which no board showed before the
switch either; they still count as "left out" in the content part of the check.

## Reading the model (phase 3)

- **Content lists** (`search` past papers, study materials, Exam Hub and tutorials tabs, `search/papers`): the search marks the query it sends to the native sources (`CurriculumLinking.Flag`, never taken from a visitor), and they
  take their topic links from the model (`CurriculumLinking.LinkAsync`, reading `CurriculumContentPlacements`, see
  "Linked lists"): one hop through GAMA, exact links, the board's tab scope, a unit with its chapters. Rows are ranked own
  → GAMA → each other board, then in the list's order, and each item carries `link_source` (`own`, `gama`, `otherBoard`)
  for the website's labels. The request's old ids are translated to curriculum rows once.
- **Public read API** `api/v1/curriculum/...` (anonymous, cached five minutes). Every answer is
  `{ native, data }`; `native` is always true since 2026-12-01 (it was the website's switch).

| Endpoint | Answers |
|---|---|
| `boards`, `boards/{id}/levels`, `levels/{id}/subjects`, `subjects/{id}/topics` | The pickers' lists, each item with its `legacyId` (what today's search and forms take); boards, levels and subjects also with their `previousSlugs` (see "Slugs") |
| `filters?section=&base=&lesson=&isPaper=` | The board's panel in order: key, the search `param` it sets, label, style, options with live counts (empty ones left out) |
| `seo?page=&section=&{values}` | A page's title and description from the board's template, else the default |
| `seo/paper/{id}` | A past paper's or study material's texts with every value worked out from the model (code, session words, paper and variant, file list), as `useCambridgeSeo` wrote them |
| `tree/{subjectId}` | The lesson tree from the model with linked tutorials, in the shape of `search/tutorials/lessonTree` |
| `boards/{id}/schools?cityId=` | Schools teaching the board (`SchoolQualifications`) |
| `landing/{board}/{level?}/{subject?}` | A landing page by slugs (current or earlier, see "Slugs"): what is under it, paper count, SEO texts, schools |

## The write switch (phase 5)

- **Content keys.** Past papers, tutorials, exams and exam questions carry nullable `CurriculumBoardId`,
  `CurriculumQualificationId` and `CurriculumSyllabusId`; a paper also `CurriculumPaperId` (a paper type) or
  `CurriculumResourceTypeId` (worksheets, coursebooks...), `CurriculumVariantOptionId` and `CurriculumSeriesTypeId`; an
  exam `CurriculumExamTypeId`; an extra file `CurriculumDocumentTypeId`; and the topics are rows of
  `CurriculumContentTopics` (exam questions too since 2026-12-02). Since 2026-12-02 (route 1, phase 5a) they are **real
  foreign keys**, written on **every save** by the database context (`CurriculumKeys`, Infrastructure) from the save's
  input: the API's old ids in `PlaceInput`/`TopicsInput`/`TypeInput` (not stored; a row given only an input is placed too),
  whatever saved it (admin, teacher forms, the MCP import, bots). A key with no curriculum row is
  null, with one exception: a paper filed under a paper type its board has on another syllabus, but not on its own, gives
  its own syllabus that paper type (copied from the board's row; since 2026-12-03, migration
  `AddMissingSyllabusPaperTypes` for papers saved before), so it keeps its type. A curriculum row content uses can't be deleted: the admin answers `inUse`. The 15-minute
  `LinkCurriculumContent` job that placed content before is gone (its `CurriculumLinkDate` column was dropped on 2026-12-03);
  it only revisited changed rows, so 2,342 paper, 6,235 variant and 1,683 session keys on production pointed at rows the
  admin's list saves had made again. The migration `EnforceCurriculumContentKeys` recomputed every key and dropped topic
  ids the curriculum has no row for (`0`, `-1`, `Array`, removed topics) from the topic fields. Content kept its old id
  columns (`CoreBoardId`, `CoreGradeId`, `CoreSubjectId`, `CoreCourseId`, `CoreTopicIds`, `CorePaperTypeId`, `Variant`,
  `CoreExamTypeId`, a file's `CoreTypeId`) until 2026-12-03, when migration `DropLookupLists` dropped them (copied to
  `Backup_{table}_Lookups_20261203`). URLs and the API still speak old ids: they are translated to curriculum rows by
  `LegacyId` at the API edge only (`CurriculumLinking`, `CurriculumLegacyIds`).
- **Edits are made here only**: the old lists' editor (`admin/types`) refused changes from 2026-12-01 and was removed on
  2026-12-03; approving a topic match makes the curriculum's link (taking it back removes it).
- **Sitemap**: `sitemap-boards*.xml` lists the board, qualification and syllabus pages.
- **`GET api/v1/curriculum/status`**: `{ readNative, writeNative }`, both always true since 2026-12-01.

The old lookup tables were dropped on 2026-12-03 once nothing read them (see `docs/architecture/legacy-migration.md`).

## Paper detection (phase 6)

When a paper is uploaded, its cover is read with the curriculum model first (`PastPaperDetectService.ReadWithCurriculum`), for any board that has a paper code template:

- **The board:** its name or short name on the page.
- **The printed code:** the board's template up to its session part, with the board's own syllabus codes in place of
  `{syllabusCode}`. `{paperVariant}` is the paper's digit then the variant's (`42`; `0Y` or one digit is that paper with no
  variant), and `{paper}` and `{variant}` are read on their own. For example, Cambridge's `{syllabusCode}/{paperVariant}`
  reads `0625/42`, and a template `{syllabusCode}/{paper}` reads NECTA's `031/2`.
- **The session:** the board's session names or their title words followed by a year.
- **The answer:** in the lookup ids the add form saves (`source` = `curriculum`).

A page no board fits, and the site's predicted papers, go to the Cambridge patterns and the AI as before. So a board added
in the admin with its codes, papers and sessions is detected without a code change.

## After the write switch (phase 7)

What keeps working now that the curriculum is edited here:

- **New rows get old ids.** The API, forms, URLs and lists still speak old ids, so every board, level, syllabus, topic,
  resource type, document type, exam type, paper type and variant made in Admin › Curriculum gets a `LegacyId` on save
  (`CurriculumLegacyIdAssigner`, in the database context). A paper type reuses the old id of one of the same name on its
  board, and a variant one of the same code (or label) on any board, as the lookup lists shared them; any other row gets
  a fresh id from the `CurriculumLegacyIds` sequence, which starts above every id the lookup lists and the curriculum
  ever gave, so an id is never used twice (a reused id made old links and tags point at the wrong item). The question
  paper, its Word file and the mark scheme get none. A board made in the admin then has papers, exams, tutorials, schools,
  filters, links and detection like any other. Until 2026-12-03 the ids came from writing each row to
  `LegacyTaxonomyItems` too (`CurriculumMirror`).

## Topic matching on the model (phase 8)

- **Exact or partial.** A reviewer approves a match as `Exact` (the default; lists bring in each other's content) or
  `Partial` (only "related" on a page): `POST admin/topicmatches/{id}/approve?kind=`. The kind is stored on the match
  (`TopicMatches.Kind`). Until 2026-12-02 an exact approval also wrote gama-api's kind of link (`LegacyTaxonomyRelations`);
  since then only the curriculum's link is written, and the lists read nothing else.
- **The curriculum's link follows at once.** Approving creates the `CurriculumTopicLinks` row with the match's kind, and
  taking it back removes it, before the write switch too; the copy never makes a pair twice.
- **The subjects compared come from the model.** A GAMA syllabus is compared
  with every other board's syllabus of the same subject across boards (`CurriculumSyllabus.SubjectId`), and back
  (`CurriculumMatching`). A board added in the admin is matched as soon as its syllabi have their subject.
  `GamaSubjects` stays as the fallback for a syllabus with no subject, and goes with the old tables.
- **The review's subject filter** (`subjectId`, either side) now filters; it was ignored before.

## Schools on the model (phase 9)

- **Boards by code.** A school's boards are given by their lookup id (`BoardCodes`, the curriculum board's `LegacyId`,
  the id every other list uses) on the school contributions (`POST schools/contributions`,
  `POST/PUT schools/{id}/contributions`) and the admin's school forms. Given, they set the school's
  `SchoolQualifications` (rows of other boards go, a qualification's too; `SchoolBoards.SetAsync`). Since 2026-12-03 these
  are a school's only boards: the native `Boards`/`SchoolBoards` tables and the old `Boards` (native ids) request field
  and filter are gone (the website sent only `boardCodes` already).
- **Reading.** A school's page lists its curriculum boards (`SchoolBoards.OfAsync`: id and code both the old id, name, icon,
  and `isEnabled`: since 2026-12-02 the school page links an enabled board to its
  search page, `/search?type=paper&section={code}`, and leaves a hidden one as text, since its search page would be empty). The school list filters by `BoardCodes` through `SchoolQualifications`, before
  the switch too.
- **The boards list.** The website asks `curriculum/boards` (the frontend's `useApiService` answers `/api/v2/boards` from
  the model, with each board's id being its code); the old `boards` endpoints were removed on 2026-12-03.
- **Logos.** The copy set a board's `Logo` to the site's image of its native icon (`/images/boards/{icon}.svg`); a
  school's board icon is the name read back from it (`SchoolBoards.IconOf`).

## Document type prices

A document type carries the price multiplier of its files (`PriceMultiplier`, empty is 1): the question paper's and mark
scheme's times the paper's own, an extra file's alone. Copied types took their lookup item's `price_multiplier`; pricing
reads only the document type (see docs/business/past-papers.md, "Prices").

## Content on deleted duplicates (2026-12-01)

Some content still pointed at lookup subjects that had been deleted as duplicates, so it had no place in the curriculum
(no title from it, and missing from its subject's lists and landing pages). The migration `MoveContentOffDeletedSubjects`
moved it onto the live subject, checked on production first: Environmental Management 0680 (6046 → 6446, 284 papers),
ICT 0983 (6603 → 6394, 5 papers, also from IGCSE to the 9–1 IGCSE grade where 0983 is) and POA (8678 → 8687, 1 paper).
Their curriculum link was cleared so the (since retired) `LinkCurriculumContent` job placed them again; their URLs don't change.

Left unplaced on purpose: the papers of the deleted IB and Kangaroo boards (12), the deleted paper types End Term, Mid
Term and Coursebook (35 papers), a junk variant (2 papers), and topic ids that are deleted (matching them by name would
be a guess). Courses (lookup list 5) are used by no content and get no curriculum home.

Placed later (migration `PlaceLeftoverContent`, 2026-12-02), so that every id content uses has a curriculum row: the 9 IB
papers moved to the IB board the board builder had made (its Diploma Programme level with Physics and Biology added,
keeping the old ids); the 3 Kangaroo papers got a hidden Kangaroo board with their level and three subjects; "Coursebook"
papers moved to the Coursebooks resource type; "End Term" and "Mid Term" became resource types; the 2 tutorials on a
deleted subject keep their board and grade only. Deleted topics: see "Content on deleted topics".

## Content on deleted topics (2026-12-02)

Before the copy, gama-api had replaced the topic trees of several subjects with a new textbook edition and deleted the
old topics, but tutorials, exams, papers and questions kept pointing at them (646 ids; mostly Cambridge Primary and Lower
Secondary Mathematics 5–8 and Science 1–8, plus Physics 9702 and a few others). The old pages showed the deleted titles
anyway; the curriculum has only the new editions, which is why reading page titles from it was reverted.

The migration `RetagContentOffDeletedTopics` moves that content onto today's topics, by a mapping drafted subject by subject
(old and new trees side by side) and approved on 2026-12-02: an old unit goes to the new unit on the same theme, an old
chapter to the matching new chapter or else the unit that covers it, an "End of unit review" / "Check your progress" to its
unit. Book sections (Introduction, Acknowledgements, Reference), level groupings (AS Level, A Level), units the new edition
dropped and ids that exist nowhere have no equivalent and are removed, so that content keeps its subject only. On
production it re-tags 418 tutorials, 73 exams, 37 papers and 368 questions; 249 of them are left with no topic. Ids not in
the mapping stay as they are and in their order. The mapping is in the migration itself.

## Admin API

`api/v1/admin/curriculum/...`, admins and anyone given the delegated permission (a board edit touches no money or users,
so no authenticator code). Lists of a board's or syllabus's parts (`filters`, `links`, `series-types`, `variant-kinds`,
`papers`) are saved whole: an item with id 0 is added, one left out is removed. `PUT boards/order` takes every board's id
once, first to last, and renumbers `ListOrder` 0, 1, 2... (and the boards' lookup items with it); a list missing a board
or naming one twice is refused. Previews: `boards/{id}/panel` (the
filter panel as visitors will see it; years and counts come with the papers in phase 3), `boards/{id}/linked-topics/{topicId}?tab=`,
`seo-preview`.

### Board logos

`POST boards/{id}/logo` (since 2026-12-04, multipart `file`) sets a board's logo: a JPG, PNG or WebP of at most 2 MB, by
its content (an SVG or GIF is refused: an SVG can carry a script). It is resized to at most 256 pixels a side (never
enlarged), stored as the smaller of lossless and quality-90 WebP (about 5-20 KB) in the public `BoardLogo` container,
and the board's `Logo` becomes its address. The board bot uploads one for each board it creates; an admin can replace
it. The older boards' `Logo` is still the website's own `/images/boards/{icon}.svg`, which the website shows as before. A
replaced logo's file stays in storage (add-only, like editor images). The delegated permission is per endpoint, so the
bot's account needs this one granted too.

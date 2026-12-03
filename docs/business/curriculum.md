# Curriculum model (any exam board, defined as data)

Since 2026-11-28 (phase 1 of the curriculum proposal). Boards, levels, subjects, papers, sessions and variants are today a
copy of gama-api's lookup lists (`LegacyTaxonomyItems`) plus board details written into the website (Cambridge ids,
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

**Copied rows** (`LegacyId` set) are edited like any other. A copied row is never deleted: old links (`?board=6627`) and
content point at it.

## The model

| Table | Holds |
|---|---|
| `CurriculumBoards` | A board: slug, names, country (ISO 3166-1 alpha-2, null = international), parent board, logo, website, `IsMaster` (GAMA, at most one), `IsDefault` (at most one), `IsEnabled` (hidden until on), `ListOrder` (boards are listed by it, then by name; a board created with order 0, as the admin form and the school bots send, goes after the last one, so new boards end the list), the paper `CodeTemplate`, default language |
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
| `CurriculumExamTypes` | What kind of exam an exam is: Paper 1, Topical, Multiple Choice, Olympiad... (gama-api's `exam_type`, lookup list 22, which the copy never brought over; filled on 2026-12-01 with each type's old id in `LegacyId`, the id exams store in `CoreExamTypeId`) |
| `CurriculumBoardResourceTypes` | The resource types a board offers (Worksheets for Cambridge, Edexcel, AQA, OCR and GAMA; Student Books for Edexcel only): the board's classification list on the website after its papers. Since 2026-12-02, filled from the old list's parents and the boards whose papers use each type; not editable in the admin yet |
| `CurriculumTopics` | A syllabus's units and chapters, in order (two levels). A unit is `IsUnit`; gama-api marked it by starting the title with "**", which the copy kept in the name until 2026-12-03 (migration `RemoveTopicStarMarks`) |
| `CurriculumTopicLinks` | A reviewed link between a GAMA topic and another board's topic, `Exact` or `Partial` |
| `CurriculumSeoTemplates` | Title and description templates per page kind, default (no board) or a board's own |

Names in other languages use the existing `ContentLocalizations` (`admin/contentlocalizations`), with the entity name as
content type (`CurriculumBoard`, `CurriculumSyllabus`...) and the `Languages` table.

## Topic links

Decided 2026-11-28 (`CurriculumLinkRules`):

- Links go **through GAMA only, one hop**: Cambridge reaches Edexcel through the GAMA topic both are linked to, never
  further (today's links chain without limit). A link joins a GAMA topic and another board's topic; the admin refuses
  anything else.
- Only **exact** links bring content into lists. **Partial** ones are only "related" on a detail page.
- Each tab of a board has a **scope**: `Own`, `OwnAndMaster` (own, then GAMA's) or `All` (own, GAMA's, then the other
  linked boards'). Default: **past papers `Own`**, study materials, exams and tutorials `All`. An admin changes it per
  board and tab; a scope set back to its default is not stored.
- The **order** is always own, GAMA, then the other boards: first those in the board's `CurriculumBoardLinkOrders`, then
  the rest by their list order.
- **Matching** (since 2026-12-02): a list's own place is matched on the content's curriculum keys (syllabus, else board and
  level) and its topics and linked topics through `CurriculumContentTopics` (`TopicMatching.OnTopics`); paper type and
  variant filters by the curriculum rows of that old id. The API still takes old ids; they are translated once per request.
- Each group carries its `source` (`own`, `gama`, `otherBoard`), so the website shows "From GAMA" and "Same topic in
  other boards" without knowing any board. A unit's list includes its chapters. The lesson tree follows the tutorials tab.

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

## The copy (phase 2)

`ICurriculumCopyService.CopyAsync` filled the model once, before it was edited here. Its job (`CopyCurriculum`) and
admin button (`POST admin/curriculum/copy`) were removed on 2026-12-01, since running it now would overwrite those edits;
the code is kept only because the tests fill the model with it. It reads only this backend's own copies (`LegacyTaxonomyItems`, `LegacyTaxonomyRelations`,
`SchoolBoards`, and the past papers for what they use) and writes only the curriculum tables, so it can run on a live
site. It is **rerunnable**: copied rows are matched by their old id and only updated, never deleted because the source
lost them (old links and content may still point at them).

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

What can't be placed without guessing goes to the **review list** (`CurriculumCopyIssues`, `GET admin/curriculum/copy/issues`),
replaced on each run. **The check** (`GET admin/curriculum/copy/check`) counts each list against its source (missing
must be 0 before phase 3) and how many past papers, tutorials and exams find their board, level, subject, paper or
resource type, variant and topics in the model, with what left the others out.

**Orphans count as deleted** (since 2026-12-01, `CurriculumCopyRules.Orphans`). A level, subject or topic that isn't deleted
itself but has no live parent (every board, level or subject above it is deleted, missing or itself an orphan) is skipped
by the copy without a review row, and is not a source row in the check. On production the first check showed 21 levels,
29 subjects and 163 topics "missing", all under deleted boards (Kangaroo, Türkiye, IB, an old "Lower Secondary" board),
deleted levels or subjects, or an empty parent. They held 12 papers, no exam or tutorial, which no board showed before the
switch either; they still count as "left out" in the content part of the check.

## Reading the model (phase 3)

- **Content lists** (`search` past papers, study materials, Exam Hub and tutorials tabs, `search/papers`): the search marks the query it sends to the native sources (`CurriculumLinking.Flag`, never taken from a visitor), and they
  take their topic links from the model (`CurriculumLinking.PlanAsync`): one hop through GAMA, exact links, the board's
  tab scope, a unit with its chapters. Rows are ranked own → GAMA → each other board, then in the list's order, and
  each item carries `link_source` (`own`, `gama`, `otherBoard`) for the website's labels. Content still holds the lookup
  ids, so the model is joined through each row's `LegacyId`.
- **Public read API** `api/v1/curriculum/...` (anonymous, cached five minutes). Every answer is
  `{ native, data }`; `native` is always true since 2026-12-01 (it was the website's switch).

| Endpoint | Answers |
|---|---|
| `boards`, `boards/{id}/levels`, `levels/{id}/subjects`, `subjects/{id}/topics` | The pickers' lists, each item with its `legacyId` (what today's search and forms take) |
| `filters?section=&base=&lesson=&isPaper=` | The board's panel in order: key, the search `param` it sets, label, style, options with live counts (empty ones left out) |
| `seo?page=&section=&{values}` | A page's title and description from the board's template, else the default |
| `seo/paper/{id}` | A past paper's or study material's texts with every value worked out from the model (code, session words, paper and variant, file list), as `useCambridgeSeo` wrote them |
| `tree/{subjectId}` | The lesson tree from the model with linked tutorials, in the shape of `search/tutorials/lessonTree` |
| `boards/{id}/schools?cityId=` | Schools teaching the board (`SchoolQualifications`) |
| `landing/{board}/{level?}/{subject?}` | A landing page by slugs: what is under it, paper count, SEO texts, schools |

## The write switch (phase 5)

- **Content keys.** Past papers, tutorials, exams and exam questions carry nullable `CurriculumBoardId`,
  `CurriculumQualificationId` and `CurriculumSyllabusId`; a paper also `CurriculumPaperId` (a paper type) or
  `CurriculumResourceTypeId` (worksheets, coursebooks...), `CurriculumVariantOptionId` and `CurriculumSeriesTypeId`; an
  exam `CurriculumExamTypeId`; an extra file `CurriculumDocumentTypeId`; and the topics are rows of
  `CurriculumContentTopics` (exam questions too since 2026-12-02). Since 2026-12-02 (route 1, phase 5a) they are **real
  foreign keys**, written on **every save** by the database context (`CurriculumKeys`, Infrastructure) from the save's
  input: the API's old ids in `PlaceInput`/`TopicsInput`/`TypeInput` (not stored; since 2026-12-03, before that the old
  `Core*` columns, which nothing writes or reads any more), whatever saved it (admin, teacher forms, the MCP import, bots). A key with no curriculum row is
  null, with one exception: a paper filed under a paper type its board has on another syllabus, but not on its own, gives
  its own syllabus that paper type (copied from the board's row; since 2026-12-03, migration
  `AddMissingSyllabusPaperTypes` for papers saved before), so it keeps its type. A curriculum row content uses can't be deleted: the admin answers `inUse`. The 15-minute
  `LinkCurriculumContent` job that placed content before is gone (its `CurriculumLinkDate` column is no longer written);
  it only revisited changed rows, so 2,342 paper, 6,235 variant and 1,683 session keys on production pointed at rows the
  admin's list saves had made again. The migration `EnforceCurriculumContentKeys` recomputed every key and dropped topic
  ids the curriculum has no row for (`0`, `-1`, `Array`, removed topics) from the topic fields. The lookup ids stay as
  they are: content, URLs and the API still use them, translated to curriculum rows by `LegacyId`.
- **Edits are made here only**: the old lists' editor (`admin/types`) refuses changes (`curriculumNative`; the website
  hides it), and approving a topic match also makes the curriculum's exact link (taking it back removes it).
- **Sitemap**: `sitemap-boards*.xml` lists the board, qualification and syllabus pages.
- **`GET api/v1/curriculum/status`**: `{ readNative, writeNative }`, both always true since 2026-12-01.

The old lookup tables stay until the content moves onto the curriculum's own rows (see
`docs/architecture/legacy-migration.md`).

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

- **New rows get lookup ids.** Every past paper, tutorial, exam, form and list still speaks the lookup lists' ids. So a
  board, level, syllabus, topic, paper or variant made or renamed in Admin › Curriculum is also written to
  `LegacyTaxonomyItems` (`CurriculumMirror`), with the parents and flags gama-api used. Topics are numbered flat in tree
  order with units as seasons; a paper or variant reuses the board's item of that title. The row gets that id as its
  `LegacyId`. A board made in the admin then has papers, exams, tutorials, schools, filters, links and detection like
  any other, and its content gets its keys when saved.
- **Schools.** Saving a school's boards also brings its `SchoolQualifications` in step (`SyncSchoolAsync`), so they no
  longer wait for the copy.


Dropping the old tables is a separate change (see `docs/architecture/legacy-migration.md`).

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
  `SchoolQualifications` (rows of other boards go, a qualification's too) and its `SchoolBoards` follow with the native
  boards of those codes, so both stay in step until the old tables go (`CurriculumMirror.SetSchoolBoardsAsync`). The old
  `Boards` (native ids) still work as before.
- **Reading.** A school's page lists its curriculum boards (code, name, the
  native board's id where there is one, and `isEnabled`: since 2026-12-02 the school page links an enabled board to its
  search page, `/search?type=paper&section={code}`, and leaves a hidden one as text, since its search page would be empty). The school list filters by `BoardCodes` through `SchoolQualifications`, before
  the switch too.
- **The boards list.** The website asks `curriculum/boards` instead of `boards` once the switch is on (the frontend's
  `useApiService` answers `/api/v2/boards` from the model, with each board's id being its code).
- **New boards.** A board made in Admin › Curriculum after the write switch also gets its native `Boards` row (by code,
  renamed with it), for old clients and old school rows. Its `Title` takes up to 200 characters, like the board's
  `Name`: until 2026-12-02 it took 50, so saving a board with a longer name ("Board of Intermediate and Secondary Education,
  Dhaka") failed with "Maximum length exceeded" and left the board without its lookup id or native row.
- **Logos.** The copy sets a board's `Logo` to the site's image of its native icon (`/images/boards/{icon}.svg`) when none
  is set; the icon name is read back from it (`CurriculumMirror.IconOf`).

## Document type prices

A document type carries the price multiplier of its files (`PriceMultiplier`, empty is 1): the question paper's and mark
scheme's times the paper's own, an extra file's alone. Copied types take their lookup item's `price_multiplier`; after the
write switch it is written back there with a new type's lookup item, so paper files keep working (see
docs/business/past-papers.md, "Prices").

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

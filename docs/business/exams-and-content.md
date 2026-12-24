# Exams, Curriculum & Content

Business logic: `src/Application/Service/BoardService.cs`, `GradeService.cs`,
`SubjectService.cs`, `TopicService.cs`, `QuestionService.cs`,
`ExamSerivce.cs` (filename typo in the repo — "Serivce" not "Service"),
`GameSerivce.cs`, `PostService.cs`, `ExamImportService.cs` (+ `ExamImportRules.cs`,
`ExamImportText.cs`). Entities in `src/Domain/Entity/`:
`Board.cs`, `Grade.cs`, `Subject.cs`, `Topic.cs`, `Question.cs`,
`QuestionOption.cs`, `ExamAttempt.cs`, `TestSubmission.cs`, `Post.cs`,
`PostComment.cs`, `PostTag.cs`, `Tag.cs`.

## Curriculum hierarchy

- `Board` (`Board.cs:14-38`) is the top-level entity (`Id`, `Code`, `Title`,
  `Description`, `Icon`) with no parent — represents an education board/
  curriculum system.
- `Grade` (`Grade.cs:53-82`) belongs to exactly one `Board` via `BoardId`
  (`:73-75`), and has a many-to-many relationship to `Subject`.
- `Subject` (`Subject.cs:98-136`) is many-to-many with both `Grade` and
  `Topic` — the fluent config (`:119-133`) sets up two EF Core skip-navigation
  join tables (`SubjectGrades`, `SubjectTopics`). **There is no standalone
  `SubjectTopic.cs`/`SubjectGrade.cs` entity class** — these are implicit
  join tables, not first-class domain concepts, despite what the task
  framing might suggest.
- `Topic` (`Topic.cs:150-171`) is the many-to-many inverse side of Subject.

So a Subject can span multiple Grades and a Topic can belong to multiple
Subjects — it's a network, not a strict tree, below the Board level.
`BoardService`, `GradeService`, `SubjectService`, `TopicService` each expose
uniform list/get/upsert/remove methods with no special business rules
beyond CRUD. (`BoardService.SyncCoreBoardsAsync`, the daily copy of gama-api's
boards, was removed on 2026-12-01: boards come from the curriculum.)

## Questions

`Question` (`Question.cs:16-33`) is minimal: `Body` plus an `Options`
collection (`QuestionOption` — `Index`, `Body`, `IsCorrect`), stored as an
owned JSON column rather than a joined table. Notably, `Question` has
**no field linking it to a Topic, Subject, Grade, or difficulty level** —
none of those exist on the entity or its management DTO. `QuestionService.cs`
exposes CRUD plus `GetRandomQuestionsAsync` (`:51`, random selection via
`OrderBy(Guid.NewGuid())`); `RemoveQuestionAsync` (`:162`) guards against
deleting a question still referenced elsewhere.

## Exams: `ExamSerivce` is an export tool, not exam authoring

`ExamSerivce.cs` has exactly one public method, `ExportExamAsync`
(`:33`, matching `IExamService.cs:12`). It does not create or manage exams
locally — it reads the exam through `IExamSource.GetExamInformationAsync` (this backend's `Exams`/`ExamQuestions`,
`NativeExamSource`; gama-api's until it shut down, and the gama-api details below are history) and renders it to
PDF/Word/PowerPoint.
An exam, per that external DTO, is
composed of exam metadata (title, type, level, time limit, test count,
author) plus a list of "Tests" (individual question items with up to 4
options and their correct option) —
i.e. locally-authored `Question` entities are not the source for formal
exams; those live in the external system.

**Where the exam data came from while gama-api served it (changed 2026-09-24, bulk since 2026-10-01).**
`CoreProvider.GetExamInformationAsync` (removed 2026-12-01) made two read-only gama-api calls,
each with 3 attempts, since gama-api intermittently answers "Target resource
is no longer available":
1. `Core:Exam` (`exams/{id}`) returns the exam's details and its question
   ids in exam order (`tests`).
2. `Core:ExamTest` (`examTests?exam_id={examId}`) returns all of the exam's
   questions in full, including `true_answer` (1–4). The code puts them in
   `tests` order and matches them by id. (Until 2026-10-01 this was one
   `examTests?id={questionId}` call per question, up to 8 in parallel.)

If any id in `tests` is missing from that list, the whole export fails,
rather than producing an exam with missing questions. This replaced `exams/start/{id}`, which:
- never returned correct answers (so the Answer Key was always empty);
- returns a `startID`, i.e. appears to start an exam attempt for the
  exporting user as a side effect.

Things found on the way, so they aren't rediscovered:
- The *path* form `examTests/{id}` (the existing `Core:Test`, still used by
  the unrelated submission check) refuses some questions with
  "permissionDenied" (exam 1061's Q33, id 27839), while the query form
  returns them.
- The `?id=` query form ignored an id it didn't recognize and returned the
  whole question bank (~44k questions). By 2026-10-01 it ignored the id
  altogether, with or without a token, returning 10 sample questions
  (`"mode":"sample"`) -- which broke the per-question export and is why it
  moved to `exam_id`.
- `examTests?exam_id=` returned an empty list for every exam on 2026-09-24.
  Re-tested 2026-10-01 (exams 1000, 1061, 1200, without a token), it returns
  exactly the exam's questions, in `tests` order, unpaged up to at least 40,
  and an empty list for an unknown exam -- so the export switched to it. The
  parameter must be `exam_id`: `examId=`/`exam=` are ignored and return 10
  unrelated questions. The match against `tests` stays as the safety net.

Header fields from this data:
- **Level:** gama-api `level` 1/2/3 is shown as Easy/Medium/Hard (it
  replaced `exams/start`'s `score_type`). `0` (or nothing) means no level is set, e.g. an exam made by the MCP
  import: since 2026-10-09 it maps to `null` (`CoreProvider`), so Word/PDF show `Difficulty Level: —` and the
  PowerPoint title slide leaves the fact out, instead of printing `0`.
- **By:** the author. `exams/{id}`'s `user_id` is the author's gama-api user
  id, i.e. our `ApplicationUser.CoreId`. `ExamSerivce.ApplyLocalAuthorAsync`
  looks up that local user:
  - their first/last name replaces gama-api's;
  - their avatar (downloaded from the file CDN, center-cropped and masked to
    a circle, `ToCircularAvatar`) replaces the placeholder portrait in the
    Word and PDF headers.
  If there is no linked account, no name, no avatar, or the download fails,
  it keeps gama-api's name and the placeholder rather than failing the
  export. (`exams/{id}`'s separate `uid` field is the *requesting* user's
  gama-api id, not the author's.)

**All three formats are now free/open-source; no paid library anywhere in
this pipeline.** Word and PowerPoint are both built by hand-emitting native
OOXML directly (`DocumentFormat.OpenXml`) — no HTML-to-OOXML conversion
layer, no Spire. Pdf is the odd one out by design: it still renders from
real HTML through Chromium's print engine, because PDF is painted pixels,
not an editable document, so the "HTML can't produce a genuinely native
table" problem that motivated the Word rewrite doesn't apply to it.

**Word — `ExamWordDocumentBuilder.cs` / `ExamWordRichText.cs`.** Every
table, run, border, and shading is constructed directly against the OOXML
element tree; `HtmlToOpenXml.dll` was removed from the solution entirely
(it silently applied its own default `TableGrid` table style regardless of
CSS, mishandled bare-pixel widths, and generally couldn't produce a
genuinely native-quality Word table). `ExamWordRichText.ParseToParagraphsAsync`
walks a Core rich-text HTML fragment (via AngleSharp) and converts it
straight to OOXML runs/paragraphs — bold/italic/underline/sup/sub/color and
inline `<img>` (including MathJax-rendered formula images, see below) are
each translated to the equivalent native OOXML element. Two schema
correctness rules worth remembering if you touch this file again: (1)
every `w:tbl` needs an explicit `w:tblGrid` (one `w:gridCol` per column,
with a `w:w` dxa width if you want Word to actually honor the proportions
instead of autofitting to content) immediately after `w:tblPr`, or Word
silently repairs/collapses the table on open; (2) a table cell's content
must end with a paragraph, not a table — a cell whose last child is a
nested `w:tbl` renders as if it broke out of the cell. A third, found while
building the layout below: within `w:tcPr`, `w:vMerge` must come *before*
`w:tcBorders`/`w:vAlign` (ECMA-376 `CT_TcPr` child order) — reversed, Word's
own validator rejects the cell with "unexpected child element vMerge".

**Word question layout — one shared table for the whole exam (2026-09-22
redesign).** Every question is a group of rows in **one continuous table**
(`BuildSharedQuestionTable`/`AppendQuestionAsync`), not a separate table per
question — matches the reference template's own real structure exactly,
confirmed by reading its `document.xml` cell-by-cell (a single 31-row table
for its 5 sample questions, not 5 tables). An earlier revision of this file
gave every question its own top-level table plus a nested table for its
options, with a doc comment here claiming that was "verified against a
genuine Word document" to be necessary — that claim didn't survive checking
the reference's actual file and has been corrected. The shared table has a
single `tblGrid`: a narrow `QuestionNumberColumnDxa` badge column, then
`ContentFineColumnCount` (16) equal-width fine columns. Every layout —
including the options grid, which is no longer a nested table either —
expresses itself purely via `w:gridSpan` combinations over those same fine
columns, the same technique the reference itself uses (its own real grid has
11 columns of uneven, hand-tuned widths fitted to its 5 fixed sample
questions; this one uses 16 *equal* columns, general enough for arbitrary
real content). Each question is: one header row (question number + text —
**no longer `w:vMerge`-spanned across two rows, fixed 2026-09-23**: see the
pagination note below for why), then its option rows, then two spacer rows
— the first carrying the navy separator as its own
`w:tcBorders` bottom border (color `SeparatorNavy` = `#002060`, `single`,
size 8 = 1pt — the reference's own real measured value, not the earlier
approximate brand navy), the second blank padding beneath it (skipped for
the exam's very last question). **Padding sizes corrected 2026-09-23**
(measured against `Temp.docx`: ~33px/4.2mm above each question's content and
~30-34px/3.7-4.3mm below it at 200dpi, vs. this export's previous ~13px/17px
— roughly half, since neither spacer row had ever been given deliberate
padding, only collapsed-near-zero height via the same technique used
elsewhere in this file for rows that should contribute ~nothing). Both rows
now use `BuildSpacerParagraph` at a real font size instead of the near-zero
one (`QuestionBottomPaddingFontSizeHalfPoints`/`QuestionTopPaddingFontSizeHalfPoints`,
tuned empirically against rendered output, not derived from a formula, since
row height from a blank paragraph's mark-run font size doesn't map to a
simple closed-form pixel/dxa conversion).

**A question never splits across a page break (fixed 2026-09-24).** Each
question is **one wrapper row** in the shared table: its single cell spans
the whole grid (zero cell margins) and holds a nested table built by the
same `BuildSharedQuestionTable` (identical grid), carrying the question's
real rows — number/text row, then option rows or a descriptive image row —
followed by a collapsed 1pt paragraph (a cell must end with a paragraph).
The two separator/padding rows stay directly in the shared table. That
wrapper row carries `w:cantSplit` (`PreventRowsSplittingAcrossPages`), so
the whole question moves to the next page as one unit in Word, LibreOffice
and Google Docs alike; only a question taller than an entire page still
splits (no alternative). The cost is the space a question leaves at the
bottom of a page when it doesn't fit (exam 1000 even got one page shorter,
12 → 11, from the tighter packing elsewhere).

History, so it isn't retried: with a question's rows sitting directly in the
shared table, `cantSplit` only stopped each *row* splitting, and the
`w:keepNext` chaining meant to glue a question's rows together is honored by
Word but ignored inside tables by LibreOffice — found live on exam 1061 Q7 and
exam 1000 Q4 (number/text row at the bottom of one page, its image/options on
the next). One-table-per-question (2026-09-23) behaved identically, since the
rows inside each table could still separate. Earlier still, a two-row
`w:vMerge` question-text cell was itself a page-break opportunity in
LibreOffice; it was replaced by one ordinary row that grows to fit.
`keepNext` is still set on the wrapper row's paragraphs, so Word additionally
keeps a question with its own separator line below it.

Only the options a question has are printed (`GetOptionModels` drops a slot with neither text nor picture, since
2026-12-24): a two-choice or true/false question prints A and B, side by side (`TextHorizontal` narrows to `Text2x2` when
there are fewer than four) or stacked when long; before that all three exports drew empty 3 and 4 badges for them.
No paper with three options has been seen (checked 2026-12-24), so the import still takes 4 or 2; the exports would
print three without an empty fourth.

Every question's options are normalized onto one of four
`ExamWordDocumentBuilder.QuestionLayoutType` values (`TextHorizontal`,
`Text2x2`, `TextVertical`, `ImageOptions`), each with its own
dedicated `Build*OptionRowsAsync` method returning the row(s) to append,
dispatched from `BuildOptionRowsAsync`. `ClassifyLayout` picks the type per
question, **preferring Core's own real fields over guessing from content
shape** — confirmed by live-querying `GET exams/start/{id}` (then `Core:ExamInfo`, since replaced — see "Where the exam data comes from") for exams
831/832/1061/2037 (64 real MCQ questions) with a real bearer token during
this redesign:

- `TestDto.TestImageAnswers` (Core's `testImgAnswers` bool) → real "all four
  options are images" signal → `ImageOptions`. Replaces guessing it
  from every option's text being blank.
- `TestDto.AnswerViewType` (Core's `answer_view_type` string) was seen live
  as **only ever `"1"`, `"2"`, or `"4"`** across the whole sample, and
  cross-referencing against those questions' real option text lengths lines
  up exactly with **options column count**: `"4"` → `TextHorizontal` (four
  across one row, badge=1 fine column + option=3 per pair), `"2"` →
  `Text2x2` (two per row, badge=1 + option=7 per pair), `"1"` →
  `TextVertical` (stacked, badge=1 + option=15). No value implying an
  image-specific layout was ever observed — `TestImageAnswers` and
  `QuestionFile` are the independent real signals for that. The old
  text-length heuristic (`LongOptionTextThreshold` 28 chars /
  `ShortOptionTextThreshold` 12 chars) is kept only as a fallback for when
  `AnswerViewType` is null/unrecognized.
- `TestDto.QuestionType` (Core's per-test `type`: `"fourchoice"`/
  `"descriptive"`) is now `HasOptions`'s preferred signal too, replacing the
  blank-option-fields guess (kept as fallback for an unrecognized value).

**A question's own shared image is orthogonal to the column-count layout,
not a fifth layout of its own** — confirmed live against real exam 1061
(Cambridge A-Level Physics past paper), where a `QuestionFile` commonly
accompanies *any* of the three text layouts (a `TextHorizontal` question with
a small reference diagram/table beside it was the most common real case, not
the stacked layout an earlier, single-image-implies-vertical design
assumed). `LoadSharedQuestionImageAsync` loads it once. For `Text2x2`/
`TextVertical`, the badge/option split shrinks to free the last
`ImageFineColumnSpan` (4) fine columns for it — merged via real `w:vMerge`
across however many option rows that layout has (`w:vMerge` across 2 rows
for `Text2x2`, across 4 for `TextVertical`), never four separately-placed
pictures or a picture floated beside the whole question. **`TextHorizontal`
is the exception, fixed 2026-09-23 for better UX**: its own shared image no
longer shrinks the option columns to share a row with them at all — it gets
a full-width row of its own, centered, directly above the options
(`BuildCenteredFullWidthImageRow`, the same helper `BuildDescriptiveImageRowAsync`
uses, shown at the image's own original size — only shrunk when wider than
`MaxImageWidthPx`, never enlarged). Found live on exam 1061's Q10: its own
shared image is a real 4-column comparison table (mass vs. weight,
options A-D), and squeezing that into the narrow ~1.6in side column made it
essentially unreadable even at full source resolution — the display width
itself, not just pixel density, was the real constraint. The first version
(2026-09-23) forced every such image to exactly `MaxImageWidthPx` wide,
which blew small sources up (Q13's 324px diagram took half a page, and
blurrier); switched to original size 2026-09-24. This costs some real page
count (exam 1061 grew from 9 to 12 pages), a deliberate, requested
trade-off of space for legibility. A descriptive question
(`!TestDto.HasOptions`) with its own `QuestionFile` has no options layout to
attach it to either; its image is simply centered in its own row via the
same shared helper. The option-number badge fill (`BadgeGray` =
`#EDEDED`) matches the reference's own real measured value (was an
approximate `#E7ECF2` before). Since 2026-09-26 the question-number badge is
the brand charcoal (`QuestionBadgeFill` = `#24292F`) with a white number
(`QuestionBadgeText`), in Word and Pdf, so question numbers stand out. The
badge is a small **nested 1×1 table** (`BuildNumberBadgeChip`), not shading
applied directly to the outer grid cell, centered (`w:jc` on the nested
table) inside the wider/unshaded outer badge cell. Since 2026-09-26 it's a
**square**: fixed width and exact row height (`QuestionBadgeSizeDxa` = 400,
20pt; `OptionBadgeSizeDxa` = 320, 16pt), fixed layout and zero cell margins
(Word's default 0.08in side margins, and the old auto-size with
`w:tcMar` padding, made it a rectangle), the number centered. The Pdf's
`.chip.q`/`.chip.o` use the same sizes. Option badge cells have 2pt above and below
(`OptionBadgeVerticalGapDxa`, 2026-09-27), so stacked options' badges (e.g.
exam 1061 Q12) keep a 4pt gap instead of touching. The number's paragraph has explicit
zero spacing: the export has no styles part, so Word 2019 falls back to 8pt
after every paragraph that doesn't set its own, which pushed the number up
inside the badge (LibreOffice's fallback is 0). This replaced an earlier run-level
`w:shd` approach (`CreateRun`'s `shadeHex` parameter): a run-level shade also
avoids covering the whole cell, but OOXML gives it no padding concept at
all — it paints tight to the digit's own glyph bounding box, so a requested
padding around the number couldn't be expressed that way. `BuildQuestionNumberCell`/`BuildOptionBadgeCell`
both build their chip through `BuildNumberBadgeChip`; a blank badge cell (a
header continuation row, or the number column on an option row) gets no
nested chip table at all, since there's no digit to put one around.

**Answer Key page (`AppendAnswerKeySection`/`BuildAnswerKeyBlock`).** A final
page, one "mini answer-sheet" table per 10 questions (`AnswerKeyRowsPerBlock`),
up to 4 of those blocks side by side per row (`AnswerKeyBlocksPerRow`) before
wrapping to a new row of blocks — matching the reference template's own
layout exactly (verified 2026-09-23 against `Temp.docx`, whose answer-key
page arranges the same 10-question blocks 4-across). Each block is its own
small bordered table (yellow `AnswerKeyHeaderYellow` header row with option
labels 1-4, then one row per question with a filled/empty square per
option). **Fixed 2026-09-23**: the outer per-row table's cell held the
nested block table with no trailing paragraph after it — the one place in
this file that missed the "a table cell's content must end with a
paragraph, not a table" rule already followed everywhere else (see
`BuildNumberBadgeChip`'s own cell) — and LibreOffice's renderer respected
the structurally-correct 4-cells-in-one-row OOXML but visually stacked every
block after the first onto its own line instead of placing it beside its
row-mates. The row's own grid width also still used a pre-margin-change
literal (`9026`, from the 1440-dxa-margin era) instead of the shared
`PageContentWidthDxa`; fixed to use it, matching the same stale-constant
class of bug already fixed for the header/background earlier in this
redesign. **The squares are marked since 2026-09-24:**
`TestDto.CorrectOption` is filled from gama-api's per-question `true_answer`
(see "Where the exam data comes from" above), so the correct option's square
is filled (■) and the rest stay empty (□). This is shown to **everyone who
can export**, by product decision (2026-09-24): any logged-in user can
export any exam with its answers. Restricting it to the exam's
owner/admins/teachers (`exams/{id}` reports those flags for the requesting
user) was considered and not chosen.

**Descriptive answers (2026-09-25).** Descriptive questions have no correct
option (gama-api `true_answer` `"0"`), but gama-api's `answer_full` holds a
worked answer (rich text with `$...$` formulas) and `answer_full_file` an
optional image. These map to `TestDto.AnswerHtml`/`AnswerFile` and are shown
after the grid, one per descriptive question that has either (see
`ExamWordDocumentBuilder.DescriptiveAnswers`). Each is laid out like a
question: its question number in the same badge, the answer in regular 10pt,
the image below, and one unsplittable wrapper row with navy separators
(`AppendWrappedRowGroup`, shared with questions). Formulas go through the
same pipeline as question text: native equations in Word, MathJax in the
PDF.

**Full answers for every question (2026-10-20).** Multiple-choice questions
carry a worked answer in `answer_full` too (all 40 of exam 2327's do), but
only descriptive ones were exported, so a teacher got the Answer Key and no
explanations. Now every question with a worked answer or answer image gets
one (`ExamWordDocumentBuilder.FullAnswers`/`HasFullAnswer`, renamed from
`DescriptiveAnswers`), laid out as above, in a "Full Answers" section.

The section's rules, identical in Word and PDF:
- The multiple-choice grid ("Answer Key") appears only if the exam has at
  least one question with options. An all-descriptive exam (e.g. 831) gets
  just the full answers, not a grid of empty squares.
- "Full Answers" always starts on a new page after the Answer Key
  (`AppendSectionStart` in Word, the `answer-key` class's page break in the
  PDF), in question order, numbered like the questions. It used to follow
  the grid directly as "Descriptive Answers".
- Neither section when there is nothing for it.
- PowerPoint shows full answers on slides instead (see "FULL ANSWER" slides
  below).

**LibreOffice crashed opening the Word export (fixed 2026-10-20).** Exam 2327
with its full answers crashed Writer (segfault while importing; "Unspecified
Application Error" when converting). LibreOffice turns each Word equation
into an embedded formula in its own formula language, keeps only ~20 of them
loaded (Tools > Options > Memory, "Number of objects"), and crashed saving
one away: Q32's answer had `Q=It` in one math run, and `it` is LibreOffice's
italic command. It only showed once enough equations came before it, which is
why the questions alone opened fine. `ExamWordRichText.SplitAdjacentLetters`
now splits a math run's text between every two adjacent letters (`Q=I` +
`t`); Word shows adjacent runs exactly like one, LibreOffice draws a thin gap
between those letters. Normal-text runs (`m:nor`, units and words) are left
alone. To check a change against this, convert with a LibreOffice profile
whose `Cache/Writer/OLE_Objects` is 1, which unloads every equation.

Some of gama-api's stored answers contain leftovers of its editor's XSS
filter (e.g. exam 831 Q5: `... < 23 xss=removed>`). That is in their data
and shows the same way on the website.

**Answer Key measurements matched to Temp.docx (2026-09-23).** The reference's own answer-key
tables were measured directly from its `document.xml`/`styles.xml` (column widths, borders, fill,
font size, gap between blocks) and applied exactly:

- **Column widths.** The reference's own block columns vary slightly per block/row (Q# column
  545-571dxa, each option column 445-451dxa) — `AnswerKeyNumberColumnDxa` (550) and
  `AnswerKeyOptionColumnDxa` (447) use representative values from that range, not an average of the
  whole page.
- **Gap after every block, including the last (deliberate deviation from the reference,
  2026-09-23).** The reference only gaps the first 3 blocks in a row (364-366dxa measured) — its own
  last block sits flush against the page's right margin, since that's just where the leftover
  column-width math happened to land, not a deliberate design choice. Visually this read as the
  block being "stuck" to the page edge, so `AnswerKeyGapColumnDxa` instead gaps *every* block
  (including the last), solved algebraically so 4 blocks + 4 gaps fill `PageContentWidthDxa`
  exactly, landing at 278dxa — smaller than the reference's own ungapped-last-block math (371dxa)
  would give, but present on all four sides instead of three.
- **Borders are per-cell, not table-level.** The reference uses Word's `TableGrid` style
  (`single`/`auto` (renders black)/`sz=4`, i.e. 0.5pt) with per-cell `nil` overrides to draw only: a
  continuous outer box around each 10-question block, a divider between the question-number and
  option-A columns on every question row (but *not* the header row, whose merged yellow bar has no
  internal lines), and never a line between two option columns or between two question rows. Since
  this file uses no named table styles anywhere (`RemoveDefaultTableStyle` strips them repo-wide),
  that pattern is reproduced with explicit per-cell `AnswerKeyCellBorders`/`AnswerKeyColumnEdges`
  calls instead of a style + selective `nil`, rather than the table-level, uniform
  `BorderedTableBorders` used before this change (which put a light-gray line between *every*
  column, including between option columns and between the header and body, that the reference
  never has).
- **Fill colors and font size.** The header row's real fill is `#FFE599` (`AnswerKeyHeaderYellow`,
  corrected from an approximate `#FBE1A0`) and every run in the block (header numbers 1-4, question
  numbers, option marks) is `sz=24` (12pt), not the previous 9pt (`fontSizeHalfPoints: 18`).
- **Row height / cell padding.** The reference sets no explicit row height on any answer-key row
  (auto, driven by content) — matched by leaving these rows' height unset. Its `tblCellMar` is
  `left`/`right = 108dxa`, `top`/`bottom = 0`, reproduced with a per-cell `AnswerKeyCellMargin` (this
  file already sets per-cell `tcMar` rather than a table-level default elsewhere, e.g.
  `BuildNumberBadgeChip`, so the same pattern is used here for consistency).
- **Vertical gap between rows of blocks.** The reference has no explicit paragraph formatting on the
  blank paragraph between one row of blocks and the next — its real ~438dxa (~0.3in) gap comes
  entirely from the default "Normal" paragraph style (12pt font, `160dxa` after-spacing) defined in
  its own `styles.xml`. This export ships **no `styles.xml` part at all**, so an unformatted empty
  paragraph there would fall back to whatever default each renderer picks on its own (LibreOffice
  and Word disagree) instead of a value this file controls. `BuildAnswerKeyRowGapParagraph` sets the
  same 12pt run size and `160dxa` after-spacing explicitly so the gap is reproduced deterministically
  regardless of renderer.
- **Option marks stay Unicode, not the reference's Wingdings 2 symbols.** The reference draws its
  empty/filled squares via `<w:sym w:font="Wingdings 2" w:char="F0A3"/>` (a typeface-dependent glyph
  reference), not literal text. This export keeps its existing plain-Unicode `■`/`□` characters
  instead of switching to `w:sym` + Wingdings 2 — that font may not be installed wherever the
  document is opened/converted (Word has it bundled; LibreOffice, Google Docs, and Linux renderers
  are not guaranteed to), and the Unicode characters already render visually equivalent at the
  corrected 12pt size. This is a deliberate, known deviation from the reference's own technique, not
  an oversight.
- **"Answer Key" title spacing (2026-09-23, user visual feedback, not measured from the reference).**
  The title sat too close to the page's own running header above it, and too far from the first row
  of blocks below it. Fixed with explicit `w:spacing` on the heading paragraph itself
  (`Before="400"`, `After="80"`) instead of the surrounding blank paragraphs it previously relied on
  for spacing — more room above the title, much less between it and the tables.

**PowerPoint — `ExamPresentationBuilder.cs`.** Also fully native OOXML
(PresentationML), one slide per question after a title/summary slide,
matching the same navy/yellow design as Word. PresentationML requires a
`ThemePart`/`SlideMasterPart`/`SlideLayoutPart` hierarchy before any slide
content can exist (Word's `WordprocessingDocument` needs none of that) and
uses absolutely-positioned shapes rather than flowing tables — natural for
a slide canvas. The options grid uses a real DrawingML table
(`a:tbl`/`a:tr`/`a:tc`, a different schema from Word's `w:tbl`) with the
same badge-cell + content-cell split as Word. **Known gap, unchanged**:
PowerPoint slides still use plain DrawingML text runs (`BuildRichParagraphs`
walks the HTML but only recognizes plain text and formula markers, not
bold/italic/color) — formatting other than formulas is not preserved.

## Formulas: native OOXML Math (`m:oMath`), not rasterized images, for Word/PowerPoint

Question/option text can contain MathJax-style inline LaTeX (`$...$`),
confirmed from real exam data (e.g. exam 831/832 from Core) — this includes
non-trivial constructs like `\begin{gathered}...\end{gathered}` piecewise
functions, sometimes with stray `<br>` tags embedded mid-formula from the
source WYSIWYG editor.

**Pdf** renders formulas as images: `IHeadlessBrowserRenderProvider
.RenderFormulasAsync` runs the *real* MathJax engine (not a partial LaTeX
parser — those failed on the non-standard constructs above) inside a
headless Chromium tab (PuppeteerSharp, `SupportedBrowser.ChromeHeadlessShell`)
and swaps each formula for a rendered PNG (`<img>`, base64 data URI), since
Pdf's HTML+Chromium-print pipeline has no other way to place a formula.

**Word and PowerPoint use `RenderFormulasToOmmlAsync` instead**, producing a
real, editable `m:oMath` equation object rather than a picture:
1. The same MathJax render already generates a hidden MathML annotation for
   accessibility (`<mjx-assistive-mml>`, `assistiveMml:!0` by default in the
   vendored `tex-svg.js`) — no separate MathJax bundle/render pass needed.
2. That MathML is converted to OOXML Math via the vendored
   `wwwroot/lib/mathml2omml/mathml2omml.js` (npm `mathml2omml` 0.5.0,
   LGPL-3.0-or-later, a from-scratch reimplementation — **not** a copy of
   Microsoft's own `MML2OMML.xsl`, which several other open-source projects
   explicitly avoid bundling since it isn't safely redistributable). Runs
   inside the same headless Chromium page as MathJax, so no new .NET/NuGet
   dependency. Four real bugs were found and patched in the vendored copy
   (see its header comment) by validating actual output against
   `DocumentFormat.OpenXml`'s `OpenXmlValidator` — "well-formed XML" and
   "schema-valid OOXML" are different checks, and only the latter reliably
   predicts whether Word/PowerPoint will show a repair prompt. The third
   (fixed 2026-09-24) was in `textContainer()`'s `mathvariant` branch
   (e.g. an upright `Ω`/`mi mathvariant="normal"`): it wrote `w:rPr` before
   `m:rPr`, put `m:nor` and `m:sty` together (the schema allows one or the
   other), and emitted `m:sty m:val="undefined"` for `normal` — 27
   validator errors on exam 1061 alone. It now writes `m:rPr` first with
   only `m:nor`, then `w:rPr` carrying bold/italic; Word and PowerPoint
   exports of exams 1061/831 validate at 0 errors. Also added the same day,
   for content authored with only the script inside the TeX delimiters
   (e.g. `37 ms$^{-1}$` in exam 1061 Q27, or `12$^\circ$`): before MathJax
   runs, `RenderToOmmlScript` (`HeadlessBrowserRenderProvider`) pulls the
   word glued to an opening `$` that starts with `^`/`_` into the formula as
   its base (`ms$^{-1}$` → `$\mathrm{ms}^{-1}$`), so the exponent belongs to
   "ms" instead of floating after it. "Word" means Latin (incl. accented, e.g.
   `Å`), Greek (`Ω$^2$`, `μ$_0$`), digits and the micro sign `µ`; RTL scripts
   (Persian/Arabic) are deliberately left out, since pulling them into an LTR
   formula would scramble their order. Any script slot still empty after that
   (nothing glued in front, e.g. `($^{-1}$)`) is filled with a zero-width
   space by the vendored converter — otherwise Word/LibreOffice draw a
   dotted placeholder box there.
3. **Word** (`ExamWordRichText`): the `<m:oMath>` fragment becomes a direct
   `OfficeMath` sibling of `w:r` runs within the paragraph — inline with
   surrounding text, same as Word's own equation editor. A paragraph holding
   *only* equations is a display equation to Word, which centers it (found in
   Office 2016 on exam 1061 Q2's fraction options, 2026-09-24; LibreOffice
   doesn't center, so its previews hid it), so `LeftAlignLoneEquation` wraps
   those in an `m:oMathPara` with `m:jc="left"`.
4. **PowerPoint** (`ExamPresentationBuilder.BuildRichParagraphs`): unlike
   Word, DrawingML's `a:p` has no slot for a bare `m:oMath` — PowerPoint
   2010+ represents slide equations via an `mc:AlternateContent`/`a14:m`
   markup-compatibility wrapper instead (`mc:Choice` requiring the `a14`
   extension, `mc:Fallback` a readable one-line text form for consumers
   without it). Since 2026-09-25 each formula stays inline in its sentence
   (the AlternateContent sits between the paragraph's `a:r` runs, which is
   how PowerPoint itself stores inline equations; it validates at 0
   errors), and a formula-only paragraph is one left-aligned display
   equation. The earlier claim that it couldn't be mixed with runs was
   wrong: that one-formula-per-line layout is what users saw as broken
   formulas, centered in Office 2016.
5. Both paths fall back to the same rendered-PNG `<img>` PDF uses, per
   formula, if the MathML→OMML conversion throws — one bad formula degrades
   to an image rather than failing the whole export. The fourth
   (fixed 2026-09-27): `parse()` trimmed text-container content with JS
   `trim()`, which also strips U+00A0, the non-breaking space MathJax emits
   for `\text{ }`, so a formula's only space vanished (exam 831 Q4's
   "4.20 millilitres²" came out "4.20millilitres²" in PowerPoint; Word hid
   it with its own math spacing). It now trims ASCII whitespace only.

**PowerPoint export restyled, with answer slides (2026-09-25).**
`ExamPresentationBuilder` was rewritten to match the Word/Pdf design on 16:9
slides.

Layout:
- **Title slide:** the brand panel on a light band, the QR code, the exam
  title, questions/time/level and the author.

**The QR code opens the exam's page on gamatrain.com (2026-10-20)**, in all
three exports: `https://gamatrain.com/exam/{id}/{title_url}` (`Core:ExamDetailsUrl`,
`{0}` the exam id, `{1}` gama-api's `title_url` slug, the same path the
website uses as the exam page's canonical link). It used to open gama-api's
own `core.gamatrain.com/azmoon/detail/{code}` page. Without a slug it is
`/exam/{id}`.
- **Every other slide:** the brand panel (the sharp `exam-gama-wordmark.png`)
  plus the exam title in a header, and a footer with "question n / total"
  and the linked Gama logo + gamatrain.com.
- **Questions:** a grey number badge, then the options in the same
  arrangement as Word/Pdf (`W.ClassifyLayout`: 4 across, 2x2, stacked, or 4
  image options), each with a grey number badge. A shared question image
  sits right of 2x2/stacked options, or above 4-across options.

Fixed on the way:
- Pictures used to be resampled down to their display size (the blurry
  logo) and stretched into fixed boxes. They're now embedded at full
  resolution, shown at real size and only shrunk proportionally to fit.
- Question/option HTML is converted like Word's: paragraphs, bold, italic,
  underline, superscript/subscript and color are kept.
- Formulas were each split onto their own line as a centered display
  equation. They're now inline in their sentence, as PowerPoint equations
  (`mc:AlternateContent`/`a14:m` + OMML). Word's `w:rPr` inside math runs is
  replaced by DrawingML `a:rPr` (the sentence's size/color, Cambria Math),
  as PowerPoint stores it. A paragraph holding only formulas becomes one
  display equation with `m:jc="left"`, since Office centers it otherwise.
- The equation fallback for viewers without PowerPoint equations
  (LibreOffice Impress, likely Google Slides; they always show it) is
  formatted text (`FallbackRuns`), not the letters run together:
  - powers and indices are real superscript/subscript runs (`baseline`),
    so `m s⁻¹` and `10⁷` look right;
  - fractions are `(a)/(b)` and roots `√(...)`, since plain text can't
    stack them;
  - it uses the surrounding text's size, color and weight.

Answer slides:
- A question with an answer (a correct option, or a worked answer/image)
  gets a **hidden** answer slide right after it.
- The question slide's bottom-right "Show Answer ›" button jumps to it
  (`ppaction://hlinksldjump`), and its "‹ Back to Question" button jumps
  back.
- The answer slide is the same slide with an "ANSWER" tag. The correct
  option is highlighted in green; for a descriptive question, the worked
  answer (and image) replaces the options on a light green panel.
- Hidden (`show="0"`), so a normal slideshow still goes question to
  question.
- The slide layout carries the relationship back to its slide master that
  the format requires (`BuildSlideLayoutPart`). PowerPoint and LibreOffice
  tolerated it missing, but Google Slides refused the whole deck ("File
  could not open"). Found 2026-09-25 by importing variants through `rclone
  --drive-import-formats pptx`, which runs Google's importer and reports its
  400 error; handy for checking any change against Google Slides.
- The slide-to-slide links are written with relative targets
  (`Target="slide3.xml"`, as PowerPoint writes them;
  `MakeSlideLinksRelative`). The SDK's default absolute form
  (`/ppt/slides/slide3.xml`) made LibreOffice Impress try to open it as an
  external file instead of jumping to the slide.

A question is laid out to fit one slide whenever it can (since 2026-10-20,
see "One slide per question" below); content that still doesn't fit
continues on extra slides, never cut off. Each slide's content is a list of blocks (each question/answer
paragraph, a picture, each row of options, with estimated heights), and
`Paginate` fills a slide from the top and carries what doesn't fit onto a
"CONTINUED" slide. For the answer slides:
- A multiple-choice question's answer slides mirror the question slides
  that hold its options (same split, correct option highlighted), each with
  its own Show Answer / Back pair.
- A question's full answer (multiple-choice ones too since 2026-10-20) runs
  over as many hidden "FULL ANSWER" slides as it needs, chained with
  "More ›"; "Back to Question" returns to the question slide holding the
  options. A multiple-choice question reaches it with "Full Answer ›" on its
  highlighted-option slides; a question without those (descriptive, or no
  correct option) with "Show Answer ›" on its last question slide.
- A picture above the options is sized to the room left after the
  question text and the options (floor: 35% of the slide, 25% above image
  options), so short options aren't pushed alone onto a continuation slide.
  Below the floor the picture moves with the options onto the continuation
  slide, sized to fill it (it used to keep the floor size there, a sliver).

**One slide per question (2026-10-20).** Reported on exam 2327: a long
question with a tall diagram (Q14) was split over two or three slides, the
diagram shrunk to a sliver on a "CONTINUED" slide. `BuildQuestionBlocks`
now tries each place the question's own picture may go, at three text sizes
(question/options 22/18pt, then 18/16, then 16/14), and keeps the first text
size at which some layout fits one slide; of those layouts, the one showing
the picture largest:
- `Above`: under the text, above the options (or alone, for a descriptive
  question).
- `BesideOptions`: right of 2x2/stacked options, text above at full width
  (the old layout for those).
- `TopRight`: the picture in the top-right corner (42% or 55% of the width),
  with the text and options wrapped around it: a paragraph or the options
  starting beside the picture take the width left of it, whatever starts
  below it the full width (`BuildTopRightPictureBlocks`). Suits a tall diagram
  (narrow column, full height) and a wide one (the wider column, the rest of
  the question under it, e.g. 2327 Q15).
All-image options get only `Above`, and their pictures are capped to the
height left under the text (`ImageOptionMaxHeight`; the question's picture
takes up to half of it), so the four no longer go alone onto a
continuation slide (2327 Q13). They also keep the question's own picture now
(2327 Q40), as Word/PDF have since 2026-10-11. A picture is only ever shrunk
by the same factor on both sides (`FitPicture`/`EmbedPicture`), never
stretched or enlarged. The choice depends only on the content, so an answer
slide mirrors its question slide. Exam 2327: 8 split questions before, 1
after (Q35: six lines of text, four two-line options and a tall circuit with
a table don't fit at a readable size).

Exam 1061 (before 2026-10-20): 85 slides (title, 40 questions + 3 continuations, 41 answer
slides).

Equations and Office: PowerPoint showed the plain-text fallback instead of
the equations until the namespace declarations were placed exactly as
PowerPoint writes them: `xmlns:mc` on `mc:AlternateContent`, `xmlns:a14`
on `mc:Choice`, and `xmlns:m` on the math element. Declared only on the
enclosing `a:p`, Office didn't resolve `Requires="a14"` (found 2026-09-25).
- LibreOffice's PDF conversion skips hidden slides, and it can't draw
  PowerPoint equations (it shows the fallback text).

**Header metadata row (2026-09-25).** Name/School/Questions/Time/Level were
made 4 columns each in Word and Pdf. Since 2026-09-26 the School cell and
the "Date:" label/value cells (row 2, beside the title) are gone: the title
spans the full width, and Name/Questions/Time/Level are 5 columns each.
Since 2026-09-27 a difficulty gauge icon precedes the "Difficulty Level:"
label (Word and Pdf), picked by the exam's level: `exam-level-easy.svg`,
`-medium.svg`, `-hard.svg` (the designer's SVGs, `viewBox` added so they
scale), shown at 20x10px (24x12 at first; shrunk to match the other icons); Word uses a 128x64 PNG render of each. A level
other than Easy/Medium/Hard gets no icon. To make room, the row is now
Name 6 / Questions 4 / Time 4 / Difficulty Level 6 columns
(`MetadataNameColumns` etc.). "Name:", "Questions:" and "Time:" get icons too: Material Symbols
`id_card`, `contact_support` and `timer` (supplied by design), as
`exam-icon-name.svg`/`exam-icon-questions.svg`/`exam-icon-time.svg` in
the gauge's dark grey (`#344054`), 14px. Word's PNGs of these three carry
transparent space above the icon (96x123, shown 14x18px) so that, centered
on the line, the icon sits level with the text; LibreOffice ignores
`w:position` on inline pictures. The Pdf sets them `vertical-align:-2px`.
The Pdf sets the gauge `vertical-align:0.5px` so its top lines up with
theirs; in Word, centered on the line, it already does.
`HeaderBrandAssets` holds all label icons as `HeaderIcon(Png, Svg)`.
The Level cell's label reads "Difficulty Level:" (also on the PowerPoint
title slide); "Difficulty Level: Medium" nearly fills the Word cell, and
the row height is fixed, so a longer level value could wrap and be cut off.

**Header Topics row (2026-09-26).** When gama-api's `exams/{id}` has
topics, a fourth header row (Word and Pdf, every page) shows "Topics:" and
their titles (trimmed, in syllabus `order`, comma-separated) across the full
width. `topics` comes in two shapes, handled by `CoreExamTopicsConverter`:
an array of `{id, order, title, ...}` (exams 2050, 2037, 831), or a string,
`""` when there are none (exam 1061; no row then). A non-empty string is
taken as one title, unless it's only ids. The exam-level list isn't always
what the questions cover (2050 lists four units, all its questions are from
one of them); the per-question `topics_title` from `examTests` isn't read.
The row is 1-3 lines tall (estimated at ~95 characters per line; a longer
list is cut with an ellipsis) and everything under it grows to fit:
the header background's bottom bands and Header Outline (every point below
y=80 in the 547x104 space moves down, `HeaderBackgroundShapesFor`) and the
page's top margin (`PageMarginTopFor`, also used by the Pdf and thumbnail).
PowerPoint shows the same text on its title slide, under the
Questions/Time/Difficulty Level line (16pt); when present, the title block
moves up (by at most 450000 EMU) to keep it clear of the footer.

**PowerPoint, 2026-09-27.** Matched to the Word/Pdf design: question badges
are charcoal with a white number (`QuestionBadgeFill`/`QuestionBadgeText`),
option badges grey squares; the title slide's Questions/Time/Difficulty
Level line leads each fact with the same icon as the Word/Pdf header
(`AppendFacts`, one picture + text box per fact); the header title on every
other slide is grey (`TextMuted`). All text paragraphs have 120% line
spacing. `EstimateTextHeight` (which places each paragraph below the last)
now assumes 1.44x the font size per line and ~0.55em per character, and
counts a formula's own characters (its OMML `m:t` text) -- before, a
paragraph with a formula (exam 831 Q4) wrapped a line more than estimated
and the next paragraph was drawn over it. Badge and button labels stay at single spacing: 120%
adds its extra space above the text, which pushed the number below the
badge's center.

**Sub-part indentation, 2026-09-27.** In a question's text and in a
descriptive answer (not in options), a paragraph that starts with a part
label -- `a)`, `(a)`, `a.` (a-h) -- or a sub-part label -- `(i)`, `i)` (i-x),
followed by whitespace -- is indented (`ExamWordRichText.SubPartLevel`):
0.25in (parts) or 0.5in (sub-parts) past the text's left edge, with a
hanging indent about the label's width (0.21in / 0.31in) so a wrapped line
lines up under the text after the label. Paragraphs between parts (shared
context, e.g. exam 831 Q4's "A random sample of 50 bottles...") stay put.
Word: `w:ind` left/hanging (set through the typed `ParagraphProperties.
Indentation`, which keeps `w:pPr`'s schema order; `ZeroSpacingParagraphProperties`
now uses the typed `SpacingBetweenLines` setter for the same reason). Pdf:
`padding-left` plus a negative `text-indent`. PowerPoint: `a:pPr`
`marL`/`indent`, scaled by font size from the Word values, and the height
estimate uses the narrower width. The reference's narrow empty spacer
column was dropped, because "Level: Medium" didn't fit the 3 columns Level
had and its wrapped line was cut off by the fixed row height (LibreOffice's
red overflow marker).

**Thumbnail export (2026-09-25).** `fileType=Thumbnail` (`ExportFileType.Thumbnail`,
value 3, `.webp`, served as `image/webp`; the document formats stay
`application/octet-stream`) returns a 496x792 WebP picture of the Pdf
export's first page. How it's made:
1. The PDF is built and printed as usual, only to read its real page count
   (`/Type /Page` objects) for the footer's "1 / N".
2. `ExamPdfHtmlBuilder.BuildThumbnailDocument` lays that first page out as
   its own single-page document: the same header/footer templates and
   formula-rendered body, the PDF's margins, and Chromium's template padding
   recreated. A small script hides the first question that doesn't fit and
   everything after it, reproducing the PDF's first page break.
3. `IHeadlessBrowserRenderProvider.RenderScreenshotAsync` screenshots it at
   1.5x.
4. `ExamSerivce.ToThumbnailWebp` scales it to 792px tall and crops the
   middle 496px. A4 is wider than 496:792, and at that scale the trim (~32px
   a side) is only the page's blank side margin.

No PDF-rasterizing library is involved: the only ones available were paid
(Spire, removed earlier) or untrusted.

**Sharp logo (2026-09-25).** The header's brand panel used to be a 540x104
PNG (only 2x its 270x52 display size, ~190dpi on paper), so it looked soft
in every export. It's now built from the frontend's vector
`gamatrain-logo.svg` (the white Gama wordmark), drawn on the header's own
dark panel shape (`HeaderBackgroundShapes`' Shape 2, square bottom-left):
- `wwwroot/exam-gama-wordmark.svg` is vector; the Pdf embeds it as SVG.
- `wwwroot/exam-gama-wordmark.png` is that SVG rendered at 4x (2160x416),
  for Word, whose SVG support is uneven across viewers (older Office,
  LibreOffice, Google Docs).

To change the logo, edit the SVG and re-render the PNG from it, with
headless Chrome at `--force-device-scale-factor=4 --window-size=540,104`
and a transparent background.

**Pdf matches the Word export's design (2026-09-24).** It used to build from
a separate, older `exam.word.html` Handlebars template with its own look
(dark "gamatrain" banner, boxed questions, A/B/C/D letters, no answer key).
That template is gone: `ExamPdfHtmlBuilder` now lays the PDF out exactly
like `ExamWordDocumentBuilder` (same page geometry, header, question grid,
number badges, navy separators, answer key, footer and watermark), and
`IHeadlessBrowserRenderProvider.RenderPdfAsync` prints it with Chromium's
own print engine, as before. To keep the two from drifting, the PDF builder
reuses the Word builder's own pieces rather than copies: its constants
(page margins, column widths, colors, badge padding, image caps, answer-key
measurements), `GetOptionModels`/`ClassifyLayout` (which options layout a
question gets) and `HeaderBackgroundShapes` (the header background's path
data, drawn as DrawingML in Word and as inline SVG in the PDF). A change to
*how* something is drawn still has to be made in both builders.

Converting the Word file to PDF (LibreOffice on the server) was considered
and rejected: ~8s per export vs ~1–3s, and LibreOffice can't be installed on
the production Azure Web App with a plain code deploy.

How the PDF reproduces Word:
- **Header/footer** are Chromium page templates (repeat on every page), built
  with inline styles and data-URI images, since templates can't use page CSS
  or load files. Chromium pads its template containers (nominally 0.4cm,
  measured ~14.8pt), which the templates shift back by
  (`ChromiumTemplatePadding`). The header also starts 1pt below the header
  distance, matching Word's pinned anchor line. Page margins are passed to
  `RenderPdfAsync` in inches (PuppeteerSharp rejects `pt`).
- **Question text** goes through the same reduction `ExamWordRichText`
  applies in Word: each top-level `<p>`/`<div>` is one paragraph, and only
  line breaks, images, bold/italic/underline, super/subscript and a CSS text
  color survive (`NormalizeRichTextAsync`). This also means no raw gama-api
  markup (scripts, inline styles, attributes) reaches the PDF page.
- **Each question** (its rows plus its navy separator) is one
  `break-inside: avoid` block, so it never splits across pages, same as
  Word's single wrapper row. The padding after the separator sits outside
  that block, like Word's separate padding row, so pagination matches.
- **Formulas** are still MathJax images (`RenderFormulasAsync`), since a PDF
  can't hold Word equations. Two changes bring them close to Word's: each
  formula is typeset with `\displaystyle` (Word shows inline fractions
  full-size; an escaped `\$`, money, neither opens nor closes a formula, or
  "assets \$800, liabilities \$1120" became "$\displaystyle 800, liabilities
  $1120" in exam 2528's PDF, 2026-11-13, `ExamPdfFormulaTests`), and each image keeps MathJax's own baseline offset instead of
  `vertical-align: middle` (which made every line holding a formula taller).
  Formula heights can still differ slightly from Word's equation engine, so a
  long exam can occasionally break a page one question earlier or later.
- **Images** use the same size rules as Word (original size capped at 500px
  wide, a question's own image in a full-width row above its options and at
  most 300px tall, image options at original size capped at ~271px). One that fails to load is
  hidden, like Word leaving out an image it can't download.
- **Font**: the Word export sets no font, so Word and Google Docs show their
  default, Times New Roman; the PDF asks for `Times New Roman` with
  `Liberation Serif` (metric-compatible) as the fallback for servers. (A
  LibreOffice preview of the .docx may substitute a different serif, such as
  Noto Serif, which looks larger. Compare against Times New Roman.)

Verified 2026-09-24 against LibreOffice renders of the Word export forced to
Times New Roman, at 200dpi: header, footer and answer key within 1–2px, and
question heights identical except where formulas are. Same page count on
exams 1061 (10), 1000 (11), 831 (3) and 2037 (2).

`ExamWordDocumentBuilder`/`ExamPresentationBuilder`'s shared
`EmbedImageFromSourceAsync` fetches a question/option image (`QuestionFile`/
`OptionXFile`, or an `<img src>` from rich text) via a plain `HttpClient`
with no `BaseAddress` configured — Core's own data isn't guaranteed to give
back an absolute URL for every field (confirmed live: exam 1061 has one
that isn't), and `HttpClient.GetByteArrayAsync` throws synchronously for a
non-absolute `Uri`, a different exception type than the `HttpRequestException`
already caught here for a failed *download*. Both builders validate the URL
is absolute (`Uri.TryCreate(src, UriKind.Absolute, ...)`) before fetching and
skip just that one image otherwise, rather than failing the entire export —
same "best effort over one bad input" spirit as the content-owner commission
accrual in `docs/business/content-delivery.md`.

gama-api sends `"0"` rather than null in `q_file`/`a_file`...`d_file` for "no
image" (exam 1061: 24 of 40 questions). `CoreProvider.FileUrlOrNull` maps it
to null (fixed 2026-09-24), so no export treats it as an image. Before this,
the Word export's TextHorizontal layout added an empty full-width image row
for it, an unexplained blank gap under the question text.

**Image options show at their original size (fixed 2026-09-24).** In the
all-images options row (`ImageOptionsHorizontal`), each option image used to
be forced to exactly 90px wide, so small diagrams were enlarged (up to ~20%)
and wide ones squeezed. Exam 1061 Q14's four options (85/75/74/128px wide)
ended up at four different scales. They now keep their original size and
are only shrunk when wider than their cell (`MaxImageOptionWidthPx`: 3 fine
columns minus Word's default cell padding, ~108px), via
`EmbedImageFromSourceAsync`'s new `maxWidthPx` cap. The PDF export follows
the same rule.

**Question and option images are sized to be readable (2026-10-11).** Reported
on exams imported from past papers (2290-2294): graphs and labelled diagrams
were too small to read in the export. Three changes, the same in Word and PDF:

- A question's own image always gets a full-width row above the options, at
  its original size capped at `MaxImageWidthPx` (`AppendSharedQuestionImageRowAsync`).
  `Text2x2`/`TextVertical` used to put it in a 150px side column merged across
  the option rows (`MaxQuestionSideImageWidthPx`, `ImageFineColumnSpan`, both
  removed); `TextHorizontal` already used the full-width row. Options keep
  their full width whether or not the question has an image.
- All-image options are a 2x2 grid instead of four in one row, so
  `MaxImageOptionWidthPx` is 7 fine columns minus cell padding (~271px, was
  ~108px). The layout is renamed `ImageOptionsHorizontal` → `ImageOptions`.
  An image option is also at most `MaxImageOptionHeightPx` (200px) tall: on
  exam 2300, Q13's four portrait options alone filled a page without it, and
  Q40 (question image plus four graphs) no longer fitted on one page.
- An all-image-options question keeps its own image. It used to be dropped,
  so a question with a diagram and four image options lost the diagram.

In the PDF a question's rows never break across pages (`table.grid tr`), so a
question taller than a page breaks between rows instead of leaving a row's
option numbers on one page and its images on the next.

Cost: more page height per question with images (exam 2300: 16 pages). The PowerPoint export was
unchanged then; it was fixed on 2026-10-20 (see "One slide per question").

**A question's own image is at most 300px tall (2026-10-20).** The 500px width
cap alone let a tall portrait diagram fill most of a page (exam 2327 Q14, a
U-tube). `MaxQuestionImageHeightPx` caps the question's image in Word
(`AppendSharedQuestionImageRowAsync`, `BuildDescriptiveImageRowAsync`) and PDF
(`img.qimg`, `max-height` with `width`/`height` auto); both shrink width and
height by the same factor, so the aspect ratio is kept. A worked answer's image
isn't capped in height: it is often a scanned solution that needs the room.

**Embedded images always keep their source's native resolution (fixed 2026-09-23).** `BuildImageGraphic`
(shared by every image path in `ExamWordDocumentBuilder`/`ExamPresentationBuilder` — question/option
images, the header logo/QR/portrait, footer icons) used to resample the decoded bitmap down to its
*displayed* pixel size before encoding into the `.docx`/`.pptx`, on the theory that embedding a photo's
full original pixel data when it only shows at, say, 52×52 (a header logo) needlessly bloats the file.
That reasoning doesn't hold for a small *display* size backed by a small *source* image, which is
common for these shared-question-image layouts: found live on exam 1061's Q10 (`ImageOptionsHorizontal`
layout's shared answers table), whose real source (`https://core.gamatrain.com/uploads/azmoonImages/
H4FNXPZY0FQhxdBSJHDN.png`) is a crisp 657×154 PNG, but the export was resampling it down to 150×35 to
match its ~1.6in display width in the merged options column (`MaxQuestionSideImageWidthPx`, chosen
against a 96dpi CSS-pixel assumption baked into `EmuPerPixel`) — a quarter of its real resolution,
before Word/LibreOffice then upscaled that already-destroyed bitmap back up to fill the display box,
compounding the blur. `widthPx`/`heightPx` still cap the *displayed* size in the document (via
`widthEmu`/`heightEmu`) exactly as before; only the encoding step changed, to always feed the encoder
the original, unresampled bitmap. Word scales a picture's embedded bitmap to whatever `w:extent` the
drawing declares regardless of the bitmap's own pixel dimensions, so this costs some `.docx` file size
(exam 1061 went from ~121KB to ~364KB) but never costs sharpness at any zoom or print level — the
explicit trade-off the user asked for ("keep original image size always").

`IHeadlessBrowserRenderProvider` is a singleton service — launching
Chromium per request is far too slow — with a `SemaphoreSlim` capping
concurrent render pages (formula renders and PDF prints share the same
limit) to `Environment.ProcessorCount`; a burst of simultaneous export
requests queues rather than piling unboundedly onto the one shared browser
process. See `docs/deployment/overview.md` for the native library
dependency this introduces.

**Word/PowerPoint page-level infrastructure**, built directly against the
OOXML tree (no HTML involved at all): explicit A4 `SectionProperties`/
`PageMargin` (Word: `Top=2977, Right=720, Bottom=600, Left=720, Header=720,
Footer=0` dxa — measured directly from the reference template's own real
`w:pgMar`, 2026-09-22, not guessed, except `Bottom`, cut from 720 (0.5in) to
600 (30pt) on 2026-09-26 to fit the footer exactly; the outsized top margin gives the
decorative header room to clear before body content starts, and `Footer=0`
lets the footer's own content sit right at the page's bottom margin with no
extra reserved distance). These live as `ExamWordDocumentBuilder`'s
`PageWidthDxa`/`PageMarginLeftDxa`/etc. constants — the one place page
geometry is defined — and `PageContentWidthDxa` (page width minus left/right
margins) is what `BuildHeaderRowAsync`'s table and `BuildHeaderBackgroundParagraph`'s
decorative shapes size/position themselves against, rather than each
hardcoding its own content-width number: an earlier revision had two
separate hardcoded copies that both silently went stale (still assuming the
*previous*, narrower margins) when the margins above were corrected, quietly
narrowing the header below the question tables' own real width until fixed
2026-09-22. `BuildHeaderBackgroundParagraph` used to also add a fifth, plain
corner-less filler rectangle continuing from where the reference's own
transcribed background shapes end down to just above the body's top margin
(closing a blank gap before the first question) — **removed 2026-09-23 per
request**; no replacement gap-filler was added back, since the header
table's own content already reaches close enough to it that the gap wasn't
actually needed. The header table's own brand row (logo/portrait/QR,
`BuildHeaderRowAsync`) is given an explicit `AtLeast` height (900dxa) so the
row has a bit more clearance around the wordmark image than its own natural
content height (~950-980dxa) would otherwise give it. Every Word `TableRow` marked `CantSplit` so a question can't
be separated from its own answer choices across a page break; a native
`HeaderPart`/`FooterPart` with a real `PAGE`/`NUMPAGES` `SimpleField` (Word
recalculates these itself as it paginates — not hardcoded page-count text);
an optional watermark rendered as a VML `v:textpath` shape folded into the
same header part (a section can only have one default header, so it can't
be a second one).

**Header brand row and background shapes, tuned 2026-09-23.** Naming
convention for the header's decorative background shapes, used throughout
this file's own comments: **Base Band** (the off-white rounded rectangle
behind everything), **Black Panel** (the dark charcoal panel behind the
logo), **Gray Diagonal Panel** (the light-gray panel to its right, behind
the portrait/By:/QR area), **Gray Bottom Bar** (the bottom strip). Real,
requested changes, per real measurements against `Temp.docx`'s own render:

- The Brand Row's 4 cells (logo/portrait/By:/QR) had their top/left/right
  borders hidden (`BorderedGridSpanCell`'s `topBorder`/`leftBorder`/
  `rightBorder` parameters), leaving only each cell's bottom border — reads
  as one seamless bar instead of a boxed grid.
- Black Panel's bottom-left corner squared off (was rounded, matching the
  reference); Gray Diagonal Panel's diagonal-cut left edge is kept at the
  reference's own coordinates (a left extension closing the small gap
  against the Black Panel was tried and reverted on request), while its
  bottom-right corner is squared off and its right edge extended from x=491
  to the shape's own full x=547 width, closing a second, separate real gap
  that left the QR code sitting on plain white instead of the panel's own
  gray (also present in the reference).
- The QR code's own background color is now generated to match the Gray
  Diagonal Panel's fill (`#F2F4F7`) instead of the `SkiaSharp.QrCode`
  library's plain-white default (`CoreProvider.GetExamInformationAsync`,
  switched from the library's static `GetPngBytes` to its fluent
  `QRCodeImageBuilder(...).WithColors(...)` builder) — keep this in sync if
  that shape's fill color ever changes. Its cell is right-justified with a
  small ~10px (150dxa, same 96dpi-px convention `EmuPerPixel`/`dxaToEmu` use
  elsewhere) right margin instead of centered with the library's own default
  white quiet-zone as the only spacing.
- **Header table height matches the background (2026-09-24).** The
  background is a fixed 547×104-unit drawing scaled to the content width
  (≈1989dxa tall), but the table's height used to depend on its content,
  so it ended ~1.5mm short and the background's rounded bottom stuck out
  below it. The rows are now sized from the background's own constants
  (`HeaderBackgroundHeightDxa` etc.): brand row exactly the panel band's
  height (y:0-48, so its bottom border also lines up with the panels'
  bottom edge), metadata row exactly 320dxa, and the title row `AtLeast`
  whatever remains (minus a 15dxa allowance for the border lines). A one-
  or two-line title ends flush with the background; only an unusually
  long 3-line title grows past it. The background's anchor paragraph is
  also pinned to an exact 1pt line, with the shapes moved down by that
  1pt, since the unpinned line pushed the table ~25dxa below the shapes.
- **Rounded bottom corners (2026-09-24).** A Word table's corners can't be
  rounded, so the header table's outer left/right/bottom borders are hidden
  and a fifth background shape, the **Header Outline** (unfilled, 0.5pt,
  `BorderLightGray`), draws them instead: down both sides from the brand
  row's bottom edge and around the same 8-unit rounded corners as the Base
  Band/Gray Bottom Bar. `BuildAsync` takes `googleDocsCompatible`: that
  export's shapes are stripped afterwards, so there the table keeps its own
  square outer borders (`BuildHeaderRowAsync(outerBordersFromBackground:
  false)`). Known trade-off: the *normal* export opened directly in Google
  Docs (which skips all wps shapes) shows the header without outer
  left/right/bottom lines, just like it already drops the whole
  background. A "white mask in front of square borders" alternative was
  tried and dropped: LibreOffice paints table borders over every header
  shape, even ones in front of text.

**Footer layout (2026-09-26).** The footer fits the 30pt bottom margin
(`PageMarginBottomDxa` = 600) in two fixed-height lines, in Word and Pdf:
the logo + `gamatrain.com` link centered on a 12pt line
(`FooterLinkLineDxa`, `BuildFooterLinkParagraph`), then the wave shape at
the page's very bottom (15pt, `FooterWaveLineDxa`) with "page / pages"
centered on it (`BuildFooterWaveParagraph`) -- the page numbers used to sit
at the left of the link line. Both Word paragraphs have exact line heights
and zero spacing, so Word 2019's 8pt-after default (no styles part) can't
grow the footer. In Word the wave is a floating picture behind the text
(`wp:anchor`, centered on the margins, pinned to the page's bottom 15pt);
the Google-Docs-compatible export keeps it (only non-picture drawings are
stripped). The page numbers are complex fields (`AppendPageField`:
begin/instruction/separate/result/end runs, each 8pt): as `w:fldSimple`,
LibreOffice drew them at the paragraph's default size.

**Footer website link (`BuildFooterLinkParagraph`).** Since 2026-09-26
the icon is the Gama "G" logo (the frontend's favicon), replacing the
reference template's globe: the Pdf embeds it as vector
(`exam-footer-logo.svg`), Word/PowerPoint embed a 128px render of it
(`exam-footer-logo.png`), and the link reads `gamatrain.com` (no `www`).
Unlike the reference, whose
own "www.gamatrain.com" is plain, unlinked text, both the icon and the text
are wrapped in one real `w:hyperlink` (`footerPart.AddHyperlinkRelationship`,
an external relationship to `GamatrainWebsiteUrl` = `https://gamatrain.com`)
so the footer is actually clickable in the exported document. Visual style
is left as-is (brand dark, bold, no underline) rather than switching to
Word's default blue/underlined "Hyperlink" character style, since neither
the reference nor the rest of this export uses that look. Vertical
alignment (2026-09-24): an inline picture sits on the text baseline, so the
14px icon rose ~2pt above the 8pt URL. The paragraph now uses
`w:textAlignment="center"` and the URL run is raised a further 1.5pt
(`w:position="3"`). `w:position` on the picture run itself was tried first,
but LibreOffice ignores it on inline drawings, so it goes on the text run.

## Exam points (ExamAttempt) vs TestSubmission

These record two different kinds of user activity, both written from
`GameSerivce.cs`:

- **`TestSubmission`** (`TestSubmission.cs:14-45`: `UserId`, `TestId`,
  `SubmissionId`, `IsCorrect`, unique on `(UserId, TestId)`) — one row per
  **individual practice-question answer** ("TestTime" feature). Written by
  `GameSerivce.TestTimeAsync` (`:160-240`): blocks duplicate submission per
  `(UserId, TestId)`, validates the single answer live via
  `IExamSource.ValidateTestAsync`, and immediately awards a small
  fixed point amount (`TransactionType.CorrectTestTimeSubmission`). Until 2026-12-17 a wrong answer
  also deducted points (`IncorrectTestTimeSubmission`); wrong answers cost nothing now, since points
  are leaderboard XP (`docs/business/leaderboard.md`).
- **Exam points on `ExamAttempt`** (since 2026-12-09) — one finished attempt at an **online exam** gives its points once.
  `GameService.RecordExamSubmissionAsync` finds the caller's attempt by the result id (the result's id is the attempt's),
  sets its `PointsDate` and the countdown's `TimeSpentSeconds`, and awards points in the same transaction:
  `Valid × ExamCorrectTestSubmissionPoints`, plus 15 when the score beats every earlier finished attempt of the same
  exam (`XpRules.BeatYourBestBonus`, since 2026-12-17) (`TransactionType.CorrectExamSubmission`, `IdentifierId` = the
  attempt's id). Until 2026-12-17 wrong answers were deducted (`− Invalid × ExamIncorrectTestSubmissionPoints / 3`,
  `IncorrectExamSubmission`); they cost nothing now, since points are leaderboard XP. Once per attempt:
  an attempt with a `PointsDate` is a `Duplicate`, and `PointsDate` is a concurrency token, so of two requests at once only
  one saves it and pays. Until 2026-12-09 a separate `ExamSubmission` table (one row per user and result, with
  `Valid`/`Invalid`/`NoAnswer`, `Percent`, `ExamTitle`, `TimeTakenSeconds`) held this; it repeated what the attempt and its
  answer sheet already hold, so the migration `MoveExamSubmissionIntoAttempt` moved its date and time onto the attempts,
  pointed the points' transactions at the attempts and dropped it.

  **Recorded by the result proxy, not by the browser.** Exams still run on gama-api; the frontend goes straight to the result
  page after the submit, and that page loads `GET exams/{id}/result`, which fetches the result from gama-api. That proxy
  (`ExamAnalysisService.GetResultPageAsync`) reads the result it just fetched (`IExamSource.ReadExamResultDetail`, no second
  gama-api call) and records it, so the browser can't skip or fake it. Recording never fails the page. Until 2026-10-27 the
  result page called a separate `games/exams/points` endpoint; the exam analysis change dropped that call, so exams between
  then and 2026-11-15 were neither recorded nor paid. The endpoint was removed on 2026-11-15. When exams move to this backend,
  the native submit writes the same row.

  The id recorded is the **result id** (what the result page and `exams/result/{id}` use), which is the attempt's id, not
  the exam's; the old `games/exams/points` flow did the same. Since 2026-11-15 the exam is normally recorded earlier, by the submit
  proxy below; the result proxy is the fallback.

### Time spent on an exam (2026-11-15)

gama-api's `userData.submit_time` (shown as "Response time") is wall-clock seconds from start to submit, and it is wrong in
two ways: it is often **3.5 hours too large** (gama-api's Tehran-time bug; a 2 m 41 s attempt came back as 12,761 s), and the
exam page keeps its countdown in the browser (`localStorage`), so a student can close the exam and resume it later and the
wall-clock time includes the break (one result showed 7 h 51 m for a 60-minute exam). Only the countdown knows the time
actually spent.

- **Submit proxy** `POST exams/{id}/end` (`GameService.EndExamAsync`): the exam page submits here instead of gama-api's
  `exams/end/{id}` (`Core:ExamEnd`), sending gama-api's body unchanged (`startID`, `answers`) plus `timeSpentSeconds`
  (duration minus what the countdown had left). The body goes to gama-api with the student's token; once accepted, the
  backend reads the result (one server-to-server call) and records the attempt's points and the time spent,
  kept at most the exam's duration (`ExamTiming.FromStudent`). The time spent is the browser's, so it is display only:
  nothing is paid on it. Recording never fails the submit; the response's `id` is the result to open, also when gama-api
  refuses an exam already submitted.
- **Result proxy** `GET exams/{id}/result`: puts the recorded time into `userData.submit_time`. With none recorded (results
  from before this change), it keeps gama-api's figure only when believable (within the duration plus 2 minutes, as it is
  or less the 3.5 hours, `ExamTiming.FromGamaApi`), and otherwise removes it, so the page shows "-" rather than a wrong
  time. gama-api's Persian `submit_time_seconds` is always removed.
- **AI analysis**: the prompt's "time the student took" is the recorded time, else the believable gama-api figure, else left
  out.

This reading is inferred from field shapes and call-site usage in
`GameSerivce.cs` — neither entity is documented in code, so treat "formal
exam" vs "practice question" as the best available interpretation, not a
stated fact.

## Posts

`PostService.cs` (contract `IPostService.cs`) manages `Post`,
`PostComment`, `PostTag`, `Tag`. Since 2026-09-21 post moderation is **a status
on the entity itself, not the generic `Contribution` workflow**: `Post` and
`PostComment` carry `Status` (the shared `Status` smart enum: `Draft`, `Review`,
`Confirmed`, `Rejected`) and a `RejectionComment`. There is one row per post —
no second, unpublished "contribution" copy.

- **Create/edit** (`ManagePostAsync`): a user's post starts `Draft`
  (`Draft=true`) or `Review`, and is auto-confirmed if the user holds
  `SystemClaim.AutoConfirmPost` or the `AutoConfirmPosts` setting is on. **A
  user's edit of their own post always resets it to `Draft`/`Review` and clears
  the rejection comment — including a post that was `Confirmed`, which
  therefore drops off the public API until re-approved.** An admin's edit
  (`IsAdmin`) never changes the status. Slug uniqueness is checked across all
  statuses. Replaced image/podcast files are deleted after the save.
- **Moderation** (`ConfirmPostAsync` / `RejectPostAsync`, and the `...Comment...`
  pair): each transition is one atomic `UPDATE ... WHERE Status = <expected>`, so a
  double click can't double-award points. Confirm is allowed from `Review` **or
  `Rejected`** (an admin can re-approve); reject is allowed from `Review` **or
  `Confirmed`** (an admin can pull a published post back — it disappears from the
  public API, and the reason is shown to the author). Points are awarded only on
  `Review` → `Confirmed`: re-approving a rejected post awards nothing, and
  rejecting a confirmed one does not claw points back (same as the old flow, which
  never reversed post rewards). Confirm awards the contributor the `PostContributionPoints` /
  `PostCommentContributionPoints` setting as a `SuccessfulContribution`
  `Transaction` (`IdentifierId` = the post/comment id — previously the
  contribution id) and, when notifying, sends the existing confirmation e-mail
  template. Reject stores the admin's comment in `RejectionComment`.
- **Visibility**: everything public (post list/detail, next/previous, sitemap,
  like/dislike, comment listing, commenting) requires `Status = Confirmed`
  (`PublishedPostSpecification` adds the publish-date check for posts). Owners
  see their own posts of every status via `posts/mine`; admins see all via
  `admin/posts` (since 2026-11-10 its `hasPodcast=false` filter lists posts with
  no podcast file, which the podcast bot pages through instead of loading every post).
- **A podcast follows the post's text** (since 2026-12-05). An edit (owner's or
  admin's) that changes the title, summary or body drops the podcast (the file is
  deleted after the save) and stamps `PodcastRequestDate`, unless the same request
  uploads a new podcast. Both sides are compared sanitized, so re-saving unchanged
  text, or a post stored before sanitizing, drops nothing; tags, image, slug or dates
  never do. With `hasPodcast=false` and no client sort, `admin/posts` lists the stamped
  posts first (oldest request first), then the rest newest first, and returns
  `podcastRequestDate`, so the podcast bot remakes them before new posts, with a new
  script. Uploading a podcast clears the stamp; an admin's plain "remove podcast"
  doesn't stamp.
- **Comments**: a comment is `Review` until approved. `PostComments` stays unique
  per `(user, post)`, so a `Rejected` comment is resubmitted **in place** (text
  replaced, back to `Review`); a `Confirmed` or pending one blocks a new
  submission. Commenting requires a published post. Captcha is enforced at the
  controller layer (`IGlobalService.VerifyCaptchaAsync`), not in `PostService`.

**Migration `AddStatusToPostAndPostComment`.** Existing rows default to
`Confirmed`. Its `Up` also folds pending post Contributions into the new
model without deleting anything (Contribution rows are left untouched as a
historical record): `Post` (4) contributions not yet linked to a live post
(`IdentifierId IS NULL`) in `Draft`/`Review`/`Rejected` become `Posts` rows with
the same status (tags and localized values copied; duplicate/missing slugs get a
`-{contributionId}` suffix or `contribution-{id}`), and the newest pending/
rejected comment contribution per user+post becomes a `PostComments` row unless
that user already has a comment there. **Not migrated:** contributions whose `Data` is not a well-formed JSON object (skipped, since `JSON_VALUE`/`OPENJSON` throw on it — see the sandbox outage below), and pending *edits* of an
already-live post (contribution with `IdentifierId` set) and `Deleted`
contributions — a post now has a single row, so there is nowhere to hold an
unpublished second version; those stay only in `Contributions`. Validated
against a throw-away SQL Server 2017 with seeded contributions.

Entities: `Post` (`Slug`, `Title`, `Body`, `ImageId`,
`PodcastId`, `LikeCount`/`DislikeCount`, `VisibilityType`, `Keywords`,
`ViewCount`, `Status`, `RejectionComment`); `PostComment` (one comment per user
per post, enforced by a unique index; carries `Status`/`RejectionComment`); `PostTag`
(`PostTag.cs:14-33`, join entity, unique on `(PostId, TagId)`); `Tag`
(`Tag.cs:16-42`: `Name`, `TagType`, unique on `(TagType, Name)`).

`TagType` (`src/Domain/Enumeration/TagType.cs:6-24`): `School`, `Post`,
`Feature` — scopes what a tag can be attached to. `CategoryType`
(`src/Domain/Enumeration/CategoryType.cs:54-85`) is the broader vocabulary
used by the Contribution system for schools and — still, for the point-reward
lookup and `Reaction` — post content (`School`, `SchoolComment`, `SchoolImage`,
`Post`, `SchoolIssues`, `RemoveSchoolImage`, `PostComment`), each carrying an
`ApplicationSettingsName` used to look up its point-reward value. `ContentType`
(`src/Domain/Enumeration/ContentType.cs:31-47`: `PastPaper`, `Test`) feeds
the `DownloadPastPaper`/`DownloadTest` point-spend transaction types (see
`docs/business/payments-and-points.md`).



### Reads and listens (2026-11-15)

`UserActivity` records what a **signed-in** user read or listened to, for their own weekly report and for counts shown to
a post's author. `POST activities` (`ActivitiesController`, `UserActivityService`) takes a kind and the post id:

- `PostRead`: the post page sends it once the reader has stayed about 30 seconds or scrolled half the post (an opened tab
  alone is not a read).
- `PodcastPlay`: the post's podcast started; `PodcastListen`: at least 80% of it was heard.

The page sends these from the browser because public pages are cached by Cloudflare, so the server never sees who reads.
Rules: only a published post (`PublishedPostSpecification`) counts, and only one that has a podcast for the podcast kinds;
anything else is `NotFound`. **At most one row per user, kind, post and day** (unique index): a refresh, a second tab or a
retry the same day succeeds and changes nothing, settled by the index (`UniqueConstraintException`), not by a
read-then-write. Each call is one indexed existence check of the post and one insert.

**It is personal reading history.** Anonymous visitors are never recorded; the rows are used only for the user's own
report and for aggregate counts to the author; the daily job `DeleteOldUserActivities` (03:30 UTC) deletes rows older
than `UserActivity:RetentionDays` (default 365). The privacy policy should say so. `Post.ViewCount` is unrelated: it
counts anonymous visitors too (see "Post page views" below).

**Admin view** (`Areas/Admin/ActivitiesController`, Admin role only, deliberately **not** `[DelegablePermission]`: it shows
people's reading history): `GET admin/activities/posts` lists the posts with the most readers in the last `Days` (default 30,
at most 365), with listeners and full listens, each a count of different users (a user reading on several days counts
once); `GET admin/activities/users/{userId}` lists one user's reads and listens in the window, newest first, at most 200.

### Public list order (2026-11-09)

The public post list (`GET posts`) shows the most recently **updated** posts first: each post counts from the later of
its publish date and its last change (an edit, confirm/reject or feature; its creation if never changed), returned as
`lastUpdateDate`. So a post that went live after its last change (scheduled, or confirmed later) counts from going live,
and editing an old post brings it back to the top. The blog cards and their year headings use that same date, so the
list reads in order. A request's own `SortFilter` (e.g. the random-posts endpoint) still wins.

Editing a post (`ManagePostAsync`) now stamps `LastModifyDate`/`LastModifyUserId` itself. Before, nothing did: the
context's save hook never matches `Post` (see the `LastModifyDate` sharp edge in `CLAUDE.md`), so an edited post kept
its old date.

### Post page views (since 2026-12-17)

`Post.ViewCount` counts people who opened a published post's page; the post page shows it ("1,234 views"). Same rules as
the school pages (`docs/business/schools-directory.md`, "Page views"):

- **Counted by the visitor's browser,** with `POST posts/{postId}/views` once the page has loaded
  (`PostService.RecordPostViewAsync`), which answers the new count for the page to show. `GET posts/{postId}` counts
  nothing: its answer is cached for 5 minutes by browsers and the CDN, and the server's render and crawlers ask for it.
  Until 2026-12-17 that GET added the view (in a background job, plus one in its answer), so the count missed most cached
  visits and included crawlers and the server's own render.
- **Only a published post** (`PublishedPostSpecification`) counts; for any other id the answer is null.
- **Not counted:** a User-Agent that names a crawler, a link preview, a headless browser or a script, or none at all
  (`UserAgents.IsBot`); and a repeat from the same network within the hour (the hashed IP, `GetDeviceBindingIpAddress`,
  kept in the cache under the post's id for that hour only, never stored).
- **A cache outage doesn't stop counting:** if the cache can't be read or written, the view counts anyway (a repeat may
  then count twice). On 2026-12-16 a cache failure made the school counter count nothing for 12 hours.
- **Earlier counts are kept:** the views counted the old way stay in the total.

## Google Docs compatibility mode (Word export)

Google Docs' DOCX importer fails to open the whole file ("File could not open") when it meets Word's native
vector shapes (`wps:wsp`, even wrapped in `mc:AlternateContent`) - confirmed by diffing an export with and
without the header background shapes. `GET exams/export` therefore takes an optional `googleDocsCompatible`
flag (Word only, default `false`). When `true`, `ExamService` runs the finished document through
`GoogleDocsDocxSanitizer.StripUnsupportedShapes`, which removes `wps` shapes, `mc:AlternateContent` blocks that
carry them, and non-picture floating DrawingML from the body, headers and footers, plus any run/paragraph left
empty by that (never a table cell's last paragraph). Text, tables, cell formatting and pictures (inline or
floating) are untouched; a document with nothing to strip is returned as the same byte array. Without the flag
the export is unchanged (full header background). The VML watermark is not touched. With the flag, the builder
also keeps the header table's own square outer borders (the rounded Header Outline shape would be stripped), and
the sanitizer drops `wps` from the root's `mc:Ignorable` along with its namespace declaration (fixed 2026-09-24:
it used to leave a dangling `Ignorable="wps"`, one OpenXmlValidator error per sanitized header).

## Public exam page data (2026-10-24)

`GET exams/{id}` (`ExamSerivce.GetExamPageAsync`) gives the public exam page (`/exam/{id}/{slug}` on gamatrain.com)
everything it shows in one call, so search engines get real content in the server-rendered HTML. Before this, the
page called gama-api's `exams/{id}` directly and had only templated text, and most exam pages were left out of
Google's index.

- **`exam`** is gama-api's `exams/{id}` data, passed through unchanged. It is fetched live on every call, never
  cached: part of it is the caller's own (a token, when sent, is forwarded for `examUserData`), and gama-api
  counts the page views on it.
- **`sampleQuestions`** are the first 5 questions in exam order, tried from the first 8 ids in one call
  (`IExamSource.GetExamSampleTestsAsync`, route `Exams.Website`). They **never carry the correct option or the worked
  answer** (`ExamPageSamples.Map`; tested in `ExamPageSamplesTests`), and their HTML goes through
  `SanitizeHtml()`. **Natively** (since 2026-11-18) they are read from `ExamQuestions` in one query, and every
  question of the exam counts, whatever its status: a question's status is its question-bank review, not whether it may
  appear in its exam (taking the exam shows them all). Published exams' questions are often unconfirmed (0) or, from the exam
  import, at 2 (sandbox exam 2540: all 40). The first native version left out status 2 (taken for "rejected") and so still
  showed no samples for such exams. **Through gama-api** each one is fetched anonymously from `examTests/{id}` (`Core:Test`), which
  refuses the unconfirmed ones (`permissionDenied`), so an exam can have fewer or no samples there. A question hidden
  by its `paywall` is skipped either way.
- **`paper`** is the past paper the exam was made from (gama-api's `paperID`, fetched from `tests/{id}`,
  `Core:TestDetails`), for linking the two pages. Only published papers are linked. `isPastPaper` is gama-api's
  `is_paper`: a "paper" can also be a topical question set, and only a real one makes the exam a past-paper test.
- Samples and paper are cached together per exam for 6 hours (`ExamPageExtras:v4:{id}`; bump the version when
  `ExamPageExtrasDto` or the way it is filled changes: v3 and v4 each dropped empty samples the previous version had cached). An empty result isn't cached, and a cache outage only costs the gama-api calls.
  The cache is read in parallel with the exam call, so a cached page costs one gama-api call.

## Related content (2026-11-23)

A paper, exam or tutorial page's "related" rows (`GET api/v1/search/related?source=&id=&request=`, cached) no longer come
from gama-api as one answer. Each kind comes from its own source, the way the search tabs do (`SearchService.RelatedRowsAsync`):

| Row (`request`) | Source method | Rule (gama-api's `Recommendation_lib`) |
|---|---|---|
| papers (`test`) | `IPastPaperSource.GetRelatedPapersAsync` | up to 10; see `docs/business/past-papers.md`, "Related papers" |
| exams (`exam`) | `IExamSource.GetRelatedExamsAsync` | up to 3 confirmed exams (status 1) of the item's grade and subject, newest update first, then of its grade only |
| tutorials (`tutorial`) | `ITutorialSource.GetRelatedTutorialsAsync` | up to 3 published tutorials, the same way |

- `source` is the page's item (`test`/`paper`, `exam`, `tutorial`, singular or plural); its grade, subject and session month
  (an exam's or paper's; a tutorial has none) pick the rows (`RelatedContent.FindAsync`). A list never holds the item itself.
- No `request` means every kind. The answer keeps gama-api's shape: `tests` and its alias `papers`, `exams`, `tutorials`,
  and `files`, `questions`, `blogs` always empty. Multimedia, Q&A questions and blogs live only on gama-api and go away
  with it, so the website no longer shows a related multimedia row.
- A page of a kind only gama-api has (`source=file`, `question`...) still gets gama-api's whole answer.
- One failed kind fails the answer, so a partial one is never cached.

## Exam reviews (2026-11-23)

People who took an exam rate it and may say why: `ExamReviewService`, table `ExamReviews`.

- **Who**: only someone with a finished attempt on that exam (`ExamAttempts.Status = 1`), on a public exam (status 1, 5
  or 7); anyone else gets `notParticipated`. One review per person and exam (unique index). This keeps the ratings honest and the comments from drive-by spam.
- **What**: a rating of 1 to 5 and an optional plain-text comment (at most 1000 characters; printed as text, so not
  HTML-sanitized, like post comments).
- **Changing it**: its author can change it for **30 minutes** after posting (`editWindowClosed` after that; the caller's
  own review carries `editableUntil`), then it stands. There is no delete (since 2026-11-23, same day).
- **Public at once**, like a school's comments: there is no review queue. An admin (or exam staff granted the endpoint;
  the admin exams controller is delegable) **hides** a bad one (`Rejected`, with an optional note its author sees) or
  shows it again. A hidden review stays hidden when its author edits it.
- **The exam page** (`GET exams/{id}/reviews`) gets the average (one decimal), the count, the 1-5 breakdown, the comments
  newest first (name shown as first name and last initial, never more), and for a signed-in caller their own review and
  whether they may write one. It feeds the page's `aggregateRating` structured data. The admin list shows the reviewer's
  name but no email, since moderation can be delegated.
- **Points** (since 2026-11-23): a review earns its author contribution points while it is shown **with a comment**
  (`CategoryType.ExamReview`; the amount is the admin setting `ExamReviewContributionPoints`, default 2, 0 turns it off).
  A rating alone earns nothing. Paid once: `ExamReviews.AwardedPoints` holds what was paid, and editing the review doesn't
  pay again. Hiding it, or removing its comment within the edit window, takes back exactly that amount
  (`TransactionType.DeleteContribution`); showing it again or adding a comment back pays again at the current setting.
  `AwardedPoints` is a concurrency token, so two saves at once can't both pay (the loser gets `conflict`). Reviews posted
  before this were not paid. A failed point move is logged and leaves the review saved.
- **Fake or abusive comments** (since 2026-12-06): a comment that isn't a real review is not stored, but the rating is.
  First a free check (`JunkText`: no Latin word that looks like a word, e.g. "Hgfdghc", "asdasd", "...."; other scripts
  are never judged), then the AI (`IAiService`, one word: OK / JUNK / ABUSIVE; the comment is sent as data, without the
  author's name). A dropped comment is treated as no comment (so it earns no points), and the save answers
  `commentRemovedReason` (`notReal` or `notAllowed`) with a `commentHint` sentence; the page keeps the text in the box and
  shows the hint, so its author can write a real one within the edit window. If the AI fails, takes over 4 seconds or
  answers anything else, the comment is kept after the free check alone (an admin can still hide it): a review is never
  refused or held up because a provider is down. An unchanged comment on an edit is
  not checked again.
- **Admin edit of a comment** (since 2026-12-06): `PUT admin/exams/reviews/{id}/comment` with `comment` (empty removes it)
  and `twoFactorCode`, the caller's current authenticator code (step-up, `ITwoFactorService.VerifyCodeAsync`). The rating
  and status stay; points follow the comment as for its author's own edit. Not filtered, and logged with the admin's id.
  The controller is delegable, so a delegate can do it only with an authenticator of their own.

## Review step before the result (2026-12-13)

Reviews by email reminder alone came from about 1% of participants, so the exam page now asks once more, at the moment people
care most: between "Send answers" and the result (`ExamReviewService.GetPromptAsync`/`SkipPromptAsync`, rules in
`ExamReviewPromptRules`, table `ExamReviewPromptSkips`).

- **Never in the way.** The step is optional: five stars, an optional comment box once a star is picked, and one "See my
  result" button that works rated or not. The result never waits for it, and a failed call goes straight to the result.
  It is asked *before* the score on purpose: the rating is about the exam, not about how well the person did. Never
  show it only to people who did well (review gating skews the average and breaks Google's review-snippet rules).
- **Rated** posts an ordinary review (`POST exams/{id}/reviews`, same rules and points as on the exam page). **Not rated**
  records a skip (`POST exams/{id}/reviews/skip`), one row per user and exam.
- **When it is shown** (`GET exams/{id}/reviews/prompt`, `show` or the `reason` it isn't): only to someone who finished
  the public exam (`notParticipated`, `noResult`), and not when they already reviewed it (`reviewed`) or skipped it
  (`skipped`). A skip is "not now", not "never": the next exam asks again. But 3 skips in a row (since their last review)
  pause it for 7 days from the latest one (`paused`); a skip after the pause starts a new one, so someone who never rates
  is asked about once a week. Reviews and skips together cap it at 2 a day, UTC (`dailyLimit`).
- **And the email.** A skipped exam gets no review reminder email either (`NudgeService.SendExamReviewNudgeAsync`); one
  rated on the step is already reviewed. See `docs/business/notifications.md`, "Exam review reminder".
- **Measured** by the frontend's `exam_review_step` events (`shown`, `rated`, `commented`, `skipped`) in GA4.

## Written questions (2026-12-24)

Online exams take written questions next to multiple choice: descriptive (2), fill in the blank (16) and short answer (32)
are all **written questions** and share one path (no new type). Until 2026-12-24 taking an exam was choice-only: a written
question had no input, counted as unanswered, and an exam containing one ("enhanced") stored the raw answers and scored 0 for
a teacher who had no way to mark it. The rules live in `ExamMarking` (`src/Application/Service/ExamMarking.cs`). This is
phase 1 of the design: no AI and no quota. AI marking for subscribers comes later, as its own plan feature `AiMarking`
(per answer, not the per-exam `ExamAnalysis` quota).

**Question data.** `ExamQuestions.Marks` (the printed marks; null counts as 1), `MarkPoints` (a written question's mark points
from the mark scheme, JSON `[{"id","text","marks"}]`, text in HTML and sanitized like the question) and `NotMarkedOnline` (a
written question answered by drawing or plotting: left out of the score, shown with its answer). The MCP import
(`save_questions`: `marks`, `markPoints`, `notMarkedOnline`) and the admin question editor write them through
`ExamQuestionWrites`; **a save that sends none of the three keeps the question's own**, so the exam builder and an admin form
that doesn't show them never clear them. Mark points and `notMarkedOnline` are refused (import) or dropped (save) on choice
questions.

**How each question is marked** (`marked_by` on start and result):

| Question | Marked by | In the stored score, XP and leaderboard |
|---|---|---|
| Choice (four-choice, two-choice, true/false) | `auto`: code, as before | Yes |
| Short answer, fill in the blank | `auto` when the answer equals the worked answer (`AnswerFull`) after case, spaces, HTML, TeX `$` and a matching or missing unit are set aside (also its last line when labelled "Answer:"); otherwise `self` | Exact match: yes. Self: no |
| Descriptive | `self`: the student ticks the mark points met (or gives the marks when there are none) | No |
| `NotMarkedOnline` | `none` | Left out |

**Choice-only exams are unchanged**: their sheet stays gama-api's `"question:choice,..."` and their score stays gama-api's
rule (3 per right answer, minus 1 per wrong with negative marking, over the question count), byte for byte. An exam with a
written question, a `NotMarkedOnline` one or one worth more than 1 mark (`ExamMarking.UsesMarks`) keeps a JSON sheet in
`ExamAnswerSheets.Answers` (`{"v":2,"choices":{...},"written":{"id":{"text","by","awarded","points"}}}`, the column is
`nvarchar(max)` since this change) and is scored by marks: **marks earned by code ÷ marks available** (a wrong choice with
negative marking loses a third of its marks). That code-marked percent is `ExamAttempt.ResultScore`, `answerStats.total.percent`
and what XP and "beat your best" read; `answerStats.total.true` counts only what code marked right. **Self marks never reach
any of them**: they are added on the result only (`marks.self`, `markedPercent`), because a student can give themselves full
marks.

**Submit** (`POST exams/{id}/end`): each answer is the choice (a number, or `{"choice": n}`) or the written text (`{"text":
...}` or the value itself; a short answer `5` may come as a number). A written answer is trimmed and cut at 2,000 characters
and stored as typed (the frontend prints it escaped, so it isn't HTML-sanitized). Answer counts (`AnswersStat`) are only kept
for choice questions.

**Result** (`GET exams/{id}/result`): per question `marks`, `marked_by`, `awarded` (null while waiting for the student),
`outcome` (`right`, `wrong`, `noAnswer`, `toMark`, `selfMarked`, `notMarked`) and, for written ones, `user_text`,
`mark_points` and `points_met`. For an exam marked by marks `answerStats.total` (and each lesson) adds `toMark`,
`selfMarked`, `notMarked`, `marks` (`available`, `auto`, `self`, `earned`) and `markedPercent`; a choice-only exam's
`answerStats` is unchanged.

**Self-marking** (`POST exams/{id}/result/self-mark`, `id` = the result): only the result's student (the exam's owner sees
the result but can't mark it), only answers waiting for or already given the student's marks (an exact-match answer keeps its
marks), within the question's marks; mark points are required when the question has them (unknown ids don't count, the total
is capped at the question's marks). Can be sent again to change the marks. Answers with the result page.

The 195 existing written-only exams (no submitted sheet on production at the change) now go through this path too.
**Exports** (Word, Pdf, PowerPoint; the exam data now carries `marks`, `markPoints` and `notMarkedOnline` per question):

- A paper with at least one written question prints its marks: "Total marks: N" above the questions and `[n]` at the right
  of every question (an unset mark counts as 1). A choice-only paper prints no marks and is unchanged.
- Answer space under each written question, kept with it on one page where it fits: a descriptive question gets ruled lines,
  two per mark and at least three; a short answer or blank one dotted line; a question done on paper
  (`notMarkedOnline`, e.g. a graph) a blank box of two lines per mark, at least four. Choice questions get none.
  The rule lives in `ExamWordDocumentBuilder.AnswerSpace`; the Pdf uses the same line height.
- Full Answers (and PowerPoint's FULL ANSWER slides) add a "Mark scheme" list under the worked answer, one line per mark
  point with its marks.

Still to do: the frontend inputs and self-marking, and the exam batch importing written papers.

### AI marking (2026-12-24, off until `AiMarking:Enabled`)

A subscriber's written answers are marked by the AI against the question's mark points (`ExamAiMarkingService`). Built switched
off: `AiMarking:Enabled` is false in the tracked settings, and it is turned on only after the accuracy test (90% or more of real
answers within 1 mark of the examiner's) and with the frontend.

- **What it marks**: a written answer the student wrote (not one the exact match already marked) to a question answered online
  that has mark points. The import guide only fills mark points from the official mark scheme, so a question without them stays
  self-marked.
- **When**: right after the submit (`POST exams/{id}/end` asks for it unless the submit box's switch was turned off,
  `aiMarking: false`; for a free user it is refused and nothing changes), or
  later with `POST exams/{id}/result/ai-mark` ("Mark this exam with AI", for a student who subscribes after the exam). Once per
  result (`Sheet.AiRequestedAt`; a second call answers `alreadyRequested` and charges nothing), within 30 days of the submit, only
  the result's own student. The answers show as `marking` until the background job (`IJobScheduler`) is done; the student's own
  marks are kept on the answer (`SelfAwarded`, `selfPoints`) as history.
- **Marking**: one AI call per result with all its answers (`ExamAiMarkingPrompt.md`): the question, its marks, mark points and
  worked answer, and the student's answer as data. The AI returns only which mark points were met and a short feedback in the
  question's language; the marks are worked out from those points in code (unknown ids ignored, capped at the question's marks),
  so the AI never sets a number. A reply that doesn't read sends that answer back to self-marking.
- **Charge, in gems**: `AiMarkingGemsPerAnswer` gems (admin setting in `ApplicationSettings`, default
  `DefaultAiMarkingGemsPerAnswer` = 5; 0 makes it free) of the `AiMarking` plan feature per answer the AI marks, taken through
  `ConsumeQuotaAsync` before the call (the charge is saved on the answer, `AiCharge` and `AiGems`, so a rerun never charges twice
  and a refund gives back exactly what was taken, even after the price changes); no points fallback. Not enough gems left for an
  answer: that answer stays self-marked. A failed answer is refunded through `RefundQuotaAsync`. A plan gets AI marking only when an
  admin adds the feature with a limit (the migration adds the `Features` row only); added to the plan's existing pooled group, it
  spends the same gems as downloads. Why 5 (2026-12-24): the accuracy test measured about 553 tokens, roughly $0.002-0.003, per
  answer; 5 gems is about $0.045 of plan value at ALPHA's rate, and an average paper download is about 35 gems.
- **Shown before it is spent**: the submit box has a "Mark my written answers with AI" switch (on by default) with the price
  (`aiMarking.questions` from the start call, answered ones x `gemsPerAnswer`) and the gems left; the result page's "Mark with AI"
  button shows `markable` x `gemsPerAnswer`, and after marking the result shows `gems` spent and `free` answers.
- **Answer cache** (`ExamAnswerMarkCaches`): every AI mark is kept by question, a hash of the question as marked (text, worked
  answer, mark points, marks: an edit makes a new key, so old marks are never reused) and a hash of the normalised answer (case,
  spaces, HTML set aside). An entry is trusted once two separate AI markings gave the same points (`Confirmations` >= 2); a
  trusted entry marks the next identical answer with no AI call and no charge. Until then the next identical answer still goes to
  the AI, which confirms or replaces it. The cache is still only for subscribers: a free user's answers never reach it.
- **Result** (`GET exams/{id}/result`): an AI-marked answer has `marked_by: "ai"`, `awarded`, `points_met` and `feedback`; the totals
  add `aiMarked`, `marking` and `marks.ai`, and `markedPercent` includes AI marks; `aiMarking` says whether the result was sent
  (`requested`), how many answers are still marking (`pending`, for the page to poll) and what it cost: `used` (answers charged
  to the `AiMarking` quota; a refunded answer no longer counts) and `free` (answers a trusted cache entry marked). The units left
  come from `GET exams/ai-marking`; the page shows "uses up to N AI marks · X left" before and "N used (M free) · X left" after.
- **Score, XP, leaderboard**: unchanged for now. The stored score (`percent`, `ResultScore`) stays the code-marked one, so AI marks
  don't reach XP or the leaderboard yet (open question: count them after the accuracy test or after a month of reports).
- **Refused for no plan or none left**: the `ai-mark` refusal (`noSubscription`/`noQuota`) carries the same offer as a refused
  download (`reason`, `currentSubscriptionId`, `currentPlanId`/`currentPlanTitle`, `upgradeSuggestions` = the plans with AI marking,
  with their prices, `availableBillingIntervals`), from `ISubscriptionQuotaService.GetRefusalAsync`, which builds it the way
  `ConsumeQuotaAsync` does without charging anything. The result page opens those plans (a plan switch when there is a current
  subscription, a purchase otherwise) with a return link to the result and asks `ai-mark` again after the checkout; the answers
  stay self-marked until then, so a refusal changes nothing on the result.
- **Before typing**: `GET exams/{id}/start` and `GET exams/ai-marking` return `aiMarking` (`enabled`, `available`, `left`; `left`
  null when the plan sets no limit).
- Still to come: photo and voice answers, the "this mark looks wrong" report that takes a cached mark out, and the frontend.

## Right-to-left questions (2026-12-24)

Questions in Arabic, Persian or Urdu (also Hebrew) run right to left on the exam pages and in the exports. Nothing is set by
hand: `TextDirection` decides from the text.

- **The rule.** A question is `rtl` when most letters of its question text are in a right-to-left script; formulas (the editor's
  `math-tex` spans, TeX between `\( \)`, `\[ \]` or `$ $`) and tags don't count. A question without letters (an image only)
  goes by its options and worked answer. An English question with one Persian word stays `ltr`.
- **Saved.** Every save (`ExamQuestionWrites.Apply`: admin editor, exam builder, MCP import) writes `ExamQuestions.Direction`.
  Before this change it was always `"ltr"`.
- **Read.** The exam start, result and question data (`direction`) and the export data use `TextDirection.Of(question)`: a
  stored `rtl` stands, otherwise the text decides. So the rows saved before the change, all `ltr`, need no backfill.
- **Exports.** Only a right-to-left question is mirrored; the paper's own labels (Name, Answer Key, Full Answers...) stay in
  English and left to right, and a paper can mix both.
  - Word: the question's tables get `bidiVisual` (number on the right, option 1 rightmost), its paragraphs `bidi` (Word then
    reads "left" alignment as the start, so the text sits right and the marks left) and its right-to-left runs `rtl` with their
    complex-script size and bold (`ExamWordDocumentBuilder.MakeRightToLeft`). Its answer lines keep the empty number column on
    the right. Same for its Full Answers block.
  - Pdf: the question's block, its answer lines and its full answer get `dir="rtl"`; the CSS uses `text-align:end` and
    `margin-inline-start`, which mean the same as before in left-to-right text. The printing servers have no Arabic-script
    font, so the Pdf brings its own: Noto Naskh Arabic, regular and bold (SIL Open Font License, embedded in the service
    assembly, `Application/Service/Fonts/`), added as `@font-face` only when the paper has right-to-left text (also the header
    template, for an Arabic-script title). It covers Arabic, Persian and Urdu letters (Urdu in Naskh style, not Nastaliq).
  - PowerPoint: the shapes the question's content drew move to their mirror position across the slide (number badge right,
    option 1 rightmost) and its paragraphs become right-to-left, right-aligned unless centered. Header and footer stay.
  - A mark-scheme line of a right-to-left question ends with a right-to-left mark before its `[n]`, so a point ending in Latin
    text (a formula, a unit) keeps its marks at the end of the line.
- A left-to-right paper's Word and PowerPoint files are unchanged by this; its Pdf only uses the direction-neutral CSS names.

Since 2026-12-24 the import guide and the exam batch take right-to-left papers too.

## Exam participation (admin, 2026-11-18)

`GET admin/exam-participations` (`ExamAdminService.GetParticipationsAsync`) lists exam attempts (`ExamAttempts`), newest
first: the exam and its title, the participant (our user's name and email, or only gama-api's user id for an attempt
copied from gama-api whose user isn't linked yet), status (0 started, 1 finished), the result as kept (`ResultScore`)
and the seconds taken. Filters: exam, user, status, start date range, and the participant's name, user name or email.
It also answers the totals of all matching attempts: attempts, finished, and distinct participants. Admins only, never
delegable (it shows emails). The admin dashboard's overview counts the same attempts per range and day, with the top 10
exams (`docs/business/admin-dashboard.md`). Attempts are dated by when they started: gama-api's copy keeps no finish time.

## Paid export (2026-09-27)

`GET exams/export` charges for Pdf, Word and PowerPoint (the thumbnail stays free):

- **Price** (`ExamExportPricing`, the one place the rule lives): the exam's question count
  (its `exams/{id}` question ids) x the format's multiplier, rounded up. Multipliers are
  admin settings -- `ExamExportPdfMultiplier`, `ExamExportWordMultiplier`,
  `ExamExportPowerPointMultiplier` in `ApplicationSettings`, defaults 1 / 2 / 2.5, so a
  40-question exam costs 40 / 80 / 100. They're nullable: an admin settings save that omits
  them keeps the stored values, and never-set means the default.
- **Charge**: `GameService.SpendPointsAsync` with `ContentType.Exam`, i.e. the `ExamDownload`
  subscription feature (alone or in a feature group), quota only (until 2026-12-17 quota first, then points) -- the same
  path as `POST downloads`. No content-owner commission: the export is our own generated
  product, priced by size, not the author's price.
- **Free for admins** (2026-12-24): an admin, or a user an admin gave the `FreeExamExport` system claim
  (user management, permissions; the change takes the step-up code like any claim change), is never charged
  and no purchase row is written; `export/prices` shows them every format as purchased.
- **Once per user + exam + format**: exporting the same exam in the same format again is free.
  Since 2026-09-27 this goes through the generic pay-once mechanism (see "Pay-once content"
  below): a `ContentPurchase` with `ContentType = ExamExport`, `ContentId` = the exam,
  `Variant` = the format. The charge happens before the (slow) generation and is refunded if
  generation fails; the purchase row is written only once the file exists. Two concurrent
  first exports can both be charged -- the unique index rejects the second purchase row and
  that request refunds its own charge.
- **Responses**: the file with `X-Export-Points` / `X-Export-Paid-By` /
  `X-Export-Already-Purchased` headers (CORS-exposed with `Content-Disposition`), or, when the
  charge is refused, the `POST downloads` JSON shape (`reason`, current plan, upgrade
  suggestions), so the frontend's insufficient-balance/upgrade handling is shared.
- **Prices up front**: `GET exams/export/prices?id=` returns each format's price and whether the
  caller already bought it, from one `exams/{id}` call (no questions loaded). Open to guests
  (2026-10-14): the exam page loads it for every visitor, and the 401 it used to return opened the
  login dialog on page load. `[AllowAnonymous]` skips the token scheme, so the action authenticates it
  itself (`HttpContext.AuthenticateAsync(TokenAuthenticationScheme)`): a valid token gets that user's
  purchases, no token or an expired one gets the prices with nothing purchased.

## Pay-once content (`ContentPurchases`, 2026-09-27)

Anything a user pays for once and then owns is one row in `ContentPurchases`
(`ContentPurchase`): `UserId`, `ContentType` (`PurchasableContentType`), `ContentId`,
`Variant` (a form of the content, e.g. an exam export's format; empty when it has one form),
`Points`, `PaidBy`, `CreationDate`, unique on (`UserId`, `ContentType`, `ContentId`,
`Variant`). It replaced the exam-only `ExamExportPurchases` (migration
`GeneralizeContentPurchases`, which keeps the existing rows) so a new kind of paid content --
e.g. a premium `Post` -- is a new `PurchasableContentType` member and a caller of
`IContentPurchaseService`, not a new table.

`IContentPurchaseService` holds the mechanics; each caller keeps its own pricing rule and
passes the price in:
1. `ChargeAsync` -- free (nothing charged) if the price is 0 or the user already owns it;
   otherwise `GameService.SpendPointsAsync` with the caller's spend `ContentType` (which picks
   the subscription feature, e.g. `Exam` -> `ExamDownload`): the plan's quota only (until 2026-12-17 quota first, then
   points; points are leaderboard XP now). A refused charge returns why, plus the current plan and upgrade suggestions.
2. The caller delivers the content, then `CompletePurchaseAsync` records it -- or `RefundAsync`
   if delivery failed. A concurrent duplicate purchase fails its insert on the unique index and
   refunds its own charge.

`GetPurchasedVariantsAsync` lists what a user owns of one piece of content (the exam export's
prices endpoint uses it for `purchased`).

Past paper files bought on gama-api are copied in as `PurchasableContentType.PastPaper` rows paid by `SpendSource.GamaApi`
(2026-11-15, see `docs/business/past-papers.md`, "Purchases made on gama-api"); nothing reads them until past papers move
off the proxy.

Premium practice-game themes are `PurchasableContentType.PracticeTheme` rows (`ContentId` = the theme's fixed id, empty
`Variant`), charged with spend `ContentType.PracticeTheme` (feature `PracticeTheme`, quota only since 2026-12-17); see
`docs/business/practice-game.md`, "Themes".

## Paid exam analysis (2026-10-25)

`POST exams/{id}/analysis` (on `ExamsController`, next to the export) generates a one-time AI analysis for the authenticated student's completed exam. The
client sends only the exam id, in the route (no body). Everything the prompt holds comes from gama-api's own `exams/result/{id}` for the
caller (forwarded gama-api token, `IExamSource.GetExamResultDetailAsync`): the score, each question with its
options, correct answer, the student's answer, lesson and topics, the time allowed and taken, the rank when
gama-api has one, and the student's first name (the only personal detail sent to the AI provider; last name, school and
region are not). The result doesn't say whether the exam uses negative marking, so the prompt asks for advice on
unanswered questions from the unanswered count and time used instead. The prompt text is the one product specified for
this feature, with "Gamma" corrected to Gamatrain. The client can't send question text or answers, so it can't put its own text into the prompt or
get an analysis of answers it didn't give. A result that can't be read, or has no questions, is refused before
charging. gama-api quirks the mapping handles: numbers come as text, an unanswered question is `""`, "no image" is
`"0"`, `rank` can be `[]` or hold no positions, the time taken is `submit_time` in seconds (65535 is its cap, read as
unknown) while `submit_time_seconds` is the same time written out in Persian.

The results page loads `GET exams/{id}/result` instead of gama-api's `exams/result/{id}`: the backend returns gama-api's
data unchanged (the same way `GET exams/{id}` serves the exam page) with `analysis` attached, the saved text, or the
price and whether it's already paid for. So a student who comes back sees their analysis without asking again, and
`POST` is only for getting a new one. The `GET` never charges, and if the analysis part can't be read it is left
out rather than failing the page.

The instructions the AI gets (product's prompt) are `src/Application/Service/ExamAnalysisPrompt.md`, an embedded
resource like the support handbook; the exam data goes in the user prompt (`ExamAnalysisService.BuildUserPrompt`).

The pay-once flow is: check an existing `ExamAnalysis` -> validate the exam result -> `ChargeAsync` ->
`IAiService.CompleteAsync` -> `CompletePurchaseAsync` -> save the generated, plain-text analysis. AI failure is
refunded. If purchase completion throws, no analysis row is stored and the charge is refunded. If analysis persistence fails
after purchase completion, the recorded purchase makes the retry free, so the result can be regenerated without
another debit.
There is no client-write/PUT endpoint.

Analysis usage is separate from exam exports: `ContentType.ExamAnalysis` maps to the `ExamAnalysis` feature code
and `AnalyzeExam` transaction type. Plans can therefore configure an independent analysis quota; generating an
analysis neither consumes `ExamDownload` quota nor appears in transaction history as `DownloadExam`.
The points price is read from `ApplicationSettingsDto.ExamAnalysisPoints`, is editable by admins, and defaults to
`ApplicationSettingsDto.DefaultExamAnalysisPoints` when it has not been configured.

## Exam import through the MCP connector (2026-10-08)

A teacher turns a past paper (PDF or Word) and its mark scheme into questions and a draft exam on
gama-api by talking to an AI assistant (ChatGPT, Claude, Codex...) connected to this API's MCP server
at `/mcp`. They can also start from a paper already on gamatrain (see "From a paper on
gamatrain" below). It replaced the separate Python service `gamatrain-exam-tools`. Sign-in: see
`docs/api/authentication.md`, "MCP connector (OAuth)"; tools and endpoints: `docs/api/endpoints.md`.

**Who does what.** The AI reads the paper and the mark scheme (it converts a Word file itself),
extracts the questions and answers, and cuts the figures out of the pages. **This backend never reads
or converts the paper**: it checks what the AI hands over against gama-api's rules and saves it
straight into a draft exam on gama-api, within the tool call. The AI's instructions (how the conversation
runs, its own steps and the extraction rules) are served by the `get_import_guide` tool from
`Presentation/Mcp/ExamImportGuide.md`.

**Guided prompts ("gamatrain exams", 2026-10-10).** The connector runs the conversation, the same way in
ChatGPT, Claude (web), Codex and Claude Code. The user types **gamatrain exams** (in Claude Code also the MCP
prompt `exams`, a slash command), the AI calls `open_exams`, and every flow tool's answer ends with the next
step: an `ask` (a question, its options in order and at most one typed field, each option with what picking it
does: a tool call with its arguments, the AI's own work, or a follow-up question) or a `next` alone (the AI's
own work: reading the paper, saving the questions, fixing one). The AI shows an ask word for word, with its own
picker when it has one (Claude Code's selectable prompt) or as a numbered list, and never makes up options;
the steps and their wording live in one place, `Presentation/Mcp/ExamImportFlow.cs`. The flow:
- **Home** (`open_exams`): continue my draft (only when there is one) / new exam from my own file / new exam
  from the Gamatrain directory / my exams / sign out. Every path starts and ends there.
- **Gamatrain directory** (`search_papers`): a field for a paper ID or words of its title, or the latest
  papers (`list_recent_papers`), then the papers to pick one, 15 a page. A number opens that paper directly
  (as `load_paper` does; it is searched like words when gama-api has no paper with that id, `noResult`: decided
  in `IExamImportService.SearchPapersAsync`, which answers either the paper or the matches). Words go to gamatrain's own paper search
  (`GET search?type=test&is_paper=1&directory=1`, the directory's confirmed papers): it matches one piece of
  the title, so it gets the longest word that isn't a word of a paper type (gama-api's `exam_type` titles:
  Paper 1..6, Topical..., a paper's classification, not in its title; a query of paper-type words only is
  refused as too broad, `searchTooBroad`, and the field asked again) (and a year as `edu_year`: the last number from 1990 to 2100, as a
  syllabus code such as 2058 comes first, and only when another word is left for the title; when nothing is found
  with it, it is searched again without the year, as it may be a syllabus code), up to 300 papers newest first, and every
  word is then matched here against the title, classification, session and year, in any order (a number
  exactly, another word as a prefix): `9709 paper 1 2024` finds `Mathematics 9709/12` of May/June 2024, a
  Paper 1, also when its title has no year.
- **My own file**: attach the question paper and the mark scheme, then continue (with or without a mark
  scheme); the AI reads the cover, finds the ids and the past paper.
- **Exam details** (`set_exam_details`, `confirmed=false`): the card with every detail filled in, then create
  the draft (`confirmed=true`) or change a detail: board, grade, subject, or paper/session/year/duration. A
  changed detail is left out (with the ones under it), and the connector asks for it from gama-api's list.
- The AI reads the paper and saves the questions (progress lines only), then calls **`open_review`**.
- **Review** (`open_review(examId, flagged)`): how the draft stands (`36 saved · 3 need a look · 1 not saved`),
  then one question that needs a decision at a time: fix it (the AI) / keep it / drop it / let the AI write
  the missing answers (only when some lack one) / go to preview. Nothing is kept here between calls, so the AI
  passes back the `save_questions` rows that weren't simply saved: the rest of the list goes once on the ask
  (`remaining`), and each option's `next` refers to it as `<remaining>`, so an answer carries each row once
  (before, every option embedded the whole list, three to four copies per answer). Questions whose only flag is an AI-written answer (expected without a mark scheme) are
  counted, not asked about one by one; their count goes on to the next step as `aiAnswers` (without their
  rows), so every screen of the review, the last included, still shows it.
- **Preview** (`show_preview`): publish (asks once more) / change a question (its number in the preview,
  then text, options or figure; the AI changes it) / save and close (it stays a draft) / discard (asks once
  more). **Publish**: yes, then the exam's link, import another paper or finish.
- **My exams** (`list_my_exams`): drafts, published or all, 20 a page, then one exam: open it on gamatrain,
  and for a draft preview, continue or discard it. `GET exams` lists a teacher's own exams of every status
  (it filters by status for gama-api's staff only, so the list is filtered here too); staff would get
  everyone's, so the caller's gama-api id (the JWT's `user_id`, `GetLegacyJwtUserIdAsync`) is always sent
  as `uid`, and a token without a readable `user_id` gets no list (`signInExpired`) rather than everyone's. A draft is status 6; published is 7 (published by its owner), 1 (confirmed) or 5 (a copy); the service
  gives the status in words (`state`: `draft`, `published` or `notPublished`), so only `ExamImportService`
  knows gama-api's numbers.
- **Sign out** (`sign_out`): see `docs/api/authentication.md`, "MCP connector (OAuth)": this connection's
  access token is refused from then on and its gama-api session ends; the draft stays.
Publishing, discarding and signing out ask once more (their tools ask when called without `confirmed`), and
the draft is only created from the details card's option. **`confirmed=true` is the assistant's word, not a
confirmation the server can see the user give**: the assistant sends it, so text inside a paper the assistant reads
(a prompt injection) could make it publish, discard or sign out without asking. It is still a guard against an
assistant acting on its own (before 2026-10-10 nothing asked); the actions are limited to the caller's own draft
and connection, and a published exam is never deleted.

Code: `Presentation/Mcp`, the MCP presentation layer (its own project next to the REST API, wired by
`AddGamaMcp`/`MapGamaMcp`): `ExamImportTools.cs` (the tools, thin; their public input schema is the ViewModels in
`Presentation/ViewModel/ExamImport`, mapped to the service's DTOs like a controller does, so a DTO change never
changes what the AI clients see), `ExamImportFlow.cs` (the steps and their wording), the widget, the OAuth
`McpController` and its pages. Then `IExamImportService`/
`ExamImportService` (the import), `ExamImportRules` (checks, and what a question is saved with),
`ExamImportText` (markup to HTML), and the exam-builder methods of `IExamSource`/`IPastPaperSource` (typed request DTOs in
`Core/Data/Dto/ExamImport`, each with the caller's `UserId`), implemented by `NativeExamSource.Builder.cs` and
`NativePastPaperSource.Mcp.cs` (see `docs/business/exams-migration.md`, "Native exam building"). The words the service
and the flow share are constants on the DTOs, never re-typed: a question's save status and the issue codes the
review reads (`ExamImportReportDto`), an exam's state and the sessions (`ExamImportDraftDto`).

**Nothing is stored besides the exam itself (since 2026-10-09).** The draft exam (status 6, on gama-api or, once the
MCP's routes are `Native`, in `Exams`) *is* the import: its details, its question list and the questions themselves.
There is no import table, no stored token, no background job and no cleanup job; every tool works with the caller's
token from the MCP access token, inside the call. (The first version kept the import in `ExamImports`/`ExamImportFigures` and uploaded it in
a Hangfire job paced to gama-api's rate limits; the review of the MCP PR replaced that, because a second
copy of the draft had to be kept in sync with gama-api and gama-api's limits are handled on its side.)

**The draft** (`set_exam_details`, `examId`). Every tool after it takes the draft's `examId` and first
reads the exam (`GET exams/{id}`): it must be the caller's (`owner`) and still a draft (status 6), so a
published exam, or someone else's, is never changed or deleted. The id is passed explicitly rather than
taken from `exams/current`, because gama-api's staff can have several drafts and `exams/current` returns
one of them. Home (`open_exams`) offers the caller's `exams/current` draft, to continue it; staff find their
other drafts in My exams.

**Exam details** (`set_exam_details`): all of them in every call (board, grade, course when the board has
courses, subject, paper and duration are required; component, session, year, title, level, negative
marking and past paper are optional), so a changed board, grade or course can never keep a subject from
before: every id is checked under its parent against gama-api's `types/list` (board = `section`, grade =
`base`, `course`, subject = `lesson`, paper = `exam_type`). Without `examId` it creates the draft
(`POST exams`); with it, it changes that draft (`PUT exams/{id}`), sending the optional fields left out as `0`,
because gama-api's edit keeps a field it isn't sent. Once the draft has questions, its board, grade, course and
subject can't change (`draftHasQuestions`): the questions were saved with them, and would be left mismatched. It returns the draft and the subject's
topics (`topic`); when there are any, every question needs one of them. The default title (since 2026-11-11) is
"subject component session year Online Exam", the session's months in short (Feb Mar, May Jun, Oct Nov, since 2026-11-11 too), e.g. "Biology 5090-11 Oct Nov 2025 Online Exam" (the subject's own code in brackets, as in gama-api's "Physics (5054)", is dropped when there is a component; the paper
instead of the component when there is none; before that, "Biology 5090/11 — October/November 2025"); the guide tells the
AI to leave `title` out unless the user asks for another. Right-to-left papers (Urdu, Arabic, Persian, Hebrew and the
like) were refused by the guide until 2026-12-24; since then they are imported like any other, the text copied in its own
script (the direction is worked out from it). The guide also says how to fill `marks`, `markPoints` (the mark scheme's own
points, left out when there is no mark scheme) and `notMarkedOnline` (draw/plot questions). `find_past_papers` finds the matching past paper (`tests`) so the exam can
be linked to it (`paperID`, which gama-api applies when the draft is created), 15 a page (`page`), and since
2026-10-10 optionally of one paper type (`paperId`): a paper's classification is gama-api's `test_type` (a
board's list), a separate list from the exam's `exam_type` with the same titles (Paper 1..6), so the paper type
is turned into the board's classification with the same title, as `load_paper` does the other way, and sent as
`test_type`. For a teacher, gama-api's `GET tests` lists only the teacher's own papers. The guide has the AI
always look for the paper of a file the user hands over (the details card shows the link); it also
reads the duration from the cover or estimates it, without asking. gama-api allows a teacher
one unpublished draft: creating a second answers the current one (`existingDraft`), asked as continue it
(`open_review`) or discard it and create this one. Since 2026-10-10 `set_exam_details` first checks the details
without saving (`confirmed=false`, the details card) and creates the draft only from the card's option
(`confirmed=true`), for a file from the user and a paper from the directory alike. A required detail (board,
grade, course, subject, paper, duration) that is left out or not valid under its parent answers `pick` (the
detail) with gama-api's choices for it (`options`; none for the duration, which is typed), which the connector asks
the user to pick from. Both are a typed answer (`ExamImportDetailsResultDto`: `Details`, or `Pick` + `Options`, or
`ExistingDraft`), not a failure carrying its data in the error.

**From a paper on gamatrain (2026-10-08; every user since 2026-10-14).** Anyone signed in to the connector can
skip handing over files, from Home's "New exam from the Gamatrain directory". Until 2026-10-14 only staff (gama-api
admins and sub-admins, by the JWT group) had it and the tools answered `code: staffOnly` to anyone else; that gate is
gone, and the priced-file rule below is what keeps a teacher from getting a paid file for free:
- `search_papers`: a paper ID or words of its title (see "Guided prompts" above).
- `list_recent_papers`: the latest papers in the directory, newest session first, 15 a page, to pick one, with
  "Show more" while a page is full (`GET search?type=test&is_paper=1&directory=1` without a title: every confirmed
  past paper, for every user). Until 2026-10-14 it used `GET tests`, which gama-api answers with only a teacher's own
  papers, so a teacher saw a handful of papers and never a "Show more".
- `load_paper` (read-only): one paper (`GET tests/{id}`) with its exam details for `set_exam_details`:
  board, grade, course, subject, year, session, the paper's id (`pastPaperId`) and the paper type, matched
  by title from the paper's classification (`test_type`, e.g. Paper 2) to an `exam_type`. The AI adds the
  duration and the component code from the cover, and the details card shows them already filled in. A paper
  that already has an online exam is asked about first.
- Each file (question paper PDF and Word, mark scheme, extra files such as inserts) gets gama-api's own
  temporary download link (`GET tests/download/{id}/{type}[/{extraId}]`, about an hour; one call a
  second per address, so 1.2 s apart, and `gone` is retried). The AI reads every file: with a shell it
  downloads them, otherwise it opens the links or asks the user to attach them. Nothing is downloaded
  or read here.
- A file gets a link only when gama-api gives it to the caller for free: they own the paper or manage
  it (the detail's `owner`/`admin`), or it has no price or is already paid. For anyone else the download
  call is a purchase (see `content-delivery.md`), and gama-api lets it through from this API's address as
  one this API already charged for. Known gap: a sub-admin with gama-api's `tests_detail` permission but
  not `tests_download_*` counts as managing the paper.

**Figures** (`add_figure`): PNG or JPEG only (gama-api's question images), at most 5 MB. Each image is
uploaded at once and the AI gets its file key for a question's `figure`, `optionFigures` (A–D) or `answerFigure`: on
gama-api (`POST upload`), which moves an upload into the question it is saved with, so a key works for one question and
an image two questions use is uploaded twice; natively the key is the image's file id in the `ExamImage` container. A figure left out when a
question is changed keeps its image (gama-api's edit). The image comes as a file attached in ChatGPT, a
public link or base64, or through a signed upload link (`get_figure_upload_link`, 2 hours, multipart
`file`, e.g. `curl` from Claude Code); the link carries the caller's bearer token, protected with Data
Protection, so it can only upload images for them, and stops working when that connection signs out (`sign_out`,
the same deny-list as the access token). A link is downloaded by the service through `IWebDownloadProvider`, only
from a public address, checked on the address actually connected to, so it can't reach this server's network (see
`docs/architecture/cross-cutting-concerns.md`, "Outbound HTTP to user-given links"). The AI prepares each
image itself by the guide's figure rules (2026-10-10): the question statement is only in the question
text, never also in the image, while the figure's own text (labels, annotations, key, caption) stays only in
the image (2026-10-15), watermarks are removed, and every figure of a paper has one scale (5 px per mm of
paper, at most 900 × 1200 px, labels at least 12 px tall); this backend doesn't resize or check them.
Option images (`optionFigures`) are only for options that are drawings, graphs or photos. A multiple-choice
question whose options are the rows of a table (rows A–D, columns such as X/Y/Z) keeps the whole table in the
question's figure, under its diagram, with the options `Row A`–`Row D` (since 2026-11-09). Before that the guide
had no rule for it, and the AI drew each row with its column headers as an option picture (exam 2481, Q7, from
paper 45768): four 900 px wide pictures of words, unreadable when the export puts them side by side. Since 2026-11-10 the crop
must hold the whole figure or table with everything needed to read it (labels, titles, axis titles, keys,
caption, a table's header row, row labels and every row and column): the AI finds the figure's full extent,
pads it by about 3 mm and checks the four edges before uploading. Before that the rule said "crop tightly to
the drawing", and labels or table rows just outside the drawn lines were cut off.
Since 2026-11-11 (rules first written for the unattended exam batch, moved into the guide so every client follows them):
nothing from a neighbouring question may be in a crop; every option drawing (A–D) a figure holds must be whole; stray
text may be painted over but never part of the figure or to hide a cut through it; separate option pictures each go
whole into `optionFigures`, without the printed option letter (Gamatrain numbers the options itself), and never also in the question's figure (which then holds only the stem's own diagram, if it has one), while choices that share one picture (one diagram marked A–D) keep the whole visual in the
question's figure with the letters as options; watermarks are tried, in order, as a PDF object, by colour, then by
cropping or painting, and a faint trace that hides nothing is acceptable; and the AI checks every stored image against
its question on the page before showing the preview. Found in exam 2505 Q5, where a crop cut through diagrams C and D,
painted the cut over and took in rows of Q4's table.
Since 2026-11-12: separate graphs or drawings that share one key are still option pictures (the key goes under each
one), and "choices that share one picture" means only one drawing whose parts are marked A–D; `save_questions` flags
for review (`lettersOnlyOptions`) every choice question saved with the letters as options (`A`–`D`, `(A)`, `A.`, `Graph A`...)
and a figure, and its message tells the AI to remove the question and save it again without its id when the choices
are separate pictures, because gama-api keeps a question's image when it is saved again without one. The guide also
says a figure sits below the line that introduces it, a crop showing question text, a number or option letters is in
the wrong place, and a table of data the question needs is its figure. Found in exam 2517 (Q18: four separate graphs
with one key saved as one picture with letter options; Q15: the crop held the end of Q14 instead of the energy diagram)
and exam 2518 (Q29: the end of Q28 instead of the receivables table, the only place the closing balance appeared), and
exam 2514 (Q32: the whole of Q32 and Q33 cut as one image, with `Graph A`–`Graph D` as the options), a shortened
paraphrase as its text that dropped "an axis through P", and a batch self-check that passed it by comparing the
stored image with its own crop). From that case the guide also says: copy the question text exactly as printed, never
shortened or reworded; a printed option letter that overlaps an option graph is painted out; and the figure and text
check before the preview compares with the page, not with the AI's own crop file.

**Questions** (`save_questions(examId, questions)`, at most 40 a call, in order). The checks mirror
gama-api's `Examtest_lib::checkRequiredFields`: `fourchoice` needs 4 options (or 4 option images),
`twochoice`/`tf` 2 (`tf` defaults to True/False), and a correct letter; `descriptive`, `shortanswer` and
`blank` need an answer (text or image). Since 2026-10-10 the guide also has the AI write a worked solution
(`answer`, gama-api's `answer_full`) for every question, multiple choice included, and solve the question
itself where the mark scheme has none or there is no mark scheme (`answerSource: ai`, flagged for review),
instead of asking the user first. Each question gets a status:
- **blocked**: can't be saved as it is (no answer, no correct letter, a missing topic...): not sent;
- **review**: saved, but a human should look (an AI-written answer, a review note, a figure the text
  mentions but isn't attached, duplicate options, options that are only the letters with a figure, very long text);
- **saved**; **skipped** (`skip: true`, not sent); **removed** (`skip: true` with an id: taken off the
  draft); **failed** (gama-api refused it; its message is in `error`).
A question without `id` is created (`POST examTests`) and added to the draft; with an `id` it is changed
(`PUT examTests/{id}`). The form matches the test-maker's (`create-test-form.vue` in the frontend): `topic` is
always sent, empty when the subject has no topics, and `testingAnswers=0` too. Without them (found 2026-10-14)
gama-api answered `status: 1` with `id: 0` and saved nothing, a question with a figure failed with `Required
fields not found ... id`, and the `0` ids were put on the draft as questions. A created question whose id isn't
above 0 is now `failed`, with gama-api's answer in `error`. Only a question on the draft can be changed or removed, so an id can't reach
someone else's question. The new questions are added to the draft (`PUT exams/tests/{id}` with `tests[]`,
which replaces the whole list) by reading the list and writing it back under a lock per draft
(`ICacheProvider.LockAsync`, Redis, so across instances too): without it two saves at once each wrote the list
they had read and one batch was lost. If adding them fails (or the draft stays busy for 20 s, `draftBusy`), the
questions just created are deleted and the batch can be saved again. Taking a question off the draft uses the
same lock. (An edit in gamatrain's own exam builder at the same moment is not covered: it replaces the list too.) The text markup (paragraphs, `**bold**`, `__underline__`) becomes the HTML subset gama-api
keeps (`p b u br`); TeX stays as it is for MathJax. A power written with a bare caret outside TeX (`m s^-1`,
`10^12`, `x^(2)`, `s^{-1}`) becomes inline TeX (`m s\(^{-1}\)`), since gama-api strips `sup` and the caret was
otherwise shown and exported as typed (seen in exam 2293's options, 2026-10-09; `ExamImportTextTests`); the guide also
asks for TeX in options and answers. A dollar sign for money is escaped to `\$`, which MathJax (the site's 2.7 with
`processEscapes`, and the export's 3) shows as a plain "$": a "$" before a digit counts as money when no "$" follows it,
or when the next "$" comes after a space and before a digit (the gap between two amounts, never the end of a formula),
or when the text up to the next "$" holds a sentence break (". " then a capital) and no TeX (`{` or `\`), since a formula
never spans two sentences ("= $20. Mark-up is ... cost: $\frac{20}{40}$", exam 2522's explanations).
Before this, two amounts in one paragraph were read as one formula: in the Accounting exam 2528 (2026-11-13) 10 of 35
questions had sentences in italics with the spaces and the dollar signs gone. Inside TeX, `\degree`/`\textdegree`,
which MathJax doesn't know (exam 2527's Q21 showed `$40\degree$`), become `^{\circ}`; the guide asks for `^{\circ}` and
`\text{..}` instead of LaTeX-only commands. The export's own "$" counting (`HeadlessBrowserRenderProvider`, the
"ms$^{-1}$" fix) skips an escaped `\$` for the same reason. Each question's `resource` is the board, the exam
title and its number (e.g. `Cambridge Mathematics 9709/12 — May/June 2024, Q3(b)`).

`remove_question` (and `skip` with an id) takes a question off the draft, and deletes it only when the
caller made it and it isn't reviewed into the question bank yet (`owner`, status 0): a question taken from
the bank stays there.

**Preview** (`show_preview(examId)`): the draft's questions as gama-api stores them (`examTests?exam_id=`,
in exam order), in ChatGPT as a card in the chat (an MCP Apps widget, `Mcp/ExamImportWidget.html`; its
images load from gama-api's origin), and everywhere as the exam builder's full-screen preview
(`Mcp:ExamPreviewUrl`, `test-maker/edit/{id}?preview=true`, since 2026-10-14; it has Publish and Continue editing
buttons and needs the teacher signed in to gamatrain.com, or it redirects to the home page). The link is in the
preview question itself, so the user always gets it, not only when the card isn't shown. `list_my_exams`'s
"Open on Gamatrain" for a draft still opens the builder (`Mcp:ExamDraftUrl`, `test-maker/edit/{id}`).

**Publish** (`publish_exam(examId, confirmed)`): `PUT exams/publish/{id}`; gamatrain needs at least 1
question. **Discard** (`discard_draft(examId, confirmed)`): deletes the draft (`DELETE exams/{id}`) and, by
default, the questions on it the caller made that aren't in the question bank yet. A published exam is
not a draft, so it is never deleted here.

**gama-api's rate limits** (one new question per user every 20 s, one new exam every 60 s) are handled on
gama-api's side for this connector: nothing here waits for them. Until gama-api lets these calls through,
`save_questions` reports the questions after the first of a batch as `failed` (`rateLimit-addnew`).

Tests (`src/Test/ExamImport`, no database needed): the directory search's words, title word and year
(`ExamImportSearchTests`), the review and choice asks (`ExamImportFlowTests`), the sign-out deny-list
(`McpSignOutTests`) and the text markup (`ExamImportTextTests`); run them with
`dotnet test --filter FullyQualifiedName~GamaEdtech.Test.ExamImport`.

Limits to know: the connector has been run end to end only against a local stand-in for gama-api that
follows its envelope; a real create/publish on core.gamatrain.com still needs a teacher account and a
sub-admin account to test.


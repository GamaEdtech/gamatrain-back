# Exams: moving them off gama-api

Exams (gama-api's `azmoons`, "آزمون"), their question bank (`azmoon_tests`), the attempts (`azmoon_data`) and the
answers (`azmoon_results`) are served, taken and edited from this backend's own tables, copied from gama-api before it
shut down, the same way as the past papers and tutorials (`docs/business/past-papers.md`, `docs/business/tutorials.md`).
The copy and the switch were removed on 2026-12-01 (see `docs/architecture/legacy-migration.md`); the sections below
keep the decisions and rules of the move.

## Decisions (2026-11-17)

- **Reads first, writes last.** The content team keeps creating questions and generating exams on gama-api for about ten
  days; a write here meanwhile could take an id gama-api hands out next. So the copy **repeats** (every 15 minutes) while
  the website's reads move to it, and every write stays on gama-api until one last full copy, then `WriteRoutes:Exams`
  goes `Native`.
- **Admin**: this backend's admin gets the full exam and question management (including writes and deletes), refused
  (`notNative`) until the write switch, like the tutorials'. gama-api has no admin endpoints to pass them to, so the content
  team keeps using gama-api's panel until then.
- **User side**: a teacher's or student's exam building (the test maker) goes through this backend, which passes the writes
  to gama-api (`IExamSource`, `Legacy`) until the switch, so gama-api keeps handing out the ids.
- **Results move early** (decided 2026-11-17): only creating questions and generating exams stay on gama-api; attempts and
  results get their own write switch, so the exam page's per-user state is exact and new attempts get ids above gama-api's.
- **Practice limit**: gama-api's free-question paywall is not reproduced for now: native answers are never locked.
- **Jalali dates** (`*_jalali`, gama-api's Persian month titles) mean nothing on this site and are not sent.
- **Files**: question and answer images (gama-api's `uploads/azmoonImages`, ~31,000 files) go to the public `ExamImage`
  container with their names, copied again before the switch for the images added meanwhile. An exam's own files
  (`uploads/azmoon/original` and `pdf`) are **not** copied: the export generates an exam's PDF (and Word/PowerPoint) on
  request (`GET exams/export`), so `FilePdf`/`FileOriginal` are kept as history only.

## Steps

| Step | What | State |
|---|---|---|
| 1 | Tables `Exams`, `ExamQuestions`, `ExamAttempts`, `ExamAnswerSheets`, filled from gama-api; the files copied | done |
| 2 | The website's exam reads from these tables (`NativeExamSource`): the exam page, a question's page, a random practice question, the search's exam tab and counts; the export | live |
| 3 | Results here: start/submit and grading, the result page, a user's results, an exam's participants | live |
| 4 | Admin exam and question management (`ExamAdminService`, `admin/exams`, `admin/examquestions`) | live |
| 5 | Exam building for the MCP and the exam builder API (`NativeExamSource.Builder.cs`) | live |

## What gama-api has (2026-11)

- **`azmoons`** (1,946 exams, 1,610 published): owner, board/grade/course/subject and topics (type ids), `type` (1 an
  online exam), `azmoon_type` (the exam type, a type id), the title, `tests` (the question ids in order, comma-separated),
  `tests_num`, `azmoon_time` (minutes), `code` (a short code), `file_original`/`file_pdf`, the thumbnail path, status,
  views, downloads, `metadata` (JSON, e.g. the paper it was built from), `bit_delete`, `subdate`/`up_date`.
- **`azmoon_tests`** (~75,900 questions, 53,640 confirmed): the question and four answers as HTML with their image files,
  the worked answer, `true_answer` (1-4), topics, level, status, usage counts, `up_date`.
- **`azmoon_data`** (1,796 attempts by 446 users): made at start (`status` 0), finished at submit (`status` 1, the score
  percent in `result_score`, the time in `submit_time`).
- **`azmoon_results`** (1,173): an attempt's answers, `tests` = "question:choice,...", linked by `start_id`.
- Not copied: `azmoon_tests_trueanswer_log` (answer-key history), `azmoon_packages` (old per-subject bundles), and
  `azmoon_insights`, `azmoon_results_enhanced`, `azmoon_tests_videos`, `azmoon_test_translations`, `azmoon_users_packages`
  (empty).

## The copy (`ImportExams`, removed)

The copy ran every 15 minutes while the content team still worked on gama-api, and was removed on 2026-12-01 with the
rest of gama-api's code. What it did, for the record:

- **Exams and questions**: every row's id and change date (`up_date`, else `subdate`) is read, then only the new rows and
  those whose change date differs from the copy's are read in full, by id. gama-api stamps an edit from its site, but not
  everything: its admin panel confirms, hides or deletes an exam (`status`, `bit_delete`) and reviews a question (`status`)
  without a new date, and it raises an exam's participant count the same way. Those columns are read with the dates and
  compared to the copy's on every run, and a row where they differ is read in full too. Until 2026-11-21 only the count was
  compared, so an exam confirmed in the panel after its first copy (the exam batch publishes, the copy runs, the sub-admin
  confirms minutes later) stayed in the copy as status 7 and was missing from the website's exam list. The participant
  count is compared only while results are taken on gama-api; once they are taken here, the count is ours and an exam
  copied again keeps it.
- **Attempts and answer sheets** have no change date and are small, so they are read in full each run and only the rows
  that differ are written.
- Rows gama-api no longer has are removed here too; ids are gama-api's (`DatabaseGenerated.None`), so links keep working
  and new rows made here after the switch continue above them.
- Owners and users are linked by `CoreId` (the copy is the only place that reads it), the gama-api ids kept beside them.
- A test server copied a sample (the sandbox: the newest 200 exams, the questions they use, their attempts and answers);
  production copied everything.


## Native reads (`NativeExamSource`, step 2)

`IExamSource`'s implementation answers the website's reads from these tables, in gama-api's shapes:

- **The exam page** (`GET exams/{id}`, `GetExamDetailsAsync`): published (status 1, 5 or 7) and not deleted, or the
  caller's own. The caller's own fields come from the signed-in user here (`ExamInformationRequestDto.UserId`; a source
  never reads the request): `examUserData` is their latest attempt (`id`, `status`), `owner`. gama-api's participation
  window: no dates is open any time (`freetime`); with dates it opens at the start and closes at the end, and a day after
  the end it is open again without dates. `price` is gama-api's: taking it is free up to 500 questions (then half a unit
  each), the PDF a unit per question, rounded to ten. The metadata's keys (the paper it was built from) are merged in.
  A view is counted per fetch that isn't the owner's. `fileSize` is 0 (unused).
  The topics are decoded as gama-api's `topicsDecoder` sends them (as on a tutorial's page); a missing `edu_month` is
  `"0"`. An exam whose gama-api owner has no account here shows the past papers' fallback author
  (`Migration:PastPapers:FallbackOwnerUserId`), on the page and in the lists, so it always has an author.
- **A question's page** (`GET Search/examTests/{code}`, cached; also by id): confirmed questions only; the `@@title@@`
  is taken out of the question as gama-api does; images from the `ExamImage` container; `paywall` never locked;
  `full=true` adds the topic's first tutorial.
- **A random practice question** (`GET Search/examTests/random?lesson=&topic=`, never cached): a confirmed four-choice
  question of the topic, else of the subject.
- **The search's exam tab** (`Search?type=azmoon`, also `exam`/`exams`) and every `exams`/`azmoon` count: published exams
  with gama-api's filters (`section`, `base`, `course`, `lesson`, `topic` with linked topics, imported topics for a board,
  grade or subject, `title`, `exam_type`, `examOpen`, `level`, `date_status`, `test_id`), sorted as gama-api's English
  search always does: year and month, then the latest change.
- **The export and the exam page's samples** (`GetExamInformationAsync`, `GetExamQuestionCountAsync`,
  `GetExamSampleTestsAsync`): the questions in exam order with their correct option and images. The samples take every
  question of the exam, whatever its status, in one query (gama-api's anonymous `examTests/{id}` gives only confirmed ones).
- The exam builder's calls (the MCP) are native too since 2026-11-23: see "Native exam building" below.

## Native results (step 3)

Taking an exam and its results are in the same `NativeExamSource`, as gama-api's `Exam_lib` did them.

- **Start** (`GET exams/{id}/start`, a write): a published, open exam (gama-api's `isParticipable`: not deleted, public,
  started, not over); the caller's unfinished attempt is resumed, a new one gets the next id above gama-api's. Answers: the
  attempt id (`startID`), the exam, its questions in order **without** their correct or worked answer, and the seconds
  left (the exam's minutes since the attempt began, never past its end). gama-api's paid participation and pro paywall are
  not reproduced (participation is free up to 500 questions anyway).
- **Submit** (`POST exams/{id}/end`, unchanged for the website): the caller's own, unsubmitted attempt; answers 1-4 per
  question. A normal exam keeps "question:choice" for every question in order and is graded now: 3 per right answer,
  minus 1 per wrong one with negative marking (score type 2), as a percent of the exam's question count, one decimal. An
  exam of written answers keeps the answers as given (JSON) and scores 0 until its teacher scores it (gama-api has none
  taken yet). The attempt is finished (time taken, score), the exam's participant count goes up and each question's answer
  counts (`answers_stat`) too. A second submit answers with the attempt id (`alreadyParticipated`), as gama-api's refusal.
  Two submits sent at the same moment (a double click) save one result: the attempt's finish, its answer sheet, the exam's
  count and the answer counts go in one save, and the attempt's `Status` is a concurrency token, so only the submit that
  changes it from 0 is saved and the other one answers `alreadyParticipated`. Until 2026-11-17 both were saved (two
  sheets, counted twice). gama-api had the same race, so copied attempts can still have two sheets; readers take one.
- **Result page** (`GET exams/{id}/result`, the attempt id): the student's own, or the exam owner's. Per subject and in
  total: right, wrong, unanswered and the percent (same rule); every question with its correct and given answer; a timed
  exam's results only after its end (except for its owner). `rank` is `false` (gama-api ranks only with an analytics store
  it does not run). The points and the AI analysis read the same page (`ExamResultPageReader`, shared with gama-api's).
- **My results** (`GET exams/results`, filtered by `section`, `base`, `course`, `lesson` of the exam) and **participants** (`GET exams/{id}/participants`, the exam's owner only), newest
  first. gama-api's Iranian province/area/school fields are not sent.
- `ValidateTestAsync` (points for a single question) checks the answer against the copied question.

## Native exam building (step 5a, 2026-11-23)

The MCP (Claude, ChatGPT, Codex, the sandbox exam batch) builds exams on this backend.

- **Sign-in**: this backend's own password, teachers and admins only; the MCP access token carries this backend's bearer
  token (see `docs/api/authentication.md`, "MCP connector (OAuth)"). Teachers who only ever had a gama-api password (the batch account and henry included) set one here first, with the forgotten-password flow.
- **Caller**: every request DTO carries `UserId` (the MCP's signed-in user, `ExamImportRules.CallerId`); each change
  needs the caller to own the exam or question (`accessDenied` otherwise).
- **Exams** (`NativeExamSource.Builder.cs`): one draft (status 6) per teacher (`alreadyInProgress`); a new id above the
  highest one here and a free 6-character code; `scoreType` 2 for negative marking; the paper it was built from in
  `Metadata.paperID` and the exam's id added to the paper's `CoreExamIds`. Setting the questions replaces the list
  (every id must exist). Publishing needs at least one question and makes it status 7 (public at once). Deleting hides it.
- **Questions**: new ones are the caller's, status 0 (waiting), HTML sanitized, a new id and code. An image left out
  keeps the old one. A question in someone's published exam, or that has answers, can't be deleted (`inUse`).
- **Images** (`UploadFileAsync`): PNG, JPEG, GIF or WebP up to 5 MB, stored for good in the public `ExamImage`
  container; its file id is what the question's image fields hold. The preview widget allows our CDN (`Core:Cdn`).
- **Publishing the questions**: an admin confirming an exam (`admin/exams/{id}/status` to 1, which the batch does as its
  confirmer) sets the exam owner's own questions in it from 0 or 2 to 1, so they get public pages. On gama-api a
  teacher's questions stayed "personal use" (2) for good, so the confirmed batch exams showed samples that answered 404.
  Questions of other authors in the exam are left as they are.
- **Papers** (`NativePastPaperSource.Mcp.cs`): find by board/grade/subject/classification/session, the directory search
  by title, a paper with its files, and a file's signed link. A link is given only when the file is free for the caller
  (their paper, an admin, no price, or bought here or on gama-api); the MCP never buys (`notPaid`).

## Exam builder API (2026-11-23)

`api/v1/examBuilder` (`ExamBuilderController`, teachers and admins) offers the same exam building over REST, for the
website's test maker and the exam bots (the GAMA bot built exams through gama-api's own `exams`/`examTests` endpoints):
the draft, its question list, publishing, questions and images, and the question bank (published questions and the
caller's own, with the correct option, filtered by board, grade, subject and topic). It uses the code above (`IExamBuilderService`). The
bots confirm an exam with `PUT admin/exams/{id}/status` (an admin, or a user granted that endpoint).

Since 2026-12-09 (for the website's test maker, which until then still called gama-api's `exams`/`examTests`): an exam
takes and returns its topics (`topicIds` on a save, old topic ids written through the curriculum keys like an admin edit;
left out keeps them, empty clears them; `topics` with titles on a read), and a bank question carries its written answer,
image links and its subject and topic names, which the test maker's question list shows. The caller's exam list (the
website's "My exams") filters by board, grade and subject and gives each exam's participant count and creation date
(hidden from the MCP, like its status and owner). The bank takes `mine` (the test maker's "My own tests"). Its "Video
analysis" filter has no data here and was dropped. The test maker's old "source
file" (an exam's original PDF) and holding fields (state, area, school, holding level) have no counterpart and were
dropped from the website.

A change to a question (`PUT questions/{id}`) rewrites all of its fields from the request, except images left out (kept).
So a client that fixes one thing reads the question first (`GET questions/{id}`, the caller's own) and sends everything else
back as it came; the batch account's fix scripts do this.

**Option layout.** `AnswerViewType` (gama-api's `answer_view_type`) is how the options are laid out: 4 all in one row, 2 per
row, 1 per row; the Word export reads it (whether the options are images is `FileA`). Like gama-api
(`Examtest_lib::answerViewTypeBasedOnTextLen`), it is worked out on every save, never taken from the client
(`ExamQuestionLayout`, since 2026-11-23): text options by their longest plain text (tags left out, entities decoded) under
25 characters 4, under 50 2, else 1, a two-choice question by its two options; true/false 4; image options and the open types
1. gama-api's separate admin override (`PUT examTests/{id}/viewType`) has no counterpart here yet. Before this, a save wrote
"image options ? 1 : 0" into it; the 40 questions saved here on 2026-11-23 were recomputed with the rule.

**One write for every question save (since 2026-12-09).** The builder (teachers and the MCP import,
`NativeExamSource.SaveExamTestAsync`) and the admin (`ExamAdminService`) write a question's place, topics, texts, source and
option layout through the same `ExamQuestionWrites.Apply`, and get new codes from its `NewCodeAsync` (checked against the
codes in use). Each keeps its own checks and its own way of saving images. Before, each had its own copy and they had drifted:
the builder cut the source at 250 characters while the column holds 200 (a longer one failed to save), the admin's saves
never laid out the options (an admin-made question had no layout, an edited one kept the old one), and the admin's new codes
weren't checked for clashes. A question an admin adds is now also `ltr`, like the builder's.

## Admin (`ExamAdminService`, step 4)

Admins, and anyone granted the endpoints (both controllers are `[DelegablePermission]`: user management, "Admin access",
Admin / Exams and Admin / ExamQuestions), manage the exams and the question bank.

- **Exams** (`admin/exams`): the list (any status; filters: status, board, grade, subject, exam type, owner, text = title,
  code or id; deleted ones on request), one exam with its questions in order; edit its settings (title, types, time, score
  type, year/month, dates), set its status (gama-api's codes: 0 waiting, 1 published, 2 rejected, 3 needs changes,
  5 cloned, 6 draft, 7 published by its teacher), replace its questions in a new order, delete (hide; results stay).
- **Question bank** (`admin/examquestions`): the list (filters: status, board, subject, topic, type, owner, text = the
  question, code or id; each row's `excerpt` is the text without tags but with its TeX kept, `$...$` / `\(...\)`, for the
  admin panel to typeset with MathJax, and is never cut inside a formula), one question for the edit form (HTML and image links); add (owned by its author, waiting unless a
  status is sent, a new id above gama-api's and a 6-character code), edit, set its status (0 waiting, 1 confirmed,
  2 rejected), delete one no exam uses. gama-api's rules: the text, a known type (four-choice, descriptive, two-choice,
  true/false, blank, short answer) and the subject are required; a choice question needs every option and the correct one
  among them; the types must exist. The text and each option may be only an image (since 2026-12-23): it counts when its
  HTML has text or an `<img>`, or its own image place holds an image. The edit form sends `imageSlots`, the places
  (`question`, `a`-`d`) that hold an image once its queued uploads are done (it uploads them after the save); without it the
  question's stored images count. Before, only the HTML counted, so a question whose options were images alone (as the exam
  import saves picture options) could not be saved at all, not even to fix its text. The HTML is sanitized; new images go into the HTML through `EditorImages`.
  Each text also has its own image file, gama-api's way (`QuestionFile`, `FileA`-`FileD`, `AnswerFullFile`): the edit form
  shows them and, since 2026-11-24, sets or removes each one (`PUT`/`DELETE {id}/images/{slot}`), stored in the `ExamImage`
  container like the copied ones. The file is checked by its bytes and re-encoded (metadata removed) as for editor images; a
  removed or replaced file is not deleted, since gama-api's cloned questions can share an image name.

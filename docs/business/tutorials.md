# Tutorials

Tutorials (gama-api's `dars`, "درسنامه") are served and edited from this backend's own tables (`Tutorials`,
`TutorialImages`), copied from gama-api before it shut down, the same way as the past papers
(`docs/business/past-papers.md`). The copy and the switch were removed on 2026-12-01 (see
`docs/architecture/legacy-migration.md`).

## How they got here

| Step | What | State |
|---|---|---|
| 1 | Tables `Tutorials` and `TutorialImages`, filled from gama-api's rows | done |
| 2 | Copy the images (`uploads/tutorials/`) into the public storage's `Tutorial` container | done |
| 3 | The tutorial page, lesson tree, search tab, counts and related tutorials from these tables (`NativeTutorialSource`) | live |
| 4 | Admin editing here (`TutorialAdminService`) | live |
| 5 | Topic matching managed here (`admin/topicmatches`) | live |

Decisions (2026-11-17): editors are admins and anyone granted the permission (delegable, like the posts); the search
is a title and keyword search (gama-api's Elasticsearch ranking is not reproduced); keyword generation and any AI help
use this backend's own AI provider; bookmarks are not part of this move (the tutorial page's bookmark icon does nothing; since 2026-12-05 bookmarks live here for papers and exams only, see `docs/business/support-and-social.md`, "Bookmarks").

## What gama-api has

- **`dars`** (1,733 rows in 2026-11: 1,721 published, 12 waiting): owner (`user_`), `referee` (the referee who wrote or
  checked it), board / grade / course / subject (`section`, `base`, `course`, `lesson`, gama-api type ids, 0 for none),
  `topic` (several topics as `id+id`, usually a season and its chapter), `topic_order` (its chapter's list order),
  `title`, `description`, `content` (HTML), `content_size`, `status` (0 waiting, 1 published), `views`, `subdate`,
  `up_date`. Its `sub_topics` and `keywords` columns, and the `tutorials_sub_topics`/`tutorials_keywords` tables, are
  empty everywhere.
- **`tutorials_files`** (10,721 rows): the images uploaded for a tutorial's content, stored in gama-api's
  `uploads/tutorials/YYYY/MM/{tutorial}_{name}.ext` and linked from the content as
  `https://core.gamatrain.com/uploads/tutorials/...` (a few older ones point at `gama.ir`, a few are placeholders).
- **`keywords`** / **`content_keywords`** (240 / 97 rows): a small keyword list linked to content of several types.

Who may change a tutorial on gama-api: admins, sub-admins and referees (by permission); everyone may read a published
one. The new website has no page for writing tutorials; they are written in gama-api's own panel.

## What the website reads (gama-api's rules)

- **A tutorial's page** (`tutorials/{id}`): a published tutorial (any status for admins and referees), each fetch counts
  a view. Gamatrain sends the content with `loading="lazy"` on its images, the board, grade, course and subject titles,
  the subject's picture, the decoded topics (`topic_info`), `title_url`, and `pageTitle`/`pageDescription` built from
  the title and description.
- **The lesson tree** (`tutorials/lessonTree/{subject}`): the subject's seasons and chapters (from the types), each with
  up to 20 published tutorials of that topic (id and title), cached for 30 minutes.
- **The search** (the search page's tutorials tab and counts, through this backend's search proxy): published
  tutorials filtered by board, grade, subject or topic. The filter also takes the topics linked to it in the curriculum
  (`CurriculumTopicLinks`, by the board's tab scope, own first: `docs/business/curriculum.md`, "Topic links"); a place the
  curriculum doesn't know is only itself (gama-api's own link chain is not read since 2026-12-02). Newest change first by
  default within each group.
- **The first tutorial of each topic** (for a topic list): by `topic_order`, so a season gets its first chapter's.
- **Related content** rows (for example on a paper page) can include tutorials, from gama-api's recommendations.

## What was copied

The copy (`ImportTutorials`, removed on 2026-12-01) read gama-api's database:

- every `dars` row into `Tutorials` with **gama-api's id** (links keep working, new tutorials continue above it), the
  type ids as they are (0 becomes none), topics and `topic_order`, the content as gama-api stored it, the status (unknown
  codes became `Pending`), the views and the dates (`up_date` as `LastModifyDate`);
- the owner: `OwnerUserId` is this backend's user; `DisplayOwnerUserId` is that user, or the fallback user of the past
  papers (`Migration:PastPapers:FallbackOwnerUserId`) when the owner has no account here;
- every `tutorials_files` row of a copied tutorial into `TutorialImages`, keyed by gama-api's file id.

Stored content is kept as gama-api had it. When it is served, its image links are rewritten to this backend's CDN and
the HTML sanitized, as every stored HTML is (`docs/architecture/cross-cutting-concerns.md`,
"HTML sanitization"): one tutorial loads a script from `polyfill.io`, a domain that served malware in 2024.

## Serving them (`NativeTutorialSource`)

`SearchController` answers the website's tutorial calls through `SearchService`, cached like the paper calls:

- `GET Search/tutorials/{id}`: gama-api's `tutorials/{id}`, published only. A view is counted once per cache refresh. The content's `core.gamatrain.com/uploads/tutorials/` links point at the `Tutorial`
  container and the HTML goes through `SanitizeHtml`. Dates are UTC only (gama-api's Jalali copies are not sent).
- `GET Search/tutorials/lessonTree/{subject}`: the subject's topics in list order, a season followed by its chapters
  (`tutorialsNum` is their total); each chapter (or a season without chapters) has up to 20 published tutorials, newest
  change first.
- The search page's tutorials tab (`Search?type=tutorial`, also `dars`) and every `tutorials` count: the copy's list with
  the filters `title` (title or description contains it), `topic`, `lesson`, `section`, `base`, `page`, `perpage`; sorted
  as gama-api (`sortby`, newest change by default). Linked topics come from the curriculum (`CurriculumLinking`, shared with
  the past papers and exams); `TopicMatching` is only the match on the "+"-joined topic field.
- The home page's and the search page's `tutorial` count is the tutorials search's total (since 2026-11-25).

## Admin (`TutorialAdminService`, `admin/tutorials`)

Admins, and anyone granted the endpoints (the controller is `[DelegablePermission]`: user management, "Admin access",
Admin / Tutorials), manage the tutorials.

- **List and edit form**: any status, filters by status, board, grade, subject, topic, owner and text (title,
  description, keywords, or the id); the edit form gets the HTML with gama-api's image links on this backend's storage.
- **Saving** (gama-api's rules): title, content, board and subject are required; the board, grade, subject and topics must
  exist in the curriculum (looked up by old id since 2026-12-02); topics are stored as gama-api does (`id+id`) and the order
  (`TopicOrder`) is the last topic's place in its subject's list (a unit, then its chapters, from 1). The migration
  `RenumberTutorialTopicOrder` numbered every tutorial that way on 2026-12-02; the copied values were gama-api's list order,
  and some were stale after topics were re-tagged. The
  HTML is sanitized; images are uploaded through `EditorImages` (WebP, public storage), never embedded. The description is
  the content's `h2`/`h3` headings joined by " | " (gama-api's `description_gen`, which the page description lists) unless
  one is given. gama-api's old editor conversions (Bootstrap panels to Semantic UI) are not kept: the editor no longer
  produces those classes.
- **A new tutorial** gets the next id above the highest one (gama-api's ids are kept), is owned by its author and waits as
  `Pending` unless a status is chosen. An edit keeps the status unless one is sent; only `Confirmed` is on the website.
- **Delete** removes the tutorial and its image rows for good (gama-api deletes too); the image files stay in storage.
  `Deactivated` takes it off the website without deleting.
- **Keywords**: copied from gama-api (`content_keywords` of tutorials, named by `keywords`) into `Tutorials.Keywords`
  (" | "-joined, 2000 characters); an admin can edit them or ask the AI (`POST admin/tutorials/{id}/keywords`), which uses
  this backend's AI provider (`IAiService`) with gama-api's prompt (its note 16) on the tutorial's text. The AI's
  learning clusters are only shown. The search's text filter matches the keywords too.
- A change drops the cached tutorial page and the lesson trees of its old and new subject; the search lists follow within
  their few minutes of cache.

### Image sizes (since 2026-12-15)

Old tutorials' images had no `width`/`height`, so the browser gave them no room until they loaded and the text below
jumped (layout shift, CLS; on tutorial 278 the content moved 113 px). `TutorialImageSizeService` writes each image's own
size into the stored HTML (`<img width="…" height="…">`; the page's CSS keeps `max-width: 100%; height: auto`, so they
only fix the shape):

- **On save** (create and edit in `TutorialAdminService`), after sanitizing.
- **Old tutorials**: the manual job `SizeTutorialImages` (`FillAsync`, `Cron.Never()`, run once from the dashboard after
  release). It goes through tutorials whose HTML has an `<img>` in batches, drops each changed one's cached page, and is
  safe to run again (sized images are skipped). It is not an edit: `LastModifyDate` stays.

Only images in this site's own storage are measured: the `Tutorial` and `EditorImage` containers' public addresses, and
gama-api's old tutorial links read from the `Tutorial` container (the link in the HTML is not changed). Any other address is
never fetched. Reading uses the public-network HTTP client and the first 64 KB of the file (the whole file, up to 20 MB, only
when the size is further in). An image that already has a width or height, or that cannot be read (missing, not an image,
an SVG), is left as it is.

## Videos (`TutorialVideoService`, `admin/tutorialvideos`)

Since 2026-12-13 a tutorial can have a short video, made by the video bot on the sandbox, reviewed by an admin, uploaded to
the website's YouTube channel and embedded on the tutorial's page.

1. **Upload** (`POST admin/tutorialvideos`, multipart, MP4 up to 300 MB): the bot sends the file, the tutorial, the duration
   and, optionally, the YouTube title, description, tags and language. What it leaves out comes from the tutorial: its
   title, its description followed by a link to the tutorial's page, its keywords as tags; category 27 (Education),
   language `en`, `Public`, not made for kids. The file goes to the private `TutorialVideo` container (signed links only,
   `docs/architecture/cross-cutting-concerns.md`, "File storage"). The video waits as `Pending`. Since 2026-12-14 the
   bot also sends its **cover** (`thumbnail`: JPEG or PNG, at most 2 MB, checked by its first bytes, not only its name),
   stored in the same private container.
2. **Review**: the admin watches it (a short signed link, `previewUrl`), checks it against the tutorial, and sees and edits
   everything that will be sent to YouTube: title (100 characters), description (5000), tags (500 characters together, no
   commas), category, privacy, made for kids, language; no `<` or `>` anywhere (YouTube refuses them). It also sees the
   cover (`thumbnailUrl`, a short signed link) and can replace it (`PUT admin/tutorialvideos/{id}/thumbnail`). **Approve** saves
   the fields and makes it `Approved`; **Reject** keeps a note for the bot. A rejected video can still be approved.
3. **Publish**: the `PublishTutorialVideos` job (every 10 minutes) uploads approved videos, oldest review first, at most
   `VideoHost:YouTube:MaxUploadsPerDay` (default 5) started in 24 hours, since the API project's daily quota allows about 6
   uploads. It claims a video by moving it to `Uploading` (the status is a concurrency token, so two runs can't upload one
   video twice). On success it becomes `Published` with its YouTube id, the stored file is removed (YouTube holds it now)
   and the tutorial's cached page is dropped. Then the cover is set as the video's YouTube thumbnail
   (`thumbnails.set`); YouTube takes custom thumbnails only from a **verified** channel, and a refusal is kept in
   `ThumbnailError` without undoing the publish (the cover file is kept, so it can be sent again by replacing it). A failure becomes `Failed` with YouTube's message; the admin can **retry**
   it (also a video stuck in `Uploading` for over 2 hours, after checking the channel for it). Nothing is uploaded while
   the server has no YouTube credentials: approved videos wait.
   **Playlists** (since 2026-12-14): after publishing, the same job puts each **public** published video in its
   subject's YouTube playlist, keyed by the tutorial's curriculum subject (`CurriculumSyllabusId`) and titled
   `{level} · {subject}` (e.g. "High School · Physics": the same subject name can be in two levels). A playlist is made
   private on first use and goes **public at 3 videos**; then the level's **channel section** (one per level,
   `CurriculumQualificationId`, titled with the level's name) is saved with the level's public playlists in the
   curriculum's subject order. A channel has at most 12 sections. Videos published earlier are picked up the same way,
   at most 3 per run of each step (each YouTube call costs 50 quota units). A refusal never touches the publish: it is
   kept (`PlaylistError` on the video, `Error` on the section) and tried again a day later; a tutorial with no level and
   subject is left out. Unlisted or private videos are not added. State: `TutorialVideoPlaylists`,
   `TutorialVideoChannelSections`, `TutorialVideos.YouTubePlaylistItemId`.
4. **Edit after publishing**: a change to a published video's fields is sent to YouTube first (`videos.update`); when
   YouTube refuses, nothing is saved here. A new cover for a published video likewise goes to YouTube first.
5. **The page**: `GET Search/tutorials/{id}` has `video` (null when none) and `videos` (a series' parts, see "Video
   series"): the latest published video that is `Public` or `Unlisted` (a private one can't be embedded), with `youtubeId`, `title`, `description`, `duration` (ISO 8601),
   `uploadDate`, `embedUrl` and `thumbnailUrl`. The website shows it under the tutorial and adds it as the `video`
   (`VideoObject`) of the page's structured data. The page stays an article: Google may list the video in its video
   results only where a video is the page's main content, so no video rich result is expected from it.
6. **Telegram**: the channel bot on the sandbox reads `admin/tutorialvideos?status=Published&privacy=Public` and posts each
   new one once with the tutorial's link (it keeps its own record of what it posted).

YouTube rules to know: until Google audits the API project, YouTube keeps **every video uploaded through the API private**,
whatever privacy is asked, so nothing shows on the website or Telegram before the audit passes (a private video is not
embeddable). The channel's credentials (`VideoHost:YouTube`) are a refresh token of the channel's owner; see
`docs/deployment/configuration.md`. A deleted video row (allowed only before it is on YouTube) removes its file too; a
video on YouTube is removed on YouTube itself.

### Video series (since 2026-12-15)

A long tutorial is made as a **series**: one 3-4 minute video per part instead of one short video that skims it all. The
video bot splits the tutorial at its own headings (neighbouring sections grouped into 2-5 parts of similar length) and
uploads each part as its own `TutorialVideo` with `PartNumber`/`PartCount`, `PartTitle` (the part's name) and
`AfterHeading` (the heading of the section the part ends with). A single video leaves them empty.

- **Upload**: a part needs a number from 1 to its count, a count of 2 to 10 and a title (at most 100 characters, no `<`
  or `>`). A tutorial has one series: a second live copy of a part, or a part with another count, is refused until the
  old one is rejected or deleted. A long `AfterHeading` is cut to 300 characters, never refused (it is the tutorial's own text).
- **Review**: each part is reviewed and approved on its own, like a single video; the admin list shows `part`.
- **Publish order**: the job uploads a part only when every earlier part of its tutorial is already `Published`, so part 2
  is never public (on the page, in a playlist, on Telegram) before part 1, whatever order they were approved in.
- **Series playlist**: just before part 1's upload the job makes the series' own YouTube playlist (public, "{tutorial
  title} ({n} parts)", `SeriesPlaylistId`); every part (the first included) gets "Watch all parts: {playlist link}" at
  the end of its description before it goes up, and each public part is added to the playlist after its upload
  (`SeriesPlaylistItemId`; a refusal is retried a day later, `SeriesAttemptDate`). A refusal to make the playlist never
  stops the upload: the part goes up without the link. The parts also go into their subject's playlist like any video.
- **The page**: `GET Search/tutorials/{id}` has `videos`: the series' published public or unlisted parts in part order
  (the latest upload of each part), each with `part`, `partCount`, `partTitle`, `afterHeading` and `playlistUrl`, or, for
  a tutorial without one, its single latest video. A series replaces an older single video on the page (that one stays on
  YouTube). `video` is still the first of them, for the website until it reads `videos`. The website shows each part
  after the section named by `afterHeading` ("watch to review"), with a list of the parts at the top.

## Topic matching (`TopicMatchAdminService`, `admin/topicmatches`)

Topics of different boards are linked in the curriculum (`CurriculumTopicLinks`; gama-api's `types_relation` was copied as
`LegacyTaxonomyRelations`, not read since 2026-12-02 and dropped on 2026-12-03): a paper, exam or tutorial list for a topic,
subject, grade or board also shows the content of the topics linked to it (`CurriculumLinking`). Topics, subjects and
their titles come from the curriculum by old id. The links are
made by **topic matching**: an AI suggests matches between a GAMA topic and another board's topic (gama-api's
`topic_found_matches`), and a person approves them.

- **Which subjects are compared**: gama-api's fixed list of GAMA subjects and the other boards' subjects that correspond to
  each (`gamatrain_lessons_correlation`), copied as `GamaSubjects`. Matching is always between GAMA and one other board,
  never between two other boards. Changing the list is a code change, as on gama-api.
- **The copy** (`ImportTopicMatches`, removed on 2026-12-01) brought gama-api's rows into `TopicMatches` with their ids
  (967 in 2026-11: 408 approved, 559 waiting).
- **Reviewing** (`[DelegablePermission]`: user management, Admin / TopicMatches): the list by GAMA topic, most confident
  first, with each side's board, grade, subject and topic and the GAMA topic's first published tutorial; filters by topic
  (either side), GAMA or other subject, status. **Approve** adds the link (unless it is there either way round) and marks
  the match approved by the reviewer; **take back** removes the link and the match waits again; **remove** deletes a
  suggestion (gama-api's reject) and is refused for an approved one until it is taken back (gama-api allows it and leaves
  the link with no way to remove it); **add** records a match a person decided (`manual`, waiting).
- **AI suggestions** (`POST admin/topicmatches/suggest/{topic}`): for each corresponding subject, its topics (a season only
  against seasons, a topic only against topics) go to this backend's AI provider (`IAiService`) with gama-api's prompt
  (its note 17), all subjects at once. Only matches of 90+ confidence of a topic that was actually offered and not
  suggested already are saved, waiting. A subject the AI could not answer for is reported, not fatal.
- The link takes effect on the next list (the search lists' few minutes of cache).

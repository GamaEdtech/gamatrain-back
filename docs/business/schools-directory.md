# Schools Directory

Business logic: `src/Application/Service/SchoolService.cs` (~2076 lines),
contract `src/Application/Interface/ISchoolService.cs`. Generic moderation
plumbing: `src/Application/Service/ContributionService.cs`,
`src/Domain/Entity/Contribution.cs`. Core entity:
`src/Domain/Entity/School.cs`.

## Creating and editing schools

There are two distinct write paths:

- **Admin direct writes** — `ManageSchoolAsync` (`SchoolService.cs:368-548`)
  upserts a `School` row directly, including inline tag/board diffing
  (`:410-468, 493-517`). It's only ever called from the role-gated Admin
  area (`Presentation/Api/Areas/Admin/Controllers/SchoolsController.cs:135,189`,
  `[Permission(Roles = [nameof(Role.Admin)])]` at `:36`).
- **Public submissions via Contribution** — regular users cannot call
  `ManageSchoolAsync`; the public controller instead calls
  `ManageSchoolContributionAsync` (`SchoolService.cs:1493-1578`), which
  wraps the proposed school data as a `Contribution`
  (`CategoryType.School`, `Status.Review`). An admin later reviews it via
  `ConfirmSchoolContributionAsync` (`:1579-1742`), which persists the data
  by calling `ManageSchoolAsync` internally (`:1640`) and can also create a
  default image/comment/localized values in the same confirmation
  (`:1646-1717`), or `RejectSchoolContributionAsync` (`:1744-1784`). Users
  holding the `SystemClaim.AutoConfirmSchoolContribution` claim skip review
  entirely (`:1559-1568`).
  The review endpoint (`GET admin/schools/contributions/{id}`) returns the
  photo and the comment/ratings submitted with the school next to the field
  values (since 2026-11-10; before that it dropped them, so admins approved a
  new school without seeing what else it would publish).
  Only what changes the school is stored (since 2026-11-21,
  `SchoolContributionChanges`): a value equal to the school's, or empty, is
  dropped before saving, and a contribution left with nothing (no field,
  image or comment) is refused with `noChange`. Each section of the school
  page sends its own field, and saving one unchanged or cleared used to store
  a contribution the admin saw as identical to the school or empty. Clearing a
  field was never possible this way: confirming treats a missing value as
  "keep the school's", so an empty value only made a no-op review.

`School` (`src/Domain/Entity/School.cs`) has no explicit approval-state
field of its own — the review/approval state lives entirely in
`Contribution`. Schools carry `SchoolType` (enum — `Public`, `Private`,
`Religious`, `FirstNation`, `PrivateNonProfit`, `Government`, `Community`;
`src/Domain/Enumeration/SchoolType.cs:9-27`), location FKs, contact info,
`Coordinates` (a `geography` `Point`), the internal ranking `RankScore`, `IsDeleted`
(soft delete), and `CountryRank`/`StateRank`/`CityRank`.

## The Contribution approve/reject workflow (generic)

`Contribution` (`src/Domain/Entity/Contribution.cs:16-48`) is a generic
moderation envelope reused across schools, images, comments, issues, and
posts: `CategoryType` (what kind of change), `Status` (state
machine: `Draft` → `Review` → `Confirmed`/`Rejected`, per
`src/Domain/Enumeration/Status.cs:9-21`), a JSON `Data` blob of the proposed
change, and `IdentifierId` linking back to the target record. Confirmation
is admin-only in practice (invoked only from role-gated Admin controllers),
except when the submitting user holds a matching `AutoConfirmXxx`
`SystemClaim` (see `docs/business/identity-and-access.md`), in which case
it self-confirms immediately.

Approving a contribution pays out points: `ContributionService.ConfirmContributionAsync`
(`ContributionService.cs:245-256`) looks up a per-`CategoryType` point value
via `IApplicationSettingsService` and calls
`ITransactionService.IncreaseBalanceAsync` with
`TransactionType.SuccessfulContribution`; deleting a contribution issues a
reversal via `TransactionType.DeleteContribution`
(`ContributionService.cs:357-370`). See `docs/business/payments-and-points.md`
for the ledger mechanics.

This same Contribution mechanism covers **school images** (upload as
contribution, `CreateSchoolImageContributionAsync`,
`SchoolService.cs:1034-1127`; confirm/reject at `:1128-1231`; removal is
itself a further contribution, `CreateRemoveSchoolImageContributionAsync`,
`:1355-1493`), **comments** (see below), and **reported issues**
(`CreateSchoolIssuesContributionAsync`/`ConfirmSchoolIssuesContributionAsync`,
`:1784-1895`). Confirming a reported issue **soft-deletes the school**
(`IsDeleted = true`), and `School` has a global `!IsDeleted` query filter, so
the issue lists (admin `issues/contributions` and the reporter's own
`{schoolId}/issues`) look the name up with
`GetSchoolsNameAsync(..., includeDeleted: true)`, and load the contribution
`Data` (the issue description) with `includeData: true`. Before 2026-11-07
neither did, so every confirmed issue showed no description and an
"unknown" school. The confirmation email's `[ISSUES]` placeholder is the
reported description (HTML-encoded); it used to repeat the school name.

An uploaded image auto-confirms without admin review if its EXIF GPS
coordinates are within 200 meters of the school's `Coordinates`
(`IsImageLocationNearSchoolAsync`, `SchoolService.cs:1091-1119`, using
MetadataExtractor to read the GPS EXIF tag), in addition to the
`AutoConfirmSchoolImage` claim path.

## Comments & ratings

`SchoolComment` (`src/Domain/Entity/SchoolComment.cs`) holds 8 required
sub-ratings — `ClassesQualityRate`, `EducationRate`, `ITTrainingRate`,
`SafetyAndHappinessRate`, `BehaviorRate`, `TuitionRatioRate`,
`FacilitiesRate`, `ArtisticActivitiesRate` — plus an `AverageRate` field
and `LikeCount`/`DislikeCount`. Notably, `AverageRate` is **not** computed
server-side from the 8 sub-ratings; `CreateSchoolCommentContributionAsync`
(`SchoolService.cs:791-846`) stores whatever `AverageRate` the client
submits (`:855`) — the server trusts the caller to have averaged the 8
values correctly. A unique index enforces one comment per user per school
(`SchoolComment.cs:79`). Comments go through the same
contribution-then-confirm flow as schools/images
(`CreateSchoolCommentContributionAsync` → `ConfirmSchoolCommentContributionAsync`,
`:870-911`), with duplicate-comment and duplicate-pending-contribution
guards (`:795-814`) and the same auto-confirm claim/setting escape hatch
(`:828-836`).

A school's `LastModifyDate`/`LastModifyUserId` mark its latest activity:
they move when its details are edited, when an image is approved
(`UpdateSchoolLastModifyDateAsync`) and, since 2026-09-27, when a comment is
approved (`CreateSchoolCommentAsync`, in the same update as the rating
totals; `LastModifyUserId` is the commenter). A comment still pending review
doesn't count.

`GetSchoolRateAsync` (`SchoolService.cs:613-642`) aggregates all 8
sub-ratings (and `AverageRate`) across a school's comments for display.

## Tags, boards, images

`SchoolTag` (`src/Domain/Entity/SchoolTag.cs`) is a simple many-to-many join entity (School↔Tag) with a uniqueness
constraint preventing duplicate associations.

### Boards

A school's boards are curriculum boards, one `SchoolQualifications` row per board (plus any row an admin added with a
qualification). The API names a board by its old id (the curriculum board's `LegacyId`): the forms and contributions send
`BoardCodes`, the list filters by `BoardCodes` (`BoardCodeContainsSpecification`), and a school's page lists its boards
with that id as both `id` and `code`, its name, icon and whether it is enabled (`SchoolBoards`, Application). Until
2026-12-03 the native `Boards` list and `SchoolBoards` join table were kept in step too; they were dropped then (copied
to `Backup_Boards_20261203` and `Backup_SchoolBoards_20261203`), with the old `Boards` (native ids) request field and
filter. See `docs/business/curriculum.md`, "Schools on the model". `SchoolImage` (`src/Domain/Entity/SchoolImage.cs`) records a
`FileId`, optional `Tag`, `IsDefault` flag, and an optional link back to the
`Contribution` that introduced it.

### Study resources (since 2026-12-15)

A school page lists study resources of the boards the school follows, under its "Education board" section, for search
engines (unique, relevant links from each school page to papers, exams and tutorials) and for its students. The page asks
`GET Search/schools/{schoolId}/resources` (`SearchService.GetSchoolResourcesAsync`, `SchoolStudyResources`), only when the
school has a board.

- **Boards:** the school's enabled curriculum boards (`SchoolQualifications`), in the boards' order. A hidden board has no
  public search page, so it is never listed. A school's qualification isn't used yet (no school has one).
- **Tabs, in this order:** `exam` (first, so the section opens on it), `tutorial`, `study-materials` and `paper`, named
  like the search page's types; the website shows them in the order given and opens the first. **Each tab is the board's
  own search list**, the one its "See all" link opens (`/search/{type}/{board}`): the same source search with `section` =
  the board's old id (and `is_paper` for papers and study materials). So its total and items are exactly what that page
  lists: the board's own and linked-in content, public statuses only. (The first version, 2026-12-15, counted the board's
  own rows itself and missed linked-in content and some public exam statuses: GAMA showed 26 exams where its list has 146.)
  **A tab with fewer than 5 items is not shown**, and a board with no tab left is left out, so a page never links a
  near-empty list (an empty search list is `noindex`).
- **Items:** 5 per tab, drawn from the list's first 50 rows (the searches' largest page) by a fixed per-school order (a
  hash of school id and item id): the same school always shows the same items, and schools on the same board link to
  different ones. Rows are the search rows as the search sends them.
- **Cost:** each board's four searches run once an hour (their first page and total are cached per board and tab, shared
  by all its schools), a school's answer is cached for 5 minutes, and the CDN keeps the response like the other search
  answers. A school with nothing to show is answered from one indexed lookup and **not cached**, so walking school ids
  can't fill the cache. One failed search fails the whole answer, which is then not cached either.
- **Coverage (2026-12-15, production):** 339 of about 594,000 live schools had a board, and 254 of them have a tab with 5+
  items. The school bots add boards over time; the section grows with them, with no change here.

### Page views (since 2026-12-16)

`Schools.ViewCount` counts people who opened the school's page. The page shows it in its header ("1,234 views") and the
admin's "All schools" list (`GET admin/schools`) shows and sorts by it (most viewed first by default; also by name or
newest).

- **Counted by the visitor's browser,** with `POST schools/{id}/views` once the page has loaded
  (`SchoolService.RecordSchoolViewAsync`), which answers the new count for the page to show. `GET schools/{id}` counts
  nothing: its answer is cached for 5 minutes by browsers and the CDN, the page's HTML is cached at the edge too, and the
  server's render and crawlers ask for it. Until 2026-12-16 that GET added the view (in a background job, plus one in its
  answer), so the count missed most cached visits and included crawlers.
- **Not counted:** a User-Agent that names a crawler, a link preview, a headless browser or a script, or none at all
  (`UserAgents.IsBot`); and a repeat from the same network within the hour (the hashed IP,
  `GetDeviceBindingIpAddress`, kept in the cache under the school's id for that hour only, never stored). So a reload
  doesn't count again, and people behind one network (a school's own) count once an hour. A filter for honest clients:
  a script that fakes a browser's User-Agent adds at most one view per school an hour per IP.
- **Earlier counts are kept:** the views counted the old way stay in the total.

### Page title (since 2026-12-26)

`GET schools/{id}` answers `seoTitle`, the title of the school's page in search results, worked out by `SchoolSeoTitle`
each time the school is read (nothing is stored). It is here and not on the website so every client says the same thing.

- The name, then the smallest place the name doesn't have yet (city, else state, else country), because many schools share a
  name: `Lincoln High School, Chicago | GamaTrain`, `Springfield High School, Illinois | GamaTrain`.
- A name with no word for a school gets one: `Sunrise – School in Nairobi | GamaTrain`. The words are listed per language in
  `SchoolSeoTitle`; when a language is missing, add its word there with a case in `SchoolSeoTitleTests`.
- Over 60 characters the brand is left out; the name and the place are never cut.
- A school with no place to add keeps `{name} | GamaTrain School Finder`, which was every school's title before.
- **Measuring it.** All schools changed at once, so compare the school pages' clicks per impression and position 8 to 12 weeks
  after the release with the weeks before it, next to page types whose title did not change: a search engine update or
  the school holidays move those too.

## Geospatial search

The list takes two area filters (`SchoolFilterRequestViewModel`, shared by the list, its facets and the map tiles):

- `Location` (latitude, longitude, radius in metres, `LocationIncludeSpecification`): schools within the radius, each
  with its `distance` from the centre; sortable by `distance`. Used for "near me" / "near my home".
- `Bounds` (south, west, north, east, `WithinBoundsSpecification`, since 2026-11-10): schools inside the box the map
  shows. It is an exact latitude/longitude range; a box up to 10° wide also gets a padded geography polygon test in front
  of it so SQL Server uses the spatial index (geography edges are great-circle arcs, hence the padding). North and east
  edges are exclusive, so a school on the edge of two boxes belongs to one.

## School finder: filters, facets, map, compare (since 2026-11-10)

The public finder (`/school` on the frontend) is built from four anonymous, edge-cached endpoints:

- **List** (`GET schools`): besides location, name, rating, photo, tuition and board filters it takes `SchoolTypes`
  (any of the named types) and `Tags` (facility tag ids, a school must have all; tag 9 "Transport Services" is the school
  bus). Each item carries `schoolType`, `reviewCount` (parents who rated it) and `tagIds`. "Top rated" sorts
  `rating desc, reviewCount desc`; that order is computed per request, not served by an index, so it is meant for a
  region or a radius, not the whole world.
- **Facets** (`GET schools/facets`): for the same filters, the total, how many have a photo / a rating / a tuition, counts
  per school type and per facility tag, and (with `IncludeRegions=true`) counts per country, state or city one level
  below the location filter, which the frontend shows as "Schools in nearby areas" links.
- **Map tiles** (`GET schools/map/{z}/{x}/{y}`): the schools in one web-map tile, with the list's filters except the
  area. Up to 60 schools a tile lists each one (id, name, position, rating, photo); above that it answers counts
  per cell of a 6×6 grid over the tile, each at the average position of its schools. `total` is always exact, so the map
  can say "all 38 schools in view" or "zoom in". The old map asked the list for at most 200 schools around a centre, so a
  busy area silently lost most of its schools (869 within 15 km of Dar es Salaam, 200 shown). Fixed tiles also mean the
  same URLs for every visitor looking at the same place, so Cloudflare answers repeats.
- **Place search** (`GET locations/search?query=`): one box for the finder's area. It matches the English and the local
  name (only a few hundred places have a local name so far, so a search in another script mostly finds nothing), and
  ranks names that start with the text first, then places that have schools, so "dar" finds Dar es Salaam before Daraa.
- **Compare** (`GET schools/compare?ids=..`, 1 to 4 schools): each school's details (as `GET schools/{id}`) and its
  parents' average rating per topic (as `GET schools/{id}/rate`), in one call. It does not count as a view.

## School members (since 2026-11-11)

A user says how they are connected to a school: **Teacher, Staff, Student, Parent or Alumni**
(`SchoolMemberRole`, listed by `GET schools/member-roles`). One row per user, school and role in `SchoolMembers`, so a
user can belong to several schools, and to one school in several roles (a teacher whose child studies there). It is
the user's own statement; nobody verifies it.

**Joining also sets the account role.** `SchoolMemberService.JoinSchoolAsync` adds the matching `Role` to the account:
Teacher → `Teacher`, Student → `Student`, Parent → `Parent` (new account role, Id 6). Staff and Alumni have no account
role; such a user can still pick one in their profile. It only adds, never swaps: a teacher at one school and a parent
at another holds both `Teacher` and `Parent`. A new teacher also gets the invite-program offer, as when they pick
Teacher in their profile. gama-api's `Group` is not changed. **Leaving keeps the account role**, because the role may
also have come from an admin, gama-api or another membership.

So the account role says *what kind of user* this is, and `SchoolMembers` says *at which school*. Anything about one
school reads `SchoolMembers`. A future parent feature (for example seeing a child's results) must not trust the
`Parent` role alone, since anyone can join as a parent: it needs its own parent-child link that the student or an admin
confirms.

**Who is shown on the school page** (`GET schools/{id}/members`, `NamedSchoolMemberSpecification`): teachers and staff
who ticked "show my name" (`ShowName`), have a Public profile and a first or last name, at most 50, with a link to
their public profile. Everyone else, and all students, parents and alumni (often minors and their families), is only
counted per role. Ticking "show my name" makes the profile Public; a Private profile is never named.

The user's own list is `GET schools/memberships`; joining again in the same role only updates `ShowName`.
`ApplicationUser.SchoolId` (the single school on the profile) was copied into `SchoolMembers` by the migration
(Teacher for users in the Teacher role, otherwise Student, not named) and is now legacy: new code reads
`SchoolMembers`.


**Admin report (2026-11-23).** `GET admin/schools/members` (Admin role only, not delegable: it shows names and emails)
lists every membership, newest first, with the member and the school, filtered by role, school, user or text, and gives
the count per role (of all matching memberships, whatever the role filter) and the distinct users and schools. It is
read-only: a membership is the user's own claim. The admin panel shows it under Schools.

## List order

The public school list's default ("Recently Updated, photos first") is `hasImage desc, lastModifyDate desc`: schools
with an approved photo first, each group by last activity (an edit, an approved image or comment; a school never
edited counts from its creation). The visitor can untick "photos first" to get plain recency. Both orders, alone and
within a country, read straight from an index on the computed columns `HasImage`/`LastActivityDate`
(`docs/database/schema.md`). Measured locally on 500k schools, the list query went from ~13,000 page reads and ~650 ms
CPU (sorting every school per request) to ~70 reads and ~1 ms (2026-11-09). "Has a photo" uses `DefaultImageId`, which
is set exactly when a school has an approved image (approving the first image sets it; removing the default promotes
the next one), so it needs no join to `SchoolImages`.

The ranks are not used for this order: they are per region (rank 1 exists in every country/state/city), so a list
across regions would interleave each region's top school, and they are refreshed only nightly.

## Ranking / scoring system

`SchoolService.UpdateSchoolScoreAsync` (`SchoolService.cs:1898-1975`) is a
Hangfire job that recomputes an internal `RankScore` (0-150-ish, mixing average
review rating with completeness-of-listing signals like having a website,
photos, coordinates) purely to drive `CountryRank`/`StateRank`/`CityRank`
ordering — it is **not** a public "star rating," and (as of 2026-07-10) it
isn't exposed via the public API at all. The public
rating is a separate `Rating` field (0-5, `null` if no reviews yet), the
average of approved comments' `AverageRate`, kept as running totals on the
school (`CommentsRatingSum`/`CommentsRatingCount`, added to as each comment is
approved; `UpdateSchoolCommentsRatingAsync` recomputes them from scratch once
after each app start) and exposed on both the school
list and school details endpoints, decoupled from `RankScore`/the ranks. Full
history of this fix (including the earlier conflated/broken formula and the
`Score` → `RankScore` and `Rate` → `Rating` renames) lives in
`docs/business/school-scoring-analysis.md`; that document is the source of
truth for this topic and is not duplicated here.

# Leaderboard, XP and badges

Since 2026-12-17. Business logic: `src/Application/Service/XpService.cs`, `XpRules.cs`, `LeaderboardService.cs`,
`BadgeService.cs`, `BadgeRules.cs`. Contracts: `IXpService`, `ILeaderboardService`, `IBadgeService`. Entities:
`LeaderboardWeek`, `LeaderboardGroup`, `UserBadge`, and `ApplicationUser.Xp` / `HideFromLeaderboards` /
`ExcludedFromLeaderboards`. Endpoints: `leaderboard/*`, `badges/*`, `admin/leaderboard/*` (see `docs/api/endpoints.md`).

## Points are XP, and XP is never money

Points used to be a wallet: earned for answers and contributions, bought with a top-up, and spent on downloads. Since
2026-12-17 they are only a score.

- **Nothing is paid with points any more.** `GameService.SpendPointsAsync` charges the plan's quota and nothing else.
  When the plan doesn't cover a charge (no plan, feature not in the plan, allowance used up), it answers `Failed`, with
  `Spent = false`, the `Reason`, the current plan, and the `UpgradeSuggestions` the paywall shows. It writes no
  `Transaction` and never touches the balance. Every paid thing goes through it: downloads and paper files, the exam
  export, the AI exam analysis, practice themes, and `games/spends`. A charge must name its `ContentType`: one without
  is refused (`NotValid`) before any quota is touched (since 2026-12-18). Until then it fell to the test-download quota.
- **Points can't be turned into tokens either.** The website's old points -> $GET withdraw took the points through
  `games/spends` with no content type; once spends stopped taking points, a subscriber's quota paid for it and their
  points never dropped, so tokens could be sent again and again. The withdraw is turned off on the website, and the
  refusal above blocks it here too. XP is never money.
- **Points can't be bought.** `POST payments` without a subscription (the old top-up) is refused. Buying a plan
  (`subscriptions/plans/{id}/purchase`) is unchanged. A top-up started before the switch can still be confirmed, so
  nobody loses what they paid for.
- **Wrong answers cost nothing.** The old `IncorrectTestTimeSubmission` / `IncorrectExamSubmission` debits are no longer
  written: a leaderboard that punishes trying teaches students not to try.
- The dashboard's `user.points` (`GET dashboard`) is the user's XP, like `profiles/progress` (it read `CurrentBalance`
  until 2026-12-18).
- `ApplicationUser.CurrentBalance` and the `Transaction` ledger stay, as the history of earned points and for refunds
  of charges made in points before the switch (`RefundPointsAsync`).

Why: a score you can buy, or that drops when you download a paper, is not a fair competition. Paying is the plan's job,
and points measure effort.

## Where XP comes from

One score, from every part of Gama:

| Source (`XpSource`) | What earns it | How much |
| --- | --- | --- |
| Practice | Each right answer in the practice game, as it is answered (not at round end, so an unfinished round still counts); the perfect-round bonus | The game's own XP (see `practice-game.md`) |
| Practice | Getting right a question the player got wrong before and never right | +5 (`XpRules.FixMistakeBonus`) |
| Exams | Right answers in an online exam, and right TestTime answers | `ExamCorrectTestSubmissionPoints` / `TestTimeCorrectSubmissionPoints` per right answer |
| Exams | Finishing an exam with a better score than every earlier try of the same exam | +15 (`XpRules.BeatYourBestBonus`) |
| Contributions | An approved contribution (school review, photo, edit; post; post comment) | The admin-set contribution points |
| Contributions | A removed contribution | Its XP is taken back |
| Other | Easter eggs | The admin-set coin points |

Practice XP is booked straight to the leaderboard (`PracticeService` calls `IXpService.AddAsync`). Everything else is
booked by `TransactionService` in the same database transaction as the points row, through `XpRules.ForTransaction`:
earned types count, a `DeleteContribution` debit subtracts, and top-ups, admin adjustments, downloads and refunds count
for nothing.

`XpService.AddAsync` runs one SQL batch on the caller's own connection, so it is part of the caller's transaction and
never needs a second one:

1. Updates the user's row for this week (`LeaderboardWeeks`, unique per user and week), or inserts it. Two first-XP
   writes for the same week can race; the loser's insert hits the unique index (error 2601/2627) and it updates instead.
2. Adds to the lifetime `ApplicationUsers.Xp`. Both totals are floored at 0.
3. On the week's first XP, puts a ranked user into a group (below).

A failure is logged and swallowed: XP never blocks the answer, the approval or the payment that earned it.

## Weeks and levels

A week starts Monday 00:00 UTC, the same week as the weekly report. Levels follow the practice game's curve: level n
starts at 50·n·(n−1) XP (0, 100, 300, 600, 1,000, ...), named Newcomer (1–2), Explorer (3–4), Achiever (5–7), Scholar
(8–11), Mentor (12–15), Expert (16–20) and Legend (21+).

## Who is ranked

**Students only** (since 2026-12-18). `LeaderboardService.Ranked`: enabled users with no role other than Student, who hold
no delegated `Permission` claim and were not taken off the boards by an admin (`ExcludedFromLeaderboards`).

- **Teachers, parents, advisors, finance and admins are not ranked**, also when they hold the Student role too. A teacher's
  XP comes from approved content, which is no fair race against a student's exam answers, and a playful alias doesn't suit
  a teacher. Until 2026-12-18 only admins and staff were left out.
- **An account without any role is ranked.** Most learners never pick a role, so asking for the Student role would empty
  the boards.
- Someone not ranked still earns XP, levels and every badge but Top Scorer (it needs a weekly group). They are on no board,
  join no group and don't count for their school; `leaderboard/me` answers `ranked: false`. Whoever becomes a teacher
  during the week drops out of the group's list at once.
- The practice game's own board (`GET practice/leaderboard`) follows the same rule since 2026-12-18; before, it ranked
  every player, staff included.
- Content bots earn far more than any student (tens of thousands of approved contributions) and would hold every top
  place, so an admin flags them:


- **`ExcludedFromLeaderboards`** is set by an admin (`PUT admin/leaderboard/accounts/{userId}/excluded`). The account is
  on no board, joins no group, and gives back its seat in this week's group. `GET admin/leaderboard/accounts` lists
  the top earners with their flags, to find the accounts that aren't learners. User management shows the flag too:
  `admin/identities` returns `excludedFromLeaderboards` on each user and filters on it, so the admin panel can show a
  toggle on the user page and list every excluded account. Flag a new content account there, unless it is a
  teacher's: otherwise it leads the all-time board.
- **`HideFromLeaderboards`** is the user's own choice (`PUT leaderboard/settings`). They still earn, rank and see their
  own place and row; nobody else sees them on the Everyone board; in a group they keep their seat but show as
  "Hidden learner".

## What a person looks like on a board

Never a real name, an email, a school or an id. A public profile with a handle shows `@handle` and its photo. Anyone
else shows a stable alias ("Curious Panda 482") and an animal drawing, both derived from the user id by a fixed hash
(`XpRules.Alias` / `Animal`) so the alias can't be turned back into the id. The same rule names people on the practice
game's own board and on the old `identities/leader-board` list.

## Weekly groups

The default view. Research on student leaderboards (and Duolingo's leagues) found that one global list motivates the
top few and discourages everyone else; a small group of people at a similar level keeps a place within reach.

- 30 seats (`XpRules.GroupSize`). A user joins on their first XP of the week, never before, so only active people
  are in a group.
- They join an open group of this week, the one whose band is nearest their own (oldest first), and a new group only
  when every group is full. The band comes from last week's XP: 0, under 200, under 600, under 1,500, more. While few
  people play, that keeps them together instead of in many groups of one; as more play, groups fill and the bands sort
  like with like.
- The seat is claimed with an update guarded on `Members < 30`, retried a few times, and given back if the row was
  claimed by another request first, so a group never overfills.
- The top 5 (`XpRules.MaxZone`) finish in the badge zone, never more than half the group and none in a group of one
  (`XpRules.ZoneSize`). There is no demotion zone.
- Groups are named after space words (Nova, Comet, ...) by id.
- The `CloseLeaderboardWeeks` job (Hangfire, Mondays 00:10–05:10 UTC, hourly) closes every group of a past week:
  final place for each member still ranked, the badge zone, then the Top Scorer badges. It only touches groups not
  closed yet, so later runs only catch up after a failure. It runs before the weekly report starts at 06:00.

## The Everyone board

`GET leaderboard?period=Week|All&scope=Global|School|Country|Grade&source=All|Practice`. The top 100, ordered by XP,
then by who got there first (`LastXpAt`), then by id. For a signed-in caller it adds their place: rank, a percentile
("Top 18%"), and below the top 100 their 5 neighbours on each side instead of "#4,812".

- Scope School is the caller's profile school or the school they last joined, and that school's members. Country goes
  through the profile city. Grade is the profile board and grade. A scope the caller has no data for answers
  `scopeAvailable = false`.
- Guests get the global board only. Their answer is `Cache-Control: public, max-age=60`; a signed-in caller's is
  `private, no-store`, because it marks their own row.
- All-time ranks the lifetime `Xp`; all-time practice sums the weeks' practice XP.

## Schools

`GET leaderboard/schools` ranks schools by this week's average XP per active member (at least 3 active), so a big
school doesn't win by size. A member is anyone with the school as their profile school or in `SchoolMembers`. Only the
school is named.

## Badges

Six families of three tiers (bronze, silver, gold), codes `{family}-{tier}`. Earned badges are stored in `UserBadges`
(unique per user and code), so a badge, once earned, stays.

| Family | Counts | Goals |
| --- | --- | --- |
| School Guide | Approved school contributions | 1 / 5 / 20 |
| Exam Geek | Finished online exams | 1 / 10 / 50 |
| Forum Helper | Approved post comments and exam question reviews | 5 / 25 / 100 |
| Content Creator | Approved posts and own published past papers | 1 / 10 / 50 |
| Quiz Master | Longest practice streak, in days | 3 / 7 / 30 |
| Top Scorer | Weeks in a group's badge zone / a group win / 5 weeks in the zone | 1 / 1 / 5 |

`BadgeService.EvaluateAsync` records whatever a user has reached: on `GET badges/me`, for each badge-zone finisher in the
close-week job, and before each weekly report. `IsNew` stays true until `POST badges/seen`, so the site plays the
unlock moment once.

## Weekly report

The report carries a "Your place" section from `LeaderboardWeeks` and `UserBadges`: the final place in the group and
the badge zone, the week against the week before, a personal best, the level, and the badges earned. The subject and
headline lead with the best of it (a group win, the badge zone, a best week ever, a new badge). New badges are counted
from the week's Monday 06:00 UTC to the next, so a badge the Monday close job gives lands in the report of the week it
was won, and in no other. Only the user's own numbers: nobody else in the group is named. See `notifications.md`.

## Backfill

The `AddLeaderboard` migration fills `ApplicationUsers.Xp` and past `LeaderboardWeeks` from the ledger: earned types
(easter eggs, right test and exam answers, approved contributions) less removed contributions, plus the practice game's
`PracticeDays.Xp`. Top-ups, downloads, admin adjustments and the old wrong-answer debits are left out. Past weeks get
no group: groups start with the release. Checked against production's data read-only before release: about 5.5
thousand week rows for about 3 thousand users.

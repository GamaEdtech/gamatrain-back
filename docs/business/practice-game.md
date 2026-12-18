# Practice game (daily 5 minutes)

(Since 2026-12-07.) A game that turns the exam question bank into a short daily habit: a student picks a level and a
subject of the GAMA board, plays rounds of 10 questions, and aims for 5 minutes of practice a day. XP, levels, a daily
streak, badges, a weekly leaderboard and themes for the game world keep them coming back; an opt-in evening email
reminds them before the day is gone.

The game page (`/game/alpha` on the frontend) is **not linked from anywhere yet**, on purpose: it is reached by its URL
until the product decides where it goes.

Code: `PracticeService` (+ `.Shop`, `.Reminders`, `.Stats` partials), the pure rules in `PracticeRules` (tested in
`PracticeRulesTests`), the email in `PracticeEmailBuilder`, tests of the service in `PracticeServiceTests`. API:
`PracticeController` (`api/v1/practice`) and the admin `PracticeController` (`api/v1/admin/practice`), see
`docs/api/endpoints.md`.

## Questions

The game plays the existing `ExamQuestions`, nothing is authored for it. A question is playable when it is confirmed
(`Status = 1`), four-choice (`Type = 1`), has a `TrueAnswer` of 1-4 and has text. The game plays
**only the GAMA board** (Gamatrain's own curriculum, the one `IsMaster` board, when enabled): the player never picks a
board, and the server adds the board to every query itself, so a grade or subject id of another board plays nothing. The
catalog (`GET practice/catalog`) lists the GAMA board's qualifications, then with `qualificationId` that qualification's
syllabi, each with its count of playable questions (cached 30 minutes). Without a master board the catalog is empty and
a round is `NotFound`.

A round (`POST practice/rounds`) picks 10 questions from the chosen level (the narrowest one sent):

- up to 3 **review** questions: ones the player answered wrong and hasn't answered right since (marked `isReview`);
- the rest **fresh**: never answered right in the last 14 days; if the subject runs short, older ones repeat.
- Order: ordinary questions shuffled first, then the **boss** questions (a picture, a formula, long text or a long option;
  `PracticeRules.IsBoss`, which the frontend mirrors to show them as a full card instead of answer blocks). A boss is
  worth double XP.

The round's questions come **without their answers**. `POST practice/rounds/{id}/answers` checks the choice on the
server and only then returns the right option and the explanation (`AnswerFull`). A question is answered once per
round (unique `(RoundId, QuestionId)`): the same answer sent again (a retry after a lost response, a reloaded page) gets
the first answer's saved outcome back with `repeated: true`, whatever choice it carries, and earns nothing twice, only in the caller's own round, and only for 6 hours
after it started. The client can't send XP or a score, only a choice and the seconds it took.

## XP, levels, goal and streak

- **XP per answer**: a wrong answer 1 (for trying); a right one 10, +2 per combo step (up to 5), +2 per question
  level above 1 (up to 3), +3 when answered within 10 seconds; ×2 for a boss.
- **Bonuses**: +50 when the day's goal is met, +30 for a perfect round (every answer right, at least 5 answers).
- **Levels**: level n starts at 50·n·(n−1) XP (0, 100, 300, 600, 1000…).
- **Daily goal**: 5, 10 or 15 minutes (default 5), counted from answer time, each answer counting at most 60 seconds
  so a tab left open doesn't fill it. Days follow the player's time zone (sent by the browser, an IANA id; UTC when
  unknown), one `PracticeDays` row per player and day.
- **Streak**: days in a row the goal was met. A **freeze** (earned every 7th streak day, at most 2 held) covers one missed
  day automatically. The shown streak is 0 once the missed days are more than the freezes held.

Game XP is **separate from points** (`CurrentBalance`): it can't be spent, and points can't buy XP.

What the client still reports itself is the **seconds** per answer (capped at 60) and, once a subject runs out of fresh
questions, it sees repeats whose answers it learned earlier. So a determined player can reach the daily goal or XP faster
than honest play. That is accepted on purpose: XP, levels and streaks buy nothing (premium themes need a purchase or a
plan, never XP), so the worst case is a higher place on the weekly board.

## Badges

Computed from the player's counters, nothing stored: first round, 3/7/30-day streak, a flawless round, a 10-answer
combo, 100/1,000 right answers, level 5/10. `finish` returns the ones just earned; finishing a round twice changes
nothing.

## Themes (the paid part)

Themes change the look of the game world. Free and earned ones cost nothing:

| Id | Code | Opened by |
|---|---|---|
| 1 | `meadow` | everyone |
| 2 | `ocean` | level 3 |
| 3 | `sunset` | a 7-day streak (longest) |
| 4 | `snow` | level 8 |
| 5 | `space` | premium (300) |
| 6 | `neon` | premium (300) |
| 7 | `candy` | premium (200) |

A premium theme is **pay-once content** (`PurchasableContentType.PracticeTheme`, `ContentId` = the theme id, see
`docs/business/exams-and-content.md`, "Pay-once content"): `POST themes/{code}/purchase` charges through
`IContentPurchaseService` like any other purchase — the `PracticeTheme` plan feature's quota (never points, since 2026-12-17: points are XP only) — and
an owned theme is never charged again. **Any active plan opens every premium theme** without a purchase
(`includedInPlan`), so the themes add a reason to subscribe without taking anything from subscribers. The ids are what
a purchase records: never renumber or reuse one.

## Scenarios

(Since 2026-12-07.) A question can be told as a **mission**: one `PracticeScenarios` row per question holds a short story
(`Mission`, plain text, up to 400 characters), what the robot fixes or opens (`Target`: `reactor`, `door`, `rocket`,
`portal`, `bridge`, `cauldron`), what the four options turn into (`Item`: `canister`, `key`, `crystal`, `gear`, `potion`,
`battery`) and a line for the right answer (`Success`). The game draws every target and item itself, so only those codes
are allowed (`PracticeRules.ScenarioTargets`/`ScenarioItems`); a new one needs its drawing in the frontend first.

The question itself never changes: the option texts are printed on the items, the original question is shown under the
mission, and the answer is checked exactly like any other. A scenario is **optional and never blocks a question**:

- a question with a `Confirmed` scenario plays as a mission;
- one without (or with one in `Review`/`Rejected`) plays as answer blocks (`Rejected` is "taken off the game");
- a boss question plays as a boss card whatever it has, because its options don't fit on an item.

Nothing runs per play: scenarios are written once, ahead of time. The admin API (`admin/practicescenarios`, delegable to
a content writer or reviewer) lists the GAMA-board questions that could get one (`candidates`: no scenario yet, no boss,
never the answer), saves one (`PUT {questionId}`) and confirms or rejects it.

**Live first, reviewed after.** A save is `Confirmed` (played from the next round) unless it sends `confirm: false`, so the
AI writer's scenarios go live at once and a reviewer works on what students already see (the admin page opens on the
live list). For each one the reviewer can:

- **take it off the game** (`review?approve=false` → `Rejected`; the question plays as answer blocks again), or put it back;
- **leave a comment without taking it off** (`PATCH {questionId}/feedback`: `comment` up to 500 characters and a priority,
  `Low`/`Normal`/`High`, smart enum `PracticeScenarioPriority`). The status doesn't change: it keeps playing. An empty
  comment clears it.

The AI writer runs outside this backend, as a service account with the `PracticeScenarios` endpoint grants, and only
through this API. It writes for a question only when its options are short things (an option over 60 characters is a
statement, not something to carry, and "which statement is correct" / "how many of the following" questions are left
out), skips what it can't honestly tell as a story, and never asks about a skipped question again: skipped questions
just stay answer blocks. Because they never get a scenario, it pages through `candidates` with `afterId`, one subject at a time in turn
(`syllabusId`), so every subject gets missions early instead of one subject after another in id order. `candidates` reads
past boss questions in chunks until it has enough (or reaches the end): in formula-heavy subjects (physics, geometry)
nearly every question is a boss, so most of those subjects' questions never get a mission.

Commented scenarios form the **rewrite queue** (`GET ?feedback=true`): highest priority first, then the oldest comment.
The writer reads it before the candidates and rewrites each one from its comment; saving the rewrite (`PUT`) clears the
comment, so it leaves the queue. A comment can be left on any scenario, a taken-off one included, so a rejected story can
be rewritten instead of deleted. The admin page is `/admin/practice/scenarios` (not linked from the menu yet).

## Leaderboard

`GET practice/leaderboard`: this week's (Monday 00:00 UTC) top 20 by XP earned, and the caller's rank. Players are
shown like on the site's leaderboard (since 2026-12-17): the `@handle` of a public profile, else an alias such as
"Curious Panda 482"; "Hidden learner" for someone who hid themselves. Never a real name, email or id (until 2026-12-17
it showed the first name and last initial). Only students are ranked (since 2026-12-18, `LeaderboardService.Ranked`): a
teacher or staff member who plays gets their `myXp` but no `myRank` and no row.

**The game's XP is also leaderboard XP** (since 2026-12-17). Each answer's XP is booked to the shared leaderboard as it
is answered (`IXpService.AddAsync`, source Practice), so an unfinished round still counts, and so is the perfect-round
bonus. Getting right a question the player got wrong before and never right adds 5 XP
(`PracticeAnswerResultDto.FixedMistake`). The site's leaderboard has a Practice filter for this XP alone. See
`docs/business/leaderboard.md`.

## Reminder email

An evening email for players who asked for it, modelled on the weekly report (`docs/business/notifications.md`):

- **Opt-in**: `PracticePlayers.Reminders` is false until the player turns it on (`PUT practice/settings`); every email
  carries a one-click stop link (`GET practice/unsubscribe`, Data Protection token, purpose
  `PracticeReminderUnsubscribe`, never expires; the frontend unsubscribe page passes `type=practice-reminder`).
- **Off unless the server allows it**: `PracticeReminders:Enabled` is false in the tracked file and in code, so sandbox
  and staging never email real users; admins can pause it without a deploy (`PracticeRemindersPaused`, its own admin
  endpoint).
- **When**: the hourly `SendPracticeReminders` job sends at 18:00 in the player's time zone, at most once a day
  (`PracticeReminderLogs`, unique `(UserId, Day)`, written before sending and removed if the send fails), never once
  today's goal is met. Which one:
  - a live streak → *streak at risk* ("Your 6-day streak ends at midnight");
  - played in the last 3 days → *daily goal* ("5 minutes today in Biology?");
  - exactly 7 days away → one last *come back*; then nothing, so a player who left isn't chased.
- **Content**: the streak or goal, today's progress, one short teaser question from their subject (no answer), the
  level, and a big "play" button to the game. No points, prices or account data.
- `TestRecipients` (user ids) limits sending to those users for QA; `MaxSendsPerRun` caps one run.

## Admin statistics

`GET admin/practice/stats?days=30` (Admin role, not delegable): players (all, new, active today/7/30 days), rounds,
answers, accuracy, goal completion, minutes per active player, D1/D7 retention, streak buckets, reminder opt-ins, sent
reminders and how many came back to play within 6 hours, theme purchases and equips, the most played subjects and the
hardest questions (at least 5 answers). `GET/PUT admin/practice/reminders/status` shows and sets the pause;
`GET admin/practice/reminders/preview?userId=` builds the email a player would get today without sending it (`kind` empty
when none is due today; the daily-goal email is shown then).

## Tables

`PracticePlayers` (one per player: XP, streak, freezes, goal, time zone, reminders, theme, last selection, counters),
`PracticeRounds`, `PracticeAnswers`, `PracticeDays`, `PracticeReminderLogs`. See `docs/database/schema.md`.

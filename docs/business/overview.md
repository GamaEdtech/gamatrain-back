# GamaEdtech Business Domain Overview

GamaEdtech (Gamatrain) is an ed-tech platform combining a crowdsourced school
directory, learning content, gamified points, and crypto-based monetization.
The backend is a layered ASP.NET Core API (`src/Application/Service/`
implements the business logic behind `src/Application/Interface/`; entities
live in `src/Domain/Entity/`; business vocabulary is encoded as smart enums
in `src/Domain/Enumeration/`). This folder documents the *business* domains;
see `ANALYZE.md` (repo root, untracked local analysis doc — may not be present in every
checkout) for a technical/architecture deep-dive and known code-quality issues.

## School Directory & Reviews

The core product: a searchable directory of schools (`School` entity,
`SchoolService.cs`, ~2076 lines) with geospatial search (NetTopologySuite
`Point`/`geography` distance ordering), multi-dimension parent reviews (8
sub-ratings averaged per `SchoolComment`), photos, tags, and curriculum-board
associations. Most public edits (new schools, comments, images, issue
reports) flow through a generic **Contribution** approve/reject workflow
rather than direct writes, with an optional per-user auto-confirm permission.
A separate Hangfire job computes an internal ranking `RankScore` used only for
country/state/city ordering and is not exposed publicly — this is a
deliberately distinct concept from the public 0-5 `Rating` (real review
average). See `docs/business/school-scoring-analysis.md` for the full history
(the two were previously conflated; now fixed). Full detail:
`docs/business/schools-directory.md`.

## Content / Posts

A post subsystem (`Post`, `PostComment`, `PostTag`, `Tag` entities,
`PostService.cs`) with a status-based moderation flow (`Status` on `Post`/
`PostComment` — not the Contribution workflow used by schools): anyone can post,
posts/comments are held in `Review` for admin approve/reject (or auto-confirmed
via a claim/setting) before becoming visible, with captcha enforcement at the
controller layer for comments. Detail:
`docs/business/exams-and-content.md`.

## Exams & Curriculum

A curriculum hierarchy (`Board` → `Grade` and `Subject` in a many-to-many
relationship, `Subject` ↔ `Topic` also many-to-many) backs a `Question`
bank and two distinct submission-tracking mechanisms: `TestSubmission`
(one graded answer to one practice question) and `ExamAttempt` (one
attempt at an exam with its score, time and, once given, its points
(`PointsDate`); `ExamSubmission` held the points until 2026-12-09). Detail:
`docs/business/exams-and-content.md`.

## Gamification & Points

A ledger-style points system (`Transaction` entity, `TransactionService.cs`)
where every balance change is an immutable, linked-list transaction
(`PreviousTransactionId` → `CurrentBalance`), protected from concurrent
double-writes by a unique constraint plus a single retry. Points are earned
via successful contributions, correct exam/test answers, payments, and
admin adjustments (`TransactionType` enum), and spent on downloads. A
separate `VotingPower` table held on-chain governance token weight per
wallet/proposal (DAO-style voting); its API was removed on 2026-11-23 and only the table is left.
`Reaction` (like/dislike) and `ContributionService` round out the
engagement/reward loop. Detail: `docs/business/payments-and-points.md`.

**Practice game (2026-12-07).** A daily 5-minute game on the exam question bank: rounds of 10 questions checked on the
server, game XP and levels (separate from points), a daily goal and streak with freezes, badges, a weekly leaderboard,
themes (earned, or premium as pay-once content / with any plan), an opt-in evening reminder email and admin statistics.
Detail: `docs/business/practice-game.md`.

## Payments & Subscriptions

Until 2026-12-17 users could top up their points balance (points are leaderboard XP now and can't be bought, see
`docs/business/leaderboard.md`) by paying via a custom "GamaTrain"
Solana on-chain gateway (or Stripe) — `PaymentService.cs` creates a pending
`Payment` and later verifies it against the chain (memo/destination/
currency/amount checks) before crediting points. Payment verification has
known hardening needs — see `docs/business/payments-and-points.md` (details
kept in an internal, non-public review document rather than this repo).

Separately, `SubscriptionPlan` defines purchasable plans that grant fixed
per-feature quotas (not points) — buying one reuses the same Payment/gateway
checkout, but verification activates a `UserSubscription` and snapshots its
quota instead of crediting the points ledger. Detail:
`docs/business/subscriptions.md`.

Teachers can join an invite program (2026-10-21): users who sign up through a teacher's invite link
earn that teacher a locked percent of every subscription payment they make, paid out through the
commission payout flow. Detail: `docs/business/referrals.md`.

Admins get a dashboard (2026-10-22) with what is waiting for them (unread contact us, content to review, payouts), sign-ups,
revenue, subscriptions and the invite program. Detail: `docs/business/admin-dashboard.md`.

## Support

A ticket system (`Ticket`/`TicketReply`, `TicketService.cs`) supporting both
authenticated and anonymous submissions (with captcha), inbound-email
ingestion that matches replies to tickets by subject-line ticket number, and
simple read/unread tracking in place of a formal status/priority workflow.
Detail: `docs/business/support-and-social.md`.

## Identity & Social

ASP.NET Core Identity-based registration/login (`IdentityService.cs`, ~1937
lines) with a custom opaque bearer-token scheme layered on top of Identity's
cookie auth, flag-based `Role`s (Admin/Teacher/Student/Advisor/Finance), and
a lightweight social layer: `Experience` (a user's school affiliation
history), `Connection` (follow/unfollow with two-way confirmation),
`Message` (direct messages), and `LoginHistory` (per-login audit trail).
Detail: `docs/business/identity-and-access.md` and
`docs/business/support-and-social.md`.

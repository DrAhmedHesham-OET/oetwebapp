# Free Practice Campaign (Black Friday 2026)

> **Superseded in part on 11 Nov 2026:** the allowance is now 6 weighted credits (Listening 1, Reading 1, Writing letter 2, Speaking card 2), the limit state has new copy, and the OFF/ON switch is replaced by a campaign manager (create, schedule, activate, pause, resume, end, audience choice). Read `docs/FREE-PRACTICE-WEIGHTED-AND-CAMPAIGNS-2026-11-11.md` first; this file keeps the original design record and the production activation log.

Owner brief: `OET_Black_Friday_Free_Practice_Faisal_Implementation_Spec_10Nov2026.pdf` (10 Nov 2026). Target launch 15 Nov 2026.
Status: built and live in production (release `da73b3980`, Build images + Deploy production green, migration applied), **OFF by
default**. Not tested - owner QA. Nothing is enabled until the owner switches it ON.

## What it is

One shared promotional allowance of **8 attempts** across Listening, Reading, Writing and Speaking, taken **before** any paid
entitlement and never touching one (no paid credit, expiry, discount, freeze, mentor counter or free-sample rule changes).
It sits beside the billing system, not in it. The candidate never sees a number: no counter, toast, badge, email or "credits" text.

## Rules (server, UTC, one gatekeeper: `FreePracticeService`)

- **Window.** The first free attempt opens a window. A partly used window refreshes 24 h after that first attempt. When the 8th
  attempt is used, a cooldown starts at that exact moment and ends 24 h later (it overrides the refresh time). Never midnight; no
  top-up on login, refresh, restart or purchase. (`FreePracticeService.Evaluate`.)
- **Audience (derived, so an old account can never be re-granted).** Wave 1 (the first-ever ON) covers every learner account plus
  anyone who registers while it is ON. Every later ON is a new wave that covers only accounts created at or after that ON.
  Accounts registered while OFF, or in an earlier wave, never qualify again.
- **Routing.** 0 resume (a key already funded keeps its funding, whatever the switch says) -> 1 promotional (atomic, per-account
  advisory lock, idempotent per attempt key) -> 2 paid fallback (existing logic, untouched) -> 3 no access: a covered account that
  is cooling down gets the free-limit message (HTTP 402 `free_practice_limit`), everyone else the normal paywall.
- **Compensation.** If the attempt cannot be created, the unit is given back (`ReleaseAsync`). Finished or abandoned attempts are
  never refunded.
- **Allowance and window length** are backend tunables (`free_practice.allowance` = 8; Admin > Settings > All backend tunables). Fixed at
  8 / 24 h for the launch. Since 5 Dec 2026 the window is a day, week or month chosen per policy on the campaign page, and
  `free_practice.window_hours` is replaced by `free_practice.window_period` (the period pre-selected for a new campaign): see
  `FREE-PRACTICE-PERIODS-COHORTS-EXCLUSIONS-2026-12-05.md`.

## Where each skill is charged

| Skill | Point and attempt key | File |
| --- | --- | --- |
| Listening (exam, part practice, legacy JSON paper) | at the new attempt (resume returns the open attempt first); key = attempt id | `ListeningLearnerService` |
| Reading (exam, learning, part, drill, mini-test, error bank) | at attempt creation; key = user + paper + mode + scope + 30 s bucket (a double click shares one unit) | `ReadingAttemptService.StartInModeAsync` |
| Writing, Computer-Based | at the start gate; key = the start reference (`writing-v2:...`), a zero-unit `free_practice` hold is placed under it so the grade adopts it | `WritingEntitlementService.AuthorizeStartAsync` |
| Writing, Paper-Based | at upload acceptance (`SubmitAsync`), not at start; same start reference, so a re-submit never spends twice | `WritingPaperService` |
| Speaking practice card (Live Virtual Patient) | at card reveal (`FinishWarmupAsync`); key = `practice:{sessionId}`; zero-unit hold under it | `SpeakingSessionService` |
| Speaking AI exam (two cards) | one unit for the whole exam at Card A's reveal; key = `exam:{id}:promo`; both cards point at it | `SpeakingExamService` |

Paper access (`ContentEntitlementService.AllowAccessAsync`) lets a covered account open papers while a unit is available; while
cooling down the start call answers with the free-limit message, and the Listening / Reading lists do not show a paywall lock for it
(`ContentEntitlementService.MayAttempt`). Mock attempts, permanent free samples and mock sections are untouched.

## Data (migration `20270310090000_FreePracticeCampaign`, additive, tables empty and campaign OFF until used)

`FreePracticeCampaigns` (switch), `FreePracticeActivationWaves` (immutable history; only the OFF stamp is added),
`FreePracticeEnrolments` (unique per account; the first ON enrols every existing learner in one transaction and audits it),
`FreePracticeWindows` (per account), `FreePracticeUsages` (promotional ledger + attempt funding record, unique per attempt key,
no assessment content). Paid and permanent-free attempts keep their own existing records (paid references, free-sample claims);
only promotional funding is recorded here.

## Admin

Admin > People & Billing > More > **Marketing: Free practice campaign** (`/admin/marketing/free-practice`). Read needs billing read;
the switch needs system admin and a confirmation that states the wave-specific effect. Read-only diagnostics: current wave id, ON
time, attempts by skill, unique users, attempts given back, cooldown windows (UTC) and the full switch history. API:
`GET /v1/admin/free-practice`, `POST /v1/admin/free-practice/switch` (`{ enabled, confirm }`, idempotent).

## Candidate copy (only when a new attempt is refused)

Corrected 10 Nov 2026 (Faisal's corrections PDF, section B). Card title "Today's free practice limit reached". Body "You have reached
your free practice limit for today. You can resume free practice on {next_available_local_date} at {next_available_local_time}." and
a live line "Free practice resumes in: {HH:MM:SS}". Buttons: View Subscription & Packages (`/subscriptions`), Back to Practice. No
number, count or "credits" wording. The card is shown only on the next attempt to start a new session after the allowance is used (or
an exhausted-state practice entry), never to an account that can continue on a matching paid package.
The countdown is the server's `returnAt - serverNow`, ticked by the browser's monotonic clock; the date and time use the device time
zone. Shared modal: `components/domain/InsufficientCreditsModal.tsx`; server copy and the identical title: `FreePracticeLimit`.

Paid balances are NOT hidden: a covered learner who has purchased credits or unlimited access still sees that real paid balance
(dashboard, My Subscription, the Writing format picker and paper start dialog). Only the promotional allowance is invisible, so a
start the allowance funds never says "1 credit" or "uses 1 letter from your balance".

## Upgrade call to action

The learner home shows ONE button, "Explore Upgrade Options", to the Subscription & Packages catalogue (`/subscriptions`) instead of
the former "Upgrade to ... pay GBP 35" button. The catalogue shows each tier with live server prices and, on every card of a learner
who holds an upgradeable course, either "Upgrade for GBP X" (the difference, from the held bundle's own tiers or the server's Classic
pairs) or "New purchase at the full price. No upgrade credit applies." GBP 35 can only appear for the Classic 105 to Full 140 pair
because it is the live price gap of that server pair. A purchase or an upgrade never touches the promotional allowance.

## Self-check and what stays manual

Admin > Marketing > Free practice campaign > **Run self-check** (`POST /v1/admin/free-practice/self-check`; admin click only, writes
nothing, never CI). It runs the brief's own examples through the real pure rules (`FreePracticeRules`): scenarios 01, 02, 04, 05
(13:27:00 return, no 09:00 refresh, no midnight reset), 06 (24 h refresh from the first use), 11, 12, 13 (wave audiences, the brief's A to F
example), 14 (no early top-up), 17 (compensation lifts the cooldown, an older window is untouched) and the exact limit copy and wording.
It then audits the live tables (D01 to D06: one open wave, wave numbering, window bounds, cooldowns backed by ledger attempts,
enrolments, wave links). Scenarios that need real attempts on a live account stay the owner's manual UAT: 03 (no number visible on
screen), 07 to 10 (paid balances and OFF behaviour end to end), 15 (two devices at once; the guard is a per-account Postgres advisory
lock plus unique indexes), 16 (paper upload), 18 to 20.

## Funding records

`FreePracticeUsages` holds every attempt of an active wave by source: PROMO (spends a unit), PAID and PERMANENT_FREE (recorded by
`RecordFundingAsync`, never touching a window). A paid or permanently free key is never re-funded by the campaign (resume continues
on its original source). Nothing is written while the campaign is OFF.

## Not covered (deliberate)

- Legacy Listening paper attempts (`POST /v1/listening/attempts`) are covered at create and submit. The legacy Writing attempt
  (`POST /v1/writing/attempts`, no page calls it), Speaking drills and mock exams stay on their paid gates.
- Fail-open: any fault inside the campaign layer answers "not covered" (logged) so a learner can still start on the paid path;
  while the switch is OFF a start costs one cheap read and no transaction.
- `GET /v1/free-practice/coverage` (`{ covered }`, a flag only) lets the Speaking role-play page hide its static "1 card = 2 credits"
  line while the campaign covers the learner; Writing uses the `freePractice` flag on its availability response.
- No automated QA exists (owner directive 2026-10-06). The switch must stay OFF until the Writing, Speaking and Listening/Reading
  flows are validated end to end. The first ON is one-way: it opens Wave 1 for every existing account, so it must not be used as a test.

## Production activation (10 Nov 2026)

- The owner ordered the campaign ON in production. Admin self-check run first: 20 of 20 PASS (21:27:59 UTC).
- Switched ON at **10 Nov 2026, 21:28:32 UTC**: Wave 1 `fpwave-614ceb9b7ded4b2db8c2271a48dfe075`, audience All accounts (first activation), 841 accounts enrolled, by the admin account. Self-check again with a live wave: 20 of 20 PASS (21:28:47 UTC), D01 to D06 live audits clean.
- Not run by an agent: the learner-side cases B-01 to B-11 (they need signed-in controlled test learners; an agent may not create accounts or enter credentials on production). They remain owner QA on the live campaign.
- Rollback: Admin > Marketing > Free practice campaign > Switch OFF. A later ON covers only accounts registered after it.

# Free practice: 6 weighted credits, the limit state and the campaign manager (11 Nov 2026)

Owner brief: `OET_Black_Friday_6_Credits_Admin_Audience_Control_Faisal_FINAL_V2_11Nov2026.pdf` (sections 01 to 05 and Addendum A).
It replaces the equal-cost, 8-attempt promotion of `docs/FREE-PRACTICE-CAMPAIGN-2026-11-10.md`. The campaign was already live
(Wave 1, switched ON 10 Nov 2026 21:28:32 UTC, all accounts, 841 enrolled), so everything here was applied **in place**: no OFF/ON,
no re-enrolment, no change to Wave 1's audience or cohort. **Not tested by an agent: owner QA** (see "What stays manual").

## Root cause of the "7 activities = 7 units" report

`FreePracticeRules.ConsumeUnit` added `Used + 1` for every start, whatever the skill, and the tunable `free_practice.allowance`
was described as "attempts". An owner trial of 3 Reading + 2 Listening + 1 Writing + 1 Speaking is 3 + 2 + 2 + 2 = 9 credits under the
approved prices but was charged as 7 units of 8. The fix is a weighted debit, not a smaller number.

## The accounting rule (server, UTC; `FreePracticeRules`, `FreePracticeService`)

| Activity | Units from the promo pool |
| --- | --- |
| Listening exam / eligible practice | 1 |
| Reading exam / eligible practice | 1 |
| Writing letter (Computer or Paper) | 2 |
| Speaking card (practice) | 2 |
| AI Speaking exam (two cards) | 4, reserved whole at Card A so Card B can never be refused |

- Costs come from `AiGradingCreditCost` (the website billing source): `ListeningExam`, `ReadingExam`, `CreditsPerWritingActivity`,
  `CreditsPerSpeakingActivity`, exam = card x `SpeakingExam`. There is no second price list, and the admin rate card is read-only.
  The cost is derived from the skill and mode the server is starting; a client never supplies it.
- **One flexible pool of 6 units per window**, any mix of skills. The next activity is allowed only when remaining units >= its cost.
- **The whole cost must fit.** With one unit left a Letter or Card (2) is refused whole and the last unit is kept; a Listening or
  Reading activity (1) still starts. No split funding with a paid wallet. The refusal is not "exhausted": it carries the normal
  window end and a `partial` flag, and the candidate message says so.
- Paid fallback, unlimited access and permanent free samples are unchanged (priority 0 resume, 1 promotional, then paid).
- **Idempotent.** The ledger is unique per campaign and attempt key; resume, refresh, retry and a second device reuse the row. A
  failed attempt creation gives back exactly the units it was charged (`FreePracticeUsage.Units`); never twice, never below zero,
  never from an older window. Two devices cannot overspend (advisory lock per account).
- **Window.** The first debit opens a window; an incomplete window refreshes 24 h after that debit; the debit that uses the sixth unit
  starts a hard 24 h cooldown at that exact moment. UTC on the server, the candidate's own time zone in the UI. No midnight reset.

## Grandfathering and the rollout safeguard

Every allowance window stores the immutable **policy version** it started under (`FreePracticeWindows.PolicyVersion`, ledger rows too).
Migration `20270311090000_FreePracticeWeightedPolicy` (additive, defaults on every new column):

- Version 1 = the launch rule (8 attempts, one unit each). Every window already open stays on it: it finishes its original window or
  cooldown with no retroactive debit and no surprise lockout.
- Version 2 = 6 units, Listening 1, Reading 1, Writing 2, Speaking card 2, exam 4. New windows (after a reset, a cooldown end or a
  first use) start under it immediately after deployment.
- The live campaign row is backfilled in place (name "Black Friday 2026 free practice", state `active`, audience `BOTH`); its wave,
  cohort, enrolments, ledger and windows are untouched. PAID and PERMANENT_FREE ledger rows are set to 0 units (they spent none).
- A policy edit (below) behaves the same way: new windows only.

## Campaigns (Addendum A)

States `draft` -> `scheduled` -> `active` <-> `paused`, and `ended` (final). One campaign is active at a time. Pure transitions are
`FreePracticeRules.Transition`.

| Audience | Rule (derived from the activation timestamp, `FreePracticeRules.InAudience`) |
| --- | --- |
| New registrations only | account created at or after the activation timestamp |
| Existing learners only | account created before it; later accounts never join (cohort captured at launch) |
| Both: existing + new | every existing learner at launch plus every learner registered while active |

Staff and anonymous visitors are never eligible (only learner accounts are loaded). Black Friday's stored values map exactly:
`FIRST_ALL` = Both, `LATER_NEW_ONLY` = New only.

- **Create** (draft): name, audience, credits per window, window length, optional start and end. No notification is ever sent.
- **Review before activation** (`POST .../preview`): existing accounts covered, whether new sign-ups qualify, credits, window, the
  activation time (a scheduled start is the audience cut-off), the immediate effect, and a conflict if another campaign is active.
  Activating needs `confirm: true` and the audience the preview showed.
- **Schedule / end**: a scheduled campaign opens itself when read after its start and keeps the scheduled instant as its cut-off; an
  active one closes itself at its end (lazy, race-safe, no clock worker).
- **Pause** keeps the wave open: same cohort, same usage, same windows; **Resume** mints nothing. **End** closes the wave and is final.
  The audience cannot change after activation. Name and end time can be edited while running.
- **Policy** (`PUT .../policy`): allowance and window as a NEW immutable version with a preview (old/new, effective time, how many
  windows are open and when the last ends, warnings such as "a two-card exam needs 4"). **Rollback** copies an old version as a new one.
  The two backend tunables are now only the defaults pre-filled for a new campaign.
- The old OFF/ON switch (`POST /v1/admin/free-practice/switch`) is **removed**: its OFF then ON created a new-registrations-only wave
  and dropped every older account, which the brief names as the wrong way to change an allowance.

## Admin (Admin > People & Billing > More > Marketing > Free practice campaign)

Campaign list and manager; status, schedule and audience; policy panel with the read-only rate card and the version table; diagnostics
(unique users, credits by skill, by funding source and by day, cooldowns, given-back credits, open windows); optional Writing/Speaking
alert (tunable `free_practice.alert_writing_speaking_units_24h`, warns only); commercial diagnostics (limit-state impressions,
package-button clicks, repeat users, checkout and purchases after the limit, revenue, AI cost estimate); ledger reconciliation (every
open window equals its ledger rows, weighted units); waves; audit trail; read-only per-account support audit (windows, ledger, next
eligible time); sanitised campaign CSV (no account, no assessment content); and the self-check. Reads need billing-read; every write
needs a system administrator and is audited (`AuditEvents`, resource `FreePracticeCampaign`).

API (`/v1/admin/free-practice`): `GET /`, `GET /campaigns/{id}`, `POST /campaigns`, `PUT /campaigns/{id}`, `POST /campaigns/{id}/preview`,
`/activate`, `/pause`, `/resume`, `/end`, `POST /campaigns/{id}/policy/preview`, `PUT /campaigns/{id}/policy`, `POST .../policy/rollback`,
`GET .../ledger`, `GET .../export`, `GET /accounts?query=`, `POST /self-check`.

## Candidate experience (section 03)

One dedicated state at every Listening, Reading, Writing and Speaking start point (`components/domain/FreePracticeLimitPanel.tsx`,
used by `InsufficientCreditsModal` and `ContentLockedNotice`): title **Keep your momentum going**, "You've reached today's free
practice limit. Your free practice returns on {local date} at {local time}.", a live **Free practice resumes in: HH:MM:SS**
countdown from the server's `returnAt - serverNow`, primary **Continue Practising - Explore Packages** (`/subscriptions`),
secondary **Back to Practice**. The countdown is `role="timer"` with no per-second announcement. When one unit remains and the
activity costs two it says the activity needs more free practice than is left and a shorter activity can still start, and the Listening
and Reading lists stay available. Paid users skip it whenever the activity can continue on a paid or unlimited entitlement. No credit,
count, cost, toast, progress or promotional balance appears anywhere; paid balances stay visible. The panel's impression and button
click are counted in aggregate (`free_practice_cta_impression`, `free_practice_cta_click`).

## Self-check map (admin click, writes nothing, calls no provider)

`W01` six Listening / three Letters, `W02` mixed 1/1/2/2 and the owner's 9-credit trial, `W03`/`W05` one unit left and no split, `W04`
Card 2 and exam 4, `W06` exact give-back, `W07`/`W07b`/`W08`/`W09` limit copy, countdown, partial message and no numbers, `W10`
grandfathered 8-attempt window then 6 weighted units, `W11` edit applies to new windows only, `W12` ledger equals window, `05`/`05b`/`06`/
`14a`/`04c` the timing rules, `01`/`11`/`12`/`13` the original waves, `AUD-01` to `AUD-08` the audiences, pause/resume, new campaigns,
Wave 1 and the state machine. Live audits `D01` to `D08`: one active campaign, wave per state, windows within their own allowance,
open windows equal their ledger rows, enrolments and policy references present, committed promo attempts carry units.

## What stays manual (owner QA)

W04's two-card flow on a real account, W05 against a real paid wallet, W06 double-click, two devices at once, resume, paper
resubmission and a failed start, W07/W08 the screens on a phone and desktop, W09 a click-through for stray numbers, W11 on staging, and
AUD-04/AUD-08's endpoint behaviour (preview + confirmation, role permissions, no notification) on a real session. The service makes the
concurrency cases safe with a unique ledger key and a per-account lock, which a pure check cannot show.

## Rollback

Pause from the admin page (reversible, same cohort). A bad policy edit: roll back to the previous version (a new version copying it).
A bad release: `gh workflow run production-deploy.yml -f sha=<previous-sha>`; the migration is additive and the previous build keeps
working against it (every new column has a default).

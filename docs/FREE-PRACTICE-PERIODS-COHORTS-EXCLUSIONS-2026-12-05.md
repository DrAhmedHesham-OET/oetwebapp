# Free practice: day / week / month windows, separate cohorts, blocked learners, local time (owner brief, 5 Dec 2026)

Source: "Free-practice campaign: requirements for Faisal", requested by Dr Ahmed Hesham on 5 Dec 2026 for Admin > Marketing > Free practice
campaign. It extends `FREE-PRACTICE-WEIGHTED-AND-CAMPAIGNS-2026-11-11.md` (read that first for the pool, weights, limit state and the
campaign manager). Nothing below changes the weights, the whole-cost rule, the ledger, the gatekeeper's routing order or "the candidate
never sees a count".

The live campaign at the time of the brief: "Black Friday 2026 free practice", stored audience FIRST_ALL (= Both), 952 enrolled, 223 who
used it. It keeps running unchanged: its policy rows are migrated to `period = hours`, `cohort = BOTH`, so every open window, cooldown and
return time is exactly what it was.

## The four requirements and where they live

### R1 - Per-account exclusion (blocked learners)

- Admin: campaign page > **Blocked learners**. Add a learner by email or account id with an optional note (400 characters); remove the block
  at any time. The list shows the learner, the note, who blocked them and when. Adding someone already blocked only updates the note.
- A block is per CAMPAIGN (`FreePracticeExclusions`, unique on campaign + user), account-based, and applies to the learner account only. A
  blocked learner is "not eligible": the gatekeeper stands down for them (`FreePracticeCoverage.Decide(..., excluded)` and the reserve path),
  so they get no free practice and no free sample is withheld on their behalf. They still sign in, still use everything they have paid for
  and still get the product's own refusal where they have no access. Nothing is sent to them.
- Immediate for new usage (checked on every start). Past ledger rows, windows, enrolments and attempts are never edited or deleted. Removing
  the block lets them use the campaign again at once under their own window.
- Only learner accounts can be blocked (staff never receive free practice anyway). An unknown email is refused with a clear message: there
  is no pre-blocking of someone who has not registered. Ended campaigns refuse new blocks (removing one is still allowed).
- Audit: `FreePracticeLearnerBlocked`, `FreePracticeBlockNoteChanged`, `FreePracticeLearnerUnblocked`. The per-account support audit shows a
  "Blocked from free practice" badge. The CSV export adds `blocked_accounts`.

### R2 - Admin-selectable window (day / week / month)

- A policy has a **period**: `day`, `week`, `month` (admin choices) or `hours` (the earlier fixed length, kept only for windows that began
  under it). The create dialog and the policy dialog use a three-way picker; the old hours field is gone.
- The window is rolling and starts at each learner's own first use. It ends one calendar day / seven calendar days / one calendar month later
  **on the learner's own clock** (`LearnerUser.Timezone`; UTC when unset): Tuesday 09:00 to the following Tuesday 09:00, 12 Oct to 12 Nov,
  31 Jan to the last day of February. A clock time that does not exist (spring-forward gap) moves one hour on; one that happens twice takes
  the first (`FreePracticeRules.WindowEnd`). A day window is therefore 23 or 25 hours across a clock change, by design.
- Exhaustion no longer pushes the return seven days (or a month) after the last debit: the learner who spends the allowance on day 3 of a
  week is back on day 7. The earlier `hours` rule keeps its cooldown from the debit that used the allowance up.
- The 168 h limit is gone: `free_practice.window_hours` was replaced by `free_practice.window_period` (Admin > Settings > All backend
  tunables, `day` / `week` / `month`, default `day`), which is only the period pre-selected when a campaign is created. Any value stored for
  the old key is simply ignored.
- As before, a policy edit is a NEW immutable version and applies to NEW windows only; an open window finishes under the policy it started
  under (including its period).

### R3 - Separate cohorts

- Every learner is in exactly one cohort per campaign, by one rule shown to the administrator on the policy panel: created **before** the
  campaign's activation time = **Existing**; created **at or after** it = **New**. (Before activation the cut-off is the scheduled start and
  is only fixed when the campaign activates.)
- A campaign has a default policy (cohort `BOTH`) and optionally one policy per cohort (`NEW`, `EXISTING`) that runs at the same time:
  for example 6 per week for new registrations and 3 per month for existing learners. A cohort with no policy of its own uses the default.
  Each cohort's window, allowance and return are independent.
- Audience limits which cohorts exist: New-only reaches only New, Existing-only only Existing, Both reaches both. An audience change that
  would leave a cohort policy stranded is refused.
- Admin: Policy panel > **Allowance by cohort** (Set a separate allowance / Edit / Remove (use the default)). Removing a cohort policy
  retires its rows (`RetiredAt`); learners use the default from their next window and the history keeps everything. Rollback stays inside the
  cohort of the version being restored.

### R4 - Learner message and countdown

- The "used" message and the "more than is left" message follow the window: "today" / "this week" / "this month" (an unusual legacy fixed
  length reads "for now"). Server (`FreePracticeLimit`) and web card (`FreePracticeLimitPanel`) use the same words.
- The countdown is `HH:MM:SS` under a day and `N days HH:MM:SS` from a day up ("6 days 23:59:59", never "167:59:59").
- The server-side sentence states the return time on the learner's own clock with its offset: "... available again on 10 November 2026 at
  11:00 (UTC+02:00)." A learner with no stored time zone reads UTC and sees "(UTC)". The error also carries `period` and `timeZone` fields.
  The web card shows the date and time in the device's zone from the server's exact timestamps and counts down from the server's remaining time.

## Data and code map

- Migration `20270322090000_FreePracticeCohortsPeriodsExclusions` (hand-authored, with the model snapshot): `Period` (default `hours`),
  `Cohort` (default `BOTH`), `RetiredAt` on `FreePracticePolicyVersions`; new table `FreePracticeExclusions`.
- Pure rules: `FreePracticeRules` (`WindowEnd`, `CohortOf`, `PolicyForCohort`, `CohortsOf`, period-aware `Evaluate`/`Consume`),
  `FreePracticeZones`. Gatekeeper: `FreePracticeService` (+ `.Campaigns`, `.Reports`, `.Exclusions`). Coverage: `FreePracticeCoverage`.
- New admin routes under `/v1/admin/free-practice`: `POST /campaigns/{id}/policy/remove`, `POST /campaigns/{id}/exclusions`,
  `DELETE /campaigns/{id}/exclusions/{userId}`; policy preview/save take `period` and `cohort`.
- Self-check (admin click only): new rows P01-P04 (week and month windows, local time, period wording), C01-C02 (two cohorts at once),
  X01 (block lifted and applied), and live audits D09-D11 (stranded cohort policies, valid cohort and period, orphan blocks).

## Notes and limits

- Aggregate admin reports (open windows, earliest/latest return, diagnostics) count a day, week or month on a UTC calendar; the learner's
  own clock decides their real return time.
- Not built on purpose: pre-blocking an email that has no account, bulk import of blocked emails, exclusions that span every campaign.
- The host needs time zone data (`tzdata`) to know a learner's zone; without it a learner's zone falls back to UTC and the self-check rows P03
  and P04 say so.
- Not compiled or run here (owner QA). Manual UAT: create a week and a month policy, a New and an Existing policy, block and unblock a test
  learner, read the card as a Cairo and a London learner.

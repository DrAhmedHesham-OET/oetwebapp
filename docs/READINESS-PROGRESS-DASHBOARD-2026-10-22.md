# Readiness, Progress and Dashboard: fix the facts first (owner brief, 22 Oct 2026)

Brief: `OET_Readiness_Progress_Dashboard_Fixes_Short_Brief.pdf`. This is a production correction, not a styling ticket. The rule
that governs every figure on these surfaces:

> Every visible score, percentage, count and streak must trace to real, correctly attributed learner evidence. Missing data is
> never presented as a genuine zero.

## What was wrong (root causes found in the code)

| Symptom | Root cause |
| --- | --- |
| Dashboard "Test Readiness 0%", Progress "minimal evidence graph" | Readiness and Progress were computed only from the legacy `Attempts` / `Evaluations` / `MockReports` tables. Listening and Reading live in `ListeningAttempts` / `ReadingAttempts`, Writing in `WritingSubmissions` / `WritingGrades` / `WritingAssessmentReportsV11`, Speaking in speaking sessions and exams, so a learner who had finished all four sub-tests still read 0. |
| Fixed 70% targets | `ResolveSubtestTarget` / `ResolveOverallTarget` defaulted every sub-test to 70 when the learner had no Goals target. |
| 5% exam-date probability | `ReadinessForecastCalculator` (logistic over a weekly history regression) and `EngagementService.CalculateTargetDateRiskAsync` (an invented 5-95 score). Neither was validated. |
| Streak never moved | Three pipelines kept three numbers: `EngagementService.UpdateStreakAsync` (writes `Users.CurrentStreak`, **had no caller at all**), `GamificationService.RecordActivityAsync` (a counter bumped only by content-completion pings) and the Reading pathway `StreakRecords` (8 questions a day). The Dashboard showed the never-written `Users.CurrentStreak`. |
| Stale numbers after grading | The readiness snapshot lived 24 hours and nothing expired it when a grade landed; the learner queries cached 30-60 s. |
| Pending Expert Reviews, tutor turnaround, Recalls Audio tile, 70% bars | Dashboard/Progress widgets from the old design. |
| Writing-letter add-on wall | `DashboardAddonsWidget` listed every eligible add-on. |

## The one source of truth

`Services/Performance/LearnerPerformanceService.cs` (`GET /v1/me/performance`) is read by the Dashboard summary, the Progress
page, the Readiness page, the Study Plan summary and Sami (`companion_get_study_plan`). It is computed live on every read; nothing
in it is cached or snapshotted.

* **Listening / Reading test** = a submitted 42-question paper (`MaxRawScore == 42`, not a part practice). A tutor override on a
  Reading attempt takes display precedence, as everywhere else. Older generic `Attempts` + `Evaluations` count only when the
  evaluation was a full 42-question paper.
* **Part A / B / C practice** is listed separately with its **own raw denominator** and is never converted to a 0-500 result or
  mixed into a test count.
* **Valid result** = a real scaled score behind an approved conversion (`ScaledScore`, a `ScoreConversionTableVersionKey`, a
  `ScoreConversionPassed` value, not waiting on an admin review). A missing score is "awaiting a result", never 0.
* **Writing** = released, graded letters only (the 15-minute release rule is respected) whose assessment report carries a
  candidate-visible numeric score. **Speaking** = the same results the History page shows (provisional label kept).
* **Target** = the learner's own Goals score. There is no default target.
* **Status** per sub-test: `target_met`, `below_target`, `insufficient_evidence` (no valid result, or only a low-confidence
  one), `no_target` (a result exists but no goal is saved). The overall status is `below_target` if any sub-test is below,
  `target_met` only when all four are met, otherwise `insufficient_evidence`.
* Per sub-test the API returns: tests completed, the last five valid results (dated, with a link), latest, best, target,
  status and trend. A small trend is drawn only when at least three comparable results exist.

## Readiness (retired numbers)

`GET /v1/readiness` now returns an evidence status (`version: 2`, `mode: evidence_status`) computed live. The 0-100 gauge, the
fixed 70% bars and the target-date probability are gone from the learner UI and API; the learner `history`, `forecast`,
`blockers`, `risk` and `/v1/learner/readiness/risk` endpoints were removed with the forecast engine. A stored
`ReadinessSnapshot` is still written (at most once a minute per learner, and when graded work lands) as a staff-only mirror for
Admin > Readiness; `TargetDateProbability` is always null. No numerical readiness model is shown until one is independently
validated.

## Daily Learning Streak (one number)

`Services/Performance/LearnerStreakService.cs`. The streak is **derived**, not counted: a local calendar day is a study day when
the learner submitted or finished a Listening or Reading paper (test or part practice), a Writing letter, a Speaking card or
mock, a mock section or a legacy attempt, or when the Reading pathway recorded an active day (its 8-question day or a freeze
day). Many events on one day are one study day, so repeats, reloads and a second device cannot double-count.

* Days are cut in the learner's saved time zone (`Users.Timezone`). The browser sends its IANA zone with the performance /
  readiness call; the server saves it **once**, while the saved value is still the UTC default, so every device then cuts the
  same days.
* Current = consecutive study days ending today, or yesterday while today is still open. A missed full day resets it.
* A streak freeze covers exactly one missed day (yesterday missed, the day before studied): it writes a `StreakRecords` day
  row and consumes one freeze from `LearnerStreaks`.
* Every reader uses it: Dashboard, Progress, `/v1/gamification/streak` (header badge, Achievements), the Reading pathway
  dashboard, achievements criteria, the engagement payload and Sami.

## Freshness

* Learner-facing figures are computed from the source tables on every request (`Cache-Control: no-store`), so a new grade is
  visible on the next read everywhere.
* `LearnerEvidenceFreshness.ExpireAsync` marks the stored readiness mirror stale the moment a graded result lands
  (Listening, Reading, Writing, Speaking), so the onboarding bootstrap and Admin pages rebuild instead of waiting 24 hours.
* The learner queries (`My OET Performance`, `My Study Plan`, Progress, Readiness) use `staleTime: 0` and refetch on mount;
  the header streak badge is 15 s.

## Dashboard (minimal)

Current Focus (exam date, days remaining, today's plan; no reviewer counts) · My Active Courses & Packages (unchanged) · My Study
Plan (one compact status + CTA, same Goals/plan as Sami) · My OET Performance (four sub-tests: completed, last valid score,
goal / status; plus the real streak; View Full Performance) · Improve Your OET Practice. Removed: duplicate readiness and skill
graphs, 70% bars, decorative trend widgets, pending-feedback / tutor-turnaround panels, the Recalls Audio / pronunciation tile
(Recalls itself is untouched), How-am-I-graded and the practice-streak card.

## Weekly Study Recommendation

`WeeklyStudyRecommendation.Build` (pure function, shared by Progress, Readiness and Sami). Inputs: confirmed exam date, the weekly
hours saved in Goals, valid results and the learner's targets.

* No saved availability: asks for it. No valid evidence: labelled **"Provisional plan based on your availability"**, split evenly.
* All four sub-tests at target: lighter maintenance (half the saved hours, at least 2).
* Otherwise the saved hours, with 75% of the week shared across below-target sub-tests in proportion to their gap and the rest
  across the others (unmeasured sub-tests get time for a first full test). If closing the gaps by the exam date needs more than the
  saved hours (planning assumption: 2 scaled points per study hour, carried over from the old readiness engine), the
  recommendation says so and rises, capped at 25 h.

## Improve Your OET Practice

`GET /v1/me/practice-offers` (`PracticeOffersService`). Quick Check, Exam Prep Pro and OET Mastery come from the live
`BillingAddOns` rows (`ai_package`, Active) with their current admin-managed price. Hidden entirely for a paper-based candidate
(still on `/ai-packages`), for anyone with every skill unlimited and for an OET Mastery owner; a package the learner already owns
(or a lower tier of one they own) is never shown. One link goes to Individual Skill Packages (`/ai-packages?tab=separate`). The CTA
only adds to the ordinary cart, so every payment and eligibility rule of checkout still applies.

## Evidence tooling

Admin-only, read-only: `GET /v1/admin/readiness/learners/{userId}/performance` returns the learner's performance exactly as they see
it next to the raw row counts of the authoritative tables (Listening / Reading attempts and submitted, Writing submissions and
graded, Speaking sessions and exams, legacy attempts). Use it for the historical reconciliation of two real test accounts. It writes
nothing and calls no AI provider.

## Acceptance matrix (brief section "Acceptance / evidence required")

CI runs no tests and the owner QAs manually (AGENTS.md). Nothing below was exercised on a device by the agent.

| # | Check | Status |
| --- | --- | --- |
| 01 | Historical reconciliation, two real accounts (counts, last five, status vs authoritative rows, no missing score shown as 0) | Not tested - owner QA. Compare each sub-test with the admin endpoint above. |
| 02 | Cross-skill streak (four sub-tests on different days, time-zone boundary, consecutive days, reload, repeats, two devices, break/reset) | Not tested - owner QA. Derivation is idempotent by construction; the zone is saved once. |
| 03 | Readiness shows Insufficient evidence for missing / low-confidence evidence; tests and parts never contaminate each other | Not tested - owner QA. |
| 04 | A new grade refreshes Dashboard / Progress / Readiness / Sami; weekly hours move with date, availability and evidence | Not tested - owner QA. |
| 05 | No Pending Expert Reviews / tutor turnaround / Recalls Audio / fake graphs; offers use live price and ownership; checkout and skill-package navigation work | Not tested - owner QA. |
| 06 | PASS/FAIL matrix, before/after Android and mobile-web screenshots, record ids, real production smoke test | Release evidence is in `SESSION_STATE.md` / `VERIFICATION.md` (compiled by Build images, live health). Screenshots and the learner smoke test need the owner's sign-in. |

## Out of scope / known limits

* Module-level pathway readiness tiles (Reading Analytics, Writing Pathway) keep their own module estimates; the Reading and Writing
  tiles now show "No data yet" instead of 0%. Their own engines were not rewritten.
* A "Qualifying study activity" is a submitted or finished attempt in one of the four sub-tests. Grammar, vocabulary and other
  lesson completions no longer add a streak day (they only ever bumped the gamification counter).
* Admin > Readiness still lists the staff-facing snapshot columns (latest valid score on a 0-100 scale, risk from the number of
  below-target sub-tests); the learner never sees them.

# SESSION STATE

Session: readiness-progress-dashboard-facts
Goal: Deliver the 22 Oct 2026 brief "Readiness & Progress: fix the facts first": one performance source of truth, readiness as an evidence status (no gauge, no fixed 70%, no 5% probability), one Daily Learning Streak, fresh results everywhere, a minimal Dashboard and a useful Progress page, and the live "Improve Your OET Practice" offer card.
Mode: verify
Updated: 2026-10-23T13:00:00Z
Branch: main
HEAD: c1c4ed449

<!--
The current run's working memory. This is layer 2 of three:
  1. AGENTS.md / .github/instructions/**  permanent rules
  2. SESSION_STATE.md + TASKS.json         this run        <- you are here
  3. VERIFICATION.md / git / Actions runs  objective truth

Rules
- Header keys are required, and `Mode` must be plan | execute | verify | blocked | done.
- The seven H2 sections below are required and the order is load-bearing
  (`pnpm run ax:check` enforces it).
- Never tick a gate without evidence. A `PASS` row needs a run id, a workflow
  file, or `local:<command>`. Record real runs with `pnpm run ax:record`.
- Keep it short. It is working memory, not a history file.
- Two sessions writing this at once? Take the newer `Updated:` block wholesale —
  do not hand-merge. The durable, merge-safe ledger is PROGRESS.md.
-->

## Objective

Owner brief `OET_Readiness_Progress_Dashboard_Fixes_Short_Brief.pdf` (22 Oct 2026). Root causes found in code: Readiness and Progress read only the legacy `Attempts`/`Evaluations`/`MockReports` tables (Listening, Reading, Writing and Speaking results live elsewhere), readiness defaulted every target to 70 and forecast a probability, `EngagementService.UpdateStreakAsync` had no caller so the Dashboard streak never moved, and nothing refreshed the 24 h readiness snapshot when a grade landed. Full write-up: `docs/READINESS-PROGRESS-DASHBOARD-2026-10-22.md`. Acceptance bar: Build images and Deploy production green, live health on the SHA; QA is the owner's.

## Acceptance criteria

- [x] AC-1 One performance service (`GET /v1/me/performance`) counts completed full tests, last five valid results, latest, best, target and status for Listening, Reading, Writing and Speaking; a missing score is never 0; Part A/B/C practice is separate with its own denominator.
- [x] AC-2 Readiness is an evidence status (Target met / Below target / Insufficient evidence) from the learner's own Goals target; gauge, fixed 70% and target-date probability retired; forecast, history, blockers and risk endpoints removed.
- [x] AC-3 One derived Daily Learning Streak in the learner's saved time zone, read by Dashboard, Progress, header badge, Achievements, Reading pathway, achievements criteria and Sami.
- [x] AC-4 Graded results land everywhere at once: learner views are live (`no-store`, `staleTime: 0`) and the stored readiness mirror is expired when Listening, Reading, Writing or Speaking grades.
- [x] AC-5 Minimal Dashboard (Current Focus, Active Courses & Packages, Study Plan, My OET Performance), useful Progress page with the Weekly Study Recommendation, and "Improve Your OET Practice" with live price and ownership.

## Decisions (do not revisit)

- D-1 The streak is derived from recorded study (submitted or finished attempts in the four sub-tests, mock sections, legacy attempts, Reading-pathway day rows), never counted by an event handler. Days are cut in `Users.Timezone`, saved once from the browser while it is still the UTC default. Reversing this re-opens double-count, missed-event and cross-device bugs.
- D-2 Readiness shows no number. A numerical readiness model needs independent validation first; until then only Target met / Below target / Insufficient evidence from valid scored evidence and the learner's own Goals target. There is no default target.
- D-3 A Listening/Reading test is a submitted 42-question paper; a part practice is shown with its own raw marks and is never converted to 0-500.
- D-4 The stored `ReadinessSnapshot` is a staff-only mirror (Admin > Readiness); learner views never read it.

## Touched files

| Path | Change |
| --- | --- |
| backend/.../Services/Performance/*.cs | new: performance, streak, weekly recommendation, practice offers, freshness |
| backend/.../Services/Readiness/ReadinessComputationService.cs, Endpoints/ReadinessEndpoints.cs, Contracts/ReadinessContracts.cs | rewritten around the performance service; forecast and blocker engines deleted |
| backend/.../Services/{StudyPlan/StudyPlanSummaryService,EngagementService,GamificationService,LearnerService*,Reading/StreakService}.cs, Endpoints/{LearnerEndpoints,AdminReadinessEndpoints}.cs, Program.cs | one streak, one summary, new routes and DI |
| backend/.../Services/{Reading/ReadingGradingService,Listening/ListeningGradingService,Writing/WritingSubmissionEvaluationPipeline,Speaking/SpeakingAiAssessmentService}.cs | freshness hook after a graded result |
| backend/.../Services/AiTools/Tools/CompanionStudyPlanTools.cs | Sami reads the same status, best result, weekly recommendation and streak |
| app/(learner)/{page,progress/page,readiness/page,mocks/report/[id]/page}.tsx, app/ai-packages/page.tsx | minimal Dashboard, evidence Progress and Readiness, status banner, ?tab=separate |
| components/domain/{performance,dashboard}/*, readiness-status-banner.tsx, lib/api/performance.ts, lib/query/*, lib/hooks/use-dashboard-home.ts | new My OET Performance, offers section, weekly card, trend, status badge |
| components/** deleted | learner-dashboard-details, dashboard-addons-widget, readiness meter / forecast / subtest / blocker / delta / target-date, weakest-link, pronunciation tile |
| AGENTS.md, docs/READINESS-PROGRESS-DASHBOARD-2026-10-22.md | permanent rule and the write-up |

## Verification gates

| Gate | Command / workflow | Evidence | Result |
| --- | --- | --- | --- |
| ship-gate | pnpm run ship:gate | local:ship:gate | PASS |
| build (c1c4ed449) | build-images.yml | 39880667703 | PASS |
| deploy (c1c4ed449) | production-deploy.yml | 39881340405 | PASS |

## Blockers

- Live proof: web, API ready and live all report `x-oet-release c1c4ed449`, blue slot, serving image OK; `/v1/me/performance`, `/v1/me/practice-offers` and `/v1/readiness` answer 401 unauthenticated (routes exist), the retired `/v1/readiness/forecast` and `/v1/learner/readiness/risk` answer 404. The push-to-live time was 571 s against the 300 s target (pipeline timing, no gate skipped).
- Not tested - owner QA. Acceptance 01-05 need real test accounts (historical reconciliation via `GET /v1/admin/readiness/learners/{userId}/performance`, streak across days and time zones, offers and checkout). Before/after screenshots and the learner smoke test need the owner's sign-in; the agent never types credentials.

## Next action

1. Owner: with two real test accounts, open Dashboard, Progress and Readiness, compare each sub-test with the admin reconciliation endpoint, then complete a graded test and confirm Dashboard, Progress, Readiness and Sami agree at once.

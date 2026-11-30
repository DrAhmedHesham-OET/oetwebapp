# SESSION STATE

Session: study-plan-404-2026-11-30
Goal: Owner (30 Nov 2026): implement and fix 100% of the Study Plan / Reading error report (plan tasks open 404s, empty plans, 0/500), ship and verify live.
Mode: blocked
Updated: 2026-11-30T17:35:00Z
Branch: main
HEAD: 6d58bc696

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

Fix the 30 Nov 2026 Study Plan error report: plan tasks that opened 404 / "not found", plans left empty, and the
0/500 question (production check pending the owner's OK).

## Acceptance criteria

- [x] AC-1 Every plan task link opens a real page (new plans and existing stored plans).
- [x] AC-2 Saving goals produces a plan; no exam date leaves it empty while a template is active.
- [x] AC-3 Live on production with the deploy watched green.

## Decisions (do not revisit)

- D-1 Links are resolved on read; only tasks that cannot open are replaced in place - a full rebuild would drop learner edits.
- D-2 No automated tests (owner directive); a static guard checks every plan route has a page.

## Touched files

| Path | Change |
| --- | --- |
| backend/src/OetLearner.Api/Services/StudyPlan/** | edit + new StudyPlanRoutes.cs |
| backend/src/OetLearner.Api/Services/LearnerService*.cs and other learner links | edit |
| app/(learner)/{study-plan,progress,reading,listening,speaking,practice}/** | edit |
| scripts/deploy/verify-pipeline-contract.mjs | edit (studyPlanRouteFailures) |
| docs/STUDY-PLAN-LINKS-2026-11-30.md, AGENTS.md | new doc + rule |

## Verification gates

| Gate | Command / workflow | Evidence | Result |
| --- | --- | --- | --- |
| ship-gate | pnpm run ship:gate | local:ship:gate | PASS |
| build | build-images.yml | run 46463959131 | PASS |
| deploy | production-deploy.yml | run 46472234523 | PASS |

## Blockers

- 0/500 cause needs a read-only production query, which needs the owner's OK.

## Next action

1. On the owner's OK, run read-only SELECTs for the 0/500 attempts, the Reading conversion table and the plan rows.

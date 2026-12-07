# SESSION STATE

Session: mock-exam-centre-2026-12-07
Goal: Owner brief v1.0 (7 Dec 2026): build the OET Mock Examination Centre (products, ledger, exclusive content, timed LRWS sitting, mentors, assessments, results, PDF, email, admin hub, Coming Soon on every surface), ship dark in coming_soon
Mode: done
Updated: 2026-12-07T17:13:20Z
Branch: main
HEAD: 548add180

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

Owner brief v1.0 (7 Dec 2026, "OET Mock Examination System - Infrastructure Specification"): a separate, computer-based
Mock Examination Centre with its own products, ledger, exclusive content, timed L/R/W/S sitting, mentors, assessments,
results, PDF and e-mail, an admin hub, and Coming Soon on every surface. Ship it dark (`coming_soon`); the owner signs off.

## Acceptance criteria

- [x] AC-1 Build images compiles the API and web with the Centre; Deploy production green for this SHA.
- [x] AC-2 Release mode `coming_soon` live: /mock-exams shows Coming Soon, quotes with a Mock product refused, ads page and website show Coming Soon.
- [ ] AC-3 Owner QA of docs/MOCK-EXAM-CENTRE-2026-12-07.md section 7 (not by the agent).

## Decisions (do not revisit)

- D-1 Products are one-off BillingAddOns of kind `mock_exam_centre` - existing checkout, gateways, refunds and invoices apply unchanged. Reversing costs a second commerce path.
- D-2 Centre L/R papers are Published + Candidate visible OFF, reached only through the candidate's own `exam_centre` MockAttempt - keeps them out of every practice surface. Reversing exposes the pool.
- D-3 Existing practice "1/3/5 Full Mock" packages untouched (brief: no existing package changes); naming overlap left to the owner.

## Touched files

| Path | Change |
| --- | --- |
| backend/src/OetLearner.Api/Services/MockExams/** , Domain/MockExamCentreEntities.cs, Data/LearnerDbContext.MockExamCentre.cs, migration 20270327090000_MockExamCentre, Endpoints/MockExamEndpoints.cs, Tunables.MockExams.cs | new |
| backend: Program.cs, AuthEntities, AdminRoleCatalog, snapshot, Reading/Listening/Writing/Speaking gates, media access, billing quote/fulfilment/checkout/refund, allocation guard, SAMI exam mode, ads landing, private-Speaking slots, MockService | edit |
| app/(learner)/mock-exams/**, app/expert/mock-exams/**, app/admin/mock-exams/**, components/mock-exams/**, lib/api/mock-exams*.ts, lib/api/admin-mock-exams.ts | new |
| players (listening/reading/speaking/mocks), sidebar, route policy, companion mount, expert layout, admin registry/permissions/navigation, ads page | edit |
| docs/MOCK-EXAM-CENTRE-2026-12-07.md, AGENTS.md | new / edit |

## Verification gates

| Gate | Command / workflow | Evidence | Result |
| --- | --- | --- | --- |
| ship-gate | pnpm run ship:gate | local:ship:gate | PASS |
| deploy | production-deploy.yml | 47879542870 | PASS |

## Blockers

- Owner decisions before public launch: docs/MOCK-EXAM-CENTRE-2026-12-07.md section 9.

## Next action

1. Owner: decide docs/MOCK-EXAM-CENTRE-2026-12-07.md section 9, then run the section 7 QA on a staff_only account; only the owner switches release mode to public.

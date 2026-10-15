# SESSION STATE

Session: ai-pipeline-costs-report
Goal: AI pipeline costs, subscription usage and daily email reporting: the permanent grading order is the paid Anthropic API then the Claude Max pool then Gemini, the admin dashboard separates API Costs (USD) from Subscription Usage (%), and an automated Daily AI Cost & Usage Report reaches both owner addresses at 09:00 Cairo. Shipped and verified live.
Mode: done
Updated: 2026-10-15T18:50:00Z
Branch: main
HEAD: caa1bfe2b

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

The owner's directive of 15 October 2026 makes the paid Anthropic API the FIRST grading hop permanently (cancelling the
2026-10-25 automatic reversal to Max-first), requires the admin dashboard to separate API Costs (USD) from Subscription
Usage (%) with no invented subscription percentage and no estimate presented as a provider invoice, and requires an
automated Daily AI Cost & Usage Report (Sections A-D) emailed to both owner addresses at 09:00 Cairo with a PDF and a CSV.
Acceptance bar: the code is live on the VPS, the deploy for this SHA is green, and live health is ok.

## Acceptance criteria

- [x] AC-1 Writing and Speaking grading start on the paid Anthropic API, then the Max pool, then Gemini; the 2026-10-25 reversal is cancelled in code and in data.
- [x] AC-2 The static guard requires the built-in order to start with the paid API and to keep an enabled Max hop.
- [x] AC-3 Credits split into api_credit vs session_credit with expiry/renewal; the guard never reads session credits and never assumes an unverified balance is free.
- [x] AC-4 Reviewer performance (unique submissions, Codex success/failure %, fallback reasons, fallback spend, avg/P95, score before/after) is persisted and shown.
- [x] AC-5 The daily report exists with Sections A-D, PDF + CSV attachments, both recipients, history and per-recipient delivery logs.
- [x] AC-6 The admin page shows exactly two categories: API Costs (USD) and Subscription Usage (%).
- [x] AC-7 `Build images` 38794769498 SUCCESS and `Deploy production` 38795500045 SUCCESS; live web+api carry the fix (superseded-by-live, live 2026-10-15).

## Decisions (do not revisit)

- D-1 The built-in grading order starts with the paid Anthropic API, and the static guard was updated to match — the owner's directive is FINAL and PERMANENT. Reversing this costs another guard change plus a data fix.
- D-2 The retired 2026-10-25 rows are cancelled on boot by fixed id, not just removed from the seed list — seeds are insert-only, so removing the seed alone would leave the flip in place.
- D-3 The guard gained an `Unverified` mode (demote the API behind Max when no grant exists) rather than skipping the API outright. Reversing this re-opens the "assumed the paid API was free" hole.
- D-4 No auto-renewal of credit grants: the owner said not to assume credits were issued until confirmed.
- D-5 The 15-minute candidate release is untouched; reviewer timing is internal monitoring only.
- D-6 Migrations are hand-authored (additive) because agents may not run `dotnet ef`.

## Touched files

| Path | Change |
| --- | --- |
| backend/src/OetLearner.Api/Services/AiPipeline/AiPipelineModels.cs | edit (API-first built-in order) |
| backend/src/OetLearner.Api/Services/AiPipeline/AiPipelineOwnerSchedules.cs | edit (retire the 25 Oct reversal) |
| backend/src/OetLearner.Api/Services/AiPipeline/AiPipelineStore.cs | edit (cancel retired pending rows) |
| backend/src/OetLearner.Api/Services/AiPipeline/AiCreditGuard.cs | edit (api_credit only, Unverified mode) |
| backend/src/OetLearner.Api/Services/AiPipeline/AiPipelineOverviewService.cs | edit (entitlements, reviewer performance) |
| backend/src/OetLearner.Api/Services/AiPipeline/AnthropicCreditProbe.cs | new |
| backend/src/OetLearner.Api/Services/AiPipeline/ReviewerPerformanceService.cs | new |
| backend/src/OetLearner.Api/Services/AiReporting/*.cs | new (report service, worker, models) |
| backend/src/OetLearner.Api/Services/Ai/Review/AiReviewerRunRecorder.cs | new |
| backend/src/OetLearner.Api/Domain/{AiCreditGrantEntities,AiReviewerRunEntities,AiCostReportEntities}.cs | new/edit |
| backend/src/OetLearner.Api/Data/Migrations/2027020309*.cs + snapshot | new/edit (3 additive migrations) |
| backend/src/OetLearner.Api/Endpoints/{AiPipelineAdminEndpoints,AiCostReportAdminEndpoints}.cs | new/edit |
| backend/src/OetLearner.Api/{Program.cs,Data/LearnerDbContext.AiPipeline.cs} | edit (DI, DbSets) |
| backend/src/OetLearner.Api/Services/{Writing/WritingSubmissionEvaluationPipeline,Speaking/SpeakingAiAssessmentService*}.cs | edit (reviewer-run wiring) |
| app/admin/ai-pipelines/page.tsx + components/domain/admin/ai-pipelines/*.tsx | new/edit (two categories, new panels) |
| lib/api/{ai-pipelines,ai-reports}.ts | new/edit |
| scripts/deploy/verify-pipeline-contract.mjs | edit (guard now requires API-first + enabled Max) |
| AGENTS.md | edit (standing rules aligned to the permanent order) |
| docs/ops/{AI-PIPELINE-ADMIN-GUIDE,WRITING-AI-PROVIDERS}.md, docs/SHARED-CODEX-REVIEWER.md | edit |

## Verification gates

| Gate | Command / workflow | Evidence | Result |
| --- | --- | --- | --- |
| ship-gate | pnpm run ship:gate | local:ship:gate | PASS |
| build | build-images.yml | 38794769498 | SUCCESS |
| deploy | production-deploy.yml | 38795500045 | SUCCESS |

## Blockers

- None.

## Next action

1. Nothing outstanding. Owner QA: enter the $200 monthly API credit renewal date and the $250 Cloud Session Credits grant, then press "Check availability" on the entitlements panel.

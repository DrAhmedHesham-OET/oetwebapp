# SESSION STATE

Session: paper-based-writing
Goal: Paper-Based Writing Assessment (owner brief "OET_Writing_Paper_Based_Design v2.0", 16 Oct 2026): a second submission format of the existing Writing assessment - 5 min reading + 40 min handwriting on paper (server-authoritative clock), 15-min upload-only window, multi-page photo/PDF upload with phone QR handoff, two independent reads plus a confidence gate, admin hold queue, then the existing grader, reviewer, report and credits. Shipped ON for everyone (owner decision 2026-10-17).
Mode: done
Updated: 2026-10-17T12:00:00Z
Branch: main
HEAD: ffa655170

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

Build the Paper-Based Writing format inside the existing Writing platform without duplicating case notes, changing grading policy or touching the Computer-Based journey. Spec: `docs/WRITING-PAPER-BASED.md`. Acceptance bar: the code is live, the Build images and Deploy production runs for this SHA are green and live health is ok. Real-handwriting UAT is the owner's manual QA (no automated QA anywhere).

## Acceptance criteria

- [ ] AC-1 Format cards on the Writing hub and library; a centered start popup (timings, credit rule, checklist); Computer-Based unchanged.
- [ ] AC-2 Server-authoritative reading/writing/upload clock that survives refresh; blocking time-up popup; highlight only in the writing phase.
- [ ] AC-3 Multi-page upload (photo/PDF), quality checks, QR phone handoff with a file-upload fallback, late-upload recovery, no double charge.
- [ ] AC-4 Two reads + confidence gate; uncertain clinical text is held for admin or re-upload, never scored silently; originals stored immutably and retained per policy.
- [ ] AC-5 Verified text enters the existing grader, reviewer, report, credits and history; Paper-Based label, original pages, read-only transcript, report-error.
- [ ] AC-6 Admin: switches by profession/package/candidate, settings, metrics and cost split, held queue, self-check.
- [x] AC-7 `Build images` 38989588512 SUCCESS and `Deploy production` 38989971223 SUCCESS for ffa655170; live web+api health ok, migrations ok.

## Decisions (do not revisit)

- D-1 Paper start only runs `WritingEntitlementService.CheckAsync`; the single charge happens when verified text enters the grading pipeline through the existing idempotent hold (`ReserveWritingAsync`). Abandoned, retaken, held and failed attempts never charge.
- D-2 The submission is created only after the transcript is verified, via `CreatePaperSubmissionAsync` (no task-wide terminal lock; per-attempt idempotency key `paper-attempt:{id}`), never as an empty queued row.
- D-3 OCR is NOT an `AiPipelineStages` stage (the store accepts text-chat providers only and its single-writer / Max-order contract is guarded). Read 1 = `ocr.writing.handwriting` (Mistral); read 2 = direct vision call `ocr.writing.verify_read` on the `gemini-text` row.
- D-4 No new npm dependency: HEIC is converted on the client where the platform can decode it; PDFs are rasterised on the client with the existing pdfjs-dist.
- D-5 Shipped ON (owner choice); `GlobalEnabled` and the access rules are the kill switch.
- D-6 Migrations are hand-authored (additive); `has-pending-model-changes` compares the hand-edited snapshot.

## Touched files

| Path | Change |
| --- | --- |
| backend/src/OetLearner.Api/Domain/WritingPaperEntities.cs, Data/LearnerDbContext.WritingPaper.cs, Data/Migrations/20270208090000_AddWritingPaperAttempts.cs + snapshot | new/edit |
| backend/src/OetLearner.Api/Services/Writing/Paper/*.cs | new (gate, vision read, settings, tokens, service, processing, admin, workers) |
| backend/src/OetLearner.Api/{Contracts/WritingPaperContracts.cs,Endpoints/WritingPaperEndpoints.cs} | new |
| backend/src/OetLearner.Api/{Program.cs,Endpoints/WritingRouteBuilderExtensions.cs,Services/Ai/AiCostBearingHostedServiceRegistration.cs} | edit (DI, rate limit, routes, cron) |
| backend/src/OetLearner.Api/Services/Writing/{WritingSubmissionService,WritingSubmissionEvaluationPipeline,WritingMyWorkService}.cs, Contracts/WritingV2Contracts.cs | edit (paper submission seam, grader note, history input source) |
| backend/src/OetLearner.Api/{Domain/AiEntities.cs,Services/Rulebook/AiFeatureCapabilityRequirements.cs,Services/Ai/AiBudgetClasses.cs,Services/Admin/UserHardDeleteService.cs,Services/Companion/CompanionSupportKnowledgeIndexer.cs} | edit |
| components/domain/writing/paper/*, app/(learner)/writing/paper/{attempt,status}/**, app/paper-upload/** | new (learner UI, phone handoff page) |
| components/domain/admin/writing-paper/*, app/admin/writing/paper/page.tsx, components/domain/admin/ai-pipelines/paper-intake-panel.tsx | new (admin) |
| lib/writing/{paper-types,paper-api,paper-image}.ts, lib/mobile/camera.ts | new |
| app/(learner)/writing/{page,mocks/page,practice/library/page,submissions/[id]/page,submissions/[id]/results/page}.tsx, components/domain/writing/{ResumeWritingBanner,WritingMyWorkList}.tsx, components/ui/modal.tsx, components/layout/learner-dashboard-route-policy.ts, proxy.ts, lib/auth-client.ts, lib/admin-{navigation,permissions}.ts, app/admin/{writing,ai-pipelines}/page.tsx, messages/{en,ar}/writing.json | edit |
| components/domain/writing/PaperBookletSimulation.tsx, app/(learner)/writing/paper/session/** | deleted (typed simulation superseded) |
| docs/WRITING-PAPER-BASED.md, docs/AI-USAGE-POLICY.md, AGENTS.md | new/edit |

## Verification gates

| Gate | Command / workflow | Evidence | Result |
| --- | --- | --- | --- |
| ship-gate | pnpm run ship:gate | local:ship:gate | PASS |
| build | build-images.yml | 38989588512 | SUCCESS |
| deploy | production-deploy.yml | 38989971223 | SUCCESS |

## Blockers

- None. Owner must confirm in production: the Mistral OCR provider key is set (else attempts end `temporary_delay`/`unable`, nothing charged) and the `gemini-text` row is active and keyed (else every attempt is held for admin verification).

## Next action

1. Owner QA (not tested - owner QA): AC-1..AC-6 are implemented and live but untested; run the UAT matrix in docs/WRITING-PAPER-BASED.md section 8 with real scans, then confirm the Mistral OCR key and the `gemini-text` row in /admin/ai-providers.

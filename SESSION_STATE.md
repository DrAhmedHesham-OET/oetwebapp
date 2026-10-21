# SESSION STATE

Session: listening-post-submission-fix
Goal: Every submitted Listening scope (full exam, separate Part A/B/C) shows its complete source-verified script as inline text with one audio player and one Show Script control, every authored accepted answer is credited by the real marking logic, Part B/C review shows the option key plus text, and new papers cannot publish without a readable script.
Mode: execute
Updated: 2026-10-21T11:39:24Z
Branch: main
HEAD: 3ef53d254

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

The owner's 21 Oct 2026 specification (LIS-01..LIS-08, tests T01-T08 / G01-G06 / U01-U08) was ordered implemented 100 percent. Production audit (read-only) showed no script was deleted: separate-part reviews never received the whole-paper PDF, the script text cached on each paper was never used, and the policy flag `ShortAnswerAcceptSynonyms=false` made every authored accepted answer score wrong (395 answers in 177 attempts). Acceptance bar: Build images and Deploy production green for this SHA, live health ok; QA is the owner's.

## Acceptance criteria

- [ ] AC-1 A submitted separate Part A / B / C or full exam shows the complete script of exactly what was submitted, as inline text, with no timestamp dependency; unsubmitted parts are never sent by the server.
- [ ] AC-2 One Audio Replay player (A1 | A2 | B | C1 | C2 tabs) and one inline Show Script control; Extract Map, "Accent not specified" and the duplicate script cards are gone.
- [ ] AC-3 Every authored accepted answer is marked correct by `ListeningGradingService` and `ListeningLearnerGradingService`; the 177 affected attempts are re-marked with an audit event each.
- [ ] AC-4 Part B/C review shows "C - option text" from the option key; Part A shows its printed note line instead of the generic stem; Unanswered is distinct from Incorrect; Report this answer says what it does.
- [ ] AC-5 A Listening paper whose script PDF has no readable text cannot be published; an unreadable script is re-read (OCR for scans) automatically.
- [ ] AC-6 Admin evidence: Admin > Content > Listening > Post-submission integrity (report, grading self-check, re-mark preview and run, script re-read).

## Decisions (do not revisit)

- D-1 The script shown is the text cached from the paper's own Audio Script PDF, parsed deterministically into A1/A2/B/C1/C2; nothing is generated or borrowed from another paper. A part that cannot be located is reported missing, never guessed.
- D-2 The whole-paper PDF is offered only for a full exam (it would expose parts a separate-part learner never sat).
- D-3 Authored accepted answers always earn credit (`acceptSynonyms` fixed true; policy default true). Fuzzy matching, unlisted synonyms and misspellings stay refused. Reversing this re-breaks 177 attempts.
- D-4 Re-marking runs once through `ListeningAuthoredVariantRemarkWorker` (ai-worker only), per attempt, audited with score before and after; admin-hold attempts are left alone.
- D-5 The admin checks are an owner-requested carve-out (AGENTS.md): on an admin click or the idempotent worker, never in CI, no AI model.

## Touched files

| Path | Change |
| --- | --- |
| backend/src/OetLearner.Api/Services/Listening/{ListeningScriptModels,ListeningScriptParser,ListeningScriptAccessBuilder,ListeningPartANotes,ListeningAnswerKey,ListeningScriptRepairService,ListeningIntegrityService}.cs | new: script parser, access gate, Part A note prompts, answer-key helpers, script re-read worker, integrity report / self-check / re-mark |
| backend/src/OetLearner.Api/Endpoints/ListeningIntegrityAdminEndpoints.cs | new: admin routes |
| backend/src/OetLearner.Api/Services/Listening/{ListeningLearnerService,ListeningGradingService,ListeningLearnerGradingService,ListeningPolicyResolver,ListeningStructureService}.cs, Services/Content/ContentTextExtractionService.cs, Services/Ai/AiCostBearingHostedServiceRegistration.cs, Program.cs | edit: review DTO, marking, publish gate, DI, workers |
| components/domain/listening/post-submit/*, lib/api/listening-integrity.ts, components/admin/content/listening-integrity-panel.tsx | new: post-submit page parts, admin client and panel |
| app/(learner)/listening/{review,results}/[id]/page.tsx, components/domain/results/{answer-comparison-card,report-answer-control,listening-part-breakdown}.tsx, lib/listening-api.ts, app/admin/content/listening/{page,policy/page}.tsx | edit: one post-submit page, DTO types, admin wiring |
| components/domain/listening/ListeningFullTranscriptViewer.tsx | delete |
| docs/LISTENING-POST-SUBMISSION-FIX-2026-10-21.md, docs/LISTENING*.md, docs/listening/*.md, AGENTS.md | docs and the carve-out |

## Verification gates

| Gate | Command / workflow | Evidence | Result |
| --- | --- | --- | --- |
| static gate | pnpm run ship:gate | NOT RUN | NOT RUN |
| build | build-images.yml | NOT RUN | NOT RUN |
| deploy | production-deploy.yml | NOT RUN | NOT RUN |

## Blockers

- Nothing was compiled or tested locally (owner directive 2026-10-06); the compile is `Build images`. Known source defects to report, not fix: ST14 and ST15 Audio Script PDFs are web printouts (no Part A/B/C structure); scanned scripts depend on the OCR re-read.

## Next action

1. Commit explicit paths, `pnpm run ship:gate`, then `pnpm run ship`; after the deploy verify read-only on the VPS (audit events, script states) and record the evidence in `docs/LISTENING-POST-SUBMISSION-FIX-2026-10-21.md`.

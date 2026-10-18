# SESSION STATE

Session: writing-final-fix-pack
Goal: Owner Final Fix Pack (17 Oct 2026): no model answer in any candidate case-note PDF, one shared neutral 15-minute review screen, a working free Writing Mock (format choice, used / error states), and no "AI" or "second quality review" wording in candidate-facing Writing.
Mode: done
Updated: 2026-10-18T00:30:00Z
Branch: main
HEAD: 67e8f238f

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

Close the owner's Final Fix Pack (`docs/WRITING-FINAL-FIX-PACK-2026-10-17.md`): a P0 answer-key leak in the Pharmacy case-note PDF, the confusing "second quality review" copy, a free Writing Mock that did nothing when tapped, and AI terminology in candidate-facing Writing. Grading is untouched. Acceptance bar: the code is live (Build images and Deploy production green for a descendant of the change commits, live health ok); QA is the owner's.

## Acceptance criteria

- [x] AC-1 Case-note PDFs: the server withholds model-answer pages from every non-admin download; stored notes are filtered for candidates and the grader; the service worker no longer caches exam media (`oet-v10`).
- [x] AC-2 Admin answer-exposure scan (asset id, size, fingerprint, per-page verdict) and leaked-notes removal on the Case-note audit page; live route answers 401 to an anonymous call.
- [x] AC-3 One post-submit screen for both formats with the approved neutral copy and the server-anchored countdown.
- [x] AC-4 Free Writing Mock opens the format choice; used and error states are explicit.
- [x] AC-5 No AI / "second quality review" wording in candidate-facing Writing, packages (static, seed, migration), Sami, error messages and the named Speaking labels; string-scan report in the doc.
- [ ] AC-6 Owner QA matrix (docs section 6) per profession: Pending, not tested.

## Decisions (do not revisit)

- D-1 Withhold pages server-side, never in the viewer: the page is removed from the bytes a candidate downloads, and a failed clean-copy build serves a 409, never the original.
- D-2 A page is only withheld when an earlier page carries the task wording; ambiguous answer-like pages are "needs review", never silently dropped.
- D-3 No "by our mentors" claim: no person reviews each letter, so the screen says "assessed using our mentor-designed assessment standards".
- D-4 Left unchanged on purpose and listed for the owner: the `/ai-packages` URL, Speaking compliance banners (documented hard requirement), Privacy / Terms, non-Writing AI modules, admin-typed package copy, the separate marketing website.

## Touched files

| Path | Change |
| --- | --- |
| backend/src/OetLearner.Api/Services/Writing/{WritingCaseNoteAnswerGuard,WritingCaseNotePdfService,WritingAnswerLeakAuditService}.cs | new |
| backend/src/OetLearner.Api/{Endpoints/MediaEndpoints,Endpoints/WritingTaskAdminEndpoints,Program}.cs, Services/Writing/{WritingScenarioService,WritingAssessmentPreflightService,WritingTaskCaseNotesService}.cs | edit (guard wiring, admin routes, DI) |
| backend/src/OetLearner.Api/Data/Migrations/20270209090000_WritingNeutralAssessmentWording.cs | new (copy-only) |
| backend/src/OetLearner.Api/Services/{Writing,Ai,AiManagement,Speaking,Rulebook,Companion,AiAssistant}/*, LearnerService*.cs, MockService.Attempts.cs, Contracts/SpeakingSimulationV11Contracts.cs | edit (candidate-visible wording, Sami) |
| components/domain/writing/paper/{FreeWritingFormatDialog,PaperStartDialog,PaperSubmissionCard}.tsx, components/domain/free-sample-launcher.tsx, messages/{en,ar}/{writing,free-samples}.json | new / edit (free mock, copy) |
| app/(learner)/writing/**, app/(learner)/{predictions,onboarding,speaking/exam}/**, components/domain/speaking/*, lib/writing/*, lib/api/{writing-practice,speaking-*}.ts | edit (wording) |
| app/admin/writing/tasks/case-note-audit/page.tsx, lib/writing/{exam-api,types}.ts | edit (audit UI) |
| lib/catalog-website-packages.ts, Data/Seeds/oet-2026-catalog.json, LearnerService.Checkout.cs, fastlane iOS description, two catalogue docs | edit (package copy) |
| public/{sw.js,manifest.json}, app/layout.tsx | edit (cache version, descriptions) |
| docs/WRITING-FINAL-FIX-PACK-2026-10-17.md, AGENTS.md | new / edit |

## Verification gates

| Gate | Command / workflow | Evidence | Result |
| --- | --- | --- | --- |
| build | build-images.yml | 39081585435 | SUCCESS |
| deploy | production-deploy.yml | 39081882624 | SUCCESS |

## Blockers

- None. The change commits (92b6524b6, b17707763) were pushed by a parallel session's ship; the deploy run above is for the descendant 67e8f238f. Owner QA is outstanding: run the answer-key scan (All tasks), open the Pharmacy case, and walk the free-sample and 15:00 screens with an ordinary account.

## Next action

1. Owner: Admin > Writing > Tasks > Case-note audit > "Run the scan" (scope All tasks), repair anything not `clean`, then fill the test matrix in docs/WRITING-FINAL-FIX-PACK-2026-10-17.md section 6.

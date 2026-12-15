# Paper-Based Writing: funding and stuck-assessment fix (owner brief of 15 Dec 2026)

Source: `OET_Paper_Based_Writing_Urgent_Fix_for_Faisal_15_Dec_2026.pdf`. Status of this record: code written on 16 Dec 2026, **not compiled and not tested** when this was written (no local compute, no automated QA, owner directive 2026-10-06). The incident is **not closed**: the affected learner has not been inspected or recovered (needs the attempt id and production access).

## What was wrong

1. `WritingPaperService.StartAsync` checked the entitlement and started the timer without reserving the credit. The charge was taken later, inside grading. A finite-credit balance could be spent elsewhere in between.
2. When that late reservation was refused, `WritingGradeRecovery` classified it `credits_insufficient` and the linked submission became Failed, but the paper attempt stayed `assessing` for ever.
3. Learner Abandon covers only in-progress and needs-reupload attempts. Admin regrade and reread do not help a letter with no result.

## What changed

| Area | Change |
| --- | --- |
| Funding at start | Finite paid balance: the credit is reserved under `writing-paper:{attemptId}` before the timer starts (402 if refused). Unlimited, free sample, campaign unit and free tier reserve nothing. Duplicate starts and resumes reuse one hold (`PickWinnerAsync`). A legacy open attempt is backfilled on resume or submit. |
| Grading | `ResolveCreditReferenceAsync` adopts the paper hold, so the grade commits it. No second debit. |
| Release | Abandon, expiry, `unable`, the orphan sweep and the admin close release a still-Reserved hold, only when no letter exists (or, for the admin close, the letter has no result). Only the learner's own debit is refunded; nothing is granted. |
| Status | New status `assessment_failed`. `WritingPaperAssessmentSync` moves `assessing` to `assessment_failed` when the linked submission is Failed, and back when it runs again. Done on read and by the worker sweep. Learner message by failure code (`credits_insufficient`: add credits, then Retry, no re-upload). |
| Admin | `POST /v1/admin/writing/paper/attempts/{id}/retry-grading` (same submission, no re-upload, refused when no credit covers it) and `.../close` (reason required, audited as `writing.paper.admin_closed`, refused while a run is live or a result exists, releases the reserved credit, makes the submission terminal). Attempt search accepts an attempt or submission id. The detail view shows the credit holds. |

## Known limits

- Starting the same task again while its `assessment_failed` attempt still holds a credit returns that attempt (Retry continues it free; an admin close releases the hold), so no second credit is reserved. A different task starts normally.
- An admin requeue of an `unable` attempt after its hold was released falls back to the grade-time reservation.
- A free-tier learner whose free quota was used up between start and submit now gets a 402 at submit; pages are kept.

## Not done, and why

- Recovery of the affected learner: needs the real attempt id and a production inspection (submission status, failure code, ledger, OCR/grade trace). Do not debit or grant anything to recover.
- The acceptance matrix, the end-to-end Paper run and the Computer-Based regression with timings: owner QA only; no automated tests exist or may be added.

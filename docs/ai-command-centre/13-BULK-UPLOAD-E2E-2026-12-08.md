# Bulk upload and batch review: live end-to-end test (8 Dec 2026)

Owner feature request "Bulk Upload & Batch AI Review" (8 Dec 2026). Built in commits 6c43d2c95 (bulk upload and review),
e07ce01bc (Word / PDF / text converter), 3e61c93d6 (a review cut off by a worker restart goes back to the queue) and bb8196797
(Retry releases a review that failed for a technical reason and resumes the same run).
Owner choices in chat: file format "Both"; test spend "Up to USD 5, Gemini on" (gemini-text authorised for Command Centre reviews
through the audited tunable; no credit is ever bought).

All runs: workflow `aicc-acceptance-7dec`, manual dispatch, stored admin test login, test copies only, archived afterwards.
Nothing was approved, signed off or published (the harness tests only the refusal paths: the stored login would act as the owner).

## Run 47919643969, phase `bulk` (Writing and Speaking, 4 cards + 3 tasks incl. invalid items)

| Ref | Check | Result |
| --- | --- | --- |
| B1 | Bulk upload: one file per item, an array file, the wrapper form; profession and category kept per item | PASS |
| B2 | Error isolation: a broken JSON file and an unknown profession failed alone; every other item was created and checked | PASS |
| B3 | Duplicate prevention at upload | PASS |
| B4 | Review all, one batch confirmation (Speaking, Writing) | PASS |
| B5 | Asking again queues nothing and pays nothing | PASS |
| B6 | Retry of a failed import replaced the failed item | PASS |
| B7 | Retry refuses an item whose review did not fail for a technical reason | PASS |
| B8 | Approve / publish selected refuse unready items, item by item | PASS |
| B9 | Progress stored server-side: queued -> reviewing -> settled (survives refresh) | PASS |
| B10 | Controlled concurrency: at most 2 reviews at once (`aicc.review.parallel_runs`) | PASS |
| B11 | Every queued review settled within 40 minutes | FAIL, then fixed (below) |
| B13 | Cost recorded per item and per batch | PASS |

Speaking reviews completed: both cards "needs revision" with 0 critical, 0 high, 2 medium and 5 low open findings each
(the independent reviewers worked as on a single card).

**B11 root cause.** A deploy restarted the ai-worker while the two Writing reviews were running. The run stayed `running` until the stale
limit (`aicc.review.stale_minutes`, 120) failed it, so the batch looked busy for two hours. Fix 3e61c93d6: on worker shutdown the run goes
back to `queued`, and the next worker resumes it at once, reusing the reviewer answers already saved (no reviewer is paid twice).

## Run 47930097287, phase `bulk-convert` (converter, step two)

| Ref | Check | Result |
| --- | --- | --- |
| C1 | Documents read at upload and wait for conversion; an unreadable file fails alone | PASS |
| C2 | Convert started after one confirmation (Speaking, Writing) | PASS |
| C3 | Asking again starts nothing and pays nothing | PASS |
| C4 | Each document became one factory item and went through the free automatic checks | PASS |
| C5 | Writing case notes copied word for word, letter type kept | PASS |
| C6 | Speaking conversion kept every candidate task (5 of 5) | PASS |
| C7 | Conversion cost recorded: USD 0.5677 | PASS |

Converted Writing task: "requires corrections" (8 code-validator findings). Converted Speaking card: validated, with 4 medium
hidden-fact flags. These are honest limits of turning plain text into a structured item; each converted item says "open it and compare
it with the file before review". Measured conversion cost: Writing about USD 0.44, Speaking about USD 0.13, so the estimate shown before
conversion (`aicc.bulk.convert_estimate_usd`) now defaults to USD 0.50 instead of 0.10.

## Run 47941839529, phase `bulk-retry`, first attempt: FAIL, then fixed

Once the stale limit had failed the two orphaned Writing reviews, Retry re-queued 0 of 2. Root cause: Retry saved the unchanged text as a
new version, and the version store refuses a version identical to the latest one (`aicc_no_change`). Fix bb8196797: the platform returns a
version that a review BLOCKED for a technical reason to Code validated (a platform-only state-machine edge, audited `review.retry_released`,
refused when the block came from the content, the checks or a person), and the failed run resumes with the reviewers that already
answered. Self-check row "A review blocked for a technical reason returns to CODE VALIDATED only as the platform".

## Run 47944591838, phase `bulk-retry` on bb8196797: PASS

A real technical failure was made at $0: two Writing copies were queued while the worker idled, and the Writing paid-call switch was off
from 23:28:48 to 23:33:26 UTC (about 4.5 minutes; the worker's idle wait made it longer than the planned minute; no other review was queued
or running). Both settings were restored (checked in the database and the audit log).

| Ref | Check | Result |
| --- | --- | --- |
| R1 | A technical failure shows as Failed with Retry offered (2 of 2), at no cost | PASS |
| R2 | Retry released each item (same version, no copy) and queued it once | PASS |
| R3 | Asking to retry again queues nothing and pays nothing | PASS |
| R4 | The retried reviews finished with a real review result, on the same version | PASS |
| R5 | Cost of the retried reviews: USD 1.2048 | PASS |

Both retried letters: "requires corrections" (0 critical; 2 and 3 high, 6 medium, 4 and 5 low open findings), version 1 kept, retries 1.

## Spend

About USD 2.05 of the owner's USD 5: bulk reviews about 0.28, conversion 0.57, retried reviews 1.20. No credit was bought. The review
estimate shown before queueing was USD 0.40 for the two retried letters; the recorded cost was three times that, so a batch estimate for
Writing reviews should be read as a lower bound.

## Not tested (owner QA)

- The admin screen itself ("Bulk upload and review" tab) was not opened by a person: not tested - owner QA.
- Bulk approve and bulk publish of items that DID pass review: the harness never approves (owner-only action).
- Speaking patient testing after review stays the separate, single-card stage it was before.

## Faults fixed after the test (8 Dec 2026)

1. **Writing review estimate about three times too low.** Root cause (production ledger): the estimate averaged each reviewer's last 20 calls across
   BOTH factories, so 108 Speaking card reviews (about USD 0.05-0.06 per call, about 8k characters of input) drowned out the Writing reviews (clinical
   reviewer about USD 0.36 per call, about 22k characters). Fix: the average now uses only earlier reviews from the same factory
   (`AiccReviewService.AverageCallCostAsync`). With today's ledger a Writing review is now estimated close to the measured USD 0.57 to 0.61 per letter instead of about USD 0.20.
2. **No Retry on the single-item page.** The version workflow now shows **Retry review** when, and only when, the latest review stopped for a
   technical reason (one shared rule, `AiccReviewService.FailedForTechnicalReason`, used by the button, the bulk tab and the release; endpoint
   `POST /v1/admin/ai-command-centre/versions/{id}/review/retry`, Content Editor). It returns the version to "automatic checks passed"; Start review then
   resumes the same run with its normal cost confirmation, and reviewers that already answered are not paid again. Self-check row
   "Retry is offered only for a review that failed for a technical reason".

Both: not tested - owner QA (compiled by Build images only).

# Paper-Based Writing Assessment

Owner brief: "OET_Writing_Paper_Based_Design v2.0" (16 Oct 2026). Public name: **Paper-Based Writing Assessment** (never "AI Paper Grader"; no vendor or model names in candidate UI).

Paper-Based is a second **submission format** of the existing Writing assessment. It uses the same case notes, profession lock, entitlement, grader, reviewer, scoring, report and history. Computer-Based is untouched.

## 1. Candidate journey

1. Writing hub: two format cards (Computer-Based / Paper-Based). The last mode is remembered, never hides the other.
2. Choose a case (the existing profession-locked library). With Paper-Based selected, a centered popup shows the timings, the credit rule, a paper/pen/camera checklist and a "do not upload real identifiable patient records" warning. **Start Reading Time** creates the attempt.
3. **Reading (5 min)**: case notes and task visible; no highlighting (OET rule), no editor.
4. **Writing (40 min)**: same notes, highlighting enabled, sticky server-authoritative timer, 10/5/1-minute cues, **Finish Writing & Upload** with a confirmation. No digital answer editor.
5. **Time-up (blocking popup)**: "Writing time has ended. Put down your pen. You can now upload your completed pages. This upload time does not extend the Writing test."
6. **Upload-only window (15 min, configurable)**: take photos / choose files (JPG, PNG, WebP, HEIC where the device decodes it, PDF), 1-5 pages, 25 MB total, rotate / reorder / remove / retake, per-page quality check, phone handoff by QR, resume after interruption. Preview & Submit, then Submit for Assessment.
7. **Status screen** (normal app shell, bottom bar restored): Uploaded, Checking Image Quality, Reading Handwriting, Assessment in Progress, Assessment Ready, plus Please re-upload (only for an objectively unusable photo) / Reviewing your handwriting (neutral, no action; replaces "Verification needed" and "Check your transcript") / Temporary delay / Unable to assess, each with a reason and a next action.
8. **Result**: the existing grading/results pages. Added: a Paper-Based label, the original pages, a read-only transcript and **Report transcription error**. (The "Practice estimate" line was removed from Writing on 2026-10-17.)

## 2. Server rules

- **Clock** is derived from stored timestamps: `ReadingStartedAt`, `+ReadingSeconds` (writing starts), `+WritingSeconds` (writing ends, or the early-finish instant), `+UploadSeconds` (upload ends). The window values are snapshotted on the attempt at start. A refresh, reconnect or second device sees the same clock. `finish-writing` is idempotent and can never extend or restart a clock.
- **Late upload**: after the upload window the attempt stays uploadable for `LateGraceMinutes` (default 24 h). The row is marked `SubmittedLate`; it never changes the grade.
- **Credits** (reworked 16 Dec 2026, `docs/WRITING-PAPER-FUNDING-INCIDENT-2026-12-15.md`): starting a paper attempt checks the entitlement and, for a learner on a FINITE paid balance, reserves the assessment credit at once under the stable reference `WritingCreditReferences.Paper(attemptId)` (`WritingPaperFunding`, `AiCreditReservationService.ReserveWritingAsync`; refused with 402 `ai_credits_insufficient` before the timer starts when the balance cannot cover it). Unlimited Writing, a free sample, a Free Practice campaign unit and the free tier reserve nothing paid. A resume, a retry and a duplicate start reuse the same hold; the grade adopts it (`WritingSubmissionEvaluationPipeline.ResolveCreditReferenceAsync`) so the charge happens once. The hold is released only when the attempt ends with no letter at all (abandon, expiry, 'unable', the orphan sweep, an admin close), and only the learner's own debit is refunded. A hold is never released on a grading retry. Same 2-credit rate as Computer-Based.
- **Submission** is created only after the gate has judged the transcript, with no admin step (never an empty `queued` row - the grading cron would grade it blank). Idempotency key `paper-attempt:{attemptId}`, `InputSource = paper-ocr`, simulation mode `paper`, mode `timed`.
- **Originals** are stored through `IFileStorage` at `writing/paper/{userId}/{attemptId}/{sha256}.{ext}`, content-addressed (an existing key is never rewritten). A replacement is a new row; the old row is soft-removed. Files pass a magic-byte check and ClamAV. Retention: `RetentionDays` (default 365) then the file is deleted and the row kept for audit. User hard-delete removes them.

## 3. Reading the handwriting (two reads + gate)

**Since 13 Nov 2026 (owner directive "Paper-Based Writing: repeated transcript-check loop"; full record `docs/WRITING-PAPER-WORD-REVIEW-2026-11-13.md`):** a candidate NEVER checks, edits or confirms a transcript. The "Check your transcript" screen, the 15% allowance, the alternative-word list, the candidate confirmation gate and the post-result "Correct a misread word" are gone (status `needs_confirmation` is retired; the sweep releases any letter still in it). Words the reads and the photo check cannot settle are re-read blind from their own region of the photograph, matched against the verified handwriting memory, settled only where independent image readings agree, and otherwise put to the owner as ONE small word-level task on the Admin Home (status `awaiting_word_review`, one alert e-mail, Super Admin only); after the owner's last decision the SAME attempt continues to grading by itself on the same charge. The candidate sees one neutral status, "We are reviewing your handwriting to ensure an accurate assessment." Where the 10 Nov text below says the candidate checks, corrects or confirms, read "the owner decides the word".

**Since 10 Nov 2026 (booklet-text incident, owner brief; full record `docs/WRITING-PAPER-BOOKLET-INCIDENT-2026-11-10.md`):** read 2 labels every line it sees as handwritten or printed, with its position; printed booklet text (instructions, headers, page numbers, QR, SAMPLE) is removed from both reads before they are compared, counted or marked; an independent photo check compares the transcript with the page photos; anything it cannot confirm goes to the candidate ("Check your transcript", status `needs_confirmation`) instead of being assessed automatically; case-notes, blank and duplicate pages are left out; pages follow the booklet's printed order; paper letters fail closed at release; and after the result a candidate may correct misread words (photo-checked, regraded free). The rows below describe the two reads and the gate, which still run first; where they say "auto-approved", read "photo-checked, else the candidate checks".

| Step | What |
| --- | --- |
| Read 1 | `IOcrService` with feature code `ocr.writing.handwriting` (the Mistral document OCR row, `mistral-ocr-latest`). One `AiUsageRecord` per call. |
| Read 2 | Independent vision read, direct call (feature code `ocr.writing.verify_read`, provider row `gemini-text`), prompted to transcribe verbatim, never correct, `[?]` for illegible, `[crossed out: ...]` for strikethroughs. Images only (the client converts a chosen PDF to page images; a PDF sent straight to the API is read once and is therefore always held when it carries a high-risk token). |
| Gate | `WritingPaperConfidenceGate` (pure): high-risk tokens (doses+units, frequency abbreviations QD/QID/QDS/QOD/BD/TDS/PRN/OD/OS/OU, dates, negations, bare numbers, `[?]`, crossed-out text that read 1 also contains) must agree between the reads; ordinary-text drift above `DriftThresholdPercent` also holds. Pass => verified. Anything else => **held** by the gate, then **auto-approved** by the paper sweep within about a minute (owner order 2026-10-22: no admin step in Paper-Based assessment; the letter is graded on the transcript the gate kept, and the flags stay on the attempt and in the audit row `writing.paper.auto_approved`). If read 1 fails and `FallbackEnabled`, read 2 stands in as read 1 and the attempt is **always held**. If read 2 is unavailable, the attempt is judged on read 1 only and held whenever a high-risk token is present. Uncertainty is recorded (flags, audit), never queued: a letter is not parked waiting for a person. |
| Admin | Nobody has to act (owner order 2026-10-22). For review after the fact, the attempt list shows page images beside both reads and the flagged spans. Before assessment starts (held, delayed or unable attempts): approve as read, correct the transcript, request re-upload, hold/release, requeue. **After assessment starts: Correct and regrade** (below). |
| Transcript | **Marked on the second read** of each page when that read finished the page (owner order 5 Nov 2026, Admin > Settings > All backend tunables: `writing.paper_mark_on_second_read`, default on). On every other page the transcript is read 1, which stays as the cross-check and the backup, and stays Mistral. `OcrFlagsJson.SecondReadPages` records which pages. Why: on the audited letters read 1 changed what candidates wrote and read 2 agreed with the case notes ("5mg" for 50mg, "cedarlob 2.5mg" for cefaclor 250mg, "sidewalk" for residential) while keeping the candidate's own misspellings. A line a read repeated `writing.paper_read_repeat_limit` times or more (default 5) is a read that looped: every copy is removed before the reads are compared and the words counted, and the page is flagged `read_loop`. |
| Grader and reviewer | Receive the transcript with a note (`WritingPaperGraderNote`) saying what really happened to it: two reads agreed, a person checked it, or it was assessed automatically after the comparison did not fully pass, in which case the note names each reading in the transcript that the other read did not confirm, and says so in any finding that quotes one. It changes no scoring rule. Never penalise layout or transcription artefacts, never assess neatness or scan quality. Case notes remain the primary truth. |

**A second read that stops early is incomplete, not a disagreement** (audit of 4 Nov 2026). Gemini's thinking counts against `max_tokens`: on the old 4,000-token budget every 24-40 s call answered at most 160 visible tokens (about 45% of a full page), so 12 of the first 13 graded letters failed the gate on drift caused by the cut. Now:

- A reply whose finish reason is not `stop`, or that comes back empty, is replayed once on a larger budget. Admin > Settings > All backend tunables: `writing.paper_read_max_tokens` (default 16,000), `writing.paper_read_retry_max_tokens` (default 32,000), `writing.paper_read_short_percent` (default 70). Each physical call has its own usage row, and its `AiUsageRecord.PolicyTrace` records `finish=`, `budget=` and `thinking=`.
- The outcome is stored per page in `OcrFlagsJson.SecondReads` and shown on the admin attempt view.
- A read that still stopped early, or covers less than `paper_read_short_percent` of read 1 whatever its finish reason, flags the page `second_read_incomplete`. It adds nothing to the drift, and read 1's high-risk tokens are recorded as "not confirmed", never as contradicted. It still does not pass the gate, and it is still assessed with no admin step.
- A cut-off second read never stands in for a page read 1 could not read: that page is a retake or a retry, never a graded fragment.

**Correct and regrade** (`POST /attempts/{id}/correct-and-regrade`, reason required). The admin compares the page images with the transcript and corrects it, or leaves it as read. Nothing waits for this: it exists only after the fact, and the owner's no-admin-step rule stands. It replaces the letter's text, grade, report and canon findings in place on the same submission, so one attempt keeps one result and one charge (the credit reference is reused). The grading sweep regrades within about a minute and the grader is told a person checked the transcript. The audit row `writing.paper.corrected_regraded` keeps the before and after text and the previous scores and feedback. What the old result fed into the learner's Error DNA and mistake counts is withdrawn. It is refused while a grading run is in flight and when a tutor has reviewed or the candidate has appealed the letter. Results are never regraded automatically.

**Read again and regrade** (`POST /attempts/{id}/reread-and-regrade`, reason required). Nobody checks the transcript. The sweep reads the pages again with the current second read, does not repeat read 1, runs the gate again (which decides which read each page is marked on), and replaces the result in place in the same way, on the same charge. The grader is told what the two reads really did, never that a person checked. The current result stays until the new read is done, and a failed read leaves it standing. The audit rows are `writing.paper.reread_requested` and `writing.paper.reread_regraded`. It runs only on an admin click: the owner ordered it for the letters whose second read was cut off (4 Nov 2026).

**Telling the candidate** (owner order 5 Nov 2026). After either action, when the new grade lands, the candidate is told once by the usual channels (notification `LearnerWritingResultUpdated`, `WritingPaperRegradeNoticeHandler`), with a link to the result. A first grade never sends it, and a failed run sends nothing.

OCR transcribes; the Writing engine evaluates. OCR output is never improved, autocorrected or completed. Misspellings and tense errors stay as written.

OCR is **not** an `AiPipelineStages` stage: the pipeline store only accepts text-chat providers and its single-writer / Claude Max order contract is guarded by `verify-pipeline-contract.mjs`. The AI Pipelines page shows a read-only "Paper-Based Intake & OCR" panel; provider and timeouts live in `WritingPaperSettings`.

## 4. API

Learner, `/v1/writing/paper` (policy `LearnerOnly`):

| Method | Path | Purpose |
| --- | --- | --- |
| GET | `/availability` | enabled, credits per assessment, remaining assessments, windows, limits |
| POST | `/attempts` `{scenarioId}` | start (idempotent resume of an open attempt for the same case) |
| GET | `/attempts?active=true` | the learner's open attempts (resume banner) |
| GET | `/attempts/{id}` | attempt view (clock, state, pages) |
| POST | `/attempts/{id}/finish-writing` | end writing early (idempotent) |
| POST | `/attempts/{id}/pages` | multipart: `file`, optional `source`, `clientQuality`, `width`, `height`, `replacePageId` |
| DELETE | `/attempts/{id}/pages/{pageId}` | remove a page before submit |
| PUT | `/attempts/{id}/pages/order` `{pageIds}` | reorder |
| POST | `/attempts/{id}/submit` | upload complete; starts checking (idempotent) |
| GET | `/attempts/{id}/pages/{pageId}/content` | the original image (owner only) |
| GET | `/attempts/{id}/transcript` | read-only text that was assessed; `verified` is true only when two reads agreed or a person checked it |
| POST | `/attempts/{id}/report-transcription-error` | `{pageNo?, span?, note?}` |
| POST | `/attempts/{id}/handoff` | QR token + URL (15 min, attempt-bound) |
| POST | `/attempts/{id}/abandon` | leave before submitting |
| GET | `/by-submission/{submissionId}` | the attempt behind a submission (results page card) |
| GET | `/handoff/state?token=` | anonymous, token only |
| POST | `/handoff/pages` | anonymous multipart: `token`, `file`, ... |
| DELETE | `/handoff/pages/{pageId}?token=` | anonymous |
| GET | `/handoff/pages/{pageId}/content?token=` | anonymous thumbnail |

Retired 13 Nov 2026 (no longer routed): `GET /attempts/{id}/confirmation`, `POST /attempts/{id}/confirm-transcript`, `POST /attempts/{id}/retake`, `POST /attempts/{id}/correct-transcript`. The attempt state `handwriting_review` replaces `verification_needed` and `check_transcript`.

Admin word review, `/v1/admin/writing/paper/word-review` (policy `AdminSystemAdmin`, Super Admin only): `GET /summary`, `GET /tasks?status=open|resolved|all`, `GET /tasks/{attemptId}`, `POST /tasks/{attemptId}/items/{itemId}/decision` (`confirm|enter|illegible|remove|wider`), `POST /tasks/{attemptId}/items/{itemId}/reopen`, `GET /memory`, `POST /memory/{id}/disable`, `GET /metrics?window=7d|30d|all`. Shapes: `Contracts/WritingPaperWordReviewContracts.cs`, `lib/writing/word-review-types.ts`.

Admin, `/v1/admin/writing/paper` (policy `AdminAiConfig`): `GET|PUT /settings`; `GET|PUT /rules`, `DELETE /rules/{id}`; `GET /overview?window=today|7d|30d|all`; `GET /attempts?status=&search=&page=&pageSize=`; `GET /attempts/{id}`; `GET /attempts/{id}/pages/{pageId}/content`; `POST /attempts/{id}/{approve|correct|correct-and-regrade|reread-and-regrade|request-reupload|hold|release|requeue}`; `POST /self-check`.

Response shapes: `backend/src/OetLearner.Api/Contracts/WritingPaperContracts.cs` (TypeScript mirror: `lib/writing/paper-types.ts`).

## 5. Access control

`WritingPaperAccessRule` rows (scope `profession` | `plan` | `user`) override the global switch. Resolution: user rule, then plan rule (the learner's effective plan code), then profession rule, then the global switch. No rule means follow the global switch. Shipped ON (owner decision 2026-10-17); the admin kill switch is `GlobalEnabled`.

## 6. Admin metrics and cost

Window Today / 7 / 30 / All: uploads, OCR passed, retakes, held, unable, late uploads, p50/p95 processing time, oldest queue age, fail rate by stage (upload, preflight, read 1, read 2, verification), per-profession counts. Cost is computed from `AiUsageRecord` rows for the feature codes `ocr.writing.handwriting` and `ocr.writing.verify_read` (OCR) and `writing.grade` / `writing.grade.review` for the same submissions (grading), reported separately plus the total per completed paper letter, split API vs subscription.

**OCR monitoring (owner directive 2026-10-17):** a permanent, read-only "OCR monitoring" section on this page (`GET /v1/admin/writing/paper/ocr-monitor`) with Today / 7 days / 30 days / All time, plus an OCR section in the daily 23:59 Cairo AI Cost & Usage Report. Providers, success/failure, retries, fallbacks, latency, cost, gate pass rate and a second-read evidence block (the second read stays on; quality first). Details and alert rules: `docs/ops/AI-MONITORING.md`.

## 7. Safeguards and non-negotiables

- Selecting Paper-Based never creates a second case-notes collection, different answer keys or weaker profession access.
- OCR failure is not a grading failure; stage metrics keep them apart.
- Never score pen-manship, scan quality or upload quality.
- No vendor/model names in candidate copy. No promise of an official OET grade.
- Failed uploads, OCR rejection, retakes and infrastructure retries never consume an extra assessment.
- The QR handoff token is attempt-bound, scope `upload`, 15 minutes, and can only add/list/remove pages of that attempt. A file-upload fallback is always shown.

## 8. UAT matrix (owner runs; there is no automated QA)

For each of the 12 professions x up to 3 case types (routine, urgent, discharge/transfer where present): clear handwriting 1/2/3 pages; abbreviations, doses, dates, negatives (QD/QID, 1 mg/10 mg, 12/04 vs 12/07, no allergy); blurred / rotated / cut / glare / PDF / HEIC; cross-outs and inserts; refresh, network drop and QR handoff; duplicate submit and retry (exactly one assessed attempt, one charge); the same letter typed vs handwritten (equivalent evidence and score within calibration tolerance). Evidence to record: pass/fail matrix, redacted scans and transcripts, score comparison, average and p95 processing time, OCR cost per attempt, reasons for every failed run. The admin **Paper-Based self-check** (`POST /v1/admin/writing/paper/self-check`) exercises the confidence gate on golden clinical cases on the server, on an admin click only; it calls no provider and never runs in CI.

## 9. Open owner decisions (defaults shipped)

Paper-Based credit rate (2 credits, same as Computer-Based); package-level inclusion statements (none made - the entitlement is the same Writing letter); retention window (365 days); late-upload grace (24 h); upload window (15 min); accuracy thresholds (drift 12 %, any high-risk disagreement holds); human-admin verification capacity.

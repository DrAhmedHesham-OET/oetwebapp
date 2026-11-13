# Paper-Based Writing: printed booklet text graded as the candidate's letter (incident 9 Nov 2026)

Owner brief: `OET_Paper_Based_OCR_and_Reviewer_QA_Faisal_10Nov2026_v2.pdf` (10 Nov 2026), items P0-01..P0-07, P1-01..P1-07,
P2-08, RC-01..RC-05, T01-T17. Owner decisions taken on 10 Nov 2026 (popup): (1) uncertain readings go to the CANDIDATE to
check before grading; (2) after a result, a candidate's correction is photo-checked and regraded free; (3) paper letters fail
closed (hold and retry, alert after 1 hour); (4) both affected letters regraded free and the candidates told once.

Status: built; not tested - owner QA. Evidence of the live release and of the two regrades is in section 9.

**Superseded in part on 13 Nov 2026** (`docs/WRITING-PAPER-WORD-REVIEW-2026-11-13.md`): decision (1) and decision (2) below (the candidate checks the transcript; the candidate corrects after the result) are withdrawn. A candidate never checks or edits a transcript; unresolved words go to the owner as a word-level task. The booklet-text removal, the photo check, the feedback check and fail-closed release described here are unchanged.

## 1. What happened (proven from production rows, read-only)

Two real learners, both on the Mr Allen Mathis cardiology task, 9 Nov 2026:

| Attempt / submission | Booklet version | Effect |
| --- | --- | --- |
| `2ccba9a1` / `b0db06c9` (16:27 UTC) | "Only answers on Page 2 and Page 3 within the lines provided will be marked." | Genre & Style 5/7, Major correction "Delete both examination-instruction paragraphs", raw 24, 320 C+ |
| `0d4c783e` / `3514649e` (22:31 UTC) | "Only answers on Page 1 and Page 2 will be marked." | Organisation & Layout Minor correction on the same text; reviewer moved 330 -> 350 B and kept it |

These were the only 2 of 23 graded paper letters with booklet text in the assessed transcript. A third (`a7b2d949`) had it in
read 1 only; its transcript came from read 2 and was clean.

## 2. First contamination point and why every later stage missed it

1. **Read 1** (Mistral OCR, `mistral-ocr-latest`) transcribes everything printed on the page, including the booklet header at
   the top of page 2. This is where the text entered. It is not a character-recognition fault: OCR read printed text correctly.
2. **Read 2** (Gemini `gemini-3.8-flash`, independent vision read) correctly left the printed header out (finish `stop`, complete).
3. **The confidence gate's coverage rule** (`writing.paper_read_short_percent`, 70%) measured read 2 against read 1. Read 1 was
   longer by exactly the printed header, so the correct read 2 covered 58% / 66% of it and was called "second read incomplete".
   The page was therefore marked on read 1, booklet text and all. The same extra lines pushed word drift over 12%.
4. **The gate did not pass**, so under the rule of 22 Oct 2026 (no admin step) the letter was assessed automatically
   (`writing.paper.auto_approved`).
5. **Grader** (paid API, `claude-opus-5-5`) was told "a machine transcript of a handwritten letter, not checked" and the
   unconfirmed tokens. Nothing told it a booklet could be in the text; it treated the instruction as the candidate's.
6. **Jev advisory checks** ran and raised `verify_flag` (non-blocking since 4 Nov 2026); they see the transcript only.
7. **Deterministic rules**: `BUILTIN.letter_body_length` even said "including the examination instructions" (advisory, no block).
8. **Secondary reviewer** (Codex `gpt-6.1-sol`, Enforce) reviewed both letters ("corrected"), kept the finding. It saw only the
   transcript, the case notes and the paper note: the same contaminated input as the grader (shared blind spot, RC-02).
9. **Release** happened at the 15-minute read-time window. No stage checked who wrote the criticised words.

## 3. Reviewer-by-reviewer table (RC-01, required deliverable)

Letter `b0db06c9` (letter `3514649e` is the same except as noted).

| Stage | Invoked | Input | Output / decision | Missed clue | Bypass reason | Corrective action |
| --- | --- | --- | --- | --- | --- | --- |
| Read 1 Mistral OCR | yes, 16:26:01 and 16:27:11 | page photos | full text incl. printed header | n/a (reads all print) | none | printed text removed by provenance + booklet filter before anything is compared |
| Read 2 Gemini | yes, 16:26:05 and 16:27:14 | page photos | handwriting only (correct) | none | none | now returns every line with origin printed/handwritten/uncertain and position |
| Confidence gate | yes | read 1 + read 2 | fail (drift 12.7%, page 2 "incomplete" at 58%) | the 42% gap WAS the booklet header | coverage rule mis-attributed the gap | filter before coverage/drift (fixes the false "incomplete") |
| Auto-approval | yes | gate result | assessed on read-1 page 2 | uncertainty ignored by design | 22 Oct rule | replaced: photo check, then the candidate checks; never graded unconfirmed |
| Grader Claude Opus | yes, 16:27:24 | transcript + notes + paper note | Genre & Style 5/7, Major correction | instruction-like text in a letter | no instruction about booklets | paper note now says booklet text is not the candidate's; assessor boundary blocks it before grading |
| Canon detect | no (plan-gated) / yes on `3514649e` | transcript | - | - | `feature_not_in_plan` | unchanged |
| Jev verify/findings/criteria/outcome | yes | transcript | `verify_flag` (non-blocking) | did not name the cause | flags never block (4 Nov rule) | unchanged; the photo check and feedback check are the blocking controls |
| Rule engine | yes | transcript | advisory length note mentioning "examination instructions" | noticed, advisory only | advisory | feedback check now drops/blocks any correction citing non-candidate text |
| Secondary reviewer Codex gpt-6.1-sol | yes, 16:29:22, 215 s | transcript + findings + paper note (no photo) | reviewed, kept finding, 320 -> 320 | same corrupted input | shared blind spot | told about booklets; can no longer see booklet text; feedback check runs after it |
| Release | yes | final grade | published 16:32:57 | none checked authorship | none existed | fail-closed paper release + feedback check + held-letter alert |

## 4. What was built (production behaviour)

| Item | Change | Where |
| --- | --- | --- |
| P0-01, P1-01, P1-03, T01-T03, T05 | Printed booklet text removed by provenance (read 2's printed lines) and by booklet word families tolerant to versions and OCR distortion (not a literal blacklist), BEFORE comparison, coverage, drift and marking. Glued handwriting on the same OCR line is kept. A bare "3/11" is never taken for a page number. | `WritingPaperBookletFilter`, `WritingPaperConfidenceGate` (`FilterBooklet`), tunable `writing.paper_booklet_filter_enabled` |
| P0-03 | Read 2 returns JSON: each line's text, origin, box (0-1000 grid), paragraph start; page kind, legibility, issues, printed page number. Stored per page (`OcrFlagsJson.Provenance`); every excluded span is stored with its reason (`Excluded`). | `WritingPaperSourceCheck.ParseRead`, `WritingPaperVisionReader` (prompt `paper-read2.v2`) |
| RC-02, T12, T14, P0-04, P0-05, P1-06, T07, T09 | Independent photo check: one vision call with all page photos and the transcript. Reports text that is not handwriting, handwriting missing from the transcript, and settles each unconfirmed reading. A printed line is removed automatically only when a second independent signal agrees; everything else goes to the candidate. An unreadable reply is never a pass. | `IWritingPaperVisionReader.CheckTranscriptAsync`, feature `ocr.writing.source_check`, tunables `writing.paper_source_check_*` |
| P0-06, T06, decision 1 | "Check your transcript": anything not confirmed goes to the candidate (status `needs_confirmation`, state `check_transcript`): photos beside the transcript, marked points, small edits only (`writing.paper_confirm_max_change_percent`, 15), changed words photo-checked, then graded (`candidate_confirmed`). Rounds capped (`writing.paper_confirm_max_rounds`, 3), then held for an admin with an alert. No credit until graded. Retake instead is one button. | `WritingPaperService.Get/ConfirmTranscriptAsync`, `RequestRetakeAsync`, `PaperTranscriptCheck.tsx` |
| P1-02, T06 | A page the second read calls unreadable (blur, dark, glare, cut-off, rotated) is retaken before grading (`writing.paper_retake_on_unreadable`). | `WritingPaperProcessingService` |
| P1-05, T08 | Case-notes, blank and duplicate pages are left out (and photo-checked); pages are assembled in the booklet's printed page order when every page has a distinct one. | `WritingPaperProcessingService.BuildReads` |
| P0-02 (assessor boundary) | A machine-verified transcript that still holds booklet wording never reaches the grader: it goes to the candidate check. | `StartAssessmentAsync` |
| P0-02, RC-03, T13 | Feedback check after review: a correction quoting booklet wording or an excluded span is unsupported. Coaching-only ones are dropped; a score-bearing one discards the grade and grades again from scratch on the same credit (`writing.paper_feedback_gate_max_regrades`, 2), then holds the letter. | `WritingPaperFeedbackGate`, `ApplyPaperFeedbackGateAsync` |
| RC-04, T15, decision 3 | Paper letters fail closed: no completion on the primary grade after a reviewer outage, time-out or near-window; retries at most every 15 min until 72 h; one admin alert after 60 min. Computer-Based unchanged. | `WritingSubmissionEvaluationPipeline`, `WritingPaperProcessingCron.AlertHeldLettersAsync`, tunables `writing.paper_fail_closed`, `_hold_*` |
| Grader / reviewer | Paper note tells both that printed booklet text is never the candidate's and must not be quoted, criticised or counted; new verification wording for `photo_checked` / `candidate_confirmed`. | `WritingPaperGraderNote` |
| P1-07, T10, T17, decision 2 | After the result: "Correct a misread word": capped edits (`writing.paper_self_correction_max_change_percent`, 10; `writing.paper_self_corrections_max`, 2), photo-checked, then regraded in place free (before/after in the audit row, candidate told when the grade lands). Unconfirmed -> result stays, report for an admin. | `SubmitCorrectionAsync`, `ApplyCandidateCorrectionAsync`, `CorrectTranscriptDialog.tsx` |
| P2-08 | One "Suggested fix" label: a fix already prefixed by the grader is cleaned on the server and on the page. | `WritingCandidateText.Clean`, `lib/writing/candidate-text.ts` |
| RC-05 | Admin attempt view: stage-by-stage trace (every read, check, grader, reviewer, release), excluded spans, per-line provenance, photo checks, candidate rounds, published corrections mapped to page lines. | `WritingPaperAdminService.BuildTraceAsync/BuildFindingMapAsync`, `integrity-sections.tsx` |
| P0-07, delivery 06 | Booklet-text check of every graded paper letter (transcript and feedback). | `GET /v1/admin/writing/paper/booklet-audit`, `booklet-audit-panel.tsx` |
| Delivery 09 | Overview "Integrity controls": printed lines removed, photo checks, candidate checks, corrections, feedback blocks, held alerts, upload-to-result p50/p95. | `IntegrityStatsAsync`, `overview-panel.tsx` |

Every new switch, limit and model is an admin tunable (Admin > Settings > All backend tunables, area Writing).

## 5. Admin-only self-check (T01-T17 golden cases, on-demand, never CI)

`POST /v1/admin/writing/paper/self-check` now also runs `WritingPaperIncidentSelfCheck` through the real pure functions: T01
(incident reproduced with the filter off, clean with it on, the correct second read no longer "cut off", handwriting kept,
exclusions recorded), T02 (sample booklet header, page number, SAMPLE), T03 (both wordings, other page numbers, OCR distortion),
T04/T16 (a candidate's own instruction-like line kept and sent to the photo check), T05 (handwriting on the printed line kept;
a short date line kept), T08 (case-notes page left out), P1-05 (booklet order), T12/T14 (faulty extraction flagged; photo check
plus booklet wording removes the line; photo check vs second read conflict goes to the candidate), T13 (feedback on the
printed instruction rejected, on the candidate's own words kept), T15 (an unreadable photo-check reply and a skipped point are
never a pass), read-2 JSON parsing (printed kept out, page number, cut-off recovery), P2-08 (one label), P1-07 (correction limit).
It calls no provider and writes nothing.

## 6. Not covered by code (owner QA / manual)

- Provider behaviour on real photos (the structured second read, the photo check) is proven only on real letters: run Read again
  and regrade on a letter and read its trace. T06 (blur/rotation), T07 (faint pen), T09 (clinical tokens) and T11 (Computer-Based
  unchanged) are owner UAT.
- Word error rate, omission rate and clinical-token accuracy need a human-transcribed, consented regression set; none exists.
  The overview reports the proxies (photo-check outcomes, candidate corrections) and upload-to-result time.
- The OCR read 1 itself is unchanged (Mistral cannot be told to skip print); printed text is removed after it.

## 7. Rollback

Each control is a tunable that can be switched off from Admin > Settings without a deploy:
`writing.paper_booklet_filter_enabled`, `writing.paper_source_check_enabled`, `writing.paper_retake_on_unreadable`,
`writing.paper_fail_closed`. Code rollback: `gh workflow run production-deploy.yml -f sha=<previous-sha>`.

## 8. Risks

- More letters will now ask the candidate to check the transcript (19 of 23 past letters had readings the reads disagreed on;
  the photo check settles the clear ones). Watch "Candidate checks waiting" on the overview.
- The photo check is one more Gemini call per letter (cost and about 20-60 s).
- A held paper letter keeps retrying (paid grading calls when the grader failed) until 72 h; the admin alert fires after 60 min.

## 9. Release and regrade evidence

- Release `097834f62`: Build images run 42888094282 (green), Deploy production run 42891638775 (green), live on slot green
  10 Nov 2026 20:07 UTC (web, api ready and live health 200, serving image proof OK).
- Paper-Based self-check on production after the deploy: 50 passed, 0 failed (all incident cases included).
- Booklet-text check on production: 3 letters found. The 2 known letters, plus `abaff363` (submission `fbaef050`), whose transcript's
  first line was the printed booklet title "Answer Booklet" (confirmed printed on the page 1 photo). No feedback quoted it. On the
  owner's order (11 Nov 2026) it was corrected and regraded the same way (only that line removed): raw 22 -> 21 (Genre & Style
  7 -> 6, the fresh grade's own judgement), scaled 290 -> 290, Grade C unchanged; the candidate got the one-time notice.
- Read again and regrade on the two letters ran the new pipeline (booklet text removed from both new transcripts) and the photo
  check held both instead of publishing: `2ccba9a1` on a hyphen ("No Q-wave" vs "No Qwave", now accepted as the same reading,
  commit after 097834f62), `0d4c783e` on a real reading-order fault in the new read ("Convenience." moved to the start of a line).
  Both were then fixed with Correct and regrade, removing only the two printed lines (checked against the page photos) from the
  graded transcript. The handwriting text is unchanged. Before and after are in audit rows `writing.paper.corrected_regraded`.

| Letter | Before | After |
| --- | --- | --- |
| `b0db06c9` (attempt `2ccba9a1`) | raw 24, Genre & Style 5/7, 320 C+, Major correction on the booklet text | raw 29 (3/4/5/7/6/4), Genre & Style 7/7, 360 B, no booklet correction |
| `3514649e` (attempt `0d4c783e`) | raw 28, Org & Layout 6/7, 350 B, Minor correction on the booklet text | raw 30 (3/5/5/6/7/4), Org & Layout 7/7, 350 B, no booklet correction |

No second credit was charged (same submission, same credit reference). Both candidates got the one-time "Your Writing Assessment
Score has been updated" notice (2 inbox rows, 10 Nov 2026 20:2x UTC).

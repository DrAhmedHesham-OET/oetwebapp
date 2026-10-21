# Listening post-submission review: complete fix (21 Oct 2026)

Owner specification: `OET_Listening_Complete_Fix_Specification_21_Oct_2026.pdf` (issues LIS-01 to LIS-08, validation plan T01-T08, G01-G06, U01-U08).
This file is the developer response the specification asks for (section 17 and the delivery checklist). Status of each item is stated plainly; nothing is claimed as tested that was not.

Not tested by automation: the owner's directive (2026-10-06) forbids automated QA everywhere. Verification below is production data (read-only), the build and deploy gates, and on-demand admin checks that run on the server on an admin click. Device UI tests (Android, iPhone, tablet, desktop) are **owner QA**; the manual checklist is in section 9.

## 1. What the screenshots showed, and what was actually wrong

The first report ("the team removed all Listening scripts") was checked against production on 21 Oct 2026. **Nothing had been removed.** All 37 Listening papers still carry their Audio Script PDF (created 22 Jun to 23 Aug), the PDF files are in storage, no admin audit event touched a paper after 24 Sep, and the script PDFs were served with HTTP 200 the same morning.

What candidates saw was real, and had four independent causes:

| ID | Root cause (exact) | Where |
|---|---|---|
| LIS-01 / 02 | A **separate part** (Part A / B / C practice) never receives the whole-paper script PDF (by design since 25 Aug, so Parts B and C of a paper not yet attempted are not exposed), and **no paper has time-coded transcript segments** (0 of 299 extracts). The review therefore reported "0 segments" and "no complete script" for every separate part. The text of every script was already stored on the paper (`ExtractedTextJson[assetId]`) but was never shown. | `ListeningLearnerService.ApplyQuestionScope`, `ListeningFullTranscriptViewer` (removed) |
| LIS-05 | **Authored accepted alternatives were never credited.** The global Listening policy flag `ShortAnswerAcceptSynonyms` is `false` (set 7 Jun 2026) and every attempt since 25 Aug captured it (669 of 669 attempts), so `ListeningGradingService` ignored `AcceptedSynonymsJson`. Production proof: **395 answers in 177 attempts across 18 papers** were marked wrong although they exactly match an authored alternative ("septicemia", "H pylori", "playing rugby", ...). | `ListeningGradingService.GradeAttemptAsync` |
| LIS-06 | Part B/C marking was already by option key (A/B/C), but the review showed the correct option's text only and the learner's raw key, so "Printed answer key: C" sat beside a sentence. | `ListeningLearnerService.ReviewItemDto` |
| LIS-07 | 15 papers store the placeholder stem "See PDF" and 15 store one generic sentence ("What does the speaker identify as the main clinical priority?") on all 24 Part A items (migration `20261128000000_FixAllListeningPartBAndCStems` rewrote sentinel stems). Two unrelated answers therefore appeared under one prompt. The real source is the authored note body of each Part A extract (exactly 12 gaps per extract on every paper). | `ListeningPartANotes`, `ListeningLearnerService.ApplyPartAPrompts` |
| LIS-03 / 04 / 08 | Two post-submit pages (`/listening/results/[id]` and `/listening/review/[id]`) each carried overlapping cards; the review page had a second playback system (Extract Map) and internal metadata ("Accent not specified"). | both pages, replaced |

## 2. What changed

Backend (`backend/src/OetLearner.Api`):
- `Services/Listening/ListeningScriptParser.cs`, `ListeningScriptModels.cs`, `ListeningScriptAccessBuilder.cs`: deterministic parser of a paper's own Audio Script text into A1, A2, B, C1, C2 (families covered: printed official scripts, Kaplan, reconstructed Nova scripts, timed speaker captions). Boundaries come from what is spoken ("six different extracts", "two different extracts", "extract two, questions 13 to 24", "questions 37 to 42"). Nothing is generated or borrowed from another paper. If Part A, B and C cannot be located with plausible sizes the result is `whole_only`, never a guess.
- `ListeningLearnerService`: review payload gains `scriptAccess` (sections gated to the submitted parts; the whole-paper PDF only for a full exam whose text is not verified), per-item `correctOptionKey`, `learnerOptionKey`, `acceptedAlternatives`, `sectionCode`; Part A prompts derived from the note body at review time (the exam player is untouched); an explanation that only restates "Printed answer key: ..." is no longer presented as an explanation.
- `ListeningGradingService`: authored accepted alternatives always earn credit (the policy flag no longer changes marking; fuzzy matching, unlisted synonyms and genuine misspellings are still refused). `RemarkAuthoredVariantsAsync` re-marks an attempt against the question versions and score-conversion table captured at its start, with an audit event holding the score before and after. `ListeningLearnerGradingService` (pathway drills) follows the same rule.
- `ListeningScriptRepairService` / `ListeningScriptRepairWorker` (ai-worker only): finds Audio Script PDFs whose cached text is squashed, unstructured, a cover page or a scan, re-reads that one PDF page by page (PdfPig text layer, Mistral OCR for scanned pages) and replaces the cache only when the new text is better. Each attempt is an audit event (`listening.script.repair_attempt`); an asset is retried at most three times automatically, six hours apart.
- `ListeningIntegrityService` + `ListeningIntegrityAdminEndpoints`: admin report (script readable and split, Part A prompts derivable, key consistency), grading self-check (real `Evaluate` on every authored alternative and every Part B/C option, plus wrong-answer cases), re-mark preview and re-mark.
- `ListeningAuthoredVariantRemarkWorker` (ai-worker only): one idempotent re-mark of the attempts that lost credit; switch off with `Listening:AuthoredVariantRemark:Enabled=false`.
- `ListeningStructureService.ValidatePaperAsync`: a paper whose script has no readable text is publish-blocked (`listening_script_text_unreadable`); readable text whose parts are not found is a warning (`listening_script_parts_unverified`). This is the recurrence guard for new uploads.
- `ContentTextExtractionService.ReplaceAssetTextAsync`: merges one asset's re-read text into the paper blob (RowVersion-fenced, like a forced extraction).

Frontend:
- `components/domain/listening/post-submit/ListeningPostSubmitReview.tsx`: the one post-submit page, rendered by both routes: result, part breakdown, **one audio player with A1 | A2 | B | C1 | C2 tabs**, **one inline Show Script control** (expand and collapse in place, section tabs, speaker labels, vocabulary lookup kept), then a compact question review ("To review" filter, unanswered shown separately from incorrect, `C - option text`, "Also accepted: ...", Replay section / Read script / Play evidence links, report control).
- `ListeningPartBreakdown` has a phone layout (no sideways scrolling). `AnswerComparisonCard` shows accepted alternatives. `ReportAnswerControl` now says what it does (the report goes to the content team and is tracked: Waiting / Being reviewed / Reviewed).
- `ListeningFullTranscriptViewer` and both old page bodies are removed.
- Admin: Content > Listening gets the "Post-submission integrity" panel; the policy page shows the accepted-alternatives switch locked on.

## 3. Inventory (production, read-only, 21 Oct 2026)

| Item | Count |
|---|---|
| Listening papers | 37 (36 published, 1 draft "Listening Sample 1") |
| Papers with an Audio Script PDF attached (primary) | 37 of 37 |
| Papers with relational questions / JSON-only | 30 / 7 (6 Nova papers are projected lazily on first Part practice; 1 is the draft) |
| Questions (relational) | 1,254: 720 short answer, 534 multiple choice |
| Short-answer questions with authored alternatives | 253 (467 have a single answer) |
| MCQ shape (3 options, 1 correct, printed key = correct key) | 534 of 534 correct |
| Printed-key explanation equal to the structured key | 718 of 720; the other 2 differ only by letter case of a duplicate ("botox, Botox") |
| Part A prompts that are placeholders | 720 (360 "See PDF", 360 generic) |
| Part A extracts with a note body of exactly 12 gaps | 60 of 60 |
| Submitted attempts with an intact question-version pin | 411 of 411 (so the re-mark meets no drift) |

## 4. Transcript audit (state before the repair worker ran)

| Class | Papers | Meaning |
|---|---|---|
| Parsed `verified` immediately | 11: Kaplan, Atlas Sample Tests 1, 2, 3, 4, 5, 9, Nova 12, 13, 14, 17 | Text is clean and A / B / C were found; every separate part and the full exam can show its script on deploy. |
| Squashed text (words fused by an old extractor) | 10: Nova 1 to 10 (timed speaker captions) | Re-read automatically by the worker (PdfPig word boxes). A pdftotext re-read of all ten parses to A / B / C / C1 / C2 / A2. |
| Unstructured text (page read as one line) | 7: Nova 11, 15, 16, 18, 19, 20 and the draft Listening Sample 1 | Re-read automatically. The current extractor already reads Nova 12, 13, 14 and 17 (same family) cleanly, and a pdftotext re-read of these six also splits into A / B / C / A2 / C2. |
| No text layer (scans) | 7: Atlas Sample Tests 6, 7, 8 (CamScanner), 10, 11, 12, 13 | OCR by the worker (Mistral OCR, key present and tested 17 Oct). Result is **not known until the worker has run**; see section 8. |
| Readable but not splittable | 2: Atlas Sample Tests 14, 15 | The attached PDF is a printout of an E2Language web page ("Show Transcript", scores, timestamps); it has no continuous script and no Part A transcript. **Source defect, reported, not repaired**: a full exam shows the original PDF; a separate part says the script is not available yet. A proper script PDF must be uploaded for these two. |

Until a paper's text is verified: a full exam opens the original script PDF; a separate part shows "The script for this section is not available yet." Nothing is ever fabricated and a separate part never receives other parts' text.

## 5. Accepted-answer audit and marking proof

- Before: 395 answers (177 attempts, 18 papers) marked wrong although they match an authored alternative exactly. After: `acceptSynonyms` is constant `true`; `POST /v1/admin/listening/integrity/grading-self-check` feeds every authored alternative, a case/spacing variant, a deliberately misspelt answer, an answer with extra words, a blank, every Part B/C option key, every option's text and an unknown key through `ListeningGradingService.Evaluate` and lists any failure. G01, G02, G03, G04, G05 and G06 are covered by that one report (it runs over all papers, which includes every 42-question full exam and its part equivalents).
- Re-mark: `ListeningAuthoredVariantRemarkWorker` re-marks the affected attempts once after deploy (the one attempt on an administrator hold is skipped). Each change is an audit event `listening.marking.authored_variant_remark` with raw and scaled score before and after, so it can be traced and reversed. An attempt whose result would not change is left exactly as it was (no score, evaluation, version or audit write), so restarts never churn data. Preview and re-run: Admin > Content > Listening > Post-submission integrity.

## 6. Part B/C mapping

Marking was already by stable option key (A/B/C, `ListeningQuestionOption.OptionKey`); legacy answers that stored the option text still resolve to the same option. The review now sends `correctOptionKey` and `learnerOptionKey` and shows "C - [option text]". The grading self-check's `option_key_marks_by_identity` and `option_text_resolves_to_same_option` categories prove it for every option of every question.

## 7. Recurrence protection

New or replaced Audio Script PDFs are re-read automatically if the text is weak; the publish gate blocks a paper whose script has no readable text; the admin report lists every paper's script status and Part A / key findings; accepted alternatives cannot be switched off by a policy flag.

## 8. Blockers and exceptions (explicit)

1. Atlas Sample Tests 14 and 15: script PDF is a web-page printout (see section 4). Needs a proper script PDF.
2. Atlas Sample Tests 6, 7, 8, 10, 11, 12, 13: scanned script PDFs. OCR output quality is checked by the integrity report after the worker has run; an OCR text that does not split into A / B / C stays `whole_only` or `unreadable` and is listed there.
3. Reading uses the same default (`ShortAnswerAcceptSynonyms = false`) for its own marking. It was not changed here (outside this specification); check it separately.
4. Device UI evidence (Android, iPhone, tablet, desktop) and a recorded candidate journey are owner QA.

## 9. Manual acceptance checklist (owner QA)

- T02 to T05: submit Separate A, B, C and a full exam on a verified paper; Show Script opens the right sections only; unsubmitted parts never appear.
- T06 / T07: reload the review; script and audio are still there and the score is unchanged.
- U01 to U04: exactly one Show Script control (expands in place, no new page), one audio player with section tabs, no Extract Map, no "Accent not specified", no "0 segments".
- U05: a separate-part review's network response has no other part's script (`scriptAccess.sections`) and no `audioScriptUrl`.
- U06: unanswered items are amber "Not answered", wrong items red; Part B/C show "C - text".
- U07: phone widths: no sideways scrolling, Sami and the bottom bar do not cover the review.
- G01: type an authored alternative (for example "septicemia" for Atlas Sample Test 3 Q6) in a Part A practice; it is marked correct.

## 10. Rollback

Code: `gh workflow run production-deploy.yml -f sha=<previous-sha>`. Data: the only data writes are audit-evidenced: re-marked scores (`listening.marking.authored_variant_remark`, before and after values) and replaced script text (`listening.script.repair_attempt`, with the old and new state and length; the old text is not retained, but the PDF is, and a forced re-read reproduces it).

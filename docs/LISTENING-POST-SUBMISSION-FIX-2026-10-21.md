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

## 4. Transcript audit (measured in production, 21 Oct 2026)

| Class | Papers | Result |
|---|---|---|
| Readable and split into A / B / C when first checked | 11: Kaplan, Atlas Sample Tests 1, 2, 3, 4, 5, 9, Nova 12, 13, 14, 17 | `verified` from the first minute of the deploy. |
| Squashed or unstructured text (old extractor) | 17: Nova 1 to 11, 15, 16, 18, 19, 20 and the draft Listening Sample 1 | Re-read by the ai-worker at 12:08 UTC from the PDF text layer: every one is now clean text and `verified`. |
| Scans stamped "Scanned by CamScanner" | 3: Atlas Sample Tests 6, 7, 8 | The first re-read (12:08 UTC) left them unread: each page's 21-character watermark passed the 20-character per-page minimum, so the page images were never recognised. Fixed in `c95cdeabe`; re-read at 12:29 UTC by Mistral OCR: 25.5k characters each, `verified`. |
| The PDF itself says the script was never supplied | 4: Atlas Sample Tests 10, 11, 12, 13 | OCR shows the collection's own stand-in page ("Sorry, this part is missing"). **Source defect, reported, not repaired**: no script exists for these four. Reported as `script_source_reports_missing` and not re-read. |
| Readable but not splittable | 2: Atlas Sample Tests 14, 15 | The attached PDF is a printout of an E2Language web page ("Show Transcript", scores, timestamps) with no continuous script. **Source defect, reported, not repaired**. |

Result: **31 of 37 papers (30 of 36 published, plus the draft) show their script**; the 6 published papers without one are 10, 11, 12, 13, 14 and 15. Until a paper's text is verified: a full exam opens the original script PDF; a separate part shows "The script for this section is not available yet." Nothing is fabricated and a separate part never receives other parts' text.

Section sizes of the verified scripts (A1 / A2 / B / C1 / C2, characters) are between 3.0k and 8.5k each; no section is empty. **Source mismatch found: Atlas Sample Test 8.** Its PDF opens with a page from Practice Test 2 (the Sarah Croft heading) before Practice Test 3's own text (Robert Miller), so its A1 tab starts with a stray extract heading. The script text is exactly what the PDF contains; replace the PDF with a clean Practice Test 3 script.

## 5. Accepted-answer audit and marking proof

- Before: 395 answers (177 attempts, 18 papers) marked wrong although they match an authored alternative exactly. After: `acceptSynonyms` is constant `true`; `POST /v1/admin/listening/integrity/grading-self-check` feeds every authored alternative, a case/spacing variant, a deliberately misspelt answer, an answer with extra words, a blank, every Part B/C option key, every option's text and an unknown key through `ListeningGradingService.Evaluate` and lists any failure. G01, G02, G03, G04, G05 and G06 are covered by that one report (it runs over all papers, which includes every 42-question full exam and its part equivalents).
- Re-mark: `ListeningAuthoredVariantRemarkWorker` re-marks the affected attempts once after deploy (the one attempt on an administrator hold is skipped). Each change is an audit event `listening.marking.authored_variant_remark` with raw and scaled score before and after, so it can be traced and reversed. An attempt whose result would not change is left exactly as it was (no score, evaluation, version or audit write), so restarts never churn data. Preview and re-run: Admin > Content > Listening > Post-submission integrity.

**Production result (21 Oct 2026).** The first re-mark (12:13 UTC) failed for all 176 attempts, and the failure was a real defect: when grading credits an answer through an authored alternative it writes a `listening.marking.accepted_variant_used` audit row whose `ResourceId` was `"{attempt id}:{question id}"`, 72 characters, in a `varchar(64)` column. The insert failed and rolled back the whole grading save. It had never run before because every attempt had alternatives switched off; with them on, a learner submit that used an alternative would have failed the same way (no Listening attempt was active in the window). Fixed in `838a22d89` (the reference is now the attempt id; the question stays in Details). After that deploy (`c95cdeabe`) the re-mark ran at 12:30 UTC:

| Measure | Value |
|---|---|
| Attempts re-marked | 176 (0 unchanged, 0 failed; the attempts on an administrator hold are left alone) |
| Answers newly credited | 394 (+394 raw points; 1 to 8 points per attempt) |
| Full 42-question attempts whose scaled score changed | 64, of which **13 moved from below 350 to 350 or above** |
| Evaluations updated | 176, each with an audit event holding the score before and after |
| Answers still marked wrong that equal an authored alternative | 0 (was 393 before) |

Reading has the same `"{attempt id}:{question id}"` audit row behind its own accepted-variants switch, which is off; it needs the same one-line change before that switch is ever turned on (not changed here).

## 6. Part B/C mapping

Marking was already by stable option key (A/B/C, `ListeningQuestionOption.OptionKey`); legacy answers that stored the option text still resolve to the same option. The review now sends `correctOptionKey` and `learnerOptionKey` and shows "C - [option text]". The grading self-check's `option_key_marks_by_identity` and `option_text_resolves_to_same_option` categories prove it for every option of every question.

## 7. Recurrence protection

New or replaced Audio Script PDFs are re-read automatically if the text is weak; the publish gate blocks a paper whose script has no readable text; the admin report lists every paper's script status and Part A / key findings; accepted alternatives cannot be switched off by a policy flag.

## 8. Blockers and exceptions (explicit)

1. **Atlas Sample Tests 10, 11, 12, 13:** the Audio Script PDF is the collection's "this part is missing" stand-in page. No script exists. Upload the real script PDFs.
2. **Atlas Sample Tests 14, 15:** the script PDF is a web-page printout (section 4). Upload proper script PDFs.
3. **Atlas Sample Test 8:** the script PDF starts with a page from Practice Test 2 (section 4). Replace it with a clean Practice Test 3 script.
4. Reading uses the same default (`ShortAnswerAcceptSynonyms = false`) and the same overlong audit `ResourceId` behind it (section 5). Not changed here (outside this specification); fix before turning that switch on.
5. Device UI evidence (Android, iPhone, tablet, desktop) and a recorded candidate journey are owner QA. The admin panel (Content > Listening > Post-submission integrity) needs an administrator sign-in and was not exercised from here; the figures in this file are production database reads and worker logs.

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

## 11. Release evidence

| Release | Build images | Deploy production | What it carried |
|---|---|---|---|
| `32276a856` | 39595491175 | 39596597487 | the post-submit page, script parser, access gate, accepted-answer marking, workers, admin panel |
| `c95cdeabe` | 39598480890 | 39599406174 | scanner-watermark OCR fix, "source missing" handling, the audit-row length fix |

Live health after the last deploy: web `/api/health`, API `/health/ready` and `/health/live` all 200; the ship watcher proved `LIVE_SHA_OK c95cdeabe` on the green slot with both serving images matching. Worker log lines (ai-worker): `listening.script.repair_tick papers=37 usable=30 attempted=3 replaced=3 skipped=4` and `listening.authored_variant_remark.run candidates=176 remarked=176 unchanged=0 skipped=0 failed=0`.

## 12. Script recovery for Atlas Sample Tests 10 to 15 (22 Oct 2026)

Sections 4 and 8 listed six papers without a script (Atlas Sample Tests 10 to 15: four "this part is missing" stand-in PDFs and two web-page printouts). The owner's follow-up brief asked for them to be written from the papers' own audio. That work, its checks, the audit of every real script against its audio, the Atlas 8 correction, the Atlas 9 unavailable section, the cost and what is still open are in `docs/LISTENING-SCRIPT-RECOVERY-2026-10-22.md`. Nothing in sections 1 to 11 changed.

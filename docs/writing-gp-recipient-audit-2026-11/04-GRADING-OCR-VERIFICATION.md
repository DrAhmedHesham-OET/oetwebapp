# 04 - Writing grading and Paper-Based OCR verification (P0 brief, section 9)

Date: 4 Nov 2026. Read-only audit of worktree `writing-gp-recipient-audit-4ef403` (HEAD `58954aec3`) and of the production database.
Every production query started with `SET default_transaction_read_only = on;` (the server rejected a `CREATE VIEW`, which confirms read-only mode) and used SELECT only.
No code, setting or data was changed. Nothing was built, tested or linted, and no AI API was called.
Candidates appear only as submission ids. No letter text, name or email is in this file.
The query files and raw outputs were kept outside the repository (they contain production rows). No grading band or threshold was changed. Owner decision D5 (4 Nov 2026) later added the known-reader guard to candidate grading (firewall item 28 and the R4 guard); it changes what counts as an omission, not any band. The Paper-Based defects D1-D3 and D12 are being fixed in a separate session.

**Status since this audit:** this report records what was found on 4 Nov 2026. The Paper-Based defects below are now fixed, and the 12 affected letters have been regraded twice. Current results and decisions are in `06-OPEN-QUESTIONS.md` section D.

**Short verdict.** The arithmetic is sound. In every graded production result the criterion scores are in range, the totals add up, the report and the grade agree, and the stored grade letter matches the reported /500. The 17/38 -> 250/500 -> Grade C on the owner's screenshot is exactly what the code produced.

What is not sound:

- **The /500 is the grader's holistic estimate, not a mapping of the 38 points.** No calibration evidence exists for it, yet results are labelled "Confidence: medium".
- **The Paper-Based confidence gate does not work as intended.** The second (verification) read stops about halfway down a full handwritten page. As a result, 12 of 13 graded paper letters failed the gate and were auto-approved. The grader was then told the transcript had been checked against the original pages.
- **An auto-approved transcript cannot be corrected or regraded afterwards.**

---

## 1. Criteria arithmetic

**Scales (correct everywhere checked).** Purpose is 0-3. Content, Conciseness & Clarity, Genre & Style, Organisation & Layout and Language are each 0-7. The total is 38.

| Where | Evidence |
| --- | --- |
| Rulebook | `rulebooks/writing/common/assessment-criteria.json` (purpose maxScore 3, the other five 7) |
| Frontend constants | `lib/scoring.ts:131-141` (`WRITING_CRITERION_MAX_SCORES`, `WRITING_RAW_MAX = 38`) |
| Grader prompt | `backend/src/OetLearner.Api/Services/Rulebook/WritingOetDescriptors.cs:19-61` (descriptor engine, "Purpose is scored 0-3 ...") |
| Parse and clamp | `Services/Writing/WritingSubmissionEvaluationPipeline.cs:2617-2623` (clamp each criterion, sum). `:2843-2860` rejects a reply unless all six are in range and the /500 is 0-500. |
| Grade row | `WritingSubmissionEvaluationPipeline.cs:692` (`RawTotal` = sum of the six) |
| Reviewer | `Services/Writing/Review/WritingReviewApplier.cs:12-13, 507` (scores bounded, raw recomputed, never read from the reply) |
| Tutor override | `Services/Writing/WritingTutorReviewService.cs:397-425` (sum recomputed) |
| Report criteria | `Services/Writing/WritingAssessmentReportBuilder.cs:146-160` (`DefaultCriteria` 3/7/7/7/7/7), built from the grade row (`WritingSubmissionEvaluationPipeline.cs:1702-1708`) |

**Where it is rendered.**

- **Results page** (`app/(learner)/writing/submissions/[id]/results/page.tsx`):
  - The headline "Criteria score" (`:244-248`, `:341`) is the sum of the **v1.1 report** criteria.
  - The six criterion rows (`:228`, `:445-446`) use the **WritingGrade** row, with maxima from `CRITERION_MAX` (`:75`).
  - When no report is visible, a grade-only panel shows `rawTotal/38` (`:353-357`).
- **Dashboard, Progress and Readiness:** `Services/Performance/LearnerPerformanceService.cs` ~`:593` (`"{RawTotal}/38"`).
- **PDF:** there is no score PDF for Writing submissions. `Services/WritingPdfService.cs:168-260` renders only the submitted draft text, with a watermark. No PDF can disagree with the result page.

**Production check (364 graded submissions, latest grade each, q12):**

- 0 rows where `RawTotal` differs from the sum of the six.
- 0 out-of-range criterion scores.
- 0 reports with wrong maxima or a criterion count other than 6.
- 0 reports whose criteria total differs from the grade's `RawTotal`.
- 0 stored grade letters that differ from the letter of the reported /500.

**Where labels, maxima or totals could disagree.** These are latent, or they are wording differences:

- **Tutor override (defect D6, latent).** It rewrites only the WritingGrade row: criteria, raw and a raw-ladder `BandLabel`. It does not touch the report criteria or the /500. The results page would then show tutor scores in the rows but the old total and the old /500 in the headline. Production has 0 tutor reviews, so this has not happened yet.
- **Unused linear helpers in `lib/scoring.ts` (defect D7).** They describe a different scale from the one the backend uses.
- **Criterion names (cosmetic).** The candidate pages say "Conciseness & Clarity". `LearnerPerformanceService.cs:46-54` says "Conciseness and clarity".
- **Purpose target tint.** The results page tints Purpose against a target of 3 (`page.tsx:76`). The rulebook guidance pass level is 2 (`assessment-criteria.json` `targetBands.passMark.purpose`). This is cosmetic only.

## 2. From 38 points to /500 to the grade letter

**There is no fixed mapping table or formula.**

**Step 1 - the grader's estimate.** The /500 is the grader's own holistic `estimatedScaledScore`, given alongside the six criterion scores (`AiGatewayService.cs:2208`; `WritingSubmissionEvaluationPipeline.cs:2635`).

- The prompt says it is "NOT a naive linear conversion of the 38 criterion points" (`WritingOetDescriptors.cs:67-69`).
- The pipeline comment (`WritingSubmissionEvaluationPipeline.cs:676-681`) states the same rule.
- The only checks are that the value is an integer from 0 to 500 (`:2843-2848`).

**Step 2 - the reviewer (optional).**

- The second-pass reviewer may move the /500 by at most 60, or 100 if the raw total moved by 3 or more.
- A value the reviewer changed must stay inside a corridor: lower bound 10 x raw + 20; upper bound 10 x raw + 100, with no upper bound once raw is 36 or more (`WritingReviewApplier.cs:506-563, 577-584`; `Tunables.Writing.cs:97-125`, admin-editable).
- A primary estimate outside the corridor is never rewritten, only flagged (`WritingReviewApplier.cs:557-561`).
- In production, 98 graded letters sit below the corridor (raw 0-15), 3 sit above it (raw 20-30) and 232 sit inside. The 31 empty letters are 0 by construction (q20).

**Step 3 - reporting.**

- The value is stored unrounded in `WritingAssessmentReportsV11.EstimatedPracticeScore`. 14 stored values are not multiples of 10.
- The candidate sees it rounded half-up to the nearest 10 (`OetScoring.cs:536-544`, `WritingAssessmentV11ResultService.cs:95-99`, `lib/scoring.ts:342-345`; the .NET and TypeScript rounding are identical for 0-500).

**Step 4 - grade letter.** The letter comes from the rounded score (`OetScoring.cs:199-211`, `:551`; `WritingSubmissionEvaluationPipeline.cs:681`):

| Reported /500 | Grade |
| --- | --- |
| 450 or more | A |
| 350 or more | B |
| 300 or more | C+ |
| 200 or more | C |
| 100 or more | D |
| Below 100 | E |

**Step 5 - pass or fail.** This depends on the candidate's country (`OetScoring.cs:60-73, 262-307`; `lib/scoring.ts:411-469`):

- 350 (Grade B) for GB, IE, AU, NZ and CA, and for the broad "Gulf Countries" and "Other Countries" categories.
- 300 (Grade C+) for US and QA.
- With no country, there is no verdict (`country_required` or `country_unsupported`).
- The results page does not print a pass/fail label. Its gauge colour and celebration use the learner's Goals target first, then the country threshold (`components/domain/writing/writing-pass-celebration.tsx:14-19`).

**Confidence label.**

- When the report is built, it is labelled "low" and "human review required" (`WritingAssessmentReportBuilder.cs:201-203`).
- When it is released by default, the label is overwritten with "medium" and "calibration-approved range" (`WritingSubmissionEvaluationPipeline.cs:946-953`, also `:2276-2283`).
- The release decision returns `released_by_default` whenever no gate row exists (`WritingCalibrationReleaseService.cs:32-45`). The candidate sees "Confidence: medium" (`page.tsx:342`).
- Separately, `WritingGrade.ConfidenceFlag = "high"` only means the reply parsed completely (`WritingSubmissionEvaluationPipeline.cs:2633-2635`).

**The 17/38 screenshot is reproduced.** Submission `344bc0b4-ea5e-4fe7-a8ae-c5ea6304e698` (Roden task, Paper-Based):

- Criteria 2/2/3/3/4/3, raw 17.
- Stored /500 250, reported 250, Grade C.
- 250 is inside the corridor for raw 17 (190-270).
- The unused linear helper `writingRawToScaled` (`lib/scoring.ts:169-172`) would have given 224, also Grade C.
- 17/38 does not determine 250. The other raw-17 letters in production range from 190 to 270 (Grade C or D) (q12).

**How the /500 behaves against raw (q12).**

- Equal raw totals get different grades. Raw 15 ranges from 90 to 240 (C, D or E). Raw 27 ranges from 320 to 355 (C+ or B).
- At the top of the scale the estimate sits below a linear reading. Raw 29 averages 346 (linear 382). Raw 31 averages 363 (linear 408). The highest raw seen is 34, at 440 (B).

**Calibration evidence: none exists.** Production has 0 `WritingCalibrationLetters`, 0 `WritingCalibrationRuns`, 0 `WritingCalibrationResults`, 0 `WritingAssessmentReleaseGates`, 0 `WritingTutorCalibrations` and 0 `WritingTutorReviews` (q16). Every report carries `CalibrationSetVersion = "unreleased"`. The repo has no calibration dataset or study for Writing. Per the owner decision of 2026-09-09, calibration is optional and is not a release requirement (`WritingCalibrationReleaseService.cs:18-31`).

**OET endorsement: no claim found.**

- No candidate-facing Writing copy claims OET endorsement. A search of `messages/en`, the Writing pages and components, and the package copy for endorsement, accreditation or "official OET score" wording found nothing.
- The grader prompt itself says the /500 "is a practice estimate, never an official OET-issued score" (`WritingOetDescriptors.cs:69`).
- The candidate result page has no "not an official OET result" line. The owner removed it on 2026-10-17.

## 3. Feedback fidelity

**The Model Answer is never given to the grader or the reviewer.**

- The pipeline has deliberately no Model Answer dependency (`WritingSubmissionEvaluationPipeline.cs:100-102, 150-154`).
- The grader input carries rule text only: "Rule text only - the Model Answer itself never enters this input" (`:2556`).
- The candidate grading rules state that Model Answer similarity contributes zero (`WritingRev8HouseStyle.cs:124`).
- No `ModelAnswer` reference exists in `Services/Writing/Review/*.cs`.
- The case notes given to the grader are filtered through `WritingCaseNoteAnswerGuard.WithoutLeakedLetter` (`WritingAssessmentPreflightService.cs:89-91`).
- The Model Answer is attached for display only, at read time, and only when it is verified (`WritingAssessmentV11ResultService.cs:79-85`).
- In the deterministic candidate lane, Model-Answer-only detectors are skipped (`WritingAssessmentV11RuleEngine.cs:50-60`).

**What stops a deduction quoting text the candidate never wrote:**

- **Reviewer-added findings** must quote the letter or cite a case-note line, otherwise they are rejected (`WritingReviewApplier.cs:266-275`).
- **False "not in the case notes" findings** are withdrawn deterministically (`WritingSourcePresence.IsFalseAbsenceClaim`, `WritingSubmissionEvaluationPipeline.cs:874-905`).
- **The reviewer prompt** asks for false positives to be removed (`WritingReviewPrompt.cs:76-77`).

**Gap (defect D8):** primary-grader findings get no deterministic anchoring check.

- `ToReportFindings` keeps a quote that is not in the letter and simply stores no offset (`WritingSubmissionEvaluationPipeline.cs:3238-3245`).
- The candidate page renders that quote in quotation marks in the "your wording" slot (`page.tsx:303`, criterion card ~`:456`). This includes omission findings, whose "quote" is the missing case-note fact.

**Production measurement (q9-q11).** These are text comparisons after normalising spaces and punctuation:

- 6,431 quoted corrections exist on graded reports.
- 826 (12.8%) are found in neither the letter nor the case notes/task.
- Of those 826:
  - 287 contain an ellipsis (an elided quote).
  - About 315 start with a 15-character run found in the case notes (a paraphrased omission fact).
  - 114 (1.8% of all quoted corrections) share no 15-character run with either source at either end. These are candidates for misquotes. Whether each one is wrong was not judged.
- For Language findings, only 89 of 2,101 are unmatched, and 76 of those are elided quotes.

## 4. Paper-Based OCR: from photo to "assessed text"

**How the text is produced** (`docs/WRITING-PAPER-BASED.md` section 3; code in `Services/Writing/Paper/`):

- **Read 1** is Mistral OCR (`ocr.writing.handwriting`).
- **Read 2** is an independent Gemini vision transcription (`ocr.writing.verify_read`, `WritingPaperVisionReader.cs`).
- **The gate** (`WritingPaperConfidenceGate.cs:82-171`) compares the two reads. Doses, frequencies, dates, negations and numbers must agree, and word drift must stay at or under the drift threshold (12% by default).
- The assessed text is always read 1, with struck-through text and image placeholders removed (`:116`, `:146`).
- If the gate passes, the submission is created with verification "passed". If it fails, an audit row `writing.paper.auto_approved` is written and the same read-1 text is graded with verification "approved". This is the owner directive of 2026-10-22: no admin step (`WritingPaperProcessingService.cs:272-294`).
- The grader receives the transcript with this fixed note: "a verified transcript ... the original pages were checked against the transcript before this assessment" (`WritingSubmissionEvaluationPipeline.cs:2566-2572`).

**How uncertainty is shown:**

- **Admin:** the flags and drift are stored in `WritingPaperAttempts.OcrFlagsJson`, and the admin attempt view shows both reads.
- **Candidate:** the candidate sees only "Show assessed text", a read-only transcript (`components/domain/writing/paper/PaperSubmissionCard.tsx:140-160`; copy: "This is the text your letter was assessed on. It is read-only."). No uncertain span is marked.
- The transcript endpoint returns `Verified: true` even for auto-approved attempts (`WritingPaperService.cs:618-642`).

**Correction:**

- **The candidate cannot edit the text.** They can only "Report transcription error", which adds a flag and an audit row (`WritingPaperService.cs:645-670`). There are 0 reports in production.
- **The admin's actions are refused after grading starts.** Approve, Correct and Requeue accept only Held, Unable or Delayed attempts (`WritingPaperAdminService.cs:451, 474, 525`). An auto-approved attempt is already "assessing", so all three are refused.
- **Even a permitted correction could not regrade.** The submission key `paper-attempt:{id}` resolves a repeat to the existing submission (`WritingPaperProcessingService.cs:323`; `WritingSubmissionService.cs:116-150`).
- This contradicts the code comment at `WritingPaperProcessingService.cs:274-276` ("an admin may still correct a transcript after the fact") and `docs/WRITING-PAPER-BASED.md:32-33`. Production shows 12 `writing.paper.auto_approved` rows and 0 admin approve, correct, requeue or re-upload rows (q19).

**Does grading use the verified text?** It uses read 1 every time. That text was verified by agreement for 1 of 13 graded paper letters (`a4bcb3f4-...`, drift 0%). The other 12 were auto-approved (q3).

**Why the gate fails on most letters (defect D1).** On a full handwritten page, read 2 is a truncated prefix of read 1:

- In 7 attempts, page-1 read 2 is 42-60% of read 1's length. A further attempt (`8241d4be`) reached 75%.
- In 6 attempts, the last 20 normalised characters of read 2 appear in read 1 at 41-58% of the page (q6).
- Short continuation pages agree almost exactly. For example, 144/144, 290/290 and 132/132 characters.
- The read-2 output-token counts for these page-1 calls cluster at 155-160, with latencies of 35-40 s (q5).
- The result is drift of 44-62% and many "found by the handwriting read but not confirmed by the independent read" flags for tokens beyond the cut. The gate cannot tell this artefact apart from real disagreement.

Probable cause (not proven, because finish_reason is not stored):

- The Gemini read runs with reasoning on (`AiProviderRegistry.cs:397`) and a 4,000-token budget (`Tunables.Writing.cs:295-297`).
- The reader retries with a bigger budget only on an empty reply or an "output limit" exception (`WritingPaperVisionReader.cs:61-64, 133-145`).
- A non-empty partial reply is accepted (`:188`). For non-OpenCode providers, a `finish_reason=length` reply is not raised as an error (`AiProviderRegistry.cs:586-588` checks OpenCode only).

**Effect on the two regression letters (q17).** Both letters have genuine disagreements inside the part both reads covered, and Critical or Major Content deductions quote tokens that read 2 did not confirm:

- **`344bc0b4`:** two date tokens near the top of the letter were read differently by read 2. A Critical Content finding and a Major Content finding quote them.
- **`ea111ced`:** a negation inside the covered span was read differently. Dose tokens sit at or beyond the cut. Four Critical Content findings quote those dose tokens.

Which read is right could only be settled by looking at the page images. That was not done (see the last section).

## 5. Backward compatibility and version stamps

**No automatic regrade of historical results.**

- The grading sweep picks only due queued rows (`Services/Writing/Crons/WritingCrons.cs:73-115`).
- Retry applies only to failed rows (`/retry-grade`).
- A behaviour change only stops an identical letter reusing an old grade (`ReuseKeyHash`, `WritingSubmissionEvaluationPipeline.cs` ~`1979`).

**But part of an old result is recomputed at every read.** Scores and criteria never change. However, the candidate-visible severities, Top Priorities and criterion summaries of an old report are recomputed on every read (`WritingAssessmentV11ResultService.cs:112-126`). The Model Answer is resolved live and disappears if it is no longer verified (`:69-85`). A policy change can therefore alter the feedback on an old result. This is by design (Rev8 section 19.6) and is defect D11 for the record.

**Version stamps on a result:**

| Stamp | Value in production |
| --- | --- |
| `WritingGrade.ModelUsed` | Recorded per grade |
| `WritingGrade.CanonVersion` | "v1" on all 380 grades |
| `WritingGrade.GradedAt` | Recorded per grade |
| Report `RulePackVersion` | `canonical-v1.0-2026-08-31` (336) or `case-notes-5-professions-v1-2026-09-07` (28); empty on 30 |
| Report `ModelVersion` | Recorded per report |
| Report `CalibrationSetVersion` | Always "unreleased" |
| Paper `OcrVersion` | `paper-ocr.2026-10-17.1` |
| Paper `GradingVersion` / `ReviewerVersion` | Filled on only 1 of 13 graded paper attempts |

What is not recorded on the result (defect D10):

- The validator id, the rulebook `version`, the descriptor engine version and the house-style version.
- The rulebook version exists only on `AiUsageRecords` (1.0.0 through `2.5.0-cross-model-audit`). `PromptTemplateId` stayed "writing.score.v1" across all those versions (q18).
- The report columns `PurposeScore` to `LanguageScore` are never filled, but the admin governance endpoint returns them (`Endpoints/WritingAssessmentGovernanceEndpoints.cs:249-254`).

## 6. Production check of the regression tasks and three samples

| Submission | Task / profession | Format | Words | P/C/CC/GS/OL/L | Raw | Stored /500 | Reported | Grade | Linear 500x/38 | Reviewer corridor | Arithmetic | OCR state | Confidence flag |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `344bc0b4-ea5e-4fe7-a8ae-c5ea6304e698` | Roden `843c7231`, pharmacy LT-RR | Paper | 219 | 2/2/3/3/4/3 | 17 | 250 | 250 | C | 224 | 190-270, inside | Consistent | Auto-approved: 9 flags (negation 3, date 5, drift), drift 62%, read 2 = 45% of page 1 | jev_review |
| `17cb419c-0662-450d-982f-828e364535b4` | Roden, pharmacy | Computer | 282 | 1/3/3/3/3/2 | 15 | 240 | 240 | C | 197 | 170-250, inside | Consistent | - | jev_review |
| `2ba10646-3b0d-4e97-983d-55dc92a9723d` | Roden, pharmacy | Computer | 0 | 0/0/0/0/0/0 | 0 | 0 | 0 | E | 0 | n/a (deterministic empty) | Consistent | - | high |
| `ea111ced-b7c2-4100-bb8e-382e44948cef` | Smith `dad54373`, pharmacy LT-RR | Paper | 192 | 1/1/3/4/5/1 | 15 | 180 | 180 | D | 197 | 170-250, inside | Consistent | Auto-approved: 10 flags (negation 3, dose 3, number 2, date 1, drift), drift 60.3%, read 2 = 45% of page 1 | jev_review |
| `6925b0bd-0251-41c7-b187-17dfed608fde` (strong) | Nursing LT-DG | Computer | 205 | 3/5/6/7/6/6 | 33 | 390 | 390 | B | 434 | 350-430, inside | Consistent | - | jev_review |
| `29415bb2-0fa5-46a3-90cb-ac9083b8d17c` (borderline) | Medicine LT-RR | Computer | 189 | 3/3/5/6/5/5 | 27 | 340 | 340 | C+ (fails 350, passes 300) | 355 (reads 360 = B) | 290-370, inside | Consistent | - | jev_review |
| `03ae9b2f-50f8-4a89-b85e-419820c50901` (weak) | Dentistry LT-RR | Computer | 29 | 0/0/0/1/0/3 | 4 | 30 | 30 | E | 53 | 60-140, below (flag only) | Consistent | - | high |

Counts:

- The Roden task has 3 graded submissions: 2 typed, one of them empty, and 1 paper.
- The Smith task has 1 graded submission (paper).

All seven rows have:

- the report status CandidateReady;
- the numeric score enabled and visible;
- report criteria equal to the grade criteria;
- the stored letter equal to the letter of the reported /500.

**The /500 does not "match the mapping from item 2" in the sense of a formula, because no formula exists.** Each value is the grader's estimate, and every non-empty one is inside the reviewer corridor except the weak sample. Two letters on the same task with the same raw 15 received 240 (C) and 180 (D).

## Defects found

| # | Severity | Defect | Evidence |
| --- | --- | --- | --- |
| D1 | **Major** | The Paper-Based second read is truncated on full pages, so the gate fails on almost every letter: 12 of 13 auto-approved, drift 44-62% caused by the cut. The uncertainty signal is mostly an artefact and hides real disagreements. | `WritingPaperVisionReader.cs:61-64,133-145,188`; `AiProviderRegistry.cs:397,586-588`; `Tunables.Writing.cs:295-297`; q3, q5, q6 |
| D2 | **Major** | The grader is told the paper transcript was "checked against the original pages" when it was auto-approved after a failed gate. Critical and Major Content deductions on both regression letters quote date, dose and negation tokens the second read did not confirm. | `WritingSubmissionEvaluationPipeline.cs:2566-2572` vs `WritingPaperProcessingService.cs:272-294`; q17 |
| D3 | **Major** | An auto-approved transcript cannot be corrected or regraded: admin actions are refused once an attempt is "assessing", and the idempotent key returns the old submission. The candidate transcript is labelled `Verified: true`. This contradicts the code comment and the doc. | `WritingPaperAdminService.cs:451,474,525`; `WritingPaperProcessingService.cs:274-276,323`; `WritingPaperService.cs:618-642`; `docs/WRITING-PAPER-BASED.md:32-33` |
| D4 | Medium | The confidence label is "medium" / "calibration-approved range" on a default release with zero calibration evidence. The candidate sees "Confidence: medium". | `WritingSubmissionEvaluationPipeline.cs:946-953, 2276-2283`; `WritingCalibrationReleaseService.cs:32-45`; `page.tsx:342`; q16 |
| D5 | Medium | 214 of 364 graded letters (59%) are flagged `jev_review`. They show a released score on the results page but are excluded from Dashboard, Progress and Readiness. 231 tutor assignments are pending and 0 tutor reviews have ever been done. | `LearnerPerformanceService.cs:579-583` vs `WritingAssessmentV11ResultService.cs:88-99`; q12, q16 |
| D6 | Medium (latent) | A tutor override rewrites the grade criteria and sets the letter from a raw-total ladder (A at 38+, B at 30+, C+ at 24+, C at 18+, D at 12+), but leaves the report criteria and the /500 unchanged. The results page mixes the two sources. The same ladder is in the calibration and heuristic services. | `WritingTutorReviewService.cs:397-425,454-462`; `WritingCalibrationService.cs:398-406`; `WritingHeuristicPreAssessmentService.cs:332-340`; `page.tsx:228` vs `:244-248,341` |
| D7 | Low-Medium | `lib/scoring.ts` linear `writingRawToScaled` / `deriveWritingResultFromCriteria` claims the pipeline uses it. It has no callers and contradicts the holistic backend (17/38 would read 224). `docs/SCORING.md` documents neither the Writing raw-to-/500 rule nor the 10-point rounding. | `lib/scoring.ts:164-172, 491-510`; `WritingOetDescriptors.cs:67-69`; `docs/SCORING.md:26-35` |
| D8 | Medium | No deterministic anchoring check on primary-grader quotes. Omission facts are shown in the candidate-wording slot. 114 of 6,431 quoted corrections share no 15-character run with the letter or the notes. | `WritingSubmissionEvaluationPipeline.cs:3238-3245`; `page.tsx:303`; q9-q11 |
| D9 | Low (needs calibration, not a code fix) | The /500 is not monotonic in raw: equal raw totals get different grades and pass/fail. 98 primary estimates sit below the reviewer corridor. Upper scores sit below a linear reading. | q12, q20 |
| D10 | Low | Results carry no validator, rulebook, descriptor or house-style version. `CanonVersion` and `PromptTemplateId` never change. The report's per-criterion score columns are never filled. | q18; `WritingAssessmentGovernanceEndpoints.cs:249-254` |
| D11 | Low | The feedback on old results (severity, priorities, Model Answer) is recomputed at read time, so it can change after a policy change. Scores never change. | `WritingAssessmentV11ResultService.cs:69-85,112-126` |
| D12 | Low (docs) | `docs/WRITING-PAPER-BASED.md:16` still lists the removed "Practice estimate" line, and `:32-33` says an admin can correct after the fact. `Domain/WritingPaperEntities.cs:20` says Held waits for an admin. | as cited |

No recommendation is made to change any grade band or scoring threshold. Any change to the /500 behaviour needs a calibration study first, and none exists.

## What could NOT be verified, and why

- **Which OCR read is correct** for the flagged dates, doses and negations, and so whether the Critical deductions on `344bc0b4` and `ea111ced` are right. This needs a person to view the original page images. That was deliberately not done in a text audit, for candidate privacy.
- **The root cause of the read-2 truncation.** finish_reason and reasoning-token counts are not stored, and calling the provider to reproduce it was out of scope.
- **Whether any /500 or criterion score is pedagogically correct.** That needs a qualified OET assessor, and no calibration data exists to compare against.
- **The pass/fail verdict per submission.** The candidates' target countries were not queried.
- **Each unmatched quote.** The anchoring figures are heuristic substring tests, and no quote was read.
- **Live rendering.** No dev server or browser session was run, so the page behaviour is inferred from the code.
- **The tutor-override divergence (D6).** It cannot be observed in production because no tutor review has ever been completed.

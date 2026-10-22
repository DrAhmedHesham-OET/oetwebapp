# Reading post-submission review: critical fixes (22 Oct 2026)

Owner brief: `OET_Reading_Review_Fixes_With_Video_Screenshots.pdf` (21 Oct 2026). This file is the developer response the brief asks for. Status of each item is stated plainly; nothing here is claimed as tested that was not.

**Not tested by automation** (owner directive 2026-10-06: no automated QA anywhere). Verification is production data (read-only), the `Build images` / `Deploy production` gates, and the on-demand admin coverage report. Device and candidate tests of the four submission modes are **owner QA**; the checklist is in section 8.

## 1. What the recordings showed, and the exact causes

| Brief item | Root cause (exact) | Where |
|---|---|---|
| 01 Cross-part visibility | The results page always rendered three PDF viewers (A, B, C) from the paper-wide `GET /papers/{id}/structure` and the paper-wide `GET /papers/{id}/annotations`, whatever the attempt covered. The questions and counts were already limited to the attempt's `questionIds`, but nothing limited the papers, the highlights or the Part tabs, and a Part A/B/C attempt that carried no `questionIds` fell back to the whole paper. | `app/(learner)/reading/paper/[paperId]/results/page.tsx`, `ReadingLearnerEndpoints` review handler |
| 02 Printed keys are not teaching | Production, 22 Oct 2026, 3,352 questions on 80 published papers: **1,252** explanations contain "printed key" and **462** "official ... key" (the two patterns overlap), **513** evidence strings are under four characters (usually the answer letter "B"), 42 are empty, and only 2 explanations are longer than 200 characters. The review sent these strings straight to the candidate in two boxes ("Explanation", "Source evidence"). | `ReadingQuestion.ExplanationMarkdown` / `EvidenceSentence` from the import contract |
| 03 Repeated analytics | Score panel + score-band graph + conversion evidence + time card + part cards + skill cards + "Where marks were lost" + per-item review repeated the same numbers. Unanswered answers were also grouped as "missed" and counted in the skill and cluster cards. | same page; `clusters` / `skillBreakdown` in the payload |
| 04 AI at authoring time | A per-view "Explain this answer" button called the model for each learner (`GET .../ai-explanation`), and needed an `AssessmentRationale` that almost no question had. | `ReadingExplanationService`, review page |

## 2. What changed

Backend (`backend/src/OetLearner.Api`):

- `Endpoints/ReadingLearnerEndpoints.cs`: the review handler is now `BuildReviewAsync`. It resolves the submitted scope from the attempt (`questionIds` and, for a Part A/B/C attempt, the part code) and reads **only in-scope questions**. The response carries `scope` (`A_ONLY` / `B_ONLY` / `C_ONLY` / `FULL` / `CUSTOM`, parts, label), one `summary` for the scope, `partBreakdown`, `paperAssets` (the question papers of the submitted parts only) and `annotations` (the learner's saved highlights on those papers only), all read at the data layer. Each item has `status` (`correct` / `incorrect` / `unanswered` / `invalid`), the printed `questionNumber` (Part C runs 7-22), `options`, `correctAnswer`, and `reasoning` + `reasoningStatus`. An answer counts as given only if it holds something (missing row, blank string, empty array and JSON null are unanswered). `clusters` lists answered-but-wrong questions only; `skillBreakdown` and the legacy `explanationMarkdown` / `evidenceSentence` / `boxExplanations` are no longer sent; `timeUsed` is null when nothing was recorded.
- The per-view `GET /v1/reading-papers/attempts/{id}/questions/{id}/ai-explanation` endpoint and its client are removed. `ReadingExplanationService` is left in place but has no caller route.
- `Services/Reading/ReadingReasoning*.cs`, `Domain/ReadingReasoningEntities.cs`, migration `20270218090000_AddReadingQuestionReasoning`: the authoring-time pipeline (section 3) and its table `ReadingQuestionReasonings`.
- `Endpoints/ReadingReasoningAdminEndpoints.cs`: `GET /v1/admin/reading/reasoning/coverage`, `POST .../regenerate`, `PUT .../questions/{id}` (admin write / correct; same checks unless the admin overrides).
- `AiTaskMode.GenerateReadingReasoning` (grounded prompt only; the feature code stays `reading.explanation.v1`, so routing, capability and budget class are unchanged).

Frontend:

- The results page is rebuilt around two areas: **Reading Performance Summary** (one score panel; the Part A / B / C split only for a full exam) and **Question-by-Question Review** (Part tabs only for a full exam; filters All / Incorrect / Unanswered / Correct; one card per question). Removed: score-band graph, conversion-evidence panel, time card ("Not recorded"), "Score by Reading section", "Skill-level pattern", "Where marks were lost", the "Explanation" and "Source evidence" boxes, "Grounded AI explanation" and the "AI reading helper" card. Kept: confidence-vs-accuracy (unique), one collapsible "Skills to practise" list, tutor feedback, mock-completion retry, the answer-reporting control, and the read-only paper with the learner's highlights (one collapsible, only the part being looked at).
- `components/domain/results/source-evidence-reasoning.tsx`: the one explanation module ("Source Evidence & Reasoning": source evidence with its reference, what the passage means, why the correct option fits). Until a question's reasoning is validated the card shows a short "being prepared" note, never the key.
- Admin: `components/admin/content/reading-reasoning-panel.tsx` on Admin > Content > Reading (coverage, held drafts grouped by reason, write / approve, regenerate).

## 3. The reasoning pipeline (authoring time, never on a candidate view)

`ReadingReasoningWorker` (ai-worker only, `Reading:Reasoning:Enabled`, default on) walks every published Reading paper:

1. **Verified inputs.** The stored question (type, stem, options, approved key and accepted forms) and the exact text of the paper's own primary QuestionPaper PDF for that part (`ContentPaper.ExtractedTextJson[assetId]`). A part whose text is under 120 words is read again once, page by page with OCR for pages without real text (a scan whose text layer held only a scanning-app watermark was cached as "text"; audit `reading.reasoning.source_reread`); if it is still unusable the question is held `source_text_unavailable` and nothing is invented.
2. **Generation.** One grounded gateway call per question (`PromptTemplateId reading.reasoning.v1`, temperature 0.1): source reference, verbatim evidence, meaning, why the approved option follows, the tempting distractor. The approved key is given as fixed; nothing read back from the model can change a mark.
3. **Validation (`ReadingReasoningPrompts.Validate`).** The model's own words are first stripped of rule ids ("(R05.1)") and "AI-generated advisory" labels that a grounded prompt makes it add (the quotation is never touched), then: all fields present and within limits; no residual label; a quotation without the PDF's letter-spacing; no "printed/answer/official key" wording; the quotation is found in the paper text (exact substring; or letters-and-digits only, so a quotation written with correct spacing still matches a text layer that runs words together; or every word in order inside a short window because the layer interleaves columns; each fragment at least three words); Part A matching must cite "Text X" with X the approved letter; Part A completions must contain the approved answer words in the quotation; multiple choice must have the approved option among the stored options.
4. **Blind support check (multiple choice).** A second call sees only the question, the options, the quotation and its meaning (not the key) and must choose the approved option with more than low confidence.
5. **Store or hold.** A pass is `Validated` (served to candidates). Anything else is `NeedsReview` with a reason code and detail, never shown, listed in the admin panel. A held question is retried at most three times, six hours apart, with the previous failure named in the prompt; after that it waits for an administrator.
6. **Serve.** `ReadingReasoningReader` returns the validated row whose `QuestionFingerprint` equals the question as it is now, so a changed question or key stops being served at once; a changed paper text supersedes the row on the next sweep. Older versions are kept (`ContentVersion`), never overwritten.

A row written by an earlier prompt version is superseded and written again (`PromptVersion`); a generated row that shows a rule id, an advisory / AI-generated label, meta-commentary ("the supplied extraction") or a letter-spaced quotation is withdrawn (`defect_found`) and the candidate reader never serves it meanwhile. When the paper text lacks the passage a question relies on, the model is told to say so (`insufficientText`) and the question is held `source_text_incomplete` instead of being explained from guesswork. Records: every row stores question id, paper id, `SourceAssetId` + `SourceVersion` (hash of the paper text), `AnswerKeyVersion`, `QuestionFingerprint`, `ContentVersion`, `PromptVersion`, model, attempts and the reviewer id when an admin wrote it. Every provider call is one `AiUsageRecord` (feature `reading.explanation.v1`, template `reading.reasoning.v1` or `reading.reasoning-check.v1`). Knobs: `Reading:Reasoning:MaxQuestionsPerPass` (240), `BudgetMinutes` (35), `MaxParallel` (4), `Provider` (default `openai-platform`, `Model` blank = that row's default). The batch is **pinned** to that row because the feature's default route (`reading.explanation.v1`) falls through to the `anthropic` row, and on 22 Oct 2026 Anthropic answered that row's stored key with `401 invalid x-api-key` (the first worker pass failed all 240 calls and opened the provider circuit; it was found from the worker log and the held rows, nothing was published). A pass now stops after eight provider failures in a row, and an outage is retried after 20 minutes without using up the question's three attempts. Force a paper or question to be written again: Admin > Content > Reading > Regenerate.

## 4. Coverage (deployment gate)

`GET /v1/admin/reading/reasoning/coverage` (and the admin panel) reports questions with valid reasoning, held for review (by reason) and not yet generated, per paper, with the held drafts. Baseline before this release: 0 questions had reasoning, and almost every stored explanation was a key-only placeholder (the report's `keyOnlyLegacyExplanations` counts them). The figures after the backfill, the held list and any unresolved paper are recorded in section 9 once the worker has finished.

## 5. Scoring is untouched

The approved answer key remains the scoring source of truth. Marks, conversion and the `Practice Score - not an official OET result` label are unchanged; a part-only attempt shows raw marks, and a scaled score appears only for a complete 42-question paper with an owner-approved table.

## 6. Listening leftovers closed in the same release

`ListeningPrintedKeyAlternatives` (run before the authored-variant re-mark at worker start): five Nova short answers were imported with the printed key's whole "A / B" string as the one answer and only the run-together form as an alternative (Nova 3 Q3 "Foreign body / anything", Q8 "Viral / adenovirus", Q10 "Medication / Antibiotics"; Nova 12 Q10 "Yellow / Jaundiced"; Nova 14 Q6 "146 / 102"). Each part of a spaced-slash key is now an accepted alternative; a number pair gains only the unspaced form ("146/102"). Idempotent, audited per question (`listening.key.alternatives_completed`), question `Version` not bumped (a bump would fail attempts in flight with `listening_question_revision_changed`). Reversal: remove the added forms from `AcceptedSynonymsJson`; the audit event lists them.

## 7. Risks and decisions (visible)

1. Quote validation is word-level and tolerant of column interleaving; a genuinely garbled paper text produces held questions, not wrong ones. The admin panel exists for those.
2. The blind support check can disagree with a key that is itself wrong: such a question is held `reasoning_not_supporting_key`, which is the intended way to surface a key defect.
3. Part A papers whose PDF text layer lacks the four source texts cannot be quoted; they are held `quote_not_in_source` / `source_text_unavailable`.
4. Cost: about 3,350 generation calls plus about 1,750 short support checks for the first backfill, then only changed questions.
5. The legacy explanation strings stay in the database as pipeline inputs; they are not sent to candidates.
6. **Owner action (found while verifying):** the paid Anthropic API key stored on provider row `anthropic` (hint ending UgAA) is rejected by Anthropic (`401 invalid x-api-key`). Replace it in Admin > AI Providers. Until then every feature that falls through to that row (Reading/Listening explanations and any unrouted feature) fails; Writing and Speaking grading are unaffected only because their saved order reaches the Max pool after the API hop.

## 8. Manual acceptance checklist (owner QA)

- **Part A only / B only / C only:** results show that part's questions only (20 / 6 / 16), no Part tabs, one collapsible paper that is only that part's PDF with the learner's highlights, counts add up to the part, unanswered shown amber and not in "Incorrect".
- **Full exam:** one score panel, a Part A / B / C split card row, Part tabs with 20 / 6 / 16, filters per tab, 42 questions in total.
- Every question card shows "Source Evidence & Reasoning" (or the short "being prepared" note while the backfill runs); no "Printed key ..." text anywhere; no second Explanation box.
- Part C cards are numbered 7-22; multiple-choice answers read "B - option text"; Part A matching reads "Text C".
- Reload and reopen an old attempt: same scope, same answers, highlights still present, answer-reporting control still works.
- Phone width: no sideways scroll; filters wrap; tabs scroll.

## 9. Release and production evidence

Filled in after the release is live (Build images / Deploy production run ids, coverage figures, held list). See the entry in `PROGRESS.md`.

## 10. Rollback

Code: `gh workflow run production-deploy.yml -f sha=<previous-sha>`. Data: the migration is one new table (drop `ReadingQuestionReasonings` to remove); no existing row is changed. Switch the generator off with `Reading:Reasoning:Enabled=false`. The Listening alternatives are reversible from their audit events.

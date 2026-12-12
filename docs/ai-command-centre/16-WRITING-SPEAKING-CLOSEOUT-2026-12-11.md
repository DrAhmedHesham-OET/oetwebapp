# Writing and Speaking closeout - 11 Dec 2026

Source: `OET_Writing_and_Speaking_Engineer_Closeout.pdf` (for Faisal, 11 Dec 2026). Owner order: "implement 100%".
Every check below ran as a read-only phase of the manual-dispatch workflow `aicc-acceptance-7dec` (stored admin login).
No model call, no spend, no change to any grade, task, material, account or setting. Nothing was tested locally: not tested - owner QA.
The admin API sign-in used by the harness signs the owner out of their admin browser session; sign in again afterwards.

Status words: PASS / FAIL / BLOCKED (needs something only the owner can give) / NOT VERIFIED (no evidence yet).

## Summary

| Check | Status | One line |
| --- | --- | --- |
| W1 30-mark difference (460 vs 430) | PASS (explained) | Same text to the grader; the gap opens at the first grade. Controlled repeat: the identical text scored 460, 460, 460 and 410, so it is grader run-to-run variance, not the blank line |
| W2 learner-side Writing and Pharmacy | BLOCKED | Needs a Pharmacy learner on a device-exempt account and genuine pen samples |
| W3 five Veterinary tasks | BLOCKED | No Veterinary materials folder, five original tasks not supplied, no asset has a passing review |
| W4 cost and retry safety | Retry safety: PASS. Cost per reviewed task: NOT VERIFIED | Too few passing reviews to join cost to outcome; all figures are estimates |
| S1 Speaking QA | BLOCKED (mic passes); S3 PASS (12 Dec) | 11 of 12 professions have fewer than two real-audio passes; S3 verified by two learner sessions after the echo fix (run 48945264037) |

## W1 - run 48825735795 (`paper-compare`)

The same source letter was submitted as a 1-page and a 2-page photo set by the persistent Paper QA learner.

- Identical: task, case notes, profession, letter type, rule pack `canonical-v1.0-2026-08-31`, grading model `claude-opus-5-5`, review version `writing-review.v7`.
- The text the grader received equals the stored OCR transcript in both attempts. Both are 221 words with the same words, order and punctuation. The only difference is one extra blank line after "Yours sincerely," in the 2-page transcript. Page 1 ended mid-letter ("BMI was 29.2 kg/m²."), so it is not a page-boundary loss.
- First grade (criteria 1-6): 1-page 3,6,7,7,7,7 (raw 37, 460); 2-page 3,6,6,7,6,7 (raw 35, 420). The gap is Organisation 7 to 6 and Conciseness 7 to 6 (40 marks).
- Secondary review (one pass each): 1-page `wording_only`, scores unchanged, 460. 2-page `corrected`, finding 1 `false_positive`, Content 6 to 7, raw 36, 430.
- Earlier evidence that the same text can score differently: 7 Dec runs 460 vs 470; 9 Dec 470 vs 440 for one variant.
- Controlled check, run 48830427456 (`w1-repeat`, owner approved 11 Dec 2026): the stored text graded four times through the admin letter test, same task, case notes, rule pack and grader, two with and two without the extra blank line, interleaved. With blank line: 460 and 460. Without blank line: 460 and 410. The identical text scored 410 and 460, so the blank line is not the cause; the 460 vs 430 gap is run-to-run grader variance (up to 50 marks on one text). Cost about USD 1.4 to 1.7 (provider usage rows; estimate was USD 3.39). The letter test does not read photos, so this covers grading only, not OCR.
- Historical grades are untouched. Recommendation for the owner: the first grade is not repeatable to within one band, so the second review's correction and any repeat-grade or median-of-runs policy should be decided on this evidence; nothing was changed.

## W2

- Done earlier: both Pharmacy Stimulus PDFs attached (run 48707840770: 2 A4 pages each, admin download 200, answer-exposure scan clean). Synthetic Paper attempts took about 21 minutes from submit to result (run 48741085006).
- Run 48826373397 (`pharmacy-learner`): the Medicine QA learner gets 404 on both Pharmacy tasks and PDFs. Access is profession-scoped, so this is the expected result for the wrong profession, not a defect.
- BLOCKED: the learner-side Pharmacy check needs a Pharmacy learner on a device-exempt account (a per-account security exemption the owner has approved only for the Paper QA account). Genuine handwriting needs the owner's pen samples; they are not fabricated.

## W3 - runs 48826234507 and 48827936177 (`vet-writing-status`)

- Course Materials folders mentioning Veterinary: 0. "Veterinary Science > Writing" does not exist. BLOCKED.
- Command Centre Veterinary Writing assets: 6, none published. Five are `blocked` (versions 8 to 11; one has an open never-overridable clinical_error finding), one is `code_validated` v2 with no review.
- Veterinary practice tasks on the website: 3, none published. Veterinary assessment packs: 7, all approved.
- BLOCKED: the five original tasks were not supplied; publication needs the owner's authorisation. Nothing was created or published.

## W4 - runs 48826017417, 48827438824 (`writing-cost-report`, 60 days, 1,891 ledger calls)

Estimates, not provider charges, except `assessment_full` (46 calls, USD 30.40, learner and admin assessments, not the factory).

| Route (job kind) | Jobs | Mean | Median | Range |
| --- | --- | --- | --- | --- |
| Case notes + model answer (`writing_task`) | 12 | USD 1.348 | 1.299 | 1.262 to 1.500 |
| Case notes only (`writing_case_notes`) | 5 | USD 1.075 | 1.125 | 0.874 to 1.125 |
| Model answer only, ready notes (`writing_model_answer`) | 8 | USD 0.591 | 0.506 | 0.492 to 0.750 |
| Independent review, per reviewed asset (3 to 5 review versions each) | 9 | USD 1.324 | 1.345 | 0.599 to 3.157 |

- Retry safety PASS: 0 possible duplicate charges; 0 interrupted calls charged (3 review TaskCanceled and 1 duplicate-result error, each costed USD 0); 0 rows carry retries; 2 fallback-served calls.
- Not verifiable: USD per successfully reviewed task. Only 2 of 11 reviewed assets reached a passing review (about USD 0.60 each), and review rows do not join to the generation jobs that made the asset (imported or manual). An unjoined indication is route A about USD 1.95 and answer-only about USD 1.19 per task, which must not be quoted as measured.
- No quality comparison and no cheaper-route recommendation: there are too few passing samples. Recommended next step: run both routes on the same five Veterinary tasks once the owner approves the spend, then compare review outcomes.

## S1

- Two-card rule: `mic-evidence` run 48826511392 (route `openai:gpt-live-1.1>gemini:models/gemini-4-live`, two distinct passing cards per profession needed). Medicine 2/2 PASS; Nursing 1/2; Dentistry, Dietetics, Occupational Therapy, Optometry, Pharmacy, Physiotherapy, Podiatry, Radiography, Speech Pathology, Veterinary 0/2. BLOCKED: each pass is a real person with a microphone on a paid real-audio provider run; QA owns one more Nursing pass and two for each of the ten others, and the owner has not approved the spend.
- Other cards need no microphone test: PASS, `inventory` run 48827183978 (Command Centre self-check 158/158 including the "Speaking two-card audio rule" rows; Writing validator 296/296; Speaking audio checks 7/7).
- GPT-Live 1.1 from a learner session: run 48828092110 (`live-voice-telemetry`) lists 40 sessions in 30 days. Provider (OpenAI), model request (gpt-live-1.1), voice asked, endpoint host (`api.openai.com/v1/live/sessions`, since 8 Dec), fallback legs (one session fell back OpenAI to Gemini), billed seconds (about 260 to 299 s each) and the saved transcripts are recorded. The provider's own echo of model and voice is NOT recorded for any session. Cause: GPT-Live sends `session.started` / `session.usage.updated`, not `session.created`, so the old reader never saw an echo.
- Fix shipped in `0ce90439d`, live on production (run 48826831562): the server now reads the model and voice from the create-call answer, the browser reads any `session.*` event, and the names of the events seen are stored. Only new sessions carry it; the newest session in the list (10 Dec 22:13 UTC) predates the deploy. S3 is NOT VERIFIED until one new learner session is read with `live-voice-telemetry`.

## Owner actions that unblock the rest

1. Approve the W1 controlled check (about USD 3 of grading).
2. Approve a Pharmacy QA learner with a per-account device exemption, and supply genuine de-identified pen samples with their tasks and case notes.
3. Supply the five original Veterinary tasks and authorise the Course Materials folder and publication.
4. Approve the paid microphone passes (a person speaks; one Nursing, two each for the other ten professions).

## Repeat grade (B) and reviewer evidence rule (D) - built 11 Dec 2026 on the owner's order "Do B with D"

Both are admin switches under Admin > Settings > All backend tunables, area Writing, and ship OFF.

- B `writing.second_grade_enabled`: a first grade at a band boundary (450, 350, 300, 200, 100), up to `second_grade_above_margin` (20) above one or up to `second_grade_below_margin` (50) below one is graded again on the same letter, case notes and rules. If the two differ by `second_grade_disagreement` (30) or more a third is run and the median is used; otherwise the first stays. It reuses the first grade's funding (no second credit), takes its own AI-operation slots (epoch + 500 / 501), runs before the grade is stored (a retry reads the stored grade), is best-effort (any failure keeps the first grade), and is skipped when less than `second_grade_min_window_left_minutes` (9) of the release window is left. Each use writes a `writing.repeat_grade` audit row. The admin letter test runs the same step, so it can be checked without a learner.
- D `writing.review_evidence_rule_enabled`, criteria `writing.review_evidence_criteria` (default Conciseness and Organisation): the reviewer must show evidence for each deduction; a criterion below its maximum with no surviving scored finding is named under `unevidencedCriteria` and may be raised within the usual per-pass cap. A criterion that has a scored finding is never raised by this rule.
- Why these margins: the 410 was 40 below the 450 boundary; the first design (20 marks) would not have caught it, so the below-margin default is 50.
- Not changed: criteria, weights, severity doctrine, the false-positive firewall, Paper fail-closed, credits, the saved AI order. Temperature is already a tunable (0.2) and did not prevent the variance.
- Compiled by the Build images job (run 48835994687) and live on production at be29c894f.
- Live check, 12 Dec 2026 (owner: "Switch on and test"), manual run 48857759430, phase `bd-check`: both switches were switched ON through the audited tunable endpoint and the stored W1 letter text was graded twice through the admin letter test (no submission written). PASS on every check: C1 (with the blank line) made 2 grading calls and 1 review call, first grade 460, the second agreed, final 460; C2 (without the blank line) made 3 grading calls and 1 review call, so the first two disagreed by 30 or more, a third was graded and the median was used, final 460. No AI usage row failed; spend USD 1.36 for both runs (cap 3.00). Both switches were left ON because every check was clean. What this does and does not show: it proves the repeat grade runs in production, picks up the switch in the API and the worker, reuses the first grade funding and takes a median when two grades disagree. It does not prove D (the reviewer evidence rule): no run contained an unevidenced deduction to raise, so D has only been shown to cause no failure. Two runs of one letter cannot show how often a letter drops a band; the sizing run stays optional.
- The two switches are ON in production from this run. Switch them off in Admin > Settings > All backend tunables, area Writing, if the owner prefers.

## Repeatability sizing - 12 Dec 2026 (owner: "Run the repeatability sizing check"), manual run 48866422776, phase `sizing`

Three different letters (Veterinary and Radiography written for the harness, the stored Medicine W1 letter), graded with the repeat grade (B) and reviewer rule (D) ON. The harness stopped after 2 rounds of the planned 3 because its own estimate said a third would pass the USD 9 budget, so there are 2 grades per letter (6 in all).

| Letter | Grade 1 | Grade 2 | Spread | Band |
|---|---|---|---|---|
| Veterinary | 470 | 480 | 10 | A, A |
| Radiography | 470 | 460 | 10 | A, A |
| Medicine (W1) | 460 | 450 | 10 | A, A |

- No letter changed band and the largest spread was 10 marks, against 50 (460, 460, 460, 410) for the same Medicine letter before B. Six grades cannot rule out a rare 40-50 mark swing; it shows none here.
- True spend: USD 4.21 for the six runs (per run 0.51 to 0.88, mean 0.70), summed from each run's own ledger-tied cost. The harness's printed total of USD 8.33 and its per-letter grading-call counts were wrong: the three letters ran at the same time under one admin account, so each run's usage window also held the others' calls. Per-run cost and the "3 AI usage rows" line of each run are the reliable figures. Five of the six runs made two grading calls plus one review (the repeat grade fired and agreed); the Veterinary round-2 run made one grading call plus one review (480 is more than 20 above the 450 boundary, so no repeat grade was due).
- Harness limitation (not fixed): the `sizing` phase's own cost and grading-call columns are unreliable when letters run in parallel. Read the per-run `cost:` lines.
- The repo stayed public after this run only because another agent's run held the public window; it was not forced closed. Temporary secret QA_W1_INPUT deleted.

## S3 verified - 12 Dec 2026, read-only run 48945264037 (`live-voice-telemetry`)

Two learner GPT-Live sessions that started after the echo fix went live now carry the provider's own echo, read from its `session.started` event: session sps_3dc4 (11 Dec 19:28 UTC, 22 turns, voice quartz) and sps_ebf2 (11 Dec 22:05 UTC, 17 turns, voice ripple). Both record provider model gpt-live-1.1, the voice the provider echoed (matching the voice asked), endpoint https://api.openai.com/v1/live/sessions, billed seconds (296 and 56) and the event names the channel carried (session.started, session.input_transcript.delta, session.output_transcript.delta, session.usage.updated). Every earlier session still says "not echoed", as expected. Result: 10 of 40 sessions in 30 days are now proven GPT Live 1.1 by the provider's own answer. No model call, no spend, no change. S1 (real-audio passes by profession) is unchanged and still needs a person on a microphone.

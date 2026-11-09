# Writing Model Answers: final release (round 4), 9 November 2026

For Dr Ahmed Hesham. This covers the brief "Writing Model Answers: Final Release Instructions" (8 Nov 2026) and its
Appendix A addendum (9 Nov 2026).

**Status: all 223 published Writing tasks now serve exactly one Model Answer. Before this round, 212 were served and 11 held.
Every check in sections 04 and 05 of the brief passes, except the candidate result pages on web and phone, which need a
candidate login and are left to your own check (section 6). Your sign-off has not been recorded on your behalf, so the
project is not "closed" until you sign.**

## 1. Before and after on production

| Measure | 8 Nov, round 3 (re-checked 9 Nov before any change) | 9 Nov, after round 4 |
|---|---|---|
| Published Writing tasks | 223 | 223 (no task, case note or PDF changed) |
| Model Answers served to candidates | 212 | **223** |
| Held (`needs_source_review`) | 11 | **0** |
| Register state | 212 `independently_reviewed`, 11 `needs_source_review` | 223 `independently_reviewed` |
| Served SHA-256 = signed SHA-256 | 212 of 212 | **223 of 223** |
| One answer per task, linked by task id | 223 of 223 | 223 of 223 |
| Body words (platform counter) | 180-200, stored = platform count | 180-200 on all 223, stored = platform count on all 223 |
| Live gate on every served letter (validate, `includeSemantic:false`) | 212 of 212 passed | **223 of 223 passed** (11 professions) |
| Validator self-check | 181 of 181 | 181 of 181 (Parity 51 of 51, Accuracy audit 67 of 67) |
| Answer-sheet PDFs on results | off (`writing.results_show_answer_sheet` = false) | still off; the 15 sheets were not re-enabled |
| Owner sign-off | 0 | 0 (not recorded for you) |

Drift check before any change: the live snapshot of 9 Nov matched the round 3 final snapshot exactly (answer text, visibility,
task, notes, PDF, sign-off), so nothing had changed since the 8 Nov report.

## 2. The 11 held answers (brief section 03)

Each was released under your scope ruling: OET editorial work only, no printed fact corrected from outside knowledge, and
medical implausibility alone is not a blocker. No case note, task or PDF was changed.

| Task | Change | What was done |
|---|---|---|
| WR-0006 | changed | "half a 100 microgram tablet" became "half a tablet twice daily, should be weaned once blood pressure stabilises" (no assumed strength). The plan's printed "Endone" is restored. Metoprolol 150 mg and Panadol 1 g stay as the reviewed totals of the printed tablets (X28 is still open). Writing the tablet form makes a 32-word sentence and a 202-word body. |
| WR-0020 | none | The letter already states only the documented plan ("Ceftriaxone was commenced"; "continue his antibiotic course for the next five days"), with no route or agent invented. The penicillin allergy is kept. |
| WR-0106 | changed | The unsupported "4 mg" is removed: "risperidone nightly by mouth, as prescribed, with 1 mg available twice daily for agitation or psychosis". |
| WR-0226 | none | It follows the student-visible Writing Task, which the task screen serves from the stored task: "Address the letter to Mr Thomas Bennet", the patient on page 1. The letter never uses "Jasper". Page 2 of the PDF still prints "Jasper", and graders should not penalise a candidate who follows it (see section 6). |
| WR-0230 | none | The letter gives the documented appointment time (1.30 pm, Fracture Clinic) without the uncertain printed date, and no year is invented. |
| WR-0089 | changed | No frequency is chosen between "tds" and "qh": "She will self-administer Neurontin, 100 mg, as prescribed." The as-needed medicines follow in their own sentence. |
| WR-0190 | changed | Dated 12 November (the printed discharge date): "being discharged today", admitted 8 November. No length of stay is stated, and an 11 November date is refused by the gate. P1-A30 is applied as written. P1-A29 is applied with changed wording, "In addition, I am writing to request that you monitor ...", because the gate refuses the row's "I would be grateful ..." in the opening and, moved to the closure, the opening loses the reader's action. |
| WR-0214 | changed | "Paracetamol was prescribed." replaces the unclear "APAP 500mg 4 b.d. max 8" regimen, and only legible details are used. |
| WR-0021 | changed | The DOB is given exactly as printed, "01/09/1940" (date order not resolved), with no age or letter date. P1-A22 is applied ("In addition, I would be grateful if you could note ..."). |
| WR-0192 | changed | The printed ABI "60"/"70" and "Nitroglycrin 4mg PND" are no longer stated or converted. The words are made up from printed facts (debridement 10 April, graft under general anaesthesia 17 April, 40% and 50% healing stages). |
| WR-0027 | none | It uses the printed strengths unchanged (metformin 800 mg three times daily; amoxycillin/clavulanate 125 mg orally twice daily). The community nurse monitors adherence, so the printed regimen belongs in the letter. |

The three pending "also" rows are done: P1-A22 (WR-0021) and P1-A30 (WR-0190) as written, and P1-A29 (WR-0190) with
changed wording, as above.

## 3. Appendix A editorial items

| Task | Finding | Done |
|---|---|---|
| WR-0202 | "reduce drinking" | Now "reduce his alcohol consumption". To stay within 200 words, "relevant" is dropped from the opening and the blood pressure now reads "reported to the doctor". |
| WR-0094 | "ugly appearance" quotation | The concern is stated once, formally, in the opening: "expressed dissatisfaction with the appearance of her smile at today's recall examination". The printed oral hygiene instruction is added. |
| WR-0104 | Known GP: metformin-to-insulin change | Removed. It was background the patient's own doctor already holds and does not support the mental-health request. |
| WR-0196 | Admission reason missing from the opening | The opening now says "being discharged today following an upper respiratory tract infection", and the second paragraph no longer repeats it. |
| WR-0207 | Home-visit purpose delayed | The opening now says "a home visit to provide diabetes education". The closure names only the topics, and the home address moves into the background paragraph. |
| WR-0057 | Generic "request your support" | Now "request your support with its administration". |
| WR-0095 | "introduced next session" | Now "introduced at the next session". |
| WR-0077 | "no IV drug use" | Now "Her partner has no history of intravenous drug use or recent overseas travel." |
| WR-0189 | "mentally upset" | Now "She is distressed about the pregnancy, with fear and anxiety about its outcome and her future." The certainty is unchanged. |

## 4. How each letter was checked

1. **Backup** (working folder `round4-2026-11-09/backup/`, with SHA256SUMS): the live snapshot of all 223 and full exports of
   `WritingModelAnswerSignOffs`, `WritingTaskModelAnswers`, `WritingScenarios` and `WritingScenarioStructuredSentences`.
2. **Edits** were exact before-to-after replacements on the live text, each matched exactly once (`tools/edits.py`).
3. **Live gate**: every final text went through `validate` (`includeSemantic:false`) and `editorial-check` before import. The gate
   refused five first drafts, which were then reworded: an 11 November date, a pronoun at the start of a paragraph, "drinks
   alcohol heavily", two medicine-list forms, and "I would be grateful" in an opening.
4. **Independent check**: a separate Claude (AI) context, blind to my reasoning, checked each letter sentence by sentence against
   the source page, the task and this brief. It required one change (WR-0089: "all as needed" could be read as covering
   Neurontin) and recommended two (WR-0192, WR-0202). All three were applied, re-checked and approved. Final verdicts are
   18 APPROVE and 2 APPROVE-MINOR (WR-0190: two "I am writing" sentences in a row; WR-0027: "I request" is a little blunt).
   Both are kept, because joining or softening them is refused by the 30-word sentence limit or by the gate. Every editorial
   flag has a written disposition in the sign-off.
5. **Publish**: one letter (WR-0006) was published first and checked in the database, then the other 19. Each went import,
   then sign-off of the exact SHA-256, then approve. The audit trail for the admin account in this window shows only 20
   `signoff_recorded`, 20 `approved` and 16 `text_changed` events.

## 5. Technical invariants (brief section 05)

- **Visibility timing**: a candidate receives a Model Answer only inside a released result: graded, past the 15-minute release
  window, and with a candidate-visible report (`WritingAssessmentV11ResultService.GetForLearnerAsync`,
  `WritingResultFeedbackService`). It is selected by the single predicate `CandidateVisibleVerified` (Ready, visible, current
  validator). Nothing is returned during an active attempt. The answer-sheet PDFs stay off.
- **Byte-for-byte**: the candidate response carries `ModelAnswerText` verbatim from the same row. For all 223, the stored text
  SHA-256 equals the signed SHA-256, and the 20 round-4 texts equal the texts that passed the gate.
- **Grading untouched**: read-only fingerprints before and after are identical. That covers 424 assessment reports (byte-identical
  per id, score and status), 534 submissions, 7,381 case-note lines and 236 tasks. A Model Answer is display-only, and graders
  never read it.
- **Not touched**: case notes, original tasks, PDFs, medication entries, grader configuration, scores, assessments, billing and
  credits. No endpoint outside the Model Answer admin routes was called.

## 6. Header warnings and open points

- **WR-0201, WR-0142, WR-0087 (round 3 header warnings)** were investigated and not rewritten, because each header matches the
  student-visible task and OET format:
  - WR-0201: "Dr Patrick O'Malley, Endodontist" matches the task. The warning came only from the task's curly apostrophe (’)
    against the letter's straight one.
  - WR-0142: the task names no person ("a neuro-ophthalmologist"). The letter uses "Neuro-Ophthalmologist", "Dear
    Neuro-Ophthalmologist," and "Yours faithfully,", which is correct for a role salutation. The warning was a capital-letter
    mismatch.
  - WR-0087: "The Social Worker, Mental Health Ward, Robina Private Hospital, 375 Stuart Street, Robina, QLD 4221", "Dear
    Social Worker," and "Yours faithfully," follow the task exactly.
- **WR-0115** contains "has done so for thirty-five years". This is the pronoun "so", not the prohibited connector, so it is
  left unchanged. No served letter contains "also", "moreover", "furthermore", "but", a contraction or an American spelling.
- **Not done (needs you): candidate result pages on web and phone.** They need a candidate login, which I may not use on
  production, and there is no admin view-as-learner. The server side is proven above. Please open, on web and on a phone:
  - a previously held result (WR-0006 has 13 graded submissions);
  - WR-0098 (10 submissions);
  - a Nursing item (WR-0106 has 4);
  - a Pharmacy item (WR-0057 has 3).

  Check wrapping, the recipient header, punctuation, scrolling and that the answer is there. **Not tested - owner QA.**
- **Your decisions still open**: owner sign-off of the 223 (Admin > Writing > Model Answer register); policy X28 (arithmetic
  totals or printed tablet form, which still affects WR-0006); and the three 7 Nov note repairs that do not match the page
  (WR-0081 line 26, WR-0106 line 24, WR-0115 line 3), which need a separate, approved data change. WR-0226's PDF page 2 still
  prints "Jasper", and graders should accept either first name if a candidate follows the PDF.
- Reviewers are AI (Claude), not people, and the sign-off records say so.

## 7. Rollback

Every text change has an audit row with both texts and a sign-off row with the exact text. Pre-change copies are in
`Writing Model Answers P0 audit 2026-11-07/round4-2026-11-09/backup/` (working folder, not in the repository because it holds
letter text). To restore a letter: import its backup text, record a sign-off, approve. To hold one again: reject, then record
a `needs_source_review` sign-off. The task-by-task table with every SHA is
`round4-2026-11-09/Round 4 completion table 2026-11-09.csv`.

# Writing marking and case-notes accuracy fixes (30 Nov 2026)

Source: the QA report "OET app: Writing marking and case-notes accuracy check" (30 Nov 2026, prepared for Faisal and
Abdullah on behalf of Dr Ahmed Hesham), written after a Trustpilot review said the Writing marking gives very low marks for
small errors and that some case notes contain mistakes. Test letter: Nursing - Adam White, 340/500 (C+), Content 3/7,
Language 5/7. This file records what each finding was caused by, what changed in code, and what is left for the owner.

Not tested - owner QA. Nothing here was run locally (repo compute rule); the change is proved by the build, the deploy
health checks and the rows added to the admin Validator self-check (Admin > Writing).

## Findings, root causes and fixes

| # | Finding (report) | Root cause | Fix |
| --- | --- | --- | --- |
| A | Critical + Top priority #1: "No home address appears anywhere" in the notes; the notes say "Address: 20 Leonard St, Lakeside" | The deterministic "fact is in the notes" guard (`WritingSourcePresence`) proved dates and measurements only, and its absence cues missed "not in the source", "No ... appears anywhere", "notes give only", "unverified" | New address class `WritingSourceAddress` (house number + street name + street type + town, St = Street, Rd = Road ...; any doubt keeps the finding), wider absence cues, applied by every existing caller (primary grade, reviewer applier, reviewer prompt, admin assess) AND at read time in the candidate projection, so stored results stop showing it. Grader and reviewer rules now name addresses and street abbreviations in the source-grounding check and ask for the case-note line relied on |
| B | Three Major corrections quoted sentences the candidate never wrote | The grader prompt says "Report an omission with the missing case-note fact as the quote"; the grader wrote its own sentence there, and the result page printed every quote as the candidate's words | Candidate projection (`WritingAssessmentV11ResultService`) returns a quote only when it is in the letter (`WritingLetterQuote`, case/spacing/punctuation aside, no fuzzy match); an omission is flagged `missingFromLetter` and the page shows "Missing from your letter" + "Sentence to add:". Prompt line tightened: the omission quote is the case-note fact copied word for word, the sentence to add goes in the fix. Firewall item 40 and a reviewer principle say the same |
| C | "Please explain the anaesthetic ... heavily sedated" rated Major though the notes record it was already explained | No severity rule for a request that repeats a completed action | Firewall item 39 + reviewer principle: Minor (Content accuracy), Major only when acting on it would change the care (repeated dose, duplicated test or procedure, contradictory or unsafe instruction), never Critical; the fix states the action as done |
| D | Language 5/7 for two small slips in 186 words | The descriptor engine's Language anchors (7 "effortless", 5 "minor slips") gave no band-6 anchor | Descriptor engine v2, re-checked against the official OET level descriptors (oet.com "Writing sub-test: Assessment criteria and level descriptors"): band 6 = accurate apart from one to three isolated minor slips that never interfere and form no pattern; 5 = slips that recur or spread |
| 3 | Content 3/7 for a letter covering purpose, history and plan | Same descriptor engine: "key information" undefined; the false Critical (A) and the over-rated Major (C) also counted | Content anchors re-paraphrased from the official descriptors; CONTENT CALIBRATION defines key information (what this reader needs for the request and continuing care, including what the task asks for) and says a withdrawn, advisory or false-absence finding never lowers Content |
| E | Model answer vitals (T 37 °C, P 88 bpm, RR 16, BP 145/95 mmHg) not seen in the notes | Not a defect | The notes record them on page 2, Nursing Management: "Observations - T: 37°C, P: 88, BP: 145/95 (notified Dr), R: 16" (`scripts/materials/adam_white_vector_pdf.py`, the verbatim retype). "Yours faithfully" to an unnamed role and a designation-only sign-off follow OA2-17 and OWN-W-026 |

Already-graded letters: the admin Re-review panel (Admin > Writing hub) now also lists letters whose stored result still
carries a grader finding the source check proves false (reason `source_grounding`), so the criterion it lowered can be
re-reviewed with the existing admin click. Nothing is re-graded automatically and no stored score changes on its own.

## Files

- `backend/src/OetLearner.Api/Services/Writing/WritingSourceAddress.cs` (new), `WritingSourcePresence.cs` (cues, facade)
- `backend/src/OetLearner.Api/Services/Writing/WritingLetterQuote.cs` (new), `WritingAssessmentV11ResultService.cs`,
  `Contracts/WritingV2Contracts.cs` (`MissingFromLetter`)
- `backend/src/OetLearner.Api/Services/Rulebook/WritingRev8HouseStyle.cs` (firewall 39, 40, source-grounding check),
  `WritingOetDescriptors.cs` (v2), `AiGatewayService.cs` (omission quote line)
- `backend/src/OetLearner.Api/Services/Writing/Review/WritingReviewPrompt.cs` (v5)
- `backend/src/OetLearner.Api/Services/Writing/WritingValidatorSelfCheck.cs` (rows "QA 30 Nov"), `WritingGradingParityCheck.cs`
  (contract markers 39, 40), `WritingReReviewService.cs` (`source_grounding`)
- `app/(learner)/writing/submissions/[id]/results/page.tsx`, `lib/writing/letter-quote.ts` (new), `lib/writing/types.ts`,
  `messages/en|ar/writing.json`, `lib/api/writing-re-review.ts`, `components/domain/admin/writing-re-review.tsx`

## Left for the owner (cannot be done from code)

1. **Check the stored case-note text of Nursing - Adam White** (Admin > Writing > Tasks > the task's case notes): the grader
   reads the stored sentences, not the PDF. If "Address: 20 Leonard St, Lakeside" is missing from them, re-extract or add the
   line; the guard can only prove what the stored text contains.
2. Run the admin Validator self-check after the deploy: the "QA 30 Nov" rows must pass.
3. Re-review the QA letter (submission `949ce6a7-dfb6-42a2-9852-3ade6a9d3de4`) and any other letter listed with reason
   "Calls a fact missing from the case notes that is in them" in the Re-review panel.
4. Calibration (report fixes 3 and 4): grade a few letters with one to three minor slips and a few with non-key omissions and
   confirm a tutor agrees; the descriptor change is a calibration, not a guarantee.
5. Case notes: the Adam White source image itself has three printed slips, kept verbatim by the earlier owner decision
   ("anaesthetc", "intc", "Surgicentre,100"). Correcting them is an owner content decision. The other 86 scenarios need the
   reviewer's scenario names (the Trustpilot reply invites them).
6. Model answers: the full source-grounded audit of 223 answers was done on 7 Nov 2026
   (`docs/writing-model-answer-p0-audit-2026-11/`). The Adam White answer's vitals are in the notes; its designation
   "Registered Nurse" is allowed by OWN-W-026 ("Practice Nurse" would mirror the notes' wording: owner's choice).

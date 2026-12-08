# Reading Part A content fixes, 8 December 2026

Mechanical repairs only. No key change, no question type change, no verdict from the audit
that needs a clinical ruling is included here.

## Files and what each one does

1. `blank-stems.csv` - 250 rows. Sentence-completion stems that lost their blank at the 19 August
   import. Each row restores the blank only; the key, the type and the points are untouched.
2. `vd01-stems-3.csv` - 3 rows, Very Difficult Exam 01 questions 5, 6 and 7. Question 5's stem
   carries question 6's sentence; question 6 carries the word "Answer" from the instruction line;
   question 7 carries "Each answer may include words, numbers or both". Each row restores the stem
   as printed in the paper. Keys are correct as they stand and are not touched.
3. `atlas18-q12-variants.csv` - 1 row, Atlas Practice Series 18 question 12. Adds "one vial" as an
   accepted variant beside the existing key "one vial of antivenom", per the owner's ruling of
   8 December that both answers are correct.

## Application order

Apply 1, then 2, then 3. Each file is keyed by `question_id`; nothing is applied by paper order.

## Verification before publishing

- Row counts: 250, 3 and 1, and every `question_id` resolves to exactly one live question.
- For file 1, confirm each new stem contains a run of two or more underscores and that the stem is
  otherwise byte-identical to the old one.
- For file 2, confirm the three new stems match the printed question paper word for word.
- For file 3, confirm the key is unchanged and only the variant list grows.
- Confirm no attempt, answer, score or credit row is touched by any of the three.

## Rollback

Every file carries the old value beside the new one. Rollback is the same update with the columns
swapped, applied in reverse order (3, 2, 1). No row is deleted and no question is created or
removed, so rollback restores the exact prior state.

## Not in this branch

- The Atlas Practice Series 09 question-type change (Q6-Q12 sentence completion, Q17-Q20 short
  answer). It needs a new paper revision, and no new revision is published until the
  pending-attempt problem is fixed and proven.
- Any key change, including Very Difficult Exam 01 Q18 (77%) and Q15, and every item on the
  decision sheet.

# Reading Tutor Review: independent findings merged (26 Oct 2026)

Answer to the independent reviewer's message and workbook `Reading_Tutor_Packet_Independent_Review_2026-10-26-1.xlsx`
(33 flagged questions, 4 held cases). Sheet: `docs/reading-reports/reading-tutor-review-final-2026-10-26.csv` (37 rows, one per
question, with the owner-approval column left blank). Companion report: `docs/READING-FINAL-PASS-FAIL-2026-10-26.md`.

**Update, 26 Oct 2026 (owner decisions):** the owner approved IRS 5 Part C Q18 (B to A) and IRS 2 Part A Q19 (restore the stem, key
Tuberculosis, credit the two "swelling" answers) and held IRS 5 Q21, Q22 and Atlas 19 C7 for the tutor. Both approved changes are applied
and verified (section 2.1). Everything else below is unchanged and still waits for a tutor and a signature.

**Apart from those two approved rows, nothing in this document changed a key, a mark, a panel or a file.** The workbook states it is a review document, every
`Owner approved?` cell in it is `PENDING`, and the owner's instruction is not to deduct historical marks or apply an unresolved
answer without approval. This review therefore ends in a signed decision sheet, not in edits.

## 1. How the findings were merged

Each of the 37 questions now carries four independent sources side by side: the database key, the key printed in the Jahshan
collection, the first blind reading (made from the passage without either key), and the reviewer's reading with its source page. The
historical answers on record (read-only, production, 26 Oct 2026) and the mark effect of each proposal are added.

Rule kept from the audit (decision D-1): a key is proposed for change only when the passage supports the change and the sources agree;
where the publisher key and the database agree and only a later reading dissents, the key stays and the question goes to a tutor.

| Final class | Questions | Meaning |
| --- | --- | --- |
| KEY_CONFIRMED | 10 | Reviewer and audit agree with the stored key. Closed, no action. |
| RECOMMEND_CHANGE | 3 | The sources agree on a different key. Needs owner approval. |
| DATA_DEFECT_RESTORE | 1 | A stored stem is wrong (IRS 2 Part A Q19). Needs owner approval. |
| TUTOR_RULING | 15 | Two answers are defensible, or later readings dissent. A qualified tutor rules. |
| QUESTION_DEFECT | 6 | No option is exact. The item needs rewriting or a fair-credit rule, not just a different letter. |
| SOURCE_NEEDED | 2 | The passage is an image; no ruling until it is read (section 5). |

Closed with no action (10): Atlas 14 C20, 20 C15, 20 C19, 21 C7, 21 C15, 22 B3, 23 B5, 24 B6, 24 C22, 26 C16. None of them lowers any
mark, and the printed-key errors among them (24 C22 prints D) were already fixed in the corrected Materials key pages.

## 2. The four priority cases

| Case | Final recommendation | Evidence | Mark effect on the 3 / 2 attempts on record | Needs |
| --- | --- | --- | --- | --- |
| **Atlas 26 (IRS 5) Part C Q18** "doctor-shopped" **(APPLIED)** | Key B to **A** | The passage defines doctor-shopping as visiting many doctors for prescriptions; B ("bargaining with medics") is unsupported. The audit's earlier "A or D" doubt is closed by the reviewer's reading of the original page. | **+3, no mark lost** (all three attempts answered A) | Owner approval |
| **Atlas 26 Part C Q21** reduction in pain **(HELD for the tutor)** | Key A to **C** | "medication reduced pain by only about 30%". A wrongly says 30% of patients benefited. | **-2 and +1** (two attempts answered A, one answered C) | **Explicit owner approval** because marks fall |
| **Atlas 26 Part C Q22** "This shift" **(HELD for the tutor)** | **Hold B.** C is closer, C/D ambiguity remains | The phrase refers to prescription-painkiller visits rising while heroin-abuse visits fell; C and D differ only by visits/users versus abusers/users. | If C: +2 and -1 | **Tutor ruling first**, then owner approval |
| **Atlas 23 (IRS 2) Part A Q19 (APPLIED)** | **Restore** the original stem "___ is suspected on patients who visit the health sector on their own interest", key **Tuberculosis** | The stored stem is a copy of Q17 ("Mantoux test checks for hard area and ___"), key `20`. Text B says tuberculosis. The two candidates answered "swelling" to the stem they were shown. | Restoring the stem changes no mark. Crediting those two answers as shown: **+2** | Owner approval for the restore and, separately, the credit |

If the owner approves Q18, Q21 and the Q19 credit and a tutor later moves Q22 to C: Q18 adds 3 marks, Q21 removes 2 and adds 1, Q22
removes 1 and adds 2. Nothing is deducted unless the owner approves that row.

Note on Q19: the two candidates also answered Q17 "swelling", which is correct. Crediting Q19 as shown gives each of them a second
mark for the same fact. The reviewer recommends it because the displayed question was the platform's error; it is the owner's call
and is kept as its own checkbox.

### 2.1 Applied on 26 Oct 2026 (Actions plan run `40348185586`, apply run `40348314144`)

| Change | Verified in production |
| --- | --- |
| Atlas 26 Part C Q18 key B to **A** | Key reads `"A"`. The three attempts that answered A were re-marked through the governed path: 28 to 29 (327 to 338), 24 to 25 (280 to 292, grade C) and a Part C practice 4 to 5. **+3, none lost.** |
| Atlas 23 Part A Q19 stem restored, key **Tuberculosis** | The live stem reads "_______ is suspected on patients who visit the health sector on their own interest." (the printed question 19 in the stored paper text) and the key `"Tuberculosis"`. The two candidates who answered "swelling" were re-marked against the stem they were shown, with a key snapshot used for those two attempts only; the live question row was not touched. Both went 13 to 14 raw (152 to 163, grade D). **+2.** |
| Jahshan key pages | Rebuilt from the production keys (Actions run `40349031435`; preview run `40348509064`: 554 pages, 32 replaced, ten sampled other pages render identically). `Reading Jahshan OET Collection` now points to asset `8e98adfa...` (sha256 `e9708a54...`, 67.7 MB); the original asset is kept untouched. |

Net effect of this round: **+5 marks, 0 lost**, 5 attempts, 5 governed re-mark jobs each with `assessment.remark.requested`, `.approved` and
`.completed` audit events. Old keys are in `scripts/reading/approved-corrections-irs-2026-10-26.json`.

**One caveat on the Q19 credit:** it lives in the stored answers of those two attempts. A later whole-attempt regrade (for example a new
key edit on that same question that recalculates its attempts) would grade "swelling" against Tuberculosis again and take the mark back.
The audit events record the decision, so it can be repeated.

## 3. The five items named for further review

| Item | Result |
| --- | --- |
| Atlas 19 Part C Q7 | **RECOMMEND_CHANGE A to D.** Printed key, the blind reading and the reviewer all say D (greater independence). The passage is an image, so a tutor confirms from the page. One attempt answered A and would lose a mark. |
| Atlas 23 Part C Q18 "raise a red flag" | **Tutor ruling, strong lean to A** (the idiom's meaning). The stored and printed key C is Cleeman's opinion, not the phrase. No attempts. |
| Atlas 25 Part C Q18 "difficult-to-treat depression" | **Tutor ruling, lean D.** One attempt answered A and would lose a mark if the key moves. |
| Atlas 26 Part C Q15 | **Tutor ruling, lean A.** D implies hospitalisation; the text says ED treatment more than doubled. Both attempts on record answered B, so no mark moves either way. |
| Atlas 17 Part B Q2 (aprons and gowns) | **QUESTION_DEFECT.** The source says change between patients; A (worn over all clothing) is unsupported and B (changed when soiled) is closer but not exact. Rewrite the item or have a tutor select. One attempt answered A, one B. |

## 4. Question defects (6) and what the grader can and cannot do

Atlas 13 C12, 17 B2, 21 C8, 21 C16, 25 B5 and 26 C17: no option is exact. A tutor either rewrites the stem or options (a content
revision of that paper) or sets a fair-credit rule. **Platform limit found while checking this:** multiple-choice and Part A matching
are graded against one letter (`GradeMcq`, `GradeStrictSingleLetter`); accepted alternatives exist only for typed answers. So "accept
both C and D" or "accept B and C" for 26 A6 and 26 C20 cannot be done by editing a key. It needs either one ruling or a platform
change to store accepted letters. That change was not built; it is the owner's decision (see section 6, point 6).

## 5. Where the source passage is missing

Atlas 16 Part C Q9 and Q17 (and 66 questions in the Part B and C papers of Atlas 16, 17 and 18, plus a few Part A items) have no
usable text in the platform. The passages are in `Reading Jahshan OET Collection.pdf` as page images (pages 337-345, 354-364 and
374-382), so nothing needs to be sent. The platform's own page-by-page re-read already ran on these papers on 23 Oct (audit events
`reading.reasoning.source_reread_pages`), the Part B and C text is still unusable, and by design a file the OCR tier could not make
usable is not read again. Closing them needs a different read of those pages
(a human tutor reading pages 340-345 for the two open rulings, or one approved vision read of about 31 pages). The cost of that read
has not been quoted because the OCR rate has not been confirmed, and no read has been run.

## 6. Decisions still needed (nothing below is applied)

1. Atlas 26 Part C Q18 and Atlas 23 Part A Q19: **approved and applied** (section 2.1).
2. Atlas 26 Part C Q21 (A to C, -2 and +1) and Q22: **held for the tutor** by the owner.
3. Atlas 19 Part C Q7 (A to D, -1): **held for the tutor** by the owner.
4. Name the qualified tutor for the 15 TUTOR_RULING and 6 QUESTION_DEFECT rows, and for IRS 5 Q21, Q22 and Atlas 19 C7. This review
   cannot supply the "qualified" in qualified final review; it prepares the ruling sheet.
5. For items where two answers are defensible: one ruling per item (default), or ask for accepted alternative letters to be built.
6. How to read the two missing passages: a tutor reads the pages, or approve a vision read with a spending cap.

After the tutor's rulings: the approved rows go into a manifest like the Nova and IRS ones (old keys stored, so each change is reversible),
the governed re-mark jobs are requested **before** the key edit with the original key snapshot, the panels of the changed questions
regenerate on the Claude Max pool (no paid API), the Materials key pages are rebuilt by the existing `reading-jahshan-keys` run, and
every step writes an audit event.

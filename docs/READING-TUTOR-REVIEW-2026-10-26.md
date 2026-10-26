# Reading Tutor Review: independent findings merged (26 Oct 2026)

Answer to the independent reviewer's message and workbook `Reading_Tutor_Packet_Independent_Review_2026-10-26-1.xlsx`
(33 flagged questions, 4 held cases). Sheet: `docs/reading-reports/reading-tutor-review-final-2026-10-26.csv` (37 rows, one per
question, with the ruling in the last column). Companion report: `docs/READING-FINAL-PASS-FAIL-2026-10-26.md`.

**Update, 26 Oct 2026 (final).** The owner approved IRS 5 Part C Q18 (B to A) and IRS 2 Part A Q19 (restore the stem, key Tuberculosis,
credit the two "swelling" answers) first (section 2.1). The owner, Dr Ahmed Hesham, then named himself the qualified tutor for the held
items and ordered the review completed: every one of the 37 rows now carries a ruling (decision sheet, last column). Nine further key
decisions were applied and read back (section 2.2); every other row keeps its key with the reason written down (section 2.3). Only the
items in section 6 were still open, and none of them could be closed from the material then available.

**Update, 27 Oct 2026.** The reviewer's passage-verified answers for Nova 12 Q8, Nova 13 Q12 and Nova 16 Q11 were checked against the
production wording and the stored passages and applied, and the 66 Atlas 16-18 Part B and C panels were written from the original pages and
read back. Both items of section 6 are closed; details in `docs/READING-FINAL-PASS-FAIL-2026-10-26.md` section 5.

The workbook states it is a review document and every `Owner approved?` cell in it was `PENDING`; the rulings in this document are
the tutor's, recorded in the sheet. Every applied change stores the old key in its manifest, so each one can be reversed.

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
| **Atlas 26 Part C Q21** reduction in pain **(APPLIED, section 2.2)** | Key A to **C** | "medication reduced pain by only about 30%". A wrongly says 30% of patients benefited. | **-2 and +1** (two attempts answered A, one answered C) | **Explicit owner approval** because marks fall |
| **Atlas 26 Part C Q22** "This shift" **(APPLIED, section 2.2)** | **Hold B.** C is closer, C/D ambiguity remains | The phrase refers to prescription-painkiller visits rising while heroin-abuse visits fell; C and D differ only by visits/users versus abusers/users. | If C: +2 and -1 | **Tutor ruling first**, then owner approval |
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

### 2.2 Tutor rulings applied on 26 Oct 2026 (plan `40372181078`, apply `40372277258`; Atlas 16 plan `40373550372`, apply `40373642438`)

Rule used for every ruling (decision D-1 of the audit, unchanged): a key moves only when the passage (or the printed key page) shows the
stored key wrong and one option is supported; where the printed key and the stored key agree and the item is merely arguable, the key stays.

| Change | Why | Effect on attempts on record |
| --- | --- | --- |
| Atlas 26 Part C Q21 A to **C** | "medication reduced pain by only about 30%" is option C; A restates "2 out of 3 failed" as "30% of patients" | Two A answers lose 1 each; one C answer gains 1 |
| Atlas 26 Part C Q22 B to **C** | "This shift" is painkiller addicts up and heroin-abuse hospital visits down; B ignores the drop; C mirrors "heroin abuse" (D says "users") | Two C answers gain 1 each; one B answer loses 1 |
| Atlas 26 Part C Q20 A to **C** | The article says patients "Doctor-shopped" or claimed a lost prescription; A (patients asking for alternatives) is not in the text; C is the printed key | One A answer loses 1; one C answer gains 1; the B answer stays wrong |
| Atlas 19 Part C Q7 A to **D** | The printed key, the blind reading and the reviewer all say D (greater independence) | One practice attempt answered A and loses 1 |
| Atlas 23 Part C Q18 C to **A** | "To raise a red flag" means to warn; Cleeman says warning is premature; C is not the phrase's meaning | No attempts |
| Atlas 23 Part C Q19 B to **D** | Cleeman says warning is premature and more typical intake levels should be studied first; he does not reject the findings; printed key A is also unsupported | No attempts |
| Atlas 16 Part C Q17 B to **A** | The printed key page (collection p.347, Part C Extract 2 Q3) reads A; the stored B came from the import and the passage (p.344) does not prove it | No attempts that move |
| Atlas 18 Part A Q10 key `clinical toxicology` to **`clinical toxicologist`** (old form kept as accepted) | The flowchart reads "clinical toxicologist"; the blank follows "a" | Two answers written "clinical toxicologist" gain 1 each |
| Atlas 20 Part A Q8 key `a few months` to **`few months`** (old form kept as accepted) | The stem already reads "takes only a ___" | No attempts |

Re-marks ran through the governed path (11 jobs, each with `assessment.remark.requested`, `.approved` and `.completed` audit events), key by
key, against the key that applied. Result, read back from production:

| Attempt | Before | After |
| --- | --- | --- |
| Atlas 26 full test (010c92f2...) | 29 raw, 338 (C+) | **28 raw, 327 (C+)** |
| Atlas 26 full test (653d3fc6...) | 25 raw, 292 (C) | **23 raw, 268 (C)** |
| Atlas 26 Part C practice (4208e107...) | 5 of 16 | **8 of 16** |
| Atlas 19 Part C practice (a383931a...) | 12 of 16 | **11 of 16** |
| Atlas 18 full test (6422ee3b...) | 30 raw, 350 (B) | **31 raw, 363 (B)** |
| Atlas 18 Part A practice (10eba482...) | 2 of 20 | **3 of 20** |

Six answers were credited and five removed (net +1 mark); the removals are the Q21, Q22, Q20 and Atlas 19 Q7 effects above. The key pages in
Materials were rebuilt twice more from the production keys (runs `40372495066` and `40373775590`; the original asset is kept; ten sampled
other pages render identically). Manifests with the old keys: `scripts/reading/approved-corrections-tutor-2026-10-26.json` and
`approved-corrections-tutor2-2026-10-26.json`.

### 2.3 Rulings that keep the key (decision sheet, last column)

| Question | Ruling and reason |
| --- | --- |
| Atlas 13 C9, C16; 15 B6; 18 C7; 19 C10 | Key stays (B, B, A, C, A). The other option is also defensible, but one letter is graded, so nothing is added; the attempts on record keep their marks |
| Atlas 22 B2, 23 B4, 25 B2 | Key stays (C): the printed key and the stored key agree and the extract supports it; two later readings preferring another option is not proof |
| Atlas 25 C18 | A stays: GPs "could relate to it as broadly encompassing" is relatability to its broader meaning; the one attempt keeps its mark |
| Atlas 26 A6 | C stays: recovery time is in Text C; Text D is the care before and after surgery asked in Q3; the two D answers stay wrong |
| Atlas 26 C15 | D stays: Victorians, addiction and "more than doubling" all appear in the sentence; both attempts answered B and stay wrong |
| Atlas 13 C12, 17 B2, 21 C8, 21 C16, 25 B5, 26 C17 | Question defects: the keys stay as printed because no option is exact and a single-letter grader cannot give fair credit. The wording of the item is the publisher's |
| Atlas 16 C9 | D agrees with the printed key page (Part C Extract 1 Q3); the attempt keeps its mark |
| The 10 confirmed rows | No action |

## 3. The five items named for further review

All five are ruled: Atlas 19 C7 applied (A to D); Atlas 23 C18 applied (C to A); Atlas 25 C18 key kept (A); Atlas 26 C15 key kept (D); Atlas 17 B2 key kept (defect). Sections 2.2 and 2.3 give the reasons.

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

## 6. What was still open on 26 Oct (items 1 and 2 closed on 27 Oct; item 3 written by the ai-worker the same evening)

1. **Nova 12 Q8, Nova 13 Q12 and Nova 16 Q11.** Their stored keys are still truncated, and the original printed key is in no file the platform
   or the Materials library holds. No candidate has answered any of the three. They close the day the printed key for those three is supplied.
2. **Source Evidence for 66 Part B and C questions of Atlas 16, 17 and 18.** The passages are page images; the platform's own page-by-page read
   (23 Oct) could not make them usable and by design is not repeated for the same file. The keys of those questions were checked against the
   printed key pages (Atlas 16 Q17 was corrected from this), but the evidence panels stay held until the passage text exists. This is the
   one place the platform itself would need a new way to read a page.
3. **Eight regenerated panels.** The keys of the questions changed in 2.2 changed their fingerprints; the ai-worker writes the new panels
   on the Claude Max pool (no paid API) on its next pass. At the time of writing the old panels are no longer served and the new ones are
   not yet written (Q18 and Q19 from 2.1 are validated). Atlas 16 Q17 has no passage text, so its panel stays held (item 2).

Each applied change can be reversed from its manifest. Nothing in this review ran a full-catalogue regeneration or a paid AI call.

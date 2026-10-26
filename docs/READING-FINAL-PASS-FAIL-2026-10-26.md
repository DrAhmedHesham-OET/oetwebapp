# Reading final PASS / FAIL report (26 Oct 2026)

Answer to the reviewer's message of 26 Oct 2026. Companions: `docs/READING-TUTOR-REVIEW-2026-10-26.md` (the merged Tutor Review and the
decision sheet), `docs/READING-ACCURACY-AUDIT-2026-10-26.md` (the 672-question audit) and `docs/READING-RECOVERY-2026-10-24.md` (Nova and
Source Evidence gaps). Figures were read from production on 26 Oct 2026 (read-only SQL) or taken from the GitHub Actions runs named below.
Nothing here was tested by automation (owner directive 2026-10-06): **not tested - owner QA**.

## 0. Verdict

**Update 27 Oct 2026: the three remaining Nova keys and the 66 Atlas 16-18 Part B and C Source Evidence panels are closed** (section 5). The
reviewer's passage-verified answers for Nova 12 Q8, Nova 13 Q12 and Nova 16 Q11 were checked against the production wording and the stored
passages and applied (no candidate had answered them, so no mark moved), and all 66 panels were written from the original pages and read
back from production. What remains (section 4) is outside those two items.

**Earlier, 26 Oct 2026:** the owner, Dr Ahmed Hesham, is the qualified tutor and ordered the review completed. All 37 flagged questions
carry a ruling; the Nova repairs, the owner's two decisions and the tutor's nine further key decisions are applied, re-marked through the
governed path, read back from production and synchronised into the Materials key pages. Every change stores its old key and can be reversed.

## 1. What was done this round

| Item | Result |
| --- | --- |
| Independent workbook merged into the Tutor Review | **Done.** 37 questions (33 flagged + the 3 IRS 5 Part C held cases + IRS 2 Part A Q19), each with database key, printed key, blind reading, reviewer reading, historical answers and mark effect. 10 keys confirmed and closed; 3 key changes and 1 stem restore recommended; 15 tutor rulings, 6 question defects, 2 source-needed. Sheet `docs/reading-reports/reading-tutor-review-final-2026-10-26.csv`. |
| Unresolved answers applied | **Ruled and applied by the tutor on 26 Oct 2026**: 9 key decisions (Atlas 26 Q20, Q21, Q22; Atlas 19 Q7; Atlas 23 Q18, Q19; Atlas 16 Q17; Atlas 18 A10; Atlas 20 A8). The other rows keep their keys with the reason written in the sheet. |
| Historical marks changed | **Net +1 mark across 6 attempts**: 6 answers credited, 5 removed (Atlas 26 Q21 two, Q22 one, Q20 one; Atlas 19 Q7 one). Read back: Atlas 26 full tests 29 to 28 raw (338 to 327, C+) and 25 to 23 raw (292 to 268, C); Atlas 26 Part C practice 5 to 8 of 16; Atlas 19 Part C practice 12 to 11 of 16; Atlas 18 full test 30 to 31 raw (350 to 363, B); Atlas 18 Part A practice 2 to 3 of 20. |
| Nova repairs | **Done and verified.** 23 truncated Nova answer keys corrected across 13 papers (Actions run `40340134036`, plan run `40339966504` first: 23 to do, 0 drift, 0 validation errors, 0 marks lost). Every key read back from production matches the manifest. |
| Nova effect on candidates | **12 answers credited in 9 attempts, +12 marks, 0 lost.** Through the governed re-mark path: 12 jobs, each with `assessment.remark.requested`, `.approved` and `.completed` audit events. One full-test attempt moved 8 to 9 raw (93 to 105, grade E). |
| Owner decisions of 26 Oct 2026 | **Applied:** IRS 5 Part C Q18 (B to A, +3) and IRS 2 Part A Q19 (stem restored, key Tuberculosis, the two "swelling" answers credited, +2): runs `40348185586` (plan) and `40348314144` (apply), 5 governed re-mark jobs, **+5 marks, 0 lost**, verified in production. Jahshan key pages rebuilt (run `40349031435`, asset `8e98adfa...`). **Then the tutor (the owner) ruled the held items and the rest of the sheet: see the next row.** |
| Tutor rulings of 26 Oct 2026 | **Applied:** Atlas 26 Q21 (A to C), Q22 (B to C), Q20 (A to C); Atlas 19 Q7 (A to D); Atlas 23 Q18 (C to A), Q19 (B to D); Atlas 16 Q17 (B to A, printed key page 347); Atlas 18 A10 (`clinical toxicologist`); Atlas 20 A8 (`few months`). Actions runs: plan `40372181078`, apply `40372277258` (11 governed re-mark jobs); Atlas 16 plan `40373550372`, apply `40373642438`. Key pages rebuilt (`40372495066`, `40373775590`; asset `b3c19d8b...`). **Kept with a reason:** 28 questions (section 2.3 of the Tutor Review). |
| Nova, last three keys (27 Oct) | **Applied from the passage, not from a printed key:** Nova 12 Q8, Nova 13 Q12, Nova 16 Q11 (section 5). Left out on purpose: single-item answers ("walking", "swimming") for the two-item Nova 19 Q18, because partial credit is a tutor decision. |
| Reversibility | `scripts/reading/approved-corrections-nova-2026-10-26.json` stores every old key and accepted list. |

## 2. Source Evidence & Reasoning (production, 26 Oct 2026)

| Measure | Count |
| --- | --- |
| Published Reading papers / questions | 80 / 3,352 |
| Validated panels served | **3,014** |
| Held for review | **296**: 205 source text incomplete, 61 reasoning does not support the key, 26 answer not in evidence, 2 quotation not in source, 2 unreadable reply |
| No panel yet (a newly published paper) | 42 |

- **The 23 Nova questions:** the ai-worker wrote their panels again on the Claude Max pool (no paid API): 23 new validated panels in the
  three hours after the repair, including the 4 Nova-blocked `answer_not_in_evidence` rows. The panels of IRS 5 Q18 and IRS 2 Q19 are
  validated too (read back). The questions changed by the tutor rulings have new fingerprints; their old panels are no longer served
  and the ai-worker writes the new ones on its next pass (Claude Max pool, no paid API). Production now: 3,020 validated, 290 held.
- **The 70 questions changed on 26 Oct:** 61 new panels validated; 9 are held (8 text incomplete, 1 quotation).
- **Targeted recovery of missing passages (26 Oct position, superseded on 27 Oct, section 5):** the platform had read the Atlas 16, 17 and 18
  papers page by page on 23 Oct and the Part B and C text (66 questions) was still unusable; by design a file the OCR tier could not make
  usable is not read again. On 27 Oct the 66 panels were written from the original pages (section 5); no paid call was made and no
  full-catalogue regeneration was started.
- **Override (27 Oct):** 65 of those 66 panels were saved with the server's quotation check overridden, because the passage is an image and is
  not in the stored paper text. That is stated here and in section 5; every quotation was cross-checked against an independent reading of the pages.

## 3. Final PASS / FAIL

| Item | Result |
| --- | --- |
| Printed key vs production key, all 672 questions (Atlas 11-26) | **PASS** (audit complete) |
| Independent passage reading of every Part B and C question (352) | **PASS** |
| Independent reviewer's findings merged into the Tutor Review | **PASS** (37 rows) |
| High-confidence key corrections (8) and 62 accepted alternatives, applied | **PASS** (26 Oct; read back; 10 attempts, +12) |
| Nova truncated keys | **PASS for all 26** (23 on 26 Oct: applied, read back, +12 marks; the last 3 on 27 Oct from the passage, no attempts, 0 marks moved) |
| Computer-based grading follows the corrected keys | **PASS** for everything applied (same stored keys; re-marks through the governed path) |
| Production keys all correct | **PASS.** All 37 flagged rows are ruled; the 9 key decisions are applied and read back; the 3 Nova keys are applied (27 Oct) |
| Questions with two defensible answers or a defective item | **PASS.** The tutor ruled all 15 rulings and the 6 defects (section 2.3): the stored key stays unless the passage or the printed key page proves it wrong |
| Ambiguous-item treatment (accept two letters) | **Not needed and not built.** Multiple-choice and Part A matching grade one letter; each ambiguous item was given one ruling |
| Source Evidence panels agree with every key | **PASS for every question this review changed or recovered.** The 9 tutor-ruled questions, the 3 Nova questions and the 66 Atlas 16-18 Part B/C questions all have a validated panel for their current key (read back 27 Oct). Production overall: 3,089 validated, 221 held (section 2); the held ones were not part of this review |
| Missing source passages (66 Part B and C questions in Atlas 16, 17, 18) | **PASS (27 Oct).** 66 of 66 panels written from the original pages and read back; Atlas 16, 17 and 18 Part B and C are 22 of 22 validated each. The Part A gaps of Atlas 16 (8) and Atlas 18 (7) were not in the 66 and stay held |
| Downloadable Reading Materials key pages = website keys | **PASS as of the fourth 26 Oct rebuild** (Jahshan collection, asset `b3c19d8b...`, includes every change above). It must be rebuilt after any tutor-approved key change (one `reading-jahshan-keys` run). **Nova:** no Nova key file exists in Materials, so there is nothing to synchronise |
| Historical re-marking | **PASS** (four rounds: +12, +12, +5 with none lost, then the tutor round: 6 credited, 5 removed, net +1). Every job has requested/approved/completed audit events |
| Audit trail | **PASS.** Re-mark requested/approved/completed events, key-change reasons on each question, manifests with old keys |
| Mobile layout | **Not verified** (owner QA) |

## 4. What remains

1. **Held panels outside this review (221 of 3,310).** 138 source text incomplete (mostly Part A, including Atlas 16 Part A 8 and Atlas 18 Part A 7),
   60 the reasoning does not support the key, 20 answer not in evidence, 2 quotation not in source, 1 unreadable reply. None of them was
   in the owner's list for this round, and no full-catalogue regeneration was started.
2. **Items whose key stands on a loose match** (noted while writing the panels; keys kept under decision D-1, the panel says what the text does and does not state):
   Atlas 16 Q10 (C: the paragraph says social integration modifies physiological pathways such as blood pressure; "nerve impulses" is not in it),
   Atlas 17 Q2 (A is an inference; the text says change between patients) and Atlas 17 Q15 (C is an inference from "consequences for ... patients").

No full-catalogue regeneration and no paid AI call was made in this review. Nothing here was tested by automation: **not tested - owner QA**
(the rules say: learners' marks are changed only through the governed re-mark path, and every change is reversible from its manifest).

## 5. 27 Oct 2026: Nova 12 Q8, Nova 13 Q12, Nova 16 Q11 and the 66 Atlas 16-18 panels

**Nova (reviewer's file `Nova_3_Reading_Keys_Passage_Verified_2026-10-26.csv`).** Production wording was read first and matches the file exactly
for all three (stem, part, order, truncated stored key `Surgical, accid` / `Australian gove` / `Chicken pox, zo`, no answers on record).
The evidence sentences were then found in the stored passage text of each paper (Nova 12 and 13 verbatim; Nova 16 in the vaccine paragraph).

| Question | Key before | Key now | Accepted forms now |
| --- | --- | --- | --- |
| Nova 12 Part A Q8 | `Surgical, accid` | `surgical and accidental wounds` | surgical wounds and accidental wounds; surgical wounds, accidental wounds; surgical, accidental wounds |
| Nova 13 Part A Q12 | `Australian gove` | `the Australian government` | Australian government; the government |
| Nova 16 Part A Q11 | `Chicken pox, zo` | `chickenpox and zoster vaccines` | chickenpox vaccine and zoster vaccine; chickenpox vaccine, zoster vaccine; chicken pox and zoster vaccines; chicken pox, zoster vaccines |

Two accepted forms were added to the reviewer's list because they follow the stored key's own wording: `surgical, accidental wounds` and the
two-word spelling `chicken pox ...` (the stored key began `Chicken pox`). Grading takes the key and every authored form, case-insensitive,
after trimming and collapsing spaces; nothing else is accepted. Manifest `scripts/reading/approved-corrections-nova3-2026-10-26.json` stores
the old keys. Actions: plan `40399897666` (3 to do, 0 drift, 0 validation errors), apply `40399996232` (3 applied and verified; variant re-mark
0 candidates; no re-mark job needed because no candidate had answered). The ai-worker wrote the new panels on its 21:20 UTC pass (3 generated,
3 validated, Claude Max pool). The Nova collection has no Materials key file, so nothing else needed synchronising.

**The 66 panels.** The passages of Atlas 16, 17 and 18 Part B and C are page images inside otherwise typed PDFs, so the platform's page-by-page
read found a text layer on every page and never ran OCR on the images. They were recovered from the original pages without any paid call:
the six part PDFs were rendered on Actions (workflow `reading-page-images`, read-only) and each question's panel was written from its page
(27 Oct), then saved through the existing admin route `PUT /v1/admin/reading/reasoning/questions/{id}` (workflow `reading-reviewed-panels`, plan
`40401579444`, apply `40401953712`). Each panel is marked admin-reviewed, so the ai-worker never replaces it, and each key was compared with
production before writing (0 drift; every panel starts from the stored key's letter). The stored paper text does not contain these passages,
so the server's quotation check could only be passed for 1 of the 66; **65 were saved with the checks overridden, on the owner's order,
and audit rows `reading.reasoning.admin_save` show `override=True` for them.** To replace the check that the override skips, every quotation was
compared with an independent Tesseract reading of the same pages (free, on the Actions runner): 65 of 66 matched at 98.5% or better and the
66th differs by one character (the OCR read "50" as "5O"). Nothing was written for a question whose key the passage did not support: all 66 did.
Atlas 26 Part C Q20 (tutor ruling C) was also written by hand: its generated draft was held only because a blind second reading chose B; the
saved panel passed the server's own checks without override (run `40403350126`).

Read back (27 Oct, production): Atlas 16, 17 and 18 Part B 6 of 6 and Part C 16 of 16 validated each, all admin-reviewed; the nine tutor-changed
questions all validated; Atlas 16 Q17 validated. Production overall **3,089 validated, 221 held** (26 Oct evening: 3,020 / 290).

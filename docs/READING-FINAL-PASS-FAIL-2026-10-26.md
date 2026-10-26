# Reading final PASS / FAIL report (26 Oct 2026)

Answer to the reviewer's message of 26 Oct 2026. Companions: `docs/READING-TUTOR-REVIEW-2026-10-26.md` (the merged Tutor Review and the
decision sheet), `docs/READING-ACCURACY-AUDIT-2026-10-26.md` (the 672-question audit) and `docs/READING-RECOVERY-2026-10-24.md` (Nova and
Source Evidence gaps). Figures were read from production on 26 Oct 2026 (read-only SQL) or taken from the GitHub Actions runs named below.
Nothing here was tested by automation (owner directive 2026-10-06): **not tested - owner QA**.

## 0. Verdict

**Reading is closed except for three items that cannot be closed from the material available** (section 4). The owner, Dr Ahmed Hesham,
is the qualified tutor and ordered the review completed. All 37 flagged questions now carry a ruling; the Nova repairs, the owner's two
decisions and the tutor's nine further key decisions are applied, re-marked through the governed path, read back from production and
synchronised into the Materials key pages. Every change stores its old key and can be reversed.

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
| Nova not applied | 3 keys that need the original printed key: **Nova 12 Q8, Nova 13 Q12, Nova 16 Q11** (no candidate has answered them). Also left out on purpose: single-item answers ("walking", "swimming") for the two-item Nova 19 Q18, because partial credit is a tutor decision. |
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
- **Targeted recovery of missing passages:** not run, and it cannot be closed by a re-run of the existing OCR. The platform already
  read the Atlas 16, 17 and 18 papers page by page on 23 Oct and the Part B and C text (66 questions) is still unusable; by design a file
  the OCR tier could not make usable is not read again. The passages exist as images in the Jahshan collection (pp.337-345, 354-364,
  374-382). Closing them needs one of: a tutor reading the pages, or an owner-approved vision read of about 31 pages with a spending
  cap. No quote is given because the per-page OCR rate has not been confirmed, and no paid call was made. No full-catalogue regeneration
  was started.
- **Not "recovered" by editing:** no panel was written with `OverrideChecks`; a quotation that is not in the stored paper text is never
  presented as the paper's own words.

## 3. Final PASS / FAIL

| Item | Result |
| --- | --- |
| Printed key vs production key, all 672 questions (Atlas 11-26) | **PASS** (audit complete) |
| Independent passage reading of every Part B and C question (352) | **PASS** |
| Independent reviewer's findings merged into the Tutor Review | **PASS** (37 rows) |
| High-confidence key corrections (8) and 62 accepted alternatives, applied | **PASS** (26 Oct; read back; 10 attempts, +12) |
| Nova truncated keys | **PASS for 23 of 26** (applied, read back, +12 marks); **OPEN for 3** (need the printed key) |
| Computer-based grading follows the corrected keys | **PASS** for everything applied (same stored keys; re-marks through the governed path) |
| Production keys all correct | **PASS for every question that can be ruled.** All 37 flagged rows are ruled; the 9 key decisions are applied and read back. **Open: 3 Nova keys** whose printed key is not available (section 4) |
| Questions with two defensible answers or a defective item | **PASS.** The tutor ruled all 15 rulings and the 6 defects (section 2.3): the stored key stays unless the passage or the printed key page proves it wrong |
| Ambiguous-item treatment (accept two letters) | **Not needed and not built.** Multiple-choice and Part A matching grade one letter; each ambiguous item was given one ruling |
| Source Evidence panels agree with every key | **PENDING.** 3,020 validated, 290 held; the 8 panels of the tutor-ruled questions with passage text wait for the ai-worker's next pass; the 66 Part B and C panels of Atlas 16, 17, 18 stay held (no passage text) |
| Missing source passages (66 Part B and C questions in Atlas 16, 17, 18, plus Part A gaps) | **OPEN for the panels.** The keys were checked against the printed key pages and the Atlas 16 Part C passage (pages 340-347, read on 26 Oct); the platform itself still holds no usable text for these papers |
| Downloadable Reading Materials key pages = website keys | **PASS as of the fourth 26 Oct rebuild** (Jahshan collection, asset `b3c19d8b...`, includes every change above). It must be rebuilt after any tutor-approved key change (one `reading-jahshan-keys` run). **Nova:** no Nova key file exists in Materials, so there is nothing to synchronise |
| Historical re-marking | **PASS** (four rounds: +12, +12, +5 with none lost, then the tutor round: 6 credited, 5 removed, net +1). Every job has requested/approved/completed audit events |
| Audit trail | **PASS.** Re-mark requested/approved/completed events, key-change reasons on each question, manifests with old keys |
| Mobile layout | **Not verified** (owner QA) |

## 4. What remains

1. **Nova 12 Q8, Nova 13 Q12 and Nova 16 Q11:** the stored keys are truncated and the original printed key is in no file the platform or Materials
   holds; no candidate has answered them. They close when that printed key is supplied.
2. **Source Evidence for the 66 Part B and C questions of Atlas 16, 17 and 18:** the passages are page images the platform cannot read and, by design,
   does not read again. The keys are checked; the panels stay held.
3. **Eight regenerated panels:** written by the ai-worker on its next pass (no action needed).

No full-catalogue regeneration and no paid AI call was made in this review. Nothing here was tested by automation: **not tested - owner QA**
(the rules say: learners' marks are changed only through the governed re-mark path, and every change is reversible from its manifest).

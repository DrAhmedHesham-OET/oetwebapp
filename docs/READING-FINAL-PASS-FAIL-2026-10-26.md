# Reading final PASS / FAIL report (26 Oct 2026)

Answer to the reviewer's message of 26 Oct 2026. Companions: `docs/READING-TUTOR-REVIEW-2026-10-26.md` (the merged Tutor Review and the
decision sheet), `docs/READING-ACCURACY-AUDIT-2026-10-26.md` (the 672-question audit) and `docs/READING-RECOVERY-2026-10-24.md` (Nova and
Source Evidence gaps). Figures were read from production on 26 Oct 2026 (read-only SQL) or taken from the GitHub Actions runs named below.
Nothing here was tested by automation (owner directive 2026-10-06): **not tested - owner QA**.

## 0. Verdict

**Reading is not closed.** The Nova repairs and the earlier approved corrections are applied and verified. Everything else the reviewer
raised is merged into one Tutor Review and waits for a qualified tutor and the owner's signature, as instructed: no unresolved answer
was applied and no historical mark was deducted.

## 1. What was done this round

| Item | Result |
| --- | --- |
| Independent workbook merged into the Tutor Review | **Done.** 37 questions (33 flagged + the 3 IRS 5 Part C held cases + IRS 2 Part A Q19), each with database key, printed key, blind reading, reviewer reading, historical answers and mark effect. 10 keys confirmed and closed; 3 key changes and 1 stem restore recommended; 15 tutor rulings, 6 question defects, 2 source-needed. Sheet `docs/reading-reports/reading-tutor-review-final-2026-10-26.csv`. |
| Unresolved answers applied | **None.** All 37 rows have the owner-approval column blank. |
| Historical marks deducted | **None.** No re-mark job was requested for any held row. |
| Nova repairs | **Done and verified.** 23 truncated Nova answer keys corrected across 13 papers (Actions run `40340134036`, plan run `40339966504` first: 23 to do, 0 drift, 0 validation errors, 0 marks lost). Every key read back from production matches the manifest. |
| Nova effect on candidates | **12 answers credited in 9 attempts, +12 marks, 0 lost.** Through the governed re-mark path: 12 jobs, each with `assessment.remark.requested`, `.approved` and `.completed` audit events. One full-test attempt moved 8 to 9 raw (93 to 105, grade E). |
| Owner decisions of 26 Oct 2026 | **Applied:** IRS 5 Part C Q18 (B to A, +3) and IRS 2 Part A Q19 (stem restored, key Tuberculosis, the two "swelling" answers credited, +2): runs `40348185586` (plan) and `40348314144` (apply), 5 governed re-mark jobs, **+5 marks, 0 lost**, verified in production. Jahshan key pages rebuilt (run `40349031435`, asset `8e98adfa...`). **Held for the tutor:** IRS 5 Q21, Q22 and Atlas 19 C7. |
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
  three hours after the repair, including the 4 Nova-blocked `answer_not_in_evidence` rows. The panels of IRS 5 Q18 and IRS 2 Q19 are not
  regenerated yet (the worker had not run for them when this was written).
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
| Production keys all correct | **FAIL.** Still wrong or unsupported and awaiting a tutor or a decision: IRS 5 C21 (A, should be C) and C22 (ambiguous), Atlas 19 C7 (A, three sources say D), Atlas 26 C20 (A, unsupported), OET Online 3 A10 and OET Online 5 A8 (medium confidence, never approved). IRS 5 C18 and IRS 2 A19 are fixed |
| Questions with two defensible answers or a defective item | **FAIL / OPEN.** 15 tutor rulings, 6 defects; a qualified tutor has not ruled |
| Ambiguous-item treatment (accept two letters) | **NOT AVAILABLE.** Multiple-choice and Part A matching grade one letter; accepted alternatives exist only for typed answers. A platform change is needed if the owner wants "accept both" |
| Source Evidence panels agree with every key | **PENDING.** 3,014 validated; 296 held; 23 Nova panels waiting for the ai-worker |
| Missing source passages (66 Part B and C questions in Atlas 16, 17, 18, plus Part A gaps) | **OPEN** (needs a tutor read or an approved vision read) |
| Downloadable Reading Materials key pages = website keys | **PASS as of the second 26 Oct rebuild** (Jahshan collection, asset `8e98adfa...`, includes IRS 5 Q18 = A and IRS 2 Q19 = Tuberculosis). It must be rebuilt after any tutor-approved key change (one `reading-jahshan-keys` run). **Nova:** no Nova key file exists in Materials, so there is nothing to synchronise |
| Historical re-marking | **PASS for approved changes** (three rounds: +12, +12 and +5, 0 lost). **NOT RUN** for held items (IRS 5 C21, C22, Atlas 19 C7) |
| Audit trail | **PASS.** Re-mark requested/approved/completed events, key-change reasons on each question, manifests with old keys |
| Mobile layout | **Not verified** (owner QA) |

## 4. What remains, and who decides

1. **Tutor, then owner:** IRS 5 Q21 (A to C: -2 and +1), Q22 (C or D) and Atlas 19 C7 (A to D: -1). The owner held all three for the tutor
   (`docs/READING-TUTOR-REVIEW-2026-10-26.md` section 6). IRS 5 Q18 and IRS 2 Q19 are done.
2. **A qualified tutor:** 15 rulings and 6 defective items, plus IRS 5 Q22. This report cannot stand in for that review.
3. **Owner or reviewer:** the original printed key for Nova 12 Q8, Nova 13 Q12 and Nova 16 Q11.
4. **Owner:** how to read the missing passages (tutor reading, or a capped vision read); whether to build accepted-letter support for
   multiple-choice and matching.
5. **Agent, after 1-4:** build the approved manifest (old keys stored), request re-mark jobs before the key edit, apply through the
   workflow, rebuild the Jahshan key pages, confirm the regenerated panels, and issue the next PASS/FAIL.
6. **Agent, next session:** read back the IRS 5 Q18 and IRS 2 Q19 panels after the ai-worker pass.

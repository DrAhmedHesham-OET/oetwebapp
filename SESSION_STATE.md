# SESSION STATE

Session: reading-corrections-apply-2026-10-26
Goal: Owner approved (26 Oct 2026) the high-confidence key corrections (8) and the 62 accepted alternatives; IRS 5 C18/C21/C22 and IRS 2 Q19 are held for the tutor. Apply them to production through the admin API (published papers are immutable: unpublish -> upsert -> publish), re-mark the affected attempts through the governed re-mark jobs, then verify.
Mode: execute
Updated: 2026-10-26T14:45:00Z
Branch: main
HEAD: 540f24070

<!--
The current run's working memory. It is layer 2 of three:
  1. AGENTS.md / .github/instructions/**  permanent rules
  2. SESSION_STATE.md + TASKS.json         this run        <- you are here
  3. VERIFICATION.md / git / Actions runs  objective truth

Rules
- Header keys are required, and `Mode` must be plan | execute | verify | blocked | done.
- The seven H2 sections below are required and the order is load-bearing
  (`pnpm run ax:check` enforces it).
- Never tick a gate without evidence. A `PASS` row needs a run id, a workflow
  file, or `local:<command>`. Record real runs with `pnpm run ax:record`.
- Keep it short. It is working memory, not a history file.
- Two sessions writing this at once? Take the newer `Updated:` block wholesale —
  do not hand-merge. The durable, merge-safe ledger is PROGRESS.md.
-->

## Objective

Owner brief of 25 Oct 2026: verify all 672 questions of Atlas 11-26 (E2Language I-V, OET Online 1-6, IRS 1-5) against passage, question wording and printed key; fix or flag wrong keys; keep Computer-Based keys, grading, results, reasoning and the downloadable Jahshan Materials identical; report per exam. Corrections need owner approval before production is touched.

## Acceptance criteria

- [x] AC-1 Mapping Atlas 11-26 to the 16 exams confirmed from production provenance (not by number alone).
- [x] AC-2 Printed keys extracted for all 16 exams from the Jahshan collection (E2 I Part B/C is an image, read directly) and compared with production for all 672 questions.
- [x] AC-3 Every Part B and Part C question (352) re-solved blind from the passage; 61 disputed items adjudicated against the passage; 33 left for a tutor.
- [x] AC-4 14 production keys proven wrong, 62 missing accepted alternatives, 41 printed-key page corrections, listed in CSVs for approval.
- [x] AC-5 Historical impact measured read-only (9 attempts, +14/-3 marks); governed re-mark path identified.
- [x] AC-6 The 7 "missing" PDFs located as readable images inside files already in Materials; OCR scope (31 pages) stated, not run.
- [ ] AC-7 Owner approval, production corrections, Materials sync, re-mark, final Part A/B/C/Full QA (blocked on approval).

## Decisions (do not revisit)

- D-1 A production key is proposed for change only when the passage proves it wrong; publisher key + database agreeing against a second reading is retained and logged (owner: never change an answer because a second AI disagrees).
- D-2 Nothing was written to production: no key, variant, panel, attempt or Materials file.
- D-3 Materials fix = replace the corrected key pages inside the single shared collection file in place (Listening precedent), original asset kept; needs owner approval and a PDF page-splice step.
- D-4 Re-mark jobs must be requested BEFORE the key edit (the governed job checks the original snapshot against the live key).

## Touched files

| Path | Change |
| --- | --- |
| docs/READING-ACCURACY-AUDIT-2026-10-26.md | new: the consolidated final report |
| docs/reading-reports/reading-answer-key-audit-2026-10-26.csv | new: 672-row master sheet |
| docs/reading-reports/reading-key-corrections-for-approval-2026-10-26.csv | new: 14 proposed key corrections with historical effect |
| docs/reading-reports/reading-part-a-accepted-variants-2026-10-26.csv | new: 62 additive accepted alternatives |
| docs/reading-reports/reading-tutor-packet-2026-10-26.csv | new: 33 items for a tutor |
| docs/reading-reports/reading-materials-key-page-corrections-2026-10-26.csv | new: 41 printed-key corrections with collection page numbers |
| SESSION_STATE.md, TASKS.json, PROGRESS.md | ledger |

## Verification gates

| Gate | Command / workflow | Evidence | Result |
| --- | --- | --- | --- |
| ship-gate | pnpm run ship:gate | local:ship:gate | PASS |

## Blockers

- Owner approval for the 14 key corrections, 62 alternatives, the Materials method, OCR cap and tutor packet.
- 11 Part A answers rest on image/vector passages not machine-readable (OET Online 1 Part A Text A and three others).
- IRS 5 C21/C22 would lower 3 marks on 3 attempts; needs explicit approval.

## Next action

000. DONE 27 Oct: Nova 12 Q8 / 13 Q12 / 16 Q11 applied from the passage (run 40399996232); 66 Atlas 16-18 Part B/C panels written from the original pages and saved (workflow reading-reviewed-panels, run 40401953712; 65 with override, quotations cross-checked against Tesseract run 40401571810); Atlas 26 Q20 panel (run 40403350126). Production 3,089 validated, 221 held. Nothing open from the owner's list; held panels outside it are in docs/READING-FINAL-PASS-FAIL-2026-10-26.md section 4.

00. DONE 26 Oct (later): independent tutor workbook merged (docs/READING-TUTOR-REVIEW-2026-10-26.md), 23 Nova keys applied (run 40340134036), final report docs/READING-FINAL-PASS-FAIL-2026-10-26.md. Owner approved and I applied IRS 5 Q18 + IRS 2 Q19 (run 40348314144; key pages rebuilt run 40349031435); Q21, Q22, Atlas 19 C7 held for the tutor. Tutor round done 26 Oct (owner is the tutor): 9 key decisions applied, 28 kept, key pages rebuilt (asset b3c19d8b). Next: read back the 8 regenerated panels after the ai-worker pass; Nova 12 Q8 / 13 Q12 / 16 Q11 need the printed key; read back the 23 Nova panels after the ai-worker pass; Nova 12 Q8, 13 Q12, 16 Q11 need the printed key.

0. DONE: corrected Jahshan collection swapped into Materials (asset 7525b77b…, original kept). Watch the reasoning panels regenerate (Validated 3,014 of ~3,300). Next: owner downloads the file once; tutor packet (33), held IRS 5 C18/C21/C22 + IRS 2 Q19 (and 18 A10, 20 A8), OCR cap, Nova keys; rebuild the key pages after tutor rulings.

1. Owner: answer the seven approval points at the end of `docs/READING-ACCURACY-AUDIT-2026-10-26.md`.
2. On approval: request re-mark jobs (original snapshots), apply keys and variants in the admin editor, rewrite the 14 panels, run the Materials key-page sync with a preview first, then the Part A/B/C/Full production checks.

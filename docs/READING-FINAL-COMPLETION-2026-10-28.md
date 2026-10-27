# Reading final completion report (27-28 Oct 2026)

Answer to the owner's "Final Reading Message" of 27 Oct 2026. Figures were read from production on 28 Oct 2026 (admin coverage report, `reading-held-dump`
run of that day) or come from the GitHub Actions runs named below. **Nothing here was tested by CI** (owner directive 2026-10-06); the production checks
below are one-off manual dispatches. Companions: `docs/reading-reports/reading-key-decisions-for-approval-2026-10-28.csv` (key proposals),
`docs/reading-reports/reading-held-final-2026-10-28.csv` (every question still held, with the reason and what it needs).

## 0. Verdict: NOT 100% complete

**3,217 of 3,310 candidate-visible Reading questions now have a validated Source Evidence & Reasoning panel (was 3,089); 93 are still held.** None of the 93
can be closed without a decision or a source document only the owner holds (section 7). No answer key was changed this round, no candidate mark moved.

## 1. Source Evidence & Reasoning, before and after

| Measure | 27 Oct start | 28 Oct end |
| --- | --- | --- |
| Candidate-visible published questions (79 papers) | 3,310 | 3,310 |
| Validated panels | 3,089 | **3,217** |
| Held | 221 | **93** |
| Missing (no row at all) | 0 | 0 |

**The "42 questions without panels" are one paper: Reading Sample 1** (published but `CandidateVisible = false`, so it appears in the 3,352 published
questions but in no candidate surface). The coverage report and the ai-worker only cover candidate-visible papers. If that paper is ever shown to
candidates the worker writes its panels on its next pass; nothing was generated for a paper nobody can open.

**How the 128 new panels were made (no paid chat API, no full-catalogue run):**
- 56 reviewed panels written from the held drafts after reading each against its passage (the key stays: decision D-1). Typed answers the passage implies
  rather than states (a sum, a conversion, a unit) were saved with that one check named and overridden; every quotation check ran for real. Runs
  `40564547982`, `40588037351`, `40588329043`.
- 72 written by the ai-worker on the Claude Max pool after the passage text of their part was recovered (below).

## 2. Missing passages, recovered from the originals

The platform's page reader only OCRs pages that have no text layer, so passages, tables and flow charts that are page images inside typed PDFs were never
read. New admin route `PUT /v1/admin/reading/reasoning/papers/{paperId}/source/{part}` stores text read from page images **after** the text already held
(never replacing it, audited), and `POST .../source/{part}/ocr` reads named pages with the platform's own Mistral OCR (`mistral-ocr-latest`, one
usage record per call, a stored reading of identical bytes is reused). Workflow `reading-source-supplements` drives both; the recovered text is never committed.

- **Mistral OCR is the stored reading** (owner order, 28 Oct). Tesseract (free, on the runner) read the same pages as a cross-check. On 47 of the 56 pages compared both
  readings agreed on 97-100% of words; they disagreed on 9 pages where a figure or flow chart sat inside the page. Where Tesseract read real words Mistral
  left out (flow charts), that page's Tesseract text follows Mistral's under its own heading; where it read only noise (chart axes) it was not added.
- **Accuracy findings** (so neither reader is trusted blindly): Tesseract drops hyphens in table ranges ("1-3 years" read as "13 years") and reads "50" as
  "5O"; Mistral read both correctly but has its own slips ("Loxapine" read as "Lozapine") and treats embedded figures as pictures. Against the PDFs' own
  text layer Tesseract matched 98.8% of words and 95% of numbers.
- **Atlas 18 Part A flow chart** was too faint for either reader (6-7 words); it was transcribed by the reviewer from the original collection page 370 and
  stored under a heading that says so.
- **Parts read:** 22 parts on the first pass, 7 parts page-by-page on the second (Anna Hartford 1-3, Atlas 02, 18, 19). About 186 pages in total;
  **estimated Mistral cost about USD 0.19** (the platform's USD 0.001 per page meter; the platform records the real usage rows).

**The 65 Atlas 16-18 panels saved with the quotation check overridden (27 Oct) are restored to normal verification.** After their passage text was stored
from the Mistral reading, all 66 Part B and C panels of Atlas 16, 17 and 18 were saved again with `strict=yes` (nothing may be overridden) and **all 66
passed the server's own quotation check** (run `40570813492`). The one that had differed by a character ("50" read as "5O" by Tesseract) now matches the
Mistral reading. No override remains on those panels.

## 3. Answer keys

- **All previously approved corrections are still applied:** the six manifests (Atlas keys 26 Oct, Nova 23 keys, IRS 5/2, tutor rounds 1 and 2, the last three
  Nova keys) were re-checked read-only: `todo=0`, `bad=0`, 0 validation errors on every paper.
- **No key was changed this round and no historical mark was changed or reduced.** Earlier re-marks stand as recorded in `READING-FINAL-PASS-FAIL-2026-10-26.md`
  (four rounds: +12, +12, +5, then the tutor round, net +1; each with requested/approved/completed audit events).
- **New findings for your decision** (never applied; section 7): 16 questions where the passage supports another option than the stored key, 3 typed keys with a
  typo, 1 stem/key question, and 9 questions whose stored stem or options were damaged at import. Full list with evidence in the two CSVs.

## 4. Materials and website consistency

| Surface | Result |
| --- | --- |
| Computer-based exam, grading database, candidate results | **PASS** for every question that has a panel: the same stored keys feed all three (learner check below). |
| Downloadable key pages (Jahshan collection, Atlas 11-26) | **In sync by construction:** no Atlas 11-26 key changed since the last rebuild (26 Oct, asset `b3c19d8b...`); a preview rebuild from production keys (run `40572702818`) completes cleanly. Not re-applied because nothing differs. |
| Nova | No Materials key file exists; nothing to synchronise. |
| E2Language, OET Online, IRS keys | Unchanged; verified by the six manifest checks above. |

## 5. Production candidate checks (learner QA account, run `40572516772`)

For Atlas 16 and Atlas 17 the QA learner answered a third correctly, a third wrongly and left a third blank in **Part A only, Part B only and Part C only**,
submitted and read the review. **All 66 checks passed:** scope (`A_ONLY`/`B_ONLY`/`C_ONLY`), question counts (20/6/16), no question or question paper of a part
that was not attempted, Correct / Incorrect / Unanswered exactly as answered (unanswered never shown as incorrect), the approved answer shown beside the
learner's, Source Evidence & Reasoning present for every question, and no key-only placeholder text anywhere.
Full-exam runs (run `40571307012`, Atlas 16 and 17): scope `FULL`, 42 of 42 questions, question papers of A, B and C returned, a panel for all 42 questions,
and Part A graded correctly inside the exam; Part B and C answers were not saved in that run (my script answered before locking Part A) and the QA learner
then had no Reading credits left (HTTP 402), so **Part B/C grading inside a full exam was not re-exercised**. It uses the same grader as the part runs.
**Mobile and desktop presentation were not verified** (owner QA). Historical attempts: nothing changed this round.

## 6. Cost control

No paid chat or grading API was called. The only paid calls were Mistral OCR for the 29 part readings above (22 + 7, some parts twice) (estimate in section 2). Panel generation used the existing
Claude Max pool only for questions whose passage was newly recovered; nothing already validated was regenerated and no catalogue-wide run was started.

## 7. What still needs you (one list)

**A. Approve or reject these key changes** (exact question, stored key, proposed key and passage evidence: `reading-key-decisions-for-approval-2026-10-28.csv`).
A change is applied only on your yes, with the governed re-mark of anyone who answered it.
Anna Hartford 1 Part C Q8 (B to C); Kaplan Part C Q22 (C to B); Nova 4 Part C Q15 (B to C) and Q16 (C to B, the pair looks swapped); Nova 7 Part C Q22 (C to B);
Nova 16 Part C Q22 (A to C); VDRE 2 Part B Q2 (B to A); VDRE 9 Part C Q12 (A to D) and Q14 (B to D); VDRE 11 Part C Q13 (C to B); VDRE 12 Part C Q15 (A to D);
VDRE 13 Part C Q15 (B to D); VDRE 17 Part C Q10 (D to C); VDRE 23 Part C Q10 (A to D) and Q17 (D to B); VDRE 24 Part C Q7 (A to C).
**Yes or no, and which.**

**B. Typed-key typos (3) and one stem:** Nova 5 Part A Q15 key "11 mmols/lL" (passage: 11.1 mmol/L); VDRE 22 Part A Q12 key "Spelian zone" (passage:
Spigelian zone); VDRE 5 Part A Q11 key "BCCA Consumption" (BCAA). **Nova 5 Part C Q8:** the stem as printed has no "not" and the passage supports A, while the key D
fits only "does NOT involve": confirm which is intended.

**C. Restore damaged question text** (9): options or stems cut or swallowed at import (Nova 1 B5 and C21, Nova 8 B5, VDRE 2 C16, 5 B5, 8 C7, 11 B6, 16 C13, 20 C8). The
original wording is in the CSV. Fixing it republishes those papers (unpublish, edit, publish) and rewrites their panels: **yes or no.**

**D. Source documents the platform does not hold** (12 questions with no answer anywhere in the part PDF or its page images, 47 more whose passage is not in it):
the original of the part named, in `reading-held-final-2026-10-28.csv`. The ones that matter most: **Anna Hartford 3 Part A page 3** (the NSW immunisation
schedule table is a blank page in the platform PDF), **Anna Hartford 2 Part A** (Texts A-D booklet), **Atlas 19 Part A Q13 and Q20** (the sentences about lifelong
treatment and dose adjustment are not on the original OET Online pages 385-391 either: the key may need a source), and the Very Difficult Reading Exams parts
listed there. Across the catalogue 19 VDRE questions have no stem text at all ("Question 17"; Part A of VDRE 1, 9, 13, 14, 17, 21 and Part C of VDRE 9 and 14); 4 of them are among the held.

## 8. Final PASS / FAIL

| Component | Result |
| --- | --- |
| Source Evidence & Reasoning, candidate-visible catalogue | **FAIL (93 of 3,310 still held)**; 3,217 validated |
| Overrides on the 66 Atlas 16-18 panels | **PASS** (0 overrides left; strict re-save) |
| Passage recovery from original pages | **PASS** for everything the platform holds; **FAIL** where the document is missing (section 7D) |
| Previously approved keys still applied | **PASS** (six manifests, 0 drift) |
| New key conflicts | **OPEN** (16 proposals await your decision; none applied) |
| Downloadable Materials = website keys | **PASS** (no key changed since the last rebuild) |
| Part A / B / C learner journey (Atlas 16, 17) | **PASS** |
| Full exam journey | **PASS** for scope, counts, assets, panels; B/C answer grading in a full exam **not re-exercised** |
| Historical attempts and re-marking | **PASS** (unchanged; no mark reduced this round) |
| Mobile and desktop presentation | **Not verified** (owner QA) |
| Hidden paper Reading Sample 1 (42 questions) | Out of scope until it is made candidate-visible |

## 9. Owner approval of 28 Oct 2026: applied

On the owner's "Approve all" the 16 key changes, the 3 typed-key fixes and the question-text repairs were applied through the existing governed paths
(plan first: 0 drift, 0 validation errors). Manifests: `scripts/reading/approved-corrections-owner-2026-10-28.json` (stores every old key) and
`scripts/reading/question-text-repairs-2026-10-28.json` (stores every old stem and option list). Both are reversible from those files.

| Item | Result |
| --- | --- |
| 16 key changes | **Applied and read back** (run `40590853465`): Anna Hartford 1 C8 B to C; Kaplan C22 C to B; Nova 4 C15 B to C and C16 C to B; Nova 7 C22 C to B; Nova 16 C22 A to C; VDRE 2 B2 B to A; VDRE 9 C12 A to D and C14 B to D; VDRE 11 C13 C to B; VDRE 12 C15 A to D; VDRE 13 C15 B to D; VDRE 17 C10 D to C; VDRE 23 C10 A to D and C17 D to B; VDRE 24 C7 A to C. |
| 3 typed keys | **Applied**: Nova 5 A15 "11.1 mmol/L" (accepted "11.1mmol/L"); VDRE 22 A12 "Spigelian zone" (old form still accepted); VDRE 5 A11 "BCAA consumption" (old form still accepted). |
| Historical marks | Only 7 recorded answers were affected (the other 12 corrected questions had never been answered). 7 governed re-mark jobs, each with requested / approved / completed audit events: **4 candidates gained a mark and 3 lost a mark, net +1** (Nova 4 C15: one gain, a Part C practice 5 to 6 of 16; Kaplan C22: two gains and two losses, the two full-test attempts moving 27 to 28 raw, scaled 315 to 327, and 17 to 16 raw, scaled 198 to 187, and the two Part C practices 7 to 8 and 10 to 9 of 16; Anna Hartford 1 C8: one gain 1 to 2 and one loss 5 to 4 of 16, both Part C practices). The variant re-mark found nothing further. |
| 8 question-text repairs | **Applied and read back** (run `40591081485`): Nova 1 Part B Q5 and Part C Q21, Nova 8 Part B Q5, VDRE 2 Part C Q16, VDRE 5 Part B Q5, VDRE 11 Part B Q6, VDRE 16 Part C Q13, VDRE 20 Part C Q2 restored to the wording printed in the part PDF; keys unchanged, so no mark could change. The ninth item on the sheet, VDRE 8 Part C Q7, is not damaged: option B really reads "White membrane" in the original, so nothing was repaired. |
| Not applied | **Nova 5 Part C Q8** (the stem has no "not": either add "not" to the stem and keep D, or change the key to A). The approval did not say which, and both change what a candidate sees; it needs one word from the owner. |

The questions whose key or text changed have a new fingerprint, so their old panels stop being served and the ai-worker writes new ones on its next pass
(Claude Max pool, no paid API). Until then those questions show no panel, which is the honest state for a changed key.

Do not read this as "Reading is 100%": 93 questions remain unresolved for the reasons above.

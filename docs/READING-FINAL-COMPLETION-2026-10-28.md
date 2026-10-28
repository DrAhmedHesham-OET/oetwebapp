# Reading final completion report (27-28 Oct 2026)

Answer to the owner's "Final Reading Message" of 27 Oct 2026. Figures were read from production on 28 Oct 2026 (admin coverage report, `reading-held-dump`
run of that day, final snapshot after the approved changes) or come from the GitHub Actions runs named below. **Nothing here was tested by CI** (owner directive 2026-10-06); the production checks
below are one-off manual dispatches. Companions: `docs/reading-reports/reading-key-decisions-for-approval-2026-10-28.csv` (key proposals),
`docs/reading-reports/reading-held-final-2026-10-28.csv` (every question still held, with the reason and what it needs).

## 0. Verdict: NOT 100% complete

**3,244 of 3,310 candidate-visible Reading questions now have a validated Source Evidence & Reasoning panel (was 3,089 on 27 Oct); 66 are still held.** The owner
approved the 16 key changes, 3 typed-key fixes and the question-text repairs on 28 Oct; they are applied and read back (section 9). What remains cannot be closed
without a source document the platform does not hold, or an owner decision on a disputed item (section 7).

## 1. Source Evidence & Reasoning, before and after

| Measure | 27 Oct start | 28 Oct end |
| --- | --- | --- |
| Candidate-visible published questions (79 papers) | 3,310 | 3,310 |
| Validated panels | 3,089 | **3,244** |
| Held | 221 | **66** |
| Missing (no row at all) | 0 | 0 |

**The "42 questions without panels" are one paper: Reading Sample 1** (published but `CandidateVisible = false`, so it appears in the 3,352 published
questions but in no candidate surface). The coverage report and the ai-worker only cover candidate-visible papers. If that paper is ever shown to
candidates the worker writes its panels on its next pass; nothing was generated for a paper nobody can open.

**How the 154 new panels were made (no paid chat API, no full-catalogue run):**
- 58 reviewed panels written from the held drafts after reading each against its passage (the key stays: decision D-1). Typed answers the passage implies
  rather than states (a sum, a conversion, a unit) were saved with that one check named and overridden; every quotation check ran for real. Runs
  `40564547982`, `40588037351`, `40588329043`.
- 96 written by the ai-worker on the Claude Max pool: after the passage text of their part was recovered (below), and again for the 25 questions whose key or text
  was corrected on 28 Oct (section 9).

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
- **Keys changed this round only on the owner's approval of 28 Oct (section 9).** Earlier re-marks stand as recorded in `READING-FINAL-PASS-FAIL-2026-10-26.md`
  (four rounds: +12, +12, +5, then the tutor round, net +1; each with requested/approved/completed audit events).
- **Findings** (all now decided and applied except one, section 9): 16 questions where the passage supported another option than the stored key, 3 typed keys with a
  typo, 1 stem/key question, and 9 questions whose stored stem or options were damaged at import. Evidence in `reading-key-decisions-for-approval-2026-10-28.csv`.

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

**A. Nova 5 Part C Q8: decided and applied (28 Oct 2026).** The owner chose to add NOT to the stem and keep D; see section 9.

**B. Source documents the platform does not hold (59 questions), listed with question numbers in `reading-held-final-2026-10-28.csv`:** 12 questions have no answer
anywhere in the part PDF or its page images and 47 more rely on a passage, table or figure the PDF does not show. The ones that matter most:
**Anna Hartford 3 Part A page 3** (the NSW immunisation schedule table is a blank page in the platform PDF; Q10 still needs it), **Anna Hartford 2 Part A** (the Texts A-D
booklet), **Atlas 19 Part A Q13 and Q20** (the sentences about lifelong treatment and dose adjustment are not on the original OET Online pages 385-391 either: the key
may need a source), and the Very Difficult Reading Exams parts listed there. Four VDRE questions (Part A of VDRE 1 Q15 and VDRE 17 Q16, 17, 20) have no stem at all
("Question 17"); across the catalogue 19 VDRE questions have a placeholder stem.

**C. Three arguable items kept held** because a second reading disagrees and the passage does not settle it: Anna Hartford 2 Part B Q6 (flow chart), VDRE 25 Part B Q6
(gentamicin table image), VDRE 8 Part C Q7 (option B reads "White membrane" in the original; the passage says the clear membrane).

## 8. Final PASS / FAIL

| Component | Result |
| --- | --- |
| Source Evidence & Reasoning, candidate-visible catalogue | **FAIL (66 of 3,310 still held)**; 3,244 validated |
| Overrides on the 66 Atlas 16-18 panels | **PASS** (0 overrides left; strict re-save) |
| Passage recovery from original pages | **PASS** for everything the platform holds; **FAIL** where the document is missing (section 7B) |
| Previously approved keys still applied | **PASS** (six manifests, 0 drift) |
| New key conflicts | **PASS: all 16 approved and applied**, read back; 3 typed keys fixed; Nova 5 Part C Q8 decided (NOT added to the stem, key D kept) |
| Damaged question text | **PASS** (8 repaired and read back; 1 item needed no repair) |
| Downloadable Materials = website keys | **PASS for Atlas 11-26** (no Atlas 11-26 key changed in 28 Oct); the Nova / VDRE / Anna Hartford keys changed on 28 Oct have no Materials key file |
| Part A / B / C learner journey (Atlas 16, 17) | **PASS** (run before the 28 Oct changes). A re-check of Nova 5 Part C after its stem change could not start: the QA learner account answered HTTP 402 `no_reading_tests` (no Reading credit left), so that paper is **not re-checked as a learner** |
| Full exam journey | **PASS** for scope, counts, assets, panels; B/C answer grading in a full exam **not re-exercised** |
| Historical attempts and re-marking | **PASS**: 7 governed re-marks on 28 Oct, 4 gains and 3 losses (net +1), all audited |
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
| Nova 5 Part C Q8 | **Applied on the owner's decision** (runs `40630421206` for the stem, `40630699695` for the panel): the stem now reads "Which of the following does the Human Connectome Project NOT involve?" and the key D (Assessing researchers) is unchanged, so no mark could change. The paper was briefly unpublished between the first apply attempt (`40630019941`, stopped by the publish gate: the question needs its supporting source sentence) and the second (`40630239411` stopped on the same validation error, then `40630421206` saved the sentence and republished); it is published again and its panel passed the normal quotation check without any override. |

The 27 questions whose key or text changed had their old panels withdrawn and the ai-worker wrote new ones (Claude Max pool, no paid API): 25 validated on its own, VDRE 9 Part C Q14 (unreadable reply)
was written by hand against the new key D, and VDRE 20 Part C Q8 (key C kept) was re-saved from its draft. Nothing is pending (Nova 5 Part C Q8 was written by hand after the NOT stem, strict verification).

Do not read this as "Reading is 100%": 66 questions remain unresolved for the reasons above.

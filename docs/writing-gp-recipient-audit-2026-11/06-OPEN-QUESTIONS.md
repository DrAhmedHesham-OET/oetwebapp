# 06 - Open Questions for Dr Hesham (Exceptions Register)

Only genuine source, task or clinical ambiguities, each with the recommended decision. No question blocks the release: every letter
follows its current source, and each row says what the live letter does today.

## A. Decided by the owner (4 Nov 2026), applied

| # | Decision | Applied in |
|---|---|---|
| D1 | For a reader who knows the patient, unchanged long-term medicines, smoking/alcohol and "no known allergies" are left out unless new, changed, needed for the request or safety, or asked for by the task | Rule 42, rules doc 3A, all letters |
| D2 | The body stays 180-200 words, reached with relevant detail, never with known history | All letters |
| D3 | A discharge or update to a named GP, the referring doctor and the patient's own specialist all count as knowing the patient | `WritingReaderKnowledge` |
| D4 | Admin access through the owner's own signed-in session | Used for the validate, import, approve and source-fix calls only |
| D5 | Candidate grading: leaving out what a known reader holds is never an omission; R4 carries the same guard; no band changed | Firewall item 28, R4 guard (commit `3c1ac2d55`) |
| D6 | Repair the 4 Medicine/Nursing defects and the smaller omissions | 8 letters live (report 05) |
| D7 | A care home already holds its resident's unchanged history, except drug allergies when the letter is about medicines | Rule 42 and the generator step |
| D8 | Apply the recommended source fixes | Report 05 lists the 9 applied; the source PDFs followed under D9 |
| D9 | Correct the candidate-facing PDFs to match the corrected source | Done 4-5 Nov 2026; report 05 lists the tasks. The before/after list holds case-note wording, so it stays outside the repository |
| D10 | The owner reviews the clinical points in section B; the letters stay as they are | Section B |
| D11 | Every recommendation in section C is accepted | Letters unchanged; the WR-0211 title is corrected to Dr, the only further edit |
| D12 | Regrade the paper letters affected by the second-read defect once the fix is live | Done 4 Nov 2026: 12 letters (results in section D) |
| D13 | Calibrate before any band or label change | A separate study (section D) |
| D14 | Finalize and publish every result held for tutor review; do not wait for tutors | Section D |
| D15 | Mark a paper letter on the second read when that read finished the page, and regrade the 12 letters again on it | Done 4 Nov 2026 (results in section D). Admin switch: Settings > All backend tunables, `writing.paper_mark_on_second_read` |
| D16 | Tell the affected candidates, with no further approval from the owner | Done by an automatic notice: 12 notices to 5 learners (section D) |

## B. With the owner: clinical sign-off (the letters follow the source; decision D10)

| # | Task | Issue | Recommended decision |
|---|---|---|---|
| B1 | Pharmacy WR-0049 Roger Stanton | The notes recommend celecoxib (itself an NSAID) while suspecting a gastric bleed caused by an NSAID, and handle a suspected perforated ulcer with routine tests. | Clinical review of the scenario; change the case notes first if it changes. |
| B2 | Pharmacy WR-0039 Bruce Smith | Probenecid also slows the renal clearance of cefaclor, so the antibiotic switch may not fix the raised antibiotic level the notes suspect. | Clinical review; the letter keeps the notes' recommendation. |
| B3 | Pharmacy WR-0225 Robert Anderson | The source PDF gives aspirin four times daily before admission (unusual; the letter states the change to once daily). The letter rewords note 31's unclear clotting phrase as a bleeding risk. | Confirm the aspirin frequency is intended; approve that wording. |
| B4 | Nursing WR-0020 Kathleen Callis | The source PDF describes ceftriaxone as an oral antibiotic. It is not an oral drug, and the child has a recorded penicillin allergy. | Correct the source wording, then re-check the letter. |
| B5 | Medicine WR-0006 Yanlin Ma | The source PDF gives the clonidine strength in mg (clonidine is normally in micrograms) and amlodipine twice daily; whether one combination analgesic continues after discharge alongside the other analgesics is not recorded. | Clinical review; the letter copies the notes and adds no warning. |
| B6 | Pharmacy WR-0219 Threadworms | The source says Combantrin-1 is not for children under two, yet gives doses for ages 1-5 and below one. | Confirm which is right; the letter gives no dose table and says not for under two. |
| B7 | Podiatry George Wilson; Linda Chen | No medicines are recorded in the notes or the PDF (twelve years of diabetes; after an angioplasty). | Accept, or add a list to the source; nothing was invented. |
| B8 | Physiotherapy WR-0118 Sophie Bennett | The source PDF describes the patient both as walking with a limp and as not able to bear weight; whether two medicines continue is not recorded. | Correct the source; the letter states neither walking claim and only the recorded change. |

## C. Source and task wording (recommendations accepted, decision D11)

| # | Task | Issue | Recommended decision |
|---|---|---|---|
| C1 | All corrected tasks | The candidate-facing stimulus PDFs carried the old wording. Corrected under D9. | Done. |
| C2 | Pharmacy WR-0056 Ellington | Re-catalogued as a discharge letter. Candidates who choose by letter type now find it under discharge. | Confirm. |
| C3 | Nursing WR-0211, WR-0077 | The recipient's relationship is not stated, so the live reader check says "unclear". WR-0211's task has a typing error in the recipient's title. | Treat both as a doctor new to the patient (both letters already fit). The title is corrected to Dr; the task stays published and its Model Answer stays Ready. |
| C4 | Nursing WR-0077 Julia Montoa | The first name appears in the production title, not in the stored notes, and the scanned PDF could not be read by the audit. | Confirm from the PDF. (The names for WR-0075 and WR-0044 are confirmed by their PDFs.) |
| C5 | Occupational Therapy Thomas Nguyen | The letter and task are dated 29 Aug 2026, the planned transfer date; the last clinical note is 28 Aug. | Keep 29 Aug. |
| C6 | Pharmacy WR-0033 Rollinson | The source gives the LDL value with no unit (a unit is written only after triglycerides). The letter stays unitless. | Accept; grading should accept the value with the unit too. |
| C7 | Pharmacy WR-0219 | The sign-off uses the writer's name and role because the task names the writer. The validator accepted it. | Confirm this as the house form when a task names the writer. |
| C8 | Physiotherapy WR-0122 Royale | The task now asks for a work-capacity assessment; the letter asks for that review and for light duties to continue. | Confirm the wording. |
| C9 | Smaller points, each kept as written | WR-0058 lifting restriction left out; WR-0220 verapamil described as taken before Drug X; WR-0128 prednisolone dose and tablet strengths repeated from the notes; WR-0233 atorvastatin timing, advice criteria and dalteparin frequency; WR-0040 allergy record gap; WR-0045 nil allergy line left out; WR-0127 no orthopaedic appointment recorded; WR-0095 non-prescription analgesia left out; WR-0038 analgesia review wording; WR-0098 undated 150/95 mmHg kept; WR-0053 smoking history left out; WR-0055 screening date not stated; WR-0204 hypertension not linked to the adrenal finding; OT Hughes reworded an emotional observation (rule 37); Podiatry Patel GP closure; Optometry Shah's service name; Speech Brown's mealtime supervision; WR-0146's consent sentence is short. | Keep as written unless you say otherwise. |

## D. Grading and Paper-Based OCR (report 04)

| # | Issue | Recommended decision |
|---|---|---|
| D1 | The Paper-Based second read stops about halfway on full pages, so 12 of 13 graded paper letters were auto-approved after a failed check; the grader was told the transcript was checked; such a transcript cannot be corrected or regraded. | Fixed in a separate session and regraded twice on the owner's orders (D12, D15); results below. |
| D2 | The /500 is the grader's overall estimate with no calibration evidence, yet candidates see "Confidence: medium"; equal raw totals get different grades. | Decided (D13): a calibration study comes first. No band or label changes until there is evidence. |
| D3 | 230 graded letters were flagged and held for a tutor (214 still belonging to a live account, across 71 learners): the result page showed them, Dashboard, Progress and Readiness left them out, and no tutor review was ever completed. | Decided (D14) and applied: all 230 are final and count everywhere, and later flagged letters never wait. No score changed and **no person or agent re-marked them**. Of the 214, 17 are at 350 or above and none at 400 or above; the 21 the secondary reviewer could not resolve are all below 350. The reasons stay on the closed assignments. The one open tutor row whose grade was not flagged is left open. |
| D4 | The 12 regraded paper letters belong to 5 learners and were told nothing after run 1. | Decided (D16) and done: each candidate now gets one notice per letter when a regrade lands, with neutral wording that does not say whether the score rose or fell. |
| D5 | Attempt `e0aa2adb` was read at 409 words, over the 400-word ceiling, so it had no grade. The first read had repeated one line 40 times. | Fixed (D15): looped lines are removed before comparing and counting. It now reads 237 words and has a grade of 290. A person's comparison is no longer needed for this. |
| D6 | Attempt `498648b4` is a letter about the WR-0216 patient submitted under WR-0220, a different task. Its low score (80) is what a letter for the wrong patient earns. | No change. The scoring is correct on what was submitted. |

### Regrade results, run 2 (decision D15, 4 Nov 2026)

Run after the second-read change went live (commit `5a5e59058`), with the same `Read again and regrade` action. This is the current state of the
12 letters. The transcript changed on all 12 (`transcriptChanged: true`), as expected. Scores are out of 500.

| Attempt | Before any regrade | After run 1 | After run 2 | Raw run 1 | Raw run 2 | Drift run 2 |
|---|---|---|---|---|---|---|
| `f53fabd6` | 200 | 210 | 230 | 15 | 16 | 18.5 |
| `64043f15` | 230 | 310 | 350 | 23 | 29 | 26.8 |
| `6b801efc` | 300 | 340 | 330 | 28 | 27 | 3.7 |
| `498648b4` | 50 | 90 | 80 | 7 | 6 | 50 |
| `6f7874cb` | 250 | 270 | 300 | 19 | 22 | 20.5 |
| `ee99cabd` | 180 | 250 | 320 | 19 | 24 | 22.8 |
| `7ad45497` | 170 | 220 | 290 | 15 | 23 | 18.3 |
| `e0aa2adb` | no grade | no grade | 290 | - | 20 | 47.8 |
| `8f158dad` | 290 | 340 | 350 | 27 | 29 | 10.4 |
| `b9b149bc` | 160 | 220 | 230 | 15 | 16 | 21.3 |
| `76413232` | 300 | 350 | 330 | 27 | 24 | 12.2 |
| `2f5d02cf` | 290 | 290 | 300 | 23 | 25 | 13.6 |

**Why the second read:** the first read misread clinical terms that the case notes settle. In a sample of 4 letters, 12 disputed readings were
compared with the case notes (names, doses, medicines, numbers) and the second read was right on all 12.
The second read keeps the candidate's own misspellings. A count of case-note terms across the letters was about equal, so this rests on the
disputed terms. **No person compared the photographs.**

**What was checked (read-only on production):**

- 12 `writing.paper.reread_regraded` audit rows; none waiting and no error code; all 12 graded.
- 22 of 23 pages are marked on the second read. The exception is `498648b4` page 1: its second read ran away (2,090 characters against 1,238)
  and was flagged incomplete, so that page stays on the first read.
- 11 of the letters had no new credit row. `e0aa2adb` was charged 2 Writing credits once, its normal first-grade charge, because it had never been graded.
- Notices: 12 events to 5 learners, 12 inbox items, 12 emails sent with none failed or bounced. Push was suppressed on all 12.

**What the numbers mean:**

- Between run 1 and run 2, 8 of the 11 previously graded letters rose and 3 fell, with a mean change of +20. Against the original grades, all 11 are higher, with a mean of +63.
- `64043f15` and `8f158dad` now sit on 350. `76413232` fell from 350 back to 330, and `6b801efc` from 340 to 330.
- `64043f15` rose 80 in run 1 on an unchanged transcript, and `ee99cabd` and `7ad45497` each rose 70 in run 2. This data cannot separate the better transcript from normal
  differences between grading runs. It is direct evidence for the calibration study (D13), and it is why no score here should be read as exact.
- Nobody re-marked these letters. Not tested by a person - owner QA.

### Regrade results, run 1 (decision D12, 4 Nov 2026; superseded by run 2)

Run with the new `Read again and regrade` admin action (commit `1095d50f7`). `Correct and regrade` was not used because it tells the grader a
person checked the transcript. The first read and the transcript stayed the same on all 12 (`transcriptChanged: false`); the second read and the
grader's note changed. The one letter whose reads had passed (`0f11d9f8`) was not touched by either run. Scores are out of 500, and drift is the percentage
difference between the two reads.

| Attempt | Old score | New score | Old raw | New raw | Old drift | New drift |
|---|---|---|---|---|---|---|
| `f53fabd6` | 200 | 210 | 14 | 15 | 55 | 17.5 |
| `64043f15` | 230 | 310 | 19 | 23 | 26 | 26.4 |
| `6b801efc` | 300 | 340 | 23 | 28 | 0 | 2.8 |
| `498648b4` | 50 | 90 | 3 | 7 | 56.2 | 38 |
| `6f7874cb` | 250 | 270 | 17 | 19 | 62 | 18.6 |
| `ee99cabd` | 180 | 250 | 15 | 19 | 60.3 | 24.7 |
| `7ad45497` | 170 | 220 | 13 | 15 | 44.2 | 22.3 |
| `8f158dad` | 290 | 340 | 22 | 27 | 17.9 | 16.8 |
| `b9b149bc` | 160 | 220 | 12 | 15 | 39.2 | 16.4 |
| `76413232` | 300 | 350 | 21 | 27 | 46.4 | 8.4 |
| `2f5d02cf` | 290 | 290 | 22 | 23 | 58.2 | 14.1 |
| `e0aa2adb` | no grade | no grade | - | - | 53.7 | 52.3 |

**What was checked (read-only on production):** 12 `writing.paper.reread_regraded` audit rows, each holding the previous grades and transcript;
none waiting and no error code; 11 graded and 1 failed as before. No credit reservation, ledger, package or wallet row was created on these
letters' references, so nobody was charged again. All 12 stay auto-approved, so the grader is told nobody checked the transcript.

**What the numbers mean:**

- 10 of the 11 graded letters rose, one stayed the same and none fell; the mean change is +43.
- The words did not change, so the rise comes from the corrected note, normal differences between grading runs, or both. This data cannot separate them.
- The same direction on 10 of 11 points to the note. The size of some changes does not: `64043f15` rose 80 and `8f158dad` rose 50 although their
  reads barely moved. This is evidence for the calibration study (D13).
- `76413232` reached 350 in this run, up from 300. `6b801efc` and `8f158dad` reached 340. Run 2 changed all three.
- Nobody re-marked these letters. Not tested by a person - owner QA.

## E. Follow-ups outside this audit

- Human clinical sign-off of the released letters (report 03).
- Canonical registry row for rule 42 and the rulebook rebuild: `docs/canonical-rules/OET_AI_Rules_Master.jsonl` is pinned by hash and the build script is not run locally, so the rule lives in `WritingRev8HouseStyle` and the rules doc for now.
- Jev review (off by default) has no known-reader item; adding one needs a calibration run.
- Notification campaigns (corrected 5 Nov 2026; the earlier line here said a campaign goes to every consenting account, which was wrong): nothing has ever been sent from this feature. Production had no campaign rows and no consent rows, the admin form could not save, and no step delivers a campaign. The segment, the preview and the form are now fixed. Delivery is still not built, and the admin page says so. Checked on production on 5 Nov 2026, writing nothing: eight preview counts matched a separate read-only SQL count, and malformed or unknown segments were refused. Saving a campaign, approving it and the send path were not run: not tested - owner QA.
- Ship hygiene: `scripts/ship/branch-hygiene.mjs` removed two other sessions' live clean worktrees during this audit. Fixed in commit `db2c11687`: a clean worktree touched in the last 24 hours is left alone and still counts against the cap.

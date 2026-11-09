# Writing Model Answers: final completion report, 8 November 2026

> **Superseded on 9 Nov 2026 by [07-ROUND-4-FINAL-RELEASE-2026-11-09.md](07-ROUND-4-FINAL-RELEASE-2026-11-09.md):** the 11 holds
> below were released under the owner's final release brief; all 223 are served.

For Dr Ahmed Hesham. Covers your order of 8 November 2026 and the controlled handoff of 7 November.
**Status: everything verifiable is corrected and live. 11 Model Answers are held for a source decision only you can make. No owner sign-off has been recorded.**

## 1. Result on production

| Measure | Result |
|---|---|
| Published Writing tasks | 223, every one still published, no task, case note or grade changed |
| Model Answers served to candidates | **212**, each `independently_reviewed`, served SHA-256 = signed SHA-256 (212 of 212) |
| Held (Model Answer hidden, task and results untouched) | **11**, register state `needs_source_review`, each with its exact source issue |
| Letters changed today | 81 (79 live, 2 changed by Stage A and then held) |
| "also" / contractions / American spellings in served answers | **0 / 0 / 0** |
| Body words (platform counter) | 180-200 on all 212; stored count = platform count on all 212 |
| One answer per task, task-to-answer mapping | 223 of 223 (by task id, never by title) |
| Answer-sheet PDFs on result pages | still off (`writing.results_show_answer_sheet` = false); the 15 sheets are not re-enabled |

## 2. Stage A: the 79 editorial rows

Backup first: production snapshot of all 223 (text, hashes, notes, sign-offs) plus full exports of the four Writing tables, and the
nightly database dump of 8 Nov 02:17 UTC. Drift since your 7 Nov snapshot: none. Every `BeforeExact` matched the live letter exactly once.

- **77 applied as written and 1 with changed wording, in 61 letters**, each run through the live gate and editorial check before import,
  then signed and approved.
- **P1-A45 applied with changed wording** (NO-CODE-ebeccf3d): as written it put a request inside the opening, which the gate refuses; the
  opening now carries the one documented request without "also" ("GP to review fatigue if persistent").
- **P1-E09 rejected** (WR-0146): "hypertension" fails the source-fidelity gate because the page prints "Felodipine for high BP". The live
  "felodipine for high blood pressure" stays.

## 3. Independent verification of all 223

16 verifiers (Claude, AI; separate contexts, blind to earlier reviews) opened every page of every source PDF and checked each letter
**sentence by sentence by meaning**: 2,794 statements, 2,776 supported (729 of them in paraphrase), 18 raised and settled. Header, reader
(rule 42), opening and closure (rules 43-44), requests, omissions and language were checked for every task. The task-by-task record is in
the working folder `Writing Model Answers P0 audit 2026-11-07/round3-2026-11-08/Model Answers task-by-task check 2026-11-08.html` (and `.csv`; not in this repository because it holds letter text). Every proposed correction then had a second, separate check against the
page: 27 approved as proposed, 1 approved with a clearer wording (WR-0193), 1 refused because it reversed your decision C5, so the Thomas
Nguyen letter stays dated 29 August. One later spelling change ("towards") went through the live gate only.

**Round 3 corrections, all live (29 letters):**

| Kind | Letters |
|---|---|
| Value the page does not print, removed or restored to the printed form | WR-0067 and WR-0141 (tablet counts), WR-0079 (inferred °F), WR-0081 (impossible Hb g/dL values), WR-0113 (silently changed year), WR-0115 (unreadable "B3" heart rate), WR-0136 (unprinted age), WR-0211 (OCR-damaged dose and count), WR-0206 (lost arrows), WR-0066 and WR-0064 (superscripts), WR-0028 ("recurrent") |
| Source fidelity of meaning | WR-0013 (mixture not linked to the lump), WR-0101 ("for one week" restored), WR-0147 (printed "not really able to assist"), WR-0193 (husband's report, not fact), WR-0219 (printed "not suitable for children under two"), WR-0072 (P2-S01: printed clotrimazole) |
| Duplicated request removed | WR-0052, NO-CODE-8b2aa4a5 |
| Management after the closing request, or a chained sentence | WR-0016, WR-0035, WR-0037, WR-0124, NO-CODE-04d6a1d4, WR-0189 |
| Known-reader retelling (rule 42) | WR-0098 |
| "also" / British spelling | WR-0039 (P1-A48), WR-0081 (P1-A10, P1-E04), WR-0101 (P1-E06), NO-CODE-858a1d48 ("towards") |

Seven pending rows: 4 applied (P1-A10, P1-E04, P1-E06, P1-A48) because their source issues are resolved; **3 wait** (P1-A22, P1-A29,
P1-A30) because WR-0021 and WR-0190 stay held. P2-S01 applied: the page prints "currently clotrimazole (Canesten)".

## 4. The 16 source discrepancies

**Resolved from the original pages (7):** WR-0081, WR-0013, WR-0039, WR-0079, WR-0101, WR-0115 (the DOB "11/20/1945" can only be
month-first, so the page itself fixes 11 October 2012), WR-0232 (BMI calculated from the printed 170 cm and 99 kg, as the task requires).

**Held (9), plus 2 found by the verification (WR-0192, WR-0027). Your decision is needed:**

| Task | Exact unresolved source issue |
|---|---|
| WR-0006 | Page prints "Clonidine 100 mg - 1/2 tablet BD"; the GP must wean it. Which strength? |
| WR-0020 | Page prints "Oral antibiotics commenced (ceftriaxone)"; ceftriaxone has no oral form. Which antibiotic, by which route, continues at home? |
| WR-0106 | Page prints "Discharge on Risperidone 4g nightly by mouth". What is the dose? |
| WR-0226 | Task: "Address the letter to Mr Jasper Bennet"; page 1: patient "Thomas Bennet"; letter goes to the patient. Thomas or Jasper? |
| WR-0230 | Cast appointment printed "03/09/10", before the 27/08/12 injury; the parents need the date. |
| WR-0089 | Discharge list prints "Neurontin 100 mg qh" (hourly); earlier "tds". Which frequency? |
| WR-0190 | Printed discharge 12 Nov vs task "admitted 3 days ago" (8 Nov). Letter dated 12 or 11 November? |
| WR-0214 | Re-typeset damaged scan; "APAP 500mg 4 b.d. max 8" is 2 g per dose. Better original, or drop the regimen? |
| WR-0021 | Degraded OCR page; "DOB 01/09/1940" with "78 years" fits neither date order. Better original, or confirm DOB? |
| WR-0192 | "Ankle Brachial index = 60 / 70" (implausible ratios) and "Nitroglycrin 4mg PND". Confirm values. |
| WR-0027 | "Augmentin Duo Forte, 125mg" (an 875/125 product) and "Metformin 800mg t.d.s."; the nurse monitors adherence. Confirm doses. |

A held answer is hidden from candidates only. To release one after your ruling: import the corrected text, record a sign-off, approve.
The ready texts and steps are in the working folder, `round3-2026-11-08/holds-r3.json`.

## 5. Decisions I made that you may want to sample

- **Kept live although a verifier said hold**, because the letter states only legible, printed text: WR-0120 (two medicine names
  unreadable; the letter says "include"), WR-0131 (task line cut off; recipient as far as legible), WR-0147 (street number "111-1 Wa"
  left out), WR-0114 (diet dates 02/03-02/05 can only be 3-5 February before the 5 February surgery), WR-0002 (prints "to prevent future
  osteoporosis", faithful; your 7 Nov audit closed it as awareness).
- Tablet-count policy (X28): live letters now carry the printed form (WR-0067, WR-0141); WR-0006 waits with its hold.
- WR-0053 and WR-0204 (E01): a general request in the opening and the specific investigation in the closure, which rule 40 allows, so unchanged.
- Minor points the verifiers raised (126) need no change and were left as they are; each is listed per task in the HTML report.

## 6. Grading and records untouched

- Validator self-check on production before and after: **181 of 181** both times, including **Parity 51 of 51** and Accuracy audit 67 of 67.
- Byte-identical before and after (read-only fingerprints): 422 assessment reports (no score or status changed), 532 submissions,
  7,381 case-note lines, 236 tasks. A Model Answer is display-only; graders never read it. Credits and billing were not touched.
- Stored case notes: **not changed.** Three 7 Nov note repairs do not match the page and would need your approval as a separate data
  change with a grading check: WR-0081 line 26 (g/dL written as g/L), WR-0106 line 24 (4g written as 4 mg), WR-0115 line 3 (date order).
  The verifiers also listed 91 smaller note-versus-page differences; none was changed.

## 7. Not done, and why

- **Candidate result page not opened:** it needs a candidate login, which I may not use on production. The page shows a Model Answer only
  when the API returns one, and the API uses the same served rule as the register (212 served, 11 held). **Not tested - owner QA**: please
  open one corrected result (WR-0130 or WR-0098) and one held one (WR-0006) on web and phone.
- **Owner sign-off:** not recorded on your behalf. Admin > Writing > Model Answer register shows the 212 ready for it.
- **Out of scope, reported only:** two older Writing items in the legacy content table still hold model answers (no attempts in 90 days).
- Reviewers are AI (Claude), not people, and the records say so. All verification was static and on production data; no build or test ran.

## 8. Rollback

Every text change has an audit row with both texts and a sign-off row with the exact text. Full pre-change copies:
`Writing Model Answers P0 audit 2026-11-07/round3-2026-11-08/backup/` (working folder) (snapshot, four table exports, SHA256SUMS) plus the 8 Nov nightly database dump. To restore one letter:
import its backup text, record a sign-off, approve.

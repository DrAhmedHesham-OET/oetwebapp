# 05 - Regression and Platform QA Report

**Not tested - owner QA.** Under the standing directive there are no automated tests anywhere. Nothing here is a test pass. The evidence
below is the deployed validator, the in-app validator self-check, read-only production comparisons and the independent reviewers.
No screenshot was taken on any app, because nothing was opened as a candidate: the manual checks are listed at the end.

## Deployed versions

| What | Value |
|---|---|
| Rule code (reader classifier, generator step, semantic checklist item 11, report block) | commit `58954aec3`, Deploy production run 41715058653 |
| Grading guard (firewall item 28, R4 guard), care-home rule, reader step in the dormant generator | commit `3c1ac2d55`, Deploy production run 41729969029 |
| Four validator false-positive fixes | commit `dcbb6c890`, Deploy production run 41732200246 |
| Flagged results are final and never wait for a tutor (decision D14) | commit `f88dda49c`, Deploy production run 41739806808 |
| Read a finished paper letter again and regrade it (decision D12) | commit `1095d50f7`, Build images run 41740432609, Deploy production run 41741467750 |
| Mark paper letters on the second read; remove looped lines (decision D15) | commit `5a5e59058`, Deploy production run 41895442397 |
| Tell the candidate when a paper letter is regraded (decision D16) | commit `34a19cc72`, Deploy production run 41896871836 |
| Validator version | `writing-rules.cross-profession.2026-09-19.1`, deliberately unchanged: no fix can make a verified answer fail, and a bump would hide all 223 answers |
| House style version | `owner-known-reader-2026-11-04.2` |

## Regression matrix (brief section 10)

| Scenario | How it is covered | Result |
|---|---|---|
| Known regular GP, long history in the notes | The rewritten letters; Reviewer B's known-reader check; the live `reader.knownBackground` list | No retelling left in the P0 letters. The list flags only two sentences, both correct to keep: Martinez (the task asks for his history) and Abrams (family history supports the suspected diagnosis) |
| New GP or unfamiliar specialist | Aoki, Rollinson, Wright, Mr Ma, Jackson, Peterson; first-time specialists | Concise relevant background kept; Reviewer B checked for omissions |
| Task demands current medicines or recent history | Roden, Martinez, Barta | Fulfilled concisely; `taskAsksForHistory` / `taskAsksForMedicines` recorded in every report |
| New adverse effect, medication error or interaction | Smith (missed and doubled doses), King (self-reduced prednisolone), Daniels (ADR), Stanton | Highlighted in the opening paragraphs |
| Physiotherapy update, discharge, urgent referral | All 12 individually (report 02, 03); Cooper now reads "is being discharged"; Miller keeps urgency and a same-day request | Purpose and type match the task |
| Alternative valid candidate wording | Firewall items 1-28 in the candidate rules; the Model Answer is never given to the grader or reviewer (report 04) | Unchanged by this work, plus the new guard. Not exercised on a live submission |
| All channels, paper and computer | One Model Answer row per task, served by one API (`LoadVerifiedTaskModelAnswerAsync`); web, Capacitor and Tauri render the same page | Same source by design. **Not opened on any device** |

## Reader classifier on the live server

Self-check group "Reader": real task shapes for the patient's own practitioner, a notes-named regular GP, a referring GP, a discharge to a
named GP, a new GP, "has no doctor yet", a first-time specialist, a GP writer, an unstated relationship and a task asking for history.
Live classification of the 81 P0 tasks: 23 already know the patient, 3 new to the patient, 55 other, 0 unclear.

## Medicine and Nursing regression (focused, 18 of 142 tasks)

The other 124 are not written to a doctor who knows the patient, or to a new or unclear GP, and were not reopened.

| Verdict | Tasks |
|---|---|
| Pass (9) | WR-0006*, WR-0061, WR-0010, WR-0011, WR-0112, WR-0129, WR-0211*, WR-0077*, WR-0210 |
| Minor: one short known-background sentence, no change needed (5) | WR-0083, WR-0064, WR-0015*, WR-0074, WR-0020 |
| Defect: repeated known background (4) | WR-0104 Evans, WR-0130 Meadows, WR-0075 Andresen, WR-0025 Pitman |

The owner authorised targeted repair of the 4 defects and of the omissions marked * (decision D6). They went through the same Reviewer A,
blind Reviewer B and live validator steps. Nothing else in those letters changed, and every other Medicine and Nursing letter is untouched.

## Results

Read-only production export and live admin calls, 4 Nov 2026, after the last import:

| Check | Result |
|---|---|
| P0 letters live and byte-identical to the approved text | 81 of 81 (79 replaced, 2 already correct and left alone) |
| Medicine and Nursing repairs live and byte-identical | 8 of 8 |
| Live answers: Ready, candidate-visible, no hold reason | 223 of 223 |
| Tasks outside the audit whose answer text changed | 0 |
| Deployed gate re-run on all 223 stored answers (`revalidate`, `apply=false`, `includeSemantic=false`, no paid AI) | 223 pass, 0 fail |
| Validator self-check on the live server | 63 of 63 cases OK, including the 14 "Reader" cases and the 4 "Correct English" cases |

These are product evidence from the deployed code, not a test suite, and none of them looks at the rendered result page.

## Source fixes applied (owner decision D8)

Applied to the stored task and case notes through the admin endpoints. The candidate-facing stimulus PDFs were corrected to match on 4-5 Nov 2026 (decision D9): WR-0216, WR-0122, WR-0211, WR-0225 and WR-0057 replaced; WR-0218, WR-0146, WR-0044 and WR-0056 needed no change; WR-0227's wording needed no change, but its page 3, a sample answer the guard missed, was removed on the owner's order. Old assets are kept. Not tested - owner QA.

| Task | Change |
|---|---|
| WR-0216 Roden | Task surname spelling corrected to Roden; notes 1-2 first name corrected to Alex; note 29 weekday wording removed from the date |
| WR-0218 Morrison | Task date 21 -> 24 January 2015 (the letter date moved with it) |
| WR-0227 White | Task date set to 6 March 2019 |
| WR-0044 Stokes | Patient name line added to the notes (the source PDF has it; the stored notes had lost it) |
| WR-0225 Anderson | Medicine spelling in the notes corrected; the letter matches |
| WR-0057 Beasley | Note 1 age corrected from 81 to 80 (her DOB makes her 80 on the letter date) |
| WR-0146 Wright | Note 19 now refers to the injury rather than the knee |
| WR-0122 Royale | Task request changed from a full return to duties to a work-capacity assessment |
| WR-0056 Ellington | Letter type LT-RR -> LT-DG (the letter was validated under the discharge rules) |

Under decision D11, the WR-0211 task's recipient title was also corrected from "Lr" to "Dr". The task stays published and its Model Answer stays Ready.

## Rollback

- **One Model Answer:** re-import the original from `originals-all-223-2026-11-04.json` (kept outside the repository) with
  `POST /v1/admin/writing/tasks/{id}/model-answer/import` and `includeSemantic: false`, then `.../approve`. Validate first: a failed import hides the current answer.
- **Source fixes:** `source-rows-before-fixes.json` holds the pre-fix case-note rows for `PUT /v1/admin/writing/tasks/{id}/case-notes`; the old task values are in the originals file.
- **Code:** `gh workflow run production-deploy.yml -f sha=<previous-sha>`.

## Manual checks left for the owner

1. Open a released result for Alex Roden and Bruce Smith on the web app and confirm the new Model Answer shows.
2. Open the same result on Android, iOS and Windows or macOS and confirm the same text.
3. Submit one computer letter and one paper letter on a task with a GP reader; confirm the result page and the Model Answer.
4. Admin > Writing > Validator self-check.
5. Clinical read of any letter you wish to sign off (report 03).

# F - Final status: PARTIAL

Owner handover "Writing Model Answers: Full Accuracy and GP-Recipient Audit" (6 Nov 2026). State on 7 Nov 2026, production SHA `8520d04bd`.

**Not "all fixed".** Every one of the 223 answers has been compared with its source, and every correction the reviewers could settle is live. Your gate of zero outstanding P0 defects is **not met**: 15 of the 17 held letters still show text with a P0 defect, because their source needs a person first. Also open: 21 live letters carry a question for you, and your own sign-off and the candidate-screen check are still to come.

## Totals

| Measure | Result |
|---|---|
| Published Model Answers accounted for | 223 of 223. None hidden, all served to candidates |
| Source compared by Reviewer A | 223 (112 from the PDF's text, 111 from page images) |
| Independent blind review of the live or proposed text | 223 |
| Defects Reviewer A found | 182 P0, 234 P1, 97 minor, across the 135 repairs and the held letters. 111 letters had a P0 |
| Letters changed and live | 155 |
| Letters unchanged | 68: 51 kept as correct (2 of them with repaired notes) and 17 held |
| Source-note lines repaired from the page | 120 on 66 tasks. 16 more on held tasks were proposed and not applied |
| Editorial flags and Jev findings answered in writing | 114 flags and 220 Jev findings on the first full run. 12 were judged real: 10 edits on 9 live letters and 2 on held letters |
| Deterministic gate on the live text | 223 pass |
| Served text matches signed text (SHA-256) | 223 of 223 |
| Regression matrix T01-T15 on production | 67 of 67. Whole self-check 181 of 181 |

## Register state

| State | Count | Meaning |
|---|---|---|
| `independently_reviewed` | 185 | Two reviewers approved this exact text. Awaiting your sign-off |
| `reviewed_exception_open` | 21 | Approved as better than the text it replaces, with a question open. Live. Your sign-off refuses it until closed |
| `needs_source_review` | 13 | The source page is damaged or contradictory. The old text stays live |
| `needs_clinical_review` | 4 | A clinical question must be settled. The old text stays live |
| `owner_signed` | 0 | Only you can set this: Admin > Writing > Model Answer register |

## Mandatory gates

| Gate | Status | Evidence |
|---|---|---|
| Inventory reconciled | **PASS** | 223 of 223 in the register, none omitted or hidden |
| Clinical and editorial | **PARTIAL** | Every source checked. Every P0 on the 206 non-held letters is corrected (96 letters had one). The 17 held letters still show their old text, and 15 of them have a P0 open until you decide. Two AI reviewers did this, so your qualified human sign-off is still required |
| Deployment | **PARTIAL** | Approved text and hash match the API on all 223, read through the same check candidates are served by. A candidate result page was not opened on web, phone or desktop, because that needs a candidate login: **not tested - owner QA** |
| Rollback | **PASS** | Frozen baseline of all 223 (text, notes, hashes) in the working folder; each change has an audit row holding both texts; publishing touched only the answer rows and the repaired notes of the task concerned |
| Regression | **PASS** | T01-T15 pass on production, with a new T15 row for each defect the audit found |
| Separate grading lane | **PASS** | A Model Answer is display-only. No stored score, result or credit was changed |

**Disclosure on grading:** the repaired notes apply to letters graded from now on, because the notes are the grader's source. Five false findings removed from the validator also apply to candidate letters graded from now on: a follow-up mentioned as "reviewed", "At review on ..." as a past visit, a temperature in Fahrenheit, signed consent wording, and a writer name the task supplies. Each only removes a wrong finding. Nothing is regraded automatically.

## Reviewer independence

Reviewer A and Reviewer B were separate Claude Opus 5.5 agents. Reviewer B worked in a separate context with no sight of Reviewer A's findings or the earlier text. They are not two people and not two different models. The sign-off records say so, and no AI is recorded as a person. Blind review caught real mistakes, including one of mine (report 03, last section), but your brief requires qualified human sign-off for clinical meaning. That step is still yours.

## Outstanding, individually

1. **Answer the 21 open questions and the 17 held letters.** Each is listed in [03-EXCEPTIONS.md](03-EXCEPTIONS.md). WR-0021, WR-0120, WR-0131 and WR-0189 cannot move without a clean copy of the original page, and other damaged pages may need one too.
2. **Decide on the 15 answer-sheet PDFs** still shown to candidates beside the Model Answer (report 03).
3. **Open a graded result on web and on a phone** for WR-0130, and check an older graded result after a refresh.
4. **Sign the 185 letters** on Admin > Writing > Model Answer register once you are satisfied. Sample first from the "generic opening" list in report 03.

## Return package

| Item | File |
|---|---|
| A - Root cause | [01-ROOT-CAUSE.md](01-ROOT-CAUSE.md) |
| B - 223-row audit | [02-AUDIT-REGISTER-223.csv](02-AUDIT-REGISTER-223.csv), live on Admin > Writing > Model Answer register with CSV export |
| C - Exceptions | [03-EXCEPTIONS.md](03-EXCEPTIONS.md) |
| D - Technical evidence | [04-TECHNICAL-EVIDENCE.md](04-TECHNICAL-EVIDENCE.md) |
| E - Visual proof | [05-VISUAL-PROOF.md](05-VISUAL-PROOF.md) |
| Before and after for every letter | `Writing Model Answers P0 audit 2026-11-07/Model Answers before and after 2026-11-07.html` (working folder, not in the repository, because it holds letter text) |

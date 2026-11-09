# F - Final status: PARTIAL

> **Superseded on 9 Nov 2026 by [07-ROUND-4-FINAL-RELEASE-2026-11-09.md](07-ROUND-4-FINAL-RELEASE-2026-11-09.md):** all 223 served
> (the 11 holds released under the owner's final release brief, Appendix A closed); owner sign-off and the candidate result-page
> check remain with the owner. Round 3 (8 Nov): [06-ROUND-3-COMPLETION-2026-11-08.md](06-ROUND-3-COMPLETION-2026-11-08.md).
> The figures below describe 7 Nov.

Owner handover "Writing Model Answers: Full Accuracy and GP-Recipient Audit" (6 Nov 2026), plus your order of 7 Nov 2026: do not wait, fix every issue, publish, miss nothing. State on 7 Nov 2026.

**All 223 letters are corrected, reviewed and live, and the 15 answer sheets that failed review are off.** Two things keep this at PARTIAL, and only you can close them: your own sign-off, and a look at a candidate's result page.

## Totals

| Measure | Result |
|---|---|
| Published Model Answers accounted for | 223 of 223. None hidden, all served to candidates |
| Source compared with the original PDF | 223 (112 from the text layer, 111 from page images) |
| Independent blind review of the exact live text | 223, one of them with the reviewer's own fix applied word for word (WR-0024) |
| Defects found on first review | 182 P0, 234 P1, 97 minor. 111 letters had a P0 |
| P0 and P1 defects still open | 0 known |
| Letters changed and live | 177 |
| Letters kept unchanged after review | 46 |
| Source-note lines repaired from the page | 221 on 90 tasks |
| Letters that were held or had an open question, now settled | 38 of 38. Every decision is in report 03 |
| Deterministic gate on the live text | 223 pass |
| Editorial flags and Jev findings | All answered in writing on the sign-off |
| Served text matches signed text (SHA-256) | 223 of 223 |
| Body length | 180 to 200 words on all 223 |
| Regression matrix T01-T15 on production | 67 of 67. Whole self-check 181 of 181 |

## Register state

| State | Count | Meaning |
|---|---|---|
| `independently_reviewed` | 223 | Two reviewers read this exact text against the source. Awaiting your sign-off |
| `reviewed_exception_open` | 0 | |
| `needs_source_review`, `needs_clinical_review` | 0 | |
| `owner_signed` | 0 | Only you can set this: Admin > Writing > Model Answer register |

## Mandatory gates

| Gate | Status | Evidence |
|---|---|---|
| Inventory reconciled | **PASS** | 223 of 223 in the register, none omitted or hidden |
| Clinical and editorial | **PARTIAL** | Every source checked and every known P0 corrected. The reviewers are AI, and 38 clinical or source questions were decided by AI on your order. Your brief requires qualified human sign-off for clinical meaning, so that step is still yours |
| Deployment | **PARTIAL** | Approved text and hash match the API on all 223, read through the same check candidates are served by. A candidate result page was not opened on web, phone or desktop, because that needs a candidate login: **not tested - owner QA** |
| Rollback | **PASS** | Frozen baseline of all 223 (text, notes, hashes) in the working folder; every text change has an audit row holding both texts |
| Regression | **PASS** | T01-T15 pass on production, with a new T15 row for each defect the audit found |
| Separate grading lane | **PASS** | A Model Answer is display-only. No stored score, result or credit was changed |

**Disclosure on grading:** the repaired notes apply to letters graded from now on, because the notes are the grader's source. Five false findings removed from the validator also apply to candidate letters graded from now on: a follow-up mentioned as "reviewed", "At review on ..." as a past visit, a temperature in Fahrenheit, signed consent wording, and a writer name the task supplies. Each only removes a wrong finding. Nothing is regraded automatically.

## Reviewer independence

Each letter was reviewed by separate Claude Opus 5.5 agents. The blind reviewer worked in a separate context, with no sight of the first review or the earlier text. They are not two people and not two different models. The sign-off records say so, and no AI is recorded as a person. Blind review caught real mistakes, including mine (report 03, last section).

## Outstanding, individually

1. **Read the decisions in report 03**, starting with "Decisions worth your eye first", and overrule any you disagree with.
2. **Open a graded result on web and on a phone** for WR-0130, and check an older graded result after a refresh. The answer-sheet panel should no longer appear.
3. **Sign the 223 letters** on Admin > Writing > Model Answer register once you are satisfied.

## Return package

| Item | File |
|---|---|
| A - Root cause | [01-ROOT-CAUSE.md](01-ROOT-CAUSE.md) |
| B - 223-row audit | [02-AUDIT-REGISTER-223.csv](02-AUDIT-REGISTER-223.csv), live on Admin > Writing > Model Answer register with CSV export |
| C - Decisions and answer sheets | [03-EXCEPTIONS.md](03-EXCEPTIONS.md) |
| D - Technical evidence | [04-TECHNICAL-EVIDENCE.md](04-TECHNICAL-EVIDENCE.md) |
| E - Visual proof | [05-VISUAL-PROOF.md](05-VISUAL-PROOF.md) |
| Before and after for every letter | `Writing Model Answers P0 audit 2026-11-07/Model Answers before and after 2026-11-07.html` (working folder, not in the repository, because it holds letter text) |

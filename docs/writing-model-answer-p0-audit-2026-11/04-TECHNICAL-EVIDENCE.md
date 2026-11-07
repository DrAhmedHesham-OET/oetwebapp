# D - Technical evidence

## Production

| Item | Value |
|---|---|
| Production SHA | `8520d04bdcaa9b31c2c86e63c8a506dcff7a619f` (`LIVE_SHA_OK`, serving slot blue) |
| Health, 7 Nov 2026 | `/health/ready` database, migrations, stuck jobs and storage all ok. `app/api/health` ok |
| Validator | `writing-rules.cross-profession.2026-09-19.1`, unchanged on purpose: every validator change only removes a finding, so no stored answer could start to fail or be hidden |
| House style | `owner-p0-accuracy-audit-2026-11-07.1` |
| Editorial check | `model-answer-editorial.2026-11-07.1` |
| Paid validator prompt | v2, items 12-14 |
| Jev | `jev.writing.modelreview` with `known_reader` and `closure_unsupported_request` added |

## Commits and runs

| Commit | What | Build images | Deploy production |
|---|---|---|---|
| `6bb0678a9` | Sign-off gate, editorial check, register, rules 43-45, T01-T15 | 42311104702 | 42312674253 |
| `cc74482af`, `02d649131` | False findings the one-request rule exposed; exception state | 42314296623 | 42315276094 |
| `36849da5b` | More false findings | 42318479826 | 42319043118 |
| `a734edf3f` | Follow-up becomes a written decision | 42321032141 | 42321408312 |
| `46755e99a` | Informational opening; four false findings | 42322754490 | 42323214541 |
| `a453f38a8` | A written date no longer looks invented | 42323768248 | 42324175040 |
| `66587a563` | Five more false findings from the final gate run | 42325197750 | 42325642846 |
| `8520d04bd` | Self-check fixture | 42330530275 | 42330951675 |

The second publishing round (7 Nov 2026, on the owner's order) changed stored content only, through the admin API on production `8520d04bd`, so it needed no new build.

These builds prove compilation and rollout only. No test, lint or typecheck run is claimed: not tested - owner QA.

## T01-T15 on production

On-demand admin Validator self-check (`POST /v1/admin/writing/validator-self-check`, group "Accuracy audit"), run 7 Nov 2026 02:51 UTC. **181 of 181 pass; Accuracy audit 67 of 67.**

| ID | Rows | ID | Rows | ID | Rows |
|---|---|---|---|---|---|
| T01 | 2 | T06 | 3 | T11 | 1 |
| T02 | 2 | T07 | 2 | T12 | 4 |
| T03 | 3 | T08 | 4 | T13 | 2 |
| T04 | 2 | T09 | 3 | T14 | 4 |
| T05 | 6 | T10 | 2 | T15 | 27 |

The rows are invented fixtures run through the real editorial check, sign-off rules and validator. They include controlled negatives: a compressed opening, a duplicated request, an invented closure action, an unproven discharge, an unclear recipient with no human decision, approval with the same reviewer twice and approval with no written flag decision. T09 covers WR-0130's own pattern. The T15 rows are the regression case for each defect the audit exposed. The first full run showed one row failing because its fixture mentioned a review; the fixture was corrected and the row now passes.

They do not stand in for the per-letter review.

## Jev calibration

Run 42316260213: the reader fixture passes in full; 1 of 232 older rows fell short (`organisation` 0.700 at its threshold, on an older clean letter). A discharge-tense item failed calibration and was removed; the editorial check holds that rule instead.

On the final letters Jev raised 220 findings on 144 letters, 80 of them `closure_request_duplicate`. It reads a closure request as a repeat more often than the reviewers do. Each finding was answered in writing against the source, in two rounds. 13 flags and findings were judged real and corrected. Jev stays reviewer input, not a hard fail.

## Publishing and verification

- **Order:** each changed task went through repaired notes, then import under the deterministic gate, then sign-off of the stored hash, then approval. A pilot ran first in each round (WR-0130, then WR-0131).
- **Round 1:** 157 published, 49 signed with no change and 17 recorded as held. One sign-off failed first because an exception reference exceeded its 64-character column: the run stopped itself, the reference was shortened and the run resumed. WR-0050 was hidden from candidates for about two minutes during this.
- **Round 2 (owner's order: settle everything and miss nothing):** 79 published and 6 re-signed, with no failures. Each changed letter is hidden for a few seconds between import and approval.
- **Blind review, round 2:** the 73 letters changed went to six reviewers (55 approve, 10 approve with minor points, 8 revise). All fixes were applied, and those letters went through a further blind round (16 approve, 1 approve with a minor point, 0 revise). Two later additions were checked once more. One fix from that check was applied word for word on WR-0024.
- **Gate failures, round 2:** 18 of 86 letters failed the live gate first time, nearly all on wording from that round. Every one was fixed in the letter; no rule was loosened.
- **Verification:** `GET /v1/admin/writing/model-answers/register` after round 2: total 223, served 223, candidate visible 223, state `independently_reviewed` 223, 0 differences between the served SHA-256 and the signed SHA-256, no open flags, body 180 to 200 words. The register's "served" uses `IsVerifiedForCandidates`, the same rule as the candidate result path (`LoadVerifiedTaskModelAnswerAsync`). Self-check re-run afterwards: 181 of 181.
- **Not verified:** a candidate's own result page on web, Android, iOS or desktop. These share one API and one web bundle by design, but they were not opened: not tested - owner QA.
- **Answer sheets:** `writing.results_show_answer_sheet` set to false on 7 Nov 2026 on the owner's go-ahead (`PUT /v1/admin/tunables/...` 200, effective value false). The first attempt was refused by the permission system. The candidate pages render the panel only when the API returns a path, and it now returns none; the candidate screen itself was not opened.
- **Audit trail:** `writing.model_answer.text_changed` (both texts), `writing.model_answer.signoff_recorded` and `writing.model_answer.approved`, plus the append-only `WritingModelAnswerSignOffs` table holding the exact text, hashes, reviewers and every written decision.

## Rollback

`Writing Model Answers P0 audit 2026-11-07/baseline/baseline-223-2026-11-07.json` holds the text, notes, hashes and PDF reference of all 223 as they were before this work. To restore one letter: put back its baseline notes (`PUT .../case-notes`), re-import its baseline text and approve. Nothing else on the task, and no grade or credit, is touched. A restore makes its sign-off stale, so a new sign-off is required, or the admin switch `writing.model_answer_signoff_required` can be turned off for the restore.

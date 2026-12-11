# Final admin decisions and QA authorisation: closeout, 10 Dec 2026

Owner document: "Final Admin Decisions and QA Authorisation" (10 Dec 2026). Environment for every row: **production**
(`https://api.oetwithdrhesham.co.uk`), stored admin test login, synthetic data only where a learner was needed. Times are UTC
(Cairo = UTC+2 in December). Evidence in the logs of the named GitHub Actions runs carries ids, statuses, counts and dollar figures
only (the full evidence file of each credit run is encrypted for the dispatcher). Nothing here was tested locally: the compute is
GitHub Actions (`Build images` compiles; the harness workflows are manual dispatch only).

Status words: **CODE** (written), **BUILD** (compiled in `Build images`), **DEPLOY** (live in production), **TESTED** (a named run
checked it), **BLOCKED** (needs the owner), **NOT VERIFIED** (not proven by any run). An AI "independent review" is NOT a human
independent QA reviewer (R2) and is never presented as one.

## 01 Authorisation

| Item | Status | Evidence |
| --- | --- | --- |
| Scoped exception recorded in repo instructions (AGENTS.md), not weakening security, financial limits, independent verification or release gates | CODE + BUILD + DEPLOY | commit f34aae179 (AGENTS.md; the contract checker still forbids a test-runner workflow until wired by name) |

## A. Anthropic credit accounting and routing

| ID | Result | Run / SHA | Detail |
| --- | --- | --- | --- |
| A1 reserve $5, floor $3, alerts $7 / $5 | PASS (TESTED, LIVE) | ai-credit-audit `inspect` run 48651640550; code f34aae179 deployed via d316fa1f9 (Deploy production 48650269624) | effective reserve $5, floor $3, early $7, urgent $5 (stored values were already 5 and 3; deployment key none) |
| A2 API first, then Claude Max, then Gemini; live voice and reviewers unchanged | PASS (TESTED, LIVE) | run 48651640550 | `writing.grade` and `speaking.grade`: anthropic > writing-claude-sub > writing-claude-sub-2 > gemini-text (Codex and Z.AI disabled); live voice openai > gemini |
| A3 issue 27 Nov 10:12 UTC | PASS | run 48651640550 | recorded 2026-11-27 10:12 UTC |
| A3 expiry 27 Dec 10:12 UTC | FAIL then corrected, PASS | `inspect` 48651640550 (was 2026-12-27 00:00 UTC); `fix-window` 48651801792 | corrected through the audited window endpoint, reason recorded |
| A3 renewal stays unconfirmed until a real new grant | PASS | 48651640550, 48652335564 | nothing rolls a grant forward; CSV and PDF both say "NOT CONFIRMED"; API-first restores automatically when a valid new grant is recorded (scenario S07) |
| A4 least-privilege export, org / project / masked key | PARTLY: masked key fingerprint and recorded org / project PASS; Console usage export BLOCKED | 48651640550 | no bearer-token extraction, no credential sharing; the Console usage CSV for the $12.628 gap is an owner export |
| A5 no new credits, auto-reload, paid subscriptions or unapproved usage; abnormal-spend screen | PASS (screen) / NOT VERIFIED (Console auto-reload setting) | 48651640550 | no job flagged; the Console auto-reload switch cannot be read from the platform: owner step |

## B. Evidence matrix

| Item | Result | Run | Detail |
| --- | --- | --- | --- |
| Scenario QA (funded API, reserve and floor boundaries, no grant, overlap, expiry, rollover, renewal, duplicate grants, Console anchor, uncovered spend, $7 / $5 alerts, Max-first stand-down) | PASS (14 of 14, TESTED) | `scenarios` 48651930052 | pure rules run on the deployed code with fixture usage |
| Provider failure, revoked key, timeout, rate limit, unavailable subscription | NOT VERIFIED | n/a | answered by the grading chain's typed-error failover; proving them needs provider fault injection |
| Reconciliation of instants across Admin, guard, Command Centre, stored report, CSV, PDF | PASS | `reconcile` 48652335564 | issue 2026-11-27 10:12 and expiry 2026-12-27 10:12 UTC identical everywhere |
| Reconciliation of the remaining balance | FAIL, fixed in code (see below) | 48652335564 | cost dashboard $32.49 vs $25.03 on Admin, guard, Command Centre and the stored report |
| Daily e-mail shows the same instants | NOT VERIFIED | n/a | same stored payload; the mailbox is an owner check |
| Duplicated-balance discrepancy | RECONCILED | 48651640550 | previous method consumed $518.49 against the grant, canonical $167.51, double-counted $350.98; previous-method remaining -$118.49 (owner's figure about $116.94 differs by about $1.55) |
| $12.628 provider-versus-platform gap | BLOCKED | n/a | needs the Console usage export by day and model |

The cost dashboard defect: `AiCostBreakdownService.MoneyAsync` computed the remaining balance from the ledger alone and ignored the
Console anchor that every other surface honours. It now reads `AiCreditCalculator` like the others. CODE only until the next deploy
and a reconcile re-run (row updated in the final report below).

## B (addendum). Credit reconcile after the dashboard fix

| Item | Result | Run / SHA |
| --- | --- | --- |
| Remaining credit agrees on Admin, runtime guard, cost dashboard, Command Centre and stored report | PASS (TESTED, LIVE): all five show $25.0323 | `reconcile` run 48657181701, deployed ed72caa9b (Deploy production 48655171589) |
| Issue and expiry instants identical on Admin, guard, Command Centre, report, CSV, PDF | PASS | 48657181701 |
| CSV and PDF say renewal is not confirmed; basis labelled `console_anchored` | PASS | 48657181701 |
| Daily e-mail shows the same instants | NOT VERIFIED (owner mailbox check; same stored payload) | n/a |

## C. Reading (R1-R10, G1-G4)

Release: ed72caa9b (Build images 48654132101 green, Deploy production 48655171589 success, health 200, slot green). CODE, BUILD,
DEPLOY and LIVE are true for everything below; TESTED only where a run id is given. The Reading `reading-correction-dryrun` harness
phases are read-only except `backfill-apply`, which writes stored revision copies only.

| ID | Result | Run | Detail |
| --- | --- | --- | --- |
| R7 automatic re-marking OFF | PASS (TESTED, LIVE) | `safety` 48656118869 | effective false, source admin setting |
| G4 guarded apply OFF, no approval reference | PASS (TESTED, LIVE) | 48656118869 | `reading.guarded_apply_enabled` false, reference blank; production apply of the 766 corrections is NOT done and needs your separate written G4 approval |
| G1 stored copy of every published paper's current revision | BEFORE: FAIL, 88 published, 0 stored (48656118869). Preview 48656785747: 72 safe, 16 unsafe. Apply 48656945983: **72 stored**, 16 left untouched | | the 16 unsafe papers have question rows changed after their publish time (10 are `mectest-` Mock Exam Centre test copies, 6 are other papers); a stored copy is never invented for them, they need a per-paper decision or their next publish |
| R3 learner view pinned per revision | BEFORE: FAIL, 0 of 88 (48656118869). AFTER the backfill, `safety` re-run 48660886265: **72 of 89 published papers hold the display copy and learner view** (the 16 unsafe papers plus one paper published since); still FAIL as a "every paper" check, by design | 48660886265 | G1 re-check in the same run: 72 stored, 17 without (16 unsafe + 1 newly published, which gets its copy at publish time only if it is republished: run the backfill again to store it) |
| R5 held attempts | PASS: held = 0, none moved, none open on a moved revision (1 in-progress attempt on 1 paper) | 48656118869 | the plan endpoint exists for any future hold; no batch release |
| R9 Listening | Report PASS (TESTED, LIVE): 47 published, 0 in progress, 0 on a moved revision. Protection: unpublishing a Listening paper with an in-progress attempt is now REFUSED (`listening_unpublish_blocked_open_attempts`); CODE + BUILD + DEPLOY (534dccb63, live); NOT TESTED (owner QA) | 48660886265 | prevention, not a stored copy like Reading's (that is NOT BUILT) |
| R1 / G3 apply, backup, rollback | PASS (TESTED on a synthetic copy, LIVE). Owner approved the device exemption for disposable learners in chat on 11 Dec 2026. Run 48730551386: **67/67 passed**: republish of a `[RRH TEST]` copy with two open attempts (PIN1-PIN4 pinned player and review, P1-P8 resume, submit, repeat submit, no credit moved, H1 revision check), then apply preview, refusal without confirmation and with a wrong plan hash, apply to a new revision with backup, idempotent second preview, rollback preview, refusal without confirmation, rollback and restored key (G1-G11). Earlier runs 48728791345, 48729353201, 48729762168 failed on rehearsal-script defects only (invalid replacement key, missing evidence sentence, lane object copy), fixed in 6202ad7fa, 7d11e6f00, 206ab135f and the lane fix. Test copy hidden and archived, both learners purged, nothing real touched. The production apply of the 766 corrections is NOT done and needs your separate written G4 approval | 48730551386 | |
| G3 807-row reconciliation (766 + 21 + 20) | NOT VERIFIED: needs the temporary `QA_RPA_ROWS_1..3` secrets, which are deleted after use | n/a | `apply-preview` re-runs it when the owner re-supplies them |
| G2 14-test matrix on isolated staging | NOT BUILT: no isolated staging; the synthetic-copy rehearsal in production covers PIN1-PIN4, P1-P8, H1 and G1-G11 only (67 checks, run 48730551386) | n/a | |
| R2 independent QA reviewer | BLOCKED: an AI review (agent) found and I fixed four low/medium issues; it is not a human independent reviewer | n/a | |
| R6 Atlas 09 (21 rows) | BLOCKED: excluded; needs your authoritative exports and academic decisions | n/a | |
| R10 repository private | PENDING: the repo is public while the other sessions' QA runs hold the window; it returns private when the last holder and run finish | `node scripts/ship/ship.mjs --status` | |

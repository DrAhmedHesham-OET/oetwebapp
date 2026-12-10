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

## C. Reading (R1-R10, G1-G4)

See the table in `docs/READING-REVISION-HOLD-2026-12-09.md` (last section) for what each decision built, and the run ids below.

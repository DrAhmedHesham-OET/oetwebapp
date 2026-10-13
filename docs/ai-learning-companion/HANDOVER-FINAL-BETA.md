# §15 Handover — Final Beta Build and UAT Handover (P13, 2026-10-13)

This file records the final controlled-beta candidate build and hands the UAT
scenario set to the owner. It does **not** declare acceptance: per the plan's
P13 exit criterion and gates G01–G08, acceptance is the owner's own manual act.

## 1. Final beta candidate build

| Fact | Value |
| --- | --- |
| Serving release | `97ee2032e82117a8150da61ef1856f7cd452214d` (slot green at check; blue/green swap freely) |
| Verified live | `Deploy production` 38331178365 success; web/api/ready all 200; `migrations: ok`; serving-image proof for both tiers |
| Docs on the build | P12 handover refresh `cc97dfb46` (docs-only, on the same lineage) |
| Register | 133 EXISTS / 21 PARTIAL / 19 MISSING / 11 DEFERRED = 184 (`traceability/FEATURE_TRACEABILITY_MATRIX.md`) |
| Decision set | `DECISION_LOG.md` D-001..D-013 |

Every slice in this build shipped through the standard pipeline with its own
build/deploy run ids — see `SAMI-RUN-STATE.md` for the complete table.

## 2. UAT scenario set — where it stands

- Four packs (20 scenarios each) ran machine-side against earlier builds:
  Pack 1 `0482ca9bf`, Pack 2 `0482ca9bf→a9a9fcc07`, Pack 3 `8614f5298`,
  Pack 4 `005f8cdd6`. Records: `uat/results/*.json` + `uat/results/UAT-REGISTER.md`.
- **Since those packs, the entire P01–P11 change set shipped.** Per the plan's
  own rule, acceptance must be on ONE final build. **Done 2026-10-13:** the machine
  packs were re-run against the serving descendant `c0ee1fc10` — 54 records
  (52 real responses + 2 correct free-account denials), no §17.1 verdicts assigned;
  see `uat/UAT-OUTCOME-2026-10-13-c0ee1fc10.md`. The harness is
  `.tools-state/sami-ops/run-pack.mjs` (local-only, gitignored).
- Seven scenarios require an owner-run physical capture and were never executed:
  blurred-photo, handwritten-note photo, real voice recording, pronunciation
  feedback from that recording, live pause-and-coach voice role-play,
  sensitive-note photo, second-device continuity (instructions in
  `uat/OWNER-CAPTURE-SHEETS.md`).
- New since the packs: consented notifications (opt-in first), the checkout
  return reference (buy an eligible package → return resolves it), the
  handwriting contract (send a real handwriting photo), feedback thumbs/report,
  and per-part coaching (`companion_learning_fingerprint`).

## 3. Owner-only items (cannot be closed by an agent)

| Item | Where |
| --- | --- |
| G01 anonymous scope decision | owner |
| G02 Speaking/acoustic scope confirmation | owner |
| G03 confidence placement (practice vs timed) | owner |
| G04 final-24-hours equivalence | owner |
| G05 learner calendar scope | owner |
| G06 regional prices/annual plans/refund allocation | owner |
| G07 human acceptance (physical inputs, two devices, accessibility, final UAT review) | owner |
| G08 backup/restore evidence, legal/provider terms, named support owner | owner |
| P13 sign-off on one delivered build | owner |

## 4. Known open engineering items (honest list)

- P06 coach **client wiring** (frontend entry onto the existing guided/hints/
  compare APIs — an ordinary feature on the current design).
- Adherence history beyond the 7-day window; deeper relevance matching
  (package/plan-level); topic clustering by profession/subtest (F-125 gap).
- A single combined AI-quality dashboard view (F-126 gap); Feedback triage is
  queue + status only until the owner defines deeper triage.
- Checkout-return endpoint exists; the client wiring into checkout success is
  the remaining half.
- 21 PARTIAL rows keep their named gaps in the register; 19 MISSING and 11
  DEFERRED rows are the expansion/set-aside track (P13 excludes them from beta
  blockers per D-006).

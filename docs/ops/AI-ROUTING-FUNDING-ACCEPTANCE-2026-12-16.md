# AI routing and funding: final acceptance report (16 Dec 2026)

Answers the engineering handover of 15 Dec 2026 (`OET_AI_Routing_Funding_Final_Acceptance_for_Faisal`). Only the remaining routing and
funding issues were corrected; scoring, evidence and repeat-review safeguards, live voice and Free Speaking were not touched.

Evidence labels: **config** = configuration readback of production through the audited admin API; **simulated** = the server credit
scenario self-check (invented grants and usage through the real pricing and guard code, no provider call); **historical** = real
production usage rows, not a new test; **e2e** = a genuine end-to-end run. No credential, key, token, e-mail or learner data is in any evidence.

| Evidence | Reference |
| --- | --- |
| Code release | commit `81f4cac3e`, live inside release `3664a6c633dc` (descendant; `Build images` run 49634493205, `SHIP-WATCH_DEPLOY_OK`, API ready 200, serving slot green) |
| Readback before the change | workflow `ai-routing-acceptance` run 49638952830 (2026-12-15 20:23 UTC): 56 PASS, 4 FAIL, 9 PENDING |
| Guarded correction plus readback after | run 49639214905 (2026-12-15 20:25 UTC): 64 PASS, 0 FAIL, 8 PENDING |
| Simulation | credit self-check 18 of 18 rows passed in both runs (S01-S17 and A1) |

## Before and after

| Item | Before (run 49638952830) | After (run 49639214905) |
| --- | --- | --- |
| writing.grade saved order | anthropic OFF, Max, Max-2, Gemini (v11) | anthropic ON, Max, Max-2 OFF, Gemini (v12) |
| speaking.grade saved order | anthropic OFF, Max, Max-2, Gemini (v7) | anthropic ON, Max, Max-2 OFF, Gemini (v8) |
| Provider row `writing-claude-sub-2` | active | inactive (kept, never deleted) |
| Credit guard | Skipped ($2.77 of $200 left, grant 27 Nov to 27 Dec) | unchanged: Skipped, so the API hop is left out of every run |
| Run order today (credit exhausted) | Max, then Gemini | Max, then Gemini (the restored API hop is skipped at run time) |

## Final production configuration

- **Route 01 grading (Writing and Speaking):** saved order Anthropic API (`claude-opus-5-5`), then ONE Claude Max account (`writing-claude-sub`, `claude-opus-5-5`), then Gemini (`gemini-text`, `gemini-3.5-flash`). Reserve $5, floor $3, alerts $7 and $5, no automatic top-up path. The credit guard runs the API hop only while a recorded API-credit grant has usable credit: at or below the reserve it moves behind Max, at or below the floor, at expiry, or with no grant recorded it is left out. It never writes the saved order.
- **Automatic return:** the guard re-reads the grant on every run. Recording the renewed grant (with its Console reading) returns the mode to None, so the next eligible assessment is API-first with no further action. A subscription renewal or a calendar date never creates credit. Proved by simulation S07, S08, S16.
- **One Max account:** `ai.retired_provider_codes = writing-claude-sub-2` (admin tunable). A retired code is skipped in every plan, is excluded from capacity sampling and from the retry and Reading account lists, and is gone from the built-in orders. Its provider row, history and the sidecar container are preserved.
- **Route 02 reviewers:** `gpt-6.3-astra` at Medium on the four Codex seats (`writing-codex-sub` to `-4`, all active, tokens ok on seats 1-3, seat 4 has no pasted token). One review walks the seats one at a time with failover, so one review per assessment, never four. The same credit guard now covers the reviewer stages: the paid Anthropic fallback is dropped (never reordered) while credit is exhausted, expired or unverified.
- **Route 03 live virtual patient:** unchanged. Pool enabled, #1 Support $8 (expires 16 Dec 2026 23:59 UTC), #2 Dr Hager $33 (expires 5 Jan 2027 23:59 UTC), then the existing paid OpenAI key, then Gemini Live. Amounts are recorded grants, not verified balances.

## Reviewer fallback after all four seats are unavailable

Provider and model: Anthropic API `claude-opus-5-5`, funded only by the promotional credit, 1 attempt of 240 s, and only while the guard allows it (left out today). Then Z.AI, only if its row is active and funded (it is inactive and unfunded, so skipped). Seat bounds: 2 attempts of 300 s inside a 480 s budget (Writing review phase 600 s). If nothing answers, Writing holds and retries, then releases the primary result flagged unresolved and is never marked reviewed; Speaking keeps the primary grade with a failed review trace. No unauthorised paid API is used silently.

## Acceptance gates

| Gate | Result | Basis |
| --- | --- | --- |
| 01 Grading cycle | **PASS** configuration, order, guard and automatic return (config + simulated). **PENDING** Writing within 15 minutes on a fresh submission (e2e) | Observed 7-day processing, historical: Writing Max 73 calls, median 157 s, p95 347 s; API 73 calls all ok, median 58 s, p95 152 s; Speaking Max median 83 s, API median 64 s |
| 02 Account identity | **PASS** | One Max account in routing and capacity; second entry inactive and refused (config). Historical: 6 calls on the second account in the last 7 days, 0 succeeded |
| 03 Reviewer flow | **PASS** configuration and simulation S15. **PENDING** all-seats-down fault run (e2e) | Seats and models config; reviewer performance historical: Writing 84 submissions, seat success 100%, API fallbacks 0 ($0.00), avg 217 s; Speaking 67 submissions, avg 79 s |
| 04 Live voice funding | **PASS** pool and order (config). **PENDING** balances and a real live-audio session | Recorded grants only |
| 05 Funding and costs | **PASS** reporting. **PENDING** owner review of cash spend | 30-day window, historical: gross API $356.66, subscription-equivalent estimate $314.10, promo consumed $246.21, out of pocket $110.45; Writing $0.2318 average per letter over 354 letters |
| 06 Service continuity | **PASS** | Gemini final fallback ready in both grading stages and the stages cannot be switched off; Paper-Based fails closed; API ready 200; no learner, credit, result or Free Speaking record touched; nothing re-marked |

Cash cost versus subscription: today every grading run on Max or a Codex seat has a cash cost of $0.00 and a subscription-equivalent estimate; API runs are charged to the promo grant until it ends, then (with the guard) to nothing.

## Remaining blockers (all need the owner or an isolated environment)

1. **Console balance and auto-reload (PENDING).** The ledger shows $2.77 left of the $200 grant (Skipped). The only Console reading on file is $30.28 from 10 Dec 2026 (5 days old), so the platform cannot call usable credit "verified" today. Owner steps: enter a fresh Console balance reading on the grant, confirm auto-reload is OFF in the Console, and record the renewed grant when it lands. Until then the paid API stays out of every run by design.
2. **Cash spend of $110.45 in the last 30 days (PENDING).** Owner to review which calls it covers; the report does not break it down by feature. Not changed by this work.
3. **15-minute Writing confirmation (PENDING, e2e).** Needs one timed fresh submission on the live route. Not run: it makes a paid or subscription call and the brief forbids new spend for demonstration.
4. **Reviewer fault injection and live-audio regression (PENDING, e2e).** Need an isolated environment or a real call.
5. **OpenAI grant balances (PENDING).** Read each account in its own console. The $8 Support grant expires 16 Dec 2026 23:59 UTC; the pool then falls to the Dr Hager grant by itself.
6. **Owner decisions flagged, nothing changed:** (a) keep the Z.AI last-resort hop or add single-account Max as a subscription-funded reviewer fallback; (b) stop the idle `oet-writing-claude-2` sidecar container (records preserved; stopping is a deployment change); (c) rotate the tokens exposed in chat on 15 Dec.
7. **Observed history worth knowing:** in the 7-day window the seats served mostly `gpt-6.1-sol`; the configured and benchmarked model is now `gpt-6.3-astra` on all four seats. Seat 2 succeeded 2 of 33 calls and seat 1 43 of 79 in that window (failed calls; the usage rows do not say why, and each review failed over to another seat); the next window will show the astra figures.

## What was not tested

Nothing was built, linted or run locally (repository rules). Compilation is proven only by the successful `Build images` run; the self-check proves the guard rules; the owner tests the live product by hand.

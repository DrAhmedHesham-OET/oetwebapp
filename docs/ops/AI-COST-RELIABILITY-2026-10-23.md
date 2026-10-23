# AI cost and reliability order, 23 Oct 2026

Owner order: cut Voyage waste, explain and reduce the Gemini and Anthropic failures, make the Writing reviewer reliable, and make the
daily report financially accurate, without changing assessment models, scoring, safeguards or fallback priorities.

**What this document is.** Root causes proven from the code, what was changed, and the exact production checks the code cannot
answer. This session had no production access (no admin sign-in, no database, no provider dashboards), so no production number below
is measured here. Nothing was tested: not tested - owner QA; compile proof is the Build images run for the SHA.

## 1. Voyage embeddings (about 30,000 calls and $9.3 a day)

Proven from the code (not from production counts):

| # | Cause | Where | Fix |
| --- | --- | --- | --- |
| 1 | The admin code-search index deleted every stored chunk of a file when one chunk changed and re-added only the changed one, so the unchanged chunks were "new" again next cycle, at every API start and every 6 hours. The two sets alternated forever. | `CodebaseIndexer.IndexBatchAsync` | Reconciled per file; identical text reuses a held vector (already in the earlier embedding commit, kept). |
| 2 | Every process runs the same hosted services. Production has two API slots plus the ai-worker; none of them coordinated, so each cycle's pending rows were embedded up to three times. | `SamiSemanticIndexHostedService`, `CodebaseIndexerHostedService` registered unconditionally in `Program.cs` | Postgres advisory-lock leader (`EmbeddingMaintenanceLock`), fail-closed. |
| 3 | After any failed batch of 100, the repair re-sent every text one by one, including after a 429. A failure in sub-batch 3 also paid again for sub-batches 1 and 2. | `StoredEmbeddingRepair.EmbedTextsAsync`, `CompanionVectorRepair.EmbedAsync` | `EmbeddingBatchRunner`: one request per group, partial results kept, only a rejected input is isolated, never a refusal. |
| 4 | A new companion source version re-embedded all its text although most was identical. | `CompanionIndexWriter`, `CompanionVectorRepair` | Vector reuse by content hash under the current model. |
| 5 | A provider that was refusing work (rate limit, bad key) was called again on every cycle and every learner question. | `EmbeddingService` | `EmbeddingProviderHealth`: backoff with jitter and Retry-After; a credential or payment error holds everything for an hour, then one probe. |
| 6 | The same question was embedded again for every use (Sami and companion retrieval). | `EmbeddingService` | Query cache (setting). |
| 7 | Timeouts and connection failures were never written to the usage records, so the report undercounted failures; an HTTP failure kept only "embedding_http_error". | `EmbeddingService.CallEmbeddingApiAsync` | Recorded as `timeout` / `network_error`; HTTP failures carry the provider's own one-line reason. |
| 8 | Retries read 0 because every embeddings call is its own operation with a fresh id; there is no retry logic. That is correct, not a gap. | `EmbeddingService` | Documented. |

Which of these produced the 30,000 calls is **not provable from the code**. After this release, `Admin > AI Providers > Embedding usage`
(and `GET /v1/admin/ai/embeddings/usage?days=7`) split calls, failures, tokens and estimated cost by `src=` (companion.repair,
codebase.index, sami.query, ...) and list the failures by error code. Compare day 1 with the 22 Oct figure; calls tagged `other`
are from before this release.

**Failures (1,812 a day).** The stored code of each failed call is `http_<status>`. The cause cannot be known without the rows:
`http_429` = rate limit (check the account's limits on the Voyage dashboard), `http_401/403` = key or account,
`http_400/413/422` = an input the provider rejected. The usage endpoint now lists them.

**Pricing and the free allowance.** The row price ($0.12 per 1M for `voyage-4-large`) and the 200M-token allowance are the figures in the
repo docs; they were not re-verified against Voyage today. The allowance is now a setting (`ai.voyage_free_tokens_millions`) and the
daily report counts usage inside it as free, in time order. $9.3 a day is roughly 77M tokens a day, so a 200M allowance started on
14 Oct would have been spent within days: the report's recent cost is probably real cash. The Voyage dashboard is the only record of
what was charged; check the remaining allowance there.

**Model comparison (voyage-4-large vs voyage-4 vs voyage-4-lite).** Not done. It needs the live Voyage key and a stored set of real
Arabic and English questions, and would itself spend money. No model was changed and nothing was re-embedded. Proposal in section 7.

## 2. Gemini (`gemini-text`, 64.5% failed)

Proven from the code:

- Calls the provider refused (quota, model not available, overload) are recorded as failed usage rows although they are not billed.
  The Listening recovery's own notes count 239 refusals of 330 calls on 22 Oct. Most of the failure rate is this, not wasted money.
- "Retries" is the usage rows whose attempt number is above 1. The Listening workers use the section's call number as the attempt
  number, so every second and later call for a section is reported as a retry. It is a count of repeated calls on one section.
- The Listening transcriber stopped on a daily quota but retried a spend-cap or empty-balance 429 six times per section, for every
  section, every cycle. Fixed: those messages are treated as quota (not retried).
- Every non-OpenCode OpenAI-compatible provider threw an untyped error on a non-stream failure, so a daily-quota or spend-cap 429
  looked like a per-minute rate limit and was retried (Writing's Gemini hop: up to six requests). The typed class now rides as the
  inner exception (message unchanged), and an array-shaped Gemini error body is parsed.
- Retry waits had no jitter (Listening). Added (setting `ai.backoff_jitter_percent`).
- Paper-Based OCR read 2 recorded every failure as `paper_read2_failed`; it now records the real class (`provider_429`,
  `provider_quota_exhausted`, `provider_auth`, ...).
- Verified-script protection: the six-billed-calls-per-section cap is counted from stored audit events and survives restarts; a
  stored transcript is only rewritten when the prompt revision rises. No loop re-running a verified paper was found. The idle cycle
  costs database reads only. The exhausted-model marks are in memory, so the first call to a dead model after a deploy is refused
  again (25 x 404 in the recovery notes); not changed.

Not done: separating failures by workload (Listening, OCR, Writing, Speaking) needs the rows; the daily report's new "Why calls
failed" table groups them by provider and error code, and the feature code is on every usage record.
After the Paid Tier 1 upgrade: not measurable here. Read the same table on the next report.

## 3. Anthropic API (26 of 26 failed)

The code cannot say which failure class hit on 22 Oct. The classification, so you can read the usage rows:

- 401/403 -> `provider_auth` (the circuit opens at once); 400 "credit balance is too low" or 402 -> `provider_quota_exhausted` (opens
  at once); a wrong model id (404) -> `provider_invalid_request` (does not open the circuit); a model the key cannot use (403
  permission) -> `provider_auth` for the whole row.
- Grading: the credit guard demotes the paid API behind Max when no active API-credit grant exists, so a missing grant keeps the API
  out of grading. The reviewer fallback is not guarded.
- The connection test and the credit probe use the row's default model (`claude-sonnet-5-5`), while Writing grading and the reviewer
  fallback use `claude-opus-5-5`: a green test does not prove Opus access.

To get the answer: `GET /v1/admin/ai/usage?providerId=anthropic&outcome=ProviderError` (error code and message per call),
`GET /v1/admin/ai/circuits`, `POST /v1/admin/ai/providers/anthropic/test-model` (one real Opus call, about $0.01) and the credit probe
on AI Pipelines. The promotional balance ($134.89 in the report) is the operator-entered grant minus estimated spend; only the
Anthropic Console shows the real balance. I did not run any of these (admin sign-in not available to me).

A known-dead provider is skipped by the durable circuit breaker (open for 5 minutes, then one real request probes); a timeout never
opens it. No change was made to the circuit or to the grading order.

## 4. Writing reviewer (1 of 5 succeeded)

Proven from the code:

- A Codex pass had no health memory: a dead or slow Codex cost its whole 480-second budget on every pass, and a letter can take up to
  three passes. Fixed: after `ai.reviewer_codex_park_failures` failed passes in a row (default 2; a quota or sign-in failure parks at
  once) Codex is skipped for `ai.reviewer_codex_park_minutes` (default 15), reviews go straight to the API route, and one probe pass
  reopens the lane on its first success. The skip is logged (`reviewer.codex.parked`) and recorded as the fallback reason.
- Only the first non-subscription step of the saved reviewer plan was ever used, so a dead Anthropic API never reached the later
  saved step (Z.AI). The fallback now tries every non-subscription step of the saved plan in its saved order, each with its own
  operation slot. No step is added, enabled or reordered.
- The 426-second average fits one fast success and four failed passes (about 490-530 s each); it is consistent, not proof.
- A letter whose review fails is held and re-queued, then completes on its primary grade flagged for a tutor (`rv_unresolved`); it is
  never reported as reviewed. One dead-reviewer letter writes one to three failed rows, so "5 runs" is not five letters.
- Candidate delay: the review stage budget is the claim lease minus a margin, not the 15-minute release window, so a late first run can
  finish after the release time. Not changed (a candidate-release policy change needs your decision).
- Not changed: account selection ignores sidecar queue depth; a hop timeout is labelled `codex_failed` rather than `codex_timeout`.

Per-account Codex state: `GET /v1/admin/ai/pipelines/accounts`; the reviewer ledger: `/v1/admin/ai/pipelines/overview`; counters:
`/v1/admin/ai/reviewer-queue`.

## 5. Daily report

New sections H-K (all from the usage ledger; setting `ai.cost_report_day_compare`):

- H: requests, failures and estimated cost per provider, today against yesterday and the previous 7-day average, with the change.
- I: why calls failed, grouped by provider and the stored error code, with one example wording.
- J: Voyage tokens against the free allowance, estimated cash after the allowance (separate from the list-price estimate), background
  spend against its daily budget, the provider hold and the call sources.
- K: recurring operating cost, one-off projects (Listening transcription/audit, indexing and repair) and the per-candidate cost.
- Alerts: request spike (setting `ai.cost_spike_multiple`, `ai.cost_spike_min_requests`), the provider hold, the background budget
  and the free allowance running out.

Unchanged: the cash / subscription / promo-credit split of the earlier sections; subscription-equivalent figures are never cash;
nothing is counted twice (the new tables read the ledger once per row). Still estimates: no provider invoice is imported.
Not built: week and month comparison with percentage change (the report keeps its 7- and 30-day totals), a per-stage cost for
background jobs other than embeddings, cost per successful assessment beyond the existing unit costs.

## 6. Settings added (Admin > Settings > All backend tunables, area "AI cost and failures")

`ai.background_embedding_enabled`, `ai.background_budget_enforced` (off), `ai.background_embedding_daily_budget_usd`,
`ai.embedding_query_cache_minutes`, `ai.embedding_failure_backoff_minutes`, `ai.embedding_failure_backoff_max_minutes`,
`ai.embedding_auth_block_minutes`, `ai.embedding_batch_size` (default 20, unchanged behaviour), `ai.voyage_free_tokens_millions`,
`ai.cost_report_day_compare`, `ai.cost_spike_multiple`, `ai.cost_spike_min_requests`, `ai.backoff_jitter_percent`,
`ai.reviewer_codex_park_failures`, `ai.reviewer_codex_park_minutes`.

## 7. Needs your approval before I implement

1. **Voyage model comparison**: an on-demand, admin-click self-check (like the other carve-outs in AGENTS.md) that embeds a stored
   set of real Arabic/English Sami questions and knowledge snippets with the three models and reports recall at k and cost. It costs
   a few cents, needs the live key and a carve-out entry. No model change and no re-embedding until you have read it.
2. **A larger embeddings batch** (for example 64): fewer requests under a per-minute limit, same tokens billed. Default left at 20.
3. **Reviewer API fallback guard**: demote the reviewer's paid-API step when no API-credit grant exists (the grading guard already
   does). Not done because it changes a fallback priority.
4. **Release-window enforcement for the reviewer**: stop a review pass that cannot finish before the 15-minute release.
5. **Persist the Gemini unavailable-model marks** across restarts, so a deploy does not repeat the 404 probes.

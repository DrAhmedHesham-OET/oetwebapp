# Voyage AI embeddings (provider code `voyage`)

Owner directive 2026-10-14: one Voyage AI API key for all embeddings functionality.

## What it is

The semantic (multilingual, Arabic + English) embedding provider for the AI Learning Companion (Sami):
the companion knowledge index and its repair pass, the companion retriever, and the Sami hybrid intent
matcher (admin Self-Check items "A semantic (multilingual) embedding provider is configured" and
"Every canonical wording has a stored vector").

It is a normal provider row (TextChat / OpenAiCompatible, because in this registry embeddings ride on a
text-chat row and the probed `SupportsEmbeddings` flag decides routing). It has **no chat endpoint**; do
not route a chat feature or a pipeline hop at it.

## Where the key goes

1. `/admin/ai-providers` -> row **Voyage AI (embeddings)** -> Edit. The row is seeded **inactive and
   keyless**, with auto-selection off, so seeding it never changed who answers any other feature.
2. Paste the API key (stored encrypted, never shown again), tick **Active**, Save.
3. Click **Test** (one-word embedding) and **Probe capabilities** (records `embeddings: yes` and the
   vector dimension; nothing is assumed proven before this).
4. Rebuild what was embedded under the old tag (Sami never compares vectors across providers):
   - `/admin/ai-assistant/sami-live-run` -> **Rebuild knowledge**.
   - `/admin/companion/navigation` -> **Matching** tab -> **Build missing** (or **Rebuild all**), then
     **Calibrate**. Thresholds were set for the previous model; read the calibration before trusting them.

## Behaviour

- Endpoint `POST {BaseUrl}/embeddings`, base URL `https://api.voyageai.com/v1`, `Authorization: Bearer`.
- Default model `voyage-4-large` (Voyage's flagship general-purpose multilingual model, 32K context; the
  Voyage 4 models share one embedding space). A row still on the first seeded model `voyage-3.5` is moved to it
  once at startup; a model an owner picked is never touched. `output_dimension` 1024 (sent only for models
  documented to support it; 2048 would not fit the `vector(1536)` column and could not be indexed).
  The `vector(1536)` column takes the vector **zero-padded to 1536**, which preserves cosine similarity.
  A vector wider than 1536 is refused (never silently truncated).
- Stored-vector tag: `voyage:<model>:<dimension>` (for example `voyage:voyage-4-large:1024`). Changing the
  row's default model changes the tag, so Sami re-embeds under the new one.
- `input_type`: stored text (knowledge chunks, canonical wordings) is `document`; a learner/admin query
  (matcher, companion retriever) is `query`.
- Batches of 20 texts, one `AiUsageRecord` per physical call (provider `voyage`, feature
  `embeddings.generate`, tokens from `usage.total_tokens`).
- **No key (or row inactive) = unchanged behaviour**: the gateway path, the UBAG exclusion and the hash
  fallbacks are exactly what they were. Switching the row off returns to that path.
- The other stores (codebase index, Writing scenario exemplars, live-class recording chunks) use the same
  semantic-only methods and are re-embedded by `StoredEmbeddingRepair` under the same tag, so a switch to
  Voyage re-embeds them too. `TryEmbedSemanticAsync` (single text) goes through the same provider as
  `TryGetSemanticModelAsync`. The hash-fallback methods `EmbedAsync` / `EmbedBatchAsync` never use Voyage
  and no vector they produce is stored under a semantic tag.
- Voyage is embeddings-only: the capability gate refuses every chat feature for it, it is never a default
  chat provider, and it is not offered as an AI pipeline hop.

## Cost

The row's `PricePer1kPromptTokens` is seeded at 0.00012 USD per 1K tokens ($0.12 per 1M for
`voyage-4-large`; read from docs.voyageai.com/docs/pricing on 2026-10-14). Voyage gives the first 200M
tokens per account free on the Voyage 4 models; that allowance is not modelled, so estimates run high until
it is used up. Correct the row on `/admin/ai-providers`; cost estimates follow it. Also check the account's rate limits on the Voyage
dashboard before a full Sami rebuild: a low-limit account answers 429, the build stops with the error
shown, and **Build missing** resumes where it stopped.

Code: `Services/Seeding/VoyageProviderDefaults.cs`, `Services/AiAssistant/Indexing/EmbeddingService.cs`.


## Cost control and call sources (23 Oct 2026)

Owner order: find why about 30,000 embedding calls a day occur, show them by source, stop re-embedding unchanged data, no
new cap (report only).

- **Sources are now tagged.** Every physical call carries `src=<name>` in its usage record's policy trace
  (`EmbeddingPurpose`): `companion.index`, `companion.repair`, `companion.query`, `sami.wordings`, `sami.query`,
  `codebase.index`, `codebase.repair`, `codebase.query`, `writing.scenario.repair`, `writing.scenario.write`,
  `recording.repair`, `recording.write`. Older rows read `other`. **Admin > AI Providers > Embedding usage** (and
  `GET /v1/admin/ai/embeddings/usage?days=7`) shows calls, failures, tokens and the INTERNAL cost estimate per source, the
  vectors still waiting for the current model, and Voyage all-time tokens against the published 200M-token free allowance. The
  Voyage dashboard is the only record of what was actually charged.
- **Defect fixed: the admin code-search index re-embedded unchanged code.** When one chunk of a file changed, every stored chunk
  of that file was deleted and only the changed one re-added, so the unchanged chunks were "new" again next cycle. It ran at
  every API start (every deploy) and every 6 hours. The index now reconciles per file: unchanged chunks are kept, lines are
  refreshed, only new text is embedded, and a vector already held for identical text is reused.
- **Idempotent repair loops.** `BackgroundEmbeddingGate` backs a repair job off (30 minutes doubling to 12 hours) after a pass
  that was billed and failed, or that repaired items yet left as many pending as the pass before; it clears on the first good
  pass. In memory per process.
- **Admin controls** (Admin > Settings > All backend tunables, area "AI cost and failures"): `Background embedding jobs` (pause switch for the
  companion, codebase, Writing scenario and recording repair and the code-search index; live Sami questions, the Sami wording
  build and admin-click rebuilds are never affected), minutes between passes (`sami.index_cycle_minutes`, default 10) and hours
  between code-search refreshes (`ai.index.reindex_hours`, default 6).

### Safeguards added the same day (cost and reliability order)

- **One leader.** The two API slots and the ai-worker all host the Sami index cycle and the code-search indexer; without a lock each
  picked the same pending rows and embedded them again. `EmbeddingMaintenanceLock` is a Postgres session advisory lock on a
  non-pooled connection: one process runs the cycle, the others skip it. It fails closed (a cycle that cannot check the lock is skipped).
- **No fan-out on a refusal.** `EmbeddingBatchRunner` sends one request per group (`ai.embedding_batch_size`, default 20) and keeps the
  vectors of groups that succeeded. Only an input the provider rejects (400/413/422) is isolated text by text, for that group only. A
  429, a 5xx, a timeout or a rejected key stops the pass; the old code re-sent every text of the batch one by one.
- **Provider health memory.** `EmbeddingProviderHealth`: after a transient error (429/408/5xx/timeout) background jobs wait
  (`ai.embedding_failure_backoff_minutes` doubling, with jitter, up to `ai.embedding_failure_backoff_max_minutes`, honouring
  Retry-After); after a credential, payment or model error (401/402/403/404) every caller stops for `ai.embedding_auth_block_minutes`,
  then one call probes. A learner question is never held back by a transient error. The hold shows in the daily report.
- **Failures are recorded with their reason.** A timeout or connection failure was never written to the usage records (the report
  undercounted failures); it is now (`timeout`, `network_error`), and an HTTP failure carries the provider's own one-line reason.
- **Reuse.** A vector already stored under the current model for the same text (content hash) is reused by the companion index writer,
  the companion repair and the codebase repair, so a new source version of mostly identical text costs only the changed text.
- **Query cache.** The vector of a recent question is kept in memory (`ai.embedding_query_cache_minutes`, default 360, 0 = off).
- **Optional daily budget** for the background jobs (`ai.background_embedding_daily_budget_usd`, default $2): an alert in the report;
  `ai.background_budget_enforced` (off by default) also pauses the jobs for the rest of the UTC day. Candidate questions are never paused.
- **Free allowance** is a setting (`ai.voyage_free_tokens_millions`, default 200). The daily report (section J) and the embedding usage
  endpoint count usage inside it as free, in time order, and show estimated cash separately from the list-price estimate.

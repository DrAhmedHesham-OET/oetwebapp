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
- **Admin controls** (Settings > AI Gateway): `Background embedding repair` (pause switch for the companion, codebase, Writing
  scenario and recording repair and the code-search index), minutes between passes (default 10) and hours between code-search
  refreshes (default 6). A pause never affects live Sami questions, the Sami wording build, or admin-click rebuilds.

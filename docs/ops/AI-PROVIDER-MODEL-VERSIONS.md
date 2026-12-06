# AI provider and model versions — current vs latest (20 Oct 2026)

A snapshot of **every AI provider this project uses**, the model id the code runs today, and the newest model id
each vendor publishes as of **20 October 2026**. Sources are the vendors' own model catalogues, API references and
changelogs; anything that could not be confirmed against a first-party page is marked *unverified*.

**Nothing in this document changes the running system.** The saved AI pipeline order is owner-controlled
(`Services/AiPipeline/AiPipelineStore.cs` is its single writer), so a model change is an owner decision, recorded
as a new audited pipeline version. See [Recommended actions](#recommended-actions).

---

## 1. Live voice — the path the owner asked about

| Provider | Our model | Latest published | Verdict |
| --- | --- | --- | --- |
| **OpenAI GPT-Live** (`LIVEVOICE__OPENAIMODEL`) | `gpt-live-1.1` (code default since 5 Dec 2026); `gpt-live-1` stays allowed as the rollback | `gpt-live-1.1` | **Current, pending the owner's live voice test.** `gpt-live-1` is deprecated (notice 1 Dec 2026) and **shuts down 1 Jun 2027**. |
| **Google Gemini Live** (`LIVEVOICE__GEMINIMODEL`) | `models/gemini-4-live` | `gemini-4-live` (stable since 2 Dec 2026; `gemini-3.8-live` is the previous generation) | **Current.** |

### GPT-Live 1.1 (updated 5 Dec 2026; supersedes the 20 Oct 2026 finding)

On 20 Oct 2026 `gpt-live-1.1` was only a ChatGPT Voice product name and the Live API accepted `gpt-live-1` alone, so the
code guarded against 1.1. OpenAI has since published `gpt-live-1.1` as an API model id and deprecated `gpt-live-1`:

- `gpt-live-1.1` is listed on OpenAI's models page at the same price as `gpt-live-1` ($0.05 per active minute, $0.02 per
  standby minute). No request-shape change is documented for `POST /v1/live/sessions`.
- `gpt-live-1` was deprecated on 1 Dec 2026 and **shuts down on 1 Jun 2027**.
- A session cannot be reconnected in place: a new session (or a fork, which needs `store: true`) is required. The
  existing failover and reconnect code already creates a new session, so this is not a change.

Rollout and rollback (nothing here needs a deploy to undo):

1. Code and config now accept both ids and default to `gpt-live-1.1` (`LiveVoiceOptions.OpenAiLiveModel`, the
   `speaking.live_openai_model` tunable default, `appsettings*.json`, `docker-compose.production.yml`). A saved
   admin value or a `LIVEVOICE__OPENAIMODEL` value in the server `.env` still wins over these defaults, so after the
   deploy check **Admin > Settings > "OpenAI live voice model"** and the AI Pipelines live-voice status.
2. The owner runs the live test in [docs/speaking/live-voice.md](../speaking/live-voice.md#live-test-for-a-model-change)
   with an approved test learner: one practice card and a two-card mock.
3. **Rollback:** set the "OpenAI live voice model" setting back to `gpt-live-1`. It takes effect without a deploy. If a
   session creation is refused, the circuit breaker opens and Gemini carries the run.
4. On or before **1 Jun 2027** remove `gpt-live-1` from `LiveVoiceOptions.SupportedOpenAiLiveModels` and these docs.

### What the API actually gained in the same window (adopted)

| Capability | Date | Status in this project |
| --- | --- | --- |
| **Prompt-to-voice** — create a custom voice from a text description (`POST /v1/audio/voices`), use it in a session as `audio.output.voice.id` | 16 Oct 2026, GA for all API customers | **Not wired.** Needs an owner decision on the patient voice set. |
| **Nine new natural voices** — nuri, juni, flitz (German); brise, sillage (French); nira (Hindi); harema, shida (Japanese); noeul (Korean) | 16 Oct 2026 | **Catalogue adopted** (see `LiveVoiceOpenAiVoices`). Not English, so not used for the English OET patient. |
| **Native Decisions integration** in GPT-Live | 15 Oct 2026 | **Not used.** |
| **Full English voice catalogue** — quartz (Aus, F), ripple (Aus, M), vesper (Brit, M), willow (Ir, F), stone (Ir, M), gleam (NA, F), meridian (NA, M), delta (Southern US, M), cinder (Southern US, M), beacon (Filipino, F), bossa/tempo (Brazilian Portuguese) | published | **Adopted**: any of them may be set in a voice cell, and the admin preview shows the documented accent. |

**The guard.** A wrong model id is refused *before* any session creation:

- `LiveVoiceOptions.SupportedOpenAiLiveModels` holds the accepted ids (`gpt-live-1.1`, and `gpt-live-1` as the
  rollback); `LiveVoiceOptions.OpenAiLiveModel` is the pinned default (`gpt-live-1.1`).
- The catalog probe (`LiveVoiceProviderProbe`) checks the id locally and marks the provider unverified with the reason
  `model_id_unsupported`, so OpenAI drops out of the candidate list and **Gemini carries the run** instead of every
  candidate hitting a broken provider.
- The learner offer path and the admin voice preview both answer `live_voice_model_unsupported` with the text
  *"The OpenAI Live API accepts 'gpt-live-1.1' (current) and 'gpt-live-1' (rollback …) … Set … (LIVEVOICE__OPENAIMODEL) to gpt-live-1.1."*

---

## 2. Every provider row the project seeds

### 2.1 Core rows — `Services/Ai/CoreAiProviderSeeder.cs`

| Code | Category | Our model | Latest published | Status | Recommendation |
| --- | --- | --- | --- | --- | --- |
| `anthropic` | TextChat | `claude-sonnet-5-5` | `claude-sonnet-5-5` | Current | None. All four Claude tiers in the project (`claude-opus-5-5`, `claude-sonnet-5-5`, `claude-haiku-5-5`, `claude-fable-5-1`) are the newest Anthropic publishes; there is no `-5-6`. |
| `mistral-ocr` | OCR | `mistral-ocr-latest` | `mistral-ocr-latest` (= OCR 4.1, pinned id `mistral-ocr-4-1`) | Current | None. No OCR 4.2/5.0 exists. The project rule "always `mistral-ocr-latest`" still holds. |
| `whisper-asr` | ASR | `whisper-1` | `gpt-transcribe` (file) / `gpt-live-transcribe` (realtime) | **DEPRECATED — shutdown 26 Feb 2027** | **Upgrade before Feb 2027.** See [Action A](#action-a--whisper-1--gpt-4o-transcribe-deprecated-shutdown-26-feb-2027). |
| `openai-audio` | ASR (Speaking acoustic judge) | `gpt-audio-1.5` | `gpt-audio-1.5` | Current | None. There is no `gpt-audio-2`. |
| `typesafe-jev` | Judgment | `jev-1.13.0` | `jev-1.13.0` stable; `jev-1.14.0` exists only as `jev-preview` (released 14 Oct 2026; `jev-latest` was scheduled to move to it around 21 Oct 2026) | Current (deliberately pinned) | None now. The row is inactive and keyless. When it is switched on, keep the **versioned** id (the published jaggedness/behaviour list is per version) and re-read the 1.14 note first. |
| `opencode` | TextChat | `deepseek-v4.1-flash` | `deepseek-v4.1-flash` | Current | None. `deepseek-v4-flash` and `deepseek-v4-flash-vision-exp` are legacy aliases whose underlying models are retired — the project does not use them. |
| `z-ai` | TextChat | `glm-5.3-flash` | `glm-5.3-flash` (also `glm-5.3-flashx`) | Current | None. No `glm-5.4`/`glm-6` exists. `glm-5.3` (the non-flash tier) is the other current model and is already in the curated list. **Operational note:** Z.AI split standard-API keys from Coding-Plan keys on 16 Oct 2026. |
| `gemini-text` | TextChat | `gemini-3.5-flash` | `gemini-3.8-flash`; flagship `gemini-4-argon` | **Behind** (auto-routes to `gemini-3.6-flash` today) | **Upgrade to `gemini-3.8-flash`.** See [Action B](#action-b--gemini-35-flash--gemini-38-flash). |
| `voyage` | Embeddings | `voyage-4-large` | `voyage-4-large` | Current | None. No voyage-5. Note: `voyage-4-large` has the smallest batch cap (120K tokens/call) vs `voyage-4` (320K) — relevant only if we ever batch large corpora. |

### 2.2 Voice rows — `Services/Voice/AiVoiceProviderSeeder.cs`

| Code | Our model | Latest published | Status | Recommendation |
| --- | --- | --- | --- | --- |
| `elevenlabs-tts` | `eleven_multilingual_v2` | `eleven_v4` (flagship), `eleven_v4_turbo` (realtime), `eleven_flash_v2_5` (fastest/cheapest) | **Previous generation** — ElevenLabs's own page calls `eleven_multilingual_v2` "a previous generation emotionally-aware speech synthesis model" | **Upgrade candidate.** See [Action C](#action-c--eleven_multilingual_v2--the-eleven_v4-family). |
| `elevenlabs-stt` | `scribe_v2_realtime` | `scribe_v2_realtime` | Current | None — there is no `scribe_v3`. New sibling `scribe_v2_medical` (batch only, clinical fine-tune, ~35% fewer errors on clinical audio, same API and price as `scribe_v2`, HIPAA-eligible with a BAA) is worth trialling for **Speaking** dictation. |
| `azure-asr` | locale `en-GB` | locale-based | n/a (no model version) | None. |
| `azure-phoneme` | locale `en-GB` | locale-based | n/a | None. |
| `whisper-asr` | `whisper-1` | `gpt-transcribe` / `gpt-live-transcribe` | **DEPRECATED** | Same as the core `whisper-asr` row. |
| `gemini-pronunciation-audio` | `gemini-3.5-flash` | `gemini-3.8-flash` | Behind | Same as `gemini-text`. |

### 2.3 Other seeded rows

| Code | Our model | Latest published | Status | Recommendation |
| --- | --- | --- | --- | --- |
| `writing-claude-sub`, `writing-claude-sub-2` (Claude Max pool) | `claude-opus-5-5` | `claude-opus-5-5` | Current | None. |
| `writing-codex-sub`, `-2`, `-3` (Codex pool) | `gpt-6.1-sol` | `gpt-6.1-sol` (current flagship tier, $2/$10, with `service_tier: "ultrafast"` since 8 Oct 2026); `gpt-6-astra` is the new top tier | Current | None. `gpt-6-astra` ($10/$50) is 5x the price and drops `temperature`/`top_p` and needs the Responses API for tools — **not** a drop-in for the reviewer. |
| `ubag` (OpenAI facade) | `chatgpt_web\|GPT-6` | facade names: `chatgpt_web\|GPT-6`, `gemini_web\|3.8 Flash High`, `gemini_web\|4 Argon Low`, `deepseek_web` | Current | None. |
| `antigravity-gateway` | `agent:writing-examiner` (and 7 sibling `agent:*` ids) | internal agent ids, not public models | n/a | None. |
| `digitalocean-serverless` | `glm-5` | `glm-5.3-flash` / `glm-5.3` | Legacy model on the legacy route | Low priority: the route is the historical default for the grounded gateway; it is superseded by the registry-backed provider rows. |
| `writing-claude-sub` legacy marker | — | — | — | `gpt-6-sol` is the retired Codex id and must never come back. |

### 2.4 OpenAI deprecation timeline (verified against the API deprecations page, 20 Oct 2026)

This is the part with **deadlines**. OpenAI's deprecations page lists each model, its shutdown date and the
recommended replacement:

| Shutdown date | Model | Replacement | In this project? |
| --- | --- | --- | --- |
| **26 Feb 2027** | `whisper-1`, `gpt-4o-transcribe`, `gpt-4o-mini-transcribe`, `gpt-4o-transcribe-diarize` | `gpt-live-transcribe` or `gpt-transcribe` | **Yes — `whisper-1` is live** (both the `whisper-asr` registry row and `Speaking:Whisper:Model`) |
| **26 Feb 2027** | `/v1/audio/translations` | `v1/realtime/translations` | No |
| **14 Jan 2027** | `gpt-4o-2024-08-06`, `gpt-4o-2024-11-20`, `gpt-4o-mini-2024-07-18`, `gpt-4.1-2025-04-14`, `gpt-4.1-mini-2025-04-14` | `gpt-6-luna` | **Yes, indirectly** — `AiFeatureRouteResolver` falls back to `gpt-4o` / `gpt-4o-mini` for non-Anthropic routes and the admin UI presets offer `gpt-4o` / `gpt-4o-mini`. The dated snapshots behind those aliases are what retire. |
| **6 Jan 2027** | `tts-1`, `tts-1-hd`, `gpt-4o-mini-tts-2025-03-20`, `gpt-4o-mini-tts-2025-12-15` | `gpt-realtime-2.1-mini` | Only as an admin preset (`gpt-4o-mini-tts`); the alias points at the `2025-12-15` snapshot, so it is on the same schedule. |
| **20 Jan 2027** | `gpt-realtime`, `gpt-audio`, `gpt-4o-audio`, `gpt-4o-realtime`, `gpt-realtime-mini`, `gpt-audio-mini`, `gpt-4o-mini-realtime`, `gpt-4o-mini-audio` | `gpt-realtime-2.1`, `gpt-realtime-2.1-mini`, `gpt-audio-1.5` | No (we use `gpt-audio-1.5` and `gpt-live-1.1`) |
| **1 Jun 2027** | `gpt-live-1` | `gpt-live-1.1` | **Yes — kept only as the rollback; the code default is already `gpt-live-1.1`.** Remove it from the allowlist by this date. |
| **11 Dec 2026** | `gpt-5-2025-08-07`, `gpt-5-mini-2025-08-07`, `gpt-5-nano-2025-08-07`, `gpt-5-pro-2025-10-06`, `o3-2025-04-16`, `o3-pro-2025-06-10` | `gpt-5.6-sol` / `gpt-5.6-terra` / `gpt-5.6-luna` | No |
| **1 Apr 2027** | `gpt-5.3-codex`, `gpt-5.4-nano`, `gpt-5.1` | `gpt-6-sol`, `gpt-6-luna` | No |
| **1 Dec 2026** | `gpt-image-1-mini`, `gpt-image-1.5`, `chatgpt-image-latest` | `gpt-image-2.5-sunburst` / `gpt-image-2.5-flare` | No image generation in this project |

The **only** OpenAI deprecation that touches a live route today is `whisper-1` (26 Feb 2027). The `gpt-4o` family is a
**fallback and preset** concern, not a live route.

### 2.5 Models referenced in code but not provider rows

| Where | Model | Latest | Note |
| --- | --- | --- | --- |
| `AiFeatureRouteResolver` fallbacks | `gpt-4o`, `gpt-4o-mini` | `gpt-4o` is the last 4o generation | 4o is the legacy generation; the current generation is GPT-6/5.6. These are only fallback hints for non-Anthropic routes. |
| `AiProviderPayloadBuilder` reasoning detection | `gpt-5*`, `gpt-6*`, `o1/o3/o4/o5` | `gpt-6-astra`, `gpt-6.1-sol`, `gpt-6-sol`, `gpt-6-luna` | Detection pattern already covers the current generation. |
| Admin UI presets (`app/admin/ai-providers/page.tsx`) | `gpt-4o`, `gemini-2.0-flash`, `deepseek-chat`, `llama-3.3-70b-versatile`, `meta-llama/Llama-3.3-70B-Instruct-Turbo`, `@cf/meta/llama-3.1-8b-instruct`, `minimaxai/minimax-m2.7`, `gpt-4o-mini-tts` | `gpt-6-luna`/`gpt-6.1-sol`, `gemini-3.8-flash`, `deepseek-flash`, `gpt-4o-mini-tts` → **`gpt-realtime-2.1-mini`** (the old id is **deprecated, shutdown 6 Jan 2027**) | Presets only — they do not change any live route, but `gpt-4o-mini-tts` and `gpt-4o-transcribe` are deprecated ids a tenant could still pick. |

---

## 3. Cross-provider summary — current vs latest

| Provider | Current model in this project | Latest available (20 Oct 2026) | Gap |
| --- | --- | --- | --- |
| OpenAI (live voice) | `gpt-live-1.1` (rollback `gpt-live-1`, shuts down 1 Jun 2027) | `gpt-live-1.1` | **None — current, live test pending (5 Dec 2026)** |
| OpenAI (Realtime API) | not used | `gpt-realtime-2.1`, `gpt-realtime-2.1-mini` | n/a |
| OpenAI (text) | `gpt-6.1-sol` | `gpt-6-astra` (flagship), `gpt-6.1-sol`, `gpt-6-sol`, `gpt-6-luna`, `gpt-5.6-{sol,terra,luna}` | **None — current** (Astra is 5x the price and not a drop-in) |
| OpenAI (GPT-4 family) | `gpt-4o`, `gpt-4o-mini` as fallback hints and admin presets | `gpt-6-luna` | **Deprecated — 14 Jan 2027** (fallbacks and presets only, no live route) |
| OpenAI (audio chat) | `gpt-audio-1.5` | `gpt-audio-1.5` | **None — current** |
| OpenAI (STT) | `whisper-1` | `gpt-transcribe`, `gpt-live-transcribe`, `gpt-realtime-whisper` | **Deprecated — 26 Feb 2027** |
| OpenAI (TTS) | not used (`gpt-4o-mini-tts` only as an admin preset) | `gpt-realtime-2.1-mini` | **Deprecated — 6 Jan 2027** (preset only) |
| Anthropic | `claude-opus-5-5`, `claude-sonnet-5-5`, `claude-haiku-5-5`, `claude-fable-5-1` | the same four | **None — current** |
| Google Gemini (text) | `gemini-3.5-flash` | `gemini-3.8-flash`, `gemini-4-argon` | **Behind by 3 flash generations** |
| Google Gemini Live | `models/gemini-4-live` | `models/gemini-4-live` | **None — current** |
| Z.AI / GLM | `glm-5.3-flash`, `glm-5.3` | `glm-5.3-flash`, `glm-5.3` | **None — current** |
| Mistral (OCR) | `mistral-ocr-latest` | `mistral-ocr-latest` (4.1) | **None — current** |
| Voyage AI | `voyage-4-large` | `voyage-4-large` | **None — current** |
| DeepSeek (via OpenCode Go) | `deepseek-v4.1-flash` | `deepseek-v4.1-flash` | **None — current** |
| Kimi / Moonshot (via OpenCode Go) | `kimi-k3`, `kimi-k2.7-code`, `kimi-k2.6` | `kimi-k3` | **None — current** |
| TypeSafe Jev | `jev-1.13.0` | `jev-1.13.0` (stable); `jev-1.14.0` as `jev-preview` | **None yet** |
| ElevenLabs (TTS) | `eleven_multilingual_v2` | `eleven_v4` / `eleven_v4_turbo` / `eleven_flash_v2_5` | **Previous generation** |
| ElevenLabs (STT) | `scribe_v2_realtime` | `scribe_v2_realtime` (+ new `scribe_v2_medical`) | **None — current** |
| OpenCode Go (others) | `glm-5.3-flash`, `glm-5.3`, `glm-5.2`, `kimi-*`, `longcat-2.0`, `mimo-v2.6-*`, `hy3`, `hy4-preview`, `space-bunny`, `step-5-preview-free` | `longcat-2.5-preview-free` is newer than `longcat-2.0`; `step-5-preview-free` is the newest entry; no `mimo-v2.7` found | Minor — `longcat-2.0` → `longcat-2.5-preview-free` only |

---

## 4. Recommended actions

Each is an **owner decision**: they touch a live route or a scoring path, and the saved AI pipeline order is written
only through `AiPipelineStore`. None may be applied by an agent without the owner's explicit say-so.

### Action A — `whisper-1` / `gpt-4o-transcribe` deprecated (shutdown 26 Feb 2027)

- **Where:** the `whisper-asr` registry row (seeded by both `CoreAiProviderSeeder` and `AiVoiceProviderSeeder`),
  `Speaking:Whisper:Model`, `Conversation:WhisperModel`, `PronunciationOptions`, `RuntimeSettingsProvider`,
  `AiFeatureRouteResolver`, `OpenAiWhisperSpeakingProvider`.
- **Replace with:** `gpt-transcribe` for file/batch transcription and `gpt-live-transcribe` for low-latency streaming.
  `gpt-realtime-whisper` is the Realtime-API streaming option.
- **Risk:** the STT path feeds **Speaking transcription and pronunciation scoring**, so a change there needs the
  owner's manual QA before it ships. Note that `gpt-transcribe` and `gpt-live-transcribe` are newer models with a
  different request surface than `whisper-1` — this is a code change, not a string swap.
- **Deadline:** 26 Feb 2027.

### Action B — `gemini-3.5-flash` → `gemini-3.8-flash`

- **Where:** `AiPipelineDefaults.GeminiModel`, the `gemini-text` registry row, `AiProviderRegistry`'s Gemini
  adapter, `gemini-pronunciation-audio`, `PronunciationOptions`, `RuntimeSettingsProvider`,
  `WritingPaperVisionReader`, `PlacementRatingService`.
- **Why:** `gemini-3.5-flash` is a legacy alias that now **auto-routes to `gemini-3.6-flash`**; `gemini-3.8-flash`
  is the newest flash (2 Sep 2026). `gemini-4-argon` (Oct 2026) is the new flagship — 1M unified context, intro
  pricing $2/$10 until 30 Nov 2026 then $4/$20, **not on the free tier**.
- **Risk:** the Gemini hop is the **final fallback of the Writing and Speaking grading stages**, and the
  `gemini-pronunciation-audio` row feeds **pronunciation scoring**. `gemini-4-argon` is a larger behaviour change
  than the flash bump and should not be swapped in at the same time as the flash bump.
- **Note:** changing the constant changes only the *built-in default* for a fresh install; the **live saved order is
  authoritative** and is changed in the admin Pipeline page (`/v1/admin/ai/pipelines`) as a new audited version.

### Action C — `eleven_multilingual_v2` → the `eleven_v4` family

- **Where:** `AiVoiceProviderSeeder` (the `elevenlabs-tts` row) and `ConversationOptions.ElevenLabsModel`.
- **Options (from ElevenLabs' own model page, 20 Oct 2026):** `eleven_v4` (most emotive, 90+ languages, 10k
  characters, **Text to Dialogue API**), `eleven_v4_turbo` (~100 ms median, realtime voice agents, 90+ languages,
  **Text to Dialogue WebSocket**), `eleven_flash_v2_5` (~75 ms, 32 languages, 40k characters, 50% cheaper per
  character — the documented pick for realtime conversational applications).
- **Risk:** the request surface differs — `eleven_v3`+ and the v4 family moved to the Text-to-Dialogue endpoint, so
  this is a code change, not a string swap. `eleven_multilingual_v2` also normalises numbers better than the Flash
  models, which matters for anything that reads phone numbers or dates aloud.
- **Bonus to evaluate:** `scribe_v2_medical` (batch STT, clinical fine-tune, ~35% fewer errors on clinical audio than
  `scribe_v2`, same request shape and price, HIPAA-eligible with a BAA) as a candidate for Speaking dictation.

### Action D — the `gpt-4o` family → `gpt-6-luna` (shutdown 14 Jan 2027)

- **Where:** `AiFeatureRouteResolver`'s non-Anthropic fallback hints (`gpt-4o`, `gpt-4o-mini`) and the admin UI
  presets (`app/admin/ai-providers/page.tsx`: `openai`, `openrouter`, `azure-openai` → `gpt-4o`; `copilot` →
  `gpt-4o-mini`).
- **Why:** OpenAI deprecated the dated `gpt-4o` / `gpt-4o-mini` / `gpt-4.1` snapshots on 14 Oct 2026; they shut down
  on **14 Jan 2027** with `gpt-6-luna` as the recommended replacement ($0.10 in / $0.50 out per MTok).
- **Risk:** low — these are fallback hints and admin presets, not live routes. The plain `gpt-4o` alias is not on the
  deprecation list itself, so nothing breaks on the day; the point is to stop offering an id that is on its way out.

### Not recommended without an owner decision

- `gpt-6-astra` for the Codex reviewer: 5x the price of `gpt-6.1-sol`, no custom `temperature`/`top_p`, and tool
  calling needs the Responses API. `gpt-6.1-sol` is a current flagship-tier model and is not deprecated.
- `gemini-4-argon` on the grading path: see Action B — do it as a separate, later change from the flash bump.
- Prompt-to-voice custom voices for the live patient: a real capability, but it needs the owner to decide the
  patient voice set first, and the current named-voice pool is already approved.

### Observation (not changed): the live-voice cost estimate is stale

`AiCostBreakdownService.AssumedPerMinuteUsd` estimates **$0.12/min for OpenAI** and **$0.04/min for Gemini**. OpenAI's
published price for `gpt-live-1` and `gpt-live-1.1` is **$0.05/min** (billed per second) — the same figure
[docs/speaking/live-voice.md](../speaking/live-voice.md) already states — so the admin cost breakdown over-states live
voice cost by roughly 2.4x until an owner rate is entered. The Gemini estimate looks low against the published
per-token Gemini Live rates in the same doc ($0.27-0.35 per five-minute role-play, about $0.06/min).

Left unchanged on purpose: these are labelled "starting estimates … NOT provider billing", they never touch real
spend, and the owner overrides them per provider with the runtime setting
`ai_live_voice_rate_per_min:<provider>` (description `0.0500 | …`). The owner's figures beat any default, so this is
the owner's call, not an agent's.

---

## 5. How to re-verify this document

Each row was checked against a first-party page on 20 Oct 2026:

| Provider | Source |
| --- | --- |
| OpenAI models, Live API reference, changelog, deprecations | `developers.openai.com/api/docs/models`, `/api/reference/resources/live`, `/api/docs/changelog`, `/api/docs/deprecations` |
| Anthropic | `platform.claude.com/docs/en/about-claude/models` |
| Google Gemini text and Live | `ai.google.dev/gemini-api/docs/models`, `ai.google.dev/gemini-api/docs/live` |
| Z.AI / GLM | `docs.z.ai` release notes and model list |
| Mistral OCR | `docs.mistral.ai` |
| Voyage AI | `docs.voyageai.com` |
| DeepSeek | `api-docs.deepseek.com` |
| Kimi / Moonshot | `platform.kimi.ai` |
| TypeSafe Jev | `docs.typesafe.ai`, `typesafe.ai/blog` |
| ElevenLabs | `elevenlabs.io/docs/overview/models` |
| OpenCode Go / Console | `opencode.ai/docs/zen`, `opencode.ai/console/go` |

Re-check the **deprecation** column first: it is the only column that creates a deadline.

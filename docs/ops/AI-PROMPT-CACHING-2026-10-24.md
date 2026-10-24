# AI prompt caching and result caching (owner programme, 24 Oct 2026)

Purpose: spend less on AI and paid providers without changing a single grade. Every switch below is an admin setting
(Admin > Settings > All backend tunables, area names in brackets). A cache hit is not a provider call: it writes no
`AiUsageRecord`. Nothing here adds a quota or limit.

## Owner decisions that bind this work

- Writing and Speaking grading: **prompt (prefix) caching only**. A stored grade is never reused for a new submission
  (the older same-learner 24 h reuse only got a stricter key, `WritingSubmissionEvaluationPipeline.BuildReuseKeyHash`).
- Sami: **no shared answer cache**. Only its fixed prompt, tool list and embeddings may be cached.
- Anything behaviour-changing that cannot be proven offline ships **off**; the default is byte-identical to before.
- The Claude Max hop is never skipped, reordered or switched off by cache logic; `AiPipelineStages` is never written.

## Where to look

Admin > AI Pipelines > Monitoring > **Cache** tab: per feature, route and model it shows calls, uncached / written / read
tokens, hit ratio, estimated saving, "writes without reads", the share of repeated identical requests, result-cache hits
(`ServedCount`, labelled estimate) and the share of calls that really reached the paid Anthropic API. Claude Max and Codex
rows are "not attributable" (they measure the CLI's own prompt) and never enter the saving figure. The daily cost report
model carries the same numbers as `CacheSavings`.

Admin > AI Providers > **Test prompt cache** (per provider row, not for Claude Max / Codex rows): sends one fixed prompt
twice and reports which field the vendor used to say it cached it. Admin click only, never scheduled, never in CI.

## Layers and their settings

| Layer | What it does | Settings (default) |
| --- | --- | --- |
| Accounting | Cache write/read tokens are carried through the gateway, parsed for OpenAI-compatible, DeepSeek, Responses and Gemini, and priced. | `ai.cache.cached_input_percent_by_provider` (blank = 100), `ai.rate.<model>.cache_write_per_1k`, `.cache_read_per_1k` |
| Anthropic markers [AI prompt cache] | One marker on the system block; optional history and tools markers. | `ai.prompt_cache.enabled` (on), `.excluded_features` (conversation.reply, .opening, .evaluation), `.history_breakpoint` (off), `.tools_breakpoint` (off), `.legacy_beta_header` (on) |
| 1-hour lifetime | Features whose calls are more than 5 minutes apart pay one 2x write per hour instead of a 1.25x write per call. Priced per call; a 400 about `ttl` retries once at 5 minutes. | `ai.prompt_cache.long_ttl_features` (empty = off), `ai.prompt_cache.write_1h_multiplier` (2.0) |
| Grading user-prefix marker | Splits the first user message of a grade after the part that is identical for every candidate on the same task / card. Paid Anthropic API only (Max and Codex hops are not touched). | `ai.prompt_cache.user_prefix_features` (empty = off; use `writing.grade`, `speaking.grade`) |
| Role-play layout | Moves scenario, turn, timers and transcript from the instructions to the user message so the role-play prefix is stable. | `conversation.prompt_context_placement` (`system`; set `user` after trying one role-play) |
| Result cache | Expired entries are replaced and swept; hit counts batched. | `ai.result_cache.enabled` (on), `.epoch` (1), `.hit_flush_seconds` (30) |
| Gateway result cache | Allow-listed, non-grading, non-credit, tool-free features only; sits after every gate. | `ai.result_cache.features` (empty), `.ttl_hours` (168), `.user_scoped_features` (recalls.revision_plan), `.extra_excluded_fragments` |
| OCR cache [AI OCR cache] | Platform content only (Listening Part A/B/C, script repair, admin content PDFs). Learner / staff documents and handwriting never use it. | `ai.ocr_cache.enabled` (on), `.days` (365), `.epoch` (1) |
| Speech audio cache [AI speech audio cache] | Listening segment audio keyed by voice, model, settings, dictionary version and text. Re-synthesising an unchanged transcript is a fresh take. | `ai.tts_cache.enabled` (on), `.max_chars` (2000), `.min_ms_per_letter` (25), `.epoch` (1) |
| Speech usage rows | ElevenLabs Listening calls now write one usage row each (a hit writes none). | `ai.tts_usage.cost_per_1k_chars_usd` (0.30, an estimate: enter the real rate) |
| Part A verdict cache | Advisory per-gap verdicts for an identical answer on the same gap. The mark is unchanged. | `ai.listening_parta_verdict_cache.enabled` (off), `.ttl_days` (30) |
| Jev review skip | The Reading reasoning batch no longer buys a Jev review nobody reads. | `ai.jev.response_review_excluded_templates` (the Reading reasoning templates) |
| Sami | Stable-first prompt layout, coarse history trim, document pin; classifier "no match" memory; voice re-delivery reuse. | `sami.prompt_layout` (`legacy`), `ai.assistant.history_trim_step` (0), `ai.assistant.task_compaction_target_percent` (100), `sami.document_page_pin_turns` (0), `sami.classifier_negative_cache_minutes` (0), `sami.voice_redelivery_reuse_enabled` (off) |
| Reading reasoning | Shared exam text first, one Max account per part. | `reading.reasoning_prompt_layout` (`question_first`), `reading.reasoning_account_pin` (`question`) |
| HTTP | Replies of the role-play partner are cached by the browser. | `conversation.media_cache_max_age_days` (30, 0 = off) |

Also fixed (no switch): deterministic tool order, expired result-cache rows replaceable and swept, stricter Writing reuse
key, Paper-Based keeps the paid second read, the browser no longer replays slow paid AI requests, a failed role-play
evaluation is retried (bounded by `worker.job_max_retries`) and then offered "Try again" instead of being stored as a zero,
the pronunciation fallback feedback is marked, the explanation cache key is complete, Paper-Based Requeue has an optional
"Keep pages that were already read".

## How to turn things on (after reading the Cache tab)

1. **Grading prefix**: if the Cache tab shows the same task or card graded several times within the cache lifetime, add
   `writing.grade` and `speaking.grade` to `ai.prompt_cache.user_prefix_features`. If grades for the same task are more than
   5 minutes apart, also add the codes to `ai.prompt_cache.long_ttl_features`.
2. **1-hour lifetime for the system prompt**: a line with many "writes without reads" over several hours and calls spaced
   more than 5 minutes apart belongs in `ai.prompt_cache.long_ttl_features`. Judge over hours, not minutes.
3. **Role-play**: try one role-play and one end-of-session evaluation, set `conversation.prompt_context_placement` to `user`,
   then look for `conversation.reply` cache reads.
4. **Sami**: run the Test prompt cache button on the serving provider first. Only a provider that reports cached tokens
   benefits. After switching `sami.prompt_layout` to `stable_prefix`, run the admin Sami **live run** on a test learner (the
   self-check calls no model and cannot validate a prompt layout).
5. **Result cache**: only if the Cache tab's "repeated identical request" share is high for a non-grading feature, add its
   code exactly as the usage pages show it to `ai.result_cache.features`.

## Deliberately not cached

Writing and Speaking grades and reviews, Model Answers and sample letters in any grader input, Sami free-form answers and
all deterministic navigation / entitlement answers, learner speech and handwriting across learners, failures and refusals,
readiness / performance / progress endpoints (computed live), deterministic Listening and Reading marking.

## Known gaps

- The ElevenLabs "new take" is implicit (re-synthesising an unchanged transcript); there is no dedicated control.
- A bad first OCR read of a platform PDF is reused until the repair path refreshes it or `ai.ocr_cache.epoch` is raised.
- Stored TTS audio is never deleted automatically.
- Speaking audio-judge evidence reuse (WP-23) is not built: no per-session store that account erasure covers exists.
- Lazy re-validation of Reading reasoning rows, the OpenCode history rewrite guard, sidecar cache counts, placement retry
  backoff and the embedding cleanups were left out on purpose (see the session notes in memory).

# Admin-configurability backlog

Owner directive 2026-10-23 (PERMANENT, no exceptions): every backend tunable is editable from the admin panel UI. Rule text:
`AGENTS.md` ("EVERYTHING ON THE BACKEND IS ADMIN-PANEL CONFIGURABLE"). Guard: `scripts/admin/verify-admin-configurable.mjs`
(run by `pnpm run ship:gate`) fails on any NEW `IConfiguration`/env read; the 62 legacy reads are frozen in
`scripts/admin/admin-configurable-baseline.json`, which only shrinks. Hard-coded constants are not detectable, so they stay a
review rule.

Source: read-only audit of 23 Oct 2026 (159 entries, about 600 underlying keys: 35 high, 78 medium, 46 low). Line numbers are
approximate. Pattern for each conversion: `RuntimeSettingsRow` column + hand-authored migration + snapshot +
`IRuntimeSettingsProvider` record + `AdminRuntimeSettingsEndpoints` Apply/Contracts/Response + `app/admin/settings` types/fields/defaults
(template: `20270219090000_AddClaudeMaxFallbackAndReadingReasoningSettings`), or the matching existing admin page. Remove the
config/env read and delete its line from the baseline in the same commit. Mark a row **DONE** here when it ships.

Already done: Claude Max retry (switch, model, effort, accounts, token budget, exclusions) and Reading reasoning batch (switch,
accounts, model, effort, parallelism, pass size, minutes per pass): Admin > Settings > AI Gateway.

## Status (23 Oct 2026): converted

Mechanism: `Services/TunableConfig/Tunables.*.cs` (one registry, table `AdminTunables`, page Admin > Settings > All backend tunables, live in about 20 s,
startup-bound values load through `TunableBootstrap.Preload` and say 'restart needed'). About 1,120 tunables are declared; every audited area below is DONE
except the 'Left in code on purpose' list. Owner decisions taken 23 Oct 2026: token request-parameter fields stay (everything configurable); the previously held
items (WR-09 release window, WR-10 unrestricted accounts, CS-05 extraction budget, SP-10 evidence/calibration gates, SP-11 booking policy) are now tunables;
AI credit prices: the admin AiCreditCosts table wins (in-code numbers are only the default for a missing/disabled/zero row); AI-26 seeder no longer overwrites
the admin's Anthropic model list.

Left in code on purpose (not tunables): secrets, tokens, keys, connection strings, file paths, internal service URLs (WritingAi sidecar URLs, OwnerAgent BaseUrl),
infrastructure (OET_RUN_MODE, DOTNET_*, TESSDATA_PREFIX, CODEBASE_INDEX_ROOT), ids (DeviceAttestation project/package/team/bundle), seed-only env (ZAI__*),
OetScoring pass marks and scoring formulas, rulebook/clinical rules, the 180-day access ceiling, exam structure constants, security invariants (SSRF logic,
token signing, anti-extraction detectors), provider-required request parameters inside diagnostics, the Mistral OCR model pin (owner rule), and
the two fixed 2026 owner-schedule dates (retired seeds). The remaining entries in scripts/admin/admin-configurable-baseline.json are exactly these plus
sections already backed by RuntimeSettings, and four startup values that keep the deployment value as their built-in default (CORS origins, proxy,
Swagger, Sentry release/profiles).

Closed 23 Oct 2026 (final pass): list-valued deployment settings (fleet CIDRs, audio types, Writing backoff, credit-alert ladder) fall back to their indexed arrays; the AI assistant's circuit-breaker, backup-retention, write-size and command-timeout Runtime Settings fields are read by the code (the dead failure-window field was removed from the admin page); the Speaking exam credit price stays informational (the ledger charges per card, owner decision).

## Owner decisions (resolved 23 Oct 2026: all now tunables or admin-table driven, see Status above)

WR-09 15-minute Writing result-release window; WR-10 five unrestricted Writing accounts ("immutable on purpose");
CS-05 Sami anti-extraction budget; SP-10 Speaking evidence/calibration gates (scoring-class?); SP-11 PDF-mandated booking policy;
BL-06 AI credit prices (duplicates the admin `AiCreditCosts` table: pick one source); AI-26 boot seeder that overwrites admin edits
of `anthropic.AllowedModelsCsv` and the Mistral OCR model (admin must win).

## Wave plan (high priority first, then medium, then low)

1. AI core: AI-02 AI-04 AI-09 AI-10 AI-12 AI-16 AI-17 AI-21 AI-23 AI-25 AI-26, then AI-01 AI-05..AI-08 AI-11 AI-13..AI-15 AI-18..AI-20
   AI-22 AI-24 AI-27..AI-34
2. Writing + Speaking + Placement: WR-01..WR-08 WR-11..WR-13, SP-01..SP-09 SP-12, PL-01..PL-08
3. Reading + Listening + Content: RD-02..RD-09, LS-01..LS-15, CP-01..CP-07
4. Billing + Sami + Workers: BL-01..BL-05 BL-07..BL-09, CS-01..CS-10, WK-01..WK-11
5. Security + email + storage + other: SEC-01..SEC-15, EN-01..EN-06, ST-01..ST-05, OT-01..OT-05

## Inventory (ID, what, default, priority)

### AI gateway and pipelines
AI-01 operation coordinator switch + replay window (true / 300 s / 5 rounds) M-H; AI-02 base spend ceilings ($30/day and $400/month
scoring, $1 and $10 interactive, $30 platform day cap, $50 month fallback) H; AI-03 per-call budget hold ($0.10) M; AI-04 platform
AI concurrency gate (5) H; AI-05 retry policy (3 retries, 1 schema repair, 30 s Retry-After cap) M; AI-06 circuit breaker (5 min open,
20 min probe, 60 s window, threshold 5) M; AI-07 operation worker/leasing (batch 10, lease 30 min, poll 2 s) M; AI-08 raw response
retention (7 days) M; AI-09 grading max_tokens (128,000) H; AI-10 grading effort fallback ("high") and grading feature list H;
AI-11 provider HTTP timeouts (300 s, Gemini 5 min, 30 min) M; AI-12 OpenCode lane (capacity 8, queue 90 s, call 100 s, token floor
16,384, ceiling 65,536, retry ladder) H; AI-13 OpenCode streaming switch + 10 min deadline M; AI-14 `OET_INTERNAL_AI_HOSTS` SSRF
allow-list M; AI-15 probe/validator timeouts L; AI-16 shared reviewer options (concurrency 3, queue 45 s, Codex 2x300 s, API 1x240 s,
fallback "anthropic"/"claude-opus-5-5") H; AI-17 API credit guard (reserve $20, floor $5, ladder, guard flag, display-only today) H;
AI-18 credit probe cache (360 min) L; AI-19 subscription pool (cooldown floor 5 min, refresh 45 s, probe 5 s) M; AI-20 pipeline
schedule worker intervals and the two fixed 2026 owner-schedule dates M; AI-21 per-model price rate card (13 Claude models) H;
AI-22 cost breakdown service windows L; AI-23 Sami OpenCode plan monthly budgets and shares H; AI-24 AI monitoring thresholds M;
AI-25 TypeSafe/Jev (about 41 knobs, GET-only admin) H; AI-26 CoreAiProviderSeeder boot overwrite H; AI-27
`Features:AllowProductionMockProviders` M; AI-28 `ANTIGRAVITY_GATEWAY_ROUTES_ENABLED` M; AI-29 assistant role defaults M; AI-30
assistant temperature/tokens/learner model list M; AI-31 index exclude patterns L; AI-32 assistant hub limits L; AI-33 indexer
timings L; AI-34 route benchmark runner L.

### Reading
RD-01 DONE (env AND removed); RD-02 reasoning worker cadence (2/45/20 min) M; RD-03 reasoning attempts/retry/thresholds M;
RD-04 `Reading:AuthoredVariantRemark:Enabled` L; RD-05 extraction call temperature/tokens M; RD-06 Q&A/explanation calls M;
RD-07 attempt-expire worker L; RD-08 item-analysis thresholds L; RD-09 attempt limits L.

### Listening
LS-01 `Listening:PartAAiScoring:Enabled` (AI cost switch, false) H; LS-02 Part A worker and retry policy M; LS-03 Part A scoring
tokens M; LS-04 extraction call tokens M; LS-05 script transcription (enabled, parallel papers, calls per section, store gates,
inline audio size, cycle) H; LS-06 script audio audit M; LS-07 script repair M; LS-08 script maintenance L; LS-09
`Listening:AuthoredVariantRemark:Enabled` L; LS-10 audio transcriber model ids (gemini-text / gemini-3.5-flash / whisper-1) H;
LS-11 TTS job worker M; LS-12 `Listening:TtsProvider` M; LS-13 attempt-expire worker L; LS-14 explanation/Q&A calls M; LS-15 TTS
pacing L.

### Writing
WR-01 grade chain (attempt seconds 420/150/420, deadline 1200 s, retries, backoff, holds) H; WR-02 reviewer policy numbers H;
WR-03 reviewer call (gpt-6.1-sol, fallback claude-opus-5-5, 12,000 tokens) H; WR-04 evaluation call (16,000 tokens, fallback
model) H; WR-05 model-answer/semantic-validator pins H; WR-06 prompt-template registry (10 templates: model, temperature, tokens) H;
WR-07 other Writing AI calls M; WR-08 Writing crons M; WR-09 result-release window (OWNER DECISION) M; WR-10 unrestricted accounts
(OWNER DECISION) M; WR-11 paper workers M; WR-12 `WritingAi:*` weekly cap and sidecar URLs M; WR-13 OCR upload caps L.

### Speaking and conversation
SP-01 `Speaking:Grading:*` (largely superseded by the pipeline stage: confirm and remove) M; SP-02 audio assessment model/limits H;
SP-03 live voice (about 22 fields: models, voices, role-play cap, timeouts, retention) H; SP-04 live voice probe/service timings M;
SP-05 live admission timings M; SP-06 compliance leftovers (audio retention 365, consent text, disclaimers) M; SP-07 Speaking AI
temperatures/tokens H; SP-08 Speaking workers M; SP-09 pipeline timing M; SP-10 evidence/calibration gates (OWNER DECISION) L;
SP-11 booking/no-show policy (OWNER DECISION) M; SP-12 conversation/realtime limits M.

### Placement
PL-01 AI pins (DeepSeek V4.1 Flash max, MiMo listener, audio fallback) H; PL-02 token budgets and deadlines H; PL-03 productive
service timing M; PL-04 workers M; PL-05 `ASSESSMENT_READINESS_GATE` M; PL-06 limits L; PL-07 ops thresholds L; PL-08 audio studio L.

### Billing and entitlements
BL-01 reconciliation worker (`Billing:Reconciliation:*`) M; BL-02 dunning schedule H; BL-03 churn model M; BL-04 billing worker
cadence M; BL-05 supported currencies M; BL-06 AI grading credit prices (OWNER DECISION: duplicates `AiCreditCosts`) H; BL-07 billing
leftovers L; BL-08 cart/quote/access timing M; BL-09 free-tier caps (2 Writing, 1 Speaking, Grammar 3/week) H.

### Content and PDF
CP-01 text-extraction worker M; CP-02 PDF/OCR thresholds M; CP-03 fixed OCR chain M; CP-04 upload caps outside `ContentUpload` L;
CP-05 PDF rate limits M; CP-06 content staleness job M; CP-07 bulk/search caps L.

### Companion and Sami
CS-01 intent classifier M; CS-02 matching thresholds H; CS-03 indexing workers M; CS-04 retriever weights M; CS-05 extraction budget
(OWNER DECISION) M; CS-06 live run L; CS-07 voice L; CS-08 memory/calendar L; CS-09 free trial limit (10 messages) H; CS-10 caches L.

### Workers and jobs
WK-01 `BackgroundJobProcessor` cadences H; WK-02 scheduling extras L; WK-03 auth data retention M; WK-04 cleanup workers M;
WK-05 AI cost workers L; WK-06 `RemoteJobs:*` (about 30 knobs) M; WK-07 `Performance:UserStateCache:*` M; WK-08 run-mode switches L;
WK-09 vocabulary audio worker M; WK-10 short-cycle workers L; WK-11 cache TTLs L.

### Email and notifications
EN-01 notification inbox retention M; EN-02 maintenance-job thresholds M; EN-03 reminder schedules M; EN-04 delivery caps L;
EN-05 admin alert thresholds L; EN-06 notification proof harness L.

### Storage
ST-01 `Storage:MaxUploadBytes` and audio types M; ST-02 MIME lists L; ST-03 LiveKit egress extras L; ST-04 transfer chunks L;
ST-05 signed-URL/playback TTLs M.

### Security and rate limits
SEC-01 AI per-user rate limits (scoring 2/min, interactive 6/min and 50/day, ...) H; SEC-02 auth/payment limits H; SEC-03 Writing
limits H; SEC-04 generic limits M; SEC-05 login/OTP/MFA M; SEC-06 pairing/attestation TTLs L; SEC-07 sign-in risk M; SEC-08 trusted
devices M; SEC-09 `DeviceAttestation:*` M; SEC-10 `OwnerAgent:*` L; SEC-11 startup web config (CORS, proxy, Swagger) L; SEC-12
sponsor/expert override flags (restart needed) M; SEC-13 concurrent distinct videos M; SEC-14 Sentry release/profiles L; SEC-15 IP
intelligence L.

### Other
OT-01 learner engagement (daily plan, streaks, XP, Elo) M; OT-02 mock/readiness L; OT-03 expert/review ops (literal SLA 48/12 h
bypassing the admin SLA fields) M; OT-04 ingestion/pagination L; OT-05 seed/bootstrap flags L.

## Risks

AI-17, AI-16, WR-02 and AI-26 are tuned to live owner directives: converting them changes runtime behaviour, so keep the stored
default equal to today's value and verify in the admin UI after the deploy. A hand-authored migration is checked only by the
`Build images` compile and EF model check; apply columns additively (nullable) and never rename.

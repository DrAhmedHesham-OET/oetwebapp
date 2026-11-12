# AI Command Centre: discovery and gap report (WS-0)

Specification: *OET AI Command Centre, Complete Engineering Scope and Acceptance Specification v2.1* (12 Nov 2026).
Method: read-only inspection of this repository by four independent passes (AI platform, Writing, Speaking, Reading/Listening and
library). Statuses are EXISTING / PARTIAL / NEW / UNKNOWN as the spec asks. Nothing in this report was tested against production
accounts: items that need a live provider account, a production export or your decision are marked UNKNOWN or OWNER.

Nothing named "AI Command Centre" existed before 12 Nov 2026. Most building blocks did.

## DISC-01 Live Speaking runtime (ElevenLabs Agents versus custom)

- **Finding:** the live runtime is native speech-to-speech, **not** ElevenLabs Agents and not an STT, LLM, TTS chain. OpenAI GPT-Live
  (`gpt-live-1`, WebRTC) is primary; Gemini Live (ephemeral token plus WebSocket) is the fallback. There is no `agent_id`,
  `dynamic_variables` or ConvAI code in the repository.
- **Where:** `Services/Speaking/LiveVoiceService.cs` (`BuildInstructions` builds the instructions on the server for every minted session),
  `Endpoints/LiveVoiceEndpoints.cs`, `hooks/useSpeakingRealtimeVoice.ts`.
- **Hidden facts:** `InterlocutorScript` (hidden patient card) goes server to provider only. It never reaches the learner projection.
- **Voice:** a 2x2 voice per provider chosen by patient gender and age band (tunables). There is **no per-card voice** (NEW).
- **Consequence for the spec:** SPEAK-RT-02 (ElevenLabs dynamic variables) does not apply. SPEAK-RT-03 (compose the prompt server-side
  at session start) is what already happens. Per-scenario voice assignment needs a live-voice provider decision (OWNER).
- **Sessions:** pinned to a rulebook version; the persona is re-read from the current card on every mint (so SPEAK-RT-04 needs card
  versioning, which does not exist: `PublishedRevisionId` is always `-r1`).

## DISC-02 Writing Assessment code path

- Candidate grading: `WritingSubmissionEvaluationPipeline` -> `WritingGradeChain` (saved order in `AiPipelineStages`) -> reviewer
  (`WritingGradeReviewer`, `SharedReviewerRunner`). Prompts are code (`AiGatewayService.BuildGroundedPrompt`,
  `WritingRev8HouseStyle.CandidateGradingRules`). Reports in `WritingAssessmentReportV11`.
- Word counts differ on purpose: candidate grading splits on whitespace; the Model Answer gate (`WritingModelAnswerWordCounter`) counts
  words and keeps hyphens/apostrophes inside a word. A single "exact platform convention" needs your decision (OWNER).
- Rule classes: the spec's OFFICIAL_CRITERION / HOUSE_STYLE / UNVERIFIED do not exist by those names. Registry rows carry `authority`
  (OET_OFFICIAL, DR_HESHAM_DIRECT, GENERAL_ENGLISH_VALIDATED, PROFESSION_RESOURCE) and `WritingRuleProvenance` sets candidate behaviour.
  There is no "unverified" state (NEW).
- **Not touched by this build.** Candidate marking stays exactly as it is until you adopt a bundle.

## DISC-03 Content tables

- Writing: `WritingScenario` + flat numbered `WritingScenarioStructuredSentence` rows + `WritingTaskModelAnswer` (1:1) +
  `WritingModelAnswerSignOff`; `ContentPaper` projects one way into the scenario. No sections, tables or page provenance (PARTIAL).
- Speaking: `RolePlayCard` (candidate card) + `InterlocutorScript` (hidden card), `SpeakingMockSet`, `SpeakingExamSession`.
- Reading/Listening: `ContentPaper`/`ContentPaperAsset`/`MediaAsset`; `ReadingQuestion`, `ListeningExtract`/`ListeningQuestion` with
  `TranscriptSegmentsJson` and per-question evidence times.

## DISC-04 Admin system

- Framework: Next.js admin under `app/admin`, one registry (`lib/admin/registry.tsx`), hubs with tabs (`components/admin/hub-tabs.tsx`).
- Auth: policy-based (`HasAdminPermission`), string permissions per admin. Built-in roles in `Security/AdminRoleCatalog.cs`.
  The spec's three roles map to: Super Admin = `system_admin`, Content Editor = new `aicc:edit`, Reviewer = new `aicc:review`.

## DISC-05 Background work

- `ai-worker` process (`OET_RUN_MODE=worker`), `AiCostBearingHostedServiceRegistration` (23 workers), durable AI operations
  (`AiOperationWorker`, `FOR UPDATE SKIP LOCKED`, idempotency indexes). No generic job/step engine for content production (NEW):
  built as `AiccJob` / `AiccJobStep`.

## DISC-06 Environments

- Production deploys only through the pipeline. A staging compose file exists but its referenced plan document does not. There is no
  in-app staging concept: the Command Centre adds logical Draft / Staging / Production pointers (the spec's fallback).

## DISC-07 ElevenLabs

- Clients: TTS (`ElevenLabsConversationTtsProvider`), realtime STT, Listening TTS (always the default voice), voice design admin
  endpoints (`VoiceDesignAdminEndpoints.cs`). **Account access, voice library rights and API permissions: UNKNOWN** (needs the owner
  account). Licence/consent records and per-persona presets: NEW.

## DISC-08 Anthropic and OpenAI

- Gateway (`IAiGatewayService`), providers (Anthropic, OpenAI-compatible, Gemini), capability probe, effort control, circuit breaker:
  EXISTING. Which models the production keys can call: **UNKNOWN** until the capability probe is run from the admin page.
  A typed JSON-schema output contract and a generic repair loop: PARTIAL / NEW.

## DISC-09 Reading and Listening readiness

- Confirmed: **no Reading or Listening generation agent exists.** Existing: paper import, manifests, validators, PDF-first upload,
  stored "Source Evidence & Reasoning" for Reading, Listening script parser, TTS job worker, post-submit click-to-seek player.
- Reusable now: manifest validators, `ListeningExtract` segment/speaker schema, ElevenLabs Listening TTS provider, import endpoints.

## DISC-10 Existing AI telemetry

- `AiUsageRecord` (one row per physical gateway call; tokens, cache, cost, latency, retry, provider request id), pricing resolver, spend
  caps (off by default), alert ladder. Live voice writes no `AiUsageRecord` (browser-reported usage). No job id or audio minutes on
  the record (the Command Centre ledger adds them).

## DISC-11 Storage, backups, retention, ownership

- Named Docker volumes, `IFileStorage`, nightly Postgres backup to Drive, restore scripts, `DataRetentionWorker`. No in-app config
  backup/restore. Repository is owner-controlled. A **tested restore before handover** (AT-X8) has not been run by this build (OWNER/OPS).

## Rules of this repository that shape the build

| Rule | Effect on the spec |
| --- | --- |
| No automated QA anywhere (owner directive 2026-10-06) | QA Lab, golden cases and planted-error tests are built as on-demand, admin-click product features, never in CI. Each needs a recorded carve-out. |
| Every backend knob is admin-configurable | New knobs are declared as tunables (`Tunables.AiCommandCentre.cs`). |
| No AI token quotas | Spend caps are dollar caps only and are off until set. No token limits anywhere. |
| $0 Writing rule (model answers) | Paid Writing generation/review needs your explicit decision. The Writing Factory ships with paid calls OFF (OWNER). |
| Candidate marking cannot change before staging acceptance and your release approval | Nothing here edits a candidate-facing runtime. Live Writing and Speaking agents are registered **observe only**. |
| Claude Max is never switched off by code; `AiPipelineStages` has one writer | The Command Centre never writes pipeline order. |

## Owner decisions register (open)

| # | Decision | Needed for |
| --- | --- | --- |
| D-01 | Lift the $0 Writing rule for Writing Factory generation and review? | WS-3, AT-W1..W3 |
| D-02 | Adopt pinned bundles in the live Writing Assessment and Speaking runtimes? | SIGN-05, AT-G1, AT-S6 |
| D-03 | One exact Writing word-count convention (hyphens, apostrophes, numbers) | WS-3 validators |
| D-04 | Live-voice provider for per-card voices (the live runtime is OpenAI/Gemini, not ElevenLabs) | WS-4 Voice Studio, AT-S3, AT-S4 |
| D-05 | Hidden planted-error cases (20 + 10 clean) and the Writing Golden Set | AT-W3, AT-X10 |
| D-06 | Reading and Listening rulebooks, blueprints, exemplars and activation approval | WS-5, WS-6, AT-R1+, AT-L1+ |
| D-07 | Production prompt and validator export for reconciliation | DISC-02, SIGN-06 |
| D-08 | Staging approach: logical pointers (built) versus a separate environment | AT-G1, AT-X8 |

# Map: Speaking

Rulebook loading and the provider-order rules are in [scoring-and-grounding.md](scoring-and-grounding.md).

## Rules and specs

- `docs/speaking/scoring.md` — **the** Speaking score authority: nine criteria, prompt and reviewer versions,
  `GraderVersion`, the raw /39 to /500 table, the Provisional rule, the Full Mock combined grade.
- `docs/speaking/grader-calibration.md` — expert blind marking and the owner-approved thresholds (never relax them).
- `docs/speaking/live-voice.md` — the live AI patient (providers, failover, consent, transcript).
- `docs/speaking/api-surface.md`, `docs/speaking/state-machines.md`, `docs/speaking/architecture.md` — routes, states, design.
- `docs/SHARED-CODEX-REVIEWER.md` — the reviewer queue shared with Writing.
- Dated records, history only: `docs/speaking/calibration-reports/`, `docs/speaking/PRD.md`, `docs/speaking/PROGRESS.md`,
  `docs/speaking/changelog.md`, `docs/speaking-corpus-reclassification-2026-09-09/`.

## Traps

- **Two different 0-500 projections.** The Speaking score is the raw /39 table (`SpeakingRawToReportedTable` /
  `SpeakingReportedScaled` in `backend/src/OetLearner.Api/Services/OetScoring.cs`, mirrored by `SPEAKING_RAW_TO_REPORTED`
  in `lib/scoring.ts`). The "mean 4.2 / 6 = 350" anchor in `docs/SCORING.md` is the AI Conversation advisory
  projection (`ConversationProjectedScaled`), not the Speaking score. The C# and TS tables must change together;
  the parity test that guarded this was deleted.
- **Provisional until calibrated.** A score is provisional unless its exact grader version and model are listed in
  `SpeakingCalibratedGraders` (decided by `SpeakingScoreLabel` in `OetScoring.cs`). The list is empty; only a passing
  validation run plus the owner's say-so plus a code change adds an entry. Frontend wording: `lib/speaking/score-label.ts`.
- **Grading order is the saved pipeline plan.** `backend/src/OetLearner.Api/Services/Speaking/SpeakingGradeChain.cs`
  runs the saved `speaking.grade` plan (built-in: paid API, Max pool, Gemini; `AiPipelineModels.cs`). The "L1 pinned
  Max, L2 default route" chain that `docs/speaking/scoring.md` and `docs/speaking/ai-providers.md` describe runs only
  when no pipeline store is wired; `backend/src/OetLearner.Api/Configuration/SpeakingGradingOptions.cs` is that fallback pin.
- `backend/src/OetLearner.Api/Hubs/ConversationHub.SpeakingRoleplay.cs` is legacy compatibility; live voice runs through
  `backend/src/OetLearner.Api/Services/Speaking/LiveVoiceService.cs`.

## Backend

- `backend/src/OetLearner.Api/Services/Speaking/SpeakingAiAssessmentService.cs` — the grader (`PromptTemplateId`
  constant is the current prompt version); `.Calibration.cs` and `.Combined.cs` beside it.
- `backend/src/OetLearner.Api/Services/Speaking/SpeakingGradeReviewer.cs` — the reviewer (±1 band merge).
- `backend/src/OetLearner.Api/Services/Speaking/SpeakingAudioEvidenceService.cs` — the audio judge; flag and minimum
  coverage in `backend/src/OetLearner.Api/Configuration/SpeakingAudioAssessmentOptions.cs`.
- `backend/src/OetLearner.Api/Services/Speaking/SpeakingGraderCalibrationMetrics.cs` — calibration thresholds.
- Versions stamped per assessment (`RubricVersion`, `PromptTemplateId`, `GraderVersion`):
  `backend/src/OetLearner.Api/Domain/SpeakingAssessmentEntities.cs`.
- Endpoints: `backend/src/OetLearner.Api/Endpoints/SpeakingSessionEndpoints.cs`,
  `backend/src/OetLearner.Api/Endpoints/SpeakingExamEndpoints.cs`, `backend/src/OetLearner.Api/Endpoints/LiveVoiceEndpoints.cs`,
  `backend/src/OetLearner.Api/Endpoints/SpeakingGraderCalibrationEndpoints.cs`.
- Rulebooks: `rulebooks/speaking/common/assessment-criteria.json` (band descriptors) and
  `rulebooks/speaking/<profession>/rulebook.v1.json`.

## Frontend

- `app/(learner)/speaking/page.tsx` — hub; `app/(learner)/speaking/exam/[id]/results/page.tsx` — Full Mock result.
- `components/domain/speaking/` — session, live voice and result components; `hooks/useSpeakingRealtimeVoice.ts`.
- Admin calibration: `app/admin/speaking/grader-calibration/` (marking pages; the index redirects to
  `/admin/review/calibration?view=graders` in `next.config.ts`).

## Manual tools (dispatch-only, never QA)

- `.github/workflows/speaking-grader-calibration.yml` with `scripts/speaking/grader-calibration.mjs` — the calibration run.
- `.github/workflows/speaking-audio-probe.yml` with `scripts/speaking/audio-probe.mjs` — release gate for the audio flag.

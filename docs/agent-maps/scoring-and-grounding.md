# Map: scoring, rulebooks and grounded AI

## Scores and pass marks

- `docs/SCORING.md` — the canonical rules (anchors, grade bands, invariants, country normalisation, UI wording).
- `lib/scoring.ts` and `backend/src/OetLearner.Api/Services/OetScoring.cs` — the only code allowed to compute a
  scaled score, grade or pass/fail. Never inline a threshold (`docs/adr/0002-scoring-via-canonical-helpers.md`).
- `docs/OET-RESULT-CARD-SPEC.md` and `lib/adapters/oet-sor-adapter.ts` — the Statement of Results card; do not restyle.

### Writing pass mark: three stages that look like a contradiction

| Stage | Behaviour | Where |
| --- | --- | --- |
| AI prompt context | The grounded prompt header names an applied pass mark; with no country it shows 350 / Grade B as context only | `ResolvePassMark` in `backend/src/OetLearner.Api/Services/Rulebook/AiGatewayService.cs`; `docs/RULEBOOKS.md` "Country-aware scoring inside the prompt" |
| Final pass/fail | No supported country means `Passed = null` with reason `country_required` / `country_unsupported`; never a default | `GradeWriting` in `OetScoring.cs`, `gradeWriting` in `lib/scoring.ts` |
| Learner pathway | Surfaces the country state instead of a verdict | `backend/src/OetLearner.Api/Services/Writing/WritingLearnerPathwayService.cs` |

The model's score is advisory; the pass/fail a learner sees always comes from the canonical helper.

## Rulebooks

- `docs/RULEBOOKS.md` — the rulebook system and the grounded-prompt anatomy.
- **Production text is not always the repo file.** `backend/src/OetLearner.Api/Services/Rulebook/DbBackedRulebookLoader.cs`
  (registered in `backend/src/OetLearner.Api/Program.cs`) serves the admin-published database version
  (Admin > Rulebooks, `app/admin/rulebooks/`) and falls back to the repo JSON only when no version is published.
  Assessment criteria, state machines and tables are always JSON.
- `rulebooks/<kind>/<profession>/rulebook.v1.json` — repo rulebooks; the version is the `"version"` field inside.
  Shared files live in `rulebooks/writing/common/` and `rulebooks/speaking/common/`. Schema: `rulebooks/schema/rulebook.schema.json`.
- `docs/rulebooks/` — the original OET rulebook PDFs the JSON was built from.
- `docs/canonical-rules/README.md` and `docs/canonical-rules/OET_AI_Rules_Master.jsonl` — the owner-rule registry (OA-xx rows).
- `lib/rulebook/index.ts` (frontend) and `backend/src/OetLearner.Api/Services/Rulebook/RulebookLoader.cs` — the only
  readers. UI and endpoints never read rulebook JSON directly.

## Grounded AI and provider order

- `backend/src/OetLearner.Api/Services/Rulebook/AiGatewayService.cs` — `BuildGroundedPrompt`; the gateway refuses
  ungrounded prompts (`docs/adr/0003-ai-via-grounded-gateway.md`, `docs/AI-USAGE-POLICY.md`).
- `backend/src/OetLearner.Api/Services/AiPipeline/AiPipelineStore.cs` — the single writer of the grading provider
  order. **The saved order in production (Admin > AI Pipelines) is the truth, not the code default.** Owner rules:
  the "Claude Max" section of `AGENTS.md`; operator guide `docs/ops/AI-PIPELINE-ADMIN-GUIDE.md`.
- `backend/src/OetLearner.Api/Services/AiPipeline/AiCreditGuard.cs` — the one permitted runtime demotion of the paid API hop.
- `docs/SHARED-CODEX-REVIEWER.md` — the one reviewer queue shared by Writing and Speaking.

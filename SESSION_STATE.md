# SESSION STATE

Session: gepa-placement-native-closure
Goal: Close the GEPA General English Placement Test for production (owner brief of 19 Oct 2026): merge the engine into the OET API as native C#, implement every P0/P1 journey item (goal, readiness check, tutorial, Save & Exit, two Speaking attempts, richer result, history), add the AI/cost audit, inventory matrix and gap analysis.
Mode: verify
Updated: 2026-10-20T14:00:00Z
Branch: main
HEAD: c80f6953e

<!--
The current run's working memory. This is layer 2 of three:
  1. AGENTS.md / .github/instructions/**  permanent rules
  2. SESSION_STATE.md + TASKS.json         this run        <- you are here
  3. VERIFICATION.md / git / Actions runs  objective truth

Rules
- Header keys are required, and `Mode` must be plan | execute | verify | blocked | done.
- The seven H2 sections below are required and the order is load-bearing
  (`pnpm run ax:check` enforces it).
- Never tick a gate without evidence. A `PASS` row needs a run id, a workflow
  file, or `local:<command>`. Record real runs with `pnpm run ax:record`.
- Keep it short. It is working memory, not a history file.
- Two sessions writing this at once? Take the newer `Updated:` block wholesale —
  do not hand-merge. The durable, merge-safe ledger is PROGRESS.md.
-->

## Objective

The standalone GEPA engine (Rust, gepa.polytronx.com) answered 502 in production, so the placement test could not run. The owner ordered it merged into this project and finished to the closure brief. The engine is now native C# under `Services/Placement/Engine/`, the frontend journey is completed, and `docs/PLACEMENT-NATIVE-ENGINE.md` carries the architecture, AI/cost audit, inventory matrix and gap analysis. Acceptance bar: Build images and Deploy production green for this SHA, live health ok; QA is the owner's.

## Acceptance criteria

- [x] AC-1 Native engine compiles in `Build images` (run 39316388942) and deployed (run 39317381539, readiness migrations ok); tables `PlacementEngineSessions`, `PlacementEngineReviewFlags`.
- [x] AC-2 Journey (live; owner QA pending): goal, readiness check, tutorial, Save & Exit, 2 Speaking attempts (server-counted), 3 Writing tasks, richer result, history with change since previous.
- [x] AC-3 Admin (live; owner QA pending): self-check, rater availability, sub-skill matrix, thin cells.
- [ ] AC-4 Owner UAT per `docs/PLACEMENT-REAL-DEVICE-CHECKLIST.md`: Pending, not tested.
- [ ] AC-5 Owner step: configure the Speaking rater row (`gemini-pronunciation-audio` key) so Speaking is scored automatically; without it responses queue for review.

## Decisions (do not revisit)

- D-1 The engine is native C# in the API; no fifth release component, no second repository, no service token.
- D-2 Goal is guidance only: it never changes difficulty, routing or scoring.
- D-3 Recording attempts per Speaking task: 2, counted server-side; only the submitted attempt is rated.
- D-4 Rating runs in the background on the direct AI path (`placement.*` feature codes); no provider configured means `pending_review`, never a simulated score. Human review only for unusable or non-informational-flag cases.
- D-5 Sub-skills are indicators (at least 2 items), never bands; "coherence"/"cohesion"/"register" stay inside the five scored traits (DEFERRED to calibration).

## Touched files

| Path | Change |
| --- | --- |
| backend/src/OetLearner.Api/Services/Placement/Engine/*.cs | new: native engine (models, rules, reporting, audio probe, seed bank, assessment + productive + rating services, EF store, recording store, retention worker, self-check) |
| backend/src/OetLearner.Api/Services/Placement/{PlacementGateway,PlacementHistory}.cs, Endpoints/PlacementEndpoints.cs, Program.cs | rewritten facade, new routes, richer history, DI |
| backend/src/OetLearner.Api/{Domain/PlacementEngineEntities,Data/LearnerDbContext.PlacementEngine}.cs, Data/Migrations/20270212090000_AddPlacementEngine.cs + snapshot | new tables |
| backend/src/OetLearner.Api/Data/Placement/** | item bank JSON + 52 mp3 |
| Domain/AiEntities.cs, Services/Rulebook/AiFeaturePolicyRegistry.cs, Services/AiManagement/AiCredentialResolver.cs, docs/AI-USAGE-POLICY.md | feature codes |
| components/placement/**, app/(learner)/placement-test/**, lib/api/{placement,admin-placement}.ts, register form, verify-email, admin placement panel | journey and admin UI |
| docs/PLACEMENT-NATIVE-ENGINE.md, PLACEMENT-REAL-DEVICE-CHECKLIST.md, PLACEMENT-ROLLOUT-HANDOFF.md, AGENTS.md | docs and rules |

## Verification gates

| Gate | Command / workflow | Evidence | Result |
| --- | --- | --- | --- |
| static gate | pnpm run ship:gate | local:ship:gate | PASS |
| build | build-images.yml | 39316388942 | PASS |
| deploy | production-deploy.yml | 39317381539 | PASS |

## Blockers

- None. Nothing was compiled or tested locally (owner directive 2026-10-06); the first compile is `Build images`.

## Next action

1. Owner: Admin > Placement > Run self-check (expect all green), paste a Gemini key on the `gemini-pronunciation-audio` row, then walk `docs/PLACEMENT-REAL-DEVICE-CHECKLIST.md` at https://app.oetwithdrhesham.co.uk/placement-test.

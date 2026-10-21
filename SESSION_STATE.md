# SESSION STATE

Session: gepa-placement-second-pass
Goal: Close what the 20 Oct placement closure left deferred wherever code and authored content can: content packs with whole-pack validation, parallel Language Systems / Reading / Writing / Listening / Speaking forms, a low-overlap retest policy with an exposure ledger, an accent-variant audio studio with human approval, and the Speaking dead end.
Mode: verify
Updated: 2026-10-21T00:02:57Z
Branch: main
HEAD: dd5756562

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

The owner ordered the placement specification implemented 100 percent ("LEAVE NOTHING BEHIND"). The first pass (20 Oct) closed the journey; this second pass closes what it named deferred wherever code and authored content can. New content ships as validated packs beside the approved pilot bank (never edited); retests prefer unseen content; the audio-dependent packs are held back until a person has listened to and approved a clip. Method 2.1.0-beta, routing and all scoring are unchanged; no AI provider is called. Acceptance bar: Build images and Deploy production green for this SHA, live health ok; QA is the owner's.

## Acceptance criteria

- [x] AC-1 Pack infrastructure, three live packs (`ls-blueprint-1`, `rd-parallel-1`, `wrt-form-b`), exposure ledger, retest selection and the audio studio compile and are live (Build images 39503520663, Deploy production 39504360112).
- [x] AC-2 Speaking set B `spk-form-b` (independently audited) is live but held back until its heard prompts have approved clips (Build images 39505440051, Deploy production 39506221644).
- [x] AC-2b Listening pack `lsn-parallel-1` (four independent audits, rewritten after each) is live, held back the same way (releases 4651da908 and 0df446162; final Build images 39511883359, Deploy production 39512521121).
- [x] AC-2c Owner order 2026-10-21 (approve and publish everything): the five packs carry `expert_signoff: owner_approved` and the audio card has a one-click "Make and approve every clip" run (`POST /v1/admin/placement/audio/bulk`); live in dd5756562 (Build images 39517800370, Deploy production 39518480778).
- [ ] AC-3 Owner UAT per `docs/PLACEMENT-REAL-DEVICE-CHECKLIST.md` (admin rows 14A.12-14A.17): Pending, not tested.
- [x] AC-4 Done in the admin on 2026-10-21 (owner logged in; agent drove Chrome): Beta only OFF (saved, verified after reload) and "Make and approve every clip" run once - 38 clips approved (19 British, 19 American), 0 waiting; Speaking set B and the Listening pack now serve. Gemini rater key still the owner's.

## Decisions (do not revisit)

- D-1 The pilot bank under `Data/Placement/seed` is never edited; new content is a pack (SHA-256 in `packs/index.json`, validated whole, one problem skips the whole pack and never affects readiness).
- D-2 A recording that does not exist is never served silent: pack Listening recordings and Speaking prompts wait for an approved clip (a person must listen; the server refuses approval without the listened confirmation).
- D-3 Speaking and Writing alternate sets mirror the pilot set exactly (type, turn, weight, delivery, traits, group); a route serves a Speaking set only when all its heard prompts have an approved clip.
- D-4 No accent is ever scored; grading is unchanged.

## Touched files

| Path | Change |
| --- | --- |
| backend/src/OetLearner.Api/Services/Placement/Engine/{PlacementContentPacks,PlacementPackGate,PlacementExposureWorker,PlacementAudioCatalog,PlacementAudioCatalogWorker,PlacementAudioStudioService}.cs | new: pack loader and gate, exposure worker, audio catalog, worker and studio |
| backend/src/OetLearner.Api/Services/Placement/Engine/{PlacementSeedBank,PlacementEngineModels,PlacementAssessmentService,PlacementProductiveService(.Review),PlacementEngineSelfCheck,PlacementEngineRegistration,PlacementReporting}.cs, Services/Placement/PlacementGateway.cs, Endpoints/PlacementEndpoints.cs | pack merge, task sets and forms, retest selection, same-stimulus mates, inventory, self-check, DI, routes |
| backend/src/OetLearner.Api/Data/Placement/packs/*.json | five content packs and their index |
| components/placement/placement-speaking-stage.tsx, lib/api/{placement,admin-placement}.ts, components/admin/review/panels/quality-placement-{audio-card,inventory-details,panel}.tsx | Speaking dead end; admin packs, sets, exposure and audio card |
| docs/PLACEMENT-NATIVE-ENGINE.md, PLACEMENT-CLOSURE-2026-10-20.md, PLACEMENT-REAL-DEVICE-CHECKLIST.md, AGENTS.md | docs, owner UAT rows and the pack rule |

## Verification gates

| Gate | Command / workflow | Evidence | Result |
| --- | --- | --- | --- |
| static gate | pnpm run ship:gate | local:ship:gate | PASS |
| build (packs, retest, audio studio) | build-images.yml | 39503520663 | PASS |
| deploy (packs, retest, audio studio) | production-deploy.yml | 39504360112 | PASS |
| build (Speaking set B) | build-images.yml | 39505440051 | PASS |
| deploy (Speaking set B) | production-deploy.yml | 39506221644 | PASS |
| build (Listening pack) | build-images.yml | 39510757607 | PASS |
| deploy (Listening pack) | production-deploy.yml | 39511386061 | PASS |
| build (Listening pack final fixes) | build-images.yml | 39511883359 | PASS |
| deploy (Listening pack final fixes) | production-deploy.yml | 39512521121 | PASS |
| build (bulk clip run, owner approval) | build-images.yml | 39517800370 | PASS |
| deploy (bulk clip run, owner approval) | production-deploy.yml | 39518480778 | PASS |

## Blockers

- None. Nothing was run or tested locally (owner directive 2026-10-06); the compile is `Build images`. The held-back packs wait for the owner's clip approval.

## Next action

1. Owner: paste a Gemini key on the `gemini-pronunciation-audio` provider row so Speaking is rated automatically, then walk `docs/PLACEMENT-REAL-DEVICE-CHECKLIST.md` (admin rows 14A.12-14A.17) at https://app.oetwithdrhesham.co.uk/placement-test.

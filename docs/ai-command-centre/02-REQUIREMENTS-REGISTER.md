# AI Command Centre: requirements register

One row per requirement of the v2.1 specification (12 Nov 2026), with a status, the evidence and the next step. This is the
"written matrix" of spec section 17. Nobody may mark a row verified without a recorded owner demonstration on staging; the status
words below therefore stop at BUILT (implemented, not yet demonstrated). No row in this register says VERIFIED or PASSED, and no acceptance test is recorded as passed.

**Status words:** BUILT = implemented in this repository, not yet demonstrated to you. EXISTING = already in the platform before this
work and reused. PARTIAL = some of it exists. PENDING-Mn = scheduled in milestone n, not built. PENDING-SOURCE = waits for material you
supply (Reading/Listening). OWNER = needs your decision or input. NEVER = deliberately not built (a rule forbids it).
**BUILT (working tree)** = BUILT, but only in the uncommitted working tree of 13 Nov 2026: written, wired and read through, but not yet compiled by CI, not deployed, not demonstrated, and nothing in it has been tested (the repository has no test runner by owner directive, and no local compilation is allowed).

**Milestones:** M1 core (registry, bundles, pointers, jobs, ledger, assets, state machine, approval, audit, admin UI): live in production. M2 review engine (validators, isolated
multi-reviewer engine, findings, Review centre, self-check): live in production; its QA Lab (golden and planted-error cases, evaluations, sampling) and the rulebook class register are BUILT (working tree).
M3 Reading/Listening foundations and the knowledge importer: BUILT (working tree), awaiting CI. M4 Writing Factory: BUILT (working tree), awaiting CI. M5 Speaking Factory and Voice Studio: BUILT (working tree), awaiting CI, except the
real-audio Test This Card Live (deferred, see below). M6 library extras, exports, Tutor Book builder, Playground and Operations, governance records, candidate-issue intake, the F01-F24 remainder and the handover documents `03` to `05`: BUILT (working tree), awaiting CI (the handover documents are drafted and lag the code in places, see the sign-off section).

Last updated: 13 Nov 2026 (M1 and M2 live; M3 to M6 built in the uncommitted working tree and awaiting CI; nothing compiled, deployed, demonstrated or tested).

## Owner decisions (recorded 13 Nov 2026; the gap report's "Owner decisions register (open)" lists D-01 to D-08 as asked, this table records what was decided)

| ID | Decision | Effect in the build | Still open |
| --- | --- | --- | --- |
| D-01 | The $0 Writing rule is lifted for the Command Centre ONLY, behind a dedicated switch | `aicc.writing.paid_calls_allowed` (off by default), the daily dollar cap `aicc.spend.daily_cap_usd`, a per-call cost in the ledger, and the generation and review switches all apply (`AiccSpendGuard`). Candidate grading, its providers and AI Pipelines are untouched; the $0 rule still binds every other Writing task | The owner switching it on, allowing providers and running the capability probe (OWNER) |
| D-02 | The live Writing Assessment and Speaking Live runtimes stay observe-only until the owner approves a release | Both agents are registered `observe_only`; no candidate assessment or live session stores a bundle id. Pinning, shadow assessment (F11), scoring drift (F12), AT-G1, AT-S6 and AT-W8 are therefore not built or not demonstrable | Adoption of pinned bundles needs the owner's release approval (OWNER) |
| D-03 | The Writing word count must match candidate grading: letter body only, 180 to 200 target, the revalidation of existing answers is report-only | `AiccWrWordCount` calls the same counter candidate grading uses (whitespace tokens, body between the Re:/Dear line and the sign-off); band tunables `aicc.wr.word_min` 180 and `aicc.wr.word_max` 200; the revalidation report reads `WritingTaskModelAnswers` with no tracking and writes nothing, invalidates nothing and never changes a stored count or sign-off | None for the convention |
| D-04 | Speaking voices are a per-card PRESET on the CURRENT live voices; OpenAI GPT-Live is primary and Gemini Live the fallback; ElevenLabs only for previews, the voice library and Listening audio; live Speaking is not modified | Voice Studio mirrors the live runtime's voice mapping read-only (`AiccSpVoice.cs`), ElevenLabs is used for library, validation, previews and licence/consent records only. Any ElevenLabs-live use is future work and needs staging acceptance and the owner's explicit approval | ElevenLabs account, library rights and licence are UNKNOWN until the owner's account is used (DISC-07) |
| D-05 | Hidden planted-error cases (20 plus 10 clean) and the Writing Golden Set | Not supplied. The QA Lab can hold and score them; reviewer detection performance is not measured until the owner supplies them | OWNER |
| D-06 | Reading and Listening rulebooks, blueprints, exemplars and activation approval | Not supplied. Factories stay PLANNED; only foundations are built | OWNER (PENDING-SOURCE) |
| D-07 | Production prompt and validator export for reconciliation | Not supplied | OWNER |
| D-08 | Staging approach | Logical pointers (Draft, Staging, Production) in one database; no separate environment | Owner may later require a separate environment |

## Workstreams

| WS | Deliverable | Status |
| --- | --- | --- |
| WS-0 | Discovery gap report | BUILT: `01-DISCOVERY-GAP-REPORT-2026-11-12.md`; DISC-07/08 need live accounts (OWNER) |
| WS-1 | Shared foundation | M1 BUILT (live): registry, bundles, pointers, jobs, ledger, permissions, audit. M2 BUILT (live): reviewer calls pinned to a provider per role with provider-diversity routing inside `AiccReviewService`. BUILT (working tree): asynchronous jobs (ai-worker `AiccJobWorker`, status `run_requested`), the agent activation endpoint (Super Admin), the extension points (`IAiccAssetValidator`, `IAiccPublishTarget`, `IAiccDynamicRoleRunner`, `IAiccDocumentImporter`, `IAiccPrintMapper`, `IAiccExportService`; the `IAiccPublishGate` hook already existed) and the shared spend guard and `AiccModelCaller` |
| WS-2 | QA and rulebooks | M2 core BUILT (live): validators, isolated multi-reviewer engine, findings and adjudication, review centre, self-check. BUILT (working tree): QA Lab (golden, planted-error and regression cases, evaluations scored for sensitivity and false alarms, canary cases, release incidents and escapes, disagreement mining, human sampling, publish gate for QA fixtures, self-check) and the rulebook class register. Detection performance is NOT measured: the hidden cases are owner-held (D-05) |
| WS-3 | Writing | BUILT (working tree): Writing Factory (generate, import, scoped edit, examples, revalidation report, export). Not built: AT-W8 consistency run through the staging Writing Assessment (D-02). Paid calls need the D-01 switch |
| WS-4 | Speaking and voice | BUILT (working tree): Speaking Factory and Voice Studio. Not built: real-audio Test This Card Live (needs staging acceptance and the owner's approval); AT-S6 is a live-runtime property (D-02) |
| WS-5 | Reading | Foundations BUILT (working tree); factory PENDING-SOURCE (PLANNED, not built) |
| WS-6 | Listening and audio | Foundations BUILT (working tree); factory and audio lab PENDING-SOURCE (PLANNED, not built); the audio auditor role is not built |
| WS-7 | F01-F24 | 19 BUILT or BUILT (working tree), 2 PARTIAL (F14, F21), 3 not built (F11, F12 deferred; F19), see the table below |
| WS-8 | Handover | Documents `03` to `05` drafted (some statements now stale, see the sign-off section); backup restore test OWNER/OPS (not run) |

## Architecture (section 03)

| ID | Requirement | Status | Evidence / next |
| --- | --- | --- | --- |
| ARCH-01 | Admin Command API, server-side transitions | BUILT | `Endpoints/AiCommandCentreEndpoints.cs`, `AiccAssetService`, `AiccStateMachine`. BUILT (working tree): the module endpoint groups (`AiccQaEndpoints`, `AiccPlaygroundEndpoints`, `AiccLibraryEndpoints`, `AiccKnowledgeEndpoints`, `AiccFoundationsEndpoints`, `AiccWritingEndpoints`, `AiccSpeakingEndpoints`) mapped from the same admin group, plus `POST /agents/{id}/activation` (Super Admin, reason required, refused while an `owner:` or `build:` dependency is open) |
| ARCH-02 | Immutable configuration registry | BUILT | `AiccReleaseBundle` (content hash verified on promote and read), `AiccEnvironmentPointer` |
| ARCH-03 | Workflow runner and queue | BUILT (working tree) | `AiccJobService`: ordered steps, idempotent keys, bounded retries (`aicc.job.max_step_attempts`), resume from the failed step, cancel, per-job spend cap. An admin RequestRun sets the job to `run_requested`; the ai-worker's `AiccJobWorker` (registered with the other cost-bearing workers, polls every `aicc.job.poll_seconds`, default 10) runs it, and parks a job left running after `aicc.job.stale_minutes`. Step handlers found by name: `noop`, `wr.skeleton`, `wr.case_notes`, `wr.model_answer`, `wr.relevance`, `wr.validate`, `sp.scenario`, `sp.variant`. Awaiting CI; the job worker has never run |
| ARCH-04 | Provider gateway | EXISTING + BUILT | `IAiGatewayService` (EXISTING). Reviewer adapter with a pinned provider per role: BUILT (live M2). BUILT (working tree): `AiccModelCaller` (one grounded, provider-pinned, ledgered call for generation and simulation; refuses before spending when the switch is off, the provider is not allowed, the Writing switch is off for Writing or the daily dollar cap is reached; one ledger entry per physical call, success or failure) and `AiccPgRatingCaller` for Compare reviews. Shared gateway files touched additively: feature codes `admin.aicc.generate` and `admin.aicc.simulate`, two task modes appended to the end of `AiTaskMode`, result-cache exclusion, budget class mapping |
| ARCH-05 | Review and validator services | BUILT (ships OFF) | `AiccReviewService`, `AiccReviewEngine`, `AiccCodeValidators`; runs in the ai-worker (`AiccReviewWorker`) only when `aicc.review.enabled` is on. BUILT (working tree): the service now also runs every registered `IAiccAssetValidator` (Writing, Speaking, Reading and Listening structure) and every registered `IAiccDynamicRoleRunner` (blind solver, question-only solver, conversation QA) |
| ARCH-06 | Asset store and publisher | BUILT | `AiccAsset`, `AiccAssetVersion`, `AiccPublication`. BUILT (working tree): publication-target adapters (`IAiccPublishTarget`) run inside the publish, unpublish and rollback transaction. Adapters exist for Speaking only (`speaking_card`, `mock_set` for DRAFT sets only, `practice` readiness check). Writing and library publication are recorded only (the website JSON is handed to the existing admin importer by a person). Publish gates (`IAiccPublishGate`): QA fixtures, neutral Reading/Listening fixtures and PLANNED factories, near-duplicates (on by default), export fidelity (off by default), Speaking card test and licence |
| ARCH-07 | Voice adapter | PARTIAL | BUILT (working tree) for Speaking: Voice Studio (live-voice mapping, presets, ElevenLabs library browse, voice-id validation, ledgered previews, licence and consent records). ElevenLabs clients EXISTING. Not built: any voice adapter for Listening audio production (PLANNED, PENDING-SOURCE) and any ElevenLabs-live route (needs staging acceptance and the owner's approval) |
| ARCH-08 | Runtime loaders (pinned bundle) | PARTIAL | `IAiccRegistryService.ResolveBundleAsync` BUILT. Live Writing/Speaking runtimes stay observe-only (D-02) |
| ARCH-09 | Telemetry and security | BUILT | `AiccLedgerEntry`, hash-chained `AiccAuditEntry` (database trigger refuses update/delete), per-role permissions |

Versioning model: immutable bundles BUILT; Draft/Staging/Production pointers BUILT; each job stores its bundle id BUILT; candidate assessments
and live voice sessions storing the bundle id PENDING (D-02); idempotency keys on jobs and steps BUILT; logical staging BUILT (isolation risks:
documented in the gap report, D-08).

State machine (DRAFT through ARCHIVED): BUILT, enforced in `AiccAssetService`; authority per transition (system / editor / super admin).

Operational note: the Writing Factory and Speaking Factory agents are seeded PLANNED with no open dependency, so a Super Admin must activate each one (Agents and bundles tab) before any job can run. Reading and Listening are seeded PLANNED with named owner dependencies and cannot be activated.

## Models, playground and agents (section 04)

| ID | Requirement | Status |
| --- | --- | --- |
| MODEL-01 | Anthropic and OpenAI adapter, verified models | EXISTING gateway; verification via the existing capability probe (OWNER to run). BUILT (working tree): Operations > Providers and models shows each provider's key presence, circuit, last probe and the probe's recorded capabilities, and marks every unprobed model. No model has been verified |
| MODEL-02 | Per-agent/role model profile, degraded diversity cannot PASS | BUILT: bundle review policy names provider, model, effort and a fallback per role; fewer providers than the plan needs marks the run degraded and BLOCKED |
| MODEL-03 | Schema validation, one repair attempt | BUILT for reviewer answers (one bounded repair call, then a failed reviewer; prose is never treated as data). BUILT (working tree) for generator output: the Writing steps repair a JSON reply up to `aicc.wr.max_repair_calls` times and the Speaking scenario step makes one bounded schema repair; the Playground has no repair call (it shows the raw reply, labelled) |
| MODEL-04 | Manual mode | BUILT (working tree): Playground manual mode (provider, model from the probe or any id marked not live-probed, effort low to max sent only to Anthropic-family providers, text or JSON output, British English or Arabic) |
| MODEL-05 | Compare mode | BUILT (working tree): two or more configurations (limit `aicc.playground.compare_max_configs`, default 3) get the same task; needs the generation and the review switches; each output is rated by a separate reviewer that is not told which model wrote it and never reviews its own output; a 1 to 5 quality rating, never an OET score; no winner is chosen; a combined output can be saved only as a new draft asset |
| MODEL-06 | Smart mode | BUILT (working tree): rules-based routing from size, constraint count, JSON output and reasoning keywords to three profiles that ship blank (so it reports "not configured"); route preview before any spend; benchmark-driven routing is not available |
| MODEL-07 | Arabic/English instructions with interpretation preview | BUILT (working tree): Writing scoped edit restates an Arabic or English instruction in English and names the exact sentences before anything changes (F03); the Playground accepts both languages |
| MODEL-08 | Version history, release notes, deployment comparison, rollback per agent | BUILT (bundles, compare, promote, rollback); provider health and job errors shown on Jobs, Overview and Operations (working tree) |
| Agent page | Bundles, pointers, prompt, reviewer policy, last executions | PARTIAL: bundles, pointers, compare, release notes, who/when BUILT; Jobs and the Usage ledger (group by agent) show executions. A per-agent "last executions with input and output" panel is not built: Playground input and output are never stored by design, and a reviewer's full input and output are in the Super Admin snapshots of the Review centre |

## Multi-reviewer engine (section 05)

| ID | Requirement | Status |
| --- | --- | --- |
| QA-01 | Schema validation | BUILT (generic: JSON valid and not empty). BUILT (working tree): per-asset-type structure checks for Writing (`writing_task`), Speaking (`speaking_scenario`) and the neutral Reading and Listening schemas |
| QA-02 | Code validators first | PARTIAL: placeholder text and duplicate identifiers BUILT. BUILT (working tree): Writing (structure, fact skeleton, case notes, evidence map, house style, candidate wording with no "AI", platform word count), Speaking (card coverage, hidden facts, persona), Reading and Listening generic structure (20/6/16 and 24/6/12). Reading and Listening content-specific validators are INACTIVE (PENDING-SOURCE, D-06) |
| QA-03 | Isolated model reviewers, restricted input | BUILT (ships OFF): each role is a separate call; the input is only the rubric, the pinned rulebook-grounded prompt and the asset |
| QA-04 | Task-specific dynamics (blind solve, question-only, adversarial, simulation, source-to-audio) | PARTIAL: adversarial BUILT (live). BUILT (working tree): blind solver and question-only solver runners for Reading and Listening (they read only the neutral schema and have never been validated against expert content), conversation QA simulation for Speaking. NOT BUILT: source-to-audio audit (PENDING-SOURCE). A plan that needs a missing role is refused at the start and reported (`aicc_dynamic_roles_missing`), never silently skipped; a Standard or Deep Listening review is therefore refused until the audio auditor exists |
| QA-05 | Evidence-linked findings, dedupe, adjudication without majority vote | BUILT: anchor + quotation verified by software (hallucinated quotes flagged), merge never lowers severity, human adjudication with Super Admin-only labelled dismissal of critical/high. A model adjudicator is not built (only human adjudication exists) |
| QA-06 | Scoped correction patches, bounded loops, deterministic re-check | PARTIAL: loop cap (0-3, default 2) and BLOCKED-at-cap BUILT in the verdict. BUILT (working tree): Writing scoped edit creates a new version with a correction patch record (diff, untouched sentences byte-identical) that re-enters validation and review. The patch is instructed by a person, not generated from findings (the record's finding list is empty), and there is no automatic correct-and-re-review loop |
| QA-07 | Detailed report, human approval request | PARTIAL: per-run report (roles, providers, failures, disagreements, cost) and the Review centre BUILT; a full PDF review report is not built |
| R1, R1b, R2, R3, R5 | Clinical, second clinical, blueprint, language/style, adversarial | BUILT (ships OFF) |
| R4, R9 | Blind solver, question-only | BUILT (working tree) as runners; no expert-content test validated (PENDING-SOURCE) |
| R6 | Code validator | PARTIAL (see QA-02) |
| R7 | Audio auditor | NOT BUILT (PENDING-SOURCE: needs real audio and the Listening activation) |
| R8 | Conversation QA | BUILT (working tree): four simulated candidates (competent, passive, aggressively probing, off-task), deterministic hidden-fact disclosure trace, a judge model; premature disclosure is a critical `hidden_fact_leak` finding |
| Isolation logs | Per-reviewer input/output saved | BUILT: `AiccReviewerInputSnapshot` filled for every call (the Reading and Listening solver runners also store theirs); Super Admin view in the Review centre. Generator private notes are stripped before rendering |
| Policies | Light / Standard / Deep, correction loops 0-3 (default 2) | BUILT (`AiccReviewPolicies`, tunable `aicc.review.max_correction_loops`, bundle override) |
| Severity and status | CRITICAL..LOW, PASS..BLOCKED, APPROVED | BUILT (verdict function, approval gate, never-overridable categories, degraded run blocks clean approval) |
| Reviewer performance | Golden cases, escape tracking | BUILT (working tree): QA Lab. Detection performance is not measured until the owner supplies the hidden planted-error cases (D-05) |

## Writing (section 06)

| Requirement | Status | Evidence / next |
| --- | --- | --- |
| Fact-skeleton-first generation, skeleton validators (WRITE-CN-01, WRITE-CN-02) | BUILT (working tree) | Job step `wr.skeleton`; deterministic checks for date order, age against date of birth, treatment chronology, dose + unit + frequency, the writer's professional scope and duplicate ids (`AiccWrFactSkeletonValidator`) |
| Case notes with author-intended relevance, task and recipient | BUILT (working tree) | Step `wr.case_notes` |
| Blind relevance classification (WRITE-CN-04, F02) | BUILT (working tree) | Step `wr.relevance`; switch `aicc.wr.blind_relevance_enabled`; disagreements flagged major, minor or suggestion |
| Model answer with sentence ids, roles and source references | BUILT (working tree) | Step `wr.model_answer`; a model-answer-only job mode exists for imported case notes |
| Code validators (QA-02) | BUILT (working tree), with a documented gap | `AiccWrAnalyser`: rule classes OFFICIAL_CRITERION, HOUSE_STYLE (never above medium except the word-count band) and AUTHORING_INTEGRITY; candidate wording rule (no "AI"); the word count calls the candidate-grading counter (D-03). Since 16 Nov 2026 the factory ALSO runs the platform's own Model Answer rulebook gate (`AiccWrRulebookCheck`: `WritingRuleEngine.Lint` in Model Answer mode, filtered by `ModelAnswerBlockingFindings`, with the case notes and task as source, the same call the stored Model Answer tables make). Every engine finding is High and tagged AUTHORING_INTEGRITY, so it blocks approval; the validator, the analysis screen and the model-answer repair loop all merge it. The analysis screen prints the validator version, rulebook version and rule pack it ran under. Not covered: the stored-table gate's separate 180-200 word counter and sentence-grounding check (the factory keeps its own platform-convention word band and evidence map). Never run |
| Source mapping (evidence map) | BUILT (working tree) | `AiccWrEvidenceMap`: which case-note lines each sentence rests on, included, excluded and missing lines, exact date, dose, frequency and measurement mismatches |
| Scoped Arabic or English edit with interpretation preview (F03, AT-W4) | BUILT (working tree) | `AiccWrEditService`: nothing changes until a person confirms the exact plan; a new draft version; the earlier version never changes; never approved automatically |
| Import of existing material, injection-safe (AT-W6) | BUILT (working tree) | PDF, Word, text or pasted text becomes numbered case-note lines for a person to confirm; untrusted data with instruction-like wording flagged line by line; the platform's printed-booklet provenance filter (`WritingPaperBookletFilter`, EXISTING) is used at import |
| Approved correction examples (AT-W10) | BUILT (working tree) | Editor proposes, Super Admin approves; an example is never a rule and never changes a rulebook |
| Revalidation of existing answers (D-03) | BUILT (working tree), report-only | Writes nothing; flags answers outside 180 to 200 by the candidate-grading convention and shows the difference from the earlier counter |
| Exports (AT-W7, F04) and website import JSON | BUILT (working tree) | Shared export layer (PDF, DOCX, JSON, Markdown); the website JSON is the exact `WritingTaskImportJson` shape. Publication to the live site is not automated: a person uses the existing admin importer |
| Paid calls and cost control (D-01) | BUILT (working tree) | Generation switch, Writing paid-calls switch (off by default), allowed providers, daily dollar cap, per-item cap, pre-run estimate from the ledger, one ledger entry per call |
| Assess a candidate letter (owner brief 16 Nov 2026, item 4) | BUILT, not yet demonstrated | Writing Factory > Assess a candidate letter. Pasted text, or a file read through the existing import (PDF, Word, text, scan; printed booklet lines removed). Runs the platform's own preflight/rule pack, grounded grader on the saved grading order, rule engine and secondary reviewer through `WritingSubmissionEvaluationPipeline.AssessLetterAsync`; nothing is written about any candidate and no candidate credit is used. Queued, run by the ai-worker (`AiccWrAssessWorker`), result and PDF / Word / JSON correction report from `AiccWrAssessService`. Not run: the optional Jev tutor-review hooks (off by default). Needs the platform grading order and reviewer to be working; never run |
| Consistency run through the staging Writing Assessment (AT-W8) | PENDING-M4 (not built) | Needs a staging-safe entry into candidate marking, which stays closed (D-02). The live Writing Assessment, paper OCR and candidate marking are untouched |

## Speaking (section 07)

| Requirement | Status | Evidence / next |
| --- | --- | --- |
| Structured scenario with paired cards (candidate card, interlocutor card, persona, hidden facts with disclosure rules) | BUILT (working tree) | `AiccSpScenarioModel`, `AiccSpCards`; both cards rendered from one record; platform mapping onto the existing role-play card |
| Scenario generation | BUILT (working tree) | Step `sp.scenario` with one bounded schema repair; nothing is generated while the generation switch is off |
| Validator and print mapper | BUILT (working tree) | `AiccSpScenarioValidator`, `AiccSpPrintMapper` |
| Persona variants (F18) | BUILT (working tree) | Step `sp.variant` authors a new persona for an approved scenario's unchanged clinical core. A variant scores as a near-duplicate of its source and needs a Super Admin override at the duplicate gate (the guard cannot exempt it) |
| Text simulations, disclosure trace (F05), conversation QA (R8) | BUILT (working tree) | `AiccSpSimulation`, `AiccSpSimulationRunner`; the live runtime and the Speaking grader are neither called nor modified |
| Test This Card, text version (AT-S4) | BUILT (working tree) | An admin plays the candidate against the patient model composed from the exact scenario version, with a live disclosure trace; a passing test of the exact content hash gates publication |
| Test This Card Live, real audio (AT-S3, AT-S4) | BUILT (16 Nov 2026, owner brief), not yet demonstrated | Speaking Factory > Test this card > Test this card live. An admin speaks with the patient through the microphone on the live voice provider (OpenAI GPT-Live) in the voice the live runtime would pick for the card (`LiveVoicePatientIdentityResolver`), with the SAME patient instructions as the text test (`AiccSpPatientPrompt`). The server only relays the WebRTC offer (`AiccSpLiveTestService`); no live runtime, candidate record, credit or assessment is touched and no speaking score is produced. The listener records a verdict against four fixed points; a too-short call or an unticked point cannot pass. A passing live test is extra evidence unless `aicc.speaking.live_test_required` is switched on. A provider session sits outside the AI usage ledger (billed per audio minute) and is audited. No audio has been generated or listened to by this build; D-02 still holds for any change to the live runtime |
| Voice Studio (D-04) | BUILT (working tree) | Live-voice mapping read-only, presets, ElevenLabs library and voice-id validation, ledgered previews and opening-line preview, licence and consent records (a preset on the live runtime's own voices needs no licence; an ElevenLabs voice needs an approved current licence, and a cloned or own-recording voice also needs consent) |
| Publication to the Live Virtual Patient and the mock bank | BUILT (working tree) | Targets `speaking_card` (creates and publishes the existing RolePlayCard and InterlocutorScript through the existing admin services, so the platform's publish gate decides), `mock_set` (DRAFT sets only, slot 1 or 2) and `practice` (read-only readiness check). Hidden information goes only into the interlocutor script. Nothing changes a live runtime, prompt, voice logic or learner DTO |
| Hidden facts never reach a candidate (AT-S8) | PARTIAL | A leaked hidden fact is a never-overridable finding. BUILT (working tree): a static exposure check over the learner-facing card projection and live session-start contracts plus a sentinel-text proof (`AiccSpExposureCheck`). It proves declared types only; inspecting real network traffic on a live role-play stays PENDING |
| Running session keeps its scenario version (AT-S6) | PENDING (not built) | A property of the live runtime, which this module does not touch (D-02) |
| Anonymised transcript replay (F21) | PARTIAL | See the F01-F24 table |

## Reading and Listening (sections 08, 09)

| ID | Requirement | Status |
| --- | --- | --- |
| READ-BASE-01 | Disabled/PLANNED Reading agent with missing dependencies | BUILT (agent seeded PLANNED with named owner dependencies; cannot run jobs or be promoted) |
| READ-BASE-02..07 | Schemas, importer hooks, 20/6/16 validators, reviewer interfaces, audit, round trip | BUILT (working tree) for the neutral schema `aicc.reading.exam/1`, the generic 20/6/16 validators (unique ids, contiguous numbering, key one of the options, evidence spans that resolve, deterministic question-only leakage signals), the blind and question-only reviewer roles, audit entries and a fixture save-and-load round trip. Importer hooks are interfaces and a generic validate endpoint: no official-paper import pipeline exists (PENDING-SOURCE). The Reading and Listening tab shows readiness, runs the round trip and a self-check |
| READ-01..08 | Full Reading authoring pipeline | PENDING-SOURCE (D-06). NOT BUILT: generation, publication and every content-specific validator stay disabled or INACTIVE until the owner supplies and approves the source package |
| LISTEN-BASE-01 | Disabled/PLANNED Listening agent | BUILT |
| LISTEN-BASE-02..07 | Schemas, adapter readiness, storage, validators, audit, metadata round trip | BUILT (working tree) for the neutral schema `aicc.listening.exam/1` (audio segments, speakers, voice presets with opaque voice ids), the generic 24/6/12 validators (speakers declared, segment times, evidence timestamps, media references present, placeholders warned), audit and round trip. PARTIAL for adapter readiness and storage: no voice-provider adapter call and no audio storage or rendering exist (PENDING-SOURCE) |
| LISTEN-01..09 | Full Listening factory and audio lab | PENDING-SOURCE (D-06). NOT BUILT |
| Publish gate (AT-R0, AT-L0) | No Reading or Listening publication while the factory is PLANNED | BUILT (working tree): `AiccFdPublishGate` also refuses a neutral fixture at any time |

## Knowledge, library, publishing (section 10)

| Requirement | Status |
| --- | --- |
| Rulebook classes OFFICIAL_CRITERION / HOUSE_STYLE / UNVERIFIED | BUILT (working tree): a rule class register. A new classification is a DRAFT; only a Super Admin activates it with a golden-set run reference; only an active official or house-style classification can govern; read-only suggestions come from the existing rulebook rows and are never activated automatically. It does not change the live rulebooks, and no classification is active until a Super Admin activates one |
| Knowledge import (PDF/DOCX/text), injection-safe | BUILT (working tree): file type checked against the real bytes, DOCX read with the framework's zip and XML readers (no new package), PDF text layer via the existing extractor, scanned PDFs unread unless the paid-OCR tunable is on and the spend guard allows it (ledgered). Imported text is always an untrusted draft with injection signals reported; a Super Admin approves an exact version bound to its text hash; version diff, rollback and retire exist. Reading and Listening source slots show NOT SUPPLIED |
| Content library: search/filter, immutable versions, archive, restore | BUILT (search by skill, status, title, topic; archive/restore via state machine). BUILT (working tree): universal search, version compare, where-used |
| Where-used before unpublish / rollback | BUILT |
| Only approved exact versions stage/publish; author, approver, time, target recorded | BUILT |
| Blocked/degraded cannot look like PASS; Super Admin exception permanently labelled | BUILT |
| PDF / DOCX / JSON / Markdown / Tutor Book exports with fidelity check (F04, F23) | BUILT (working tree): one neutral print document feeds every format and a check compares each file's text with the approved version; only approved, staged or published versions whose content still matches its hash export. Tutor Book builder: PDF or DOCX, refuses with reasons when a version is unapproved, changed after approval, lacks a required approval or has an open critical or high finding; each build is recorded with version ids, hashes and fingerprint. A book that the PDF library cannot lay out (for example over its page limit) fails with the clear error `aicc_export_render_failed`; there is no automatic splitting |
| Exam-style teaching PDFs (owner brief 16 Nov 2026, item 5) | BUILT, not yet demonstrated: Library > a Writing or Speaking version > Exam-style PDFs. Writing: case-notes sheet (original task-sheet layout, no answers), model answer (letter layout plus a paragraph-to-case-note table), practice pack (sheet, ruled answer page, model answer). Speaking: candidate card, interlocutor card (confidential, carries hidden information), practice pack (cover, both cards). `AiccOetPdfService` renders from the approved version with the platform's own brand colours; only an approved, staged or published version whose content still matches its hash can be rendered as the clean file (since 22 Nov a draft can also be printed as a watermarked DRAFT - NOT APPROVED review copy, FX-E01); every page says it is original practice material, not an official test document; each download is audited. Not built: a separate Writing Assessment report layout beyond the letter test's own PDF, and a DOCX of these layouts (the shared DOCX export still exists). Never rendered or read by anyone |
| Duplicate guard, coverage map, bulk actions | BUILT (working tree): word 5-gram similarity guard with a publish gate (on by default) and a Super Admin override with a written reason; coverage grid with generation-gap requests; bulk archive and bulk export |

## Security (section 12)

| Requirement | Status |
| --- | --- |
| Permission matrix (Super Admin / Content Editor / Reviewer) | BUILT: `aicc:edit`, `aicc:review`, `system_admin`; policies `AdminAiccEdit`, `AdminAiccReview`, `AdminSystemAdmin`; services re-check |
| Provider keys server-side only | EXISTING (encrypted stores); nothing here returns key material (the provider board shows presence only) |
| Append-only audit log | BUILT: hash chain, `Verify the chain` button, trigger blocks UPDATE/DELETE |
| Usage ledger and reconciliation | BUILT (per-call entries, grouping by day/model/provider/user/agent/asset/job/kind/reviewer, estimate vs actual separated). Call writers: reviewer calls (live); BUILT (working tree): generation and simulation (`AiccModelCaller`), Compare reviews, ElevenLabs previews, paid knowledge OCR. BUILT (working tree): reconciliation against a Super Admin's provider statement figure with a tolerance (`aicc.ops.reconcile_tolerance_pct`, 5) and a written explanation of a flagged difference |
| Pre-run batch estimates, per-job spend caps, alerts | BUILT (working tree): batch estimate from recent ledger averages (Operations and the Writing generate estimate), per-job cap, daily dollar cap, spend alerts at 50/75/90/100 percent of the daily limit (`aicc.ops.alert_ladder_pct`). Alerts are on screen only: no email, chat or pager notification. Provider account balance is not captured |
| Prompt-injection fixtures | BUILT (working tree): knowledge injection scanner with self-check fixtures, Writing import signals. Structural defence, not a proof |
| Consent and candidate data | BUILT (working tree): Playground privacy gate (patterns for email, phone, long numbers, ID-like and card-like numbers, candidate and attempt identifiers; payment-card-like and national-ID-like numbers never allowed) plus Super Admin candidate-data approvals bound to the input fingerprint |
| Retention policy, third-party processors, backup and restore-test records | BUILT (working tree): four governance registers under Operations; empty until the owner fills them; backup and restore records are never edited |
| Backups tested | OWNER/OPS: the restore test (AT-X8) has not been run |

## Features F01-F24

| ID | Feature | Status |
| --- | --- | --- |
| F01 | Fact-skeleton-first generation | BUILT (working tree) |
| F02 | Blind relevance classification | BUILT (working tree) |
| F03 | Instruction interpretation preview | BUILT (working tree) |
| F04 | Export fidelity validation | BUILT (working tree): fidelity check per version; the publish gate that requires a passing check ships OFF (`aicc.library.fidelity_gate_enabled`) |
| F05 | Speaking disclosure trace | BUILT (working tree) |
| F06 | Where-used dependency view | BUILT |
| F07 | Readable release notes | BUILT (release notes on every bundle; compare view) |
| F08 | Originality / duplicate guard | BUILT (working tree) |
| F09 | Prompt-injection import fixtures | BUILT (working tree) |
| F10 | Reviewer canary defects | BUILT (working tree): a QA Lab case can be flagged canary and evaluations report canary detection separately. Canaries run only inside QA Lab evaluations; they are not injected into live review runs |
| F11 | Shadow assessment evaluation | PENDING-M6 (deferred register entry only, needs D-02, D-05, D-08 and the owner's written release approval) |
| F12 | Scoring drift monitor | PENDING-M6 (deferred register entry only, needs D-02, D-05 and a staging-safe marking path) |
| F13 | Post-release escape tracking | BUILT (working tree): release incidents, escape report, regression case from an incident or a missed defect |
| F14 | Candidate issue reporting | PARTIAL: admin-side intake BUILT (working tree) (Operations > Candidate issues, status, notes, resolution, fixture text flagged for a regression case; the QA Lab does not read it, a person copies the fixture). The learner-facing "Report a problem" control is not built: learner UI freeze (Reading and Listening answer-key reports EXISTING) |
| F15 | Disagreement mining | BUILT (working tree) |
| F16 | Coverage map | BUILT (working tree) |
| F17 | Clinical currency review | BUILT (working tree): guideline and drug tags, change alerts, scan, review queue |
| F18 | Scenario persona variants | BUILT (working tree); needs a Super Admin override at the duplicate gate |
| F19 | Explainable model answers for learners | PENDING-M4 (not built). The sentence-to-case-note evidence map it would read exists on the admin side; it is learner-facing, so the candidate wording rules apply and the learner UI must be checked against the freeze before starting |
| F20 | Mock assembler with exposure control | BUILT (working tree): assembly plans decided by a Super Admin; exposure counted per asset when a plan is approved (per-candidate exposure needs candidate data and is not part of the Command Centre) |
| F21 | Anonymised transcript replay | PARTIAL: the mechanism is BUILT (working tree) for STORED SIMULATION transcripts only (their candidate lines replayed against another scenario version). Real candidate transcripts need consent and are never read (OWNER) |
| F22 | Second human approver policy | BUILT (asset flag; two different Super Admins; version cannot stage with fewer) |
| F23 | Tutor Book builder | BUILT (working tree) |
| F24 | Human sampling policy | BUILT (working tree): every flagged version is reviewed by a person plus a reproducible, seeded share of passed versions |

## Acceptance tests (section 15)

A test is **PENDING** until you or a witnessed screen share run it. This build records no test as passed. The third column says where it can first be shown once CI has built and deployed the working tree.

| Group | Tests | Where it can first be shown |
| --- | --- | --- |
| Governance | AT-G2 (promote/rollback pointer, audit), AT-G4 (editor cannot reach secrets/promotion), AT-G6 (audit contents, cannot edit/delete) | Live now (M1): Agents tab, Audit tab, role assignment |
| Governance | AT-G3 (provider reconciliation within 5 percent) | Operations > Spend and reconciliation (working tree); needs real calls and a statement figure |
| Governance | AT-G7 (jobs: failure, resume, no duplicates) | Jobs tab; needs the ai-worker job worker (working tree) |
| Governance | AT-G1 (staging rulebook change while a live Writing anchor is assessed) | Cannot be shown: needs D-02 adoption of pinned bundles in the live runtime. AT-G5 and AT-G8: no surface is mapped to them yet |
| Writing | AT-W1, AT-W2 (generation) | Writing Factory > Generate; needs a Super Admin to activate the agent and switch on generation, Writing paid calls and an allowed provider (D-01) |
| Writing | AT-W3 (planted-error detection) | QA Lab; needs the owner-held hidden cases (D-05) |
| Writing | AT-W4 (Arabic scoped edit), AT-W6 (import), AT-W7 (export fidelity), AT-W10 (correction examples) | Writing Factory and Exports and library (working tree) |
| Writing | AT-W5 (approval and publish), AT-W9 (correction-loop cap) | Library and publishing, Review centre (live M1/M2) |
| Writing | AT-W8 (consistency run through the staging Writing Assessment) | Cannot be shown: not built (D-02) |
| Speaking | AT-S3, AT-S4 | Text Test This Card in the Speaking Factory (working tree); the real-audio live test is not built |
| Speaking | AT-S6 | Cannot be shown: a live-runtime property (D-02) |
| Speaking | AT-S8 | Exposure check in the Speaking Factory (declared types only); a real-session network inspection is still owed |
| Speaking | AT-S1, AT-S2, AT-S5, AT-S7 | The Speaking Factory surfaces exist (scenario, simulations, voice, publication); this register does not map them test by test until the owner's acceptance script is walked |
| Reading/Listening | AT-R0, AT-L0 (foundations) | Reading and Listening tab: readiness, round trip, structure check, self-check (working tree) |
| Reading/Listening | AT-R1..R3, AT-L1..L4 | PENDING-SOURCE |
| Product-wide | AT-X1 (candidate-data privacy gate) | Playground (working tree) |
| Product-wide | AT-X2, AT-X7, AT-X10, AT-X14 | QA Lab and Jobs (working tree); AT-X10 and AT-X14 also need real review runs |
| Product-wide | AT-X3 (duplicate guard), AT-X4 (export fidelity), AT-X11 (Tutor Book), AT-X12 (clinical currency), AT-X13 (coverage map) | Exports and library, Tutor Book builder (working tree) |
| Product-wide | AT-X6 (Compare mode) | Playground; needs a second allowed provider and both switches |
| Product-wide | AT-X8 (backup and restore) | OPS: the restore test has not been run |
| Product-wide | AT-X5, AT-X9 | No surface is mapped to them yet |

## Known deferrals and open items (kept open on purpose)

| Item | Why it stays open |
| --- | --- |
| Real-audio Test This Card Live | Built 16 Nov 2026 on the live OpenAI voice (see the Speaking table); never run. Any ElevenLabs-live use is still future work and needs the owner's explicit approval |
| AT-S6 (a running session keeps its scenario version) | A property of the live runtime, which is not modified (D-02) |
| AT-W8 (consistency run through the staging Writing Assessment) | Needs a staging-safe entry into candidate marking (D-02) |
| F11 shadow assessment evaluation, F12 scoring drift monitor | Need the live runtimes to adopt bundles (D-02), the anchor responses (D-05), a staging approach (D-08) and the owner's written release approval. A register entry only |
| F14 learner-facing "Report a problem" | Learner UI freeze; only the admin-side intake is built |
| F19 explainable model answers for learners | Not built; learner-facing |
| Reading and Listening factories | PLANNED. Need the owner's rulebooks, blueprints, source materials and activation approval (D-06); only the foundations are built, and the audio auditor (R7) needs real audio |
| Pinning the live Writing and Speaking runtimes to bundles | Needs the owner's release approval (D-02); SIGN-05 stays PARTIAL |
| Backup restore test (AT-X8) | OPS/OWNER; not run |
| Model adjudicator | Not built; adjudication is human only |
| Books over the PDF page limit | The Tutor Book and export fail with the clear error `aicc_export_render_failed`; no splitting |
| Persona variants | Need a Super Admin override at the duplicate gate |
| Writing Factory and the existing Model Answer validator | Linked 16 Nov 2026: the factory runs `WritingRuleEngine` in Model Answer mode beside its own analyser (`AiccWrRulebookCheck`); the stored tables' separate word counter and sentence-grounding check are not repeated |
| Writing publication to the live site | Not automated; the website JSON is imported by a person through the existing admin importer |
| Correction patches | Instructed by a person, not generated from findings; no automatic correction loop |
| Hidden planted-error cases and the Writing Golden Set | Owner-held (D-05) |
| Playground results and a per-agent last-executions panel | Playground input and output are not stored by design; the panel is not built |
| Alerts | On screen only; no email, chat or pager |
| ElevenLabs account, library rights and licence | UNKNOWN until the owner's account is used (DISC-07) |
| Everything marked BUILT (working tree) | Not yet compiled by CI, deployed or demonstrated; nothing tested |

## Final sign-off (section 17)

| ID | Status | Notes |
| --- | --- | --- |
| SIGN-01 | BUILT (report) / OWNER (approval) | Discovery precedes production changes: done as a report; your approval of it is OWNER |
| SIGN-02 | BUILT | No auto-publish path: nothing publishes without an exact-version human approval |
| SIGN-03 | BUILT | No critical/high unresolved defect gets a clean approval |
| SIGN-04 | BUILT in code / OWNER (live demonstration) | Reviewer isolation is enforced (the on-demand self-check proves the stripping and prompt rules); a live demonstration with your provider keys is OWNER |
| SIGN-05 | PARTIAL | Pointer rollback BUILT; runtime adoption needs your release approval (D-02) |
| SIGN-06 | PARTIAL | The language reviewer and the Writing analyser tag house-style findings and never rate them above medium (apart from the word-count band); the rule class register is BUILT (working tree) but no classification is active until a Super Admin activates one |
| SIGN-07 | BUILT (working tree), not demonstrated | Voices assigned per card, tested (text), published to mocks and the Live Virtual Patient without developer edits; the real-audio live test is pending |
| SIGN-08 | PARTIAL | Hidden facts never reach candidates: static check and sentinel proof BUILT (working tree); real network inspection is OWNER |
| SIGN-09 | BUILT (as stated) / BUILT (working tree), not demonstrated | Reading/Listening factories NOT built, stated everywhere; foundations built but not demonstrated, so "foundations demonstrated now" is not yet true |
| SIGN-10 | BUILT | Every Command Centre call is in the ledger: one entry per physical call, success or failure, linked to the gateway usage row (generation, simulation, Compare, voice preview and paid OCR are BUILT (working tree)) |
| SIGN-11 | EXISTING | Paper OCR provenance filter EXISTING; BUILT (working tree): used by the Writing import |
| SIGN-12 | BUILT (additive) / OWNER | No learner endpoint or table changed and no migration was added (the modules use `AiccDocuments`). Shared files touched additively: AI feature codes, two task modes appended to `AiTaskMode`, result-cache exclusion, budget class mapping, hosted-service registration of the job worker, new tunables |
| SIGN-13 | PARTIAL | A job shows its pinned bundle (prompt, rulebook version, review policy); reviewer provider and model appear on the review run and in the ledger; a single versions line on the job screen is not built |
| SIGN-14 | PENDING-M6 | Documents `01` to `05` exist; owner-held reference content and golden fixtures; no tests exist by directive (self-checks instead); recoverability needs the restore test (AT-X8) |
| SIGN-15 | BUILT | Planned factories remain planned with named dependencies; activation is refused while an owner or build dependency is open |

Documents that lag the code and need correcting before handover (the register is the authority until then): `03-ADMIN-USER-GUIDE.md` says the Writing Factory reuses the existing Model Answer validator (only the booklet-text filter is reused, at import), describes the Voice Studio per-card voice as undecided (decided, D-04), and describes the $0 Writing rule as undecided (decided, D-01); `05-HANDOVER-CHECKLIST.md` limitation 17 says `AGENTS.md` has no recorded carve-out for these on-demand features (the working tree adds one) and its section D still lists register updates that are made here.

## Owner testing notes of 17 November 2026 (Factories: fix + simplify)

Authority for status: `09-OWNER-FIXES-STATUS-2026-11-17.md`. Rows FX-A01 to FX-D01 shipped on 17-18 Nov 2026 and were demonstrated by hand on production (section 3 of that file gives each test's result, including what was not tested); rows FX-E01 and FX-E02 were added on 22 Nov 2026 and are built, not yet demonstrated. Nothing is covered by an automated test (owner directive 6 Oct 2026).

| ID | Status | Notes |
| --- | --- | --- |
| FX-A01 | BUILT (working tree) | Letter uploader accepts JPG/JPEG, PNG, HEIC/HEIF, WEBP, PDF, DOCX, TXT with its own validation by real bytes (`AiccWrLetterReader`); the Knowledge centre's file-type list is no longer used by the Writing import of a letter |
| FX-A02 | BUILT (working tree) | Many pages, no small cap (setting `aicc.wr.letter_max_pages`, default 60); read one page at a time; thumbnails, reorder, rotate, remove and preview before reading |
| FX-A03 | BUILT (working tree) | Printed booklet text removed by provenance (vision read labels handwritten/printed) plus the platform booklet filter; removed lines listed; OCR text kept beside the corrected text in the report |
| FX-A04 | BUILT (working tree) | Letter type and profession auto-detect with confidence, reasons and an editable suggestion (`AiccWrLetterTypeDetector`, pure, free) |
| FX-A05 | BUILT (working tree) | Letter-only assessment (no case notes): genre, organisation, language judged; purpose and conciseness provisional; content not assessed; quality levels, no OET score, no /500 (`AiccWrLetterOnly`) |
| FX-A06 | BUILT (working tree) | Case-notes file read and split into task and note lines (`AiccWrCaseNoteSplitter`); full assessment unchanged; correction PDF with numbered [n] marks in place |
| FX-B01 | BUILT (working tree) | One-field Writing generation, one Generate Case Notes button (create + run + status + automatic retries), Setting optional with the clarified label, letter type default Auto-detect |
| FX-B02 | BUILT (working tree) | Four independently editable parts (task, recipient, case notes, model answer), each saved as a new draft version |
| FX-C01 | BUILT (working tree) | One-field Speaking generation (`idea`), card type Auto-suggest, setting Auto or quick choices, advanced options collapsed, one Generate button for both cards |
| FX-D01 | BUILT (working tree) | Readiness / Fix setup checklist per factory with exact reasons (`AiccSetupService`); Fix setup is Super Admin only, audited, never calls a paid provider |
| FX-D02 | PARTLY DONE, rest OWNER | Fix setup was pressed on both factories on 17 Nov at the owner's instruction, and the capability probe was run on `anthropic` on 22 Nov. Still the owner's: a second keyed provider for a Standard review, one real handwriting photo, the real-voice card test, approving the drafts, the screen recording |
| FX-E01 | BUILT and demonstrated 22 Nov (five PDF kinds downloaded and looked at; banner on every page after `07e8622b5`) | Review copy of an unapproved draft (brief tests 04 and 05, "review and export both PDFs"): Case Notes, Model Answer and Practice pack PDFs of a Writing task, and Candidate card, Interlocutor card and pack PDFs of a Speaking scenario, as buttons on the draft itself (Writing Factory asset page, Speaking Factory > Cards and checks, Library). An approved version gives the clean file as before; any other version gives a copy marked DRAFT - NOT APPROVED (diagonal mark, red banner on every page, footer says not approved, file name ends `-REVIEW-COPY-NOT-APPROVED`, audit action `export.teaching_pdf_review_copy`). Every other export format, staging and publication still need approval; the content-hash check still applies. Owner may overrule this decision |
| FX-E03 | BUILT (22 Nov), effect not yet measured. The same hint now also guards the scoped edit (`AiccWrWordCount.Measure` / `RepairHint`): when an edit leaves the body outside the band by either counter and did not improve on the version it started from, ONE repair is asked, told the exact counts and to change only sentences it already targets; the best valid plan is kept if the repair is invalid or worse, and a plan that still ends outside the band stays a warning, never a refusal | A generated model answer is told to aim for the middle of the word band, and its repair is told both exact word counts (the platform gate and the plain whitespace count), how many words to change and each sentence's length (`AddWordCountHint`). Reason: the live eczema draft was blocked at 201 words after its one repair. |
| FX-E04 | BUILT and demonstrated live 22 Nov (stopped a queued review, version returned to code validated, review run again and completed) | **Stop review.** A review run claimed by an ai-worker that a release restarts shows "running" until `aicc.review.stale_minutes` (120) and is then BLOCKED. A Content Editor can now stop it: `POST /v1/admin/ai-command-centre/versions/{id}/review/stop` (`StopReviewAsync`), buttons "Stop review" in the Review inbox and "Stop this review" on the Writing task page and the Speaking scenario page. The run is kept, marked failed with no result and "Stopped by <name>: <reason>" (audit `review.stopped`); the version goes IN REVIEW -> CODE VALIDATED (a new platform-only edge in `AiccStateMachine`, self-check row added) so Start review works at once. A stopped run does not use up a correction round, and a stopped run that is still executing saves nothing (findings included). Not built: an automatic requeue of an orphaned run |
| FX-E02 | BUILT and demonstrated 22 Nov: after the fix the probe table renders without a crash and the Writing Factory checklist reads OK for the model capability probe | Two defects found while running the probe: the AI Providers page crashed after every successful capability probe (the probe answers `status`, `detail` and an effort array; the screen read `probeStatus`, `probeDetail` and a CSV) and the Readiness checklist treated every `partial` probe as "not probed" (the Anthropic API never shows JSON mode because the Command Centre never asks it for it). The client now maps the answer, and a partial result counts when the model answered (Anthropic: any ability shown; other providers: JSON mode shown) |

## Owner final quality audit of 1 December 2026 (Writing and Speaking)

Authority: `docs/WRITING-SPEAKING-FINAL-AUDIT-2026-12-01.md` (evidence record, gates, owner guide, rollback). The brief's verdict was NOT READY; every row below is built in source and **not tested (owner QA)**. No gate is PASS until the owner runs it on production.

| ID | Status | Notes |
| --- | --- | --- |
| FA-W01 | BUILT (683b5b523) | Owner rules W-01..W-09 are registry rows WA-05..WA-13 (release `v1.6-final-audit`), carried in all 13 Writing packs (`2.7.0-final-audit`); OA-03, OA2-04, OA3-01, OA5-26, OWN-W-021 and OWN-W-027 marked superseded or extended. Candidate grading: firewall items 41-49 and "never double-count", reviewer `writing-review.v6`, six new valid-wording guard kinds |
| FA-W02 | BUILT (683b5b523) | The 31 findings of the Donoghue and Sullivan reports are mapped to a rule, guard kind or detector (record section 2); on-demand self-check rows AU-W01a..AU-W08, AU-N01..AU-N10 and the Model Answer group "Final audit" |
| FA-A01 | BUILT (683b5b523) | 0-word page read: root cause (printed lines dropped, empty text treated as success) fixed in `AiccWrLetterReader`; every empty read has a reason; a 0-word card fails with retry, second reader (cost shown, never silent) or type-the-page |
| FA-A02 | BUILT (683b5b523) | Handwriting: page image beside transcript, uncertain spans highlighted, server-enforced transcript confirmation, findings on uncertain text classified `verify_transcription` |
| FA-A03 | BUILT (683b5b523) | Letter only: quality levels, Content not assessed, no overall score or /500; layout checks accept the three Re:/DOB layouts; findings pass the valid-wording guard |
| FA-A04 | BUILT (683b5b523) | Full assessment from uploaded notes or a linked platform task; transcribed letters graded as a paper transcript; the Model Answer is never loaded |
| FA-A05 | BUILT (683b5b523) | Every finding has a rule id and a classification (error, house style, acceptable alternative, verify transcription); report groups them; the run stores source, transcript, primary grade, review, versions and report, and the report download reuses it |
| FA-A06 | BUILT (683b5b523) | Assess spend estimate, confirmation and dollar-cap refusal; one ledger row per page read and per run; estimate tunables `aicc.wr.read_page_estimate_usd`, `aicc.wr.assess_full_estimate_usd`, `aicc.wr.assess_letter_only_estimate_usd`, minimum words `aicc.wr.assess_min_words` |
| FA-WF01 | BUILT (683b5b523) | Exam-style candidate case notes PDF and Candidate view card (no hash, status, line ids, relevance labels or model answer) |
| FA-WF02 | BUILT (683b5b523) | Heading lines stored as `kind: heading` and excluded from relevance, evidence and fact counts |
| FA-WF03 | BUILT (683b5b523) | Human relevance decisions (Keep author / Accept reviewer, note, who, when; audited); an open disagreement is a Medium issue |
| FA-WF04 | BUILT (683b5b523) | Urgent referral: an uncited, unlabelled current medicine is High; full name after the Re: line is High (WA-12) |
| FA-WF05 | BUILT (683b5b523) | Reference tasks for case-note layout (`aicc.wr.reference_tasks_*`), full internal review pack export, status wording "Automatic checks passed - not reviewed" |
| FA-S01 | BUILT (683b5b523) | Speaking: candidate card, role-player card and separate CONFIDENTIAL internal persona PDF; UI says "Role-player card" |
| FA-S02 | BUILT (683b5b523) | Disclosure triggers are topics (any reasonable question unlocks); shared trigger topic is High; a "never" fact needs a purpose |
| FA-S03 | BUILT (683b5b523) | Five-minute feasibility: tasks over `aicc.speaking.max_tasks` (5) or background over `aicc.speaking.max_background_words` (120) is High; card word guides are Low |
| FA-S04 | BUILT (683b5b523) | No guarantees, no task keyword leaks, likely ending not forced, clinical timing to `clinicalReviewNotes`; simulation reports invented facts |
| FA-S05 | BUILT (683b5b523 + round 2) | Live test: preparation and speaking countdowns, three new checklist points, Discard and restart, transcript download; round 2: the call is closed at the speaking time plus `aicc.speaking.live_test_grace_seconds` (`aicc.speaking.live_test_end_at_time`, on), live patient transcript with download, preparation and role-play countdowns on the text test, published card times from `aicc.speaking.card_prep_seconds` / `card_roleplay_seconds` |
| FA-S06 | BUILT (round 2) | Advisory word-matching checks: specialist-knowledge task (`aicc.speaking.specialist_task_terms`) Medium, unsourced clinical timing Low (printed in the persona PDF); stricter question detection; separate Library export parts (`part` = candidate, roleplayer or persona) |
| FA-O01 | BUILT (683b5b523) | One-screen workflow: the Version workflow bar (order of work, Start review, Approve, Stage, Publish, Unpublish, Rollback) on the Writing task page, the Speaking scenario page, Library and publishing and the Review centre; approval-status panel lists missing, stale, failed and pending checks with the next action (`GET .../versions/{versionId}/approval-status`, reads only); findings show rule ids; status badge explains its state; the open asset and version survive refresh |
| FA-L01 | BUILT (683b5b523) | Cost ledger detail column (`AiccLedgerEntries.DetailJson`, migration `20270321090000_AiccLedgerDetailJson`): operation, role, cache tokens, OCR pages, times, billing account label (key hash prefix only), funding inference, outcome, safe failure reason, fallback flag, correlation id |
| FA-L02 | BUILT (683b5b523) | Usage ledger: this/last month, daily and monthly totals, cost per job and step, breakdowns, Super Admin CSV export (37 columns, formula guard); Operations period report with statement difference and efficiency box |
| FA-L03 | BUILT (683b5b523) | Budgets: estimate before Generate, Start review and Assess; confirmation above `aicc.spend.confirm_above_usd`; monthly cap `aicc.spend.monthly_cap_usd`; job stops between steps at a cap (`budget_cap_reached`); reviewer fallback withheld until approved (`aicc.review.fallback_requires_approval`) |
| FA-L04 | BUILT (round 2), routing switches OFF | Anthropic Message Batches through the gateway (`AiccBatch`, `aicc.batch.*`, off; batch id saved and resumed, cancel on stop, discounted ledger cost); light-model routing (`aicc.routing.light_*`, blank = off; reviewers only with `aicc.routing.allow_reviewers`); prompt-cache layout of the Writing and Speaking factory prompts and the letter-only rating (on); routing override for comparisons (`AiccRoutingOverride`); spend rules as a pure function with 8 self-check rows |
| FA-L05 | BUILT (round 2) | Cost benchmark (`AiccPgBenchmark`, ai-worker only): stored items re-run under a baseline and a candidate profile, repeated, mean/median/p95 cost and time, CSV; monthly forecast (`aicc.forecast.*`); API credit balance line; per-call ledger table on screen (batch, stop reason, requested vs served model) |
| FA-L06 | BUILT (round 2) | Reviewer resume: a re-run after a withheld fallback keeps the roles that succeeded (`aicc_review_role`) and pays only for the missing ones; a cap refusal is labelled from the recorded refusal text (`AiccSpendGuard.IsCapRefusal`) |
| FA-WF06 | BUILT (round 2) | "Apply this correction" creates a new draft (`POST .../writing/versions/{versionId}/apply-correction`, audited `writing.correction_applied`); rule ids given to each generation logged (`_generation.rules`); purpose safety check (Medium); import cap counts facts only; every export format downloadable as a DRAFT - NOT APPROVED review copy (`reviewCopy`) |
| FA-GF01 | EVIDENCE (round 2) | Gate F: the 1 Dec 2026 session reconciled from production, read-only: 10 Command Centre ledger rows, $1.6149, one AI usage record per Anthropic call with the same cost; prompt-cache reads visible (record section 6). Provider invoice comparison stays with the owner |
| FA-MA01 | EVIDENCE (2 Dec 2026) | Served Model Answers repaired for WA-12 / WA-09 and owner-signed on his written instruction through the manual workflow `model-answer-repair`: 118 changed (75 + 43 stale re-signed against the corrected notes), then the 16 untitled letters plus WR-0124/WR-0126 after three validator fixes (17 changed, WR-0131 with the owner's chosen wording; record section 9), 223 served before and after |
| FA-GATES | OWNER | Gates A-F: 30 labelled assessments, 24 Writing packs, 24 Speaking cards with live voice, desktop and mobile walk-through, provider invoice reconciliation, the original Donoghue and Sullivan files |

## Independent production QA of 3 December 2026

| ID | Status | Notes |
| --- | --- | --- |
| QA3-01 | BUILT | Writing Generate Case Notes answered HTTP 409 to all four clicks (14:11-14:13 UTC). Root cause, from the edge log and the 404-byte body: `aicc_confirm_spend` (estimate $1.2992 per item, the ledger average of 4 recent jobs, above `aicc.spend.confirm_above_usd` = $1.00). The question was asked with the browser's own confirm box, which the test browser dismissed on its own, so the yes (`confirmSpend: true`) was never sent. Factory readiness, the daily cap and the monthly cap were not involved. The question is now an in-page dialog (`components/domain/admin/ai-command-centre/spend-confirm-dialog.tsx`), used by every `withSpendConfirmation` caller (Writing and Speaking generation, reviews, assessments, the cost benchmark). The server rule, the caps and the estimate are unchanged. |
| QA3-02 | BUILT | Profession auto-detect (`AiccWrLetterTypeDetector`): the writer's role under the sign-off and in the task's "You are a ..." outweighs every other signal (a truncated handwritten role such as "physioth" counts); the letter's recipient block is left out (the reader is usually a doctor); more physiotherapy wording. An assessment on Auto with no profession signal is refused (`writing_assess_profession_unclear`, 400, nothing charged) instead of running on the first profession of the list (Medicine). A chosen profession was already the one that picks the rulebook rules and the criteria (`AiccGrounding.For`, `AiccWrRuleSelection.For`, `AiccWrRuleIndex.Load`). |

**QA3 production evidence (4 Dec 2026, release 2ff1af624, live 3 Dec 19:43 UTC):** Generate Case Notes (Urgent referral, Medicine) showed the in-page cost confirmation ($1.2992 > $1.00), started with no 409 and completed all five steps for $1.32 (cap $3.00, daily limit $25). The review-copy pack PDF and screenshots are in `docs/reports/2026-12-04-qa-evidence/`. A letter signed "Physiotherapist" was detected as Physiotherapy, high confidence (88%). QA3-01 and QA3-02: BUILT, live-verified. Live Virtual Patient real-audio acceptance stays open.

**Acceptance checklist of 7 Dec 2026 ("Send to AI Engineer", items 2, 6 and 8 code):**

| ID | Status | What |
| --- | --- | --- |
| AC7-06 | BUILT | Speaking real-audio check split into a SHORT per-card check and a LONG end-to-end check. Short: reuses `aicc.speaking.live_test_min_seconds` (default 90 -> 30) and ends at `aicc.speaking.live_short_check_seconds` (45). Both need `aicc.speaking.live_min_exchanges` (2) genuine exchanges counted by the server from the provider's own transcription (a tester line of `aicc.speaking.live_min_words_per_turn` words answered aloud by the patient), a transcribed microphone, a transcribed patient reply, the tester's 'clearly audible' tick and a normal finish (ended by the tester or at the check's length; a failed connection is not). Long: `aicc.speaking.live_long_min_seconds` (90) plus disclosure and natural close. Publishing needs a passing check of the exact version AND (`aicc.speaking.live_long_check_required`, on) a passing long check of the same profession on the current live voice route (provider order + models) within `aicc.speaking.live_long_check_valid_days` (30). The admin screen now captures GPT-Live's `session.input_transcript.delta` / `session.output_transcript.delta` (before, it read only older event names and saved no GPT-Live line). Records made before keep their stored verdict; the Nursing v4 85-second attempt stays failed. Self-check rows: group 'Speaking audio checks (7 Dec 2026)'. Not tested - owner QA |
| AC7-08 | BUILT | Live-voice billed usage: the learner page now reports GPT-Live's own `session.closed` usage.seconds, and the server stores it (`billedSeconds`) under a 57-character row id. Before, the id was 81 characters against a varchar(64) column, so no usage report was ever stored (0 `live_usage` rows in production). The cost view prices a session from billed seconds when present, else connected minutes as before. Not tested - owner QA |
| AC7-02 | BUILT | Candidate case-notes sheet: a size whose second page would be nearly empty is skipped when a smaller readable size (10.5 to 9 pt) fits one page or fills the second; a sheet that still needs a third page at 9 pt, or leaves the second page under `aicc.wr.case_notes_min_last_page_fill` (25%) full, is listed on the publish plan and refused at publication by `AiccWrLayoutPublishGate` (`aicc.wr.case_notes_layout_gate`, on). Measured as the clean candidate copy from the PDF's own text layer. Production 7 Dec 2026 (run 47887763574): 21 versions measured, 0 flagged; both Pharmacy review copies 2 A4 pages with the task box once and together; a clean export of a draft is refused (409). Not tested - owner QA |
| AC7-09 | BUILT | Model Answer validator: 'added' joins the narrative connectives that skip the medication-list punctuation check (`WritingRuleEngine.Rev8` `NonListConnectiveRe`), so 'Drug, dose, was added to Drug, dose, on <date>.' is no longer held as a two-item list (release `634cd8bfd`; the Pharmacy inhaler letter's false finding). Writing validator self-check group 'Medication list' (3 rows: narrative passes, comma-only pair held, 'and' pair passes): 285/285 on production, run 47881471935. The same release fixes the Command Centre self-check row for the long Speaking check ('close naturally'); 138/138. Not tested - owner QA |
| BU-01 | BUILT | Bulk upload and batch review (owner feature request 8 Dec 2026): one reusable batch layer for the Writing and Speaking factories (`AiccBulk.cs`, endpoints `/v1/admin/ai-command-centre/bulk`, tab 'Bulk upload and review'). A batch is one stored record (`aicc_bulk_batch` document) of many factory JSON files (an object, an array or `{items:[...]}` per file), each item created through the normal asset path and checked by the free code validators, keeping its profession and letter/card type. Per-item stage is computed live from the item's own version, review and test records (queued, reviewing, passed, requires corrections, failed, ready for testing, approved, published), so progress survives a closed page. Review all / Review selected show the summed estimate first, need one spend confirmation, pass the daily dollar cap, then queue each item's normal independent review on its own (one failure never stops the rest; an item already reviewed for the same text is refused, so nothing is charged twice). Duplicates (same content in the upload or already in the library) are marked and never reviewed. Retry re-queues only technical review failures: the platform returns that version (same text, no copy) from Blocked to Code validated (`ReleaseFailedReviewAsync`, audited `review.retry_released`; refused for a block by content, checks or a person) and the failed run resumes with the reviewers that already answered; a corrected file with the same name replaces its failed items. Speaking items stay 'ready for testing' until their card test (and live test when required) pass for the exact version. Approve selected and Publish selected are Super Admin only and act only on passed / approved items through the existing approval, staging, sign-off and publish gates (no override, no bulk sign-off). Reviews now run in parallel lanes (`aicc.review.parallel_runs`, default 2, max 4); limits `aicc.bulk.max_items` (50) and `aicc.bulk.max_file_mb` (5). Step two (owner's choice 'Both'): a Word (.docx), PDF (text layer) or text file is read at upload (free), waits as 'ready to convert', and 'Convert documents' (estimate `aicc.bulk.convert_estimate_usd`, one confirmation, the daily cap) runs one job step `bulk.convert` per file in the ai-worker on the factory bundle's own model (Generation purpose, every spend switch and the funding gate apply). The converter copies the case notes, task, Model Answer, candidate tasks and backgrounds word for word; every line it cannot find in the document is listed (`_import.linesNotInDocument`) and the item is marked 'converted' for a person to compare before review. A scanned PDF without a text layer is refused at upload. A review cut off by a worker restart (a deploy) goes back to the queue on shutdown and resumes with the reviewers that already answered, instead of looking busy until the stale limit fails it (found by the live bulk test, 8 Dec 2026). The version workflow shows Retry review for the same technical failures (`FailedForTechnicalReason`, `POST .../versions/{id}/review/retry`), and the review estimate averages only earlier reviews from the same factory (the mixed average put Writing at about a third of its real cost). Self-check group 'Bulk'. Not tested - owner QA |

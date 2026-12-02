# Placement Test - Native Engine (merged 2026-10-20; closure specification applied 2026-10-20)

> **Superseded in part (owner brief 2 Dec 2026, `PLACEMENT-FOLLOW-UP-2026-12-02.md`):** no placement response waits for a person any more. Wherever this file mentions a review queue, `pending_review`, `unusable_queued_for_review`, a human score or a staff rescore that resolves queue entries, read it as retired: every valid response is assessed automatically, a provider problem is held and retried, the candidate's own free "Retry assessment" restarts an exhausted one, and a response that cannot be assessed gets the honest "could not be assessed" outcome. The admin page is now "Placement responses" (read a saved response, "Re-run assessment").

The free **General English Placement Test** (GEPA) no longer runs as a separate private service.
The engine was ported into the OET API on 2026-10-20 (owner directive: "we are merging GEPA in this
OET Web App project"). This is the reference for the native engine, the closure brief of 19 Oct 2026
(`GEPA_Placement_Test_Final_Closure_Brief.pdf`), the **Complete User Journey & Functional Specification**
(19 Oct 2026, 17 pages) and the gap analysis they ask for. The PASS / FAIL handoff, the deferred
calibration list and the production figures are in `docs/PLACEMENT-CLOSURE-2026-10-20.md`.

**Verification stance (AGENTS.md, owner directive 2026-10-06):** nothing here was compiled or tested
locally. A change is verified by compiling in `Build images` (`dotnet publish`, `next build`), by the
post-deploy health proof, by the on-demand **Engine self-check** (Admin > Placement) and by the owner's own
UAT. It is "not tested - owner QA" until the owner says otherwise.

**Shipped:** merge `c80f6953e` (Build images run 39316388942, Deploy production run 39317381539); closure specification live at `c427923f0` (Build images 39349505192, Deploy production 39350091544); details and evidence: `docs/PLACEMENT-CLOSURE-2026-10-20.md`.

## 1. Why it moved

- The standalone engine (`gepa.polytronx.com`, Rust, repo `jerryboganda/GEPA`, `v2.0.0-beta.14` at `18575d52`,
  22 Sep 2026) answered **502** on `/healthz` and `/readyz` on 2026-10-19, so the placement test could not run in
  production at all.
- Its automated rating was probably broken even when up: the deploy compose never passed `MODEL_RATER` /
  `MODEL_FAST`, the code defaulted to `gemini-1.5-*`, and its prompts carried a stub rubric.
- Brief items (goal, two Speaking attempts, Save & Exit, sub-skills, action plan) needed engine changes in a
  second repository with its own CI and runner. One codebase, one deploy and one account system removes that.

## 2. Architecture

```
PlacementEndpoints (/v1/placement/*, /v1/admin/placement/*)   flag + beta allowlist + learner/admin auth
  |  PlacementEnabledFilter -> PlacementMetricsFilter (counts requests and 5xx for the launch alerts)
  └─ PlacementGateway (facade, scoped)                         ownership check, error mapping, JSON bodies
       ├─ PlacementAssessmentService   sessions, Language Systems / Reading / Listening units,
       │                               §4.1 locator, §4.2 confirmation, technical exclusions
       ├─ PlacementProductiveService   Speaking / Writing tasks, 2-attempt recordings, background rating,
       │                               rating sweep, receptive + full result, review console, retention,
       │                               inventory, browser telemetry (partial classes)
       ├─ PlacementOpsService          admin operations report + the six launch alert rules (read-only)
       ├─ PlacementErasureService      account deletion: recordings, attempts, results, grants
       ├─ IPlacementRatingService      automated rating (direct AI path, feature codes below)
       ├─ IPlacementSessionStore       EF Core + PostgreSQL, one jsonb document per session, CAS version
       └─ IPlacementRecordingStore     IFileStorage  placement/recordings/{24 hex}.{webm|m4a|wav}
Hosted workers: PlacementRetentionWorker (every 12 h), PlacementRatingSweepWorker (every 2 min)
```

| Piece | Where |
|---|---|
| Models, contracts, pure rules | `backend/src/OetLearner.Api/Services/Placement/Engine/` (`PlacementEngineModels`, `PlacementEngineContracts`, `PlacementRouting`, `PlacementReporting`, `PlacementAudioProbe`) |
| Item bank + audio | `backend/src/OetLearner.Api/Data/Placement/` (`seed/*.json` with SHA-256 manifest, `audio/{stimuli,prompts}/<id>/v1.mp3`, `media_manifest.json`) |
| Tables | `PlacementEngineSessions` (jsonb state, `Version` CAS), `PlacementEngineReviewFlags`; migration `20270212090000_AddPlacementEngine`. The learner's durable history stays `PlacementResults`. Retention days: `RuntimeSettings.PlacementRetentionDays` (migration `20270213090000_AddPlacementRetentionDays`). |
| AI feature codes | `placement.speaking.rate`, `placement.writing.rate` (direct path, platform-only, ungrounded prefix `placement.`) |
| Admin | Admin > Review > Quality > Placement: operations report, queue, item bank, thin / empty cells, sub-skill matrix, **Engine self-check**, extra-time accommodations. Flags and retention: Admin > Runtime settings > Placement test. |
| Retired | HTTP client to the engine, `GEPA_ENGINE_BASE_URL`, `GEPA_SERVICE_TOKEN`, the engine service token, the separate VPS container. A leftover env value is ignored. |

Behaviour kept exactly (ported from the Rust, same thresholds): the adaptive locator, confirmation blocks with the
no-cross-band rule, deterministic option order (FNV-1a + xorshift64), server-owned unit deadlines with a 3 s grace
window, first-play enforcement for Listening, technical-failure replacement units (3 reports end the module as
insufficient evidence), effort flags, route lift / wide-window rules, the Speaking / Writing evidence thresholds, the
claims-policy scanner, the headline rule, confidence capped at Low / Moderate, and `generatedAt` stamped at the real time.

## 3. Candidate journey as built

1. **Entry / account** - the placement sign-up (`/register?purpose=placement`) shows the free-test value, collects the
   minimum, verifies the email OTP and returns to `/placement-test`. UTM / referral attribution survives the redirect
   (the query inside `next` is read when the page has none).
2. **Goal** - General English / IELTS / TOEFL / PTE / OET plus an optional target note (80 characters). Guidance only: the
   goal is stored on the attempt and changes the result *guidance*, never difficulty, routing or scoring.
3. **Overview** - five parts, adaptive nature, 60-85 minutes, breaks between parts, resume policy.
4. **Readiness check** - browser features (a browser that cannot record says plainly that Speaking and the full profile
   cannot be completed there), connection, real sound-check clip, microphone record / playback / upload
   (`purpose=readiness`: measured and discarded), live level meter, client-side clipping and quiet detection.
5. **Mini tutorial** - one practice question, one audio example with a real 2-play limit, one microphone example;
   nothing is scored or sent.
6. **Parts 1-3** - Language Systems, Reading (two columns on wide screens), Listening (adaptive, server timers,
   first-play lock, plays-left always visible). A reload re-opens the unit already delivered, inside its deadline, instead
   of burning new items.
7. **Core checkpoint** - immediate foundation profile; *Continue* or *Save & exit*.
8. **Part 4 Speaking** - 8 responses; **at most 2 recording attempts per task** (server-counted); the submitted attempt is
   the one scored. "Response X of 8" is server-numbered and survives a reload.
9. **Part 5 Writing** - 3 scored tasks only (the unscored diagnostic is never delivered). The countdown is **server-anchored**
   (`POST .../writing/{taskId}/start` stamps the start once; a refresh or another device gets the same deadline), the saved
   draft is restored from the server, and a timeout auto-submits whatever text exists.
10. **Final profile** - four skills, sub-skill indicators in the owner's taxonomy (section 6A), strengths, priorities,
    action plan, goal guidance, confidence explanation, a plain "profile type" label, Grammar & Vocabulary diagnostics
    (separate, never a fifth skill, never averaged).
11. **History** - per attempt: method version, skill profile, confidence, change since the previous attempt (only when the
    evidence is comparable), retest advice.

*Save & exit* is offered only between parts and at the core checkpoint, never during an active timed, audio or
recording item (those register a leave guard). Progress is on the server after every answer, so an attempt resumes from
any device through `GET /v1/placement/session/active`; the server's answer wins over the browser's local key.

## 4. API contract

| Route | Notes |
|---|---|
| `POST /session` | body `{targetGoal, targetDetail?, deviceClass}`; goal validated against the five goals; `deviceClass` is bounded to mobile / tablet / desktop; the session is stamped with the current method version |
| `GET /session/active` | newest unfinished attempt (`{session}` or `{session: null}`) |
| `GET /overview` | 1 Dec 2026: one line per way of taking the test (`complete`, `listening`, `reading`, `speaking`, `writing`): `status` (`not_started` / `in_progress` / `submitted` / `result_available`), `session_id`, `result_session_id`, `completed_parts`, `total_parts` |
| `POST /session` `entryMode` | 1 Dec 2026: optional `complete` (default) or `listening` / `reading` / `speaking` / `writing`; refused when the admin tunable `placement.standalone_tests_enabled` is off |
| `POST /session/{id}/finish` | 1 Dec 2026: finish a complete attempt with the parts done (idempotent); the rest is reported as not assessed |
| `GET /session/{id}/result/progress` | 1 Dec 2026: the report so far for an open attempt (profile type `partial`; never stored, never an overall level) |
| `POST /session/{id}/module/{m}/unit/play` | body `{unitKey, playNumber}`: a play is idempotent by number, and it also stamps the unit's start; every objective-flow write retries a concurrent-update conflict |
| `GET /session/{id}` | adds `target_detail`, `current_part` (1-5, 6 = all parts complete), `method_version` |
| `POST /session/{id}/module/{m}/start` | idempotent while a delivered unit is still inside its deadline |
| `POST /session/{id}/responses` | responses may carry `timed_out` (telemetry only; the server deadline decides lateness) |
| `POST /upload` | multipart `file`, `sessionId`, `taskId`, optional `purpose=readiness`; 3rd attempt = HTTP 409 `placement_attempt_limit`; an unsupported container is a counted, logged HTTP 400 |
| speaking tasks | adds `maxAttempts`, `attemptsUsed`, `responseNumber`, `responseTotal`; submitted tasks are omitted on resume |
| speaking submit | `{storagePath, uploadFailures?}` |
| writing tasks | each task adds `startedAt`, `deadlineAt`, `serverNow`, `draft` once started / saved |
| `POST /session/{id}/writing/{taskId}/start` | stamps the server clock once; later calls return the same stamp |
| writing submit | `{text, autoSubmitted?, autosaveErrors?}`; a late submission is accepted and its lateness recorded |
| speaking / writing submit result | `status` `assessing` (normal), `rated`, `pending_review`, `unusable_queued_for_review`; `usable` may be null |
| `POST /telemetry` | browser events `{sessionId?, events:[{type, module?, taskId?, code?, value?}]}`; whitelisted types only, short machine codes, never candidate content |
| `GET /result/status` | `{complete, assessed, speaking_ratings, writing_ratings, speaking_submitted, writing_submitted, pending_assessment}` |
| result report | `rulesetVersion`, `methodVersion`, `goal`, `subskills`, `strengths`, `priorities`, `actionPlan`, `processing`; a skill may be `processing` |
| `GET /history` | rows carry version, goal, confidence, headline, skills and `changeSincePrevious` (`comparable`, `comparableNote`) |
| `POST /v1/admin/placement/self-check` | admin click only |
| `GET /v1/admin/placement/ops` | admin read-only operations report (section 8) |

## 5. AI and cost audit (Speaking transcription, Speaking grading, Writing grading)

| Step | Provider / model | Local or API | Notes |
|---|---|---|---|
| Speaking transcription | **none** | - | the original engine never transcribed (its transcription prompt was dead code); the recording goes to the rater as audio |
| Speaking listening | **OpenCode, provider row `opencode`, model MiMo V2.6 Flash (`mimo-v2.6-flash`; backup `mimo-v2.5`)** | existing subscription | feature `placement.speaking.listen`, max reasoning (owner order 2026-10-23), JSON mode, deadline 120 s. DeepSeek V4.1 Flash cannot hear audio (measured 2026-10-23 on the OpenCode gateway in six request shapes: mp3 and wav `input_audio`, `audio_url`, `file`, low and max effort, and the free Zen id - 4 heard nothing or one word, `file` was rejected with HTTP 400, the free id with HTTP 403; prompt tokens matched the text alone, so the audio is dropped), MiMo V2.6 Flash and V2.5 can (13 words in 7.8 s and 6.9 s). The recording is re-encoded to a small mono mp3 by ffmpeg (stdin/stdout only) and sent as an `input_audio` part; MiMo returns a structured JSON listening report (exact words with `[pause]` / `[unclear]` markers, counts of pauses, fillers and unclear words, intelligibility, pronunciation/clarity, delivery and fluency notes, pace, audio quality). It never rates. The report is transient: never stored or logged. The rater receives all of it, not a bare transcript; a field the listener left out is passed as `not reported`, never as zero or "none" |
| Speaking grading | **OpenCode, provider row `opencode`, model DeepSeek V4.1 Flash at max reasoning (`deepseek-v4.1-flash`)** | existing subscription | feature `placement.speaking.rate`; rates the listening report plus the measured facts (length, share of speech) against the rubric, JSON mode, deadline 240 s. Prompt version `speaking_rater@v2.2`. It may use only the acoustic evidence the report gives: it is told a `not reported` field was not observed and that it must never state a pause, filler, unclear word or pronunciation point the report does not contain |
| Second text rater | **OpenCode, provider row `opencode`, model GLM-5.3 Flash at max reasoning (`glm-5.3-flash`)** | existing subscription | owner order 2026-10-23. Used only when DeepSeek fails (no answer, or an answer that is not a readable rating) for a Writing response or a Speaking listening report: the identical prompt, rubric and JSON schema, so the provider never changes what a score means. Text only, it never hears audio and never sees anything DeepSeek did not. A response neither can rate is held for the automatic retry, which starts again on DeepSeek. Admin > Settings > All backend tunables > Placement: `Second rater when the rater fails` (default on), `Second rater model` (default GLM-5.3 Flash), `Second rater reasoning effort` (default max). The rating records the model that really made it |
| Writing grading | **OpenCode, provider row `opencode`, model DeepSeek V4.1 Flash at max reasoning (`deepseek-v4.1-flash`)** | existing subscription (no new purchase), about $0.14 / $0.28 per million tokens | feature `placement.writing.rate`; a JSON-mode text call, deadline 240 s (admin check: 9 s). Owner order 2026-10-23: OpenCode for all placement AI, UBAG is not used by the placement engine |
| Anything unconfigured / failing | - | - | a TEMPORARY provider error keeps the task waiting and retried automatically every 15 minutes, for as long as it takes (owner order 2026-10-23; section 8, "Automation"); every failed attempt is logged on the task and listed in Admin > Placement > Operations > Automatic retry log. Only a task that cannot be rated for its own reasons (an empty or unreadable recording, the model's own verdict) becomes the honest `pending_review` placeholder, `usable:false`, never a simulated score. The OpenAI `gpt-audio` row stays available as a manual admin check only, never in the automatic flow |

Each call is one `AiUsageRecord` through the direct recorder (cost is visible per feature code in the AI usage admin).
**Measured figures** (calls, tokens, cost per completed attempt, last 24 h / 14 days / 30 days) are on the Admin >
Placement operations card; the table below is the pre-launch ESTIMATE.

**Estimated cost** (the pre-launch Gemini estimate, kept for reference only: ratings now run on the OpenCode subscription at the provider row's per-token price; prices were the `gemini-text` row: $1.5 / $9 per million
input / output tokens; audio counted at 32 tokens per second; thinking tokens are not itemised by the native provider,
so recorded cost can under-count):

| | low | central | high |
|---|---|---|---|
| Speaking task (about 1.3k prompt tokens + 6-45 s audio + output) | $0.006 | $0.010 | $0.022 |
| Writing task | $0.004 | $0.007 | $0.015 |
| **Speaking, 8 tasks** | $0.05 | $0.08 | $0.18 |
| **Writing, 3 tasks** | $0.012 | $0.022 | $0.047 |
| **Complete attempt** | **$0.06** | **$0.11** | **$0.23** |

Only the submitted recording attempt is rated, so the two-attempt rule adds no AI cost. An admin rescore re-rates
(one more call per task; Speaking is two calls, the listening step and the rating). Cost is recorded per call at the OpenCode row's own per-token price.

Human review is for uncertain or technical cases only: a response is queued when it is unusable or carries a
flag other than the informational `audio_metrics_partial` (every browser recording has it, because webm / mp4 can only be
measured for duration). Staff actions on the queue (human score, rescore) resolve the task's queue entries, so the
backlog shown is real; recording playback, rescore and human score are audited and the reviewer id is stored on the rating.

## 6. Item bank and calibration

Pilot manifest (verified from the shipped seed): **53 Language Systems, 42 Reading (21 testlets), 42 Listening
(21 stimuli), 48 Speaking prompts (6 routes x 8), 24 Writing route tasks (6 routes x 4, 3 scored + 1 never delivered)**.
This is a strong pilot bank, not the final global adaptive bank. Every seed file is labelled pilot / pre-calibration.

Operational items per band (Admin > Placement shows this live, with the sub-skill matrix and thin cells):

| Module | Pre-A1 | A1 | A2 | B1 | B2 | C1 | C2 | Total |
|---|---|---|---|---|---|---|---|---|
| Language Systems | 5 | 8 | 8 | 8 | 8 | 8 | 8 | 53 |
| Reading | 6 | 6 | 6 | 6 | 6 | 6 | 6 | 42 |
| Listening | 6 | 6 | 6 | 6 | 6 | 6 | 6 | 42 |

Reading by sub-skill and band:

| Sub-skill | Pre-A1 | A1 | A2 | B1 | B2 | C1 | C2 | Total |
|---|---|---|---|---|---|---|---|---|
| detail | 5 | 6 | 5 | 1 | 1 | 0 | 0 | 18 |
| gist | 1 | 0 | 0 | 1 | 0 | 1 | 0 | 3 |
| inference | 0 | 0 | 1 | 1 | 1 | 1 | 3 | 7 |
| cohesion / reference | 0 | 0 | 0 | 1 | 2 | 1 | 0 | 4 |
| cross-text / synthesis | 0 | 0 | 0 | 2 | 1 | 1 | 2 | 6 |
| stance / argument | 0 | 0 | 0 | 0 | 1 | 2 | 1 | 4 |

Listening by sub-skill and band (method 2.1.0-beta mapping: the three "pragmatic" focuses moved to speaker attitude /
pragmatics, "main argument" and "synthesis" form the new synthesis / argument group):

| Sub-skill | Pre-A1 | A1 | A2 | B1 | B2 | C1 | C2 | Total |
|---|---|---|---|---|---|---|---|---|
| detail | 6 | 6 | 5 | 1 | 1 | 3 | 0 | 22 |
| gist | 0 | 0 | 0 | 2 | 1 | 0 | 0 | 3 |
| inference | 0 | 0 | 1 | 1 | 1 | 1 | 2 | 6 |
| speaker attitude / pragmatics | 0 | 0 | 0 | 1 | 2 | 1 | 2 | 6 |
| discourse / turn tracking | 0 | 0 | 0 | 1 | 1 | 0 | 1 | 3 |
| synthesis / argument | 0 | 0 | 0 | 0 | 0 | 1 | 1 | 2 |

Language Systems split (diagnostic only): grammar 1 / 7 / 7 / 6 / 6 / 3 / 2 and vocabulary 4 / 1 / 1 / 2 / 2 / 5 / 6 per band.
Speaking per route: 2 extended, 2 simulated interaction, 1 each of functional situation, oral reading, retell,
sentence reconstruction. Writing per route: functional, mediation / synthesis, extended (+ the unscored diagnostic).

**Findings:** no empty module x band cell. Thin (one boundary block needs about 9 items at a band): every Language Systems
band bar none, every Reading / Listening band; Pre-A1 Language Systems has exactly 5 (a single technical exclusion drops it
below a block). Most sub-skill x band cells hold 0-1 items, so **sub-skill output is an indicator, never a band**, shown
only when at least 2 items back it. Reading / Listening over-represent the *public* domain (10 of 21 stimuli). Productive
tasks in the **pilot bank** are one fixed form per route and task type; the content packs of 6B add alternate Writing and
Speaking sets. Expand only with quality-controlled parallel forms.

**Inventory report (closure specification section 12).** The admin inventory now also lists: module x band x task type
counts (Reading text type, Listening speaker configuration, Language Systems grammar / vocabulary; Speaking and Writing
route x task type), every empty cell (including zero sub-skill cells), thin cells, duplicated constructs / evidence
focuses (3 or more overall, or 2 or more in one band), repeated topic families (4 or more, or 20 percent), the
parallel-form depth of every band (needs 10 operational items for two non-overlapping 5-item blocks) and of every
Speaking / Writing route and task type (one fixed task = no alternate), over-represented domains, and the Listening
voice / accent coverage. The bank records **no voice or accent** per stimulus (the audio is machine-voiced); accent
diversity is therefore a content task, reported as a number, not assumed. New content needs metadata, key / rationale
review, bias / cultural review, audio QC and versioned seed validation before it enters the bank.

### 6A. Method version 2.1.0-beta (the owner's sub-skill taxonomy)

The routing ruleset (`2.0.0-beta`, the seed `routing_ruleset_v2beta.json`) is unchanged. The **assessment method**
changed: the productive rubric now scores six traits each (earlier results scored five; coherence sat inside
communication, cohesion inside organisation, register inside `mechanics_register`).

| Skill | Traits / groups shown |
|---|---|
| Reading | detail; gist; inference; cohesion / reference; cross-text / synthesis; stance / argument |
| Listening | detail; gist; inference; speaker attitude / pragmatics; discourse / turn tracking; synthesis / argument |
| Speaking | intelligibility; fluency; grammar; vocabulary; coherence; communication / task fulfilment |
| Writing | task fulfilment; organisation; cohesion; grammar; vocabulary; register |

- The rater is sent the new rubric (`SpeakingRubric` / `WritingRubric` constants in `PlacementRatingService`; the seed
  `rubrics.json` is documentation only and still shows the five-trait text). Prompt versions `speaking_rater@v2.1` /
  `writing_rater@v2.1`; rubric version `2.1.0-beta`.
- Band rules: Speaking and Writing means now run over the six traits (a trait a rating does not carry is skipped, so a
  five-trait rating is read exactly as before); the thresholds (2.75 / 3.0, communication >= 3 on two responses,
  task fulfilment >= 3 per task, the independent-group rule) are unchanged.
- A rating that leaves out a core trait (`intelligibility`, `fluency`, `grammar`, `vocabulary`, `communication` /
  `task_fulfilment`, `organisation`, `grammar`, `vocabulary`) is queued for a person; a missing coherence / cohesion /
  register is simply not shown (never topped up with an invented 3).
- **Results are versioned and immutable.** A session is stamped with the method it started under; a rating carries the
  rubric it was really scored under (a staff rescore can no longer relabel it); a finished full result (both productive
  parts complete, nothing processing) is returned exactly as stored and is refreshed only by an explicit staff rescore or
  human score. A later recalibration therefore cannot silently rewrite an old result.
- **No benchmark was run** for the new traits (decision of record): the rubric is anchored by wording only, confidence
  stays Low or Moderate, and rubric anchoring against human-rated benchmarks stays on the deferred calibration list.

### 6B. Content packs, task sets, low-overlap retests and exposure (second closure pass, 2026-10-21)

The approved pilot bank above is never edited to grow it. New content ships as a **pack** under
`Data/Placement/packs/`: one JSON file per pack, listed in `packs/index.json` with its SHA-256 (carriage returns
removed, the same rule as the seed manifest), a purpose and the author's review record.

| Piece | Behaviour |
|---|---|
| Loading | `PlacementPackLoader` validates each pack **as a whole** at first use: checksum, unique ids, a key and a rationale for every item, 3-5 distinct options, the key among them and equal to `answer_text`, module/prefix agreement (`LS-`, `RD-`, `LSN-`), a sub-skill mapping for every Reading/Listening evidence focus, stimulus-to-item links, and (Writing) exactly one task of each pilot type per route and set, and (Speaking) the pilot's eight tasks per route and set, each with the weight, delivery, spontaneity, scored traits and task group of its pilot twin. **One problem skips the whole pack** and the reasons show on Admin > Placement; the pilot bank keeps serving and a pack can never make the engine "not ready". |
| Isolation | Items and tasks carry `PackId`. A session stores the packs that were on when it started (`ActivePackIds`); it is never served any other pack. A session that predates packs (`null`) uses the pilot bank only, so nothing changes mid-attempt and a finished result is never re-derived from different content. |
| Switch | Admin > Placement > Content packs: **Switch off / on for new attempts** (`POST /v1/admin/placement/packs/{id}/state`, audited). It writes a `FeatureFlags` row `placement_pack_<id>`; no row means on; an unreadable flag table means off (pilot bank only). |
| Review record | Every pack declares `key_rationale`, `bias_cultural`, `audio_qc` and `expert_signoff`. The shipped packs are **AI-authored content**: keys and rationales were checked by their author and by independent reviewer passes; the **owner approved all five for all candidates on 2026-10-21** (`expert_signoff: owner_approved`, an owner decision, not an expert review) and nothing is calibrated. The page shows this. |
| Shipped packs | `ls-blueprint-1` (54 Language Systems items: every construct of the specification's blueprint, 8 more at each of A1-C2 except B1 (9), and 5 more at Pre-A1, so each band holds two non-overlapping confirmation blocks); `rd-parallel-1` (14 Reading texts / 28 questions, two more texts at every band, with extra gist, cohesion, inference and stance evidence); `wrt-form-b` (a second complete set of the three scored Writing tasks for every route); `spk-form-b` (a second complete set of the eight Speaking tasks for every route; independently audited for difficulty parity, overlap and neutrality, findings applied). **It is held back until each heard prompt has a clip a person listened to and approved** (the bulk run in 6C makes the clips; a person approves each one), see 6C. `lsn-parallel-1` (14 Listening recordings / 28 questions, two more at every band; four independent audits (three full, one focused on the final changes) found answer-length tells, answers leaking into the sibling question, weak or extreme distractors, C1/C2 items that tested stated facts and topic concentration, and the pack was rewritten after each, every finding applied) is **held back the same way, recording by recording**. |
| Quality control | Each pack was written by the AI author, then audited by an independent reviewer who solved every item blind and looked for a second defensible answer, a wrong key, missing source text, band mismatches, regional vocabulary and bias; every finding was applied before shipping. That is a second pair of eyes, **not** an expert review. |
| Writing and Speaking sets | `form` on a task ("A" = pilot). The set is chosen once per attempt (`wrt.Form`, `spk.Form`): the set whose tasks the candidate met least in their recent attempts, the pilot set first; a reload or another device always gets the same set. Task types, weights and evidence rules are unchanged. A Speaking set is **offered only when every heard prompt of it (sentence to repeat, retell message, the two interaction lines) has a clip a person listened to and approved**, because a pack ships no recording; until then the route keeps serving the pilot set, and half of each set (reading aloud, the situation, both extended responses) is plain text. |
| Low-overlap retests | At session creation the candidate's latest 3 attempts inside 180 days contribute the item and task ids they met (`PriorSeenItemIds`, `PriorSeenTaskIds`). Selection prefers items and stimuli that are **not** in that set, then the least exposed. It is a preference: a thin band still delivers and never borrows another band. |
| Exposure cap | `PlacementExposureWorker` rebuilds the item-exposure ledger every 15 minutes from the persisted attempts of the last 60 days, so ordering survives a deploy and both blue/green slots. The admin page shows attempts counted, never-served items and **hot** items (met by 35 percent or more of the attempts once 20 attempts back the figure). |
| Same-stimulus units | A Reading or Listening confirmation unit now takes the next item and then only its stimulus-mates, so one unit never mixes items of two texts or clips (a latent defect of the pilot engine: the unit showed only the last item's text). |

Self-check (Admin > Placement) gained: packs loaded, a seen Reading stimulus is not chosen again while an unseen one
exists, the Writing set rotates for a candidate who met set A, the Speaking set rotates only once its recordings exist
(checked with no clips and with all clips), eight Speaking tasks per route and set, and the audio-variant choice.

### 6C. Audio variants and accents (second closure pass, 2026-10-21)

The shipped recordings are one machine voice. The specification asks for varied, internationally understandable
accents on the operational audio. **Admin > Placement > Listening audio and accents** makes another recording of the
**same script** in a chosen accent with chosen synthetic voices (ElevenLabs, the platform's existing text-to-speech
provider and the key already under Admin > Voice design), on an admin click only. A conversation is voiced by two
voices (speaker A and B), a monologue or a prompt by one. A new clip is **pending**; a person listens to the whole clip
and approves it (the server refuses approval without the "I listened" confirmation). Only **approved** clips are ever
played: each attempt hears one approved clip of a recording, chosen by a stable hash of the attempt and the recording
(a reload plays the same clip; the clip's own duration drives the unit time budget). A recording with no approved clip
keeps its shipped audio. Clips and the review index live in the platform file storage
(`placement/audio-variants/...`), never in git or the database. Covers the 21 Listening stimuli and the Speaking
prompts that are heard. Scoring is unchanged: grading assesses intelligibility and communication, never an accent.

**Bulk run (owner order 2026-10-21; corrected by owner directive 2026-10-24).** When recordings have no playable
audio, the audio card shows **Make every clip**: the admin picks one or two voice sets (an accent plus a voice for
speakers A and B; sets are used in turn for accent variety), and the page repeats
`POST /v1/admin/placement/audio/bulk` (two recordings per request, so a run can be stopped and resumed) until none
remain. **The run never approves.** Each clip it makes is pending and is played to a candidate only after a person has
listened to the whole clip and approved it (owner directive 2026-10-24: any newly created clip requires human listening
and approval). The review stores that confirmation with the clip; an approval recorded without it - the retired
bulk-approve path, which labelled its approvals "Approved in bulk without listening" - **does not serve**, is flagged on
the admin card, and can be listened to and approved properly. Each review is audited. Withdrawing an approval is also
audited.

A **pack Listening recording** (`lsn-parallel-1`) and a **pack Speaking prompt** (`spk-form-b`) have no shipped audio. They are held
back, never served silent, until a clip a person listened to and approved exists, and then the same mechanism serves
them (the clip's own duration drives its time budget). The Listening parallel forms switch on recording by recording as
clips are approved; a Speaking set switches on for a route once all four of its heard prompts have such a clip.
Withdrawing the approval of a clip while a candidate is mid-attempt on that prompt leaves that attempt without audio for
it (reported as a technical failure), so withdraw only when no one is mid-test.
Withdrawing the approval of a clip while a candidate is mid-attempt on that prompt leaves that attempt without audio for it
(reported as a technical failure), so withdraw only when no one is mid-test.

What is **not** done by code: the click. Adding the ElevenLabs key, choosing the voices and pressing the bulk run is the
admin's, and so is listening to and approving each clip it makes. Until both are done the alternate Listening recordings
and Speaking sets are written, validated and visible on the inventory ("waiting for audio"), but candidates are served
the pilot content exactly as before.

## 7. Journey gap analysis (brief section 6 format; final PASS / FAIL table: `docs/PLACEMENT-CLOSURE-2026-10-20.md`)

| Area | Status | Detail |
|---|---|---|
| Single account system, return to /placement-test | PASS | `next` preserved end to end; attribution read from `next` |
| Free-test value on entry | DONE | value block on the placement sign-up |
| Goal selection, guidance only | DONE | five goals + optional note; stored per attempt; never alters scoring |
| Overview: parts, adaptivity, time, breaks, resume | DONE | |
| One compact readiness check + quick re-checks | DONE | pass / warn / fail, unsupported-browser warning, level meter, clipping detection |
| Mini tutorial | DONE | enforced replay limit, in-place microphone example |
| Parts 1-3 adaptive, first-play lock, timers, replay | PASS | not rebuilt; idempotent module start, plays-left line, Reading two-column layout |
| Save & Exit between parts and at core checkpoint | DONE | leave guards during active items; cross-device resume; server answer wins |
| Speaking max 2 attempts, final scored, count recorded | DONE | server-enforced; failed uploads counted, never silently retried |
| Writing 3 tasks, server clock, draft restore | DONE | server-anchored deadline, server draft read-back, late submissions recorded |
| Productive results automated / near-instant | DONE - owner action | native rating on the direct AI path; **needs the provider rows configured** (Section 8) or responses queue for review; lost ratings are restarted by the sweep; nothing waits past 30 minutes |
| Richer result: sub-skills, strengths, priorities, action plan, goal guidance, confidence explanation | DONE | owner's taxonomy (6A); profile-type label; evidence counts |
| Grammar / Vocabulary separate, never averaged | PASS | |
| No false conversions, no validity claims | PASS | claims scanner on every report; exam-score and conversion patterns added |
| History: version, profile, confidence, change since previous, retest advice | DONE | comparison only when the evidence is comparable |
| No camera | PASS | |
| Culturally / profession neutral content | IMPROVE -> DEFERRED | bank content review is part of calibration |
| Honest evidence | PASS | technical failure, an empty confirmation block and a missing rater trait are never scored as low English; canned pronunciation / fluency / construct examples removed |
| Item inventory matrix | DONE | Section 6 + live admin view with the section 12 flags |
| Speaking "coherence" as its own sub-skill | DONE | method 2.1.0-beta |
| Writing "cohesion" / "register" as own sub-skills | DONE | method 2.1.0-beta |
| Operations: latency, queue age, media / upload / 5xx rates, cost per attempt, alerts | DONE | Admin > Placement operations card; alerts in the admin alert center |
| Privacy: retention configurable, erasure on account deletion, no raw text / audio in logs | DONE | Section 8 |

## 8. Operations

- **Flags and retention:** Admin > Runtime settings > Placement test: `Placement enabled`, `Beta only`, `Beta emails`,
  `Retention days` (7-730, default 90; env fallback `Features:PlacementRetentionDays`). Keep `BetaOnly` on until the
  owner's real-device UAT passes. **Beta only defaults to OFF** at the server: enabling the test without it opens it to
  every learner. Setting `Enabled` off is the instant kill switch (the routes answer 404 within about 30 seconds).
- **Automated rating (owner order 2026-10-23):** Speaking and Writing are rated on the OpenCode subscription (provider row
  `opencode`, which must be active with its key in Admin > AI providers). Writing: DeepSeek V4.1 Flash at max reasoning. Speaking:
  MiMo V2.6 Flash (backup V2.5) listens and writes the structured report (section 5), DeepSeek V4.1 Flash rates it. If DeepSeek fails,
  GLM-5.3 Flash rates the same text as the second rater. UBAG is not part of the placement path. Admin > Placement shows "Automated
  rating On / Partial / Off". While it is off or the provider is down, responses wait and are retried automatically (below); nothing is
  ever scored by guesswork. Not tested: run the Rating check on the Operations card after a deploy.
- **Automation of every rating task (owner order 2026-10-23).** Every Speaking and Writing rating is held in the session store until it is done; nothing is lost if a process dies. A **temporary** provider error (busy 429/503, unreachable, a failed or empty call, a timeout, a refused token, a missing model, the control plane saying not now) never sends the response to a person: the task stays "being assessed", the failure is recorded (`task_meta`: `rating_attempts`, `last_rating_error`, `next_rating_attempt_at`) and the rating sweep (every 2 minutes) starts the next automatic attempt when `next_rating_attempt_at` is due, **every 15 minutes**. Inside one attempt a failure that proves the call never finished (busy, failed call, empty reply) gets one quick second try after 20 seconds; a timeout is never replayed inside the attempt because the call may still be running. The status poll does not start attempts for a held task, so the 15-minute rhythm holds. After **24 hours** a task that still cannot be rated is queued for a person with the reason `rating_retries_exhausted`; an unreadable recording (`audio_unreadable`), an empty recording or a non-English one go to a person at once, because retrying cannot change them. Admin > Placement > Operations shows how many responses are held, when the next attempt is due and the last error of each, and raises `placement_provider_retrying` (warning) and `placement_retries_exhausted` (critical).
- **Reasoning-effort comparison (measured 2026-10-23, admin API stages `compare-writing|speaking|listening`, no UI button).** DeepSeek V4.1 Flash, Writing (3 samples x 2 repeats): high valid 6/6, median 21.8 s, trait average weak/mid/strong 2.50/3.92/5.00, repeat spread 0.06; xhigh 6/6, 24.5 s, 2.17/3.83/4.83, 0.11; max 6/6, 20.9 s, 2.42/4.00/5.00, 0.17. DeepSeek rating a Speaking report (3 reports): high median 9.6 s, 2.17/3.33/5.00; xhigh 8.6 s, 2.17/3.50/5.00; max 16.5 s, 2.17/3.67/5.00. Every effort ordered weak < mid < strong; differences between efforts are within run-to-run noise, so max (owner order) stays. MiMo V2.6 Flash listening (3 runs): high 8.2 s and max 7.2 s, identical transcripts (agreement 1.00); xhigh is REJECTED by the gateway (HTTP 400 Param Incorrect). Production uses max for both models. No human-scored gold set exists, so this measured validity, speed, ordering and consistency, not accuracy against human raters.
- **Result timing and notification.** The candidate never has to keep the page open. When the last submitted task is rated the rating pipeline itself stores the finished result in the history (`PlacementResultStore`, the same row the result page writes) so the dashboard and history show it, and sends the learner notification `LearnerPlacementResultReady` (bell, email, push; once per session). A fast result appears at once; a second-rater or retry result appears automatically when it lands.
- **Request tracking.** Every physical provider call is one `AiUsageRecord` (feature `placement.speaking.listen`, `placement.speaking.rate`, `placement.writing.rate`); success rows carry the attempt (and the provider's call id when it returns one) in the policy trace (`placement.rate;try=1`), failure rows carry the classified reason, always prefixed with the provider that failed (`opencode_overloaded`, `opencode_timeout`, `opencode_unreachable`, `opencode_call_failed`, `opencode_empty_reply`, `opencode_auth`, `opencode_model_unavailable`, `opencode_not_configured`, `opencode_rejected`, `opencode_bad_reply`, `opencode_output_limit`, `opencode_http_NNN`, `ai_control_plane_refused`, `opencode_error`) and one safe sentence, never a body, prompt or credential (older rows may carry `ubag_*` codes from before 2026-10-23). The Operations card has an "AI request tracking" block (calls and failures over 24 hours and 30 days; per route success rate, median and 95th-percentile latency and tokens, with the DeepSeek and the second-rater routes listed separately; Speaking and Writing success rates; the share of successful ratings the second rater made; OpenCode calls and tokens; failures by reason; the last 10 failures with their trace) and the alert `placement_ai_failures`. The Assessment block adds the share of responses that ended with a person.
- **Rating check (admin click only).** Operations > "Rating check" runs one stage through the real provider: `models` (one real, free `GET /models` proves the stored OpenCode key is accepted and the gateway answers), `writing` (one Writing rating by the primary rater only, never the second rater), `second-rater` (one Writing rating by the second rater on its own; skipped when the second rater is switched off or points at the primary), `speaking` (one approved sample clip: MiMo listens, DeepSeek rates; the backup listener and the second rater are not used, so the check proves the configured primary), `audio` (the same clip rated by the OpenAI audio model, manual proof only), `opencode-audio` (the same clip sent to DeepSeek V4.1 Flash and to the audio-capable MiMo V2.6 Flash and V2.5; each passes only if it returns a readable listening report with speech present and real words) and `opencode-audio-formats` (the clip to DeepSeek and GLM in several request shapes; measured 2026-10-23: DeepSeek hears none). `POST /v1/admin/placement/rating/live-check?stage=...`; audited, rate limited, never on a schedule and never in CI.
- **Assessment processing:** a submission is stored first and rated in the background. `submitted_at` is stored per task;
  the rating sweep (every 2 minutes) restarts a task that has no rating after 12 minutes and queues it for a person after
  30 minutes (`rating_timed_out`), so nothing is "being assessed" for ever. The operations card shows pending tasks, the
  oldest age and median / p95 seconds from submission to rating.
- **Launch alerts** (Admin alert center `/admin/system/health?view=alerts`, computed live from the operations report; every CRITICAL rule is also logged as an error and sent to the admins as an in-app notification plus an immediate email, at most once per rule per six hours, by `PlacementAlertWorker` every 5 minutes):
  readiness closed or repeatedly refusing attempts (critical); more than 2 percent of placement requests failing with a
  server error over 10 minutes, with at least 10 requests (critical); technical-media replacement above 5 percent over 15
  minutes, with at least 20 units (warning); 3 or more recordings refused as an unsupported format in 15 minutes
  (critical - the former engine's HTTP 415, which should be zero); responses still unassessed after 10 minutes, or 10 or
  more waiting (warning), 30 minutes (critical); cost per completed attempt above 2x the 14-day baseline (warning); the
  readiness gate bypassed, a rater not configured, a Speaking price missing (warning / info). The request, media and
  upload rates are **in-process counters** (they restart with a deploy and are per blue/green slot); everything else is durable.
- **Telemetry:** per attempt the session stores method version, device class, goal, part start / end, unit and item ids,
  response times, omissions, replay counts, technical-media exclusions, recording attempts and upload facts, per-task
  submit time, auto-submit, lateness, autosave errors, word count, rater model / prompt / rubric version, confidence and
  review status, and the browser-reported event counters. Logs carry ids, timings, codes and versions - never audio or
  candidate text.
- **Retention (report this number):** the configured period (**90 days** until an admin changes it) applies to a session's
  Speaking recordings and to abandoned attempts (removed whole, with their review-queue entries). A session with a stored
  result keeps its result, answers, ratings and Writing text (policy unchanged this release); the history row is permanent
  until the account is deleted. A session with an **open** review-queue entry is kept at most 30 days longer. Behavioural
  session flags no longer exempt a session from retention. The sweep logs one line per run with the period it applied.
- **Account deletion:** the learner's own account deletion and the administrator's permanent delete both remove the
  Speaking recordings, every attempt, the review-queue entries, the result history, the extra-time grants and the audit
  entries about them (`PlacementErasureService`).
- **Staff access:** recordings, transcripts and review data are admin / review-ops only; recording playback, rescore and
  human score are audited (who, what, when).
- **Rollback:** previous release by SHA (`gh workflow run production-deploy.yml -f sha=<previous-sha>`); the new column
  and tables are additive and old stored sessions read unchanged (a session without `method_version` is a five-trait
  attempt). Last known good: see `PROGRESS.md`. `ASSESSMENT_READINESS_GATE=false` is **not** a rollback: it bypasses the
  readiness gate and the operations card warns while it is set.
- **Self-check:** Admin > Placement > *Run self-check* (admin click only, writes nothing, calls no AI provider).

## 9. Owner UAT (one complete pass)

URL: **https://app.oetwithdrhesham.co.uk/placement-test** (owner account on the `Placement.BetaEmails` list).
Follow `docs/PLACEMENT-REAL-DEVICE-CHECKLIST.md` (including section 14A, admin and operations). Before starting, press *Run
self-check* in Admin > Placement and confirm it is all green.

## 10. Deferred - calibration (a separate evidence programme, must not delay launch)

Item difficulty and discrimination, reliability and error, exposure analysis against real traffic, CEFR standard
setting, response-time analysis, DIF / fairness, productive-score agreement with human benchmarks (including anchoring
the six-trait rubric), external exam linking, and the move from pilot to a global adaptive bank. Until then:
"indicative placement estimate", "diagnostic profile", confidence Low or Moderate, no stronger validation claim. The
closure specification itself marks these DEFER (they need field data a developer cannot produce).

**Closed in the second pass (2026-10-21), no longer deferred:** the Language Systems blueprint coverage, Reading, Writing,
Listening and Speaking parallel forms, the low-overlap retest policy and exposure cap (6B), and the accent-variety audio
mechanism (6C).

**Still open after the second pass, and why:** (1) an independent expert review of the five packs (the owner approved them on 2026-10-21; nothing is calibrated);
(2) the clips for the alternate Listening recordings and Speaking sets: the bulk run makes them (needs the ElevenLabs
key) and a person must listen to and approve each one before it serves, plus more accents of the shipped ones; (3) the real-device
UAT and the measured production figures (latency, cost), which need real attempts.

## 12. Audio delivery, manifest and zero-runtime-TTS proof (1 Dec 2026)

Source: the "Free Placement Test final consolidated engineering specification" of 1 Dec 2026, section 02 (L-01 generate once and deliver many times, L-02 audio quality gate, L-03 playback) and section 08 (C-01 cost). This section records what the audio stream built, the proof that no candidate request can generate speech, and what only a person can do. Playback behaviour (L-03) belongs to the player stream; the delivery facts that bear on it are in 12.6.

### 12.1 What the audio stream built

| Requirement | Built | Where |
|---|---|---|
| L-01 stable asset id and approved version | A shipped recording is `{asset}.mp3`, version `v1`. A generated clip is `{asset}~{variantId}.wav`; the variant id is a fresh GUID and the clip's file is written once and never rewritten, so one file name is one content for ever. The unit a candidate is served stores that file name, so a reload keeps the same version. | `PlacementAudioCatalog.FileNameOf`, `ServingPool`, `Choose`; `PlacementAudioStudioService.MakeVariantAsync` |
| L-01 audio manifest (required evidence) | `GET /v1/admin/placement/audio/manifest` and the "Download manifest (JSON)" button on Admin > Placement > Listening audio and accents | `PlacementAudioStudioService.BuildManifestAsync`, `PlacementAudioManifestEndpoints` |
| L-01 highest suitable quality; model and settings recorded | Recording quality (24 kHz or 44.1 kHz PCM with an automatic step-down), the voice model and the voice settings are admin settings and are stored on every clip | Tunables `placement.studio_output_format`, `placement.studio_model_id`; `SynthesizePcmAsync`, `FormatChain`, `ResolveModel` |
| L-01 replace all audio | The bulk run can replace the shipped recordings too (admin setting `placement.studio_bulk_include_shipped`, off by default); it only makes clips, a person approves each | `IsBulkTarget`, `GenerateBatchAsync` |
| L-02 objective quality gate | Server-computed checks stored with each clip and shown on its card before approval (12.5) | `PlacementAudioQualityGate` |
| L-02 human gate | Unchanged (owner directive 2026-10-24): approval needs the reviewer's "I listened" confirmation; a clip with automatic warnings also needs the reviewer to confirm they read them | `SetStatusAsync`, `quality-placement-audio-card.tsx` |

### 12.2 Proof of zero runtime TTS (L-01 fourth bullet)

Method: every way audio reaches a candidate was traced, then searched with `grep` across `backend/src/OetLearner.Api/Services/Placement`, `Endpoints/PlacementEndpoints.cs`, `components/placement`, `lib/api/placement.ts`, `lib/api/binary.ts` and `app`, `components`, `lib`, `hooks`, `contexts` for `speechSynthesis`, `SpeechSynthesisUtterance`, `elevenlabs`, `text-to-speech`, `SynthesizeAsync` and `ConversationElevenLabsClient`. Line numbers are at the time of writing (other streams edit these files); the symbol names are the stable reference.

| Candidate path | Code | What it does | Generates speech? |
|---|---|---|---|
| Listening unit audio (locator and confirmation units) | `PlacementAssessmentService.cs`: both `_audio.ChooseFor(...)` calls (about lines 750 and 846) build `/api/media/audio/<file>`; a unit whose shipped recording is unhealthy is skipped unless an approved clip exists (`SelectStimulusId`, and the `_audio.HasApproved` filter near line 680) | Picks a file name from the stored index | No |
| Speaking prompt audio | `PlacementProductiveService.cs`: `PromptAudioFor` (about line 404) and `PromptAudioForAttempt` (about line 422); `SpeakingPromptReady` (about line 359) holds back a heard task that has no recording | Picks a file name; a task with no shipped or approved recording is not served | No |
| Fetching any of them | `PlacementEndpoints.cs` `GET /v1/placement/audio/{fileName}` (about line 292) calls `PlacementGateway.OpenAudioAsync` (about line 342): a name with `~` reads an APPROVED stored clip through `PlacementAudioCatalog.ReadAsync` (`IFileStorage.OpenReadAsync`), any other name reads `v1.mp3` from disk through `GetAudioPath` / `PlacementSeedBank.Mp3PathFor`; a missing or unapproved clip is a 404 (`placement_audio_unavailable`), never another clip and never speech | Reads stored bytes | No |
| Sound check, tutorial example, readiness clip | `lib/api/placement.ts` `PLACEMENT_SOUND_CHECK_AUDIO_PATH` = `/v1/placement/audio/sample_tone.mp3` through `fetchPlacementSoundCheckUrl`; `components/placement/placement-sound-check.ts` (`useSoundCheckClip`, `new Audio(url)`), used by `placement-readiness.tsx`, `placement-tutorial.tsx` and `AudioCheckCard` in `placement-preflight.tsx`. The file is `CALIBRATION-DEMO-TONE/v1.mp3`, a 3 s calibration tone (48,944 bytes) | Plays a stored tone | No |
| Listening player | `components/placement/placement-unit-audio.tsx`: `fetchAuthorizedObjectUrl(apiPath)`, then the shared `HTMLAudioElement` (`getListeningAudio()` in `placement-preflight.tsx`) | Plays the fetched blob | No |
| Speaking prompt player | `components/placement/placement-speaking-audio.tsx`: `fetchAuthorizedObjectUrl(apiPath)`, then `new Audio()` | Plays the fetched blob | No |
| Autoplay unlock | `primePlacementAudio` in `placement-preflight.tsx` sets the shared element to `SILENT_WAV`, a `data:audio/wav` URI of a few bytes | Silence, no network | No |
| Browser speech | No `speechSynthesis` or `SpeechSynthesisUtterance` anywhere in `app`, `components`, `lib`, `hooks` or `contexts` | None | No |
| The only code that calls the voice provider | `PlacementAudioStudioService` (`SynthesizePcmAsync`, `ListVoicesAsync`, `TryVoiceNamesAsync`). The class is referenced only by the `adminPlacement` routes `/v1/admin/placement/audio*` in `PlacementEndpoints.cs` (about lines 579 to 662), by its DI registration in `PlacementEngineRegistration.cs`, and by two pure helpers (`SplitSegments`, `BuildWav`) that `PlacementEngineSelfCheck.cs` calls without any provider | Admin click only (`AdminReviewOps`), never a schedule, never a candidate | Admin only |

Consequences, all by reading the code: opening a test, pressing Play, refreshing, reconnecting or retaking runs the paths above and nothing else, so none of them can start a generation call; a missing approved clip results in the shipped file, an unserved item (the recording is held back from selection) or a 404 that the player shows as the recoverable "Audio unavailable" state; no browser fallback voice exists. Not proven by reading code, and left to the manual evidence: a network trace of a full test on real devices (12.7).

Shipped audio that no candidate path references: the six `WRT-*-D` dictation prompts (`Data/Placement/audio/prompts/WRT-*-D/v1.mp3`). Writing task selection serves only `ScoredInWritingLevel` tasks (`WritingTasksForAttempt` and `ChooseWritingForm` in `PlacementProductiveService.cs`) and these tasks are not scored, so they are never served. The manifest lists them as `writing_dictation_prompt_not_served`.

### 12.3 The audio manifest

`GET /v1/admin/placement/audio/manifest` (permission `AdminReviewOps`, read-only, admin click only; it reads the audio index and the stored files, writes nothing and calls no generation). Query: `verify` (default true: re-read each stored file to prove its size and SHA-256 and to measure older clips; `verify=false` is a quick read from the index) and `voiceNames` (default false: look the voice names up with one read of the provider's voice list). The Download button saves the response as `placement-audio-manifest-YYYY-MM-DD.json`.

Contents:

- `delivery` and `generation`: the delivery route and rule, and the model, recording format, voice settings and pause the NEXT clip would use.
- `totals`: recordings, how many are served (by an approved clip or by the shipped recording) and how many are not; clips total, serving, pending, rejected, approved without listening (these do not serve), with stored warnings, without stored checks; bytes; generation calls recorded and, for clips made before calls were recorded, estimated from the script's lines.
- `units[]`: one per heard recording (the 21 Listening stimuli and the heard Speaking prompts of the pilot bank and of loaded packs): stable `asset_id`, kind, band or route, pack, speaker count, script words and `script_sha256` (the fingerprint of the approved script), `currently_served`, `serving_source` (`approved_clip`, `shipped_recording` or `none`), `versions_in_use` (`v1` or the serving variant ids), `serving_pool` (the file names an attempt can hear, in the order delivery indexes them), the shipped recording (file name, size, duration, SHA-256) and every clip: state, accent, voice ids (and names when asked), model, output format, sample rate, voice settings, size, duration, stored and recomputed SHA-256 and whether they match, who made it and when, who reviewed it and when, the "I listened" confirmation, its position in the serving pool and its automatic checks.
- `other_shipped[]`: shipped files that are not a recording of the bank (the sound-check tone and the unserved dictation prompts).
- `rows[]`: the same inventory as one flat row per file (scalar values only), ready for a spreadsheet.

"Which clip an attempt hears first": there is no single first clip. An attempt hears `serving_pool[hash(sessionId|assetId) % pool size]` (a stable FNV-1a hash, so a reload plays the same clip); with one approved clip everyone hears it; with none, the shipped recording.

What the manifest cannot show: invoiced ElevenLabs usage (the studio writes no `AiUsageRecord`; read the provider's own usage page for the bill) and anything about clips approved before the "I listened" confirmation existed beyond what the index recorded. Clips made before this change carry no generation record (model, format, hash); the manifest marks them `older_clip_without_generation_record` and fills in what it can measure from the stored file.

### 12.4 Generation settings (what is used, what an admin can choose)

- Provider ElevenLabs through the platform's existing key and options (Admin > Voice design). Model: the admin setting "Audio studio: voice model" when set, else the model saved under Admin > Voice design, else `eleven_multilingual_v2`. Voice settings (stability, similarity, style, speaker boost) come from Admin > Voice design and are stored on each clip. Voices are chosen per speaker on the card; no voice id is ever supplied by code.
- Recording format: raw 16-bit mono PCM wrapped in WAV. The admin setting "Audio studio: recording quality" chooses `pcm_24000` (default, about 2.9 MB a minute) or `pcm_44100` (about 5.3 MB a minute, higher plans only). With `pcm_44100` the studio asks first and, when the account refuses the format (a 400, 402, 403 or 422 answer that names the format), steps down to 24 kHz on the first line only; any other refusal (bad voice, no credit, rate limit) is a real failure and is reported. The format actually used is stored on the clip.
- Default accent: none is imposed. The card fills the accent label from the chosen voice's own accent label; British is chosen by choosing British voices.
- Auditioning: make several pending clips of one recording with different voices (the same form, repeated), listen to each, approve one and reject the others. A per-clip override of model, format or stability is not available (the request shape is shared; the settings above are global).
- Decision recorded for the owner: the default stays at 24 kHz. The longest shipped recording is 35.6 s and 569,900 bytes (128 kbps mp3); its 24 kHz WAV equivalent is about 1.7 MB and a 44.1 kHz one about 3.1 MB, which on a 1 Mbps connection is about 14 s and 25 s against the Listening player's 30 s guard (12.6). Pack recordings and longer scripts are longer. Switch to 44.1 kHz only once delivery is lighter (a compact delivery file next to the master) or the player waits on download progress.

### 12.5 Quality gate (L-02): what is measured

Computed in managed code on the PCM the provider returned (no ffmpeg, no provider call) when a clip is made, stored with it and shown on the clip card before approval. They are warnings: nothing here approves or rejects a clip, and a person still listens to all of it. A clip with warnings also needs the reviewer to tick that they read them. A fault in the checks never stops a clip being made (it is stored without them and the card says so). Clips made earlier are measured again from their stored file when the manifest is built with `verify=true`.

| Check | Warning code | Admin setting (Admin > Settings > All backend tunables, area Placement; default) |
|---|---|---|
| Pace: words of the script over the time between the first and the last sound | `too_fast`, `too_slow` | Audio check: fastest pace (200) and slowest pace (70) words a minute |
| Silence inside the clip | `long_pause` | longest pause (2000 ms); level counted as silence (-45 dBFS) |
| Silence at the start or end | `leading_silence`, `trailing_silence` | longest start or end silence (1500 ms) |
| Audio cut off | `abrupt_end` | least silence after the last word (20 ms) |
| Clipping | `clipping` | most clipped samples (20) |
| Quiet clip | `too_quiet` | quietest speech (-32 dBFS) |
| Volume between the lines of a conversation | `uneven_volume` | largest volume gap between lines (8 dB) |
| Silent clip | `no_speech` (severity fail) | none |

Follow-ups that need ffmpeg or a transcription call and were NOT built: integrated loudness in LUFS and true peak (EBU R128), noise floor and room-tone consistency, spectral artefacts that point to a robotic or distorted voice, and an automatic transcript of each clip compared with its script. The existing `FfmpegSpeakingAudioTranscoder` is not reusable for this: its process helper is private and it decodes to 16 kHz mono and re-encodes at 48 kbps, so it would measure a degraded copy.

### 12.6 Delivery (L-01 last bullet)

- Content type: shipped recordings are served as `audio/mpeg`; a clip as the `content_type` stored on it (`audio/wav`). Both go through `Results.File(..., enableRangeProcessing: true)`, which sets `Content-Length` and `Accept-Ranges: bytes` and answers range requests with 206.
- Caching headers: none are sent today. The audio route is bearer-gated, so any cache must be `private`. A clip's file name is immutable (written once under a fresh GUID, never rewritten, never deleted by code), so its content can never change under the same name: `Cache-Control: private, max-age=86400` is safe for `~variantId` names (a much longer value would keep a withdrawn clip playable from a browser cache for that long). The shipped `{asset}.mp3` name is NOT immutable (the file is `v1.mp3` inside the app image and a deploy can replace it): `Cache-Control: private, max-age=3600` at most. No validators (`ETag`, `Last-Modified`) are sent; `Results.File(path, ...)` accepts `lastModified` and an entity tag if revalidation is wanted.
- Service worker: `public/sw.js` bypasses exam media (`EXAM_MEDIA_API`: `/v1/media/{id}/content` and `/v1/listening/audio/`) but not `/v1/placement/audio/`, so every placement clip is also copied into Cache Storage by `networkFirstApi` (and can be replayed offline for up to 24 hours). The reasons given for the exam-media bypass (large one-play bodies, quota cost, no offline benefit) apply to placement clips. Adding `placement\/audio\/` to that pattern and bumping `CACHE_VERSION` would stop it and purge the copies. Not done by the audio stream (it does not own that file).
- Storage and CDN: delivery is by the API itself, from the platform file storage (generated clips) or the API image (shipped recordings). There is no CDN in front of the audio route; CDN delivery is an infrastructure change, not a code change in this stream.
- `fetchAuthorizedObjectUrl` (`lib/api/binary.ts`) on a slow connection: (1) `fetchWithTimeout` clears its 30 s timer when the response HEADERS arrive, so `response.blob()` has no timeout, no abort and no progress, and a stalled body waits for the browser; (2) there is no retry, so one transient network or 5xx error becomes `audio_unavailable`; (3) the Listening player's own guard (`readyTimeoutRef`, 30 s, cleared on `loadedmetadata`) counts the whole download, so a slow but progressing download is reported as `media_timeout`; (4) no progress is shown and nothing can play before the whole file is in memory; (5) with no cache headers a refresh downloads the whole clip again. Recommended: a stall-based timeout (reset on every received chunk through `response.body.getReader()`), one or two bounded retries with back-off for network errors, 429 and 5xx, a visible progress or "slow connection" state, and a compact delivery file next to the WAV master (needs an encoder, see 12.5).

### 12.7 Owner actions required (code cannot do these)

1. Confirm the ElevenLabs plan and character allowance (Admin > Voice design holds the key). 44.1 kHz needs a higher plan; 24 kHz works on all. Choose "Audio studio: recording quality" and, if wanted, "Audio studio: voice model".
2. Choose natural British voices for speakers A and B and audition them: make two or three pending clips of the same recording with different voices (the per-recording "Make the clip" form) and listen before committing to a voice set.
3. Switch on "Audio studio: bulk run replaces shipped recordings too" (Admin > Settings > All backend tunables, area Placement) and run "Make every clip". Without that setting the bulk run only makes clips for recordings that have no playable audio. The run makes pending clips only; it never approves.
4. Listen to the whole of every new clip, read its automatic warnings, and approve or reject it. Approve exactly one clip per recording if every candidate must hear the same final version; approve two voice sets if accent variety is wanted. Nothing the code does replaces this step (owner directive 2026-10-24). Until a clip is approved the shipped recording keeps serving; the audio is not regenerated until this is done.
5. Do not withdraw an approval while someone is mid-test: that attempt loses the audio for that unit (reported as a technical failure).
6. After approving, press Download manifest (JSON) and keep the file as the L-01 inventory (asset ids, versions, review state, hashes, settings).
7. The network traces and real-device playback (desktop browsers and the Android, iOS, Windows and macOS app webviews, fresh and repeated attempts, a slow connection) are manual evidence: capture a HAR of one full test and check that every audio request is `GET /v1/placement/audio/...` and that none goes to `api.elevenlabs.io`.
8. Decide whether the sound-check clip stays a 3 s tone (it is not speech) or becomes a spoken British sample; a spoken one needs a new asset and a small change to how the sound-check URL is chosen (not built).
9. Decide whether to add CDN delivery and the service-worker bypass of 12.6.

## 11. Cost report and controls (1 Dec 2026)

Owner specification of 1 Dec 2026, section 08 (C-01, C-02, C-03). Admin > Placement > Operations > **Measured cost report (last 30 days)**
(`GET /v1/admin/placement/ops`, field `costReport`). Read-only: it calls no AI provider and writes nothing.

**How to read it**

- **Source.** Every figure is a recorded provider call (`AiUsageRecords`, joined to its control-plane operation, whose resource id carries a hash of the
  session and task) plus the stored sessions. The report holds no price list. A figure that cannot be measured says "not measured"; it is never shown as 0.
- **Price missing.** A call that succeeded, recorded tokens and recorded no cost means the provider row has no price. It is counted as unpriced, and every cost
  beside it is marked "price missing" (a lower bound). Fix: set the per-token price on the OpenCode row (Admin > AI providers).
- **Per skill.** Listening and Reading are marked from the stored key: no AI call, so their AI cost is zero by construction (their audio is reported in bytes).
  Speaking is one listening call plus one rating call per recording; Writing is one rating call per response. *Spend* is every call of the window (unfinished
  attempts and failed calls included). *Mean* and *95th percentile per attempt* are over completed attempts (both productive parts finished in the last 30 days).
  *Per successful assessment* is all the skill's spend divided by the tasks that ended with a live, usable automated rating, so waste is included.
- **Complete attempt.** Mean, 95th percentile (nearest rank: with few attempts it is the highest), highest, and *fully loaded* = all placement spend of the window
  divided by completed attempts (it carries the cost of attempts that were never finished).
- **Failures and retries.** Failed share of calls and what failed calls cost, *follow-up calls* (the backup listener, the second rater and the quick retry, read from
  the step suffix of the resource id), tasks that needed at least one automatic retry, and calls that cannot be tied to a task (in the spend, in no per-attempt figure).
- **Projection at 100, 1,000 and 10,000 completed tests** = the measured mean x N, the 95th percentile x N (a safe upper line that assumes every test is as dear as
  the 95th-percentile one) and the fully loaded mean x N, plus audio played and data stored per N. Below `placement.cost_projection_min_attempts` completed attempts
  (default 20) the card says "not enough data", shows N of the number needed and calls the figures indicative only. With no completed attempt there is nothing to project.
- **Bytes.** *Audio played* is one play of each recording the attempt was served (the clip an approved accent variant serves now, else the shipped file size).
  *Stored* is the attempt's Speaking recordings (every attempt kept) plus its Writing text. *Audio the platform keeps* is the shipped manifest assets that have a file
  and the accent variants in the audio index.
- **Not measured here:** the voice-provider credits of the one-time audio generation (the audio studio does not record them per clip: read the provider's own usage
  page) and any egress beyond the byte counts above.

**Budget and abuse controls** (Admin > Settings > All backend tunables > Placement; defaults off; never a token quota and never a block on a rating)

| Key | Default | What it does |
|---|---|---|
| `placement.spend_alert_day_usd` | 0 (off) | Alerts the admins (alert centre plus the 6-hourly admin message) when today's (UTC) placement AI spend reaches this line. Alert only. |
| `placement.spend_alert_month_usd` | 0 (off) | The same for the UTC month so far. |
| `placement.max_starts_per_24h` | 0 (unlimited) | Most attempts one learner may START in a rolling 24 hours. Enforcement point: `PlacementAssessmentService.CreateSessionAsync` (count the learner's sessions created in the last 24 hours with `ListForCandidateAsync`, refuse with `PlacementEngineException.Limit`, which the gateway answers as `placement_attempt_limit`). A resume is never counted. The owner approves a number after reading the card; the card shows how many attempts one learner started in the last 24 hours. |
| `placement.cost_projection_min_attempts` | 20 | Completed attempts needed before the report calls its figures reliable. |
| `placement.ai_failure_alert_percent` / `placement.ai_failure_min_calls` | 25 % / 4 | The existing "AI calls are failing" alert, now admin-editable. |

The card also lists every setting that changes what the test costs (rater and listener model and effort, the second rater, answer-length and text-length limits,
recording-size limits, retry interval, parallel-call gate) with its value in force now. Fixed by design: Listening, Reading and Language Systems cost no AI call;
recordings and fixed prompts are made once; Speaking is assessed once after submission, no live agent.

**Safe reprocessing (C-03).** A response held for the automatic retry shows a **Retry now** button in the Automatic retry log (`POST /v1/admin/placement/ops/retry-now`,
audited as `PlacementRatingRetryNow`). It only brings the stored next-attempt time forward; the rating sweep (every 2 minutes) then starts the attempt through the
claim every automatic attempt takes, and a rating never starts for a response that already has one. A response that a person has, or that already has its rating, is
refused with the reason. Responses queued for a person are re-rated from the review console (Rescore), which is the existing explicit staff action.

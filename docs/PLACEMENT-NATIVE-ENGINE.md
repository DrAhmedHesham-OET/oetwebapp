# Placement Test - Native Engine (merged 2026-10-20)

The free **General English Placement Test** (GEPA) no longer runs as a separate private service.
The engine was ported into the OET API on 2026-10-20 (owner directive: "we are merging GEPA in this
OET Web App project"). This is the reference for the native engine, the closure brief of 19 Oct 2026
(`GEPA_Placement_Test_Final_Closure_Brief.pdf`) and the gap analysis the brief asks for.

**Verification stance (AGENTS.md, owner directive 2026-10-06):** nothing here was compiled or tested
locally. The change is verified by compiling in `Build images` (`dotnet publish`, `next build`), by the
post-deploy health proof, by the on-demand **Engine self-check** (Admin > Placement) and by the owner's own
UAT. It is "not tested - owner QA" until the owner says otherwise.

**Shipped:** `c80f6953e` (Build images run 39316388942, Deploy production run 39317381539, live on the blue slot,
`/health/ready` reports database and migrations `ok`, web and API serve the release SHA). Live probes after the deploy:
every `/v1/placement/*` and `/v1/admin/placement/*` route answers 401 without a session (routes exist and are protected),
`/placement-test` redirects to the placement sign-up, and `GET /v1/admin/placement/self-check` is POST-only (405 on GET).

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
  └─ PlacementGateway (facade, scoped)                         ownership check, error mapping, JSON bodies
       ├─ PlacementAssessmentService   sessions, Language Systems / Reading / Listening units,
       │                               §4.1 locator, §4.2 confirmation, technical exclusions
       ├─ PlacementProductiveService   Speaking / Writing tasks, 2-attempt recordings, background rating,
       │                               receptive + full result, review console, retention, inventory
       ├─ IPlacementRatingService      automated rating (direct AI path, feature codes below)
       ├─ IPlacementSessionStore       EF Core + PostgreSQL, one jsonb document per session, CAS version
       └─ IPlacementRecordingStore     IFileStorage  placement/recordings/{24 hex}.{webm|m4a|wav}
```

| Piece | Where |
|---|---|
| Models, contracts, pure rules | `backend/src/OetLearner.Api/Services/Placement/Engine/` (`PlacementEngineModels`, `PlacementEngineContracts`, `PlacementRouting`, `PlacementReporting`, `PlacementAudioProbe`) |
| Item bank + audio | `backend/src/OetLearner.Api/Data/Placement/` (`seed/*.json` with SHA-256 manifest, `audio/{stimuli,prompts}/<id>/v1.mp3`, `media_manifest.json`) |
| Tables | `PlacementEngineSessions` (jsonb state, `Version` CAS), `PlacementEngineReviewFlags`; migration `20270212090000_AddPlacementEngine`. The learner's durable history stays `PlacementResults`. |
| AI feature codes | `placement.speaking.rate`, `placement.writing.rate` (direct path, platform-only, ungrounded prefix `placement.`) |
| Admin | Admin > Placement: queue, item bank, thin cells, sub-skill matrix, **Engine self-check**, extra-time accommodations |
| Retired | HTTP client to the engine, `GEPA_ENGINE_BASE_URL`, `GEPA_SERVICE_TOKEN`, the engine service token, the separate VPS container. The matching deploy wiring (compose env entries, the API slots' `platform` network, env validation, network creation) was removed on 2026-10-20; a leftover env value is ignored. |

Behaviour kept exactly (ported from the Rust, same thresholds): the adaptive locator, confirmation blocks with the
no-cross-band rule, deterministic option order (FNV-1a + xorshift64), server-owned unit deadlines with a 3 s grace
window, first-play enforcement for Listening, technical-failure replacement units (3 reports end the module as
insufficient evidence), effort flags, route lift / wide-window rules, the Speaking / Writing evidence rules, the
claims-policy scanner, the headline rule, confidence capped at Low / Moderate, and `generatedAt` stamped at the real time.

## 3. Candidate journey as built

1. **Entry / account** - the placement sign-up (`/register?purpose=placement`) shows the free-test value, collects the
   minimum, verifies the email OTP and returns to `/placement-test`.
2. **Goal** - General English / IELTS / TOEFL / PTE / OET plus an optional target note (80 characters). Guidance only: the
   goal is stored on the attempt and changes the result *guidance*, never difficulty, routing or scoring.
3. **Overview** - five parts, adaptive nature, 60-85 minutes, breaks between parts, resume policy.
4. **Readiness check** - browser features, connection, real sound-check clip, microphone record / playback / upload
   (`purpose=readiness`: measured and discarded).
5. **Mini tutorial** - one practice question, one audio example, one microphone example; nothing is scored or sent.
6. **Parts 1-3** - Language Systems, Reading, Listening (adaptive, server timers, first-play lock, replay visible).
7. **Core checkpoint** - immediate foundation profile; *Continue* or *Save & exit*.
8. **Part 4 Speaking** - 8 responses; **at most 2 recording attempts per task** (server-counted), the submitted attempt is
   the one scored; the attempt count is recorded and shown to reviewers.
9. **Part 5 Writing** - 3 scored tasks only (the unscored diagnostic is never delivered), server-anchored countdown, autosave.
10. **Final profile** - four skills, sub-skill indicators, strengths, priorities, action plan, goal guidance, confidence
    explanation, Grammar & Vocabulary diagnostics (separate, never a fifth skill, never averaged).
11. **History** - per attempt: method version, skill profile, confidence, change since the previous attempt, retest advice.

*Save & exit* is offered only between parts and at the core checkpoint, never during an active timed, audio or
recording item (those register a leave guard). Progress is on the server after every answer, so an attempt resumes from
any device through `GET /v1/placement/session/active`.

## 4. API contract (additions to the existing `/v1/placement` surface)

| Route | Change |
|---|---|
| `POST /session` | body `{targetGoal, targetDetail?, deviceClass}`; goal validated against the five goals |
| `GET /session/active` | new: newest unfinished attempt (`{session}` or `{session: null}`) |
| `GET /session/{id}` | adds `target_detail`, `current_part` (1-5, 6 = all parts complete) |
| `POST /upload` | multipart `file`, `sessionId`, `taskId`, optional `purpose=readiness`; 3rd attempt = HTTP 409 `placement_attempt_limit` |
| speaking tasks | adds `maxAttempts`, `attemptsUsed`; submitted tasks are omitted on resume |
| speaking / writing submit | `status` `assessing` (normal), `rated`, `pending_review`, `unusable_queued_for_review`; `usable` may be null |
| `GET /result/status` | `{complete, assessed, speaking_ratings, writing_ratings, speaking_submitted, writing_submitted, pending_assessment}` |
| result report | adds `rulesetVersion`, `goal`, `subskills`, `strengths`, `priorities`, `actionPlan`, `processing`; a skill may be `processing` |
| `GET /history` | rows carry version, goal, confidence, headline, skills and `changeSincePrevious`; status may be `processing` |
| `POST /v1/admin/placement/self-check` | new, admin click only |

## 5. AI and cost audit (Speaking transcription, Speaking grading, Writing grading)

| Step | Provider / model | Local or API | Notes |
|---|---|---|---|
| Speaking transcription | **none** | - | the original engine never transcribed (its transcription prompt was dead code); the recording goes to the rater as audio |
| Speaking grading | Gemini native audio, provider row `gemini-pronunciation-audio`, model `gemini-3.5-flash` (row default) | paid API | feature `placement.speaking.rate`; needs the row's key (or the Pronunciation Gemini key) |
| Writing grading | Gemini, provider row `gemini-text`, model `gemini-3.5-flash` | paid API | feature `placement.writing.rate`; key falls back to the live-voice Gemini key |
| Anything unconfigured / failing | - | - | honest `pending_review` placeholder, `usable:false`, never a simulated score |

Each call is one `AiUsageRecord` through the direct recorder (cost is visible per feature code in the AI usage admin).

**Estimated cost** (estimates, not measurements; prices are the seeded `gemini-text` row: $1.5 / $9 per million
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
(one more call per task). Speaking cost is $0 on the usage record until prices are set on the
`gemini-pronunciation-audio` row.

Human review is for uncertain or technical cases only: a response is queued when it is unusable or carries a
flag other than the informational `audio_metrics_partial` (every browser recording has it, because webm / mp4 can only be
measured for duration).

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
| cohesion | 0 | 0 | 0 | 1 | 2 | 1 | 0 | 4 |
| synthesis | 0 | 0 | 0 | 2 | 1 | 1 | 2 | 6 |
| stance | 0 | 0 | 0 | 0 | 1 | 2 | 1 | 4 |

Listening by sub-skill and band:

| Sub-skill | Pre-A1 | A1 | A2 | B1 | B2 | C1 | C2 | Total |
|---|---|---|---|---|---|---|---|---|
| detail | 6 | 6 | 5 | 1 | 1 | 3 | 0 | 22 |
| gist | 0 | 0 | 0 | 2 | 1 | 0 | 1 | 4 |
| inference | 0 | 0 | 1 | 1 | 1 | 3 | 3 | 9 |
| attitude | 0 | 0 | 0 | 0 | 2 | 0 | 1 | 3 |
| discourse | 0 | 0 | 0 | 2 | 1 | 0 | 1 | 4 |

Language Systems split (diagnostic only): grammar 1 / 7 / 7 / 6 / 6 / 3 / 2 and vocabulary 4 / 1 / 1 / 2 / 2 / 5 / 6 per band.
Speaking per route: 2 extended, 2 simulated interaction, 1 each of functional situation, oral reading, retell,
sentence reconstruction. Writing per route: functional, mediation / synthesis, extended (+ the unscored diagnostic).

**Findings:** no empty cell. Thin (one boundary block needs about 9 items at a band): every Language Systems band bar none,
every Reading / Listening band; Pre-A1 Language Systems has exactly 5 (a single technical exclusion drops it below a
block). Most sub-skill x band cells hold 0-1 items, so **sub-skill output is an indicator, never a band**, shown only
when at least 2 items back it. Reading / Listening over-represent the *public* domain (10 of 21 stimuli). Productive
tasks are one fixed form per route (no alternate forms). Expand only with quality-controlled parallel forms.

## 7. Journey gap analysis (brief section 6 format)

| Area | Status | Detail |
|---|---|---|
| Single account system, return to /placement-test | PASS (+fix) | `next` preserved end to end; the post-sign-up page no longer shows placeholder values |
| Free-test value on entry | DONE | value block on the placement sign-up |
| Goal selection, guidance only | DONE | five goals + optional note; stored per attempt; never alters scoring |
| Overview: parts, adaptivity, time, breaks, resume | DONE | |
| One compact readiness check + quick re-checks | DONE | initial check; Listening / Speaking re-checks kept (real clip) |
| Mini tutorial | DONE | |
| Parts 1-3 adaptive, first-play lock, timers, replay | PASS | not rebuilt |
| Save & Exit between parts and at core checkpoint | DONE | leave guards during active items; cross-device resume |
| Speaking max 2 attempts, final scored, count recorded | DONE | server-enforced and stored (`spk_state.attempts`) |
| Writing 3 scored tasks only | PASS | engine never delivers the 4th |
| Productive results automated / near-instant | DONE - owner action | native rating on the direct AI path; **needs the provider rows configured** (Section 8) or responses queue for review |
| Richer result: sub-skills, strengths, priorities, action plan, goal guidance, confidence explanation | DONE | |
| Grammar / Vocabulary separate, never averaged | PASS | |
| No false conversions, no validity claims | PASS | claims scanner on every report and on all added copy |
| History: version, profile, confidence, change since previous, retest advice | DONE | |
| No camera | PASS | |
| Culturally / profession neutral content | IMPROVE -> DEFERRED | bank content review is part of calibration |
| Honest evidence (technical failure never a made-up low score) | PASS | |
| Item inventory matrix | DONE | Section 6 + live admin view |
| Speaking "coherence" as its own sub-skill | DEFERRED | the rubric scores 5 traits; coherence is scored inside *communication* and labelled that way; a sixth trait needs rubric + benchmark work |
| Writing "cohesion" / "register" as own sub-skills | DEFERRED | scored inside *organisation* and *mechanics_register*; labelled accordingly |

## 8. Operations

- **Flags:** `Placement.PlacementEnabled`, `Placement.BetaOnly`, `Placement.BetaEmails` (Admin > Runtime settings). Keep
  `BetaOnly` on until the owner's real-device UAT passes.
- **Automated rating (owner step):** Writing uses the `gemini-text` row (active, key falls back to the live-voice Gemini key).
  Speaking uses the `gemini-pronunciation-audio` row, which is seeded without a key: paste a Gemini key on that row in
  Admin > AI providers (or set the Pronunciation Gemini key). Admin > Placement shows "Automated rating On / Partial / Off".
  Without it every Speaking / Writing response is queued for human review (never scored by guesswork).
- **Retention:** recordings follow the 90-day clock; sessions with a result keep their result; the history row is permanent.
- **Rollback:** previous release by SHA (`gh workflow run production-deploy.yml -f sha=<previous-sha>`); the new tables are additive.
- **Self-check:** Admin > Placement > *Run self-check* (admin click only, writes nothing, calls no AI provider).

## 9. Owner UAT (one complete pass)

URL: **https://app.oetwithdrhesham.co.uk/placement-test** (owner account on the `Placement.BetaEmails` list).
Follow `docs/PLACEMENT-REAL-DEVICE-CHECKLIST.md` (rows renumbered for the new journey). Before starting, press *Run
self-check* in Admin > Placement and confirm it is all green.

## 10. Deferred - calibration (a separate evidence programme, must not delay launch)

Item difficulty and discrimination, reliability and error, exposure analysis, CEFR standard setting, response-time
analysis, DIF / fairness, productive-score agreement with human benchmarks, parallel forms, accent-variety audio
(current audio is offline flite voices), a sixth Speaking trait for coherence, rubric anchoring to human-rated
benchmarks, and the move from pilot to a global adaptive bank. Until then: "indicative placement estimate",
"diagnostic profile", confidence Low or Moderate, no stronger validation claim.

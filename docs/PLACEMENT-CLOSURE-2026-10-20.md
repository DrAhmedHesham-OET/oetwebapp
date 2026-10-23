# Placement Test - Final Closure Handoff (2026-10-20)

Response to the owner's **GEPA Placement Test - Complete User Journey & Functional Specification** (final closure
document, 19 Oct 2026, 17 pages) and its section 16 task list. Reference for the engine itself:
`docs/PLACEMENT-NATIVE-ENGINE.md`. Owner UAT: `docs/PLACEMENT-REAL-DEVICE-CHECKLIST.md`.

**Update 2026-10-21:** a second pass closed most items below that were marked DEFERRED (parallel forms, retest policy, accent audio, exposure); see the addendum at the end. Calibration items stay deferred.

**Verification stance (AGENTS.md, owner directive 2026-10-06):** this release was verified only by compiling in
`Build images` (`dotnet publish`, `next build`) and the post-deploy health and serving proof. Nothing was run
locally, no test or lint exists, and **no row below was exercised on a real device or with a real microphone**. Every
"DONE" is "implemented and compiled", not "tested - owner QA".

## Release identity (section 16 task 1)

| Item | Value |
|---|---|
| oetwebapp SHA | `c427923f0` (the closure commit `006271334` built red on another session's script syntax error; `c427923f0` carried it live) |
| Build images / Deploy production run ids | 39349505192 / 39350091544 (green slot) |
| Engine | native inside the OET API (the former separate GEPA service is retired; there is no "OET API -> GEPA connectivity" any more) |
| `/health/ready` | database and migrations `ok`; the placement engine's own readiness is in Admin > Placement (Engine ready, manifest checksums, bank problems) |
| `Placement.Enabled` / `Placement.BetaOnly` / owner access | read them on Admin > Runtime settings > Placement test (they are runtime settings, not code). **`BetaOnly` defaults to OFF at the server: keep it ON until the owner's UAT passes.** |
| Production URL | https://app.oetwithdrhesham.co.uk/placement-test |

## PASS / FAIL by specification section

Legend: **PASS** = already matched the spec and was preserved; **DONE** = a gap was closed in this release (compiled,
not tested); **OWNER** = needs the owner or a real device; **DEFERRED** = the spec itself defers it to calibration.

| Spec section | Result | What was done / where |
|---|---|---|
| 1 Journey, global rules (goal guidance only, no fake precision, no camera) | PASS | claims scanner extended with exam-score and conversion patterns (`PlacementWordingPolicy`); "GEPA" removed from candidate text |
| 2 Entry, account, goal, overview | PASS / DONE | UTM / referral attribution now survives the `/placement-test` -> sign-up redirect (`lib/attribution.ts`, `auth-guard.tsx`) |
| 2 Readiness | DONE | pass / warn / fail kept; unsupported-browser warning ("Speaking cannot be completed here"); client-side clipping and quiet detection that does not depend on the upload; level-meter text for screen readers; stream release on recorder failure |
| 2 Tutorial | DONE | 2-play replay demo enforced; timer starts on real playback; in-place 3 s microphone example; still no feedback, nothing sent |
| 2 Save & Exit / resume | DONE | the server's active-session answer now wins over the local key; an unreachable server shows Try again instead of "no attempt"; module start is idempotent so a reload no longer burns items |
| 3 Language Systems | PASS | single-card UI kept; failed timeout-submit no longer loops silently (visible Retry) |
| 4 Reading | DONE | wide-screen two-column layout (sticky text left, question right); mobile unchanged |
| 5 Listening | DONE | plays-left line in every phase; fixed-height player area (no layout jump); a Listening unit without audio is a technical failure, not an answerable item; in-flight message when media failures end a module |
| 6 Core checkpoint | PASS | labelled as interim; no invented Speaking / Writing level |
| 7 Speaking | DONE | "Response X of 8" is server-numbered; failed uploads counted and never silently retried; rich microphone-denied steps; prompt-audio failure reported |
| 8 Writing | DONE | server-anchored countdown (`POST .../writing/{id}/start`), server draft restore, 8 s max-wait autosave with retry, auto-submit flag and lateness recorded |
| 9 Assessment processing | DONE | exact copy ("Being assessed - your result appears in a moment. This page updates by itself."); history link after the wait; rating sweep restarts lost ratings and queues anything older than 30 minutes for a person; per-task submit time stored. **VERIFY (owner):** read median / p95 on the Operations card after real traffic |
| 10 Final result | DONE | owner's sub-skill taxonomy for all four skills (method 2.1.0-beta, `docs/PLACEMENT-NATIVE-ENGINE.md` 6A); profile-type label; evidence counts; canned pronunciation / fluency / construct text removed |
| 11 History and retest | DONE | "change since previous" only when comparable (same ruleset; Speaking / Writing also need the same method; nothing still processing); results are versioned and a finished result is frozen. Retest forms: **DEFERRED** (spec) |
| 12 Content bank and global quality | DONE / DEFERRED | inventory report: module x band x task type, empty cells, thin cells, duplicated constructs, repeated topics, parallel-form depth, over-represented domains, Listening voice coverage. Bank expansion, accent-varied audio, parallel forms, calibration, external linking: **DEFERRED** (spec) |
| 13 Reliability, accessibility, security, operations | DONE / OWNER | focus moves to each new screen heading; timer announces only at 60 / 30 / 10 s; telemetry added (below); responsive and screen-reader smoke is **OWNER** (checklist) |
| 13 Telemetry | DONE | method version, device class (bounded), goal, part start / end, unit and item ids, response time, omissions, replay count, technical replacements, recording attempts and upload facts, per-task submit time / auto-submit / lateness / autosave errors / word count, rater model + prompt + rubric version, confidence and review status, browser events, scoring latency, cost per attempt |
| 14 AI / cost architecture | DONE | audit table in `PLACEMENT-NATIVE-ENGINE.md` section 5; measured cost per completed attempt on the Operations card (estimate below) |
| 15 Gap summary | DONE | every KEEP row preserved; MODIFY rows closed (Reading split view, content blueprint reporting) |
| 16 Task list | DONE / OWNER | tasks 1-3 and 8-9 are this release; tasks 4-7 (production smoke with real Listening audio, real microphone upload, Safari + Chrome, persistence, result smoke) are the owner's UAT - **not run by the developer** |
| 17 Engineering appendix (state map, source of truth, definition of done) | PASS | no parallel implementation was created; every module has an explicit timeout / refresh / failure outcome |
| 18.1 Performance limits | DONE | ordinary actions show "Still working" after 2.5 s with Retry; Listening media timeout 30 s (client) with replacement; Speaking upload 90 s, no silent retry; resume is server-authoritative |
| 18.2 Privacy, retention, access | DONE | readiness clip measured and discarded; retention configurable (`Placement.RetentionDays`); recordings and review data staff-only; recording playback / rescore / human score audited; no raw audio or candidate text in logs; account deletion (self-service and admin) removes recordings, attempts, results, grants |
| 18.3 Monitoring and alerts | DONE | six launch rules in the admin alert center (readiness, 5xx rate, media failures, refused recordings, stuck assessments, cost spike); the critical ones are also pushed to the admins (in-app + immediate email, once per rule per six hours, `PlacementAlertWorker`) |
| 18.4 Release and rollback | DONE / OWNER | `BetaOnly` stays on until UAT; rollback = previous SHA (the new column and tables are additive; old sessions read unchanged); the stale `ASSESSMENT_READINESS_GATE=false` rollback text was corrected |

## Issues fixed in this release (found by the gap audit)

1. Timeout-submit failure re-fired silently in a loop (objective and Writing stages).
2. The local resume key could override a server "no active attempt"; a thrown active-session call looked like "no attempt".
3. Writing deadline lived only in the browser and the server draft was never read back.
4. Review queue entries were never removed, so "queue empty" could never be reached.
5. A lost background rating was only restarted when the candidate happened to return; a persistent store failure left a task "assessing" for ever.
6. A rater that omitted a trait was topped up with an invented 3.
7. A staff rescore could relabel a rating with any rubric version; human scores were stamped with a fixed one; no reviewer id; no audit trail.
8. A finished result was re-derived with current code on every read (silent rewrite risk) and the stored ruleset on the history row was overwritten.
9. An exhausted confirmation bank produced a band from an empty block instead of "insufficient evidence".
10. Technical-media replacements never lowered confidence (flag-name mismatch); two canned diagnostics and placeholder constructs were shown as if measured.
11. The 90-day retention was a constant, and any behavioural flag exempted a session from it for ever; review flags were orphaned; account deletion left placement recordings and attempts behind.
12. The admin inventory hid zero cells, computed its "thin bands" KPI against a different threshold than the list, and never showed over-represented domains.
13. "Change since previous" compared attempts across different rulesets.

## Retention and AI cost (reported figures)

- **Retention:** 90 days (configurable 7-730 on Runtime settings) for Speaking recordings and abandoned attempts; a session
  awaiting staff review is kept at most 30 days longer; a session with a result keeps its answers, ratings and Writing text;
  the history row is permanent until the account is deleted. Transcripts are never stored (the listening step's report of what was heard is held in memory for the one rating call and is not persisted or logged).
- **AI providers (production, from the code; changed 2026-10-23 by the owner's order):** Speaking and Writing are rated on the
  OpenCode subscription (`opencode` row) through the direct AI path (`placement.speaking.rate`, `placement.writing.rate`): Writing by
  DeepSeek V4.1 Flash at max reasoning; Speaking is first heard by MiMo V2.6 Flash (backup V2.5; `placement.speaking.listen`, a
  structured listening report with pauses, fillers, unclear words, intelligibility, pronunciation, delivery and fluency evidence that
  is never stored) and DeepSeek rates that report. If DeepSeek fails, GLM-5.3 Flash rates the same text as the second rater. A
  temporary provider error holds the response and retries it automatically every 15 minutes for up to a day (nothing goes to a
  person early); every call is tracked on the Operations card. UBAG is not part of the placement path. The only other AI-like call
  in placement is ElevenLabs text-to-speech for clip making.
- **Estimated marginal cost per complete attempt:** about **$0.11** (range $0.06-$0.23): Speaking $0.08 (8 tasks), Writing
  $0.022 (3 tasks), transcription $0. **Measured** figures replace this estimate on the Operations card once there is
  traffic; OpenCode is billed through the existing subscription and recorded at the provider row's per-token price. Subscription and
  fixed infrastructure costs are not marginal API spend and are not included.

## Owner actions still needed

1. Make sure the `opencode` provider row is active with its key (Admin > AI providers), so Speaking and Writing are rated automatically (DeepSeek V4.1 Flash; MiMo listens).
2. Keep `Beta only` ON; run the UAT checklist (sections 1-14 on real devices, 14A as admin) and approve.
3. After the first real attempts, read the Operations card: median / p95 assessment time and cost per completed attempt.

## Deferred (named, not silently complete)

Item difficulty and discrimination, reliability and measurement error, exposure analysis, CEFR standard setting,
response-time analysis, DIF / fairness, productive-score agreement with human benchmarks (including anchoring the new
six-trait rubric), parallel forms and retest pools, accent-varied operational audio, external exam linking, and the move
from the pilot bank to a global adaptive bank. These remain "Low or Moderate confidence, indicative estimate" until
field data exists.

---

# Second pass (2026-10-21): content depth, retest forms, accent audio and exposure

Response to the owner's order "IMPLEMENT 100% - LEAVE NOTHING BEHIND" on the same specification. The first pass (above)
closed the journey, readiness, tutorial, Save & Exit, result and monitoring items. This pass closes what that pass named
**DEFERRED (spec)** wherever it can be closed in code and authored content. Same verification stance: compiled in
`Build images` only, nothing run locally, **nothing exercised on a real device or with a real microphone**. Every "DONE" is
"implemented and compiled", not "tested - owner QA". Method `2.1.0-beta`, the routing ruleset and all scoring are
**unchanged**; nothing here calls an AI provider.

## Release identity

| Release | SHA | Build images / Deploy production | Carries |
|---|---|---|---|
| 1 | `f4827cd22` | 39503520663 / 39504360112 (blue slot) | pack loader and per-pack switch, packs `ls-blueprint-1`, `rd-parallel-1`, `wrt-form-b`, retest selection, exposure ledger, accent-audio studio, Speaking dead-end fix, admin views |
| 2 | `f632c1ef1` | 39505440051 / 39506221644 (green slot) | Speaking set B `spk-form-b`, Speaking set selection, inventory totals vs active, self-check checks |
| 3 | `4651da908` | 39510757607 / 39511386061 (green slot) | Listening pack `lsn-parallel-1` (14 recordings, 28 questions), held back until each recording has an approved clip |
| 4 | `0df446162` | 39511883359 / 39512521121 (blue slot) | Listening pack final audit fixes (C2 recording, one B2 distractor, C1 hedging) |
| 5 | `dd5756562` (carries `ba58a516b`) | 39517800370 / 39518480778 (blue slot) | Owner order "approve and publish everything": one-click "Make and approve every clip", `expert_signoff: owner_approved` on all five packs |

All five releases: web and API image digests match the SHA in the serving slot; `/api/health`, `/health/ready` and `/health/live` answer 200.
Owner switches: Admin > Placement > Content packs (each pack on/off, effective for the next attempt only).

## PASS / FAIL against the items the first pass left open

| Spec point | Result | What was done / where |
|---|---|---|
| 3 Language Systems blueprint: every construct present, a second non-overlapping confirmation block per band | DONE | pack `ls-blueprint-1`: 54 items over 7 bands; 53 of its 54 constructs are ones the pilot bank did not test; confirmation units take same-stimulus mates only |
| 4 Reading parallel forms | DONE | pack `rd-parallel-1`: 14 further texts (28 questions), two at every band, with more gist, cohesion, inference and stance evidence |
| 8/11 Writing retest form | DONE | pack `wrt-form-b`: a second complete set of the three scored tasks on all six routes; one set per attempt, kept on reload; a retest is served the set the candidate has met least |
| 7/11 Speaking retest form | DONE (content) / ONE CLICK (audio) | pack `spk-form-b`: a second set of the eight tasks on all six routes (48 tasks), identical to the pilot set in task type, weight, delivery, traits and task groups (enforced by the validator). A route serves it only once its four heard prompts have an approved clip, so nothing is ever silent |
| 5 Listening parallel forms | DONE (content) / ONE CLICK (audio) | pack `lsn-parallel-1`: 14 further recordings (28 questions), two at every band, with more gist, attitude, discourse and synthesis evidence; four independent audits (three full, one focused on the final changes), each finding applied; **a recording is held back, never served silent, until it has an approved clip** |
| 5/12 Accent diversity | DONE (tooling) / ONE CLICK (clips) | Admin > Placement > Listening audio and accents: another recording of the same script in a chosen accent and voices (ElevenLabs, admin click only); one run makes and approves every missing clip (the admin confirms approving without listening to each; recorded and audited), or a person listens and approves one by one; each attempt hears one approved clip, the same on reload; no accent is ever scored; coverage is on the inventory |
| 11 Retest overlap | DONE | the last three attempts (180 days) are remembered per candidate; unseen items are preferred, then the least-served; a thin band still delivers and never borrows another band |
| 12 Exposure analysis | DONE | exposure ledger rebuilt from persisted attempts every 15 minutes (60-day window); top-served and "hot" items (35 percent of attempts at 20+ attempts) on the inventory |
| 12 Content inventory | DONE | packs (loaded / skipped and why / switch / review record), Writing and Speaking sets per route, voices and accents, exposure, total vs active per cell |
| 7 Speaking dead end | DONE | when no recording can be saved after both attempts the candidate can continue: the response is closed as an honest unusable response queued for a person, never a guessed score |

## Quality control that was applied (and its limits)

- Every pack is checked **whole** at server start: SHA-256, unique ids against the pilot bank and other packs, a key and a rationale for every item, 3-5 options, stimulus links, and for Writing and Speaking the pilot's task shape per route and set. One problem skips the whole pack and shows why on Admin > Placement; the pilot bank keeps serving and readiness is never affected.
- The author checked every key against its stem or text, then an **independent reviewer audited each pack** (second defensible answer, wrong key, difficulty parity with the pilot twin, overlap, bias, regional wording); the Listening pack went through four audits (three full, one focused) and four rewrites; every finding was applied, and the last rewrite shipped as release 4.
- **The owner approved all five packs for all candidates on 21 Oct 2026** (`expert_signoff: owner_approved`). No independent human expert has reviewed any pack and nothing in them is calibrated; difficulty is by authoring intent only, like the pilot bank. The review record on each pack says exactly this and the admin page shows it.

## Owner actions still needed (in order)

1. Turn **Beta only** OFF so every candidate can take the test: Admin > Runtime settings > Placement test (a runtime setting, not code; the five packs are already on for everyone who can open the test).
2. Add the ElevenLabs key (Admin > Voice design), then on Admin > Placement > Listening audio and accents press **Make and approve every clip** once (choose one or two voice sets, tick both boxes). It makes and approves the clips for the 24 Speaking set B prompts and the 14 Listening recordings; until it has run those two packs are written, validated and visible on the inventory ("waiting for audio"), and candidates are served the pilot content exactly as before.
3. Run the real-device UAT (`docs/PLACEMENT-REAL-DEVICE-CHECKLIST.md`, including the admin rows 14A.12-14A.17). Optional: an English-language assessment expert may still review the packs; a pack can be switched off on Admin > Placement > Content packs in one click.
4. Run the bulk step again with other accents (British, Australian, Indian, ...) for more variety; a recording with several approved clips plays one per attempt.
5. Make sure the `opencode` provider row is active with its key so Speaking and Writing are rated automatically (otherwise they wait for the automatic retry).
6. After real traffic, read the Operations card (median / p95 assessment time, cost per completed attempt) and the exposure block.

## Deferred (named, not silently complete)

Item difficulty and discrimination, reliability and measurement error, CEFR standard setting, response-time analysis, DIF /
fairness, productive-score agreement with human benchmarks (including anchoring the six-trait rubric), external exam
linking, and the move from the pilot bank to a global adaptive bank. None of these can be produced without field data from
real candidates, human raters and external reference scores; until then every result stays "Low or Moderate confidence,
indicative estimate". Real-device checks (Safari, Chrome, screen readers, microphones, slow networks), the listening
review of generated clips and the measured latency / cost figures are the owner's UAT.

# Free Placement Test - final consolidated engineering specification (1 Dec 2026)

Brief: "Free Placement Test - Critical bug fixes, cost optimisation & assessment redesign" (owner, 1 Dec 2026).
This file is the developer handover the brief asks for (D-01): issue-by-issue root cause, fix, files, what is proven,
what only a person or a real device can prove, and the exact steps to prove it.

**Verification stance (AGENTS.md, owner directive 2026-10-06).** Nothing here was compiled or run locally. A change is
verified by compiling in `Build images`, the post-deploy health proof, the on-demand admin checks on Admin > Placement,
and the owner's own testing. Every row below that says **Owner QA** is built but not tested. Root causes marked
**proven from code** were read in the source; **hypothesis** means the code allows it but only a real-device run can confirm it.

> **Follow-up (2 Dec 2026):** the owner's next brief (no human marking, one audio regeneration, bank corrections, timer, PDF report) is recorded in `PLACEMENT-FOLLOW-UP-2026-12-02.md`; the bank changes are in `PLACEMENT-QUESTION-BANK-CHANGELOG.md`.

## 1. Status at a glance

| Brief item | Priority | State |
|---|---|---|
| L-01 approved pre-generated audio, zero runtime speech generation | P0 | Mechanism existed (Admin > Placement > Listening audio and accents). **Proof of zero runtime TTS and an audio manifest: built** (section 12 of `docs/PLACEMENT-NATIVE-ENGINE.md`). **Regenerating the clips with ElevenLabs and listening to each one is an owner action** - code cannot do it (section 6). |
| L-02 audio quality gate | P0 | Objective quality flags are shown to the person who listens, before approval (built). The human listening review itself is an owner action. |
| L-03 playback UX, plays survive refresh, no play spent when audio never starts | P0 | Built (section 3). Owner QA. |
| L-04 / T01 / T02 submission failure (Q5-6), idempotent start, reload safety | P0 | Root cause **proven from code**; fixed (section 3). Owner QA. |
| S-01 / S-02 Speaking freeze, mic check, timers, upload, same-attempt recovery | P0 | Root causes proven for the mic check and "Start recording now"; the 18 s freeze is a **hypothesis** (section 4). Built. Needs real microphones. |
| W-01 / T06 Writing independent of Speaking | P0 | Built: the parts list opens any unfinished part (section 5). Owner QA. |
| M-01 five entry points | P1 | Built (section 5). Owner QA. |
| R-01 Reading `[GAP]`, line breaks, numbering | P1 | Built (section 7). |
| Q-01 / Q-02 question-bank audit | P1 | The **audit tool** is built (key position, key length, hedging). **Content correction and expert sign-off are not done by code** (section 8). |
| A-01..A-03 scoring and results | P1 | Investigation and fixes in section 9. Calibration against human-rated samples needs field data (section 8). |
| C-01..C-03 cost, limits, operations | P0/P1 | Measured cost report and controls built (section 11 of `docs/PLACEMENT-NATIVE-ENGINE.md`). **Numbers exist only once real attempts have run**; limits are proposals for owner approval. |
| T-01 / T-02 real-device QA matrix | P0 | **Blocked for an agent**: needs real devices (section 10). |

## 2. Five entry points (M-01)

One engine, one question bank, one set of rubrics and scoring, five ways in.

| Mode | Parts run | Result |
|---|---|---|
| Complete Placement Test (`complete`) | Language Systems, Reading, Listening, Speaking, Writing | Four skills; an overall level only when all four are measured |
| Listening only (`listening`) | Part 3 | Listening only |
| Reading only (`reading`) | Part 2 | Reading only |
| Speaking only (`speaking`) | Part 4 | Speaking only |
| Writing only (`writing`) | Part 5 | Writing only |

- **API.** `POST /v1/placement/session` takes an optional `entryMode`. `GET /v1/placement/overview` returns, for each of the five, where the newest attempt stands (`not_started`, `in_progress`, `submitted`, `result_available`) and the attempt to open. `POST /session/{id}/finish` finishes a complete attempt with the parts done. `GET /session/{id}/result/progress` is the report so far (never stored, never an overall level). Session state carries `entry_mode` and `finished_early`; an attempt stored before this has neither and is a complete attempt, so **no migration is needed** and every existing attempt and result reads exactly as before.
- **Landing page** (`/placement-test`): a prominent Complete Placement Test button and four skill cards, each with its status and Start / Continue / View result / Take it again. An open attempt still resumes by itself on a reload, as before.
- **Parts list** (complete test only): any unfinished part can be opened in any order, so a failing Speaking part never blocks Writing. "Test parts" is offered between parts; "Skip Speaking and continue to Writing" appears whenever Speaking cannot go on. "See my results so far" and "Finish with the parts I have done" are there too.
- **Results policy.** A report has profile type `full` only when the attempt covered all four skills and every part is complete. Any other finished attempt (a stand-alone test, or a complete test finished early) has type `skill`: it reports the skills it covered and labels every other skill **"Not assessed in this attempt"** (never a level, never "insufficient evidence"), and **never** carries an overall level (`DeriveHeadline` already requires all four measured). A progress report has type `partial` and is never stored, so reading it can never finish an attempt.
- **Standalone starting policy for Speaking and Writing (the brief's "equivalent standalone starting and progression policy").** Reading and Listening start at their own B1 locator and adapt on their own evidence, independent of Language Systems. Speaking and Writing are not adaptive within a task set: their route normally comes from the three objective outcomes. With no objective outcome (a stand-alone test, or a part opened before the objective parts) the route is the middle route (B1-B2, `PlacementProductiveRoutePolicy.Calculate` with no outcomes) and the report is flagged `productive_route_default`, which keeps confidence at Low and says so. This is deliberate and honest rather than a guess; a candidate who wants an adaptive route takes the complete test.
- **Kill switch.** Admin > Settings > All backend tunables > Placement > "Stand-alone skill tests" (`placement.standalone_tests_enabled`, default on). Off hides the four skill cards and refuses to create a stand-alone attempt; attempts already started keep working.
- **Engine self-check** (Admin > Placement) gained "entry modes" cases.

## 3. Listening: start/submit failure and playback (L-01..L-04)

**Reported:** "This unit's audio has not been reported as started - call unit/start once playback begins before submitting." on Q5-6; a reload "skipped a unit and consumed plays".

**Root cause (proven from code).**
1. The browser's audio element fires `play` and `playing` within milliseconds of each other. The page answered both with a request: `unit/start` (from `playing`) and `unit/play` (from `play`).
2. Both requests load the one session document and save it with a compare-and-swap version (`EfPlacementSessionStore.SaveAsync`). Whichever saves second finds the version moved and throws `placement_concurrent_update`. The objective flow (`PlacementAssessmentService`) had **no retry** (the productive flow already did).
3. `startPlacementUnit` swallowed **every** error as "an older engine without the route" and returned null. So when `unit/start` lost the race, the page never knew, unlocked the answers locally, and the server still held `StartedAt = null`.
4. `SubmitResponsesAsync` refused any unit whose audio start was not on record, with the raw developer sentence above. That is the error on Q5-6, and why it is intermittent (a race) and why "one automated run completed units 1-4".
5. Reload consuming plays: the audio card autoplayed on every mount whenever plays were left, so a reload spent a play without a click. A play was also counted at the `play` event, before any sound was audible.
6. Reload "skipping" a unit: an open unit past its deadline was dropped silently and the next one delivered, its items used but never scored (this is also one cause of thin evidence). The deadline of an unstarted unit counted from delivery.

**Fix.**
- Server: every load-change-save operation of the objective flow (`unit/start`, `unit/play`, module start, submit) is retried from a fresh load on a concurrent-update conflict (6 attempts, jittered). `unit/play` also stamps the unit's start (a recorded play is proof the audio began) and is idempotent through a `playNumber` the browser sends (a retried report is never counted twice, a lost earlier report is still counted). A submit for a unit with a recorded play is accepted even if the start acknowledgement was lost. Otherwise the refusal is now the friendly `placement_audio_not_started`. A unit whose clock has not started never expires. A started unit that ran out while the candidate was away comes back **once** with a fresh clock (plays already used stay used); a second expiry is recorded as unanswered, never dropped. The server stamps the question number (`first_number`) so numbering survives a reload.
- Browser: `acknowledgePlacementUnitStart` retries (4 bounded attempts) and reports whether the server has the start; the submit sends the start again first when it does not, and after a `placement_audio_not_started` answer sends it again and the same answers once more; the friendly message keeps the answers. The play report runs after the start acknowledgement (no race). A play is counted when sound is **audible** (`playing`), not when it is requested; a play that never becomes audible shows "The audio did not start - Try again" and spends nothing. A reload never replays by itself: it shows "Play audio (N left)". A reloaded unit whose audio already began opens its questions at once.
- One start action: the audio starts by itself; if the browser blocks it, one "Start audio" button appears. The questions open as soon as the audio is audible. The Listening introduction copy now says exactly this.

**Files:** `PlacementAssessmentService.cs`, `PlacementGateway.cs`, `PlacementEndpoints.cs`, `PlacementEngineModels.cs`, `lib/api/placement.ts`, `placement-objective-stage.tsx`, `placement-unit-audio.tsx`, `placement-preflight.tsx` (`AudioCheckCard` copy).

**Not proven:** the exact network trace of the Windows laptop. T01/T02 on real routes are Owner QA.

## 4. Speaking (S-01, S-02)

Details, file and line references: the Speaking agent's report is summarised here.

- **Mic check stuck on "Listening... / quiet", Start Speaking disabled (proven).** `check` set the state to "checking" before `await getUserMedia`; with no device or an unanswered prompt that promise never settles, and the Start button was `disabled` while checking. Now: after 8 s the card shows "waiting for permission" with Try again, the listening window ends by itself, and Start Speaking is never disabled.
- **"Start recording now" did nothing, contradictory timer labels (proven).** `recordNow` cleared the countdown and then awaited `getUserMedia` while the phase stayed "planning", so the stale text and live Start button stayed on screen; repeated taps opened several streams. Now: new phases `checking-mic` and `finalising`, a synchronous phase guard against double clicks, one clock for planning and recording.
- **Planning countdown frozen at 18 s (hypothesis).** The old timer ran from a `Date.now()` deadline but never re-synced when the tab regained focus or the app resumed. Now it recomputes on an interval and on `visibilitychange`, `pageshow` and `focus`. Only a real-device run can confirm this was the cause.
- **Recoverable errors and Skip.** Every trouble state offers Retry and, in a complete test, "Skip Speaking and continue to Writing" (opens the parts list).
- **Upload and attempts.** An attempt is counted only after the file is stored; a failed upload costs nothing. A byte-identical upload for the same task returns the same attempt (a lost reply plus a retry never burns the second recording). A repeated submit of the same recording starts no second assessment. Floors: under 1,500 bytes or a measured length under 1.0 s is refused with a plain message and no attempt used (both admin tunables: Settings > Placement). The device also checks size, length and audibility (decodes the audio) before it uploads.
- **Spoken-prompt instructions.** Each task shows what to do (read aloud, listen and repeat, retell, speak in this situation, opinion or description, reply to what you hear).
- **Known gaps:** upload progress is an indeterminate bar (no byte progress yet); `PlacementRatingService` queues a Safari recording measured under 3 s for review as "too short"; Chrome (webm) lengths cannot be measured server-side, so the device check covers them; iOS backgrounding mid-recording is untested.

## 5. Writing independent of Speaking (W-01)

The backend never required Speaking before Writing; the block was the page's straight-line flow (Speaking complete, then Writing intro). Now any unfinished part opens from the parts list and Speaking can be skipped. After a Speaking or Writing part the page asks the server what is left: all done goes to assessment, otherwise to the next sensible screen or the parts list. The Writing editor already had a server-anchored timer, autosave (local + server) with recovery, a word counter, a double-submit guard and an explicit manual submit; **new:** when the time runs out with nothing written the page no longer submits an empty response for the candidate - it asks them to continue (recorded as not answered).

## 6. What code cannot do (owner actions)

1. **Regenerate the Listening and Speaking-prompt audio with ElevenLabs and listen to every clip.** Needs the ElevenLabs key (Admin > AI providers > `elevenlabs-tts`), a choice of British voices, and a person who listens to the whole clip and approves it (owner directive 2026-10-24: a clip never serves without that). Steps: Admin > Placement > Listening audio and accents > "Make every clip" > then listen to and approve each clip. The manifest (Admin > Placement > Listening audio and accents > "Download manifest") is the inventory, version and review record the brief asks for.
2. **Run T01-T10 on real devices** (section 10).
3. **Expert review of every key, distractor, script and prompt, and the pilot evaluation** (section 8).
4. **Cost and retention decisions** from measured numbers (proposals in section 11 of `docs/PLACEMENT-NATIVE-ENGINE.md`).

## 7. Reading and content presentation (R-01)

- **`[GAP]` and hard line breaks.** The Reading stimulus was shown with `white-space: pre-line`, so the raw token `[GAP]` (RD-B2-S2, the only one in the seed and all five packs; question RD-B2-03 "Which sentence best fits the gap?") and the stored hard wraps (about 115-120 characters, in 11 seed stimuli) were printed as they are stored. New `StimulusText` (`placement-stimulus-text.tsx`) renders real paragraphs, joins wrap-only line breaks, keeps breaks that are structure (headings, greetings, sign-offs, labels, list markers, sentence ends before a capital: the rule is conservative, when in doubt the break stays) and shows every blank (`[GAP]`, `[GAP 2]`, `___`) as a labelled, visibly distinct box ("gap: a sentence is missing here"). `StemText` does the same for question stems (Language Systems stems use literal `___`). React text nodes only, no HTML injection.
- **Numbering.** The "Question N" counter was browser state that restarted at 1 after a reload. The server now stamps `first_number` on each delivered unit; item ids stay the stable identity (the visible number is only a label). Unsubmitted radio selections now survive a reload of the tab (kept for this tab only, dropped on submit).
- **Accessibility.** `TransitionCard` (the "Continue to Speaking" card) is a named region, its button is no longer `disabled` while busy (a disabled button drops out of the tab order; it is `aria-disabled` with a status line), focus moves to the new heading after a phase change. The result card shows status as text plus icon, not colour alone. Not changed (design freeze): 12 px muted helper text; 16 px radio inputs (the whole label is the click target). Still open, cheap to do next: `aria-describedby` for the disabled-radio reason, and focus management after Next.
- **Content defects found** (seed and packs are never edited by an agent; they need an author and an expert): `LS-P1-B2-04` (all three distractors ungrammatical, so the key is the only grammatical option), `LS-P1-A2-01` ("the most good"), `RD-B2-02` (the key is the only option without an absolute word). **All 84 Reading and Listening answer-key rows have no rationale** (`RESTRICTED_answer_keys.json`): a Q-02 gap.

## 8. Question bank (Q-01, Q-02) and what code cannot validate

- **Question bank audit (built).** Admin > Placement > inventory details > "Question bank audit". It is computed in memory from the loaded bank (pilot seed plus every pack that is switched on) when the inventory opens. Per module and band: option counts; how the keys spread across the answer slots; how often the key is the longest option, or close to the average length; how often hedging words (may, might, usually, ...) and absolute words (always, only, never, ...) appear in keys versus wrong options; duplicate options; a missing key; a wrong option count; a missing rationale or sub-skill tag; and the top 40 flagged item ids with the reason. Eight admin tunables (`placement.key_audit_*`) set the thresholds and word lists. It is a text-pattern screen with its limitations printed on the panel; **it is not an expert review**. Option order is shuffled per candidate, so slot bias in the stored order does not reach candidates; length and wording cues do.
- **Not done by code, and why.** Reviewing every key, distractor, script and prompt, correcting content, difficulty and discrimination, level coverage, scoring consistency against expert-rated responses (the brief's pilot evaluation): these need expert judgement and real candidate data. Claiming them would be false. `docs/PLACEMENT-NATIVE-ENGINE.md` section 10 keeps the calibration programme; confidence stays Low or Moderate and the result stays "indicative".

## 9. Scoring and results (A-01..A-03)

- **"Not enough evidence yet, based on 8 items" (Listening).** 8 is exactly the locator maximum (`PlacementRouting.cs`: the locator stops at 8 used items). The text comes from the sub-skill tile of the result card; N is every answered, non-omitted item that maps to a sub-skill. An objective module is "insufficient evidence" only when (a) a confirmation block has zero answered items (the band's bank was exhausted or every unit in it was a technical exclusion), or (b) the third technical media report closed the module. **Reading B1 from 16 items** is by design (about 4-8 locator items plus the 5 + 5 confirmation items; the interface says "approx. 12-18 items").
- **A probable contributor, now fixed.** `GetNextUnitAsync` silently replaced a delivered unit whose deadline had passed; its items stayed marked used with no response, and the confirmation block's remaining count was already reduced, so on a thin band (pilot Reading and Listening hold only 3 recordings per band; the Listening pack serves only once clips are approved) a block could empty and the module close for lack of evidence. Fixed as in section 3 (an unstarted unit never expires; an expired unit returns once with a fresh clock; a second expiry is recorded as unanswered).
- **To confirm on the QA session's JSON** (admin): `lsn_state.outcome.notes[0]` (technical versus shortfall wording), `technical_exclusions`, and `used_item_ids` minus `responses`.
- **Deterministic marking** for Listening and Reading (no AI), raw correct / total per sub-skill now shown as "x of y answered correctly" (only answered questions count), versioned keys. **No routing threshold or band rule was changed.**
- **Result page.** A level is never shown for a skill that is missing, not assessed or insufficient; a skill that was not part of the attempt reads "Not assessed in this attempt"; an overall level is shown only when all four skills are measured with a band (`DeriveHeadline`, and now also the card); the card says plainly that this is a diagnostic estimate, not an official OET result or a CEFR-certified score; insufficient tiles say what to do ("Retake this part in a new attempt to add the missing evidence") and the staff-worded engine notes are mapped to plain words.
- **Owner decisions still open (A-03):** the overall aggregation rule (`DeriveHeadline`: lower median within one band) is unvalidated; real OET course / practice links in the next steps need a product decision; item-level right/wrong feedback after completion needs a new `itemReview` field (item, the candidate's chosen option text, correct or not; never the correct option text, which the keys file says must never be returned by any API) and an owner decision to expose it.

## 9A. Audio: delivery, manifest, zero runtime TTS (L-01, L-02)

Full detail, the proof table (every candidate audio path with file and line) and the owner-actions list: `docs/PLACEMENT-NATIVE-ENGINE.md` section 12.

- **Zero runtime TTS: proven by reading and grep.** Every path by which audio reaches a candidate (Listening unit audio, Speaking prompt audio, sound check, tutorial, readiness) serves a stored file; the only code that calls ElevenLabs is `PlacementAudioStudioService`, reachable only from the admin routes. No browser speech synthesis exists anywhere in the web code. A missing or unapproved clip is a 404 and the unit is held back or the shipped file serves; speech is never synthesised. The network trace on real devices is the remaining manual evidence.
- **Audio manifest** (`GET /v1/admin/placement/audio/manifest`, button "Download manifest (JSON)" on the audio card): every heard unit with its stable asset id, approved version, size, SHA-256 (re-read from the stored bytes), review record (who, when, "I listened"), the generation record (model, output format, sample rate, voice settings), which clip an attempt would hear, and totals. A flat `rows` array is CSV-ready.
- **Quality gate.** Objective warnings (pace, long pauses, start/end silence, abrupt end, clipping, quiet speech, uneven volume between speakers) are computed from the audio at generation time and shown to the person who listens, who must tick that they were read before approving. They are warnings, never an approval. **Not built:** loudness (LUFS) and true-peak, noise floor, and a transcript-versus-script comparison - no reusable ffmpeg helper exists; list them as a follow-up.
- **Generation settings.** Output format chain from 44.1 kHz down to 24 kHz only on a format-refusal answer, and the model is overridable; both admin tunables (`placement.studio_*`).
- **Delivery.** Content type and HTTP Range were already right (`audio/mpeg`, `audio/wav`, ranges on). **New:** `Cache-Control: private, max-age=86400` on a clip (its file name carries its variant id and is written once) and `private, max-age=3600` on a shipped file; the service worker no longer copies `/v1/placement/audio/` into Cache Storage (`CACHE_VERSION` v15) - it would have replayed a withdrawn clip. Weaknesses left: `fetchAuthorizedObjectUrl` has no body timeout, no retry and no progress, so on a very slow link the Listening card's own 30 s `media_timeout` can report a slow download as a failure (it then replaces the unit as a technical failure, never marks it wrong).
- **Regeneration is an owner action.** Nothing was generated: a clip needs the ElevenLabs key, chosen British voices and a person who listens to the whole clip (owner directive 2026-10-24). Until then the shipped audio keeps serving.

## 9B. Cost, limits and operations (C-01..C-03)

Full detail: `docs/PLACEMENT-NATIVE-ENGINE.md` section 11.

- **Measured cost report** (Admin > Placement > Operations): per skill (Listening and Reading are deterministic marking, AI cost 0) and for Speaking and Writing calls, failed calls, tokens, audio seconds, spend, mean and p95 per attempt, cost per successful assessment, failure and retry shares, per complete attempt mean / p95 / highest / fully loaded, and a projection at 100, 1,000 and 10,000 completed tests (mean, p95 and fully loaded), with "not enough data" below 20 completed attempts and "price missing" instead of 0. **There are no measured figures yet: they exist only once real attempts have run.** ElevenLabs generation credits are not recorded per clip ("not measured"); egress is approximated.
- **Controls (all admin tunables, none a token quota):** spend alerts per day and per month (alert only, off by default), `placement.max_starts_per_24h` (abuse protection, **off by default**: the owner approves a number from the report; enforced in `CreateSessionAsync`, message "Finish the attempt you have open, or try again tomorrow"), cost-projection minimum attempts, the failure-alert thresholds.
- **Failed jobs.** The Operations card lists tasks with failed attempts; "Retry now" (audited as `PlacementRatingRetryNow`) brings a held task's next attempt forward; rescore of tasks queued for a person already existed.
- **No duplicate charge: audit.** A second submit of the same task returns 409 and never evaluates again; polling never re-rates; a rescore needs an explicit staff action. **Fixed here:** a double click on Rescore, or a rescore racing the automatic retry, took no claim and paid twice - it now takes the same in-flight claim as the automatic rating. **Left open (needs a decision or a larger change):** (1) `PlacementRatingService.BuildResourceId` appends a random id, so the control plane's idempotency key never matches across two processes (two blue/green slots running the first rating of the same task at once could both bill; only one rating is stored). Fix: derive the id from a hash of a revision counter. (2) The Speaking listening step is re-paid on every automatic retry of a held task. (3) The owner order of 2026-10-23 sets a ten-year retry window (`placement.rating_retry_window_days`), which conflicts with the brief's "bounded retries": for the owner to settle.
- **Logging gaps** (ids only, never candidate content): session creation, module start/complete and accepted submits are not logged; client-event lines carry no unit id.
- **Sign-in friction (C-03, proposal only).** Registration forces an email code; a second device needs another code; a third forces a replacement choice. Proposal: treat an account whose purpose is placement and that has no entitlement as diagnostic-only, give it a higher device cap through a tunable and a single email-code replacement step, and compensate with the attempt limit, a per-IP cap on placement registrations per day, a disposable-email blocklist and a lifetime cap on free retakes per verified email; revert to the standard 2-device policy the moment any entitlement exists; keep the registration email code. **Not implemented**: it changes authentication and needs the owner's decision.
- **Load note.** The operations report reloads 31 days of session JSON on each call and the alert worker triggers it every 5 minutes; at about 10,000 tests a month it needs a SQL aggregate.

## 10. QA matrix (T-01, T-02) - nothing here has been run

Every cell is **Not run - needs a real device** unless stated. Use a fresh QA account for each route; record the OS, browser or app version, build SHA (`/api/health`), date and evidence (screen recording or HAR) per cell. The steps for each test follow the matrix.

| Test | Scenario | Web (Win Chrome/Edge, mac Safari/Chrome, iPhone Safari, Android Chrome) | Android / iOS apps | Windows / macOS apps |
|---|---|---|---|---|
| T01 | All Listening assets play; all units submit and advance; no runtime TTS; the Q5-6 failure | Not run | Not run | Not run |
| T02 | Audio load failure, start API failure, two-play counter, refresh/reconnect, duplicate clicks | Not run | Not run | Not run |
| T03 | Real mic permitted / denied / quiet / unavailable / permission restored | Not run | Not run | Not run |
| T04 | Planning reaches zero, manual recording, coherent timers, valid file, upload retry | Not run | Not run | Not run |
| T05 | Refresh or background while Speaking; same attempt, same retry count, no double billing | Not run | Not run | Not run |
| T06 | Writing reachable despite Speaking failure; autosave, timer, word count, submit, scoring, results | Not run | Not run | Not run |
| T07 | Reading `[GAP]`, numbering, navigation, answer persistence | Not run | Not run | Not run |
| T08 | Complete test and each stand-alone skill: status, resume, partial and complete results | Not run | Not run | Not run |
| T09 | Provider timeout / error: pending state, bounded retry, one result, no duplicate charge | Not run | Not run | Not run |
| T10 | Accessibility: keyboard, screen reader, readable errors; low bandwidth; app resume; sign-in / device flow | Not run | Not run | Not run |

**Steps** (run on every route in the matrix; a pass needs no unresolved blocker):

- **T01** Complete test: Listening Part 3 on a fresh attempt: every clip starts by itself (or one Start button appears), the questions open when sound is audible, answer Q5-6 and press Submit - it advances; finish all units. In the browser network panel: audio comes from `/v1/placement/audio/...` (never an ElevenLabs host), and no `speechSynthesis` call. Repeat as "Listening only".
- **T02** (a) Block `.../unit/start` with the browser dev tools (offline for that URL) before the first play: answer, Submit - the page re-sends the start and accepts, no raw API text. (b) Make the audio request fail: "Try the audio again" appears, the plays-left count is unchanged, answers kept. (c) Play once, refresh: "Play audio (1 left)" appears, nothing replays by itself, the same question numbers show, the questions are open. (d) Double-click Next: one submission. (e) Go offline mid-question, come back: the answers are still selected.
- **T03** Speaking: allow the microphone: level moves, Start Speaking enabled. Deny it: numbered steps to allow it, Try again, "Skip Speaking and continue to Writing". Unplug or disable the device (or run a browser with no microphone): within about 8 s a clear message; the Start button is never stuck disabled. Restore the permission and retry: it works.
- **T04** Speaking task: planning counts down to 0 and recording starts by itself; on another attempt press "Start recording now" during planning: recording starts at once, labels agree, no second recorder. Stop: the take plays back. Break the network at upload: "Try upload again" re-sends the SAME take, the attempt count does not go up; restore and it submits. A silent or empty take is refused on the device with a message and uses no attempt.
- **T05** Refresh or background the app (screen lock) during planning and during recording: the same task returns with the same attempt count ("Attempt 1 of 2" is not reset), the countdown catches up. Check the AI usage admin: one rating per submitted task.
- **T06** Complete test: fail Speaking (deny the microphone) and choose Skip: the parts list opens and Writing starts. In Writing: word counter, timer, autosave (reload keeps the text), submit once (double-click does not submit twice), results show Writing and label Speaking "Not assessed". Let the Writing timer run out with nothing written: the page asks before recording it as not answered.
- **T07** Reading: the Reading text with `[GAP]` shows a boxed blank and normal paragraphs; question numbers do not restart after a refresh; a chosen answer survives a refresh; Next saves once and reaches the next unit.
- **T08** Start each of the five from the landing page: states read correctly (not started / in progress / submitted / result available) and "Continue" resumes the right attempt; a stand-alone result never shows an overall level and labels the other skills "Not assessed in this attempt"; "See my results so far" and "Finish with the parts I have done" work on the complete test; the complete test with all four skills shows the overall profile only when all four are measured. Switch `placement.standalone_tests_enabled` off and on to check the kill switch.
- **T09** Admin > Placement > Operations > "Rating check" and a held response: provider error shows "being assessed", retries every 15 minutes, one result, no second charge ("Retry now" is audited); a double click on Rescore is refused while a rating runs.
- **T10** Keyboard only through the landing page, the parts list, a Listening unit, a Reading unit, Writing and Speaking; a screen reader reads the status lines, the gap blanks and the "Continue to Speaking" control; throttle the network to slow 3G for a Listening unit; resume the app after a lock; sign in on a second device (device flow).

## 10A. How this was checked, and what is still open

- **No compiler ran.** Before release four independent read-only reviews acted as the TypeScript and C# compilers over every changed file (runner and landing, Speaking and microphone, engine and endpoints, operations / audio / admin screens). They found no compile error; their logic findings were applied (the audio-start retry re-sent nothing because it reused a settled promise; a reload after "Finish with the parts I have done" went back into an unfinished part; a stand-alone Reading or Listening result that failed to open left the candidate stuck; the "Foundation complete" card and the "Part X of 5" header assumed the usual order; the Speaking stage could hang if the decoder or the recorder never answered; a stale take could be shown beside the saved one; "Retry now" could start a second rating in the other blue/green process; a finished stand-alone result read "being assessed" on the landing page; `result/full` could write a history row for an open attempt). `node scripts/ship/pre-push-gate.mjs` (static gate) passes. The real compile is `Build images`.
- **Known and left open (low risk, listed so nothing is hidden):** (1) the server does not refuse a request for a part outside a stand-alone attempt's scope, or for a part after "finish early" (the page never sends one; the extra part is ignored by every result rule). (2) the "Your results so far" screen does not refresh while a skill is still processing. (3) a Safari recording measured under 3 s is queued for a person by the rating service's own rule. (4) item-level right/wrong review after completion, OET course links in the next steps, the overall-level aggregation rule and the retention period need owner decisions. (5) Nothing was generated, listened to or approved for audio.

## 11. Rollback, flags, migration

- **Rollback:** previous release by SHA (`gh workflow run production-deploy.yml -f sha=<previous-sha>`). Every change is additive: new JSON fields on the stored session (`entry_mode`, `finished_early`, unit `first_number`, `recovered`) default so that old sessions read unchanged; no database migration; no data to migrate.
- **Flags and tunables added:** `placement.standalone_tests_enabled` (stand-alone tests on/off), `placement.min_recording_bytes`, `placement.min_recording_seconds`, plus those the cost, audio and audit sections list. All are on Admin > Settings > All backend tunables > Placement.
- **Existing attempts and results:** none need migration; `has_result` now also covers the new `skill` result type.

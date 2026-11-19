# Speaking Module — Scoring Model

Owner spec: *Speaking Module — Final Corrections & Grading Calibration Requirements* (4 Oct 2026).
Grading accuracy is the launch-critical requirement; the numbers below are **provisional until the
calibration report passes** (see [Calibration](#calibration)).

## Criteria — the nine official OET criteria

The only scoring model. The ten weighted "v1.1" criteria (one of them, closure/time management, is not
an OET criterion) no longer score anything: `SpeakingCanonicalAssessmentService.UsesV11Async` is true
only for a session that already has a complete v1.1 report, so old reports stay readable.

### Linguistic (0–6 each)

1. **Intelligibility** — pronunciation, stress, intonation, rhythm
2. **Fluency** — speed, flow, hesitation, repetition
3. **Appropriateness of Language** — register, tone, lay-language explanation
4. **Resources of Grammar and Expression** — range and accuracy

### Clinical communication (0–3 each)

5. **Relationship building**
6. **Understanding and incorporating the patient's perspective**
7. **Providing structure**
8. **Information gathering**
9. **Information giving**

Medical or clinical knowledge accuracy is **not** a scoring criterion. A confusing or wrong clinical
explanation is penalised only through the communication criterion it affects (Information giving or
Appropriateness), never as a separate deduction. Rulebook rules guide how evidence is read; they never
create a second penalty on top of a criterion score.

## How the grader is told to score (`speaking.score.v7`)

> **v7 (19 Nov 2026, owner handover "Speaking AI critical scoring fixes", `docs/speaking/SCORING-ALIGNMENT-2026-11-19.md`).** Candidate feedback had penalised valid
> empathy phrases as "robotic", demanded a first-visit introduction after a completed examination, objected to "I can see from my notes" for a known patient, treated
> "immunisation" as severe jargon, demanded irrelevant questions before routine results and forced one order for concerns and recap. v7 fixes the cause, not only the
> wording: (1) the user message carries a server-derived **SCENARIO CONTEXT** (`SpeakingScenarioContext`: post-examination, examination planned, known patient,
> follow-up, first encounter; routine results vs sensitive news), taken from the card and never from the word "examination" alone, and `RulebookCardToken` gains a
> `post_examination` token; (2) the system prompt gains **principles 15 to 21** (`SpeakingScoringGuardrails.Principles`: recognised empathy, openings that follow the
> card, routine results, either order of concerns and recap, "immunisation", timing, scoring vs coaching) that win over any rule wording, including a stale
> admin-published rulebook; (3) the rulebooks (all seven professions, version 1.1.0) are rewritten for RULE_06/13/15/20/21/36/37/52; (4) a weakness or drill that claims
> one of the false findings is removed before it is stored (`SpeakingFeedbackGuard`, admin switch `speaking.feedback_guard_enabled`; scores and rationales are never
> touched, a stored report is never rewritten); (5) the supplementary auditor no longer raises a finding for the absence of an empathy, recap or closing keyword, and never
> treats "immunisation" or "vaccination" as jargon. The reviewer is `speaking.grade.review.v5` with the same guardrails (they only change a grade when
> `speaking.review_mode` is `apply`). The nine criteria, the mapping and the audio stage are unchanged. Golden regression T01 to T16: Admin > Speaking > Scoring
> alignment self-check (on demand, no AI call, never CI). A different prompt is a different grader: it starts uncalibrated again.

> **Reviewer advisory mode (23 Oct 2026, owner decision).** On the Mock 2 re-run (`docs/speaking/calibration-reports/2026-10-23/`) Claude's own criteria agreed with the reference 90% of the time and the reviewer-adjusted ones 80%. Until human-rated evidence supports its moves, the secondary reviewer is **advisory**: admin tunable `speaking.review_mode` (`advisory` default, `apply` = the old one-band moves). It still reviews every grade; the assessment's `_review` block records the mode, template, the reviewer's scores and, for every proposed move, its rationale and quotes (never shown to a candidate; calibration diagnostics keep the scores only). With the review plan's API step switched off (harness `--review-api-off`), a grade no Codex account could review is recorded `unavailable` / `independent_review_unavailable` and keeps Claude's scores; it is never reported as independently reviewed and never blocks.

> **v6 (19 Oct 2026, second pass).** The first pass (v5) moved the three pilot performances to within 0 to 10 points of the expert on average and exposed two things: the Full Mock grader was never given the audio fluency counts (the combined audio evidence dropped them, and the learner path did not re-read them from storage, so a Full Mock's Fluency came from the transcript alone and stayed one band low), and the realism principles lifted Appropriateness of language one band above the expert on every grade. v6 sums the two role-plays' fluency counts for the combined grader, and bounds principle 13 for range (restricted vocabulary and grammar that lack complexity stay a 4; a 5 needs a wide range used flexibly). The reviewer is `speaking.grade.review.v4` with the same guard. Mapping, thresholds and the Provisional label are unchanged.

> **v5 (19 Oct 2026, owner calibration directive).** A 19 Oct 2026 pilot on three expert-marked B-level performances (Full Mock 390, cards 370 and 400) found the whole gap in
> Claude's primary judgement: the reviewer changed 1 of 81 criterion scores, the audio judge's Intelligibility matched the expert, and the production mapping
> reproduced the expert's /500 from the expert's own marks (card A was 20 points off). The primary grader scored Fluency one band below the expert on all three, and
> the three clinical criteria Relationship building, Understanding the patient's perspective and Information gathering one band below on the two strongest
> performances. v5 adds three Speaking principles (12 to 14 of "How to score"): **a realistic OET standard, not an ideal one** (a Grade B candidate needs no
> native-level English, perfect grammar, zero fillers or flawless technique; a genuine C+ shows a materially greater communication problem); **use the whole scale**
> (Fluency 5 for occasional hesitation, fillers, restarts and self-correction judged by rate over the whole consultation; a clinical criterion earns 3 when its
> indicators are met consistently with only minor lapses, never as a default 2 and never without consistent evidence); and **the card's tasks are guides**, one
> missed cue is one event, and sustained intelligible interaction is credited. Also: the grader is no longer told the pass mark, Speaking rules are shown
> without their (critical)/(major) tier, the audio judge's hesitation/filler/restart counts reach the grader with the speech time they were counted over and without
> the model-estimated words per minute (the same recording came back as 60, 95 and 120), and the combined Full Mock prompt scores each criterion at the level the
> candidate typically showed instead of weighing "a weak first role-play". The reviewer is `speaking.grade.review.v3`: it checks both directions (raise as readily
> as lower), carries the same realism guardrails, and its proposed score is now applied when it is written as `"4"` or `4.0` (a strict integer parse applied nothing
> while the trace said it had). The mapping (`speaking-map.v0-heuristic`), the approved calibration thresholds and the Provisional label are unchanged; v5 starts uncalibrated.

> **v4 (8 Oct 2026, owner guardrails).** v3 + four principles (8–11 of "How to score") and two template lines: **no
> native-speaker standard** (a noticeable first-language accent is never a penalty in itself and never a Grammar or
> Appropriateness problem; Intelligibility 5 can include one when the speech is easily understood, and falls to 4 or below only
> when pronunciation/prosody genuinely strains the listener); **the transcript is machine speech recognition** (an odd word is
> counted against Grammar/Appropriateness only when clearly wrong across several turns or the patient reacts); **one stumble is
> one Fluency event** (hesitation/repetition/fillers/restarts/self-correction are Fluency only; Fluency 4 allows uneven flow, 3 needs
> serious strain); **a transcript-only Intelligibility never drops for accent or a mis-recognised word** (only where the patient asks
> for a repeat); and an interruption is weighed under Relationship building, or Appropriateness only when the wording is the
> problem, never both. The secondary reviewer (`speaking.grade.review.v2` until v5; now `v4`) is bound by the same guardrails and may not move
> Intelligibility when audio evidence is present. v3 grades keep their stored `GraderVersion`; v4 starts uncalibrated.

The grounded system prompt (`RulebookPromptBuilder`, Speaking + Score only) carries:

- **The official OET band descriptors**, rendered from `rulebooks/speaking/common/assessment-criteria.json`
  under the codes the grader replies with (`grammarExpression` = "Resources of Grammar and Expression",
  `structure` = "Providing structure", …). They decide each number; before v3 the prompt had only one-line
  glosses and never saw them.
- **"How to score" principles**: score each criterion holistically against its descriptor; the rulebook is
  interpretation guidance and **never a separate deduction** (a rule's "costs marks" wording describes its own
  criterion); one event counts against at most **one** criterion; **medical or clinical knowledge accuracy is
  not assessed** — a confusing or mistaken explanation lowers only the communication criterion it affects
  (Information giving, or Appropriateness); connection talk is not performance; candidate-facing text never
  contains rule IDs or internal codes.
- The rulebook headed "Key rules (interpretation guidance — not deductions)" (the old heading read "violations
  are auto-mark-deductions"), including the Breaking Bad News / follow-up rules for cards of those types
  (`SpeakingAiAssessmentService.RulebookCardToken`; the grader used to pass the generic `role_play` token, so
  card-scoped rules never reached their cards).
- A reply contract that defers to the JSON in the user message: nine criterion scores with rationales and
  verbatim quotes. The model is **not** asked for a score, grade or readiness band — the server derives all
  three. Writing keeps its own prompt unchanged.

Safety net: `SpeakingLearnerText.ScrubRuleIds` removes any `RULE_nn` the model still writes from the rationales
and summary a candidate reads; the stored text is left as written.

### Graded evidence

The graded transcript starts at the real role-play. The opening connection check ("Hi, can you hear me?" /
"Yeah, I hear you. Go ahead.") is removed from the grader input, the quote check, the interruption signals and
the learner-facing marked transcript by `SpeakingTranscriptEvidence.StripConnectivityChatter`. Only *leading*
connection-check sentences go, so a real greeting and anything said later is always kept; the stored segments
and their hash are never altered.

### Acoustic evidence — Intelligibility is judged from the sound

Intelligibility is a property of the *sound* of speech; a transcript cannot carry it. When the admin feature flag
`speaking_audio_assessment` is on, every Speaking grade first runs the **audio stage**
(`SpeakingAudioEvidenceService`, feature code `speaking.audio_assess`), then hands its findings to the grader:

1. **Clips.** The candidate's own stored clips: a live-voice session's clips (one per stretch of speech, captured by the
   browser while the patient is silent; the segments' `sourceRecordingId` in the order spoken, then any clip recorded
   after the first linked one that no segment links, oldest first; the connection-check clip before it, archived and
   warm-up clips never), or a recorder session's recording. The patient's voice is not part of them. **Coverage gate:** when
   the clips' own audio (the join minus the inserted silences) covers less than `Speaking:AudioAssessment:MinimumCoverage`
   (default 0.5) of the candidate's speech time in the transcript, the audio is not used (`audio_insufficient_coverage`): a
   few seconds of a long performance is not a judgement of that performance. Not applied when the transcript has under
   5 s of timed speech. Nothing is written to disk: each clip is streamed from `IFileStorage` through `ffmpeg`
   (stdin → stdout) to 16 kHz mono, a 600 ms silence is put between clips, the join is cut at 6 minutes and encoded as
   one 48 kbps mp3 (`SpeakingAudioTranscoder`; the API image installs `ffmpeg`).
2. **The judge.** One call per card to the OpenAI audio-chat model (`gpt-audio-1.5` by default, editable on the
   `openai-audio` provider row), pinned to that row and **never** the Speaking grade chain, so the Claude Max grade
   route is untouched. It is sent the audio and a narrow brief — and **never the transcript**, so it cannot read the
   answer off the text. It returns what it heard in the first words, an Intelligibility score 0–6 on the official band
   descriptors with a rationale and observations (clip, second, what), fluency *evidence* (rate, long pauses,
   hesitations, fillers, restarts) and its own confidence. Temperature 0; the credential is the already-funded OpenAI
   key (`LIVEVOICE__OPENAIAPIKEY`), used when the row carries none of its own.
3. **Verification.** The words it says it heard are compared with the opening of the first few candidate turns (first twelve
   words; one contained in the other, or at least 40 % shared; also tried without the connection check the audio can still
   hold). A mismatch (silence, wrong audio, a made-up judgement) discards the audio result: `audio_unverified`. A poor
   recording, a second voice (patient bleed) or audio covering under 80 % of the speech keeps the score but sets the stage's
   confidence to low.
4. **Feeding the grade.** The grader receives an "ACOUSTIC EVIDENCE" block; **the audio score replaces its own
   Intelligibility**, its Fluency stays its own (the fluency evidence only informs it). The stage's findings are stored
   beside the criterion rationales (`_acoustic`, no migration) and the grade's `GraderVersion` carries
   `audio-openai.v2:{model}`. `_acoustic` is written whenever the stage ran, usable or not: source, reason, clips, joined
   and audio milliseconds, candidate speech milliseconds, turns and turns with a clip, coverage.

**No usable audio is not a failure** (owner decision 4 Oct 2026). Every problem — no clip kept, a missing blob, too
short, unusable, unverified, the transcoder or the provider failing, a refusal, a timeout — becomes
`unavailable:<reason>` and grading goes on from the transcript: Intelligibility is the grader's text-only estimate, the
grade's confidence is **low**, and the result says plainly *"Estimated from the transcript only (limited evidence)"*
with the reason in words (`SpeakingIntelligibilityEvidence`, shown under the Intelligibility row). A grade that has no
stored audio judgement — stage off, or an older grade — is labelled the same way. Grading never fails because of audio.

**Release gate.** The stage is dark until a probe passes. `POST /v1/admin/speaking/audio-assess/probe` (admin, multipart:
`audio` + `phrase`) runs a clip through the same pipeline and reports what the model heard, the similarity to the phrase,
the score and observations; the manual workflow `speaking-audio-probe.yml` sends synthetic clips (no learner audio) and
requires: the model heard the clean clip (similarity ≥ 0.6) and judged it; a clip with **no speech** is not accepted as a
judgement (the judge invents nothing); and the same speech buried in noise is not trusted like the clean one (refused,
flagged as a weaker recording, or scored lower). Only then is the flag turned on. Accented synthetic voices are printed for
information only: the first live probe (4 Oct 2026, `gpt-audio-1.5`) judged German-, Spanish- and French-voice renderings
of English as 6/6 like the clean voice, because a synthetic voice is fully intelligible, so Intelligibility discrimination on
real accented speech is **not** established by the probe. The probe is plumbing and sanity evidence; accuracy against human
experts is what [calibration](#calibration) measures (audio-sourced Intelligibility error is one of its pass criteria).

### Grader version

Every score records `GraderVersion` = `{prompt template}|{mapping version}|{audio stage}` (for example
`speaking.score.v4|speaking-map.v0-heuristic|audio-none`, or `…|audio-openai.v2:gpt-audio-1.5` for a grade whose
Intelligibility was judged from audio). A score is `provisional` until that exact version — together with the grading
model — has passed calibration; changing the prompt, the mapping, the audio model or the audio stage starts a new,
uncalibrated version. (Until 8 Oct 2026 the versions were `speaking.score.v3` and `audio-openai.v1`; `audio-none` means
both "the stage was off" and "the stage ran but was unavailable", which `_acoustic.reason` tells apart.)

### The secondary review is recorded

After Claude (Max) grades, GPT-6.1 Sol reviews the grade (`speaking.grade.review.v5`, bounded to ±1 band per criterion; any
failure keeps Claude's grade). What it did is stored beside the rationales under `_review` (numbers and codes only, never
shown to a candidate): the review `status` (`ran` / `unchanged` / `failed` / `skipped`), the model, **Claude's own nine scores
before the review**, the reviewer's proposed scores and every change. `GraderVersion` does not carry the reviewer, so a
reviewed and an unreviewed grade read as the same version; `_review` is how they are told apart.

## The reported score — one number, everywhere

`OetScoring.SpeakingReportedScaled` (mirrored by `speakingReportedScaled` in `lib/scoring.ts`):

```
raw      = sum of the nine criterion scores        // 0..39 (4 × 0–6 + 5 × 0–3)
reported = SpeakingRawToReported[raw]              // 0..500, always a multiple of 10
```

The reported score is what every learner surface shows, and the letter grade, the readiness band and
the pass line (350) are all derived from that same number — a score displayed as 350 can never carry a
"Borderline" band. A stored score from before this change (unrounded, e.g. 345) is re-derived at read
time (`OetReportedScaledScore`), never shown as stored.

| Reported score | Grade |
|---|---|
| 450–500 | A |
| 350–440 | B |
| 300–340 | C+ |
| 200–290 | C |
| 100–190 | D |
| 0–90 | E |

There is no "B+" candidate-facing grade.

### The mapping is a platform heuristic

`SpeakingRawToReported` (version `speaking-map.v0-heuristic`) is **not** the OET conversion formula. v0
is exactly the former heuristic — the anchor table is linear (`scaled = 5 × percentage`), so
`reported = round-to-10(round(500 × raw / 39))` — written out as a literal so the C# and TypeScript tables
can be compared entry by entry (`SpeakingScoreMappingParityTests`). The two production results that
prompted the spec (308 and 231) were raw 24/39 and 18/39; they now read **310** and **230**.

A calibration fit (below) replaces the literal in both files and bumps `SpeakingMappingVersion`.

### Provisional until calibrated

The server labels every score `provisional` until the grader version that produced it has passed
calibration against expert-labelled performances, and only then `ai_practice_estimate`
(`OetScoring.SpeakingScoreLabel`, driven by `SpeakingCalibratedGraders`, empty until a report passes). A
payload with no label is treated as provisional. The result pages show "Provisional score — calibration in
progress" beside the number while it is provisional.

## Full Mock

A Full Speaking Mock covers Card A and Card B and is assessed as **one performance**: one set of nine criterion scores for
the whole test, one reported score out of 500, one grade. It is **never** the average of two card scores.

1. Each card is graded as before (`speaking.grade`, with its own audio stage when that is on). Those grades carry the
   per-card breakdown, the stored audio evidence and the credit settlement: the held credits are committed as soon as both
   cards are graded, whether or not step 2 has finished.
2. When the second card's grade lands, one durable operation is queued (`AiOperation`, resource type `speaking_exam`,
   idempotency key `speaking.assess.exam:{examId}`). The worker runs `SpeakingAiAssessmentService.RunCombinedAssessmentAsync`:
   the same grader core (`GradeCoreAsync`), prompt rubric, band descriptors and reply schema, with **both** transcripts in
   one user message (connection-check chatter removed) and the instruction to score each criterion once for the whole test.
   Neither card's score is in the prompt. It goes through the same pinned Claude Max chain as a card grade.
3. Audio: no extra audio call. The grader gets the one acoustic evidence built from the two card grades' stored
   `_acoustic` blocks. Both cards judged from audio: Intelligibility is the mean of the two judgements, a half rounding up
   (`OetScoring.SpeakingCombinedIntelligibility`), the observations of both are kept (marked "Role-play 1/2") and confidence is
   the weaker of the two. Anything less (audio for one card only, none, or the stage off) is labelled "estimated from the
   transcript only (limited evidence)" with low confidence, never half an audio judgement presented as audio.
4. The result is stored on `SpeakingExamSessions.CombinedAssessmentJson` in the shape of a card's assessment row, so one
   projection reads both; `CombinedScaledSnapshot` / `ReadinessBandSnapshot` hold the reported number and band for History.
   Its grader version is `speaking.score.v7-combined|…`: a different prompt is a different grader, so the combined judgement
   stays "provisional" until it has been calibrated on its own.

`GET /v1/speaking/exams/{id}/results` returns `combinedAssessment` (the same projection a card has: nine criteria with
explanations, report, evidence, grade, label) and `combinedState`: `ready`, `pending` (both cards graded, the whole test is
being judged; no overall number yet and the cards' own numbers are not shown, so a card number is never mistaken for the
result), `failed` (`POST /v1/speaking/exams/{id}/combined-assess` re-queues it, no charge) or `legacy` (an exam that
finished before this existed keeps its averaged number; v1.1-graded exams are averaged as they always were). Live-tutor exams
are human-marked and unchanged. History shows the same stored number, or "Marking in progress" while the combined judgement is
running: it never averages two cards.

## Readiness band

Derived from the **reported** score:

| Reported score | Band |
|---|---|
| ≥ 420 | Strong |
| 350–410 | Exam-ready |
| 300–340 | Borderline |
| 250–290 | Developing |
| < 250 | Not ready |

## Evidence verification

Every AI-supplied criterion rationale should include a verbatim transcript quote.
`SpeakingAiAssessmentService` checks each quote against `SpeakingTranscript.SegmentsJson` and logs a
warning for a quote it cannot find; the rationale is still stored.

## Calibration

Dr Hesham marks real performances blind to the AI score (nine criteria plus an overall score out of 500) in
Admin > Speaking > Grader calibration, and a manual harness (`speaking-grader-calibration.yml`) grades the same
performances and reports per-criterion error, grade and pass/fail agreement and repeatability. The pass thresholds
were approved by the owner on 2026-10-05 and are strict; see `docs/speaking/grader-calibration.md`. A monotone fit of
his own raw-total to overall pairs replaces `SpeakingRawToReported` only after a run passes and the owner agrees.
Until then every candidate-facing Speaking score stays "Provisional" and `SpeakingCalibratedGraders` stays empty.
No grader version has been calibrated yet; the combined Full Mock grader needs its own calibration on two-card
performances.

## Disclaimer

Every results surface renders `SpeakingComplianceOptions.ScoreDisclaimer`: this is a practice estimate,
not an official OET score.

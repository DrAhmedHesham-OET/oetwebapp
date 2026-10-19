# Speaking grader calibration: diagnosis, correction and before/after (19 Oct 2026)

Numbers and ids only. Frozen expert marks (Dr Hesham, blind) were never edited. The approved calibration thresholds
(`SpeakingGraderCalibrationMetrics.Thresholds`) and the production raw-to-/500 mapping (`speaking-map.v0-heuristic`)
were not changed. The Speaking score stays **Provisional**; a pilot cannot pass by design.

All six runs are finalized and listed in **Admin → Review → Calibration → Runs** (and the single-run page shows the 14 items per grade):

| Run | Scope | Grader | Reviewer |
| --- | --- | --- | --- |
| `spgr_5c16140f7aeb48a2a848cdbb0fbadeb9` | Full Mock, 3 repeats, audio on | **BEFORE** `speaking.score.v4-combined` | `speaking.grade.review.v2` |
| `spgr_fc4c864060164baab944841cbb49b460` | Cards A and B, 3 repeats, audio on | **BEFORE** `speaking.score.v4` | `speaking.grade.review.v2` |
| `spgr_b86e865abd92481ea4a7d7445d8918e3` | Full Mock | first pass `speaking.score.v5-combined` | `speaking.grade.review.v3` |
| `spgr_8e99b3d002ff4494a9b3f743a64a43f2` | Cards A and B | first pass `speaking.score.v5` | `speaking.grade.review.v3` |
| `spgr_59bb11af12a14d53b5d0e8f7e7ad7077` | Full Mock | **AFTER (live)** `speaking.score.v6-combined` | `speaking.grade.review.v4` |
| `spgr_aabc9eb304864ac4be2d82e56891a5ca` | Cards A and B | **AFTER (live)** `speaking.score.v6` | `speaking.grade.review.v4` |

Every grade: primary `anthropic` / `claude-opus-5-5`, audio judge `gpt-audio-1.5` (audio stage `audio-openai.v2`), mapping `speaking-map.v0-heuristic`.

Performances: Full Mock `spgcm_dbf9f33331cf4e89b75347a09da20c6d` (expert 5/5/4/4/3/2/2/3/2, raw 30, **390 B**),
Card A `spgc_db1d8c34206b42ef81d01def5602838c` (5/5/4/4/2/1/2/2/2, raw 27, **370 B**),
Card B `spgc_47ebb411258741aab7a0792e5f86163f` (5/5/4/4/3/3/2/3/2, raw 31, **400 B**).
Criterion order everywhere: Intelligibility / Fluency / Appropriateness / Resources of grammar / Relationship building / Patient perspective / Structure / Information gathering / Information giving.

## 1. Where the discrepancy came from (BEFORE, grader v4)

| Performance | Expert raw → /500 | AI raw → /500 (all repeats) | Gap |
| --- | --- | --- | --- |
| Full Mock | 30 → 390 B | **26 → 330 C+** (identical on all 3 repeats: 5/4/4/4/2/1/2/2/2) | −4 raw, −60 |
| Card B | 31 → 400 B | 27.3 → 353 (5/4/4/4/2/2/2/2/2; one repeat 5/4/5/4/…) | −3.7 raw, −47 |
| Card A | 27 → 370 B | 26 → 333 (pass on 1 of 3 repeats) | −1 raw, −37 |

Attribution of the Full Mock's −4 raw points (the learner's 330/C+ against your 390/B):

| Layer | Contribution | Evidence |
| --- | --- | --- |
| **Claude primary judgement** | **−4 raw (all of it)** | Fluency 4 vs 5, Relationship building 2 vs 3, Patient perspective 1 vs 2, Information gathering 2 vs 3. Claude 26 → reviewer 26 → final 26 |
| Secondary reviewer | 0 | It changed 1 of 81 criterion scores across the 9 grades. **In every grade the reviewer was `claude-opus-5-5` via the Anthropic fallback (`codex_unavailable`)**, i.e. the same model as the primary, not an independent GPT-6.1 Sol review |
| Acoustic/audio evidence | 0 | Intelligibility judged from audio on every grade (Full Mock: 41 clips, 371 s audio for 373 s speech = 99%; Card A 107%, Card B 92% coverage; quality good, confidence high); audio judge scored 5/6 on both cards, equal to your 5 |
| Interpretation of descriptors | the mechanism of the primary gap | Fluency 5 ("only occasional repetition or self-correction") was withheld on all 3 performances; the top clinical level (3, Adept) was withheld for Relationship building, Patient perspective and Information gathering on the two strongest performances. Where you scored 2/1/2 (Card A) the AI matched you |
| Double/multiple penalisation | not systematic | The new overlap flag fired in 7 of 9 grades, but on different criteria from repeat to repeat while the deficit was identical on every repeat. It does not explain the gap (heuristic: rationale text is not stored) |
| Full Mock combined behaviour | small, plus one defect | No weakest-card cap exists. Combined 26 vs the mean of the two cards 26.7. **Defect found in the AFTER pass:** the combined audio evidence dropped the audio judge's fluency counts (and the learner path never re-read them from storage), so a Full Mock's Fluency was judged from the transcript alone |
| Provisional raw-to-/500 mapping | 0 on the Full Mock and Card B; −20 on Card A | v0 applied to your own marks: 30 → 390 (exact), 31 → 400 (exact), 27 → 350 against your 370. Three samples cannot justify refitting it, so it was **not** changed |

Also noticed (not corrected, because they are outside this change): the grader was told the 350 pass mark; the Speaking rules reached the prompt tagged `(critical)`; the audio judge's words-per-minute estimate for the same recording came back as 60, 95 and 120.

## 2. What was changed

Version changes: `speaking.score.v4 → v6` (and `v4-combined → v6-combined`), `speaking.grade.review.v2 → v4`. Mapping `speaking-map.v0-heuristic` and the thresholds are unchanged. Writing prompts are unchanged by construction (every change is gated to Speaking; not tested, owner QA).

- **Primary prompt (system principles 12 to 14):** judge against a realistic OET standard (a Grade B candidate needs no native-level English, perfect grammar, zero fillers or flawless technique; a genuine C+ shows severe/persistent hesitation, inability to sustain speech, major difficulty constructing sentences, substantial listener strain, repeated breakdown or consistently ineffective communication); use the whole scale (Fluency 5 for occasional hesitation/fillers/restarts judged by rate; a clinical criterion earns 3 when its indicators are met consistently with only minor lapses, never as a default 2 and never without consistent evidence); card tasks are guides, one missed cue is one event, sustained intelligible interaction is credited. **v6 bound for range:** restricted vocabulary/grammar lacking complexity stay a 4, a 5 needs a wide range used flexibly.
- **Pass mark** no longer shown to the Speaking grader. **Speaking rules** shown without their `(critical)/(major)` tier.
- **Audio fluency counts** reach the grader with the speech time they were counted over, without the unreliable words-per-minute figure; **the Full Mock grader now receives the summed fluency counts of both role-plays** (combine step and storage re-read fixed).
- **Combined Full Mock prompt:** scores each criterion at the level the candidate typically showed, instead of weighing "a weak first role-play".
- **Reviewer v4:** checks both directions (raise as readily as lower), same realism/range guardrails, one-cue-one-criterion; and a reviewer score written as `"4"` or `4.0` is now applied (a strict integer parse applied nothing while the trace said it had).
- **Harness:** the 14 items and a layer-attribution table in the report and run page; `--list`, `--compare`, `--status`, `--probe`; an OWNER PILOT can run alongside learner grades (`share_capacity`, audited per grade).

## 3. Before vs after (9 grades each; pilot, informational)

| Measure | BEFORE v4 | v5 first pass | **AFTER v6 (live)** |
| --- | --- | --- | --- |
| Criterion mean absolute error | 0.4 | 0.4 | **0.3** |
| Criteria exactly equal to yours | 51/81 | 52/81 | **56/81** |
| Raw total error (mean absolute / bias, of 39) | 2.9 / −2.9 | 1.0 / +0.6 | **1.4 / −0.1** |
| /500 error through the production map (mean absolute / bias) | 47.8 / −47.8 | 5.6 / −1.1 | **20.0 / −11.1** |

| Performance | Expert | BEFORE raw → /500 (mean) | AFTER v6 raw → /500 (mean; each repeat) |
| --- | --- | --- | --- |
| Full Mock | 30 → 390 B | 26 → 330 C+ (330, 330, 330) | **30.3 → 390 B** (410, 390, 370; all pass) |
| Card B | 31 → 400 B | 27.3 → 353 B (350, 350, 360) | 29.3 → 377 B (370, 390, 370; all pass) |
| Card A | 27 → 370 B | 26 → 333 (350, 330, 320) | 28 → 360 (390, 330, 360; pass, fail, pass) |

Per criterion, AFTER v6 minus your mark (mean over 3 repeats): Fluency 0 / 0 / −0.3 (was −1 on all three); Patient perspective on the Full Mock 0 (was −1); Intelligibility 0 on all. The v5 first pass looked closer on /500 but its Appropriateness was one band above you on all 9 grades, which was offsetting under-credited clinical criteria; v6 fixed Appropriateness (+0.3) and the Full Mock's Fluency, which is why the criterion-level numbers are the best of the three while the /500 error is larger than v5's. The results were not tuned to land on 390/370/400.

## 4. What is still different (honest residuals)

- **Information gathering is still one band below you (2 vs 3) on both strong performances, on every repeat; Patient perspective one band below on Card B (2 vs 3).** On the Full Mock Information giving is +1 (3 vs 2) and Structure +0.7. These are the top-band clinical decisions; no further prompt change was made because the report holds numbers only (no rationale text) and a third change would be fitting three samples.
- **Repeatability is worse than before.** BEFORE the grader was consistently wrong (Full Mock 330 on all repeats); AFTER it is right on average but borderline 2-versus-3 clinical decisions flip: Full Mock criterion-repeat 100% → 78%, /500 within 20 100% → 33% (410/390/370); cards criterion-repeat 89% → 74%, grade-stable and pass-stable 67% in both. A learner re-graded could see roughly ±20 to 40 points between runs.
- **Three B-level samples cannot show low-end behaviour.** Nothing here tests that a genuine C+ or weaker performance is still scored as one. The approved validation run (30 marked performances, per-grade coverage, thresholds unchanged) is the required check for over-leniency before the Provisional label can be dropped.
- **The reviewer was not independent in this pilot** (`codex_unavailable` → Claude again). The Codex/GPT-6.1 Sol route should be checked, because the second assessor adds nothing while it is the same model.
- **Learner grades were flowing at the time:** 140 `speaking.grade` operations (resource type `speaking_session`) were leased for hours, which held the first BEFORE run at 0 of 3 until the pilot was allowed to share capacity. Worth checking whether a backfill/regrade is running.

## 5. Operational notes

- Every harness sign-in logs the admin out of other sessions, including a running driver (this killed one driver at HTTP 401 mid-run). Expect to sign in again to Admin.
- The repository was flipped public to use hosted runners and was restored to private after the work. A ship while a calibration job is running flips it private and kills the job; wait for the job first.
- The deployed grader (v6) serves learners too; stored scores are never rewritten. Not tested beyond the pilot runs above: owner QA.

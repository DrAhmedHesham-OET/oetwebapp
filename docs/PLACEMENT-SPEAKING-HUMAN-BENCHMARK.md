# Placement Speaking - final human benchmark (owner-run, one small pass)

Status: **NOT DONE.** Needs 10-20 real recordings and human raters; no agent can produce either. This is the last
quality-control step before the Speaking rater is called "calibrated". It is not a redesign and does not block the
real-device UAT.

What the earlier measurements prove (2026-10-23, `docs/PLACEMENT-NATIVE-ENGINE.md` section 8): the chain is technically valid,
fast, orders weak < mid < strong and is consistent between repeats. What they do **not** prove: agreement with human scoring.
This benchmark measures exactly that and nothing else.

## 1. Recordings

10-20 real English speaking recordings, each 30-90 s, answering placement Speaking tasks (the candidate flow, so the audio
path is the production one: browser recording, ffmpeg re-encode, MiMo listens, DeepSeek rates).

| Cover | At least |
|---|---|
| Weak (A2/B1) | 4 |
| Intermediate (B1/B2) | 4 |
| Strong (C1/C2) | 4 |
| Different international accents (spread across the three levels) | 5 different accents |
| Deliberately awkward (noisy, very quiet, silence, a few words, non-English) | 2-3 (for the unusable / unclear column) |

Record them as ordinary placement attempts on test accounts, so GEPA rates them through the deployed code. Do not edit, trim
or re-encode a recording before it is submitted.

## 2. Human scoring

Two people who have not seen the GEPA scores score each recording **independently** (no discussion until both are done), on the
same GEPA six-trait Speaking rubric, integers 0-5:
`intelligibility`, `fluency`, `grammar`, `vocabulary`, `coherence`, `communication`
(descriptors: the Speaking rubric in `PlacementRatingService`, shown to raters as the section-5 table of
`docs/PLACEMENT-NATIVE-ENGINE.md`). Do not reward or penalise accent similarity to any native variety: score intelligibility
and communicative effect. A rater who cannot score a recording writes `unusable` and why.

## 3. GEPA scores

For each attempt read the six trait scores of the **submitted** attempt (`atLower`, the lower-band profile) from Admin >
Placement > the session, and the flags / `usable` verdict. A held, unusable or `pending_review` result goes in the
unusable / unclear column instead of a score.

## 4. Sheet (one row per recording; CSV)

```csv
recording_id,level_guess,accent,human1_intelligibility,human1_fluency,human1_grammar,human1_vocabulary,human1_coherence,human1_communication,human2_intelligibility,human2_fluency,human2_grammar,human2_vocabulary,human2_coherence,human2_communication,gepa_intelligibility,gepa_fluency,gepa_grammar,gepa_vocabulary,gepa_coherence,gepa_communication,gepa_usable,human_usable,notes
```

## 5. What to compare

| Measure | How | Reading |
|---|---|---|
| Human trait score | mean of the two raters per trait (and their own agreement: share of traits within 1 point) | the benchmark is only meaningful if the two humans agree with each other |
| GEPA vs human, per trait | mean absolute difference, and share within 1 point | within 1 point on at least 80 % of traits is a sensible bar; owner decides |
| Overall ordering | rank the recordings by mean trait score for humans and for GEPA, compare (Spearman rank correlation) | GEPA must never put a human-weak recording above a human-strong one |
| Major disagreements | any trait where GEPA and the human mean differ by 2 or more points | list each with the recording, the trait and both scores |
| Unusable / unclear | recordings where either side said unusable, or GEPA held / flagged them | both sides should agree on which are unusable |

For every major disagreement, read the stored rating rationale and flags, then listen to the recording: decide whether the
listening report missed an acoustic feature (pauses, fillers, unclear words, intelligibility, pronunciation, fluency) or the
rater mis-weighted it. The first is a listener issue (prompt `speaking_listener@v1.0`), the second a rater issue
(`speaking_rater@v2.2`). Do not change prompts mid-benchmark; collect the findings first.

## 6. Outcome

Write the figures and the disagreement list into this file (or a dated copy), then the owner decides one of: calibrated as is;
adjust the listener or rater prompt and re-run only the disagreeing recordings; keep the Speaking result labelled indicative.
Until then the Speaking grader is **technically validated, not human-calibrated**.

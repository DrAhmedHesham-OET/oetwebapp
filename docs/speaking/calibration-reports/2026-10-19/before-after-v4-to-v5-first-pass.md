# Speaking grader calibration: before vs after

Same expert-marked performances, graded with audio on, before and after the correction. Numbers only. The expert marks are frozen and were never edited. The approved calibration thresholds were not changed, and the results were not tuned to land on the expert numbers: every remaining difference is shown below.

## What changed (versions)

**Before**
- run `spgr_5c16140f7aeb48a2a848cdbb0fbadeb9` (mock, 3 repeats, audio on): 3 x speaking.score.v4-combined|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5 · anthropic/claude-opus-5-5; mapping `speaking-map.v0-heuristic`; reviewer claude-opus-5-5 via anthropic [unchanged]
- run `spgr_fc4c864060164baab944841cbb49b460` (card, 3 repeats, audio on): 6 x speaking.score.v4|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5 · anthropic/claude-opus-5-5; mapping `speaking-map.v0-heuristic`; reviewer claude-opus-5-5 via anthropic [unchanged], claude-opus-5-5 via anthropic [ran]

**After**
- run `spgr_b86e865abd92481ea4a7d7445d8918e3` (mock, 3 repeats, audio on): 3 x speaking.score.v5-combined|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5 · anthropic/claude-opus-5-5; mapping `speaking-map.v0-heuristic`; reviewer claude-opus-5-5 via anthropic [ran], claude-opus-5-5 via anthropic [unchanged]
- run `spgr_8e99b3d002ff4494a9b3f743a64a43f2` (card, 3 repeats, audio on): 6 x speaking.score.v5|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5 · anthropic/claude-opus-5-5; mapping `speaking-map.v0-heuristic`; reviewer claude-opus-5-5 via anthropic [unchanged], claude-opus-5-5 via anthropic [ran]

## Summary

| Measure | Before | After |
| --- | --- | --- |
| Grades | 9 | 9 |
| Criterion mean absolute error (points) | 0.4 | 0.4 |
| Criterion bias (AI minus expert) | -0.3 | +0.1 |
| Criteria exactly equal to the expert | 51/81 | 52/81 |
| Criteria within one point of the expert | 81/81 | 81/81 |
| Raw total error (mean absolute / bias, of 39) | 2.9 / -2.9 | 1 / +0.6 |
| /500 error through the production map (mean absolute / bias) | 47.8 / -47.8 | 5.6 / -1.1 |
| Grades where two criteria cite the same moment and neither has full marks (Claude) | 7 | 8 |

## Per performance

### spgcm_dbf9f33331cf4e89b75347a09da20c6d

Expert: 5/5/4/4/3/2/2/3/2 = raw 30, 390 (B). Production map on the expert's own raw: 390.

| Criterion | Expert | Before (mean of 3) | After (mean of 3) | Before minus expert | After minus expert |
| --- | --- | --- | --- | --- | --- |
| Intelligibility /6 | 5 | 5 | 5 | 0 | 0 |
| Fluency /6 | 5 | 4 | 4 | -1 | -1 |
| Appropriateness of language /6 | 4 | 4 | 5 | 0 | +1 |
| Resources of grammar and expression /6 | 4 | 4 | 4.3 | 0 | +0.3 |
| Relationship building /3 | 3 | 2 | 3 | -1 | 0 |
| Understanding and incorporating the patient's perspective /3 | 2 | 1 | 2 | -1 | 0 |
| Providing structure /3 | 2 | 2 | 2.3 | 0 | +0.3 |
| Information gathering /3 | 3 | 2 | 2 | -1 | -1 |
| Information giving /3 | 2 | 2 | 3 | 0 | +1 |
| **Raw total /39** | 30 | 26 | 30.7 | -4 | +0.7 |
| **/500 (production map)** | 390 | 330 | 396.7 | -60 | +6.7 |

Layer attribution (raw /39), before: Claude 26 -> after reviewer 26 -> final 26; after: Claude 30.3 -> after reviewer 30.7 -> final 30.7.
Each repeat as reported (/500 and grade), before: 330 C+, 330 C+, 330 C+; after: 400 B, 400 B, 390 B.
Pass at 350, expert pass; before: fail, fail, fail; after: pass, pass, pass.

### spgc_47ebb411258741aab7a0792e5f86163f

Expert: 5/5/4/4/3/3/2/3/2 = raw 31, 400 (B). Production map on the expert's own raw: 400.

| Criterion | Expert | Before (mean of 3) | After (mean of 3) | Before minus expert | After minus expert |
| --- | --- | --- | --- | --- | --- |
| Intelligibility /6 | 5 | 5 | 5 | 0 | 0 |
| Fluency /6 | 5 | 4 | 5 | -1 | 0 |
| Appropriateness of language /6 | 4 | 4.3 | 5 | +0.3 | +1 |
| Resources of grammar and expression /6 | 4 | 4 | 4.3 | 0 | +0.3 |
| Relationship building /3 | 3 | 2 | 3 | -1 | 0 |
| Understanding and incorporating the patient's perspective /3 | 3 | 2 | 2 | -1 | -1 |
| Providing structure /3 | 2 | 2 | 2 | 0 | 0 |
| Information gathering /3 | 3 | 2 | 2 | -1 | -1 |
| Information giving /3 | 2 | 2 | 2 | 0 | 0 |
| **Raw total /39** | 31 | 27.3 | 30.3 | -3.7 | -0.7 |
| **/500 (production map)** | 400 | 353.3 | 393.3 | -46.7 | -6.7 |

Layer attribution (raw /39), before: Claude 27.3 -> after reviewer 27.3 -> final 27.3; after: Claude 30 -> after reviewer 30.3 -> final 30.3.
Each repeat as reported (/500 and grade), before: 350 B, 350 B, 360 B; after: 400 B, 390 B, 390 B.
Pass at 350, expert pass; before: pass, pass, pass; after: pass, pass, pass.

### spgc_db1d8c34206b42ef81d01def5602838c

Expert: 5/5/4/4/2/1/2/2/2 = raw 27, 370 (B). Production map on the expert's own raw: 350.

| Criterion | Expert | Before (mean of 3) | After (mean of 3) | Before minus expert | After minus expert |
| --- | --- | --- | --- | --- | --- |
| Intelligibility /6 | 5 | 5 | 5 | 0 | 0 |
| Fluency /6 | 5 | 4 | 5 | -1 | 0 |
| Appropriateness of language /6 | 4 | 4.3 | 5 | +0.3 | +1 |
| Resources of grammar and expression /6 | 4 | 4 | 4 | 0 | 0 |
| Relationship building /3 | 2 | 2 | 2.7 | 0 | +0.7 |
| Understanding and incorporating the patient's perspective /3 | 1 | 1 | 1 | 0 | 0 |
| Providing structure /3 | 2 | 2 | 2 | 0 | 0 |
| Information gathering /3 | 2 | 1.7 | 2 | -0.3 | 0 |
| Information giving /3 | 2 | 2 | 2 | 0 | 0 |
| **Raw total /39** | 27 | 26 | 28.7 | -1 | +1.7 |
| **/500 (production map)** | 370 | 333.3 | 366.7 | -36.7 | -3.3 |

Layer attribution (raw /39), before: Claude 25.7 -> after reviewer 26 -> final 26; after: Claude 28 -> after reviewer 28.7 -> final 28.7.
Each repeat as reported (/500 and grade), before: 350 B, 330 C+, 320 C+; after: 370 B, 370 B, 360 B.
Pass at 350, expert pass; before: pass, fail, fail; after: pass, pass, pass.

## Repeatability

**Before**
- run `spgr_5c16140f7aeb48a2a848cdbb0fbadeb9`: criterion-repeat 100% [88-100], score within 20 100% [44-100] (mean absolute delta 0), grade stable 100% [44-100], pass stable 100% [44-100]
- run `spgr_fc4c864060164baab944841cbb49b460`: criterion-repeat 89% [78-95], score within 20 83% [44-97] (mean absolute delta 13.333), grade stable 67% [30-90], pass stable 67% [30-90]

**After**
- run `spgr_b86e865abd92481ea4a7d7445d8918e3`: criterion-repeat 85% [68-94], score within 20 100% [44-100] (mean absolute delta 13.333), grade stable 100% [44-100], pass stable 100% [44-100]
- run `spgr_8e99b3d002ff4494a9b3f743a64a43f2`: criterion-repeat 93% [82-97], score within 20 100% [61-100] (mean absolute delta 6.667), grade stable 100% [61-100], pass stable 100% [61-100]

## Reading this report

- Three B-level performances cannot show how the grader treats a genuinely weak (C+ or lower) candidate. The full validation run on the approved coverage and thresholds is still required before any grader version loses the "Provisional" label.
- The learner-facing /500 is the production raw-to-/500 mapping (a provisional heuristic). The mapping error column in the layer-attribution table shows what it costs even with a perfect grader.
- "One cue under several criteria" is a heuristic: it flags where two criteria cite the same moment of the transcript, it does not prove a double penalty.
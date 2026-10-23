# Speaking grader calibration: run spgr_dd67023f2f0b45179943701714d2b801

Scope: single cards. Grader: speaking.score.v6|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5. Performances 2, grades 6, repeats 3.
**OWNER PILOT — informational comparison; not statistical validation; the Speaking score stays Provisional. This run cannot pass by design.**

· fluency: mean error 1 is above 0.75
· fluency: bias 1 is outside ±0.5
· relationshipBuilding: mean error 1 is above 0.5
· relationshipBuilding: exact agreement only 0 % (needs 60 %)
· OWNER PILOT: an informational comparison on a small real sample — not statistical validation. The Speaking score stays 'Provisional'; the notes above are where the grader stood against the thresholds the approved full validation will apply (owner, 5 Oct 2026, unchanged).

## Expert vs grader, per performance

| Performance | Audio | Expert (inte/flue/appr/gram/rela/pati/stru/info/info) | Expert raw | Expert /500 | Grade | Repeat | Grader criteria | Grader raw | Grader /500 (leave-one-out) | Grade | Error | Intelligibility from | Pass? |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| spgc_2aa4ed95f95947f7914f09ca14bab80a | yes | 5/4/4/4/2/2/2/2/2 | 27 | 370 | B | 1 | 5/5/4/4/3/2/2/2/2 | 29 | 390 | B | +20 | audio | same (pass vs pass) |
| spgc_2aa4ed95f95947f7914f09ca14bab80a | yes | 5/4/4/4/2/2/2/2/2 | 27 | 370 | B | 2 | 5/5/4/4/3/2/2/2/2 | 29 | 390 | B | +20 | audio | same (pass vs pass) |
| spgc_2aa4ed95f95947f7914f09ca14bab80a | yes | 5/4/4/4/2/2/2/2/2 | 27 | 370 | B | 3 | 5/5/4/4/3/2/2/2/2 | 29 | 390 | B | +20 | audio | same (pass vs pass) |
| spgc_c8c51226b6a04a43a5b07e89fe89e4ed | yes | 5/4/4/4/3/2/2/2/2 | 28 | 380 | B | 1 | 5/5/4/4/2/2/2/2/2 | 28 | 380 | B | 0 | audio | same (pass vs pass) |
| spgc_c8c51226b6a04a43a5b07e89fe89e4ed | yes | 5/4/4/4/3/2/2/2/2 | 28 | 380 | B | 2 | 5/5/4/4/2/2/2/2/2 | 28 | 380 | B | 0 | audio | same (pass vs pass) |
| spgc_c8c51226b6a04a43a5b07e89fe89e4ed | yes | 5/4/4/4/3/2/2/2/2 | 28 | 380 | B | 3 | 5/5/4/4/2/2/3/2/2 | 29 | 390 | B | +10 | audio | same (pass vs pass) |

## Grade confusion (rows: expert grade A,B,C+,C,D,E; columns: grader grade)

```
0	0	0	0	0	0
0	6	0	0	0	0
0	0	0	0	0	0
0	0	0	0	0	0
0	0	0	0	0	0
0	0	0	0	0	0
```

## Where the difference comes from

Raw criterion totals out of 39, mean over repeats. **Claude** = the primary grade before the secondary reviewer. **Reviewer change** = net raw points the reviewer moved. **Audio change** = the change when the audio judge replaced Intelligibility. **Mapping error** = the production map applied to the EXPERT's own raw total, minus the expert's /500 (what the map costs even with a perfect grader).

| Performance | Expert raw | Claude | Reviewer change | Audio change | Final | Final minus expert | Expert /500 | Map on expert raw | Mapping error | AI /500 (mean) | AI minus expert |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| spgc_2aa4ed95f95947f7914f09ca14bab80a | 27 | 27 | +2 | 0 | 29 | +2 | 370 | 350 | -20 | 370 | 0 |
| spgc_c8c51226b6a04a43a5b07e89fe89e4ed | 28 | 27.3 | +1 | 0 | 28.3 | +0.3 | 380 | 360 | -20 | 363.3 | -16.7 |

### spgc_2aa4ed95f95947f7914f09ca14bab80a: per criterion (mean over 3 repeat(s))

| Criterion | Expert | Claude | After reviewer | Final AI | Final minus expert | Final range over repeats |
| --- | --- | --- | --- | --- | --- | --- |
| Intelligibility /6 | 5 | 5 | 5 | 5 | 0 | 5-5 |
| Fluency /6 | 4 | 4 | 5 | 5 | +1 | 5-5 |
| Appropriateness of language /6 | 4 | 4 | 4 | 4 | 0 | 4-4 |
| Resources of grammar and expression /6 | 4 | 4 | 4 | 4 | 0 | 4-4 |
| Relationship building /3 | 2 | 2 | 3 | 3 | +1 | 3-3 |
| Understanding and incorporating the patient's perspective /3 | 2 | 2 | 2 | 2 | 0 | 2-2 |
| Providing structure /3 | 2 | 2 | 2 | 2 | 0 | 2-2 |
| Information gathering /3 | 2 | 2 | 2 | 2 | 0 | 2-2 |
| Information giving /3 | 2 | 2 | 2 | 2 | 0 | 2-2 |

### spgc_c8c51226b6a04a43a5b07e89fe89e4ed: per criterion (mean over 3 repeat(s))

| Criterion | Expert | Claude | After reviewer | Final AI | Final minus expert | Final range over repeats |
| --- | --- | --- | --- | --- | --- | --- |
| Intelligibility /6 | 5 | 5 | 5 | 5 | 0 | 5-5 |
| Fluency /6 | 4 | 4 | 5 | 5 | +1 | 5-5 |
| Appropriateness of language /6 | 4 | 4 | 4 | 4 | 0 | 4-4 |
| Resources of grammar and expression /6 | 4 | 4 | 4 | 4 | 0 | 4-4 |
| Relationship building /3 | 3 | 2 | 2 | 2 | -1 | 2-2 |
| Understanding and incorporating the patient's perspective /3 | 2 | 2 | 2 | 2 | 0 | 2-2 |
| Providing structure /3 | 2 | 2.3 | 2.3 | 2.3 | +0.3 | 2-3 |
| Information gathering /3 | 2 | 2 | 2 | 2 | 0 | 2-2 |
| Information giving /3 | 2 | 2 | 2 | 2 | 0 | 2-2 |

## Per-grade diagnostic (the owner's 14 items)

**Independent reviewer (Codex, GPT-6.1 Sol): reviewed 6 of 6 grades.**

Production raw-to-/500 mapping: `speaking-map.v0-heuristic` (a provisional heuristic, not an official OET conversion). Criterion order: inte/flue/appr/gram/rela/pati/stru/info/info.

### spgc_2aa4ed95f95947f7914f09ca14bab80a, repeat 1

1. Expert vs final AI nine criteria: expert 5/4/4/4/2/2/2/2/2 | AI 5/5/4/4/3/2/2/2/2
2. Overall /500: expert 370 (B) | AI as reported 370 (B), error 0
3. Claude PRIMARY scores before the reviewer: 5/4/4/4/2/2/2/2/2
4. Reviewer PROPOSED scores: 5/5/4/4/3/2/2/2/2
5. Changes the reviewer actually made: fluency 4->5 (reviewer asked 5), relationshipBuilding 2->3 (reviewer asked 3)
6. AI raw criterion total before /500 mapping: 29 / 39 (expert 27); Claude 27 -> after reviewer 29 -> final 29
7. /500 through the production mapping: 370 (through a map fitted on the expert marks, leave-one-out: 390 B)
8. Mapping version: `speaking-map.v0-heuristic`
9. Audio judgement, the card: AUDIO (gpt-audio-1.5; confidence high; 32 clips, 165 s of audio for 184 s of speech = 89%, 22/22 turns with a clip; quality good; audio judge Intelligibility 5/6; 115 words/min; 1 long pauses; 3 hesitations; 0 fillers; 2 restarts)
10. (single card: no second card)
11. Intelligibility audio-based: YES (audio judge)
12. Grader version and model: `speaking.score.v6|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5` · writing-claude-sub/claude-opus-5-5 · reviewer gpt-6.1-sol via writing-codex-sub-3 [ran]
13. Repeatability: see "Repeatability" below (this is repeat 1 of 3).
14. One cue under several criteria (Claude's own grade): Resources of grammar and expression (4/6) + Information giving (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks
    After the review: Resources of grammar and expression (4/6) + Information giving (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks

### spgc_2aa4ed95f95947f7914f09ca14bab80a, repeat 2

1. Expert vs final AI nine criteria: expert 5/4/4/4/2/2/2/2/2 | AI 5/5/4/4/3/2/2/2/2
2. Overall /500: expert 370 (B) | AI as reported 370 (B), error 0
3. Claude PRIMARY scores before the reviewer: 5/4/4/4/2/2/2/2/2
4. Reviewer PROPOSED scores: 5/5/4/4/3/2/2/2/2
5. Changes the reviewer actually made: fluency 4->5 (reviewer asked 5), relationshipBuilding 2->3 (reviewer asked 3)
6. AI raw criterion total before /500 mapping: 29 / 39 (expert 27); Claude 27 -> after reviewer 29 -> final 29
7. /500 through the production mapping: 370 (through a map fitted on the expert marks, leave-one-out: 390 B)
8. Mapping version: `speaking-map.v0-heuristic`
9. Audio judgement, the card: AUDIO (gpt-audio-1.5; confidence high; 32 clips, 165 s of audio for 184 s of speech = 89%, 22/22 turns with a clip; quality good; audio judge Intelligibility 5/6; 115 words/min; 1 long pauses; 3 hesitations; 2 fillers; 1 restarts)
10. (single card: no second card)
11. Intelligibility audio-based: YES (audio judge)
12. Grader version and model: `speaking.score.v6|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5` · writing-claude-sub/claude-opus-5-5 · reviewer gpt-6.1-sol via writing-codex-sub-3 [ran]
13. Repeatability: see "Repeatability" below (this is repeat 2 of 3).
14. One cue under several criteria (Claude's own grade): Fluency (4/6) + Information gathering (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks | Appropriateness of language (4/6) + Resources of grammar and expression (4/6): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks | Resources of grammar and expression (4/6) + Information giving (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks
    After the review: Fluency (5/6) + Information giving (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks | Appropriateness of language (4/6) + Resources of grammar and expression (4/6): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks | Resources of grammar and expression (4/6) + Information giving (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks

### spgc_2aa4ed95f95947f7914f09ca14bab80a, repeat 3

1. Expert vs final AI nine criteria: expert 5/4/4/4/2/2/2/2/2 | AI 5/5/4/4/3/2/2/2/2
2. Overall /500: expert 370 (B) | AI as reported 370 (B), error 0
3. Claude PRIMARY scores before the reviewer: 5/4/4/4/2/2/2/2/2
4. Reviewer PROPOSED scores: 5/5/4/4/3/2/2/2/2
5. Changes the reviewer actually made: fluency 4->5 (reviewer asked 5), relationshipBuilding 2->3 (reviewer asked 3)
6. AI raw criterion total before /500 mapping: 29 / 39 (expert 27); Claude 27 -> after reviewer 29 -> final 29
7. /500 through the production mapping: 370 (through a map fitted on the expert marks, leave-one-out: 390 B)
8. Mapping version: `speaking-map.v0-heuristic`
9. Audio judgement, the card: AUDIO (gpt-audio-1.5; confidence high; 32 clips, 165 s of audio for 184 s of speech = 89%, 22/22 turns with a clip; quality good; audio judge Intelligibility 5/6; 115 words/min; 1 long pauses; 3 hesitations; 2 fillers; 1 restarts)
10. (single card: no second card)
11. Intelligibility audio-based: YES (audio judge)
12. Grader version and model: `speaking.score.v6|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5` · writing-claude-sub/claude-opus-5-5 · reviewer gpt-6.1-sol via writing-codex-sub-3 [ran]
13. Repeatability: see "Repeatability" below (this is repeat 3 of 3).
14. One cue under several criteria (Claude's own grade): Intelligibility (5/6) + Understanding and incorporating the patient's perspective (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks | Fluency (4/6) + Providing structure (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks | Fluency (4/6) + Information giving (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks | Resources of grammar and expression (4/6) + Understanding and incorporating the patient's perspective (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks | Understanding and incorporating the patient's perspective (2/3) + Information gathering (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks | Information gathering (2/3) + Information giving (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks
    After the review: Intelligibility (5/6) + Understanding and incorporating the patient's perspective (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks | Fluency (5/6) + Providing structure (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks | Resources of grammar and expression (4/6) + Understanding and incorporating the patient's perspective (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks | Understanding and incorporating the patient's perspective (2/3) + Information gathering (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks | Information gathering (2/3) + Information giving (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks

### spgc_c8c51226b6a04a43a5b07e89fe89e4ed, repeat 1

1. Expert vs final AI nine criteria: expert 5/4/4/4/3/2/2/2/2 | AI 5/5/4/4/2/2/2/2/2
2. Overall /500: expert 380 (B) | AI as reported 360 (B), error -20
3. Claude PRIMARY scores before the reviewer: 5/4/4/4/2/2/2/2/2
4. Reviewer PROPOSED scores: 5/5/4/4/2/2/2/2/2
5. Changes the reviewer actually made: fluency 4->5 (reviewer asked 5)
6. AI raw criterion total before /500 mapping: 28 / 39 (expert 28); Claude 27 -> after reviewer 28 -> final 28
7. /500 through the production mapping: 360 (through a map fitted on the expert marks, leave-one-out: 380 B)
8. Mapping version: `speaking-map.v0-heuristic`
9. Audio judgement, the card: AUDIO (gpt-audio-1.5; confidence high; 25 clips, 169 s of audio for 194 s of speech = 87%, 23/23 turns with a clip; quality good; audio judge Intelligibility 5/6; 115 words/min; 1 long pauses; 3 hesitations; 2 fillers; 1 restarts)
10. (single card: no second card)
11. Intelligibility audio-based: YES (audio judge)
12. Grader version and model: `speaking.score.v6|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5` · writing-claude-sub/claude-opus-5-5 · reviewer gpt-6.1-sol via writing-codex-sub-3 [ran]
13. Repeatability: see "Repeatability" below (this is repeat 1 of 3).
14. One cue under several criteria (Claude's own grade): Resources of grammar and expression (4/6) + Understanding and incorporating the patient's perspective (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks
    After the review: Fluency (5/6) + Information giving (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks | Resources of grammar and expression (4/6) + Understanding and incorporating the patient's perspective (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks

### spgc_c8c51226b6a04a43a5b07e89fe89e4ed, repeat 2

1. Expert vs final AI nine criteria: expert 5/4/4/4/3/2/2/2/2 | AI 5/5/4/4/2/2/2/2/2
2. Overall /500: expert 380 (B) | AI as reported 360 (B), error -20
3. Claude PRIMARY scores before the reviewer: 5/4/4/4/2/2/2/2/2
4. Reviewer PROPOSED scores: 5/5/4/4/2/2/2/2/2
5. Changes the reviewer actually made: fluency 4->5 (reviewer asked 5)
6. AI raw criterion total before /500 mapping: 28 / 39 (expert 28); Claude 27 -> after reviewer 28 -> final 28
7. /500 through the production mapping: 360 (through a map fitted on the expert marks, leave-one-out: 380 B)
8. Mapping version: `speaking-map.v0-heuristic`
9. Audio judgement, the card: AUDIO (gpt-audio-1.5; confidence high; 25 clips, 169 s of audio for 194 s of speech = 87%, 23/23 turns with a clip; quality good; audio judge Intelligibility 5/6; 110 words/min; 1 long pauses; 4 hesitations; 2 fillers; 1 restarts)
10. (single card: no second card)
11. Intelligibility audio-based: YES (audio judge)
12. Grader version and model: `speaking.score.v6|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5` · writing-claude-sub/claude-opus-5-5 · reviewer gpt-6.1-sol via writing-codex-sub-3 [ran]
13. Repeatability: see "Repeatability" below (this is repeat 2 of 3).
14. One cue under several criteria (Claude's own grade): Resources of grammar and expression (4/6) + Understanding and incorporating the patient's perspective (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks | Resources of grammar and expression (4/6) + Providing structure (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks
    After the review: Fluency (5/6) + Understanding and incorporating the patient's perspective (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks | Fluency (5/6) + Providing structure (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks | Resources of grammar and expression (4/6) + Understanding and incorporating the patient's perspective (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks | Resources of grammar and expression (4/6) + Providing structure (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks

### spgc_c8c51226b6a04a43a5b07e89fe89e4ed, repeat 3

1. Expert vs final AI nine criteria: expert 5/4/4/4/3/2/2/2/2 | AI 5/5/4/4/2/2/3/2/2
2. Overall /500: expert 380 (B) | AI as reported 370 (B), error -10
3. Claude PRIMARY scores before the reviewer: 5/4/4/4/2/2/3/2/2
4. Reviewer PROPOSED scores: 5/5/4/4/2/2/3/2/2
5. Changes the reviewer actually made: fluency 4->5 (reviewer asked 5)
6. AI raw criterion total before /500 mapping: 29 / 39 (expert 28); Claude 28 -> after reviewer 29 -> final 29
7. /500 through the production mapping: 370 (through a map fitted on the expert marks, leave-one-out: 390 B)
8. Mapping version: `speaking-map.v0-heuristic`
9. Audio judgement, the card: AUDIO (gpt-audio-1.5; confidence high; 25 clips, 169 s of audio for 194 s of speech = 87%, 23/23 turns with a clip; quality good; audio judge Intelligibility 5/6; 110 words/min; 1 long pauses; 4 hesitations; 2 fillers; 1 restarts)
10. (single card: no second card)
11. Intelligibility audio-based: YES (audio judge)
12. Grader version and model: `speaking.score.v6|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5` · writing-claude-sub/claude-opus-5-5 · reviewer gpt-6.1-sol via writing-codex-sub-3 [ran]
13. Repeatability: see "Repeatability" below (this is repeat 3 of 3).
14. One cue under several criteria (Claude's own grade): Fluency (4/6) + Understanding and incorporating the patient's perspective (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks | Appropriateness of language (4/6) + Resources of grammar and expression (4/6): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks | Resources of grammar and expression (4/6) + Understanding and incorporating the patient's perspective (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks
    After the review: Fluency (5/6) + Understanding and incorporating the patient's perspective (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks | Fluency (5/6) + Information giving (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks | Appropriateness of language (4/6) + Resources of grammar and expression (4/6): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks | Resources of grammar and expression (4/6) + Understanding and incorporating the patient's perspective (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks

## Repeatability

Pooled: criterion-repeat 96% [88-99], score within 20 100% [61-100] (mean absolute delta 3.333), grade stable 100% [61-100], pass stable 100% [61-100].

| Performance | Repeat | Raw | /500 (production map) | Grade | Criteria |
| --- | --- | --- | --- | --- | --- |
| spgc_2aa4ed95f95947f7914f09ca14bab80a | 1 | 29 | 370 | B | 5/5/4/4/3/2/2/2/2 |
| spgc_2aa4ed95f95947f7914f09ca14bab80a | 2 | 29 | 370 | B | 5/5/4/4/3/2/2/2/2 |
| spgc_2aa4ed95f95947f7914f09ca14bab80a | 3 | 29 | 370 | B | 5/5/4/4/3/2/2/2/2 |
| spgc_c8c51226b6a04a43a5b07e89fe89e4ed | 1 | 28 | 360 | B | 5/5/4/4/2/2/2/2/2 |
| spgc_c8c51226b6a04a43a5b07e89fe89e4ed | 2 | 28 | 360 | B | 5/5/4/4/2/2/2/2/2 |
| spgc_c8c51226b6a04a43a5b07e89fe89e4ed | 3 | 29 | 370 | B | 5/5/4/4/2/2/3/2/2 |

## Summary

```
RUN spgr_dd67023f2f0b45179943701714d2b801 grader=speaking.score.v6|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5 scope=card pilot=true performances=2 grades=6 repeats=3
VERDICT: PILOT — cannot pass by design. An informational comparison on a small real sample: not statistical validation, and the Speaking score stays Provisional.
  · fluency: mean error 1 is above 0.75
  · fluency: bias 1 is outside ±0.5
  · relationshipBuilding: mean error 1 is above 0.5
  · relationshipBuilding: exact agreement only 0 % (needs 60 %)
  · OWNER PILOT: an informational comparison on a small real sample — not statistical validation. The Speaking score stays 'Provisional'; the notes above are where the grader stood against the thresholds the approved full validation will apply (owner, 5 Oct 2026, unchanged).
criterion            n   mean-err  bias   exact           within-1
intelligibility        6        0      0   100% [61-100]   100% [61-100]
fluency                6        1      1   0% [0-39]       100% [61-100]
appropriateness        6        0      0   100% [61-100]   100% [61-100]
grammarExpression      6        0      0   100% [61-100]   100% [61-100]
relationshipBuilding   6        1      0   0% [0-39]       100% [61-100]
patientPerspective     6        0      0   100% [61-100]   100% [61-100]
structure              6    0.167  0.167   83% [44-97]     100% [61-100]
informationGathering   6        0      0   100% [61-100]   100% [61-100]
informationGiving      6        0      0   100% [61-100]   100% [61-100]
intelligibility from audio: n=6 mean-err=0 bias=0
raw total: mean-err=1.167 bias=1.167
score today (v0 map): mean-err=8.333 bias=-8.333 within40=100% [61-100]
score with a fitted map (leave-one-out): mean-err=11.667 bias=11.667 within40=100% [61-100]
v0 map on the expert's own criteria: mean-err=20 bias=-20
grade: exact=100% [61-100] within-1=100% [61-100]; pass/fail agreement=100% [61-100] false-pass=0% [0-100] false-fail=0% [0-39]
repeatability: criterion-repeat=96% [88-99] score-within-20=100% [61-100] grade-stable=100% [61-100] pass-stable=100% [61-100]
fitted map raw 0..39: 0,10,30,40,50,70,80,100,110,120,140,150,160,180,190,210,220,230,250,260,270,290,300,320,330,340,360,370,380,390,400,410,420,430,450,460,470,480,490,500
grades per exact grader version + model (the label is earned per exact version):
  6 x speaking.score.v6|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5 · writing-claude-sub/claude-opus-5-5
```
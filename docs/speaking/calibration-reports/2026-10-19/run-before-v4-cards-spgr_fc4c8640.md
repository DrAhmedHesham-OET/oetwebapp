# Speaking grader calibration: run spgr_fc4c864060164baab944841cbb49b460

Scope: single cards. Grader: speaking.score.v4|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5. Performances 2, grades 6, repeats 3.
**OWNER PILOT — informational comparison; not statistical validation; the Speaking score stays Provisional. This run cannot pass by design.**

· fluency: mean error 1 is above 0.75
· fluency: bias -1 is outside ±0.5
· relationshipBuilding: bias -0.5 is outside ±0.35
· relationshipBuilding: exact agreement only 50 % (needs 60 %)
· patientPerspective: bias -0.5 is outside ±0.35
· patientPerspective: exact agreement only 50 % (needs 60 %)
· informationGathering: mean error 0.667 is above 0.5
· informationGathering: bias -0.667 is outside ±0.35
· informationGathering: exact agreement only 33 % (needs 60 %)
· score: bias -30 is outside ±15 points
· grade: exact agreement only 67 % (needs 70 %)
· pass/fail agreement only 67 % (needs 85 %)
· repeatability: score within 20 points only 83 % (needs 90 %)
· repeatability: pass/fail flips 33 % of the time (allowed 5 %)
· OWNER PILOT: an informational comparison on a small real sample — not statistical validation. The Speaking score stays 'Provisional'; the notes above are where the grader stood against the thresholds the approved full validation will apply (owner, 5 Oct 2026, unchanged).

## Expert vs grader, per performance

| Performance | Audio | Expert (inte/flue/appr/gram/rela/pati/stru/info/info) | Expert raw | Expert /500 | Grade | Repeat | Grader criteria | Grader raw | Grader /500 (leave-one-out) | Grade | Error | Intelligibility from | Pass? |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| spgc_47ebb411258741aab7a0792e5f86163f | yes | 5/5/4/4/3/3/2/3/2 | 31 | 400 | B | 1 | 5/4/4/4/2/2/2/2/2 | 27 | 370 | B | -30 | audio | same (pass vs pass) |
| spgc_47ebb411258741aab7a0792e5f86163f | yes | 5/5/4/4/3/3/2/3/2 | 31 | 400 | B | 2 | 5/4/4/4/2/2/2/2/2 | 27 | 370 | B | -30 | audio | same (pass vs pass) |
| spgc_47ebb411258741aab7a0792e5f86163f | yes | 5/5/4/4/3/3/2/3/2 | 31 | 400 | B | 3 | 5/4/5/4/2/2/2/2/2 | 28 | 380 | B | -20 | audio | same (pass vs pass) |
| spgc_db1d8c34206b42ef81d01def5602838c | yes | 5/5/4/4/2/1/2/2/2 | 27 | 370 | B | 1 | 5/4/5/4/2/1/2/2/2 | 27 | 350 | B | -20 | audio | same (pass vs pass) |
| spgc_db1d8c34206b42ef81d01def5602838c | yes | 5/5/4/4/2/1/2/2/2 | 27 | 370 | B | 2 | 5/4/4/4/2/1/2/2/2 | 26 | 340 | C+ | -30 | audio | DIFFERENT (pass vs fail) |
| spgc_db1d8c34206b42ef81d01def5602838c | yes | 5/5/4/4/2/1/2/2/2 | 27 | 370 | B | 3 | 5/4/4/4/2/1/2/1/2 | 25 | 320 | C+ | -50 | audio | DIFFERENT (pass vs fail) |

## Grade confusion (rows: expert grade A,B,C+,C,D,E; columns: grader grade)

```
0	0	0	0	0	0
0	4	2	0	0	0
0	0	0	0	0	0
0	0	0	0	0	0
0	0	0	0	0	0
0	0	0	0	0	0
```

## Where the difference comes from

Raw criterion totals out of 39, mean over repeats. **Claude** = the primary grade before the secondary reviewer. **Reviewer change** = net raw points the reviewer moved. **Audio change** = the change when the audio judge replaced Intelligibility. **Mapping error** = the production map applied to the EXPERT's own raw total, minus the expert's /500 (what the map costs even with a perfect grader).

| Performance | Expert raw | Claude | Reviewer change | Audio change | Final | Final minus expert | Expert /500 | Map on expert raw | Mapping error | AI /500 (mean) | AI minus expert |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| spgc_47ebb411258741aab7a0792e5f86163f | 31 | 27.3 | 0 | 0 | 27.3 | -3.7 | 400 | 400 | 0 | 353.3 | -46.7 |
| spgc_db1d8c34206b42ef81d01def5602838c | 27 | 25.7 | +0.3 | 0 | 26 | -1 | 370 | 350 | -20 | 333.3 | -36.7 |

### spgc_47ebb411258741aab7a0792e5f86163f: per criterion (mean over 3 repeat(s))

| Criterion | Expert | Claude | After reviewer | Final AI | Final minus expert | Final range over repeats |
| --- | --- | --- | --- | --- | --- | --- |
| Intelligibility /6 | 5 | 5 | 5 | 5 | 0 | 5-5 |
| Fluency /6 | 5 | 4 | 4 | 4 | -1 | 4-4 |
| Appropriateness of language /6 | 4 | 4.3 | 4.3 | 4.3 | +0.3 | 4-5 |
| Resources of grammar and expression /6 | 4 | 4 | 4 | 4 | 0 | 4-4 |
| Relationship building /3 | 3 | 2 | 2 | 2 | -1 | 2-2 |
| Understanding and incorporating the patient's perspective /3 | 3 | 2 | 2 | 2 | -1 | 2-2 |
| Providing structure /3 | 2 | 2 | 2 | 2 | 0 | 2-2 |
| Information gathering /3 | 3 | 2 | 2 | 2 | -1 | 2-2 |
| Information giving /3 | 2 | 2 | 2 | 2 | 0 | 2-2 |

### spgc_db1d8c34206b42ef81d01def5602838c: per criterion (mean over 3 repeat(s))

| Criterion | Expert | Claude | After reviewer | Final AI | Final minus expert | Final range over repeats |
| --- | --- | --- | --- | --- | --- | --- |
| Intelligibility /6 | 5 | 5 | 5 | 5 | 0 | 5-5 |
| Fluency /6 | 5 | 4 | 4 | 4 | -1 | 4-4 |
| Appropriateness of language /6 | 4 | 4.3 | 4.3 | 4.3 | +0.3 | 4-5 |
| Resources of grammar and expression /6 | 4 | 4 | 4 | 4 | 0 | 4-4 |
| Relationship building /3 | 2 | 2 | 2 | 2 | 0 | 2-2 |
| Understanding and incorporating the patient's perspective /3 | 1 | 1 | 1 | 1 | 0 | 1-1 |
| Providing structure /3 | 2 | 2 | 2 | 2 | 0 | 2-2 |
| Information gathering /3 | 2 | 1.3 | 1.7 | 1.7 | -0.3 | 1-2 |
| Information giving /3 | 2 | 2 | 2 | 2 | 0 | 2-2 |

## Per-grade diagnostic (the owner's 14 items)

Production raw-to-/500 mapping: `speaking-map.v0-heuristic` (a provisional heuristic, not an official OET conversion). Criterion order: inte/flue/appr/gram/rela/pati/stru/info/info.

### spgc_47ebb411258741aab7a0792e5f86163f, repeat 1

1. Expert vs final AI nine criteria: expert 5/5/4/4/3/3/2/3/2 | AI 5/4/4/4/2/2/2/2/2
2. Overall /500: expert 400 (B) | AI as reported 350 (B), error -50
3. Claude PRIMARY scores before the reviewer: 5/4/4/4/2/2/2/2/2
4. Reviewer PROPOSED scores: 5/4/4/4/2/2/2/2/2
5. Changes the reviewer actually made: none
6. AI raw criterion total before /500 mapping: 27 / 39 (expert 31); Claude 27 -> after reviewer 27 -> final 27
7. /500 through the production mapping: 350 (through a map fitted on the expert marks, leave-one-out: 370 B)
8. Mapping version: `speaking-map.v0-heuristic`
9. Audio judgement, the card: AUDIO (gpt-audio-1.5; confidence high; 22 clips, 168 s of audio for 183 s of speech = 92%, 18/18 turns with a clip; quality good; audio judge Intelligibility 5/6; 120 words/min; 1 long pauses; 3 hesitations; 2 fillers; 1 restarts)
10. (single card: no second card)
11. Intelligibility audio-based: YES (audio judge)
12. Grader version and model: `speaking.score.v4|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5` · anthropic/claude-opus-5-5 · reviewer claude-opus-5-5 via anthropic (codex_unavailable) [unchanged]
13. Repeatability: see "Repeatability" below (this is repeat 1 of 3).
14. One cue under several criteria (Claude's own grade): Resources of grammar and expression (4/6) + Information gathering (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks | Resources of grammar and expression (4/6) + Information giving (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks
    After the review: Resources of grammar and expression (4/6) + Information gathering (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks | Resources of grammar and expression (4/6) + Information giving (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks

### spgc_47ebb411258741aab7a0792e5f86163f, repeat 2

1. Expert vs final AI nine criteria: expert 5/5/4/4/3/3/2/3/2 | AI 5/4/4/4/2/2/2/2/2
2. Overall /500: expert 400 (B) | AI as reported 350 (B), error -50
3. Claude PRIMARY scores before the reviewer: 5/4/4/4/2/2/2/2/2
4. Reviewer PROPOSED scores: 5/4/4/4/2/2/2/2/2
5. Changes the reviewer actually made: none
6. AI raw criterion total before /500 mapping: 27 / 39 (expert 31); Claude 27 -> after reviewer 27 -> final 27
7. /500 through the production mapping: 350 (through a map fitted on the expert marks, leave-one-out: 370 B)
8. Mapping version: `speaking-map.v0-heuristic`
9. Audio judgement, the card: AUDIO (gpt-audio-1.5; confidence high; 22 clips, 168 s of audio for 183 s of speech = 92%, 18/18 turns with a clip; quality good; audio judge Intelligibility 5/6; 120 words/min; 1 long pauses; 3 hesitations; 2 fillers; 1 restarts)
10. (single card: no second card)
11. Intelligibility audio-based: YES (audio judge)
12. Grader version and model: `speaking.score.v4|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5` · anthropic/claude-opus-5-5 · reviewer claude-opus-5-5 via anthropic (codex_unavailable) [unchanged]
13. Repeatability: see "Repeatability" below (this is repeat 2 of 3).
14. One cue under several criteria (Claude's own grade): Intelligibility (5/6) + Providing structure (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks | Fluency (4/6) + Understanding and incorporating the patient's perspective (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks | Resources of grammar and expression (4/6) + Information gathering (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks
    After the review: Intelligibility (5/6) + Providing structure (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks | Fluency (4/6) + Understanding and incorporating the patient's perspective (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks | Resources of grammar and expression (4/6) + Information gathering (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks

### spgc_47ebb411258741aab7a0792e5f86163f, repeat 3

1. Expert vs final AI nine criteria: expert 5/5/4/4/3/3/2/3/2 | AI 5/4/5/4/2/2/2/2/2
2. Overall /500: expert 400 (B) | AI as reported 360 (B), error -40
3. Claude PRIMARY scores before the reviewer: 5/4/5/4/2/2/2/2/2
4. Reviewer PROPOSED scores: 5/4/5/4/2/2/2/2/2
5. Changes the reviewer actually made: none
6. AI raw criterion total before /500 mapping: 28 / 39 (expert 31); Claude 28 -> after reviewer 28 -> final 28
7. /500 through the production mapping: 360 (through a map fitted on the expert marks, leave-one-out: 380 B)
8. Mapping version: `speaking-map.v0-heuristic`
9. Audio judgement, the card: AUDIO (gpt-audio-1.5; confidence high; 22 clips, 168 s of audio for 183 s of speech = 92%, 18/18 turns with a clip; quality good; audio judge Intelligibility 5/6; 120 words/min; 1 long pauses; 3 hesitations; 2 fillers; 1 restarts)
10. (single card: no second card)
11. Intelligibility audio-based: YES (audio judge)
12. Grader version and model: `speaking.score.v4|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5` · anthropic/claude-opus-5-5 · reviewer claude-opus-5-5 via anthropic (codex_unavailable) [unchanged]
13. Repeatability: see "Repeatability" below (this is repeat 3 of 3).
14. One cue under several criteria (Claude's own grade): Fluency (4/6) + Providing structure (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks | Resources of grammar and expression (4/6) + Information gathering (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks | Resources of grammar and expression (4/6) + Information giving (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks
    After the review: Fluency (4/6) + Providing structure (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks | Resources of grammar and expression (4/6) + Information gathering (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks | Resources of grammar and expression (4/6) + Information giving (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks

### spgc_db1d8c34206b42ef81d01def5602838c, repeat 1

1. Expert vs final AI nine criteria: expert 5/5/4/4/2/1/2/2/2 | AI 5/4/5/4/2/1/2/2/2
2. Overall /500: expert 370 (B) | AI as reported 350 (B), error -20
3. Claude PRIMARY scores before the reviewer: 5/4/5/4/2/1/2/1/2
4. Reviewer PROPOSED scores: 5/4/5/4/2/1/2/2/2
5. Changes the reviewer actually made: informationGathering 1->2 (reviewer asked 2)
6. AI raw criterion total before /500 mapping: 27 / 39 (expert 27); Claude 26 -> after reviewer 27 -> final 27
7. /500 through the production mapping: 350 (through a map fitted on the expert marks, leave-one-out: 350 B)
8. Mapping version: `speaking-map.v0-heuristic`
9. Audio judgement, the card: AUDIO (gpt-audio-1.5; confidence high; 19 clips, 203 s of audio for 191 s of speech = 107%, 16/16 turns with a clip; quality good; audio judge Intelligibility 5/6; 95 words/min; 1 long pauses; 3 hesitations; 0 fillers; 2 restarts)
10. (single card: no second card)
11. Intelligibility audio-based: YES (audio judge)
12. Grader version and model: `speaking.score.v4|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5` · anthropic/claude-opus-5-5 · reviewer claude-opus-5-5 via anthropic (codex_unavailable) [ran]
13. Repeatability: see "Repeatability" below (this is repeat 1 of 3).
14. One cue under several criteria (Claude's own grade): no two criteria cite the same moment of the transcript
    After the review: no two criteria cite the same moment of the transcript

### spgc_db1d8c34206b42ef81d01def5602838c, repeat 2

1. Expert vs final AI nine criteria: expert 5/5/4/4/2/1/2/2/2 | AI 5/4/4/4/2/1/2/2/2
2. Overall /500: expert 370 (B) | AI as reported 330 (C+), error -40
3. Claude PRIMARY scores before the reviewer: 5/4/4/4/2/1/2/2/2
4. Reviewer PROPOSED scores: 5/4/4/4/2/1/2/2/2
5. Changes the reviewer actually made: none
6. AI raw criterion total before /500 mapping: 26 / 39 (expert 27); Claude 26 -> after reviewer 26 -> final 26
7. /500 through the production mapping: 330 (through a map fitted on the expert marks, leave-one-out: 340 C+)
8. Mapping version: `speaking-map.v0-heuristic`
9. Audio judgement, the card: AUDIO (gpt-audio-1.5; confidence high; 19 clips, 203 s of audio for 191 s of speech = 107%, 16/16 turns with a clip; quality good; audio judge Intelligibility 5/6; 60 words/min; 1 long pauses; 2 hesitations; 0 fillers; 1 restarts)
10. (single card: no second card)
11. Intelligibility audio-based: YES (audio judge)
12. Grader version and model: `speaking.score.v4|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5` · anthropic/claude-opus-5-5 · reviewer claude-opus-5-5 via anthropic (codex_unavailable) [unchanged]
13. Repeatability: see "Repeatability" below (this is repeat 2 of 3).
14. One cue under several criteria (Claude's own grade): Appropriateness of language (4/6) + Resources of grammar and expression (4/6): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks
    After the review: Appropriateness of language (4/6) + Resources of grammar and expression (4/6): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks

### spgc_db1d8c34206b42ef81d01def5602838c, repeat 3

1. Expert vs final AI nine criteria: expert 5/5/4/4/2/1/2/2/2 | AI 5/4/4/4/2/1/2/1/2
2. Overall /500: expert 370 (B) | AI as reported 320 (C+), error -50
3. Claude PRIMARY scores before the reviewer: 5/4/4/4/2/1/2/1/2
4. Reviewer PROPOSED scores: 5/4/4/4/2/1/2/1/2
5. Changes the reviewer actually made: none
6. AI raw criterion total before /500 mapping: 25 / 39 (expert 27); Claude 25 -> after reviewer 25 -> final 25
7. /500 through the production mapping: 320 (through a map fitted on the expert marks, leave-one-out: 320 C+)
8. Mapping version: `speaking-map.v0-heuristic`
9. Audio judgement, the card: AUDIO (gpt-audio-1.5; confidence high; 19 clips, 203 s of audio for 191 s of speech = 107%, 16/16 turns with a clip; quality good; audio judge Intelligibility 5/6; 120 words/min; 1 long pauses; 3 hesitations; 0 fillers; 2 restarts)
10. (single card: no second card)
11. Intelligibility audio-based: YES (audio judge)
12. Grader version and model: `speaking.score.v4|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5` · anthropic/claude-opus-5-5 · reviewer claude-opus-5-5 via anthropic (codex_unavailable) [unchanged]
13. Repeatability: see "Repeatability" below (this is repeat 3 of 3).
14. One cue under several criteria (Claude's own grade): Fluency (4/6) + Appropriateness of language (4/6): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks | Understanding and incorporating the patient's perspective (1/3) + Providing structure (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks
    After the review: Fluency (4/6) + Appropriateness of language (4/6): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks | Understanding and incorporating the patient's perspective (1/3) + Providing structure (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks

## Repeatability

Pooled: criterion-repeat 89% [78-95], score within 20 83% [44-97] (mean absolute delta 13.333), grade stable 67% [30-90], pass stable 67% [30-90].

| Performance | Repeat | Raw | /500 (production map) | Grade | Criteria |
| --- | --- | --- | --- | --- | --- |
| spgc_47ebb411258741aab7a0792e5f86163f | 1 | 27 | 350 | B | 5/4/4/4/2/2/2/2/2 |
| spgc_47ebb411258741aab7a0792e5f86163f | 2 | 27 | 350 | B | 5/4/4/4/2/2/2/2/2 |
| spgc_47ebb411258741aab7a0792e5f86163f | 3 | 28 | 360 | B | 5/4/5/4/2/2/2/2/2 |
| spgc_db1d8c34206b42ef81d01def5602838c | 1 | 27 | 350 | B | 5/4/5/4/2/1/2/2/2 |
| spgc_db1d8c34206b42ef81d01def5602838c | 2 | 26 | 330 | C+ | 5/4/4/4/2/1/2/2/2 |
| spgc_db1d8c34206b42ef81d01def5602838c | 3 | 25 | 320 | C+ | 5/4/4/4/2/1/2/1/2 |

## Summary

```
RUN spgr_fc4c864060164baab944841cbb49b460 grader=speaking.score.v4|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5 scope=card pilot=true performances=2 grades=6 repeats=3
VERDICT: PILOT — cannot pass by design. An informational comparison on a small real sample: not statistical validation, and the Speaking score stays Provisional.
  · fluency: mean error 1 is above 0.75
  · fluency: bias -1 is outside ±0.5
  · relationshipBuilding: bias -0.5 is outside ±0.35
  · relationshipBuilding: exact agreement only 50 % (needs 60 %)
  · patientPerspective: bias -0.5 is outside ±0.35
  · patientPerspective: exact agreement only 50 % (needs 60 %)
  · informationGathering: mean error 0.667 is above 0.5
  · informationGathering: bias -0.667 is outside ±0.35
  · informationGathering: exact agreement only 33 % (needs 60 %)
  · score: bias -30 is outside ±15 points
  · grade: exact agreement only 67 % (needs 70 %)
  · pass/fail agreement only 67 % (needs 85 %)
  · repeatability: score within 20 points only 83 % (needs 90 %)
  · repeatability: pass/fail flips 33 % of the time (allowed 5 %)
  · OWNER PILOT: an informational comparison on a small real sample — not statistical validation. The Speaking score stays 'Provisional'; the notes above are where the grader stood against the thresholds the approved full validation will apply (owner, 5 Oct 2026, unchanged).
criterion            n   mean-err  bias   exact           within-1
intelligibility        6        0      0   100% [61-100]   100% [61-100]
fluency                6        1     -1   0% [0-39]       100% [61-100]
appropriateness        6    0.333  0.333   67% [30-90]     100% [61-100]
grammarExpression      6        0      0   100% [61-100]   100% [61-100]
relationshipBuilding   6      0.5   -0.5   50% [19-81]     100% [61-100]
patientPerspective     6      0.5   -0.5   50% [19-81]     100% [61-100]
structure              6        0      0   100% [61-100]   100% [61-100]
informationGathering   6    0.667 -0.667   33% [10-70]     100% [61-100]
informationGiving      6        0      0   100% [61-100]   100% [61-100]
intelligibility from audio: n=6 mean-err=0 bias=0
raw total: mean-err=2.333 bias=-2.333
score today (v0 map): mean-err=41.667 bias=-41.667 within40=50% [19-81]
score with a fitted map (leave-one-out): mean-err=30 bias=-30 within40=83% [44-97]
v0 map on the expert's own criteria: mean-err=10 bias=-10
grade: exact=67% [30-90] within-1=100% [61-100]; pass/fail agreement=67% [30-90] false-pass=0% [0-100] false-fail=33% [10-70]
repeatability: criterion-repeat=89% [78-95] score-within-20=83% [44-97] grade-stable=67% [30-90] pass-stable=67% [30-90]
fitted map raw 0..39: 0,10,30,40,50,70,80,100,110,120,140,150,160,180,190,210,220,230,250,260,270,290,300,320,330,340,360,370,380,390,390,400,410,430,440,450,460,480,490,500
grades per exact grader version + model (the label is earned per exact version):
  6 x speaking.score.v4|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5 · anthropic/claude-opus-5-5
```
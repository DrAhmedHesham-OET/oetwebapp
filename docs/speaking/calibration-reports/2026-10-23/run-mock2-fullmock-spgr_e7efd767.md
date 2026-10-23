# Speaking grader calibration: run spgr_e7efd767db0646a9a2d89285e4019ce6

Scope: Full Mock (combined grader). Grader: speaking.score.v6-combined|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5. Performances 1, grades 3, repeats 3.
**OWNER PILOT — informational comparison; not statistical validation; the Speaking score stays Provisional. This run cannot pass by design.**

· fluency: mean error 1 is above 0.75
· fluency: bias 1 is outside ±0.5
· OWNER PILOT: an informational comparison on a small real sample — not statistical validation. The Speaking score stays 'Provisional'; the notes above are where the grader stood against the thresholds the approved full validation will apply (owner, 5 Oct 2026, unchanged).

## Expert vs grader, per performance

| Performance | Audio | Expert (inte/flue/appr/gram/rela/pati/stru/info/info) | Expert raw | Expert /500 | Grade | Repeat | Grader criteria | Grader raw | Grader /500 (leave-one-out) | Grade | Error | Intelligibility from | Pass? |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| spgcm_08e8ae1724bc4ed3acf0795b4b956010 | yes | 5/4/4/4/3/2/2/2/2 | 28 | 380 | B | 1 | 5/5/4/4/3/2/2/2/2 | 29 | 370 | B | -10 | audio | same (pass vs pass) |
| spgcm_08e8ae1724bc4ed3acf0795b4b956010 | yes | 5/4/4/4/3/2/2/2/2 | 28 | 380 | B | 2 | 5/5/4/4/3/2/2/2/2 | 29 | 370 | B | -10 | audio | same (pass vs pass) |
| spgcm_08e8ae1724bc4ed3acf0795b4b956010 | yes | 5/4/4/4/3/2/2/2/2 | 28 | 380 | B | 3 | 5/5/4/4/3/2/2/2/2 | 29 | 370 | B | -10 | audio | same (pass vs pass) |

## Grade confusion (rows: expert grade A,B,C+,C,D,E; columns: grader grade)

```
0	0	0	0	0	0
0	3	0	0	0	0
0	0	0	0	0	0
0	0	0	0	0	0
0	0	0	0	0	0
0	0	0	0	0	0
```

## Where the difference comes from

Raw criterion totals out of 39, mean over repeats. **Claude** = the primary grade before the secondary reviewer. **Reviewer change** = net raw points the reviewer moved. **Audio change** = the change when the audio judge replaced Intelligibility. **Mapping error** = the production map applied to the EXPERT's own raw total, minus the expert's /500 (what the map costs even with a perfect grader).

| Performance | Expert raw | Claude | Reviewer change | Audio change | Final | Final minus expert | Expert /500 | Map on expert raw | Mapping error | AI /500 (mean) | AI minus expert |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| spgcm_08e8ae1724bc4ed3acf0795b4b956010 | 28 | 27.3 | +1.7 | 0 | 29 | +1 | 380 | 360 | -20 | 370 | -10 |

### spgcm_08e8ae1724bc4ed3acf0795b4b956010: per criterion (mean over 3 repeat(s))

| Criterion | Expert | Claude | After reviewer | Final AI | Final minus expert | Final range over repeats |
| --- | --- | --- | --- | --- | --- | --- |
| Intelligibility /6 | 5 | 5 | 5 | 5 | 0 | 5-5 |
| Fluency /6 | 4 | 4.3 | 5 | 5 | +1 | 5-5 |
| Appropriateness of language /6 | 4 | 4 | 4 | 4 | 0 | 4-4 |
| Resources of grammar and expression /6 | 4 | 4 | 4 | 4 | 0 | 4-4 |
| Relationship building /3 | 3 | 2 | 3 | 3 | 0 | 3-3 |
| Understanding and incorporating the patient's perspective /3 | 2 | 2 | 2 | 2 | 0 | 2-2 |
| Providing structure /3 | 2 | 2 | 2 | 2 | 0 | 2-2 |
| Information gathering /3 | 2 | 2 | 2 | 2 | 0 | 2-2 |
| Information giving /3 | 2 | 2 | 2 | 2 | 0 | 2-2 |

## Per-grade diagnostic (the owner's 14 items)

**Independent reviewer (Codex, GPT-6.1 Sol): reviewed 3 of 3 grades.**

Production raw-to-/500 mapping: `speaking-map.v0-heuristic` (a provisional heuristic, not an official OET conversion). Criterion order: inte/flue/appr/gram/rela/pati/stru/info/info.

### spgcm_08e8ae1724bc4ed3acf0795b4b956010, repeat 1

1. Expert vs final AI nine criteria: expert 5/4/4/4/3/2/2/2/2 | AI 5/5/4/4/3/2/2/2/2
2. Overall /500: expert 380 (B) | AI as reported 370 (B), error -10
3. Claude PRIMARY scores before the reviewer: 5/4/4/4/2/2/2/2/2
4. Reviewer PROPOSED scores: 5/5/4/4/3/2/2/2/2
5. Changes the reviewer actually made: fluency 4->5 (reviewer asked 5), relationshipBuilding 2->3 (reviewer asked 3)
6. AI raw criterion total before /500 mapping: 29 / 39 (expert 28); Claude 27 -> after reviewer 29 -> final 29
7. /500 through the production mapping: 370 (through a map fitted on the expert marks, leave-one-out: 370 B)
8. Mapping version: `speaking-map.v0-heuristic`
9. Audio judgement, Card A: AUDIO (gpt-audio-1.5; confidence high; 32 clips, 165 s of audio for 184 s of speech = 89%, 22/22 turns with a clip; quality good; audio judge Intelligibility 5/6; 115 words/min; 1 long pauses; 3 hesitations; 0 fillers; 2 restarts)
10. Audio judgement, Card B: AUDIO (gpt-audio-1.5; confidence high; 25 clips, 169 s of audio for 194 s of speech = 87%, 23/23 turns with a clip; quality good; audio judge Intelligibility 5/6; 110 words/min; 1 long pauses; 3 hesitations; 2 fillers; 1 restarts)
11. Intelligibility audio-based: YES (audio judge); combined: AUDIO (gpt-audio-1.5; confidence high; 57 clips, 333 s of audio for 378 s of speech = 88%, 45/45 turns with a clip; quality good; audio judge Intelligibility 5/6; 2 long pauses; 6 hesitations; 2 fillers; 3 restarts)
12. Grader version and model: `speaking.score.v6-combined|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5` · writing-claude-sub/claude-opus-5-5 · reviewer gpt-6.1-sol via writing-codex-sub-3 [ran]
13. Repeatability: see "Repeatability" below (this is repeat 1 of 3).
14. One cue under several criteria (Claude's own grade): Resources of grammar and expression (4/6) + Understanding and incorporating the patient's perspective (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks
    After the review: Resources of grammar and expression (4/6) + Understanding and incorporating the patient's perspective (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks

### spgcm_08e8ae1724bc4ed3acf0795b4b956010, repeat 2

1. Expert vs final AI nine criteria: expert 5/4/4/4/3/2/2/2/2 | AI 5/5/4/4/3/2/2/2/2
2. Overall /500: expert 380 (B) | AI as reported 370 (B), error -10
3. Claude PRIMARY scores before the reviewer: 5/4/4/4/2/2/2/2/2
4. Reviewer PROPOSED scores: 5/5/4/4/3/2/2/2/2
5. Changes the reviewer actually made: fluency 4->5 (reviewer asked 5), relationshipBuilding 2->3 (reviewer asked 3)
6. AI raw criterion total before /500 mapping: 29 / 39 (expert 28); Claude 27 -> after reviewer 29 -> final 29
7. /500 through the production mapping: 370 (through a map fitted on the expert marks, leave-one-out: 370 B)
8. Mapping version: `speaking-map.v0-heuristic`
9. Audio judgement, Card A: AUDIO (gpt-audio-1.5; confidence high; 32 clips, 165 s of audio for 184 s of speech = 89%, 22/22 turns with a clip; quality good; audio judge Intelligibility 5/6; 115 words/min; 1 long pauses; 3 hesitations; 2 fillers; 1 restarts)
10. Audio judgement, Card B: AUDIO (gpt-audio-1.5; confidence high; 25 clips, 169 s of audio for 194 s of speech = 87%, 23/23 turns with a clip; quality good; audio judge Intelligibility 5/6; 120 words/min; 0 long pauses; 3 hesitations; 0 fillers; 1 restarts)
11. Intelligibility audio-based: YES (audio judge); combined: AUDIO (gpt-audio-1.5; confidence high; 57 clips, 333 s of audio for 378 s of speech = 88%, 45/45 turns with a clip; quality good; audio judge Intelligibility 5/6; 1 long pauses; 6 hesitations; 2 fillers; 2 restarts)
12. Grader version and model: `speaking.score.v6-combined|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5` · writing-claude-sub/claude-opus-5-5 · reviewer gpt-6.1-sol via writing-codex-sub-3 [ran]
13. Repeatability: see "Repeatability" below (this is repeat 2 of 3).
14. One cue under several criteria (Claude's own grade): Fluency (4/6) + Understanding and incorporating the patient's perspective (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks | Resources of grammar and expression (4/6) + Understanding and incorporating the patient's perspective (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks
    After the review: Intelligibility (5/6) + Relationship building (3/3): 1 shared moment(s), 1 identical quote(s) | Fluency (5/6) + Information giving (2/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks | Resources of grammar and expression (4/6) + Understanding and incorporating the patient's perspective (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks

### spgcm_08e8ae1724bc4ed3acf0795b4b956010, repeat 3

1. Expert vs final AI nine criteria: expert 5/4/4/4/3/2/2/2/2 | AI 5/5/4/4/3/2/2/2/2
2. Overall /500: expert 380 (B) | AI as reported 370 (B), error -10
3. Claude PRIMARY scores before the reviewer: 5/5/4/4/2/2/2/2/2
4. Reviewer PROPOSED scores: 5/5/4/4/3/2/2/2/2
5. Changes the reviewer actually made: relationshipBuilding 2->3 (reviewer asked 3)
6. AI raw criterion total before /500 mapping: 29 / 39 (expert 28); Claude 28 -> after reviewer 29 -> final 29
7. /500 through the production mapping: 370 (through a map fitted on the expert marks, leave-one-out: 370 B)
8. Mapping version: `speaking-map.v0-heuristic`
9. Audio judgement, Card A: AUDIO (gpt-audio-1.5; confidence high; 32 clips, 165 s of audio for 184 s of speech = 89%, 22/22 turns with a clip; quality good; audio judge Intelligibility 5/6; 115 words/min; 1 long pauses; 3 hesitations; 2 fillers; 1 restarts)
10. Audio judgement, Card B: AUDIO (gpt-audio-1.5; confidence high; 25 clips, 169 s of audio for 194 s of speech = 87%, 23/23 turns with a clip; quality good; audio judge Intelligibility 5/6; 110 words/min; 1 long pauses; 4 hesitations; 2 fillers; 1 restarts)
11. Intelligibility audio-based: YES (audio judge); combined: AUDIO (gpt-audio-1.5; confidence high; 57 clips, 333 s of audio for 378 s of speech = 88%, 45/45 turns with a clip; quality good; audio judge Intelligibility 5/6; 2 long pauses; 7 hesitations; 4 fillers; 2 restarts)
12. Grader version and model: `speaking.score.v6-combined|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5` · writing-claude-sub/claude-opus-5-5 · reviewer gpt-6.1-sol via writing-codex-sub-3 [ran]
13. Repeatability: see "Repeatability" below (this is repeat 3 of 3).
14. One cue under several criteria (Claude's own grade): no two criteria cite the same moment of the transcript
    After the review: no two criteria cite the same moment of the transcript

## Repeatability

Pooled: criterion-repeat 100% [88-100], score within 20 100% [44-100] (mean absolute delta 0), grade stable 100% [44-100], pass stable 100% [44-100].

| Performance | Repeat | Raw | /500 (production map) | Grade | Criteria |
| --- | --- | --- | --- | --- | --- |
| spgcm_08e8ae1724bc4ed3acf0795b4b956010 | 1 | 29 | 370 | B | 5/5/4/4/3/2/2/2/2 |
| spgcm_08e8ae1724bc4ed3acf0795b4b956010 | 2 | 29 | 370 | B | 5/5/4/4/3/2/2/2/2 |
| spgcm_08e8ae1724bc4ed3acf0795b4b956010 | 3 | 29 | 370 | B | 5/5/4/4/3/2/2/2/2 |

## Summary

```
RUN spgr_e7efd767db0646a9a2d89285e4019ce6 grader=speaking.score.v6-combined|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5 scope=mock pilot=true performances=1 grades=3 repeats=3
VERDICT: PILOT — cannot pass by design. An informational comparison on a small real sample: not statistical validation, and the Speaking score stays Provisional.
  · fluency: mean error 1 is above 0.75
  · fluency: bias 1 is outside ±0.5
  · OWNER PILOT: an informational comparison on a small real sample — not statistical validation. The Speaking score stays 'Provisional'; the notes above are where the grader stood against the thresholds the approved full validation will apply (owner, 5 Oct 2026, unchanged).
criterion            n   mean-err  bias   exact           within-1
intelligibility        3        0      0   100% [44-100]   100% [44-100]
fluency                3        1      1   0% [0-56]       100% [44-100]
appropriateness        3        0      0   100% [44-100]   100% [44-100]
grammarExpression      3        0      0   100% [44-100]   100% [44-100]
relationshipBuilding   3        0      0   100% [44-100]   100% [44-100]
patientPerspective     3        0      0   100% [44-100]   100% [44-100]
structure              3        0      0   100% [44-100]   100% [44-100]
informationGathering   3        0      0   100% [44-100]   100% [44-100]
informationGiving      3        0      0   100% [44-100]   100% [44-100]
intelligibility from audio: n=3 mean-err=0 bias=0
raw total: mean-err=1 bias=1
score today (v0 map): mean-err=10 bias=-10 within40=100% [44-100]
score with a fitted map (leave-one-out): mean-err=10 bias=-10 within40=100% [44-100]
v0 map on the expert's own criteria: mean-err=20 bias=-20
grade: exact=100% [44-100] within-1=100% [44-100]; pass/fail agreement=100% [44-100] false-pass=0% [0-100] false-fail=0% [0-56]
repeatability: criterion-repeat=100% [88-100] score-within-20=100% [44-100] grade-stable=100% [44-100] pass-stable=100% [44-100]
fitted map raw 0..39: 0,10,30,40,50,70,80,100,110,120,140,150,160,180,190,200,220,230,240,260,270,290,300,310,330,340,350,370,380,390,400,410,420,430,450,460,470,480,490,500
grades per exact grader version + model (the label is earned per exact version):
  3 x speaking.score.v6-combined|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5 · writing-claude-sub/claude-opus-5-5
```
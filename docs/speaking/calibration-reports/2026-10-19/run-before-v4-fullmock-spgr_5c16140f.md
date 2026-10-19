# Speaking grader calibration: run spgr_5c16140f7aeb48a2a848cdbb0fbadeb9

Scope: Full Mock (combined grader). Grader: speaking.score.v4-combined|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5. Performances 1, grades 3, repeats 3.
**OWNER PILOT — informational comparison; not statistical validation; the Speaking score stays Provisional. This run cannot pass by design.**

· fluency: mean error 1 is above 0.75
· fluency: bias -1 is outside ±0.5
· relationshipBuilding: mean error 1 is above 0.5
· relationshipBuilding: bias -1 is outside ±0.35
· relationshipBuilding: exact agreement only 0 % (needs 60 %)
· patientPerspective: mean error 1 is above 0.5
· patientPerspective: bias -1 is outside ±0.35
· patientPerspective: exact agreement only 0 % (needs 60 %)
· informationGathering: mean error 1 is above 0.5
· informationGathering: bias -1 is outside ±0.35
· informationGathering: exact agreement only 0 % (needs 60 %)
· score: mean error 60 is above 30 points
· score: bias -60 is outside ±15 points
· score: within 40 points only 0 % (needs 80 %)
· grade: exact agreement only 0 % (needs 70 %)
· pass/fail agreement only 0 % (needs 85 %)
· OWNER PILOT: an informational comparison on a small real sample — not statistical validation. The Speaking score stays 'Provisional'; the notes above are where the grader stood against the thresholds the approved full validation will apply (owner, 5 Oct 2026, unchanged).

## Expert vs grader, per performance

| Performance | Audio | Expert (inte/flue/appr/gram/rela/pati/stru/info/info) | Expert raw | Expert /500 | Grade | Repeat | Grader criteria | Grader raw | Grader /500 (leave-one-out) | Grade | Error | Intelligibility from | Pass? |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| spgcm_dbf9f33331cf4e89b75347a09da20c6d | yes | 5/5/4/4/3/2/2/3/2 | 30 | 390 | B | 1 | 5/4/4/4/2/1/2/2/2 | 26 | 330 | C+ | -60 | audio | DIFFERENT (pass vs fail) |
| spgcm_dbf9f33331cf4e89b75347a09da20c6d | yes | 5/5/4/4/3/2/2/3/2 | 30 | 390 | B | 2 | 5/4/4/4/2/1/2/2/2 | 26 | 330 | C+ | -60 | audio | DIFFERENT (pass vs fail) |
| spgcm_dbf9f33331cf4e89b75347a09da20c6d | yes | 5/5/4/4/3/2/2/3/2 | 30 | 390 | B | 3 | 5/4/4/4/2/1/2/2/2 | 26 | 330 | C+ | -60 | audio | DIFFERENT (pass vs fail) |

## Grade confusion (rows: expert grade A,B,C+,C,D,E; columns: grader grade)

```
0	0	0	0	0	0
0	0	3	0	0	0
0	0	0	0	0	0
0	0	0	0	0	0
0	0	0	0	0	0
0	0	0	0	0	0
```

## Where the difference comes from

Raw criterion totals out of 39, mean over repeats. **Claude** = the primary grade before the secondary reviewer. **Reviewer change** = net raw points the reviewer moved. **Audio change** = the change when the audio judge replaced Intelligibility. **Mapping error** = the production map applied to the EXPERT's own raw total, minus the expert's /500 (what the map costs even with a perfect grader).

| Performance | Expert raw | Claude | Reviewer change | Audio change | Final | Final minus expert | Expert /500 | Map on expert raw | Mapping error | AI /500 (mean) | AI minus expert |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| spgcm_dbf9f33331cf4e89b75347a09da20c6d | 30 | 26 | 0 | 0 | 26 | -4 | 390 | 390 | 0 | 330 | -60 |

### spgcm_dbf9f33331cf4e89b75347a09da20c6d: per criterion (mean over 3 repeat(s))

| Criterion | Expert | Claude | After reviewer | Final AI | Final minus expert | Final range over repeats |
| --- | --- | --- | --- | --- | --- | --- |
| Intelligibility /6 | 5 | 5 | 5 | 5 | 0 | 5-5 |
| Fluency /6 | 5 | 4 | 4 | 4 | -1 | 4-4 |
| Appropriateness of language /6 | 4 | 4 | 4 | 4 | 0 | 4-4 |
| Resources of grammar and expression /6 | 4 | 4 | 4 | 4 | 0 | 4-4 |
| Relationship building /3 | 3 | 2 | 2 | 2 | -1 | 2-2 |
| Understanding and incorporating the patient's perspective /3 | 2 | 1 | 1 | 1 | -1 | 1-1 |
| Providing structure /3 | 2 | 2 | 2 | 2 | 0 | 2-2 |
| Information gathering /3 | 3 | 2 | 2 | 2 | -1 | 2-2 |
| Information giving /3 | 2 | 2 | 2 | 2 | 0 | 2-2 |

## Per-grade diagnostic (the owner's 14 items)

Production raw-to-/500 mapping: `speaking-map.v0-heuristic` (a provisional heuristic, not an official OET conversion). Criterion order: inte/flue/appr/gram/rela/pati/stru/info/info.

### spgcm_dbf9f33331cf4e89b75347a09da20c6d, repeat 1

1. Expert vs final AI nine criteria: expert 5/5/4/4/3/2/2/3/2 | AI 5/4/4/4/2/1/2/2/2
2. Overall /500: expert 390 (B) | AI as reported 330 (C+), error -60
3. Claude PRIMARY scores before the reviewer: 5/4/4/4/2/1/2/2/2
4. Reviewer PROPOSED scores: 5/4/4/4/2/1/2/2/2
5. Changes the reviewer actually made: none
6. AI raw criterion total before /500 mapping: 26 / 39 (expert 30); Claude 26 -> after reviewer 26 -> final 26
7. /500 through the production mapping: 330 (through a map fitted on the expert marks, leave-one-out: 330 C+)
8. Mapping version: `speaking-map.v0-heuristic`
9. Audio judgement, Card A: AUDIO (gpt-audio-1.5; confidence high; 19 clips, 203 s of audio for 191 s of speech = 107%, 16/16 turns with a clip; quality good; audio judge Intelligibility 5/6; 60 words/min; 1 long pauses; 3 hesitations; 0 fillers; 2 restarts)
10. Audio judgement, Card B: AUDIO (gpt-audio-1.5; confidence high; 22 clips, 168 s of audio for 183 s of speech = 92%, 18/18 turns with a clip; quality good; audio judge Intelligibility 5/6; 120 words/min; 1 long pauses; 2 hesitations; 1 fillers; 1 restarts)
11. Intelligibility audio-based: YES (audio judge); combined: AUDIO (gpt-audio-1.5; confidence high; 41 clips, 371 s of audio for 373 s of speech = 99%, 34/34 turns with a clip; quality good; audio judge Intelligibility 5/6)
12. Grader version and model: `speaking.score.v4-combined|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5` · anthropic/claude-opus-5-5 · reviewer claude-opus-5-5 via anthropic (codex_unavailable) [unchanged]
13. Repeatability: see "Repeatability" below (this is repeat 1 of 3).
14. One cue under several criteria (Claude's own grade): no two criteria cite the same moment of the transcript
    After the review: no two criteria cite the same moment of the transcript

### spgcm_dbf9f33331cf4e89b75347a09da20c6d, repeat 2

1. Expert vs final AI nine criteria: expert 5/5/4/4/3/2/2/3/2 | AI 5/4/4/4/2/1/2/2/2
2. Overall /500: expert 390 (B) | AI as reported 330 (C+), error -60
3. Claude PRIMARY scores before the reviewer: 5/4/4/4/2/1/2/2/2
4. Reviewer PROPOSED scores: 5/4/4/4/2/1/2/2/2
5. Changes the reviewer actually made: none
6. AI raw criterion total before /500 mapping: 26 / 39 (expert 30); Claude 26 -> after reviewer 26 -> final 26
7. /500 through the production mapping: 330 (through a map fitted on the expert marks, leave-one-out: 330 C+)
8. Mapping version: `speaking-map.v0-heuristic`
9. Audio judgement, Card A: AUDIO (gpt-audio-1.5; confidence high; 19 clips, 203 s of audio for 191 s of speech = 107%, 16/16 turns with a clip; quality good; audio judge Intelligibility 5/6; 95 words/min; 1 long pauses; 2 hesitations; 0 fillers; 1 restarts)
10. Audio judgement, Card B: AUDIO (gpt-audio-1.5; confidence high; 22 clips, 168 s of audio for 183 s of speech = 92%, 18/18 turns with a clip; quality good; audio judge Intelligibility 5/6; 120 words/min; 1 long pauses; 3 hesitations; 2 fillers; 1 restarts)
11. Intelligibility audio-based: YES (audio judge); combined: AUDIO (gpt-audio-1.5; confidence high; 41 clips, 371 s of audio for 373 s of speech = 99%, 34/34 turns with a clip; quality good; audio judge Intelligibility 5/6)
12. Grader version and model: `speaking.score.v4-combined|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5` · anthropic/claude-opus-5-5 · reviewer claude-opus-5-5 via anthropic (codex_unavailable) [unchanged]
13. Repeatability: see "Repeatability" below (this is repeat 2 of 3).
14. One cue under several criteria (Claude's own grade): Fluency (4/6) + Relationship building (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks
    After the review: Fluency (4/6) + Relationship building (2/3): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks

### spgcm_dbf9f33331cf4e89b75347a09da20c6d, repeat 3

1. Expert vs final AI nine criteria: expert 5/5/4/4/3/2/2/3/2 | AI 5/4/4/4/2/1/2/2/2
2. Overall /500: expert 390 (B) | AI as reported 330 (C+), error -60
3. Claude PRIMARY scores before the reviewer: 5/4/4/4/2/1/2/2/2
4. Reviewer PROPOSED scores: 5/4/4/4/2/1/2/2/2
5. Changes the reviewer actually made: none
6. AI raw criterion total before /500 mapping: 26 / 39 (expert 30); Claude 26 -> after reviewer 26 -> final 26
7. /500 through the production mapping: 330 (through a map fitted on the expert marks, leave-one-out: 330 C+)
8. Mapping version: `speaking-map.v0-heuristic`
9. Audio judgement, Card A: AUDIO (gpt-audio-1.5; confidence high; 19 clips, 203 s of audio for 191 s of speech = 107%, 16/16 turns with a clip; quality good; audio judge Intelligibility 5/6; 95 words/min; 1 long pauses; 3 hesitations; 0 fillers; 2 restarts)
10. Audio judgement, Card B: AUDIO (gpt-audio-1.5; confidence high; 22 clips, 168 s of audio for 183 s of speech = 92%, 18/18 turns with a clip; quality good; audio judge Intelligibility 5/6; 60 words/min; 1 long pauses; 3 hesitations; 2 fillers; 1 restarts)
11. Intelligibility audio-based: YES (audio judge); combined: AUDIO (gpt-audio-1.5; confidence high; 41 clips, 371 s of audio for 373 s of speech = 99%, 34/34 turns with a clip; quality good; audio judge Intelligibility 5/6)
12. Grader version and model: `speaking.score.v4-combined|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5` · anthropic/claude-opus-5-5 · reviewer claude-opus-5-5 via anthropic (codex_unavailable) [unchanged]
13. Repeatability: see "Repeatability" below (this is repeat 3 of 3).
14. One cue under several criteria (Claude's own grade): Intelligibility (5/6) + Understanding and incorporating the patient's perspective (1/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks
    After the review: Intelligibility (5/6) + Understanding and incorporating the patient's perspective (1/3): 1 shared moment(s), 1 identical quote(s), NEITHER at full marks

## Repeatability

Pooled: criterion-repeat 100% [88-100], score within 20 100% [44-100] (mean absolute delta 0), grade stable 100% [44-100], pass stable 100% [44-100].

| Performance | Repeat | Raw | /500 (production map) | Grade | Criteria |
| --- | --- | --- | --- | --- | --- |
| spgcm_dbf9f33331cf4e89b75347a09da20c6d | 1 | 26 | 330 | C+ | 5/4/4/4/2/1/2/2/2 |
| spgcm_dbf9f33331cf4e89b75347a09da20c6d | 2 | 26 | 330 | C+ | 5/4/4/4/2/1/2/2/2 |
| spgcm_dbf9f33331cf4e89b75347a09da20c6d | 3 | 26 | 330 | C+ | 5/4/4/4/2/1/2/2/2 |

## Summary

```
RUN spgr_5c16140f7aeb48a2a848cdbb0fbadeb9 grader=speaking.score.v4-combined|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5 scope=mock pilot=true performances=1 grades=3 repeats=3
VERDICT: PILOT — cannot pass by design. An informational comparison on a small real sample: not statistical validation, and the Speaking score stays Provisional.
  · fluency: mean error 1 is above 0.75
  · fluency: bias -1 is outside ±0.5
  · relationshipBuilding: mean error 1 is above 0.5
  · relationshipBuilding: bias -1 is outside ±0.35
  · relationshipBuilding: exact agreement only 0 % (needs 60 %)
  · patientPerspective: mean error 1 is above 0.5
  · patientPerspective: bias -1 is outside ±0.35
  · patientPerspective: exact agreement only 0 % (needs 60 %)
  · informationGathering: mean error 1 is above 0.5
  · informationGathering: bias -1 is outside ±0.35
  · informationGathering: exact agreement only 0 % (needs 60 %)
  · score: mean error 60 is above 30 points
  · score: bias -60 is outside ±15 points
  · score: within 40 points only 0 % (needs 80 %)
  · grade: exact agreement only 0 % (needs 70 %)
  · pass/fail agreement only 0 % (needs 85 %)
  · OWNER PILOT: an informational comparison on a small real sample — not statistical validation. The Speaking score stays 'Provisional'; the notes above are where the grader stood against the thresholds the approved full validation will apply (owner, 5 Oct 2026, unchanged).
criterion            n   mean-err  bias   exact           within-1
intelligibility        3        0      0   100% [44-100]   100% [44-100]
fluency                3        1     -1   0% [0-56]       100% [44-100]
appropriateness        3        0      0   100% [44-100]   100% [44-100]
grammarExpression      3        0      0   100% [44-100]   100% [44-100]
relationshipBuilding   3        1     -1   0% [0-56]       100% [44-100]
patientPerspective     3        1     -1   0% [0-56]       100% [44-100]
structure              3        0      0   100% [44-100]   100% [44-100]
informationGathering   3        1     -1   0% [0-56]       100% [44-100]
informationGiving      3        0      0   100% [44-100]   100% [44-100]
intelligibility from audio: n=3 mean-err=0 bias=0
raw total: mean-err=4 bias=-4
score today (v0 map): mean-err=60 bias=-60 within40=0% [0-56]
score with a fitted map (leave-one-out): mean-err=60 bias=-60 within40=0% [0-56]
v0 map on the expert's own criteria: mean-err=0 bias=0
grade: exact=0% [0-56] within-1=100% [44-100]; pass/fail agreement=0% [0-56] false-pass=0% [0-100] false-fail=100% [44-100]
repeatability: criterion-repeat=100% [88-100] score-within-20=100% [44-100] grade-stable=100% [44-100] pass-stable=100% [44-100]
fitted map raw 0..39: 0,10,30,40,50,70,80,90,100,120,130,140,160,170,180,200,210,220,230,250,260,270,290,300,310,330,340,350,360,380,390,400,410,430,440,450,460,480,490,500
grades per exact grader version + model (the label is earned per exact version):
  3 x speaking.score.v4-combined|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5 · anthropic/claude-opus-5-5
```
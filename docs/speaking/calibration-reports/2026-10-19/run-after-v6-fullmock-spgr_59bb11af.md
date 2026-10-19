# Speaking grader calibration: run spgr_59bb11af12a14d53b5d0e8f7e7ad7077

Scope: Full Mock (combined grader). Grader: speaking.score.v6-combined|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5. Performances 1, grades 3, repeats 3.
**OWNER PILOT — informational comparison; not statistical validation; the Speaking score stays Provisional. This run cannot pass by design.**

· relationshipBuilding: mean error 0.667 is above 0.5
· relationshipBuilding: bias -0.667 is outside ±0.35
· relationshipBuilding: exact agreement only 33 % (needs 60 %)
· structure: mean error 0.667 is above 0.5
· structure: bias 0.667 is outside ±0.35
· structure: exact agreement only 33 % (needs 60 %)
· informationGathering: mean error 1 is above 0.5
· informationGathering: bias -1 is outside ±0.35
· informationGathering: exact agreement only 0 % (needs 60 %)
· informationGiving: mean error 1 is above 0.5
· informationGiving: bias 1 is outside ±0.35
· informationGiving: exact agreement only 0 % (needs 60 %)
· repeatability: criterion scores repeat only 78 % (needs 80 %)
· repeatability: score within 20 points only 33 % (needs 90 %)
· OWNER PILOT: an informational comparison on a small real sample — not statistical validation. The Speaking score stays 'Provisional'; the notes above are where the grader stood against the thresholds the approved full validation will apply (owner, 5 Oct 2026, unchanged).

## Expert vs grader, per performance

| Performance | Audio | Expert (inte/flue/appr/gram/rela/pati/stru/info/info) | Expert raw | Expert /500 | Grade | Repeat | Grader criteria | Grader raw | Grader /500 (leave-one-out) | Grade | Error | Intelligibility from | Pass? |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| spgcm_dbf9f33331cf4e89b75347a09da20c6d | yes | 5/5/4/4/3/2/2/3/2 | 30 | 390 | B | 1 | 5/5/5/4/3/2/3/2/3 | 32 | 410 | B | +20 | audio | same (pass vs pass) |
| spgcm_dbf9f33331cf4e89b75347a09da20c6d | yes | 5/5/4/4/3/2/2/3/2 | 30 | 390 | B | 2 | 5/5/4/4/2/2/3/2/3 | 30 | 380 | B | -10 | audio | same (pass vs pass) |
| spgcm_dbf9f33331cf4e89b75347a09da20c6d | yes | 5/5/4/4/3/2/2/3/2 | 30 | 390 | B | 3 | 5/5/4/4/2/2/2/2/3 | 29 | 370 | B | -20 | audio | same (pass vs pass) |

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
| spgcm_dbf9f33331cf4e89b75347a09da20c6d | 30 | 30 | +0.3 | 0 | 30.3 | +0.3 | 390 | 390 | 0 | 390 | 0 |

### spgcm_dbf9f33331cf4e89b75347a09da20c6d: per criterion (mean over 3 repeat(s))

| Criterion | Expert | Claude | After reviewer | Final AI | Final minus expert | Final range over repeats |
| --- | --- | --- | --- | --- | --- | --- |
| Intelligibility /6 | 5 | 5 | 5 | 5 | 0 | 5-5 |
| Fluency /6 | 5 | 4.7 | 5 | 5 | 0 | 5-5 |
| Appropriateness of language /6 | 4 | 4.3 | 4.3 | 4.3 | +0.3 | 4-5 |
| Resources of grammar and expression /6 | 4 | 4 | 4 | 4 | 0 | 4-4 |
| Relationship building /3 | 3 | 2.3 | 2.3 | 2.3 | -0.7 | 2-3 |
| Understanding and incorporating the patient's perspective /3 | 2 | 2 | 2 | 2 | 0 | 2-2 |
| Providing structure /3 | 2 | 2.7 | 2.7 | 2.7 | +0.7 | 2-3 |
| Information gathering /3 | 3 | 2 | 2 | 2 | -1 | 2-2 |
| Information giving /3 | 2 | 3 | 3 | 3 | +1 | 3-3 |

## Per-grade diagnostic (the owner's 14 items)

Production raw-to-/500 mapping: `speaking-map.v0-heuristic` (a provisional heuristic, not an official OET conversion). Criterion order: inte/flue/appr/gram/rela/pati/stru/info/info.

### spgcm_dbf9f33331cf4e89b75347a09da20c6d, repeat 1

1. Expert vs final AI nine criteria: expert 5/5/4/4/3/2/2/3/2 | AI 5/5/5/4/3/2/3/2/3
2. Overall /500: expert 390 (B) | AI as reported 410 (B), error +20
3. Claude PRIMARY scores before the reviewer: 5/5/5/4/3/2/3/2/3
4. Reviewer PROPOSED scores: 5/5/5/4/3/2/3/2/3
5. Changes the reviewer actually made: none
6. AI raw criterion total before /500 mapping: 32 / 39 (expert 30); Claude 32 -> after reviewer 32 -> final 32
7. /500 through the production mapping: 410 (through a map fitted on the expert marks, leave-one-out: 410 B)
8. Mapping version: `speaking-map.v0-heuristic`
9. Audio judgement, Card A: AUDIO (gpt-audio-1.5; confidence high; 19 clips, 203 s of audio for 191 s of speech = 107%, 16/16 turns with a clip; quality good; audio judge Intelligibility 5/6; 60 words/min; 1 long pauses; 3 hesitations; 0 fillers; 2 restarts)
10. Audio judgement, Card B: AUDIO (gpt-audio-1.5; confidence high; 22 clips, 168 s of audio for 183 s of speech = 92%, 18/18 turns with a clip; quality good; audio judge Intelligibility 5/6; 115 words/min; 0 long pauses; 3 hesitations; 0 fillers; 2 restarts)
11. Intelligibility audio-based: YES (audio judge); combined: AUDIO (gpt-audio-1.5; confidence high; 41 clips, 371 s of audio for 373 s of speech = 99%, 34/34 turns with a clip; quality good; audio judge Intelligibility 5/6; 1 long pauses; 6 hesitations; 0 fillers; 4 restarts)
12. Grader version and model: `speaking.score.v6-combined|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5` · anthropic/claude-opus-5-5 · reviewer claude-opus-5-5 via anthropic (codex_unavailable) [unchanged]
13. Repeatability: see "Repeatability" below (this is repeat 1 of 3).
14. One cue under several criteria (Claude's own grade): Intelligibility (5/6) + Information giving (3/3): 1 shared moment(s), 0 identical quote(s)
    After the review: Intelligibility (5/6) + Information giving (3/3): 1 shared moment(s), 0 identical quote(s)

### spgcm_dbf9f33331cf4e89b75347a09da20c6d, repeat 2

1. Expert vs final AI nine criteria: expert 5/5/4/4/3/2/2/3/2 | AI 5/5/4/4/2/2/3/2/3
2. Overall /500: expert 390 (B) | AI as reported 390 (B), error 0
3. Claude PRIMARY scores before the reviewer: 5/5/4/4/2/2/3/2/3
4. Reviewer PROPOSED scores: 5/5/4/4/2/2/3/2/3
5. Changes the reviewer actually made: none
6. AI raw criterion total before /500 mapping: 30 / 39 (expert 30); Claude 30 -> after reviewer 30 -> final 30
7. /500 through the production mapping: 390 (through a map fitted on the expert marks, leave-one-out: 380 B)
8. Mapping version: `speaking-map.v0-heuristic`
9. Audio judgement, Card A: AUDIO (gpt-audio-1.5; confidence high; 19 clips, 203 s of audio for 191 s of speech = 107%, 16/16 turns with a clip; quality good; audio judge Intelligibility 5/6; 95 words/min; 1 long pauses; 3 hesitations; 0 fillers; 2 restarts)
10. Audio judgement, Card B: AUDIO (gpt-audio-1.5; confidence high; 22 clips, 168 s of audio for 183 s of speech = 92%, 18/18 turns with a clip; quality good; audio judge Intelligibility 5/6; 120 words/min; 0 long pauses; 3 hesitations; 2 fillers; 1 restarts)
11. Intelligibility audio-based: YES (audio judge); combined: AUDIO (gpt-audio-1.5; confidence high; 41 clips, 371 s of audio for 373 s of speech = 99%, 34/34 turns with a clip; quality good; audio judge Intelligibility 5/6; 1 long pauses; 6 hesitations; 2 fillers; 3 restarts)
12. Grader version and model: `speaking.score.v6-combined|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5` · anthropic/claude-opus-5-5 · reviewer claude-opus-5-5 via anthropic (codex_unavailable) [unchanged]
13. Repeatability: see "Repeatability" below (this is repeat 2 of 3).
14. One cue under several criteria (Claude's own grade): Resources of grammar and expression (4/6) + Information giving (3/3): 1 shared moment(s), 1 identical quote(s)
    After the review: Resources of grammar and expression (4/6) + Information giving (3/3): 1 shared moment(s), 1 identical quote(s)

### spgcm_dbf9f33331cf4e89b75347a09da20c6d, repeat 3

1. Expert vs final AI nine criteria: expert 5/5/4/4/3/2/2/3/2 | AI 5/5/4/4/2/2/2/2/3
2. Overall /500: expert 390 (B) | AI as reported 370 (B), error -20
3. Claude PRIMARY scores before the reviewer: 5/4/4/4/2/2/2/2/3
4. Reviewer PROPOSED scores: 5/5/4/4/2/2/2/2/3
5. Changes the reviewer actually made: fluency 4->5 (reviewer asked 5)
6. AI raw criterion total before /500 mapping: 29 / 39 (expert 30); Claude 28 -> after reviewer 29 -> final 29
7. /500 through the production mapping: 370 (through a map fitted on the expert marks, leave-one-out: 370 B)
8. Mapping version: `speaking-map.v0-heuristic`
9. Audio judgement, Card A: AUDIO (gpt-audio-1.5; confidence high; 19 clips, 203 s of audio for 191 s of speech = 107%, 16/16 turns with a clip; quality good; audio judge Intelligibility 5/6; 95 words/min; 1 long pauses; 3 hesitations; 0 fillers; 1 restarts)
10. Audio judgement, Card B: AUDIO (gpt-audio-1.5; confidence high; 22 clips, 168 s of audio for 183 s of speech = 92%, 18/18 turns with a clip; quality good; audio judge Intelligibility 5/6; 120 words/min; 1 long pauses; 3 hesitations; 2 fillers; 1 restarts)
11. Intelligibility audio-based: YES (audio judge); combined: AUDIO (gpt-audio-1.5; confidence high; 41 clips, 371 s of audio for 373 s of speech = 99%, 34/34 turns with a clip; quality good; audio judge Intelligibility 5/6; 2 long pauses; 6 hesitations; 2 fillers; 2 restarts)
12. Grader version and model: `speaking.score.v6-combined|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5` · anthropic/claude-opus-5-5 · reviewer claude-opus-5-5 via anthropic (codex_unavailable) [ran]
13. Repeatability: see "Repeatability" below (this is repeat 3 of 3).
14. One cue under several criteria (Claude's own grade): Intelligibility (5/6) + Appropriateness of language (4/6): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks
    After the review: Intelligibility (5/6) + Appropriateness of language (4/6): 1 shared moment(s), 0 identical quote(s), NEITHER at full marks

## Repeatability

Pooled: criterion-repeat 78% [59-89], score within 20 33% [6-79] (mean absolute delta 26.667), grade stable 100% [44-100], pass stable 100% [44-100].

| Performance | Repeat | Raw | /500 (production map) | Grade | Criteria |
| --- | --- | --- | --- | --- | --- |
| spgcm_dbf9f33331cf4e89b75347a09da20c6d | 1 | 32 | 410 | B | 5/5/5/4/3/2/3/2/3 |
| spgcm_dbf9f33331cf4e89b75347a09da20c6d | 2 | 30 | 390 | B | 5/5/4/4/2/2/3/2/3 |
| spgcm_dbf9f33331cf4e89b75347a09da20c6d | 3 | 29 | 370 | B | 5/5/4/4/2/2/2/2/3 |

## Summary

```
RUN spgr_59bb11af12a14d53b5d0e8f7e7ad7077 grader=speaking.score.v6-combined|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5 scope=mock pilot=true performances=1 grades=3 repeats=3
VERDICT: PILOT — cannot pass by design. An informational comparison on a small real sample: not statistical validation, and the Speaking score stays Provisional.
  · relationshipBuilding: mean error 0.667 is above 0.5
  · relationshipBuilding: bias -0.667 is outside ±0.35
  · relationshipBuilding: exact agreement only 33 % (needs 60 %)
  · structure: mean error 0.667 is above 0.5
  · structure: bias 0.667 is outside ±0.35
  · structure: exact agreement only 33 % (needs 60 %)
  · informationGathering: mean error 1 is above 0.5
  · informationGathering: bias -1 is outside ±0.35
  · informationGathering: exact agreement only 0 % (needs 60 %)
  · informationGiving: mean error 1 is above 0.5
  · informationGiving: bias 1 is outside ±0.35
  · informationGiving: exact agreement only 0 % (needs 60 %)
  · repeatability: criterion scores repeat only 78 % (needs 80 %)
  · repeatability: score within 20 points only 33 % (needs 90 %)
  · OWNER PILOT: an informational comparison on a small real sample — not statistical validation. The Speaking score stays 'Provisional'; the notes above are where the grader stood against the thresholds the approved full validation will apply (owner, 5 Oct 2026, unchanged).
criterion            n   mean-err  bias   exact           within-1
intelligibility        3        0      0   100% [44-100]   100% [44-100]
fluency                3        0      0   100% [44-100]   100% [44-100]
appropriateness        3    0.333  0.333   67% [21-94]     100% [44-100]
grammarExpression      3        0      0   100% [44-100]   100% [44-100]
relationshipBuilding   3    0.667 -0.667   33% [6-79]      100% [44-100]
patientPerspective     3        0      0   100% [44-100]   100% [44-100]
structure              3    0.667  0.667   33% [6-79]      100% [44-100]
informationGathering   3        1     -1   0% [0-56]       100% [44-100]
informationGiving      3        1      1   0% [0-56]       100% [44-100]
intelligibility from audio: n=3 mean-err=0 bias=0
raw total: mean-err=1 bias=0.333
score today (v0 map): mean-err=13.333 bias=0 within40=100% [44-100]
score with a fitted map (leave-one-out): mean-err=16.667 bias=-3.333 within40=100% [44-100]
v0 map on the expert's own criteria: mean-err=0 bias=0
grade: exact=100% [44-100] within-1=100% [44-100]; pass/fail agreement=100% [44-100] false-pass=0% [0-100] false-fail=0% [0-56]
repeatability: criterion-repeat=78% [59-89] score-within-20=33% [6-79] grade-stable=100% [44-100] pass-stable=100% [44-100]
fitted map raw 0..39: 0,10,30,40,50,70,80,90,100,120,130,140,160,170,180,200,210,220,230,250,260,270,290,300,310,330,340,350,360,380,390,400,410,430,440,450,460,480,490,500
grades per exact grader version + model (the label is earned per exact version):
  3 x speaking.score.v6-combined|speaking-map.v0-heuristic|audio-openai.v2:gpt-audio-1.5 · anthropic/claude-opus-5-5
```
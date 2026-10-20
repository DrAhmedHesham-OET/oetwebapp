# Speaking reviewer and repeatability check, 20 Oct 2026

Numbers and ids only. Grader `speaking.score.v6`, reviewer `speaking.grade.review.v4`, mapping `speaking-map.v0-heuristic`, approved thresholds and the Provisional label unchanged. Same recordings as the 19 Oct pilot (expert marks frozen, never edited). No grading change was made in this round.

## Full Mock, 5 successful repeats (independent reviewer)

Run `spgr_13da4835ed604522ace3451a8cfe3ebc`, grader `speaking.score.v6-combined`, audio on, 5 repeats, 5 successful grades.

### spgcm_dbf9f33331cf4e89b75347a09da20c6d

Expert: 5/5/4/4/3/2/2/3/2 = raw 30, **390**. Production map on the expert's own raw: 390.

| Criterion | Expert | r1 Claude | r2 Claude | r3 Claude | r4 Claude | r5 Claude | r1 final | r2 final | r3 final | r4 final | r5 final |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Intelligibility /6 | 5 | 5 | 5 | 5 | 5 | 5 | 5 | 5 | 5 | 5 | 5 |
| Fluency /6 | 5 | 5 | 5 | 5 | 5 | 5 | 5 | 5 | 5 | 5 | 5 |
| Appropriateness /6 | 4 | 5 | 4 | 5 | 4 | 5 | 5 | 4 | 5 | 4 | 5 |
| Grammar and expression /6 | 4 | 4 | 4 | 4 | 4 | 4 | 4 | 4 | 4 | 4 | 4 |
| Relationship building /3 | 3 | 3 | 3 | 2 | 3 | 3 | 3 | 3 | **3** | 3 | 3 |
| Patient perspective /3 | 2 | 2 | 2 | 2 | 2 | 2 | 2 | 2 | 2 | 2 | 2 |
| Providing structure /3 | 2 | 2 | 2 | 2 | 2 | 2 | 2 | 2 | **3** | 2 | 2 |
| Information gathering /3 | 3 | 2 | 2 | 2 | 2 | 2 | 2 | 2 | 2 | 2 | 2 |
| Information giving /3 | 2 | 3 | 2 | 3 | 3 | 3 | 3 | **3** | 3 | 3 | 3 |
| **Raw total /39** | 30 | 31 | 29 | 30 | 30 | 31 | 31 | 30 | 32 | 30 | 31 |
| **/500 (production map)** | 390 |  |  |  |  |  | 400 | 390 | 410 | 390 | 400 |

Bold final scores were changed by the reviewer. Raw total: mean 30.8, standard deviation 0.7, range 30-32. /500: 390-410 (spread 20). Grades: B, B, B, B, B.

Secondary review, per repeat:

- r1: **writing-codex-sub-3/gpt-6.1-sol** (no fallback, independent of the primary); status unchanged; no change.
- r2: **writing-codex-sub-3/gpt-6.1-sol** (no fallback, independent of the primary); status ran; changes: informationGiving 2->3.
- r3: **writing-codex-sub-3/gpt-6.1-sol** (no fallback, independent of the primary); status ran; changes: relationshipBuilding 2->3, structure 2->3.
- r4: **writing-codex-sub-3/gpt-6.1-sol** (no fallback, independent of the primary); status unchanged; no change.
- r5: **writing-codex-sub-3/gpt-6.1-sol** (no fallback, independent of the primary); status unchanged; no change.

Repeatability (approved thresholds unchanged): criterion-repeat 89% (needs 80), /500 within 20 80% (needs 90), grade stable 100%, pass stable 100% (needs 95). Mean absolute /500 difference between repeats 16.

## Cards A and B, 3 repeats each (independent reviewer)

Run `spgr_5668f6ace2b944a19be0fc0c7ef8c8ef`, grader `speaking.score.v6`, audio on, 3 repeats, 6 successful grades.

### spgc_47ebb411258741aab7a0792e5f86163f

Expert: 5/5/4/4/3/3/2/3/2 = raw 31, **400**. Production map on the expert's own raw: 400.

| Criterion | Expert | r1 Claude | r2 Claude | r3 Claude | r1 final | r2 final | r3 final |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Intelligibility /6 | 5 | 5 | 5 | 5 | 5 | 5 | 5 |
| Fluency /6 | 5 | 5 | 5 | 5 | 5 | 5 | 5 |
| Appropriateness /6 | 4 | 4 | 4 | 4 | 4 | 4 | 4 |
| Grammar and expression /6 | 4 | 4 | 4 | 4 | 4 | 4 | 4 |
| Relationship building /3 | 3 | 2 | 2 | 3 | 2 | 2 | 3 |
| Patient perspective /3 | 3 | 2 | 2 | 2 | 2 | 2 | 2 |
| Providing structure /3 | 2 | 2 | 2 | 2 | 2 | 2 | 2 |
| Information gathering /3 | 3 | 2 | 2 | 2 | 2 | 2 | 2 |
| Information giving /3 | 2 | 3 | 3 | 3 | 3 | 3 | 3 |
| **Raw total /39** | 31 | 29 | 29 | 30 | 29 | 29 | 30 |
| **/500 (production map)** | 400 |  |  |  | 370 | 370 | 390 |

Bold final scores were changed by the reviewer. Raw total: mean 29.3, standard deviation 0.5, range 29-30. /500: 370-390 (spread 20). Grades: B, B, B.

Secondary review, per repeat:

- r1: **writing-codex-sub-3/gpt-6.1-sol** (no fallback, independent of the primary); status unchanged; no change.
- r2: **writing-codex-sub-3/gpt-6.1-sol** (no fallback, independent of the primary); status unchanged; no change.
- r3: **writing-codex-sub-3/gpt-6.1-sol** (no fallback, independent of the primary); status unchanged; no change.

### spgc_db1d8c34206b42ef81d01def5602838c

Expert: 5/5/4/4/2/1/2/2/2 = raw 27, **370**. Production map on the expert's own raw: 350.

| Criterion | Expert | r1 Claude | r2 Claude | r3 Claude | r1 final | r2 final | r3 final |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Intelligibility /6 | 5 | 5 | 5 | 5 | 5 | 5 | 5 |
| Fluency /6 | 5 | 4 | 4 | 4 | **5** | **5** | **5** |
| Appropriateness /6 | 4 | 4 | 4 | 4 | 4 | 4 | 4 |
| Grammar and expression /6 | 4 | 4 | 4 | 4 | 4 | 4 | 4 |
| Relationship building /3 | 2 | 3 | 3 | 2 | 3 | 3 | **3** |
| Patient perspective /3 | 1 | 1 | 1 | 1 | 1 | **2** | 1 |
| Providing structure /3 | 2 | 2 | 2 | 2 | **3** | **3** | **3** |
| Information gathering /3 | 2 | 2 | 2 | 2 | 2 | 2 | 2 |
| Information giving /3 | 2 | 2 | 2 | 3 | 2 | **3** | 3 |
| **Raw total /39** | 27 | 27 | 27 | 27 | 29 | 31 | 30 |
| **/500 (production map)** | 370 |  |  |  | 370 | 400 | 390 |

Bold final scores were changed by the reviewer. Raw total: mean 30, standard deviation 0.8, range 29-31. /500: 370-400 (spread 30). Grades: B, B, B.

Secondary review, per repeat:

- r1: **writing-codex-sub-3/gpt-6.1-sol** (no fallback, independent of the primary); status ran; changes: fluency 4->5, structure 2->3.
- r2: **writing-codex-sub-3/gpt-6.1-sol** (no fallback, independent of the primary); status ran; changes: fluency 4->5, patientPerspective 1->2, structure 2->3, informationGiving 2->3.
- r3: **writing-codex-sub-3/gpt-6.1-sol** (no fallback, independent of the primary); status ran; changes: fluency 4->5, relationshipBuilding 2->3, structure 2->3.

Repeatability (approved thresholds unchanged): criterion-repeat 89% (needs 80), /500 within 20 83% (needs 90), grade stable 100%, pass stable 100% (needs 95). Mean absolute /500 difference between repeats 13.3.

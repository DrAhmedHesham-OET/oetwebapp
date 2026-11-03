# 03 - Independent Review Evidence

## Who reviewed

| Role | Who | What they saw |
|---|---|---|
| Reviewer A | Eight separate Claude Opus 5.5 agents, one per batch, plus one for the Medicine/Nursing repairs | Task, case notes, reader hint, original letter |
| Reviewer B, round 1 | Eight other agents, plus one for Medicine/Nursing | Blind: task, case notes and the revised letter only; no writer reasoning, no original |
| Reviewer B, round 2 | Two further fresh agents | Task, case notes, round-1 review, the writer's response and the final letter |
| Deterministic gate | The deployed validator (`writing-rules.cross-profession.2026-09-19.1`, `includeSemantic: false`, no paid AI) | Every final letter, immediately before import |
| Coordinator check | The session coordinator | A word-level diff of the last validator repairs, checked against the case notes |
| **Human clinical / profession sign-off** | **Not done.** No human reviewed these letters. | This remains with Dr Hesham (brief section 8). Report 06 lists the clinical questions |

## Results (P0)

- Round 1 verdicts: REVISE 41, APPROVE-MINOR 37, APPROVE 3.
- Round 2 verdicts on the letters changed after round 1: FINAL-APPROVE 71, not needed 9, FINAL-REVISE 1. The one FINAL-REVISE (WR-0138, a 32-word sentence) was split as the reviewer proposed.
- Reviewer B round 1 found no case where a known reader was told a long retelling of what they hold in the rewritten letters; its required changes were mostly omissions, clarity and house style.
- Where the writer rejected a change, the reason is recorded per item (`B_RESPONSE` in the full file). The most common valid rejections: house rule 10 requires "at your earliest convenience" in an urgent closure; rule 4 bans brackets; rule 21 bans "but/so"; the 200-word limit.
- After round 2 the live validator refused 35 letters. Four of the refusals were validator false positives on correct English and were fixed in the validator (commit `dcbb6c890`); the rest were repaired in the letters (tense, paragraph count, closure, introduction wording). All 81 then passed.
- **Reviewer scores are an AI reviewer's judgement of the letter as an exemplar, not an OET-endorsed mark and not a calibration.**

## Per task

| Code | Title | Reader A | Reviewer A | B round 1 | B /38 | B round 2 | Validator | Live | Status |
|---|---|---|---|---|---|---|---|---|---|
| WR-0094 | Dentistry - Referral to Dr Rosenberg (Orthodontist) | other | KEEP | APPROVE-MINOR | 32 | not needed | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0098 | Dentistry - Mr Hunter | known_treating_doctor | REPAIR | APPROVE-MINOR | 32 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0102 | Dentistry - Mr Ivanov | other | REPAIR | APPROVE-MINOR | 33 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0108 | Dentistry - Letter to Ms Dennis (Denture Care) | other | REPAIR | REVISE | 31 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0201 | Dentistry - Referral to Dr O'Malley (Endodontist) | other | REPAIR | REVISE | 32 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Dietetics - Discharge - Rachel Khan | known_treating_doctor | REPAIR | APPROVE-MINOR | 34 | not needed | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Dietetics - Routine Referral - Evelyn Parker | other | REPAIR | APPROVE-MINOR | 32 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Dietetics - Urgent Referral - Maria Santos | other | REPAIR | REVISE | 30 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Dietetics - Transfer - Brian Harris | other | REPAIR | REVISE | 31 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Dietetics - Other Letter - Emily Watson | other | REPAIR | REVISE | 31 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Dietetics - Routine Referral - Oliver Bennett | other | REPAIR | APPROVE-MINOR | 33 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Dietetics - Other Letter - Grace Thompson | other | REPAIR | APPROVE-MINOR | 32 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Dietetics - Urgent Referral - Sarah Mitchell | unclear | REWRITE | REVISE | 31 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Dietetics - Transfer - Henry Wilson | other | REPAIR | APPROVE-MINOR | 33 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Dietetics - Discharge - Mark Lewis | known_treating_doctor | REPAIR | REVISE | 32 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Occupational Therapy - Other Letter - Sophie Martin | other | REPAIR | APPROVE-MINOR | 32 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Occupational Therapy - Transfer - Thomas Nguyen | other | REPAIR | REVISE | 33 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Occupational Therapy - Routine Referral - Daniel Hughes | other | REPAIR | APPROVE-MINOR | 33 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Occupational Therapy - Urgent Referral - Amelia Brooks | other | REPAIR | APPROVE-MINOR | 33 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Occupational Therapy - Discharge - Mary Collins | known_treating_doctor | REPAIR | APPROVE-MINOR | 34 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Optometry - Discharge - Helen Morris | other | REPAIR | APPROVE-MINOR | 33 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Optometry - Transfer - Samuel Green | new_doctor | REPAIR | APPROVE-MINOR | 33 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Optometry - Other Letters - Mia Walker | other | REPAIR | APPROVE-MINOR | 34 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Optometry - Urgent Referral - Priya Shah | new_doctor | REPAIR | REVISE | 30 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Optometry - Routine Referral - Arthur Reed | new_doctor | REPAIR | APPROVE-MINOR | 34 | not needed | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0033 | Pharmacy - Ms Alexia Rollinson | new_doctor | REPAIR | APPROVE-MINOR | 33 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0039 | Pharmacy - Mr Bruce Smith | known_treating_doctor | REWRITE | REVISE | 30 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0040 | Pharmacy - Mrs Adela Barta | known_treating_doctor | REPAIR | APPROVE-MINOR | 33 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0041 | Pharmacy - Mrs Tomomi Aoki | new_doctor | REPAIR | APPROVE-MINOR | 32 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0044 | Pharmacy - Ms Marion Stokes | known_treating_doctor | REPAIR | REVISE | 30 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0045 | Pharmacy - Mr Pablo Martinez | known_treating_doctor | REPAIR | REVISE | 30 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0046 | Pharmacy - Mrs May Paloma | known_treating_doctor | REWRITE | APPROVE-MINOR | 32 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0047 | Pharmacy - Ms Amelia Smith | other | REPAIR | REVISE | 31 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0048 | Pharmacy - Jonathon Apple | other | REPAIR | APPROVE-MINOR | 33 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0049 | Pharmacy - Mr Roger Stanton | known_treating_doctor | REPAIR | REVISE | 29 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0056 | Pharmacy - Michelle Ellington | known_treating_doctor | REPAIR | REVISE | 27 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0057 | Pharmacy - Judy Beasley | other | REPAIR | REVISE | 32 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0058 | Pharmacy - Alistair Monroe | other | REPAIR | REVISE | 32 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0128 | Pharmacy - Ms King | known_treating_doctor | REWRITE | REVISE | 32 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0138 | Pharmacy - Colin Barrett | known_treating_doctor | REPAIR | REVISE | 29 | FINAL-REVISE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0216 | Pharmacy - Mr Alex Roden | known_treating_doctor | REWRITE | REVISE | 32 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0218 | Pharmacy - Mr Erwin Morrison | other | REPAIR | REVISE | 28 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0219 | Pharmacy - Threadworms public advisory | other | REPAIR | REVISE | 31 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0220 | Pharmacy - ADR report re Mrs Daniels | other | REPAIR | REVISE | 32 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0221 | Pharmacy - Mr Sam Grant | other | REPAIR | APPROVE-MINOR | 32 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0222 | Pharmacy - Scabies outbreak advisory | other | REPAIR | APPROVE-MINOR | 33 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0223 | Pharmacy - Mr Henry Styles (Case notes 1) | other | REPAIR | REVISE | 32 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0224 | Pharmacy - Bicarbonate & Ribose supplement advice | other | REPAIR | REVISE | 32 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0225 | Pharmacy - Robert Anderson | other | REPAIR | REVISE | 30 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0226 | Pharmacy - Thomas Bennet | other | REPAIR | REVISE | 31 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0227 | Pharmacy - Ellen White | other | REPAIR | REVISE | 32 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0228 | Pharmacy - Headlice education letter to parents at Riverside Primary School | other | REPAIR | REVISE | 32 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0231 | Pharmacy - Mr James Davidson | other | REWRITE | REVISE | 31 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0233 | Pharmacy - Mrs Alice Ramsey | other | REPAIR | REVISE | 31 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0035 | Physiotherapy - Mr Oliver Grant | other | REPAIR | REVISE | 32 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0036 | Physiotherapy - Ms Priya Shah | other | REPAIR | REVISE | 31 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0037 | Physiotherapy - Ms Laura Mitchell | other | REPAIR | APPROVE-MINOR | 33 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0038 | Physiotherapy - Mrs Margaret Evans | other | REPAIR | REVISE | 32 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0090 | Physiotherapy - Mr Anthony Miller | other | REPAIR | REVISE | 32 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0095 | Physiotherapy - Mr Max Wolff | known_treating_doctor | REWRITE | APPROVE-MINOR | 33 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0109 | Physiotherapy - Ms Nadia Williams | other | REPAIR | APPROVE-MINOR | 33 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0118 | Physiotherapy - Ms Sophie Bennett | other | REWRITE | REVISE | 32 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0122 | Physiotherapy - Ms Sharyn Royale | known_treating_doctor | REWRITE | REVISE | 32 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0127 | Physiotherapy - Mr Ryan Cooper | known_treating_doctor | REPAIR | APPROVE | 34 | not needed | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0146 | Physiotherapy - Mrs Melanie Wright | new_doctor | REPAIR | APPROVE-MINOR | 33 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0194 | Physiotherapy - Mrs Doris Abrams | known_treating_doctor | REPAIR | APPROVE-MINOR | 35 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Podiatry - Other Letters - Peter Evans | other | REPAIR | APPROVE-MINOR | 33 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Podiatry - Discharge - Adam Patel | known_treating_doctor | REPAIR | APPROVE-MINOR | 34 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Podiatry - Urgent Referral - Linda Chen | other | REPAIR | REVISE | 31 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Podiatry - Transfer - Margaret O'Neil | other | REPAIR | APPROVE-MINOR | 33 | not needed | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Podiatry - Routine Referral - George Wilson | new_doctor | REPAIR | APPROVE-MINOR | 34 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0053 | Radiography - George Halloran | known_treating_doctor | REPAIR | REVISE | 32 | not needed | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0054 | Radiography - Eleanor Whitfield | known_treating_doctor | REWRITE | APPROVE | 33 | not needed | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0055 | Radiography - Joan Patterson | other | REPAIR | REVISE | 32 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0135 | Radiography - Daniel O'Connor | known_treating_doctor | REPAIR | APPROVE | 33 | not needed | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0204 | Radiography - Patricia Nguyen | known_treating_doctor | REWRITE | REVISE | 33 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Speech Pathology - Discharge - Alice Brown | other | REPAIR | APPROVE-MINOR | 33 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Speech Pathology - Transfer - Noah Ahmed | new_doctor | REPAIR | APPROVE-MINOR | 33 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Speech Pathology - Routine Referral - Robert King | new_doctor | REPAIR | APPROVE-MINOR | 33 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Speech Pathology - Urgent Referral - Elena Rossi | new_doctor | KEEP | APPROVE-MINOR | 34 | not needed | passed | yes | Released; AI reviewers only, human sign-off with owner |
| - | Speech Pathology - Other Letters - James Foster | other | REPAIR | APPROVE-MINOR | 33 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0006 | Medicine - Dr Ross McIntyre | new_doctor | REPAIR | REVISE | 28 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0104 | Medicine - Mr Trevor Evans | known_treating_doctor | REPAIR | APPROVE | 36 | not needed | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0130 | Medicine - Sylvia Meadows | known_treating_doctor | REPAIR | REVISE | 33 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0015 | Nursing - Miss Cassandra Kinser | known_treating_doctor | REPAIR | REVISE | 34 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0025 | Nursing - Mr Pitman | known_treating_doctor | REPAIR | REVISE | 32 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0075 | Nursing - Mr James Andresen | known_treating_doctor | REPAIR | REVISE | 31 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0077 | Nursing - Julia Montoa | unclear | REPAIR | REVISE | 32 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |
| WR-0211 | Nursing - Alisha John | unclear | REPAIR | APPROVE-MINOR | 35 | FINAL-APPROVE | passed | yes | Released; AI reviewers only, human sign-off with owner |

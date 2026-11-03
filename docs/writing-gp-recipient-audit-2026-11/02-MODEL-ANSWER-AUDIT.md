# 02 - Model Answer Audit and Rewrites

Letter text and case-note text are not committed to the repository. The full before and after of every letter, each change and the reason for every background item kept or dropped are in `02-before-after-full.md`, delivered with this package outside the repository (see "Where the full text is" below). The originals are kept in `originals-all-223-2026-11-04.json` next to it.

## Outcome

- P0 letters audited: 81 of 81. Kept unchanged: 2. Repaired: 68. Rewritten: 11.
- Live and byte-identical to the approved text: 81 of 81.
- Medicine and Nursing targeted repairs (owner decision D6): 8 letters; live and identical: 8. See report 05 for the other 134.
- Decisions counted in the table are the items in each record's background table (KEEP / SUMMARISE / OMIT), with the reason tags used most.

## Per task

| Code | Title | Type | Reader | Result | Words before -> after | Background decisions | Main reasons | Open question | Live |
|---|---|---|---|---|---|---|---|---|---|
| WR-0094 | Dentistry - Referral to Dr Rosenberg (Orthodontist) | LT-RR | other | KEEP | 196 -> 196 | KEEP 4, OMIT 2 | safety 3, unrelated 1 | - | yes |
| WR-0098 | Dentistry - Mr Hunter | LT-RR | known_treating_doctor | REPAIR | 197 -> 198 | OMIT 10, KEEP 3 | reader-known 3, changed 2, new 1, safety 1, unrelated 1 | yes, see 06 | yes |
| WR-0102 | Dentistry - Mr Ivanov | LT-RR | other | REPAIR | 197 -> 198 | KEEP 5, OMIT 3, SUMMARISE 2 | new 1 | - | yes |
| WR-0108 | Dentistry - Letter to Ms Dennis (Denture Care) | LT-NM | other | REPAIR | 197 -> 196 | OMIT 7, KEEP 3 | unrelated 4, action-critical 1 | - | yes |
| WR-0201 | Dentistry - Referral to Dr O'Malley (Endodontist) | LT-RR | other | REPAIR | 199 -> 198 | KEEP 4, OMIT 3, SUMMARISE 1 | safety 3, unrelated 1 | - | yes |
| - | Dietetics - Discharge - Rachel Khan | LT-DG | known_treating_doctor | REPAIR | 200 -> 199 | OMIT 11, KEEP 4, SUMMARISE 2, N 1 | reader-known 7, task-mandated 3, unrelated 2, changed 1, repetitive 1 | - | yes |
| - | Dietetics - Routine Referral - Evelyn Parker | LT-RR | other | REPAIR | 200 -> 200 | OMIT 5 | unrelated 1 | - | yes |
| - | Dietetics - Urgent Referral - Maria Santos | LT-UR | other | REPAIR | 195 -> 197 | OMIT 6, SUMMARISE 1 | unrelated 1, safety 1 | yes, see 06 | yes |
| - | Dietetics - Transfer - Brian Harris | LT-TR | other | REPAIR | 199 -> 200 | OMIT 7, SUMMARISE 3 | unrelated 1 | - | yes |
| - | Dietetics - Other Letter - Emily Watson | LT-OT | other | REPAIR | 198 -> 199 | OMIT 7, SUMMARISE 2 | unrelated 1 | - | yes |
| - | Dietetics - Routine Referral - Oliver Bennett | LT-RR | other | REPAIR | 195 -> 199 | OMIT 5, SUMMARISE 4 | - | - | yes |
| - | Dietetics - Other Letter - Grace Thompson | LT-OT | other | REPAIR | 194 -> 199 | OMIT 6, SUMMARISE 1 | unrelated 1 | - | yes |
| - | Dietetics - Urgent Referral - Sarah Mitchell | LT-UR | unclear | REWRITE | 194 -> 200 | OMIT 9, KEEP 4 | unrelated 1, reader-known 1, action-critical 1 | yes, see 06 | yes |
| - | Dietetics - Transfer - Henry Wilson | LT-TR | other | REPAIR | 200 -> 200 | OMIT 5, SUMMARISE 1 | unrelated 1 | - | yes |
| - | Dietetics - Discharge - Mark Lewis | LT-DG | known_treating_doctor | REPAIR | 196 -> 199 | OMIT 11, KEEP 4, SUMMARISE 1, N 1 | reader-known 6, unrelated 2, task-mandated 2, new 2, repetitive 1, action-critical 1 | - | yes |
| - | Occupational Therapy - Other Letter - Sophie Martin | LT-OT | other | REPAIR | 198 -> 199 | OMIT 5, KEEP 2 | unrelated 1, action-critical 1 | - | yes |
| - | Occupational Therapy - Transfer - Thomas Nguyen | LT-TR | other | REPAIR | 194 -> 199 | OMIT 5, KEEP 3, SUMMARISE 1 | - | yes, see 06 | yes |
| - | Occupational Therapy - Routine Referral - Daniel Hughes | LT-RR | other | REPAIR | 199 -> 200 | OMIT 6, KEEP 3, SUMMARISE 1 | unrelated 2 | yes, see 06 | yes |
| - | Occupational Therapy - Urgent Referral - Amelia Brooks | LT-UR | other | REPAIR | 198 -> 200 | OMIT 5, KEEP 3, SUMMARISE 1 | unrelated 1 | - | yes |
| - | Occupational Therapy - Discharge - Mary Collins | LT-DG | known_treating_doctor | REPAIR | 196 -> 199 | OMIT 10, SUMMARISE 2, KEEP 1, N 1 | reader-known 7, changed 2, safety 2, unrelated 1, action-critical 1, new 1 | - | yes |
| - | Optometry - Discharge - Helen Morris | LT-DG | other | REPAIR | 193 -> 195 | OMIT 7, KEEP 4, SUMMARISE 3 | unrelated 2, new 2, safety 2 | - | yes |
| - | Optometry - Transfer - Samuel Green | LT-TR | new_doctor | REPAIR | 197 -> 199 | OMIT 5, SUMMARISE 3, KEEP 2 | unrelated 1 | - | yes |
| - | Optometry - Other Letters - Mia Walker | LT-OT | other | REPAIR | 197 -> 198 | OMIT 7, SUMMARISE 1, KEEP 1 | unrelated 1 | - | yes |
| - | Optometry - Urgent Referral - Priya Shah | LT-UR | new_doctor | REPAIR | 196 -> 199 | OMIT 8, KEEP 4, SUMMARISE 1 | unrelated 1 | yes, see 06 | yes |
| - | Optometry - Routine Referral - Arthur Reed | LT-RR | new_doctor | REPAIR | 198 -> 198 | OMIT 9, KEEP 3, SUMMARISE 1 | unrelated 2 | - | yes |
| WR-0033 | Pharmacy - Ms Alexia Rollinson | LT-RR | new_doctor | REPAIR | 197 -> 199 | OMIT 9, KEEP 6, SUMMARISE 4 | new 2 | yes, see 06 | yes |
| WR-0039 | Pharmacy - Mr Bruce Smith | LT-RR | known_treating_doctor | REWRITE | 198 -> 188 | OMIT 8, KEEP 6, SUMMARISE 4 | reader-known 7, new 3, unrelated 1, safety 1, task-mandated 1 | - | yes |
| WR-0040 | Pharmacy - Mrs Adela Barta | LT-RR | known_treating_doctor | REPAIR | 198 -> 198 | OMIT 8, KEEP 6, SUMMARISE 1 | unrelated 5, safety 2, reader-known 1, task-mandated 1 | yes, see 06 | yes |
| WR-0041 | Pharmacy - Mrs Tomomi Aoki | LT-RR | new_doctor | REPAIR | 194 -> 199 | OMIT 9, KEEP 3 | changed 1, safety 1 | - | yes |
| WR-0044 | Pharmacy - Ms Marion Stokes | LT-RR | known_treating_doctor | REPAIR | 197 -> 190 | OMIT 8, KEEP 6 | reader-known 4, changed 4, new 2, unrelated 1, safety 1 | yes, see 06 | yes |
| WR-0045 | Pharmacy - Mr Pablo Martinez | LT-RR | known_treating_doctor | REPAIR | 198 -> 199 | KEEP 7, OMIT 4, SUMMARISE 4 | task-mandated 6, unrelated 1, reader-known 1, safety 1 | yes, see 06 | yes |
| WR-0046 | Pharmacy - Mrs May Paloma | LT-RR | known_treating_doctor | REWRITE | 199 -> 196 | OMIT 8, KEEP 6, SUMMARISE 2 | reader-known 5, unrelated 2, changed 1, new 1 | yes, see 06 | yes |
| WR-0047 | Pharmacy - Ms Amelia Smith | LT-UR | other | REPAIR | 195 -> 198 | OMIT 6 | - | - | yes |
| WR-0048 | Pharmacy - Jonathon Apple | LT-NM | other | REPAIR | 199 -> 200 | OMIT 7, SUMMARISE 3 | repetitive 1, task-mandated 1 | - | yes |
| WR-0049 | Pharmacy - Mr Roger Stanton | LT-RR | known_treating_doctor | REPAIR | 200 -> 197 | OMIT 8, KEEP 5, SUMMARISE 2 | reader-known 5, unrelated 3, changed 1, new 1, task-mandated 1 | yes, see 06 | yes |
| WR-0056 | Pharmacy - Michelle Ellington | LT-RR | known_treating_doctor | REPAIR | 198 -> 197 | OMIT 6, KEEP 6 | unrelated 3, new 3, reader-known 2, task-mandated 1, changed 1, safety 1 | yes, see 06 | yes |
| WR-0057 | Pharmacy - Judy Beasley | LT-NM | other | REPAIR | 194 -> 197 | OMIT 6, SUMMARISE 3, KEEP 2 | unrelated 1, safety 1 | yes, see 06 | yes |
| WR-0058 | Pharmacy - Alistair Monroe | LT-DG | other | REPAIR | 200 -> 197 | OMIT 7, KEEP 5, SUMMARISE 3 | new 3, task-mandated 2, unrelated 2, changed 1, reader-known 1 | yes, see 06 | yes |
| WR-0128 | Pharmacy - Ms King | LT-RR | known_treating_doctor | REWRITE | 199 -> 198 | KEEP 9, OMIT 8, SUMMARISE 4 | reader-known 4, unrelated 2, changed 2, new 2, safety 2 | yes, see 06 | yes |
| WR-0138 | Pharmacy - Colin Barrett | LT-DG | known_treating_doctor | REPAIR | 197 -> 185 | KEEP 13, SUMMARISE 4 | changed 5, new 4, reader-known 2, safety 1 | - | yes |
| WR-0216 | Pharmacy - Mr Alex Roden | LT-RR | known_treating_doctor | REWRITE | 200 -> 199 | OMIT 12, KEEP 11, SUMMARISE 1 | reader-known 8, task-mandated 6, unrelated 3, new 3, action-critical 2, repetitive 1 | yes, see 06 | yes |
| WR-0218 | Pharmacy - Mr Erwin Morrison | LT-OT | other | REPAIR | 200 -> 200 | OMIT 6, SUMMARISE 1, KEEP 1 | unrelated 1, safety 1 | yes, see 06 | yes |
| WR-0219 | Pharmacy - Threadworms public advisory | LT-OT | other | REPAIR | 200 -> 199 | OMIT 5, KEEP 2, SUMMARISE 2 | changed 1 | yes, see 06 | yes |
| WR-0220 | Pharmacy - ADR report re Mrs Daniels | LT-OT | other | REPAIR | 198 -> 198 | KEEP 8, OMIT 3 | action-critical 3, safety 2, unrelated 2, task-mandated 1, changed 1 | yes, see 06 | yes |
| WR-0221 | Pharmacy - Mr Sam Grant | LT-OT | other | REPAIR | 200 -> 200 | OMIT 9, KEEP 3, SUMMARISE 2 | unrelated 2, new 1, changed 1 | - | yes |
| WR-0222 | Pharmacy - Scabies outbreak advisory | LT-OT | other | REPAIR | 200 -> 200 | OMIT 9, KEEP 2 | - | - | yes |
| WR-0223 | Pharmacy - Mr Henry Styles (Case notes 1) | LT-OT | other | REPAIR | 199 -> 200 | OMIT 6, SUMMARISE 1 | unrelated 3 | - | yes |
| WR-0224 | Pharmacy - Bicarbonate & Ribose supplement advice | LT-OT | other | REPAIR | 200 -> 200 | OMIT 5, SUMMARISE 5 | unrelated 2, safety 1 | - | yes |
| WR-0225 | Pharmacy - Robert Anderson | LT-OT | other | REPAIR | 197 -> 197 | OMIT 8, KEEP 3, SUMMARISE 2 | changed 1, safety 1 | yes, see 06 | yes |
| WR-0226 | Pharmacy - Thomas Bennet | LT-OT | other | REPAIR | 198 -> 200 | OMIT 10, KEEP 1, SUMMARISE 1 | - | yes, see 06 | yes |
| WR-0227 | Pharmacy - Ellen White | LT-OT | other | REPAIR | 187 -> 187 | OMIT 3, KEEP 1, SUMMARISE 1 | unrelated 1 | yes, see 06 | yes |
| WR-0228 | Pharmacy - Headlice education letter to parents at Riverside Primary School | LT-OT | other | REPAIR | 199 -> 200 | OMIT 12, SUMMARISE 2, KEEP 1 | unrelated 1, new 1, safety 1 | - | yes |
| WR-0231 | Pharmacy - Mr James Davidson | LT-OT | other | REWRITE | 191 -> 200 | KEEP 11, OMIT 7, SUMMARISE 1 | safety 3 | - | yes |
| WR-0233 | Pharmacy - Mrs Alice Ramsey | LT-OT | other | REPAIR | 198 -> 199 | OMIT 10, SUMMARISE 2, KEEP 2 | - | yes, see 06 | yes |
| WR-0035 | Physiotherapy - Mr Oliver Grant | LT-RR | other | REPAIR | 199 -> 199 | OMIT 7, SUMMARISE 4, KEEP 1 | new 1 | - | yes |
| WR-0036 | Physiotherapy - Ms Priya Shah | LT-RR | other | REPAIR | 197 -> 200 | OMIT 3, KEEP 2, SUMMARISE 1 | new 1 | - | yes |
| WR-0037 | Physiotherapy - Ms Laura Mitchell | LT-RR | other | REPAIR | 197 -> 197 | OMIT 4, KEEP 2, SUMMARISE 2 | - | - | yes |
| WR-0038 | Physiotherapy - Mrs Margaret Evans | LT-RR | other | REPAIR | 200 -> 200 | OMIT 5, KEEP 4 | safety 2, unrelated 1, new 1 | yes, see 06 | yes |
| WR-0090 | Physiotherapy - Mr Anthony Miller | LT-UR | other | REPAIR | 200 -> 200 | KEEP 9, OMIT 5, SUMMARISE 1 | action-critical 4, new 3, safety 3 | - | yes |
| WR-0095 | Physiotherapy - Mr Max Wolff | LT-OT | known_treating_doctor | REWRITE | 200 -> 199 | OMIT 13, KEEP 1, SUMMARISE 1 | reader-known 11, unrelated 3 | yes, see 06 | yes |
| WR-0109 | Physiotherapy - Ms Nadia Williams | LT-NM | other | REPAIR | 200 -> 196 | OMIT 6, KEEP 1, SUMMARISE 1 | - | - | yes |
| WR-0118 | Physiotherapy - Ms Sophie Bennett | LT-TR | other | REWRITE | 200 -> 200 | OMIT 5, SUMMARISE 4 | - | yes, see 06 | yes |
| WR-0122 | Physiotherapy - Ms Sharyn Royale | LT-OT | known_treating_doctor | REWRITE | 196 -> 198 | OMIT 9, SUMMARISE 3, KEEP 1 | reader-known 5, unrelated 4, new 1 | yes, see 06 | yes |
| WR-0127 | Physiotherapy - Mr Ryan Cooper | LT-DG | known_treating_doctor | REPAIR | 199 -> 198 | KEEP 4, OMIT 4, SUMMARISE 1 | reader-known 3 | yes, see 06 | yes |
| WR-0146 | Physiotherapy - Mrs Melanie Wright | LT-RR | new_doctor | REPAIR | 200 -> 200 | OMIT 8, KEEP 3 | unrelated 4, new 2, task-mandated 1 | yes, see 06 | yes |
| WR-0194 | Physiotherapy - Mrs Doris Abrams | LT-RR | known_treating_doctor | REPAIR | 192 -> 194 | OMIT 5, KEEP 4 | reader-known 3, unrelated 3, action-critical 1, new 1 | - | yes |
| - | Podiatry - Other Letters - Peter Evans | LT-OT | other | REPAIR | 200 -> 200 | OMIT 3, SUMMARISE 1, KEEP 1, N 1 | unrelated 1 | - | yes |
| - | Podiatry - Discharge - Adam Patel | LT-DG | known_treating_doctor | REPAIR | 200 -> 199 | OMIT 10, N 1 | reader-known 7 | yes, see 06 | yes |
| - | Podiatry - Urgent Referral - Linda Chen | LT-UR | other | REPAIR | 198 -> 199 | OMIT 5, KEEP 5 | unrelated 1, action-critical 1, safety 1 | yes, see 06 | yes |
| - | Podiatry - Transfer - Margaret O'Neil | LT-TR | other | REPAIR | 199 -> 200 | KEEP 6, OMIT 2, SUMMARISE 1 | unrelated 1 | - | yes |
| - | Podiatry - Routine Referral - George Wilson | LT-RR | new_doctor | REPAIR | 200 -> 199 | KEEP 6, OMIT 3 | unrelated 1, action-critical 1 | yes, see 06 | yes |
| WR-0053 | Radiography - George Halloran | LT-UR | known_treating_doctor | REPAIR | 197 -> 184 | OMIT 9, KEEP 2 | reader-known 7, unrelated 3, new 1, safety 1 | yes, see 06 | yes |
| WR-0054 | Radiography - Eleanor Whitfield | LT-RR | known_treating_doctor | REWRITE | 199 -> 185 | OMIT 8, SUMMARISE 2, KEEP 2 | reader-known 8, unrelated 2 | - | yes |
| WR-0055 | Radiography - Joan Patterson | LT-UR | other | REPAIR | 198 -> 200 | OMIT 6, KEEP 2 | unrelated 3, new 1 | yes, see 06 | yes |
| WR-0135 | Radiography - Daniel O'Connor | LT-RR | known_treating_doctor | REPAIR | 200 -> 200 | OMIT 8, KEEP 2 | reader-known 6, unrelated 3, new 2, safety 2 | - | yes |
| WR-0204 | Radiography - Patricia Nguyen | LT-RR | known_treating_doctor | REWRITE | 195 -> 192 | OMIT 10, KEEP 2 | reader-known 5, unrelated 3, safety 1 | yes, see 06 | yes |
| - | Speech Pathology - Discharge - Alice Brown | LT-DG | other | REPAIR | 200 -> 197 | OMIT 5, KEEP 4 | unrelated 2, reader-known 2, changed 1, safety 1 | yes, see 06 | yes |
| - | Speech Pathology - Transfer - Noah Ahmed | LT-TR | new_doctor | REPAIR | 199 -> 199 | OMIT 4, KEEP 4, SUMMARISE 1 | unrelated 1, new 1 | - | yes |
| - | Speech Pathology - Routine Referral - Robert King | LT-RR | new_doctor | REPAIR | 199 -> 199 | OMIT 4, KEEP 3, SUMMARISE 1 | unrelated 1 | - | yes |
| - | Speech Pathology - Urgent Referral - Elena Rossi | LT-UR | new_doctor | KEEP | 197 -> 197 | OMIT 5, KEEP 4 | unrelated 1 | - | yes |
| - | Speech Pathology - Other Letters - James Foster | LT-OT | other | REPAIR | 200 -> 199 | OMIT 6, KEEP 2, SUMMARISE 1 | unrelated 2, reader-known 1 | - | yes |
| WR-0006 | Medicine - Dr Ross McIntyre | LT-DG | new_doctor | REPAIR | 200 -> 200 | KEEP 1 | safety 1 | yes, see 06 | yes |
| WR-0104 | Medicine - Mr Trevor Evans | LT-RR | known_treating_doctor | REPAIR | 199 -> 187 | OMIT 2 | reader-known 2, changed 1 | yes, see 06 | yes |
| WR-0130 | Medicine - Sylvia Meadows | LT-DG | known_treating_doctor | REPAIR | 197 -> 183 | OMIT 5 | reader-known 5, changed 1 | - | yes |
| WR-0015 | Nursing - Miss Cassandra Kinser | LT-RR | known_treating_doctor | REPAIR | 199 -> 194 | OMIT 2, KEEP 1 | reader-known 2, unrelated 1, action-critical 1 | - | yes |
| WR-0025 | Nursing - Mr Pitman | LT-RR | known_treating_doctor | REPAIR | 196 -> 200 | OMIT 5, KEEP 2 | reader-known 5, new 2, unrelated 1, action-critical 1 | yes, see 06 | yes |
| WR-0075 | Nursing - Mr James Andresen | LT-DG | known_treating_doctor | REPAIR | 193 -> 189 | OMIT 4, KEEP 1 | reader-known 4, changed 4, new 1 | yes, see 06 | yes |
| WR-0077 | Nursing - Julia Montoa | LT-RR | unclear | REPAIR | 196 -> 200 | KEEP 2, OMIT 2 | repetitive 2, action-critical 1 | yes, see 06 | yes |
| WR-0211 | Nursing - Alisha John | LT-RR | unclear | REPAIR | 196 -> 200 | KEEP 2, OMIT 1 | action-critical 1 | yes, see 06 | yes |

## Where the full text is

On the working machine, in the shared notes folder of this audit (`writing-gp-audit\`): `02-before-after-full.md` (original letter, final letter, changes and the background table per task), `originals-all-223-2026-11-04.json` (every original answer, for rollback) and `source-rows-before-fixes.json` (the case-note rows before the approved source fixes).

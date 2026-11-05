# OET Online Reading Tests 1-6: corrections of 3 Nov 2026 (QA report)

Owner academic handover of 3 Nov 2026, "OET Online Reading 1-6 FINAL Developer Handover" (release `OET-ONLINE-READING-1-6-2026-11-03`,
30 specified corrections, 252 answer keys), implemented and verified in production on 3 Nov 2026, 20:40-22:40 UTC (4 Nov local time).
E2 tests (Atlas 11-15) were not touched: 0 E2 question rows changed, and the collection's E2 pages were not edited.

**Status: done and verified.** Full production verification run `41727876988`: **2,691 checks passed, 0 failed**; final read-back of the end state, run `41731569567`: **1,827 checks passed, 0 failed** (section 7).

## 1. Test mapping (production)

| OET Online | Atlas sample | Production paper | Paper id |
|---|---|---|---|
| Test 1 | 16 | Atlas Practice Series 16 — Assessing pain | `f0fbc15366f545c9a98874941a081dec` |
| Test 2 | 17 | Atlas Practice Series 17 — Overweight and obese children | `d9fc1487a7304334805651b26d87e271` |
| Test 3 | 18 | Atlas Practice Series 18 — Snakebite in children | `e085f7ab3f0d48ecbdcd53028018810c` |
| Test 4 | 19 | Atlas Practice Series 19 — Hashimoto's thyroiditis | `5e4fc44714cc452e91c3f4428bc42194` |
| Test 5 | 20 | Atlas Practice Series 20 — Vitamin C deficiency | `0190f7b6a7264a4aacb97081970c76c3` |
| Test 6 | 21 | Atlas Practice Series 21 — Dengue fever | `f9a5adf2ba08485aaa8844e3a7a72aa4` |

Each paper is 20/6/16 = 42 questions (252 in total). Part C questions are numbered 7-22 as on the candidate paper.

## 2. Discrepancies flagged and the owner's rulings (4 Nov 2026)

| Item | What was found | Ruling |
|---|---|---|
| Test 1 Q17, Test 4 Q15 | The 3 Nov keys (B, B) reverse keys approved on 26 Oct (A, C). Not among the 30 patches. | Use the 3 Nov package. |
| Test 4 Q7 | The handover says "keep letter A"; the live key was D (26 Oct). | A, with options A and D rewritten. |
| Test 3 Q10 | "clinical toxicology" was live as an accepted answer (26 Oct). | No longer accepted. |
| Answer-key PDFs | The six files carry internal wording ("developer handover", "Internal academic correction handover"). | Candidates get a clean copy with the same 252 answers. |
| Test 3 Q16 | Marking is exact-match; one past answer added the flowchart's later timings. | Credited; such answers are accepted. |
| Test 5 Q21 | The original paper underlines a different "they" (the one meaning migraines). | Package key C; the mark moves to "They also make it...". |
| Test 3 B Q2, Test 6 B Q4 | Two replacement options did not follow their stems grammatically. | Linking words added ("they ...", "advise that ..."); meaning and keys unchanged. |

## 3. Question-bank changes (35)

Source of truth: `scripts/reading/online-1-6-corrections-2026-11-03.json` (old and new wording of every item). All 35 were live-verified.

| Test | Questions changed | What |
|---|---|---|
| 1 | A8, A15, B2, C10, C17, C18, C21, C22 | A8 new stem, key "physiological and behavioural tools" (both types; order and spelling variants accepted); A15 key "physiological", "clinical" accepted; B2 new stem and options; C10, C21, C22 option rewritten; C17 key B; C18 new stem (highlighted "they") |
| 2 | A12, A16, B2, C8 | A12 key "complications"; A16 evidence record "food intake" (key was already right); B2 new stem and options; C8 option C rewritten |
| 3 | A10, A11, A13, A15, A16, B2, B5 | A10 "clinical toxicology" removed; A15 Brown / brown snake / a brown snake bite accepted; A16 1 hour plus qualified forms accepted; B2 options A and C; B5 new stem and options (key C); A11, A13 display wording only |
| 4 | A12, A13, A14, A17, A20, C7, C15 | A13 new question, key 90%; A20 new question, key 200; C7 options A and D, key A; C15 key B; A12, A14, A17 display wording only |
| 5 | A8, C14, C15, C21 | C14 new stem and options (key B); C15 options A and B, key B; C21 option C "Anxiety and depression.", key C; A8 display wording only |
| 6 | A9, A15, B4, C7, C8 | A9 new stem ("nausea and weight loss" also accepted); B4 option C; C7 option B; C8 new stem and options (key C); A15 display wording only |

"Display wording only": the live primary answer now reads exactly as the 3 Nov key; the previous wording stays accepted, so no mark changes.
Test 2 Q11, C15, C16 were already correct live. Test 6 Q17's NSI typo was fixed in the question paper and stored text (the key NS1 ELISA was already live).

## 4. Past attempts re-marked (previously issued scores corrected)

Governed re-mark jobs (old key snapshot, new key snapshot, reason, audit) plus the platform's variant re-mark for newly accepted answers.
**No score went down.** Candidates are anonymised by a short hash; "QA" is the learner QA account.

| Attempt | Candidate | Test / scope | Before | After | Why |
|---|---|---|---|---|---|
| 438e0589 | a6c06a | Test 1 Part A | 10/20 | 11/20 | "FLACC" on the original Q8 stem (legacy credit) |
| 46b1bdf8 | 56957e | Test 1 full | 30/42 (350, B) | 31/42 (363, B) | Q8 "physiological and behavioural tools" |
| 09e3f3c2 | 56957e | Test 1 full | 21/42 (245, C) | 23/42 (268, C) | Q8 as above; B2 "C" on the original stem (legacy credit) |
| ff5dc7b3 | QA | Test 1 Part C | 6/16 | 7/16 | C17 key B |
| 917ab5d9 | a6c06a | Test 2 Part A | 9/20 | 10/20 | Q12 "complications" |
| 2a4b2b2b | 56957e | Test 2 full | 31/42 (363, B) | 32/42 (375, B) | Q12 |
| cbec96e1 | a6c06a | Test 2 full | 24/42 (280, C) | 26/42 (303, C+) | Q12; B2 "B" on the original question (legacy credit) |
| 1907479d | QA | Test 2 Part B | 2/6 | 3/6 | B2 "B" (legacy credit) |
| 10eba482 | a6c06a | Test 3 Part A | 3/20 | 4/20 | Q15 "Brown" |
| 6422ee3b | 56957e | Test 3 full | 31/42 (363, B) | 32/42 (375, B) | Q16 "after 1 hour, then 6 and 12 hours post bite" |
| a383931a | 56957e | Test 4 Part C | 11/16 | 12/16 | C7 "A" |

Note: a governed re-mark grades the whole attempt with the live keys plus its one override, so on 09e3f3c2 and cbec96e1 the later key-fix
job graded B2 with the live key again (about 20 minutes). A legacy-credit pass (`--legacy-credits`, run `41725684569`) restored both; the
table shows the final scores.

## 5. Question papers and downloads replaced

Candidates fetch every file through `/v1/media/{id}/content` (signed-in, entitlement-checked, `Cache-Control: private, no-store`, never
cached by the service worker), so there is no CDN or offline copy to purge; the mobile and desktop apps load the same web app and API.
Replaced files are kept (data is never deleted) but are no longer linked: a learner request for each of them is refused (14 checks).

| Part | Old file (media id) | Corrected file (media id) |
|---|---|---|
| Test 1 A | `c4c9077aa711418386a4512e6ea8b028` | `30f5dc418dd84ca6a4c00c626940c5c2` |
| Test 1 B | `c27f8fcb27f94bee9d469bade4e0e9ed` | `752f497d733b44869d5e6924191cfb1a` |
| Test 1 C | `90e574bd7db242e3bb711096919f06c5` | `ec00338bf23743aa879c533ebf03d7a1` |
| Test 2 B | `cfd8e756aa314f80a022308bff205f48` | `c1f0a4683a10408d938bcbd29eb92c61` |
| Test 2 C | `91cc017f186a4603ad2c4ef45d0ca742` | `2b4ca842ba6d41fb85cf656f4393e2b9` |
| Test 3 B | `31cc3e43418a481d90c32cac90ce47b2` | `412d7a49d4ea42dfa5a8c5c068333008` |
| Test 4 A | `5da5c9f44c934eeabaa876ec4d0d67f5` | `d4a41f16db2a4e43a262b46120d592ad` |
| Test 4 C | `a67c051716f24b2089f0b9457e7735f5` | `3e5f6c4fd4004044af6ddf02e2e6deab` |
| Test 5 C | `9ae77e759f36494aad59f7cf225d5c04` | `763935a70c864f8699fb5e5f49fbeeef` |
| Test 6 A | `13586a03dd3e419eab2670ef3a74a5d5` | `ca98a78821184e0fbcfa21ac3b2faeb4` |
| Test 6 B | `87763c60595c4d7bb4303d6776375996` | `90ba402b8bbb43de80c65ee342e48c51` |
| Test 6 C | `e9507c8fb09d4825b5bc19da8bc93750` | `526efa0cc1704b67b3460cac0f88fa21` |
| Materials > Reading > Jahshan > "Reading Jahshan OET Collection" (`mfl_55bf77518b544ac0a3eb0d952ced389f`) | `b3c19d8b82be45f998c7fecc820402b1` | `8de5c3e9fba642fb98576e5baa76a8be` (same 554 pages and bookmarks; the same page edits; key pages 346-347, 365-366, 383-384, 403-404, 422-423, 440-441 replaced) |

New downloads in the same Materials folder (published): "OET Online Reading Test N - Answer Key (corrected 3 Nov 2026)", N = 1-6
(material files `mfl_355e071f…`, `mfl_789efa3c…`, `mfl_72d1dea0…`, `mfl_33e60d4d…`, `mfl_39cb1949…`, `mfl_4c42e31c…`).

On a scanned page the old wording was removed from the image itself (not covered) and the page was flattened again, so the platform's own
reading of the page sees only the new wording. The passage word a pronoun question asks about is highlighted (Test 1 Q18; Test 5 Q21, whose
old underline was removed from the other "they"). Every edited page is shown before and after in the delivery folder.

## 6. Source Evidence & Reasoning

The page text of every replaced paper was stored again (platform reading plus the page-image reading, as on 27-28 Oct; runs `41725976108`,
`41727416110`, `41731225294`). 34 reviewed panels were written for the changed questions (`scripts/reading/reviewed-panels-online-1-6-*.json`) and all
34 passed the server's checks with no override (runs `41726524233`, `41727692326`). Every paper shows 42 of 42 validated panels.

One item needed a second pass: the corrected Test 6 Part C scan was read by the platform as page labels only, and the first page-image pass
skipped its page 7, so about 20 minutes after the first verification the background worker held the unchanged panel of Test 6 Q22
(`source_text_incomplete`). The part was read again from all pages (a comparison of the old and new text of all 12 replaced parts found no other
gap) and the panel was restored with its previous wording, passing every check (run `41731423102`).

## 7. 252-question production verification (run `41727876988`, 3 Nov 2026 22:17 UTC)

Admin read-back plus the learner QA account answering real part-practice attempts (A, B and C of each test, four rounds: the key, then three
rounds of accepted alternatives, the retired or known-wrong answers of the handover's disputes, and every distractor). Result: **2,691 / 2,691**.

| Check | Count |
|---|---|
| Graded answers marked as expected (313 must be right, 695 must be wrong) | 1,008 |
| Live key = 3 Nov 2026 key | 252 |
| Correct answer shown after submission | 252 |
| Source Evidence & Reasoning shown after submission | 252 |
| No key-only wording reaches the candidate | 252 |
| Review shows the corrected stem | 252 |
| Stem / options / accepted answers exactly as specified | 105 |
| Review lists every question of the part; totals (raw score, correct count, maximum) | 72 + 72 |
| Question papers: one primary, the corrected one, candidate can open it | 48 |
| New wording read on the published paper; replaced wording no longer read | 40 + 40 |
| NS1 on the Test 6 table, NSI gone | 1 |
| Replaced files refused to candidates; new downloads served | 14 + 7 |
| Paper structure (readable, 20/6/16, published); 42/42 panels per paper | 18 + 6 |

Final read-back of the end state after the Test 6 Q22 fix (run `41731569567`, 22:36 UTC, the same checks with one graded round, the key): **1,827 / 1,827**;
42 of 42 panels on all six papers; API and web health OK.

The legacy disputes the handover lists were reproduced: FLACC (now wrong on the new stem), physiological / clinical (both right),
complications vs complication, food intake vs poor intake, clinical toxicologist vs clinical toxicology, Brown / brown snake.
**Correction (5 Nov 2026):** that four-round run never submitted FLACC or "adjusted"; only the 5 Nov run (section 10) did.

## 8. Limits, and what was not done

- Learners' saved highlights attach to a question-paper file. None existed on any replaced paper (0 rows, checked in production), so none were lost.
- On scanned pages the new wording is set in a close sans-serif font (Open Sans) at the measured size; it is near, not identical, to the original screenshot font. See the before/after file.
- The pages were checked as rendered images; no check was made on a physical phone or desktop app (they load the same files).
- The handover's internal wording stays in the six original key PDFs it shipped with; candidates get the clean copies only.

## 9. Evidence

Tooling (manual dispatch only; no model is called): `scripts/reading/apply-online-1-6-corrections.mjs`, `patch-online-1-6-pdfs.py`,
`verify-online-1-6.mjs`, workflow `reading-online-1-6.yml`. Runs: PDFs and downloads `41722436035`; question bank `41723927679` and
`41724883544` (re-marks); legacy credits `41725684569`; page text `41725976108`, `41727416110`, `41731225294`; panels `41726524233`, `41727692326`,
`41731423102`; verification `41727876988`; final read-back `41731569567`. This is a content release: no application code or image changed, so there is no new deploy tag (tooling commits end at `8ec99cd4f`). Delivery folder (not committed): `Reading Online 1-6 delivery 2026-11-04/` — this report, before/after of every
edited page, the 12 corrected question papers and the 6 answer keys exactly as published, and the verification results file.

## 10. Final regression, 5 Nov 2026 (run `41945336088`: 3,669 passed, 0 failed)

The same package was sent again (0 differences in the 252 answers; live wording matches its 30 patches). Live release during the run: `0f08d5e18`.
Fixed: Test 6 Q10 quoted the old NSI typo; Test 6 Q4 and Q10 and Test 5 Q2 and Q10 carried a stray "(; )" (manifests `reviewed-panels-online-1-6-d/e-2026-11-05.json`, no override, answers unchanged).
The tool now submits every accepted alternative and known wrong answer (1,668 graded: 444 right, 1,224 wrong) and records the SHA-256 of each served file (25 of 25 equal the stored hash).
Unchanged: the 11 corrected scores; E2 (0 edits since 1 Nov); no real candidate has sat these papers since the correction.

**6 Nov 2026:** the owner ruled Test 6 Q17 "pcr and NSI" (attempt `565df70a`) stays incorrect, no re-mark. The Test 2 key was re-issued with space between Q19 and Q20, standalone and on collection pages 365-366 (`patch-online-1-6-pdfs.py --reissue-test-2-key`, run `42099252394`; key `285b13cf...` -> `e252a312fa8f4d4b9d07541dc9b0eae9`, collection `8de5c3e9...` -> `94a0e67d52fb491088d82ce2108b6caf`). Read-back run `42099836211`: 2,081 passed, 0 failed.
The owner did the manual visual check of Test 6 Part C Q8, its results screen and the Test 2 key download by hand and reported it clean the same day (no screenshots or device list recorded).
**Status: all six tests signed off across Computer-Based exams and downloadable materials, 6 Nov 2026.**

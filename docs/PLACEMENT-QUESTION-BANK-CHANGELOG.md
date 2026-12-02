# Placement question bank corrections: bank-corrections-1

Version: `bank-corrections-1`  
Date: 2026-12-02  
Scope: content data only, under `backend/src/OetLearner.Api/Data/Placement/` (the General English placement item bank: seed files and the five content packs). No `.cs`, `.ts` or `.tsx` file was touched.

> **Reviewer statement (applies to every change in this document).** Prepared and independently re-checked by an AI content reviewer; a qualified human content reviewer sign-off is still required. No human expert has reviewed any change recorded here, and this document must not be read as saying so.

**Status: not tested - owner QA.** Nothing was built, run or loaded by the engine (local compute is not allowed for this work). The checks described in section 9 were run by a small script that applies the pack validator's rules; the deployed validator itself has not yet read these files.

**Answer keys are not repeated here.** The keys and their rationales live in the server-only `seed/RESTRICTED_answer_keys.json` and in the `keys` block of each pack. This document names which option text changed and, where the text of a key itself changed (section 4) or a key was part of the brief (section 3), says so. It does not list the keyed answer of every item, so it does not become an answer sheet if the repository is ever public.

## 1. Summary

| What | Count |
|---|---|
| Option texts changed | 170, in 69 items (3 mandated items, 2 key-text items, 64 distractor-only items) |
| Item stems changed | 1 (LS-B2-08) |
| Writing prompts changed | 1 (WRT-C1C2-2) |
| Seed answer keys that gained a rationale (were `null`) | 84 (42 Reading + 42 Listening) |
| Existing key rationales rewritten or corrected | 8 (5 seed keys, 3 pack keys) |
| Key `answer_text` updated to follow a corrected key option | 2 (RD-PRE-02, RD-A2-01) |
| Distinct item ids with at least one change | 115 |
| JSON leaves that differ from the previous files (all files together) | 266 |
| **Wrong keys found** | **None.** The preparing reviewer read every keyed option against its passage or script and found it to be the single best answer; for the 69 items whose options changed, a second AI reviewer answering blind (without the key) chose the keyed option on 69 of 69. Two key option TEXTS were corrected, one because part of the wording was not supported by the passage and one because it was above the level of the item (section 4); their option ids are unchanged. |
| Items, option ids, bands, stimulus ids, option counts, routing/locator fields | Unchanged. |
| Pack `version` strings | Not bumped (see section 10). |

Effect on the objective Reading and Listening items (seed + packs, 140 items): the key was strictly the longest option in 74 items (53%) and is now in 47 (34%); the mean ratio of key length to average distractor length moved from 1.24 to 1.05; items where the key is at least 1.35 times the average distractor went from 43 to 3.

## 2. Files edited and hashes

Hash rule: SHA-256 of the file bytes with every carriage return removed (`tr -d '\r' < file | sha256sum`), as in `seed/manifest.json` and `packs/index.json`. Formatting is preserved as it is in the working tree: seed files keep CRLF, pretty-printed JSON and no trailing newline; pack files keep LF, one item object per line and a trailing newline; no `\u` escapes were introduced (git normalises line endings on commit; the hash ignores them).

| File | Previous SHA-256 | New SHA-256 | Recorded in |
|---|---|---|---|
| `seed/RESTRICTED_answer_keys.json` | `e1d6f3b87301a948ea602240c617d82d1018785b28b87f28d35a8fa15be983b6` | `3b5b325fea7a993cc0c3e8b54135fdf0546d7dc6c8470f7ef7ff9e709d617fa9` | `seed/manifest.json` |
| `seed/language_systems.json` | `427913579dac24deaffe45f8dcc3f39dcc79839036456a7c3e58376a15bc9d98` | `604d56f2cb5c24e66225b9036a28c6c72413d28113ae0a23b13f43d6249a8b06` | `seed/manifest.json` |
| `seed/listening.json` | `6413b7df9229d90fa650a6f656bbdcadd9cd6fef1bb550b4bf238f75bb187f76` | `1868dcc31b476dcec19f56468cf40fd47f0d7115a70a3538ed95a7b520b6b619` | `seed/manifest.json` |
| `seed/reading.json` | `20f3ee55fb82954d590826180d7a4d42aac4a56b028c6d00eea7a13f6c4dad64` | `2b9be21deaf58469128e4f01ad08d0105d47527af115918cdfe95db5855072aa` | `seed/manifest.json` |
| `seed/writing_tasks.json` | `f7aaf8db0af4ad096120ad923d23253761792914885a2b856e74326dfecbd1d7` | `7b332dddefa96df459a9bd792d56bc7d032280ab71c5876b9fe7e5e8b334e312` | `seed/manifest.json` |
| `packs/ls-blueprint-1.json` | `e7009c9dabac66db6da03370e190616f9442746ac7b2d16c27d3a30fca7a6895` | `dd5fd707263ad8fde62f8568e2ac8cc49e04c0db33a4e0f75b06cd21f036d37d` | `packs/index.json` |
| `packs/rd-parallel-1.json` | `db1bb7b24bf775c8a3c102f9b819389d17d7084e595cf62fcb489c37cd04d8a7` | `c5fa83f4eb1d234f36a64933e1c68fdc3571212dea4ea3ce09e58fb28e39a740` | `packs/index.json` |

`seed/manifest.json` (5 hashes updated) and `packs/index.json` (2 hashes updated) are themselves edited files; neither is hashed. Unchanged and re-hashed as a check: `seed/speaking_tasks.json`, `packs/lsn-parallel-1.json`, `packs/spk-form-b.json`, `packs/wrt-form-b.json` and the other seed files.

## 3. Mandated corrections

Reviewer: AI content reviewer (independently re-checked); human sign-off required.

### LS-P1-B2-04 (`packs/ls-blueprint-1.json`)

Stem: She said to us: "You must submit it by Friday." She told us that we ___ it by Friday.

| Option id | Before | After | |
|---|---|---|---|
| `opt_p1_0108` | must to submit | had submitted | changed |
| `opt_p1_0109` | had to submit | had to submit | key, unchanged |
| `opt_p1_0110` | should to submit | were submitting | changed |
| `opt_p1_0111` | would to submit | might submit | changed |

Rationale before: In reported speech must becomes had to; must to submit, should to submit and would to submit are ungrammatical.

Rationale after: In reported speech the obligation expressed by must becomes had to. 'Had submitted' reports a finished action, 'were submitting' an action in progress and 'might submit' only a possibility, so none of them keeps the meaning of must.

- `opt_p1_0108`: Ungrammatical 'must to submit' was a give-away; replaced by a grammatical form that fails on meaning (a finished action, not an obligation).
- `opt_p1_0110`: Ungrammatical 'should to submit' was a give-away; replaced by a grammatical form that fails on meaning (an action in progress, not an obligation).
- `opt_p1_0111`: Ungrammatical 'would to submit' was a give-away; replaced by a grammatical form that fails on meaning (a possibility, not an obligation). 'must submit' was deliberately not added because it is acceptable in informal reported speech.

### LS-P1-A2-01 (`packs/ls-blueprint-1.json`)

Stem: This is ___ film I have ever seen.

| Option id | Before | After | |
|---|---|---|---|
| `opt_p1_0040` | better | better | unchanged |
| `opt_p1_0041` | the most good | the better | changed |
| `opt_p1_0042` | the best | the best | key, unchanged |

Rationale before: A superlative is needed with ever; best is the irregular superlative of good, and the most good is not used.

Rationale after: The film is compared with every film the speaker has ever seen, so a superlative is needed, and 'the best' is the irregular superlative of 'good'. 'Better' is a comparative without the article, and 'the better' compares only two things.

- `opt_p1_0041`: 'the most good' is not English and was a give-away; 'the better' is a real form that fails because it compares only two things, not 'every film I have ever seen'.

### RD-B2-02 (`seed/reading.json`)

Stem: Which statement best reflects the writer's position?

| Option id | Before | After | |
|---|---|---|---|
| `opt_eb187fda97` | The scheme clearly succeeded everywhere | The scheme has largely succeeded and needs little more study | changed |
| `opt_84a82a33ae` | The scheme shows promise but evidence is still incomplete | The scheme shows promise but evidence is still incomplete | key, unchanged |
| `opt_3990ee30a2` | The scheme failed because parking was reduced | The scheme seems to have hurt more businesses than it helped | changed |
| `opt_17735a65ca` | The city should remove all seating areas immediately | The scheme is probably too unpopular to be worth keeping | changed |

Rationale: added in the keys file (it was `null`; see section 6). Option lengths are now 57-62 characters.

- `opt_eb187fda97`: Key was the only hedged option and the distractors used extreme words ('clearly ... everywhere', 'all ... immediately', 'failed'); all four options now carry similar hedging and length (57-62 characters).
- `opt_3990ee30a2`: Same defect as above; the new wording is hedged and wrong because the surveys say the effect on businesses 'varied greatly by street'.
- `opt_17735a65ca`: Same defect as above; wrong because the seating areas were highly used and the city kept the scheme.

## 4. Key option text corrected (read this section)

No keyed answer was changed to a different option: the **key option id is unchanged** in both items. The wording of the keyed option was corrected because part of it was not supported by the passage, or because it made the key a give-away. `answer_text` in the keys file was updated to match. Reviewer: AI content reviewer (independently re-checked); human sign-off required.

| Item | File | Before (key text) | After (key text) | Reason |
|---|---|---|---|---|
| RD-PRE-02 | `seed/reading.json` | A restriction | A rule | 'A restriction' is vocabulary well above Pre-A1 and made the key the longest option (1.5x). 'A rule' means the same for 'STAFF ONLY'. Key option id unchanged; answer_text updated. |
| RD-A2-01 | `seed/reading.json` | Beginners as well as experienced learners | People who are new to photography | Key said 'Beginners as well as experienced learners', but the notice only says 'Beginners are welcome'; nothing about experienced learners is stated, so part of the key was unsupported. Key option id unchanged; answer_text updated. |

## 5. Distractor and option-text changes

One row per item. The third column holds both what was wrong and why the new wording is right, because each defect was recorded together with its fix. The measured column compares the key length with the average distractor length (ratio), the number of distractors containing an absolute word (always, never, only, all, every ...) and whether the key was the only hedged option; it is shown for Reading and Listening items only. Reviewer for every row: AI content reviewer (independently re-checked); human sign-off required. Rows marked "second blind check" were reworded after the first independent check and were checked blind a second time (section 7).

### Seed Reading (`seed/reading.json`)

| Item | Band | What was wrong and why the change is right | Before -> after (option text) | Measured before -> after | Reviewer |
|---|---|---|---|---|---|
| RD-PRE-03 | Pre-A1 | Key was the longest option by 1.7x; distractors lengthened to a similar size and kept on topic (transport places). | `opt_48ec34de37`: "Airport" -> "Train station"<br>`opt_d697d17811`: "School" -> "Hospital" | ratio 1.69 -> 1.05; absolute-word distractors 0 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| RD-A2-05 | A2 | Key was the longest option by 1.6x; distractors lengthened. B stays a later step, so it still fails on the word first. No meeting is mentioned in the email. | `opt_5e93deb63a`: "Wait for a Friday reply" -> "Wait for the reply on Friday"<br>`opt_043e6cfdc8`: "Arrange a Monday meeting" -> "Arrange a meeting with the manager" | ratio 1.57 -> 1.19; absolute-word distractors 0 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| RD-B1-01 | B1 | Key was 1.5x longer than the distractors and 'no internet access' was an extreme claim; distractors lengthened and made less absolute. A residual concern is logged in 7.3. | `opt_5f17f365b5`: "Employees had no internet access" -> "Employees had poor internet access at home"<br>`opt_9d4aed2f2c`: "Managers cancelled the projects" -> "Managers cancelled several of the projects"<br>`opt_8ee8b7b33d`: "The company reduced working hours" -> "The company cut the number of working hours" | ratio 1.50 -> 1.13; absolute-word distractors 1 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| RD-B1-05 | B1 | Key was 1.9x the average distractor and the only hedged option; distractors now come from other parts of the text and are the same size. (Tempting because it is in the first sentence, but wrong because This points back to the sentence before it). A residual concern is logged in 7.3. | `opt_f90b17b146`: "The need for complex projects" -> "The need for long sessions on complex projects"<br>`opt_3d017dde8c`: "The length of the break" -> "The suggestion that breaks should be long"<br>`opt_6d71f80fbb`: "The number of students" -> "The belief that longer study is better" | ratio 1.91 -> 1.13; absolute-word distractors 0 -> 0; key only hedged yes -> yes | AI content reviewer (independently re-checked); human sign-off required |
| RD-B1-06 | B1 | Distractors depended on 'never' and 'always' to be wrong, and the key was the only hedged option; rewritten so they are wrong because the text says long sessions are 'not useless' and that a break can help. | `opt_f472964a86`: "Why students should never study for long periods" -> "Why students should avoid long study sessions"<br>`opt_588a2cc350`: "Why breaks always reduce learning" -> "Why breaks tend to reduce learning" | ratio 1.21 -> 1.23; absolute-word distractors 2 -> 0; key only hedged yes -> no | AI content reviewer (independently re-checked); human sign-off required |
| RD-B2-01 | B2 | Two distractors depended on extreme words ('All', 'completely'); rewritten so they are wrong because the text does not say this. (The text only says critics worried about parking). | `opt_8013a63584`: "All local businesses opposed the plan" -> "Local businesses opposed the plan"<br>`opt_a3771d3189`: "Parking demand disappeared completely" -> "Parking shortages became a serious problem" | ratio 1.06 -> 1.05; absolute-word distractors 2 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| RD-B2-03 | B2 | Key sentence was 1.5x longer and the distractors used 'always', 'any' and 'Most'; distractors lengthened and on topic but none describes flexibility, so none can follow 'This flexibility'. | `opt_7f54e4febf`: "Recorded lessons are always shorter than classroom lessons." -> "Recorded lessons are usually shorter than lessons given in a classroom."<br>`opt_c6f7eb5a00`: "Most learners prefer exams at the end of a course." -> "Most learners prefer to take their exams at the end of the course."<br>`opt_b172b29788`: "Teachers should avoid using any live sessions online." -> "Teachers often prefer to avoid live sessions when teaching online." | ratio 1.52 -> 1.21; absolute-word distractors 2 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| RD-B2-06 | B2 | Key was the only hedged option; this distractor is hedged too and is wrong because both reviews find the guide easy to use. A residual concern is logged in 7.3. | `opt_c0bf5d3561`: "In whether the guide is readable" -> "In whether the guide might confuse visitors" | ratio 0.83 -> 0.76; absolute-word distractors 1 -> 1; key only hedged yes -> no | AI content reviewer (independently re-checked); human sign-off required |
| RD-C1-01 | C1 | Three distractors relied on extreme words ('always', 'necessarily', 'every'); rewritten to be wrong because they contradict the text. | `opt_f7b1e6f6c3`: "Technical detail always improves public understanding" -> "Technical detail improves understanding for most readers"<br>`opt_18cf94bf61`: "Longer messages are necessarily more accurate" -> "Longer messages tend to be more accurate than short ones"<br>`opt_b91bda1380`: "Readers should receive every available fact" -> "Readers should receive as many facts as possible" | ratio 1.17 -> 1.03; absolute-word distractors 3 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| RD-C1-05 | C1 | Distractors used 'Every', 'at all' and a bare 'legally required'; key was 1.4x longer. Rewritten to be wrong because the text says the effects are unequal. | `opt_7989eb7651`: "Every team receives the same outcome" -> "Each team gets equal results in practice"<br>`opt_c4ba55795d`: "The policy is legally required" -> "The policy has been checked for legal fairness"<br>`opt_d98e10d18e`: "Managers have no discretion at all" -> "Managers are not allowed to adapt the policy" | ratio 1.44 -> 1.11; absolute-word distractors 2 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| RD-C1-06 | C1 | Key was 1.6x longer and the only hedged option; distractors used 'entirely' and 'every'. Rewritten to the same length and wrong because the author keeps common principles. A residual concern is logged in 7.3. | `opt_55a940290c`: "Abandon organisation-wide policies entirely" -> "Replace organisation-wide policies with team-level rules"<br>`opt_c2c2a4676a`: "Apply identical procedures to every team" -> "Require the same detailed procedures in each team and department"<br>`opt_79a4f449d4`: "Let each employee design a personal policy" -> "Let each employee decide how the policy applies to them" | ratio 1.63 -> 1.17; absolute-word distractors 2 -> 0; key only hedged yes -> yes | AI content reviewer (independently re-checked); human sign-off required |
| RD-C2-01 | C2 | Key was 2.4x the average distractor. D ('all selection is manipulative') was also arguably something the writer rejects, giving a possible second answer; all three distractors are now things the writer accepts. | `opt_5ab0f1155f`: "That attention is limited" -> "That human attention is limited when options are many"<br>`opt_f8d75b69fd`: "That users have interests" -> "That users have interests that systems should respect"<br>`opt_4348eefa64`: "That all selection is manipulative" -> "That showing some options and not others is unavoidable" | ratio 2.36 -> 1.23; absolute-word distractors 1 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| RD-C2-02 | C2 | Key was 1.9x longer and distractors used 'proves' and 'impossible'; lengthened and softened. | `opt_4e8a7708c7`: "It proves recommendation systems are harmless" -> "It makes users feel more in control of the choices they make online"<br>`opt_4f9f2cc29d`: "It shows users prefer simple explanations" -> "It reflects how users prefer simple explanations of technology"<br>`opt_4776398e8c`: "It suggests transparency is impossible" -> "It suggests that transparency is not realistic for such systems" | ratio 1.86 -> 1.20; absolute-word distractors 1 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required (second blind check) |
| RD-C2-03 | C2 | Key was 1.8x longer; distractors lengthened and rewritten as points on which both commentaries agree. | `opt_358837c5db`: "Whether language changes at all" -> "Whether everyday language use changes over a period of time"<br>`opt_bb6e02a6d6`: "Whether dictionaries should contain words" -> "Whether dictionaries should take account of how words are used"<br>`opt_e2784c1b58`: "Whether people use language differently across contexts" -> "Whether people use language differently in different contexts" | ratio 1.84 -> 1.29; absolute-word distractors 1 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| RD-C2-04 | C2 | Distractors used 'ignore', 'Any ... every' and the key was the only hedged option; rewritten to similar length and hedging. (This is the view Commentary B rejects). A residual concern is logged in 7.3. | `opt_894b931636`: "Formal dictionaries should ignore everyday language" -> "Formal dictionaries should give relatively little weight to everyday usage"<br>`opt_c3a3c6cc91`: "Any frequent expression is appropriate in every context" -> "Frequency alone is enough to settle whether an expression is appropriate"<br>`opt_d0b3429d05`: "Language change should be prevented where possible" -> "Language change should be resisted in formal publications and textbooks" | ratio 1.31 -> 0.94; absolute-word distractors 2 -> 0; key only hedged yes -> yes | AI content reviewer (independently re-checked); human sign-off required (second blind check) |
| RD-C2-05 | C2 | Distractors used 'always', 'any', 'proves' and the key was the only hedged option; rewritten with similar hedging and length. | `opt_9c2d7b141e`: "It always refers to original materials" -> "It refers mainly to the materials a building was first made from"<br>`opt_4bf474847a`: "It is too vague to be useful in any discussion" -> "It is usually too vague to be of any use in discussion"<br>`opt_ded69a4ede`: "It proves restoration is preferable to preservation" -> "It suggests that restoration is usually better than preservation" | ratio 1.36 -> 1.01; absolute-word distractors 2 -> 1; key only hedged yes -> no | AI content reviewer (independently re-checked); human sign-off required |
| RD-C2-06 | C2 | Key was the only hedged option and distractors were absurd; rewritten with similar hedging and more plausible wrong readings. | `opt_e07e22e69a`: "The word causes people to argue loudly" -> "The word can make people argue loudly"<br>`opt_436b970799`: "The word is grammatically incorrect" -> "The word is often used incorrectly in debates"<br>`opt_78129371ef`: "The word belongs only in academic essays" -> "The word is often limited to academic essays" | ratio 1.19 -> 1.07; absolute-word distractors 1 -> 0; key only hedged yes -> no | AI content reviewer (independently re-checked); human sign-off required |

### Seed Listening (`seed/listening.json`)

| Item | Band | What was wrong and why the change is right | Before -> after (option text) | Measured before -> after | Reviewer |
|---|---|---|---|---|---|
| LSN-PRE-01 | Pre-A1 | Key was the longest option by 1.7x; distractors lengthened and kept on topic. | `opt_1c69d3a3e6`: "Airport" -> "Train station"<br>`opt_8d11e8d6f4`: "School" -> "Hospital" | ratio 1.69 -> 1.05; absolute-word distractors 0 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| LSN-A1-01 | A1 | Key was 2.4x longer than the distractors; options now share one pattern and length. | `opt_8d610c86d0`: "A friend" -> "The speaker's friend"<br>`opt_e1a062313c`: "A teacher" -> "The speaker's teacher" | ratio 2.35 -> 0.98; absolute-word distractors 0 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| LSN-B1-01 | B1 | Key was 1.5x longer; distractors lengthened. A residual concern is logged in 7.3. | `opt_bedef32a49`: "Making the payment" -> "Completing the payment stage"<br>`opt_6dfac54cb2`: "Creating a password" -> "Remembering a new password"<br>`opt_8983889192`: "Finding the building" -> "Finding the right building" | ratio 1.47 -> 1.05; absolute-word distractors 0 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| LSN-B1-02 | B1 | Two distractors used extreme words ('impossible', 'entirely'); rewritten to similar length and wrong because the speaker says payment is simply not the main delay. A residual concern is logged in 7.3. | `opt_66faef979d`: "It is impossible for new users" -> "It is unavailable to first-time users"<br>`opt_cfc1ed8f3d`: "It should be removed entirely" -> "It should be changed as soon as possible"<br>`opt_48d0d325fc`: "It takes longer than choosing" -> "It takes longer than choosing a service" | ratio 1.16 -> 0.88; absolute-word distractors 2 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| LSN-B1-03 | B1 | Key was 1.6x the average distractor and one distractor was a bare three-word option; distractors lengthened. | `opt_57e8c883fa`: "Include as many facts as possible" -> "Include as many facts as you have time for"<br>`opt_7d4bbfb12a`: "Avoid giving examples" -> "Avoid giving examples during the talk"<br>`opt_deae823d2a`: "Answer questions before presenting" -> "Answer audience questions before presenting" | ratio 1.60 -> 1.16; absolute-word distractors 0 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| LSN-B1-04 | B1 | Key was 1.5x the average distractor; distractors lengthened. (The speaker says questions can always be answered afterwards). (The speaker recommends two or three examples). | `opt_82b0b58173`: "It may be too short" -> "It may take too long to explain"<br>`opt_830d11ff84`: "Questions are not allowed" -> "Questions are not allowed afterwards"<br>`opt_a3ae9133b2`: "Examples are unnecessary" -> "Examples are unnecessary in a short talk" | ratio 1.54 -> 0.98; absolute-word distractors 0 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| LSN-B1-06 | B1 | Key was 1.6x longer; distractors lengthened and softened. | `opt_41c14d62f8`: "Work the whole day" -> "Work at the entrance until closing"<br>`opt_16c45c52d9`: "Cancel the entrance role" -> "Close the entrance if it is too quiet"<br>`opt_81060e7ad6`: "Arrive after noon" -> "Come in later in the afternoon" | ratio 1.63 -> 0.95; absolute-word distractors 1 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| LSN-B2-02 | B2 | Distractors used 'all' and 'guarantees ... every'; rewritten to similar length and wrong because the plan keeps written updates and meetings. | `opt_3a6b2e7b3b`: "It removes all written communication" -> "It replaces written updates with spoken ones"<br>`opt_6abf29aa5d`: "It guarantees everyone will read every message" -> "It ensures that people will read the updates"<br>`opt_5c02ec2740`: "It makes meetings unnecessary" -> "It means meetings no longer need to be held" | ratio 1.35 -> 1.15; absolute-word distractors 2 -> 1; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| LSN-B2-03 | B2 | Key was 1.6x longer and 'To avoid discussing housing' was an absurd give-away; distractors lengthened and made plausible. | `opt_1a7dca3e02`: "To select new office staff" -> "To choose the staff for the new office"<br>`opt_9466f0545d`: "To change the transport routes" -> "To plan new transport routes to the building"<br>`opt_63da8bc37b`: "To avoid discussing housing" -> "To ask residents about the housing plan" | ratio 1.55 -> 1.07; absolute-word distractors 0 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| LSN-B2-04 | B2 | Key was 1.5x longer and 'The age of the council' was an absurd give-away; distractors lengthened and made plausible. | `opt_61302ca5a3`: "Distance from transport" -> "Poor links to public transport"<br>`opt_4cbc77e770`: "Lack of public interest" -> "Lack of public interest in housing"<br>`opt_ad6dc90583`: "The age of the council" -> "The cost of the conversion work" | ratio 1.50 -> 1.07; absolute-word distractors 0 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| LSN-B2-06 | B2 | Two distractors depended on extreme words ('Every', 'only'); rewritten to be wrong because Speaker C rejects them in context. | `opt_cbab9ff378`: "Every section should use identical wording" -> "The sections should be edited to sound the same"<br>`opt_3c7306e03d`: "The report should have one author only" -> "The report should be written by one person" | ratio 1.18 -> 1.09; absolute-word distractors 2 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| LSN-C1-01 | C1 | Key was the only hedged option and 'always' made a distractor wrong by itself; rewritten with similar hedging. (A softer first rewrite was dropped after the re-check because it was close to the key; this one states an outright falsehood.) A residual concern is logged in 7.3. | `opt_789598c9f9`: "They are always harder to understand than words" -> "They can be harder for people to understand than words"<br>`opt_445b209f38`: "They remove uncertainty from models" -> "They remove the uncertainty from the model itself"<br>`opt_632ff36e45`: "They prevent organisations from making decisions" -> "They can stop organisations from making decisions" | ratio 1.29 -> 1.11; absolute-word distractors 1 -> 0; key only hedged yes -> no | AI content reviewer (independently re-checked); human sign-off required (second blind check) |
| LSN-C1-02 | C1 | Key was the only hedged option and 'never' made a distractor wrong by itself; rewritten with similar hedging. | `opt_b5884c8d8e`: "Models never include uncertainty" -> "Models seldom show how uncertain they are"<br>`opt_072c2fc264`: "Audiences prefer longer explanations" -> "Audiences may prefer longer explanations"<br>`opt_b64e0fbb35`: "Organisations are not allowed to mention it" -> "Organisations may not be allowed to mention it" | ratio 1.22 -> 1.06; absolute-word distractors 1 -> 0; key only hedged yes -> no | AI content reviewer (independently re-checked); human sign-off required |
| LSN-C1-03 | C1 | Distractors used 'all' and 'no'; rewritten to be wrong because the speaker says students did read it and corrected errors. | `opt_52474d7e56`: "Students stopped reading all feedback" -> "Students stopped reading much of the feedback"<br>`opt_945856973c`: "Teachers gave fewer examples" -> "Teachers gave fewer examples in their comments"<br>`opt_dbfee1e570`: "Students made no corrections" -> "Students made fewer corrections than before" | ratio 1.35 -> 0.94; absolute-word distractors 2 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| LSN-C1-04 | C1 | Distractors used 'all' and 'only' and one was absurd ('choose their own grades'); rewritten to similar length and plausible. A residual concern is logged in 7.3. | `opt_1605b609e8`: "Removing all detailed comments" -> "Removing most of the detailed comments"<br>`opt_fb975cc8c0`: "Giving feedback only once a year" -> "Giving feedback less often during the year"<br>`opt_c88d9c5d44`: "Letting students choose their own grades" -> "Asking students to mark their own work" | ratio 1.38 -> 1.19; absolute-word distractors 2 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| LSN-C1-05 | C1 | Key was 1.6x longer; distractors lengthened. A residual concern is logged in 7.3. | `opt_5e2380d3f7`: "The pilot failed in the city office" -> "The pilot did not work in the city office"<br>`opt_86acaef34c`: "Leadership does not want to expand" -> "Leadership is not ready to expand the process"<br>`opt_91f3e46539`: "The core steps are unclear" -> "The core steps of the process are unclear" | ratio 1.58 -> 1.18; absolute-word distractors 0 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| LSN-C1-06 | C1 | Distractors used 'everywhere', 'any' and 'No'; rewritten without extreme words, wrong because the speakers keep core steps but allow local organisation. A residual concern is logged in 7.3. | `opt_9a8be6cca7`: "One identical process everywhere" -> "A single fixed process for each site"<br>`opt_a1f3b432fd`: "No expansion beyond the pilot site" -> "Staying with the pilot at the city office"<br>`opt_6693eb6e6f`: "Let each site remove any core step" -> "Letting each site change the core steps" | ratio 1.20 -> 1.03; absolute-word distractors 2 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| LSN-C2-01 | C2 | Key was 2.0x the average distractor, the only hedged option, and three distractors used 'never', 'always', 'no'; rewritten with similar length and hedging. | `opt_ad862e102e`: "Forecasts are never based on evidence" -> "Forecasts may rest on evidence that is already out of date"<br>`opt_240044fc96`: "People always ignore warnings" -> "Commuters tend to ignore warnings about congestion"<br>`opt_239b96e456`: "Accuracy has no relevance in policy" -> "Accuracy matters less than speed in policy decisions" | ratio 1.99 -> 1.26; absolute-word distractors 3 -> 1; key only hedged yes -> no | AI content reviewer (independently re-checked); human sign-off required |
| LSN-C2-02 | C2 | Distractors used 'never', 'Only' and 'always'; rewritten without extreme words. | `opt_e49e9a1491`: "Forecasts should never be published" -> "Forecasts are safer when they are not published"<br>`opt_1c992be14b`: "Only economic forecasts affect behaviour" -> "Economic forecasts affect behaviour more than others"<br>`opt_7e8cf27ae6`: "The best forecast is always the most precise" -> "A good forecast is usually the most precise one" | ratio 1.24 -> 1.01; absolute-word distractors 3 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| LSN-C2-03 | C2 | Key was 1.9x the average distractor; distractors lengthened. A is the surface problem the speaker says is not the deeper one. A residual concern is logged in 7.3. | `opt_c1d9a18517`: "Using any technical term at all" -> "Using technical vocabulary that audiences do not know"<br>`opt_bfc62d157c`: "Speaking too slowly" -> "Speaking too quickly for the audience to follow"<br>`opt_d4983e10c9`: "Providing too many examples" -> "Giving too many examples when explaining" | ratio 1.91 -> 1.05; absolute-word distractors 1 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| LSN-C2-05 | C2 | Key was 1.6x longer, hedged only in the key, and contained 'only'; distractors lengthened and hedged. | `opt_258dc2e8cc`: "That restoration affects visitor experience" -> "That restoration can affect the visitor experience"<br>`opt_fc5632febe`: "That the hall has changed over time" -> "That the hall has changed a great deal over time"<br>`opt_0106e57c7b`: "That transparency matters" -> "That transparency matters in heritage decisions" | ratio 1.57 -> 1.12; absolute-word distractors 0 -> 0; key only hedged yes -> no | AI content reviewer (independently re-checked); human sign-off required |
| LSN-C2-06 | C2 | Distractors used 'completely' and 'only'; rewritten without extreme words. A residual concern is logged in 7.3. | `opt_7cb7d20273`: "Changes the topic completely" -> "Moves the discussion to a different topic"<br>`opt_f411bb11ba`: "Says visitors prefer simple facts only" -> "Says visitors would prefer simple facts" | ratio 1.11 -> 0.97; absolute-word distractors 2 -> 0; key only hedged yes -> yes | AI content reviewer (independently re-checked); human sign-off required |

### Seed Language Systems (`seed/language_systems.json`)

| Item | Band | What was wrong and why the change is right | Before -> after (option text) | Measured before -> after | Reviewer |
|---|---|---|---|---|---|
| LS-PRE-04 | Pre-A1 | 'bluely' is not a word and gave the answer away; 'quickly' is a real adverb a learner could choose by mistake. A residual concern is logged in 7.3. | `opt_612713b4f9`: "bluely" -> "quickly" | - | AI content reviewer (independently re-checked); human sign-off required |
| LS-A2-04 | A2 | 'stay yesterday' was a junk phrase; 'have stayed' is a tense error a learner could make. | `opt_04654470fa`: "stay yesterday" -> "have stayed" | - | AI content reviewer (independently re-checked); human sign-off required |
| LS-A2-06 | A2 | 'locking yesterday' and 'lock to' were junk phrases; replaced with the plain wrong forms 'lock' and 'locked'. | `opt_6a3d3117e1`: "locking yesterday" -> "lock"<br>`opt_b5a1cd5575`: "lock to" -> "locked" | - | AI content reviewer (independently re-checked); human sign-off required |
| LS-A2-08 | A2 | 'ever before' and 'already not' were junk phrases; 'ever' and 'still' are single adverbs that do not fit a negative sentence-final position. | `opt_967b9105b8`: "ever before" -> "ever"<br>`opt_62b81fb92e`: "already not" -> "still" | - | AI content reviewer (independently re-checked); human sign-off required |
| LS-B2-06 | B2 | 'has starting' is not a verb form a learner would choose; replaced by a real tense error (present perfect after 'By the time we arrived'). | `opt_58f4b1659c`: "has starting" -> "has already started" | - | AI content reviewer (independently re-checked); human sign-off required |
| LS-B2-07 | B2 | 'be exclude' was a non-form; replaced by a plausible learner error ('objected to be excluded'). | `opt_61def0e8c7`: "be exclude" -> "be excluded" | - | AI content reviewer (independently re-checked); human sign-off required |
| LS-B2-08 | B2 | 'unless of' is not English and gave the answer away; 'unless' is a real conjunction that cannot be followed by a noun phrase. A residual concern is logged in 7.3. | `opt_101336fee6`: "unless of" -> "unless" | - | AI content reviewer (independently re-checked); human sign-off required |
| LS-C1-01 | C1 | 'did to' was a non-form; 'does' is a plausible agreement error. ('did' was deliberately not used: 'Rarely did we see' would be a correct second answer.) | `opt_02e1e063c7`: "did to" -> "does" | - | AI content reviewer (independently re-checked); human sign-off required |
| LS-C1-03 | C1 | 'to resolved' was a non-form; replaced by a plausible infinitive error. | `opt_5e07989374`: "to resolved" -> "to resolve" | - | AI content reviewer (independently re-checked); human sign-off required |
| LS-C2-05 | C2 | 'beside the point always' was ungrammatical word order and a give-away; 'beside the point' is a real idiom that fails on meaning here. A residual concern is logged in 7.3. | `opt_746dc07b73`: "beside the point always" -> "beside the point" | - | AI content reviewer (independently re-checked); human sign-off required |
| LS-C2-06 | C2 | 'comparable to only' and 'comprehensive of' were ungrammatical in the slot; replaced by real adjectives that do not collocate with 'with'. | `opt_b23e43e65e`: "comparable to only" -> "comparable"<br>`opt_e2f67837af`: "comprehensive of" -> "comprehensive" | - | AI content reviewer (independently re-checked); human sign-off required |
| LS-C2-08 | C2 | Distractors used the extreme adverbs 'unreservedly', 'openly' and 'completely' while the key was the only hedged option; rewritten with ordinary intensity adverbs ('highly', 'quietly', 'rather') so the key no longer stands out by hedging. A residual concern is logged in 7.3. | `opt_196a90392f`: "unreservedly enthusiastic" -> "highly enthusiastic"<br>`opt_8a94d20d0d`: "openly hostile" -> "quietly hostile"<br>`opt_b489e6fb13`: "completely indifferent" -> "rather indifferent" | - | AI content reviewer (independently re-checked); human sign-off required |

### Pack rd-parallel-1 (`packs/rd-parallel-1.json`)

| Item | Band | What was wrong and why the change is right | Before -> after (option text) | Measured before -> after | Reviewer |
|---|---|---|---|---|---|
| RD-P2-A2-03 | A2 | Key was 2.9x the shortest option and 'She enjoys the music' was an absurd give-away; both distractors rewritten to a similar length. B now uses the real text detail that Sara knew about the visitors. A residual concern is logged in 7.3. | `opt_p2_0031`: "She is very angry and wants to call the police" -> "She is angry and may call the police if it happens again"<br>`opt_p2_0032`: "She enjoys the music" -> "She does not mind, because she knew about the visitors" | ratio 1.79 -> 1.07; absolute-word distractors 0 -> 0; key only hedged yes -> no | AI content reviewer (independently re-checked); human sign-off required |
| RD-P2-B1-01 | B1 | Key was 1.8x the average distractor; distractors lengthened and put on topic. | `opt_p2_0038`: "How to repair a bicycle" -> "How cyclists can stay safe on busy roads"<br>`opt_p2_0039`: "The cost of owning a car" -> "The cost of owning a car in a city"<br>`opt_p2_0040`: "A protest by drivers" -> "A campaign by drivers against cycle lanes" | ratio 1.79 -> 1.04; absolute-word distractors 0 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| RD-P2-B1-02 | B1 | Key was 1.4x the average distractor; distractors lengthened. A residual concern is logged in 7.3. | `opt_p2_0041`: "Cyclists are rude to customers" -> "Cyclists do not spend money in their shops"<br>`opt_p2_0042`: "The council has closed their shops" -> "The council has asked them to move their shops"<br>`opt_p2_0044`: "Cycle lanes are expensive to build" -> "The cycle lanes make the street too noisy" | ratio 1.44 -> 1.09; absolute-word distractors 0 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| RD-P2-B1-03 | B1 | Key was 1.7x longer; distractors used 'only' and 'completely'. Rewritten to similar length without extreme words. (A first rewrite, 'removed from the school week', was dropped after the re-check because it is close to the writer's own suggestion of a short task on school days; the new option is plainly contradicted by the text.) | `opt_p2_0045`: "It is the only way children learn" -> "It helps children learn more than lessons do"<br>`opt_p2_0046`: "It should be stopped completely" -> "It gives children more time to see their friends"<br>`opt_p2_0047`: "It is more useful in the evening" -> "It is more useful when done late in the evening" | ratio 1.69 -> 1.17; absolute-word distractors 2 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required (second blind check) |
| RD-P2-B1-04 | B1 | Distractors used 'never' and 'Only'; key was 1.6x longer. Rewritten to similar length without extreme words. | `opt_p2_0049`: "Homework is never useful" -> "Homework does not help children to learn"<br>`opt_p2_0051`: "Children need more homework" -> "Children need more homework each evening"<br>`opt_p2_0052`: "Only teachers should decide" -> "Teachers rather than parents should decide" | ratio 1.58 -> 1.01; absolute-word distractors 2 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| RD-P2-B2-01 | B2 | Key was 1.9x the average distractor and A used 'never'; rewritten to a similar length. A is wrong because the passage says a later bell is 'not a solution on its own'. | `opt_p2_0053`: "Teenagers should never begin lessons early" -> "A later start on its own solves the sleep problems of most teenagers"<br>`opt_p2_0055`: "Transport timetables cause sleep problems" -> "Transport timetables are the main cause of poor sleep among students"<br>`opt_p2_0056`: "Attendance matters more than sleep" -> "Attendance is a better measure of success than the amount of sleep" | ratio 1.85 -> 1.07; absolute-word distractors 1 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required (second blind check) |
| RD-P2-B2-02 | B2 | Key was 1.5x the average distractor; distractors lengthened. | `opt_p2_0057`: "It repeats the first finding" -> "It repeats the first finding in other words"<br>`opt_p2_0058`: "It starts a new topic" -> "It begins a discussion of a different topic" | ratio 1.45 -> 1.04; absolute-word distractors 0 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| RD-P2-B2-03 | B2 | Distractors used 'certainly' and 'must' and the key was the only hedged option; rewritten with similar hedging and length. | `opt_p2_0061`: "It will certainly close soon" -> "It is likely to close within a few months"<br>`opt_p2_0062`: "The kitchen must be replaced" -> "The kitchen staff are likely to be replaced"<br>`opt_p2_0063`: "The view is unimportant" -> "The view is not enough to attract diners" | ratio 1.56 -> 0.99; absolute-word distractors 2 -> 0; key only hedged yes -> no | AI content reviewer (independently re-checked); human sign-off required |
| RD-P2-C1-01 | C1 | Key was 1.6x longer and the only option without an extreme word ('definitely'); distractors lengthened and softened. | `opt_p2_0069`: "Attention spans have definitely shortened" -> "Attention spans have become shorter over time"<br>`opt_p2_0070`: "Notifications improve concentration" -> "Notifications can improve concentration in some people"<br>`opt_p2_0072`: "People no longer value concentration" -> "People may no longer value sustained concentration" | ratio 1.58 -> 1.19; absolute-word distractors 2 -> 1; key only hedged yes -> no | AI content reviewer (independently re-checked); human sign-off required |
| RD-P2-C1-02 | C1 | Key was 1.7x longer and 'To thank earlier researchers' was an absurd give-away; distractors lengthened and made plausible. | `opt_p2_0073`: "To prove the claim is correct" -> "To show that the claim is supported by evidence"<br>`opt_p2_0074`: "To thank earlier researchers" -> "To credit the researchers who first made the claim"<br>`opt_p2_0075`: "To list the experiments in detail" -> "To describe the experiments before giving a view" | ratio 1.70 -> 1.06; absolute-word distractors 0 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| RD-P2-C1-04 | C1 | Key was 2.1x the average distractor; distractors lengthened. | `opt_p2_0082`: "It cancels the recommendation" -> "It withdraws the recommendation made before it"<br>`opt_p2_0083`: "It repeats the figures" -> "It repeats the figures given earlier in the report"<br>`opt_p2_0084`: "It adds a different recommendation" -> "It makes a separate recommendation about forecasting" | ratio 2.05 -> 1.18; absolute-word distractors 0 -> 0; key only hedged no -> no | AI content reviewer (independently re-checked); human sign-off required |
| RD-P2-C2-01 | C2 | Key was 1.8x longer and distractors used 'clearly', 'always' and 'ignored'; rewritten to a similar length and tied to the two views the writer calls partly right. A residual concern is logged in 7.3. | `opt_p2_0085`: "Language is clearly decaying" -> "Language is deteriorating as grammatical rules loosen"<br>`opt_p2_0086`: "Language change is always harmless" -> "Linguists are right that change is simply neutral"<br>`opt_p2_0087`: "Prescriptivists should be ignored" -> "The prescriptivists' concerns deserve little attention" | ratio 1.83 -> 1.12; absolute-word distractors 3 -> 1; key only hedged yes -> yes | AI content reviewer (independently re-checked); human sign-off required |
| RD-P2-C2-04 | C2 | Key was 2.8x the average distractor (widest spread in the bank, 4.7x); distractors rewritten to the same length and made plausible. A residual concern is logged in 7.3. | `opt_p2_0097`: "It fully answers the critics" -> "It answers the critics' main concern in a clear and convincing way"<br>`opt_p2_0098`: "It is dishonest" -> "It misleads readers about how large the effect is across the subgroups"<br>`opt_p2_0099`: "It is unrelated to the criticism" -> "It ignores the criticism and simply repeats the findings of the study" | ratio 2.80 -> 1.02; absolute-word distractors 1 -> 1; key only hedged yes -> yes | AI content reviewer (independently re-checked); human sign-off required (second blind check) |

### Stem change

| Item | File | Before | After | Reason | Reviewer |
|---|---|---|---|---|---|
| LS-B2-08 | `seed/language_systems.json` | The proposal is unlikely to be approved ___ further evidence. | The committee wants proof first, so the proposal is unlikely to be approved ___ further evidence. | 'despite' made a grammatical sentence with a different meaning, so the context-free stem had a possible second answer; the added clause makes only 'without' fit. | AI content reviewer (independently re-checked); human sign-off required |

### Writing prompt change

| Task | File | Before | After | Reason | Reviewer |
|---|---|---|---|---|---|
| WRT-C1C2-2 | `seed/writing_tasks.json` | Two commentaries disagree about whether frequent everyday usage should quickly influence dictionary definitions. Summarise the common ground and the precise disagreement without taking a side. | Two commentaries disagree about whether frequent everyday usage should quickly influence dictionary definitions. Commentary A: 'Dictionaries record how people really use words, so a sense that is widely used deserves an entry without a long delay.' Commentary B: 'Wide use shows that a sense exists, not that it suits every context, so editors need more than frequency before they change a definition.' Summarise the common ground and the precise disagreement without taking a side. | The task asked for a summary of two commentaries but supplied neither text, so the candidate could not know the 'precise disagreement'. The matching Form B task (WRT-B-C1C2-2) already prints both commentaries; the same layout is used here with new wording. | AI content reviewer (independently re-checked); human sign-off required |

The two commentary texts were written for this correction (they are new wording, not copied from elsewhere), in the same layout as the matching Form B task. A human content reviewer should read them, as with every change here.

### Existing key rationales corrected

Rationale text only; no key option and no answer text changed. Reviewer: AI content reviewer (independently re-checked); human sign-off required.

| Item | File | What was wrong | Before | After |
|---|---|---|---|---|
| LS-A1-07 | `seed/RESTRICTED_answer_keys.json` | Rationale was cut off after 'Basic third-person'. | Basic third-person | Basic third-person singular form: 'she' takes 'has', not 'have' or 'having'. |
| LS-B2-02 | `seed/RESTRICTED_answer_keys.json` | Rationale was cut off after 'Non-defining relative clause; meaning'. | Non-defining relative clause; meaning | Non-defining relative clause after a comma: 'which' refers back to the proposal, while 'that' cannot follow a comma and 'what' and 'where' do not fit. |
| LS-B2-08 | `seed/RESTRICTED_answer_keys.json` | Rationale updated for the stem change (see LS-B2-08 stem). | Constraint expressed concisely. | 'Without' fits because the committee wants proof first, so no further evidence means no approval. 'Despite' would contradict that, and 'unless' and 'whereas' do not fit before a noun phrase. |
| LS-B1-02 | `seed/RESTRICTED_answer_keys.json` | Typo: stray space in 'verb- noun'. | High-frequency verb- noun collocation. | High-frequency verb-noun collocation. |
| LS-B1-08 | `seed/RESTRICTED_answer_keys.json` | Typo: stray space in 'business- neutral'. | Common abstract verb in a business- neutral context. | Common abstract verb in a business-neutral context. |
| LS-P1-B2-04 | `packs/ls-blueprint-1.json` | Rationale rewritten to explain why each wrong option fails in context (mandated). | In reported speech must becomes had to; must to submit, should to submit and would to submit are ungrammatical. | In reported speech the obligation expressed by must becomes had to. 'Had submitted' reports a finished action, 'were submitting' an action in progress and 'might submit' only a possibility, so none of them keeps the meaning of must. |
| LS-P1-A2-01 | `packs/ls-blueprint-1.json` | Rationale updated for the new option 'the better' (mandated). | A superlative is needed with ever; best is the irregular superlative of good, and the most good is not used. | The film is compared with every film the speaker has ever seen, so a superlative is needed, and 'the best' is the irregular superlative of 'good'. 'Better' is a comparative without the article, and 'the better' compares only two things. |
| RD-P2-A2-03 | `packs/rd-parallel-1.json` | Rationale updated because both distractors changed. | Sara asks politely and explains that the noise woke her baby, so she is not happy; she does not say she will call the police and she does not enjoy the music. | Sara asks politely and explains that the noise woke her baby, so she is not happy. She accepts that Mr Adams had visitors, but she still asks him to keep the music lower, and she does not mention the police. |

## 6. Rationales added (seed Reading and Listening keys)

All 84 seed keys that had `"rationale": null` now carry a plain-English rationale of one to three sentences in British English, quoting short evidence from the passage or script and saying why the wrong options fail. The texts are stored in `seed/RESTRICTED_answer_keys.json` (server-only) and are not copied here. Every keyed `answer_text` was also checked against the text of the keyed option. Reviewer: AI content reviewer (independently re-checked); human sign-off required.

- **RD (42):** RD-A1-01, RD-A1-02, RD-A1-03, RD-A1-04, RD-A1-05, RD-A1-06, RD-A2-01, RD-A2-02, RD-A2-03, RD-A2-04, RD-A2-05, RD-A2-06, RD-B1-01, RD-B1-02, RD-B1-03, RD-B1-04, RD-B1-05, RD-B1-06, RD-B2-01, RD-B2-02, RD-B2-03, RD-B2-04, RD-B2-05, RD-B2-06, RD-C1-01, RD-C1-02, RD-C1-03, RD-C1-04, RD-C1-05, RD-C1-06, RD-C2-01, RD-C2-02, RD-C2-03, RD-C2-04, RD-C2-05, RD-C2-06, RD-PRE-01, RD-PRE-02, RD-PRE-03, RD-PRE-04, RD-PRE-05, RD-PRE-06
- **LSN (42):** LSN-A1-01, LSN-A1-02, LSN-A1-03, LSN-A1-04, LSN-A1-05, LSN-A1-06, LSN-A2-01, LSN-A2-02, LSN-A2-03, LSN-A2-04, LSN-A2-05, LSN-A2-06, LSN-B1-01, LSN-B1-02, LSN-B1-03, LSN-B1-04, LSN-B1-05, LSN-B1-06, LSN-B2-01, LSN-B2-02, LSN-B2-03, LSN-B2-04, LSN-B2-05, LSN-B2-06, LSN-C1-01, LSN-C1-02, LSN-C1-03, LSN-C1-04, LSN-C1-05, LSN-C1-06, LSN-C2-01, LSN-C2-02, LSN-C2-03, LSN-C2-04, LSN-C2-05, LSN-C2-06, LSN-PRE-01, LSN-PRE-02, LSN-PRE-03, LSN-PRE-04, LSN-PRE-05, LSN-PRE-06

## 7. Whole-bank review findings

### 7.1 What was reviewed and how

- **Structure (script, the 13 files edited or compared with their originals):** every file parses; every item has exactly one key; each key option id is one of the item's options; `answer_text` equals the keyed option text; `option_count` is correct; every key now has a non-empty rationale (seed LS 53/53, RD 42/42, LSN 42/42; pack ls-blueprint-1 54/54, rd-parallel-1 28/28, lsn-parallel-1 28/28); no duplicate option text within an item (case-insensitive); stems 1-600 characters; option text under 300 characters; items, options and stimuli ids unchanged.
- **Metrics (script, all 140 objective Reading and Listening items in the seed and the two Reading and Listening packs):** key-versus-distractor length, key strictly longest, absolute words in distractors, key as the only hedged option.
- **Content read (preparing reviewer):** every Reading and Listening item against its passage or script, every Language Systems item for a single defensible answer and for junk or non-word distractors, and every Speaking and Writing prompt for clarity, accuracy and fit to its band. Listening answers were checked against the written script only.
- **Independent blind re-check (second AI reviewer):** it answered the 69 items whose options changed without seeing the key. It chose the keyed option on **69 of 69** items (7 with medium or low confidence) and flagged 23 items for a concern. The clearest concerns were fixed (7.2); the rest are listed for a human in 7.3. Six items were reworded after that check (RD-P2-B1-03, RD-C2-02, RD-C2-04, RD-P2-C2-04, RD-P2-B2-01, LSN-C1-01) and were then answered blind a second time: **6 of 6** matched the key, no second answer was reported, and the remaining remarks were minor wording or level remarks (7.3).
- **Not blind-checked:** items whose options were not changed were checked by the preparing reviewer only.

### 7.2 Fixed

- **Key much longer than the distractors, or the only long option** (Reading and Listening, seed and packs): distractors lengthened to a similar size, so the key can no longer be found by length alone. Strictly-longest keys fell from 74 to 47 of 140 items; items at or above a 1.35 ratio fell from 43 to 3.
- **Distractors that were wrong only because of an absolute word** (always, never, only, all, every, entirely, completely, impossible, definitely ...): rewritten so they are wrong because the passage or script contradicts them; in many of these items the key was also the only hedged option, so the distractors now carry similar hedging. Items are in section 5.
- **Absurd, ungrammatical or non-word distractors:** 17 Language Systems options in 12 items (for example non-words such as "bluely", "be exclude", "to resolved" and junk phrases such as "stay yesterday") replaced by plausible learner errors; four Reading and Listening distractors that were absurd give-aways ("The age of the council", "To thank earlier researchers", "She enjoys the music", "To avoid discussing housing") replaced by plausible wrong readings.
- **Possible second answers removed:** RD-C2-01 (one distractor was something the writer arguably rejects, so it could be defended); LS-B2-08 (stem changed because "despite" also made a grammatical sentence); LS-C1-01 ("did" deliberately not used because "Rarely did we see" is correct); RD-P2-B1-03 and RD-C2-02 and LSN-C1-01 (the first independent check found a defensible second answer; the options were rewritten and re-checked).
- **Key text not supported by the passage:** RD-A2-01 (section 4). **Key above the level:** RD-PRE-02 (section 4).
- **The mandated three:** LS-P1-B2-04, LS-P1-A2-01, RD-B2-02 (section 3).
- **Writing task with no source texts:** WRT-C1C2-2 asked for a summary of two commentaries but did not supply them (section 5).
- **Truncated or mistyped rationales:** LS-A1-07, LS-B2-02, LS-B1-02, LS-B1-08 (and LS-B2-08, updated for its stem change).
- **Missing rationales:** 84 of 84 (section 6).

### 7.3 Left for a human, with the reason

None of these items has a wrong key. Each needs content judgement, new items or recordings, or would risk creating a second defensible answer if edited by a script.

| Item or group | Concern | Why it was left |
|---|---|---|
| RD-B1-03, RD-B1-04 | Two matching-style items with the fixed options "both roles" and "neither role"; the key is the longest option in RD-B1-03. | The standard option set cannot be padded without breaking the format; the answer is single and clear. A writer may prefer to reframe the questions. | 
| RD-C1-04 | Key is the longest option (ratio just above 1.35). | Each distractor is a believable feature of an abstract; lengthening them risks making one defensible. Single answer confirmed. | 
| RD-P2-A2-01 | Key is the longest option (ratio about 1.4). | A2 gist item with three short options; longer distractors would invite a second reading of the email. Single answer confirmed. | 
| RD-B2-02 | The second independent check found the question wording ("the writer's position" on a neutral report) odd and still rated it medium confidence. | The brief mandated the option rewrite only; the stem was not changed. A human may want to reword the stem. | 
| RD-B2-06 | The key rests on a fine reading of why the reviewers differ. | Only one option is defensible; a human may prefer a clearer contrast. | 
| RD-B1-05 | The pronoun "This" could be read as pointing to the general argument. | Minor; no other option fits better. | 
| RD-A2-01, RD-P2-A2-03 | Test-wise candidates may avoid options that start with "Only" or choose the middle option. | Removing "Only" would make a distractor defensible (the text does not exclude professionals); acceptable at A2. | 
| RD-B1-01, RD-P2-B1-02 | The key repeats a phrase from the passage, so it can be found by word matching. | Normal for B1 detail items; paraphrasing the key would change difficulty and was outside the safe-edit rule. | 
| RD-C2-04, RD-P2-C2-04, RD-P2-C2-01, LSN-C1-01, LSN-C1-04, LSN-C1-05, LSN-C1-06, LS-B2-08, LS-C2-05 | Easier than the band (answer close to the text word for word, or distractors that are easy to rule out). | Level calibration needs new item writing or field data. LSN-C1-06 also repeats the theme of RD-C1-06. | 
| LSN-B1-01, LSN-B1-02 | Two questions on one script hint at each other. | Separating them needs new questions and recordings (the script is bound to its audio). | 
| LSN-C2-03 | The key states the positive action ("selecting the right distinctions") as the problem; a clearer wording would be "choosing which distinctions the audience needs". | Changing the key wording changes `answer_text` and the rationale; left for the content expert. | 
| LS-C2-08 | "cautiously sceptical" is an inference from "acknowledges the benefits but repeatedly qualifies them"; "cautiously positive" or "measured" may fit the stem better. | A tone judgement; left for a human. | 
| LS-PRE-04 | One distractor ("eat") is implausible after "The bus is". | A Pre-A1 item needs very short options; another adjective would be a second correct answer. | 
| LS-C1-02, LS-C1-06, LS-C2-01, LS-C2-02, LS-C2-03 | Vocabulary items whose distractors are real words of a different sense, easy to rule out for a C-level candidate. | By design; close synonyms would risk a second answer. Single answer confirmed. | 
| Residual metric flags | Items the length/absolute-word/hedge metrics still flag after the changes (list below). | The metrics are crude; each flagged item was read and has one defensible answer. | 

Residual metric flags after the changes (15 items):

| Item | File | Flag |
|---|---|---|
| RD-A2-01 | `seed/reading.json` | absolute words in 2+ distractors, none in the key |
| RD-B1-03 | `seed/reading.json` | absolute words in 2+ distractors, none in the key; key longest, ratio 1.85 |
| RD-B1-04 | `seed/reading.json` | absolute words in 2+ distractors, none in the key |
| RD-B1-05 | `seed/reading.json` | key is the only hedged option |
| RD-C1-04 | `seed/reading.json` | key longest, ratio 1.35 |
| RD-C1-06 | `seed/reading.json` | key is the only hedged option |
| RD-C2-04 | `seed/reading.json` | key is the only hedged option |
| LSN-C2-06 | `seed/listening.json` | key is the only hedged option |
| RD-P2-A2-01 | `packs/rd-parallel-1.json` | key longest, ratio 1.38 |
| RD-P2-C2-01 | `packs/rd-parallel-1.json` | key is the only hedged option |
| RD-P2-C2-04 | `packs/rd-parallel-1.json` | key is the only hedged option |
| LSN-P3-B2-01 | `packs/lsn-parallel-1.json` | key is the only hedged option |
| LSN-P3-C1-02 | `packs/lsn-parallel-1.json` | key is the only hedged option |
| LSN-P3-C2-03 | `packs/lsn-parallel-1.json` | key is the only hedged option |
| LSN-P3-C2-04 | `packs/lsn-parallel-1.json` | absolute words in 2+ distractors, none in the key; key is the only hedged option |

### 7.4 Not verifiable here

- **Human content sign-off:** none of the changes has been reviewed by a human content expert.
- **Listening audio:** answers and distractors were checked against the written scripts. Whether each recording says exactly what its script says was not checked (no listening was possible). The recordings are bound to the stimulus text by checksum in `media_manifest.json`; no stimulus or script text was edited, so no recording is affected.
- **The live engine:** no build, test or run was done; the files were checked by a script that applies the validator's rules, not by the deployed validator.
- **Difficulty by band:** whether an item suits its band needs response data from real candidates; no calibration data was available.
- **Speaking prompts:** all Speaking prompts in the seed and in `spk-form-b.json` were read for clarity and accuracy; none was changed.

## 8. Coverage of answer keys with a rationale

| Key set | Keys | With a non-empty rationale | Before this change |
|---|---|---|---|
| Seed Reading (RD) | 42 | 42 | 0 |
| Seed Listening (LSN) | 42 | 42 | 0 |
| Seed Language Systems (LS) | 53 | 53 | 53 |
| **Seed RD + LSN together** | **84** | **84 (84 of 84 that had none)** | **0** |
| Pack ls-blueprint-1 (LS) | 54 | 54 | 54 |
| Pack rd-parallel-1 (RD) | 28 | 28 | 28 |
| Pack lsn-parallel-1 (LSN) | 28 | 28 | 28 |

## 9. Verification performed (script, no build)

- Every data file loads with `json.load`; the files not edited (`seed/speaking_tasks.json`, the other seed files and three packs) are byte-for-byte identical to the copies taken before the work.
- Recomputed SHA-256 (CR removed) of every seed file equals `seed/manifest.json`; of every pack equals `packs/index.json`.
- Per-item structural rules of the pack validator, applied to the three packs and to the three seed item sets (listed in 7.1).
- Newline style, trailing-newline state, line count and count of non-ASCII bytes are identical to the previous files; the only differences are the changed JSON leaves (266 in total: 170 option texts, 1 stem, 1 Writing prompt, 84 added rationales, 2 `answer_text` updates, 8 rationale rewrites).
- No change to item ids, band, stimulus ids, option ids, option counts or routing/locator fields.
- No new text contains the term "AI" or a variant.

### Key position balance (authoring order)

The key option ids and their positions were not changed by this work, so the counts below are the same before and after. Options are shuffled per candidate at serve time, so the authoring position is informational; option D is rarer because many items have three options.

| Set | A | B | C | D | Items |
|---|---|---|---|---|---|
| Seed Language Systems (LS) | 15 | 16 | 14 | 8 | 53 |
| Seed Reading (RD) | 10 | 14 | 14 | 4 | 42 |
| Seed Listening (LSN) | 10 | 14 | 14 | 4 | 42 |
| Pack ls-blueprint-1 (LS) | 16 | 15 | 14 | 9 | 54 |
| Pack rd-parallel-1 (RD) | 7 | 9 | 7 | 5 | 28 |
| Pack lsn-parallel-1 (LSN) | 8 | 8 | 8 | 4 | 28 |
| **All LS (seed + packs)** | 31 | 31 | 28 | 17 | 107 |
| **All RD (seed + packs)** | 17 | 23 | 21 | 9 | 70 |
| **All LSN (seed + packs)** | 18 | 22 | 22 | 8 | 70 |

## 10. Notes for the owner

- **Pack `version` strings were deliberately not bumped.** The engine pins a pack by its id and SHA-256, so the new hash is what makes the engine load the new content; the version string is informational. Bump it if you want the corrected packs to show a new version.
- **Pilot seed edited on the brief's say-so.** The pilot seed is normally never edited; this brief authorised it. Item ids, option ids and answer positions are the same, so anything keyed on them (stored responses, analytics) still points at the same options; only the wording shown to candidates changed.
- **Nothing was staged or committed.** The changes are working-tree edits to the seven files in section 2, `seed/manifest.json`, `packs/index.json` and this document, for the shipping agent to commit by explicit path.
- **Next step:** a qualified human content reviewer should read section 7.3 and the changed items, and sign off or correct them. Nothing here should be described as expert-reviewed until that has happened.


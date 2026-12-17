# Reading and Listening: source intake evidence, 16 December 2026

Follows [17-READING-LISTENING-CHECKPOINT-2026-12-16.md](17-READING-LISTENING-CHECKPOINT-2026-12-16.md). Written after the owner approved four decisions in chat on 16 December 2026: staged delivery, the two Reading downloads, a one-off local build of Listening v2.9.3, and subscription seats only (USD 0 cash, no ElevenLabs, no paid API).

Nothing here was tested by the platform. The checks below ran on source files, not on the website. No candidate-facing content was created or published, and no provider was called.

Private working folder (outside the repository, never committed): `C:\Users\Admin\OET-source-intake\2026-12-16\`. The owner's rule text, papers and recordings stay there. This file carries hashes, counts and names only, because the repository is public during a ship window.

## 1. Reading source intake

| Item | Result |
|---|---|
| Reading master `TB26_READING_GOLD_STANDARD_MASTER_FINAL_2026-11-15.zip` | 15,267,815 bytes. SHA-256 `3d097a666ebbf26422f671198be025a0f1b235bfdfb1919a5513dfd06e0b557e`. **PASS: equals the value in section 4 of the owner's PDF.** Hashed on the 1 Dec Drive copy. The two 15 Nov copies list the same size; I did not hash them. |
| Reading Day-1 Starter `TB26_READING_DAY1_STARTER_FINAL_2026-11-15.zip` | 376,284 bytes. SHA-256 `2daaa206da0b77d283a434d446792c5b60eef7cadd4370115b881f9aaffa5207`. The 15 Nov and 1 Dec Drive copies hash the same. The PDF gives no expected value, so this is the value to pin, not a comparison. |
| Starter contents | 56 files: Rulebook v1.2, `rules.json`, rubric, precedence, exemplars, six data schemas plus `data-dictionary.csv`, two filled blueprints, two approved v2.2 papers (read only), the nine stage SOPs, prompts and I/O schemas, fail-closed rules, escalation, five validator demo scripts. |
| Master extraction | 829 entries. I extracted only the rule-bearing folders (00, 02, 03, 05, 06, 08, 11: 89 files). Not extracted: the four exam folders, item audits, calibration and human-review pack (which holds answer sheets), originality records and the evaluation set. |
| Protected material | No holdout archive, no passphrase, no gate answer sheet and no key was extracted. One file named `holdout_exclusion.py` (a script in the validators folder) came out with the folder; I did not open it. |
| Python | The Starter's demo validators need Python. I ran none of them: the repository forbids local compute and the checks have to live in the Command Centre anyway. |

### Rulebook 1.2 as shipped in the Starter

- Status in the file: "PROPOSED for the owner's acceptance; not final". Gates G0 to G7 are defined; no gate is signed in the master.
- 183 rules. Severity: 152 hard, 31 soft. Status: 151 in force, 14 superseded, 16 proposed, 2 pilot-dependent.
- Enforcement route: 58 code, 97 human reviewer, 22 owner, 6 independent model. **56 rules are both in force and code-enforceable.** These are the checks the Command Centre has to run itself.
- By gate: G0 12, G1 20, G2 60, G3 52, G4 26, G5 1, G6 2, G7 10.
- The full registry is in the private folder as `reading-rule-registry.csv` (id, scope, chapter, title, severity, status, enforcement, check, gate). It is not in the repository.

### Master release state (from the master's own records)

Release check PASS 56, HOLD 5, FAIL 0. Self-test 29 of 29 expectations met. No gate signed. The human second rater (Dr Hager Murad) is nominated, not appointed, and has rated nothing. Clinical and legal sign-off, the independent rebuild and the G7 signature are open. Every exemplar paper is "approved as v2.2, Gold pending".

### The nine stages (source-defined, pinned)

| # | Stage | Who runs it | Gate to the next stage |
|---|---|---|---|
| 01 | Planner | generating agent, supervised | blueprint validates; no scenario clash; every planned clinical claim has a named source |
| 02 | Passage writer | generating agent | Part A 850 to 875 words in total; Part B six extracts of 100 to 150; Part C two texts of 700 to 850; every claim sourced or labelled local |
| 03 | Item writer | generating agent | 42 records; `check_records` passes; every quote verbatim; mechanism caps met |
| 04 | Independent no-key solver | a different model family, fresh session | every key reproduced or adjudicated; zero two-answer items |
| 05 | Question-only leakage review | independent model, a person reads it | result on file and read; no numeric pass mark |
| 06 | Human difficulty and ambiguity review | named human rater | G2: stretch achieved or signed exception, two ratings |
| 07 | Originality and clinical safeguards | independent reader; owner signs | every flag has a reason; every claim traces to a source; owner sign-off |
| 08 | Validation and render | script | exit 0, no FAIL; every HOLD listed with who it waits for |
| 09 | Human acceptance | the owner or a named delegate; no agent | G7: explicit item, paper, Rulebook and ZIP record |

Fail-closed rules FC-01 to FC-14 apply across all stages. Three that matter for the build: a solver from the writer's family or one that saw a key voids the solve (FC-08); nothing publishes and no paid generation runs without the owner's separate written instruction (FC-13); an unreadable tool, source or log is a stop, never a pass (FC-11).

## 2. Where the Command Centre stands against those stages

Source: `backend/src/OetLearner.Api/Services/AiCommandCentre/ReadingFactory/`. Updated 17 December: Parts B and C were added in `439362d3f`, the three human sign-off stages in `785ca4892`.

| # | Stage | In the repository today |
|---|---|---|
| 01 | Planner | `rd.plan`: a blueprint for one part per job (A, B or C). |
| 02 | Passage writer | `rd.passages`: Part A texts, Part B extracts or Part C texts. |
| 03 | Item writer | `rd.items`: 20, 6 or 16 items. The three parts are joined into one paper only by the import step, not by the Factory. |
| 04 | No-key solver | `rd.solve`: present. It refuses a Claude provider and the writer's family. The provider is a tunable. |
| 05 | Leakage | `rd.leak`: present. A written answer printed in its own question is also held. |
| 06 | Human difficulty review | Recorded sign-off. Not performed by anyone yet. |
| 07 | Originality and clinical | Recorded sign-off. Not performed by anyone yet. |
| 08 | Validation and render | `rd.validate` plus candidate and tutor PDF and JSON (`AiccRdPdf.cs`). Not ported: print read-back, bank export, release check, self-test. |
| 09 | Human acceptance | Recorded sign-off. Not performed. The publish gate still refuses every Reading publication. |

First coverage matrix of the 183 rules (private copy `reading-rule-coverage-matrix.csv`, one row per rule). I counted a rule as coded only where its id appears in the Reading code; this is a grep, not a behavioural check.

| Coverage | Rules |
|---|---|
| Coded, Part A only (PTA-01, PTA-02, PTA-05, PTA-06, STP-01, all in `AiccRdReport.cs`) | 5 |
| In force, code-enforced, not coded | 51 |
| In force, needs an independent-model step | 6 |
| In force, needs a human-reviewer hold-and-sign step | 67 |
| In force, needs an owner hold-and-sign step | 22 |
| Superseded (nothing to build) | 14 |
| Proposed or pilot-dependent (owner must decide first) | 18 |

What is left: porting the rest of the Python validators into the Command Centre. The coverage table above is the 16 December count. The gap list is in section 4 of document 17.

## 3. Listening source intake

| Item | Result |
|---|---|
| v2.9.3 records patch `TB26 Listening v2.9.3 records patch (1 Dec 2026).zip` | 2,632,977 bytes (equals the Drive listing). SHA-256 `0babd8ae5965f8fdff531056a3f7de1e69cd72010b2a15265c504a108e97f1ce`. The PDF gives no expected value for the patch. |
| Patch manifest | 84 rows: 38 CHANGED, 39 ADDED, 7 REMOVED. Records only: no recording, printed paper, paper source, cue map or G2 booklet changes. |
| Patch contents | Cover letter, correction register (C-1, C-2, H-2, H-3), before-and-after, validation results, owner acceptance sheet, open issues, rulebook addenda 1 to 4, a validator harness, and the producer's cold-rebuild receipt. |
| Baseline v2.9.2 (872,074,950 bytes, expected SHA-256 `15a4a347...625fe4`) | Downloaded and hashed. **PASS: size and SHA-256 equal the PDF.** See section 4. |
| Target v2.9.3 (872,730,379 bytes, expected SHA-256 `5ae6eb82...10af7`) | Not on Drive as one file (the producer's own intake note says so). **Not reproduced:** see section 4. File level passes, archive level does not. |
| Protected material | The patch carries the two owner-and-administrator-only gate documents (G2-E, G2-K) and a holdout pointer. I deleted my extracted copies of G2-E and G2-K without opening them. The encrypted holdout is not in the baseline. |

### What the Listening release says about itself

- Producer's checks: 755 PASS, 76 HOLD, 0 FAIL. The holds are human gates.
- Open gates: G1 keys and marking, G2 difficulty and leakage, G3 clinical and legal, G5 audio perceptual, G6 timed Part A windows, G7 pack integrity, G8 owner release, G9 future generator agent. No gate is signed. Every exam is CONDITIONAL until the owner signs G8.
- The rulebook is v2.0 with four addenda: 200 rules, with addenda 3 and 4 correcting the answer-leakage instructions. A rule is in force only when its `state` says so; text under a history or struck label is not an instruction. The generator-guidance sweep must show 0 active role directives.
- Scope: four exams of 42 questions (24 Part A, 6 Part B, 12 Part C), 40 audio extracts, four full programmes. The four owner-approved clean MP3 derivatives sit in a separate Drive folder and are not in the canonical master.
- The 72 multiple-choice questions keep the producer's locked wording until the independent human G2 study.

## 4. Listening v2.9.3 one-off local build

Owner approval (16 Dec 2026): one download of baseline and patch to the private folder, one SHA-256 and one patch build, nothing else local.

Steps and results (all on 16 Dec 2026, private folder, nothing written outside it):

| Step | Result |
|---|---|
| Baseline download (Drive copy of 1 Dec, anyone-with-link) | 872,074,950 bytes, equals the expected size. About 27 minutes. |
| One SHA-256 of the baseline | `15a4a34700d5cf50386a1eaa9c1ccb3548f82ce9502f092f243b1dbeab625fe4`. **PASS: equals the value in section 4 of the owner's PDF.** |
| Patch preconditions | All 45 CHANGED or REMOVED baseline entries equal the manifest's v2.9.2 hash (the deny-listed ones were not hashed); none of the 39 ADDED paths exists in the baseline; every non-protected patch file equals the manifest's v2.9.3 hash. 0 problems. |
| One patch build | 3,664 baseline entries, minus 7 removed, plus 39 added = **3,696 files**. Equals the producer's cold-rebuild receipt. |
| Per-file check against the producer's v2.9.3 `FILE_INVENTORY.csv` | **3,673 of 3,673 hashable files match, 0 mismatches.** 19 deny-listed files were copied as bytes and not hashed or opened (G2-K, G2-E, G1 answer sheets, holdout pointer). 4 files are not in the inventory by design (the inventory, `index.json`, `MANIFEST.csv`, `MANIFEST.sha256`). No inventory row is missing from the archive. |
| Archive-level hash | **FAIL, not reproduced.** Built: 869,775,997 bytes, SHA-256 `3c0b22af...642fd5`. Target: 872,730,379 bytes, `5ae6eb82...10af7`. |

Why the archive hash cannot match, found by inspecting the result:

1. **The patch does not carry the v2.9.3 `MANIFEST.csv` and `MANIFEST.sha256`.** They are regenerated by the producer's own build (`release34.py`, function `manifest()`), and the patch manifest does not list them. In my archive they are still the v2.9.2 copies: 36 of their rows disagree with the v2.9.3 inventory and 9 rows are not in it. So my archive is not a faithful v2.9.3 master, and I will not present it as one.
2. ZIP bytes also depend on entry order and compression level. The baseline is sorted by name and all deflated; mine kept that order, appended the 39 added files, and used Python's default level. This alone would break a byte match.

What this proves and what it does not: the 3,673 hashable files of v2.9.3 reconstruct exactly from baseline plus patch. It does not prove the assembled v2.9.3 ZIP, and the manifest files are unverified.

To close it, one of: (a) the producer or the owner puts the assembled `TB26_LISTENING_MASTER_RELEASE_v2.9.3.zip` (872,730,379 bytes) on Drive, and I hash it once; (b) the owner approves one more local run in which I regenerate the manifest with the producer's own rule and try to match the compression. I would not promise (b) reaches the same bytes.

The built archive is in the private folder and is **not** a verified archive: nothing has been uploaded, indexed or imported from it.

## 5. Not done, and why

- No rule text, paper or recording from either master is in the repository.
- No Starter validator was run (local compute rule; no Python-free alternative).
- The Reading Part A prototype run failed on 16 December 2026 and produced a draft on 17 December, held on leakage: see section 6. Later results for all three parts are in section 7.
- The four Reading acceptance-evidence files and the six Listening release PDFs on Drive were not opened one by one; the same records are inside the masters and the patch, and I read those.

## 6. Part A prototype run on production (16 December 2026)

Run through temporary manual-dispatch runs with encrypted evidence, on the subscription seats. Topic given: acute gout in primary care.

| Step | Result | Evidence |
|---|---|---|
| Read-only check of seats, switches and source pack | Ran | run 49870842601 |
| Upload of the 17 source files | 17 stored, 17 SHA-256 values equal to the local files | run 49871174026 |
| Factory readiness (source, agent, bundle, generation, solver, both seats) | All items ok | run 49871174026 |
| Plan job 1 (`rd.plan`) | FAILED: reply not accepted, twice | run 49871174026, job `e45d5da1…` |
| Plan job 2, with the required reply fields written into the commission notes | Completed after one resume (another deploy restarted the worker mid-call) | run 49875530495, job `825c11d0…` |
| Blueprint checks I made | 20 items as 7/7/6, 862 planned words, 4 tricky and 3 Level 1 items planned, per-text answer counts consistent | plan evidence |
| Blueprint acceptance | Accepted by the AI operator, not by a person. Source plan and clash list not visible from the job view | run 49882492729 |
| Write job, step 1 (`rd.passages`) | FAILED: both replies ended normally (72,448 and 118,130 output tokens) and were not accepted | run 49888016747, job `8a1238af…` |
| Items, solve, leak and validate steps; candidate and tutor exports | Not reached. No draft paper exists | |

**Cause.** `AiccRdSteps.cs` checked each reply against the uploaded IO schema but never put that schema into the prompt, on all five steps. A second cause: replies were capped at 64,000 output tokens, and the successful rerun needed 73,106 for the passages and 113,635 for the items.

**Fix (17 December).** Commit `84a1700ed`, deployed by Deploy production run 49972702089: the schema is sent with each prompt, the Reading cap is the new setting `aicc.reading.max_output_tokens` (default 128,000), and blank questions or unanswered question ids are refused.

### Rerun on 17 December: a draft exists, verdict HOLD

The same job (`8a1238af…`) was resumed (run 49978835060, result read by run 49981771679). All five steps succeeded. Draft version `49e8c501…`; candidate and tutor PDF and JSON exported to the private folder.

| Check | Result |
|---|---|
| Schema fields, item counts (7/7/6), four texts, numbering, keys, evidence, candidate wording | PASS |
| Word counts: 858 in total (850 to 875); 209, 217, 224, 208 per text (190 to 240) | PASS |
| No-key solver (`gpt-6.3-astra`) agrees with the key on every item | PASS |
| Leakage diagnostic | **HOLD: questions 9, 10, 11, 13, 14, 15, 16, 17, 18 were answered without the texts (9 of 20)** |
| Rule coverage | 4 rules PASS (PTA-02, PTA-05, STP-01, MK-01); the rest HOLD or NOT RUN |

My own reading of the two PDFs (not a clinical or editorial review): question 18 contains its answer ("tophi") in the question itself and no automated check caught it; the sub-headings inside the texts are not visually distinct; the candidate export carries no key or evidence fields. The draft is not usable until the leaking questions are rewritten.

The item reply used 113,635 of 128,000 output tokens, so a 42-question paper cannot be written in one call per step.

**Spend.** No cash charge recorded for any Reading call (`actualChargeUsd` empty, provider `writing-claude-sub` only). The calls used subscription quota on the Claude Max seat that live Writing also uses.

**Production afterwards (run 49889493133).** `aicc.reading.solver_provider` and `aicc.reading.solver_model` back to default, `reading_factory` back to `planned`, the four temporary repository secrets deleted. Still in place: the stored source pack, one draft bundle and the job records.

**Side effect on other work.** One dispatch of mine at 19:17 UTC on 16 December caused GitHub to drop another agent's queued `aicc-acceptance-7dec` run (49882447334). Later dispatches waited for an empty queue.

## 7. Parts B and C, re-checks and planted faults (17 December 2026)

Same temporary encrypted runs on production, subscription seats only. Billed: USD 0. None of this has been read by a clinician, an editor or a second rater, and no screen was opened by a person.

### Latest result per part

| Part | Shape | Automated checks | Version | Run |
|---|---|---|---|---|
| A | 20 items, Texts A to D, 875 words | All PASS, leakage included | `5454b111…` | 50016407588 |
| B | 6 items, six extracts, 855 words | All PASS, leakage included (1 of 6 blind picks matched) | `4967b2e0…` | 50024330230 |
| C | 16 items, two texts of 813 and 800 words | All PASS except leakage: 13 of 16 | `672f5e2e…` | 50013674229 |

The verdict stays HOLD on all three because the rules that need a person or an independent reader are not signed.

### The 42-question draft

The three versions above are joined into one paper on the learner platform (`0e8cc216…`, run 50025313238): status Draft, hidden from candidates, 20 + 6 + 16 questions, 42 points. It is not publish-ready. The platform's validator reports 45 errors: a question-paper PDF is missing for each of the three parts (the upload contract question, section 6 of document 17), and 42 questions are not yet reviewed.

### What was rewritten by hand

- Part A: nine leaking questions, then questions 15 and 8 one at a time. Part B: three leaking questions and one over-long extract, then question 1.
- The AI operator (Claude family, the same family as the writer) wrote these replacements. Only the solve and the leakage check are independent (Codex).
- Some replacements rest on invented local practice details, marked "HOLD: confirm". The owner and a clinician must confirm them before any use.

### Part C and leakage

The blind reader sees all 16 questions at once and rebuilds the argument from them; its stated cues cite other questions. One hand rewrite of the 13 flagged questions did not help (13 flagged before and after), so the writer's original version is kept. The Starter's stage 05 sets no numeric pass mark: a person reads the result. It is held for a human editor.

### Planted faults

Six faults planted in a copy of Part A. All six are now caught (run 50023758259).

| Planted fault | Caught by |
|---|---|
| A question number repeated | numbering FAIL |
| A wrong matching key | no-key solver HOLD |
| A key that is not in the text | evidence FAIL and solver HOLD |
| An evidence quote that is not in the text | evidence FAIL |
| An over-long text with a forbidden word | candidate wording FAIL, word counts FAIL; candidate export refused (409), tutor export allowed |
| A question that prints its own answer | missed on the first run (50008922414). Rule added in commit `9958ace8f`; now leakage HOLD |

This is one set of six faults, not the owner's hidden 20 and 10 cases.

### Cost

Subscription-equivalent, billed USD 0. Plan and write: Part A 8.36 (0.42 per item), Part B 3.94 (0.66), Part C 7.31 (0.46), about 0.47 per item for 42. A re-check costs about 0.07. All recorded Reading calls, failed and repeated ones included: USD 21.34 over 38 calls.

The ledger records per call and per step, not per item, so per-item figures are averages.

### Also checked

- Veterinary VET-05 (run 50009750982): the acceptance check's one "leaked" sentence is a false match that starts in the middle of a word of the case notes. There are 0 whole-word matches in the PDF and the admin task text. The learner view was not re-read. The check now matches whole words.
- Writing cost report (run 50012808546), 45 days: 2,743 ledger calls; 468 Writing calls, USD 74.81 subscription-equivalent or estimated, 0 billed; 27 Writing tasks with calls, 9 with a passing review; 0 possible duplicate billed charges; 0 interrupted calls.


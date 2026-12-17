# Reading, Listening and Writing closeout: checkpoint 1 (16 Dec 2026, updated 17 Dec)

For: the owner, via Faisal. Answers section 2 of the 12 Dec 2026 follow-up PDF ("report and resume") against the 5 Dec 2026 task.

Method: a read-only audit of the repository, the Drive source folders and both owner documents, followed by an independent pass that tried to refute each finding (it corrected 7 rows; the corrected figures are used below). Nothing was built, run, published, downloaded or paid for in this checkpoint. Nothing here is test evidence: the repo has no automated tests by owner directive (6 Oct 2026), so every "PASS" below rests on a recorded production harness run, a self-check or a commit, and "not tested - owner QA" applies to everything else.

Status words: PASS = recorded evidence it works. FAIL = recorded evidence it does not. HOLD = blocked by an owner input, decision, spend approval or human gate. NOT RUN = nothing recorded either way. NOT VERIFIED = I could not check it.

## 1. Bottom line

| Area | State | Evidence |
| --- | --- | --- |
| Writing Factory | 40 rows judged: **24 PASS, 10 HOLD, 6 NOT RUN, 0 FAIL**. The factory is built and has run on production. All 10 HOLD rows need something only the owner can give (section 3). | docs 10 to 16, ops doc of 16 Dec, commits and run ids in section 8 |
| Reading Factory | **Parts A, B and C are drafted on production and joined into one hidden 42-question Draft paper.** A and B pass every automated check; C is held because its questions can be guessed without the texts. Nothing has been read by a person, approved or published. | document 18 section 7 |
| Listening Factory | **Not built.** Only a neutral schema, 24/6/12 validators, a "planned" agent seed and a publish gate that refuses. Single-voice learner TTS and a Placement multi-voice studio exist as reusable parts. | AiccRegistryService.cs:75-78; AiccFdPublishGate.cs |
| Source intake | **Partial.** Reading master and Listening baseline are on Drive at the stated sizes. No SHA-256 could be verified (Drive exposes none; nothing downloaded). The assembled Listening v2.9.3 file **is not on Drive**. The Reading nine stages, Rulebook 1.2 and seven schemas sit inside a zip I have not opened. | section 2 |
| 18 Dec target | **Not achievable for both full papers with audio and human review.** What is achievable is in section 6. | section 6 |
| Spend | **USD 0 billed.** Reading ran on the Claude Max and Codex subscription seats (about USD 21 subscription-equivalent). No Listening spend. | document 18 section 7 |

Branch and PR: `main`, no feature branch and no PR (the repo ships from `main`). Other agents have uncommitted work in the shared checkout; I did not touch it.

## 2. Source intake (what the PDF asked me to verify)

| Item | PDF says | Found | Status |
| --- | --- | --- | --- |
| Reading master zip | 15,267,815 B, SHA-256 3d097a66...b557e | Listed on Drive, 15,267,815 B. The hash is quoted identically by the PDF, the handover and the producer's checksum file, which shows they agree with each other, not that the file matches. | Size PASS. Hash NOT VERIFIED |
| Reading Day-1 Starter zip | Rulebook 1.2, nine stages, seven schemas, prompt scaffolds, exemplars | Listed, 376,284 B. Not opened. Producer checksum file claims 2daaa206...5207. | NOT VERIFIED |
| Reading Rulebook 1.2 | an input to integrate | The handover calls it PROPOSED until you accept it. All 27 exemplars are not Gold-approved. The master's final G7 sign-off is not complete. | HOLD (owner) |
| Listening v2.9.2 baseline | 872,074,950 B, SHA-256 15a4a347...5fe4 | Listed, 872,074,950 B | Size PASS. Hash NOT VERIFIED |
| Listening v2.9.3 patch | applied exactly per its manifest | Patch zip listed, 2,632,977 B. Not opened. | NOT RUN |
| Assembled v2.9.3 master | 872,730,379 B, SHA-256 5ae6eb82...10af7 | **Absent from Drive** (checked by folder list and a Drive-wide title search). Producer receipt: 3,696 files, 755 PASS / 76 HOLD / 0 FAIL, a producer self-run; an independent run is still required for G7. | HOLD (see decision 3) |
| Four approved audio programmes | do not regenerate | Four MP3s present: 91,899,053 / 86,871,004 / 89,409,061 / 94,599,070 B; about 38.3, 36.2, 37.3 and 39.4 minutes per the producer receipt. Hashes NOT VERIFIED. No code guard stops them being regenerated or overwritten. | Present. Guard missing |
| Release evidence (six PDFs) and Reading acceptance evidence (four files) | C-1/C-2/H-2/H-3, Addenda 2-4, open gates | Listed, not read. The Listening correction register, addenda and open-gates PDFs are the source for the Listening rules. | NOT RUN |
| Deny-list (holdout .gpg, G2-K, G2-E, gate answer sheets) | exclude before indexing | The holdout files were not found in the listed folders and I opened none. A patch folder found by search ("09 - ... PATCH v2.9.3") contains a human gate pack with G2-E and G2-K material; I did not open it. | Not accessed |

Document conflict: the 1 Dec handover says "do not request fresh audio production"; the 5 Dec task and the 12 Dec PDF require new ElevenLabs audio for a new paper while forbidding regeneration of the four approved programmes. I am treating the later documents as governing.

## 3. Writing Factory: status of the 40 rows

Rows are the 5 Dec requirements (W-02.a to .u) plus the shared rules that apply to Writing (X-xx). Corrections from the refutation pass are applied.

**PASS (24).** Funding gate and benchmark cap (W-02.a). Generation modes and profession detection (.b). Clinical timeline, single word counter and validators, self-checks 285/285 and 296/296 (.c). Pharmacy letters approved and published through the gates (.f). Pharmacy Stimulus PDFs built and attached, admin side (.g). Handwriting page-reader, admin side, doc-only evidence with no run id (.j). Coverage sweep 22/22 (.k). Bulk upload and batch review by harness (.l). Repeat grade B and reviewer evidence rule D, sizing run: max spread 10 marks, no band change (.n). AI routing and funding acceptance, run 49639214905: 64 PASS / 0 FAIL / 8 PENDING (.q). No automatic change to the live Writing runtime from the new work (W-01). Retention of acceptance tests without false claims (W-02). Version-pinned prompts and approval states (X-10). Existing Command Centre architecture reused (X-11). Generation, review, approval and publication are separate steps (X-12). Spend caps, cost confirmation, idempotent retries, 0 duplicate charges (X-20). Cost ledger (X-21). Draft and review-copy separation (X-22). No auto-change to live banks, at gate level only: no before/after hash of the live bank was recorded (X-23). Fail-closed approval (X-25). No public Gold release path (X-26). A single-model pass never labelled error-free (X-36). End-to-end demonstration on production with logical Draft/Staging/Production pointers (X-42). Owner-approved budgets recorded for the 6 to 12 Dec paid runs (X-43).

**HOLD (10), each needs the owner.**

| Row | What is needed |
| --- | --- |
| W-02.d Pellow clinical timeline | A named clinician to review it |
| W-02.e Veterinary Writing, five original tasks | Updated 17 Dec (this row first said none were published): the five tasks are published. The acceptance check had failed on VET-05, where 1 of 20 Model Answer sentences was found before submission (runs 49179040743, 49357586073). Run 50009750982 shows a false match: it starts in the middle of a word of the case notes, and there are 0 whole-word matches in the PDF and the admin task text. The learner view was not re-read. The check now matches whole words; a paid re-run of `vet-accept`, which needs your OK, closes the row. |
| W-02.i Paper-Based real pen samples | Genuine de-identified pen samples with their tasks and notes |
| W-02.o AT-W8 consistency and two-marker study | A tolerance, the blinded study, and an isolated staging entry (open decision D-08) |
| W-02.p and X-32 Planted-error suite and Golden Set | The owner-held hidden cases (D-05): 20 planted-error and 10 clean cases |
| W-02.t Anthropic API funding | A funding decision. Console balance read -0.02 USD on 12 Dec; the ledger shows 2.77 USD of the 200 USD grant, below the 3.00 floor, so the API hop is left out. A review of the 110.45 USD 30-day cash spend is pending. |
| W-02.u, X-24, X-47 Owner sign-off | Written sign-off on the exact release (3664a6c633dc) and on the Pharmacy letters published 10 Dec. No sign-off is recorded anywhere. |

**NOT RUN (6).**

| Row | What closes it |
| --- | --- |
| W-02.h and X-17 Learner-side Pharmacy check | Runnable. The `pharmacy-paper` PP2 harness step tests Stimulus PDF delivery and "no Model Answer before submission" on a disposable learner whose device exemption is withdrawn afterwards. Needs your spend approval. A read-only attempt on 17 Dec (run 50013856679) got 404 on both tasks because the stored test learner is a Medicine account, which is expected for profession-locked tasks, so it proves nothing about Pharmacy. |
| X-13 Different model families for drafting and review | The code enforces provider diversity among reviewers only. Since 15 Dec the factory drafts on Claude Max; reviewers include Codex. A read-only ledger check can show the families used; a guard would need code. |
| W-02.m Admin screens opened by a person | Owner QA |
| W-02.r 15-minute fresh-submission run | Isolated environment and a cap |
| W-02.s Reviewer all-seats-down fault run | Fault-injection approval |

Also open and not in the 40 rows: the Paper-Based funding and stuck-assessment fix is live (builds 49638850181 and 49642244087) but its acceptance matrix is 0 of 18 executed and the incident is not closed (another agent owns it). The 5 Dec acceptance report PDF cited by doc 10 is not on disk and has no git history.

## 4. Reading Factory against the PDF

| Requirement | Status | Evidence |
| --- | --- | --- |
| Nine-stage source-defined workflow | partial | Stages 01 to 05 and 08 run. Stages 06, 07 and 09 are recorded human sign-offs and none has been given. Not all of the Starter validators are ported. |
| Integrate Starter, Rulebook 1.2, seven schemas, validators, addenda, corrections, scoring, examples; pin versions | partial | 17 source files stored with matching SHA-256 (run 49871174026); the reply schema is sent with each prompt. Rulebook 1.2 stays PROPOSED. |
| Supervised Part A prototype | PASS on automated checks, not reviewed | 20 items, all checks pass after leaking questions were rewritten. The blueprint was accepted by the AI operator, not a person. |
| Part B (6 items) and Part C (16 items, 2 x 8) | B PASS on automated checks; C HOLD | C: 13 of 16 questions can be guessed without the texts; a human editor is needed. |
| 42-question paper | drafted, hidden | Draft paper on the platform, hidden from candidates and not publish-ready: no question-paper PDF per part, and no question reviewed. |
| Blind no-key solver, different model family | PASS | `gpt-6.3-astra` on the Codex seat agreed with every key on the final versions. |
| Clinical/source verification stage | HOLD (person) | The sign-off step exists; nobody has signed. Clinical claims are unverified. |
| Editorial review, marking, release transitions | partial | Sign-off stages exist, not tried by a person. The publish gate still refuses all Reading publication. |
| Candidate booklet PDF, platform JSON | partial | Candidate PDF per part; the import into a hidden Draft works. The platform also wants a question-paper PDF per part, which depends on conflict 7 in section 6. |
| Tutor pack with per-option rationale | PASS (code), not tested - owner QA | The tutor PDF prints the rationale and why each other option is wrong. |
| Inverse-cue, polarity, predictability, run/cycle checks | FAIL | Generic heuristics exist for the neutral schema only and are not wired to the factory output |
| Rule-coverage matrix | partial | Coded logic for 7 rule ids; every other rule defaults to HOLD |
| Planted-error regressions | 6 of 6 on one set | One Part A set of six planted faults (run 50023758259). Not the owner's hidden 20 and 10 cases. |
| Per-item cost records | FAIL | The ledger records per call and per step, with no item id. Averages are in document 18 section 7. |
| No keys in candidate screens, exports or APIs | partial | Candidate export is a field-by-field whitelist; endpoints are admin-only; nothing connects to the learner platform yet |

Reusable foundations: the job, ledger, review and state-machine spine; the QA Lab; the 20/6/16 neutral validators; the Writing and Speaking publish adapters as a template; the platform's manifest import into a NEW hidden Draft paper (`ContentPaper` default Draft, `CandidateVisible` false), its grading and revision machinery, and `ReadingQuestionReasoning` as the natural home for per-option rationale.

## 5. Listening Factory against the PDF

| Requirement | Status | Evidence |
| --- | --- | --- |
| Factory agent, jobs, endpoints, tunables, admin tab | FAIL (not built) | None exist; the agent cannot activate while 5 owner dependencies are open |
| Generation: Part A 24 (two consultations x 12 gaps), Part B 6, Part C 12 | FAIL (not built) | Schema and counts only; the schema has no gap-type item. AT-L1 to AT-L4 are "pending source". |
| ElevenLabs cast, versioned voice settings, licensed voice IDs | partial | The learner TTS provider ignores the speaker and uses one default voice. The licence and consent register is Speaking-scoped. Presets are mutable and unversioned. |
| Segment cache, regenerate only changed or failed segments | partial | A line-level text cache exists; nothing is manifest-driven |
| Whole-programme assembly of about 40 minutes with instructions, cues, silences | FAIL (not built) | Per-extract WAV only. The platform's Admin Sequence Builder models the learner sequence and could be reused. |
| Stems, transcript, production manifest, cue/QC report | FAIL (not built) | Placement has an objective PCM quality gate (warnings only) |
| Transcribe the rendered audio and check it against the script | partial | A Whisper/Gemini engine exists for existing papers; the factory's audio-auditor role (R7) is "not built" |
| Never regenerate the four approved exams | FAIL | No guard found |
| Candidate booklet and JSON separate from the tutor key | FAIL (not built) | The Reading factory is the pattern |
| Computer-based playback and Part C restrictions | PASS (code), not tested - owner QA | ListeningModePolicy; commits 3664a6c63 and 7b7062374 (16 Dec) |

## 6. Conflicts between the PDF and the repo rules

1. **No staging exists.** The PDF requires end-to-end staging proof. D-08 (an isolated staging) is still open. Writing used logical Draft/Staging/Production pointers on production; hidden Draft papers never reach learners.
2. **No automated tests.** The PDF asks for planted-error regressions and tests. CI test runners are banned (6 Oct 2026). The permitted route is the in-app QA Lab and admin-click self-checks (carve-out of 12 Nov 2026), which I would use.
3. **No local compute.** Hashing 872 MB archives and rebuilding Listening v2.9.3 is compute. The rule allows only GitHub Actions, and GitHub-hosted runners need the repo public, which must not carry confidential sources.
4. **`AGENTS.md` still says the Reading and Listening factories are "deferred, not built"** and `02-REQUIREMENTS-REGISTER.md` still says "not compiled". Both are stale and need an owner-confirmed update.
5. **Funding of the independent solver.** The writer is on Claude Max, so the blind solver must be a non-Claude family. Gemini is at its spend cap (15 Dec), the OpenAI Support grant expires 16 Dec 23:59 UTC and the Anthropic API is out of credit. Codex subscription seats are the non-Claude route that costs no cash.
6. **Player timing.** On 16 Dec the player moved to official measured timing: no pre-audio reading and checking time equal to the section clock minus audio played. A generated programme with preview and checking windows baked into the audio must be reconciled with that.
7. **Reading upload contract.** `READING-UPLOAD-ZERO-DEVIATION-CONTRACT.md` makes official papers PDF-first. The factory produces HTML texts. Which contract governs generated papers needs your decision.

## 7. Spend and approvals

- Spent today on providers or the Command Centre ledger: USD 0. The audit itself used this session's model capacity only.
- Approvals on record for Reading or Listening paid runs: none. Writing approvals were per run (6 to 12 Dec) and are used up.
- Estimated cost shape, labelled as estimates, not measurements: Reading generation and blind solving on subscription seats cost no cash. Listening audio is the cash item: the repo's own estimate rate is USD 0.30 per 1,000 characters, and the producer receipt shows about 1,620 to 1,810 seconds of speech per programme. A full paper plus a prototype and retries should be budgeted in the tens of dollars, not hundreds. I will request an exact cap before any paid run.

## 8. Plan

| Date | Deliverable | Depends on |
| --- | --- | --- |
| Wed 16 Dec | This checkpoint. Four decisions asked (section 9). | none |
| Thu 17 Dec | Read the Reading acceptance evidence and the six Listening release PDFs through the Drive connector. Open the Day-1 Starter. Extract the nine stages, seven schemas and Rulebook 1.2 into a rule registry and the first coverage matrix. Close the Writing NOT RUN rows that need no owner input. | decisions 2 and 4 |
| Fri 18 Dec | Writing closeout table with every row that can close. Reading: Part A prototype run with logs (pack upload, blueprint accepted, solve, leak, validate, exports). Listening: verified source intake and the programme design (cast, timeline, cue model). | decisions 1 to 4; Super Admin activation |
| By about Wed 23 Dec (estimate) | Reading end-to-end: Part B and C, stage plumbing, 42-item paper, tutor pack, platform JSON and hidden Draft import, planted-error set, per-item cost | Starter contents; solver funding; staging decision |
| By about Wed 30 Dec (estimate) | Listening end-to-end: generation, review, ElevenLabs programme with stems, transcript, cue/QC report | v2.9.3 verified; voice IDs; Listening spend cap |
| After that | Joint acceptance QA, then your human listening review and gates G1 to G8. These dates move one-for-one with any late approval. | the owner |

The dates in the last three rows are my estimates, not commitments. Each deploy takes about 10 minutes and nothing can be compiled locally, so a compile error costs a full cycle.

## 9. What I need from the owner

Answered on 16 December: items 1 to 4 (staged delivery, the two downloads, a one-off local v2.9.3 build, subscription seats only). New on 17 December: a human editor for Part C; confirmation of the invented local practice details in Parts A and B; named people for the three Reading sign-offs.

1. **Scope and date.** Accept staged delivery (18 Dec = checkpoint, Writing closeout, Reading Part A prototype, Listening intake and design; full papers on the later dates), or name what to cut.
2. **Downloads.** Approve a read-only download of the Reading Day-1 Starter (376,284 B) and Reading master (15,267,815 B) into a private folder outside the repo.
3. **Listening v2.9.3.** The assembled file is not on Drive. Either the producer uploads it, or someone rebuilds it from the 872 MB baseline and the patch. Rebuilding and hashing need a one-off, owner-written exception to the local-compute rule, or a private runner.
4. **Spend.** Approve per-job caps and the solver route for the Reading and Listening paid runs.
5. **Writing, owner-only:** the five Veterinary tasks; pen samples; hidden planted-error cases; a clinician for Pellow; sign-off on release 3664a6c633dc; the Anthropic funding decision; an isolated staging entry.
6. **Listening:** the licensed ElevenLabs voice IDs and accents to use, and confirmation that the 4 approved recordings are to be locked against regeneration.
7. **Reading:** whether Rulebook 1.2 may be used as PROPOSED, with every output labelled non-Gold, and which import contract governs generated papers.
8. **Rules file:** your confirmation to replace the "deferred, not built" sentence in `AGENTS.md` and to record the new admin-click checks as carve-outs.

## 10. Evidence index

- Reading Factory slice 1: commit 737bb3628 ("Not compiled yet" in its message); follow-ups ad46dc9d9, 1da6fa480, 3224830a6; Build images 49122048874 and Deploy production 49122613884, both SUCCESS at ad46dc9d9 on 13 Dec (VERIFICATION.md rows 159 and 161).
- Listening player: commits 3664a6c63 and 7b7062374 (16 Dec), not tested - owner QA.
- Writing: docs/ai-command-centre/10 to 16; docs/ops/AI-ROUTING-FUNDING-ACCEPTANCE-2026-12-16.md (runs 49638952830 and 49639214905); docs/reports/2026-12-12-closeout-evidence-register.md; runs 48466523954 and 48516735694 (Pharmacy approve and publish), 48707840770 (Stimulus PDFs), 48596899431 (coverage sweep 22/22), 48857759430 and 48866422776 (repeat grade check and sizing), 48826234507 and 48827936177 (Veterinary status).
- Not re-checked on GitHub: most run ids above exist only in prose documents and not in the committed VERIFICATION.md. Ledger rows record several of them as FAILURE (artifact-quota or expected-BLOCKED outcomes) while the documents call them PASS; those are listed as unexplained discrepancies, not defects.
- Not checked: whether the live site runs the newest release (the X-Oet-Release header was not read); the contents of the Reading Starter, the Listening PDFs and every checksum.

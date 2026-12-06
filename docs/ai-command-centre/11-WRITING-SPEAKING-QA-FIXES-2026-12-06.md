# Writing & Speaking Factory - QA fixes implementation record (6 Dec 2026)

Source: "Writing & Speaking Factory - All-profession acceptance review" (5 Dec 2026), with the owner's instruction "implement 100%"
and the note that about 10 USD was spent testing and the same items were still stuck.
This file is the engineering record. It follows `10-FINAL-FIXES-IMPLEMENTATION-2026-12-05.md`.

Status words follow the brief: PASS / FAIL / BLOCKED / NOT RUN / N/A.

- No automated test exists or was run (owner directive 2026-10-06) and nothing was compiled on the workstation. The release is
  commit `869c3b4e0`. Its `Build images` run (47607085002, API and web) and its `Deploy production` run (47607860845) succeeded,
  and the live serving slot was verified to carry that SHA. The Actions run ids are also written by `pnpm run ax:record` into
  `VERIFICATION.md`.
- **Result of the on-demand checks on the live release, 6 Dec 2026 (admin click, writes nothing, calls no provider):**
  the Command Centre self-check (Review centre) shows 128 of 128 passed and the Writing validator self-check (Admin > Writing)
  shows 282 of 282 passed. Every new row named in section 6 was in those runs. A "self-check PASS" below means exactly that:
  the real rule behaves as specified on an invented fixture. It does **not** mean a particular QA draft, letter or PDF is clean;
  those stay NOT RUN until they are regenerated, re-validated or run.
- Paid production runs are not made by the code change. They need the owner's go-ahead and spend cap (section 2.5).

## 1. Status at a glance

| QA item | What changed | How it is proved | Status |
| --- | --- | --- | --- |
| P0 Full Writing assessment funding path | The gate now reads the real providers on the grading order, one by one (section 2) | Self-check group "Final fixes A-01" (5 new rows), then one paid run per profession | Code: implemented. Self-check PASS (5 new rows). Live proof: BLOCKED on the owner's go-ahead and spend cap (the funding itself is in place, section 2.5) |
| Seven professions have no authoring route | Tunable default lists all 12; role keywords added; no silent Medicine anywhere (section 3) | Self-check group "Writing Factory QA 5 Dec"; the Writing Factory profession list | Implemented. Self-check PASS (6 rows). The live Writing and Speaking forms list all 12 and production has no saved override. Real generation per profession: NOT RUN |
| Speaking: candidate cues too specific | Validator rule 1 and a generation-prompt rule (section 4) | "Speaking QA fixes (6 Dec 2026)" rows 1-2 | Implemented. Self-check PASS |
| Speaking: role-player leaks before the trigger | Validator rule 2 (section 4) | Rows 3-4 | Implemented. Self-check PASS |
| Speaking: conflicting trigger definitions | One printed rule for the role-player card, the persona and the live patient prompt; divergence check (section 4) | Rows 5-6 | Implemented. Self-check PASS |
| Speaking: Dentistry detector armed on a greeting | Greeting guard, distinctive-word trigger matching, condition dated at the turn that meets it (section 4) | Rows 7-8 | Implemented. Self-check PASS |
| Speaking: Radiography unsolicited teach-back | Validator rule 4 (section 4) | Row 9 | Implemented. Self-check PASS |
| Speaking: Pharmacy inhaler role | Validator rule 5 (section 4) | Row 10 | Implemented. Self-check PASS |
| Speaking: Medicine, Nursing, Physiotherapy, Dietetics, Optometry, Podiatry, Speech Pathology, Veterinary, Occupational Therapy defects | Same rules and prompt rules; not separately proven per profession (section 4.2) | Regenerate or re-validate each QA draft, then read its findings | Implemented. Not separately proven per profession. Real drafts: NOT RUN |
| Writing: false "not a complete sentence" findings | Fragment detector reads finite evidence through titles, brackets, linkers (section 5) | Validator self-check, "Correct English" rows starting "QA 5 Dec" (5 rows) | Implemented. Self-check PASS |
| Writing: Mx and title findings | `Mx` recognised wherever titles are matched (section 5) | Validator self-check, group "Mx title" (3 rows) | Implemented. Self-check PASS |
| Writing: repeated task boilerplate | The task sheet prints each standard answer line once (section 5) | "Writing Factory QA 5 Dec" rows 1-3, then read one real case-notes PDF | Implemented. Self-check PASS. A real case-notes PDF: NOT RUN |
| Writing: nearly empty model-answer PDF page | Model answer is drawn on one page, scaled to fit (section 5) | Library export fidelity verification on a real model answer | Implemented. No self-check row covers it. A real PDF: NOT RUN |
| Writing: Pellow draft stays blocked | Unchanged. The W-02 clinical timeline check still raises a HIGH finding (record 10) | The existing self-check rows of W-02 | Unchanged. Clinical review before acceptance: NOT RUN (human) |
| Answer-only adds a version without changing the source notes | No code change in this pass | One paid answer-only run, then compare the notes | NOT RUN (needs a paid run) |
| PDFs clean and correctly paginated | Boilerplate and one-page changes above | Open the produced PDFs | NOT RUN |
| Live audio, timer, transcript, billing | Not changed | Person runs real audio | NOT RUN (human) |
| Handwritten OCR, real-audio two-card mock | Not changed | Person runs them | NOT RUN (human) |

## 2. P0 - the full Writing assessment funding path

### 2.1 What the QA found

The production gate could not verify the provider `writing-grading-order`, so every full assessment paused with
`aicc_funding_unverified`. The review's instruction was: do not bypass the shared funding control and do not create a nominal grant.

### 2.2 Root cause

The funding gate (A-01 of record 10) checks a provider code against the credit grants and the owner's authorised list.
A full assessment sent the gate a label, `writing-grading-order`, which is the name of a route and not of any provider.
No grant or authorisation can ever name it, so the gate could never pass. It was a defect in what was asked of the gate,
not a missing grant.

### 2.3 What changed

- `AiccLedgerService`: new `AiccRouteHop`, `CheckRouteAsync` (the gate applied to a list of real provider codes) and
  `RouteWhy` / `FundingReason` (the plain reason a hop is refused, naming the real provider).
- New `Writing/AiccWrFullRoute.cs`: `IAiccWrFullRouteResolver` reads the saved Writing grading order after the API credit
  guard, which is the order the grader really runs, and runs `CheckRouteAsync` on every hop. It reads the secondary
  reviewer's order the same way when the reviewer would run. It writes nothing and calls no provider.
- `AiccWrAssess`: the enqueue step refuses with `aicc_funding_unverified` only when NO grading provider passes, and the
  message names the real providers and says nothing was charged. The worker resolves the route again when it runs, so a change
  made between the click and the run is respected. The ledger line (kind `assessment_full`) names the provider that served the run.
- `WritingLetterAssessmentModels`, `WritingSubmissionEvaluationPipeline` (`CallRubricAsync`) and `.AdminAssess`: the request
  carries `AllowedProviders`; the grader keeps only those hops, after the credit guard, in the saved order. It never falls over
  to a provider that did not pass. The result records `GradingProvider`.
- Secondary review: it runs only when every provider of its order passes. Otherwise it is left out, the scores are the primary
  grade, and the report says so with the reason (`SecondaryReviewSkipNote`).
- `AiccPgBenchmark`: the same gate and the same refusal outcome, and its ledger line names the serving provider.

### 2.4 What the gate does now

| Provider on the grading order | Funding class | Runs? |
| --- | --- | --- |
| Paid API with an active API credit grant (for example `anthropic`) | `api_credit` | Yes |
| Any provider the owner added to `aicc.billing.authorised_providers` | any | Yes, by its own code |
| Claude Max pool (`writing-claude-sub`, `writing-claude-sub-2`) | `subscription` | Only if authorised |
| Gemini (`gemini-text`) with no grant | `unverified` | Only if authorised |
| A provider whose credit is spent | `cash` | Only if authorised |

The permanent grading order is the paid Anthropic API, then the Claude Max pool, then Gemini (AGENTS.md). Confirm the codes on the
AI Pipelines page. `aicc.billing.require_verified_funding` stays ON. Turning it off is a bypass and is not part of this fix.

### 2.5 What is already in place on production, and what is still the owner's decision

I did not record a credit grant, did not add a provider to the authorised list, did not change any setting and did not start a paid
run. The production admin was read, read-only, on 6 Dec 2026 before this release was live:

- **Funding is in place for the grading hop.** AI Pipelines > Credits & grants holds an active API credit grant for the paid
  Anthropic API (kind API credit, 190 USD grant, 175 USD remaining, expires 27 Dec 2026, renews every month). An older
  200 USD promotional grant is exhausted. The gate passes `anthropic` with no new grant and no authorisation.
- **Grading order in force (version 10):** Anthropic API, Writing Claude (Max), Writing Claude account 2 (Max), Gemini. With no
  authorisation only `anthropic` passes, so a full assessment is limited to the paid API. If that call fails the run fails with
  its reason; it never falls over to a provider that did not pass.
- **Reviewer order in force (version 3):** three Codex subscription accounts, then the Anthropic API. Subscription funding is not
  verified, so the secondary review is left out of a full assessment and the report says so (primary grade only). To include it
  the owner adds `writing-codex-sub`, `writing-codex-sub-2` and `writing-codex-sub-3` to `aicc.billing.authorised_providers`;
  whether the vendor terms allow that use is the owner's decision.
- **Command Centre allowed providers** (Operations > Provider status board): only `anthropic` and `gemini-text`. A full assessment
  follows the saved grading order, not that list, exactly as before this change.
- **`aicc.wr.professions`** showed no saved value (the old default of five professions, Reset greyed out). After this release the
  box should show all 12.
- **Cost.** The AI Pipelines cost table shows 0.52 USD for the one letter graded on the paid API that day, and 1.15 USD for two
  successful paid-API grades in the last 7 days: about 0.5 to 0.6 USD per graded letter, so about 7 USD for 12 runs.

What only the owner can decide, to run the live proof:

1. The go-ahead and the spend cap for the paid runs (about 7 USD for 12 on the existing credit; a cap of 10 USD is enough), as the
   review asked for tests under an agreed cap. The daily dollar cap on the Command Centre must leave room.
2. Whether the secondary review should be part of the proof (the three Codex accounts above).
3. Then one full assessment per profession from Admin > AI Command Centre > Writing > Assess candidate letter, one fixture each.

### 2.6 What a good run shows

- A score and the source-grounded feedback for that letter.
- Exactly one ledger line of kind `assessment_full` for the run, naming the provider that served it (not `writing-grading-order`
  unless the serving provider could not be read) and its billing account and funding class.
- The normal AI usage rows for the physical calls, under the admin's own user id.
- The notes and the QA draft untouched: the assessment writes no submission, grade, credit or notification row.

## 3. Seven professions

The review found Radiography, Dietetics, Occupational Therapy, Optometry, Podiatry, Speech Pathology and Veterinary had no
authoring route, and that a missing profession quietly became Medicine.

- `Tunables.AiccWriting.cs`: `aicc.wr.professions` now defaults to all 12 (Medicine, Nursing, Pharmacy, Physiotherapy,
  Dentistry, Radiography, Dietetics, OccupationalTherapy, Optometry, Podiatry, SpeechPathology, Veterinary).
  **A value saved on the Tunables page wins over the code default.** If an administrator saved a shorter list earlier, the seven
  stay unavailable until that value is cleared (blank returns to the default). On 6 Dec 2026, before this release, production showed
  no saved value for it, so the default applies. Its own hint says to add a profession only after its approved rulebook and
  templates exist: generation refuses a profession the rulebooks do not know (`aicc_profession_unknown`), and an unreleased rule
  pack still stops the assessment.
- `AiccWrFactSkeletonValidator`: role keywords for the seven, so the role check can recognise the recipient and the writer.
- `writing-import-panel.tsx`: no default profession (not the first of the list, not Medicine). The profession is required before
  Confirm, and an empty list says to add professions on the Tunables page.
- `AiccWrPrompts.ReadInput`: a job input with no profession, or unreadable input, is refused with `aicc_job_profession_missing`.
  The case-notes prompt no longer falls back to Medicine.
- `AiccSpScenarioService`: Speaking "Auto" now needs the description to name a profession, otherwise it refuses with a field error
  and creates nothing. The Speaking scenario editor starts with no profession and refuses to save without one
  (`speaking-scenario-editor.tsx`); the generate card says "you must name one there" (`speaking-generate-card.tsx`).

## 4. Speaking fixes

### 4.1 The rules added (all in code the validator and the live runtime already use)

1. **Candidate cue names the trigger.** `AiccSpChecks.QaConsistency` flags a candidate task whose text carries a hidden fact's
   trigger (a `hidden_fact_leak` finding on `candidateCard.tasks[n].text`). A task that only says what to cover is not flagged.
2. **Role-player reveals a hidden fact early.** A role-player prompt that carries a hidden fact's own words before its trigger is a
   HIGH finding on `interlocutorCard.prompts[n].text`. A prompt with no hint is not flagged.
3. **One trigger rule, printed from the fact.** `AiccSpDisclosure.Rule(fact)` builds the single rule text. The role-player card
   (`ComposeHiddenInformation`, which never drops an alsoAccept entry), the persona (`PersonaFactLine`) and the live patient
   prompt (`AiccSpPatientPrompt`) all print it word for word. `AiccSpPlatformMapper.RuleDivergence` flags a hand-edited
   role-player rule that no longer matches its fact.
4. **Unsolicited teach-back.** A role-player line that repeats the explanation back without waiting for the candidate is a
   `rule_violation`; the same line made conditional on the candidate asking is not.
5. **A device or medicine with no role.** An inhaler with no preventer or reliever role is flagged; one that names its role is not.
   (The device pattern was also corrected: generic "patch", "patches" and "pump" no longer count as devices.)

### 4.2 The Dentistry detector

The simulation traced the smoking trigger as met by the greeting at turn 1 ("Hello, good morning, I am Dr Khan, how are you today?").
Three changes in `AiccSpSimulation` and `AiccSpScenarioModel`:

- `AiccSpText.IsGreetingOnly`: a turn that is only a greeting or a self-introduction never arms a trigger.
- `TriggerHit` matches on the distinctive words of the trigger (`TriggerRoots`, `Root`, a list of generic words to ignore), not on
  words every trigger shares.
- The turn on which a condition is met is the turn that meets it, so a fact disclosed in reply to the greeting is reported as
  premature and the real question later is reported as disclosed correctly.

### 4.3 The generation prompts

Both Speaking generation prompts now carry `ConsistencyRules`: candidate tasks say what to cover and never how; nothing a hidden
fact depends on appears on the role-player side before its trigger; every hidden fact carries the detail needed to disclose it
(timing, duration, sequence, frequency); a trigger is stated once, in the fact; no teach-back unless asked; a medicine or device
states its role once; near-synonymous symptoms get distinct trigger words.

### 4.4 Per-profession defects of the review

Medicine (cue gives the trigger), Nursing (early fear), Physiotherapy (giving-way hint), Dietetics (cooking trigger) and Radiography
are one family: a cue or prompt carries a trigger or a hint of the fact. Occupational Therapy (persona against near-fall triggers),
Veterinary (wound-care triggers narrower than the persona) and the rest of the conflicting-trigger cases are fixed by printing one
rule from the fact. Pharmacy and Dentistry have their own rows. Optometry (tired eyes against fatigue), Podiatry (timing hidden
fact) and Speech Pathology (strategies supplied) are covered by the generation prompt rules and the distinct-word matching; there
is no separate validator rule for them, so **they are the least proven**.

Existing QA drafts were not rewritten, published or overwritten. A stricter validator may raise new findings when a draft is
validated again; those are real findings to repair, and they are expected.

## 5. Writing fixes

- **False "not a complete sentence" (`sentence_fragment`).** `WritingRuleEngine.SeniorAuditG1` now finds finite evidence through a
  titled subject (`Mrs Jones`, `Mx Lee`), through a bracket before the verb (`Mrs Jones (aged 78) jogs every morning.`), after an
  introductory clause and after linkers or coordinators. A bare noun phrase and a titled name with a bracket and no verb are still
  fragments (two rows prove the check was not simply switched off).
- **`Mx` and titles.** `Mx` is a title everywhere titles are matched: the abbreviation list (a full stop after `Mx` does not end a
  sentence), the name rules, the salutation and Re: line rules, the Model Answer editorial check, the showcase and task-understanding
  services and the canon engine's name check. `Miss` was deliberately not added: with case-insensitive matching it would match the
  verb "miss" and weaken the pronoun re-anchor check.
- **Repeated task boilerplate.** `AiccWrTaskSheet.Plan` (in `Library/AiccOetPdf.cs`) decides what the case-notes PDF prints. Each
  standard OET answer line ("Expand the relevant notes into complete sentences", "Do not use note form", "Do not include irrelevant
  information", "Use letter format") is printed once, whether or not the stored instruction already contains it, and the
  recipient and purpose are not repeated. The case-notes prompt now says the instruction holds only the task sentences.
- **Nearly empty model-answer PDF page.** The model answer is drawn in a one-page frame (`Frame(..., onePage: true)`, scaled to fit),
  so a few spilled lines no longer make a second page. A very long answer prints in a smaller size.
- **Pellow.** Not changed. The W-02 clinical timeline check still blocks it with a HIGH `clinical_safety` finding, and a clinician's
  review before acceptance remains a human step.
- **Answer-only and the source notes.** No code change here. The mode already adds a version and reuses the saved case (record 10,
  W-01). The review asks for proof, which needs a paid run.

## 6. The on-demand checks to run after the release

None runs in CI and none calls a provider or writes anything.

| Where | Group | Rows |
| --- | --- | --- |
| Admin > AI Command Centre > Self-check | Final fixes A-01 | A full assessment runs only on the providers that pass the funding gate; a provider the owner authorised by its own code joins the route; with no provider cleared the run is paused and names the real providers; an empty grading order is paused with its own reason; the secondary review runs only when its whole order is cleared |
| Admin > AI Command Centre > Self-check | Speaking QA fixes (6 Dec 2026) | 10 rows, one per case in sections 4.1 and 4.2 |
| Admin > AI Command Centre > Self-check | Writing Factory QA 5 Dec | Boilerplate already in the instruction is not printed again; a task-only instruction gets every standard line once; a standard line already present is skipped; no profession is refused; unreadable input is refused; a stored profession is kept |
| Admin > Writing hub > Validator self-check | Correct English, rows starting "QA 5 Dec" | 5 rows (3 complete sentences, 2 fragments that must still be found) |
| Admin > Writing hub > Validator self-check | Mx title | 3 rows (`Dear Mx Khan,` and the Re: line raise nothing; an untitled adult Re: line and a first-plus-last-name salutation are still held) |

A red row is a defect in this change. Report the row name and its detail text; it is the fastest way to find the fault.

## 7. Human-run and blocked items

| Item | Status | Why |
| --- | --- | --- |
| 12 paid full-assessment runs, one per profession | BLOCKED | The owner's go-ahead and spend cap; the funding is in place (section 2.5) |
| Answer-only version proof, PDF pagination on real files | NOT RUN | Needs paid or real generated files |
| Live audio, timer, transcript and billing for Speaking | NOT RUN | Needs a person with real audio |
| Handwritten OCR | NOT RUN | Needs real handwriting pages |
| Real-audio two-card mock | NOT RUN | Needs a person |
| Clinical review of Pellow and of the Speaking scenarios | NOT RUN | A clinician's decision. The platform supplies no clinical content |

## 8. Evidence table to fill during the live run

One row per profession and feature. Cost is the real usage cost, recorded for a successful and for a failed attempt.

| Profession / feature | Release SHA | Deployment ID | Fixture / asset / job ID | Model and route | Duration | Outcome | Evidence link | Cost, success | Cost, failed |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Full assessment: Medicine | | | | | | | | | |
| Full assessment: Nursing | | | | | | | | | |
| Full assessment: Pharmacy | | | | | | | | | |
| Full assessment: Physiotherapy | | | | | | | | | |
| Full assessment: Dentistry | | | | | | | | | |
| Full assessment: Radiography | | | | | | | | | |
| Full assessment: Dietetics | | | | | | | | | |
| Full assessment: Occupational Therapy | | | | | | | | | |
| Full assessment: Optometry | | | | | | | | | |
| Full assessment: Podiatry | | | | | | | | | |
| Full assessment: Speech Pathology | | | | | | | | | |
| Full assessment: Veterinary | | | | | | | | | |
| Answer-only version (source notes unchanged) | | | | | | | | | |
| Case-notes PDF (boilerplate once) | | | | | | | | | |
| Model-answer PDF (one page) | | | | | | | | | |
| Speaking text simulation, per profession | | | | | | | | | |

## 9. Known limits and risks

- **Compile.** Compiled in `Build images` run 47607085002 (API and web images built). Nothing was compiled on the workstation.
- **Self-check assumptions.** The "Mx title" letter rows assume the title, salutation and name rules are active for Medicine
  model answers. They passed on production (282 of 282). A PASS means the real rule on an invented fixture, not a particular
  QA draft, letter or PDF.
- **Saved `aicc.wr.professions`.** A saved override would still limit the professions (section 3). None is saved on production
  as of 6 Dec 2026.
- **Grounding default.** `AiccGrounding.For` and `AiccReviewService.BuildGrounding` still read a blank profession as Medicine for
  assets that already exist. New jobs and imports can no longer be created with no profession; old data is not rewritten.
- **Left alone on purpose.** `Mx` is not in `Services/Rulebook/WritingReaderKnowledge.cs` (title list) or
  `Services/Listening/ListeningScriptParser.cs` (name pattern); they are outside the Command Centre. The "first mention in a
  paragraph" pronoun rule ignores they/them. The QA Lab case form hint "Blank = Medicine rules" is unchanged.
- **Funding.** The full assessment still refuses when no provider on the grading order is funded or authorised. That is the
  intended behaviour, not a defect.
- **Print size.** A very long model answer is printed smaller to stay on one page.

## 10. Decisions needed from the owner

1. The go-ahead and the spend cap for the 12 paid production runs (about 7 USD on the existing Anthropic credit; a 10 USD cap).
2. Whether the secondary review is part of the proof, which needs the three Codex accounts authorised (section 2.5).
3. Who gives the clinical review of Pellow and of the Speaking scenarios.
4. Who runs the human items in section 7, and when.

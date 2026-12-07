# Writing & Speaking Factory - QA fixes implementation record (6 Dec 2026)

Source: "Writing & Speaking Factory - All-profession acceptance review" (5 Dec 2026), with the owner's instruction "implement 100%"
and the note that about 10 USD was spent testing and the same items were still stuck.
This file is the engineering record. It follows `10-FINAL-FIXES-IMPLEMENTATION-2026-12-05.md`.

Status words follow the brief: PASS / FAIL / BLOCKED / NOT RUN / N/A.

- No automated test exists or was run (owner directive 2026-10-06) and nothing was compiled on the workstation. The first release is
  commit `869c3b4e0`. Its `Build images` run (47607085002, API and web) and its `Deploy production` run (47607860845) succeeded,
  and the live serving slot was verified to carry that SHA. The paid production runs of section 8 found one more defect
  (section 2.7), fixed by commit `263836b88`: `Build images` run 47613210992 and `Deploy production` run 47613560001 succeeded and
  the serving slot (green) was verified to carry that SHA at 05:36 UTC on 6 Dec 2026. The second paid window found one more
  (section 4.5), fixed by commit `5faa03fb9` (pushed at 09:19 UTC): `Build images` run 47632519562 and `Deploy production` run
  47633083687 succeeded and the serving slot (blue) was verified to carry that SHA. The follow-up release of the night of 6 to 7 Dec,
  `e6b3fb712` (the Publish panel and the two-page case-notes sheet, section 11): `Build images` run 47691028474 and `Deploy
  production` run 47692392961 succeeded and the serving slot (green) was verified to carry that SHA at 19:39 UTC. The "Route used"
  table of section 11.1 is release `f826a66bb`: `Build images` run 47792771452 (second attempt, section 11.6) and `Deploy production` run 47801283940 succeeded and the serving slot (blue) was verified to carry that SHA at 10:38 UTC on 7 Dec 2026. The Actions run ids are also written by
  `pnpm run ax:record` into `VERIFICATION.md` on the workstation (that file is machine-written and is not part of this record's commit).
- **Result of the on-demand checks on the live release, 6 Dec 2026 (admin click, writes nothing, calls no provider):**
  on `869c3b4e0` the Command Centre self-check (Review centre) showed 128 of 128 passed and the Writing validator self-check
  (Admin > Writing) 282 of 282 passed; every new row named in section 6 was in those runs. On `263836b88` the Command Centre
  self-check shows 130 of 130 passed (run at 05:48 UTC), the two new rows being the "Assessment gate" group (section 2.7). The Writing
  validator self-check was not run again: `263836b88` changes the profession gate of the assessment, not a Writing validator rule.
  On `5faa03fb9` the Command Centre self-check shows 131 of 131 passed (run at about 09:29 UTC), the new row being row 11 of the
  group "Speaking QA fixes (6 Dec 2026)" (section 4.5). That release changes a Speaking validator only, so the Writing validator
  self-check was not run again for it either.
  A "self-check PASS" below means exactly that: the real rule behaves as specified on an invented fixture. It does **not** mean a
  particular QA draft, letter or PDF is clean; those stay NOT RUN until they are regenerated, re-validated or run.
- **Paid production runs (owner: "Yes, run them", cap 10 USD), 6 Dec 2026.** 11 of the 12 professions were assessed with the real
  Command Centre tool and completed; the actual provider charge was 4.8888 USD in total (11 ledger lines, section 8). Veterinary is
  BLOCKED: its Writing assessment pack is not approved, which only the owner can do (section 10). No grant, setting, authorised
  provider or pack was changed.
- **Second paid window (owner: "Yes, run them", cap 6 USD), 6 Dec 2026.** One answer-only run (PASS, 0.4312 USD) and one Speaking
  text card test on the Dentistry card (PASS, 0.1556 USD) were made, 0.5868 USD in total (ledger estimates). The other 16 Speaking
  scenarios could not be tested or simulated because their versions are "Changes needed" or Draft (sections 7 and 8), and no
  draft was edited, copied or re-reviewed to get around that. Reading the drafts also showed one more defect, a false profession
  finding in the Speaking validator (section 4.5), fixed in `5faa03fb9` and proven on the live release. Nothing was approved, staged or
  published.

## 1. Status at a glance

| QA item | What changed | How it is proved | Status |
| --- | --- | --- | --- |
| P0 Full Writing assessment funding path | The gate now reads the real providers on the grading order, one by one (section 2) | Self-check group "Final fixes A-01" (5 new rows), then one paid run per profession | Code: implemented. Self-check PASS (5 new rows). Live proof: PASS for 11 of 12 professions (section 8): each completed on the paid Anthropic API with one ledger line. Veterinary: BLOCKED (its rule pack is not approved) |
| Full assessment refused for Occupational Therapy, Speech Pathology and Other Allied Health | Found by the paid runs: the gate misread the CamelCase profession code (section 2.7) | Self-check group "Assessment gate" (2 rows), then the paid runs | Fixed in `263836b88`. Self-check PASS (2 rows; 130 of 130 on the live release). Live proof: PASS for Occupational Therapy and Speech Pathology. Other Allied Health: accepted by the gate, no paid run made |
| Seven professions have no authoring route | Tunable default lists all 12; role keywords added; no silent Medicine anywhere (section 3) | Self-check group "Writing Factory QA 5 Dec"; the Writing Factory profession list | Implemented. Self-check PASS (6 rows). The live Writing and Speaking forms list all 12 and production has no saved override. Real generation per profession: NOT RUN |
| Speaking: candidate cues too specific | Validator rule 1 and a generation-prompt rule (section 4) | "Speaking QA fixes (6 Dec 2026)" rows 1-2 | Implemented. Self-check PASS |
| Speaking: role-player leaks before the trigger | Validator rule 2 (section 4) | Rows 3-4 | Implemented. Self-check PASS |
| Speaking: conflicting trigger definitions | One printed rule for the role-player card, the persona and the live patient prompt; divergence check (section 4) | Rows 5-6 | Implemented. Self-check PASS |
| Speaking: Dentistry detector armed on a greeting | Greeting guard, distinctive-word trigger matching, condition dated at the turn that meets it (section 4) | Rows 7-8, then a text test of the Dentistry card with the six candidate lines that failed before | Implemented. Self-check PASS. Live proof: PASS (section 8): the same six lines now pass, the smoking fact is disclosed at turn 3 and the greeting at turn 1 no longer arms it |
| Speaking: Radiography unsolicited teach-back | Validator rule 4 (section 4) | Row 9 | Implemented. Self-check PASS |
| Speaking: Pharmacy inhaler role | Validator rule 5 (section 4) | Row 10 | Implemented. Self-check PASS |
| Speaking: Medicine, Nursing, Physiotherapy, Dietetics, Optometry, Podiatry, Speech Pathology, Veterinary, Occupational Therapy defects | Same rules and prompt rules; not separately proven per profession (section 4.2) | Regenerate or re-validate each QA draft, then read its findings | Implemented. Not separately proven per profession. The real drafts were read (section 8): none of the other 16 scenarios is in a testable state, so no per-profession card test or simulation was possible |
| Speaking: text card test and simulation for each profession | No code change | A text card test of each card; one simulation round where a card is reviewed | Dentistry card test: PASS. The other 16 scenarios: BLOCKED (status "Changes needed" or Draft, section 8). Simulation rounds: NOT RUN for every profession (a simulation runs only inside a review, section 7) |
| Speaking: false "profession differs" finding on Speech Pathology and Occupational Therapy drafts | Found by the paid runs: the validator compared the asset's CamelCase code with the content's spaced spelling (section 4.5) | Self-check group "Speaking QA fixes (6 Dec 2026)" row 11, then re-open the two drafts | Fixed in `5faa03fb9`. Self-check PASS (row 11; 131 of 131 on the live release). Live proof: PASS. The two drafts were read again on the live release: Speech Pathology 0 / 1 / 1 / 2 became 0 / 1 / 0 / 2 and Occupational Therapy 0 / 0 / 3 / 2 became 0 / 0 / 2 / 2 (one Medium finding less each, no `profession` finding left); a control draft (Podiatry) did not change |
| Writing: false "not a complete sentence" findings | Fragment detector reads finite evidence through titles, brackets, linkers (section 5) | Validator self-check, "Correct English" rows starting "QA 5 Dec" (5 rows) | Implemented. Self-check PASS |
| Writing: Mx and title findings | `Mx` recognised wherever titles are matched (section 5) | Validator self-check, group "Mx title" (3 rows) | Implemented. Self-check PASS |
| Writing: repeated task boilerplate | The task sheet prints each standard answer line once (section 5) | "Writing Factory QA 5 Dec" rows 1-3, then read one real case-notes PDF | Implemented. Self-check PASS. Real case-notes PDF read as text (Pharmacy, 7 Dec 2026): the Writing task box, "Purpose of the letter" and the four "In your answer" lines print once (sections 8.3 and 11.2) |
| Writing: nearly empty model-answer PDF page | Model answer is drawn on one page, scaled to fit (section 5) | Library export fidelity verification on a real model answer | Implemented. No self-check row covers it. Real file: the Model Answer review copy of the Pharmacy draft counted 1 page (section 8.2). One file only |
| Writing: Pellow draft stays blocked | Unchanged. The W-02 clinical timeline check still raises a HIGH finding (record 10) | The existing self-check rows of W-02 | Unchanged. Clinical review before acceptance: NOT RUN (human) |
| Answer-only adds a version without changing the source notes | No code change in this pass | One paid answer-only run, then the library tool Compare two versions | PASS (section 8): the run added version 2 with a model answer; the notes, task and recipient did not change (0 changed, 80 added, 0 removed, 256 unchanged) |
| PDFs clean and correctly paginated | Boilerplate and one-page changes above, then the two-page case-notes sheet of section 11.2 | Open the produced PDFs | PASS on two real files: the case-notes sheet (2 pages, no lone bullet, section 11.2) and the Model Answer (1 page, section 8.2). Not checked: the practice pack, any other task, the official sample's layout |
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

I did not record a credit grant, did not add a provider to the authorised list and did not change any setting (that is still true
after the paid runs of section 8). The production admin was read, read-only, on 6 Dec 2026 before this release was live and before
any paid run:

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

What only the owner can decide, to run the live proof (items 1 and 3 were done on 6 Dec 2026, section 8; item 2 is still open):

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

### 2.7 Defect found by the paid runs: three professions could not be assessed (fixed in `263836b88`)

Nine professions completed on the first release. Occupational Therapy was refused before any call with "This task cannot be
assessed: profession_unsupported". Nothing was charged and nothing was queued.

- **Root cause.** The Command Centre sends a profession as the rulebooks' CamelCase code (`OccupationalTherapy`, `SpeechPathology`,
  `OtherAlliedHealth`). The assessment gate (`WritingAssessmentPreflightService.ValidateInputsAsync`, the same gate candidate grading
  uses) lower-cased that code to `occupationaltherapy`, which is none of its supported professions (`occupational_therapy`,
  `speech_pathology`, `other_allied_health`). The ten one-word professions were not affected. All three were refused before the
  funding gate, the spend guard or any provider was reached.
- **Fix.** `Normalize` now splits a CamelCase code before it lower-cases it, so a task slug (`occupational-therapy`), a pack token
  (`occupational_therapy`) and a rulebook code (`OccupationalTherapy`) give one token. `IsSupportedProfession` exposes the same rule
  to the self-check. It changes spelling only: no profession was added, no rule pack was approved, and a profession whose pack is
  not approved is still refused (Veterinary, section 8).
- **Proof.** New self-check group "Assessment gate" (`AiccWrAssessSelfCheck`, 2 rows): every profession the Command Centre offers is
  accepted in every spelling, and an unknown profession ("Astrology") is still refused. On the live release the Command Centre
  self-check shows 130 of 130 passed. The paid runs of Occupational Therapy and Speech Pathology then completed (section 8).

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

### 4.5 Defect found while reading the drafts: a false "profession differs" finding (fixed in `5faa03fb9`)

The live automatic checks of the Speech Pathology draft and of the Occupational Therapy draft each showed a Medium finding on
`profession` (category `inconsistency`): "The profession in the content differs from the asset's profession." No other draft
showed it (section 8).

- **Root cause.** `AiccSpChecks.RequiredFields` (in `AiccSpValidator.cs`) compares the asset's profession with the profession
  written in the card. The asset keeps the rulebooks' CamelCase code (`SpeechPathology`, `OccupationalTherapy`,
  `OtherAlliedHealth`) and the generated content spells the same profession with spaces. Both sides were lower-cased and their
  separators collapsed, so `speechpathology` was compared with `speech pathology` and never matched. The ten one-word professions
  were not affected. It is the same family as section 2.7 (a CamelCase code read as a different spelling), in a different check.
- **Fix.** `Compact` removes the spaces from both sides before they are compared. A different profession on the asset and in the
  content is still flagged, and the check that the profession is a supported one is untouched.
- **Proof.** Row 11 of the group "Speaking QA fixes (6 Dec 2026)": no finding for the three spaced spellings (Speech Pathology,
  Occupational Therapy, Other Allied Health) and one finding for a different profession. Release `5faa03fb9` (`Build images` run
  47632519562, `Deploy production` run 47633083687) was verified live, and the Command Centre self-check (Review centre > Run
  self-check) run on it at about 09:29 UTC showed 131 of 131 passed, the new row reading "Got 0 and 1". The two drafts were not
  edited. Their live checks were read again on that release (Critical / High / Medium / Low): Speech Pathology went from
  0 / 1 / 1 / 2 to 0 / 1 / 0 / 2 and Occupational Therapy from 0 / 0 / 3 / 2 to 0 / 0 / 2 / 2, so the one Medium finding each is
  gone and no `profession` finding is left. Podiatry, read as a control, did not change (0 / 0 / 2 / 2). The High finding on the
  Speech Pathology draft (`interlocutorCard.prompts[1].text`, a hidden-fact leak) is a real finding and remains.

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
| Admin > AI Command Centre > Self-check | Speaking QA fixes (6 Dec 2026) | 11 rows: one per case in sections 4.1 and 4.2, and row 11 for section 4.5 (added in `5faa03fb9`; the whole self-check showed 131 of 131 passed on that release) |
| Admin > AI Command Centre > Self-check | Writing Factory QA 5 Dec | Boilerplate already in the instruction is not printed again; a task-only instruction gets every standard line once; a standard line already present is skipped; no profession is refused; unreadable input is refused; a stored profession is kept |
| Admin > AI Command Centre > Self-check | Assessment gate (added in `263836b88`) | The gate accepts every profession the Command Centre offers in every spelling (task slug, pack token, rulebook code); an unknown profession is still refused |
| Admin > Writing hub > Validator self-check | Correct English, rows starting "QA 5 Dec" | 5 rows (3 complete sentences, 2 fragments that must still be found) |
| Admin > Writing hub > Validator self-check | Mx title | 3 rows (`Dear Mx Khan,` and the Re: line raise nothing; an untitled adult Re: line and a first-plus-last-name salutation are still held) |

A red row is a defect in this change. Report the row name and its detail text; it is the fastest way to find the fault.

## 7. Human-run and blocked items

| Item | Status | Why |
| --- | --- | --- |
| 11 paid full-assessment runs, one per profession | PASS (11 of 12) | Run on the owner's go-ahead (cap 10 USD); actual charge 4.8888 USD; evidence in section 8 |
| Veterinary full assessment | BLOCKED | The Veterinary Writing assessment pack is not approved (`profession_pack_not_approved`). Approving a pack needs the owner's approval evidence; I did not approve it (section 10) |
| Secondary review inside a full assessment | NOT RUN (by design) | The three Codex hops are subscription accounts and are not in `aicc.billing.authorised_providers`; each report says so and gives the primary grade (owner decision, section 10) |
| Answer-only version proof | PASS | One paid run on the owner's go-ahead (cap 6 USD), 0.4312 USD; evidence in section 8 |
| PDF pagination on real files | PASS (one case-notes sheet, one Model Answer) | Downloaded on the owner's approval (sections 8.2 and 11.2). Other tasks and the practice pack were not opened |
| Speaking text card test, Dentistry | PASS | One text test on the owner's go-ahead (cap 6 USD), 0.1556 USD; evidence in section 8 |
| Speaking text card test and simulation, the other 16 scenarios | BLOCKED | The platform refuses a card test unless the version's review passed ("Only a reviewed version can be tested"). Thirteen are "Changes needed" and three are Draft (section 8). A simulation runs only inside a Standard or Deep review. A review is refused on a "Changes needed" version until a corrected new version has passed the automatic checks, and on a Draft until its automatic checks have been run. I did not edit, copy, check or re-review any QA draft |
| Speaking simulation round (four simulated candidates and a judge, about 68 paid calls), any profession | NOT RUN | Needs a reviewable version of that card, which does not exist (previous row), and the owner's go-ahead for its cost |
| Live audio, timer, transcript and billing for Speaking | NOT RUN | Needs a person with real audio |
| Handwritten OCR | NOT RUN | Needs real handwriting pages |
| Real-audio two-card mock | NOT RUN | Needs a person |
| Clinical review of Pellow and of the Speaking scenarios | NOT RUN | A clinician's decision. The platform supplies no clinical content |

## 8. Evidence of the live run (6 Dec 2026)

Every full-assessment run is a real call of the Command Centre tool Writing Factory > Assess a candidate letter on production, with an invented
fixture (a synthetic patient, a letter written for the test, and case notes with one planted mismatch). The tool writes no
submission, grade, credit or notification row, so no QA draft and no candidate record was touched. Model and route for every row:
`claude-opus-5-5` on the paid Anthropic API (`anthropic`, funding `api_credit`). The secondary review was not run, with the stated
reason in each report: the three Codex hops are subscription accounts that are not authorised (section 2.5). Release SHAs:
`869c3b4e00e96552e693db3faf8e17f21f057805` (first release), `263836b884c5e40f1f19edeb666a75c864d18e14` (the fix of section 2.7) and
`5faa03fb95168906b965accb1a45b13e999d5286` (the fix of section 4.5, released after the runs below, so no row below ran on it; its
own proof is in section 4.5).

- **Evidence link, every run:** Admin > AI Command Centre > Writing Factory > Assess a candidate letter > Recent letter tests, the row
  "QA 6 Dec 2026 full <profession>" (Open), and its `assessment_full` line in Usage ledger > Each call (its time is in the table).
- **Times are UTC.** The browser that read them is on Asia/Karachi (UTC+5). Duration is the time from the start shown on the stored
  test to its ledger line, so it includes the wait for the worker.
- **Stored test ids** were read from the page's own request when each test was opened and checked against the label on the panel.
- **Cost** is the provider-reported charge on the ledger line: 4.8888 USD for the 11 runs (the cap was 10 USD).

| Profession / feature | Release SHA | Deployment ID | Fixture / asset / job ID (stored test) | Model and route | Duration | Outcome | Evidence link | Cost, success | Cost, failed |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Full assessment: Medicine | `869c3b4e0` | Deploy production 47607860845 | 0b6ac00c-69dc-45ef-82da-ea975e2842db | anthropic, claude-opus-5-5 | 60 s (04:52:40) | PASS (360, B) | Stored test; ledger 04:53:40 | 0.4586 USD | none |
| Full assessment: Nursing | `869c3b4e0` | Deploy production 47607860845 | 24cba745-ac09-4e5a-a00a-99532b37eefa | anthropic, claude-opus-5-5 | 51 s (04:56:41) | PASS (340, C+) | Stored test; ledger 04:57:32 | 0.4375 USD | none |
| Full assessment: Pharmacy | `869c3b4e0` | Deploy production 47607860845 | 3693b8df-70ad-412c-9c7b-0cf7cfbbb1da | anthropic, claude-opus-5-5 | 49 s (05:07:09) | PASS (360, B) | Stored test; ledger 05:07:58 | 0.4422 USD | none |
| Full assessment: Physiotherapy | `869c3b4e0` | Deploy production 47607860845 | 94a7b5f6-5c1f-4341-814f-796f108dc507 | anthropic, claude-opus-5-5 | 59 s (05:12:21) | PASS (360, B) | Stored test; ledger 05:13:20 | 0.4518 USD | none |
| Full assessment: Dentistry | `869c3b4e0` | Deploy production 47607860845 | 85e6b142-6857-47b0-ac22-a0f73e572220 | anthropic, claude-opus-5-5 | 53 s (05:15:49) | PASS (380, B) | Stored test; ledger 05:16:42 | 0.4543 USD | none |
| Full assessment: Radiography | `869c3b4e0` | Deploy production 47607860845 | c468b20f-8aad-4ed2-91fc-9995964f9b8b | anthropic, claude-opus-5-5 | 58 s (05:17:22) | PASS (350, B) | Stored test; ledger 05:18:20 | 0.4452 USD | none |
| Full assessment: Dietetics | `869c3b4e0` | Deploy production 47607860845 | d11ca1ad-cd4f-4475-9243-1171865e4aa6 | anthropic, claude-opus-5-5 | 52 s (05:19:39) | PASS (350, B) | Stored test; ledger 05:20:31 | 0.4498 USD | none |
| Full assessment: Occupational Therapy | `263836b88` | Deploy production 47613560001 | a494e4d8-b9d6-462e-9bf4-a0cbd7a71c21 | anthropic, claude-opus-5-5 | 59 s (05:38:11) | PASS (340, C+) | Stored test; ledger 05:39:10 | 0.4465 USD | 0 USD (refused once before the fix, nothing charged) |
| Full assessment: Optometry | `869c3b4e0` | Deploy production 47607860845 | f9407174-0a56-4467-94a1-f3eac799de63 | anthropic, claude-opus-5-5 | 38 s (05:27:59) | PASS (340, C+) | Stored test; ledger 05:28:37 | 0.4170 USD | none |
| Full assessment: Podiatry | `869c3b4e0` | Deploy production 47607860845 | 1265d1b1-1244-4855-be9b-0255abd82828 | anthropic, claude-opus-5-5 | 56 s (05:29:38) | PASS (360, B) | Stored test; ledger 05:30:34 | 0.4431 USD | none |
| Full assessment: Speech Pathology | `263836b88` | Deploy production 47613560001 | 7381f52f-1279-4596-8fca-4f203e62c796 | anthropic, claude-opus-5-5 | 48 s (05:40:00) | PASS (360, B) | Stored test; ledger 05:40:48 | 0.4428 USD | none |
| Full assessment: Veterinary | n/a | n/a | not created | n/a | n/a | BLOCKED: refused at the gate with `profession_pack_not_approved`; nothing queued | n/a | n/a | 0 USD (no call made) |
| Answer-only version (source notes unchanged): "Pharmacy routine referral: Ankle swelling and concerns after a newly supplied antihypertensive", Pharmacy, LT-RR, version 1 to 2 | `263836b88` | Deploy production 47613560001 | job 19489315-ee2c-4f5e-9d1f-8e53d030a312 (`writing_model_answer`) | anthropic, claude-opus-5-5 (ledger line `wr.model_answer`, funding `api_credit`) | 49 s (08:40:11 to 08:41:00) | PASS: version 2 created; Compare two versions: 0 changed, 80 added, 0 removed, 256 unchanged. Version 2 stands at "Automatic checks passed - not reviewed", not approved or published | Jobs (completed, 1:40:11 PM local); Library and publishing > the asset > Compare two versions; ledger line 08:41:00 UTC | 0.4312 USD (ledger estimate) | none |
| Case-notes PDF (boilerplate once) | n/a | n/a | n/a | n/a | n/a | NOT RUN in this window (it needed a download and an explicit yes); done later, see sections 8.2, 8.3 and 11.2 | n/a | n/a | n/a |
| Model-answer PDF (one page) | n/a | n/a | n/a | n/a | n/a | NOT RUN in this window (it needed a download and an explicit yes); done later, see section 8.2 (1 page) | n/a | n/a | n/a |
| Speaking text card test: Dentistry "White Patch Found at a First Dental Check-up"; the six candidate lines of the failed test of 20:03:09 UTC on 5 Dec 2026 (tester support) replayed | `263836b88` | Deploy production 47613560001 | card test started 08:31:45 UTC, tester admin, version content e32593129e32 | anthropic, claude-opus-5-5 (six ledger lines `simulation / patient`, funding `api_credit`) | 1 min 40 s (08:31:45 to the last patient reply at 08:33:25) | PASS: 6 turns, no blockers. The smoking fact (rule "specific question") had its condition met at turn 3 and was disclosed at turn 3, "as the rule allows"; the greeting at turn 1 did not arm it. Text only: no audio result | Speaking Factory > the card > Test this card > text tests (row 12/6/2026 1:31:45 PM local, passed); ledger lines 08:31:57 to 08:33:25 UTC | 0.1556 USD (ledger estimates 0.0502 + 0.0197 + 0.0240 + 0.0213 + 0.0201 + 0.0203) | none (the earlier failure was the old tracer, section 4.2, not a failed call) |
| Speaking text card test, the other 16 scenarios (11 professions; section 8.1) | n/a | n/a | not created | n/a | n/a | BLOCKED: 13 versions are "Changes needed" and 3 are Draft; the platform refuses a card test unless the review passed. Nothing was started | Section 8.1 table | n/a | 0 USD (no call made) |
| Speaking simulation round, any profession | n/a | n/a | not created | n/a | n/a | NOT RUN: a simulation runs only inside a Standard or Deep review of a reviewable version, and each round is about 68 paid calls (section 7) | n/a | n/a | n/a |

What each completed run showed. The score is the grader's own figure; criteria are Purpose / Content / Conciseness / Genre /
Organisation / Language. Every report had a score, a grade, the six criterion scores and source-grounded findings, and one AI usage
row for the grading call; in every one the planted mismatch was reported as a critical finding.

| Profession | Letter type | Score, grade, raw | Criteria | Critical finding on the planted mismatch (letter against the notes) |
| --- | --- | --- | --- | --- |
| Medicine | LT-RR | 360, B, 31/38 | 3/3, 3/7, 6/7, 7/7, 6/7, 6/7 | Blood pressure 158/96 mmHg in the letter does not match the notes |
| Nursing | LT-RR | 340, C+, 30/38 | 3/3, 3/7, 6/7, 7/7, 5/7, 6/7 | "Allergic to penicillin" where the notes record only an adhesive tape allergy |
| Pharmacy | LT-UR | 360, B, 31/38 | 3/3, 3/7, 6/7, 7/7, 6/7, 6/7 | Last INR 3.4 in the letter, 2.4 in the notes |
| Physiotherapy | LT-RR | 360, B, 31/38 | 3/3, 3/7, 6/7, 7/7, 6/7, 6/7 | A meniscal tear added to the MRI result of 20 November |
| Dentistry | LT-RR | 380, B, 32/38 | 3/3, 3/7, 7/7, 6/7, 7/7, 6/7 | Mouth opening 20 mm in the letter, 30 mm in the notes |
| Radiography | LT-RR | 350, B, 30/38 | 3/3, 3/7, 6/7, 6/7, 6/7, 6/7 | Nodule 11 mm in the letter, 7 mm in the notes |
| Dietetics | LT-RR | 350, B, 31/38 | 3/3, 3/7, 6/7, 7/7, 6/7, 6/7 | Haemoglobin 120 g/L in the letter, 102 g/L in the notes |
| Occupational Therapy | LT-RR | 340, C+, 29/38 | 3/3, 3/7, 6/7, 6/7, 5/7, 6/7 | Timed Up and Go 12 s in the letter, 18 s in the notes |
| Optometry | LT-RR | 340, C+, 31/38 | 3/3, 3/7, 6/7, 7/7, 6/7, 6/7 | Pressures 18 / 16 mmHg in the letter, 28 / 26 mmHg in the notes |
| Podiatry | LT-UR | 360, B, 30/38 | 3/3, 3/7, 6/7, 7/7, 5/7, 6/7 | Right ABPI 0.8 in the letter, 0.5 in the notes |
| Speech Pathology | LT-RR | 360, B, 29/38 | 3/3, 3/7, 6/7, 6/7, 5/7, 6/7 | Weight loss of "2 kg" in the letter, 6 kg in the notes |

Ledger reconciliation (Usage ledger, read after the runs):

- 11 `assessment_full` lines for the 11 runs, one per run: provider `anthropic`, model `claude-opus-5-5`, funding `api_credit`,
  outcome ok, no failure, no retry. All are attributed to the QA admin user `auth_admin_local_001`. Their provider-reported charges add
  up to 4.8888 USD, which is the whole ledger of 6 Dec 2026 UTC (11 calls, 4.89 USD, 0 failed). The line carries the charge; the page
  shows 0 / 0 / 0 for its token counts.
- The mean provider call time of the 11 runs is about 47.9 s. It is derived: the ledger shows a mean of 65,957 ms over the 12
  `assessment_full` lines of the month, and the 12th is the older line below (265,086 ms).
- The older line is the full assessment of 5 Dec 2026, before the fix: provider label `writing-grading-order`, funding `unverified`,
  0.5243 USD, a different admin user. The 11 new lines name the serving provider and its funding class, which is what section 2.3
  changed.
- Not collected: per-call record ids. The page does not show them; they are in the Super Admin CSV export (Usage ledger > Export
  CSV), which is a file download and was not made.
- No run was held by a spend limit: the total of 6 Dec 2026 UTC is 4.89 USD against the platform's daily limit of 25 USD. The credit
  line on the ledger page read 170.43 USD left of 190.49 USD for the Anthropic grant of section 2.5 (it counts every call of the
  platform on that provider, not only these runs).

### 8.1 Second paid window: the Speaking drafts and the ledger (6 Dec 2026)

State of every Speaking scenario in the library, read on production on `263836b88` between about 08:30 and 09:05 UTC, before `5faa03fb9` was pushed (Speaking Factory list, then
each card's checks and findings). "Stored review" counts the open findings of the independent reviewers, Critical / High / Medium /
Low. "Live checks" counts what the current automatic checks report when the card is opened; they are stricter than the checks that
ran when the review was stored (section 4), so they can show findings that the stored review does not. No draft was edited, so
these are the states the QA review left, read again. Most Low findings of the live checks are on `voice.presetId` and
`interlocutorCard.prompts`.

| Profession | Scenario | Version status | Stored review, open | Live checks now | High findings of the live checks |
| --- | --- | --- | --- | --- | --- |
| Medicine | Breathlessness on exertion - anxious patient reluctant to have investigations | v1 Changes needed | 0 / 0 / 4 / 6 | 0 / 3 / 5 / 3 | `hiddenFacts[4].disclosure` (rule), `interlocutorCard.background` (rule), `persona.emotionalStance` (hidden fact leak) |
| Medicine | Follow-up of Persistent Tiredness with Normal Blood Results | v1 Changes needed | 0 / 0 / 5 / 3 | 0 / 0 / 1 / 2 | none |
| Nursing | Follow-up Wound-Dressing Visit: Reluctant Patient at Home | v1 Changes needed | 0 / 1 / 0 / 6 | 0 / 1 / 1 / 2 | `persona.emotionalStance` (hidden fact leak) |
| Nursing | Newly Diagnosed Type 2 Diabetes: Anxiety About Starting Insulin | v1 Draft | no review yet | 0 / 1 / 2 / 2 | `persona.branches[0]` |
| Nursing | Inhaler Technique Before Discharge | v1 Draft | no review yet | 0 / 1 / 3 / 2 | `persona.emotionalStance` (hidden fact leak) |
| Pharmacy | Collecting a first dry-powder inhaler: worries about using it at work | v1 Changes needed | 0 / 2 / 4 / 5 | 0 / 0 / 5 / 2 | none |
| Pharmacy | New Preventer Inhaler: Steroid Worries and Inhaler Technique | v1 Changes needed | 0 / 1 / 4 / 3 | 0 / 1 / 4 / 2 | `interlocutorCard.prompts[1].text` (hidden fact leak) |
| Pharmacy | Counselling a patient newly started on warfarin | v1 Draft | no review yet | 0 / 3 / 5 / 4 | `interlocutorCard.background` (rule), `candidateCard.background`, `behaviour.prohibitedActions[0]` |
| Physiotherapy | Return to Netball After an Ankle Sprain | v1 Changes needed | 1 / 2 / 0 / 7 | 0 / 0 / 1 / 4 | none |
| Dentistry | White Patch Found at a First Dental Check-up | v1 Review passed - ready for approval | 0 / 0 / 0 / 3 | 0 / 1 / 1 / 2 | `interlocutorCard.prompts[2].text` (hidden fact leak) |
| Radiography | Plain Knee X-ray: Patient Anxious About Radiation | v1 Changes needed | 0 / 0 / 3 / 7 | 0 / 0 / 2 / 2 | none |
| Dietetics | Low appetite after pneumonia: first dietetic assessment | v1 Changes needed | 0 / 0 / 4 / 4 | 0 / 0 / 2 / 2 | none |
| Optometry | Blurred near vision in a delivery driver | v1 Changes needed | 0 / 0 / 2 / 5 | 0 / 0 / 1 / 2 | none |
| Podiatry | Follow-up for heel pain: footwear review and next appointment | v1 Changes needed | 0 / 0 / 4 / 6 | 0 / 0 / 2 / 2 | none |
| Occupational Therapy | Regaining independence with morning dressing | v1 Changes needed | 0 / 0 / 4 / 5 | 0 / 0 / 3 / 2 (0 / 0 / 2 / 2 on `5faa03fb9`) | none (one of the Medium findings was the false profession finding of section 4.5) |
| Speech Pathology | Frustrated wife of a man with word-finding difficulties after stroke | v1 Changes needed | 0 / 0 / 3 / 6 | 0 / 1 / 1 / 2 (0 / 1 / 0 / 2 on `5faa03fb9`) | `interlocutorCard.prompts[1].text` (hidden fact leak); the Medium was the false profession finding of section 4.5 |
| Veterinary | Post-operative check for a recovering Labrador: anxious owner | v1 Changes needed | 0 / 0 / 3 / 5 | 0 / 0 / 1 / 2 | none |

Only three drafts were read again after the fix of section 4.5, at about 09:29 UTC on `5faa03fb9`: Speech Pathology and Occupational
Therapy (the figures in brackets) and Podiatry as a control, which stayed 0 / 0 / 2 / 2. Every other row is as it was read before.
Other Allied Health has no Speaking scenario. Why nothing more could be run, state by state:

- **Changes needed (13).** A card test is refused ("Only a reviewed version can be tested"). A review is refused too: "This
  version was stopped or needs changes. Save a corrected version, run the automatic checks on it, then review that version."
- **Draft (3).** A review is refused: "Run the automatic checks first: only a version that passed them can be reviewed." I did not
  run the automatic checks on them: it writes a status change to a QA draft, and the live checks above already show what they would
  report (each has at least one High finding).
- **Review passed (Dentistry).** The card test ran (PASS). A simulation needs a Standard or Deep review, which the platform refuses
  on a version that already has its review result ("This version has already been reviewed. It is ready for approval.").
- A repair would be, for each card, a corrected new version (the clinical wording is a person's decision), its automatic checks and
  a Standard review with simulations (about 68 paid calls a round). Its cost was not measured. It was not done.

Ledger reconciliation of the second window (Usage ledger, read after the runs):

- Before: 126 calls, 25.93 USD (estimate), credit left 169.69 USD. After: 133 calls, 26.52 USD, credit left 169.10 USD. The seven
  new lines are the six `simulation / patient` lines of the Dentistry test (0.1556 USD) and one `wr.model_answer` line
  (0.4312 USD): 0.5868 USD, which matches the change of 0.59 USD.
- All seven: provider `anthropic`, model `claude-opus-5-5`, funding `api_credit`, outcome ok, no failure, no retry, cost basis
  "estimate" (the platform's own computation from the token counts, not a provider-reported charge). The answer-only line shows
  4479 / 5814 / 0 tokens; the six patient lines 3341 to 3797 in, 189 to 437 out, and 6462 on every line after the first.
- Spend: 0.5868 USD of the 6 USD cap, so about 5.41 USD of the cap is unused. No run was held by a spend limit.
- Not collected: per-call record ids (Usage ledger > Export CSV, a file download), and the transcript of the Dentistry test (its
  Download transcript button). A download needs an explicit yes (section 10).

### 8.2 Third window: the owner's "approve everything" (6 Dec 2026, evening)

- **Downloads done.** Case-notes review copy 2 pages (115,582 bytes), Model Answer review copy 1 page (97,246 bytes), counted from
  the PDF structure. The ledger CSV has 140 lines and carries the per-call ids and the other actors' lines. The Dentistry transcript
  was not downloaded. (Correction, 7 Dec 2026: the boilerplate wording was not checked that evening because the tool I used then
  returned encoded glyphs, not because the file is encoded; the file was read as text the next day, section 8.3.)
- **Codex authorised.** The tunable `aicc.billing.authorised_providers` now reads `writing-codex-sub,writing-codex-sub-2,writing-codex-sub-3`
  (Admin > Settings > All backend tunables, audited). The secondary review then ran live: a stored letter test "QA 6 Dec 2026
  secondary review Medicine" (370 B) was reviewed by `writing-codex-sub-3` / `gpt-6.1-sol`, result PASS, 0.8233 USD.
- **Veterinary pack: still NOT approved.** There is no admin screen for it, it needs the owner's approval evidence and approving it
  makes candidate numeric scoring live for that profession. I did not force it.
- **Dentistry card repaired as v2** (a new immutable version; v1 untouched): role-player and candidate card wording no longer state
  the hidden facts or triggers (those stay in the persona hidden facts). The automatic checks now pass with 2 Low findings (the High
  and the Medium are gone). It is "Automatic checks passed - not reviewed".
- **Standard review of v2: did NOT finish.** Two attempts ended with "Primary reviewer unavailable; fallback not approved (R2 OET
  blueprint reviewer)", so no verdict and no simulation ran. The screen offers "Run with fallback model (about 0.57 USD)"; my
  attempt to click it was blocked by the permission check, so I stopped. Nothing was approved, staged or published.
- **Fallback review run (owner: "Approve fallback", same evening).** The fallback run finished as "Changes needed (blocked)": 0
  critical, 2 high (one `hidden_fact_leak`, one `inconsistency` under RULE_05), 4 medium, 6 low. It was DEGRADED: only one provider
  (anthropic) answered, so provider diversity was lost and it cannot be a PASS. A medium finding shows my repair over-corrected: the
  interlocutor's private notes now say only "You smoke hand-rolled cigarettes", so the actor cannot answer how many or how long
  (15 a day, 25 years sit in the hidden facts). The run did include 68 simulation calls (the page did not say so). Cost shown before
  the run: about 0.57 USD; the ledger actual was 1.3491 USD (section 8.3). v2 is not approved, staged or published. The next repair
  puts the quantities back in the private notes without the card stating them as an opening line (done as v3, section 8.3).
- The other 16 cards are not repaired: the same method applies, but the reviewer must be reachable first.

### 8.3 Fourth window: Dentistry v3 and what a review really costs (6 Dec 2026, night)

- **Dentistry card repaired again as v3** (a new immutable version; v1 and v2 untouched). The reviewer of v2 had found that the
  role-player's private notes no longer gave the quantities the actor needs to answer "how many, for how long". v3 puts them back in
  the private notes, not as an opening line. The validator and the reviewer disagree about stating those quantities in the
  role-player's background; I kept the reviewer's version and I flag the conflict for the clinical reviewer.
- **Automatic checks on v3:** 0 High, 1 Medium, 2 Low. **Fallback review (owner: "Approve fallback", second time):** "Changes needed
  (blocked)": 0 critical, 1 high (an `inconsistency`), 3 medium, 7 low. It was DEGRADED again (fewer than 2 providers answered), so it
  cannot be a PASS, and the page says "0 of 1 required human approval". Nothing was approved, staged or published.
- **What the two fallback runs really cost.** The screen offered "about 0.57 USD" before each run. The usage ledger shows each run was
  71 paid calls (3 reviewer calls and 68 simulation calls), all provider `anthropic`, model `claude-opus-5-5`, funding `api_credit`,
  outcome ok; the blueprint reviewer was served by the fallback on both:

  | Run | Window (UTC, 6 Dec) | Calls | Ledger estimate |
  | --- | --- | --- | --- |
  | v2 | 14:49 to 15:22 | 71 (review 3, simulation 68) | 1.3491 USD |
  | v3 | 15:30 to 16:28 | 71 (review 3, simulation 68) | 1.2941 USD |

  So each approved run cost about 2.3 times the figure shown, because the 68 simulation calls of a review are not in the screen's
  estimate. That is a defect of the estimate, not of the approval, and it is not fixed by this release: **read "about 0.57 USD" as the
  reviewers only; a Standard review with simulations is about 1.3 USD.** Costs are ledger estimates (the platform's own computation
  from the token counts), not provider-reported charges.
- **Spend since the owner's two caps were used up:** 0.8233 (secondary review, section 8.2) + 1.3491 + 1.2941 = 3.4665 USD. With the
  two earlier windows (4.8888 provider-reported and 0.5868 ledger estimate = 5.4756 USD) the total of 6 Dec is 8.9421 USD.
- **The Pharmacy case-notes review copy was read as text on 7 Dec** (PyMuPDF on the downloaded file, 115,582 bytes, 2 pages): the
  Writing task box prints once, "Purpose of the letter" once and "In your answer:" with its four lines once. The page break fell inside
  the "Pharmacy record" list: five bullets on page 1 and the sixth alone at the top of page 2. That is the layout defect fixed in
  section 11.2.

## 9. Known limits and risks

- **Compile.** Compiled in `Build images` run 47607085002 (first release: API and web images built) and run 47613210992
  (`263836b88`) and run 47632519562 (`5faa03fb9`) and run 47691028474 (`e6b3fb712`, section 11) and run 47792771452 (`f826a66bb`, section 11.6). Nothing was compiled on the
  workstation. The "Route used" table (section 11.1) was compiled by `Build images` run 47792771452 (`f826a66bb`); it has not been seen on a real test.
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
- **Veterinary has no approved Writing assessment pack.** The full assessment refuses with `profession_pack_not_approved`
  (`ResolvePackAsync` never borrows another profession's pack). Approving one is the owner's release record and needs approval
  evidence. Other Allied Health is accepted by the gate since `263836b88`, but its pack was not checked and no run was made.
- **Observed in the 11 reports, not changed.**
  - Every report also carries a second critical finding on the sign-off (a personal name; rule OWN-W-026, designation only). The
    fixtures were signed with invented names, so this is likely expected for them; I did not check each task. In the Nursing report
    the same page also says the name is acceptable because the task gives it, which contradicts that critical finding. Not
    investigated.
  - The scaled score is the grader's own estimate (`EstimatedScaledScore`, the field candidate grading also uses), not a calculation
    from the six criterion scores. Medicine, Dietetics and Optometry have the same six scores (3, 3, 6, 7, 6, 6) and were given
    360 (B), 350 (B) and 340 (C+); 350 is where B ends and C+ begins. This is how the engine already worked and the owner's rule is
    not to change how grading technically runs, so I did not touch it.
- **Export fidelity.** I clicked "Check export fidelity" once on one library asset (a Pharmacy task draft) and saw no result on the
  page. Not investigated; it proves nothing about the PDFs.
- **The Speaking drafts are not clean, and the Dentistry card cannot be published as it stands.** The stricter validators of
  section 4 flag hidden-fact leaks in most of the 17 drafts, as section 4.4 predicted (section 8.1). The Dentistry card passed its
  text test, but its live automatic checks now show one High finding (`interlocutorCard.prompts[2].text`, a hidden-fact leak) and
  one Medium that its stored review (a light review at 20:00 UTC on 5 Dec 2026, actual cost 0.1368 USD, 3 Low open findings)
  predates. Preparing the platform card re-runs these checks and refuses on any High or Critical finding (`AiccSpPublish`: "Fix
  them in a new version first"), so the card needs a corrected version, its checks and a new review before it can be approved. It
  was not approved, staged or published.
- **A passed text test is not a pass of the card.** It replays the disclosure rules turn by turn on text. It gives no audio result
  and no speaking score, and the real-audio test, which the admin switch `aicc.speaking.live_test_required` can make a publication
  requirement, was not run.
- **A text test costs one paid call per turn.** About 0.02 USD a turn here; the first call of a card costs more (0.0502 USD) because
  nothing is cached yet. A test allows up to 20 turns.
- **The costs of the second window are ledger estimates**, not provider-reported charges (section 8.1). The charges of the first
  window (section 8) are the provider-reported amounts.

## 10. Decisions needed from the owner

1. **Answered.** The go-ahead and the cap for the paid runs ("Yes, run them", 10 USD): 11 runs, 4.8888 USD actual, so about 5.11 USD
   of the cap is unused.
2. Approve the Veterinary Writing assessment pack so its full assessment can run (about 0.45 USD). It goes through the Writing
   assessment pack governance endpoint (`/v1/admin/writing/assessment-v11/packs`) and needs the owner's approval evidence. I did not
   approve it and will not without the owner's say-so.
3. Whether the secondary review is part of the proof, which needs the three Codex accounts authorised (section 2.5).
4. **Partly answered.** The go-ahead and the cap for the answer-only run and the Speaking text checks ("Yes, run them", 6 USD):
   done, 0.5868 USD actual, so about 5.41 USD of that cap is unused. Still open: (a) a yes to download the case-notes and
   model-answer PDFs so their pages can be counted, and the Dentistry test transcript; (b) whether to repair the 16 other Speaking
   cards and the Dentistry card's one High finding so each can be reviewed, tested and simulated. Each needs a corrected new
   version (a person decides the clinical wording), its automatic checks and a Standard review with simulations (about 68 paid
   calls a round, cost not measured). I will not edit, copy or re-review a QA draft without that say-so.
   **Update (8.2):** the PDFs and ledger are downloaded and Dentistry v2 is prepared; its review is waiting on decision 7.
7. **Open.** Approve the fallback reviewer model for the R2 blueprint reviewer (about 0.57 USD for Dentistry v2), or fix the
   primary reviewer's availability; then say whether to repair and review the other 16 cards (about 68 paid calls a round each).
5. Who gives the clinical review of Pellow and of the Speaking scenarios.
6. Who runs the human items in section 7, and when.

**Update (7 Dec 2026):** items 2, 4, 5, 6 and 7 above are still open as stated. The new decisions of the follow-up brief are in
section 12.

## 11. Follow-up brief: four items before sign-off (7 Dec 2026)

The owner forwarded a four-item brief "Send to AI Engineer for Writing & Speaking": (1) match the assessment routes, (2) fix Writing
OCR and PDFs, (3) make Writing publication self-service, (4) verify the Speaking sequence. Release `e6b3fb712` carries the code of
items 2 (PDF) and 3; release `f826a66bb` adds the "Route used" table of item 1 (both are live, section 11.6). The order of item 1, item 4 and the OCR part of item 2
need the owner's decision, funding facts or a person, as below.

| Item | What was done | Status |
| --- | --- | --- |
| 1 Match the assessment routes | Read the live saved orders and 7 days of usage (section 11.1). No order, grant or setting was changed. Added a "Route used" table to every full Factory test: provider, model and funding source at each step | The order: NOT CHANGED, owner decision and funding facts needed. The table: live in `f826a66bb`, not yet seen on a real test (it appears on the next paid test) |
| 2 PDF layout | Case-notes sheet keeps the Writing task box whole, groups the notes, and steps the type down to stay within two A4 pages (section 11.2) | Implemented in `e6b3fb712`. Checked on the real file that showed the defect: PASS (section 11.2) |
| 2 OCR upload failure | Not reproduced: it needs the exact failure the owner saw, one-page and two-page handwriting photos and a learner session (section 11.2) | BLOCKED (human input) |
| 3 Self-service publication | Publish panel, three endpoints, a publication target and a sign-off path that records the Factory's own evidence (section 11.3) | Implemented in `e6b3fb712`. The panel is live (section 11.3). Proof on two real versions: BLOCKED until two versions are reviewed and approved by the owner |
| 4 Speaking sequence | The revised Pharmacy card is v2, "Automatic checks passed - not reviewed". The review, the microphone test, the owner approval and the publish were not run (section 11.4) | NOT RUN (cost approval, a person with a microphone, the owner) |

### 11.1 Item 1: the routes as they are, and what matching them needs

Read from Admin > AI Pipelines on 7 Dec 2026 (nothing was changed):

| Stage | Saved order (version) | Off |
| --- | --- | --- |
| Writing grading (v10) | 1 Anthropic API `claude-opus-5-5`, 2 Claude Max account 1, 3 Claude Max account 2, 4 Gemini API `gemini-3.5-flash` | Codex, Z.AI |
| Speaking grading (v6) | the same four steps | Codex, Z.AI |
| Writing reviewer (v3) | Codex account 1, 2, 3 (`gpt-6.1-sol`), then Anthropic API | none |
| Speaking reviewer (v3) | Codex account 3, Codex account 1, Anthropic API (off) | none |
| Speaking live voice (v1) | OpenAI GPT Live, Gemini Live | none |

- OpenAI Platform (API) is offered in "Add a step" but is in no grading order. The Writing and Speaking grading stages are therefore
  Anthropic API, Claude Max, Claude Max, Gemini, which is the order the brief says it does not want for learner traffic.
- The Factory's full Writing assessment already uses the same saved order: `AiccWrFullRouteResolver` reads the Writing grading stage
  after the credit guard and checks the funding of each hop. So "Factory tests use the learner route" is true by construction for
  Writing; what differs is the content of the order. The Speaking Factory has no learner-assessment test at all: its simulation judge
  is a separate call on the review bundle, not the Speaking grading stage. Matching Speaking would be a new feature (assess a
  transcript through the real Speaking grading chain), not a setting.
- Last 7 days, Writing grading: Claude Max account 1 served 65 requests ($0 incremental, API-equivalent 20.97 USD), the Anthropic API
  18 (7.83 USD), Gemini 2 and Max account 2 2 (all four failed, cost 0). Speaking grading: Max 83 (API-equivalent 15.41 USD), the API
  4 (0.7942 USD). Since 6 Dec 04:35 UTC the API serves first (its credit grant is active, about 163 USD left by the page's own
  estimate).
- **What matching the route needs, none of which I did:** (a) remove both Claude Max steps from both grading stages (the page needs
  the typed confirmation `DISABLE CLAUDE MAX` for each stage); (b) add OpenAI Platform (API) as step 2 with a model that passed the
  benchmark (a model that leaves Claude in a scoring stage must be benchmarked first, a paid measurement); (c) verified funding for
  OpenAI and Gemini: an API-credit grant entered by the owner, or authorisation of that provider, otherwise the funding check
  refuses the hop and a review is marked degraded; no auto-reload anywhere; (d) a written answer on cost: moving the Max-served
  grading to the API is about 36 USD a week at the current volume (the page's own API-equivalent figures, 20.97 + 15.41), and a
  failure of the single funded provider would leave nothing behind it until OpenAI and Gemini are funded.
- **"Show the provider, model and funding source used at each step": built, not yet seen on a real test.** The result of every full
  test of the Writing Factory ("Assess a candidate letter") now carries a "Route used" table, below the result and above the cost
  box; a test that was paused or failed shows it too. In the saved order it lists every provider of the grading order and, when the
  review was due, of the second-review order, with the funding the platform read for it when the run started (verified API credit,
  credit spent or expired, subscription account, no grant on record), what happened to it (served this step; kept out by the
  funding gate, with the reason; allowed but did not serve; allowed but not needed) and, for the provider that served the step, the
  model. The same rows are in the JSON download. Limits: it appears only on tests run after its release (an earlier test shows
  nothing); the PDF and Word reports do not print it; a letter-only test has no route; the Speaking Factory has no assessment test
  to show it on; and I have not seen it render, because that needs one paid test (about 0.45 USD) and the owner's go. The Ledger
  tab already lists provider, model and funding for every call.

### 11.2 Item 2: the case-notes PDF

- **Cause (read on the real file).** The case-notes box was one long box that the page break could cut anywhere, so a list could end
  with one bullet alone on the next page; and the task box could be split or pushed to a third page when the notes were long.
- **Change** (`AiccOetPdf.cs`): the notes are drawn in small groups that never split (a heading stays with its first two lines, the
  last two lines of a list stay together); the Writing task box, with its instructions, is never split and moves to the next page
  whole; the sheet is first drawn at 10.5 pt and, only if it needs more than two A4 pages (counted with PdfPig), is drawn again at
  10, 9.5 and 9 pt, the readable floor. The practice pack uses the same size for its first part. The standard instruction lines are
  still printed once (the 5 Dec fix is untouched).
- **Known limit:** notes so long that they need a third page even at 9 pt keep it; nothing shrinks further.
- **Real-file check on the live release (7 Dec 2026): PASS.** The same task that showed the defect (Pharmacy, "ankle swelling", v2),
  case-notes review copy, downloaded from `e6b3fb712` through the owner's signed-in admin session (a download inside the owner's
  "approve everything" of 6 Dec; the file stays on the workstation): 115,569 bytes (the old file was 115,582), **2 A4 pages** at
  10.5 pt, no clipped text. The "Pharmacy record" list now breaks 4 bullets on page 1 and 2 on page 2 (before: 5, then a lone 1). The
  Writing task box is whole and printed once, with "Purpose of the letter" once and "In your answer" with its four lines once. Not
  checked: the layout against the official sample PDF (I had no copy to compare), the 9 pt step-down on a long task (this task fitted
  at 10.5 pt), the practice pack, and any other task.
- **OCR and the two upload flows: not reproduced.** I have no record of the failure the brief names, no handwriting photo (one page
  and two pages) and no learner session, and a paid OCR or grading run on a real learner's account is not mine to start. Needed: the
  exact error or screenshot and time of the failure, the two photo sets (or a yes to use generated test images, which prove the upload
  mechanics but not real handwriting), a test learner of a profession that is offered Paper (Medicine or Nursing), and a cap for the
  OCR and grading calls.

- **What I read in the code of the two upload paths (7 Dec 2026; nothing was exercised, so this is a lead, not a finding).** The
  Factory's "Assess a candidate letter" uploader sends one file per request (`POST .../assess/read-page`): the largest file is the
  admin tunable `aicc.wr.letter_max_file_mb` (25 MB) and the most pages one upload may hold is `aicc.wr.letter_max_pages` (60). A
  HEIC photo is read only by the handwriting reader; when that reader is not set up the upload is refused with "Save the photo as
  JPG and upload it again" (the readiness checklist shows the reader). A page that keeps no words is reported as a failed read with
  its reason, never as an empty success. The learner's Paper upload sends one page per request (`POST /v1/writing/paper/attempts/{id}/pages`,
  endpoint limit 110 MB) and the free OCR upload is limited by `writing.ocr_request_limit_mb` (30 MB). None of these limits explains
  a failure on an ordinary phone photo of one or two pages. Where I would look first, if the failing photo was a HEIC file or the
  test learner was not a Medicine or Nursing learner (Paper is offered to those two professions only since 5 Dec): both would fail
  in these paths by design. The exact error is still needed to confirm either.

### 11.3 Item 3: self-service publication

- **What the owner does now (all on the Writing asset page):** approve the version (the existing version workflow), then in the new
  "Publish as a learner Writing Task" panel: Create the learner task, Record the website sign-off, stage the version, Publish. Each
  step says what it did and what blocks the next.
- **What carries across:** profession; letter type; the task and its instructions word for word; every structured case note with a
  relevance label; the approved Model Answer, imported with the website's own rules and held until publication; both practice modes
  (`SimulationModes` = both, so the task is listed in Computer and Paper practice for learners whose access includes that mode). The
  exam-format policy and the package catalogue are not touched, so Paper does not become a purchasable package for Pharmacy.
- **Built on the website's own services**, not a copy of them: the draft task is created by the task-authoring service, the case notes
  by the case-notes service, the Model Answer by the Model Answer importer with `includeSemantic: false`, and the publish target
  calls the website's approve and publish gates inside the Command Centre's publish transaction, so a refusal records nothing.
  Unpublish archives the task; publishing a new version archives the previous version's task.
- **Decisions this release makes, for the owner to confirm or reverse:**
  1. The website's editorial sign-off may be recorded from the Factory's own evidence: reviewer A is the Factory's human approver,
     reviewer B is the latest completed, non-degraded independent model review (a model review, not a person). It needs an explicit
     confirmation and a Super Admin, and it never weakens the sign-off refusals. The admin tunable `aicc.wr.signoff_from_factory`
     (default on) switches this path off.
  2. A new source-evidence kind `factory_case_notes` exists, because a Factory task has no original page to quote.
  3. Factory relevance labels map to the website's three: essential and supporting become "relevant", background and unlabelled lines
     and headings become "maybe", irrelevant stays "irrelevant". They can be changed afterwards in the website's case-note editor.
  4. No stimulus PDF is attached and no recipient override is set; the website's own checks decide whether the recipient resolves.
- **Live check of the panel (6 to 7 Dec 2026).** The Publish panel is on the real version page of the Pharmacy ankle-swelling v2 and
  showed the plan and which steps were still blocked. Nothing was created, signed, staged or published. I could not re-read the
  panel for this record: the owner's admin session in the browser had expired, and I do not sign in for the owner.
- **Proof on production: BLOCKED.** None of the 14 Writing tasks in the library is approved. On 6 Dec the two Pharmacy routine
  referrals were "Automatic checks passed - not reviewed" (v1 inhalers, v2 ankle swelling). Since then the inhalers letter has a v2,
  made by the account "support" at 00:19 UTC on 7 Dec, which reads "Changes needed (blocked)" (section 11.5), so the ankle-swelling
  v2 is the only Pharmacy candidate. To prove the path I need: an independent review of the ankle-swelling v2 and of one other
  letter type (for example the Physiotherapy discharge letter or the Medicine urgent referral), the owner's approval of each, and the
  owner's go for Create, Sign-off, Stage and Publish on each. I will not approve, sign or publish for the owner.

### 11.4 Item 4: the Speaking sequence on the revised Pharmacy card

- The revised card is "Follow-up review of a newly added preventer inhaler", Pharmacy, core, **v2**, "Automatic checks passed - not
  reviewed". The five steps and where each stands: automatic checks passed (done); independent review NOT RUN (a Standard review with
  simulations is about 1.3 USD, section 8.3, and needs the fallback approval for the blueprint reviewer while the primary is
  unavailable); microphone test of the exact version NOT RUN (a person with a microphone; the admin switch
  `aicc.speaking.live_test_required` can make it a publication requirement); owner approval NOT RUN; publish NOT RUN.
- The brief's two checks are answered by the live test screen when it runs: the model that served it (the live voice provider and
  model are read from the live voice setting, currently OpenAI `gpt-live-1.1` first and Gemini Live second) and the candidate
  exposure check (Speaking Factory, "Run the exposure check", free, writes nothing). I did not run either of them for this card.

### 11.5 Activity by another account on 7 Dec 2026 (for the owner to confirm)

While reading the library I found work that this session did not do. The Audit log and the ledger show the admin account "support"
working in the Factory between 00:16 and 00:21 UTC on 7 Dec 2026: a version 2 of the Pharmacy inhalers letter (now "Changes needed
(blocked)"), a full letter assessment (0.8142 USD), and a new Nursing Speaking card, "Discharge Home with a Lower-Leg Dressing", v1,
with a light review. The ledger shows 1.8246 USD for those five minutes. That spend is outside the caps of section 10 and this
session did not start it. If the owner or a colleague did it, nothing is needed; if not, the account should be checked
(section 12, item 6).

### 11.6 The two releases of 7 Dec 2026, and the build that timed out

| Release | Carries | Build images | Deploy production | Serving proof |
| --- | --- | --- | --- | --- |
| `e6b3fb712` | items 2 (PDF) and 3 | 47691028474, success | 47692392961, success | slot green, 6 Dec 19:39 UTC |
| `f826a66bb` | item 1 "Route used" table and the first version of this record | 47792771452: attempt 1 cancelled, attempt 2 success | 47801283940, success | web, API ready and API live all answered `X-Oet-Release: f826a66bb...`; the serving-image check passed for web and API; slot blue; 10:38 UTC |

The first attempt of run 47792771452 ended "cancelled" at 10:13 UTC. Its `build-web` job reached its 30-minute limit
(`timeout-minutes: 30` in `build-images.yml`): GitHub's cache restore took 10 minutes and the web compile had run for 19 minutes and
more (about 4 minutes is usual). Typecheck and lint, the guards and `build-api` had passed in that attempt, so it was not a code
failure. The cancellation matches the job's 30-minute limit (started 09:43, ended 10:13 UTC), so I do not read it as a visibility
change; the first ship's watcher gave up at the same 30-minute mark and found the repository already private. Production kept
serving `e6b3fb712` throughout. I re-ran the failed job through the public window the ship
script opens (`--open-window`, `gh run rerun --failed`, then the recovery watch `--sha`); attempt 2 passed, the ship script recorded
the run ids and closed the window, and the repository is private again with no holder and no queued run. If GitHub is that slow
again, a web build can hit the limit again; the limit lives in `build-images.yml`, which rebuilds all four images when edited, so I
left it unchanged.

## 12. Decisions needed from the owner (7 Dec 2026)

1. **Item 1.** Whether to change the live grading order to Anthropic API, OpenAI API, Gemini API (typed `DISABLE CLAUDE MAX`, OpenAI
   model and benchmark, funding of OpenAI and Gemini, the weekly cost in 11.1). Until then nothing changes. The "Route used" table
   does not depend on this decision.
2. **Item 3 proof.** A cap (about 1 USD for two Writing reviews, 2 USD with a fallback run) to review the Pharmacy v2 and one other
   letter type, then your approval of each and your go for the publish steps.
3. **Item 4.** A cap of about 1.5 USD for the Standard review of the Pharmacy v2 card, approval of the fallback reviewer for it, and a
   person with a microphone for the live test.
4. **Item 2 OCR.** The failure details, the handwriting photos and a test learner (section 11.2).
5. Whether the sign-off from Factory evidence is acceptable (section 11.3, decision 1).
6. Whether the work of the account "support" on 7 Dec (section 11.5, 1.8246 USD) was intended.
7. A go for one paid Writing test (about 0.45 USD) to see the "Route used" table on a real run (section 11.1).

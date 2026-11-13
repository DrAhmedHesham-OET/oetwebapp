# AI Command Centre: handover checklist and sign-off record

Written 13 Nov 2026 for specification v2.1 section 17 ("Final handover and owner sign-off checklist"). It is a working document: every row has an honest status and a
pointer to where the evidence is. **Nothing below is marked verified.** In this repository "verified" would need a recorded owner demonstration on staging or a witnessed
screen share, and none has taken place. There is no automated test suite by owner directive (2026-10-06), so the only automated proofs are the on-demand admin
self-check of the review engine (Review centre) and compilation in the deploy pipeline.

**Status words.** The specification's matrix words are *implemented and verified*, *implemented but unverified*, *pending* and *blocked*. This document uses the
requirements register's finer words and maps them as follows.

| Word | Meaning | Matrix word |
| --- | --- | --- |
| BUILT | Implemented in this repository, not yet demonstrated to the owner | implemented but unverified |
| EXISTING | Already in the platform before this work and reused | implemented but unverified (not re-checked here) |
| PARTIAL | Some of it exists | implemented but unverified (part) / pending (rest) |
| PENDING-Mn | Scheduled in milestone n, not built | pending |
| PENDING-SOURCE | Waits for material the owner supplies | blocked |
| OWNER | Needs the owner's decision, input or action | blocked until the owner acts |
| NOT BUILT (by design) | Deliberately not built | pending / blocked |

---

## A. The handover package (specification section 17)

| # | Required | Status | Evidence and where to look | What is still needed |
| --- | --- | --- | --- | --- |
| 1 | Access to the owner-controlled source repository, deployment setup, build instructions and release and rollback runbooks | PARTIAL | The repository is owner-controlled (gap report DISC-11). Production deploys only through the pipeline (`AGENTS.md`, `DEPLOYMENT.md`). Bundle release and rollback: `04-RUNBOOKS.md` section 1. Site rollback: `gh workflow run production-deploy.yml -f sha=<previous-sha>` | OWNER: confirm you hold the repository, the deployment host and every provider account |
| 2 | Admin user guide with screenshots and instructions for every Studios, QA, Rulebooks, Publishing, Voice, Models and Operations screen | PARTIAL | `03-ADMIN-USER-GUIDE.md` covers every built screen and states which screens are not built | No screenshots (they need a running staging copy). The Writing Factory, Speaking Factory, Voice Studio, QA Lab, Knowledge centre and the Reading and Listening foundations are built and wired but not yet demonstrated |
| 3 | Database schemas, APIs, configured providers and models, release bundles, prompt templates, validators, reviewer policies and default routes | PARTIAL | Schema: 16 `Aicc*` tables in migration `20270312090000_AiCommandCentreFoundation` and `Domain/AiCommandCentreEntities.cs`. APIs: `Endpoints/AiCommandCentreEndpoints.cs` and `Endpoints/AiccPlaygroundEndpoints.cs`. Validators: `Services/AiCommandCentre/AiccCodeValidators.cs`. Reviewer prompts and plans: `AiccReviewEngine.cs`. Playground prompts: `Playground/AiccPgText.cs`, `AiccPgReview.cs`. Tunables: `Services/TunableConfig/Tunables.AiCommandCentre.cs` and `Tunables.AiccPlayground.cs` | No production bundle exists (admins create them). The default routes are deliberately empty: allowed providers are blank and the three Smart mode profiles are blank. No provider or model has been verified (the capability probe has not been run: OWNER) |
| 4 | Reproducible acceptance scripts and golden fixtures, including OCR contamination tests and hidden leakage tests | PENDING / OWNER | By repository directive no test code or CI QA exists. The on-demand **Self-check** (Review centre) feeds invented fixtures through the real review, state-machine, approval, quotation and audit-chain functions. Existing Writing booklet-text filter and its on-demand paper self-check cover OCR contamination for Writing (`docs/WRITING-PAPER-BOOKLET-INCIDENT-2026-11-10.md`) | Golden fixtures and the hidden planted-error cases are owner-held (D-05). Hidden leakage tests need the Speaking Factory (built, not yet demonstrated). Acceptance tests AT-* stay PENDING until you or a witness run them (register, section 15) |
| 5 | Operational usage ledger documentation, provider billing reconciliation method, rate-limit and failure recovery design and alert rules | BUILT | Ledger: `AiccLedgerService.cs`, Usage ledger tab. Reconciliation: Operations > Spend and reconciliation, method in `04-RUNBOOKS.md` section 6. Failure recovery: `04-RUNBOOKS.md` section 4. Alert rules: `04-RUNBOOKS.md` section 7 | Alerts are on screen only (no email or chat). Per-provider rate-limit handling is the existing gateway's; the Command Centre adds the daily dollar limit and per-job caps. Provider account balance is not captured (limitation 11) |
| 6 | Validated data backup and restore record, secrets management architecture, privacy and consent retention plan | PENDING / OWNER | Backup and restore scripts: `scripts/backup/`, procedure in `DEPLOYMENT.md` "Disaster Recovery" and `04-RUNBOOKS.md` section 5. Records go in Operations > Governance records (backup records, restore-test records). Secrets: provider keys live in the platform's existing encrypted provider store; no Command Centre screen or endpoint returns a key (provider board shows presence only). Privacy and consent: `04-RUNBOOKS.md` section 9, the Playground privacy gate and candidate-data approvals | **The restore test has not been run (AT-X8).** The retention and processor registers are empty until the owner fills them |
| 7 | A written matrix identifying every requirement as implemented and verified, implemented but unverified, pending or blocked, with direct evidence | BUILT | `02-REQUIREMENTS-REGISTER.md` (needs the Playground, Operations, governance and intake rows updated to BUILT: see section D) | Keep it current in the same commit as any change |
| 8 | Known limitations list naming any ElevenLabs or model feature that remains unverified or unsupported | BUILT | Section C below | |

---

## B. Final non-negotiable sign-off (SIGN-01 to SIGN-15)

| ID | Requirement | Status | Evidence | What remains |
| --- | --- | --- | --- | --- |
| SIGN-01 | Complete, evidence-backed discovery precedes production modifications | BUILT (report) / OWNER (approval) | `01-DISCOVERY-GAP-REPORT-2026-11-12.md` | DISC-07 and DISC-08 need live ElevenLabs and Anthropic or OpenAI accounts. The owner approves the report |
| SIGN-02 | All educational assets require independent multi-layer review and human release approval; no auto-publish path exists | BUILT | `AiccAssetService` (only a `staged`, exact-hash, human-approved version publishes), `AiccStateMachine`; Self-check case "APPROVED, STAGED, PUBLISHED is the only path to live" | Owner demonstration (AT-W5 and the publish journey) |
| SIGN-03 | No critical or high unresolved defect can obtain a clean approval status; overrides are rare, permissioned and indelibly documented | BUILT | `AiccStateMachine.ApprovalBlockers`, `AiccAssetService.ApproveAsync` (override needs a Super Admin and a 20-character reason; never-overridable categories refused), audit entries `version.override_approved` | Owner demonstration |
| SIGN-04 | Reviewer blindness and input isolation are technically enforced and demonstrated | BUILT (code) / OWNER (live demonstration) | `AiccAssetText` strips private generator notes; each role is a separate call; `AiccReviewerInputSnapshot` keeps every reviewer's full input and output (Super Admin view); Self-check proves the stripping and prompt rules. Compare mode's reviewer sees one output and is not told the model | A live demonstration with your provider keys, and the planted-error cases (D-05) to measure real detection |
| SIGN-05 | Existing Writing Assessment and Speaking Live runtime use pinned versions; one-action rollback works | PARTIAL | One-action pointer rollback is built (`AiccRegistryService.RollbackAsync`). The two live agents are registered **observe only** | Not satisfied until you decide to adopt a pinned bundle in each live runtime (D-02) and approve release |
| SIGN-06 | Dr Hesham model-answer house style is governed separately from official candidate scoring criteria | PARTIAL | The language reviewer tags house-style findings and they are never rated above medium (parser rule) | Rulebook class labels (official criterion, house style, unverified) are in the Knowledge centre (built, not yet demonstrated) |
| SIGN-07 | All approved new Speaking Cards can be voice-assigned, tested live and published to mocks and the Live Agent without developer edits | BUILT (not demonstrated) | Voice Studio and Speaking Factory tabs (`voice-studio-panel.tsx`, `speaking-studio-panel.tsx`, `Services/AiCommandCentre/Speaking/`) | Owner demonstration; the real-audio live card test is pending; D-04 |
| SIGN-08 | Hidden Speaking facts never reach candidate browsers or apps | BUILT (check) / OWNER (demonstration) | A leaked hidden fact is a never-overridable finding category. The Speaking Factory has an exposure check (`AiccSpExposureCheck.cs`). The existing live runtime was not assessed for this here | A leakage test on the real runtime; owner demonstration |
| SIGN-09 | Reading and Listening generation agents are NOT currently built; shared foundations demonstrated now; complete authoring and audio production remain a future gate | BUILT (as stated) / BUILT, not demonstrated (foundations) | Both agents are seeded PLANNED with named owner dependencies; they cannot run jobs, be promoted or be activated while dependencies are open; the Playground refuses Reading and Listening. The shared foundations (schemas, importer hooks, 20/6/16 and 24/6/12 validators, publish gate, self-check) are built and wired into the Reading and Listening tab (`Services/AiCommandCentre/Foundations/`, `foundations-panel.tsx`) | The foundations have not been demonstrated to the owner, so "foundations demonstrated now" is not yet true |
| SIGN-10 | Every call is attributable in the usage ledger and secure provider credentials remain on the server | BUILT (Command Centre calls) | `AiccModelCaller` and the review service write one ledger entry per physical call, success or failure, with job, step, agent, version, actor, provider, the model the provider reported and the gateway usage-row id. No endpoint returns key material | Calls made by other platform features are in the existing `AiUsageRecord`, not this ledger. Owner demonstration with real calls |
| SIGN-11 | Writing paper OCR distinguishes printed booklet instructions from candidate-written text and preserves review provenance | EXISTING | `WritingPaperBookletFilter` and its self-check (`docs/WRITING-PAPER-BOOKLET-INCIDENT-2026-11-10.md`) | Not re-verified here; factory use is M4 |
| SIGN-12 | All deployments preserve website and mobile backward compatibility and require owner authorisation | BUILT (additive) / OWNER | No existing endpoint or table of the learner apps was changed (register, security section); releases go only through the pipeline | Owner authorisation of each release |
| SIGN-13 | Approved rulebook, asset, model and reviewer versions are visible on every job | PARTIAL | A job shows its pinned bundle, which carries the prompt version, rulebook version and review policy; reviewer provider and model appear on the review run and in the ledger | A single versions line on the job screen is not built |
| SIGN-14 | Owner receives complete code, prompts, reference content, configs, tests, documentation and recoverability | PENDING-M6 | Code in the repository; prompts in `AiccReviewEngine.cs` and `Playground/*`; documentation `01` to `05`; configuration as Tunables | Reference content and golden fixtures are owner-held; no tests exist by directive (self-check instead); recoverability needs the restore test (AT-X8) |
| SIGN-15 | All unbuilt Reading and Listening factories remain planned with named source dependencies and activation gates; any unverified integration or requirement change needs written owner approval | BUILT | `AiccRegistryService` catalogue lists each owner dependency; `SetActivationAsync` refuses activation while an `owner:` or `build:` dependency is open | Written owner approval for any change |

---

## C. Known limitations

These are stated plainly so nothing is mistaken for working.

1. **No live ElevenLabs route.** The live Speaking runtime is OpenAI GPT-Live (primary) with Gemini Live as fallback; it is native speech-to-speech, not ElevenLabs
   Agents and not a speech-to-text, model, text-to-speech chain (DISC-01). ElevenLabs is used for conversation text-to-speech, realtime speech-to-text, Listening
   text-to-speech (always the default voice) and voice design. **The account, voice library rights, licence and API permissions are UNKNOWN until the owner's account is
   used (DISC-07).** No ElevenLabs feature is claimed verified. Per-card voices use the current live voices (decision D-04, 13 Nov 2026); licence and consent records and
   per-persona presets are in the Voice Studio tab (built, not yet demonstrated).
2. **The live runtimes are observe only.** The Writing Assessment and Speaking Live agents are registered so their configuration can be versioned and compared, but they
   still use their own pipelines. No candidate assessment or live session stores a bundle id yet (D-02).
3. **Reading and Listening factories are not built.** Agents exist as PLANNED. Schemas, importer hooks and validators are built (Reading and Listening tab) but not demonstrated. Generation, voice casting, audio
   production and publication are disabled until you supply and approve the rulebooks, blueprints and sources (D-06).
4. **Shadow assessment and scoring drift are deferred (F11, F12).** They need staging-safe access to candidate marking, which stays closed until staging acceptance and your
   written release approval. They appear only as deferred register entries (Operations > Deferred features). Consistency of a staging marking bundle with live behaviour
   cannot be demonstrated, and AT-G1 (change a rulebook in staging while a fixed Writing anchor is assessed live: the live bundle must stay unchanged and the staging bundle
   differ and be recorded) needs owner decision D-02 and a live adoption of pinned bundles first.
5. **The real-audio live card test is pending** (AT-S3, AT-S4; M5). No audio has been generated or listened to by this build.
6. **The hidden planted-error cases are owner-held (D-05)**: 20 planted-error cases and 10 clean cases, and the Writing Golden Set. Until you supply them, reviewer detection
   performance is not measured. Reviewer agreement is not a substitute. The Review centre's self-check proves the rules, not the quality of a real model's review.
7. **Staging is logical, not a separate environment (D-08).** Draft, Staging and Production are pointers in one database with one set of provider accounts. The Command Centre
   never touches candidate credits or assessment analytics, but isolation of a separate environment is not provided.
8. **Schema and database trigger notes.** The migration `20270312090000_AiCommandCentreFoundation` and its model-snapshot entries were written by hand; the pipeline's
   pending-model-changes check is the guard that they match. The Playground, Operations, governance and intake modules add **no table and no migration** (they use
   `AiccDocuments`). The audit table's trigger `trg_aicc_audit_entries_append_only` refuses row-level UPDATE and DELETE, but does not stop `TRUNCATE`, or the database owner
   dropping the trigger; the hash chain (Audit > Verify the chain) is the detection. There are no foreign keys by design. All audited writes serialise on one PostgreSQL
   advisory lock, which bounds write throughput. The trigger and the chain have not been exercised on a live database by this build.
9. **Paid features ship OFF and have never been run.** Model reviews and paid generation are off, no provider is allowed, the Smart mode profiles are blank, and no real
   provider call has been made by the Command Centre. The capability probe has not been run for the models you intend to use. Claude Opus 5.5 (or a successor) and the OpenAI
   high-reasoning models are therefore **not verified** for availability, entitlement, structured output, reasoning controls, quotas or limits (MODEL-01).
10. **Structured output repair.** Reviewer answers get one bounded repair call, then fail. Playground generations ask for a JSON wrapper and show the raw reply, labelled, when
    it is not returned; there is no repair call for generation. The factories (Writing, Speaking) are built but not demonstrated; their own output handling is described on their tabs.
11. **Cost reporting.** The ledger's cost is the platform's estimate; the provider's own charge is recorded only where the provider reports one. Reconciliation against provider
    dashboards is manual. **Provider account balance is not captured** (the specification asks for it separately). No automatic provider invoice import exists.
12. **Alerts are on screen only.** There is no email, chat or pager notification, and no scheduled audit-chain verification.
13. **The Playground privacy gate is pattern-based.** It cannot recognise a person's name or a free-text story; it depends on the administrator's confirmation and, for candidate
    data (identifiers, email addresses, phone numbers or declared candidate material), a Super Admin approval bound to one input. Payment-card-like and national-ID-like numbers are never
    allowed. Recordings cannot be entered. It does not stop an administrator from pasting anonymisation-claimed data on purpose. A Super Admin may approve their own request (a sole owner
    may be the only Super Admin); that needs a reason of at least 30 characters and is flagged "self-approved" in the record and the audit log, not blocked.
    Playground audit entries are best-effort: if one cannot be written the result says so and the call is still in the usage ledger. The Compare model limit is enforced by the screen and by the
    server per comparison id, so a caller who starts a new comparison id starts a new count; the daily dollar limit is the real money limit. Compare reviews are quality ratings (1 to 5), not OET scores.
14. **Quotation checks are exact.** A reviewer's quotation is verified as a (case, spacing and typographic-quote insensitive) substring of the anchored line or output; a
    paraphrase is flagged as not found, never silently trusted.
15. **Prompt-injection defence is structural, not proven.** Source material and asset text are placed in data sections and reviewers are told to ignore instructions inside
    them; the knowledge importer and its injection scanner are built (Knowledge centre, not yet demonstrated). There is no guarantee against a determined injection.
16. **Mobile.** Layouts are responsive and approvals are reachable on a phone, but the admin mobile view has not been demonstrated.
17. **On-demand features and `AGENTS.md`.** The Review centre self-check, the QA Lab, the Playground and the other module tools run on an admin click, never in CI.
    `AGENTS.md` now records them as a carve-out of the no-automated-QA directive (13 Nov 2026) and records the owner decisions D-01 to D-04.
18. **The learner-facing "Report a problem" control is not built** (F14): the learner UI redesign freeze applies. Only the admin-side intake exists.

---

## D. Items for the lead and the owner to close

* Update `02-REQUIREMENTS-REGISTER.md`: MODEL-04, MODEL-05 and MODEL-06 move from PENDING-M6 to BUILT (Playground: manual, compare, smart; MODEL-07 Arabic and English instructions are
  accepted by the Playground but the interpretation preview stays F03 / PENDING-M4); the pre-run estimate and spend alerts rows move to BUILT (reconciliation and the provider board are BUILT);
  AT-X1 is BUILT but PENDING demonstration; AT-X6 becomes demonstrable once a second provider is allowed; F14 becomes PARTIAL (backend intake built, learner control frozen); F11 and F12 stay
  deferred with a register entry; add the governance registers (retention, processors, backups, restores) as BUILT and AT-X8 as PENDING (restore test not run).
* Wiring (done): the Playground and Operations tabs are in the hub page, the registry deep links and the permission map, the services are registered (`AddAiccPlayground` is called in `Program.cs`) and the routes are mapped
  (`MapAiccPlayground()` is called from the Command Centre endpoint group in `AiCommandCentreEndpoints.cs`); the Spend alerts card is mounted on the Operations tab (not on the Overview). Nothing has been demonstrated.
* Owner actions in order: allow providers and run the capability probe; set the daily limit; run the restore test and record it; fill the retention and processor registers; supply the
  planted-error cases (D-05), the Reading and Listening rulebook package (D-06) and decisions D-01 to D-04, D-07, D-08; then witness the acceptance tests and only then sign.

---

## E. Owner acceptance

Owner acceptance: ____________________________ Date: ____________________

Engineering lead: _____________________________ Revision: __________________

Nothing above may be signed as "implemented and verified" until the evidence column has a recorded owner demonstration behind it.

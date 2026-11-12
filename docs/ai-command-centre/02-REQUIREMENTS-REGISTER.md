# AI Command Centre: requirements register

One row per requirement of the v2.1 specification (12 Nov 2026), with a status, the evidence and the next step. This is the
"written matrix" of spec section 17. Nobody may mark a row verified without a recorded owner demonstration on staging; the status
words below therefore stop at BUILT (implemented, not yet demonstrated).

**Status words:** BUILT = implemented in this repository, not yet demonstrated to you. EXISTING = already in the platform before this
work and reused. PARTIAL = some of it exists. PENDING-Mn = scheduled in milestone n, not built. PENDING-SOURCE = waits for material you
supply (Reading/Listening). OWNER = needs your decision or input. NEVER = deliberately not built (a rule forbids it).

**Milestones:** M1 core (registry, bundles, pointers, jobs, ledger, assets, state machine, approval, audit, admin UI). M2 review engine, QA Lab,
rulebook classes. M3 Reading/Listening foundations and knowledge importer. M4 Writing Factory. M5 Speaking Factory and Voice Studio.
M6 library extras, exports, F01-F24 remainder, handover.

Last updated: 13 Nov 2026 (M1 live; M2 core in review).

## Workstreams

| WS | Deliverable | Status |
| --- | --- | --- |
| WS-0 | Discovery gap report | BUILT: `01-DISCOVERY-GAP-REPORT-2026-11-12.md`; DISC-07/08 need live accounts (OWNER) |
| WS-1 | Shared foundation | M1 BUILT: registry, bundles, pointers, jobs, ledger, permissions, audit. Model gateway adapter, provider-diversity routing: PENDING-M2 |
| WS-2 | QA and rulebooks | M2 core BUILT: validators, isolated multi-reviewer engine, findings and adjudication, review centre, self-check. Rulebook class labels and the golden-case / planted-error evaluation: PENDING-M2b |
| WS-3 | Writing | PENDING-M4 (D-01) |
| WS-4 | Speaking and voice | PENDING-M5 (D-04) |
| WS-5 | Reading | PENDING-M3 (foundation); factory PENDING-SOURCE |
| WS-6 | Listening and audio | PENDING-M3 (foundation); factory PENDING-SOURCE |
| WS-7 | F01-F24 | PENDING-M6 (each row below) |
| WS-8 | Handover | PENDING-M6; backup restore test OWNER/OPS |

## Architecture (section 03)

| ID | Requirement | Status | Evidence / next |
| --- | --- | --- | --- |
| ARCH-01 | Admin Command API, server-side transitions | BUILT | `Endpoints/AiCommandCentreEndpoints.cs`, `AiccAssetService`, `AiccStateMachine` |
| ARCH-02 | Immutable configuration registry | BUILT | `AiccReleaseBundle` (content hash verified on promote and read), `AiccEnvironmentPointer` |
| ARCH-03 | Workflow runner and queue | PARTIAL | `AiccJobService`: ordered steps, idempotent, bounded retries, resume from failed step, cancel, spend cap. No background worker yet (steps run on an admin click): PENDING-M2 |
| ARCH-04 | Provider gateway | EXISTING + PENDING-M2 | `IAiGatewayService`. Reviewer adapter with pinned provider per role: M2 |
| ARCH-05 | Review and validator services | BUILT (ships OFF) | `AiccReviewService`, `AiccReviewEngine`, `AiccCodeValidators`; runs in the ai-worker (`AiccReviewWorker`) only when `aicc.review.enabled` is on |
| ARCH-06 | Asset store and publisher | BUILT | `AiccAsset`, `AiccAssetVersion`, `AiccPublication`; target adapters per skill PENDING-M4/M5 |
| ARCH-07 | Voice adapter | PENDING-M5 | ElevenLabs clients EXISTING; presets/licences NEW |
| ARCH-08 | Runtime loaders (pinned bundle) | PARTIAL | `IAiccRegistryService.ResolveBundleAsync` BUILT. Live Writing/Speaking runtimes stay observe-only (D-02) |
| ARCH-09 | Telemetry and security | BUILT | `AiccLedgerEntry`, hash-chained `AiccAuditEntry` (database trigger refuses update/delete), per-role permissions |

Versioning model: immutable bundles BUILT; Draft/Staging/Production pointers BUILT; each job stores its bundle id BUILT; candidate assessments
and live voice sessions storing the bundle id PENDING (D-02); idempotency keys on jobs and steps BUILT; logical staging BUILT (isolation risks:
documented in the gap report, D-08).

State machine (DRAFT through ARCHIVED): BUILT, enforced in `AiccAssetService`; authority per transition (system / editor / super admin).

## Models, playground and agents (section 04)

| ID | Requirement | Status |
| --- | --- | --- |
| MODEL-01 | Anthropic and OpenAI adapter, verified models | EXISTING gateway; verification via the existing capability probe (OWNER to run) |
| MODEL-02 | Per-agent/role model profile, degraded diversity cannot PASS | BUILT: bundle review policy names provider, model, effort and a fallback per role; fewer providers than the plan needs marks the run degraded and BLOCKED |
| MODEL-03 | Schema validation, one repair attempt | BUILT for reviewer answers (one bounded repair call, then a failed reviewer; prose is never treated as data). Generator output repair: PENDING-M4 |
| MODEL-04 | Manual mode | PENDING-M6 |
| MODEL-05 | Compare mode | PENDING-M6 |
| MODEL-06 | Smart mode | PENDING-M6 |
| MODEL-07 | Arabic/English instructions with interpretation preview | PENDING-M4 (F03) |
| MODEL-08 | Version history, release notes, deployment comparison, rollback per agent | BUILT (bundles, compare, promote, rollback); provider health and job errors shown on Jobs and Overview |
| Agent page | Bundles, pointers, prompt, reviewer policy, last executions | PARTIAL: bundles, pointers, compare, release notes, who/when BUILT; last executions with input/output PENDING-M2 |

## Multi-reviewer engine (section 05)

| ID | Requirement | Status |
| --- | --- | --- |
| QA-01 | Schema validation | BUILT (generic: JSON valid and not empty; per-asset-type schemas arrive with each factory) |
| QA-02 | Code validators first | PARTIAL: placeholder text and duplicate identifiers BUILT; counts, dates, units, word counts, answer structures are content-specific (PENDING-M3/M4/M5, D-03, D-06) |
| QA-03 | Isolated model reviewers, restricted input | BUILT (ships OFF): each role is a separate call; the input is only the rubric, the pinned rulebook-grounded prompt and the asset |
| QA-04 | Task-specific dynamics (blind solve, question-only, adversarial, simulation, source-to-audio) | PARTIAL: adversarial BUILT; blind/question-only PENDING-SOURCE; simulation PENDING-M5; audio PENDING-SOURCE. A plan that needs one of the missing roles reports it and is degraded (never a silent skip) |
| QA-05 | Evidence-linked findings, dedupe, adjudication without majority vote | BUILT: anchor + quotation verified by software (hallucinated quotes flagged), merge never lowers severity, human adjudication with Super Admin-only labelled dismissal of critical/high. A model adjudicator is not built |
| QA-06 | Scoped correction patches, bounded loops, deterministic re-check | PARTIAL: loop cap (0-3, default 2) and BLOCKED-at-cap BUILT in the verdict; the patch generator is the Writing/Speaking factory (PENDING-M4/M5) |
| QA-07 | Detailed report, human approval request | PARTIAL: per-run report (roles, providers, failures, disagreements, cost) and the Review Centre BUILT; full PDF report PENDING-M6 |
| R1, R1b, R2, R3, R5 | Clinical, second clinical, blueprint, language/style, adversarial | BUILT (ships OFF) |
| R4, R9 | Blind solver, question-only | PENDING-SOURCE (Reading/Listening) |
| R6 | Code validator | PARTIAL (see QA-02) |
| R7 | Audio auditor | PENDING-SOURCE (Listening audio) |
| R8 | Conversation QA | PENDING-M5 |
| Isolation logs | Per-reviewer input/output saved | BUILT: `AiccReviewerInputSnapshot` filled for every call; Super Admin view in the Review Centre. Generator private notes are stripped before rendering |
| Policies | Light / Standard / Deep, correction loops 0-3 (default 2) | BUILT (`AiccReviewPolicies`, tunable `aicc.review.max_correction_loops`, bundle override) |
| Severity and status | CRITICAL..LOW, PASS..BLOCKED, APPROVED | BUILT (verdict function, approval gate, never-overridable categories, degraded run blocks clean approval) |
| Reviewer performance | Golden cases, escape tracking | PENDING-M2b (D-05) |

## Writing (section 06), Speaking (section 07)

All rows PENDING-M4 / PENDING-M5. Key dependencies: D-01, D-03, D-04, D-05, D-07. The existing OCR provenance filter
(`WritingPaperBookletFilter`) and the Model Answer validator are EXISTING and will be reused, not replaced.

## Reading and Listening (sections 08, 09)

| ID | Requirement | Status |
| --- | --- | --- |
| READ-BASE-01 | Disabled/PLANNED Reading agent with missing dependencies | BUILT (agent seeded PLANNED with named owner dependencies; cannot run jobs or be promoted) |
| READ-BASE-02..07 | Schemas, importer hooks, 20/6/16 validators, reviewer interfaces, audit, round trip | PENDING-M3 |
| READ-01..08 | Full Reading authoring pipeline | PENDING-SOURCE (D-06) |
| LISTEN-BASE-01 | Disabled/PLANNED Listening agent | BUILT |
| LISTEN-BASE-02..07 | Schemas, adapter readiness, storage, validators, audit, metadata round trip | PENDING-M3 |
| LISTEN-01..09 | Full Listening factory and audio lab | PENDING-SOURCE (D-06) |

## Knowledge, library, publishing (section 10)

| Requirement | Status |
| --- | --- |
| Rulebook classes OFFICIAL_CRITERION / HOUSE_STYLE / UNVERIFIED | PENDING-M2 (maps onto existing `authority` and `WritingRuleProvenance`) |
| Knowledge import (PDF/DOCX/text), injection-safe | PENDING-M3 (PDF text/OCR EXISTING; DOCX NEW) |
| Content library: search/filter, immutable versions, archive, restore | BUILT (search by skill, status, title, topic; archive/restore via state machine) |
| Where-used before unpublish / rollback | BUILT |
| Only approved exact versions stage/publish; author, approver, time, target recorded | BUILT |
| Blocked/degraded cannot look like PASS; Super Admin exception permanently labelled | BUILT |
| PDF / DOCX / JSON / Tutor Book exports with fidelity check | PENDING-M6 (PDF EXISTING via QuestPDF; DOCX NEW) |
| Duplicate guard, coverage map, bulk actions | PENDING-M6 |

## Security (section 12)

| Requirement | Status |
| --- | --- |
| Permission matrix (Super Admin / Content Editor / Reviewer) | BUILT: `aicc:edit`, `aicc:review`, `system_admin`; policies `AdminAiccEdit`, `AdminAiccReview`, `AdminSystemAdmin`; services re-check |
| Provider keys server-side only | EXISTING (encrypted stores); nothing here returns key material |
| Append-only audit log | BUILT: hash chain, `Verify the chain` button, trigger blocks UPDATE/DELETE |
| Usage ledger and reconciliation | BUILT (per-call entries, grouping by day/model/provider/user/agent/asset/job/kind/reviewer, estimate vs actual separated); call writers PENDING-M2 |
| Pre-run batch estimates, per-job spend caps, alerts | PARTIAL: per-job cap BUILT (tunable default, stops as blocked); batch estimate field BUILT; alerts reuse existing AI budget ladder (PENDING-M2) |
| Prompt-injection fixtures, consent, retention policy, backups tested | PENDING-M3 / OWNER |

## Features F01-F24

| ID | Feature | Status |
| --- | --- | --- |
| F01 | Fact-skeleton-first generation | PENDING-M4 |
| F02 | Blind relevance classification | PENDING-M4 |
| F03 | Instruction interpretation preview | PENDING-M4 |
| F04 | Export fidelity validation | PENDING-M6 |
| F05 | Speaking disclosure trace | PENDING-M5 |
| F06 | Where-used dependency view | BUILT |
| F07 | Readable release notes | BUILT (release notes on every bundle; compare view) |
| F08 | Originality / duplicate guard | PENDING-M6 |
| F09 | Prompt-injection import fixtures | PENDING-M3 |
| F10 | Reviewer canary defects | PENDING-M2 |
| F11 | Shadow assessment evaluation | PENDING-M6 (needs D-02) |
| F12 | Scoring drift monitor | PENDING-M6 (needs D-05) |
| F13 | Post-release escape tracking | PENDING-M2 |
| F14 | Candidate issue reporting | PENDING-M6 (touches learner UI: freeze rules apply; Reading/Listening reports EXISTING) |
| F15 | Disagreement mining | PENDING-M2 |
| F16 | Coverage map | PENDING-M6 |
| F17 | Clinical currency review | PENDING-M6 |
| F18 | Scenario persona variants | PENDING-M5 |
| F19 | Explainable model answers for learners | PENDING-M4 (candidate wording rules apply) |
| F20 | Mock assembler with exposure control | PENDING-M6 |
| F21 | Anonymised transcript replay | PENDING-M5 (consent, OWNER) |
| F22 | Second human approver policy | BUILT (asset flag; two different Super Admins; version cannot stage with fewer) |
| F23 | Tutor Book builder | PENDING-M6 |
| F24 | Human sampling policy | PENDING-M2 |

## Acceptance tests (section 15)

A test is **PENDING** until you or a witnessed screen share run it. This build records no test as passed.

| Group | Tests | Where it can first be shown |
| --- | --- | --- |
| Governance | AT-G2 (promote/rollback pointer, audit), AT-G4 (editor cannot reach secrets/promotion), AT-G6 (audit contents, cannot edit/delete) | After M1 ships: Agents tab, Audit tab, role assignment |
| Governance | AT-G1, AT-G3, AT-G5, AT-G7, AT-G8 | M2 + D-02 |
| Writing | AT-W1..AT-W10 | M4 (D-01, D-05) |
| Speaking | AT-S1..AT-S8 | M5 (D-04) |
| Reading/Listening | AT-R0, AT-L0 (foundations) | M3 |
| Reading/Listening | AT-R1..R3, AT-L1..L4 | PENDING-SOURCE |
| Product-wide | AT-X1..AT-X14 | M2..M6 (AT-X8 restore test: OPS) |

## Final sign-off (section 17)

SIGN-01 discovery precedes production changes: done as report; your approval of it is OWNER. SIGN-02 no auto-publish path: BUILT (nothing publishes without an
exact-version human approval). SIGN-03 no critical/high unresolved defect gets a clean approval: BUILT. SIGN-04 reviewer isolation enforced and
demonstrated: BUILT in code (the on-demand self-check proves the stripping and prompt rules); a live demonstration with your provider keys is OWNER. SIGN-05 pinned runtimes and one-action rollback: PARTIAL (pointer rollback BUILT; runtime adoption D-02). SIGN-06 house style
separate from official criteria: PARTIAL (the language reviewer tags house-style findings and may not rate them above medium; rulebook class labels PENDING-M2b). SIGN-07..08 Speaking: PENDING-M5. SIGN-09 Reading/Listening factories NOT built: stated everywhere.
SIGN-10 every call in the ledger: BUILT for reviewer calls (one entry per physical call, success or failure, linked to the gateway usage row); generation and audio writers arrive with their factories. SIGN-11 paper OCR provenance: EXISTING filter, factory use PENDING-M4. SIGN-12 compatibility:
all additive (no endpoint or table of the learner apps changed). SIGN-13 versions visible on every job: BUILT (job shows its bundle). SIGN-14 handover:
PENDING-M6. SIGN-15 planned factories remain planned: BUILT.

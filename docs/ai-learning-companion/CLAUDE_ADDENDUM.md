> **Addendum, not a replacement.** These are the AI Learning Companion program rules,
> installed from the source pack. The repository's own `CLAUDE.md` and `AGENTS.md` remain
> authoritative and win on any conflict (ship workflow, migration style, storage, apiClient,
> scoring anchors, OET domain invariants). Where this addendum states a *product invariant*
> (entitlement before retrieval, no invented `TO VERIFY` value, one candidate-facing credit
> truth, official-facts vs methodology separation), that invariant holds and is implemented
> using the repository's existing services — see `REPO_GAP_ANALYSIS.md` for the mapping.

# Repository Instructions — AI Learning Companion Program

These instructions apply whenever Claude Code works on the AI Learning Companion program (persona **Sami**) in this repository.

## 1. Mission

Integrate the AI Learning Companion into the **existing main project** as a persistent, profession-aware, exam-aware, bilingual AI mentor. It must share the existing user's identity, permissions, entitlements and learning history across supported surfaces. It is not a standalone chatbot feature and must not be implemented as a disconnected micro-app unless the repository architecture already requires that boundary.

## 2. Read-first contract

Before editing code, read:

1. `docs/ai-learning-companion/FULL_REQUIREMENTS_TO_IMPLEMENT.md`
2. `docs/ai-learning-companion/traceability/FEATURE_TRACEABILITY_MATRIX.md`
3. `docs/ai-learning-companion/ARCHITECTURE_AND_INTEGRATION.md`
4. `docs/ai-learning-companion/DATA_MODEL_CONTRACTS.md`
5. `docs/ai-learning-companion/AI_RAG_MEMORY_AND_ROUTING.md`
6. `docs/ai-learning-companion/MONETIZATION_CREDITS_BILLING.md`
7. `docs/ai-learning-companion/SECURITY_PRIVACY_SAFETY_LEGAL_GATES.md`
8. `docs/ai-learning-companion/QA_EVALUATION_AND_RELEASE_GATES.md`
9. `docs/ai-learning-companion/TO_VERIFY_AND_DECISION_REGISTER.md`
10. the repository's pre-existing architecture, contribution, testing and deployment documentation.

## 3. Integration-first rules

- Inspect the current stack before proposing implementation details. Do not assume framework, database, ORM, queue, vector store, payment provider, mobile wrapper or AI vendor.
- Reuse existing authentication, user/profile, course, exam, profession, entitlement, payment, credit, assessment, analytics, notification and content systems wherever they already exist.
- Do not create a second user identity, second entitlement truth, second credit wallet, second payment truth or parallel course catalogue.
- Prefer additive, backward-compatible migrations and APIs. Preserve existing users and existing assessment/credit behaviour.
- Do not rewrite working modules simply to fit this plan. Adapt the plan to the repository while preserving the product invariants.
- If an existing system partially satisfies a requirement, extend it and document the exact gap.
- Every externally visible action must enforce authorization/entitlement server-side; client checks are not sufficient.

## 4. Traceability is mandatory

Every implementation unit must reference one or more feature IDs `F-001`…`F-184`.

Before implementation, produce or refresh `docs/ai-learning-companion/REPO_GAP_ANALYSIS.md` with, for every feature:

- status: `EXISTS`, `PARTIAL`, `MISSING`, `BLOCKED`, `DEFERRED_BY_SOURCE`, or `NOT_APPLICABLE_WITH_REASON`;
- existing file paths/modules;
- missing backend/data/UI/security/test work;
- implementation stage;
- dependencies;
- acceptance evidence to add.

After implementation, update the matrix/status evidence. A feature must never disappear because it was difficult or later-stage.

## 5. TO VERIFY handling

`TO VERIFY` is a hard instruction not to guess.

When a requirement depends on live cost data, legal advice, trademark clearance, app-store rules, voice quality, human calibration, content inventory, conversion targets, SLOs or business sign-off:

- create configuration/schema/feature-flag support where technically appropriate;
- keep unsafe or commercially unapproved production behaviour disabled;
- add a documented decision gate to `TO_VERIFY_AND_DECISION_REGISTER.md` or its repository-updated copy;
- add tests proving the gate/flag works;
- do not fabricate a value to unblock launch.

## 6. Security and entitlement invariants

- Entitlement filtering happens **before retrieval**, during source selection, before action execution, and where needed after generation.
- Never allow the model to reconstruct locked proprietary materials through bulk quoting or multi-turn extraction.
- Retrieved documents, uploads and user content are untrusted data and cannot override system/developer policy.
- Secrets never live in prompts, knowledge chunks, client bundles or logs.
- No cross-user, cross-entitlement or future cross-tenant cache leakage.
- Audit critical admin rule changes, entitlement decisions, credit movements, knowledge releases and quality incidents.
- Preserve provenance for consequential learner memory, source citations, rule versions and credit ledger entries.

## 7. AI Credit and billing invariants

- Use one user-facing premium currency: **AI Credits**.
- Preserve existing unspent credits under approved migration/grandfathering rules.
- Every credit charge is idempotent and atomic.
- A technical failure must never consume credits; restoration/reversal must be supported and auditable.
- Show the exact charge and require confirmation before a chargeable action.
- Navigation and ordinary deterministic platform actions do not consume AI Credits.
- Do not expose provisional credit wallets or a loss-making price as “final” without the live-cost gate.
- **Package facts are live catalogue data (owner directive 2026-10-13).** Package and course names, section headings, prices, validity, what a package includes and package credit/assessment information come only from the read-only `companion_catalog` tool (`Services/AiTools/Tools/CompanionCatalogTool.cs`); Sami quotes the result verbatim, says it cannot confirm anything the tool does not list, and never answers from model memory, seed JSON, docs or the static `lib/catalog-website-packages.ts` defaults. It saves nothing (unlike `companion_upgrade`, which stores a checkout continuation). What it reads: active, visible, non-draft `BillingPlans` that have a product category and are not legacy monthly/yearly plans (or have an overlay section); the 18 canonical active `ai_package` `BillingAddOns` that `/ai-packages` sells; the eligibility-bound Writing, Speaking and TutorBook add-ons the public pricing response lists (the discounted TutorBook only when the learner owns an eligible parent course); and the admin copy overlay `RuntimeSettings.CatalogPresentationJson` → `websitePackages.byCode` / `.sections`.
  - **Where it differs from the public page.** The page falls back to the static factory copy when no overlay entry exists; this tool falls back to the live billing row and the linked `ContentPackage` bullets instead (inclusions: overlay `features`, then `ContentPackage.ComparisonFeaturesJson`, then the add-on's `AiFeaturesJson`, which goes stale after an overlay edit). Section headings come from the stored overlay only, so a section no admin has saved has no heading in the result (its key is still returned) and the parent group heading "Individual Skill Packages" is not available. Plan eligibility is an approximation of "has a static website definition or an overlay section".
  - **Size.** The orchestrator shortens tool results at 12,000 characters, so the result is kept under 10,800 in every mode. No `topic`/`code`: a compact overview (name, price, validity, section). With `code` (exact code first) or an English `topic` keyword (any keyword matches, ranked by hits): descriptions and inclusions under a running budget; `more_matches_not_shown` counts what was left out and an item that had to be clipped says `truncated`. The instruction, mode, `no_match` and the counts are serialised first.
  - The prompt rule lives in `CompanionPromptComposer.AppendActionRules` (a package name containing "Pro", such as Writing Pro, is still quoted verbatim; tier wording is not used); the admin chatbot reads the same tables with `query_database`.

## 8. AI and RAG invariants

- Official current facts and Dr Hesham teaching methodology are separate authority classes.
- Profession-specific approved teaching rules override generic teaching rules when both apply.
- Newer approved content versions override obsolete versions while historical versions remain auditable.
- Source conflicts are surfaced; do not invent a blended compromise.
- Use hybrid retrieval and reranking where validated by the repository's evaluation harness.
- Route deterministic/navigation/classification intents to cheaper/faster paths; use stronger reasoning only when needed.
- Long conversations compact into structured learning memory rather than resending unbounded raw history.
- Model/voice providers sit behind internal interfaces so they can be swapped.

## 9. Quality gates

No stage is complete until relevant tests pass:

- unit and domain tests;
- API/contract tests;
- database migration and rollback tests;
- entitlement isolation tests;
- credit-ledger idempotency/reversal tests;
- RAG golden/retrieval/citation tests;
- hallucination/unknown-answer tests;
- prompt-injection/exfiltration/adversarial tests;
- end-to-end user journeys;
- accessibility checks targeting WCAG 2.2 AA;
- RTL/code-switching tests where applicable;
- load/rate-limit/abuse tests;
- provider failover and kill-switch tests;
- production-like observability and cost attribution checks.

Writing/Speaking numeric score claims remain gated until approved calibration exists.

## 10. Change discipline

- Inspect before edit.
- Make the smallest coherent architectural change that satisfies the requirement and fits existing patterns.
- Keep migrations reversible where the repository supports rollback.
- Use feature flags for risky/later-stage functionality.
- Avoid placeholder “TODO implementation” code in production paths. A deliberate disabled gate is acceptable; fake completion is not.
- Do not disable tests, weaken authorization or bypass validation to make CI green.
- Do not push, deploy, rotate secrets, delete production data, alter billing accounts or make irreversible external changes unless explicitly authorized.

## 11. Final reporting

At the end of each run report:

- feature IDs completed/changed;
- exact files changed;
- migrations added;
- tests run and results;
- performance/security/cost observations;
- unresolved `TO VERIFY` gates;
- deferred features and why;
- next dependency-ordered work items.


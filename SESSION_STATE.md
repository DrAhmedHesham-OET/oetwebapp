# SESSION STATE

Session: ultimate-oet-course
Goal: The Ultimate OET Course (four profession plans, GBP 220, 12 calendar months, unlimited L/R/W/S by plan) is implemented end to end and seeded hidden, with go-live and UAT documented for the owner.
Mode: verify
Updated: 2026-10-15T15:45:00Z
Branch: main
HEAD: 0937914de

<!--
The current run's working memory. This is layer 2 of three:
  1. AGENTS.md / .github/instructions/**  permanent rules
  2. SESSION_STATE.md + TASKS.json         this run        <- you are here
  3. VERIFICATION.md / git / Actions runs  objective truth

Rules
- Header keys are required, and `Mode` must be plan | execute | verify | blocked | done.
- The seven H2 sections below are required and the order is load-bearing
  (`pnpm run ax:check` enforces it).
- Never tick a gate without evidence. A `PASS` row needs a run id, a workflow
  file, or `local:<command>`. Record real runs with `pnpm run ax:record`.
- Keep it short. It is working memory, not a history file.
- Two sessions writing this at once? Take the newer `Updated:` block wholesale -
  do not hand-merge. The durable, merge-safe ledger is PROGRESS.md.
-->

## Objective

The owner's developer brief "Ultimate OET Course Premium Package" (15 Oct 2026) asked for one flagship package in four
profession SKUs: GBP 220 once, 12 months, computer-based exams only, unlimited Listening/Reading/Writing/Speaking on the
website, 3 personal Writing reviews, 1 private Speaking session, Super Chatbot, TutorBook, study plans and priority
support, placed first in each profession's list, with exact copy. The brief forbids publishing it live before UAT.

## Acceptance criteria

- [x] AC-1 Four plans exist hidden (`ultimate-*`, GBP 220, 12 months) with the entitlement counters and Recalls module.
- [x] AC-2 Unlimited L/R/W/S is decided from the live subscription's plan code: no debit, no gifted credits, no quota.
- [x] AC-3 Expiry is 12 calendar months for the Ultimate family only; every other package keeps the 180-day ceiling.
- [x] AC-4 The premium card (exact copy) is first in every profession list on /subscriptions, /catalog, drawer and detail page.
- [x] AC-5 Per-candidate API vs subscription-funded cost is shown in admin AI analytics.
- [x] AC-6 Go-live and UAT steps are written for the owner (`docs/ULTIMATE-OET-COURSE.md`).
- [ ] AC-7 The code commit's `Build images` and `Deploy production` are green (run ids in VERIFICATION.md).

## Decisions (do not revisit)

- D-1 Seeded hidden (`IsVisible = false`): the brief's launch requirement forbids selling before UAT. One switch per plan.
- D-2 12 months is the single exception to the 31 Aug 2026 six-month ceiling, keyed on the plan code, not price or label.
- D-3 Unlimited is a plan property read from the subscription row (no hidden add-on item, no lot to repair, revokes with the subscription).
- D-4 No chatbot tier: owner directive 12 Oct 2026 (entitlement is the package). The card carries the brief's chatbot line; the generic Sami block is not appended.
- D-5 Priority = the existing Writing priority lane (verified ownership, ordering only, release hold untouched).
- D-6 Codes use the `ultimate-` prefix and category `full_course`, so every Full Course gate (content scope, Sami, TutorBook) applies unchanged.

## Touched files

| Path | Change |
| --- | --- |
| backend/src/OetLearner.Api/Services/Entitlements/UltimateCoursePolicy.cs | new |
| backend/src/OetLearner.Api/Services/Billing/SubscriptionBundleInitializer.cs | edit: 12-month exception |
| backend/src/OetLearner.Api/Services/Billing/AiPackageCreditService*.cs (4 files) | edit: unlimited by plan |
| backend/src/OetLearner.Api/Services/Writing/WritingGradePriority.cs | edit: priority lane owner |
| backend/src/OetLearner.Api/Services/Billing/AiUsageAnalyticsService.cs, app/admin/ai-analytics/page.tsx, lib/api/ai-analytics.ts | edit: cost split |
| backend/src/OetLearner.Api/Data/Migrations/20270202090000_SeedUltimateOetCourse.cs | new |
| backend/src/OetLearner.Api/Data/Seeds/oet-2026-catalog.json | edit: four plans |
| lib/catalog-website-packages.ts, components/domain/catalog/*, marketplace detail page | new card and wiring |
| docs/*, AGENTS.md | catalogue, billing, go-live and UAT |
| SESSION_STATE.md, TASKS.json, PROGRESS.md | ledger |

## Verification gates

| Gate | Command / workflow | Evidence | Result |
| --- | --- | --- | --- |
| ship-gate | pnpm run ship:gate | local:ship:gate | PASS |
| deploy | production-deploy.yml | NOT RUN | NOT RUN |

The code (`0937914de`) was committed and pushed by another session; its `Build images` run `38760484966` was in progress
when this was written. Fill the gate with the real run ids via `pnpm run ax:record` once the deploy is green.

## Blockers

- None.

## Next action

1. Wait for `Deploy production` of `0937914de` (or its descendant) to finish, `pnpm run ax:record`, then set Mode to done.
2. Owner: run the UAT checklist in `docs/ULTIMATE-OET-COURSE.md`, then switch each `ultimate-*` plan visible + Active in Admin > Billing > Pricing.

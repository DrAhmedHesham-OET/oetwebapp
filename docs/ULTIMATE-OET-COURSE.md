# Ultimate OET Course

Source: owner developer brief "Ultimate OET Course Premium Package" (15 Oct 2026, 7 pages). This file maps every
requirement of the brief to the code, lists what is deliberately not automatic, and gives the owner the go-live and UAT
checklist the brief demands. The commercial source of truth stays `docs/OET_2026_MASTER_CATALOGUE_AI_CREDITS_ACCESS.md`
(Products 51-54); the billing mechanics are in `docs/BILLING.md` section 11.

## What it is

One flagship package, five profession plans (Pharmacy added by Appendix A, 15 Oct 2026), GBP 220 paid once, 12 calendar months, computer-based exams only.

| Plan code | Name | Profession value |
| --- | --- | --- |
| `ultimate-medicine` | Ultimate OET Course - Medicine | `medicine` |
| `ultimate-nursing` | Ultimate OET Course - Nursing | `nursing` |
| `ultimate-physiotherapy` | Ultimate OET Course - Physiotherapy | `physiotherapy` |
| `ultimate-allied-health` | Ultimate OET Course - Modified Allied Health Profession | `other-allied-health` |
| `ultimate-pharmacy` | Ultimate OET Course - Pharmacy (Appendix A) | `pharmacy` |

## Requirement to code

| Brief | Implementation |
| --- | --- |
| Pages 2-5 card, exact copy | `lib/catalog-website-packages.ts` (packages 51-54) + `components/domain/catalog/ultimate-package.tsx` (gold border, crown stamp, bold unlimited lines, left-aligned ticks, Add to cart, details accordion). Used by `/subscriptions`, `/catalog`, the detail drawer and `/marketplace/packages/[slug]`. |
| Placement: Package #1 at the top of each profession's list | The static list sorts Ultimate first; it lives in the `full-recorded` section, so the discipline filter shows that profession's Ultimate first. |
| "Computer-Based Exams Only" beside the name AND at the start of the description | Disclaimer chip under the title; the description string starts with the sentence and the card bolds it. |
| Unlimited Listening / Reading / Writing / Speaking, no credit deductions, no concealed quota | `UltimateCoursePolicy` + `AiPackageCreditService.HasActiveUltimateAsync` (debit, check, allowance, snapshot, dashboard card). `BundledAiCredits = 0`. |
| 3 personal Writing reviews, separate counter | `BundledWritingAssessments = 3` -> `Subscription.WritingAssessmentsRemaining` (independent of digital Writing). |
| 1 private Speaking session, booked / completed / remaining | `BundledSpeakingSessions = 1` -> `Subscription.SpeakingSessionsRemaining` (existing booking flow). |
| Super chatbot, full tier | Sami by package (`full_course`). The platform has no chatbot tiers by owner directive (12 Oct 2026), so "tier differentiation" is the package itself. |
| 2026 TutorBook of Recalls, profession-appropriate | `BundledTutorBook = true`, `RecallUpdatesEnabled`, Recalls module (`PlanModulePolicy` accepts the `ultimate-` family). |
| Personalised study plans + priority support | `StudyPlan` module; Writing grading uses the priority lane (`WritingGradePriority`). Human Q&A response times are operational and are NOT promised in the copy. |
| GBP 220 once, 12 calendar months from purchase, real expiry shown | `SubscriptionBundleInitializer` (the only exception to the 180-day ceiling, by plan code). Admin subscription views already show `ExpiresAt`. |
| Profession security | `ProductCategory = full_course` + `Profession` -> `PackageScopePolicy` / `CourseFamilyPolicy`, the same isolation every Full Course uses. |
| Platform parity | One web app: the Capacitor (Android, iOS) and Tauri (Windows, macOS) shells load it, so pricing, names and copy are the same everywhere. |
| UAT + telemetry, per-candidate usage and cost | Existing `AiUsageRecord` + `/admin/ai-analytics`: top users now show API cost and subscription-funded cost separately. |
| Not in the offer: Until You Pass, extra 3-month retake extension, unlimited human corrections or sessions | In the details accordion; `ExtensionAllowed = false` so no extension add-on is offered on these plans. |

## Appendix A (Pharmacy + profession-matched access)

- `ultimate-pharmacy` has its own approved copy and is inserted **visible** by migration `20270203090000_SeedUltimatePharmacy` (the family is already activated). The four existing plans were not changed.
- Profession -> course: Medicine -> Full Medicine, Nursing -> Full Nursing, Pharmacy -> Full Pharmacy, via `full_course` + profession in `PackageScopePolicy`. Physiotherapy and Modified Allied Health resolve to the shared FullMedicine video scope exactly like the existing Full Physiotherapy / Full Allied Health plans (no dedicated scope exists); separate scopes would be new content infrastructure.
- Test all five professions with separate accounts (UAT list below): correct course, content and scoring, no cross-access.

## Deliberate decisions (owner can reverse any of them)

1. **Seeded hidden.** The brief says not to publish the card until the Super Chatbot and priority handling are functional
   and a full candidate UAT pass is done. The four plans are inserted with `IsVisible = false`; quotes for them are
   refused. Going live is one switch per plan.
2. **12 months overrides the 31 Aug 2026 six-month rule for this package only.** Enforced by plan code, never by price or label.
3. **No Sami block appended to the card.** The brief's chatbot line is the benefit statement; the generic five-line Sami block
   is not added (the code prefix `ultimate-` is deliberately not `full-`).
4. **Priority = the Writing priority lane.** It is the only machine-enforced priority in the product. It orders work that is
   already due and never shortens the 15-minute minimum release hold.
5. **Normal plan checkout (verification flow).** Payment parks at Pending Verification until an admin approves, exactly like
   Products 1-29; the 12 months are anchored on the purchase instant. Say so if the owner wants instant activation.
6. **Add-ons stay available** (extra Writing letter assessments and Speaking sessions are paid human services);
   the TutorBook add-on is hidden because the package already includes it.

## Go-live (owner, in order)

1. UAT with a test learner per profession (below).
2. Admin > Billing > Pricing: open each `ultimate-*` plan, set it visible and Active, save. Nothing else is needed.
3. Confirm `/subscriptions` shows the four cards first, `Add to cart` works, and the checkout summary reads GBP 220.

## UAT checklist (brief acceptance 01-08)

- [ ] Four cards appear first for All disciplines; with a profession chip, that profession's card is first and the rest stay underneath.
- [ ] Card: gold border, crown stamp, white rounded card, purple Add to cart, green ticks on the left; the long Allied Health title wraps at 320, 360, 390 and 430 px with no horizontal scroll.
- [ ] "Computer-Based Exams Only" shows under the name and starts the description.
- [ ] The three unlimited lines are bold at every width.
- [ ] Buy once (GBP 220); after approval the subscription expires 12 calendar months after purchase in account and admin views.
- [ ] Open 3+ Listening and Reading papers, submit 3+ Writing letters and run 3+ live Speaking cards: no credit balance moves; ledger shows no deductions.
- [ ] The three personal Writing reviews and the one private Speaking session decrement only their own counters; a 4th review / 2nd session is refused.
- [ ] Only the purchased profession's content, role-plays and grading routes unlock (check all four).
- [ ] Sami answers and the TutorBook of Recalls are available; study plans work.
- [ ] A suspended or expired Ultimate stops being unlimited immediately.
- [ ] Admin > AI analytics shows the candidate's usage with API and subscription-funded cost in separate columns.

## Not automatic / open

- Human Q&A priority and response times are an operating process; the product only guarantees the Writing priority lane.
- The marketplace "Content Packages" list shows ContentPackages rows; the four plans have none (like the Physiotherapy and
  Allied Health full courses seeded the same way). They are listed on `/subscriptions` and `/catalog` and have a detail page.
- Nothing was run: no compile, test or browser check happened locally (repo rules). Verification is the `Build images`
  compile and the owner's manual UAT.

## Access and profession mapping (owner review, 16 Oct 2026)

Each Ultimate is a `full_course` plan with its own `Profession`. Course content comes from the matching Full Course.

| Ultimate plan | Plan profession | Includes Full Course | Video scope | Writing / Speaking / Sami profession |
| --- | --- | --- | --- | --- |
| `ultimate-medicine` | `medicine` | `full-condensed-medicine`, `-tbook` | FULL_MEDICINE | the candidate's own (`ActiveProfessionId`) |
| `ultimate-nursing` | `nursing` | `full-nursing`, `-assessment`, `-premium` | FULL_NURSING | the candidate's own |
| `ultimate-pharmacy` | `pharmacy` | `full-pharmacy` | FULL_PHARMACY | the candidate's own |
| `ultimate-physiotherapy` | `physiotherapy` | `full-physiotherapy` | FULL_MEDICINE (agreed shared library) | the candidate's own |
| `ultimate-allied-health` | `other-allied-health` | `full-allied-health` | FULL_MEDICINE (agreed shared library) | the candidate's own |

How "complete access to the Full Course" is enforced (`UltimateCoursePolicy.IncludedFullCourseCodes`, one list):

- Package content rules (programs, modules, lessons, strategy guides): an Ultimate subscription also resolves the
  included Full Course plan(s) (`ContentHierarchyService.WithIncludedFullCoursePlanIdsAsync`, used by
  `ContentAccessService` and `StrategyGuideService`).
- Materials library folders restricted to a Full Course plan are visible to its Ultimate (`MaterialAccessService`).
- Per-plan video and folder overrides are copied from the Full Course onto the Ultimate by migration
  `20270205090000_AlignUltimateContentOverridesWithFullCourse` (only where the Ultimate has none).
- Video scope, Sami, TutorBook and Recalls already follow the plan category / code (`PackageScopePolicy`,
  `CompanionPackagePolicy`, `PlanModulePolicy`).

Profession-specific behaviour (no silent Medicine):

- Private Speaking has separate **Physiotherapy** and **Modified Allied Health** tracks; the learner form pre-selects the
  candidate's own profession, the tutor sees the track on every session, and the live-tutor exam draws that
  profession's cards (`PrivateSpeakingService.ProfessionIdForTrack`). A blank or "Other" track uses the candidate's own
  registered profession and refuses when there is none.
- Sami with no valid profession on the account asks the candidate to confirm it (`CompanionTurnContext.ProfessionConfirmed`),
  and profession-restricted destinations answer `profession_required`, never Medicine.
- The Writing coach no longer falls back to Medicine rules: no profession, no coaching.
- Writing grading already fails closed on an unresolvable profession.

Known content gaps (owner decision, nothing was copied from Medicine):

- **Modified Allied Health Writing rulebook** (owner order 2026-10-16): the 346 profession-neutral shared families
  (`OW` 35, `DH-W` 50, `G-W` 140, `OWN-W` 38, `OA`..`OA6` 83, byte-identical in the Medicine, Nursing and Physiotherapy
  books) were ported by id; the older `OWN-W` copies were replaced by the canonical form, the 172 legacy `R01`-`R16`
  rules were kept at that time, and the tables now match the other books. After the R01-R16 reconciliation and classification (see `docs/ULTIMATE-ALLIED-RULEBOOK-RECONCILIATION.md`) the book is 429 rules: 346 shared, R11.5 and 82 legacy prose rules kept as guidance.
  database version of this book must be re-imported from the file to pick this up.
- Run **Admin > Ultimate readiness** (`/admin/ultimate-readiness`) for the live PASS / WARN / FAIL per profession: plan,
  Full Course link, video scope and counts, papers, Writing task bank and approved grading pack, role-play cards,
  rulebook coverage, TutorBook and Sami. It is read-only and never runs on a schedule or in CI.

## Full Basic English Course - free gift (owner order, 21 Oct 2026)

Every Ultimate plan (all five professions) includes the existing Basic English Course as a free gift: all its video
lessons, programs and learning materials, for every candidate whatever their English level or placement result, for the
full 12 months, with no extra payment, approval or request.

| Requirement | Implementation |
| --- | --- |
| Card feature, one tick, bold title + small gold badge, text underneath | `lib/catalog-website-packages.ts` (`ULTIMATE_FEATURES`, second line, after "Complete A–Z OET Course"); `components/domain/catalog/ultimate-package.tsx` (`UltimateFeatureList` splits "Title — FREE GIFT" into the bold title and `UltimateGiftBadge`). `withUltimateBasicEnglishGift` keeps the line on a card even when an older admin overlay replaced the list, like the Sami line. |
| `BundledBasicEnglish = true` on all five | Migration `20270214090000_UltimateBasicEnglishGift`: plan rows + a new active version per plan + the `BasicEnglish` module (explicit lists only). |
| Automatic activation on purchase | `SubscriptionBundleInitializer.ResolveBasicEnglish`: `BasicEnglishUnlocked = bundled flag OR Ultimate plan code`, so even a pending purchase pinned to an older version gets it. |
| Existing active subscribers | Same migration backfills `Subscription.BasicEnglishUnlocked` (audited per subscription); `EffectiveEntitlementResolver` also grants the flag and the `BasicEnglish` module by plan code, so access exists at deploy time, not only after the backfill. |
| Videos, materials, programs | Video Library and Materials already gate Basic English on the flag/module (`MaterialAccessService.ResolveBasicEnglishVideoScope`). `UltimateCoursePolicy.IncludedPlanCodes` adds the `basic-english` plan to the program/lesson rules (`ContentHierarchyService.WithIncludedFullCoursePlanIdsAsync`), Materials audiences and strategy guides. Expiry, suspension and freeze strip it with the rest of the plan. |
| Sami | `CompanionCatalogTool` reports `bundled_basic_english`, `free_gift` / `free_gift_detail` and adds the gift line to an Ultimate plan's inclusions. |
| Unchanged | Price (GBP 220), 12 months, unlimited L/R/W/S, the 3 personal Writing reviews, 1 private Speaking session, TutorBook, chatbot and priority support. |

Verify in production: `/admin/ultimate-readiness` now has a "Full Basic English Course free gift" row per profession
(plan bundles it, `basic-english` plan found, published Basic English videos, live subscriptions and stored flags).
A per-learner admin DISABLE of the `BasicEnglish` module still wins (the escape hatch for a single account).

## Modified Allied Health is an umbrella (owner clarification, 16 Oct 2026)

`ultimate-allied-health` and `full-allied-health` are the commercial package for every profession other than Medicine,
Nursing, Pharmacy and Physiotherapy (Dentistry, Dietetics, Occupational Therapy, Optometry, Podiatry, Radiography,
Speech Pathology, Veterinary Science). The learner keeps their ACTUAL profession on the account:

- **Purchase and admin grant** accept the umbrella plan for any allied profession (`AlliedUmbrellaPolicy.LearnerMatchesPlan`:
  checkout, quote and admin grant). Medicine, Nursing, Pharmacy and Physiotherapy plans stay exact-match.
- **Writing, Speaking, Materials, Sami and the tutor** route by the account's profession (`ActiveProfessionId`), never by the
  package and never to Medicine. Private Speaking has one track per allied profession.
- **Readiness** (`/admin/ultimate-readiness`) no longer expects a generic allied bank: it reports one inventory row per allied
  profession (Writing tasks, approved grading pack and rule source, Speaking cards, Materials) found under that profession's own
  key, and flags accounts that hold only the umbrella profession.

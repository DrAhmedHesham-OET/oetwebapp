# Exam format by profession: Paper-Based only for Medicine and Nursing (owner change request, 5 Dec 2026, revised)

Source: "PRODUCT CHANGE REQUEST / FOR FAISAL", *Exam Format and Package Availability by Profession* (revised). This is the
completion report the request asks for. Status: **shipped to production in commit `c405434a1` (Build images green, `Deploy production`
green, `/api/health`, `/health/ready` and `/health/live` all 200, serving slot carries this SHA); the website commit `89ba7df` is on
`origin/main` of the website repo but its VPS deploy is still the owner's manual step; behaviour NOT tested yet (owner QA)**. Read section 1 first.

## 0. The rule

Only **Medicine** and **Nursing** keep both Computer-Based and Paper-Based. **Every other profession** (Pharmacy, Dentistry,
Modified Allied Health, Physiotherapy and any profession added later) is **Computer-Based only**.

It is an **allowlist**, not a deny-list: a profession that is not named, a blank profession and an unknown profession all
fail closed to Computer-Based. Course categories are `medicine`, `nursing`, `pharmacy`, `physiotherapy`, `other-allied-health`
(`CourseCategoryResolver` / `lib/billing/course-category.ts`); dentistry and any other free-text profession resolve to
`other-allied-health`.

The same table is kept equal in five places. Change them together:

| # | Place | Symbol |
| --- | --- | --- |
| 1 | Backend | `Services/Entitlements/ExamFormatPolicy.cs` (`PaperEligibleCategories`, `IsPaperEligible`, `FormatsFor`, `IsNewPaperBlocked`, `PaperNotAvailable`) |
| 2 | Web app (also drives the Windows, macOS, Android and iOS shells) | `lib/billing/exam-format.ts` (`PAPER_ELIGIBLE_CATEGORIES`, `isPaperEligibleProfession`, `examFormatsForProfession`, `offeredExamFormat`) |
| 3 | Ads landing page `go.*` payload | `professions[].formats` from `AdsLandingService` |
| 4 | Live catalogue `GET /v1/catalog/bundles` | top-level `professions:[{id,label,formats}]` and per-item `formats` from `CourseBundleCatalogService` |
| 5 | Public website | `Website/site/src/data/bundles.json` (`professions[].formats`) + `assets/js/oet-bundles.js` (`offersPaper`) |

A rejected Paper request returns the validation code `paper_not_available_for_profession`.

## 1. What was and was not verified (read this before accepting)

| Surface | Built | Verified |
| --- | --- | --- |
| Website `www.oetwithdrhesham.co.uk` | Yes | **Yes, locally**: `verify.mjs` green (188 pages), `postbuild.mjs --check-root` green, 30 of 30 headless-Chrome checks, 7 screenshots. Evidence: `Website/docs/qa/2026-12-06-exam-format/`. **Not deployed.** |
| Backend (purchase validation, catalogue, ads, goals) | Yes | **Compiles** (`build-api` / `dotnet publish` green in Build images run 47564730903 for `c405434a1`) and deployed. Behaviour **not tested - owner QA.** |
| Web app `app.*` | Yes | **Compiles** (typecheck + lint and `build-web` / `next build` green, same run) and deployed. Behaviour **not tested - owner QA.** |
| Ads Landing Page `go.*` (package selection, pricing, payment) | Yes (web app code + backend) | Compiles and deployed with the two rows above. Behaviour **not tested - owner QA.** |
| Android, iOS, Windows, macOS apps | No separate code (shells) | **Not tested - owner QA.** They load the hosted web app (Capacitor `server.url`, Tauri to `app.*`), so they follow the web app and backend. They were not opened on a device. |

The request says not to mark the work complete until the Ads Landing Page and every other platform are verified. **It is not
complete by that definition.** The Web App's own rules forbid local compute and tests (`AGENTS.md`, "NO AUTOMATED QA
ANYWHERE"), so the only verification there is the `Build images` compile on ship (green) and the owner's QA. Nothing in the
web app, backend, ads page or native shells has been run or screenshotted by me. The live API contract was exercised only
through stubs on the website.

## 2. Backend rules (all gate NEW choices and NEW purchases only)

| Rule | File | Behaviour |
| --- | --- | --- |
| Shared allowlist | `Services/Entitlements/ExamFormatPolicy.cs` (new) | Single C# source of truth. `IsNewPaperBlocked(mode, signals)` refuses Paper when any present profession signal is ineligible, and when there is no signal at all. |
| Saving a goal | `LearnerService.Profile.cs` `PatchGoalsAsync` | A NEW switch to Paper (the stored mode is not already Paper) for an ineligible or unknown profession is refused with `paper_not_available_for_profession` BEFORE anything is mutated. Computer, home and unsure are never blocked. A learner already stored as Paper keeps it. |
| Candidate profile | `CandidateProfileService.cs` | Sets the registered profession BEFORE saving the goal, so the goal rule above judges the profession the candidate is choosing now, not the previous one. No separate rule here. |
| Catalogue | `CourseBundleCatalogService.cs` | `professions:[{id,label,formats}]` plus per-item `formats` (`["computer","paper"]` or `["computer"]`). Paper lines are not emitted for ineligible professions. |
| Order fulfilment | `CourseBundleFulfilment.cs` (`IsComputerBasedAsync`) | A NEW non-admin purchase by a profession that is not Medicine or Nursing is always fulfilled Computer-Based (website Listening and Reading granted), whatever the stored goal says. Reads the profession only; writes nothing else. The later top-up `EnsureBundleListeningReadingAsync` still follows the stored goal, untouched. |
| Admin grants | `UserAccessAllocationService.cs` | A NEW package grant for an ineligible learner defaults to Computer-Based; an explicit Paper-Based grant is refused with `paper_not_available_for_profession`. Re-granting a package the learner already holds is an adjustment of an existing subscription and is left as it was. |
| Ads landing payload | `AdsLandingService.cs` | `professions[].formats`; Paper lists are built only for Medicine and Nursing, so the payload carries no Paper course, package, price or purchase option for another profession. Saving an admin ads list with `format=paper` for an ineligible profession is refused (`Paper-based is only available for Medicine and Nursing`). |
| Ads registration | `AdsAccountSetupService.cs` | A registration still in setup never pre-selects Paper for an ineligible profession (display only: nothing stored is rewritten, a completed account is reported as it is). A request that asks for Paper with an ineligible profession is refused up front with `paper_not_available_for_profession`, before anything is saved. |
| Ads checkout | `AdsCheckoutService.cs` | A Paper choice for an ineligible profession (stale offer, old link, hand-edited request) is stored on the quote as Computer-Based, not as an error (see decision 11 in section 5). |
| Sami | `CompanionPromptComposer.cs`, `SamiIntentCatalog.GroupsAddendum.cs` | The assistant never offers Paper to another profession. |

Deliberately untouched (they read, never offer or grant): `PracticeOffersService`, `AdminPaymentAlertComposer`,
`CandidateDirectoryService`, `CheckoutService`, `EnsureBundleListeningReadingAsync`, `CourseBundlePolicy`.

## 3. Changed candidate screens (web app, also seen in the four apps through the shells)

| Screen | File | Change |
| --- | --- | --- |
| Welcome / onboarding | `app/(auth)/welcome/page.tsx` | Format question only for Medicine and Nursing; other professions are set to Computer-Based without asking. |
| Goals | `app/(learner)/goals/page.tsx`, `hooks/use-exam-format.ts` | Selector removed (not disabled) for ineligible professions; switching profession clears a Paper choice. |
| Settings | `components/settings/exam-format-selector.tsx`, `components/domain/settings/contact-details-card.tsx` | Same. In the contact details card Paper is not listed for another profession, and an earlier saved Paper value is shown as "not chosen" (it is only sent again if the candidate picks a format). |
| Packages / pricing | `components/domain/catalog/{bundle-selection.ts,course-bundles-section.tsx,ultimate-package.tsx}`, `lib/types/catalog-bundles.ts` | Paper cards, prices, comparisons, CTAs removed for ineligible professions; stale cached offers re-intersected with the allowlist; changing profession during a new purchase clears Paper and refreshes the Computer catalogue. |
| Ads Landing Page | `components/ads-funnel/{ads-landing-page.tsx,ads-story.tsx,complete-registration-form.tsx}`, `lib/api/ads-funnel.ts` | Package selection, pricing, registration and payment: Computer only for ineligible professions; a stale `format=paper` link is coerced. |
| Allowance summary | `components/domain/billing/allowance-summary.tsx` | The "Switch to Paper-Based" and "Paper-Based" buttons appear only for Medicine and Nursing. A learner whose stored goal is already Paper keeps the way back to Computer-Based. |
| Admin: ads page settings | `app/admin/marketing/ads-landing/page.tsx` | The "Exam" select drops Paper for a profession other than Medicine and Nursing; picking such a profession resets a Paper selection to Computer. |
| Admin: access / plan picker | `components/admin/user-access/{admin-plan-picker.tsx,package-list.tsx,quick-grant-modal.tsx}`, `lib/billing/admin-plan-picker.ts` | A Paper grant is not offered for an ineligible learner (server enforces it too). |

Website (separate repo `Website`, commit `89ba7df`): `bundles.json`, `assets/js/oet-bundles.js`, `site/src/lib/bundles.mjs`,
partials for pricing and official information (EN and AR), `postbuild.mjs` (llms.txt), `verify.mjs`, new
`scripts/qa-exam-format.mjs`, regenerated pricing, official-information, five course pages, allied-health page, search
index, llms files, sitemap, lastmod.

## 4. No migration (explicit evidence)

- No script, endpoint, migration or admin action was added that reads or writes existing subscriptions in bulk. There is no
  bulk update. No EF migration was added.
- The policy is called only on the **new-choice / new-purchase** paths listed in section 2. `PatchGoalsAsync` refuses only a
  switch **to** Paper; a stored Paper goal, a stored subscription, a subscription item, an entitlement, an access period,
  a credit lot or any history row is never rewritten, extended, converted or reactivated.
- Expired Paper access stays expired (nothing re-grants it). Existing Paper subscribers keep their access period and
  entitlements unchanged.
- Dr Ahmed Hesham converts a candidate manually, on request, through the existing admin tools. No automatic conversion exists.
- The native apps are shells that load the hosted web app, so they carry no catalogue or rule of their own and cannot diverge.
- Website: static HTML plus a script that decides what a NEW visitor is shown. It touches no subscription.

## 5. Decisions and limits the owner should know

1. A learner can still switch **from** Paper to Computer themselves (the rule only blocks moving to Paper). This is not a
   migration; it is the learner's own choice.
2. An order paid as Paper **before** release but fulfilled **after** it is fulfilled Computer-Based for an ineligible profession (a NEW purchase; nothing already fulfilled is touched).
3. Admin re-grants are not auto-coerced (an admin can still grant Paper to an eligible learner; an ineligible learner is rejected).
4. The Paper Writing handwritten-upload feature is unchanged (it is an exam-mode feature of existing Paper learners).
5. Allowance and credit-balance Listening / Reading tiles stay hidden for a learner whose stored goal is Paper (existing behaviour).
6. The admin Billing manual-subscription form does not show the learner's profession; the server enforces the rule anyway.
7. The admin candidate-database filter keeps the Paper value (history and support need it).
8. Informational website pages (computer vs paper, FAQ "choose paper-based", dentists regulator text, oet-practice
   handwriting, regulator tables) are unchanged on purpose: they describe the exam, not what is sold.
9. The Arabic website wording was written by the agent; the owner should have it reviewed.
10. The Web App was shipped on the owner's go-ahead (`pnpm run ship`, `c405434a1`, live and healthy, repo back to private). The
    website commit is pushed to `origin/main` but not deployed: that is the owner's manual VPS step (`git reset --hard origin/main`).
11. **Deviation from the wording "reject" at ads checkout.** The request says to reject new ineligible Paper purchases through
    checkout, old offers and API requests. A package's plan code and price are the same for both formats; the format only
    decides whether the website Listening and Reading exams are granted. So at ads checkout a stale Paper choice for an
    ineligible profession is stored as Computer-Based instead of failing the payment (a hard error would strand a paying
    visitor, and nobody can end up with Paper entitlements). The goal save, ads registration request, admin grant and admin
    ads-list save DO refuse with `paper_not_available_for_profession`. **Owner decision: keep storing as Computer-Based.** (A hard
    refusal would be one change in `AdsCheckoutService.cs`, the block after `var professionId`.)

## 6. Owner QA checklist (per platform; mark pass / fail with a screenshot or recording)

Each row: use a **new** account, then repeat after changing profession mid-purchase.

| Check | Medicine | Nursing | Pharmacy | Dentistry | Modified Allied Health | Physiotherapy |
| --- | --- | --- | --- | --- | --- | --- |
| Format selector shown | Yes | Yes | No | No | No | No |
| Paper package cards / prices / CTAs | Yes | Yes | None | None | None | None |
| `...&format=paper` link | Paper | Paper | Computer | Computer | Computer | Computer |
| Switch Medicine+Paper to Pharmacy mid-purchase | Paper cleared, Computer catalogue shown | | | | | |
| Direct API Paper purchase / goal save | Allowed | Allowed | `paper_not_available_for_profession` | same | same | same |
| Existing Paper subscriber (any profession) | Unchanged | Unchanged | **Unchanged** | Unchanged | Unchanged | Unchanged |

Platforms: `www.oetwithdrhesham.co.uk` (evidence already in the Website repo), `app.*`, **`go.*` (package selection, pricing,
payment)**, Android, iOS, Windows, macOS. Sign-off is per platform; do not close the request until `go.*` and every app
row is filled.

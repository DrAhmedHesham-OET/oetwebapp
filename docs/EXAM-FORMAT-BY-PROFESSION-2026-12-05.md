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
- Nothing converts an existing candidate by itself. A candidate is moved by an admin (section 7: Change Exam Format) or, for the
  owner's named legacy accounts, by the audited manual-dispatch conversion (section 7.5). No automatic conversion exists.
- The native apps are shells that load the hosted web app, so they carry no catalogue or rule of their own and cannot diverge.
- Website: static HTML plus a script that decides what a NEW visitor is shown. It touches no subscription.

## 5. Decisions and limits the owner should know

1. A learner can still switch **from** Paper to Computer themselves (the rule only blocks moving to Paper). This is not a
   migration; it is the learner's own choice.
2. An order paid as Paper **before** release but fulfilled **after** it is fulfilled Computer-Based for an ineligible profession (a NEW purchase; nothing already fulfilled is touched).
3. Admin re-grants are not auto-coerced (an admin can still grant Paper to an eligible learner; an ineligible learner is rejected). Since 6 Dec 2026 the grant forms also carry an Exam Format field (section 7).
4. The Paper Writing handwritten-upload feature is unchanged (it is an exam-mode feature of existing Paper learners).
5. Allowance and credit-balance Listening / Reading tiles stay hidden for a learner whose stored goal is Paper (existing behaviour).
6. The admin Billing manual-subscription form now shows the learner's profession and current format once a learner ID is typed (section 7); the server enforces the rule either way.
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

## 7. Admin control of exam format (owner change request, 5 Dec 2026; built 6 Dec 2026)

Request: "Admin control of OET exam format" (Dr Ahmed Hesham, for Faisal). The format is the learner's saved exam mode
(`LearnerGoal.TargetExamMode`: `paper`, `computer`, or unset), separate from the exam TYPE (OET, IELTS, PTE =
`ExamTypeCode`). Nothing in this section changes the profession rule of sections 0 to 2.

### 7.1 Where an admin sets it

| Where | What it does |
| --- | --- |
| Admin > Users > Manage access > **Exam Format** card (`exam-format-card.tsx`) | Shows the registered profession, the current format, the live packages and the last change. **Change Exam Format** shows old and new, what it does and does not touch, and needs a confirm. |
| Package booking (Manage access > Packages), **Quick Grant**, **Add User**, and Admin > Billing manual subscription | An **Exam Format** field beside Exam Type (`AdminExamModeSelect`). It shows the profession and current format, is required when the chosen plan grants website Listening/Reading, offers Paper-Based only for Medicine and Nursing, and is applied the moment the booking or grant is saved. Left blank it keeps the current format. |

### 7.2 Server (one write path)

- `ExamFormatChangeService` (`Services/Billing`): `GET /v1/admin/users/{id}/access/exam-format[?target=]` (state and preview, policy
  `AdminUsersRead`) and `POST` (change, policy `AdminBillingSubscriptionWrite`). The grant flow (`UserAccessAllocationService`) calls
  `ApplyForGrantAsync` after the package is saved, only when an Exam Format was actually supplied.
- Both go through `LearnerService.PatchGoalsAsync`, the existing choke point: it creates the goal row under its lock, refuses a NEW Paper
  choice for a profession other than Medicine and Nursing (`paper_not_available_for_profession`) and tops up the website Listening and
  Reading exams of a Computer-Based learner once (`EnsureBundleListeningReadingAsync`, idempotent).
- Medicine and Nursing move Paper-Based <-> Computer-Based in place. Any other profession can only move to Computer-Based; Paper is never
  re-enabled. A change to the format the learner already has is refused (`exam_format_unchanged`); a stale confirmation is refused
  (`exam_format_changed`).
- **Audit:** one `Exam Format Changed` event per real change (operator, time, old and new format, the packages left untouched, optional
  reason), staged before `PatchGoalsAsync` so the goal and its audit commit in the same save.
- **Untouched:** subscriptions, access start and end dates, status, balances, usage history and payment records. Nothing is charged,
  extended or reactivated. The one ledger effect is the additive Listening/Reading top-up a move to Computer-Based earns; a move to
  Paper-Based removes nothing (balances stay, the Paper-Based surfaces apply). If the top-up cannot complete, the format is still saved
  and the result says `listeningReadingTopUpFailed`.

### 7.3 Profession rule everywhere

Unchanged and still an allowlist in five places (section 0). The admin screens read the learner's registered profession from the server
and never list Paper for another profession. Old purchase links and the `go.*` ads page keep resolving to Computer-Based for an
ineligible profession (section 5, item 11).

### 7.4 Acceptance checks (owner QA, not run by an agent: "not tested - owner QA")

1. Book or grant a package with Exam Format Paper-Based for a Medicine or Nursing learner, then Computer-Based: the learner's format
   changes when the grant is saved; reload Admin and the learner view and confirm both.
2. Change Exam Format both ways for Medicine and Nursing after activation: old and new are shown first, nothing is charged, the package
   dates, status, balances, usage and payments are identical before and after.
3. Try Paper-Based for Pharmacy, Physiotherapy, Radiography, Veterinary Science: the option is not offered, and a direct API call is
   refused with `paper_not_available_for_profession`.
4. Admin audit log: one `Exam Format Changed` row per change with operator and time.

### 7.5 Owner-requested conversion of named legacy accounts (restricted appendix)

The request lists nine existing paid Paper-Based accounts (six Pharmacy, one Physiotherapy, one Radiography, one Veterinary Science) to
convert to Computer-Based in place. **The appendix contains learner emails and must not be posted in GitHub, so the list is not in this
repository, this document or any workflow file.** Two ways to do it, the owner's choice:

- **By hand (no list leaves the owner):** Manage access > Exam Format card > Change Exam Format, one account at a time, after checking
  the registered email, profession, paid status and current format.
- **By workflow:** `scripts/qa/exam-format-convert-legacy.mjs` is committed; its manual-dispatch workflow (`exam-format-convert-legacy`,
  the same shape as `model-answer-repair.yml`: `workflow_dispatch` with a `phase` input, secrets `OET_ADMIN_EMAIL`,
  `OET_ADMIN_PASSWORD` and `QA_CONVERT_ACCOUNTS`, results artifact) is **not** in the repository yet: the ship credential cannot create
  workflow files (`workflow` scope missing) and this route puts the appendix emails into a GitHub secret, which the appendix forbids
  unless the owner accepts it. Add the workflow only on the owner's say-so. The script reads the list from
  `QA_CONVERT_ACCOUNTS` (base64 of a JSON array of `{ email, profession }` in appendix order), which the person
  running it sets just before the run and deletes straight after. `preview` (default) reads and writes nothing. For every row it
  rechecks the exact registered email (one account, a learner), the profession, a live paid package (a trial is not paid) and a
  Paper-Based format; mismatches, expired, trial-only and already-Computer-Based accounts are skipped and reported, and no record is
  ever created. `apply` converts through the audited endpoint with `expectedCurrentFormat: paper`, reads the account back and checks
  the effective format, package ids and dates, and the audit entry, and compares the credit snapshot before and after (names of any
  changed figures, never values). The log and the results artifact carry row numbers, reason codes and counts only; the exceptions
  report to Faisal is built from the row numbers and the appendix, privately.

Status at the time of writing: the script is committed, the workflow is not; **the nine accounts are not converted until the owner picks a route and runs it.**

**Update 8 Dec 2026 (management review; the owner chose "I find and convert them").** No list is needed any more: the server finds
the accounts itself. `GET /v1/admin/exam-format/legacy-paper-accounts` (Admin users read, `ExamFormatChangeService.ListLegacyPaperAccountsAsync`)
lists every saved Paper-Based goal on a profession that is Computer-Based only, with `eligible` (a live paid package) or a skip reason
(`trial_only`, `no_live_package`) and a count per profession. Phases `review8-paper-preview` / `review8-paper-apply` of the manual
workflow `report-30nov-qa` convert the eligible accounts one at a time through the same audited Change Exam Format endpoint
(`expectedCurrentFormat: paper`), read each back, and print row numbers and counts only; no email or name leaves the server.
Skipped accounts (trial only, no live package) keep their saved format, as section 4 requires.

### 7.6 Not done here

The website repo, the four native apps (hosted shells) and the `go.*` page were not touched in this change; section 3 still describes
them. No automated test was written or run (owner directive 2026-10-06).

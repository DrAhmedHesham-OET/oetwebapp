# Admin plan picker, one-click course grants and the comparison price (owner QA brief, 31 Oct 2026)

Source: "Implementation audit & Admin plan picker fix" (31 Oct 2026). Nothing here was run or tested (repo rule, no automated QA): the acceptance
tests A-I of the brief are the owner's manual QA. Prices, posters, the 10-poster order and every historical subscription are untouched.

## 1. AdminPlanPicker (one selector for every admin grant)

`lib/billing/admin-plan-picker.ts` (pure: filter, order, group, label) and `components/admin/user-access/admin-plan-picker.tsx` (renders it; owns the
"Show all professions" switch). The shared `Select` gained optional `group` support (`<optgroup>`).

Used by: User Management > Packages and Add User (`package-list.tsx`, via `ManageAccessPanel`), Quick Grant (`quick-grant-modal.tsx`), Billing > manual
subscription (create and change-plan, `app/admin/billing/page.tsx`).

- **Only grantable plans:** status Active, not archived/draft, visible, not in the retired list (`full-nursing-assessment`, `crash-course`, `crash-3letters`,
  `crash-5letters`, `full-condensed-medicine-tbook`), and not a Nursing Ultimate / 140 / 165 (`isPlanBlockedForCategory`). A Nursing learner also never sees a Full Crash tier.
  Dedupe is strictly by plan code; a safety net appends the code if two labels ever read the same.
- **Order and groups:** Recommended for the learner's profession (Ultimate 220, Complete 165, Full + Practice 140, Classic 105; Nursing: Premium 105 then Classic 65),
  then (only with "Show all professions", or when the caller does not know the profession, e.g. Billing) Ultimate courses of other professions, Full courses of other
  professions (Complete, Full, Classic, each by profession), Full Crash (Essential 75, + 5 Personal Writing 100, + TutorBook 125), Separate courses & packages, TutorBook.
  Add-ons stay in their own picker below.
- **Labels:** `Full OET Course + Website Practice - Pharmacy - £140` (profession appended only when the plan name does not already carry it; Complete and Nursing Premium
  read "(Recommended)").
- **Profession:** a learner outside the plan's profession is only reachable through "Show all professions"; the existing mismatch warning plus audited override still
  applies (`Package Profession Mismatch Overridden`). Radiography, Optometry, Veterinary and other non-core professions resolve to Modified Allied Health.
- Existing subscriptions of a retired plan stay in the learner's package list and keep their entitlements; they are simply not offered for NEW grants.

## 2. One click grants the whole course

`UserAccessAllocationService.GrantPackageAsync` already applies the plan's bundle (modules, website practice, personal letters, private session, SAMI, TutorBook,
gifted credits) and is idempotent per plan. Changes:

- **Billing > manual subscription now calls the same grant.** The old `AdminService.CreateSubscriptionAsync` skipped the bundle, the profession / Nursing check and
  idempotency (a double click made two subscriptions); it was removed. `POST /v1/admin/billing/subscriptions` returns the learner's refreshed access.
- **Quick Grant has a first "Course package" card:** pick one SKU, Grant. No module overrides are written; presets remain for partial access.
- **Explicit exam mode:** `AdminUserAccessPackageRequest.ExamMode` (`computer` | `paper`). Required in every admin form for Full / Complete / Crash bundles
  (`planNeedsExamMode`: website Listening + Reading > 0, not Ultimate); the server also refuses a NEW grant of such a bundle with `exam_mode_required` when neither
  the request nor the learner's saved goal states a mode. Computer grants the website Listening and Reading exams; Paper grants website Writing and Speaking only (the
  learner's saved goal is not rewritten; saving a computer mode later still tops up, as before). The audit event records the mode and, from Billing, the reason.

## 3. Comparison price on three packages

Quick Check 15 (was 30), Exam Prep Pro 32 (was 64), OET Mastery 75 (was 150). Display only: checkout charges 15 / 32 / 75.

- Data: `BillingAddOns.OriginalPriceGbp` (migration `20270301090000_DigitalPracticeComparisonPrices`, only while the live price is still 15 / 32 / 75 and no comparison
  price is set; editable in Admin > Billing > Add-ons). `GET /v1/billing/ai-packages` and `/v1/me/practice-offers` now carry `originalPrice`.
- Web app (and therefore Android, iOS, Windows and macOS, which load the same UI): pricing/subscriptions card (`subscriptions-catalog.tsx`), the `/ai-packages` card
  (full details) and the dashboard "Improve Your OET Practice" cards, all through `components/domain/catalog/struck-price.tsx`: ONE thin diagonal slash (a single
  rotated 1px line), never an X or a horizontal strike. Every other "was" price keeps its existing look.
- Website: the three cards on `pricing.html` (`.oet-price-slash`, `verify.mjs` enforces exactly one slash, the three amounts and no other card).
- **Evidence warning:** the repo holds no record of 30 / 64 / 150 as former prices (the web app's seed history shows 19 / 42 / 100). The figures are the owner's
  instruction; the owner keeps the substantiating records (UK pricing rules require a genuine former price).

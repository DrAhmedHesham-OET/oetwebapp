# Final Master brief (owner, 30 Oct 2026): pricing, posters, Nursing rules, automatic access

Source: "OET_FINAL_MASTER_FOR_FAISAL" (the 12-page PDF `OET_FINAL_MASTER_IMPLEMENTATION_FOR_FAISAL_30OCT2026.pdf`, `FULL_PRODUCT_AND_PRICE_REFERENCE.csv`,
`POSTER_ORDER_AND_CLICK_TARGETS.csv`, `POSTER_FILE_SHA256.txt` and the ten approved artworks). The owner's words: this ONE brief replaces every earlier
poster, pricing and automatic-access PDF. Where it disagrees with `docs/FULL-CRASH-BUNDLES-2026-10-29.md` (sections 1, 9, 10) this file wins.
Nothing here was run or tested (repo rule): verify on the live site as the owner QA.

## 1. Final prices and visibility (migration `20270228090000_FinalMasterCatalog30Oct`, seed `oet-2026-catalog.json`)

| Product | Final GBP | Code(s) | Change in this release |
| --- | --- | --- | --- |
| Classic Full Course + SAMI (Medicine, Pharmacy) | 105 | `full-condensed-medicine`, `full-pharmacy` | none (already live) |
| Classic Full Course + SAMI (Physiotherapy) | 105 | `full-physiotherapy` | 100 to 105 |
| Classic Full Course + SAMI (Modified Allied Health) | 105 | `full-allied-health` | 80 to 105 |
| Classic Nursing OET Course | 65 | `full-nursing` | none |
| Nursing Premium Bundle (Recommended) | 105 | `full-nursing-premium` | 100 to 105 |
| Full OET Course + website practice | 140 | `full-practice-<medicine\|pharmacy\|physiotherapy\|allied-health>` | none |
| Complete OET Bundle + TutorBook (Recommended) | 165 | `full-tutorbook-<...>` | none |
| Ultimate OET Course (gold) | 220 | `ultimate-<...>` | none |
| Full Crash Essential / + 5 Personal Writing / + 5 + TutorBook | 75 / 100 / 125 | `crash-essential`, `crash-letters`, `crash-complete` | now include SAMI |

A price moves only while the plan still holds one of the previous list prices (a new immutable plan version; existing subscribers keep what they paid).
Reconciliation of the public catalogue (`/v1/catalog/pricing`, `/v1/billing/ai-packages`, 30 Oct 2026, before this release) against the CSV: 63 of 64 rows
matched; the three mismatches above are what the migration fixes. The TutorBook add-on for enrolled students (GBP 32) is not on a public list; the seed holds 32.

**Retired from NEW sale (hidden only; no row, price or subscription deleted; every purchaser keeps access):** `full-nursing-assessment` (Nursing + Assessment GBP 75),
`crash-course` / `crash-3letters` / `crash-5letters` (old Full Crash GBP 65 / 75 / 85), `ultimate-nursing`, `full-practice-nursing`, `full-tutorbook-nursing`.
`full-condensed-medicine-tbook` (old Medicine Classic + TutorBook GBP 140) was already hidden (`20270227110000`). Kept on sale: every independent Writing / Speaking Crash,
personal letter add-on, private session, digital practice, skill package, Mock, Listening Recalls, TutorBook and Basic English product, and Nursing Premium.

Unchanged on purpose: plan names of the live rows (only the static card text now says "Classic Nursing OET Course" and Premium's feature line "Everything included in the
Classic Nursing OET Course"), and every entitlement count (Full / Complete 5 letters + 1 session + W8 S8 L12 R12, Crash W4 S4 L6 R6, Ultimate unlimited by plan code).

## 2. Nursing never sees Ultimate, 140 / 165 or any Full Crash tier

One pure rule, `CourseBundlePolicy.IsBlockedForCategory(planCode, courseCategory)` (C#) and `isPlanBlockedForCategory` (`lib/billing/course-category.ts`): the Nursing rows of Ultimate / 140 / 165
are blocked for everyone, and all six Full Crash codes (the three tiers and the three retired ones) are blocked for the Nursing category. The independent Writing / Speaking Crash is never matched.
Enforced at: the course and package lists (`course-bundles-section.tsx`, `subscriptions-catalog.tsx`, `catalog-storefront.tsx`), the quote (`EnsurePlanMatchesLearnerProfessionAsync`, fresh and saved
quote), the change preview, the legacy cart route (`CheckoutService`) and the admin manual grant (refused like a profession mismatch unless the admin ticks the audited override). Nursing's course list
shows a short note pointing to its own two courses.

## 3. SAMI

Included by policy (`CompanionPackagePolicy.IsEligible`, mirror `lib/companion-package-policy.ts`) in the Classic Full Courses, Full 140, Complete 165, Ultimate, all three Full Crash tiers, both
Nursing courses and Mega / Double Special. It is resolved at access time, so nothing is granted at fulfilment and every existing holder of those plans gains it. No GBP 5 is added to any final price.
A per-plan "off" override and a per-user disable still win.

## 4. Exam mode (never silently Computer-Based)

`CourseBundlePolicy.IsComputerExamMode`: the website Listening/Reading exams of a bundle are granted at grant time only when the saved mode is `computer` or `home`. `paper`, `unsure` and a missing mode
withhold them; every other part of the bundle (course, personal letters, private session, website Writing and Speaking, TutorBook, SAMI) is granted immediately. Saving a computer or home mode tops them up
(`EnsureBundleListeningReadingAsync`, idempotent). The catalogue asks for the format before a course is added when none is known (`BundleSelection.formatKnown`); no chip shows as selected until then.
Existing subscribers keep whatever they were already given.

## 5. Mark as Fulfilled and Manual Course Grant

Both call `CourseBundleFulfilment.ApplyAsync`; SAMI, course content, TutorBook and Basic English resolve live from the plan and subscription. Audit found one divergence and it is fixed: the 5 gifted shared credits
were keyed `plan:{sub}:{code}` by Mark as Fulfilled and `admin-package:{sub}:{code}` by a manual grant, so using both on one subscription could mint two gifts. `PlanGiftAlreadyGrantedAsync` now treats the two
keys as one order. Known and left alone: a manual grant reads the live plan (no pinned version); the TutorBook "owed / delivered" marker of the brief does not exist (see section 8).

## 6. Hero carousel (web app) and click targets

`components/domain/catalog/promo-hero-slider.tsx` (also mounted by the app shells, which load this web app): the ten approved posters come first, byte-identical to the approved files (SHA256 in `POSTER_FILE_SHA256.txt`),
then the older banners that are still accurate (04, 07, 11, 13, 15, 16, 17, 18, 19). Retired older banners: 01 (replaced by poster #01), 02 and 03 (stale TutorBook exam counts), 05, 06, 08, 12, 14 (the word "AI" in the artwork),
09, 10, 20 (old Full Crash). Targets are in `poster-targets.ts`: #01 the profession selector; #02 / #03 / #04 the Ultimate / Complete / Full card for the selected profession; #05 `/companion`; #07 and #08 the
Writing and Speaking website packages; #09 the Medicine Classic card (`#pkg-full-condensed-medicine`); #10 the Full Crash + TutorBook card. Nursing does not see #02-#04, #09, #10. Autoplay is 7 s with a visible Pause button,
hover / focus pause and swipe; reduced motion and low bandwidth stop it.

**Poster #06 (Digital Practice) is published** (owner, 31 Oct 2026, slot six). It was held on 30 Oct because it prints struck-out GBP 30 / 64 / 150 while the seeded price history reads 19 / 42 / 100; the owner confirmed the documented former prices and asked for it live. `SHOW_DIGITAL_PRACTICE_POSTER` in the slider is true (set it false to take it down). It opens `/ai-packages?tab=full`. The pricing CARDS still show no "was" price for Quick Check / Exam Prep Pro / OET Mastery.

## 7. Gold Ultimate frame, Recommended, upsells

`ULTIMATE_FRAME_CLASS` (`ultimate-package.tsx`): 3px solid #D4AF37, soft gold glow, permanent crown + "Ultimate Premium" badge on every Ultimate card (`UltimatePackageCard`, `CatalogPlanCard`, `BundleCard`);
the deep-link highlight uses an offset primary ring so the two never merge. The poster art is untouched. Recommended stays on Complete 165 and Nursing Premium 105. Under each course card one consistent line:
Full to "Upgrade to Complete", Complete to "Upgrade to Ultimate", Crash Essential to the 5-letter tier, Crash + Letters to "Add TutorBook" (links to the target card, list-price gap shown); Classic Full cards
"Enhance your preparation with website practice" (the Full OET Course card of the same profession) and Classic Nursing "Upgrade to Nursing Premium Bundle". The pay-only-the-difference checkout covers the
bundle family (140 to 165 to 220, Crash 75 to 100 to 125) AND, since 31 Oct 2026, a held Classic course: Classic Full (Medicine / Pharmacy / Physiotherapy / Modified Allied Health, 105) to the Full OET Course + Website Practice (140) pays 35, and Classic Nursing (65) to the Nursing Premium Bundle (105) pays 40
(`CourseBundlePolicy.ClassicUpgradeSourceCode`, `ResolveBundleUpgradeReferenceAsync`; the live price gap is also served as `classicUpgrades` on `GET /v1/catalog/bundles` and drives the "Upgrade your course" panel on the learner home). A current, unexpired holder pays the difference whether they arrive through Upgrade or the plan's own card; anyone else pays the tier's own live price.

## 8. Follow-up delivered the same day

- **Product names** (migration `20270228100000_FinalMasterProductNames`, exact "still the previous name" match on the plan row, its content package and the admin overlay, new plan version): Classic Full Course + SAMI - Medicine / Pharmacy /
  Physiotherapy / Modified Allied Health, Classic Nursing OET Course, Full OET Course + Website Practice, Complete OET Bundle + TutorBook, Full Crash + 5 Personal Writing Assessments, Full Crash + 5 Personal Assessments + TutorBook
  (Full Crash Essential, Nursing Premium and Ultimate keep their names). The static card text, the seed and the website follow.
- **TutorBook owed / delivered ledger** (migration `20270228110000_SubscriptionTutorBookDelivery`, `TutorBookDeliveryAdminEndpoints`, Admin > Billing > Orders > "TutorBook deliveries"): every subscription that holds a TutorBook is owed until an admin marks it
  delivered (who and when, audited, reversible). Existing holders start as owed. It never grants or removes in-app access.
- Retired two more older banners from the carousels (07 "Passing Score Guaranteed" seal, 13 "Free 3 letters assessment").

## 9. Still not done

- Evidence package (screenshots, two-account access tests, Android / iOS / Windows / macOS checks): nothing is run by the agent (repo rule); this is the owner's manual QA.
- Classic to Complete (165) or Ultimate (220) is still an ordinary purchase; only Classic to 140 and Classic Nursing to Premium credit the Classic price.

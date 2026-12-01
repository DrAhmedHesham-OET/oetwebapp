# Global product card simplification (owner ads funnel spec v1.2, 1 Dec 2026, pages 16-17, QA-19..QA-21)

Status: built, not tested (owner QA). Companion to `docs/ADS-FUNNEL-2026-12-01.md`.

Rule applied: audit first, simplify selectively. Remove only repeated statements and promotional filler; keep every real
feature, exact quantity, format eligibility, price, access duration and material condition. "Best for" is the spec page 17
line (one customer need, not a repeat of the inclusions). Already concise cards were left alone.

## Where the copy lives (one source per channel)

| Surface | Source | Live change path |
| --- | --- | --- |
| Web app cards (`/subscriptions`, drawer, sections, ads page) | `lib/catalog-website-packages.ts` (factory default) + admin overlay `RuntimeSettings.CatalogPresentationJson -> websitePackages.byCode` | Migration `20270320130000_CardSimplification` (overlay, guarded) + the new factory defaults for codes the overlay does not carry |
| Full / Crash / Ultimate bundle cards (web app + website + apps) | `GET /v1/catalog/bundles` (`CourseBundleCatalogService`: overlay > plan row > built-in copy) | Same overlay migration; built-in `FullCopy` / `CrashCopy` / new `FullBestFor` / `CrashBestFor` |
| Plan description on the billing row | `Data/Seeds/oet-2026-catalog.json` | Seed text kept in step (not what the cards render) |
| Canonical copy document | `docs/OET_2026_Complete_Website_Course_and_Package_Descriptions.md` | Kept in step |
| Public website | Website repo `site/src/partials/pricing/main.html`, `site/src/data/bundles.json`, `assets/js/oet-bundles.js` | Website build (verify.mjs expectations updated) |

The migration changes a field only while it still holds the exact previous text, so an admin's own later wording is never
overwritten; it writes one `AuditEvents` row (`CardSimplification`) with before/after per code.

## Audit and changes

"Repeats" = what said the same thing twice on one card (T = title, F = format line, D = description, L = benefit list, B = Best for, C = access chip).

| Product (codes) | What repeated | Change |
| --- | --- | --- |
| Classic Full Course + SAMI: Medicine, Physiotherapy, Allied Health (`full-condensed-medicine`, `full-physiotherapy`, `full-allied-health`) | D 2nd sentence ("designed for candidates who want a structured route ... access period") restated B and C | Dropped that sentence; B = "Structured preparation from scratch." |
| Classic Full Course + SAMI: Pharmacy (`full-pharmacy`) | B generic | B = "Structured preparation from scratch." (D kept: it names the pharmacy scenarios) |
| Full OET Course + Website Practice (`full-practice-*`) | D listed every count the L already states exactly (5 letters, 1 session, website W/S/L/R, Computer-Based note) | D = "A complete recorded OET course with personal feedback and website practice."; B = "Guided learning with exam-style practice." |
| Complete OET Bundle + TutorBook (`full-tutorbook-*`) | D repeated the TutorBook line of L and quoted a hard-coded price ("a £25 upgrade"; price shown once) | D = "Everything in the Full OET Course, plus the 2026 TutorBook of Recalls."; B = "Complete preparation with recent recalls." |
| Ultimate (`ultimate-*`) | D repeated SAMI (in L) and "12 months" (access line) | D = "Everything in the Complete OET Bundle, plus unlimited eligible website practice and the Basic English Course as a free gift."; B = "Unlimited practice and long-term preparation."; bundle card access reads "1 year access" |
| Full Crash Essential (`crash-essential`) | D listed the 4/4/6/6 counts of L | D = "The full recorded Crash Course with website practice."; B = "Candidates with limited preparation time." |
| Full Crash + 5 Personal Writing Assessments (`crash-letters`) | T, D and L all said "5 personal Writing letters" | D = "Everything in Full Crash Essential, plus personal Writing correction by Dr Ahmed Hesham."; B as above |
| Full Crash + 5 Personal Assessments + TutorBook (`crash-complete`) | D repeated the TutorBook line of L | D = "Everything in Full Crash + 5 Personal Writing Assessments, plus the 2026 TutorBook of Recalls."; B as above |
| Classic Nursing OET Course (`full-nursing`) | B framed by what it lacks | B = "Core Nursing preparation." |
| Nursing Premium Bundle (`full-nursing-premium`) | D 2nd sentence was promotional filler | Dropped it; B = "Nursing prep with added support." |
| Recorded Writing Crash Course (`writing-crash`) | B generic | B = "Improve Writing technique and structure." |
| Writing Crash Course + 2 / 3 / 5 / 7 / 10 Letter Assessments (`writing-crash-2..10`) | The spec's own example: T says N letters, F repeats N, D repeats the personal assessment, B repeats the offer | F = "Recorded videos plus personal Writing letter assessments" (count stays in T and L); D removed; B = "Writing improvement with expert feedback." (spec page 16 target card) |
| Recorded Speaking Crash Course (`speaking-crash`) | B generic | B = "Build confidence in OET role-plays." |
| Double Special (`double-special`) | D 2nd sentence restated B | Dropped it; B = "Focused Writing and Speaking preparation." |
| Mega Special (`mega-special`) | F and D both listed every inclusion of L | F = "Recorded Writing and Speaking courses plus personal feedback"; D removed; B = "Writing and Speaking with expert feedback." |
| Quick Check (`pkg_quick_check`) | B long | B = "Check your current exam readiness." (shared-attempts condition kept in D) |
| Exam Prep Pro (`pkg_exam_prep_pro`) | B long | B = "Regular practice across all four skills." (shared-attempts condition kept) |
| OET Mastery (`pkg_oet_mastery`) | B long | B = "Intensive, unlimited four-skill practice." |
| Writing Pro (`pkg_writing_pro`) | B long | B = "Intensive Writing practice and feedback." |
| Speaking Pro (`pkg_speaking_pro`) | B repeated "15 live role-plays" of L | B = "Repeated live Speaking practice." |
| Listening & Reading Pro (`pkg_lr_pro`) | already concise | none (B already the spec line) |
| TutorBook (`tutor-book`) | B repeated the L | B = "Focused revision using recall-based exams." (6-month Listening Recalls line from the ads funnel catalogue change kept) |
| Writing add-ons 3/5/7/10, private Speaking sessions, Listening/Reading/Writing/Speaking Starter + Standard, Listening Recalls, TutorBook add-on, Basic English, mocks | already concise or not named by the spec | none |

**No entitlement, quantity, price, access period or condition was removed.** Every count (letters, sessions, website W/S/L/R
exams, attempts), every "shared, not per skill" condition, every Computer-Based / Paper-Based line, every access chip and every
price is still on the card: only text that restated another line of the same card was taken out. Feature lists (`features`),
names, badges, chips, prices and plan rows are untouched by the migration.

## Visual rules (existing components only; redesign freeze respected)

Already in place and kept: purple full-width Recommended band (`PackageHighlightBanner`, bundle hero band), gold Ultimate frame
and crown (`UltimateStamp`, `ULTIMATE_FRAME_CLASS`), left-aligned green checks (`PackageBenefitList`, bundle `IncludedLine`),
price once at the top right, "Full details before checkout" on Ultimate.

Changed:
- Bundle cards (`components/domain/catalog/bundle-card.tsx`) now show the "Best for" line (new optional `bestFor` on
  `GET /v1/catalog/bundles`, `CatalogBundleCard.BestFor`: overlay `bestFor`, else the built-in spec line).
- Bundle access reads "1 year access" for a 12-month plan (Ultimate).
- `SubscriptionPackageCard` title wraps long names instead of overflowing on mobile (`break-words`, `min-w-0`).

Deliberately not changed: the CTA still says "Add to cart" (the multi-package cart rule: adding never opens checkout), and the
"N Days/Months Access" benefit lines stay because the compact cards (`cardBenefits`, ads page) rely on them to keep the access
period visible.

## Not verified

- Whether Ultimate or the Complete OET Bundle grant website Listening Recalls (spec page 17 card shows "TutorBook + Listening
  Recalls"): not claimed on any card until the entitlement is confirmed.
- Native apps render the same web pages / API, so they follow; not checked on a device.

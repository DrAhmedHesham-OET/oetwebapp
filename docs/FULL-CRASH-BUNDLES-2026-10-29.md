# Full Course and Crash Course bundles (owner brief 28 Oct 2026)

Source: owner PDF "OET with Dr Hesham: Final Pricing and Access Implementation Brief" (13 pages, 28 Oct 2026). This file maps
every requirement to the code and is the contract between the backend, the web app, the public website and the native
shells. Commercial source of truth for everything else stays `docs/OET_2026_MASTER_CATALOGUE_AI_CREDITS_ACCESS.md`.

> **Superseded in part by `docs/FINAL-MASTER-2026-10-30.md` (owner, 30 Oct 2026):** SAMI is now included in the 140, 165 and all three Crash tiers (sections 1 and 10 below say otherwise), the website Listening/Reading
> exams are granted only for an explicit computer / home exam mode, Nursing is never sold Ultimate / 140 / 165 / any Full Crash tier, the legacy Full Crash 65/75/85 and Nursing + Assessment are retired from sale,
> and the carousel order is the ten approved posters. Read that file first.

Brief rule that decides every conflict: **additive, never a downgrade.** Existing products, prices, subscriptions, OET Mastery
(GBP 75), the legacy Crash 60/70/80 and every old SKU stay as they are. The six bundles are NEW plan rows.

## 1. The six bundles (per course category; the price is identical for Paper and Computer)

Course categories (`CourseCategory`): `medicine`, `nursing`, `pharmacy`, `physiotherapy`, `other-allied-health`
(shown as "Modified Allied Health"). Plan code suffix: `medicine`, `nursing`, `pharmacy`, `physiotherapy`, `allied-health`.

| Code | GBP | Access | Personal letters | Private session | Website W | S | L | R | TutorBook | Basic English | SAMI |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `full-practice-<sfx>` (Full Course + Practice) | 140 | 6 months | 5 | 1 | 8 | 8 | 12 | 12 | no | no | no |
| `full-tutorbook-<sfx>` (Complete OET Bundle, **Recommended**) | 165 | 6 months | 5 | 1 | 8 | 8 | 12 | 12 | yes, permanent | no (v4, 29 Oct: Ultimate only) | no |
| `ultimate-<sfx>` (Ultimate OET Course, existing 5 plans) | 220 | 12 months | **5** (was 3) | 1 | Unlimited | Unlimited | Unlimited | Unlimited | yes, permanent | gift | yes |
| `crash-essential` (Crash Essential, all categories) | 75 | 6 months | 0 | 0 | 4 | 4 | 6 | 6 | no | no | no |
| `crash-letters` (Crash + 5 Letters) | 100 | 6 months | 5 | 0 | 4 | 4 | 6 | 6 | no | no | no |
| `crash-complete` (Crash + TutorBook, **Recommended**) | 125 | 6 months | 5 | 0 | 4 | 4 | 6 | 6 | yes, permanent | no | no |

- **Computer-Based** candidates get the L/R numbers. **Paper-Based** candidates get everything else (W/S, personal letters, private
  session, handwritten upload, paper-oriented L/R resources) and **no** website L/R computer exams; the price card never shows a negative
  "No online Listening or Reading" line (the rule lives in the entitlement and in help text).
- Counts: Full 140/165 = 13 Writing assessments (5 personal + 8 website) and 8 website Speaking cards + 1 private session. The TutorBook's
  **10** recall exams are book resources, not 10 paid website credits. "TutorBook = 10 recall-based exams" appears everywhere (was 8).
- SAMI and unlimited practice are Ultimate-only (the brief's matrix); the Basic English Course is a free gift of Ultimate AND of the GBP 165
  `full-tutorbook-*` tier (supplementary addendum 29 Oct 2026, which replaces the earlier supplementary PDF): automatic on purchase, proof
  approval, Mark as Fulfilled and admin grant (`CourseBundlePolicy.GrantsBasicEnglishGift`, plan column + `BasicEnglish` module, migration
  `20270225100000_FullTutorBookBasicEnglishGift` with a once-only backfill). GBP 140 Full, the Crash tiers and the Nursing Premium Bundle
  (already includes it, never duplicated) are unchanged. The new 140/165/Crash plans must NOT be Sami-eligible
  (per-plan override), although the owner's earlier Sami rule covered Full/Crash families for the OLD plans, which are unchanged.
- Ultimate and the five plans' Unlimited stay a plan-code property (`UltimateCoursePolicy`), never a credit lot or a hidden cap.
- Legacy Crash (`crash-course` 60, `crash-3letters` 70, `crash-5letters` 80) stays purchasable with a "Previous offer" badge; entitlements and
  prices untouched.

## 2. Balances (the ledger)

No new balance engine. The brief's six balances map onto what exists, so the dashboard, the debit rules and refunds keep working:

| Brief balance | Stored in | Notes |
| --- | --- | --- |
| `personal_letter` | `Subscription.WritingAssessmentsRemaining` (plan column `BundledWritingAssessments`) | Never merged with website Writing |
| `private_speaking_session` | `Subscription.SpeakingSessionsRemaining` (`BundledSpeakingSessions`) | |
| `website_writing` | `AiPackageCreditLot.WritingOnlyCredits` (2 credits = 1 assessment, same as the Writing add-ons: 8 assessments = 16) | per-grant lot, own `ExpiresAt` |
| `website_speaking_card` | `AiPackageCreditLot.SpeakingOnlyCredits` (2 per card, 8 cards = 16) | per-grant lot |
| `website_listening_exam` | `AiPackageCreditLot.ListeningTestsRemaining` | Computer-Based only |
| `website_reading_exam` | `AiPackageCreditLot.ReadingTestsRemaining` | Computer-Based only |
| course access / TutorBook / Basic English / SAMI | `Subscription.ExpiresAt`, `TutorBookUnlocked`, `BasicEnglishUnlocked`, Sami package policy | source + expiry on the subscription |

New plan columns (admin-editable in Admin > Billing > Pricing > Plans; on `BillingPlans` AND `BillingPlanVersions`, `integer NOT NULL DEFAULT 0`):
`WebsiteWritingAssessments`, `WebsiteSpeakingCards`, `WebsiteListeningExams`, `WebsiteReadingExams`. They are the number of website
assessments/exams, not credits (the grant multiplies Writing and Speaking by 2). `BundledAiCredits` is 0 on all six bundles, so the old "5 gifted
practice credits" are never granted on top (no double grant).

Grant rules (one shared method, `IAiPackageCreditService.GrantPlanWebsitePracticeAsync`, called from every path that calls `GrantCourseGiftCreditsAsync`:
checkout completion, offline/proof approval, admin Mark as Fulfilled, admin manual package grant):

- One lot per purchase, source key = `AiPackageCreditSources.Plan(subscriptionId, planCode)` (so refund/expiry/park/reverse that already work on the
  gift work on the bundle), reference id ends in `:site`; idempotent per reference and per source across all four paths (a webhook replay, a manual
  re-approval or a second Mark as Fulfilled never adds a second lot).
- Lot expiry = the subscription expiry (`ValidFrom` = `subscription.StartedAt`).
- Computer-Based vs Paper-Based = the learner's `LearnerGoal.TargetExamMode` at grant time. `paper` withholds ONLY the Listening/Reading numbers;
  anything else (computer, home, unsure, missing) grants them. When the learner later switches `paper` to a non-paper mode,
  `EnsureBundleListeningReadingAsync(userId)` tops up the missing L/R part of every live bundle, idempotently (reference `...:site-lr`). Switching
  to `paper` never removes anything (no loss of paid rights; the UI just stops listing the L/R rows).
- Add-ons add to balances: 8 Website Writing + the Standard add-on (8) = 16, each lot keeps its own expiry (already how `GrantPackageAsync` works).

## 3. Profession resolver (the Radiography defect)

A candidate keeps the real registered profession (`ApplicationUser.ActiveProfessionId`, for example `radiography`); the system resolves a
**course category** for eligibility and fulfilment. Rule (`CourseCategoryResolver`, C# and `lib/billing/course-category.ts`, same table):
`medicine`/`nursing`/`pharmacy`/`physiotherapy` resolve to themselves; EVERYTHING else (radiography, optometry, veterinary, dentistry, dietetics,
occupational therapy, podiatry, speech pathology, `other`, unknown, blank) resolves to `other-allied-health`. The profile is never rewritten.
`AlliedUmbrellaPolicy.LearnerMatchesPlan` and the admin UI `isProfessionMismatch` both go through it, so purchase, quote, admin grant, Mark as Fulfilled,
proof approval, the storefront filters and the admin warnings can no longer disagree.

## 4. Upgrades (pay the difference, keep everything)

Within one family and category: Full 140 to 165 = GBP 25, 165 to 220 = GBP 55, 140 to 220 = GBP 80; Crash 75 to 100 = 25, 100 to 125 = 25, 75 to 125 = 50.
The existing `plan_upgrade` quote prices the full difference (not half) for these plan codes. On completion the replaced subscription's
remaining personal letters and private sessions carry over (new remaining = old remaining + max(0, new bundle - old bundle)), website lots are only
topped up by the difference, history and results stay.

## 5. TutorBook permanence

The new TutorBook bundles (`full-tutorbook-*`, `crash-complete`, `ultimate-*`) keep TutorBook access and updates permanently, past the course expiry
(brief: "TutorBook access and updates: Permanent"). Legacy plans keep their current rule.

## 6. Catalog contract (one source for the website, the web app and the native shells)

`GET /v1/catalog/bundles` (public, `Cache-Control: private, no-store`, built from the live `BillingPlan` rows + the package overlay; the service worker bypasses
it like `/v1/catalog/pricing`). Capacitor and Tauri load the live web app, so the same response drives Android, iOS, Windows and macOS.

```json
{
  "catalogVersion": "9f3c1a7be204",
  "currency": "GBP",
  "professions": [{ "id": "medicine", "label": "Medicine" }, { "id": "nursing", "label": "Nursing" }, { "id": "pharmacy", "label": "Pharmacy" },
                  { "id": "physiotherapy", "label": "Physiotherapy" }, { "id": "other-allied-health", "label": "Modified Allied Health" }],
  "formats": [{ "id": "computer", "label": "Computer-Based" }, { "id": "paper", "label": "Paper-Based" }],
  "families": [
    { "id": "full", "title": "Full OET Courses", "bundles": [ { "code": "full-practice-medicine", "family": "full", "tier": 1, "profession": "medicine",
        "name": "Full Course + Practice", "price": 140, "currency": "GBP", "accessMonths": 6, "recommended": false, "badge": null,
        "description": "...", "tutorBookPermanent": false,
        "included": [ { "key": "course", "label": "...", "detail": null, "value": null, "formats": ["computer", "paper"] },
                      { "key": "website_listening", "label": "Listening Exams on our website", "detail": "Computer-Based", "value": 12, "formats": ["computer"] } ],
        "upgrades": [ { "toCode": "full-tutorbook-medicine", "toName": "Full Course + TutorBook", "difference": 25 } ],
        "addOnLinks": { "writing": "/ai-packages?tab=separate&skill=writing", "speaking": "/ai-packages?tab=separate&skill=speaking" } } ] },
    { "id": "crash", "title": "Full Crash Courses", "bundles": [ "...profession is \"all\"..." ] }
  ],
  "addOns": { "writing": [{ "code": "pkg_writing_starter", "name": "Starter", "quantity": 3, "price": 9 }],
              "speaking": [{ "code": "pkg_speaking_starter", "name": "Starter", "quantity": 3, "price": 12 }] }
}
```

- `value` is an integer or the string `"unlimited"`; `formats` says in which exam format the line is shown (a line with `["computer"]` is hidden for Paper;
  a line with `["paper"]` is hidden for Computer). Item keys, in order: `course`, `personal_letters`, `private_session`, `website_writing`,
  `website_speaking`, `website_listening`, `website_reading`, `paper_resources`, `handwritten_upload`, `tutorbook`, `basic_english`, `sami`.
- Exact labels (brief wording): "Full recorded course, videos & study materials" (Crash: "Full recorded Crash Course + materials"), "Personal Writing Letter
  Assessments" / detail "Corrected by Dr Ahmed Hesham", "Private Speaking Session" / "With an expert tutor", "Writing Assessments on our website",
  "Speaking Cards on our website", "Listening Exams on our website" / "Computer-Based", "Reading Exams on our website" / "Computer-Based",
  "Paper-oriented Listening & Reading resources" / "Recorded lessons, study materials and printable preparation" (Paper only),
  "Handwritten Writing letter upload" / "Image or PDF with verified text extraction" (Paper only), "TutorBook of Recalls" / "10 full recall-based exams, model
  answers, scripts & rationales, permanent updates", "Basic English Course (gift)", "SAMI 24/7".
- Tier order = array order. `recommended` and `badge` come from the package overlay badges ("Recommended"); the middle Full tier (165) and Crash 125 ship
  with it. Names, descriptions and badges are admin-edited in Admin > Billing > Pricing > Packages; counts and prices in Pricing > Plans.
- Public copy (brief, verbatim): 140 "A complete recorded OET course with 5 personal Writing Letter Assessments, 1 private Speaking session, plus Writing and Speaking practice on our website."
  165 "Everything in the Full Course + Website Practice, plus the 2026 TutorBook of Recalls with 10 full recall-based exams, model answers and permanent updates."
  220 "Everything in the Full Course + TutorBook, plus unlimited eligible website practice and SAMI 24/7 for 12 months."
  Crash 75 "Full Recorded Crash Course + Website Practice"; 100 "Everything in Crash Essential, PLUS 5 Personal Writing Letter Assessments by Dr Ahmed Hesham";
  125 "Everything in Crash + Personal Feedback, PLUS the 2026 TutorBook of Recalls with 10 full exams".

## 7. Clients

- **Web app.** `/subscriptions` and `/catalog` open with the profession selector (default: the learner's own category) and the Paper/Computer selector (default:
  the learner's saved `targetExamMode`; changing it saves it, so entitlements follow), then the three Full cards (165 violet "Recommended") and three Crash cards (125);
  legacy and individual packages stay below. Upgrade buttons on a held bundle ("Upgrade, pay GBP 25"). Under Writing-facing and Speaking-facing products a compact
  "Need more Writing practice? Get additional Writing Assessments on our website." / Speaking equivalent links to `/ai-packages?tab=separate&skill=writing|speaking`
  (the page filters to that skill; a visitor signs in or registers and returns to the same filtered view). The dashboard separates "Personal expert feedback"
  (letters, private session: fixed) from "Website practice" (W/S/L/R, "Unlimited" for Ultimate).
- **Website** (`C:\Projects\OET with Dr Hesham - Website`). `pricing.html` and the course pages render the same tiers, selectors and copy from `/v1/catalog/bundles`
  (build-time defaults from `site/src/data`, live refresh in the browser; checkout re-prices on the server, so a stale page can never be charged a stale price).
- **Native.** Capacitor (Android, iOS) and Tauri (Windows, macOS) load the live web app: no separate pricing exists. iOS keeps its purchase gate (`IosPurchaseGate`).

## 8. Not automatic / owner action

- The five Ultimate plans were seeded hidden pending UAT (4 of 5) and now go live with the bundles (brief page 13); hide a plan again in Admin > Billing > Pricing.
- The brief's acceptance evidence (screenshots, demo video, entitlement export, device captures) needs the owner's manual QA; nothing was run locally (repo rules).
- Admin double-click on a manual add-on grant is a separate, pre-existing risk (`AddonGrantProcessor` event id), not part of the payment-retry guarantee here.

## 9. Supplementary addendum (29 Oct 2026, replaces the earlier supplementary PDF)

- **Prices that must not move (verified live on the web app, 29 Oct 2026):** Package 5 Full Nursing OET Course GBP 65, Package 6 Nursing Course + Assessment Package GBP 75, Package 7 Nursing Premium Bundle GBP 100 (Recommended, includes Basic English and TutorBook), standalone Basic English Course GBP 35. The two superseded figures GBP 70 and GBP 85 are never used. None of these rows is touched by any bundle migration; the website's card prices already match.
- **Nursing Premium Bundle stays a separate product** (name, Recommended label, description, checkout, entitlements); the new GBP 140 / 165 / 220 tiers are additional plans, not replacements. Legacy Packages 5/6 are not migrated: no SKU is deleted, overwritten or hidden, purchased access is preserved.
- **Basic English:** still sold separately at its existing web-app price; free inside GBP 165 (all five categories) and GBP 220; GBP 140 gets no new Basic English entitlement; the GBP 100 Premium bundle is not duplicated.
- **Ultimate personal letters (owner, 29 Oct):** the 2 extra letters were backfilled once to existing owned Ultimate subscriptions (`20270225090000_UltimateLettersBackfill`, one audit event each) and Ultimate is floored at 5 letters by plan code at activation.
- **Ultimate description (owner, 29 Oct):** now "Everything in the Full Course + TutorBook, plus unlimited eligible website practice and SAMI 24/7 for 12 months." because the GBP 165 tier also includes Basic English; the Ultimate feature list still lists the gift. Migration `20270226090000_UltimateDescriptionWording` (exact-phrase replace on live plan rows, content packages and the admin overlay).

## 10. Final v4 brief (owner, 29 Oct 2026) - supersedes sections 9 (Basic English on 165) and the earlier names

Source: "OET_Final_Pricing_and_Ready_Posters_Faisal_v4.pdf" plus the six poster PNGs and their editable PPTX files (`docs/marketing/poster-sources/`).

- **Basic English is a free gift of Ultimate (GBP 220) ONLY.** The GBP 165 `full-tutorbook-*` plans no longer carry it: `CourseBundlePolicy.GrantsBasicEnglishGift` is gone, `UltimateCoursePolicy.GrantsBasicEnglish` is Ultimate only, the seed has `basicEnglish: false`, and migration `20270227090000_FinalV4CatalogAlignment` clears `BundledBasicEnglish` + the `BasicEnglish` module on the five plans (new active version). A subscription that already carries `BasicEnglishUnlocked` from the earlier addendum (live under a day) keeps that stored flag (materials and video visibility), but the plan-level `BasicEnglish` module and course-content mapping no longer include it; check admin Orders > Access for any 165 buyer before 30 Oct if one reports a missing Basic English course.
- **Names** (plan row, content package, admin overlay while still the old factory copy): "Full OET Course" (140), "Complete OET Bundle" (165, the only Recommended), "Ultimate OET Course - <profession>" (220); Crash "Full Crash Essential" / "Full Crash + Personal Feedback" / "Full Crash + TutorBook". Codes, prices and counts are untouched.
- **Bold benefits:** descriptions are stored plain; `CourseBundleCatalogService.Emphasize` marks the benefit phrases as `**phrase**` in `GET /v1/catalog/bundles` (one place), and the web app (`components/domain/catalog/emphasis.tsx`) and the website render the markers.
- **Labels:** `personal_letters` "Personal Writing Letters" / "Personally assessed by Dr Ahmed Hesham"; `private_session` "Private Speaking Session with an Expert Tutor"; website lines "Website Writing Assessments", "Website Speaking Cards" ("Live Virtual Patient Speaking Practice"), "Website Listening/Reading Exams" ("Computer-Based"). Human-service lines render bold. Every new card shows "Website Practice Included" (140, 165, Crash) or "Unlimited Website Practice" (220).
- **Classic courses** (`lib/catalog-classic.ts`: Medicine Condensed/Classic 105, Physiotherapy, Pharmacy, Allied Health, Nursing 65/75, the older Full Crash 3/5 letters; not Nursing Premium, not Basic English) carry "Course + Personal Support", "Additional Website Practice Exams Not Included" and the link "Want more exam practice? Explore Website Practice Packages" (`/ai-packages`). Their entitlements and prices are untouched.
- **Hero carousel:** the first three slides are the owner's posters, in this order on every device: Ultimate 220, Complete OET Bundle 165, Full OET Course 140, then the 20 older banners (five of them contain the word "AI" inside the artwork: replacement art is an owner/design task). Desktop files `*_wide_1920x1080.png`, phone files `*_mobile_1080x1350.png` under `public/img/promotional-banners/` (the browser picks the portrait file below 640 px). A poster opens its course card for the selected profession and exam format (`heroBundleCode`). The prices are printed on the artwork: changing a price needs the three files replaced on the web app AND the website.
- **One selector:** `useBundleSelection` is called once per page (`SubscriptionsCatalog`, `CatalogStorefront`) and passed to `CourseBundlesSection`; the former second "All disciplines" chip row is gone and the Classic packages follow the same profession.
- Not changed on purpose: prices of every Classic SKU, Nursing Premium Bundle (100), OET Mastery (75), standalone Basic English (35), TutorBook standalone, Writing/Speaking Crash and the practice/mock packages.

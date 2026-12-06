# Package placement control and Listening & Reading Pro placement (owner brief 5 Dec 2026)

Owner brief: "Listening & Reading Pro: storefront placement and admin controls" (implementation brief for Faisal, 5 December 2026).
Status: implemented, **not tested - owner QA** (no compile, build, test or browser run happened on the workstation; the only compile
proof is `Build images`). Nothing in this change touches price, billing, access grants, purchase eligibility or draft stock.

## 1. What changed, in one table

| Brief item | Where it lives now |
| ---------- | ------------------ |
| 01 Admin controls placement of any package | Admin > Billing > Pricing > **Storefront > Placement** tab (`components/admin/billing/package-placement-editor.tsx`) |
| 01 Placement chosen when creating a package | A "Where this package appears" picker at the end of the basics tab of the Plan, Add-on and AI-package create forms (`components/admin/billing/placement-picker.tsx`) |
| 01 Live, no build or deploy | Stored in `RuntimeSettings.CatalogPresentationJson.placements`; `GET /v1/catalog/pricing` is `no-store`, so the next refresh shows it |
| 02 Bundle removed from Assessment & Exam Prep, last in Listening and Reading | Factory placement of `pkg_lr_pro` is `listening` + `reading`, last in each (`PLACEMENT_FACTORY_SECTIONS`) |
| 03 "6 monthsfrom purchase" | `components/domain/catalog/access-text.tsx` renders its runs inside ONE `<span>` |
| 04 go.oetwithdrhesham.co.uk | Ads landing default moved the bundle to Individual Skills (see section 6) |
| 04 Main website | Website partials edited (section 7) |

## 2. Data model

`CatalogPresentationJson.placements[<package code>] = [{ "section": <WebsiteSectionKey>, "order": 1..9999 }]`

- A saved entry for a code **fully replaces** its factory placement. No saved entry means the factory placement applies.
- `order` 1..9999 sorts before any package with no saved position; 9999 means "last".
- Limits: 12 sections per code (`MaxPlacementsPerCode`), 512 codes (`MaxOverlays`). Over-limit input is `400 catalog_presentation_invalid`, never truncated.
- It has its own revision (`revisions.placements`), so a placement save cannot overwrite a copy/price save in another tab (and the reverse).
- Unknown codes are dropped and reported in `droppedCodes`. Known codes = every `BillingPlan` code plus every `BillingAddOn` code that maps to exactly one candidate.
- Placement is **display only**. The save path writes the placements subtree and one audit event; it reads no price, no status, no entitlement and
  writes none of them. A Draft or hidden package that is placed still does not show to learners (the learner storefront filters on the live row), and
  the purchase-eligibility, billing and access-grant paths never read `placements`.

## 3. Write path

`PUT /v1/admin/billing/catalog/placements` (policy `AdminBillingCatalogWrite`)

1. Body `{ expectedRevision, placements }`; stale revision is `409 catalog_presentation_conflict`, nothing written.
2. Sanitise (`CatalogPresentationDocument`), one transaction with the row lock, replace only the `placements` subtree, one `CatalogPresentation` audit event.
3. `{}` (empty placements) restores the factory placement for every package ("Restore factory placement" in the editor, behind a confirm).

Create: `POST` plan / add-on carries optional `placements`. They are validated before the row is created and written in the same transaction as the new
package (`ValidateCreatePlacements`, `ApplyCreatePlacementsAsync`); a create without placements keeps the previous default (section by product category).
Deleting a plan or add-on removes its placement entry along with its overlay entry (`RemovePackageOverlayEntryAsync`).

## 4. Admin steps (the acceptance test of brief section 04)

1. Admin > Billing > Pricing > Storefront > **Placement**.
2. Move a package: use the up / down buttons or type a position number (blank = last) in its row.
3. Show it in two sections: in the second section's "Add a package to this section" list pick it (listed under "Already shown in another section"), set its position there.
4. Remove it from one section only: **Remove** on that row (disabled while it is in just one section, so a package cannot vanish by accident).
5. Read **Review before saving**: the resulting order per changed section, "New here" badges, "was N" markers and removed items.
6. **Save placement**. Refresh `/subscriptions` or `/ai-packages`: the change is there with no build. Price, access and checkout are unchanged.
7. Draft / hidden / "No billing record" packages show a warning badge in the editor; they stay invisible to learners until the owner publishes them elsewhere.

## 5. Learner surfaces

- `/subscriptions` and `/ai-packages` both group through `groupPackagesBySection` (`lib/catalog-website-packages.ts`). A package in two sections renders twice with
  unique DOM ids (`pkg-<code>`, then `pkg-<code>--<section>`); both cards sell the same code, so there is one SKU, one cart line, one deep link
  (`?package=listening-and-reading-pro`).
- `pkg_lr_pro` carries the same £25 / six months / unlimited computer-based Listening and Reading text in both sections.
- The Capacitor and Tauri apps load the live web app, so the native apps follow the web app on its next load; no static catalogue was found in them.

## 6. Ads landing page (go.oetwithdrhesham.co.uk)

The ads page has its own model (`AdsLandingConfig`: sections `courses` / `skills` / `assessments` / `mocks`, lists per profession and format), edited at
Admin > Marketing > Ads landing page. It is **not** driven by the Placement tab.

- Built-in default (`AdsLandingService.Defaults`): `pkg_lr_pro` is now last in the `skills` list and gone from `assessments`.
- A saved config overrides the default, so migration `20270325090000_MoveLrProToIndividualSkillsAds` (data only, Npgsql only, idempotent, wrapped so it can
  never fail a deploy) moves the bundle in a stored `AdsLandingSettings` row: removed from every assessments list, appended last to every skills list that
  lacks it, audited as `ads_landing.settings_migrated`. It acts only while a saved assessments list still carries the bundle, so an admin who already
  moved it is left alone.
- "In both skill lists where available": the bundle is computer-based only (`FormatsFor("pkg_lr_pro")` = `["computer"]`), so it appears in every Computer-Based
  skills list and never in a Paper-Based one.
- **Deliberate deviation from the 1 Dec 2026 ads spec:** the cap was six cards per list. Individual Skills already held six plans, so a seventh would have been
  dropped silently. The cap is now **seven** in `AdsLandingService.MaxItemsPerList`, `components/ads-funnel/ads-landing-page.tsx` (`MAX_CARDS`) and
  `app/admin/marketing/ads-landing/page.tsx` (`MAX_VISIBLE`). Revert all three together if the owner wants six back (then one skills plan must go).

## 7. Main website (oetwithdrhesham.co.uk)

The Website repo is separate and static (Astro). It is **not** driven by the Placement tab: a placement change in the admin panel does not move a card
on the marketing pricing page, which needs a rebuild and a manual VPS pull. Edited sources (branch `feat/website-lr-pro-skill-lists`, CI
`regenerate-root.yml` rebuilds the root pages):

- `site/src/partials/pricing/main.html`: Package 69 removed from `#ai-grading-packages`, added last in `#listening-packages` (`id="pkg-lr-pro"`, priced
  from `pricing.json`) and last in `#reading-packages` (`id="pkg-lr-pro-reading"`, priced by the `<!--oet:price:Package 69-->` marker). Same deep link in both.
- `site/src/partials/ar/pricing/main.html`: the Arabic Pro row moved from `practice-packages` into the Listening and Reading tables.
- Merging the branch to `main` and the VPS pull are the owner's step.

## 8. Badge fix

Cause: `AccessText` returned a Fragment of text and `<strong>` runs. Inside the `inline-flex` meta chip each run became its own flex item, and the leading
space of `" from purchase"` is stripped from a flex item, giving "6 monthsfrom purchase" (visible on narrow screens where the chip is flex). Fix: one wrapping
`<span>`, so the chip has a single flex item and the real space survives. The stored text (`6 months from purchase`) and the validity are untouched, "6 months" stays bold.

## 9. Files

Backend: `Services/Billing/CatalogPresentationDocument.cs`, `Services/AdminService.CatalogPackages.cs`, `Services/AdminService.BillingCatalogAdmin.cs`,
`Contracts/AdminRequests.cs`, `Endpoints/Oet2026CatalogEndpoints.cs`, `Services/AdsFunnel/AdsLandingService.cs`, migration
`20270325090000_MoveLrProToIndividualSkillsAds`.
Front end: `lib/catalog-presentation.ts`, `lib/api/catalog.ts`, `lib/api.ts`, `lib/api/admin-users.ts`, `lib/catalog-website-packages.ts`,
`components/domain/catalog/access-text.tsx`, `subscriptions-catalog.tsx`, `ultimate-package.tsx`, `app/ai-packages/page.tsx`,
`components/admin/billing/{package-placement-editor,placement-picker,storefront-editor,plan-catalog-editor,addon-catalog-editor,ai-package-editor,subscriptions-packages-editor}.tsx`,
`components/ads-funnel/ads-landing-page.tsx`, `app/admin/marketing/ads-landing/page.tsx`.

## 10. Owner QA checklist (nothing below has been run)

1. Admin > Pricing > Storefront > Placement loads; move `pkg_lr_pro`, show a package in two sections, set positions, read the review, save, refresh `/subscriptions`: no deploy needed.
2. `/subscriptions` and `/ai-packages`: Listening & Reading Pro is last under Listening and last under Reading, absent from Assessment & Exam Prep, same price and deep link; one cart line when either card is added.
3. Mobile width: the access chip reads "6 months from purchase" with "6 months" bold; check on the Android and iOS apps and the desktop app.
4. A Draft package placed in a section stays invisible to learners; purchase and checkout of a placed package are unchanged.
5. Create a new package with two placements; it appears in both after refresh. Delete it: its placements go.
6. Ads page (`go.*`): Individual Skills shows the bundle last for Computer-Based professions; Assessment Packages does not; Paper-Based lists never show it; the admin Ads page accepts seven items per list.
7. After the Website branch is merged and pulled: `pricing.html` shows the bundle under Listening and Reading only; Arabic page likewise.
8. If an ads config was saved before the deploy, confirm the migration moved the bundle (audit event `ads_landing.settings_migrated`).

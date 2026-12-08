# Tutor Book "Digital edition coming soon" promotion (8 Dec 2026)

Source: owner brief "OET Mock Exams and Tutor Book - Final Implementation" v1.2, 8 Dec 2026, sections 04-05 (sections
01-03, the Mock Exams, are answered in `docs/MOCK-EXAM-CENTRE-2026-12-07.md` sections 10-12).
Status: built. **not tested - owner QA** (a staff-only harness reads the offer and makes one unpaid quote; the paid
path needs a real purchase).

## 1. What the learner sees

- Menu item **Tutor Book** with a Coming Soon pill, between Recalls and Course Materials (`/tutor-book`). The pill goes
  away by itself when the owner releases the digital edition.
- The page (`app/(learner)/tutor-book/page.tsx`) carries the brief's exact copy: badge "DIGITAL EDITION COMING SOON",
  "The Tutor Book", the headline (admin setting, default "Discover our 2026 Tutor Book"), "Reimagined. Redesigned. Going
  Digital.", "More Recall-Based Exams", "Designed for healthcare professionals preparing for the OET.", the four tiles,
  "Buy Now. Unlock Digital Access at Launch." with its paragraph, the live package price, the button
  "Buy the Tutor Book - £45" and the footer "Digital edition coming soon. Launch date to be announced."
- The price on the page and the button is the live price of the existing package `tutor-book` (TutorBook - First Edition
  2026), never a typed number.
- States: already reserved -> "Your digital access is reserved..."; already owns the Tutor Book -> "Digital access for
  earlier Tutor Book buyers will be announced separately."; offer switched off -> no buy button.

## 2. Commerce rules

- The button opens the existing **Subscriptions & Packages** page with the £45 package selected and highlighted
  (`/subscriptions?package=tutorbook-first-edition-2026&offer=tutorbook-digital`). In that mode the £25 subscriber add-on
  is hidden, and the package card's button goes to checkout with `offer=tutorbook-digital`.
- The quote endpoint validates the tag on the server (`TutorBookDigitalOffer.ValidateForQuoteAsync`) and stores it on the
  quote (`BillingQuotes.OfferCode`). Refusals: `tutor_book_offer_closed`, `tutor_book_digital_already_reserved`,
  `tutor_book_already_owned`. The tag never changes the price: no subscriber discount on the promotion.
- A **paid** order (any gateway or an approved manual payment: all go through `ApplyCheckoutCompletionAsync`) whose quote
  carries the tag and contains the `tutor-book` plan records one row in `TutorBookDigitalReservations` (unique per
  learner; `INSERT ... ON CONFLICT DO NOTHING`, so a repeat never duplicates and never fails the order). An order bought
  for another person (held for admin assignment) records nothing.
- Nothing digital opens. The reservation is locked until the owner releases the digital edition; no AI call and no
  credit is used.
- Existing access is unchanged. Earlier Tutor Book buyers are a separate owner decision (they see the "announced
  separately" line and cannot reserve through this offer).
- Prices stay in Admin > Billing > Pricing: the package £45, the subscriber add-on **£25 now** (the factory seed now says
  25, matching the brief; the live price is whatever the admin row says), **£32 is the future** subscriber price, set by
  the owner in Admin when it applies. No price is hard-coded in the page or the Buy button.
- **Live price correction (owner popup, 9 Dec 2026, close-out brief of 8 Dec 2026):** the live add-on row
  `tutor-book-addon` was still £32 (last edited 6 Nov 2026). The owner chose "Set it to £25 now"; it is set through the
  audited Subscriptions & Packages price save (a new add-on version; the Pricing > Add-ons editor refuses this row because
  it is a parent-eligibility add-on with no compatible-plan list) by phase `tutor-book-closeout` of the
  manual workflow `report-30nov-qa` (`scripts/qa/tutor-book-closeout.mjs`). The promotion page never mentions the £25 price.
- **Add-ons editor fix (9 Dec 2026):** the Pricing > Add-ons editor refused every save of this row ("Restricted add-ons
  must list at least one compatible plan code"), price included. A parent-eligibility add-on (`requiresEligibleParent` with
  an eligibility flag) is gated by `AddonEligibilityPolicy`, not by that list, so the validator now accepts an empty list
  for it (`AdminService.CatalogValidation.cs`). The later £25 -> £32 change can be made from either editor.

## 3. Admin controls (Admin > Settings > All backend tunables > Tutor Book)

| Key | Default | Meaning |
| --- | --- | --- |
| `tutor_book.promo_headline` | Discover our 2026 Tutor Book | The headline line on the promotion page |
| `tutor_book.digital_offer_enabled` | on | Off: the page shows no buy button and the server refuses the tag |
| `tutor_book.digital_released` | off | The owner's release switch. On: the Coming Soon pill goes away. Opening the digital edition itself is a separate build |

Admin > Content > Tutor Book > **Digital edition reservations** lists every reservation (learner, order, amount, date)
from `GET /v1/admin/tutor-book/digital-reservations`.

## 4. Where it lives

- Backend: `Domain/TutorBookDigitalEntities.cs`, migration `20270329090000_TutorBookDigitalOffer`,
  `Services/TutorBook/TutorBookDigitalOffer.cs`, `Services/TunableConfig/Tunables.TutorBook.cs`,
  `Endpoints/TutorBookEndpoints.cs` (`GET /v1/tutor-book/offer`, admin list), quote tag in
  `LearnerService.Checkout.cs`, reservation in `LearnerService.Fulfillment.cs`.
- Frontend: `lib/api/tutor-book-offer.ts`, `app/(learner)/tutor-book/page.tsx`,
  `components/domain/catalog/subscriptions-catalog.tsx` (offer mode), `app/checkout/review/page.tsx` (passes the tag),
  `lib/api/billing-core.ts`, `components/layout/sidebar.tsx` (menu).
- Account deletion removes the reservation with the account (generic `UserId` sweep of `UserHardDeleteService`).

## 5. Owner decisions still open

1. Whether earlier Tutor Book buyers get digital access, and how.
2. The launch date and what the digital edition opens (a separate build when the owner says so).
3. When the subscriber add-on moves from £25 to £32 (an Admin price change, no code).

## 6. Close-out purchase test (owner popup, 9 Dec 2026)

The same phase runs one simulated purchase on a disposable learner, with no money moving: the £45 quote with the
`tutorbook-digital` tag (standard package, full price, never the add-on), a private receipt upload, a manual bank-transfer
claim, an admin approval with funds confirmed, then: one locked reservation for £45 on the admin list, the learner owns
the Tutor Book, the digital edition stays locked, a second approval and a second promotion order add nothing. The learner
is purged afterwards; the £45 order record may remain, labelled as that QA run. Results: the close-out matrix
`docs/MOCK-EXAMS-TUTOR-BOOK-CLOSEOUT-2026-12-09.md`.

Defect the first run found (run 48178730648, 9 Dec 2026, fixed the same day): a promotion order paid by an approved bank
transfer granted the Tutor Book but recorded no reservation. A plan-only manual order is approved by the ordinary plan branch
of `ManualPaymentService.ApproveAsync`, which never runs the checkout completion where the reservation was written; that
branch now records it too (same idempotent writer). No real offer order existed, so nobody needed a backfill.

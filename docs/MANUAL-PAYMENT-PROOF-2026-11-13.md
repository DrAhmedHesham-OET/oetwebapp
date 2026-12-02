# Admin access panel and manual payment proof (owner brief 13 Nov 2026)

Source: `OET_Admin_Access_Manual_Payment_Requirements_2026-11-13.pdf` (ACC-01 high, PAY-02 high, PAY-03 critical).
Status: built, not tested by the agent (owner QA, see `AGENTS.md` "NO AUTOMATED QA ANYWHERE").

## ACC-01 - every package in the admin Plan panel

- Admin > People > Users > learner > Access > Subscription now opens with **All access (N)**: one card per package, add-on item,
  scholarship and enabled Sami grant (active, pending, paused, expired, revoked; expired/revoked behind one click), with name,
  state, primary badge, source (purchase / admin grant / not recorded) and its own end date. Mobile: swipe cards with a visible
  `1/N` count; from 768 px a grid. The old primary-subscription tiles stay under "Primary billing subscription".
- Data: `GET /v1/admin/users/{userId}/access/overview` (`AdminUserAccessOverview`, `AdminUsersRead`), read-only. Source is inferred
  from existing rows (completed quote / approved proof / "Package Granted" audit); an old row with none of them reads "Source not recorded".
- UI: `components/admin/users/access-plan-cards.tsx`, `lib/admin/access-overview.ts`, small edit in `app/admin/users/[id]/page.tsx`.

## PAY-02 - one locked order, every item, in every channel

- The order is the saved checkout quote (`BillingQuote.SnapshotJson` items, subtotal, discount, total, currency): immutable, never the
  cart, never the subscription's primary plan. `ManualPaymentOrder` (pure) reads it; `ManualPaymentPresenter` adds the method label,
  receiving account and the shareable message to every proof row.
- The message lists **every** item, the discount, the total with currency, the chosen method and receiving account, the transfer
  reference (only if supplied), the proof id, the order id, the learner and `Status: Pending Verification`. It is built on the server
  (`ManualPaymentOrder.BuildMessage`); the optional admin template (`support.whatsAppProofTemplate`) is honoured and, if it has no
  `{items}` placeholder, the full items block is appended.
- Same list in: the learner's WhatsApp/copy text, the learner email (templates `tpl_manual_*`, migration
  `20270314090000_ManualPaymentEmailTemplatesListItems`, only if still the seeded text), the admin in-app notification
  (`AdminManualPaymentProofSubmitted`) and the admin review screen.

## PAY-03 - method and uploaded proof are mandatory, on the server

Learner flow (`/billing/manual-payment`): choose a configured method (no default) -> upload the screenshot (progress, retry) ->
optional reference / WhatsApp number -> "I have submitted my payment" enabled only after both.

- `POST /v1/billing/manual-payments/proofs` (multipart `file`): type by magic bytes (JPG/PNG/GIF/WEBP/PDF), size cap
  (admin tunable `billing.manual_proof_max_mb`, default 10 MB), stored privately under the owner, returns `proofId`.
- `POST /v1/billing/manual-payments`: refuses with its own code a missing method (`manual_payment_method_required`), a method that is
  not an ACTIVE configured destination (`manual_payment_method_unavailable`; a bank the admin has not enabled can never be chosen), a missing or unknown
  proof (`manual_payment_proof_required` / `_not_found` / `_invalid_type` / `_too_large`), an amount that differs from the saved order
  (`manual_payment_amount_mismatch`), a closed or being-decided order. Reference and WhatsApp number are optional. Name, email and items
  come from the account and the saved order.
- One order, one live claim, under a per-order advisory lock: the same file again returns the same claim (nothing sent twice), a new
  file replaces the waiting claim (`cancelled`, audited), a paid order is closed.
- Nothing is activated by a screenshot. Admin **Approve & Activate** needs `fundsConfirmed: true` for a learner upload
  (`manual_payment_funds_confirmation_required`); **Reject / request a new proof** needs a reason (`manual_payment_reject_reason_required`)
  that the learner sees. Approval grants every purchased item exactly once through the shared completion (`IOfflineOrderFulfilment`),
  including add-ons that are not `pkg_` packages (before this change only `pkg_` add-ons were granted by an offline approval).
- Audit: `manual_payment.submitted`, `.superseded`, `.approved`, `.rejected`, `.reopened`, `.status_changed` with the full order.
- Proofs are private: the learner reads only their own (`GET /v1/billing/manual-payments/{id}/proof`), staff through the admin endpoint.
- Gateways (Fawaterak, Whop, PayPal, ...) are untouched: verified callbacks grant access and need no screenshot.

## CART-UX-04 / PAY-UX-05 - cart stays out of the way, one receipt button (handover 13 Nov 2026, "Continue Payment on Website")

Cart (`lib/cart/*`, `components/cart/*`):

- **Add to cart never opens the cart or goes to checkout.** `useAddToCart` shows a toast ("Added to cart", item name and count) with
  **View cart** and **Continue shopping**; the badge (`CartIcon`) updates from the store. Checkout starts only from **Proceed to checkout**.
- **View cart** opens the drawer on pages that mount a `CartNavButton` (they register through `registerCartDrawerHost`) and goes to `/cart` on
  pages that do not (dashboard offers), so the click can never be a no-op.
- **Continue shopping** is in the drawer (above Proceed to checkout) and on `/cart` (header link and beside the checkout button). The page the
  learner last added from is remembered per browser session (`lib/cart/continue-shopping.ts`, never the cart or checkout; fallback
  `/subscriptions`). From a storefront it just closes the drawer; from `/cart` it goes back to that page. The cart lines are never touched.
- **Loop fix.** The drawer flag was global and stayed `true` when an item was added on a page without a drawer, so the next catalogue page opened
  the cart by itself. Adding no longer sets it, and `CartNavButton` closes the drawer on every route change and on mount (mobile back, refresh).
  The drawer's checkout button no longer stays on its spinner after coming back.
- **No silent replacement.** Items are kept (1, 2, 3+; duplicate code = "Already in your cart"). Since 14 Nov 2026 a cart may hold several independent
  course packages (`docs/MULTI-PACKAGE-CART-2026-11-14.md`); the old "one course package per order" rule and its **Replace package** toast are gone.

Checkout (`app/checkout/review/page.tsx`):

- The lower "Already paid, or need a hand?" box (its upload link, its wording and its WhatsApp button) is deleted for every route, method and
  country. The receipt is uploaded from exactly one place: the "I've paid / I've transferred - upload my receipt" button inside the selected
  manual method (UK bank transfer, InstaPay, Vodafone Cash / Fawry, QNB Egypt), which opens `/billing/manual-payment` with that method in
  `?method=` already chosen. Automatic gateways (Fawaterak, Whop, Stripe, PayPal) show no manual-proof action. "Back to catalogue" now returns to
  the remembered shopping page. Verification is untouched: saved quote, mandatory uploaded proof, selected method, Pending Verification,
  admin approval.

## Duplicate payments and payment emails (owner brief 1 Dec 2026, "Payment emails and duplicate payment prevention")

Root cause: every checkout load or refresh builds a NEW quote (order id), and the payment-instructions e-mail, the receipt
rule and the gateway session were all keyed on that one order id, so a refresh re-sent the e-mail and a second order for the
same package could be paid or receipted again. The fix keys on "same candidate, same package" instead.

- **One rule (`Services/Billing/DuplicatePaymentGuard.cs`).** An order's fingerprint is its purchased items + beneficiary (never id,
  price or currency). `StatusAsync` answers `open` / `receipt_pending` / `paid` for an order and any duplicate of it inside the
  look-back window; an order opened AFTER the other one was verified is a genuine new purchase and is never blocked. Tunables
  (Admin > Settings > All backend tunables): `billing.duplicate_payment_guard_enabled` (default on), `billing.duplicate_payment_lookback_days`
  (30), `billing.payment_instructions_email_days` (7).
- **Where it applies.** Payment-instructions e-mail (`POST /v1/billing/manual-payments/initiate`: sent once per package inside the
  window, never after a receipt or payment, a fresh e-mail only for a later genuine attempt); the order status
  (`GET /v1/billing/manual-payments/order` returns `paymentState` + `coveringOrderId`, so an old e-mail link and a reopened
  checkout show "receipt received / payment received - do not pay again" instead of payment details); receipt submission
  (`payment_receipt_already_submitted` / `payment_already_received`, one candidate-wide submit lock so two siblings cannot race);
  gateway session creation (the same two codes); the abandoned-cart sweep (a cart with a later receipt is skipped).
- **Warning.** "IMPORTANT - DO NOT PAY TWICE ... If you have already transferred the payment, DO NOT pay again. Simply upload your
  payment receipt using the button below." (checkout panels, resume page, instructions e-mail). The button reads
  "I've already paid - Upload my receipt".
- **E-mails** (data migration `20270320160000_PaymentEmailsDuplicatePrevention`, an admin-edited template is never overwritten):
  instructions (do-not-pay-twice + resume button), receipt received (verification pending, no further payment, you will be e-mailed
  when verified; the ads variant says the same), payment verified (existing `manual_payment_approved` / ads `ads_payment_confirmed_setup`),
  and the buyer of an order for ANOTHER candidate now gets `manual_payment_confirmed_assignment` when the funds are confirmed.
  No payment reminder exists after a receipt: the only reminder-type mail, `cart_abandoned_24h`, is switched off and skips a cart
  whose owner later sent a receipt.
- **Online gateways** (Whop, Fawaterak, ...) are unchanged and never ask for a receipt: the gateway webhook verifies and records the
  payment once (`ApplyCheckoutCompletionAsync`, idempotent per quote) and sends the existing payment-confirmation notification.
- **Decision recorded:** quotes are NOT reused at creation (a refresh still builds a new immutable quote, as the price, coupon and
  15-minute window depend on it); duplicates are neutralised at the points above instead, which is safe for every route.

## Owner checks (not tested by the agent)

1. A 3-item cart paid by UK bank transfer: message and admin screen list all 3 items and the right total, the receipt is attached, nothing is active until Approve.
2. Missing method / missing receipt: button disabled and a direct API call is refused.
3. Admin > Settings > Payment methods: only methods switched on appear for the learner; confirm every UK bank you expect is configured
   (the three banks seeded are HSBC, Lloyds and Barclays, each UK and international).
4. Access panel on a learner with three entitlements (one admin-granted) on a phone.

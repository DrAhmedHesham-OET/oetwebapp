# Ads landing page: final payment fixes (owner brief, 2 Dec 2026)

Brief: `OET_Ads_Landing_Page_Final_Payment_Fixes.pdf` (follow-up to spec v1.2), plus the owner's request in chat for a one-time
count-up on the four trust metrics. This file records what was built, how each acceptance test (T01-T07) is met and what only the
owner can prove. **Nothing here was tested by an agent: no build, no test runner, no live payment** (owner directive 2026-10-06,
"not tested - owner QA"). Compilation is proved only by `Build images`; the live facts below come from the deploy and from the
owner's own QA.

## 1. What changed

| Brief | Change | Where |
| --- | --- | --- |
| 01 Checkout parity | The ads checkout shows Pay globally, Pay inside Egypt and UK bank transfer with every enabled method; the page-side route filter, `gateway_currency_unsupported` and `manual_payment_currency_mismatch` are gone. Catalogue display stays country based (USD fallback). | `app/checkout/review/page.tsx`, `LearnerService.Checkout.cs`, `ManualPaymentService.cs`, `AdminPaymentAlertEndpoints.cs` |
| 01 Exact payable per route | EGP for inside-Egypt methods, GBP for UK transfers (new), the gateway's charge currency for a converting gateway (Whop: GBP). Fresh live rate, rounded up (`payalerts.fx_rounding_steps`), LOCKED per order and currency in the quote snapshot (`egpPayable`, `gbpPayable`, `usdPayable`). The gateway is charged the locked figure. | `PayableAmountService.cs`, `GatewayPayable.ConversionTarget`, `GET /v1/billing/quote/{id}/payable-options` |
| 01 No stale amount | No live rate: the route is disabled with a note, the page asks again every 10 s, the server refuses (`payable_unavailable`). | `ads-checkout-notice.tsx`, `LearnerService.Checkout.cs` |
| 01 Green claim | Replaced by a neutral note: some options are paid in another currency, the exact amount is shown with each option and kept for this order. | `ads-checkout-notice.tsx` |
| 01 Emails | The receipt e-mails state "(amount transferred: ...)" in the route currency, the same locked figure as the page. | `ManualPaymentService.TransferTotalExtraAsync` |
| 02 Coupons | No orange expired-code box and no old code name or date, ever. An automatic code (link, campaign e-mail, earlier visit) that no longer applies is dropped silently (state, URL, quote) and the current price shown. A typed invalid code shows only "Invalid or expired coupon code.". `/v1/billing/campaign-coupon` returns nothing for a code that cannot start a redemption now. | `app/checkout/review/page.tsx`, `EmailCampaignEndpoints.cs`, `lib/billing/checkout-routes.ts` |
| 03 Post-payment | "Your payment is confirmed." only after trusted verification; manual: "Your payment receipt has been received." and "Pending verification by our team."; primary "Complete my registration", or "Continue to my account" for a registered customer; optional "Contact us on WhatsApp"; nothing to send or upload again. | `ads-thank-you.tsx` |
| 04 Admin notifications | Admin Panel: `AdminManualPaymentProofSubmitted` (receipts, existing) and the new `AdminOnlinePaymentVerified` (verified online payments, raised once when the alert rows are first written). Support inbox: support@oetwithdrhesham.co.uk only (code constant). WhatsApp: six template values, customer NAME only (no e-mail), status value carries `Source: Ads Landing Page | Open in Admin: <secure link>`; no receipt, no proof URL. Duplicate-safe: unique dedupe key per event and channel, notification service dedupes on the payment id. | `AdminPaymentAlertComposer.cs`, `AdminPaymentAlertService.cs`, `NotificationCatalog.cs` |
| Trust metrics | 7+, 25K+, 500+ and 24/7 count up from 0 in about 1.3 s the first time the section is 25 % in view, then stay fixed. Final values are in the server HTML (no JavaScript, crawlers and reduced motion see them); width is reserved so nothing moves. | `ads-trust-metrics.tsx` |

Unchanged on purpose: the regular Web App checkout and the apps (GBP pricing, existing EGP exception for Egypt), the secure
receipt upload, duplicate-payment prevention, activation only after verified payment AND completed registration, purchase
tracking only after verification.

## 2. Acceptance tests (release condition: screenshots or recordings, test order ids and evidence of actual delivery)

| Test | Built | Proof still needed from the owner |
| --- | --- | --- |
| T01 three categories visible and functional | Yes | Open the ads checkout in USD, GBP and EGP: three cards, every method listed, a method with no rate shows disabled. |
| T02 live FX and exact amounts match | Yes (server lock; page, instructions, e-mails read the same figure) | One order per currency: compare checkout, payment instructions page and the e-mail. Whop on an EGP order should charge the GBP figure shown. |
| T03 coupons | Yes | Open checkout with an ended code in the link and with the campaign cookie: no warning, current price. Type a bad code: only "Invalid or expired coupon code.". A valid code still applies. |
| T04 confirmation state | Yes | One authorised test online payment and one manual receipt on the ads page. |
| T05 OTP, e-mail, registration or login, activation | Unchanged logic; wording and buttons updated | New customer and an existing customer, end to end. |
| T06 real notifications on all three channels, both paths | In-app, e-mail and WhatsApp wiring built | See section 3: the WhatsApp channel needs the owner's template and numbers, and delivery must be seen on the phone. The Admin > Billing > Payment alerts log shows `sent` (provider accepted), not read. |
| T07 no duplicates | Unchanged guards plus unique alert dedupe | Refresh and repeat on the thank-you page, the receipt upload and the webhook retry. |

## 3. Owner and operations steps (cannot be done in code)

1. WhatsApp: the approved template name in `payalerts.whatsapp_template`, the admin numbers in `payalerts.whatsapp_numbers`,
   `payalerts.whatsapp_enabled` on, and the WhatsApp Cloud credentials in Admin > Settings > Messaging. The template takes SIX values in
   order: order id, customer name, product(s), amount, method, status. Suggested body (matches the brief's example):
   `New payment alert - {{6}}` / `Customer: {{2}}` / `Package: {{3}}` / `Amount: {{4}}` / `Method: {{5}}` / `Order: {{1}}`.
   Value 6 reads for example `Pending verification | Source: Ads Landing Page | Open in Admin: https://...`.
2. A real Whop and Fawaterak payment with the owner's own card (agents never enter card details).
3. Send a test alert from the Payment alerts admin screen and confirm it arrives on the phone and in the support inbox.

# Landing-page payments, admin visibility and Google measurement (owner directive of 9 Dec 2026, built 10 Dec 2026)

Source: "Landing Page Payment and Google Tracking Implementation" v2 (P0, 9 Dec 2026). Related: `docs/ADS-FUNNEL-2026-12-01.md`,
`docs/BILLING.md` sections 13, 16 and 19, and `MarketingEventSender` (the durable `mktout-*` outbox, Admin > Marketing analytics).

Status of this record: **built, not compiled, not tested, not deployed at the time of writing.** There is no CI QA and no local compute in
this repository; the first compile is the `Build images` workflow and the first behavioural check is the owner's. Sections 7 and 8 say
exactly what is and is not proven.

## 1. The incident

Customer paid USD 92.00 through Fawaterak for "Writing Crash Course + 5 Letter Assessments" (source Ads Landing Page, order
`quote-988bb7ce34d5443094201087f4dd747f`, 9 Dec 2026 18:28 UTC). The owner received the confirmation e-mail, the order was not in
Admin > Billing > Orders > Payment proofs, no Admin Panel notification was reported, and the campaign column of the e-mail was blank.

### Root cause (read from the code; production data was not inspected)

1. **The paid order had no admin row.** `LearnerService.ApplyCheckoutCompletionAsync` checks "payment verified AND account setup
   complete". A landing-page buyer has a quiet account with `AccountSetupPending = true`, so the order goes through
   `HoldForAccountSetupIfPendingAsync`, which marks the quote `ActivationHeldForSetup` and **returned before**
   `TryWriteGatewayReceiptAsync`. The gateway receipt row (`ManualPaymentRequest`, kind `gateway_receipt`) is what the Payment proofs
   tab lists, so a paid, held order existed only as a `PaymentTransaction` and a customer e-mail. It was therefore invisible by
   construction, not by a lost message.
2. **The alert pointed at the wrong place.** `AdminOnlinePaymentVerified` and the admin alert deep link opened the Payment proofs tab
   with its default `pending` status filter, which hides an online payment even when a receipt row exists.
3. **No retry for the in-app notification.** The Admin Panel notification was a fire-and-forget step; one failure meant it was never
   created, and nothing re-created it.
4. **Alert scan starvation.** The alert scan took the first 100 matching rows without excluding rows already alerted, so a backlog of old
   alerted rows could hide a new payment from the scan.
5. **Registration e-mail failures were permanent.** The notification dispatcher dedupes on (user, event, event id, template) whatever the
   status, so a `failed` log blocked every later send of the same event.
6. **Campaign blank.** The checkout stored only the UTM fields the browser had at quote time; an order from a visitor whose analytics
   consent was missing, or whose UTMs were stripped, had no campaign and no way to tell "never had one" from "lost".

## 2. What changed (backend)

| Area | Change |
| --- | --- |
| Held order receipt | `HoldForAccountSetupIfPendingAsync` now calls `EnsureHeldPaymentReceiptAsync`, which writes the gateway receipt through `ManualPaymentService.CreateGatewayReceiptAsync` (never linked to a subscription for a held order, never for the manual gateway, never fails the payment). `EnsurePaymentReceiptAsync(transactionId)` does the same for an older held order. |
| No early approval | `ManualPaymentService.ApproveAsync` refuses to approve the receipt of a held, not-yet-registered order ("confirmed, access is granted automatically when they register"), so an admin cannot grant access before registration. |
| Alerts | New alert kind `registration_pending` (paid order still waiting for the customer, tunable reminders). The scan excludes already-alerted rows (no `Take(100)` starvation) and a new step recreates a missing in-app notification for every alerted online payment (max 25 per scan, logged). Deep links for online payments go to **All orders** with the order id (`/admin/billing/orders?view=orders&tab=orders&q=<orderId>`); manual proofs keep the receipt review link. |
| Registration e-mail | `LandingOrderLedgerService.ResendRegistrationEmailAsync` uses a fresh event id (the dispatcher's dedupe would block a repeat), 2-minute manual throttle, releases the order instead when the customer already registered. `RetrySetupEmailsAsync` (called by `AdminPaymentAlertWorker`) retries held orders with no `sent` setup mail, capped and spaced by tunables. |
| Orders ledger | New `LandingOrderLedgerService` + `AdminLandingOrderEndpoints` under `/v1/admin/billing/orders-ledger`: list, summary, detail, CSV export, restricted attribution view, reconcile (preview / apply) and resend. |
| Reconcile | Finds and repairs, per order: `missing_admin_receipt`, `missing_admin_notification`, `registered_but_not_activated`, `registration_email_not_delivered` (resend only on request), and reports `duplicate_payments:n`, `amount_differs_from_order`, `ga4_purchase_failed`. Nothing is granted twice (the quote's Completed status is the guard), the original source and timestamps are untouched, one audit event `billing.landing_orders_reconciled`. |
| Attribution | `AdsAttribution` keeps `utm_id`, `ga_client_id`, `ga_session_id`, `consent_analytics`, `consent_marketing` and a separate **first-touch** set (`first_utm_*`, `first_landing`, `first_referrer`, `first_seen`, `first_gclid`/`gbraid`/`wbraid`), within the existing 4096-character cap (the expendable list drops `first_referrer` / `first_landing` first). Checkout attribution and original acquisition are separate keys; a known source is never overwritten and no campaign is invented. |
| GA4 purchase | `MarketingEventSender` (the durable `mktout-*` outbox, `transaction_id` = order id, actual currency and value) falls back to the **order-stamped** GA client id, session id and analytics consent when the buyer has no stored marketing context. A stored learner context with a client id always wins, so withdrawn consent is honoured. Meta and TikTok are unchanged. |
| Public config | `/v1/public/marketing-config` also returns `googleAdsId`. |

### Tunables (Admin > Settings > All backend tunables)

`payalerts.unregistered_after_hours` (24; 0 = off), `payalerts.unregistered_max_reminders` (3),
`payalerts.setup_email_retries` (3), `payalerts.setup_email_retry_minutes` (15), `marketing.google_ads_id` (blank = off).

## 3. What changed (frontend)

* **Admin > Billing > Orders > All orders** (`components/admin/billing/panels/landing-orders-tab.tsx`, a tab of the existing hub, no new menu entry): every
  order with customer, account linkage, order id, gateway and reference, source, campaign, product and add-ons, profession and exam format, original
  amount and currency (and the charged amount when it differs), created and paid times, receipt state, **payment status and fulfilment status as
  separate columns**, invoice, e-mail and analytics state. Filters: source (Ads Landing Page, Website, App, Web App), payment status, fulfilment
  status, gateway or method, campaign, date range, free-text search (order id, e-mail, name, gateway reference, campaign). Summary cards per currency
  (total sales, attributed, not attributed, refunds, net receipts; a paid order is counted once by its earliest verified payment, test learners and
  sandbox payments are excluded, currencies are never summed), by source and by campaign, plus "Campaign not recorded". CSV export (no click ids).
  Detail dialog with payments, receipts, customer e-mails, admin alerts, history, invoice, resend registration e-mail, "Check and repair this order".
  The default view ("Orders with a payment attempt") deliberately hides carts nobody started paying.
* Deep links that name an order (`?q=<orderId>`) and no receipt id open All orders even when they say `tab=proofs`.
* **Tracking** (`lib/marketing/tags.ts`, `components/analytics/marketing-tags.tsx`, `lib/marketing/order-attribution.ts`, `lib/api/billing-core.ts`):
  the Google Ads tag (`AW-...`, from `marketing.google_ads_id`) is configured next to GA4 and sends **no purchase of its own**; Google Consent Mode
  `ad_storage`, `ad_user_data` and `ad_personalization` follow the marketing cookie choice (they were never granted before); `page_location` keeps only
  the allow-listed campaign parameters (`utm_*`, `gclid`, `gbraid`, `wbraid`; before, the whole query was stripped so a visit that began on the app or
  the landing page reached GA4 as direct traffic); funnel events use the brief's GA4 names (`receipt_uploaded` -> `receipt_submitted`,
  `registration_completed` -> `sign_up` with method `ads_checkout`, `access_activated` -> `course_activated`; Meta and TikTok keep their own mapping);
  `trackAdsEventOnce` is also once per tab session; a consent-gated first-touch cookie (`oet_first_touch`, 90 days, `.oetwithdrhesham.co.uk`) and the
  GA client and session ids and consent are stamped on the quote at checkout.
* **18 Dec 2026 closeout (attribution and consent).** A second consent-gated cookie, `oet_session_touch` (30 days, same domain), keeps the CURRENT campaign touch so a learner who signs in and checks out inside the app (no campaign in the address bar) still carries source, medium, campaign and click ids; `withOrderAttribution` fills campaign keys only when the caller has none and only while consent exists. The order stamp now records `consent_analytics`, `consent_marketing` ('1' or '0' only when a consent choice exists, absent otherwise), `consent_ts` (the time of the choice, omitted when the cookie has none) and `consent_src`; an absent key means unrecorded, never refused and never granted. The server merges the stamp onto the learner's own quote before the gateway call (`CheckoutSessionCreateRequest.Attribution`, allow-listed keys only). The consent stamp on the order decides the purchase events; a later snapshot only matters when it records an explicit refusal AFTER the stamp. GA4 purchases carry `timestamp_micros` = the payment time and are skipped with a reason beyond `marketing.ga4_backdate_limit_hours` (70, limit 72); Meta beyond `marketing.meta_backdate_limit_hours` (160, limit 168). The historical recovery (`POST /v1/admin/marketing-analytics/reconcile-purchases`) is a preview unless `confirmApply` is sent AND `marketing.reconcile_apply_enabled` is on; it only re-queues orders with recorded consent inside those limits and lists the rest as unrecoverable.
* The browser never sends `purchase` to GA4. The only purchase is the server's, from the verified-payment transition (online) or the approved
  receipt (manual), through the durable outbox.

## 4. Where to look in the Admin Panel

`Admin > Billing > Orders` (`/admin/billing/orders?view=orders&tab=orders`). Tab **All orders** = the authoritative list; **Payment proofs** = receipt
review; **Pending fulfilment** and **TutorBook deliveries** unchanged. In-app notifications and the support@ e-mail link straight to the order.
A paid customer who has not registered shows **Payment: Paid** and **Fulfilment: Paid - awaiting registration** until they finish; access is granted
automatically on registration.

## 5. The five behaviours the brief requires, as built

1. Online payment (Fawaterak or Whop), new customer: the order is a stable quote id from checkout; the verified event marks it Paid at once; it appears
   in All orders and Payment proofs (system receipt, no file to review), the Admin Panel notification and support@ e-mail are created, the customer gets the
   confirmation with a secure "Complete your registration" link, and registration activates the order. No receipt upload is ever asked for.
2. Existing account: the same order, activated at once (no hold) through the normal completion.
3. Manual payment: unchanged contract (`docs/MANUAL-PAYMENT-PROOF-2026-11-13.md`): a claim only behind a validated method and a finished upload, receipt alert
   and acknowledgement, approve or reject with reason (rejection allows resubmission), grant once.
4. Failure isolation: an e-mail, notification or analytics failure never rolls back the payment record; each has a retry (sections 2 and 6).
5. Duplicate or delayed events: the gateway-of-record rules (`docs/BILLING.md` section 19) and the quote's Completed status make completion idempotent; a
   second verified payment on one order is reported as `duplicate_payments:n` for a refund decision, never fulfilled twice.

## 6. Reliability summary

Server-to-server webhook handling, dedupe on order id and gateway transaction id, durable analytics outbox with retry, a worker that retries the
registration e-mail and recreates a lost notification, a scan that cannot be starved, and an on-demand reconcile that can be run by an admin
(Reconcile button) or by the manual workflow below. Payment confirmed and access activated are separate states in the data and on screen.

## 7. Reconciling the 9 Dec 2026 order and the history

`landing-orders-reconcile` (manual-dispatch workflow, `scripts/qa/landing-orders-reconcile.mjs`, stored admin login) runs, in order:
`inspect` (read-only), `verify-provider` (asks Fawaterak server to server whether the payment settled; grants nothing unless the provider says it did;
idempotent), `preview`, `apply` (creates the missing receipt and Admin Panel notification, activates a customer who registered but was never activated;
`resend_registration_emails=yes` also sends the registration link). `scope=all` does the same for every paid landing-page order of the last 120 days.
It prints order ids, statuses, counts and finding codes only.

## 8. What is NOT proven

* No compile or test ran (repository rule). Everything above is "not tested - owner QA" until `Build images` and the owner's checks pass.
* Production data was not read: the root cause is established from the code path, and the order's real state (payment row, e-mail log, alerts) is read
  only when the `inspect` phase runs.
* Fawaterak was not queried by an agent; `verify-provider` does it from the server once dispatched.
* GA4 DebugView, Tag Assistant and Google Ads diagnostics need the owner's Google accounts and a live consented session; none was run.
* The seven acceptance tests of section 07 of the brief (Fawaterak new customer, Whop existing account, manual receipt incl. rejection and
  resubmission, abandoned or failed payment, duplicate or delayed webhook, registration or e-mail failure, the historical USD 92 order) need live
  gateways and test accounts. They are NOT automated here (no CI QA); the historical order is covered by section 7, the rest are the owner's manual QA.

## 9. Owner-only steps (Google and accounts)

1. GA4: enter the Measurement Protocol API secret in Marketing analytics settings and switch `marketing.ga4_server_events_enabled` on (server
   purchases send nothing until then).
2. Link the GA4 property to Google Ads and **import the GA4 `purchase` event as the one primary conversion**; mark no second purchase conversion
   primary. Turn on Google Ads auto-tagging. If a Google Ads tag is wanted on the site, paste its `AW-...` id in `marketing.google_ads_id`.
3. GA4 > Admin > Data streams > Configure tag settings > List unwanted referrals: add the payment gateway domains (Fawaterak, Whop) and
   `oetwithdrhesham.co.uk`, `app.oetwithdrhesham.co.uk`, `go.oetwithdrhesham.co.uk` so a return from checkout does not start a new session.
4. Confirm Consent Mode in Tag Assistant on the landing page, the website and the app (one GA4 stream `G-PM9X3G8S3S`, shared `_ga` cookie on
   `.oetwithdrhesham.co.uk`).

The static website (`oet-analytics.js`) was reviewed and left unchanged: it already uses the same GA4 stream, the shared cookie domain, Consent Mode v2
and passes `utm_*` and `gclid` to the app. The app's own sign-up capture keeps only `utm_*`; click ids other than `gclid` are stored by the ads funnel only.

## 10. Closeout 11 Dec 2026 (section 04 of the Final Urgent Development Closeout)

Traced by code reading (production rows of `quote-988bb7ce34d5443094201087f4dd747f` still need the read-only `landing-orders-reconcile` `inspect` and the owner's GA4 DebugView; nothing was recharged, duplicated or resent):

* **Why GA4 shows "Unassigned" for the 9 Dec order.** The order predates the stamping build (it carried no `ga_session_id`, and the old page URL had no campaign), a purchase sent through the Measurement Protocol with no matching session lands in Unassigned, and the learner's later stored browser context could replace the order's own checkout-time session. Self-referral and gateway exclusions are GA console settings (section 9.3) and are unverified. Legacy orders without a stamp stay unattributable: none is invented or back-filled.
* **Fixed in this release.** (1) A later quote request or the new pre-gateway stamp **merges** into the stored attribution (`AdsAttribution.Merge`): a request with a campaign or click id replaces the stored campaign set, a request without one keeps it and only refreshes the Google ids, consent and first-touch keys. (2) `POST /v1/billing/quote/{id}/attribution` is called by `createBillingCheckoutSession` just before every gateway redirect (best effort, own unpaid quote only). (3) The purchase uses the order's own checkout-time GA client id and session id whenever both were stamped; consent stays the learner's latest. (4) A send held for missing browser consent or client id is retried every 10 minutes for `marketing.sender_context_wait_minutes` (default 120) after payment instead of being skipped for good. (5) A refund matches the order by the gateway's own transaction id as well as the row id. (6) `gaSessionId()` falls back to any GA4 stream cookie. (7) The admin ledger tells "no campaign parameters" (`landing_only`) from "not recorded" (`missing`).
* **Still owner or evidence work.** GA4 DebugView/BigQuery proof of the sent value, currency and session id; the sent amount is the order amount and currency (not the gateway-charged payable amount: an owner decision); skipped rows from before this release are not re-queued; the Google Ads domains in the CSP only matter if `marketing.google_ads_id` is set.

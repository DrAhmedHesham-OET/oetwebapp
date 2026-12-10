# Ads sales funnel and payment conversion upgrade (owner spec v1.2, 1 Dec 2026)

Source: `OET_Ads_Sales_Funnel_Implementation_Specification_v1.2.pdf` (21 pages, incl. the pricing addendum pages 20-21).
Status: being built. Not tested by the agent (owner QA; see `AGENTS.md` "NO AUTOMATED QA ANYWHERE").

This file is the contract every part of the build follows. It records what the spec asks, the decisions taken where the
spec leaves room, and where each piece lives.

## 0. Decisions (taken by the agent, reversible)

- **One order system.** The ads page sells through the existing quote -> checkout-session / manual-payment -> fulfilment path.
  No second catalogue, ledger or payment system. Every enabled gateway and manual method appears exactly as on the web app
  because the ads funnel uses the same `/checkout/review` page and the same manual-payment page.
- **No full signup before payment (quiet account).** The visitor gives full name + email and proves the email with a 6-digit
  code (`GuestCheckoutChallenge`). On a correct code the server creates, or reuses, the learner account for that email and
  issues a normal session, so the existing authenticated checkout runs unchanged. A new account is created email-verified,
  password-less, with `LearnerRegistrationProfile.AccountSetupPending = true`, `RegistrationMethod = "ads_checkout"` and the
  chosen profession + exam format saved to the learner goal.
  - An existing **learner** account without MFA is reused after the code (the code proves the mailbox, as a reset link does).
  - An existing account with MFA, or a staff/admin/expert account, is never signed in by a code: the response says
    `requiresSignIn` and the page sends the visitor to the normal sign-in with `next` back to checkout. Nothing reveals which.
  - The reply to "send code" never reveals whether an account exists.
- **Activate only when BOTH are true** (payment verified + account setup complete). Fulfilment of an order whose learner still
  has `AccountSetupPending` records the payment (transaction completed, receipt, alerts, purchase event) but grants nothing and
  sets `BillingQuote.ActivationHeldForSetup = true`; the quote stays un-Completed. **Correction, 10 Dec 2026:** until that date the held
  branch returned BEFORE the admin receipt row (`ManualPaymentRequest`, kind `gateway_receipt`) was written, so a paid, held order was
  invisible in Admin > Billing > Orders > Payment proofs (the 9 Dec 2026 USD 92 incident). The row is now written in the held branch
  (`EnsureHeldPaymentReceiptAsync`) and the order is also listed in Admin > Billing > Orders > All orders; see
  `docs/LANDING-PAGE-PAYMENTS-AND-TRACKING-2026-12-10.md`. Completing registration
  (`POST /v1/me/account-setup`) clears the flag and re-runs the same completion for every held order of that learner exactly
  once (the quote's Completed status is the idempotency guard). Access dates therefore start at activation.
- **Secure links in emails.** A password-less customer gets a signed, time-limited link (DataProtection purpose
  `AdsFunnel.Resume.v1`, default 7 days, tunable) that opens a session only for an account that is still setup-pending.
  Accounts that already have a password use normal sign-in; the link then just opens the page.
- **Admin payment email goes ONLY to `support@oetwithdrhesham.co.uk`.** This is a hard owner rule (spec page 3 + page 18), so
  it is a code constant, not an admin field (AGENTS.md: "a hard owner rule that forbids a value is enforced by code").
  No other To/CC/BCC. WhatsApp admin alerts use the configured Meta WhatsApp Cloud credentials (Admin > Settings > Messaging)
  and an approved template; they are OFF until an admin sets the recipient number(s) and template (tunables `payalerts.*`).
- **Detection by scanning, not by editing payment code.** A background worker (`AdminPaymentAlertWorker`) scans
  `ManualPaymentRequests` (new receipt, approved, rejected, pending past the SLA) and `PaymentTransactions` (online gateway
  completed) and writes one `AdminPaymentAlerts` row per event per channel under a unique `DedupeKey`, then sends with retries.
  Nothing in the webhook / approval code paths changes, so repeated webhooks and retries can never double-alert.
- **Currency on the ads page.** Base prices stay the GBP catalogue. Display currency: admin mode `local` (detect country ->
  its supported currency -> else USD) or `usd` (everything USD). Detection order: the visitor's own choice, an edge geo header
  if present (`CF-IPCountry`), the browser time zone hint, the browser language region; nothing -> USD. Never GBP as a silent
  fallback on this page (GBP only when the visitor's country is the UK). Conversion = `FxRateService` (server side) with
  controlled rounding per currency (tunable). The checkout keeps charging what each method really charges; when that differs
  from the displayed currency the exact payable amount and currency are shown before payment, and stored (quote `Display*`,
  transaction / manual receipt `Payable*` + `FxRate`).
  **Superseded 2 Dec 2026 (owner: "no mixed currencies", "USD, never GBP" as fallback):** the ads order ITSELF is converted
  once at quote time (`LearnerService.ConvertAdsQuoteAsync`: each line with the card's rate and round-up, totals are their sums,
  the catalogue amounts and rate kept in the snapshot `adsBase`). Only currencies a live gateway charges as-is are offered
  (`AdsCurrency.ChargeableAsIsAsync`; Fawaterak USD/GBP/EUR/EGP/AED/SAR, Whop USD/GBP/EUR; 3-decimal currencies never), so
  KWD/QAR/OMR/BHD visitors see USD today. No rate at all answers `prices_unavailable` instead of GBP prices.
  **Payment routes are NOT filtered by currency (owner, 2 Dec 2026, final payment fixes, section 8).** The catalogue currency
  above is display only: the ads checkout offers every category and method, each paid route shows its own exact, locked amount.

## 1. P0 - manual payment abandonment and instant notifications (ships first, every channel)

UI (`components/checkout/manual-payment-warning.tsx`, used in `egypt-payment-methods.tsx`, `uk-bank-transfer.tsx` and
`app/(learner)/billing/manual-payment/page.tsx`):
- (Amended 1 Dec 2026, duplicate-payment brief: the heading is now "IMPORTANT - DO NOT PAY TWICE" with "If you have already
  transferred the payment, DO NOT pay again. Simply upload your payment receipt using the button below."; the button reads
  "I've already paid - Upload my receipt"; the e-mail is sent once per package, not once per refreshed order. See
  `docs/MANUAL-PAYMENT-PROOF-2026-11-13.md`, section "Duplicate payments and payment emails".)
- Large red warning ABOVE the payment details / external link / QR and ABOVE the receipt button: alert icon + strong contrast,
  "IMPORTANT - ACTION REQUIRED", "After paying, you MUST return to this page and upload your payment receipt.", steps
  "1. Pay > 2. Return > 3. Upload". Short repeat BELOW the button: "Do not skip this step. Your enrolment is not complete until
  your payment is verified." Same pattern for InstaPay, Vodafone Cash, Egyptian bank and every UK bank.
- On showing a manual method for an order, the page calls `POST /v1/billing/manual-payments/initiate {quoteId, method}`:
  the server remembers the chosen method and, once per order, emails the customer (verified email only) the order summary,
  exact payment instructions (amount + currency, payable amount when different) and a secure resume link to
  `/billing/manual-payment?quoteId=..&method=..` that keeps the same order and upload action (no new order).
- Upload accepts screenshots, JPG, PNG, PDF (already enforced by magic bytes). Upload success = "evidence submitted, pending
  verification", never "confirmed".

Admin notifications (`Services/Billing/AdminPaymentAlerts/*`):
| Trigger | Email (support@ only) | WhatsApp (when configured) |
| --- | --- | --- |
| Manual receipt submitted | "New payment receipt submitted - action required" | yes |
| Online gateway confirmed | "Payment confirmed" | yes |
| Admin approved / rejected | status update | yes |
| Pending past the SLA (default 30 min, repeat tunable) | reminder | yes |
Every message: order id, customer name + email, profession / exam format, product(s), amount + currency (and payable amount
/ currency / rate when different), method, source + campaign when known, status, timestamp with time zone, and the
authenticated admin link. Never a receipt image, OTP or other private file. Delivery log + retry + dedupe in
`AdminPaymentAlerts`; Admin > Billing > Orders shows the log with Resend.

## 2. Catalogue changes (owner-confirmed prices/terms)

- Double Special `double-special` GBP 55 (was 58; also add to `SamiOwnerFinalPrices` so "Apply SAMI" never raises it again).
- Quick Check and Exam Prep Pro: 6 months access (180 days; was 30 / 90). Existing purchases keep their dates.
- NEW add-on `pkg_lr_pro` "Listening & Reading Pro", GBP 25, 180 days, `AddonKind=ai_package`, one lot granting unlimited
  Listening AND unlimited Reading atomically (`{"package_type":"full","listening_tests":null,"reading_tests":null}`, explicit
  `AiPackageGroup`); added to every AI-package allow-list.
- TutorBook `tutor-book` GBP 45 includes 6 months of website Listening Recalls, active on confirmed payment; the printed /
  manual book is a tracked fulfilment task in the TutorBook deliveries ledger, separate from payment status. No paid
  Recalls bundle is offered with it.
- Mock exams: 1 / 3 / 5 OET Mocks planned; the ads page shows a disabled "Mock Exams - Coming soon" tab until an admin
  enables it; no price or checkout until launch.

## 3. Ads landing page (go.oetwithdrhesham.co.uk)

- Route `app/go/**` (no learner shell, public, `noindex,nofollow`). `proxy.ts` rewrites host `go.oetwithdrhesham.co.uk` path
  `/` to `/go` and sends `X-Robots-Tag: noindex, nofollow` for that host. Works today at `https://app.oetwithdrhesham.co.uk/go`.
  Owner/ops: DNS record + Nginx Proxy Manager proxy host for `go.` -> `oet-web:3000` with Let's Encrypt (not in the repo).
- Sections: hero (logo, portrait, short bio, 7+ years), why choose us, three-stage selection (profession -> exam format ->
  Courses [Full | Crash] / Individual Skills / Assessment Packages / Mock Exams - Soon), up to seven featured eligible cards per
  active list (six until 5 Dec 2026), compare any two, footer (Facebook, Instagram, TikTok, WhatsApp icons 32-40 px; exact legal copy; Privacy,
  Terms, Refund links; external links open in a new tab). No public navigation and no floating WhatsApp button.
- Deep links `?profession=&format=&category=&product=` preselect but stay editable; UTMs and click ids (`fbclid`, `gclid`,
  `ttclid`, `wbraid`, `gbraid`, `msclkid`) are carried in page state, sent with the code request and stored on the order.
- Data: `GET /v1/public/ads/landing?country=XX&tz=Area/City` (prices already converted, featured lists, labels, mocks flag).
- Checkout: name + email -> code -> verified -> quote created with `source=ads_page`, attribution, display currency ->
  existing `/checkout/review?quoteId=..&funnel=ads`.
- After payment: thank-you states (online confirmed / manual receipt received) with "Complete my registration" and
  "Already registered? Continue to my account"; the registration page prefills name, email, profession, exam format and asks
  for the remaining existing fields (mobile, exam date/status, password, consents).

## 4. Admin - Ads Landing Page Manager (Admin > Marketing > Ads landing page)

Currency display mode (Automatic local currency | USD only), section and sub-tab visibility, eligible professions / exam
formats, featured product order (max 7 per list; was 6 until 5 Dec 2026), labels (None / Recommended / Gold-Ultimate / Best value / Recall-based /
Bundle), Mock Exams OFF / Coming soon. Stored in `AdsLandingSettings` (single row), audited, effective on the next page load.
Payment queue: filters by source, date, status, method, product; receipt view; approve / reject with reason; audit; resend
notifications; activation and registration status. Since 10 Dec 2026 the authoritative list of every order, the landing page
included, is Admin > Billing > Orders > **All orders** (one row per order, payment and fulfilment as separate columns, source / campaign /
gateway filters, CSV export, reconcile and resend tools); Payment proofs stays the receipt-review queue.

## 5. Tracking

Data-layer events: `landing_page_view`, `profession_selected`, `exam_format_selected`, `view_item`, `select_item`,
`begin_checkout`, `email_verified`, `add_payment_info`, `payment_initiated`, `receipt_uploaded` (never a Purchase),
`purchase` (server only, once per verified paid order: trusted webhook or admin approval, actual amount/currency, order id),
`registration_completed`, `access_activated`. Consent-gated; no OTP, receipt or raw personal data ever goes to analytics.
TikTok pixel added beside GA4/Meta when an admin sets its id.

Server purchase events (`MarketingEventSender`, one row per order and destination in the `mktout-*` outbox, same consent gate):
- **Meta Conversions API:** when the candidate's stored consent snapshot has no `_fbc` but the order kept an `fbclid`
  (`BillingQuote.AttributionJson`), `user_data.fbc` is built as `fb.1.<quote CreatedAt in ms>.<fbclid>` (Meta's documented
  format). The click id must be trimmed, at most 500 characters, printable ASCII without spaces. Sent only when marketing
  consent is recorded, exactly like every other Meta identifier.
- **TikTok Events API** (outbox `mktout-t-p-<hash>`), switch `marketing.tiktok_server_enabled` (default off), pixel code =
  `marketing.tiktok_pixel_id`, access token = write-only secret `tiktok_events_token` (Admin > Marketing analytics >
  Connections; encrypted, never returned or logged), API version `marketing.tiktok_api_version` (default `v1.3`), test code
  `marketing.tiktok_test_event_code` (blank for live). `POST https://business-api.tiktok.com/open_api/v1.3/event/track/`,
  header `Access-Token`, body `{ event_source: "web", event_source_id: <pixel>, [test_event_code], data: [{ event: "Purchase",
  event_time, event_id: "purchase_<orderKey>", user: { external_id: sha256(learner id), email: sha256(lower-cased email),
  ttclid, ip, user_agent }, properties: { currency, value, content_type: "product", contents: [{ content_id, quantity, price }],
  order_id }, page: { url } }] }`. Success is `code == 0` in the reply (TikTok answers HTTP 200 for refused events); any other
  code is retried with the same backoff and then marked failed. Only candidates with recorded marketing consent are sent
  (otherwise skipped, no identifier leaves); test accounts and sandbox payments are skipped; refunds are not sent. The
  "Send a test event" button also sends one TikTok Purchase of GBP 1.00 with the test code (refused without one; omitted
  when TikTok is not set up). The browser TikTok Pixel deliberately sends no Purchase (`lib/marketing/tags.ts`), so the server copy is the only one;
  a browser Purchase added later must use the same `event_id` so TikTok de-duplicates it.

## 6. Owner / ops steps that cannot be done in code

1. DNS: `go.oetwithdrhesham.co.uk` -> the VPS; Nginx Proxy Manager proxy host -> `oet-web:3000`, Let's Encrypt, Force SSL.
2. WhatsApp admin alerts: an approved WhatsApp template and the admin number(s) in the `payalerts.*` tunables.
3. TikTok: the Pixel ID (`marketing.tiktok_pixel_id`). For server purchases: in TikTok Events Manager > the pixel > Settings >
   Events API > Generate access token, paste it under Admin > Marketing analytics > Connections > "TikTok Events API access
   token", put the code from Test events into "TikTok test event code", press "Send a test event", check it appears under
   Test events, then clear the test code and switch on "Send paid orders to TikTok (Events API)".
4. The release evidence the spec asks Faisal for (screenshots, test payments, inbox evidence) is owner QA.

## 7. API contract (ads funnel backend <-> frontend)

All public routes: anonymous, rate-limited (`PerUser` for reads, `AuthOtpSend` / `AuthBruteforce` for code send / verify),
JSON camelCase, errors in the existing `ApiException` shape (`code`, `message`).

1. `GET /v1/public/ads/landing?country=EG&tz=Africa/Cairo&lang=ar-EG`
```
{ currency: { mode: "local"|"usd", country: "EG"|null, countrySource: "choice"|"geo"|"timezone"|"language"|"none",
              code: "EGP", fxRate: 61.25, fallbackReason: null|"no_country"|"unsupported"|"rate_unavailable"|"usd_mode",
              supportedCountries: [{ code: "EG", name: "Egypt", currency: "EGP" }, ...] },
  professions: [{ id: "medicine", label: "Medicine" }, { id: "nursing", ... }, "pharmacy", "physiotherapy",
                { id: "other-allied-health", label: "Modified Allied Health Professions" }],
  formats: [{ id: "computer", label: "Computer-based" }, { id: "paper", label: "Paper-based" }],
  sections: [{ id: "courses", label: "Courses", visible: true, comingSoon: false,
               subTabs: [{ id: "full", label: "Full Courses" }, { id: "crash", label: "Crash Courses" }] },
             { id: "skills", label: "Individual Skills", ... }, { id: "assessments", label: "Assessment Packages", ... },
             { id: "mocks", label: "Mock Exams", visible: true, comingSoon: true, subTabs: [] }],
  lists: [{ sectionId: "courses", subTabId: "full"|null, professionId: "medicine", format: "computer",
            items: [{ code: "full-tutorbook-medicine", kind: "plan"|"addon",
                      label: null|"recommended"|"ultimate"|"best_value"|"recall_based"|"bundle" }] }],   // max 7, eligible only
  products: { "<code>": { code, kind, name, basePrice: 165, baseCurrency: "GBP", displayPrice: 209,
                          displayCurrency: "USD", accessDays: 180, professions: ["medicine"]|["all"],
                          formats: ["computer","paper"] } },
  mocks: { enabled: false, planned: ["1 OET Mock", "3 OET Mocks", "5 OET Mocks"] } }
```
Card copy (features, Best For, badges) comes from the shared catalogue presentation the web app already uses
(`lib/catalog-website-packages.ts` + the admin overlay from `/v1/catalog/pricing` `presentation`), never a second copy.

2. `GET /v1/public/ads/form-token` -> `{ token }` (signed page-load time; bot check like webinars).
3. `POST /v1/public/ads/checkout/send-code` body
   `{ fullName, email, formToken, website: "" /*honeypot*/, context: { professionId, examFormat, productCode, productKind,
     country, displayCurrency, attribution: { utm_source, utm_medium, utm_campaign, utm_term, utm_content, fbclid, gclid,
     ttclid, wbraid, gbraid, msclkid, landingPath, referrer } } }`
   -> `{ challengeId, destinationHint, expiresAt, retryAfterSeconds }`. Same reply whether or not an account exists.
   Errors: `otp_send_cooldown` (429), `invalid_email`, `invalid_name`, `bot_check_failed`.
4. `POST /v1/public/ads/checkout/resend` `{ challengeId }` -> same shape as 3.
5. `POST /v1/public/ads/checkout/verify` `{ challengeId, code }` ->
   `{ status: "signed_in", accountState: "new"|"existing", session: <AuthSessionResponse exactly as /v1/auth/sign-in returns, refresh cookie set the same way> }`
   or `{ status: "requires_sign_in", email }`. Errors: `invalid_otp_code`, `expired_otp_code`, `otp_attempts_exceeded`.
6. Quote: existing `POST /v1/billing/quote` accepts optional `source` ("ads_page"), `attribution` (object as in 3),
   `displayCurrency`, `country`; server stores `Source`, `AttributionJson`, `DisplayCurrency`, `DisplayTotalAmount`,
   `DisplayFxRate` and returns them in the quote response as `display: { currency, amount, fxRate } | null`, `source`.
7. `GET /v1/billing/quote/{quoteId}/payable-options` ->
   `{ quoteId, currency, total, display: { currency, amount, fxRate } | null,
      gateways: [{ gateway: "fawaterak", payable: { amount, currency, fxRate } | null }],
      manualMethods: [{ method: "instapay_qr_link", payable: { amount, currency, fxRate } | null }] }`
   (`payable` null = charged in the order currency).
8. `POST /v1/billing/manual-payments/initiate` `{ quoteId, method }` ->
   `{ orderId, method, payable: { amount, currency, fxRate } | null, resumeEmailSent }`.
9. `GET /v1/me/account-setup` -> `{ pending, firstName, lastName, email, professionId, examFormat, hasPassword, heldOrders }`;
   `POST /v1/me/account-setup` `{ firstName, lastName, mobileNumber, mobileCountryIso, password, examBookingStatus,
   examDate, examFormat, professionId, agreeToTerms, agreeToPrivacy, marketingEmailOptIn, marketingWhatsAppOptIn }` ->
   `{ completed: true, activatedOrders: n }`. Password rules = the existing password policy.
10. `POST /v1/public/ads/resume-session` `{ token }` -> `{ status: "signed_in", session }` | `{ status: "sign_in_required" }`.
    Emails carry `?resume=<token>` on a web-app URL; the app exchanges it on load.
11. `GET /v1/billing/payment-status?quoteId=` additionally returns `activationHeldForSetup: boolean` and treats a held order
    as paid (never "processing" forever).
12. Admin: `GET /v1/admin/ads-landing/settings` -> `{ currencyMode, config, defaults, updatedAt, updatedBy }`;
    `PUT` `{ currencyMode, config }` (validated: known codes, max 7 per list, labels from the fixed set) -> same shape.
    `config = { sections: [{ id, visible, comingSoon, subTabs: [{ id, visible }] }],
                lists: [{ sectionId, subTabId, professionId, format: "computer"|"paper"|"all", items: [{ code, kind, label, visible }] }],
                mocksEnabled: false }`.

## 8. Final payment fixes (owner brief 2 Dec 2026)

Record, acceptance table and owner-only steps: `docs/ADS-FINAL-PAYMENT-FIXES-2026-12-02.md`. In short: the ads checkout has the same
three categories and every enabled method as the regular checkout (no currency route filter anywhere); each route paid in another
currency shows a fresh, rounded-up amount locked per order and currency (EGP for Egyptian methods, GBP for UK transfers, the
gateway's charge currency for Whop); an expired automatic coupon is dropped silently; the thank-you page offers Complete my
registration / Continue to my account; every verified online payment now also raises an in-app Admin Panel notification
(`AdminOnlinePaymentVerified`) next to the support@ e-mail and the admin WhatsApp message (name only, source, secure link); the four
trust metrics count up once when they scroll into view.

## 5 Dec 2026 change: Listening & Reading Pro under Individual Skills

Owner brief "Listening & Reading Pro: storefront placement and admin controls": on this page `pkg_lr_pro` is listed under Individual Skills (last, after
the six skill plans), not Assessment Packages, in every Computer-Based list (it is computer-based only, so never in a Paper-Based list). Default in
`AdsLandingService.Defaults`; a saved config is moved by migration `20270325090000_MoveLrProToIndividualSkillsAds`. To make room the per-list cap went from
6 to 7 (`AdsLandingService.MaxItemsPerList`, `MAX_CARDS`, the admin page's `MAX_VISIBLE`). Record: `docs/PACKAGE-PLACEMENT-LR-PRO-2026-12-05.md`.

## 6 Dec 2026 change: Writing / Speaking Ultimate and Listening & Reading Pro in Assessment Packages

Owner brief "Package placement" (for Faisal, 6 Dec 2026): on this page Assessment Packages lists `pkg_writing_ultimate` and `pkg_speaking_ultimate` in the slots of Writing Pro and
Speaking Pro (the Pro products stay active and on sale elsewhere; only their listing here is removed), and `pkg_lr_pro` (GBP 25, six months, Listening and Reading) moves from Individual Skills
back into Assessment Packages, last, once per list, in every Computer-Based list of every profession (`FormatsFor("pkg_lr_pro")` keeps it out of Paper-Based lists). Individual Skills is back to six
products. Default in `AdsLandingService.Defaults`; a saved config is moved by migration `20270326090000_PlaceUltimatesAndLrProInAssessmentsAds` (Pro -> Ultimate in the same slot, bundle appended to
Computer/all-format lists with room, removed from skills lists; idempotent, no billing or access row touched). Supersedes the 5 Dec 2026 placement above for `pkg_lr_pro` only.
Card copy for the two Ultimates is the existing catalogue copy (`lib/catalog-website-packages.ts`); no catalogue, price or entitlement changed.

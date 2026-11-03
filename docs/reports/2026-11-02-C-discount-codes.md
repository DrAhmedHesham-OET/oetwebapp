# Report C: Admin discount codes (Part C, owner handover 2 Nov 2026)

Status: **implemented in code, not tested - owner QA.** Nothing in this report has been run. Every row in section 9 is "NOT RUN - owner QA".

## 1. What was built

An admin-managed discount-code engine. An administrator creates, schedules, publishes, pauses, resumes, stops, duplicates, deletes and reports on a campaign from the Admin Panel, with no developer needed. The server is the only authority for eligibility, status, schedule, usage limits and the final price, on every payment route.

### Where it is (exact menu paths)

- **Admin Panel > People & Billing > More > "Marketing: Discount codes"** (page `/admin/marketing/discount-codes`). Ctrl/Cmd+K also finds it by "discount", "coupon", "promo" or "black friday".
- A campaign page is `/admin/marketing/discount-codes/<code or id>`; `/admin/marketing/discount-codes/new` is the create form.
- **Admin > People & Billing > Pricing > Coupons** is now a short pointer to the same workspace, and the old `/admin/billing/coupons/<code>` address redirects to the campaign page. There is one editor only.
- Permissions are the billing ones the coupons always used: opening needs Billing read; saving and the lifecycle buttons need Billing catalog write (the API enforces it).

### Files

Backend (`backend/src/OetLearner.Api`):

| File | Role |
|---|---|
| `Services/Billing/CouponEngine.cs` (new) | The one set of rules, pure functions: effective status, schedule/status checks with precise messages, per-line eligibility, the three discount modes, decimal-safe rounding |
| `Services/Billing/BillingCouponLedger.cs` (new) | Database side of redemptions: reserve once per buyer, give back stale reservations, finish on payment (always), void on refund, record the amount collected |
| `Services/Billing/LondonTime.cs` (new) | Europe/London helper (GMT/BST, DST-safe), modelled on `CairoTime` |
| `Services/Billing/CouponCampaignMeta.cs` (new) | Purpose and owner stored in the existing `VariantMetadataJson` bag (no new column) |
| `Services/TunableConfig/Tunables.BillingCoupons.cs` (new) | The admin-editable settings (section 8) |
| `Services/AdminService.DiscountCodes.cs` (new) | Lifecycle actions, product picker data, campaign list with KPIs, detail, audit trail |
| `Services/AdminService.DiscountCodeReports.cs` (new) | Evidence-grade report, breakdowns (typed `DiscountReportSummary`), failed-attempt counts, CSV and Excel export |
| `Services/AdminService.DiscountCodeSummaryPdf.cs`, `Services/DiscountCampaignSummaryPdf.cs` (new) | The one-campaign PDF summary (section 12) |
| `Services/Billing/CouponAttemptAudit.cs`, `Services/LearnerService.CouponAttempts.cs` (new) | Records a refused code entry as an audit event (section 12) |
| `Services/AdminService.CatalogValidation.cs`, `AdminService.BillingCatalogAdmin.cs`, `AdminService.BillingCatalog.cs`, `AdminService.BillingOps.cs` | Validation of the new fields and modes, create/update, atomic reservation accepts Scheduled, case-insensitive redemption filter |
| `Services/LearnerService.Quotes.cs` | Quote pricing now calls the engine; idempotent reservation; no stacking with a price test; per-line detail and coupon snapshot |
| `Services/LearnerService.Fulfillment.cs`, `LearnerService.Billing.cs` | A settled payment always finishes the redemption and records the amount collected; coupon edits no longer count as drift |
| `Services/Billing/ManualPaymentService.cs` | Submitted amount must equal the server quote; approval always leaves an Applied redemption and records the collected amount |
| `Services/Billing/RefundService.cs` | A full refund voids the redemption |
| `Services/Billing/CartService.cs`, `PromoCodeService.cs` | The old cart promo route no longer prices anything; the public "validate" answer uses the same status rules |
| `Services/Marketing/MarketingExportWriter.cs` | Two small generic writers (`CsvRows`, `XlsxRows`) reused by the report export; both take optional extra sections (the Failed attempts section/sheet) |
| `Domain/Enums.cs`, `Domain/BillingEntities.cs`, `Contracts/*` | New statuses and mode, wider columns, optional quote-line fields |
| `Endpoints/AdminBillingOpsEndpoints.cs` | New routes under `/v1/admin/billing/discount-codes` (including `report/summary-pdf`) |
| `Services/LearnerService.cs`, `LearnerService.Checkout.cs`, `Program.cs` | One optional constructor parameter, the two quote call sites now go through the recording wrapper, and one DI line for the recorder (section 12) |
| `Data/Migrations/20270302100000_DiscountCodeEngine.cs` + snapshot | Column widening only (section 7) |

Frontend: `app/admin/marketing/discount-codes/page.tsx` and `[id]/page.tsx`; `components/admin/marketing/discount-codes/*` (form, UK date-time field, product picker, report, shared helpers); `lib/api/admin-discount-codes.ts` (re-exported from `lib/api.ts`); registry and permission entries; the checkout page (`app/checkout/review/page.tsx`) and its types.

## 2. Admin guide: daily operation

All steps are in Admin Panel > People & Billing > More > Marketing: Discount codes.

**Create a campaign**
1. Press **New discount code**.
2. **Campaign:** type the **Code** (for example `BLACK`; spaces are refused, capitals do not matter), a **Campaign name**, optionally a **Purpose** and **Campaign owner** (blank owner = you) and internal notes.
3. **Discount:** pick exactly one of **Percentage off**, **GBP amount off** or **Set a final price**, then the value. A worked GBP 100 example updates as you type.
4. **Eligible products:** choose **All products**, or **Selected products only** and tick them in the picker. The picker lists the live catalogue (every profession variant is its own row), grouped and searchable, with "select everything shown in this group". Choosing "Selected" with nothing ticked is refused; it never turns into "all".
5. **Schedule (UK time):** type start and end as a date and a time. The zone label beside each entry says **GMT or BST** for that exact moment, and the hint shows the UTC instant it is stored as. Leave a date empty for "no start" (live as soon as published) or "no end". An end time of 23:59 stays valid through the last second of that minute.
6. **Limits:** most uses in total, most uses per candidate, and a minimum basket (all optional, blank = none).
7. Press **Save as draft** (nothing is live) or **Save and publish** (goes live now, or at the start time if that is in the future, shown as Scheduled).

**Publish, pause, resume, stop** (buttons in the campaign header, each asks to confirm and writes an audit entry with your name)
- **Publish** a draft. **Pause**: new uses stop at once. **Resume**: back on its schedule and limits. **Stop**: ends the campaign now (cannot be switched back on; duplicate it to run the campaign again).
- **Duplicate** copies products, mode, value, limits and notes into a new **draft** with no schedule (code `<CODE>-COPY`); set new dates and publish.
- **Delete** removes a code nobody used; a used code is **archived** instead so orders and reports keep their record.
- **Edit** the Details tab at any time. Every save starts a new immutable version (the **Versions** button lists them). A code can be renamed until a buyer has used it.

**Inspect usage and export**
- The campaign page shows uses, confirmed orders, discount given and net sales.
- **Report** tab (per campaign) and **Report (all campaigns)** tab on the list: search and filter by date (UK days), status, product, profession, payment method, buyer or order; **Download CSV** / **Download Excel** (information block lists filters, UK time zone, generation time and how a sale is counted; a **Failed attempts** section at the end of the CSV and a **Failed attempts** sheet in the Excel file count refused code entries by reason).
- **PDF summary** (campaign Report tab only): a one-to-two page PDF with the campaign's terms (mode, products, schedule in UK time with GMT/BST, status, limits and use counts), the redemptions, gross, discount given and net revenue for the chosen dates, the top products and the failed code attempts by reason. It uses the filters last applied, exactly like the CSV and Excel buttons.
- **Refused attempts** tile (campaign page, next to uses, orders, discount and net sales) and the **Failed code attempts** card on the Report tab: refused entries of this code counted by reason, plus an "Unknown codes" count (typed codes that match no campaign).
- **History** tab: every create, edit, publish, pause, resume, stop, duplicate and delete with the admin and UK time.

## 3. The BLACK worked example

Campaign: code `BLACK`, selected **Full Courses** only, **27 Nov 2026 00:00** to **30 Nov 2026 23:59**, Europe/London. In late November the UK is on GMT, so these are the same clock times in UTC; the code is stored as start `2026-11-27T00:00:00Z` and end `2026-11-30T23:59:59.999Z`.

| Mode | Value | A GBP 100 Full Course shows | Saving |
|---|---|---|---|
| Percentage off | 20% | Original GBP 100.00 / Coupon BLACK applied (20% off) / You save GBP 20.00 / **Pay GBP 80.00** | 20.00 |
| GBP amount off | GBP 15 | Original 100.00 / Coupon BLACK applied (GBP 15.00 off) / You save 15.00 / **Pay 85.00** | 15.00 |
| Set a final price | GBP 72 | Original 100.00 / Coupon BLACK applied (final price GBP 72.00) / You save 28.00 / **Pay 72.00** | 28.00 |

- A product that is **not** selected (for example a Writing add-on added to the same basket) keeps its price; only the Full Course line is reduced. The order summary shows the strike-through original, the saving and the payable amount per line.
- A basket with only unselected products is refused with `coupon_not_applicable` and the total is **not** reduced.
- Before 27 Nov 00:00 the code answers "This code starts on 27 Nov 2026 00:00 GMT (UK time)"; after 30 Nov 23:59:59 it answers "This code ended on ..." (`coupon_expired`).
- A fixed amount is shared across the eligible lines in proportion and can never take a line below GBP 0. A final price only ever lowers a unit price (a final price above the list price saves nothing and the code is refused with `coupon_no_saving`).

## 4. How each payment route gets the discounted total

The quote (`GET /v1/billing/quote`) is priced once, on the server, and stored with the discounted `TotalAmount`. Every route then uses that stored total, never a number from the browser:

| Route | What carries the discounted total |
|---|---|
| Stripe / PayPal (`PaymentGatewayService`) | `CreatePaymentIntentRequest.Amount = quote.TotalAmount` |
| Whop | the same request amount, rounded to 2 dp, as the plan's initial price |
| Fawaterak and Egypt methods | the same amount (with the gateway's own currency conversion applied afterwards) |
| UK bank transfer / InstaPay / Vodafone Cash / proof | the page pre-fills `quote.totalAmount`; the **server now refuses a proof whose amount or currency differs from the quote**, and approval books the quote's total |
| Webhooks | the existing order-binding check compares the provider-reported amount with the quote total before fulfilment |
| Receipts, invoices, entitlements | built from the same quote total; an invoice-evidence check already compares invoice, quote and payment amounts |

The quote snapshot keeps: original line prices, per-line discount and payable amount, discount mode and value, eligible product codes, code and version, the saving, the payable total, and (after payment) the amount actually collected with its method and whether it matched the quote.

## 5. Edge cases

- **Code expires or is paused mid-checkout.** A committed quote is honoured for its normal window (Admin > Settings > All backend tunables > "Quote validity", 15 minutes by default); the buyer is never charged more than the quote they saw. A **settled payment is always honoured**, even if the code was edited, paused or stopped since (the old "billing_quote_snapshot_drift" refusal for coupon changes is removed). After the window a new quote is needed and the code is re-checked.
- **Page refresh or expiry with a code that no longer applies.** The order is re-priced without the code and a warning says which code was dropped and why. If a re-quote at the moment of paying comes back **higher**, checkout stops and shows the new total instead of charging it.
- **Repeated Apply taps / two tabs.** One reservation per buyer and code: a new quote replaces the buyer's own open reservation, so the per-candidate limit never fails against the buyer's own tap, and uses are not multiplied.
- **Concurrent redemption.** The total limit is one atomic `UPDATE ... WHERE RedemptionCount < limit` under a coupon row lock (Postgres); the SQLite/in-memory fallback is kept.
- **Abandoned checkouts.** An unpaid reservation is given back when its quote has been expired for the "Discount code: give back unpaid uses after" time (120 minutes by default), so abandoned carts cannot use up a limit. A payment that still arrives is honoured and takes a use again.
- **Bank transfer.** The 15-minute reservation of a bank-transfer quote can lapse before an admin approves days later; approval now always produces an Applied redemption and records the collected amount.
- **Refunds.** A full refund (admin or provider webhook) marks the redemption **Voided** and frees its use; refunded, incomplete (priced but not paid) and given-back uses are listed in reports but never counted as confirmed sales.
- **One code at a time.** The quote takes one code; `IsStackable` is ignored (stored false); a running price test is not applied on top of a code; the old cart promo route can no longer add or stack codes.
- **Case and spaces.** Codes are matched trimmed and case-insensitively everywhere (checkout, duplicate check, report filter). Two codes differing only by case cannot be created.

## 6. What was fixed (the 13 gaps)

1. Eligibility is now per line item, with an explicit All / Selected choice; an add-on or the buyer's current plan can no longer make a whole basket eligible.
2. New "Set a final GBP price" mode (a unit price per selected product, only lowers).
3. Start and end are entered as UK date and time with GMT/BST label and UTC hint (`lib/domain/local-time.ts`, plus `LondonTime` on the server).
4. Statuses Draft, Scheduled, Active, Paused, Expired (and Used up/Archived) with effective status computed from the clock and usage.
5. No stacking: stackable flag ignored, no price test on top of a code, cart promo route closed.
6. Report, CSV/Excel export, duplicate, purpose and owner fields, and a full audit trail (create, edit, publish, pause, resume, stop, duplicate, delete/archive).
7. Offline/bank transfer: the submitted amount is validated against the server quote and the collected amount is recorded.
8. A settled payment is never refused for coupon drift.
9. Idempotent reservation; approval (online and offline) always produces an Applied redemption.
10. Case-insensitive handling everywhere; the redemption "voided" state is no longer shown as "pending".
11. Default currency is GBP (was AUD) in the form and the old helper.
12. The checkout page now tells the buyer why a code was dropped.
13. Refunds void the redemption.

## 7. Database change

One hand-written migration, `20270302100000_DiscountCodeEngine`: widens `BillingCoupons` and `BillingCouponVersions` plan/add-on code lists from 2048 to 8192 characters and `BillingQuotes.SnapshotJson` from 4096 to 16384. Widening never loses data. The new statuses (Scheduled, Paused) and mode (final price) are new values of existing integer columns; purpose and owner live in the existing `VariantMetadataJson`. The model snapshot was updated to match. Not run against a database.

## 8. Admin settings added

Admin > Settings > All backend tunables > Billing:
- "Discount code: give back unpaid uses after" (default 120 minutes, 1 to 10080).
- "Discount code report: most rows in an export" (default 20000, 100 to 200000).
- "Discount code: record refused attempts" (on/off, default on; key `billing.coupon_failed_attempt_logging`).
- "Discount code: one refused-attempt record per learner, code and reason every" (default 10 minutes, 1 to 1440; key `billing.coupon_failed_attempt_window_minutes`).

## 9. Platform note

The Android, iOS, Windows and macOS apps load the remote web origin, so the checkout, the quote and every rule above reach them when the web release deploys; there is no native code to rebuild. A stale or offline client cannot bypass anything: the server re-validates the code, schedule, eligibility and price on every quote and on checkout, and pause/stop block new uses everywhere at once. Per-platform proof (app version, route, screenshots) is still the owner's QA to supply; store rollout status is not changed by this work.

## 10. Owner test procedure

Result column is "NOT RUN - owner QA" for every row. Use real accounts and a test product.

| ID | Scenario | Steps | Expected | Result |
|---|---|---|---|---|
| C-01 | Activation on UK time | Create BLACK (20%, selected Full Course, start tomorrow 09:00 UK time), Save and publish | Shows Scheduled; before 09:00 UK time checkout says "starts on ... (UK time)"; at 09:00 it works | NOT RUN - owner QA |
| C-02 | Product selection | Apply BLACK to a selected Full Course, then to a non-selected product alone, then to a basket of both | Selected line reduced; non-selected alone is refused (`coupon_not_applicable`) with the total unchanged; in the basket only the selected line is reduced | NOT RUN - owner QA |
| C-03 | Time boundary, before and after | Apply 1 minute before start, 1 minute after start, at the end minute, 1 minute after end | Refused before start and after end; works from start through the last second of the end minute | NOT RUN - owner QA |
| C-04 | GMT/BST edge: spring forward | Enter start 28 Mar 2027, 01:30 | The field refuses it: that time does not exist in the UK | NOT RUN - owner QA |
| C-05 | GMT/BST edge: label and instant | Enter 29 Jun 2027 12:00 and 27 Nov 2026 12:00 | Labels show BST and GMT; hints show UTC 11:00 and 12:00 | NOT RUN - owner QA |
| C-06 | Percent mode | 20% on a GBP 100 product | Original 100 / Coupon applied / You save 20 / Pay 80 | NOT RUN - owner QA |
| C-07 | GBP amount mode | GBP 15 off GBP 100; then GBP 500 off GBP 100 | Pay 85; second pays 0, never negative | NOT RUN - owner QA |
| C-08 | Final price mode | Final price 72 on GBP 100; then final price 150 | Pay 72, save 28; second refused `coupon_no_saving` | NOT RUN - owner QA |
| C-09 | Mixed basket | Final-price code, basket of selected course plus unselected add-on | Only the course unit price changes; basket total is the sum of lines | NOT RUN - owner QA |
| C-10 | Total limit under concurrency | Limit 1, two accounts press Apply/pay at the same moment | Exactly one gets it; the other sees "usage limit reached" | NOT RUN - owner QA |
| C-11 | Per-candidate limit | Limit 1 per candidate, same account pays then tries again | Second try refused (`coupon_user_limit`); tapping Apply twice before paying does not fail | NOT RUN - owner QA |
| C-12 | Pause and resume | Pause a live code; try it; resume it | Paused code refused (`coupon_paused`); after Resume it works on its schedule | NOT RUN - owner QA |
| C-13 | Stop now | Stop a live campaign | Refused immediately; Stopped in History; cannot be resumed | NOT RUN - owner QA |
| C-14 | Quote honoured, then refused | Get a quote, pause the code, complete payment inside 15 minutes; then start a new checkout | First payment settles at the quoted total; new checkout refuses the code | NOT RUN - owner QA |
| C-15 | Payment settles after the code changed | Quote, edit/stop the code, pay | Payment is fulfilled (no "snapshot drift" error), redemption Applied | NOT RUN - owner QA |
| C-16 | Gateway: card | Pay with the card/Stripe route | Gateway amount, receipt, webhook and invoice equal the discounted total | NOT RUN - owner QA |
| C-17 | Gateway: PayPal | Pay with PayPal | Same | NOT RUN - owner QA |
| C-18 | Gateway: Whop | Pay with Whop | Same | NOT RUN - owner QA |
| C-19 | Gateway: Fawaterak / Egypt methods | Pay with Fawaterak or an Egypt method | Same (gateway conversion aside) | NOT RUN - owner QA |
| C-20 | UK bank transfer | Choose UK bank transfer with BLACK, upload proof, admin approves | Proof amount must equal the discounted total; a changed amount is refused; approval gives access and an Applied redemption with the collected amount recorded | NOT RUN - owner QA |
| C-21 | Proof amount tampering | Edit the amount in the manual-payment link | Submit refused: "The amount must match your order total" | NOT RUN - owner QA |
| C-22 | Bank transfer approved late | Approve a bank-transfer order more than 15 minutes after the quote | Redemption is Applied; discount and total unchanged | NOT RUN - owner QA |
| C-23 | Refund | Fully refund a discounted order | Redemption Voided; excluded from confirmed sales in the report | NOT RUN - owner QA |
| C-24 | Incomplete payment | Start checkout with the code and abandon it | Report shows "Not paid yet" (later "Given back"); not counted as a sale | NOT RUN - owner QA |
| C-25 | Audit and exports | Create, edit, pause, resume, stop, duplicate; download CSV and Excel | History lists every action with admin and UK time; export has date, product, discount, code, order ID, status and the information block | NOT RUN - owner QA |
| C-26 | Repeat taps and tampered payloads | Press Apply many times; resend the checkout request with another price or coupon | Total never stacks or changes; a mismatched quote or coupon is refused (`quote_mismatch`) | NOT RUN - owner QA |
| C-27 | Duplicate | Duplicate an old campaign | New draft, no schedule, code `<CODE>-COPY`; set dates and publish | NOT RUN - owner QA |
| C-28 | Case-insensitive code | Create `black` while `BLACK` exists; apply ` black ` at checkout | Creation refused as duplicate; checkout accepts it | NOT RUN - owner QA |
| C-29 | Dropped code message | Open checkout from a link with an expired code | Warning names the code and the reason; the price shown is the full price | NOT RUN - owner QA |
| C-30 | No stacking | Try to add a code through the old cart promo route | Refused: "Enter your discount code on the checkout page" | NOT RUN - owner QA |
| C-31 | Existing coupons | Open an existing percentage or fixed coupon from before | Listed, unchanged, still works; empty product list shows All products | NOT RUN - owner QA |
| C-32 | Platforms | Repeat C-06 and C-16 in the website, web app, Android, iOS, Windows and macOS apps | Identical discounted total and gateway amount on each; record platform, build and screenshots | NOT RUN - owner QA |
| C-33 | PDF summary | Open a campaign with at least one confirmed sale, Report tab, press **PDF summary** (try with and without a date range) | A one-to-two page PDF: name, code, mode, products, schedule in UK time with GMT/BST, status, limits and use counts, redemptions, gross, discount given, net revenue, top products, failed attempts, date range; the figures equal the Report tab, the CSV and the Excel file for the same filters | NOT RUN - owner QA |
| C-34 | Refused attempts are recorded | With a test learner, enter a mistyped code, a paused code, a not-yet-started code, an expired code, a code on a product it excludes, a code with an unmet minimum, and (for a limited code) one past its total and per-candidate limit | Each is refused exactly as before; the campaign page shows the **Refused attempts** tile and the Report tab lists them by reason; the mistyped code is counted only under "Unknown codes" | NOT RUN - owner QA |
| C-35 | Refused attempts are rate-limited | Press Apply with the same refused code 10 times in a row | One record for that learner, code and reason (not 10); after the window (default 10 minutes) a further attempt is recorded again; a 70-character garbage code is never recorded | NOT RUN - owner QA |
| C-36 | Refused attempts in the exports | Download CSV and Excel for a campaign that has refused attempts | CSV ends with a "Failed attempts" section (reason, reason code, attempts, total, unknown codes); Excel has a "Failed attempts" sheet with the same rows | NOT RUN - owner QA |
| C-37 | Recording switch | Switch "Discount code: record refused attempts" off, refuse a code, switch it on | Nothing new is recorded while off; the quote itself is unchanged either way | NOT RUN - owner QA |

## 11. Known limitations and open decisions

- **Behaviour change for old coupons:** a coupon restricted to certain plans no longer discounts an unrelated add-on in the same basket (that was the leak). A coupon with an empty product list still means All.
- **A buyer who pays on two separate quotes** with a single-use-per-candidate code can use it twice, because a settled payment is always honoured. Reservation, not payment, enforces the limit.
- Refused code entries are recorded only from the learner quote route (`GET /v1/billing/quote`) and the checkout re-quote, both signed in. The anonymous public validate route (`POST /v1/promo-codes/validate`, used only by the legacy cart page) is not recorded, because an unauthenticated caller could flood the table with endless distinct codes. Refused attempts are counted as attempts, not keystrokes: the same learner, code and reason is recorded at most once per window (10 minutes by default), and a quick double-tap in two processes at the same instant can leave two rows.
- Refused attempts are matched to a campaign by the typed code text (trimmed, lower case) at the time the report is read, so attempts typed before a campaign existed count for it once it does. They are counted by date only: the status, product, profession, payment-method and search filters do not apply to them.
- An end time saved from this form is stored to the last second of its minute (23:59 means 23:59:59). A legacy exact end time re-saved from the form is extended by those seconds.
- Editing a live campaign's price terms is allowed (each edit is a new version, and redemptions keep the figures they were priced with); the alternative of locking terms after the first use was not chosen.
- Prices are GBP. A code's currency is stored but a mismatch with the order currency is not enforced for old AUD-labelled coupons, so they keep working as before.
- Nothing was compiled, run or tested here.

## 12. PDF summary and failed attempts (added 3 Nov 2026)

Both are schema-free (no migration, no model-snapshot change). Nothing here was compiled, run or tested: not tested - owner QA.

### PDF campaign summary

- **Route:** `GET /v1/admin/billing/discount-codes/report/summary-pdf` (Billing read, like the CSV/Excel routes). Query: `couponId` (required: a campaign id or code) plus the same optional filters as the report (`dateFrom`, `dateTo`, `status`, `product`, `profession`, `paymentMethod`, `search`). Without `couponId` it answers `400 discount_code_required`.
- **Content (A4, one to two pages):** campaign name and code, discount mode and offer, eligible products (all, or the selected products by name, first 30 then "and N more"), start and end in UK time with GMT/BST, effective status, total uses against the total limit, per-candidate limit, minimum order, the report period and filters, then per currency: redemptions, confirmed orders, gross sales, discount given and net revenue (plus what is not counted as a sale), the top five products, and the failed code attempts by reason with the unknown-code count.
- **Same numbers by construction:** it calls `LoadDiscountReportAsync` and `SummariseDiscountReport` (the loader and summary the Report tab and the CSV/Excel export use; `SummariseDiscountReport` now returns the typed `DiscountReportSummary`, whose JSON is unchanged) and `LoadDiscountFailedAttemptsAsync`. QuestPDF Community licence and the built-in Lato font, set up exactly as in `InvoicePdfService`.
- **Button:** "PDF summary" beside Download CSV / Download Excel on a campaign's Report tab (not shown on the all-campaigns report), via `downloadDiscountCodeSummaryPdf` in `lib/api/admin-discount-codes.ts` (same blob-download helper as the CSV button).

### Failed attempts

- **Audit action:** `discount_code.attempt_failed`, resource type `DiscountCode`, resource id = the typed code (trimmed, lower case, at most 64 characters), actor id = the learner id, actor name `learner`. The existing `AuditEvents` table is used. Details JSON: `{"reason":"coupon_paused","code":"black","learnerId":"...","productCodes":["..."],"occurredAtUtc":"2026-11-03T10:00:00Z"}` (at most 10 product codes).
- **Reasons recorded** (the quote's refusal error code): `coupon_not_found` (unknown code), `coupon_inactive` (draft or archived), `coupon_not_started`, `coupon_expired`, `coupon_paused`, `coupon_exhausted` (total usage limit), `coupon_user_limit` (per-candidate limit), `coupon_not_applicable` (product not eligible), `coupon_minimum_not_met`, `coupon_no_saving`. The list and the plain labels live in `CouponAttemptReasons` (`Services/Billing/CouponEngine.cs`).
- **Where it is decided:** the refusal stays decided where it always was (`CouponRules.CheckWindow` and the quote). `LearnerService.BuildBillingQuoteRecordingRefusalsAsync` (new file `LearnerService.CouponAttempts.cs`) wraps the quote builder, and the two callers in `LearnerService.Checkout.cs` (the quote route and the checkout re-quote) call it. A `coupon_*` `ApiException` passes through unchanged and is handed to `ICouponAttemptAudit` (`Services/Billing/CouponAttemptAudit.cs`, a singleton registered in `Program.cs`). `LearnerService.Quotes.cs` was not touched.
- **Never breaks or slows a quote:** the recorder never throws (any failure is logged without the typed text and swallowed). It writes through its **own scope and database context**, so the half-finished quote that was refused (for example an unsaved draft subscription) can never be saved by it, the record survives the request failing, and it is not part of the quote's transaction.
- **No flooding:** a typed code longer than 64 characters, empty, or holding control characters is never stored. The same learner, code and reason is recorded at most once per window: first an in-memory check (so a tap loop costs no database work), then the table (covers a restart and the other deployment slot).
- **Tunables** (Admin > Settings > All backend tunables > Billing): `billing.coupon_failed_attempt_logging` (on/off, default on) and `billing.coupon_failed_attempt_window_minutes` (default 10, 1 to 1440).
- **Report:** `GET /v1/admin/billing/discount-codes/report` now returns `failedAttempts` (`recording`, `total`, `byReason[]`, `unknownCodes`, `truncated`, `note`); the CSV has a trailing "Failed attempts" section and the Excel file a "Failed attempts" sheet (reason, reason code, attempts, a total row and an unknown-codes row); the PDF has a "Failed code attempts" table. Matching to a campaign is by the normalised typed code; attempts for codes that match no campaign appear only in the "Unknown codes" count (a count for the same dates across all codes, not listed by text). Only the date filter applies. Counted from the newest rows up to the existing export limit ("Discount code report: most rows in an export").
- **Campaign page:** a "Refused attempts" tile next to uses, confirmed orders, discount given and net sales, and a "Failed code attempts" card on the Report tab.

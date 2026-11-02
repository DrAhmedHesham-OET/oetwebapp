# Marketing analytics and conversion tracking - handover (owner brief 1 Nov 2026)

Status: built and shipped in stages; **not yet tested end to end** (no automated QA exists by owner directive; the owner and the test accounts below do the click-through). Nothing in this file is a pass result.

## 1. One-page architecture

```
Meta ad -> oetwithdrhesham.co.uk (static site)            app.oetwithdrhesham.co.uk (Web App)
            GA4 + Meta Pixel after consent                  GA4 + Meta Pixel after consent (same shared cookie)
            campaign tags added to links to the app  --->   first touch saved at sign-up (LearnerRegistrationProfile)
                                                            consent + _fbp/_fbc/_ga snapshot -> POST /v1/marketing/context
payment (Whop / Fawaterak / manual, verified by the backend)
   -> PaymentTransaction completed, amount > 0   (the ONLY definition of a sale)
   -> MarketingEventSender (every 5 min, from the ledger): Meta Conversions API + GA4 Measurement Protocol
   -> Admin > Marketing analytics: 16 reports, CSV / Excel / PDF, Export All ZIP
```

Files: backend `Services/Marketing/*`, `Endpoints/AdminMarketingAnalyticsEndpoints.cs`, `Endpoints/MarketingTrackingEndpoints.cs`, `Services/TunableConfig/Tunables.Marketing*.cs`; Web App `lib/consent.ts`, `lib/marketing/tags.ts`, `components/analytics/*`, `components/admin/marketing/*`, `app/admin/marketing-analytics`; website `assets/js/oet-analytics.js`, `assets/js/oet-cookie-consent.js`, `contact.php`, `.htaccess`.

GTM is deliberately **not used** (the brief allows a documented alternative): tags are first-party code, consent-gated, with the same data-layer contract, so there is no third container to own, secure or keep in step with the code. A container can be added later by pasting its ID; the event names below are the stable mapping.

## 2. Account inventory (no secrets here)

| Asset | State on 1 Nov 2026 |
| --- | --- |
| Google Analytics 4 | Account "OET with Dr. Hesham" (404559204), property "OET Website" (549793570), web stream "My website" (15432141747), measurement ID `G-PM9X3G8S3S`, receiving traffic. One stream serves the site and the Web App. |
| Google Tag Manager | None exists; not needed. |
| Meta Business portfolio, Pixel / dataset | Portfolio "Oet with Dr- Ahmed Hesham" (2824872231189926; people: owner and Dr Faisal Maqsood with full access, two with partial). Dataset "OET Website and App" created 2 Nov 2026, ID `1870691390955366`, connected to the OET ad account 932475982500706, portfolio-wide automatic Conversions API connection left off. Domain `oetwithdrhesham.co.uk` is added and **not yet verified** (meta tag is in the website source; it counts once the website is pulled on the server). Conversions API access token not yet created. Other datasets: `wacrmdrfaisal` (app) and a WhatsApp one. |
| Whop, Fawaterak | Live webhooks exist. Sandbox / test credentials not yet supplied. |

## 3. Sale definition (hard rule)

A sale is a `PaymentTransaction` with status `completed` (or later `refunded` / `disputed`) and `Amount > 0`, outside the tester list and not a `_sandbox_` reference. Free access, admin grants, extensions, credits, 100% coupons, "Mark as Fulfilled" and a browser event never create or change such a row, so they can never be a sale or a sent Purchase. Paid time is the payment's last update (the table has no paid-at column). The same order is keyed once everywhere: `purchase_<order key>` (Meta event id, GA4 transaction id = order key), outbox row id `mktout-<dest>-<kind>-<hash>`.

## 4. Event dictionary

| Action | GA4 | Meta | Sent by | Consent |
| --- | --- | --- | --- | --- |
| Page shown (once per route; routes with email/token in the query are skipped) | `page_view` (+ `page_type` on the site) | `PageView` | browser | analytics / marketing |
| Course or package shown | `view_item` | `ViewContent` | browser (site course pages, checkout review) | analytics / marketing |
| New account created | `sign_up` | `CompleteRegistration` | browser, before leaving the form | analytics / marketing |
| Existing account signs in | `login` | none | browser | analytics |
| Contact form really delivered (`sent=1&v=1`) | `generate_lead` | `Lead` | browser (site) | analytics / marketing |
| WhatsApp link clicked | `click_whatsapp` (intent only, never a lead) | none | browser (site) | analytics |
| Payment session started | `begin_checkout` | `InitiateCheckout` | browser, once per order | analytics / marketing |
| Verified paid order | `purchase` | `Purchase` | **server only for GA4**; Meta from the server AND the return page with the same event id (Meta de-duplicates) | analytics (GA4), marketing (Meta) |
| Recorded refund | `refund` | none | server | analytics |

The browser never sends the GA4 purchase, so it cannot be counted twice. A candidate with no stored consent (or no GA client id for GA4) is skipped and counted as "skipped" in the reconciliation report: server delivery is never a consent bypass. Withdrawing consent erases the stored identifiers on the next page load and stops later sends.

## 5. Reports and exports

Admin > People > More > Marketing analytics (`/admin/marketing-analytics`). Reports 00-16 (Overview, Traffic, Attribution, Registrations, Leads, Engagement, Funnel, Abandonment, Sales, Refunds, Reconciliation, Packages, Trends, Channels, Data health, Spend, Orders ledger). Each downloads as CSV, Excel and PDF; Export All makes one ZIP (CSV + Excel per report, `All_Reports.pdf`, `Executive_Summary.pdf`, `Data_Dictionary.pdf`, `Export_Manifest.json` with SHA-256 per file). Every file states report version, date range, date basis, timezone Africa/Cairo, filters, generated time, freshness, attribution model, exclusions and the access level. GBP and EGP are never added. GA4 and Meta figures (sessions, clicks, spend, CPA, ROAS) show `N/A (not connected)`, never zero.

Two levels, enforced on the server: **internal** (owners and admins with `billing:read`; adds the order-level ledger report) and **agency** (everyone else with `marketing:analytics_read` and `marketing:analytics_export`; aggregated only, no order ids, names, emails or phone numbers). A new admin role preset, **Marketing Analyst**, holds only those two permissions. Downloads are generated per request and streamed `no-store`; there is no stored file or link, every export is audited (`marketing_analytics.export`, `marketing_analytics.export_all`), and CSV cells starting with `= + - @` are neutralised.

## 6. Settings (all editable in the admin, none in code)

Admin > Marketing analytics > Connections and test accounts (system admins): GA4 measurement ID, Meta Pixel ID, Meta test event code, internal tester accounts, the two server-event switches (both **off** until set), and the two write-only secrets (Meta Conversions API token, GA4 API secret). More in Admin > Settings > All backend tunables, area "Marketing": sender interval, lookback, attempts, export row limit, longest range, abandoned-after hours, Graph API version.

## 7. Known limitations (do not present these as done)

- Website sessions, users, page views, WhatsApp clicks and enquiry counts come from Google Analytics and are `N/A` in reports until a read-only GA4 Data API connection is added. Enquiries are stored by the website, not the Web App database.
- Meta ad spend, CPA and ROAS need the Meta ad account or imported spend.
- Whop and Fawaterak refunds made in their dashboards are not recorded automatically; record them in Admin > Billing so net revenue is right. The Whop `pay_*` id lives only in webhook history (kept 180 days).
- Whop webhook secret is optional in the integration (the provider lookup verifies when it is missing) and Fawaterak signs invoice ids, not the paid status; both are verified by the provider lookup / reconciliation worker today and are not changed here.
- Paid time is an approximation (section 3). A delayed GA4 purchase older than 72 hours is counted when it arrives, not on the original day.
- Native Android/iOS/desktop apps are excluded (separate workstream); the tag code is skipped there.
- Website policy wording is updated in the source; the root pages need the "Regenerate root pages" workflow and a VPS pull. Legal/privacy review of the wording is still the owner's call.

## 8. Meta steps for the owner (one time)

1. Sign in to Facebook in Chrome, open business.facebook.com > Business settings > Data sources > Datasets (Pixels) > Add > name it "OET Website and App" > create. Copy the numeric ID.
2. Admin > Marketing analytics > Connections: paste the ID into "Meta Pixel (dataset) ID" > Save.
3. In Events Manager > the dataset > Settings > Conversions API > Generate access token. Paste it into "Meta Conversions API access token" > Save secret.
4. Events Manager > Test events: copy the test code into "Meta test event code" > Save. Switch on "Send paid orders to Meta". Make one test purchase with a tester account; the event must appear under Test events as `Purchase` once (browser and server de-duplicated). Clear the test code before real ads.
5. Business settings > Brand safety > Domains > add `oetwithdrhesham.co.uk` and verify (DNS TXT record or meta tag).
6. Google: Analytics Admin > Data streams > your stream > Measurement Protocol API secrets > Create; paste into "Google Analytics API secret"; switch on the GA4 server events switch.

## 9. UAT matrix (all NOT YET RUN)

Original scenarios 01-26 and export tests EX01-EX15 of the brief stay open. Method: use accounts listed in "Internal tester accounts", Whop sandbox and Fawaterak test mode, then check the Marketing analytics reports, Meta Test Events and GA4 DebugView; save redacted screenshots and the exported ZIP. EX05-EX10 and EX13-EX15 can be checked from the files alone.

## 10. Operating guide

- New course or SKU: nothing to do; reports key on the plan code (`BillingQuote.PlanCode`).
- Rotate a secret: paste a new value in Connections (the old one is replaced; the audit row records only the name).
- A purchase is missing in Meta/GA4: Reports > 10 Payment reconciliation shows sent / skipped (no consent) / waiting / failed; "Send due events now" runs one pass.
- Roll back: blank the Pixel ID (browser Pixel off), switch both server-event switches off, or blank the GA4 ID; checkout and access are untouched because tracking only reads the ledger.

# Checkout payment-routes incident - 25 Oct 2026 (P0)

Owner brief: `URGENT_FIXING_THE_PAYMENT_PROBLEM.pdf` (25 Oct 2026). Status: fixed in code and shipped through `pnpm run ship`; **not tested - owner QA** (no CI QA exists, owner directive 2026-10-06).

## What the owner saw

Two phone recordings showed checkout limited to **Card & wallet - Whop (MAIN) and Fawaterak**: no *Pay globally* / *Pay inside Egypt* headers, no InstaPay / Vodafone Cash, no UK bank transfer. One screenshot showed the full layout but "This order could not be prepared" next to "Your account already has Tutor Book access". The admin had just set Whop = MAIN, Fawaterak = secondary.

## Verified root cause

1. **The card-only picker is a product branch, not a priority effect.** `app/checkout/review/page.tsx` computed `isAiPackageCheckout` (a pure `addon_purchase` whose codes all start `pkg_`: Quick Check, Exam Prep Pro, OET Mastery, Listening / Reading / Writing / Speaking Starter-Standard-Pro, AI Speaking credits, 1/3/5 Full Mocks) and passed it as `hideOfflineRoutes` to `CheckoutPayRegion`, which then returned **only** the gateway picker. That is exactly the recorded state ("Card & wallet" legend, Whop MAIN + Fawaterak, nothing else). The branch dated from the 24 Aug 2026 Master Catalogue "Flow B: instant access only" rule; the 21 Oct gateway-layout release merged both regions' gateways into that picker, which made it look new.
2. **The priority change was clean and is not the cause.** Read-only production query: `PaymentGatewayToggles` global = whop (order 10, MAIN), fawaterak (20), stripe/paypal off; Egypt gateways all off; one audit row `billing.payment_gateways.layout_saved` at 09:05 UTC 25 Oct with exactly that order. Plain courses, bundles and carts (plan + package) rendered all routes; only pure `pkg_` purchases lost them. Quotes created at 09:07-09:11 UTC the same morning include both kinds.
3. **Backend agreed with the hiding.** `ManualPaymentService.SubmitAsync` rejected any proof for a `pkg_` order ("activated instantly online and cannot be purchased via bank transfer or payment proof"), and `ApproveAsync` could only fulfil a *plan*: even a plan + package cart approved offline would have granted the plan and silently dropped the package.
4. **"This order could not be prepared" is shown whenever the quote is null.** `loadQuote` set `quote = null` on *any* error: a duplicate-purchase block (`tutor_book_already_owned`), a mistyped coupon (`coupon_*`), or a failed expiry refresh each produced the same generic message under a duplicate red banner.
5. **Silent failures.** A failed gateway-list request was swallowed (`catch { return [] }`) and looked identical to "no gateways". The service worker cached `/v1/billing/payment-gateways` (network-first with a 24 h offline fallback), so a stale list could decide what a PWA/app user sees.

## What changed

| Layer | Change |
| --- | --- |
| Shared model | New `lib/billing/checkout-routes.ts`: three categories **always** offered for every product - *Pay globally*, *Pay inside Egypt*, *UK bank transfer*. Gateway priority controls order + the preselected (MAIN) gateway inside a category only. |
| UI | `CheckoutPayRegion` renders all three category cards from the model (`hideOfflineRoutes` deleted). UK bank transfer is its own category, open by default. The WhatsApp proof card shows for every product. |
| Gateway lists | Per-region load with one retry; a failure shows "We couldn't load the card payment options - Try again" and never hides the other categories. An empty list says card payment is unavailable and points to Egypt / UK transfer. |
| Order errors | Entitlement restrictions (`tutor_book_already_owned`, `addon_already_owned`, `no_eligible_parent`, `addon_ineligible`, `addon_incompatible`, profession blocks) get a dedicated explanation screen: nothing was charged, no order created, ways forward. Genuine failures show the real reason, a Try again button, the catalogue and WhatsApp - with every payment category still visible. A bad coupon is shown beside the coupon field and keeps the prepared order; a failed expiry refresh keeps the order and retries after 15 s (no request loop). |
| Offline payment for packages | `ManualPaymentService`: proofs for `pkg_` orders are accepted (a quote is required). On approval the order runs the **same completion as an online payment** via `IOfflineOrderFulfilment` (`LearnerService.FulfillApprovedOfflineOrderAsync`): package credits, access dates, invoice (`Source = ManualProof`), notifications. Add-on-only orders are finished there; a plan + package cart does the shared completion first and then the ordinary plan approval. A completed manual `PaymentTransaction` bound to the quote total is recorded and linked to the learner's proof row (no duplicate admin row). A cancelled quote is revived by an admin approving real money; the catalogue-drift check is skipped for admin-approved offline payments. |
| Service worker | `CACHE_VERSION` v11 purges cached lists; gateway lists, offline method details and quotes are never cached (`CHECKOUT_CONFIG_API`). |
| Monitoring | `PaymentGatewayCatalog` logs a warning when gateways are switched ON in a region but none is configured. |
| Regression protection | `checkoutRouteFailures` in `scripts/deploy/verify-pipeline-contract.mjs` (run by `pnpm run pipeline:check`, the `guards` job and `ship:gate`) fails the build if the page / component branch on the product, if `hideOfflineRoutes` returns, if a category is decided by a gateway name / MAIN / priority, if the catalogue's live list reads `IsPrimary`, if offline package payments are refused again, or if the service worker caches gateway lists. Plus the admin **Checkout self-check** (below). |

## Regression coverage - how it is delivered under the no-CI-QA rule

The brief asks for automated checkout tests that block releases. The repository's owner directive (2026-10-06 / 2026-10-08) forbids test runners and test code anywhere, mechanically enforced. The protection is therefore delivered as (a) a **static source guard** that is part of `ship:gate` and the build `guards` job (no test runner) and (b) an **on-demand, admin-only server self-check** - Admin > Billing > Payments > Gateways > *Run checkout self-check* (`POST /v1/admin/billing/checkout-self-check`, `CheckoutSelfCheck`). It runs the real `PaymentGatewayCatalog.LiveInOrder` rule over **both priority configurations** (Whop first / Fawaterak first) and proves: same gateways, MAIN follows priority, Egypt list untouched, switching the MAIN off promotes (not removes) the next gateway, one unconfigured gateway drops only itself, `AiPackageOrderPolicy` tells add-on-only / cart / plain-plan orders apart, offline fulfilment is wired, and the live gateway lists plus active Egypt and UK offline methods are present. It writes nothing, calls no provider, never runs on a schedule or in CI. If the owner wants real vitest/Playwright suites, the 2026-10-06 directive must be lifted by the owner first.

## Owner QA checklist (manual)

Test with a new and a returning account, on web (desktop + mobile), the installed PWA, Android, iOS, Windows, macOS (all load the live web app):

1. Products: a Full / Ultimate course, a bundle, The Tutor Book, a Writing / Speaking / Listening / Reading package, a Quick Check.
2. For each: all three category cards show; the Global card lists the gateways in the admin's order with MAIN preselected. Flip the order in Admin > Gateways (Whop first, then Fawaterak first) and confirm only the order / default changes.
3. Pay inside Egypt: InstaPay / Vodafone / QNB details, then "I've paid - upload proof" opens the proof page with the order attached. UK bank transfer: HSBC / Lloyds / Barclays, inside UK and international, then upload.
4. Submit a proof for a *package*, approve it in Admin > Billing > Orders & Payments, and confirm the package credits / access appear for the learner exactly as after a card payment, once only.
5. A learner who already has Tutor Book opens a Tutor-Book-bundled course: the "You already have Tutor Book access" screen, not an order error.
6. A wrong coupon: message beside the field, order and routes unchanged.
7. Run the self-check on the Gateways page: expect no failures.

## Rollout and monitoring

- Web / PWA and API ship together through `Build images` -> `Deploy production`; verify with `https://app.oetwithdrhesham.co.uk/api/health`, `https://api.oetwithdrhesham.co.uk/health/ready` and the serving image tag (the SHA in `VERIFICATION.md`).
- Native shells (Android / iOS Capacitor, `server.url` = the production web app; Windows / macOS Tauri splash that opens the same site) load the live web app, so this fix reaches every installed build with the web deploy and the service-worker v11 purge. No store submission is needed; no package or bundle id changed.
- Monitoring: filter API logs for `Checkout: region ... has gateways switched ON ... but none is configured`; watch `checkout_session_failed` / `payment_gateway_error` rates and `ManualPaymentRequests` in `pending` older than a day; run the self-check after every gateway change.
- Not verifiable by the agent without a logged-in learner: before / after screenshots. The "before" state is the recorded card-only picker; "after" is the three-category layout described above.

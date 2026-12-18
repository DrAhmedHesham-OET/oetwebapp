# Billing Module — Canonical Reference

> Status: living document. Owner: Billing slice.
> Last reviewed: 2026-05-10.

This document is the canonical reference for the OET Prep billing subsystem.
It describes the runtime architecture, the data model, the state machines that
govern lifecycle transitions, the invariants the system must preserve, the
provider integration boundary, the RBAC surface, and the PII / retention
policy. It is the contract between the billing slice owners and every other
subagent / human contributor.

If a behaviour described here is not yet implemented, record the gap against
the owning slice. Do **not** silently weaken this document to match
current code — fix the code or escalate.

## Known v1 limitation: sponsor billing is heuristic-attributed

The sponsor billing read model in `SponsorService.ComputeBillingAsync`
attributes any **completed** `PaymentTransaction` row whose `LearnerUserId`
matches a learner inside an **active** sponsorship window
(`Sponsorship.CreatedAt..RevokedAt ?? now`) to that sponsor. This is a
**heuristic for the v1 launch** (decision recorded 2026-05-10), not a true sponsor-paid
invoice link. Practical implication:

- If a sponsored learner pays for an upgrade themselves while a sponsorship
  is active, that spend currently shows on the sponsor's billing surface.
- If a sponsorship is revoked retroactively, transactions inside the prior
  active window remain attributed to the sponsor.

The post-v1 follow-up is a `SponsorshipId` foreign key (or a `payer_type`
column) on `PaymentTransaction`, populated from Stripe metadata at checkout.
Until then, the heuristic is intentionally simple and locked down by
`SponsorBillingReadModelTests` (5 cases) plus `SponsorContractTests` (2
shape locks).

---

## 1. Architecture

### 1.1 End-to-end flow

```mermaid
flowchart LR
    Learner[Learner / Sponsor UI]
    QuoteSvc[QuoteService<br/>price snapshot]
    Checkout[CheckoutSession<br/>provider-managed]
    Provider[(Payment Provider<br/>Stripe-shaped)]
    Webhook[/webhook receiver/]
    SubSvc[SubscriptionService]
    Entitlement[EffectiveEntitlementResolver]
    AiQuota[AiQuotaService]
    Wallet[WalletService<br/>+ ledger]
    Audit[(BillingEvent<br/>+ AuditEvent)]

    Learner -->|POST /v1/billing/quote| QuoteSvc
    QuoteSvc -->|persist BillingQuote<br/>snapshotJson| Audit
    Learner -->|POST /v1/billing/checkout| Checkout
    Checkout -->|create session| Provider
    Provider -->|hosted checkout UI| Learner
    Provider -->|signed event| Webhook
    Webhook -->|verify + dedupe| SubSvc
    SubSvc -->|upsert Subscription / Invoice| Audit
    SubSvc -->|grant credits| Wallet
    SubSvc -->|recompute| Entitlement
    Entitlement --> AiQuota
    Entitlement -->|effective grants| Learner
```

### 1.2 Component responsibilities

| Component | Responsibility | Key file (.NET) |
| --------- | -------------- | --------------- |
| QuoteService | Builds an immutable `BillingQuote` snapshot from current catalog versions, resolves coupon, computes totals. | `Services/LearnerService.Billing.cs` |
| Checkout orchestrator | Mints provider session, persists `CheckoutSessionId` + `IdempotencyKey` on the quote. | same |
| PaymentGatewayService | Provider abstraction: signature verification, deduplication, normalised event surface. | `Services/PaymentGatewayService.cs` |
| SubscriptionService | Applies normalised events: subscription create / renew / cancel, invoice create. | `Services/LearnerService.Billing.cs` |
| WalletService | Credit balance + ledger. Single source of truth for credits. | `Services/WalletService.cs` |
| RefundService | Issues refunds, writes reversing wallet entries, records `BillingEvent` / `OrderRefund`. | `Services/Billing/RefundService.cs` |
| DisputeService | Tracks chargeback lifecycle in `PaymentDispute`, freezes entitlement when configured. | `Services/Billing/DisputeService.cs` |
| EffectiveEntitlementResolver | Composes plan + active add-ons + wallet + temporary grants into the resolved entitlement set. | `Services/EffectiveEntitlementResolver.cs` |
| AiQuotaService | Maps entitlement to AI feature quotas; consulted by the grounded AI gateway. | `Services/AiQuotaService.cs` |

---

## 2. Source-of-truth table

Billing is intentionally multi-tier: catalog rows are mutable for admin
ergonomics, but everything that affects money flows through immutable
versioned snapshots.

| Question | Authoritative source | Notes |
| -------- | -------------------- | ----- |
| What plans / add-ons / coupons currently exist? | `BillingPlan`, `BillingAddOn`, `BillingCoupon` (current rows) | Mutable. Admin CMS surface. **Never** referenced for past money movement. |
| What were the exact terms when the customer paid? | `BillingPlanVersion`, `BillingAddOnVersion`, `BillingCouponVersion` | Immutable. Created on every catalog publish. Referenced by id from `BillingQuote`, `Invoice`, `PaymentTransaction`. |
| What did the learner agree to at checkout? | `BillingQuote.SnapshotJson` + `PlanVersionId` / `AddOnVersionIdsJson` / `CouponVersionId` | Immutable post-create. Quote is the legal contract surface. |
| What is the active subscription state? | `Subscription` (latest row per user) | Mutable status field; transitions are append-only via `BillingEvent`. |
| What did the customer actually pay and when? | `Invoice` + `PaymentTransaction` | Append-only. `Invoice.Status` may transition (`Paid` → `Refunded`) but amounts are never edited in place. |
| What is the credit balance and history? | `Wallet.CreditBalance` + `WalletTransaction` ledger | Balance is a cached projection of the ledger. Ledger is append-only and authoritative. |
| Did we already process this provider event? | `PaymentWebhookEvent.GatewayEventId` (unique index) | Replay-safe. `PayloadSha256` detects payload tampering between retries. |

---

## 3. Data model

### 3.1 ER overview

```mermaid
erDiagram
    BillingPlan ||--o{ BillingPlanVersion : "publishes"
    BillingAddOn ||--o{ BillingAddOnVersion : "publishes"
    BillingCoupon ||--o{ BillingCouponVersion : "publishes"

    BillingPlanVersion ||..o{ BillingQuote : "referenced by"
    BillingAddOnVersion ||..o{ BillingQuote : "referenced by"
    BillingCouponVersion ||..o{ BillingQuote : "referenced by"

    BillingQuote ||--o| CheckoutSession : "mints"
    CheckoutSession ||--o{ PaymentWebhookEvent : "emits (provider-side)"
    PaymentWebhookEvent ||--o{ PaymentTransaction : "produces"

    PaymentTransaction ||--|| Invoice : "settles"
    PaymentTransaction ||..o{ WalletTransaction : "credits / refunds"

    Invoice }o--|| Subscription : "billed against"
    Subscription }o--|| BillingPlanVersion : "priced from"
    Subscription ||--o{ SubscriptionItem : "has"
    SubscriptionItem }o--|| BillingAddOnVersion : "priced from"

    Wallet ||--o{ WalletTransaction : "ledger"
    BillingCoupon ||--o{ BillingCouponRedemption : "tracks"

    BillingEvent }o..|| Subscription : "audit"
    BillingEvent }o..|| BillingQuote : "audit"
```

> `CheckoutSession` is **not** a local entity — it lives in the payment
> provider. Its identifier is persisted as `CheckoutSessionId` on the quote,
> the payment transaction, the invoice, and (where applicable) the coupon
> redemption. This enables exact reconciliation without storing duplicate
> session state locally.

### 3.2 Field-level pointers

Catalog: [`backend/src/OetLearner.Api/Domain/AdminEntities.cs`](../backend/src/OetLearner.Api/Domain/AdminEntities.cs#L284)
(BillingPlan / BillingPlanVersion).

Catalog versioning + quote + redemption + webhook events:
[`backend/src/OetLearner.Api/Domain/BillingEntities.cs`](../backend/src/OetLearner.Api/Domain/BillingEntities.cs#L1).

Subscription / Invoice / Wallet:
[`backend/src/OetLearner.Api/Domain/Entities.cs`](../backend/src/OetLearner.Api/Domain/Entities.cs#L592).

---

## 4. State machines

### 4.1 Subscription

```mermaid
stateDiagram-v2
    [*] --> Pending: quote accepted
    [*] --> Trial: trial granted
    Trial --> Active: trial converted
    Trial --> Expired: trial ended
    Pending --> Active: invoice.paid
    Pending --> Expired: checkout_expired
    Active --> PastDue: renewal_failed
    PastDue --> Active: renewal_succeeded
    PastDue --> Suspended: dunning_exhausted
    Suspended --> Active: admin_reactivate / payment_recovered
    Suspended --> Cancelled: admin_cancel
    Active --> Cancelled: user_cancel / admin_cancel
    Active --> Expired: term ended
    Cancelled --> [*]
    Expired --> [*]
```

### 4.2 Invoice

```mermaid
stateDiagram-v2
    [*] --> Open: created (quote -> checkout)
    Open --> Paid: provider charge.succeeded
    Open --> Void: cancelled before charge
    Paid --> Refunded: full refund
    Paid --> PartiallyRefunded: partial refund
    Paid --> Disputed: chargeback opened
    Disputed --> Refunded: dispute lost
    Disputed --> Paid: dispute won
    Refunded --> [*]
    Void --> [*]
```

### 4.3 Wallet top-up

```mermaid
stateDiagram-v2
    [*] --> Initiated: POST /v1/wallet/top-up
    Initiated --> AwaitingPayment: checkout session minted
    AwaitingPayment --> Credited: webhook charge.succeeded
    AwaitingPayment --> Failed: webhook payment_failed / expired
    Credited --> Reversed: refund_processed
    Credited --> [*]
    Failed --> [*]
    Reversed --> [*]
```

### 4.4 Refund

```mermaid
stateDiagram-v2
    [*] --> Requested: admin or learner trigger
    Requested --> Approved: policy check passes
    Requested --> Rejected: policy check fails
    Approved --> Processing: provider refund call
    Processing --> Completed: provider success
    Processing --> Failed: provider failure
    Completed --> [*]
    Rejected --> [*]
    Failed --> Requested: manual retry
```

### 4.5 Dispute

```mermaid
stateDiagram-v2
    [*] --> Opened: provider dispute event
    Opened --> EvidenceSubmitted: admin uploads evidence
    EvidenceSubmitted --> Won: provider rules in our favour
    EvidenceSubmitted --> Lost: provider rules against us
    Opened --> Lost: timeout / no response
    Won --> [*]
    Lost --> [*]
```

---

## 5. Invariants

Each invariant must be protected by at least one named test. Where a test
does not yet exist, flag it against the owning slice.

| # | Invariant | Protecting test |
| - | --------- | --------------- |
| I1 | A `BillingQuote` is immutable after creation; price recompute requires a new quote. | `BillingQuoteImmutabilityTests.QuoteFieldsAreFrozenAfterCreate` (slice H, planned) |
| I2 | A `Subscription` always references a `BillingPlanVersion`, never a mutable `BillingPlan`. | `SubscriptionVersionPinningTests.SubscriptionPinsPlanVersion` (slice H) |
| I3 | An `Invoice` always references the same versions snapshotted on its source `BillingQuote`. | `InvoiceQuoteParityTests.InvoiceMatchesQuoteSnapshot` (slice H) |
| I4 | `PaymentWebhookEvent.GatewayEventId` is unique; replays are no-ops. | `PaymentWebhookIdempotencyTests.DuplicateEventIsIgnored` (slice B/H) |
| I5 | Webhook payload hash (`PayloadSha256`) for a given `GatewayEventId` cannot change between retries. | `PaymentWebhookIntegrityTests.PayloadHashCannotChange` (slice B/H) |
| I6 | A coupon cannot be redeemed beyond `UsageLimitTotal` even under concurrency. | `CouponRedemptionConcurrencyTests.OverRedemptionIsRejected` (slice C/H) |
| I7 | `Wallet.CreditBalance == sum(WalletTransaction.Amount)` per wallet, always. | `WalletLedgerInvariantTests.BalanceMatchesLedgerSum` (slice A/H) |
| I8 | Wallet writes use a row-level lock (or optimistic concurrency token) so concurrent debits cannot drive balance negative. | `WalletConcurrencyTests.DoubleSpendIsRejected` (slice A/H) |
| I9 | Refunds never delete `WalletTransaction` rows — they append a reversing entry. | `RefundLedgerTests.RefundAppendsReversingEntry` (slice A/B/H) |
| I10 | A `CheckoutSession` id appears on at most one settled `Invoice`. | `CheckoutDoubleSettlementTests.SessionSettlesOnce` (slice D/H) |
| I11 | Coupon eligibility / minimum-subtotal is evaluated against the quote snapshot, not against current catalog rows. | `CouponEligibilityVersioningTests.UsesSnapshotPricing` (slice C/H) |
| I12 | Subscription state transitions originate from a normalised webhook event or an admin action; never from inferred timer-only logic. | `SubscriptionTransitionAuditTests.EveryTransitionHasBillingEvent` (slice D/H) |

---

## 6. Provider integration boundary

The system is **gateway-agnostic** but **Stripe-shaped**: the abstraction
exposes the union of capabilities Stripe and PayPal provide today, and any
new provider must be written behind `IPaymentGatewayService`.

### 6.1 Outbound

* `CreateCheckoutSession(quote, idempotencyKey)` — must return a provider
  session id and a hosted-checkout URL. The idempotency key is the quote id
  prefixed with the gateway code; replays return the existing session.
* `CreateRefund(paymentTransactionId, amount, reason)` — synchronous result;
  asynchronous confirmation arrives via webhook.

### 6.2 Inbound (webhooks)

| Concern | Rule |
| ------- | ---- |
| Signature | Verified against the gateway's documented HMAC scheme **before** any fulfilment. A gateway whose signing secret is missing or unreadable rejects every delivery (fail closed; only the Development sandbox, which `Program.cs` refuses elsewhere, is excepted). Failure: HTTP 400, and the **rejected delivery is persisted** as a `PaymentWebhookEvents` row (`VerificationStatus = 'failed'`, the error text, the payload hash and no payload body; `ProcessingStatus` is `failed`, then `dead_letter` after `WebhookMaxAttempts` tries), so support can tell "the gateway never called us" from "we rejected the call". A repeat of the same event id collapses onto one row. The audit is capped at **50 rejected rows per gateway per hour**: beyond that the row is dropped and a warning is logged (`LearnerService.RejectedWebhookAuditCapPerHour`). |
| Replay window | **Symmetric**: reject events whose timestamp differs from the server clock by more than `Billing:WebhookMaxAgeSeconds` (default **300 seconds**), in the past or in the future (Whop never uses less than 30 seconds). Known gap: the gateways read the deployment value, not the admin Billing core field. Where a provider sends no timestamp the age check is skipped, and the unique event id is what stops a replay. |
| Deduplication | `GatewayEventId` is the unique key. Duplicate ids return HTTP 200 (no-op) and increment `AttemptCount`. |
| Payload integrity | `PayloadSha256` is recorded on first receipt. Any retry whose hash differs is logged as `verification_status = 'failed'` and quarantined; admin must investigate. |
| Retry policy | Provider does the retrying. Our endpoint is idempotent; failure responses (5xx) instruct the provider to retry with exponential backoff. |
| Dead-letter | Events that fail processing 5+ times move to `ProcessingStatus = 'dead_letter'` and surface in the admin "webhook backlog" view. They are never silently dropped. |
| Ordering | Not assumed. State machines tolerate out-of-order events by only advancing on monotonic transitions; out-of-order events that would regress state are recorded but ignored. |

### 6.3 Whop and Fawaterak specifics (owner brief 2026-11-01)

* **Whop event types** are `payment.*` (`succeeded`, `failed`, `pending`, `canceled`, ...) and `refund.created` / `refund.updated`. A `refund.*`, `dispute.*`, `*unpaid*` or `*failed*` event is **never** a completed payment (`WhopGateway`). A `payment.failed` stays **pending** on purpose, because the buyer can retry in the same checkout; the event is stored with its type, and Marketing Analytics reports that checkout as failed unless it was later paid.
* **Whop webhook signing secret is mandatory** (18 Dec 2026; shipped after a production read showed a readable secret saved and 64 of 64 recorded deliveries verified). Whop was the only gateway that could accept an unsigned delivery in production (when no secret was saved and the Whop API said the payment was paid). That path is gone: with an empty or unreadable secret every Whop webhook is rejected (`whop_unconfigured`, HTTP 400, stored as a failed row), and every delivery must carry a valid HMAC signature. The Whop API lookup remains an additional confirmation of a signed delivery only; Whop answering "not paid" still rejects. The one unsigned exception is the Development sandbox (`AllowSandboxFallbacks`, which `Program.cs` refuses outside Development, and no Whop API key). There is no admin or environment switch that turns the check off. Save the secret under Admin > Billing > Payments > Gateways > Whop; if a saved secret can no longer be decrypted (data-protection key ring lost) the field shows "Unreadable, re-enter" and the API logs one error per process. While no readable secret is saved a paid Whop order is not fulfilled by webhook, and the reconciliation sweep cannot find it either (a rejected row records no payment id, and the sweep addresses Whop by payment id). After saving the secret, resend the delivery from the Whop dashboard or reconcile the payment by id (`POST /v1/admin/billing/gateways/whop/payments/{paymentId}/reconcile`).
* **Whop refunds** are recorded by `WhopRefundSweepWorker` (admin tunables `billing.refund_sweep_*`, every 6 h): it asks Whop for the payment's cumulative `refunded_amount` and records the difference as one `OrderRefund` (reason `provider_dashboard`, deterministic id). It writes that row only: no payment, subscription or access change. A figure above the payment amount, in another currency, or for an ambiguous payment is skipped.
* **Fawaterak**: the HMAC covers invoice id, key and payment method, not the status, so a "paid" callback is confirmed with `getInvoiceData` before it can complete an order. Fawaterak saying "not paid" keeps the order pending (the poll and the sweep complete it later); if Fawaterak cannot be reached the signed claim is kept and `apiVerification = unavailable` is stored on the event. Fawaterak refunds are not signalled by a documented callback: record them in Admin > Billing.
* Manual approvals create the sale (`gateway = manual`); free access, grants and "Mark as Fulfilled" never create a `PaymentTransaction`.

---

## 7. RBAC matrix

The current granular permission set lives in
[`backend/src/OetLearner.Api/Domain/AuthEntities.cs`](../backend/src/OetLearner.Api/Domain/AuthEntities.cs#L160)
(`AdminPermissions`). Billing uses a read permission plus granular write scopes.
`billing:write` is retained as a legacy superset and `system_admin` grants everything.

| Endpoint surface | Required permission |
| ---------------- | ------------------- |
| `GET /v1/admin/billing/plans` and version history | `billing:read` |
| `POST/PATCH /v1/admin/billing/plans/**` (catalog mutation) | `billing:catalog_write` or `billing:write` |
| `GET /v1/admin/billing/addons` / `GET .../coupons` | `billing:read` |
| `POST/PATCH /v1/admin/billing/addons/**` / `.../coupons/**` | `billing:catalog_write` or `billing:write` |
| `GET /v1/admin/billing/subscriptions` | `billing:read` |
| `POST /v1/admin/billing/subscriptions/{id}/cancel`, `.../pause`, `.../resume`, manual create/change/extend/status | `billing:subscription_write` or `billing:write` |
| `GET /v1/admin/billing/invoices` | `billing:read` |
| `POST /v1/admin/billing/payment-transactions/{transactionId}/refund` | `billing:refund_write` or `billing:write` |
| `GET /v1/admin/billing/disputes` | `billing:read` |
| `POST /v1/admin/billing/disputes/{id}/evidence` | `billing:refund_write` or `billing:write` |
| `GET /v1/admin/billing/webhooks` (backlog view) | `billing:read` |
| `POST /v1/admin/billing/webhooks/{id}/retry` | `billing:subscription_write` or `billing:write` |
| `GET /v1/admin/billing/wallet/{userId}` | `billing:read` |
| `POST /v1/admin/billing/wallet/{userId}/adjust` | `billing:subscription_write` or `billing:write` |
| `POST /v1/admin/billing/wallet/tiers/**` | `billing:catalog_write` or `billing:write` |
| Any endpoint that grants `manage_permissions` itself | `manage_permissions` (separate from `billing:*`) |
| `POST /v1/billing/webhooks/{provider}` | unauthenticated; signature gates access |
| `GET /v1/billing/quote`, `POST /v1/billing/quote`, `POST /v1/billing/checkout` | learner JWT |
| `GET /v1/wallet`, `POST /v1/wallet/top-up` | learner JWT |

Frontend admin billing pages mirror the same split: catalog controls require
`billing:catalog_write`, subscription lifecycle controls require
`billing:subscription_write`, and legacy `billing:write` keeps existing admins
working as a superset.

---

## 8. PII and retention

| Data class | Lives in | Retention | Justification |
| ---------- | -------- | --------- | ------------- |
| Card PAN, CVV, full bank details | **Never stored.** | n/a | All card data flows through the provider's hosted UI; we receive only tokens / last-4 / brand. |
| `last4`, `brand`, `exp_month`, `exp_year` | Provider-side; surfaced on demand for receipts. | While subscription is active. | Required for receipts and dunning. |
| Billing address | `PaymentTransaction.MetadataJson` (provider-supplied) | Tax-record retention: **7 years** from invoice issue. | Required for VAT / GST audits. |
| Invoice line items + amounts | `Invoice`, `PaymentTransaction` | **7 years** from issue. | Tax / financial audit. |
| Webhook payloads | `PaymentWebhookEvent.PayloadJson` | Full safe payload for **90 days**; payload replaced with `{}` until **180 days**; row deleted after **180 days**. | Tiered forensic + privacy window: `WebhookPiiRetentionWorker` clears payload content first, then `DataRetentionWorker` removes aged rows. |
| Wallet ledger | `WalletTransaction` | Lifetime of account, then **7 years** post-deletion. | Required to reconstruct entitlement history. |
| Refund / dispute notes | `OrderRefund` / `PaymentDispute` rows | **7 years**. | Regulatory + chargeback evidence. |
| Coupon redemption | `BillingCouponRedemption` | Lifetime of account. | Required to enforce per-user limits. |

PII never appears in Sentry events: the global `scrubPii` `beforeSend` hook
in [`lib/observability/sentry-shared`](../lib/observability/sentry-shared.ts)
strips request bodies, headers, and query params known to carry PII.

---

## 9. Observability

* All billing events emitted to Sentry are tagged `feature: 'billing'` via
  the event processor installed in [`instrumentation.ts`](../instrumentation.ts).
  This tag is the canonical filter for billing dashboards and alerts.
* Server-side, every state-changing billing call writes a row to
  `BillingEvent` (the operational ledger) and an entry to `AuditEvent`
  (the security ledger). The two are separate by design: one supports
  business reporting, the other supports forensic review.
* Metrics that must exist: webhook processing latency p95 / p99, refund
  success rate, coupon redemption rate, wallet ledger drift count
  (`Wallet.CreditBalance ≠ sum(ledger)`), dispute open count.

---

## 10. Related documents

* [`docs/runbooks/billing-incident.md`](./runbooks/billing-incident.md) — operational runbook.
* [`docs/AI-USAGE-POLICY.md`](./AI-USAGE-POLICY.md) — billing → AI quota mapping.

---

## 11. Catalog presentation and package content (single source of truth)

Owner spec 06 Oct 2026. One edit, one save, every surface follows. This supersedes the 14 Aug 2026 rule that the
static package copy is never overlaid.

**Ownership**

| Data | Master | Edited in | Consumers |
| ---- | ------ | --------- | --------- |
| Name, package number label, category, format line, description, meta chips, badges, feature bullets, Best for, Featured, section headings | `RuntimeSettings.CatalogPresentationJson` → `websitePackages.byCode[<plan code>]` / `.sections` (the overlay). The static module `lib/catalog-website-packages.ts` is the factory DEFAULT used when a field has no overlay. | Admin → Billing → Pricing → **Packages** (formerly the Subscriptions & Packages page) | Learner `/subscriptions`, `/catalog`, `/marketplace/packages`, `/ai-packages`; mirrored (see below) into `BillingPlan` / `BillingAddOn` / `ContentPackage` for checkout, billing pages, Billing Ops and Pricing |
| Price, currency, interval, status, visibility | The existing `BillingPlan` (plan packages) or `BillingAddOn` (add-on packages) row | Same package screen → `commercialUpdates`; Pricing / Billing Ops edit the same row | Checkout, quotes, entitlements, storefronts |
| Entitlements, quotas, access bundle, AI credits | `BillingPlan` / `BillingAddOn` columns | Pricing / Billing Ops (read-only summary shown in the package editor) | Entitlement resolver |

The key is always the plan/add-on **code** (aliases: `speaking-1session` ↔ `speaking-1session-plan`, `speaking-2sessions` ↔ `speaking-2sessions-plan`), never the name.
No second price is ever stored; codes and IDs are never changed by this workflow.

**Write path** (`PUT /v1/admin/billing/catalog/website-packages`, policy `AdminBillingCatalogWrite`)

1. Optimistic concurrency: the request carries `expectedRevision` (hash of the `websitePackages` subtree returned by `GET /v1/admin/billing/catalog/presentation`). A stale revision is `409 catalog_presentation_conflict`; nothing is written.
2. Sanitised against typed limits (name 128, description 1024, best-for 500, chips 8×80, badges 8×60, bullets 30×300 …); over-limit input is `400 catalog_presentation_invalid`, never truncated. Unknown package codes are dropped and reported in `droppedCodes`.
3. One database transaction (row lock on the settings row under Npgsql): replace only the `websitePackages` subtree → mirror `Name`/`Description` (and bullets → `ContentPackage.ComparisonFeaturesJson`) onto the live `BillingPlan`/`BillingAddOn`/`ContentPackage` rows **without** minting a catalog version → apply dirty `commercialUpdates` (mints one immutable version per really-changed row, exactly like the Pricing update) → one `CatalogPresentation` audit event plus one audit event per written row.
4. `BillingPlanMatchesVersion` / `BillingAddOnMatchesVersion` no longer compare Name/Description (presentation copy is not a commercial term), so mirroring never unbinds an open quote.
5. `PUT .../catalog/storefront` is the Storefront editor's equivalent with its own revision (storefront + per-plan cards); the two editors can no longer wipe each other. The legacy whole-document `PUT .../catalog/presentation` stays for stale browser tabs but only replaces sections that are non-empty objects.

**Lifecycle hooks**: Create Plan auto-creates the `ContentPackage` and an overlay entry (default section by product category) so the new plan is linked to a package record immediately; Update Plan/Add-on forces overlay copy over a stale modal (`OverriddenByPackage` audit) and Billing Ops/Pricing show Name/Description (and What's included) read-only for managed rows; Delete Plan removes its overlay entry; the dev/test-only OET 2026 seeder never overwrites overlay-managed copy.

**Caching / mobile**: `GET /v1/catalog/pricing` and `GET /v1/billing/ai-packages` send `Cache-Control: private, no-store`; the service worker bypasses both; the public pricing response only carries overlay entries for visible plans/add-ons; learner pages refetch silently on `visibilitychange`/`pageshow`. The Capacitor apps load the live web app, so a web deploy reaches Android and iOS without a store release.

**Permissions**: reading the presentation requires `billing:read`; all three PUTs require `billing:catalog_write` or `billing:write` (plus the per-user write limiter).

**Package Copy Overhaul (12 Oct 2026, owner guide "OET Package Implementation Guide - Illustrated V2")**: public wording of Packages 30-44 and of the `ai`, `listening`, `reading`, `writing-ai`, `speaking-ai` section headings plus the parent group (now "Assessment & Exam Prep Packages" / "Individual Skill Packages") changed. Codes, prices, counts, validity and entitlements did not. The static defaults, `oet-2026-catalog.json`, the two catalogue docs and migration `20270126090000_PackageCopyOverhaul` (merges only the copy fields into the overlay and mirrors Description / AiFeaturesJson / ComparisonFeaturesJson onto the live rows) carry the same text; edit later in the admin editor, not in code. A second pass (migration `20270127090000_PackageCopyOverhaulCoursesAndMocks`) replaced the remaining "AI practice credits" / "AI-graded" phrases on Packages 1-12 and the three mocks with fixed-phrase replacements across the overlay and the live rows.

**Ultimate OET Course (15 Oct 2026, owner developer brief "Ultimate OET Course Premium Package", Appendix A adds Pharmacy)**: five profession plans
(`ultimate-medicine`, `ultimate-nursing`, `ultimate-pharmacy`, `ultimate-physiotherapy`, `ultimate-allied-health`), GBP 220 once, 12 calendar
months, `ProductCategory = full_course`, 3 personal Writing reviews (`BundledWritingAssessments`), 1 private Speaking
session (`BundledSpeakingSessions`), TutorBook bundled, `BundledAiCredits = 0`. Static copy:
`lib/catalog-website-packages.ts` (packages 51-54, always sorted first); rows: migration `20270202090000_SeedUltimateOetCourse`
(hidden, `IsVisible = false`, until the owner's UAT pass); dev/test parity: `oet-2026-catalog.json`.
Rules, all keyed on the plan code via `Services/Entitlements/UltimateCoursePolicy.cs` (never a name):

- **Unlimited is a plan property, not a quota.** `AiPackageCreditService.HasActiveUltimateAsync` (live Active/Trial/FreezeRequested
  subscription whose plan code starts `ultimate-`, not expired) makes Writing, Speaking, Listening and Reading debit nothing; the
  snapshot, gates and dashboard card read the same answer. Pending, suspended, cancelled, refunded or expired = not unlimited.
- **12 months is the one exception to the 180-day automatic-access ceiling** (`SubscriptionBundleInitializer`): expiry is
  `StartedAt + 12 calendar months` for Ultimate codes only. Every other package keeps the ceiling.
- **Priority** = the existing Writing priority lane (`WritingGradePriority.MasteryOwnersAsync` also accepts a live Ultimate
  subscription). Ordering only; the 15-minute release hold and the kill switch are unchanged.
- **Chatbot** = Sami by package (category `full_course`); there are no chatbot tiers (owner directive 12 Oct 2026).
- **Cost reporting**: `/v1/admin/ai/usage/summary` `topUsers[]` carries `apiCostUsd` and `subscriptionCostUsd` per candidate
  (provider ids containing `-sub` are the Claude Max / Codex subscription routes).
- Go-live: Admin > Billing > Pricing, set each plan visible + Active. See `docs/ULTIMATE-OET-COURSE.md` for the UAT checklist.

## 12. Payment gateway layout (owner-controlled, 2026-10-21)

Admin > People & Billing > Payments > **Gateways** is the only place the owner changes which card/wallet gateways candidates
see, their order and the MAIN gateway. No deploy is needed; a save is live for the next checkout page load.

- **Data.** `PaymentGatewayToggles` holds one row per gateway **placement**, unique on `(Name, Region)`. Region is `global`
  (outside Egypt) or `egypt`; each region has its own ON/OFF, order and MAIN, so reordering Global never touches Egypt.
  Credentials stay per gateway name in runtime settings and are shared by every placement.
- **MAIN = first live gateway** of a region (enabled and configured), by `DisplayOrder`. There is no separate MAIN switch;
  "Make MAIN" moves a gateway to the top. The stored `IsPrimary` column is only a mirror of that rule.
- **Save.** `PUT /v1/admin/billing/payment-gateways/layout` `{ region, items:[{name,isEnabled}] }` replaces one region's order
  and switches atomically and writes an audit event (`billing.payment_gateways.layout_saved`). `PATCH .../{name}` still
  edits credentials and, with `region`, one placement.
- **Candidate checkout.** `GET /v1/billing/payment-gateways?region=global|egypt` returns that region's live gateways in order;
  the first carries the `MAIN` badge and is preselected. Without `region` the old detected-region behaviour is kept for older
  clients. Pay inside Egypt shows its gateways (if any are on) above the manual InstaPay / Vodafone Cash / bank details.
- **Never disrupts payments.** `IsEnabledAsync` (checkout and webhook gate) is true when the gateway is on in any region, and
  turning a gateway off never deletes its keys. The migration `20270215100000_PaymentGatewayRegionPlacements` swaps the
  factory order to Fawaterak first/MAIN, Whop second only while both rows still hold the factory values.

## 13. Checkout payment categories and offline payment of packages (owner directive 2026-10-25)

> **Ads checkout parity (owner, 2 Dec 2026, "Final payment fixes"; supersedes the same day's one-currency exception).** The ads
> checkout (`BillingQuote.Source = ads_page`) offers the SAME three categories and every enabled method as the regular
> checkout: Pay globally (Fawaterak, Whop), Pay inside Egypt (InstaPay, Vodafone Cash, Egyptian bank) and UK bank transfer
> (HSBC, Lloyds, Barclays), plus any other enabled method. There is no currency-based route filter in the page or in the
> server (`gateway_currency_unsupported` and `manual_payment_currency_mismatch` are retired). Only the CATALOGUE display stays
> country based (the visitor's currency, USD fallback). A route paid in another currency shows its own exact payable amount
> before payment, from a fresh live rate: EGP for Egyptian methods, GBP for UK transfers, and the gateway's own charge currency
> for a converting gateway (Whop: GBP). The amount is rounded up to the step (`payalerts.fx_rounding_steps`) and LOCKED per
> order and currency in the quote snapshot (`egpPayable`, `gbpPayable`, `usdPayable`; `PayableAmountService`), so checkout,
> instructions, receipt and e-mails state one figure; the gateway is charged that locked figure. With no live rate the route is
> disabled with a clear note and the server refuses (`payable_unavailable`): never a stale or guessed amount. The regular Web App
> and the apps are unchanged. Detail: `docs/ADS-FUNNEL-2026-12-01.md` section 8.

Incident record: `docs/CHECKOUT-PAYMENT-ROUTES-INCIDENT-2026-10-25.md`.

- **Three categories, always.** The checkout offers *Pay globally* (the Global gateways, Whop / Fawaterak / any enabled), *Pay inside Egypt* (Egypt gateways if any are on, then InstaPay / Vodafone Cash / QNB) and *UK bank transfer* (HSBC / Lloyds / Barclays) for **every** product: courses, bundles, The Tutor Book and the Listening / Reading / Writing / Speaking packages. The model lives in `lib/billing/checkout-routes.ts`; the page never branches the payment structure on the product.
- **Priority is order only.** The primary-gateway setting (section 12) decides the order of the gateways inside a category and the preselected (MAIN) one. It never decides whether a category or another gateway exists; a gateway without credentials drops only itself. `PaymentGatewayCatalog.LiveInOrder` is the one rule, shared by the checkout, the admin screen and the self-check.
- **Offline payment of AI / practice / mock packages (Products 30-47)** amends Master Catalogue Flow B: online payment still grants instantly; an offline proof (`/billing/manual-payment`, requires the order's quote) is granted when an admin approves it. `ManualPaymentService.ApproveAsync` runs the shared completion through `IOfflineOrderFulfilment` (`LearnerService.FulfillApprovedOfflineOrderAsync`), so the credits, access dates, invoice and notifications equal a card payment and replays never double-grant. Failed or unapproved payments grant nothing.
- **Entitlement restrictions are explained, not errors.** `tutor_book_already_owned`, `addon_already_owned`, `no_eligible_parent`, `addon_ineligible`, `addon_incompatible` and the profession blocks render a dedicated screen (nothing charged, no order created). A coupon error never discards the prepared order.
- **Never cached.** The service worker (`CHECKOUT_CONFIG_API`) bypasses `/v1/billing/payment-gateways`, `payment-methods`, `quote`, `checkout-sessions`, `manual-payments` and `content` (the billing copy map that carries the promo code below).
- **One-tap promo code box (owner request 18 Nov 2026; multi-campaign admin control 21 Nov 2026).** `/checkout/review` shows an admin-managed box next to the "Coupon code" label (`components/checkout/promo-code-copy-button.tsx`): optional text plus the code; a tap copies exactly that code and also fills the Coupon code field (`onFill`, because a clipboard write can report success and still leave nothing to paste), Apply stays the candidate's own action. Everything is managed in **Admin > Billing > Pricing > Checkout promo** (`components/admin/billing/checkout-promo-editor.tsx`, `GET|PUT /v1/admin/billing/checkout-promo`, `AdminService.CheckoutPromo.cs`, `Services/Billing/CheckoutPromoBox.cs`): an on/off switch, up to 20 campaigns (admin-only name, code, displayed text) and ONE featured campaign. Stored as one JSON row `billing.checkout.promoBox` in `BillingContentStrings` (no migration; audited as `BillingCheckoutPromo`). The old single-code Page Copy key `billing.checkout.promoCode` is read once as the first campaign when no config exists, deleted on the first save, and is now only the PUBLIC wire key: `GET /v1/billing/content` (anonymous, never cached by the service worker) strips the stored config and publishes `billing.checkout.promoCode` + `billing.checkout.promoLabel` for the featured campaign ONLY while the box is on and that discount is Active (ended, paused, used up, unknown = no box), so inactive codes stay private and the box never offers a code checkout would refuse. Save rejects a missing/duplicate/spaced code, a featured campaign that does not exist, enabling without a featured campaign, and a featured code that matches no discount code (typo guard); the editor shows each campaign's discount status and what candidates see right now. The checkout reads it on every load, so a change shows without a deploy; a failed read leaves the box hidden. It never touches the order, the quote or any payment route.
- **Protection.** `pnpm run pipeline:check` (`checkoutRouteFailures`) fails the build if the model is bypassed; the admin **Checkout self-check** (`POST /v1/admin/billing/checkout-self-check`) proves the priority rules on the live server. Both are static / on-demand, never CI tests.

## 14. Full Course and Crash Course bundles (owner brief 28 Oct 2026)

Full spec, plan table, API contract and rules: `docs/FULL-CRASH-BUNDLES-2026-10-29.md`. Summary of the mechanics:

- **Six new bundles per course category**, new plan rows (`full-practice-*` GBP 140, `full-tutorbook-*` GBP 165, `ultimate-*` GBP 220 existing, `crash-essential` 75, `crash-letters` 100, `crash-complete` 125). Legacy plans, OET Mastery and the old Crash 60/70/80 are untouched. Migration `20270224090000_FullCrashBundles2026`.
- **Website practice balances** are plan columns (`WebsiteWritingAssessments`, `WebsiteSpeakingCards`, `WebsiteListeningExams`, `WebsiteReadingExams`, edited in Admin > Billing > Pricing > Plans) granted as ONE `AiPackageCreditLot` per purchase by `CourseBundleFulfilment` from every fulfilment path (checkout completion, proof approval, Mark as Fulfilled, admin grant); personal letters and private sessions stay on `Subscription` and are never merged with website Writing. Paper-Based learners (`LearnerGoal.TargetExamMode = paper`) are not granted website Listening/Reading; leaving Paper tops them up (`EnsureBundleListeningReadingAsync`).
- **Profession vs course category:** `CourseCategoryResolver` (backend) and `lib/billing/course-category.ts` map every non-primary profession to `other-allied-health`; the profile is never rewritten.
- **Upgrades** charge the full price difference and carry remaining letters/sessions/lots (`CourseBundlePolicy.IsUpgrade`).
- **TutorBook** is permanent for `full-tutorbook-*`, `crash-complete` and `ultimate-*` (`CourseBundlePolicy.HoldsTutorBook`), 10 recall exams everywhere.
- **Catalog:** `GET /v1/catalog/bundles` is the one feed for the public website, the web app and the native shells (`CourseBundleCatalogService`); the website renders build-time defaults and refreshes live.
- **Final v4 brief 29 Oct 2026 (supersedes the next line's Basic English rule):** the Basic English Course is a free gift of Ultimate ONLY; the GBP 165 tier (now "Complete OET Bundle") does not gift it (migration `20270227090000_FinalV4CatalogAlignment`; already-granted subscriptions keep their stored flag). Full detail: `docs/FULL-CRASH-BUNDLES-2026-10-29.md` section 10.
- **Addendum 29 Oct 2026 (superseded for Basic English by the line above):** the GBP 165 tier (`full-tutorbook-*`) gifted the Basic English Course (migration `20270225100000_FullTutorBookBasicEnglishGift`); existing Ultimate subscribers received the 2 extra personal letters once (`20270225090000_UltimateLettersBackfill`); Nursing Packages 5/6/7 (GBP 65 / 75 / 100) and standalone Basic English (GBP 35) are unchanged.

## 15. Ads funnel catalogue changes 1 Dec 2026

Owner spec v1.2 pricing addendum (`docs/ADS-FUNNEL-2026-12-01.md` section 2). Migration `20270320110000_AdsFunnelCatalogue`
(data only, idempotent, each step acts only while the row still holds the value it replaces); seed and static copy kept equal.

- **Double Special** (`double-special`): GBP 55 (was 58, new plan version). Listed in `AdminService.SamiOwnerFinalPrices`, so
  "Apply SAMI" never raises it again.
- **Quick Check / Exam Prep Pro**: 180 days access (was 30 / 90) on the add-on and its active version; stored access wording
  (bullets, description, content package, overlay) moved to 6 months. Existing credit lots keep their own expiry: the window
  is read from the add-on at purchase.
- **Listening & Reading Pro** (`pkg_lr_pro`, new): GBP 25, 180 days, `ai_package`, group `full` (shown with the Assessment
  Packages). ONE lot granting unlimited Listening AND unlimited Reading (`{"package_type":"full","listening_tests":null,
  "reading_tests":null}`, no Writing/Speaking credits). Idempotent like every AI package (one transaction keyed on the order).
  Listed in `LearnerService.GetAiPackagesAsync` and `CompanionCatalogTool` allow-lists.
- **TutorBook** (`tutor-book`, GBP 45): includes 6 months of website Listening Recalls (`DashboardModulesJson` gets
  `Recalls`; `PlanModulePolicy.RecallPlanCodes` and `plan-catalog-editor.tsx` `RECALLS_PLAN_CODES` both list it;
  `AccessDurationDays` 180). Access opens on a confirmed payment with no admin step
  (`ListeningRecallsPolicy.ActivatesOnConfirmedPayment`, used by checkout completion and manual-payment approval), even though
  the plan keeps `DeliveryMethod = manual_material`. The book itself is a separate task: the TutorBook deliveries ledger lists
  every `tutor-book` subscription as owed until an admin marks it delivered. `BundledTutorBook` stays false (the in-app reader
  stays closed). No paid Recalls bundle is offered with it.
- **Mocks**: no catalogue change (1/3/5 mock packages stay as they are until launch).

## 16. Live exchange rates (owner directive 2 Dec 2026)

One `FxRateService` feeds the main web app (the EGP amount of InstaPay, Vodafone Cash and Egyptian bank transfers; gateway
conversions of a non-native currency) and the ads funnel (display prices and order conversion). **Live rates only:** the old
offline reference table (GBP 0.79 / EGP 47.85 per USD, "seed", which gave 1 GBP = 60.5696 EGP in production) is retired.

- **Provider:** Open Exchange Rates, App ID saved in Admin > Settings > FX / Currency (sent in the `Authorization: Token` header, never in a URL).
  Production had no key until 2 Dec 2026: every stored row (82,944) was `Source = seed` and is now ignored on read.
- **No key, a failing provider or rates older than `billing.fx_rate_max_age_hours` (default 6) = NO rate.** The EGP line on checkout
  and the payment page then says "Please do not pay yet" (`payableUnavailable`), the payment-instructions e-mail is held until a figure
  exists, the ads page asks the visitor to try again and ads quotes refuse (`prices_unavailable`). Nothing falls back to an old figure.
- **Refresh:** every `billing.fx_refresh_hours` (default 1), a failed fetch is retried after 10 minutes, and a request that finds no fresh
  rate triggers one refresh (at most one provider call per minute per process). Rates carry the provider's own timestamp.
- **One figure per order:** the EGP amount of a manual method is locked on the checkout quote (`SnapshotJson.egpPayable`) the first time
  it is worked out, so the checkout page, the payment instructions, the e-mail and the receipt claim all state the same amount however
  often rates refresh. Ads orders are converted once at quote time (`adsBase`) and are unaffected.
- **Main web app unchanged:** GBP stays the price currency everywhere; EGP appears only as the exact amount to transfer for the
  inside-Egypt manual methods. No other country gets a local currency or local method outside the ads page.
- **Backup provider (owner P0, 2 Dec 2026):** a second, keyless provider (`open.er-api.com`, `billing.fx_secondary_*` tunables; rows
  `Source = open_er_api`) is read in the background (every `billing.fx_secondary_refresh_hours`, default 6; every 5 minutes while it holds
  nothing fresh) and used per pair ONLY when the main provider has no fresh rate. Its rows keep the provider's own timestamp and may be
  up to `billing.fx_secondary_max_age_hours` (default 30; it publishes once a day) old. If the main provider fails, the failure is still
  thrown to the caller (retry after 10 minutes) after the backup was tried. Anything older, and the retired `seed` rows, is never used.
  The checkout page asks again by itself every 10 s while the server has no figure. Customer e-mails (received, approved, rejected)
  state the transferred EGP amount beside the order total.
- **Check it:** Admin > Settings > FX / Currency > Test makes one live call and reports the current GBP to EGP rate and its age. The
  Checkout self-check (Admin > Billing > Payments > Gateways) shows the age of the main and backup rates and fails when neither is fresh.

## 17. OET Mastery GBP 100 and the skill Ultimate tiers (owner brief 5 Dec 2026)

Full record, entitlement design and the publication checklist: `docs/SKILL-ULTIMATE-PACKAGES-2026-12-05.md`.

- **OET Mastery** (`pkg_oet_mastery`): GBP 100 (was 75). The manifest (`oet-2026-catalog.json`) carries 100 so a reseed can never pull the admin price back.
- **Writing Ultimate** (`pkg_writing_ultimate`, GBP 60) and **Speaking Ultimate** (`pkg_speaking_ultimate`, GBP 65), 180 days, `ai_package` groups
  `writing` / `speaking`, package numbers 70 / 71. Created as **Draft** by migration `20270323090000_AddSkillUltimateDraftPackages` and kept out of the
  manifest until the owner's checks pass; publish = Draft -> Active in Admin > Billing.
- **Entitlement = the active subscription item code** (`SkillUltimatePackages`, `AiPackageCreditService.HasActiveSkillUltimateAsync`), one skill each,
  no credit deduction for that skill, never the shared Writing/Speaking Unlimited rule (`HasActiveUnlimitedGradingAsync`, Ultimate plan or Mastery).
  The snapshot's `writingUnlimited` / `speakingUnlimited` are separate flags. Any new "unlimited" reader must go through
  `HasUnlimitedEntitlementForSubtestAsync` so the two tiers are honoured in one place.
- The AI-packages endpoint allow-list (`LearnerService.GetAiPackagesAsync`), the Sami catalogue tool (`CompanionCatalogTool`) and the storefront filter
  (`app/ai-packages/page.tsx`) list both codes; they only appear once the row is Active.

## 18. Package placement and Listening & Reading Pro (owner brief 5 Dec 2026)

Full record, admin steps and owner QA checklist: `docs/PACKAGE-PLACEMENT-LR-PRO-2026-12-05.md`.

- **Placement is a live storefront setting**: `CatalogPresentationJson.placements[<code>] = [{ section, order }]`, saved by `PUT /v1/admin/billing/catalog/placements`
  (policy `AdminBillingCatalogWrite`, own revision `revisions.placements`), edited in Admin > Billing > Pricing > Storefront > **Placement** and chosen when a
  plan, add-on or AI package is created. A saved entry replaces the factory placement; `{}` restores it. It is display only: it never reads or writes a price,
  status, entitlement, purchase-eligibility rule or access grant, and a Draft / hidden package that is placed still does not show.
- **`pkg_lr_pro`** (Package 69, GBP 25, six months): factory placement is last in Listening and last in Reading (not Assessment & Exam Prep). One SKU, one cart
  line, one deep link (`?package=listening-and-reading-pro`) behind both cards.
- **Access badge**: `AccessText` renders inside one `<span>` so the space in "6 months from purchase" survives the inline-flex chip.
- **Ads landing page** has its own list model: the bundle is last in Individual Skills (Computer-Based lists only); the list cap is now 7; migration
  `20270325090000_MoveLrProToIndividualSkillsAds` moves it in a saved config. The marketing website pricing page is static and is edited in the Website repo.

## 19. Gateway of record (owner bug report 9 Dec 2026, "Checkout labels a Whop payment as Fawaterak")

A payment is recorded against the gateway that **confirmed the money**, never the one the buyer clicked first. Incident: a TutorBook £45 order was started on
Fawaterak, abandoned, and paid through Whop; the Whop webhook matched the Fawaterak transaction by the order's quote id, nothing compared gateways, and the order,
system receipt and admin alert all read "Fawaterak".

- **One pure rule** (`PaymentGatewayOfRecord.Decide`, `Services/Billing/PaymentGatewayOfRecord.cs`), applied by `LearnerService.ApplyGatewayOfRecordAsync`
  (`LearnerService.GatewayOfRecord.cs`) before the order binding of every verified webhook event:
  - same gateway -> `Proceed` (a genuine Fawaterak payment on a Fawaterak intent, or Whop on Whop, is unchanged);
  - a completed payment that names the **site's quote id** on a `pending` / `failed` transaction of another gateway -> `Relabel`: the transaction becomes the confirming
    gateway's (gateway, reference, locked payable amount restated for that gateway); the abandoned attempt stays in `MetadataJson`
    (`startedOnGateway`, `startedOnReference`, `gatewayHandoverAt`) and as the billing event `checkout_gateway_confirmed_elsewhere`;
  - a completed payment on an order that is already paid, or on a `voided` attempt -> `DuplicatePayment`: nothing is fulfilled again; the event is parked `ignored`
    with an admin message ("Refund it at <gateway>") and one `duplicate_gateway_payment_ignored` billing event;
  - a non-money event (failed, pending) from another gateway -> `IgnoreEvent`;
  - anything else that crosses gateways (a refund or dispute, a provider id that is not the quote id) -> `FailClosed` (`payment_gateway_mismatch`, like an amount mismatch).
    A provider's numeric invoice or order id can collide across gateways, so only the quote id ever relabels.
- `EnsureWebhookMatchesAuthoritativeOrder` also compares gateways (`payment_gateway_mismatch`), so a path that skips the rule still fails closed.
- The transaction a webhook belongs to is found by `FindWebhookPaymentTransactionAsync`: the event's own gateway first, then an exact provider-id match, then the most recent.
- **Void on completion:** `ApplyCheckoutCompletionAsync` voids every other `pending` attempt of the paid order (`voided`, `voidedByGateway`, `voidedByReference`,
  billing event `checkout_intent_voided`). The provider-side session is not cancelled (`IPaymentGateway` has no cancel call); the void is on our side, and a later
  payment on it is parked as a duplicate. Voiding never bumps `UpdatedAt`, so the paid transaction stays the newest one of the order.
- **Visibility:** the system receipt (`Method`, `Gateway`, `Reference`) is created from the relabelled transaction, so it names the confirming gateway; the admin
  Orders panel label and the "Payment confirmed" admin alert add "started on Fawaterak, not paid" when the buyer started elsewhere.
- **Checks:** the Checkout self-check (Admin > Billing > Payments > Gateways) runs the real rule over the incident scenarios (`gateway-of-record`); `checkoutRouteFailures`
  (`pnpm run pipeline:check`) fails the build if the rule, the gateway comparison or the void is removed. Not tested - owner QA.
- **Correcting an order recorded before the fix:** `POST /v1/admin/billing/orders/{quoteId}/correct-gateway` (`LearnerService.CorrectGatewayOfRecordAsync`, policy
  `AdminBillingRefundWrite`; preview by default, `?apply=true` writes). The gateway is read from the stored verified completed payment event of the other gateway,
  never typed; it refuses unless the order has exactly one completed transaction, one other gateway confirmed it and the recorded gateway has no payment event of its
  own (possible double payment). It relabels exactly as the live rule does (abandoned reference kept in the metadata), updates the system receipt, writes one
  `billing.gateway_of_record_corrected` audit event and changes no amount, access or fulfilment. Run through the manual-dispatch workflow `gateway-label-correct`.
  The owner ordered it for `quote-ec28ed2dfdfb466691644b61a06fc851` (TutorBook £45) on 9 Dec 2026. The admin alert already e-mailed stays as sent.
- A refund or dispute from the real gateway on an order that was mislabelled before this fix (and not corrected) fails closed (admin handles it).

## 20. Fawaterk API v2 to v3 migration (owner hand-off 11 Dec 2026, section 07; v2 ends 31 Dec 2026)

**Status (14 Dec 2026): LIVE.** New Fawaterak payments use v3 since the owner approved the switch in section 20.3; 20 to 20.2 are the history.

### v2 inventory (what the platform called before)
| Call | Where |
|---|---|
| `POST api/v2/invoiceInitPay` (Bearer = HASH key) | `FawaterakGateway.CreatePaymentIntentAsync` |
| `GET api/v2/getInvoiceData/{id}` | `FawaterakGateway.GetInvoiceStatusAsync`, used by the webhook paid confirmation, `LearnerService.PaymentWebhooks` (poll recovery), `BillingReconciliationWorker`, admin recover |
| `GET api/v2/getPaymentmethods` | admin gateway ping (`AdminBillingEndpoints`) |
| Callback `/v1/payment/webhooks/fawaterak` (invoice_id / invoice_key / hashKey) | `FawaterakGateway.HandleWebhookAsync`, `PaymentCallbackHmac.FawaterakHashMatches` |

### v3 design (all behind a default-v2 switch)
- Tunable `billing.fawaterak_api_version` (default `v2`). `v3` makes NEW payments use `POST /oauth/token` + `POST /api/v3/createTransaction` (hosted checkout, `intent_key` stored as `GatewayTransactionId`). Payments already started on either version still complete and reconcile whatever the switch says (a UUID id = v3, numeric = v2).
- Credentials: Admin > Billing > Payment gateways > Fawaterak: API v3 client id, client secret (encrypted, `FawaterakV3ClientSecretEncrypted`) and base URL (blank = `https://app.fawaterak.com`; sandbox `https://staging.fawaterk.com`). The existing HASH key stays the webhook HMAC key. Token cached in memory, refreshed on 401 and at least daily.
- Webhook: payloads with `transaction_key` take the v3 path. Paid verifies `transactionHashKey`, failed `hashKey` over `TransactionId=..&TransactionKey=..&PaymentMethod=..`, cancel `referenceId=..&PaymentMethod=..`. A v3 paid claim is NEVER granted on the signature alone: it is confirmed with `getTransactionData`, and the provider `total`/`currency` (or `financial_breakdown.original_*`) must equal the amount and currency we stored in `pay_load` at creation, else it stays pending (`amount_mismatch` / `amount_unverifiable`) and nothing is granted. Event id = `fawaterak-v3-{transaction_id}-{status}`, so a pending event never shadows the later paid event.
- Tunable `billing.fawaterak_v2_lookup_enabled` (default on): turn off after v2 retires and every v2 payment is reconciled.
- Rollback after v2 retires: switch the Fawaterak route off in the gateway priority (Whop and manual routes remain); never switch back to v2.

### Blockers (owner / Faisal; nothing below is verified)
1. Sandbox OAuth client id + secret, and confirmation whether the v2 vendor API key is still the webhook HMAC key under v3.
2. A sandbox payment proof (hosted checkout, paid webhook, failed card, pending method, refund) with the dashboard webhook URLs set to `/v1/payment/webhooks/fawaterak` (Paid, Failed, Cancellation, Refund). No manual-dispatch sandbox harness exists; building one needs an AGENTS.md carve-out from the owner.
3. Vendor answers: whether `total`/`currency` is the cart total or a converted amount; GBP/EUR acceptance; iframe-domain acceptance; webhook retry and idempotency behaviour; rate limits and minimums; failed/cancelled status text; e-invoice payload; what happens to v2 invoice ids after cutoff; the exact cutoff hour and time zone (OpenAPI says 1 Jan 2027, the merchant notice 31 Dec 2026).
4. A cutover date and the owner's word to set `billing.fawaterak_api_version` to `v3`. Refunds stay a Fawaterak dashboard action (no refund API call is made).
5. Pending v2 invoices at cutoff: list them from Admin > Billing > Orders ledger and reconcile before the date; the v2 lookup keeps working until Fawaterk turns it off.

### 20.1 Revised hand-off of 11 Dec 2026 (still OFF; production stays on v2)
Built (not tested; compile proof only from `Build images`): intent keys are opaque (a purely numeric id is a v2 invoice, anything else is looked up on v3, so staging keys such as `mxeal7b6hozn5y66aq` route correctly); `createTransaction` accepts `data.url`, `short_url` or `payment_data.redirectTo` on a Fawaterk HTTPS host and otherwise fails without a second intent; v3 credentials are only ever sent to `app.fawaterak.com`, `app.fawaterk.com` or `staging.fawaterk.com` (checked on save, on every call and on Ping); Admin > Billing > Payment gateways has a read-only **Ping** that shows environment and API version and needs `ok_v3`. Refunds stay manual (owner decision).
NOT done, needs the isolated staging deployment and Faisal: items A1-A10 of the matrix (no PASS claimed); amount check against the immutable order itself rather than only our `pay_load`; one-active-intent-per-order under concurrent clicks (the existing unpaid-session reuse is not proven for Fawaterk); persisting API version and environment on the transaction row (routing is by id shape for now); Fawry/wallet instructions UI (hosted checkout only is requested today); reviewed backfill of legacy v2 rows; reading cancel/expired payloads from real staging deliveries.

### 20.2 Final cutover brief of 12 Dec 2026 (supersedes 20.1 where they differ; still OFF)
Built (compile proof only, not tested): one checkout per order (a per-quote advisory lock, so concurrent clicks and retries reuse the open checkout instead of creating a second invoice); callbacks and status polls for one order are applied one at a time; `CANCELED`, `EXPIRED` and `failed` are recognised by status only, so a pending callback is never read as a failure; a failed or expired callback for an earlier attempt no longer cancels an order that has a newer checkout open; a provider time-out returns the normal "try again" message.
Vendor answers (12 Dec): our iframe domain is allowed and no minimum was reported; sandbox GBP 1 and USD 1 were paid after conversion to EGP (EUR settlement not proven); v3 blocks a repeated payment on the same invoice but not two invoices for one quote; existing v2 invoices stay on the merchant account (post-cutoff v2 lookup not confirmed); cutoff is the end of 31 Dec 2026, time zone unstated.
Limit: there is no provider idempotency key and no lookup by our order id, so a lost `createTransaction` response cannot be reconciled. That invoice's checkout address never reaches the learner, and any payment on it would still arrive with our quote id.
Outstanding before cutover: the isolated staging deployment with a dedicated sandbox OAuth client and webhook; the acceptance checks of page 2 (paid, pending/failed, duplicate, v2 unchanged); production OAuth credentials; reconciliation of open v2 orders; Dr Ahmed's written approval. PR #345 (refunds) is not a launch blocker.

A declined or expired attempt cancels its quote, and a later successful one on the same checkout revives it, unless an
equivalent order is already paid: then the event fails with `billing_quote_cancelled` and the charge needs a refund.

### 20.3 Controlled live test, then switch (owner instruction of 14 Dec 2026; supersedes the staging precondition in 20.2)
Reported by the owner: live v3 client id and secret saved, Ping `ok_v3` / live, Paid, Failed and Cancellation webhooks configured, a v3 payment webhook signature verified with the existing HASH key, v2 ends 1 Jan 2027. Result of 14 Dec 2026: PASS (GBP 4 Listening Starter on the QA learner: webhook `fawaterak-v3-1388403-paid` verified and completed at 12:44 UTC, amount matched, package active, 3 Listening tests added once). The owner approved the switch the same day; `billing.fawaterak_api_version` = `v3`, pilot list empty. Not exercised live: the failed and cancellation webhooks.
- **Test account only:** put the QA learner's account id in the tunable `billing.fawaterak_v3_pilot_user_ids` and leave `billing.fawaterak_api_version` on `v2`. Only that account's new Fawaterak payments use v3. Start from a fresh order (an open v2 checkout is reused for the same order) and check the stored transaction id is not all digits (all digits = v2).
- **Proof:** Admin > Webhooks shows a `fawaterak-v3-{transaction_id}-paid` event for that transaction, verification `verified`, status `completed` (a `fawaterak-verify-…` event alone means the status poll fulfilled it, not the webhook); Admin > Billing shows the payment `completed` at GBP 4.00, the package item active and the Listening credits added.
- **Switch:** only after the owner's final approval set the version to `v3` and clear the pilot list. **Rollback** while v2 is supported: version `v2` AND pilot list empty.
- **Webhook shapes:** paid signs `TransactionId/TransactionKey/PaymentMethod` in `transactionHashKey` (`transaction_key` = `intent_key`); failed signs the same string in `hashKey` and has no `status`; cancellation signs `referenceId/PaymentMethod` in `hashKey` with status `EXPIRED` or `CANCELED`. A v2 invoice reports in this shape too, with an all-digit `transaction_key`: it is confirmed from the v2 invoice record only. A rejected signature records the callback's field names on its webhook row.
- **Outstanding v2 orders (before 31 Dec 2026):** list them from `GET /v1/admin/billing/payment-transactions?gateway=fawaterak` (statuses `pending`, `failed`, `voided`; an all-digit transaction id is v2) and compare with the Fawaterak dashboard. The orders ledger alone misses wallet top-ups. Do not assume the v2 lookup answers after the cutoff. State on 14 Dec 2026 (two reconcile passes, same result): 68 pending v2 payments, 23 reported not paid, 45 the v2 lookup did not answer for (check those in the Fawaterak dashboard before 31 Dec), none granted.

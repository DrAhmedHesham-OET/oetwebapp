# Candidate Access Confirmation & Multi-Package Dashboard

Brief: "Candidate Access Confirmation & Multi-Package Dashboard" (20 Oct 2026). Implemented 21 Oct 2026.
Status: shipped; **not tested - owner QA** (the repo runs no automated QA anywhere; see AGENTS.md).

## What the learner gets

1. **Email** - one branded transactional email per activation batch, subject `Your Access Is Ready - {Product} | OET with Dr Ahmed Hesham`
   (`... Has Been Restored ...` / `... Has Been Extended ...` for those labels; `{N} new items` when several items activate together).
   Template id `learner-access-granted.v1` (`LearnerAccessEmailTemplate`). Product name, start and expiry are rendered from the saved
   catalogue and the live entitlement; a credits-only package says "practice and assessments"; no expiry line is written when there is no expiry.
2. **Bell / feed** - one `LearnerAccessGranted` notification per item ("Your access is now active: {Product}"). Dismissing the popup never deletes it.
3. **One-time dashboard popup** - first dashboard visit after the grant. Acknowledged **on the server** per activation
   (`LearnerAccessActivation.AcknowledgedAt`), so it never replays on a refresh or another device; a separate activation shows a new one.
4. **Live feedback** - an online learner gets the existing realtime toast and every query is invalidated (subscription, entitlement, credits,
   Recalls, content, active-access list) with no re-login. A 30 s poll covers a down realtime channel.
5. **My Active Courses & Packages** - compact section directly under the Primary strip (`GET /v1/me/active-access`). Primary is a highlight,
   never a filter. Only genuinely usable access is listed (Active/Trial/FreezeRequested, started, not expired, parent released). Pending,
   upcoming, frozen, suspended and expired items are not listed. Mobile: stacked rows, wrapped titles, visible count, "View all" past 4 rows.

## How it works (single source of truth)

`LearnerAccessActivationInterceptor` (an EF `SaveChangesInterceptor` registered in `DatabaseConfiguration.ConfigureDbContext`, so every process
that writes subscriptions is covered) records one `LearnerAccessActivations` row **in the same transaction** as the entitlement change (outbox).
`LearnerAccessActivationWorker` (10 s tick, every API slot, atomic claim) delivers after commit through `NotificationService`, so an email or
notification failure can never roll back access. The worker re-resolves the live entitlement before it says anything.

### Trigger map (what creates a row)

| Path | State change the interceptor sees | Row? | Trigger value |
|---|---|---|---|
| Verified gateway payment, automatic fulfilment (`LearnerService.Fulfillment`) | Subscription Draft -> Active | yes | `payment_auto` |
| Verified payment, Pending Verification | Draft -> Pending | **no** | |
| Admin approval releasing the order (`ManualPaymentService.ApproveAsync`) | Pending -> Active | yes | `pending_released` |
| Mark Fulfilled that activates web access (`BillingExpansionEndpoints`) | Pending -> Active | yes | `pending_released` |
| Mark Fulfilled, external-only delivery | Pending stays Pending (FulfilmentStatus only) | **no** | |
| Admin Quick Grant / manual allocation (`UserAccessAllocationService.GrantPackageAsync`, `AdminService.CreateSubscriptionAsync`) | Subscription created Active/Trial | yes | `direct_grant` |
| Admin grant onto a learner's pending order | Pending -> Active | yes | `pending_released` |
| Add-on / assessment pack / credits package / Recalls add-on (checkout or admin `GrantAddonAsync`) | SubscriptionItem created Active | yes | `item_added` |
| Access extension add-on | SubscriptionItem created | yes, label `extended` | `item_added` |
| Admin restore, date-extension revival, dispute resolved, cancelled reactivation | Suspended/Cancelled/Expired -> Active | yes, label `restored` | `restored` |
| Future start date | row created now, **delivered at `StartedAt`** (worker waits, re-checks) | later | |
| Primary changed, freeze/resume, dunning recovery, expiry edit, failed payment, draft/pending order, UI refresh | none of the above | **no** | |

The hidden `standalone-addon` container is skipped (its items are the product), and a first-time learner's add-on-only checkout does not announce
the catalogue's default-plan scaffold (`addon_scaffold` skip). Seeded demo data is suppressed (`LearnerAccessActivationInterceptor.Suppress()`).

### Deduplication

- A row exists only for a real transition; repeated webhooks, duplicate approvals and retries produce no transition and so no row.
- `DedupeKey = userId|kind|entityId|vN` is unique (index `IX_LearnerAccessActivations_DedupeKey`); `N` is the next activation version for that entitlement.
- Bell events use the activation id as the notification dedupe entity; the email event key is a hash of the activation ids, so re-running the same set after a crash reuses the same event.
- Several activations in one tick leave as **one** email listing every item.
- Kill switch: feature flag `access-activation-notifications` (absent = on). While off, rows wait; rows older than 14 days after taking effect are dropped as `stale`.

### Failure behaviour

Capture can never fail a save (errors are caught and logged). A delivery error returns the rows to `pending` with a 5 minute backoff (8 attempts, then
`skipped: delivery_failed`). An email-provider outage is handled by the existing notification job: the failed attempt is logged
(`NotificationDeliveryAttempts`), the job retries, access and the bell entry are unaffected.

## Admin monitoring

Admin > Notices > **Access** tab (`/admin/notifications?tab=access`, `GET /v1/admin/access-activations`): trigger, masked recipient, item, timestamps,
activation status/reason/attempts, email status and error from the delivery audit, "seen on dashboard", and a safe **Resend email**
(`POST /v1/admin/access-activations/{id}/resend-email`; only a delivered activation that is still usable; email only, no second bell entry or popup).
The Notices > Delivery tab also lists the `LearnerAccessGrantedEmail` attempts like any other event.

## Files

Backend: `Domain/LearnerAccessActivation.cs`, `Data/LearnerDbContext.AccessActivations.cs`, migration `20270215090000_AddLearnerAccessActivations`
(+ snapshot), `Services/AccessActivation/*` (interceptor, service, worker, email template), `Endpoints/LearnerAccessActivationEndpoints.cs`,
`NotificationCatalog` / `NotificationEventKey` (`LearnerAccessGranted`, `LearnerAccessGrantedEmail`, both policy-protected), `NotificationService.Delivery`
(branch for the template). Frontend: `components/domain/dashboard/{active-access-section,access-granted-modal}.tsx`, `lib/api/access-activations.ts`,
`contexts/notification-center-context.tsx` (live invalidation), `components/admin/notifications/access-activations-panel.tsx`.

## Owner QA script (production-safe, test account)

1. Admin > Users > (test learner) > Access: grant "Basic English Course". Expect within ~15 s: email, bell entry, popup on next dashboard visit,
   `My Active Courses & Packages (n)` showing the new course and the old Primary unchanged.
2. Grant a second package (e.g. a Writing add-on): a second notice; switch Primary only: no notice.
3. Gateway purchase with a manual-delivery plan: no notice until you approve / Mark Fulfilled; "external-only" Mark Fulfilled: no notice.
4. Pick a future start date: no notice now, one at the start time.
5. Open the dashboard in a second browser: the popup does not replay after acknowledging in the first.
6. Break the email provider key briefly: access stays active, the bell entry appears, Notices > Access shows the failed email and Resend works afterwards.
7. Evidence SQL (VPS, read-only): `SELECT "Status","StatusReason","Trigger","ProductName","DeliveredAt","EmailEventId" FROM "LearnerAccessActivations" ORDER BY "CreatedAt" DESC LIMIT 20;`

## Known limits / remaining risks

- Not tested - owner QA. Compile proof is the `Build images` run for the release SHA.
- Admin allow-list scope tables (`UserRecallSetAccess`, `UserMaterialFolderAccess`, `UserVideoAccess`) **restrict** access, so saving them never announces "access active".
- The first-time add-on-only scaffold plan still appears in the existing subscription list (pre-existing behaviour); it only gets no "access ready" notice.
- Link host in the email comes from `PlatformLinkService` (the configured web base URL), not a hard-coded www domain.
- Email is sent to the account's registered address; the existing pipeline does not gate transactional mail on `EmailVerifiedAt`.

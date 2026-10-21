# Candidate Access Confirmation & Multi-Package Dashboard

Brief: "Candidate Access Confirmation & Multi-Package Dashboard" (20 Oct 2026). Implemented 21 Oct 2026.
Status: shipped; owner decisions of 20 Oct 2026 (second brief) implemented 21 Oct 2026. Verification status: see "Production verification" at the end.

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
- Admin allow-list scope tables restrict access when non-empty; an EMPTY list means "everything the package includes". The update notice says so plainly ("access is now limited to ...", "restored to everything included in your package").
- The first-time add-on-only scaffold plan still appears in the existing subscription list (pre-existing behaviour); it only gets no "access ready" notice.
- Official link: see "Official website link" below. Until the public edge redirects `www/dashboard` to the app, e-mails use the app host (the www URL currently ends in a 404).


## Owner decisions of 20 Oct 2026 (second brief)

### 1. Admin access changes -> "Your Access Has Been Updated"
Newly activated access is "Access Granted"; every modification is "Your Access Has Been Updated". One consolidated notice per admin action
(`AccessChangeRecorder`, staged on the admin service's own DbContext so it commits in the same transaction; the worker also merges rows that arrive in the same tick into one e-mail).

| Admin action | Notice |
|---|---|
| Users > Access > Scope save: Recalls sets, material folders, videos added or removed | yes, names the items ("Added: Recalls - ..."); first list = "now limited to", cleared list = "restored to everything in your package" |
| Module switches turned on / off / back to default | yes |
| Overall access end date changed | yes |
| Package removed / paused | yes ("Removed: X is no longer active", "Paused: X is temporarily unavailable") |
| Package restored, revived by a date extension | yes (interceptor, status "Restored") |
| Package start/end date changed, add-on removed | yes |
| New package / add-on granted | "Access Granted" (existing) |
| Unchanged re-save, routine content maintenance, automatically included new videos, Primary switch | no |

Duplicates: no row when nothing changed; identical change within 10 minutes dropped; row id is unique per admin action.

### 2. Official website link
Required: `https://www.oetwithdrhesham.co.uk/dashboard`. **Measured on 20 Oct 2026: that URL answers 301 -> `https://oetwithdrhesham.co.uk/dashboard` -> 404**; the candidate app is on `app.oetwithdrhesham.co.uk`, whose `/dashboard` answers 307 -> `/sign-in?next=%2Fdashboard` (a logged-out learner signs in and returns to the dashboard).
The www/apex host is served by the public edge outside this repository, so the fix is an edge redirect `www.oetwithdrhesham.co.uk/dashboard` -> `https://app.oetwithdrhesham.co.uk/dashboard` (and `/sign-in`). `AccessConfirmationLinkResolver` PROVES the official URL before using it: while it does not land on a working app page, e-mails use the app host; as soon as the redirect exists they switch to the official domain by themselves (30 min cache). All links: one base URL, no tokens, no staging hosts. Button text: "Open My Dashboard".

### 3. Unverified e-mail addresses
No access e-mail goes to an unverified address. The worker still grants/records everything: the dashboard popup and bell entry appear as usual, the existing e-mail-verification code request is sent (`EmailOtpService`, reuses a still-valid code, respects the cool-down), and the row is `EmailState = held_unverified`. When the address is verified (OTP or admin "verify email"), the next worker tick sends ONE consolidated e-mail for everything held (event key = hash of the activation ids, so a second slot or a retry cannot duplicate it). Rows whose access is no longer usable are dropped; holds older than 60 days are dropped. Admin > Notices > Access shows "held" and disables resend for held rows.

Migration `20270216090000_AddAccessActivationEmailHoldAndChanges` (two nullable columns + an index; no backfill).

### 4. Durable Primary package (`Users.PrimaryPlanCode`)
Production testing (21 Oct 2026) showed the Primary badge moving after a second grant and after a dashboard visit: `Users.CurrentPlanId` holds a billing plan code AND is overwritten with the study-plan id on every dashboard load, so it can never be the durable Primary. `Users.PrimaryPlanCode` (migration `20270217090000_AddLearnerPrimaryPlanCode`, nullable, no backfill) is written only by Primary-aware code: purchase/fulfilment, admin create, "Set primary", and a grant without "Make primary" pins the current Primary first. Readers (`GetActiveAccessAsync`, `GET /v1/subscriptions/me`, admin and learner subscription views) prefer it and fall back to `CurrentPlanId` (null = the most recently changed package, the old behaviour). A new grant never changes Primary unless "Make primary" is ticked.

Production proof (test learner, release `74860cf03`): Set primary persisted across two dashboard loads; granting Basic English, a Writing add-on and Listening Recalls (Make primary off) left Primary on "Full Condensed Recorded Course + TutorBook"; suspend, restore and remove of Listening Recalls each produced a single "Access Updated" popup ("Paused", "Restored", "Removed") and the dashboard list followed.


## Final brief of 21 Oct 2026 (one dashboard, one true Primary, real e-mails, one Study Plan)

Owner brief `OET_Final_Candidate_Dashboard_Primary_Package_Email_StudyPlan_Brief.pdf`. Not tested - owner QA; compile proof is the `Build images` run for the release SHA.

### 1. P0 incident: the two access e-mails that never arrived (diagnosed on production, read-only, 22 Oct 2026)

Production evidence: the 14 access e-mails of the last 14 days that were not held had either a delivered attempt (14) or ONE suppressed attempt
(`brevo_unsubscribed`, "Brevo reported 'unsubscribed' for this address", 2 events). Active e-mail suppressions: 13 legacy GLOBAL rows
(`EventKey` null, reason `brevo_unsubscribed`), 14 `__marketing__`, 7 `__non_auth__` hard bounces, 7 legacy global `brevo_blocked`, 1 legacy global `brevo_spam`.
Root cause: `NotificationService.Consent.SuppressionAppliesToEvent` treated a legacy global row (and `__non_auth__`) as covering every non-auth event, so a
learner who once unsubscribed from marketing lost the policy-protected "Access Activated Email" (a marketing unsubscribe is not a block on a service notice).
The queue, the activation worker and Brevo were fine.

Fix (code):
- `EmailLanes.IsEssentialServiceEvent` (= the catalogue's policy-protected events) and `IsDeliverabilitySafetyReason`. For an essential event a suppression applies only when it is
  for exactly that event, was made by an admin, or is an address-safety block (`brevo_hard_bounce`, `brevo_blocked`, `brevo_spam`, `brevo_invalid_email`, `brevo_error`).
  A marketing unsubscribe, a legacy global unsubscribe and a reminder opt-out never stop it. Auth/OTP e-mail rules are unchanged.
- Self-heal: `LearnerAccessActivationService.RepairWronglySuppressedEmailsAsync` (every 10 min per process) re-sends ONCE the access e-mail whose only attempt was
  suppressed as `brevo_unsubscribed`, for a still-usable access and a verified address (event key = activation ids + `-repair`, so it cannot duplicate).
- Provider evidence: production sends through MailKit SMTP (`SmtpEmailSender`, Brevo's relay), not the Brevo HTTP API, so BOTH senders now implement `IEmailReceiptSender`. Every
  access e-mail carries its delivery-attempt id as the `X-Mailin-custom` header; Brevo echoes it in the delivery webhook, which now updates exactly that attempt
  (Sent = provider accepted -> Delivered / Opened / Clicked / Bounced; a bounce is final). The SMTP server's own reply and any message id in it are kept on the attempt
  (`MessageId`, `ResponsePayloadJson`) and matched second; only when neither matches does the webhook fall back to the old "newest accepted e-mail of the account"
  guess. A fan-out retry no longer re-sends an e-mail whose attempt moved past "Sent".
- Honest admin status: Admin > Notices > Access shows Held / Queued / Suppressed / Failed / Provider accepted / Delivered / Bounced with queued, accepted and delivered times,
  the provider message id, the error and the full retry history (`emailDelivery` on `GET /v1/admin/access-activations`), with an Email status filter. Resend refuses a second
  resend inside 60 s (`too_soon`).

### 2. One package card, one true Primary

`GET /v1/me/active-access` returns the Admin-designated Primary FIRST with its own genuine details (`features`, `remainingDays`, `statusLabel`, `includesCompanion`) and every other
usable product after it; `count` is the usable number. The Primary is read from `Users.PrimaryPlanCode` only (never purchase order or list order). A Primary that is paused, frozen,
expired or past due is listed with its honest status and "View status"; a draft, a pending order and a cancelled package are not owned access and are never featured. The features come from
that package's own subscription row and plan (writing / speaking balances, Tutor Book, Basic English, plan modules); nothing is taken from account-wide totals and no price is returned.
`components/domain/dashboard/active-access-section.tsx` always renders (loading, error with retry, "No active courses or packages yet", one, many), featured Primary + compact rows
in the same card; the separate `DashboardSubscriptionStrip` and the price chip are gone. A purchase, a payment approval and an admin grant now only FILL an empty Primary
(`LearnerUser.AdoptPrimaryPlanWhenNone`); only "Set primary" / "Make primary" (or removing the Primary package) changes it.

### 3. Navigation and Study Plan

The Placement card left the dashboard (its routes, resume, history and results are untouched); the side menu lists "Free English Placement Test" second and "My Study Plan" third
(bottom navigation unchanged). The dashboard has ONE "My Study Plan" section (`study-plan-section.tsx`) with one dynamic call to action (`Set Up My Study Plan` -> `/goals` before a goal exists,
`Open My Study Plan` -> `/study-plan` afterwards) and a short verified progress summary; the duplicate "View Full Plan", "Build Study Plan", "View Study Plan" and "No live dashboard priorities" prompts are removed.
`GET /v1/study-plan/summary` (`StudyPlanSummaryService`) is the one factual summary read by the dashboard, the Study Plan page (`study-plan-progress-panel.tsx`) and Sami: saved goal, plan state and,
per subtest, attempted / completed / graded / pending / failed, latest and previous result, trend, target and weak areas. Listening and Reading come from the paper attempts, Writing from released
graded letters only (a letter inside its release window never moves anything), Speaking from the same results the History page shows, weak areas from the learner's own evidenced errors.
Sami (`companion_get_study_plan`) reads the saved goal, targets and this progress so it never re-asks; `companion_preview_study_plan` accepts `target_scores`, lists what `will_save`, and
`companion_create_study_plan` saves exam date, hours, weak subjects and target scores to the same goal only after the learner confirms in a later message.

### Known limits

- The e-mail repair covers the one wrongly applied reason (`brevo_unsubscribed`); a hard bounce, spam complaint, blocked or invalid address is still, correctly, never e-mailed.
- "Unavailable days" are not a stored goal field; Sami's availability service (night shifts, long shifts, travel mode) already shapes the plan, and the Goals page keeps weekly hours.
- Inbox receipt proof for the two recipients needs the owner's inboxes; the admin ledger and the provider webhook now show accepted vs delivered with the message id.

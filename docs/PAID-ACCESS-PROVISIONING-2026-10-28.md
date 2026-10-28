# Paid-access provisioning and the Admin Home fulfilment alert (owner brief, 28 Oct 2026)

Brief: `OET_Production_Bug_Fixes_and_Website_UI_Final_Brief.pdf`, Part A (this web app). Part B (three website UI changes) lives in the website repo.

## 1. Incident 01: a fulfilled package left the libraries empty

**What the production data showed (read-only SQL, 28 Oct 2026).** The owner's Ultimate Medicine test account is correct in every layer the brief lists: the order is linked to the right plan and version, `Subscriptions.Status = Active`, `FulfilmentStatus = fulfilled`, a 12 month window, `plan.DashboardModulesJson` lists `MaterialsLibrary`, `VideoLibrary`, `Recalls` and `BasicEnglish`, 126 videos and 135 Materials folders are published, and no billing or entitlement code changed that day. So the resolver grants the modules from the package alone.

**Root cause.** A per-user module switch is stored in `UserModuleOverrides` and an "off" row beats the package (`EffectiveEntitlementSnapshot.IsModuleEnabled` checks the deny set first). Two things created "off" rows nobody meant:

1. The admin access editor treated "no override stored" as an unchecked box (`createEmptyUserAccess`, `isModuleEnabled(...) ?? false`) and, on any save, wrote ALL FOUR switches. Every unchecked box became a stored "off" that hid the package's own module. The same editor made it look as if ticking four boxes was part of normal set-up.
2. Nothing cleared an old "off" row when a package was later bought and fulfilled, so a test account (or any learner) with an old Quick Grant preset stayed locked out of what the new purchase includes.

Production evidence: 4 learners with an active course package and Materials/Videos switched off by a stored row (Full Pharmacy x2, Nursing Premium, Speaking Crash). Of the 202 active course packages, 24 have verified payment evidence and 178 are admin grants.

Ruled out by reading the code and data: cache staleness (15 s cap, invalidated on commit), the service worker (network first), plan or version rows, expiry window, profession scope, material audiences (130 folders inherit, 5 are Everyone, none are plan-restricted).

## 2. What changed

| Where | Change |
| --- | --- |
| `UserModuleSwitches` (new) | One definition of what a package grants and of a stale "off" switch. |
| `UserAccessAllocationService.PutScopeAsync` | Stores a module switch only when it DIFFERS from what the packages grant. An unchanged box is "no override". Quick Grant presets that deliberately restrict (for example Recalls only on a Full Course) are still stored. |
| `UserAccessDto.PackageModules` | The editor now starts from the package state: a box is ticked because the package includes it (`ModuleToggles`, `manage-access-panel`, `lib/user-access.ts`). |
| `MarkSubscriptionFulfilled`, `ManualPaymentService.ApproveAsync`, `ApplyCheckoutCompletionAsync` (automatic activation) | When a package becomes usable, per-user "off" rows for modules that package grants are removed (audit action `access.stale_module_denials_cleared`). One fulfilment action grants the whole package. Switches that grant MORE than the package are untouched. |
| `MarkSubscriptionFulfilled` | Explicit `IEffectiveEntitlementResolver.Invalidate(userId)` after the transaction commits, so a read between save and commit cannot re-cache the old state. |
| Learner `/materials` and `/videos` | Quiet re-read when the app regains focus and every 30 s while empty (`useRefreshWhenVisible`), so an already signed-in learner sees the package without logging in again. |
| Admin > Billing > Orders > Access check | Read-only audit of ACTIVE packages with verified payment evidence (completed gateway payment or approved/paid proof) that hide content, and a guarded "Repair leftover switches" action. |

Existing buyers: `GET /v1/admin/billing/access-audit/` and `POST /v1/admin/billing/access-audit/reconcile` (`PaidAccessAuditService`). Repair removes only an "off" switch written BEFORE the package became usable (it cannot have been a deliberate restriction of that purchase). A switch written after is reported as "Review" and never touched. Admin-granted packages (no payment evidence) are counted, not checked. E-mail addresses are masked. Audited (`access.reconciled_paid_package`), idempotent, calls no AI provider. Dry run on production before shipping: 24 verified-paid active packages, 1 with a switch written a month after activation (reported as Review, not repaired), 0 broken plan or version links.

## 3. Incident 02: Admin Home pending-fulfilment alert

The 18 Oct Admin redesign (`48b135888`) deleted `FulfilmentAlertBanner` and left only a counter tile that added proofs to orders. Restored on Home as an actionable banner ("Action required - Billing", live count, **Review Pending Orders** to `/admin/billing/orders?view=orders&tab=fulfilment`), shown for roles with billing read. Payment proofs awaiting review are a separate quieter line, never added to the order count.

- The count now comes from `PendingFulfilmentQueue.Query`, the same query that lists Orders > Fulfilment, so Home always equals the queue (paid evidence only; abandoned carts and unverified proofs excluded).
- The backend alert routes were stale (`/admin/billing/manual-payments?...` only worked through a redirect); they now point at the live Orders tab, and the tab opens on first paint.
- The shared store re-reads right after any fulfil, approve, reject, waive or reopen, so the banner, the Billing badge and the bell clear at once.

## 4. "Failed jobs" tile (report only, nothing changed)

138,387 failed jobs is an all-time counter. 138,241 of them are `NotificationFanout` jobs created between 29 May and 7 Jun 2026; nothing in that type has failed since. Billing and fulfilment job types do not contribute. The tile is labelled "All time"; a windowed count would be a separate change.

## 5. Not tested

Owner QA: no automated tests exist or were run (repo directive). Verified by compilation in `Build images` and the post-deploy health proof only. Per-client checks (Web, Android, iOS, Windows, macOS) share this one backend and web build; there is no per-platform entitlement code to test separately.

Owner QA script: (1) with a pending paid test order open Admin Home: the banner shows with the right count and its button opens Orders on the fulfilment tab; (2) click Mark Fulfilled: the banner clears within seconds; (3) sign in as that learner on a second device, no switches ticked: Materials and Videos fill within 30 s of the page being open, or at once on reload; (4) Orders > Access check > Run check, then Repair if it lists "Repairable" rows.

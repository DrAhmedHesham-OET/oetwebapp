# A1. Subscription freeze and "My Subscriptions & Packages" (owner handover, 2 Nov 2026)

Scope: handover sections 01 (information architecture), 02 (subscription freeze, both pages), 06 (freeze acceptance rows) and Part E (all platforms).
Status of this document: **implementation report, written from the code. Nothing here has been run or tested: "NOT RUN - owner QA".** Every number in the worked examples is computed from the algorithm below and is a worked example, not a test result.

## 1. What existed before, and what changed

| Area | Before | Now |
| --- | --- | --- |
| Freeze systems | Two unconnected ones. (A) the account freeze (`AccountFreezeRecord`, `/v1/freeze*`) was only a read-only overlay: it snapshotted nothing and did not stop any clock. (B) a per-subscription freeze (`/v1/subscriptions/.../request-freeze`, `/pause`, `/resume`) that always needed admin approval. | One freeze for the candidate: the account freeze. It is now a real pause of every time-limited entitlement. The four learner-facing system-B endpoints answer `409 freeze_use_account_freeze`. The admin handlers for system B are unchanged. |
| Resume | A candidate could not end a freeze (only an admin could). Ending overwrote the scheduled end with "now". | `POST /v1/freeze/{id}/resume`. The scheduled end is kept in `AutoResumeAt`; the real end is `ActualResumeAt`. |
| One freeze | "Once per subscription purchase": buying a plan reset the entitlement. | **One self-service freeze per account, ever.** The purchase reset is removed; the freeze records themselves are the proof (so accounts that had a reset still count as used). |
| Duration | Default length was the policy minimum (1 day). | Default and maximum = the policy maximum, never more than 365 days. Automatic resume at start + that length. |
| Where the candidate finds it | `/freeze` and a panel on the billing page; `/account/subscriptions` (system B), linked from nowhere. | **Settings > My Subscriptions & Packages** (`/settings/subscriptions`). `/freeze` and `/account/subscriptions` redirect there. The billing page has a small link card. |
| Credits / add-ons / companion access | Kept ticking during a freeze. | Paused with their own clocks (section 5). |
| Reminders | Study nudges kept firing to frozen candidates. | Suppressed while a freeze is running (section 9). |

## 2. How a candidate freezes and resumes

1. Settings > **My Subscriptions & Packages** (`/settings/subscriptions`). The top card says: "You can pause your paid access once for up to 365 days. Remaining time will be preserved."
2. **Freeze my subscriptions** opens a confirmation modal: "This one-time freeze cannot be used again. Your paid access will pause until you resume or the maximum period expires. Your progress and remaining validity will be saved."
3. Confirming sends `POST /v1/freeze/request` with an empty body. The server clock decides the start; the length is the maximum. The record, the paused entitlements, the audit event and the "frozen" message are written together (one save), so a lost race on the one-current-freeze index leaves nothing half-done.
4. While frozen the card shows "Subscription Frozen", the start date, the automatic resume date, every preserved entitlement with the validity saved for it, and one button: **Resume My Subscriptions**.
5. Resume sends `POST /v1/freeze/{id}/resume`. The page then shows "Your subscription is active again" with the updated expiry dates.
6. If the candidate does nothing, the freeze resumes by itself at `AutoResumeAt` (at most 365 x 24 hours after the start) and sends the transactional message "Your subscription has resumed".

Dates on the page are shown in the candidate's saved time zone (`lib/domain/local-time.ts`); every decision (eligibility, expiry arithmetic, resume) uses the server clock only.

## 3. Who can freeze (server rules)

A self-service freeze is refused unless all of these hold (`LearnerService.Freeze.cs`, `BuildFreezeEligibilityAsync`):

- the freeze policy is enabled and self-service is on (Admin > Subscription Freezes > Policy);
- there is no open freeze (running, scheduled or waiting for approval);
- the account has not already used its one self-service freeze (any started self-service freeze, whatever its end);
- there is real, paid, time-limited access with time left: a course package, an add-on, a practice-credit lot or a credit grant. Expired access, a package that has not started and the internal sign-in clock do not count. The policy flags `AllowActivePaid`, `AllowTrial` and `AllowComplimentary` still apply to packages;
- the requested length (only if a client sends one) is within the policy minimum and `min(policy maximum, 365)` days.

The reason field of the old flow is not asked (the approved modal has none); the "reason required" policy switch is not applied to this flow and a default reason is stored.

If the policy approval mode is `AdminApprovalRequired`, the request waits as `PendingApproval` and the page says so; on approval the chosen length runs from the approval moment.

## 4. One-time enforcement

- The check is in `RequestFreezeAsync`, `BuildFreezeEligibilityAsync` and the `selfFreeze.used` value the page reads, all through `HasUsedSelfServiceFreezeAsync`: the entitlement flag **or** any self-service record that started (Active, Completed or ForceEnded).
- The purchase reset (`ResetFreezeEntitlementForNewPurchaseAsync`) is deleted. A freeze cancelled or rejected **before** it started still releases the flag (it was never used).
- A concurrent second request hits the existing unique index "one current freeze per user" and gets `409 freeze_limit_reached`.
- Every client uses the same endpoint, so a second freeze fails on Android, iOS, Windows, macOS and the web in the same way.
- An administrator can still create a freeze for a candidate, including an override of eligibility (Admin > Subscription Freezes > Manual). That freeze is not self-service, so it does not use up the candidate's one freeze, and the candidate cannot end it (`403 freeze_admin_managed`).

## 5. What is paused, and exactly how (`Services/AccountFreezePauser.cs`)

The pause keeps one rule: **while frozen, every clock is parked at `automatic resume time + the validity that was left`**, which is never earlier than the freeze can end, so nothing can lapse during the freeze. The exact validity left (in 100 ns ticks, plus whole seconds) is saved on the freeze record (`PausedEntitlementsJson`). On resume every entitlement is set to the **absolute** value `resume time + saved validity`, so retries, double clicks and a racing job cannot extend anything twice.

| Entitlement | Stored in | While frozen | On resume |
| --- | --- | --- | --- |
| Course package (not the hidden add-on container) | `Subscription` | Status `Frozen` (paid content blocked by the entitlement resolver), `ExpiresAt` parked, `FrozenSince`, `PreservedRemainingDays` (legacy days, rounded up) set; `ChangedAt` untouched so the primary package does not move | previous status (Active or Trial) back, `ExpiresAt = resume + saved`, `FrozenSince` / `PreservedRemainingDays` cleared. A package with no end date is blocked while frozen and has no clock to save. |
| Add-on | `SubscriptionItem.EndsAt` (and `StartsAt` if it had not started) | parked | `EndsAt = resume + saved` |
| Practice-credit lot | `AiPackageCreditLot.ExpiresAt` (and `ValidFrom` if not yet started) | parked; the account-level expiry is re-derived from the lots | restored the same way |
| Credit-ledger grant (purchase / course gift) | `AiCreditLedgerEntry.ExpiresAt` | parked (the ledger sweep and allocation honour `ExpiresAt`, so it cannot be expired meanwhile) | restored |
| Companion (Sami) grant with an end date | `CompanionUserAccess.ExpiresAt` | parked | restored |
| Sign-in access period | `LearnerUser.AccessExpiresAt` | parked, so a long freeze can never lock the candidate out of signing in to resume (honours the admin-cap flag: it is shifted, not replaced) | restored |
| Hidden add-on container | `Subscription` (`standalone-addon`) | only its `ExpiresAt` clock is parked, never its status | restored |

Never touched: credit balances, counters (Writing / Speaking / mock allowances), attempts, completed scores, submitted work, invoices. Not paused on purpose: `LearnerAccessActivation.ExpiresAt` (a delivery record for the activation e-mail, not an entitlement), admin policy overrides (`ListeningUserPolicyOverride`, `ReadingUserPolicyOverride`, `AiUserQuotaOverride`) and operator AI-credit grants.

Safety around the pause:

- A paused entitlement whose expiry is changed by someone else while frozen keeps the change: the difference is added to its saved validity (this is how an "Extend access" add-on bought while frozen works, with no special code in the extension path).
- A package that is reactivated while frozen (a new plan purchase that reuses the row) is paused afresh; its old pause is marked `superseded`.
- A package cancelled or replaced while frozen is not restored (`skipped: changed_during_freeze`), so a cancel is never undone by a resume.
- An open per-subscription freeze request of the old system (`FreezeRequested`) is closed as superseded when the account freeze starts.
- `AiPackageCreditService` now treats a **Frozen** package as still owning its add-on credits (it used to reverse them whenever an admin opened the access screen of a package that was not Active). Objective Listening/Reading practice credits are refused while the account is frozen (`account_frozen`), so a credit-only candidate cannot practise during a freeze; the balance is untouched.

## 6. Purchases made during a freeze

`ReconcileActiveFreezeAsync` pauses anything the freeze has not paused yet. It runs: at the end of checkout fulfilment (`ApplyCheckoutCompletionAsync`, which also serves offline approvals), after every `AddonGrantProcessor.ApplyAsync` (webhook add-on grants and administrator add-on grants), and in the periodic sweep for every running freeze (Admin > Settings > All backend tunables > "Frozen-account pause check interval", default 15 minutes) as the safety net for anything else, such as an administrator granting a package to a frozen candidate.

New items use their own creation time as the start of the pause, so their validity starts at the resume, not at the purchase (a lot / add-on / credit grant keeps its exact purchased duration; a package row uses its last change time, so a lag of milliseconds is possible; for the sweep path a package granted by an administrator can lose up to one sweep interval).

## 7. Automatic resume and notifications

- `FreezeEnd` job at `AutoResumeAt` and the periodic `ReconcileFreezeLifecycleAsync` both call the same `ResumeByIdAsync`: one transaction, a row lock on PostgreSQL, and a no-op when the freeze is already finished. The job is queued at creation and left in place after an early resume (it finds the record finished and stops).
- Messages use the existing events: `LearnerFreezeStarted` ("Your subscriptions are now frozen ... resume automatically on <date>") and `LearnerFreezeEnded` (title "Your subscription has resumed"; the body says whether the candidate, the automatic resume or an administrator ended it and lists the new expiry dates in the candidate's time zone). Both are now in `NotificationCatalog.ProtectedEventKeys`, so they are always delivered. They are deduplicated per freeze, so a retry never sends twice. E-mail goes through the existing notification e-mail path.

## 8. Access while frozen

Paid content is blocked (frozen packages resolve to the free tier; `subscription_frozen`). Sign-in, settings, support, billing, checkout, wallet, history, goals, onboarding, the study plan (except regeneration) and Score Guarantee claims stay available: the blanket write gate `EnsureLearnerMutationAllowedAsync` was removed from those operations.

Residual list (gate kept on purpose, all consume paid practice or allowance): attempt create / heartbeat / answer save / objective submit (`LearnerService.Attempts`), Writing paper attach, draft save, submit and revision (`LearnerService.Writing`), Speaking upload session, upload, complete, submit and retry (`LearnerService.Speaking`), speaking mock sets and bridge, tutor review requests, study-plan regeneration (starts a generation job), and Score Guarantee activation and new referral codes. A free-tier-only check was not possible at these call sites without reading each content item, so they stay closed while frozen; this is listed so the owner can decide whether to open any of them.

## 9. Reminders suppressed while frozen

Study-plan reminders (`StudyPlanReminderWorker`), low-credit and inactive-learner nudges (`RunDripCampaignDispatchAsync`) and Sami weekly progress / positive-moment messages (`CompanionProgressNotificationService`) skip candidates with a running freeze. The renewal and expiry sweeps already only look at Active packages, and `SubscriptionExpiryWorker` never expires a Frozen package. Booked-session reminders are transactional and are not suppressed.

## 10. Admin

- Admin > **Subscription Freezes** (existing page): each record now shows who started it, the start, the **automatic resume** and **actual resume** (Europe/London) and how many entitlements were paused. Create (manual / override), Approve, Reject, End and Force end all still work, and End / Force end now restore every entitlement through the same engine as the candidate's Resume.
- **Export freeze & entitlement audit (CSV)** button (`GET /v1/admin/freeze/audit-export`, permission `AdminFreezeRead`): one row per freeze per paused entitlement - candidate, freeze id, started by, status, start, scheduled automatic resume, actual resume, how it ended, entitlement type and name, state, validity saved (days and seconds), expiry before the freeze, restored expiry, whether it was added during the freeze. Cells are quoted and formula-safe; capped at the newest 5,000 freezes.
- Audit events (`AuditEvent`): "Subscriptions frozen", "Access added during a freeze was paused", "Subscriptions resumed by the candidate / automatically / by an administrator", each with a JSON detail of the per-entitlement figures, plus the existing admin action events.
- Admin switch: Admin > Settings > All backend tunables > "Frozen-account pause check interval" (minutes).

## 11. Worked examples (computed from the algorithm, not test results)

Let the freeze start at T0 (server time); the maximum length is 365 days, so `AutoResumeAt = T0 + 365 d`.

**Handover acceptance case.** Course A has 360 d left, website practice credits have 108 d left, freeze 180 d then resume.
- At T0: saved course validity 360 d, credits 108 d. Parked: course `ExpiresAt = T0 + 365 d + 360 d`, credit lot `ExpiresAt = T0 + 365 d + 108 d`, status `Frozen`.
- Resume at `T0 + 180 d`: course `ExpiresAt = T0 + 180 d + 360 d` -> **360 d remain**; credits `ExpiresAt = T0 + 180 d + 108 d` -> **108 d remain**. Separate clocks, no double extension; pressing Resume a second time changes nothing.

**Automatic resume.** Same account, nobody resumes: at `T0 + 365 d` the job restores course `T0 + 365 d + 360 d`, credits `T0 + 365 d + 108 d` (360 d and 108 d remain).

**Add-on bought during the freeze.** A 30-day add-on bought at `T0 + 10 d` (ends `T0 + 40 d`) is paused at once with 30 d saved. Resume at `T0 + 100 d`: it ends `T0 + 130 d`.

**"Extend access" bought during the freeze.** Course frozen with 360 d saved; a +30 d extension moves the parked value by 30 d; the next reconcile adds 30 d to the saved validity (390 d). Resume at any time: 390 d remain.

**Package with no end date.** Blocked while frozen, status restored on resume, nothing to save.

## 12. Files

Backend: `Domain/Entities.cs` (3 columns), `Data/Migrations/20270302090000_AccountFreezeRealPause.cs` and the model snapshot, `Services/AccountFreezePauser.cs` (new), `Services/AccountFreezeEntitlements.cs`, `Services/LearnerService.Freeze.cs`, `Services/LearnerService.SubscriptionOverview.cs` (new), `Services/LearnerService.Fulfillment.cs`, `Services/LearnerService.Subscriptions.cs`, the gate removals in `LearnerService.Profile/Wallet/Checkout/Growth/StudyPlan.cs`, `Services/AdminService.Freeze.cs`, `Services/BackgroundJobProcessor.BillingAndFreeze.cs` and `.Maintenance.cs`, `Services/Billing/AddonGrantProcessor.cs`, `Services/Billing/AiPackageCreditService.cs` and `.Ledger.cs`, `Services/Planner/StudyPlanReminderWorker.cs`, `Services/Companion/CompanionProgressNotificationService.cs`, `Services/NotificationCatalog.cs`, `Services/TunableConfig/Tunables.Workers.cs`, `Endpoints/LearnerEndpoints.cs`, `Endpoints/BillingSubscriptionEndpoints.cs`, `Endpoints/AdminBillingOpsEndpoints.cs`.
Frontend: `app/(learner)/settings/subscriptions/page.tsx`, `components/settings/subscriptions-settings-view.tsx`, `lib/types/subscriptions-overview.ts`, `lib/types/freeze.ts`, `lib/api/admin-operations.ts` + `lib/api.ts` (`resumeFreeze`, `fetchSubscriptionsOverview`, `downloadAdminFreezeAuditCsv`), `lib/freeze-copy.ts`, `app/(learner)/freeze/page.tsx` and `app/account/subscriptions/page.tsx` (redirects), `app/(learner)/billing/page.tsx` (link card), `app/admin/freeze/page.tsx`. Deleted: `components/billing/FreezeRequestModal.tsx`, `components/billing/SubscriptionCard.tsx`.
The Settings navigation entry that links to the page is added by the Settings workstream (`/settings/subscriptions` is the route).

## 13. Platforms (Part E)

The Android, iOS, Windows and macOS apps load the remote web origin, so this web and API release reaches all of them on deploy; there is nothing to build or submit for the freeze itself. Freeze state, the one-time rule, the resume and the expiry arithmetic are all server-side, so a freeze started on one client is frozen everywhere and a second freeze fails on every client. An app version that is already installed and cached shows the new page after a normal reload / relaunch. Store-build and TestFlight status are not part of this change and are reported PENDING / not applicable until the owner's own platform checks are done.

## 14. Owner test procedure (result column: NOT RUN - owner QA)

| ID | Scenario | Steps | Expected | Result |
| --- | --- | --- | --- | --- |
| F-01 | Find the page | Sign in as a candidate with an active course; Settings > My Subscriptions & Packages | Every package shows exact name, profession, status, activation date, expiry, time left; credits and add-ons listed with their own dates; purchase history and a support link | NOT RUN - owner QA |
| F-02 | Freeze once | Press Freeze my subscriptions, read the modal, confirm | "Subscription Frozen", start date, automatic resume date (start + 365 days), each preserved entitlement, Resume My Subscriptions button; a "frozen" message arrives | NOT RUN - owner QA |
| F-03 | Access while frozen | Open a paid practice / course page; open Settings, Support, Billing, history | Paid content is blocked; account, settings, support, billing and history work | NOT RUN - owner QA |
| F-04 | Separate clocks (acceptance case) | Use an account with a course of 360 days and credits of 108 days; freeze; resume after any time | Course still 360 days, credits still 108 days (compare the page before and after) | NOT RUN - owner QA |
| F-05 | Early resume | Press Resume My Subscriptions; press it twice quickly | Text "Your subscription is active again", updated expiry dates; the second press changes nothing | NOT RUN - owner QA |
| F-06 | No second freeze | After F-05, open the page; also try a second request from another device | The freeze button is replaced by "Your one-time freeze has already been used"; the API answers 409 | NOT RUN - owner QA |
| F-07 | Buying a plan does not renew the freeze | After F-05 buy another package; open the page | Still used; no new freeze offered | NOT RUN - owner QA |
| F-08 | Automatic resume | In a test account, have an admin create a manual freeze ending in a few minutes; wait | Entitlements restored at the end time; one "Your subscription has resumed" message, not two | NOT RUN - owner QA |
| F-09 | Purchase during a freeze | While frozen, buy an add-on (or an access extension) | The new item shows "Frozen" with its full duration saved; after resume it runs for its full purchased time | NOT RUN - owner QA |
| F-10 | Admin freeze | Admin > Subscription Freezes > Manual: create, then End | Entitlements paused and restored; the record shows start, automatic resume and actual resume | NOT RUN - owner QA |
| F-11 | Admin-managed freeze | Candidate with an admin-created freeze opens the page | No Resume button; the page says only the team can end it | NOT RUN - owner QA |
| F-12 | Audit export | Admin > Subscription Freezes > Export freeze & entitlement audit (CSV) | CSV downloads with one row per freeze per entitlement, saved days and restored expiry | NOT RUN - owner QA |
| F-13 | Reminders | Freeze a test account that has a study plan; wait through a reminder hour | No study reminder, inactive nudge or Sami progress message is sent | NOT RUN - owner QA |
| F-14 | Old links | Open `/freeze` and `/account/subscriptions` | Both redirect to Settings > My Subscriptions & Packages | NOT RUN - owner QA |
| F-15 | Old API | Call `POST /v1/subscriptions/me/pause` | 409 `freeze_use_account_freeze` | NOT RUN - owner QA |
| F-16 | Cross-device | Freeze on Android; open the web app, iOS, Windows and macOS with the same account; resume from a different device | Frozen everywhere, resumed everywhere, expiry clocks identical | NOT RUN - owner QA |
| F-17 | Sign-in during a long freeze | Freeze a candidate whose master access date is shorter than the freeze; sign out and in again | Sign-in works; after resume the access date is moved by the frozen time | NOT RUN - owner QA |
| F-18 | Existing balances | Compare credit balances, Writing / Speaking allowances and scores before the freeze and after the resume | Unchanged | NOT RUN - owner QA |

## 15. Known limitations and open decisions

- **Not tested.** Nothing was compiled, run or checked by the author; it is built by the release pipeline and verified by owner QA.
- Residual write gate (section 8): the listed paid-practice operations stay closed while frozen. Opening any of them is a one-line change per method.
- Standalone credit-only candidates: objective Listening / Reading credits are blocked while frozen through the credit service; Writing / Speaking credits are blocked through the write gate. Other credit-spending modules that do not pass either (for example some mock paths) are not separately guarded.
- A legacy credit account that has no lots and gets its first lot created while frozen is not re-keyed to the account's saved clock (the lot is paused from its creation time). Rare; documented rather than handled.
- A package whose start date is still in the future when the freeze starts is paused when it starts (validity measured from that moment).
- A candidate cannot choose a shorter freeze in the UI (the approved wording is "up to 365 days, resume manually or automatically"); the API still accepts an end date inside the policy window.
- Access granted to a frozen candidate by an administrator (Grant package / re-grant, Mark as Fulfilled, Extend subscription) is paused at once (3 Nov 2026): each of those calls `ReconcileActiveFreezeAsync` before it returns. The periodic sweep (admin-set interval, default 15 minutes) stays as the safety net for any other grant route; candidate purchases are paused immediately.
- "Another self-service freeze for this candidate" is not a switch: the owner's rule is one ever, and the admin override is a manual freeze. If the owner wants a one-click "grant another freeze", it needs a decision.
- Migration `20270302090000_AccountFreezeRealPause` is hand-authored; the model snapshot was edited to match. The pipeline's pending-model-changes check is the proof.

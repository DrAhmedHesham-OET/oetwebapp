# Delivery report: candidate settings, add-ons and discount codes

Handover: "Final / Consolidated Product Handover", 2 November 2026 (17 pages).
Status of the whole delivery: **code complete, not tested. No test was run by the engineer; the owner verifies by hand** (repo directive of 2026-10-06: no automated QA of any kind, and the engineer never claims a test passed). Every PASS/FAIL cell that needs a real account, device or checkout reads `NOT RUN - owner QA`.

## 1. Developer acknowledgement (the handover asks for this first)

| Workstream | Already existed | Changed in this delivery | Report |
|---|---|---|---|
| A. Settings and freeze | Two disconnected freeze systems (an account-level read-only overlay and a per-subscription freeze needing admin approval); one-time freeze entitlement that **reset on every new purchase**; Settings with raw notification event switches and a static time-zone list; Paper/Computer selector with a second, write-nothing "Switch to Computer-Based" link | One real entitlement pause (per-entitlement clocks), one freeze ever, manual and 365-day automatic resume, "My Subscriptions & Packages", five notification groups, candidate-local time zone with auto/manual and quiet hours, one exam-format preference behind every entry point, cleanup | [A1 freeze](2026-11-02-A1-freeze-and-subscriptions.md), [A2 settings](2026-11-02-A2-settings-notifications-timezone.md) |
| B. Add-on eligibility | Eligibility decided by three flags stored per plan row and a narrow subscription lookup | One rule by plan-code family (the owner's matrix) used by quote, checkout, catalogue, entitlement snapshot, admin matrix; admin PASS/FAIL check and per-learner diagnosis | [B](2026-11-02-B-addon-eligibility.md) |
| C. Discount codes | A versioned coupon table with a basic admin editor; discounted total reached every online gateway; no product-level eligibility, no final-price mode, UTC-in-browser schedule, no reporting | Admin workspace Marketing > Discount Codes: per-line product eligibility, three discount modes, London-time schedule, Scheduled/Paused lifecycle, duplicate, stop, usage limits, atomic redemption ledger, bank-transfer amount validation, CSV/Excel reports | [C](2026-11-02-C-discount-codes.md) |

Platform testing owner: the project owner (manual QA). Implementation owner: the engineering assistant that wrote this change. Reviewer: an independent read-through of each workstream for compile and snapshot errors was run before shipping (see section 5); it is a code read, not a build.

## 2. Platform coverage (Part E)

Android and iOS (Capacitor) load `https://app.oetwithdrhesham.co.uk`; Windows and macOS (Tauri) navigate to the same origin. **All server rules and web screens in this delivery therefore reach every platform on the same deploy, with no store build.** The server is the single source of truth for freeze, eligibility, coupon price/timing and reporting, so a stale client cannot bypass it.

| Platform / surface | What changes | Store build needed | Status |
|---|---|---|---|
| Public website | Catalogue add-on eligibility, coupon checkout | No | Deployed with the release once `Deploy production` is green; verification NOT RUN - owner QA |
| Web App, desktop and mobile browsers | Everything in A, B, C | No | Same; NOT RUN - owner QA |
| Android app | Same screens inside the webview | No | Same; NOT RUN - owner QA |
| iOS app | Same | No | Same; NOT RUN - owner QA |
| Windows desktop app | Same | No | Same; NOT RUN - owner QA |
| macOS desktop app | Same | No | Same; NOT RUN - owner QA |
| Admin Panel + API | Freeze audit export, Eligibility check, Marketing > Discount Codes | No | Same; NOT RUN - owner QA |
| **Mobile push (Android/iOS)** | Not part of this delivery: registration is disabled in the app (`FCM_REGISTRATION_ENABLED = false`); the Settings screen now says so honestly instead of showing a working-looking toggle | **Yes (native rebuild with Firebase config)** | **PENDING** (not deployed, not done) |

### End-to-end cross-device scenarios to run

| ID | Scenario | Result |
|---|---|---|
| X1 | Freeze on Android, inspect the same account on Web, iOS, Windows, Mac: access frozen everywhere; resume from another client; each expiry clock preserved; a second freeze fails on every client | NOT RUN - owner QA |
| X2 | Add-on matrix at every catalogue/checkout entry point on every platform; purchased add-ons appear consistently | NOT RUN - owner QA |
| X3 | Admin enables a code: every eligible entry point shows the identical discounted GBP total and sends it to the gateway; pause/expiry blocks new uses everywhere including stale clients | NOT RUN - owner QA |
| X4 | Notification groups, Paper/Computer choice and selected time zone persist across devices; unsupported push controls are not shown as enabled | NOT RUN - owner QA |

For each row record: platform, OS or browser, app version/build, route tested, screenshot or recording, expected vs actual, PASS/FAIL. If a native app opens the shared web checkout, test that exact in-app route.

## 3. Exports and admin tools delivered (section 15 "Exports")

| Export | Where |
|---|---|
| Candidate freeze / entitlement audit (CSV) | Admin > Freeze > "Export freeze and entitlement audit" (`GET /v1/admin/freeze/audit-export`) |
| Add-on permission test matrix (CSV) and per-learner diagnosis | Admin > Billing > Eligibility > "Approved-rule check" > Export CSV |
| Coupon campaign and transaction reports (CSV, Excel) | Admin > Marketing > Discount Codes > a campaign > Report / Export |

## 4. Definition of done, as the owner can check it

A non-technical candidate can find subscriptions (Settings > My Subscriptions & Packages), freeze or resume once, manage five sensible notification groups, and set a time zone or exam format; the original entitlement rules, admin privileges and learning history are untouched. An administrator can run a discount campaign end to end from the admin panel without a developer.

## 5. Open items, defects and decisions for the owner

| # | Item | Owner |
|---|---|---|
| 1 | Nothing in this delivery has been executed. The first compile is the `Build images` run; two hand-written migrations and snapshot edits are the highest-risk part | CI, then owner |
| 2 | Learners who never touched notification settings stop receiving the 12 study-motivation and promotional notifications until they opt in (the "never auto-enrol" rule). Keeping existing study-plan reminders would need a one-off migration to explicit opt-ins | Owner decision |
| 3 | Tutor Book add-on for enrolments that already include the Tutor Book (Ultimate, GBP 165 bundle, Crash Complete): they qualify, a second copy is blocked as "already owned" | Owner decision (B, section 3) |
| 4 | About 80 history-style learner screens still show times in the browser zone; the converted and remaining screens are listed in A2 | Follow-up if wanted |
| 5 | Package granted by an administrator to an already-frozen candidate is paused by the periodic check (default every 15 minutes, an admin tunable), not instantly | Follow-up if wanted |
| 6 | No PDF campaign summary (CSV and Excel only); mistyped or expired code attempts are not stored, so the report cannot list failed attempts | Follow-up if wanted |
| 7 | Mobile push is PENDING a native rebuild (section 2) | Owner / release |
| 8 | A coupon limited to certain plans no longer discounts an unrelated add-on in the same basket (this closed the eligibility leak but changes old behaviour) | Informational |

## 6. Sign-off block

| Field | Value |
|---|---|
| Deployment date | Recorded by `pnpm run ax:record` from the production deploy run (see `VERIFICATION.md`) |
| Implementation owner | Engineering assistant (Claude) |
| Reviewer | Independent code read per workstream (not a build) |
| Final QA sign-off | Project owner, after the real-account, real-checkout runs above and evidence that existing entitlements, course access and payment settlement remain correct |

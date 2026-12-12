# One-time Free Practice Trial: 600 credits (owner specification, 8 Dec 2026)

Source: `OET_Free_Practice_600_Credits_Implementation_Specification.pdf` (owner, 8 Dec 2026). The trial replaces the weekly free
practice while it is on. The weekly campaign manager, its windows, ledger and history stay as they are.

## 1. What a candidate gets

- **One wallet per account, granted once.** It is never refilled, has no expiry and is never granted a second time.
  The allocation is `free_trial.allocation`, default 600.
- **Costs** (admin-editable): Full Listening test 100, Full Reading test 100, Writing assessment 200, Live Virtual Patient Speaking 200.
- **Grant conditions**
  - The trial is granted after a verified email, unless something below applies.
  - Prior free-practice use, including the weekly campaigns, gives **"Free Trial Already Redeemed"**.
  - Current or past paid access gives **no trial**. The account's paid access is unchanged.
  - An account with the same mailbox, or one linked by an administrator, gives **zero credits** (denied).
  - A **confirmed same device** (section 7) denies the second account automatically. There is no routine review queue.
  - A shared network address or a browser fingerprint alone is evidence only and never denies the trial.
- **Dashboard card** (`components/domain/dashboard/free-trial-welcome-card.tsx`): large balance, the cost per skill, **Start My Free Practice**.
- **Menu entry** "Free Practice" with the balance (`learner-dashboard-shell.tsx`).
- **Free Practice Centre** (`/free-practice`)
  - Shows the wallet, the costs and the curated catalogue for the learner's profession.
  - Shows a low-balance alert (`low_balance_threshold`, default 200), the New Year offer while it is live, and the Subscriptions & Packages link.
  - When the wallet is used up, the Centre stays open as a preview.
  - Free credits are always shown apart from paid credits.
- **Messages** (`FreeTrialMessages` on the server, `components/domain/FreeTrialNotice.tsx` on the client). Every start point shows them:
  - VPN or Proxy Detected (Check Connection Again)
  - Free Trial Already Redeemed
  - Your Free Trial Is Under Review (Contact Support; legacy)
  - Free Trial Already Used on This Device (Contact Support)
  - Free practice is not available on this account (disabled by an administrator)
  - Your free practice is being prepared (the profession has no usable catalogue item yet; nothing is granted)
  - Ready to Take Your OET Preparation Further? (with the New Year offer while live)
  - Verify your email (resend)
  - Use a permanent email address
  - Finish your current free activity first (resume)
  - Not enough free credits: the cost, the balance and what can still be started. It never says "exhausted" while usable credits remain.

## 2. How a start is paid (server)

- `FreePracticeService` is still the one gatekeeper. In one-time mode it delegates to `FreeTrialService`.
- Call sites pass the content id. A trial refusal travels as `TrialRefusal`, so every existing refusal path shows the trial's message.
- **Covered starts** (`FreeTrialMode.Covers`):
  - full Listening (exam or home);
  - full Reading exam;
  - Writing (computer or paper);
  - Speaking self-practice cards.
  - The Speaking exam, part practice and samples are not covered.
- A start is covered only for a catalogue item that is active, quality-approved, published and matches the profession (or "all").
- **Reserve before access.** A start runs in one transaction under the per-account advisory lock `free-trial:{userId}`. It does all of these together:
  - moves the cost from Balance to Reserved;
  - writes an immutable ledger row with its own id and a unique idempotency key;
  - records the reservation against the attempt key. A retry or a second device resumes the same reservation.
- **Settle once on delivery.** Listening and Reading settle when the attempt is submitted, or when its time is up. Writing and Speaking settle when the result is committed (`AiCreditReservationService.CommitAsync`).
- **Refund once on a verified failure:**
  - creation failed;
  - grading was released (`ReleaseAsync`).
- **Abandonment is not refunded.**
  - A Speaking session left by the learner settles.
  - A hold older than `settle_abandoned_hours` settles.
  - A hold past `retry_limit` settles.
  - `FreeTrialSweepWorker` settles finished holds every 5 minutes.
- **One active attempt per wallet.** A reserved hold that is not finished, until `active_minutes_*`, blocks a new trial start.
- **The database refuses a negative balance** (check constraint `CK_FreeTrialAccounts_NonNegative`). One wallet per account (unique UserId). The allocation ledger key is `allocation:{userId}`.
- **Paid credits are never read or written** by the trial. Free samples keep their own rules in one-time mode.

## 3. Protection and privacy

- **Verified email** (`ApplicationUserAccounts.EmailVerifiedAt`). Disposable domains are refused: about 80 are built in, plus the `disposable_domains_extra` tunable.
- **Identifiers:** the persistent device id (`X-OET-Device-Id`), a browser fingerprint and the network address.
  - The fingerprint is a SHA-256 of coarse browser traits, computed on the device.
  - The server stores only HMAC-SHA256 hashes, keyed from the token signing key. Raw addresses, device ids and fingerprints are never stored.
- **VPN, proxy or Tor** (`IIpIntelligenceService`) restricts the grant and trial starts only. Sign-in and paid access are unaffected.
- **Linked accounts:**
  - the same canonical mailbox (`+tag` stripped, Gmail dots removed);
  - administrator links;
  - a confirmed same device (section 7).
- **Rate limits:** the existing `PerUser` and `PerUserWrite` limits.
- **Retention:** protection events are deleted after `event_retention_days` (default 365). Account deletion erases every trial row, because the hard-delete purges every `UserId` column.

## 4. Admin

Admin > People & Billing > More > Marketing: Free practice (`/admin/marketing/free-practice`), a hub with two tabs.

- **One-time trial** (full control, section 7)
  - **Control.** Master switch, mode (off / weekly / one-time, never both), start and stop dates and the allocation, in one audited control.
    - Switching to one-time pauses the active weekly campaign. A weekly campaign cannot be activated or resumed unless the mode is weekly.
  - **Accounts by status.**
  - **Review queue.**
    - Search and filter by status, reason, name, email or id. Emails are masked.
    - CSV and Excel export.
    - The account detail shows the evidence (hashes only), linked accounts, ledger, attempts and history.
    - Actions:
      - approve: allocates at most once;
      - deny;
      - link and unlink;
      - correct the wallet: a restore never exceeds what was spent, a removal never goes below zero.
    - Every action needs a reason and is audited (actor, time, before and after). Paid access is never touched.
  - **Catalogue.** For each profession and skill:
    - search published content;
    - add it, or add and approve it;
    - approve or withdraw approval, switch on or off, order, remove.
    - The cap per skill is `catalog_max_*`, default 6, 6, 4 and 4.
  - **Settings.** Every `free_trial.*` tunable: allocation, costs, threshold, active minutes, settle hours, retry limit, protection switches, links, the offer text and dates, the public banner and retention. Each is range-checked and audited.
  - **Analytics.** Grants, use, credits by skill, blocked attempts, VPN events, upgrade clicks and paid conversions.
  - **Weekly reconciliation.** Counts of enrolled, used, unused, qualifying and paid accounts. Applying it pauses the active weekly campaign and writes a snapshot to the audit trail. No legacy row or paid credit changes.
- **Weekly campaigns.** The existing manager, unchanged.

## 5. Public offer

`GET /v1/public/free-trial/offer` (anonymous) returns whether the trial is live, the credits, the costs and the sign-up link.
- The ads landing page (`go.oetwithdrhesham.co.uk`) shows a banner while the trial is live and `free_trial.public_banner` is on.
- The Android, iOS, Windows and macOS apps load the live web app, so they show the same Centre, card, menu and messages.

## 6. Deviations and open owner items

- **No CAPTCHA (Turnstile).** It needs Cloudflare site and secret keys. The equivalents in place are the verified email code, the device id, the fingerprint, the network check and the rate limits.
- **Public website banner: not added.** The website's homepage is owner-frozen and its header and footer are owner-approved. The offer API is ready; the banner needs the owner's choice of pages and placement.
- **The trial starts OFF** (`free_trial.master_enabled = false`, which also stops the legacy weekly mode). The owner switches it on, or schedules it, on the admin tab. Before that, the owner:
  - assigns and approves catalogue items for each profession;
  - sets the New Year offer text and dates.
- Not tested - owner QA.

## 7. Full admin control (owner handover of 8 Dec 2026, built 9 Dec 2026)

Source: `OET_Free_Credits_Urgent_Engineering_Handoff_Revised.pdf`. It extends the trial above; nothing in sections 1 to 6 that it does not name has changed.

### 7.1 Control and states

- **Master switch** `free_trial.master_enabled`, default **OFF**. OFF blocks every new grant and every new free attempt on every surface and stops the legacy weekly renewal. Balances, history and attempts already started are kept; an attempt in flight finishes with no extra charge.
- **Mode** `free_trial.mode`: `off`, `weekly` (legacy) or `one_time`. Never both. `FreeTrialMode.Effective(now)` combines the master switch, the mode, the optional start and stop dates and the allocation (0 behaves like OFF).
- **One control**, `PUT /v1/admin/free-practice/trial/control` (Super Admin): sets all of the above together, with a reason. Switching the one-time trial ON needs launch readiness and the typed text `TURN ON FREE TRIAL`; resuming the weekly mode needs `RESUME WEEKLY`. It pauses an active weekly campaign (history, cohort and ledger are kept). The first activation is stamped in `free_trial.one_time_activated_at` (the default boundary between "existing" and "new" accounts).
- **Launch readiness** (`GET .../trial/readiness`): blockers are a bad allocation, no saved policy and a skill with no usable catalogue item; warnings are per-profession coverage below 6 / 6 / 4 / 4, verified email off, VPN off, device protection off. CAPTCHA is shown as a note (not built).
- **Allocation:** any positive multiple of 100. A change applies to **future grants only**. An existing wallet changes only by an explicit adjustment (7.4).
- The previously active Black Friday weekly campaign **stops** when this ships, because the master switch defaults OFF (the handover: "weekly mode stopped"). The owner re-enables it from the control with `RESUME WEEKLY`.

### 7.2 Eligibility policy (`FreeTrialPolicyVersions`, `FreeTrialPolicy.cs`)

Owner-selected and saved as numbered versions with the counts they gave; nothing is hard-coded.

- Live paid access and ended paid access: allow or exclude. Products counting as paid access: every product, or only a selection. Product **exceptions** (for example the Nursing Full plans) never count.
- Weekly users who spent credits, weekly enrolled who never used one, and users who only used an old public sample: allow or exclude each. A sample is not free-credit use and sample access itself is never changed. A weekly user who is allowed gets one new allocation; old and new balances are never combined.
- Registration date: any / from / before / between / last N days, read in a stated IANA time zone, with an inclusive or exclusive boundary.
- Existing vs new accounts (new = registered at or after the boundary), each switchable.
- Presets that only fill the form: **Strict** (no paid access, no previous free use), **Proposal** (selected packages excluded, Nursing Full exception, weekly users allowed; the four packages are not named in the repository, so none is pre-selected) and **Open**. The product picker shows names and codes. Preview counts first, then save.
- **Individual overrides by email** (`FreeTrialOverrides`): allow or deny, bulk paste with a preview of matched, unknown, conflicting and invalid addresses. **Deny wins.** An allow never bypasses the protections or the one-grant rule. Removing an override returns the account to the policy.
- A policy edit re-judges excluded accounts that have no wallet on their next start (`free_trial.reevaluate_minutes`); a wallet that exists is never taken away.

### 7.3 Evaluation order (rechecked on every start)

1. Master switch, mode, dates and allocation.
2. Verified email, disposable-mail block, VPN / proxy / Tor, same mailbox, linked accounts and a confirmed same device.
3. An explicit denial (override).
4. The policy and the allowance rules.
5. The one-time grant check (one wallet per account, ledger key `allocation:{userId}`).

### 7.4 Credits, bulk and individual actions

- **One account** (Accounts > open any learner by email or id): enable (allow, optionally grant now), disable (deny), clear an override, grant now, approve / deny, link / unlink, clear a false device match, and adjust the wallet in steps of 100 (positive adds, negative removes spendable credits, never below 0, never an empty allocation, never a second welcome grant). Reason, eligibility, balance, usage and linked devices are shown; device identifiers never are.
- **Bulk audience** (`POST .../trial/bulk/preview` then `.../bulk/apply`): current paid access and previous paid access are separate filters, with package groups, registration dates and the wallet state. Actions: grant, allow then grant, deny, clear overrides, adjust wallets. The apply refuses if the audience changed since the preview (`expectedMatched`) and is capped by `free_trial.bulk_max_accounts` (default 2000). One summary audit event.
- **Audit and export** (`GET .../trial/audit`, CSV): who, what, when, before / after, counts and reason for the control, policy, overrides, grants, adjustments, bulk runs and every trial tunable. The accounts export follows the filters and adds the grant source and override. Writes are Super Admin only; reads need billing read.

### 7.5 Same-device protection

- A **confirmed device** is the server-issued cookie `oet_ftd` (HttpOnly, two years) or the app's `X-OET-Device-Id`. It is stored only as an HMAC hash in `FreeTrialDeviceLinks`, written at the claim and at every spend, under sorted advisory locks, and deleted after `free_trial.device_link_retention_days`.
- A second account on a confirmed device is denied automatically (claim) or refused at the start (grant already given); the original keeps its wallet. A shared IP or a fingerprint alone is evidence only.
- Support corrects a demonstrated false match with Approve (denied at claim) or Clear device match (granted wallet): `DeviceCleared`, audited.
- Limits: clearing cookies, a private window, another browser or another device is not recognised; family members sharing one browser are. The false-positive rate cannot be measured directly: the report gives the corrections made by support, a **lower bound**.
- VPN / proxy / Tor is a hard gate at the claim and at every free attempt, with no AI call and no deduction on a blocked start. Check Connection Again re-runs it.

### 7.6 Learner surfaces

Unchanged in layout. New refusal states: `free_trial_no_content` ("Your free practice is being prepared"; nothing is granted until the profession has a usable item), `free_trial_disabled` and `free_trial_shared_device` (both with Contact Support).

### 7.7 The 15 mandatory acceptance tests

The handover's table groups them as 01-03 State and audience, 04-06 Admin controls, 07-09 Abuse, 10-12 Wallet and content, 13-15 Release evidence. What is built, and what only a person on production can show:

| Group | Pass condition | Built | Evidence still owed (owner / Faisal / QA) |
| --- | --- | --- | --- |
| 01-03 | Both modes initially off; legacy retained; new / old, paid / expired, selected package exceptions, prior used / unused, sample-only follow the owner-selected rules | Master switch OFF by default; policy with every dimension; preview counts; self-check ST-01..ST-08 | Production states and eligibility counts by reason (Faisal), after the owner saves a policy |
| 04-06 | Change allocation (600 to 800 and back), date cutoff, bulk switches, individual email access; preview, audit, rollback, existing-wallet adjustment without changing paid balances | Control, allocation, dates, policy versions (history), bulk preview / apply, overrides, audited adjustments, self-check CR-01, CR-02, LV-01..LV-03 | A run on production with test accounts (QA) |
| 07-09 | Same-device second account denied, original retained; VPN blocked then recheck works; shared IP alone is not a duplicate | Device links + cookie, automatic denial, support correction, VPN gate, evidence-only IP | Two real browsers / devices and a real VPN (QA): this cannot be shown by a pure check |
| 10-12 | 600 mixed-skill spend = 0; 6/6/4/4 curated choices; concurrent / retried starts, refunds, premium endpoint restrictions | Wallet engine (shipped 8 Dec), readiness coverage check, self-check LV-01..LV-05 | Catalogue approval (owner) then a real spend run; concurrency and direct-endpoint tests (QA) |
| 13-15 | Admin and candidate screenshots, cross-platform, mode / legacy reconciliation, role protection; no duplicate grant, no unexpected AI cost, no paid regression | Reconciliation panel, Super Admin-only writes, self-check LV-06 | Screenshots, web and app checks (QA); owner approval before activation or paid AI tests |

### 7.8 Owner decisions and open items

- Choose and save the launch policy (Strict or Proposal) and name the four packages for Proposal. The packages are not in the repository.
- Approve catalogue items (the catalogue was reported empty; readiness blocks the start until each skill has a usable item).
- CAPTCHA / Turnstile: not built. Confirm provider, privacy, retention and cost first. Until then the verified email, disposable-mail block, rate limits, VPN gate and device protection apply.
- Approve the activation and any paid AI test. Nothing here was switched on.
- Disclose the `oet_ftd` device cookie in the privacy notice (it is strictly a fraud-prevention cookie).
- Not tested - owner QA. Run the **Self-check** on the trial tab before activation.

## 8. Final implementation and launch (owner brief of 9 Dec 2026, built 9 Dec 2026)

Brief: "One-Time Free Trial: Final implementation and immediate launch instructions". Nothing here switches the trial on: only the owner does, from the control card (typed text "TURN ON FREE TRIAL").

### 8.1 Super Admin control matrix (all Admin > Marketing > Free practice > One-time trial, all `free_trial.*` tunables, audited, applied within 20 s)

| Control | Tunable(s) | Default |
| --- | --- | --- |
| New grants on/off (separate from redemption) | `grants_enabled` | on |
| Redemption on/off (all four skills) | `redemption_enabled` | on |
| One skill on/off | `skill_enabled_listening|reading|writing|speaking` | on |
| Attempt maxima per learner / per skill (0 = only the wallet balance limits) | `max_attempts_per_user`, `max_attempts_{skill}` | 0 |
| Wallet validity in days from grant (0 = none) and a per-wallet expiry set or cleared on the account page | `validity_days`, `POST .../accounts/{id}/expiry` | none |
| Usage limits (daily / monthly): wallets granted, free starts, per skill | `usage_limits_daily_enabled`, `usage_limits_monthly_enabled`, `limit_claims_*`, `limit_starts_*`, `limit_{skill}_*` | OFF, 0 |
| Spend caps in USD (daily / monthly, overall and per skill), alert levels, time zone | `cap_daily_enabled`, `cap_monthly_enabled`, `cap_*_usd`, `cap_alert_percents`, `cap_timezone` | OFF, 0, `50,75,90,100`, Africa/Cairo |
| Per-attempt cost estimates (USD) and the reconcile delay | `est_cost_listening|reading|writing|speaking_usd`, `cost_reconcile_minutes` | 0.01 / 0.01 / 0.69 / 0.42, 30 min |

Allocation, costs, low-balance threshold, catalogue size, eligibility policy, overrides, bulk actions, wallet adjustment, catalogue approval and ordering, security settings were already built (section 7).

### 8.2 Cap behaviour (hard rules)

- A limit or cap only **defers a free start**: HTTP 402 `free_trial_deferred`, "Free practice will reopen soon", with the reset time on the learner's own clock and "Your free credits are unchanged". It never deducts credits, never touches a paid user, and ends at the next reset (Cairo midnight; the first of the month Cairo time). It never permanently denies an eligible learner. A refused new claim is not stored, so the learner can claim after the reset.
- The decision is server-side and atomic: inside the reservation transaction, under the per-account advisory lock then the global `free-trial-budget` advisory lock (always in that order), counted spend + the attempt's estimate is compared with the cap (the exact amount is allowed), and the reservation that consumes the budget commits in the same transaction. Two simultaneous starts cannot both pass a cap.
- Counted cost = the estimate at reservation, then the larger of the estimate and the provider usage recorded for the attempt (`AiUsageRecords` of that learner, feature family `writing` / `speaking`, from the attempt's start to the reconcile delay after it settled, never past the learner's next attempt). Listening and Reading stay at their estimate. Refunded attempts are not counted. Live voice billed outside the usage ledger is covered by the estimate. Reconciliation runs in the sweep.
- Alerts (`cap_alert` events, once per cap, period and level) are recorded for the dashboard and never block anything. Default OFF = no cap, no limit, nothing changes for learners.
- Not a token quota: this is a USD budget on the trial's own reservations (`FreeTrialReservations`), ordered by the owner's 9 Dec 2026 brief and OFF by default. It never touches `AiQuotaCounter`, a token cap or a learner's paid credits, and it never blocks a paid learner ("No AI token quotas" stays in force).

### 8.3 Dashboard (Admin > One-time trial > Cost and spend caps; `GET /v1/admin/free-practice/trial/costs`)

Daily and monthly counted cost with percent of cap, attempts, wallets granted, per-skill estimated / actual / counted, outstanding reservations, last-30-day attempts, refunds and refund rate, grants by source, and the last 50 alerts. Upgrade clicks and paid conversion are in Analytics.

### 8.4 Honest readiness

The readiness "VPN" check reads the IP intelligence setting: with the switch on but **no key** it reports a warning that no VPN, proxy or Tor check is happening, and the protection must not be described as active. A new "switches" check and a "limits" check show what is paused and which limits or caps are on. CAPTCHA / Turnstile is still not built (needs the owner's provider, privacy, retention and cost decision).

### 8.5 Self-check additions

LM-01 (Cairo day and month boundaries), LM-02 (limit and cap decision: OFF checks nothing, usage limits and caps act independently, spend plus estimate, exact amount allowed, per skill), LV-07 (every counted attempt carries at least its estimate), LV-08 (finished Writing and Speaking attempts are reconciled within hours), INFO-03 (switch, limit and cap state).

### 8.6 What is not done by this change

Production configuration (Strict policy version, catalogue approval, IP key, CAPTCHA, website banner), the production wallet / concurrency / cap tests and the platform tests (web, Android, iOS, Windows, macOS) are owner or harness steps listed in the handover, not part of the code. Not tested - owner QA.

## 9. Security integration and launch brief (owner, 10 Dec 2026)

Brief: `OET_600_Free_Credits_Security_and_Immediate_Launch.pdf` (supersedes the 6/6/4/4 catalogue targets and the owner-only activation wording for this launch).

- **ProxyCheck.io v3** (`Security/ProxycheckIpIntelligence.cs`) is a provider of the existing `IIpIntelligenceService` (`RoutingIpIntelligenceService` picks off / ipinfo / proxycheck per call). The API key is an encrypted runtime setting (Admin > Settings > Security; `SecurityProxycheckApiKeyEncrypted`), never in the web bundle, Git or a log (the named HTTP client has every logger removed because the provider takes the key in the query string). Only a public parsed IP (the trusted forwarded-header address) is sent. A VPN, proxy or Tor detection at or above `free_trial.vpn_min_confidence` (default 50; Tor always counts) blocks a free claim or start; hosting, scraper, risk and "anonymous" alone are review signals only. Results are cached per IP (`security.ip_intelligence_cache_minutes`).
- **Fail closed (`free_trial.vpn_fail_closed`, default on):** no key, time-out, denied key, quota used up or an unreadable answer defers the free claim or start ("We could not check your connection yet"), credits untouched and retry allowed. Sign-in risk keeps its fail-open lookup.
- **Cloudflare Turnstile**: site key (public) and secret key (encrypted) are runtime settings. `TurnstileVerifier` posts to siteverify and checks success, the hostname against `security.turnstile_allowed_hostnames`, and the action (`register`, `sign-in`, `trial-claim`); Cloudflare itself refuses a replayed token. Enforced at the endpoint: `POST /v1/auth/register`, `POST /v1/auth/sign-in` (fails open only when Cloudflare itself cannot be reached) and a NEW `POST /v1/free-trial/claim` (a returning, already-granted learner is never challenged; no grant when the check cannot be made). The token travels in the `X-Turnstile-Token` header; the page runs the widget (invisible unless Cloudflare needs interaction) right before the request (`lib/turnstile.ts`). Public config: `GET /v1/auth/turnstile-config` (site key only). Switches: `security.turnstile_enforced` and one per surface. Nothing is enforced until both keys are saved.
- **Readiness**: with the VPN restriction on and no key, or Turnstile not configured and enforced, the control blocks the switch-on.
- **Catalogue** defaults are 3 / 3 / 3 / 3 (`free_trial.catalog_max_*`).
- Not covered by this repo: the marketing website's contact form and the ads page guest checkout are separate flows; they were not given Turnstile in this change.

## 10. Final launch confirmation (owner, 10 Dec 2026) - built, tested and activated

Brief: `OET_600_Free_Credits_Final_Launch_Confirmation_10_Dec_2026.pdf` (supplements section 9). Evidence is production runs of the manual-dispatch workflow `report-30nov-qa` (phases `free-trial-inspect|security|window|accept|activate|pause`, `scripts/qa/free-trial-launch.mjs` + `free-trial-acceptance.mjs`); never CI, never a schedule.

**Code changes made for the brief**
- Sign-in Turnstile now defaults OFF (`security.turnstile_sign_in`, still editable): ordinary password sign-in is never challenged by default. Sign-up, the trial claim and the ads guest code request (`security.turnstile_ads_guest`, default on; payment and verify routes untouched) are enforced server-side.
- A wallet is created ONLY by the verified claim (`FreeTrialSignals.ClaimVerified`). The catalogue read and the start paths no longer create a wallet as a side effect, so the claim's Turnstile cannot be bypassed.
- ProxyCheck: a quota or rejected-key answer is remembered 60 seconds (no calls wasted); admin-only `POST /v1/admin/free-practice/trial/ip-check` (masked address, optional `invalid_key` / `timeout` drill that never touches the saved key, cache or outage memory).
- The sweep refunds once a submitted Writing letter the platform never delivered (not graded, no learner-side failure code) instead of settling it as abandonment. A letter that is merely retried keeps its single hold (WAI-01) and settles once when graded.

**Production results (all on disposable synthetic learners, purged; QA estimated at about USD 2-3 of the USD 5 ceiling)**
- Security (run 48643858831): Turnstile missing/forged tokens refused on register, ads guest code and claim; sign-in unchallenged (200); ProxyCheck clean / Tor / proxy / timeout drills pass; an invalid key is answered on the provider's keyless allowance (never a lock-out). Not forced live: token replay and quota exhaustion (code-reviewed). Contact-form Turnstile is a website-repo task (needs the secret on that server).
- Acceptance matrix (run 48653529759, deployed bc3f95156): 29/29 PASS: exactly one grant under six parallel grants, all four skill debits (100/100/200/200), three-way parallel starts debit once, insufficient balance refused with no debit, no negative balance, paid-wallet isolation, admin allow/deny override, pause/resume (global and per skill), disposable e-mail refused, a graded letter settles once, legacy weekly history unchanged.
- Note for harnesses: since ProxyCheck is live, the GitHub runner address scores as a high-risk network and every first learner sign-in gets an e-mail step-up; the harness exempts only its own disposable account through the audited per-user device exemption and withdraws it before purge.

**Activation (run 48656718120)**: audited control, grants and redemption on, weekly renewals paused (964 enrolled, 243 used, 195 open windows untouched, nothing deleted). Strict policy v1. Audience: 1,222 learners, 705 eligible (704 existing, 1 new; 105 with unverified e-mail), 517 excluded (paid_active 325, weekly_used 243, paid_past 164). No wallet exists until the learner's own verified claim.

**Open**: Veterinary Writing has 0 items (not substituted); Writing is also short for academic-english and other-allied-health, Speaking for academic-english and other-allied-health; website banner and contact-form Turnstile (separate repo); Android, iOS and desktop checks are owner manual QA. Emergency stop: phase `free-trial-pause` (master off; balances, history and paid access untouched).

## 11 Dec 2026 P0 hotfix: status first, explicit claim, Turnstile CSP

Incident: a paid learner opening the Free Practice Centre saw "Could not load your free practice right now." Root causes (source-confirmed):

1. The page called `POST /v1/free-trial/claim` (which needs a Turnstile token) before reading any status, so even a paid or excluded learner was sent through the security check.
2. The Cloudflare origin `https://challenges.cloudflare.com` was missing from `connect-src` in `proxy.ts`, and missing from script/connect/frame in the **meta** CSP of `app/layout.tsx` (the browser enforces the intersection of header and meta), so the widget could never load.
3. `GET /v1/free-trial/catalog` ran the claim engine (`claim: true`), and the dashboard card auto-claimed silently.

Fix: `GET /v1/free-trial` is a pure read that judges eligibility in memory (`PreviewVerdictAsync`, same `DecideAsync` as a claim; writes nothing, grants nothing) and returns `unclaimed` only for an eligible learner, otherwise `not_offered` (with `reason`: `paid_active` | `paid_past` | `other`), `redeemed`, `denied`, `disabled`, `shared_device`. The catalogue never claims. The Centre shows the state first, renders "Start My Free Practice" only for an eligible unclaimed learner and runs Turnstile only on that click (one claim in flight, server idempotent). A failed catalogue keeps the loaded status on screen; a failed security check shows a specific retry message and records redacted diagnostics (`free_trial_claim_failed`: route, code, status; never a token). The dashboard no longer claims by itself. Unchanged: 600-credit one-time policy, costs, paid access, history, Super Admin controls, Turnstile enforcement on the claim.

## 11 Dec 2026 consolidated hand-off (sections 01, 02, 03, 04) - built, awaiting live proof

**01 Claim security check.** `lib/turnstile.ts` no longer rejects on the first widget error and removes the widget (that discarded Cloudflare's automatic retry; `600010` is a retryable generic challenge failure). The check now retries by itself (`retry: auto`, 3 s apart), counts errors, shows a visible labelled panel with a Cancel button after the second error, fails at once only for errors a retry cannot fix (bad site key, hostname not allowed, wrong clock, unsupported browser), has one 120 s deadline and a 15 s script-load deadline, and never caches a failed configuration read. `claimFreeTrial` forces the check after a server `turnstile_required|expired|failed` even if the configuration could not be read. The error carries a SAFE Cloudflare code (letters, digits, dashes only; never a token or key), sent to analytics as `free_trial_claim_failed` (`source` widget / server / network). The server records one redacted `claim_check_{code}` event with the provider's own error codes (`TurnstileVerifier.ProviderCodes`, `RecordClaimCheckFailureAsync`) and logs the hostname of a rejected token. **Is the 503 real?** The register / sign-in `503 turnstile_unavailable` is made by the browser (`lib/auth-client.ts`) when the widget cannot finish; the claim path never invents one; only a server `provider_unavailable` is a real 503. CAPTCHA is not disabled, no token is faked, no exemption is added; the status-first read and explicit claim are unchanged.

**02 Visible exams.** An eligible unclaimed learner sees the curated titles before the claim (marked "available after you claim your free credits"), then the real balance and the four sections with Start / Resume after it. Each skill module page links to its section (`FreePracticeModuleLink`, only for `unclaimed` / `granted`). Nothing unlocks paid papers, hidden Sample 1 or Part-only routes: the list is the admin catalogue only.

**04 Paid dashboard.** For a learner with at least one active paid product the order is: My Active Courses & Packages, a compact honest Free Practice status (`FreePracticeCompactStatus`: no acquisition banner, no purchase button), then the existing focus and recommended sections. Free learners keep the prominent offer. No price, entitlement, recommendation or eligibility rule changed.

**03 Evidence tools (read-only, manual dispatch of `report-30nov-qa`, stored admin login).** Phase `free-trial-matrix` provisions one disposable learner per OET profession (12), reads status and catalogue as the page does (no claim, no wallet, no spend), compares with the admin catalogue and purges them; Veterinary Writing is expected to FAIL (0 items) until the owner's tasks exist. Phase `free-trial-evidence` prints control state, wallets granted, unique users, attempts and credits by skill, counted spend, the redacted failed-claim reasons and API readiness. Not machine-provable here and therefore NOT VERIFIED until a person does it: a genuinely new account through real registration, e-mail verification and real Turnstile (no exemption, no admin grant), mobile / desktop / WebView runs, HAR and Cloudflare analytics.

## Closeout 11 Dec 2026: claim-only grants and the Turnstile failure

Evidence register with every run id: `docs/reports/2026-12-12-closeout-evidence-register.md`. Summary: the 503 on the claim was a real server `provider_unavailable` (Cloudflare answered `invalid-input-secret` to the live path 21 times, last 11 Dec 19:04 UTC); the saved secret is accepted now and is trimmed before use; a new wallet is created only by the learner's own claim or an audited admin action whatever the Turnstile switches say; `security.turnstile_trial_claim` was switched OFF on 11 Dec 21:03 UTC after the gated test (reverse: phase `free-trial-claim-on`); sign-in, sign-up and ads-guest challenges are as before. Readiness now judges the 12 OET professions by distinct content (Veterinary Writing is the one gap). New alert tunables: `free_trial.alert_grants_per_hour`, `free_trial.alert_denials_per_hour`.

## Resume and abandon an unfinished attempt (owner bug report 12 Dec 2026)

- A plain Reading or Listening paper link reopens the learner's unfinished attempt on that paper; reopening starts nothing and charges nothing. Timers are server-authoritative and keep running while the learner is away.
- The attempt page has Submit and Abandon. Abandon closes the attempt unmarked (`POST /v1/reading-papers|listening-papers/attempts/{id}/abandon`; refused for a held attempt and for a mock section).
- **Owner decision (12 Dec 2026):** abandoned and expired holds count as **used**, never refunded. The hold is settled as soon as the wallet is next read, so another activity can start at once.
- An abandoned attempt does not count toward a per-paper attempt cap, if an administrator sets one (default: no cap).
- **Speaking:** a resume link opens the held session (`/speaking/sessions/{id}`), which forwards to the screen for its stage. Starting a practice card that already has an unfinished session (younger than `speaking.credit_abandon_hours`, so its credit hold is still in place) reopens that session: nothing is created or charged again. The preparation and role-play screens have **Abandon attempt**. A role-play that ended but was never handed in no longer blocks another activity; abandoning it, or leaving it to the sweep, counts it as used.
- **Writing:** the draft and clock are saved as before; the session page now has **Abandon** (`POST /v1/writing/scenarios/{id}/abandon`; refused once the letter is submitted). It deletes the draft and settles the hold; the start reference does not move, so the same task reopens without a new charge. A paper resume link opens the open paper attempt. A blank submission settles its hold.
- **Free Practice Centre:** every item with a held attempt shows Resume, also after the attempt window ended.
- Writing and Speaking holds that are never submitted or abandoned stop blocking when the window ends and are settled after `free_trial.settle_abandoned_hours`.

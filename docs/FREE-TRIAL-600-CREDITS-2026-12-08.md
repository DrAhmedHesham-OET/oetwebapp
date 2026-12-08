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
  - Suspicious signals send the account to **admin review**:
    - several new accounts from one network (`free_trial.ip_registrations_before_review`, default 2, within `ip_window_days`);
    - a device already used by another account;
    - a browser fingerprint already used by another account.
  - A shared network or device alone never denies the trial.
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
  - Your Free Trial Is Under Review (Contact Support)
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
  - device and refresh-token device ids shared with another trial or weekly user.
- **Rate limits:** the existing `PerUser` and `PerUserWrite` limits.
- **Retention:** protection events are deleted after `event_retention_days` (default 365). Account deletion erases every trial row, because the hard-delete purges every `UserId` column.

## 4. Admin

Admin > People & Billing > More > Marketing: Free practice (`/admin/marketing/free-practice`), a hub with two tabs.

- **One-time trial (600 credits)**
  - **Mode switch.** Weekly or one-time, never both, with an optional start time.
    - Switching to one-time pauses the active weekly campaign. A weekly campaign cannot be activated or resumed while one-time mode is set.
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
- **The trial starts OFF** (`free_trial.mode = weekly`). The owner switches it on, or schedules it, on the admin tab. Before that, the owner:
  - assigns and approves catalogue items for each profession;
  - sets the New Year offer text and dates.
- Not tested - owner QA.

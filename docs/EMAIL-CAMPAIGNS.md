# Email Campaigns (owner handover V4.0, 8 Nov 2026)

One reusable admin tool for every future campaign: **Write. Upload. Preview. Select. Send.** It is **not** a Black Friday module.
Black Friday values in the brief are illustrations; nothing seasonal, no percentage, no coupon and no destination is hard-coded.

- Admin screen: **Admin > Marketing > Email campaigns** (`app/admin/marketing/email-campaigns`).
- Settings: **Admin > Settings > All backend tunables > "Email campaigns"** (every number, switch and address below).
- Code: `backend/src/OetLearner.Api/Services/EmailCampaigns/**`, `Endpoints/EmailCampaignEndpoints.cs`, `Domain/EmailCampaignEntities.cs`,
  migration `20270309090000_EmailCampaigns` (three new tables, nothing else touched), `lib/api/admin-email-campaigns.ts`,
  `components/domain/admin/email-campaigns/**`, checkout prefill `lib/api/campaign-coupon.ts`.
- Replaces nothing: the older Admin > Notifications > Campaigns screen never delivered anything and now says so and points here.

## How a campaign goes out

1. **Write** name, subject, preview text, optional headline, message (small safe markup: blank line = paragraph, `## heading`,
   `- bullet`, `**bold**`, `*italic*`, `[label](https://...)`; raw HTML is never accepted), optional poster (JPG/PNG/WEBP, alt text),
   optional **existing** discount code, one button (label and destination chosen independently), audience.
2. **Preview** (mobile/desktop, shows which optional parts are present) and **Send test** to any one address. A test of the *current*
   content version is required before a real send; any content edit invalidates it.
3. **Review Send**: choose Next 100 / 200 / 300 / custom / All remaining, or an explicit **Send again** (one earlier round, everyone
   previously sent, or the failed ones). The review shows the exact people count, eligible, previously targeted, masked sample,
   sender identity, provider allowance and the cost statement. The owner ticks "I saw the received test", "no extra cost applies" and,
   for a repeat, "these people already received this".
4. The sender (`EmailCampaignSendWorker`) sends queued people at the configured speed. Pause, resume, cancel and schedule work per round.

## Guarantees (and where they live)

| Requirement | Mechanism |
| --- | --- |
| Next batch never overlaps | "Next" excludes every address with a non-`cancelled` ledger line in the campaign (`EmailCampaignAudience.SelectNextAsync`); order is stable (account created, id) |
| Resend only on purpose | Separate mode, separate confirmation, scope round / all / failed; suppressed people are excluded from every resend |
| No duplicate on double click, reload, retry, crash | Round approval is one transaction holding a row lock on the campaign + client `requestKey` (unique per campaign) + one active round per campaign; each person has one unique ledger line per round (`RoundId + NormalizedEmail`, unique `IdempotencyKey`); a line is *claimed* by one conditional update (queued -> sending) before it is sent |
| Crash mid-send | A line stuck in `sending` becomes `failed - interrupted_unconfirmed` after `emailcampaign.stale_sending_minutes` and is **never** re-sent automatically (the mail server may have accepted it) |
| Safe retries | Only a 4xx answer from the mail server or a connection that never opened is retried (backoff, up to `emailcampaign.max_attempts`); every other failure is final |
| Opt-outs and bounces | Eligibility reuses the notification rules (`NotificationSuppressions` marketing / non-auth / global, `NotificationPreferences`, revoked consent) and is **re-checked for every message immediately before it is sent**. The unsubscribe link writes a marketing-scoped suppression and clears the marketing box. Brevo bounce / block / spam events create suppressions through the existing webhook |
| OTP, verification, reset untouched | Marketing uses its own worker and the `Marketing` mail lane (`updates@`). A marketing suppression never blocks auth or service mail (`EmailLanes`). The only shared-code changes: `EmailMessage` gained optional `Headers` / `ReplyTo`, and the Brevo webhook routes events that carry a campaign line id to the campaign ledger instead of the OTP / notification rows |
| Sent vs delivered | `sent` = the provider accepted it. `delivered` appears only from the provider's delivery event (correlated by the `X-Mailin-custom` header = ledger line id, then by message id); a click never turns `sent` into `delivered`. A test email carries its own correlation id so its events are never credited to a sign-in code or a notification. A late "delivered" event also corrects a line the sender had to mark `failed - unconfirmed` |
| Coupon is optional and end-to-end | No coupon: the section does not render and no discount wording exists. With a coupon: validated live (status, window, usage) when the round is approved or scheduled, again when a scheduled round starts and on resume (a round whose code has gone bad pauses itself); the button goes through an opaque tracked link that sets a cookie (opaque token, no email in any URL); checkout asks `GET /v1/billing/campaign-coupon`, prefills the coupon box and the **existing server quote** prices it, applies it only to eligible lines and explains refusals |
| Links | Subscription & Packages = the verified route `/subscriptions`; app page = the companion's verified route registry; custom address = https, public host, no credentials, optional approved-host list, live check through an SSRF-safe probe. Own-site links carry `utm_source=email&utm_medium=campaign&utm_campaign=<slug>` for Marketing Analytics |
| Cost protection | Sending is blocked unless the batch fits the provider allowance the owner entered (`capacity_remaining` as of `capacity_as_of`, minus campaign emails sent since, minus the reserve kept for sign-in codes). After the renewal date the figure is stale and sending is blocked until it is updated. The sender re-checks every pass and **pauses the round by itself** if the allowance is used up |
| Admin-only and audited | Everything under `/v1/admin/email-campaigns`; sending/pausing/cancelling needs the system-admin permission; every action writes an `AuditEvent` |

## Settings (all editable in Admin, all with plain hints)

`emailcampaign.sending_enabled` (**OFF by default**), `sends_per_minute`, `worker_interval_seconds`, `max_attempts`, `stale_sending_minutes`,
`max_round_size`, `default_audience`, `reply_to`, `support_email`, `brand_name`, `footer_credit` (optional ProHealth Digital LLC line),
`provider_label`, `capacity_remaining`, `capacity_as_of`, `capacity_renews_on`, `capacity_reserve`, `cookie_domain`, `cookie_days`,
`allowed_external_hosts`, `image_max_kb`, `test_max_per_day`. Defaults carry the figures in the brief's Brevo screenshot (4,386 left on 8 Nov 2026,
renews 23 Nov 2026, Starter plan). **Update them from the provider dashboard before each send.**

## Decisions made on the owner's behalf (change any in Settings or tell Claude)

1. **Provider:** the existing Brevo SMTP relay on the Marketing lane, because it is the only route already running at no new fee.
   Resend (or any other) was **not** built: it is only worth building if the received test shows an unwanted Brevo badge, and it
   would need a verified free plan first. The sender is behind `IEmailSender`, so adding one later is a small, isolated change.
2. **Audience default:** *every registered, verified account that has not unsubscribed or been suppressed* (Google and Apple sign-ins
   included), as the brief says. The alternative (*only people who ticked the marketing box*) is one click per campaign or one setting.
   Which one is lawful for your audience is **your** decision; the review always shows both counts.
3. **Real sends are switched off** until the owner turns on `emailcampaign.sending_enabled`, matching the brief's approval gate
   ("do not send a real campaign until Dr Hesham has seen the actual received email, the recipient logic, the coupon flow and confirmed there
   will be no unauthorised cost"). Test emails always work.
4. **Who may send:** editing needs the `notifications` admin permission; approving, pausing, resuming and cancelling a round needs
   `system_admin`.
5. Only learners are in the default audience (the segment can name other roles).

## Go-live checklist (manual, owner)

1. Open the page > Readiness > **Check domain email security** (SPF / DKIM / DMARC for the sender domain).
2. Create a campaign, **Send test** to your Gmail, then to Outlook, open both on a phone: check the sender name, that every button
   works, that the poster shows and that **no Brevo (or other provider) logo or footer** was added. If a badge appears, stop: do not send; tell Claude.
3. Click the test's button after signing in: the coupon box on the checkout review page should already contain the code (for a coupon campaign).
4. Update the allowance settings from the Brevo dashboard, then turn on **Allow real campaign sends**.
5. Send a small first round (for example Next 100), watch History, then continue.

## Known limits

- SMTP cannot give provider-side idempotency; protection is database-level (above). A crash between the provider accepting a message and
  our recording it leaves one line `failed - unconfirmed`, never a silent duplicate.
- "Delivered" depends on Brevo echoing the correlation header or message id on its webhook; until a real campaign proves it, expect
  mostly `sent` and `clicked`.
- Click counts include mail-scanner prefetches. Opens are not tracked (privacy; unreliable).
- The send speed is a soft limit read from the ledger (every server that runs the sender shares it), so two servers acting in the same second can briefly exceed it by one pass. The allowance gate re-checks on every pass and pauses the round.
- Test emails are limited per admin per day (`emailcampaign.test_max_per_day`) and use the same provider allowance as real sends.
- Not compiled or tested before release (repo rule: no automated QA, owner QA only).

## Acceptance checklist of the brief

| # | Requirement | Status |
| --- | --- | --- |
| 1 | Generic announcement with no coupon | Built |
| 2 | Promotion with a selected existing coupon | Built |
| 3 | Upload / edit / remove poster, save and duplicate | Built |
| 4 | Change button text and destination independently | Built |
| 5 | Responsive received email, original brand, working links, **no vendor badge** | Template built; **owner must confirm the received test** |
| 6 | Support and unsubscribe work, opt-outs stop future sends | Built (List-Unsubscribe, one-click POST, confirm page) |
| 7 | Audience includes Google / Apple sign-ins | Built (all verified accounts) |
| 8 | 800 eligible: Next 100, 200, All remaining with zero overlap | Built; owner QA |
| 9 | Send again to a prior batch only after explicit approval | Built |
| 10 | Retries / double clicks / reloads / crashes never duplicate | Built (see guarantees) |
| 11 | Pause, resume, scheduling, history keep consistent counts | Built |
| 12 | Blocked / unsubscribed / bounced suppressed | Built (re-checked per message) |
| 13 | Multi-package CTA opens the actual Subscription & Packages page | Built (`/subscriptions`) |
| 14 | Coupon auto-applies only where eligible | Built (existing server quote) |
| 15 | Coupon survives login and site / app handoff | Built (server cookie on the parent domain) |
| 16 | Expired, excluded, future, exhausted codes show correct results | Pre-send validation + checkout's existing refusal messages |
| 17 | Unrelated announcement routes correctly, no discount UI | Built |
| 18 | New monthly provider fees zero or approved | Gate built (allowance + reserve); the provider bill itself is outside the code |
| 19 | Sent test has no unexpected provider branding | **Manual** |
| 20 | Brevo OTP / password-reset regression before and after | **Manual** (OTP code path unchanged) |
| 21 | Gmail, Outlook, mobile preview tests | **Manual** |
| 22 | Cost, capacity and audience shown before Send | Built (Review Send) |

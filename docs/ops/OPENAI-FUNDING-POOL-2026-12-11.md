# OpenAI funding priority for live voice (addendum 11 Dec 2026)

**State: built, OFF by default.** Nothing changes until an admin adds accounts and switches the setting on.

## What it does

Live voice (Speaking, `gpt-live-1.1`) uses ONE OpenAI key today (`LIVEVOICE__OPENAIAPIKEY`). The pool lets several authorised OpenAI accounts fund new live sessions in a fixed order, with the configured key as the last resort:

1. Accounts under **Admin > AI Providers > "OpenAI funding sources (live voice key pool)" > Accounts**, lowest **Priority** number first (for example 1 = Support promotional credit, 2 = Dr Hager promotional credit).
2. The configured key (the paid 222 account) last. It is never removed; with the pool off, or every pool account refused, it serves exactly as before.
3. Gemini stays the live-voice failover when OpenAI cannot start a session at all (unchanged).

Switch: **Admin > Settings > All backend tunables > `speaking.openai_funding_pool_enabled`** (default off). Park time of an exhausted account: `speaking.openai_funding_park_hours` (default 6, 1 to 720).

## Rules

- An account is skipped only when OpenAI answers that its **credit or billing is exhausted** (it is parked for the park time, then tried first again, so promotional credit is used again after a genuine renewal; **Reset** on the account brings it back at once) or that its **key is refused** (the account is switched off until an admin switches it back on).
- A refused creation mints no session, so nothing is billed for it. A timeout, 5xx or bad request is **never** retried on another account (it could mint a second session) and takes the usual path (breaker, Gemini failover).
- A quota or key refusal on one pool account does not count against OpenAI's circuit breaker; only the final failure does.
- Hang-up ends a session with the key that created it (`fundingAccountId` in the session audit).
- Keys are stored encrypted (same store as every provider key), shown only as the last four characters, never logged.
- Unreadable pool, missing container row or database error: the configured key serves the session.

## Evidence

Each session audit row records the masked account (label, last four, reason `priority` or `failover`, and which earlier accounts were refused). Admin > AI Command Centre > Speaking > live voice sessions shows it as `fundingSource` on each leg. Provider-billed seconds per session are the existing usage report; the OpenAI dashboard remains the source for money actually billed.

## Not covered (stated plainly)

- The Speaking audio judge (`openai-audio`), the preview/live-card tests and the catalog probe still use the configured key. If the configured key is revoked, the probe marks OpenAI unavailable and Gemini carries live voice.
- The per-account **Test** button uses a text call and is not meaningful for live-voice keys.
- Credit eligibility, expiry, balance and renewal of each promotional account are provider facts only the account owners can confirm. The pool cannot read them; an account that runs dry is detected by OpenAI's own refusal.
- Auto-reload on the 222 account is a provider setting. Do not disable it before a second working funding account has been proven here.
- Not tested (no QA by owner order): compiled by Build images only. Owner QA: add one test account with a deliberately invalid key at priority 1, start a live Speaking session, confirm it is served by the next account and that the audit shows `failover`.

# OpenAI funding pool (Web App)

Admin page: **Admin → AI → More → OpenAI funding pool** (`/admin/ai-pipelines/openai-pool`).

The pool is one control plane, not one merged balance. OpenAI does not let API credits pay ChatGPT/Codex usage or let Codex seats pay API calls, and credits cannot be transferred between organizations. The pool chooses an eligible source for each new call:

1. **API credit accounts** — active grants are tried earliest expiry first, then other funding accounts by saved priority. The configured paid key is always last. Live voice uses this order now.
2. **Codex seats** — Codex-compatible text work only (Writing/Speaking secondary reviewer). Healthy seats spread concurrent work; a real quota refusal parks one seat until its reset. Estimated high usage only moves the seat to the back; it never makes the pool fall through to paid while free capacity is still attempted.
3. **Paid fallback** — the configured OpenAI API key. Alerts are sent once per cooldown; no dollar ceiling blocks paid usage.

## API credit grants

An API key must first be added as an account under **Admin → AI Providers → “OpenAI funding sources (live voice key pool)”**. Then record its credit on the pool page:

- amount and exact start/expiry from the OpenAI billing console;
- kind: promotional, monthly or other;
- active/disabled.

The grant is stored per credit allocation. Record a workspace monthly credit once, not once per seat. Grants are **recorded face values**: OpenAI publishes no balance API for these accounts, so the billing console remains the authority. A refused account is parked and the next account is tried. The page labels expired grants and sorts active grants by expiry automatically.

The live-voice switch remains `speaking.openai_funding_pool_enabled`; the pool page shows and edits it with the other pool controls.

## Codex seats

Four dedicated Codex accounts are seeded (`writing-codex-sub` through `writing-codex-sub-4`), each with its own container and credential volume in `docker-compose.writing-ai.yml`. The fourth is seeded inactive.

- Paste and verify each seat's own access token from `chatgpt.com/admin/access-tokens` on the pool page (or AI Pipelines → Subscription accounts).
- Enable the provider row and keep the seat as an enabled hop for the reviewer stage in AI Pipelines.
- Tokens are write-only, encrypted and shown only by their last four characters. The page shows expiry state so an expiring token can be replaced before it lapses. This codebase does **not** exchange refresh tokens or read `auth.json`; an expired token must be replaced and verified.
- Manual quota resets are never consumed by the app. The workspace's reset inventory and resets themselves stay in ChatGPT Usage.

## Alerts

All alerts are e-mail only and go to the single address in `openai.pool.reset_alert_email` (default `mindreader420123@gmail.com`). There is no CC, BCC, admin broadcast or fallback recipient, and no other address exists in the code path. Changing the tunable is a deliberate Super Admin edit and is audited.

- `openai.pool.reset_alert_enabled` — when every **active** Codex seat is in a real quota cooldown (or drained), send one e-mail. High-estimate parking alone does not trigger it. Repeats at most every `openai.pool.reset_alert_repeat_hours`; re-arms after any seat serves again.
- `openai.pool.paid_alert_enabled` / `openai.pool.paid_alert_cooldown_hours` — alert when live voice is served by the configured paid fallback after the credit accounts had no usable account. Paid usage is never blocked.
- `openai.pool.alert_scan_minutes` — background scan cadence.

## Honest limits

- No balance or usage API exists for OpenAI consumer/credit accounts; amounts on the page are recorded grants, not provider-verified live balances.
- Codex access tokens expire and are replaced manually; automatic OAuth refresh is not implemented in this repository.
- The live-voice key pool uses expiry-first accounts. The `openai-audio` audio-judge row still uses the configured shared OpenAI key unless an admin pastes a key on that row.
- Adding a fifth or later Codex seat still needs another seeded provider slot/sidecar; the pool page does not create containers.

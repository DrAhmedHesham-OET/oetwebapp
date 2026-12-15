# OpenAI funding pool (Web App)

Admin page: **Admin → AI → More → OpenAI funding pool** (`/admin/ai-pipelines/openai-pool`).

Code: `backend/src/OetLearner.Api/Services/AiPipeline/OpenAiPoolRegistry.cs`, `OpenAiPoolAlerts.cs`,
`Endpoints/OpenAiPoolAdminEndpoints.cs`, `Services/Speaking/OpenAiFundingPool.cs`,
`app/admin/ai-pipelines/openai-pool/page.tsx`, `lib/api/openai-pool.ts`, `Services/TunableConfig/Tunables.OpenAiPool.cs`.
Shipped in `4499e8dcd` (Build images `49477526851`, Deploy production `49478490000`, Writing sidecars `49477526980`).

## Live state at 15 Dec 2026 (owner-managed — update this section when accounts or grants change)

- **Live-voice priority pool:** ON (`speaking.openai_funding_pool_enabled=true`).
- **API account 1 — Support $8:** account label `Support — $8 API credit (16 Dec 2026)`, key hint `…q34A`,
  grant **$8.00**, kind promo, active 10 Dec 2026 → **17 Dec 2026 04:59 local (16 Dec 2026 23:59 UTC)**.
- **API account 2 — Dr Hager $33:** account label `Dr Hager — $33 API credit (5 Jan 2027)`, key hint `…ETkA`,
  grant **$33.00**, kind promo, active 10 Dec 2026 → **6 Jan 2027 04:59 local (5 Jan 2027 23:59 UTC)**.
  The $33 is the real remaining balance of the offer advertised as $40; the page tracks real grants, never the
  advertised figure. Both accounts are under **AI Providers → OpenAI funding sources (live voice key pool)**.
- **Ordering confirmed in the live page:** 1 = Support $8 (saved priority 10), 2 = Dr Hager $33 (priority 20),
  then the configured paid key. A future earlier-expiring grant re-sorts automatically.
- **Codex seats:** `writing-codex-sub` (Faisal/sales, token `…OSUo`), `writing-codex-sub-2`
  (drahmedhesham222, token `…Eq8c`), `writing-codex-sub-3` (Support, token `…ulTE`) are active and serving;
  **`writing-codex-sub-4` (Dr Hager) is active and serving through its own stored OAuth login**, not an access token.
- **Seat 4 OAuth login completed 15 Dec 2026:** `codex login --device-auth` was run in `oet-writing-codex-4` as user
  `10002`, signed in as Dr Hager to workspace **OET with Dr Ahmed Hesham**. `codex login status` returns
  `Logged in using ChatGPT`; the OAuth credential is stored only in the seat's own volume `oet_writing_codex_home_4`
  and the Codex CLI refreshes it. The provider row `writing-codex-sub-4` is Active, its admin **Test** returned `ok`
  on 15 Dec 2026 13:03, and at the 15 Dec 2026 21:5x local update it is an **enabled** hop in both
  **Writing reviewer v5** and **Speaking reviewer v5** (model `gpt-6.3-astra`, attempts 2; Writing 420 s, Speaking 240 s
  except seat 4 420 s; saved from the AI Pipelines page with an audit reason).
- **Codex GPT-6.3 Astra benchmarks (all passed, 15 Dec 2026):**
  - `writing.grade.review`: seat 1 `6787dec9e6f24c0a9969fd332506a3e9`, seat 2 `cb16f480c42a4a838581906ac64eb5a6`,
    seat 3 `98b9df4c02b247d1a86cfb1962d75dd5`, seat 4 `94c57cb6cf894ad682a5f8a321fd9c17`.
  - `speaking.grade.review`: seat 1 `d288982dda764ec7a1a18e57ebba6785`, seat 2 `3a8f312b4cea4d5eaf625b511fd96ce3`,
    seat 3 `3fdcbc1024724a6cbf299481fdb4c9d9`, seat 4 `cab14b6fcd1c4beb81c36b6a5eeb6585`.
  - Seat 4's notional rates were set to the same `0.002 / 0.008` per 1k prompt/completion tokens as seats 1–3; the
    seeder now self-heals zero Codex prices and includes these rates for a new seat so the benchmark cost baseline
    does not refuse it.
  - Two benchmark blockers fixed on the way: the frontend benchmark request used the shared 30 s timeout and was
    aborting medium-reasoning runs before the server could record them (`7fdcfcaef`, now 900 s, no retry); and the
    sidecar base image shipped Codex CLI 0.160.0, which answered `model_not_found` for Astra (`04d4a479b` / `12fc0df17`
    pin `@openai/codex@0.177.3`). The Writing and Speaking reviewer plans were saved only after all eight runs passed,
    with each hop's benchmark run id filled in.
- **Owner decision 15 Dec 2026 — Codex model default:** all four Codex logins default to **GPT-6.3 Astra**
  (`gpt-6.3-astra`) at **Medium** reasoning (`model_reasoning_effort=medium`) everywhere: sidecar defaults and
  production `writing-ai.env`, provider rows and their self-heal, pipeline defaults, tunables
  `writing.codex_model` / `writing.review_codex_model`, and every enabled Codex hop in the Writing and Speaking
  reviewer plans. The Codex sidecar honours the backend's per-call `reasoning_effort` (falling back to Medium);
  credential probes stay at low reasoning. The sidecar image pins **Codex CLI 0.177.3** because the old
  0.160.0 base answered `model_not_found` for `gpt-6.3-astra` with a ChatGPT account (OpenAI supports the model
  from 0.177.1 onward). Existing access tokens are unaffected; the stored OAuth login in seat 4 stays in its volume.
- **Seat 4 setup fixes (needed for the OAuth-login route):** the new named volume was root-owned, so the host ran
  `chown -R 10002:10002 /var/lib/docker/volumes/oet_writing_codex_home_4/_data`; the host's
  `/opt/oetwebapp/.env.production` `OET_INTERNAL_AI_HOSTS` was extended with `oet-writing-codex-4` (backup
  `.env.production.bak-openai-pool`) and production deploy run `49492440925` recreated the API containers with the
  new allowlist. Without the host entry, the admin Edit form refuses the internal `http://oet-writing-codex-4:8080`
  BaseUrl and the API cannot reach the seat. A future fifth seat needs the same host allowlist entry and volume
  ownership fix before it can be activated.
- **Access token creation for Dr Hager:** OpenAI still answers HTTP 403 from
  `POST https://chatgpt.com/backend-api/wham/auth-credentials/workspace-bound` with
  `{"detail":{"message":"Access token creation is temporarily disabled", ...}}`. This is a provider-side temporary
  disable; the stored OAuth login above does not depend on it. If a token is issued later it can be pasted as a
  rotate/override, but it is not required. Do not use Faisal's spare `main2` token as a fourth seat: it belongs to
  the same account already used by seat 1 and gives no extra quota.
- **Alerts:** quota-reset and paid-fallback alerts enabled; single recipient `mindreader420123@gmail.com`.
- **Token rotation:** the three existing seat tokens were exposed in chat on 15 Dec 2026. Rotate them at
  `chatgpt.com/admin/access-tokens`, then Replace token + Verify now on each seat card. Never paste a token into
  chat, docs or commits.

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

Four dedicated Codex accounts are seeded (`writing-codex-sub` through `writing-codex-sub-4`), each with its own container and credential volume in `docker-compose.writing-ai.yml`. The fourth is seeded inactive and is now active through its own stored device-code OAuth login; no access token is required for it to serve. Do not copy `auth.json` between volumes.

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
- Codex access tokens expire and are replaced manually. Stored device-code OAuth logins in a sidecar's own volume are refreshed by the Codex CLI itself; this repository does not exchange OAuth refresh tokens.
- The live-voice key pool uses expiry-first accounts. The `openai-audio` audio-judge row still uses the configured shared OpenAI key unless an admin pastes a key on that row.
- Adding a fifth or later Codex seat still needs another seeded provider slot/sidecar; the pool page does not create containers.

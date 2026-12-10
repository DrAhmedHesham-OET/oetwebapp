# Anthropic API credit accounting (audit brief of 10 Dec 2026)

Source: "ANTHROPIC API | CREDIT & SPEND AUDIT" for Faisal (3 pages, 10 Dec 2026). Read-only first; no key rotation, purchase,
auto-reload, pricing change, live re-routing or pipeline disable was made or is made by this change.

## Root cause

Every consumer summed priced usage from EACH grant's `StartsAt` with no upper bound (`AiCostReportService.CreditLinesAsync`,
`WithCreditCoverageAsync`, `AiPipelineOverviewService.CreditsAsync`, `AiCostBreakdownService.MoneyAsync`), while the credit guard
(`AiCreditGuard.ComputeStateAsync`) used only the latest grant. A renewed grant that overlapped an unexpired older one therefore
counted the same calls twice in the daily email / PDF / CSV / Admin balance, and the guard disagreed with all of them.

## The fix: one calculator

`Services/AiPipeline/AiCreditBalance.cs` (`AiCreditCalculator`) is the only grant-and-usage calculator. Used by the credit guard,
the Admin credit table and buckets, the daily email / PDF / CSV, the cost breakdown, the Command Centre balance and funding label.

- **Windows:** a grant covers usage from its own `StartsAt` to the earlier of its `ExpiresAt` and the next grant's `StartsAt`
  (same provider and kind). Each usage row is in at most one window. Spend outside every window is uncovered, payable cost.
- **Forfeit, never carry:** credit left on a superseded or expired grant is reported as `forfeited` and never added to the live
  balance. Expired grant with no successor = exhausted (guard mode `Skipped`, unchanged).
- **Console anchor:** an admin can record the balance read in the Claude Console (`POST /v1/admin/ai/pipelines/credit-grants/{id}/console-reading`,
  audited; or on the grant form). Remaining is then that reading minus the ledger's usage since it (`basis = console_anchored`);
  without one it is `ledger_estimate` and is labelled so everywhere. Organization, project, Console grant ref and the masked key
  fingerprint (`key` + 12 hex of SHA-256, never the key) are shown as separate fields.
- **$500** is a usage-tier ceiling, never credit. Subscription fees, API estimates, promo credit, paid purchases and OpenAI
  top-ups stay separate buckets (per provider / kind), unchanged.

## Alerts

`ai.credit_guard_alert_early_usd` (default 7) and `ai.credit_guard_alert_urgent_usd` (default 5), Admin > Settings > All backend
tunables. Fired once per grant and level from the live, reconciled grant only, as an admin notification (scope
`ai_credit_remaining_usd`, threshold stored in cents; the unique index `UX_AiBudgetAlerts_Scope_PeriodKey_ThresholdPct` makes a
second alert for the same grant and level impossible). They notify only. The reserve (demote behind Max) and the floor (drop the
API hop) are now **$5 and $3** (owner decision A1, 10 Dec 2026; was $20 / $5): `ai.credit_guard_reserve_usd` and
`ai.credit_guard_floor_usd`. A stored admin value or a deployment value (`AiPipeline:CreditGuard:ReserveUsd|FloorUsd`) wins over the
code default, so the workflow `ai-credit-audit` phase `set-thresholds` writes 5 and 3 through the audited tunable endpoint and
reads them back. At the grant's expiry instant the API hop is dropped whatever the ledger says; any other switch to the
subscription is the owner's decision.

## Evidence endpoint (read-only)

`GET /v1/admin/ai/pipelines/credit-audit?provider=anthropic&from=&to=`: windows per grant, previous-method vs canonical consumed
(the double-counted delta), a day x workflow x actor-type matrix and the 20 most expensive jobs, from the platform's own usage
rows. Actor type is only "admin_feature" / "system_or_worker" / "user_request" (derived from the feature code and user presence);
no learner, prompt or key is returned. It cannot see another API key, project or organization.

## Still the owner's (needs the Console, not the platform)

1. Confirm the organization, masked production key and the current grant in the Console, then record the $46.93 (about 00:53 Cairo,
   10 Dec) reading on the grant (Admin > AI Pipelines > Credits & grants > Console reading).
2. Export Console usage by key / model / UTC hour for the grant and 1-10 Dec to reconcile the $12.628 gap against
   `credit-audit` (late usage after the report cut-off, another key or project, rate-card differences).
3. Review the grants list: if two api_credit grants for `anthropic` exist, the older is now "Replaced by a newer grant".
   Nothing was deleted; history is kept.

## Owner decisions of 10 Dec 2026 (A1-A5, B) and what was built

| Decision | State |
| --- | --- |
| A1 reserve $5 / floor $3, alerts $7 / $5 once per grant and level | Code defaults changed (`Tunables.AiCore.cs`); production value set by `ai-credit-audit` `set-thresholds`. |
| A2 API first, then Max, then Gemini; OpenAI GPT Live preserved | Unchanged in code (`AiPipelineDefaults`); `inspect` reads the saved order of the five stages and checks it. |
| A3 issue/expiry as instants, not dates; renewal unconfirmed | Admin form takes a UTC date-time; the email, PDF, CSV and Admin show `yyyy-MM-dd HH:mm UTC`; `PUT /credit-grants/{id}/window` (audited `AiCreditGrantWindowCorrected`) corrects a stored window; `fix-window` applies 27 Nov 10:12 to 27 Dec 10:12 UTC. No renewal worker exists: a renewal is a new grant someone records, and a new grant restores API-first by itself (mode None, caches dropped on the write). |
| A4 least-privilege evidence | `credit-audit` shows organisation, project and the masked key fingerprint; if not recorded the check is BLOCKED and names the owner step. No token, credential or bypass is used. |
| A5 no new credit, auto-reload or subscription | Nothing here buys or tops up. `inspect` screens the audit for abnormal spend (repeated prompt, over a quarter of the period, mostly retries); the Console auto-reload setting is an owner check. |
| B credit audit and reconciliation | `credit-audit` now also returns usage ids per job and totals per model and key source; `reconcile` compares Admin, the runtime guard, the cost dashboard, the Command Centre, the stored report, its CSV and its PDF. |
| B scenario QA | `POST /v1/admin/ai/pipelines/credit-self-check` (`AiCreditScenarioSelfCheck`): funded API, the $5 and $3 boundaries, no grant, overlap, expiry, rollover, confirmed renewal, duplicate grant events, Console anchor, uncovered spend, the $7/$5 alert levels and the guard's stand-down. Failed or revoked provider, timeout, rate limit, unavailable subscription and the balance cache are listed as NOT COVERED (they need provider fault injection in an isolated environment). |

Nothing above has been compiled or run until `Build images` and a dispatched `ai-credit-audit` run say so; the evidence of a run is
encrypted for the dispatcher.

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
`ai_credit_remaining_usd`, threshold stored in cents). They notify only. The existing owner-approved reserve ($20, demote behind
Max) and floor ($5, drop the API hop) fallback is unchanged; any other switch to the subscription is the owner's decision.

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

Not tested - owner QA. Isolated scenario tests (overlap, expiry, January rollover, no grant, failed provider, $7/$5) are not
run: there is no test code or CI QA by owner directive 2026-10-06.

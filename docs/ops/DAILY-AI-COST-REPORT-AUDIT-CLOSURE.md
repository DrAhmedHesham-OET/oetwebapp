# Daily AI Cost Report - audit closure status (17 Oct 2026)

Basis: a read of the code at `origin/main` (`1ba528a03`) and the git, Actions and deploy record. **No production data was queried**: an agent has no database or report-history access, so every "what did production actually show" item is Not verified until someone opens Admin > AI Pipelines > Daily report (history, delivery log) and pastes it. Nothing here was run or tested (owner QA).

Overall: **the audit is NOT fully closed.** Only the 23:59 Cairo schedule is confirmed. Of the ten items, none is verified closed; three have a code defect found in this read.

| # | Item | Status | Evidence / finding |
| --- | --- | --- | --- |
| 1 | Provider failure root causes | **Not verified (not built)** | The report shows only call/success/failure/retry counts per provider (`AiCostReportService.BuildProviders`) and one "failure rate >= 20% with >= 10 calls" alert. The data to explain failures exists (`AiOperationAttempt.ErrorClass`, `AiUsageRecord.ErrorCode`) but the report never groups by it. No root-cause analysis is recorded anywhere in the repo. |
| 2 | Mistral / Voyage abnormal usage | **Not verified (not built)** | No per-provider volume baseline or spike alert exists. Mistral and Voyage are priced from the stored per-call estimate (`AiUsageGroup.PricedUsd` uses the rate card for Claude only), so their dollars are unverified estimates. Known cause worth checking: Mistral OCR returned 429 (see `mistral-ocr-account-rate-limited`), and OCR retries inflate call counts; `1ba528a03` (17 Oct) stopped one retry loop for blank reads. Whether it explains the abnormal volume is unproven. |
| 3 | Promotional-credit financial calculation | **DEFECT - not closed** | `estimatedPayable = max(0, gross_for_the_day - promoConsumed)` where `promoConsumed` is the credit consumed **since the grant started** (all-time, one provider), while `gross` is **one day, all providers**. Mixing windows and scopes means the daily "estimated payable" is almost always $0 even when real pay-as-you-go spend happened, and it ignores non-credit providers (Mistral, Voyage, Gemini). The correct figure is out-of-pocket = max(0, lifetime spend - allocated credit), attributed to the day it crossed. An expired grant is also excluded, so its consumed amount reads as 0. |
| 4 | Provider-specific payable costs | **Not closed** | Follows from 3: there is no per-provider credit-covered vs payable split. Section A lists gross per provider only. `ProviderVerified` is hard-coded `false` (no invoice import). |
| 5 | Live Voice costs | **Not closed** | The email/PDF Live Voice table lists provider and session count only, no minutes, tokens or USD (code comment: "no USD/tokens"). The priced figure exists in `AiCostBreakdownService` (admin cost page) but the daily report does not use it, so the two can disagree. |
| 6 | Claude / Codex subscription activity | **DEFECT for Claude; partial for Codex** | The Claude Max line hard-codes `Requests/Successes/Failures/ApiFallbacks = 0`; only the sidecar utilisation % is real. The ledger already holds Claude Max calls (`writing-claude-sub*`), but the report does not count them. Codex counts come from reviewer rows only (correct for the reviewer, and Codex is switched off in grading), and its reset field shows `WeekStartedAt`. |
| 7 | Complete Writing / Speaking assessment costs | **Partial** | Section C gives averages per Writing letter, Speaking card, a derived 2 x card mock, and per reviewer run. It does not give a full per-assessment cost (grading + reviewer + live voice + OCR for Paper-Based), the mock is explicitly an estimate, and Paper-Based OCR (`ocr.writing.*`) is not broken out. |
| 8 | Reviewer / fallback statistics | **Built, not verified live** | `ReviewerPerformanceService` + `AiReviewerRun` (unique submissions, Codex success/failure %, fallback reasons, paid fallback spend, avg/P95 ms, score adjustment) shipped in `1542f0ca4`. Whether production rows exist and look right is unchecked. |
| 9 | Corrected October 14 reconciliation | **Not verified** | No corrected 14 Oct reconciliation document or stored run is in the repo. The report engine can regenerate any past Cairo day from admin ("manual generation"), but the schedule only ever builds the current day, and I cannot see what 14 Oct produced. The reconciliation tool (`/cost-breakdown/reconciliation`) is on demand, not part of the report. |
| 10 | Both-recipient delivery | **DEFECT found; delivery Not verified** | Recipients default to `drahmedhesham222@gmail.com` and `support@oetwithdrhesham.co.uk`, sent independently with a per-recipient log (`AiCostReportDelivery`). **Bug:** the worker retries any recipient with a `Failed` row for 3 days, but a later successful send adds a new `Sent` row and never clears the old `Failed` one, so a recipient who once failed is re-emailed **every minute for 3 days**. Whether either address actually received the 23:59 report is unconfirmed: check the delivery log in the admin panel. |

Also noted: the 23:59 run covers 00:00 to 24:00 Cairo, so the last minute of the day is not in that day's report. The schedule change itself (`d2ce9d842`, `a1aca094e`) is deployed and its Build and Deploy runs succeeded.

## Fixed in the follow-up commit (17 Oct 2026; compiled by Build images, not tested - owner QA)

- Item 10: retry now skips any recipient with a `Sent` row for the run and waits 15 minutes between attempts.
- Items 3/4: payable is per provider and per day (credit still unspent at the start of the day absorbs spend; the rest is payable); the email, PDF and CSV show covered and payable per provider.
- Item 6: the Claude Max line counts requests, successes and failures from the usage ledger.
- Item 5: live voice is priced by the AI Pipelines page's own service (minutes x rate, or reported tokens), bounded to the report day, shown with minutes and basis, and included in gross and payable.
- Still open: items 1, 2, 7, 9 and the production checks for 8 and 10.

## To close

1. Fix 3/4 (period-correct payable, per-provider covered vs payable), 6 (count Claude Max from the ledger), 5 (reuse the cost-breakdown live-voice figure) and 10 (retry only recipients with no `Sent` row).
2. Add failure root causes (`ErrorClass` grouping) and a per-provider volume-spike alert for 1 and 2.
3. Owner or admin pastes the report history and delivery log for 14-17 Oct so 8, 9 and 10 can be marked verified.

using System.Globalization;

namespace OetLearner.Api.Services.AiReporting;

/// <summary>One titled table of the daily report, shared by the email body, the PDF and the CSV so the three cannot disagree.</summary>
internal sealed record ReportTable(string Title, IReadOnlyList<string> Headers, IReadOnlyList<string[]> Rows, string? Note = null);

/// <summary>
/// The OCR, reviewer-subscription and candidate-Sami sections of the Daily AI Cost &amp; Usage Report (owner directive
/// 2026-10-17). Real cash/API spend and subscription usage (with its INTERNAL estimated equivalent) are never mixed:
/// a subscription review's dollar figure is labelled an estimate and is never added to cash.
/// </summary>
internal static class AiCostReportSections
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static string N(long v) => v.ToString("N0", Inv);
    private static string Usd(decimal v) => "$" + v.ToString("0.0000", Inv);
    private static string Usd(decimal? v) => v is { } d ? Usd(d) : "Unknown";
    private static string Pct(double? v) => v is { } p ? p.ToString("0.#", Inv) + "%" : "Unknown";
    private static string Ms(int? v) => v is { } m ? m.ToString("N0", Inv) + " ms" : "Unknown";
    private static string Tok(long? v) => v is { } t ? t.ToString("N0", Inv) : "Unknown";

    // ── Cash versus subscription ───────────────────────────────────────────

    public static ReportTable CashVersusSubscription(AiCostReport report)
    {
        var reviewerCash = report.ReviewerUsage?.CashUsd;
        var reviewerEstimate = report.ReviewerUsage?.SubscriptionEquivalentUsd;
        return new ReportTable(
            "Actual cash / API cost versus subscription usage",
            ["Kind", "Amount (USD)", "What it is"],
            [
                ["ACTUAL CASH / API COST", Usd(report.Money.GrossApiUsd),
                    "Paid per-request API spend plus live voice. An internal estimate, not a provider invoice."],
                ["ACTUAL CASH: reviewer paid-API fallback", Usd(reviewerCash),
                    "Reviews that fell back to the paid API. Already inside the cash line above."],
                ["SUBSCRIPTION USAGE - INTERNAL ESTIMATED EQUIVALENT (NOT CASH)", Usd(report.Money.SubscriptionApiEquivalentUsd),
                    "What subscription-served calls would cost at API list prices. Flat-rate: no cash is paid for these."],
                ["Of which reviewer subscriptions (NOT CASH)", Usd(reviewerEstimate),
                    "Codex/Max reviewer reviews priced at the internal rate card."],
            ]);
    }

    // ── Paper-Based OCR ────────────────────────────────────────────────────

    private static long ReadsByProvider(OcrMonitorReport r, string fragment)
        => r.Providers.Where(p => p.ProviderId.Contains(fragment, StringComparison.OrdinalIgnoreCase)).Sum(p => p.Reads);

    public static IReadOnlyList<ReportTable> Ocr(OcrReportSection s)
    {
        string[] Row(string label, Func<OcrMonitorReport, string> f) => [label, f(s.Day), f(s.MonthToDate), f(s.Cumulative)];
        string[] headers = ["OCR metric", "Today (Cairo day)", "Month to date", "Cumulative"];

        var main = new ReportTable("Section E - Paper-Based OCR", headers,
        [
            Row("Paper-Based submissions", r => N(r.Submissions)),
            Row("Total OCR reads", r => N(r.Reads)),
            Row("Mistral OCR requests (Read 1)", r => N(ReadsByProvider(r, "mistral"))),
            Row("Gemini OCR / verification requests (Read 2)", r => N(ReadsByProvider(r, "gemini"))),
            Row("Successes", r => N(r.Successes)),
            Row("Failures", r => N(r.Failures)),
            Row("Success rate", r => Pct(r.SuccessPct)),
            Row("Retries", r => N(r.Retries)),
            Row("Provider fallbacks (Read 2 stood in for Read 1)", r => N(r.Fallbacks)),
            Row("Retakes requested", r => N(r.Retakes)),
            Row("Submissions held for verification", r => N(r.Held)),
            Row("Unreadable / unable submissions", r => N(r.Unreadable)),
            Row("Confidence-gate pass rate", r => Pct(r.GatePassPct)),
            Row("Average OCR latency", r => Ms(r.AvgLatencyMs)),
            Row("P95 OCR latency", r => Ms(r.P95LatencyMs)),
            Row("Total OCR cost", r => Usd(r.CostUsd)),
            Row("Average OCR cost per submission", r => Usd(r.CostPerSubmissionUsd)),
            Row("Average OCR cost per read", r => Usd(r.CostPerReadUsd)),
        ]);

        var keys = s.Day.Providers.Concat(s.MonthToDate.Providers).Concat(s.Cumulative.Providers)
            .Select(p => (p.Role, p.ProviderId)).Distinct().OrderBy(k => k.Role, StringComparer.Ordinal).ToList();
        string Cell(OcrMonitorReport r, (string Role, string ProviderId) k)
        {
            var lines = r.Providers.Where(p => p.Role == k.Role && p.ProviderId == k.ProviderId).ToList();
            if (lines.Count == 0) return "-";
            var cost = lines.Sum(p => p.CostUsd);
            return $"{N(lines.Sum(p => p.Reads))} reads, {N(lines.Sum(p => p.Failures))} failed, {Usd(cost)}";
        }

        var providers = new ReportTable("OCR by provider (reads, failures, cost)", headers,
            keys.Select(k => new[] { $"{k.Role}: {k.ProviderId}", Cell(s.Day, k), Cell(s.MonthToDate, k), Cell(s.Cumulative, k) }).ToList());

        var errors = new ReportTable("OCR failures by provider and error code (cumulative)",
            ["Read", "Provider", "Error code", "Count"],
            s.Cumulative.Errors.Select(e => new[] { e.Role, e.ProviderId, e.ErrorCode, N(e.Count) }).ToList());

        var second = new ReportTable("Second OCR read - is it earning its cost?", headers,
        [
            Row("Attempts with both reads compared", r => N(r.SecondRead.AttemptsCompared)),
            Row("Read 1 and Read 2 agree", r => $"{N(r.SecondRead.Agreed)} ({Pct(r.SecondRead.AgreementPct)})"),
            Row("Read 2 materially disagreed (the gate held it)", r => N(r.SecondRead.Disagreed)),
            Row("Read 1 alone would have been held (second read required)", r => N(r.SecondRead.ReadOneAloneWouldHold)),
            Row("Read 1 alone would have passed (second read added no safety)", r => $"{N(r.SecondRead.ReadOneAloneWouldPass)} ({Pct(r.SecondRead.ReadOneAlonePassPct)})"),
            Row("Admin-corrected transcripts", r => N(r.SecondRead.AdminCorrected)),
            Row("Incremental cost of the second read", r => Usd(r.SecondRead.SecondReadCostUsd)),
            Row("Second-read cost per submission", r => Usd(r.SecondRead.SecondReadCostPerSubmissionUsd)),
        ],
        "Quality first: the second read stays on for every submission. These figures only show whether it could safely become conditional later; nothing is changed on this evidence alone. Counts come from re-running the unchanged confidence gate over the newest stored attempts of each period.");

        return [main, providers, errors, second];
    }

    // ── Reviewer subscriptions ─────────────────────────────────────────────

    public static IReadOnlyList<ReportTable> Reviewer(ReviewerUsageReport r)
    {
        var accounts = new ReportTable("Section F - Reviewer usage by account (subscription usage is NOT cash)",
            ["Account", "Kind", "Provider calls", "OK", "Failed", "Retries", "Input tokens", "Output tokens", "Avg tokens/review", "P95 tokens/review", "Abnormal", "Internal estimate (NOT cash)", "Cash (paid API)"],
            r.Accounts.Select(a => new[]
            {
                a.Account, a.IsSubscription ? $"subscription ({a.Kind})" : "paid API", N(a.Reviews), N(a.Successes), N(a.Failures), N(a.Retries),
                N(a.InputTokens), N(a.OutputTokens), Tok(a.AvgTokensPerReview), Tok(a.P95TokensPerReview), N(a.AbnormalReviews),
                a.IsSubscription ? Usd(a.EstimatedEquivalentUsd) + " (estimate)" : "-", a.IsSubscription ? "-" : Usd(a.CashUsd),
            }).ToList(),
            $"Provider calls {N(r.Reviews)} (cancelled attempts excluded; one review run can make several calls); average {Tok(r.AvgTokensPerReview)} and P95 {Tok(r.P95TokensPerReview)} tokens per call. {r.AbnormalRule} Measurement only: reviewer logic, scoring and grading priority are unchanged.");

        var runsSince = r.Fallbacks.Select(f => f.RunsRecordedSince).FirstOrDefault(s => s is not null);
        var fallback = new ReportTable("Reviewer fallback activity and subscription allowance",
            ["Item", "Review runs / state", "Runs on paid API", "Fallback % of runs", "Fallback spend (cash)", "Ledger provider calls", "Failed calls", "Paid-API calls"],
            r.Fallbacks.Select(f => new[]
                {
                    $"{f.AssessmentType} reviewer", N(f.Reviews), N(f.ApiFallbacks), Pct(f.ApiFallbackPct), Usd(f.ApiFallbackSpendUsd),
                    N(f.ProviderCalls), N(f.FailedCalls), N(f.PaidApiCalls),
                })
                .Concat(r.Allowances.Select(a => new[]
                {
                    a.Name, a.UtilizationPct is { } u ? $"{u:0.#}% of window used (source: {a.Source})" : $"Unknown (source: {a.Source})", "-", "-", "-", "-", "-", "-",
                })).ToList(),
            "A review run is one reviewer pass on one letter or session (left columns). Ledger provider calls count every call the runs made: each Codex account tried, each enhanced pass and the paid-API step, failed and cancelled included, so they are always at least the run count. Runs are recorded only from the day the run table started" +
            (runsSince is null ? "" : $" ({runsSince:yyyy-MM-dd})") +
            "; earlier ledger calls have no run row.");

        return [accounts, fallback];
    }

    // ── Candidate Sami ─────────────────────────────────────────────────────

    private static string RoleLabel(SamiModelUsage m)
        => !string.IsNullOrEmpty(m.Role) ? m.Role : m.IsPrimary ? "Primary" : "Other";

    public static IReadOnlyList<ReportTable> Sami(SamiMonitorReport s)
    {
        var models = new ReportTable("Section G - Candidate Sami routing",
            ["Model", "Role", "Requests", "OK", "Failed", "Success %", "Avg latency", "P95 latency", "Input tokens", "Output tokens", "Est. cost", "Throttled"],
            s.Models.Select(m => new[]
            {
                $"{m.Model} ({m.ProviderId})", RoleLabel(m), N(m.Requests), N(m.Successes), N(m.Failures),
                Pct(m.SuccessPct), Ms(m.AvgLatencyMs), Ms(m.P95LatencyMs), N(m.InputTokens), N(m.OutputTokens), Usd(m.CostUsd), N(m.Throttled),
            }).ToList(),
            $"Configured primary: {s.ConfiguredPrimary ?? "Unknown"}. Configured fallback: {s.ConfiguredFallback ?? "none"}. Failover rate this period: {Pct(s.FallbackPct)} ({N(s.FallbackActivations)} of {N(s.PrimaryRequests)} primary calls failed and were answered by the fallback). Rows marked \"Other\" are comparison, benchmark or pinned traffic, never a failover. Throttling / quota errors: {N(s.Throttled)}. Claude and Max are never used for candidate Sami.");

        var allowance = new ReportTable($"Sami subscription allowance ({s.PlanName}, estimate from recorded cost)",
            ["Model", "5-hour", "7-day", "30-day", "Highest share of limit"],
            s.Allowances.Select(a => new[]
            {
                a.Label, $"${a.Used5hUsd:0.00} of ${a.Limit5hUsd:0}", $"${a.Used7dUsd:0.00} of ${a.Limit7dUsd:0}",
                $"${a.Used30dUsd:0.00} of ${a.Limit30dUsd:0}", (a.Ratio * 100).ToString("0.#", Inv) + "%",
            }).ToList(),
            "The OpenCode console is the truth: OpenCode exposes no usage API, so this is an estimate. Alert-only; it never blocks a candidate.");

        return [models, allowance];
    }
}

namespace OetLearner.Api.Services.AiReporting;

// Monitoring payloads for the Paper-Based OCR, the Writing/Speaking reviewer subscriptions and candidate Sami
// (owner directive 2026-10-17). Read-only evidence built from AiUsageRecord / AiReviewerRun / WritingPaper* rows:
// nothing here blocks, reorders or caps a call, changes a scoring or reviewer rule, or touches the OCR confidence
// gate. A missing figure is null (shown as "Unknown"), never an invented zero.

/// <summary>An alert raised by a monitoring check. Shown on /admin/alerts, the monitoring panels and the daily report.</summary>
public sealed record MonitoringAlert(string Code, string Severity, string Title, string Detail, string Route)
{
    public string Text => $"{Title}: {Detail}";
}

// ── Paper-Based OCR ────────────────────────────────────────────────────────

public sealed record OcrMonitorStatus(
    bool PaperEnabled,
    bool SecondReadEnabled,
    bool SecondReadConfigured,
    bool FallbackEnabled,
    string PrimaryProvider,
    string SecondReadProvider);

/// <summary>One provider/model of one read (Read 1 = handwriting OCR, Read 2 = independent verification read).</summary>
public sealed record OcrProviderLine(
    string Role,
    string ProviderId,
    string? Model,
    long Reads,
    long Successes,
    long Failures,
    long Retries,
    int? AvgLatencyMs,
    int? P95LatencyMs,
    decimal CostUsd);

public sealed record OcrErrorLine(string Role, string ProviderId, string ErrorCode, long Count);

/// <summary>
/// Whether the second read earns its cost. Evaluated by re-running the unchanged confidence gate over the stored
/// reads, so it measures the gate that actually runs; it never changes it. Sampled to the newest attempts.
/// </summary>
public sealed record OcrSecondReadStats(
    int AttemptsCompared,
    int Agreed,
    int Disagreed,
    double? AgreementPct,
    int ReadOneAloneWouldHold,
    int ReadOneAloneWouldPass,
    double? ReadOneAlonePassPct,
    int AdminCorrected,
    decimal SecondReadCostUsd,
    decimal? SecondReadCostPerSubmissionUsd,
    bool Sampled);

public sealed record OcrMonitorReport(
    string Window,
    DateTimeOffset From,
    DateTimeOffset To,
    OcrMonitorStatus Status,
    int Submissions,
    long Reads,
    long Successes,
    long Failures,
    double? SuccessPct,
    double? FailurePct,
    int GateProcessed,
    int GatePassed,
    double? GatePassPct,
    int Retakes,
    int Held,
    int Unreadable,
    long Retries,
    int Fallbacks,
    int? AvgLatencyMs,
    int? P95LatencyMs,
    decimal CostUsd,
    decimal? CostPerSubmissionUsd,
    decimal? CostPerReadUsd,
    IReadOnlyList<OcrProviderLine> Providers,
    IReadOnlyList<OcrErrorLine> Errors,
    OcrSecondReadStats SecondRead,
    IReadOnlyList<MonitoringAlert> Alerts);

/// <summary>The three OCR views the daily report carries.</summary>
public sealed record OcrReportSection(OcrMonitorReport Day, OcrMonitorReport MonthToDate, OcrMonitorReport Cumulative);

// ── Reviewer subscriptions ─────────────────────────────────────────────────

/// <summary>
/// One reviewer account. <see cref="EstimatedEquivalentUsd"/> is the INTERNAL estimate of what a subscription review
/// would cost at API list prices; it is never cash. <see cref="CashUsd"/> is only ever non-zero for a paid-API route.
/// </summary>
public sealed record ReviewerAccountUsage(
    string Account,
    string Kind,
    bool IsSubscription,
    long Reviews,
    long Successes,
    long Failures,
    long Retries,
    long InputTokens,
    long OutputTokens,
    long? AvgTokensPerReview,
    long? P95TokensPerReview,
    long MaxTokensPerReview,
    long AbnormalReviews,
    decimal EstimatedEquivalentUsd,
    decimal CashUsd);

public sealed record ReviewerAbnormalReview(
    DateTimeOffset At,
    string Account,
    string FeatureCode,
    long InputTokens,
    long OutputTokens);

public sealed record ReviewerAllowanceLine(string Name, double? UtilizationPct, string Source, DateTimeOffset? WindowStartedAt);

public sealed record ReviewerFallbackLine(
    string AssessmentType,
    long Reviews,
    long ApiFallbacks,
    double? ApiFallbackPct,
    decimal ApiFallbackSpendUsd,
    // Ledger side of the same window, so the two units can be read together: Reviews above counts review RUNS (one
    // durable row per reviewer pass), ProviderCalls counts every provider call the runs made (each Codex account tried,
    // each enhanced pass, the paid API step), failed and cancelled ones included.
    long ProviderCalls = 0,
    long FailedCalls = 0,
    long PaidApiCalls = 0,
    // The run table starts at its first row, so a window that began earlier cannot have runs for its early calls.
    DateTimeOffset? RunsRecordedSince = null);

public sealed record ReviewerUsageReport(
    string Window,
    DateTimeOffset From,
    DateTimeOffset To,
    long Reviews,
    long InputTokens,
    long OutputTokens,
    long? AvgTokensPerReview,
    long? P95TokensPerReview,
    decimal CashUsd,
    decimal SubscriptionEquivalentUsd,
    string AbnormalRule,
    IReadOnlyList<ReviewerAccountUsage> Accounts,
    IReadOnlyList<ReviewerAbnormalReview> Abnormal,
    IReadOnlyList<ReviewerAllowanceLine> Allowances,
    IReadOnlyList<ReviewerFallbackLine> Fallbacks,
    IReadOnlyList<MonitoringAlert> Alerts);

// ── Candidate Sami ─────────────────────────────────────────────────────────

public sealed record SamiModelUsage(
    string ProviderId,
    string Model,
    bool IsPrimary,
    long Requests,
    long Successes,
    long Failures,
    double? SuccessPct,
    int? AvgLatencyMs,
    int? P95LatencyMs,
    long InputTokens,
    long OutputTokens,
    decimal CostUsd,
    long Throttled,
    // Primary | Fallback | Other. "Other" is comparison, benchmark or pinned traffic, never a failover.
    string Role = "");

/// <summary>Rolling-window estimate of one OpenCode Go model against the plan limit. The OpenCode console is the truth.</summary>
public sealed record SamiAllowanceLine(
    string Label,
    string ModelKey,
    decimal Used5hUsd,
    decimal Limit5hUsd,
    decimal Used7dUsd,
    decimal Limit7dUsd,
    decimal Used30dUsd,
    decimal Limit30dUsd,
    double Ratio);

public sealed record SamiMonitorReport(
    string Window,
    DateTimeOffset From,
    DateTimeOffset To,
    string? ConfiguredPrimary,
    string? ConfiguredFallback,
    string PlanName,
    long Requests,
    long Successes,
    long Failures,
    double? FallbackPct,
    long Throttled,
    IReadOnlyList<SamiModelUsage> Models,
    IReadOnlyList<SamiAllowanceLine> Allowances,
    IReadOnlyList<MonitoringAlert> Alerts,
    // Failed primary calls answered by the configured fallback within two minutes (FallbackPct = this / primary calls).
    long FallbackActivations = 0,
    long PrimaryRequests = 0,
    // Free Sami Trial (D-016) calls inside the totals above: reporting only, never a limit.
    long TrialRequests = 0,
    decimal TrialCostUsd = 0m,
    decimal TotalCostUsd = 0m);

/// <summary>The OpenCode Go plan Sami runs on (owner upgraded to Go Plus on 2026-10-17). Used by alerts and the monitor.</summary>
public static class SamiOpenCodePlan
{
    // Admin-editable (Admin > Settings > All backend tunables); the defaults are the Go Plus figures.
    public static string Name => OetLearner.Api.Services.TunableConfig.Tunables.AiSamiPlanName.Value;

    /// <summary>Per-model monthly dollar limits of Go Plus; the 5-hour and weekly limits are 20% and 50% of it.</summary>
    public static (string Label, string Key, decimal MonthlyUsd)[] Models =>
    [
        ("DeepSeek V4.1 Flash", "deepseek-v4.1-flash", (decimal)OetLearner.Api.Services.TunableConfig.Tunables.AiSamiDeepseekMonthlyUsd.Value),
        ("GLM-5.3-Flash", "glm-5.3-flash", (decimal)OetLearner.Api.Services.TunableConfig.Tunables.AiSamiGlmMonthlyUsd.Value),
    ];

    public static decimal Rolling5hShare => (decimal)OetLearner.Api.Services.TunableConfig.Tunables.AiSamiRolling5hShare.Value;
    public static decimal WeeklyShare => (decimal)OetLearner.Api.Services.TunableConfig.Tunables.AiSamiWeeklyShare.Value;
}

/// <summary>Resolves the dashboard window names shared by every monitoring endpoint.</summary>
public static class MonitoringWindows
{
    /// <summary>today = Cairo calendar day so far, matching the daily report; 7d / 30d rolling; all = since the beginning.</summary>
    public static (DateTimeOffset Start, DateTimeOffset End, string Label) Resolve(string? window, DateTimeOffset now)
    {
        var key = (window ?? "7d").Trim().ToLowerInvariant();
        return key switch
        {
            "today" => (CairoTime.DayBoundsUtc(CairoTime.DayOf(now)).StartUtc, now, "today"),
            "30d" => (now.AddDays(-30), now, "30d"),
            "all" => (DateTimeOffset.MinValue, now, "all"),
            _ => (now.AddDays(-7), now, "7d"),
        };
    }
}

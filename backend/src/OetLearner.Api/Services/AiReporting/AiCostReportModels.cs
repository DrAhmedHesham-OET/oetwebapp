using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiPipeline;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.AiReporting;

/// <summary>
/// The Cairo calendar used by the daily report. Falls back to UTC if the platform has no Egypt time zone, so a
/// missing tz database degrades to a documented, still-consistent schedule instead of failing.
/// </summary>
public static class CairoTime
{
    public static readonly TimeZoneInfo Zone = Resolve();

    public const string Name = "Africa/Cairo";

    private static TimeZoneInfo Resolve()
    {
        foreach (var id in new[] { "Africa/Cairo", "Egypt Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (Exception) { /* try the next id */ }
        }

        return TimeZoneInfo.Utc;
    }

    /// <summary>The Cairo calendar day an instant falls on.</summary>
    public static DateOnly DayOf(DateTimeOffset instant)
        => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(instant.UtcDateTime, Zone));

    /// <summary>The Cairo local hour of an instant (0-23).</summary>
    public static int HourOf(DateTimeOffset instant)
        => TimeZoneInfo.ConvertTimeFromUtc(instant.UtcDateTime, Zone).Hour;

    /// <summary>The Cairo local minute of an instant (0-59).</summary>
    public static int MinuteOf(DateTimeOffset instant)
        => TimeZoneInfo.ConvertTimeFromUtc(instant.UtcDateTime, Zone).Minute;

    /// <summary>The total minutes since midnight for an instant in Cairo (0-1439).</summary>
    public static int MinutesOfDay(DateTimeOffset instant)
        => HourOf(instant) * 60 + MinuteOf(instant);

    /// <summary>The UTC instant of a Cairo wall-clock time on the given calendar day (DST-aware).</summary>
    public static DateTimeOffset WallTimeUtc(DateOnly day, int hour, int minute)
    {
        var local = new DateTime(day.Year, day.Month, day.Day, hour, minute, 0, DateTimeKind.Unspecified);
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, Zone), TimeSpan.Zero);
    }

    /// <summary>The UTC instants bounding one Cairo calendar day: [start, end).</summary>
    public static (DateTimeOffset StartUtc, DateTimeOffset EndUtc) DayBoundsUtc(DateOnly day)
    {
        static DateTimeOffset ToUtc(DateOnly d) => new(
            TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(d.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified), Zone),
            TimeSpan.Zero);
        return (ToUtc(day), ToUtc(day.AddDays(1)));
    }

    public static string Label(DateOnly day) => $"{day:yyyy-MM-dd} ({Name})";
}

/// <summary>One provider's financial line for the report period.</summary>
public sealed record AiCostReportProviderLine(
    string ProviderId,
    long Calls,
    long Successes,
    long Failures,
    long Retries,
    long PromptTokens,
    long CompletionTokens,
    decimal CostUsd,
    // Part of CostUsd absorbed by an active promotional API-credit grant that day, and what is left to pay.
    decimal CreditCoveredUsd = 0m,
    decimal PayableUsd = 0m);

/// <summary>Average cost of one deliverable unit.</summary>
public sealed record AiCostReportUnitCost(string Label, long Count, decimal TotalUsd, decimal? AvgUsd, string Note);

/// <summary>One subscription's usage line (never a charge).</summary>
public sealed record AiCostReportSubscriptionLine(
    string Name,
    string Plan,
    string Source,
    long Requests,
    long Successes,
    long Failures,
    double? WindowPct,
    double? RemainingPct,
    DateTimeOffset? ResetsAt,
    long ApiFallbacks,
    decimal ApiFallbackSpendUsd,
    string Note);

/// <summary>Live-voice sessions in the period (metered sessions only; the audio itself is not in the ledger).</summary>
public sealed record AiCostReportLiveVoiceLine(
    string Provider, long Sessions, double Minutes = 0, decimal CostUsd = 0m, string Basis = "");

/// <summary>One credit bucket with its verification status.</summary>
public sealed record AiCostReportEntitlementLine(
    string Kind,
    string Label,
    decimal AllocatedUsd,
    decimal ConsumedUsd,
    decimal? RemainingUsd,
    DateTimeOffset? NextRenewalOrExpiryAt,
    int? RenewalMonths,
    string VerificationNote,
    // Canonical grant accounting (AiCreditCalculator): the live grant's own figures, kept as separate fields.
    DateTimeOffset? AsOf = null,
    string Basis = "",
    string? GrantId = null,
    string? Organization = null,
    string? Project = null,
    string? ConsoleGrantRef = null,
    string? KeyFingerprint = null,
    decimal? ConsoleBalanceUsd = null,
    DateTimeOffset? ConsoleBalanceAt = null,
    decimal CoveredUsd = 0m,
    decimal UncoveredUsd = 0m,
    decimal ForfeitedUsd = 0m,
    int OverlappingGrants = 0,
    // The live grant's exact issue instant (owner decision A3, 10 Dec 2026: timestamps, never date-only).
    DateTimeOffset? GrantStartsAt = null);

/// <summary>The money block: gross, credits, payable. Never conflates an estimate with a verified invoice.</summary>
public sealed record AiCostReportMoney(
    decimal GrossApiUsd,
    decimal PromoCreditsConsumedUsd,
    decimal PromoCreditsRemainingUsd,
    decimal EstimatedPayableUsd,
    decimal SubscriptionApiEquivalentUsd,
    bool ProviderVerified,
    // Estimated live-voice spend (already inside GrossApiUsd and EstimatedPayableUsd; no credit grant covers it).
    decimal LiveVoiceUsd = 0m);

/// <summary>Comparison of the reporting period against the trailing 7 and 30 days.</summary>
public sealed record AiCostReportComparison(string Window, decimal GrossApiUsd, long Calls, long Failures);

/// <summary>The whole report payload, rendered into the email body, the PDF and the CSV.</summary>
public sealed record AiCostReport(
    string PeriodLabel,
    DateTimeOffset PeriodStart,
    DateTimeOffset PeriodEnd,
    string TimeZone,
    DateTimeOffset GeneratedAt,
    DateTimeOffset DataFreshnessAt,
    AiCostReportMoney Money,
    IReadOnlyList<AiCostReportProviderLine> Providers,
    IReadOnlyList<AiCostReportUnitCost> UnitCosts,
    IReadOnlyList<AiCostReportSubscriptionLine> Subscriptions,
    IReadOnlyList<ReviewerPerformance> ReviewerPerformance,
    IReadOnlyList<AiCostReportLiveVoiceLine> LiveVoice,
    IReadOnlyList<AiCostReportEntitlementLine> Entitlements,
    IReadOnlyList<AiCostReportComparison> Comparisons,
    IReadOnlyList<string> ExecutiveSummary,
    IReadOnlyList<string> Alerts,
    IReadOnlyList<string> Warnings,
    // Owner directive 2026-10-17. Null on a stored report written before these existed, or when a source was unreadable.
    OcrReportSection? Ocr = null,
    ReviewerUsageReport? ReviewerUsage = null,
    SamiMonitorReport? Sami = null,
    // Owner order 2026-10-23: day-over-day, failure reasons, Voyage free allowance, recurring vs one-off cost. Null on an older stored report.
    AiCostControlSection? CostControl = null,
    // Cache programme 2026-10-24: prompt-cache and result-cache savings. Null on an older stored report.
    AiCacheSavingsSection? CacheSavings = null);

/// <summary>Cache savings for the report period. An estimate at list prices, never a charge and never an input to a budget or credit.</summary>
public sealed record AiCacheSavingsSection(
    double? HitRatioPct,
    decimal NetSavingUsd,
    long CacheReadTokens,
    long CacheWriteTokens,
    decimal ResultCacheEstimatedSavingUsd,
    string Basis);

/// <summary>Fixed defaults for the daily report (owner directive 2026-10-15).</summary>
public static class AiCostReportDefaults
{
    /// <summary>The two owner addresses that must each independently receive the full report.</summary>
    public static readonly IReadOnlyList<string> Recipients =
        ["drahmedhesham222@gmail.com", "support@oetwithdrhesham.co.uk"];

    public const int SendHourCairo = 23;

    /// <summary>Default minute (0-59) of the daily report delivery in Cairo time.</summary>
    public const int SendMinuteCairo = 59;

    public static string RecipientsJson() => JsonSerializer.Serialize(Recipients);
}

public interface IAiCostReportService
{
    Task<AiCostReport> BuildAsync(DateTimeOffset periodStart, DateTimeOffset periodEnd, CancellationToken ct);
    string RenderEmailHtml(AiCostReport report);
    byte[] RenderCsv(AiCostReport report);
    byte[] RenderPdf(AiCostReport report);

    /// <summary>Builds, renders and stores one report run (no email sent).</summary>
    Task<AiCostReportRun> GenerateAsync(string trigger, string? requestedByAdminId, CancellationToken ct);

    /// <summary>Sends one stored report to the given recipients and logs one delivery row each.</summary>
    Task<IReadOnlyList<AiCostReportDelivery>> SendAsync(string reportRunId, IReadOnlyList<string> recipients, CancellationToken ct);

    /// <summary>Builds, stores and sends in one step (the scheduled path and "Generate now").</summary>
    Task<AiCostReportRun> GenerateAndSendAsync(string trigger, string? requestedByAdminId, IReadOnlyList<string>? recipients, CancellationToken ct);

    Task<AiCostReportSettings> GetSettingsAsync(CancellationToken ct);
    Task<AiCostReportSettings> SaveSettingsAsync(bool enabled, int sendHourCairo, int sendMinuteCairo, IReadOnlyList<string> recipients, string? adminId, CancellationToken ct);
    IReadOnlyList<string> RecipientsOf(AiCostReportSettings settings);
}

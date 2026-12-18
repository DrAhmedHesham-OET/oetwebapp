using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiPipeline;
using OetLearner.Api.Services.Speaking;
using OetLearner.Api.Services.Writing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace OetLearner.Api.Services.AiReporting;

/// <summary>
/// Builds and delivers the automated Daily AI Cost &amp; Usage Report (owner directive 2026-10-15). The report
/// always separates API financial cost (USD) from subscription usage (%), never presents an internal estimate as
/// a provider-verified invoice, and never invents a subscription percentage — an unmeasurable figure is "Unknown".
///
/// <para>
/// The candidate-facing 15-minute result release is not involved anywhere in this service: reviewer timing is
/// reported for internal monitoring only and never shortens, bypasses or changes that release.
/// </para>
/// </summary>
public sealed class AiCostReportService(
    IServiceScopeFactory scopeFactory,
    IWritingSubscriptionQuotaService claudeQuota,
    ICodexSubscriptionQuotaService codexQuota,
    ISubscriptionAccountPool accountPool,
    ISubscriptionAccountStateProvider accountState,
    IAnthropicCreditProbe creditProbe,
    IAiPipelineOverviewService overview,
    IReviewerPerformanceService reviewerPerformance,
    ICostBreakdownService costBreakdown,
    IEmailSender emailSender,
    TimeProvider clock,
    ILogger<AiCostReportService> logger) : IAiCostReportService
{
    // A mock is two cards; the per-mock figure is derived from the per-card average and labelled as such.
    private const int CardsPerMock = 2;

    public async Task<AiCostReport> BuildAsync(DateTimeOffset periodStart, DateTimeOffset periodEnd, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

        var groups = await AiUsageLedger.LoadGroupsAsync(db, periodStart, periodEnd, null, ct);
        var freshness = await db.AiUsageRecords.AsNoTracking()
            .Where(r => r.CreatedAt < periodEnd)
            .OrderByDescending(r => r.CreatedAt)
            .Select(r => (DateTimeOffset?)r.CreatedAt)
            .FirstOrDefaultAsync(ct) ?? periodStart;

        var providers = await WithCreditCoverageAsync(db, BuildProviders(groups), periodStart, periodEnd, ct);
        var liveVoice = await LiveVoiceAsync(periodStart, periodEnd, ct);
        var liveVoiceUsd = liveVoice.Sum(l => l.CostUsd);
        var gross = providers.Sum(p => p.CostUsd) + liveVoiceUsd;
        var subscriptionEquivalent = groups.Where(g => g.IsSubscription).Sum(g => g.PricedUsd);

        var credits = await CreditLinesAsync(
            db, scope.ServiceProvider.GetService<OetLearner.Api.Services.Rulebook.IAiProviderRegistry>(), ct);
        var promoRemaining = credits.Where(c => c.Kind == AiCreditGrantKinds.ApiCredit)
            .Sum(c => c.RemainingUsd ?? 0m);

        var money = new AiCostReportMoney(
            GrossApiUsd: Math.Round(gross, 4),
            // This day's spend absorbed by credit, never the lifetime figure: the lifetime amount minus a one-day
            // gross is what made "estimated payable" read $0 whatever was really being spent.
            PromoCreditsConsumedUsd: Math.Round(providers.Sum(p => p.CreditCoveredUsd), 4),
            PromoCreditsRemainingUsd: Math.Round(promoRemaining, 4),
            EstimatedPayableUsd: Math.Round(providers.Sum(p => p.PayableUsd) + liveVoiceUsd, 4),
            SubscriptionApiEquivalentUsd: Math.Round(subscriptionEquivalent, 4),
            // Never true today: no provider invoice import exists, so every USD figure is an internal estimate.
            ProviderVerified: false,
            LiveVoiceUsd: Math.Round(liveVoiceUsd, 4));

        var unitCosts = BuildUnitCosts(groups);
        var reviewers = await reviewerPerformance.BuildAsync(periodStart, periodEnd, ct);
        var subscriptions = await SubscriptionLinesAsync(groups, reviewers, ct);
        var entitlements = await EntitlementLinesAsync(credits, ct);
        var comparisons = await ComparisonsAsync(db, periodStart, periodEnd, ct);

        var warnings = new List<string>
        {
            "Every USD figure is an internally tracked estimate (provider-reported tokens x list price) unless stated otherwise. No provider invoice is imported, so nothing here is provider-verified.",
            "Subscription usage is never a charge: those calls show $0 incremental API cost. Any API-equivalent value is a hypothetical saving, not expenditure.",
            "Reviewer subscription dollar figures are INTERNAL ESTIMATED EQUIVALENTS of flat-rate usage. They are never part of cash spend and are never added to it.",
        };

        // The day is still open when the scheduled report runs (23:00 Cairo): say so instead of presenting a partial day as complete.
        if (now < periodEnd)
        {
            warnings.Add($"This period was still open when the report was generated ({now:yyyy-MM-dd HH:mm} UTC of {periodEnd:yyyy-MM-dd HH:mm} UTC). Calls after that time are not included; the next report or a manual run covers them.");
        }

        // OCR, reviewer-token and candidate-Sami monitoring (owner directive 2026-10-17). Each source fails soft: a broken
        // one leaves its section out with a note, it never stops the report from being sent.
        var monitor = scope.ServiceProvider.GetRequiredService<IAiMonitoringService>();
        var reportDay = CairoTime.DayOf(periodStart);
        var monthStart = CairoTime.DayBoundsUtc(new DateOnly(reportDay.Year, reportDay.Month, 1)).StartUtc;
        OcrReportSection? ocr = null;
        ReviewerUsageReport? reviewerUsage = null;
        SamiMonitorReport? sami = null;
        try
        {
            ocr = new OcrReportSection(
                await monitor.BuildOcrAsync("day", periodStart, periodEnd, 300, ct),
                await monitor.BuildOcrAsync("month-to-date", monthStart, periodEnd, 300, ct),
                await monitor.BuildOcrAsync("cumulative", DateTimeOffset.MinValue, periodEnd, 300, ct));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The OCR section of the daily report could not be built.");
            warnings.Add("The Paper-Based OCR section could not be built for this report. Open Admin > Writing > Paper-Based Writing > OCR monitoring.");
        }

        try { reviewerUsage = await monitor.BuildReviewerAsync("day", periodStart, periodEnd, true, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The reviewer usage section of the daily report could not be built.");
            warnings.Add("The reviewer usage section could not be built for this report. Open Admin > AI Pipelines > Reviewer & Sami monitoring.");
        }

        try { sami = await monitor.BuildSamiAsync("day", periodStart, periodEnd, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The Sami section of the daily report could not be built.");
            warnings.Add("The candidate Sami section could not be built for this report. Open Admin > AI Pipelines > Reviewer & Sami monitoring.");
        }

        AiCostControlSection? costControl = null;
        try { costControl = await AiCostControlBuilder.BuildAsync(db, periodStart, periodEnd, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The cost-control section of the daily report could not be built.");
            warnings.Add("The cost-control section (day-over-day, failure reasons, Voyage allowance) could not be built for this report.");
        }

        AiCacheSavingsSection? cacheSavings = null;
        try { cacheSavings = (await monitor.BuildCacheAsync("day", periodStart, periodEnd, ct)).ToSavingsSection(); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The cache-savings section of the daily report could not be built.");
            warnings.Add("The cache-savings section could not be built for this report. Open Admin > AI Pipelines > Monitoring > Cache.");
        }

        var alerts = BuildAlerts(providers, money, subscriptions, reviewers, entitlements, credits);
        foreach (var controlAlert in costControl?.Alerts ?? []) alerts.Add(controlAlert);
        foreach (var monitoringAlert in (ocr?.Day.Alerts ?? []).Concat(reviewerUsage?.Alerts ?? []).Concat(sami?.Alerts ?? []))
            alerts.Add(monitoringAlert.Text);

        var summary = BuildExecutiveSummary(money, providers, subscriptions, reviewers, alerts);
        if (ocr is not null)
        {
            summary.Insert(summary.Count - 1,
                $"Paper-Based OCR (today): {ocr.Day.Submissions} submission(s), {ocr.Day.Reads} read(s), {ocr.Day.SuccessPct?.ToString("0.#") ?? "Unknown"}% success, OCR cost ${ocr.Day.CostUsd:0.0000} (${ocr.Day.CostPerSubmissionUsd?.ToString("0.0000") ?? "Unknown"} per submission).");
        }

        if (reviewerUsage is not null)
        {
            summary.Insert(summary.Count - 1,
                $"Reviewer usage (today): {reviewerUsage.Reviews} review(s), {reviewerUsage.InputTokens:N0} input / {reviewerUsage.OutputTokens:N0} output tokens; cash ${reviewerUsage.CashUsd:0.0000}; subscription internal estimate (NOT cash) ${reviewerUsage.SubscriptionEquivalentUsd:0.0000}.");
        }

        if (sami is not null)
        {
            summary.Insert(summary.Count - 1,
                $"Candidate Sami (today): {sami.Requests} request(s), {sami.Failures} failed, failover rate {sami.FallbackPct?.ToString("0.#") ?? "Unknown"}% ({sami.FallbackActivations} failover(s)), {sami.Throttled} throttled; primary {sami.ConfiguredPrimary ?? "Unknown"}, fallback {sami.ConfiguredFallback ?? "none"}.");
        }

        return new AiCostReport(
            PeriodLabel: CairoTime.Label(CairoTime.DayOf(periodStart)),
            PeriodStart: periodStart,
            PeriodEnd: periodEnd,
            TimeZone: CairoTime.Name,
            GeneratedAt: now,
            DataFreshnessAt: freshness,
            Money: money,
            Providers: providers,
            UnitCosts: unitCosts,
            Subscriptions: subscriptions,
            ReviewerPerformance: reviewers,
            LiveVoice: liveVoice,
            Entitlements: entitlements,
            Comparisons: comparisons,
            ExecutiveSummary: summary,
            Alerts: alerts,
            Warnings: warnings,
            Ocr: ocr,
            ReviewerUsage: reviewerUsage,
            Sami: sami,
            CostControl: costControl,
            CacheSavings: cacheSavings);
    }

    // Section A: API cost by provider
    private static List<AiCostReportProviderLine> BuildProviders(List<AiUsageGroup> groups) =>
        groups
            .GroupBy(g => g.ProviderId, StringComparer.Ordinal)
            .Select(g => new AiCostReportProviderLine(
                ProviderId: g.Key,
                Calls: g.Sum(x => x.Calls),
                Successes: g.Sum(x => x.Successes),
                Failures: g.Sum(x => x.Failures),
                Retries: g.Sum(x => x.Retries),
                PromptTokens: g.Sum(x => x.PromptTokens + x.CacheWriteTokens + x.CacheReadTokens),
                CompletionTokens: g.Sum(x => x.CompletionTokens),
                CostUsd: Math.Round(g.Sum(x => x.IncrementalApiUsd), 4)))
            .OrderByDescending(p => p.CostUsd)
            .ThenByDescending(p => p.Calls)
            .ToList();

    // Section C: average cost per deliverable
    private static List<AiCostReportUnitCost> BuildUnitCosts(List<AiUsageGroup> groups)
    {
        static (decimal Cost, long Successes) Bucket(IEnumerable<AiUsageGroup> gs, params string[] buckets)
            => (gs.Where(g => buckets.Contains(AiUsageStageBuckets.For(g.FeatureCode))).Sum(g => g.IncrementalApiUsd),
                gs.Where(g => buckets.Contains(AiUsageStageBuckets.For(g.FeatureCode))).Sum(g => g.Successes));

        static AiCostReportUnitCost Line(string label, decimal cost, long count, string note)
            => new(label, count, Math.Round(cost, 4), count > 0 ? Math.Round(cost / count, 4) : null, note);

        var writing = Bucket(groups, AiUsageStageBuckets.WritingGrade);
        var speaking = Bucket(groups, AiUsageStageBuckets.SpeakingGrade, AiUsageStageBuckets.SpeakingAudio);
        var review = Bucket(groups, AiUsageStageBuckets.WritingReview, AiUsageStageBuckets.SpeakingReview);

        var perCard = speaking.Successes > 0 ? speaking.Cost / speaking.Successes : (decimal?)null;
        return
        [
            Line("Average API cost per successful Writing letter", writing.Cost, writing.Successes,
                "Everything the Writing grading chain spent in the period, over its successes."),
            Line("Average API cost per Speaking card", speaking.Cost, speaking.Successes,
                "Text grade plus the acoustic/audio model, over the graded cards."),
            new AiCostReportUnitCost(
                "Average API cost per full two-card Speaking Mock",
                CardsPerMock,
                perCard is { } pc ? Math.Round(pc * CardsPerMock, 4) : 0m,
                perCard is { } pc2 ? Math.Round(pc2 * CardsPerMock, 4) : null,
                "Derived as 2 x the average per card; labelled as an estimate, not a measured mock."),
            Line("Average API cost per reviewer run", review.Cost, review.Successes,
                "Writing and Speaking reviews combined."),
        ];
    }

    // Section C: live voice sessions
    // Priced by the same service as the AI Pipelines page (connected minutes x owner rate, or reported tokens), so the
    // daily report and the page cannot disagree. Live-voice audio never flows through AiUsageRecord.
    private async Task<List<AiCostReportLiveVoiceLine>> LiveVoiceAsync(
        DateTimeOffset start, DateTimeOffset end, CancellationToken ct)
    {
        var live = await costBreakdown.LiveVoiceCostAsync(start, end, ct);
        return live.Component.Rows
            .Select(r => new AiCostReportLiveVoiceLine(r.ProviderId, r.Requests, r.Minutes ?? 0, r.CostUsd, r.Basis))
            .OrderByDescending(x => x.CostUsd).ThenByDescending(x => x.Sessions)
            .ToList();
    }

    // Promotional-credit coverage, per provider, for this period only
    private static async Task<List<AiCostReportProviderLine>> WithCreditCoverageAsync(
        LearnerDbContext db, List<AiCostReportProviderLine> providers, DateTimeOffset start, DateTimeOffset end, CancellationToken ct)
    {
        var grants = await db.AiCreditGrants.AsNoTracking()
            .Where(g => g.Kind == AiCreditGrantKinds.ApiCredit)
            .ToListAsync(ct);
        var result = new List<AiCostReportProviderLine>(providers.Count);
        foreach (var p in providers)
        {
            // Each grant covers only the usage inside its own window (AiCreditCalculator), so a renewed grant that overlaps an
            // older one can never pay for, or be charged with, the same call twice.
            var pool = await AiCreditCalculator.CoveredInPeriodAsync(
                db, grants.Where(g => string.Equals(g.ProviderCode, p.ProviderId, StringComparison.OrdinalIgnoreCase)),
                p.ProviderId, start, end, ct);

            var covered = Math.Min(p.CostUsd, pool);
            result.Add(p with { CreditCoveredUsd = Math.Round(covered, 4), PayableUsd = Math.Round(p.CostUsd - covered, 4) });
        }

        return result;
    }

    // Section B: subscription usage (never a charge)
    private async Task<List<AiCostReportSubscriptionLine>> SubscriptionLinesAsync(
        List<AiUsageGroup> groups, IReadOnlyList<ReviewerPerformance> reviewers, CancellationToken ct)
    {
        var lines = new List<AiCostReportSubscriptionLine>();

        // Claude Max: the sidecar's own counters; "Unknown" when the sidecar gives nothing.
        try
        {
            var snapshot = await claudeQuota.GetSnapshotAsync(ct);
            var plan = await ClaudePlanLabelAsync(ct);
            // Real counts from the usage ledger (every Claude Max route), not a placeholder zero.
            var max = groups.Where(g => SubscriptionAccountGroups.GroupOf(g.ProviderId) == SubscriptionAccountGroups.ClaudeMax).ToList();
            lines.Add(new AiCostReportSubscriptionLine(
                Name: "Claude Max subscription",
                Plan: plan,
                Source: snapshot.Source,
                Requests: max.Sum(g => g.Calls),
                Successes: max.Sum(g => g.Successes),
                Failures: max.Sum(g => g.Failures),
                WindowPct: snapshot.UtilizationPct,
                RemainingPct: snapshot.UtilizationPct is { } u ? Math.Round(100.0 - u, 1) : null,
                ResetsAt: snapshot.ResetsAt,
                ApiFallbacks: 0,
                ApiFallbackSpendUsd: 0m,
                Note: snapshot.Source == "unknown"
                    ? "Usage percentage unavailable (sidecar down). Shown as Unknown rather than invented."
                    : "Percentage is our own sidecar's counter, not a provider-reported figure."));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Claude Max snapshot unavailable for the report.");
        }

        // ChatGPT/Codex: the reviewer subscription; requests/success/failure and fallbacks come from reviewer rows.
        try
        {
            var snapshot = await codexQuota.GetSnapshotAsync(ct);
            var codex = reviewers.FirstOrDefault(r => r.AssessmentType == AiReviewerRunTypes.Writing);
            var speaking = reviewers.FirstOrDefault(r => r.AssessmentType == AiReviewerRunTypes.Speaking);
            var fallbacks = (codex?.ApiFallbacks ?? 0) + (speaking?.ApiFallbacks ?? 0);
            var fallbackSpend = (codex?.ApiFallbackSpendUsd ?? 0m) + (speaking?.ApiFallbackSpendUsd ?? 0m);
            lines.Add(new AiCostReportSubscriptionLine(
                Name: "ChatGPT/Codex subscription",
                Plan: "Codex (reviewer subscription)",
                Source: snapshot.Source,
                Requests: (codex?.CodexRuns ?? 0) + (speaking?.CodexRuns ?? 0),
                Successes: (codex?.CodexSuccess ?? 0) + (speaking?.CodexSuccess ?? 0),
                Failures: (codex?.CodexFailure ?? 0) + (speaking?.CodexFailure ?? 0),
                WindowPct: snapshot.UtilizationPct,
                RemainingPct: snapshot.UtilizationPct is { } cu ? Math.Round(100.0 - cu, 1) : null,
                ResetsAt: snapshot.WeekStartedAt,
                ApiFallbacks: fallbacks,
                ApiFallbackSpendUsd: Math.Round(fallbackSpend, 4),
                Note: snapshot.Source == "unknown"
                    ? "Usage percentage unavailable (sidecar down). Shown as Unknown rather than invented."
                    : "Percentage is our own sidecar's counter, not a provider-reported figure."));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Codex snapshot unavailable for the report.");
        }

        return lines;
    }

    /// <summary>The Max plan label (20x) read from the seeded account name; "Unknown" when it cannot be read.</summary>
    private async Task<string> ClaudePlanLabelAsync(CancellationToken ct)
    {
        try
        {
            await accountPool.RefreshAsync(accountState, ct);
            var name = accountPool.Accounts
                .Where(a => a.Group == SubscriptionAccountGroups.ClaudeMax)
                .Select(a => a.Name)
                .FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
            if (string.IsNullOrWhiteSpace(name)) return "Unknown";
            if (name.Contains("20x", StringComparison.OrdinalIgnoreCase)) return "Max 20x";
            return "Unknown";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Max plan label could not be read.");
            return "Unknown";
        }
    }

    // Section D: credits & entitlements
    // The live grant per provider comes from AiCreditCalculator, the same calculator the guard, the admin balance and the
    // Command Centre use, so every surface shows one number. Superseded or expired grants are history, never added in.
    private async Task<List<AiCostReportEntitlementLine>> CreditLinesAsync(
        LearnerDbContext db, OetLearner.Api.Services.Rulebook.IAiProviderRegistry? registry, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var lines = new List<AiCostReportEntitlementLine>();

        foreach (var kind in new[] { AiCreditGrantKinds.ApiCredit, AiCreditGrantKinds.SessionCredit })
        {
            var balances = await AiCreditCalculator.ComputeAsync(db, kind, now, ct);
            var live = balances.Where(b => b.Window.Current && !b.Window.Expired).ToList();
            var isApi = kind == AiCreditGrantKinds.ApiCredit;
            var headline = live.FirstOrDefault(b => string.Equals(b.Grant.ProviderCode,
                                   OetLearner.Api.Services.TunableConfig.Tunables.AiCreditGuardProviderCode.Value, StringComparison.OrdinalIgnoreCase))
                           ?? live.FirstOrDefault();
            var next = live.Where(b => b.Grant.ExpiresAt is not null).Select(b => b.Grant.ExpiresAt!.Value)
                .OrderBy(x => x).Cast<DateTimeOffset?>().FirstOrDefault();
            var renewal = live.Where(b => b.Grant.RenewalMonths is not null).Select(b => b.Grant.RenewalMonths!.Value)
                .DefaultIfEmpty(0).Max();
            var anchored = headline?.Basis == AiCreditBasis.ConsoleAnchored;
            var fingerprint = isApi && headline is not null
                ? await AiCreditCalculator.KeyFingerprintAsync(registry, headline.Grant.ProviderCode, ct)
                : null;
            // How old the balance is travels in the note: the report line carries no grant creation time.
            var verified = isApi && headline is not null ? " " + VerifiedSentence(headline, now) : string.Empty;

            lines.Add(new AiCostReportEntitlementLine(
                Kind: kind,
                Label: isApi ? "API credits" : "Cloud Session Credits",
                AllocatedUsd: Math.Round(live.Sum(b => b.Grant.GrantUsd), 2),
                ConsumedUsd: Math.Round(live.Sum(b => b.SpentUsd), 4),
                RemainingUsd: live.Count == 0 ? null : Math.Round(live.Sum(b => b.RemainingUsd), 4),
                NextRenewalOrExpiryAt: next,
                RenewalMonths: renewal == 0 ? null : renewal,
                VerificationNote: (!isApi
                    ? "Kept separate from API credits and never summed with them. Not reduced by API spend."
                    : anchored
                        ? $"Anchored on the Claude Console reading of ${headline!.ConsoleBalanceUsd:0.00} recorded at {headline.ConsoleBalanceAt:yyyy-MM-dd HH:mm} UTC, minus the usage the platform recorded since. Provider-confirmed only at that instant; later usage is an estimate."
                        : "LEDGER ESTIMATE: the grant minus usage counted once inside the grant's own window. Not Console-verified: Anthropic exposes no balance API, so record a Console reading on the grant to anchor it. A renewal/expiry date is an expectation, never a confirmed issue.") + verified,
                AsOf: now,
                Basis: headline?.Basis ?? AiCreditBasis.LedgerEstimate,
                GrantId: headline?.Grant.Id,
                Organization: headline?.Grant.ConsoleOrganization,
                Project: headline?.Grant.ConsoleProject,
                ConsoleGrantRef: headline?.Grant.ConsoleGrantRef,
                KeyFingerprint: fingerprint,
                ConsoleBalanceUsd: headline?.Grant.ConsoleBalanceUsd,
                ConsoleBalanceAt: headline?.Grant.ConsoleBalanceAt,
                CoveredUsd: Math.Round(live.Sum(b => b.CoveredUsd), 4),
                UncoveredUsd: Math.Round(live.Sum(b => b.UncoveredUsd), 4),
                ForfeitedUsd: Math.Round(balances.Where(b => !b.Window.Current || b.Window.Expired).Sum(b => b.ForfeitedUsd), 4),
                OverlappingGrants: balances.Count(b => b.Window.Superseded),
                GrantStartsAt: headline?.Grant.StartsAt));
        }

        return lines;
    }

    private const string LastVerifiedMarker = "Last verified ";
    private const string StaleMarker = " STALE: ";

    /// <summary>When the live balance was last verified and how old that is, with a STALE flag past ai.credit_guard_console_max_age_hours
    /// (the same rule the runtime guard and the credits card use).</summary>
    private static string VerifiedSentence(AiCreditBalance b, DateTimeOffset now)
    {
        var max = OetLearner.Api.Services.TunableConfig.Tunables.AiCreditGuardConsoleMaxAgeHours.Value;
        var (verifiedAt, age, stale) = AiCreditGuard.ReadingAge(b.Basis, b.Grant.ConsoleBalanceAt, b.Grant.CreatedAt, now, max);
        var source = b.Basis == AiCreditBasis.ConsoleAnchored ? "Console reading" : "grant entry, no Console reading";
        return $"{LastVerifiedMarker}{UtcInstant(verifiedAt, "unknown")} ({age.ToString("0", CultureInfo.InvariantCulture)} h ago, {source})."
            + (stale ? $"{StaleMarker}older than {max} h; record a fresh Console reading." : string.Empty);
    }

    /// <summary>The "Last verified ..." sentence of an API-credit line, or null when the line carries none.</summary>
    private static string? VerifiedText(AiCostReportEntitlementLine e)
    {
        var i = e.VerificationNote.IndexOf(LastVerifiedMarker, StringComparison.Ordinal);
        return i < 0 ? null : e.VerificationNote[i..];
    }

    /// <summary>A grant instant to the minute in UTC. Never a bare date: a grant window is a timestamp (owner decision A3).</summary>
    private static string UtcInstant(DateTimeOffset? value, string fallback)
        => value is { } v ? v.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC" : fallback;

    private async Task<List<AiCostReportEntitlementLine>> EntitlementLinesAsync(
        IReadOnlyList<AiCostReportEntitlementLine> credits, CancellationToken ct)
    {
        // The probe result is attached as an extra line so the email states the live availability, not just the ledger.
        var lines = credits.ToList();
        try
        {
            var probe = await creditProbe.ProbeAsync(force: false, ct);
            lines.Add(new AiCostReportEntitlementLine(
                Kind: "probe",
                Label: "Anthropic credit probe",
                AllocatedUsd: 0m,
                ConsumedUsd: 0m,
                RemainingUsd: null,
                NextRenewalOrExpiryAt: null,
                RenewalMonths: null,
                VerificationNote: probe.Status switch
                {
                    AnthropicCreditStatus.Available => "A minimal request was accepted: the account has usable credit. Availability only, not a balance.",
                    AnthropicCreditStatus.Exhausted => "Anthropic reported the credit balance is too low.",
                    AnthropicCreditStatus.KeyInvalid => "The stored Anthropic key was rejected.",
                    AnthropicCreditStatus.KeyMissing => "No Anthropic key is configured.",
                    AnthropicCreditStatus.RateLimited => "Throttled; credit state unknown.",
                    AnthropicCreditStatus.Unreachable => "The probe could not reach Anthropic; credit state unknown.",
                    _ => "Not probed.",
                }));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Credit probe unavailable for the report.");
        }

        return lines;
    }

    // Comparisons: the period vs the trailing 7 and 30 days
    private static async Task<List<AiCostReportComparison>> ComparisonsAsync(
        LearnerDbContext db, DateTimeOffset periodStart, DateTimeOffset periodEnd, CancellationToken ct)
    {
        var result = new List<AiCostReportComparison>();
        foreach (var (label, days) in new[] { ("Last 7 days", 7), ("Last 30 days", 30) })
        {
            var from = periodEnd.AddDays(-days);
            var groups = await AiUsageLedger.LoadGroupsAsync(db, from, periodEnd, null, ct);
            result.Add(new AiCostReportComparison(
                label,
                Math.Round(groups.Sum(g => g.IncrementalApiUsd), 4),
                groups.Sum(g => g.Calls),
                groups.Sum(g => g.Failures)));
        }

        return result;
    }

    // Alerts
    private static List<string> BuildAlerts(
        IReadOnlyList<AiCostReportProviderLine> providers,
        AiCostReportMoney money,
        IReadOnlyList<AiCostReportSubscriptionLine> subscriptions,
        IReadOnlyList<ReviewerPerformance> reviewers,
        IReadOnlyList<AiCostReportEntitlementLine> entitlements,
        IReadOnlyList<AiCostReportEntitlementLine> credits)
    {
        var alerts = new List<string>();

        foreach (var provider in providers.Where(p => p.Calls >= OetLearner.Api.Services.TunableConfig.Tunables.AiLeftReportFailingProviderMinCalls.Value && p.Failures * 100.0 / p.Calls >= OetLearner.Api.Services.TunableConfig.Tunables.AiLeftReportFailingProviderPct.Value))
        {
            alerts.Add($"High failure rate on {provider.ProviderId}: {provider.Failures}/{provider.Calls} calls failed ({provider.Failures * 100.0 / provider.Calls:0.#}%).");
        }

        var api = credits.FirstOrDefault(c => c.Kind == AiCreditGrantKinds.ApiCredit);
        if (api is null || api.AllocatedUsd <= 0)
        {
            alerts.Add("No API credit allocation is recorded, so the paid Anthropic API credit cannot be verified. The runtime guard demotes the paid API behind Claude Max until a grant is entered.");
        }
        else if (api.RemainingUsd is { } remaining && remaining <= (decimal)OetLearner.Api.Services.TunableConfig.Tunables.AiCreditGuardReserveUsd.Value)
        {
            alerts.Add($"Anthropic API credit is low: ${remaining:0.00} remaining of ${api.AllocatedUsd:0.00}. The guard demotes the paid API behind Claude Max at or below ${OetLearner.Api.Services.TunableConfig.Tunables.AiCreditGuardReserveUsd.Value:0.##} and drops it at or below ${OetLearner.Api.Services.TunableConfig.Tunables.AiCreditGuardFloorUsd.Value:0.##}.");
        }

        if (api is not null && VerifiedText(api) is { } verifiedText && verifiedText.Contains(StaleMarker, StringComparison.Ordinal))
        {
            alerts.Add($"The Anthropic API credit balance is stale. {verifiedText}");
        }

        if (api?.NextRenewalOrExpiryAt is { } expiry && expiry <= DateTimeOffset.UtcNow)
        {
            alerts.Add($"The expected API-credit renewal/expiry date ({expiry:yyyy-MM-dd}) has passed. Confirm the new allocation in Anthropic Console and record it; the balance is unconfirmed until then.");
        }

        var probeLine = entitlements.FirstOrDefault(e => e.Kind == "probe");
        if (probeLine is not null && probeLine.VerificationNote.Contains("too low", StringComparison.OrdinalIgnoreCase))
        {
            alerts.Add("The Anthropic credit probe reports the credit balance is too low: paid API calls will fail over to Claude Max and then Gemini.");
        }

        foreach (var subscription in subscriptions.Where(s => s.ApiFallbacks > 0))
        {
            alerts.Add($"{subscription.Name}: {subscription.ApiFallbacks} review(s) fell back to the paid API (${subscription.ApiFallbackSpendUsd:0.0000} of paid fallback spend).");
        }

        foreach (var reviewer in reviewers.Where(r => r.CodexFailurePct is >= 25.0))
        {
            alerts.Add($"Codex reviewer failures are high for {reviewer.AssessmentType}: {reviewer.CodexFailure}/{reviewer.CodexRuns} ({reviewer.CodexFailurePct:0.#}%). Check the recorded fallback reasons.");
        }

        if (money.EstimatedPayableUsd > 0m && money.PromoCreditsRemainingUsd <= 0m)
        {
            alerts.Add($"Estimated out-of-pocket API expenditure of ${money.EstimatedPayableUsd:0.00} with no remaining API credit. Spending is now pay-as-you-go.");
        }

        return alerts;
    }

    private static List<string> BuildExecutiveSummary(
        AiCostReportMoney money,
        IReadOnlyList<AiCostReportProviderLine> providers,
        IReadOnlyList<AiCostReportSubscriptionLine> subscriptions,
        IReadOnlyList<ReviewerPerformance> reviewers,
        IReadOnlyList<string> alerts)
    {
        var summary = new List<string>
        {
            $"Gross API cost for the period: ${money.GrossApiUsd:0.0000} (estimated, not provider-verified).",
            $"Promotional/API credits consumed: ${money.PromoCreditsConsumedUsd:0.0000}; remaining: ${money.PromoCreditsRemainingUsd:0.0000}.",
            $"Estimated net out-of-pocket expenditure: ${money.EstimatedPayableUsd:0.0000}.",
            $"Subscription API-equivalent value (a hypothetical saving, not expenditure): ${money.SubscriptionApiEquivalentUsd:0.0000}.",
        };

        if (providers.Count > 0)
        {
            var top = providers[0];
            summary.Add($"Largest provider: {top.ProviderId} at ${top.CostUsd:0.0000} across {top.Calls} calls.");
        }
        else
        {
            summary.Add("No paid API calls were recorded in the period.");
        }

        foreach (var subscription in subscriptions)
        {
            var pct = subscription.WindowPct is { } p ? $"{p:0.#}%" : "Unknown";
            summary.Add($"{subscription.Name}: {pct} of its measurable window used (source: {subscription.Source}).");
        }

        foreach (var reviewer in reviewers)
        {
            summary.Add($"{reviewer.AssessmentType} reviewer: {reviewer.TotalRuns} run(s), {reviewer.SuccessPct?.ToString("0.#") ?? "Unknown"}% success, average adjustment {reviewer.AvgAdjustment?.ToString("0.00") ?? "Unknown"}.");
        }

        summary.Add(alerts.Count == 0 ? "No cost, quota, failure or fallback alerts." : $"{alerts.Count} alert(s) require attention.");
        return summary;
    }

    // Settings
    public async Task<AiCostReportSettings> GetSettingsAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var row = await db.AiCostReportSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == "default", ct);
        if (row is not null) return row;

        // First read: return the defaults without writing (the writer creates the row on first save).
        return new AiCostReportSettings
        {
            Id = "default",
            Enabled = true,
            SendHourCairo = AiCostReportDefaults.SendHourCairo,
            RecipientsJson = AiCostReportDefaults.RecipientsJson(),
            UpdatedAt = clock.GetUtcNow(),
        };
    }

    public async Task<AiCostReportSettings> SaveSettingsAsync(
        bool enabled, int sendHourCairo, int sendMinuteCairo, IReadOnlyList<string> recipients, string? adminId, CancellationToken ct)
    {
        if (sendHourCairo is < 0 or > 23)
            throw new ArgumentOutOfRangeException(nameof(sendHourCairo), "The send hour must be between 0 and 23 (Africa/Cairo).");
        if (sendMinuteCairo is < 0 or > 59)
            throw new ArgumentOutOfRangeException(nameof(sendMinuteCairo), "The send minute must be between 0 and 59 (Africa/Cairo).");
        var clean = CleanRecipients(recipients);
        if (clean.Count == 0)
            throw new ArgumentException("At least one recipient is required.", nameof(recipients));

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var row = await db.AiCostReportSettings.FirstOrDefaultAsync(s => s.Id == "default", ct);
        if (row is null)
        {
            row = new AiCostReportSettings { Id = "default" };
            db.AiCostReportSettings.Add(row);
        }

        row.Enabled = enabled;
        row.SendHourCairo = sendHourCairo;
        row.SendMinuteCairo = sendMinuteCairo;
        row.RecipientsJson = JsonSerializer.Serialize(clean);
        row.UpdatedAt = clock.GetUtcNow();
        row.UpdatedByAdminId = adminId;
        await db.SaveChangesAsync(ct);
        return row;
    }

    public IReadOnlyList<string> RecipientsOf(AiCostReportSettings settings)
    {
        var parsed = ParseRecipients(settings.RecipientsJson);
        return parsed.Count > 0 ? parsed : AiCostReportDefaults.Recipients;
    }

    private static List<string> ParseRecipients(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return CleanRecipients(JsonSerializer.Deserialize<List<string>>(json) ?? []); }
        catch (JsonException) { return []; }
    }

    private static List<string> CleanRecipients(IReadOnlyList<string> recipients) =>
        recipients
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(r => r.Trim())
            .Where(r => r.Contains('@', StringComparison.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    // Generate / send
    public async Task<AiCostReportRun> GenerateAsync(string trigger, string? requestedByAdminId, CancellationToken ct)
    {
        // The report covers the SAME Cairo calendar day (00:00 up to the reporting cutoff ~23:59).
        // Late-arriving rows are picked up by the freshness window of later runs/reports.
        var today = CairoTime.DayOf(clock.GetUtcNow());
        var (start, end) = CairoTime.DayBoundsUtc(today);
        return await GenerateForPeriodAsync(start, end, trigger, requestedByAdminId, ct);
    }

    private async Task<AiCostReportRun> GenerateForPeriodAsync(
        DateTimeOffset start, DateTimeOffset end, string trigger, string? requestedByAdminId, CancellationToken ct)
    {
        var report = await BuildAsync(start, end, ct);
        var run = new AiCostReportRun
        {
            Id = Guid.NewGuid().ToString("N"),
            PeriodStart = report.PeriodStart,
            PeriodEnd = report.PeriodEnd,
            PeriodLabel = report.PeriodLabel,
            GeneratedAt = report.GeneratedAt,
            DataFreshnessAt = report.DataFreshnessAt,
            Status = AiCostReportStatuses.Succeeded,
            Trigger = trigger,
            RequestedByAdminId = requestedByAdminId,
            SummaryJson = JsonSerializer.Serialize(report, AiCostReportJson.Options),
            AlertsJson = JsonSerializer.Serialize(report.Alerts),
            Pdf = TryRender(() => RenderPdf(report), "PDF"),
            Csv = TryRender(() => RenderCsv(report), "CSV"),
        };

        if (run.Pdf is null || run.Csv is null)
        {
            run.Status = AiCostReportStatuses.Partial;
            run.Error = "One or more attachments could not be rendered.";
        }

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        db.AiCostReportRuns.Add(run);
        await db.SaveChangesAsync(ct);
        return run;
    }

    private byte[]? TryRender(Func<byte[]> render, string what)
    {
        try { return render(); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "The AI cost report {What} could not be rendered.", what);
            return null;
        }
    }

    public async Task<IReadOnlyList<AiCostReportDelivery>> SendAsync(
        string reportRunId, IReadOnlyList<string> recipients, CancellationToken ct)
    {
        var clean = CleanRecipients(recipients);
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var run = await db.AiCostReportRuns.FirstOrDefaultAsync(r => r.Id == reportRunId, ct)
                  ?? throw new InvalidOperationException($"Report run '{reportRunId}' does not exist.");

        var report = DeserializeSummary(run) ?? await BuildAsync(run.PeriodStart, run.PeriodEnd, ct);
        var html = RenderEmailHtml(report);
        var subject = $"Daily AI Cost & Usage Report - {report.PeriodLabel}";
        var text = string.Join(Environment.NewLine, report.ExecutiveSummary.Concat(report.Alerts.Select(a => $"ALERT: {a}")));

        var attachments = new List<EmailAttachment>();
        if (run.Pdf is { Length: > 0 }) attachments.Add(new EmailAttachment($"ai-cost-report-{report.PeriodLabel.Split(' ')[0]}.pdf", "application/pdf", run.Pdf));
        if (run.Csv is { Length: > 0 }) attachments.Add(new EmailAttachment($"ai-cost-report-{report.PeriodLabel.Split(' ')[0]}.csv", "text/csv", run.Csv));

        var deliveries = new List<AiCostReportDelivery>();
        foreach (var recipient in clean)
        {
            var delivery = new AiCostReportDelivery
            {
                Id = Guid.NewGuid().ToString("N"),
                ReportRunId = run.Id,
                Recipient = recipient,
                Status = AiCostReportDeliveryStatuses.Failed,
                Provider = "smtp/brevo",
                AttemptedAt = clock.GetUtcNow(),
            };

            try
            {
                // Each recipient is sent independently: one failure never stops the other.
                await emailSender.SendAsync(new EmailMessage(
                    To: recipient,
                    Subject: subject,
                    TextBody: text,
                    HtmlBody: html,
                    Attachments: attachments.Count > 0 ? attachments : null,
                    Category: "ai_cost_report",
                    EventKey: $"ai_cost_report:{run.PeriodLabel}"), ct);
                delivery.Status = AiCostReportDeliveryStatuses.Sent;
                delivery.CompletedAt = clock.GetUtcNow();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                delivery.ErrorCode = ex.GetType().Name;
                delivery.ErrorMessage = Truncate(ex.Message, 512);
                delivery.CompletedAt = clock.GetUtcNow();
                logger.LogWarning(ex, "Daily AI cost report delivery to {Recipient} failed.", recipient);
            }

            deliveries.Add(delivery);
        }

        db.AiCostReportDeliveries.AddRange(deliveries);
        if (deliveries.All(d => d.Status == AiCostReportDeliveryStatuses.Failed))
        {
            run.Status = AiCostReportStatuses.Failed;
            run.Error = "Every recipient delivery failed.";
        }

        await db.SaveChangesAsync(ct);
        return deliveries;
    }

    public async Task<AiCostReportRun> GenerateAndSendAsync(
        string trigger, string? requestedByAdminId, IReadOnlyList<string>? recipients, CancellationToken ct)
    {
        var run = await GenerateAsync(trigger, requestedByAdminId, ct);
        var settings = await GetSettingsAsync(ct);
        var targets = recipients is { Count: > 0 } ? recipients : RecipientsOf(settings);
        await SendAsync(run.Id, targets, ct);
        return run;
    }

    private static AiCostReport? DeserializeSummary(AiCostReportRun run)
    {
        if (string.IsNullOrWhiteSpace(run.SummaryJson)) return null;
        // Any read failure falls back to rebuilding the report, so a stored payload written by an older shape can
        // never stop a resend.
        try { return JsonSerializer.Deserialize<AiCostReport>(run.SummaryJson, AiCostReportJson.Options); }
        catch (Exception ex) when (ex is JsonException or NotSupportedException) { return null; }
    }

    private static string Truncate(string value, int max)
        => value.Length <= max ? value : value[..max];

    // Rendering
    public string RenderEmailHtml(AiCostReport report)
    {
        var sb = new StringBuilder();
        sb.Append("<div style=\"font-family:Arial,Helvetica,sans-serif;color:#1f2937;font-size:14px;line-height:1.5\">");
        sb.Append($"<h2 style=\"color:#5b21b6;margin:0 0 4px\">Daily AI Cost &amp; Usage Report</h2>");
        sb.Append($"<p style=\"margin:0 0 12px;color:#6b7280;font-size:12px\">Period <strong>{Esc(report.PeriodLabel)}</strong> &middot; timezone {Esc(report.TimeZone)} &middot; generated {report.GeneratedAt:yyyy-MM-dd HH:mm} UTC &middot; data as of {report.DataFreshnessAt:yyyy-MM-dd HH:mm} UTC</p>");

        if (report.Alerts.Count > 0)
        {
            sb.Append("<div style=\"border:1px solid #f59e0b;background:#fffbeb;border-radius:8px;padding:10px 12px;margin-bottom:12px\">");
            sb.Append("<strong style=\"color:#b45309\">Alerts</strong><ul style=\"margin:6px 0 0 18px;padding:0\">");
            foreach (var alert in report.Alerts) sb.Append($"<li>{Esc(alert)}</li>");
            sb.Append("</ul></div>");
        }

        sb.Append("<h3 style=\"color:#5b21b6\">Executive summary</h3><ul style=\"margin:0 0 12px 18px;padding:0\">");
        foreach (var line in report.ExecutiveSummary) sb.Append($"<li>{Esc(line)}</li>");
        sb.Append("</ul>");

        AppendEmailTable(sb, AiCostReportSections.CashVersusSubscription(report));

        sb.Append("<h3 style=\"color:#5b21b6\">Section A - API financial report (USD)</h3>");
        sb.Append(Table(
            ["Provider", "Calls", "Success", "Failed", "Retries", "Cost (USD)", "Covered by credit", "Payable"],
            report.Providers.Select(p => new[]
            {
                p.ProviderId, p.Calls.ToString(CultureInfo.InvariantCulture), p.Successes.ToString(CultureInfo.InvariantCulture),
                p.Failures.ToString(CultureInfo.InvariantCulture), p.Retries.ToString(CultureInfo.InvariantCulture),
                p.CostUsd.ToString("0.0000", CultureInfo.InvariantCulture),
                p.CreditCoveredUsd.ToString("0.0000", CultureInfo.InvariantCulture), p.PayableUsd.ToString("0.0000", CultureInfo.InvariantCulture),
            }).ToList()));
        sb.Append($"<p style=\"font-size:12px\">Gross (incl. live voice ${report.Money.LiveVoiceUsd:0.0000}) <strong>${report.Money.GrossApiUsd:0.0000}</strong> &middot; credits consumed today <strong>${report.Money.PromoCreditsConsumedUsd:0.0000}</strong> &middot; credits remaining <strong>${report.Money.PromoCreditsRemainingUsd:0.0000}</strong> &middot; estimated payable <strong>${report.Money.EstimatedPayableUsd:0.0000}</strong> &middot; provider-verified: <strong>No</strong></p>");

        sb.Append("<h3 style=\"color:#5b21b6\">Section B - Subscription usage (%)</h3>");
        sb.Append(Table(
            ["Subscription", "Plan", "Requests", "Success", "Failed", "Window %", "Remaining %", "Fallbacks", "Fallback cost (USD)"],
            report.Subscriptions.Select(s => new[]
            {
                s.Name, s.Plan, s.Requests.ToString(CultureInfo.InvariantCulture), s.Successes.ToString(CultureInfo.InvariantCulture),
                s.Failures.ToString(CultureInfo.InvariantCulture), s.WindowPct?.ToString("0.#") ?? "Unknown",
                s.RemainingPct?.ToString("0.#") ?? "Unknown", s.ApiFallbacks.ToString(CultureInfo.InvariantCulture),
                s.ApiFallbackSpendUsd.ToString("0.0000", CultureInfo.InvariantCulture),
            }).ToList()));

        sb.Append("<h3 style=\"color:#5b21b6\">Section C - Pipeline performance</h3>");
        sb.Append(Table(
            ["Metric", "Count", "Total (USD)", "Average (USD)", "Note"],
            report.UnitCosts.Select(u => new[]
            {
                u.Label, u.Count.ToString(CultureInfo.InvariantCulture), u.TotalUsd.ToString("0.0000", CultureInfo.InvariantCulture),
                u.AvgUsd?.ToString("0.0000") ?? "Unknown", u.Note,
            }).ToList()));
        if (report.ReviewerPerformance.Count > 0)
        {
            sb.Append(Table(
                ["Reviewer", "Unique", "Runs", "Success %", "Codex success %", "Fallback %", "Avg ms", "P95 ms", "Avg adjustment"],
                report.ReviewerPerformance.Select(r => new[]
                {
                    r.AssessmentType, r.UniqueSubmissions.ToString(CultureInfo.InvariantCulture), r.TotalRuns.ToString(CultureInfo.InvariantCulture),
                    r.SuccessPct?.ToString("0.#") ?? "Unknown", r.CodexSuccessPct?.ToString("0.#") ?? "Unknown",
                    r.ApiFallbackPct?.ToString("0.#") ?? "Unknown", r.AvgDurationMs?.ToString(CultureInfo.InvariantCulture) ?? "Unknown",
                    r.P95DurationMs?.ToString(CultureInfo.InvariantCulture) ?? "Unknown", r.AvgAdjustment?.ToString("0.00") ?? "Unknown",
                }).ToList()));
        }

        if (report.LiveVoice.Count > 0)
        {
            sb.Append(Table(
                ["Live voice provider", "Sessions", "Minutes", "Cost (USD)", "Basis"],
                report.LiveVoice.Select(l => new[]
                {
                    l.Provider, l.Sessions.ToString(CultureInfo.InvariantCulture), l.Minutes.ToString("0.#", CultureInfo.InvariantCulture),
                    l.CostUsd.ToString("0.0000", CultureInfo.InvariantCulture), l.Basis,
                }).ToList()));
        }

        sb.Append("<h3 style=\"color:#5b21b6\">Section D - Credit balances &amp; forecasting</h3>");
        sb.Append(Table(
            ["Bucket", "Allocated (USD)", "Consumed (USD)", "Remaining (USD)", "Next renewal/expiry", "Verification"],
            report.Entitlements.Select(e => new[]
            {
                e.Label, e.AllocatedUsd.ToString("0.00", CultureInfo.InvariantCulture), e.ConsumedUsd.ToString("0.0000", CultureInfo.InvariantCulture),
                e.RemainingUsd?.ToString("0.0000") ?? "Unknown", UtcInstant(e.NextRenewalOrExpiryAt, "Unknown"), e.VerificationNote,
            }).ToList()));
        if (GrantAccounting(report) is { } grantTable) AppendEmailTable(sb, grantTable);
        sb.Append(Table(
            ["Comparison window", "Gross (USD)", "Calls", "Failures"],
            report.Comparisons.Select(c => new[]
            {
                c.Window, c.GrossApiUsd.ToString("0.0000", CultureInfo.InvariantCulture),
                c.Calls.ToString(CultureInfo.InvariantCulture), c.Failures.ToString(CultureInfo.InvariantCulture),
            }).ToList()));

        foreach (var table in MonitoringTables(report)) AppendEmailTable(sb, table);

        sb.Append("<h3 style=\"color:#5b21b6\">How to read this report</h3><ul style=\"margin:0 0 12px 18px;padding:0;font-size:12px;color:#4b5563\">");
        foreach (var warning in report.Warnings) sb.Append($"<li>{Esc(warning)}</li>");
        sb.Append("</ul>");

        sb.Append("<p style=\"font-size:11px;color:#9ca3af\">The full PDF report and the detailed CSV are attached. Reviewer timing is internal monitoring only; the 15-minute candidate result release is unchanged.</p>");
        sb.Append("</div>");
        return sb.ToString();
    }

    /// <summary>
    /// The live API-credit grant as separate fields (Anthropic credit audit, 10 Dec 2026): the same figures the Admin
    /// balance and the credit guard show, with the basis stated so a Console-confirmed number is never confused with a
    /// ledger estimate. Built from the report payload only, so the email, PDF and CSV can never disagree.
    /// </summary>
    private static ReportTable? GrantAccounting(AiCostReport report)
    {
        var e = report.Entitlements.FirstOrDefault(x => x.Kind == AiCreditGrantKinds.ApiCredit);
        if (e is null || e.GrantId is null) return null;
        static string Usd(decimal v) => v.ToString("0.00", CultureInfo.InvariantCulture);
        var anchored = e.Basis == AiCreditBasis.ConsoleAnchored;
        var rows = new List<string[]>
        {
            new[] { "As of (UTC)", e.AsOf?.ToString("yyyy-MM-dd HH:mm") ?? "Unknown" },
            new[] { "Basis", anchored ? "Console-anchored (provider reading + usage since)" : "LEDGER ESTIMATE (not Console-verified)" },
            new[] { "Organization / project", $"{e.Organization ?? "Not recorded"} / {e.Project ?? "Not recorded"}" },
            new[] { "Production key (masked)", e.KeyFingerprint ?? "Unknown" },
            new[] { "Grant ID / Console ref", $"{e.GrantId} / {e.ConsoleGrantRef ?? "Not recorded"}" },
            new[] { "Issue (UTC)", UtcInstant(e.GrantStartsAt, "Unknown") },
            new[] { "Expiry (UTC)", UtcInstant(e.NextRenewalOrExpiryAt, "No expiry recorded") },
            new[] { "Renewal", e.RenewalMonths is { } months ? $"Expected every {months} month(s); NOT CONFIRMED until a new grant is recorded" : "None recorded" },
            new[] { "Grant starting amount (USD)", Usd(e.AllocatedUsd) },
            new[] { "Unique covered spend (USD)", Usd(e.CoveredUsd) },
            new[] { "Remaining (USD)", e.RemainingUsd is { } r ? Usd(r) : "Unknown" },
            new[] { "Uncovered payable cost (USD)", Usd(e.UncoveredUsd) },
            new[] { "Console reading (USD)", e.ConsoleBalanceUsd is { } c ? $"{Usd(c)} at {e.ConsoleBalanceAt:yyyy-MM-dd HH:mm} UTC" : "None recorded" },
            new[] { "Balance last verified", VerifiedText(e)?.Replace(LastVerifiedMarker, string.Empty, StringComparison.Ordinal) ?? "Unknown" },
            new[] { "Forfeited on superseded/expired grants (USD)", Usd(e.ForfeitedUsd) },
            new[] { "Earlier grants superseded (counted once)", e.OverlappingGrants.ToString(CultureInfo.InvariantCulture) },
        };
        return new ReportTable("Section D - API credit grant accounting", ["Field", "Value"], rows,
            "One calculator: each billable usage row is counted against exactly one grant window. A newer grant replaces the older one from its own start; credit left on a superseded or expired grant is forfeited, never carried over. $500 is a usage-tier ceiling, not credit.");
    }

    /// <summary>The OCR, reviewer-subscription and candidate-Sami tables (Sections E, F, G); a section that could not be built is skipped.</summary>
    private static IEnumerable<ReportTable> MonitoringTables(AiCostReport report)
    {
        if (report.Ocr is not null) foreach (var t in AiCostReportSections.Ocr(report.Ocr)) yield return t;
        if (report.ReviewerUsage is not null) foreach (var t in AiCostReportSections.Reviewer(report.ReviewerUsage)) yield return t;
        if (report.Sami is not null) foreach (var t in AiCostReportSections.Sami(report.Sami)) yield return t;
        if (report.CostControl is not null) foreach (var t in AiCostControlTables.Tables(report.CostControl)) yield return t;
    }

    private static void AppendEmailTable(StringBuilder sb, ReportTable table)
    {
        sb.Append($"<h3 style=\"color:#5b21b6\">{Esc(table.Title)}</h3>");
        sb.Append(Table(table.Headers, table.Rows));
        if (!string.IsNullOrWhiteSpace(table.Note))
            sb.Append($"<p style=\"font-size:12px;color:#4b5563;margin:0 0 12px\">{Esc(table.Note)}</p>");
    }

    private static string Table(IReadOnlyList<string> headers, IReadOnlyList<string[]> rows)
    {
        var sb = new StringBuilder();
        sb.Append("<table style=\"border-collapse:collapse;width:100%;font-size:12px;margin:0 0 12px\"><thead><tr>");
        foreach (var header in headers)
            sb.Append($"<th style=\"text-align:left;border-bottom:1px solid #e5e7eb;padding:4px 6px;color:#6b7280\">{Esc(header)}</th>");
        sb.Append("</tr></thead><tbody>");
        if (rows.Count == 0)
        {
            sb.Append($"<tr><td colspan=\"{headers.Count}\" style=\"padding:6px;color:#9ca3af\">No data for this period.</td></tr>");
        }
        else
        {
            foreach (var row in rows)
            {
                sb.Append("<tr>");
                foreach (var cell in row)
                    sb.Append($"<td style=\"border-bottom:1px solid #f3f4f6;padding:4px 6px;vertical-align:top\">{Esc(cell)}</td>");
                sb.Append("</tr>");
            }
        }

        sb.Append("</tbody></table>");
        return sb.ToString();
    }

    private static string Esc(string? value) =>
        (value ?? string.Empty)
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal);

    public byte[] RenderCsv(AiCostReport report)
    {
        var sb = new StringBuilder();
        Row("section", "item", "detail", "value");
        Row("header", "period", report.PeriodLabel, "");
        Row("header", "timezone", report.TimeZone, "");
        Row("header", "generatedAtUtc", report.GeneratedAt.ToString("o"), "");
        Row("header", "dataFreshnessUtc", report.DataFreshnessAt.ToString("o"), "");

        Row("A", "grossApiUsd", "estimated, not provider-verified", report.Money.GrossApiUsd.ToString(CultureInfo.InvariantCulture));
        Row("A", "promoCreditsConsumedUsd", "", report.Money.PromoCreditsConsumedUsd.ToString(CultureInfo.InvariantCulture));
        Row("A", "promoCreditsRemainingUsd", "", report.Money.PromoCreditsRemainingUsd.ToString(CultureInfo.InvariantCulture));
        Row("A", "estimatedPayableUsd", "", report.Money.EstimatedPayableUsd.ToString(CultureInfo.InvariantCulture));
        Row("A", "subscriptionApiEquivalentUsd", "hypothetical saving, not expenditure", report.Money.SubscriptionApiEquivalentUsd.ToString(CultureInfo.InvariantCulture));
        foreach (var p in report.Providers)
            Row("A", $"provider:{p.ProviderId}", $"{p.Calls} calls / {p.Successes} ok / {p.Failures} failed / {p.Retries} retries", p.CostUsd.ToString(CultureInfo.InvariantCulture));
        foreach (var p in report.Providers)
            Row("A", $"providerPayable:{p.ProviderId}", $"coveredByCredit={p.CreditCoveredUsd}; payable={p.PayableUsd}", p.PayableUsd.ToString(CultureInfo.InvariantCulture));

        foreach (var s in report.Subscriptions)
            Row("B", $"subscription:{s.Name}", $"plan={s.Plan}; source={s.Source}; window%={(s.WindowPct?.ToString("0.#") ?? "Unknown")}; remaining%={(s.RemainingPct?.ToString("0.#") ?? "Unknown")}; requests={s.Requests}; ok={s.Successes}; failed={s.Failures}; fallbacks={s.ApiFallbacks}; fallbackSpendUsd={s.ApiFallbackSpendUsd}", "0");

        foreach (var u in report.UnitCosts)
            Row("C", $"unit:{u.Label}", $"count={u.Count}", u.AvgUsd?.ToString(CultureInfo.InvariantCulture) ?? "Unknown");
        foreach (var r in report.ReviewerPerformance)
            Row("C", $"reviewer:{r.AssessmentType}", $"unique={r.UniqueSubmissions}; runs={r.TotalRuns}; success%={(r.SuccessPct?.ToString("0.#") ?? "Unknown")}; codexFail%={(r.CodexFailurePct?.ToString("0.#") ?? "Unknown")}; fallback%={(r.ApiFallbackPct?.ToString("0.#") ?? "Unknown")}; p95ms={(r.P95DurationMs?.ToString(CultureInfo.InvariantCulture) ?? "Unknown")}; avgAdjustment={(r.AvgAdjustment?.ToString("0.00") ?? "Unknown")}", r.ApiFallbackSpendUsd.ToString(CultureInfo.InvariantCulture));
        foreach (var l in report.LiveVoice)
            Row("C", $"liveVoice:{l.Provider}", $"{l.Sessions} sessions; {l.Minutes:0.#} min; basis={l.Basis}", l.CostUsd.ToString(CultureInfo.InvariantCulture));

        foreach (var e in report.Entitlements)
            Row("D", $"credit:{e.Label}", $"allocated={e.AllocatedUsd}; consumed={e.ConsumedUsd}; remaining={(e.RemainingUsd?.ToString("0.0000") ?? "Unknown")}; next={UtcInstant(e.NextRenewalOrExpiryAt, "Unknown")}; {e.VerificationNote}", "");
        if (GrantAccounting(report) is { } grantTable)
            foreach (var g in grantTable.Rows) Row("D", $"grant:{g[0]}", g[1], "");
        foreach (var c in report.Comparisons)
            Row("D", $"comparison:{c.Window}", $"{c.Calls} calls / {c.Failures} failed", c.GrossApiUsd.ToString(CultureInfo.InvariantCulture));

        // Cash versus subscription, then the OCR / reviewer / Sami sections (owner directive 2026-10-17).
        foreach (var table in new[] { AiCostReportSections.CashVersusSubscription(report) }.Concat(MonitoringTables(report)))
        {
            foreach (var cells in table.Rows)
            {
                Row("E-G", table.Title, cells[0],
                    string.Join("; ", cells.Skip(1).Select((cell, i) => $"{table.Headers[i + 1]}={cell}")));
            }
        }

        foreach (var alert in report.Alerts) Row("alerts", "alert", alert, "");
        foreach (var warning in report.Warnings) Row("notes", "note", warning, "");

        // A UTF-8 BOM keeps Excel from mangling the en-dashes and any non-ASCII text.
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();

        void Row(params string[] cells) =>
            sb.Append(string.Join(',', cells.Select(EscapeCsv))).Append("\r\n");
    }

    private static string EscapeCsv(string? value)
    {
        var text = value ?? string.Empty;
        var needsQuotes = text.Contains(',', StringComparison.Ordinal)
            || text.Contains('"', StringComparison.Ordinal)
            || text.Contains('\n', StringComparison.Ordinal);
        if (!needsQuotes) return text;

        // CSV doubles an embedded double-quote. Char literals keep this free of nested string escapes.
        var quote = '"';
        var doubled = text.Replace(new string(quote, 2), new string(quote, 4), StringComparison.Ordinal);
        return quote + doubled + quote;
    }

    public byte[] RenderPdf(AiCostReport report)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(28);
                page.DefaultTextStyle(t => t.FontSize(9));

                page.Header().Column(col =>
                {
                    col.Item().Text("Daily AI Cost & Usage Report").FontSize(16).SemiBold().FontColor("#5B21B6");
                    col.Item().Text($"Period {report.PeriodLabel}  |  timezone {report.TimeZone}  |  generated {report.GeneratedAt:yyyy-MM-dd HH:mm} UTC  |  data as of {report.DataFreshnessAt:yyyy-MM-dd HH:mm} UTC")
                        .FontSize(8).FontColor("#6B7280");
                });

                page.Content().PaddingVertical(8).Column(col =>
                {
                    col.Spacing(8);

                    Section(col, "Alerts", report.Alerts.Count == 0 ? ["None."] : report.Alerts);
                    Section(col, "Executive summary", report.ExecutiveSummary);

                    PdfTable(col, AiCostReportSections.CashVersusSubscription(report));

                    Table(col, "Section A - API financial report (USD)",
                        ["Provider", "Calls", "OK", "Failed", "Retries", "Cost USD", "Credit", "Payable"],
                        report.Providers.Select(p => new[] { p.ProviderId, N(p.Calls), N(p.Successes), N(p.Failures), N(p.Retries), p.CostUsd.ToString("0.0000"), p.CreditCoveredUsd.ToString("0.0000"), p.PayableUsd.ToString("0.0000") }).ToList());
                    if (report.LiveVoice.Count > 0)
                        Table(col, "Live voice (estimated)",
                            ["Provider", "Sessions", "Minutes", "Cost USD", "Basis"],
                            report.LiveVoice.Select(l => new[] { l.Provider, N(l.Sessions), l.Minutes.ToString("0.#"), l.CostUsd.ToString("0.0000"), l.Basis }).ToList());
                    col.Item().Text($"Gross ${report.Money.GrossApiUsd:0.0000} | credits consumed ${report.Money.PromoCreditsConsumedUsd:0.0000} | credits remaining ${report.Money.PromoCreditsRemainingUsd:0.0000} | estimated payable ${report.Money.EstimatedPayableUsd:0.0000} | provider-verified: No").FontSize(8);

                    Table(col, "Section B - Subscription usage (%)",
                        ["Subscription", "Plan", "Requests", "OK", "Failed", "Window %", "Remaining %", "Fallbacks"],
                        report.Subscriptions.Select(s => new[]
                        {
                            s.Name, s.Plan, N(s.Requests), N(s.Successes), N(s.Failures),
                            s.WindowPct?.ToString("0.#") ?? "Unknown", s.RemainingPct?.ToString("0.#") ?? "Unknown", N(s.ApiFallbacks),
                        }).ToList());

                    Table(col, "Section C - Pipeline performance",
                        ["Metric", "Count", "Total USD", "Average USD"],
                        report.UnitCosts.Select(u => new[] { u.Label, N(u.Count), u.TotalUsd.ToString("0.0000"), u.AvgUsd?.ToString("0.0000") ?? "Unknown" }).ToList());
                    if (report.ReviewerPerformance.Count > 0)
                    {
                        Table(col, "Reviewer performance",
                            ["Reviewer", "Unique", "Runs", "Success %", "Codex fail %", "Fallback %", "Avg ms", "P95 ms", "Avg adj."],
                            report.ReviewerPerformance.Select(r => new[]
                            {
                                r.AssessmentType, N(r.UniqueSubmissions), N(r.TotalRuns),
                                r.SuccessPct?.ToString("0.#") ?? "Unknown", r.CodexFailurePct?.ToString("0.#") ?? "Unknown",
                                r.ApiFallbackPct?.ToString("0.#") ?? "Unknown",
                                r.AvgDurationMs?.ToString() ?? "Unknown", r.P95DurationMs?.ToString() ?? "Unknown",
                                r.AvgAdjustment?.ToString("0.00") ?? "Unknown",
                            }).ToList());
                    }

                    Table(col, "Section D - Credit balances & forecasting",
                        ["Bucket", "Allocated USD", "Consumed USD", "Remaining USD", "Next renewal/expiry"],
                        report.Entitlements.Select(e => new[]
                        {
                            e.Label, e.AllocatedUsd.ToString("0.00"), e.ConsumedUsd.ToString("0.0000"),
                            e.RemainingUsd?.ToString("0.0000") ?? "Unknown", UtcInstant(e.NextRenewalOrExpiryAt, "Unknown"),
                        }).ToList());

                    if (GrantAccounting(report) is { } grantTable) PdfTable(col, grantTable);
                    foreach (var monitoringTable in MonitoringTables(report)) PdfTable(col, monitoringTable);

                    Section(col, "How to read this report", report.Warnings);
                });

                page.Footer()
                    .AlignCenter()
                    .DefaultTextStyle(t => t.FontSize(8).FontColor("#9CA3AF"))
                    .Text(t =>
                    {
                        t.Span("OET with Dr Hesham - internal monitoring. Reviewer timing never changes the 15-minute candidate release. Page ");
                        t.CurrentPageNumber();
                        t.Span(" of ");
                        t.TotalPages();
                    });
            });
        }).GeneratePdf();
    }

    private static string N(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static void PdfTable(QuestPDF.Fluent.ColumnDescriptor col, ReportTable table)
    {
        Table(col, table.Title, table.Headers, table.Rows);
        if (!string.IsNullOrWhiteSpace(table.Note)) col.Item().Text(table.Note).FontSize(7).FontColor("#4B5563");
    }

    private static void Section(QuestPDF.Fluent.ColumnDescriptor col, string title, IReadOnlyList<string> lines)
    {
        col.Item().Text(title).FontSize(11).SemiBold().FontColor("#5B21B6");
        foreach (var line in lines) col.Item().Text($"- {line}").FontSize(8);
    }

    private static void Table(
        QuestPDF.Fluent.ColumnDescriptor col, string title, IReadOnlyList<string> headers, IReadOnlyList<string[]> rows)
    {
        col.Item().Text(title).FontSize(11).SemiBold().FontColor("#5B21B6");
        col.Item().Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                for (var i = 0; i < headers.Count; i++) columns.RelativeColumn();
            });
            foreach (var header in headers)
                table.Cell().Background("#F3EFFD").Padding(2).Text(header).FontSize(7).SemiBold();
            if (rows.Count == 0)
            {
                table.Cell().ColumnSpan((uint)headers.Count).Padding(2).Text("No data for this period.").FontSize(7).FontColor("#9CA3AF");
                return;
            }

            foreach (var row in rows)
            {
                foreach (var cell in row)
                    table.Cell().Padding(2).Text(cell).FontSize(7);
            }
        });
    }
}

/// <summary>Serializer settings shared by the stored summary JSON and its readers.</summary>
internal static class AiCostReportJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}

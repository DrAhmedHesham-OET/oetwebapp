using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Settings;

namespace OetLearner.Api.Services.Placement.Engine;

// ─────────────────────────────────────────────────────────────────────────────
// Placement operations report (owner closure specification, sections 9, 13, 14 and 18): the production
// truth, how long the assessment of a response takes, what is waiting, how the media and uploads are
// behaving, what one completed attempt costs, and the launch alert rules.
//
// Read-only. It calls no AI provider, writes nothing and runs only when an admin opens the page or the
// admin alert list. Durable facts come from the stored sessions and the AI usage log; the "right now"
// rates come from the in-process counters of PlacementOpsMetrics (per process, reset by a deploy).
// ─────────────────────────────────────────────────────────────────────────────

public sealed record PlacementOpsAlert(string Code, string Severity, string Title, string Detail);

public sealed record PlacementOpsTruth(
    bool Enabled,
    bool BetaOnly,
    int BetaEmailCount,
    int RetentionDays,
    string RulesetVersion,
    string MethodVersion,
    string SpeakingPromptVersion,
    string WritingPromptVersion,
    bool EngineReady,
    bool ManifestChecksumsOk,
    int BankProblemCount,
    bool ReadinessGateDisabled,
    bool SpeakingRaterConfigured,
    bool WritingRaterConfigured);

public sealed record PlacementOpsProcessing(
    int PendingTasks,
    int? OldestPendingSeconds,
    int OpenReviewSessions,
    int OpenReviewEntries,
    int AssessedTasks30d,
    int? MedianSeconds,
    int? P95Seconds,
    int TimedOutToReview30d,
    // Responses held for the automatic retry schedule after a temporary provider error (a subset of
    // PendingTasks): how many, when the next attempt is due, and the last error code of each.
    int WaitingForRetry,
    string? NextRetryAt,
    IReadOnlyDictionary<string, int> RetryReasons,
    int RetriesExhausted30d,
    // Of the responses rated in the last 30 days, how many ended with a person (an unusable or pending-review
    // first rating, or a rating queued for review) and what share of the total that is.
    int RatedTasks30d,
    int HumanReviewTasks30d,
    double? HumanReviewRate30dPercent,
    // Every task that has had at least one failed automatic attempt (newest first, at most 60): the retry loop, traceable.
    IReadOnlyList<PlacementOpsRetryTask> RetryTasks);

/// <summary>One task in the automatic retry loop: where it stands and every failed attempt so far (the last 12).</summary>
public sealed record PlacementOpsRetryTask(
    string SessionRef,
    string Module,
    string TaskRef,
    string Status,
    int FailedAttempts,
    string? FirstFailedAt,
    string? LastError,
    string? LastErrorAt,
    string? NextAttemptAt,
    IReadOnlyList<PlacementOpsRetryAttempt> Log);

public sealed record PlacementOpsRetryAttempt(string At, string Reason, string? Detail);

public sealed record PlacementOpsRequestFailure(string At, string Feature, string Code, string? Message, string? Trace);

// Request tracking of every placement AI call (the listening step, the Speaking rating and the Writing rating): what
// was asked, what failed and why, and the provider call id of each call (in the trace).
public sealed record PlacementOpsTracking(
    int Calls24h,
    int Failed24h,
    int Calls30d,
    int Failed30d,
    IReadOnlyDictionary<string, int> FailuresByReason30d,
    string? LastSuccessAt,
    IReadOnlyList<PlacementOpsRequestFailure> RecentFailures,
    IReadOnlyList<PlacementOpsRouteStat> Routes,
    PlacementOpsRouteSummary Summary,
    IReadOnlyList<PlacementOpsAttemptTrace>? RecentAttempts = null);

/// <summary>One provider call of a scored task: which step it was, the model that served it, how it ended and how long it took.</summary>
public sealed record PlacementOpsAttemptCall(string At, string Step, string? Model, bool Succeeded, string? ErrorCode, int LatencyMs);

/// <summary>One submitted Speaking or Writing task of a recent attempt, end to end: the calls that were made for it (listener, rater,
/// second rater, quick retries and the 15-minute retries), what the stored rating says, and whether the final result is saved.</summary>
public sealed record PlacementOpsAttemptTrace(
    string SessionRef,
    string StartedAt,
    string Module,
    string TaskRef,
    string? SubmittedAt,
    string Outcome,
    string? ListenerModel,
    string? RatedBy,
    double? AssessmentSeconds,
    int FailedCalls,
    bool FallbackUsed,
    string? ResultSaved,
    IReadOnlyList<PlacementOpsAttemptCall> Calls);

/// <summary>One provider route (a feature on a provider): its calls, success rate, latency, tokens and cost.</summary>
public sealed record PlacementOpsRouteStat(
    string Route,
    string Label,
    string Provider,
    int Calls30d,
    int Succeeded30d,
    double? SuccessRate30dPercent,
    int Calls24h,
    int Succeeded24h,
    double? SuccessRate24hPercent,
    int? MedianMs,
    int? P95Ms,
    long Tokens30d,
    decimal CostUsd30d);

/// <summary>The headline monitoring figures the owner asked for (order of 2026-10-21).</summary>
public sealed record PlacementOpsRouteSummary(
    double? SpeakingSuccessRate30dPercent,
    double? WritingSuccessRate30dPercent,
    double? WritingFallbackRate30dPercent,
    double? SpeakingFallbackRate30dPercent,
    int OpenCodeCalls30d,
    long OpenCodeTokens30d,
    decimal OpenCodeCostUsd30d,
    int OpenCodeCalls24h);

public sealed record PlacementOpsTraffic(
    int Requests10m,
    int Errors5xx10m,
    double ErrorRate10mPercent,
    int UnitsDelivered15m,
    int MediaTechnical15m,
    double MediaTechnicalRate15mPercent,
    int UploadsStored15m,
    int UploadsRejectedFormat15m,
    int NotReady10m,
    int SessionsStarted7d,
    int SessionsCompleted7d,
    int TechnicalExclusions7d,
    int UnitsAnswered7d,
    int UploadFailuresReported7d,
    int AutosaveErrorsReported7d,
    int WritingAutoSubmits7d,
    int WritingLateSubmits7d,
    IReadOnlyDictionary<string, int> DeviceClasses7d,
    IReadOnlyDictionary<string, int> ClientEvents7d);

public sealed record PlacementOpsCostWindow(int CompletedAttempts, decimal SpeakingCostUsd, decimal WritingCostUsd, decimal TotalCostUsd, decimal? CostPerAttemptUsd);

public sealed record PlacementOpsCost(
    int SpeakingCalls30d,
    int WritingCalls30d,
    int FailedCalls30d,
    long PromptTokens30d,
    long CompletionTokens30d,
    PlacementOpsCostWindow Last24h,
    PlacementOpsCostWindow Baseline14d,
    PlacementOpsCostWindow Last30d,
    bool SpeakingPriceMissing,
    double SpeakingAudioSeconds30d);

public sealed record PlacementOpsSnapshot(
    string GeneratedAt,
    PlacementOpsTruth Truth,
    PlacementOpsProcessing Processing,
    PlacementOpsTraffic Traffic,
    PlacementOpsCost Cost,
    PlacementOpsTracking Tracking,
    IReadOnlyList<PlacementOpsAlert> Alerts);

public sealed class PlacementOpsService(
    IPlacementSessionStore store,
    PlacementSeedBankProvider banks,
    PlacementAssessmentService assessment,
    IPlacementRatingService rating,
    IRuntimeSettingsProvider settings,
    LearnerDbContext db,
    TimeProvider clock,
    ILogger<PlacementOpsService> logger)
{
    // Launch alert thresholds (closure specification, section 18.3).
    // Admin-panel tunables (owner directive 2026-10-23).
    private static double ErrorRateAlertPercent => OetLearner.Api.Services.TunableConfig.Tunables.PlacementErrorRateAlertPercent.Value;
    private static int ErrorRateMinRequests => OetLearner.Api.Services.TunableConfig.Tunables.PlacementErrorRateMinRequests.Value;
    private static double MediaRateAlertPercent => OetLearner.Api.Services.TunableConfig.Tunables.PlacementMediaRateAlertPercent.Value;
    private static int MediaRateMinUnits => OetLearner.Api.Services.TunableConfig.Tunables.PlacementMediaRateMinUnits.Value;
    private static int RejectedUploadClusterCount => OetLearner.Api.Services.TunableConfig.Tunables.PlacementRejectedUploadCluster.Value;
    private static int NotReadyRepeatCount => OetLearner.Api.Services.TunableConfig.Tunables.PlacementNotReadyRepeat.Value;
    private static double CostSpikeFactor => OetLearner.Api.Services.TunableConfig.Tunables.PlacementCostSpikeFactor.Value;
    private static int CostSpikeMinAttempts => OetLearner.Api.Services.TunableConfig.Tunables.PlacementCostSpikeMinAttempts.Value;
    private static TimeSpan PendingWindow => TimeSpan.FromDays(OetLearner.Api.Services.TunableConfig.Tunables.PlacementPendingWindowDays.Value);
    private static TimeSpan PendingWarningAge => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.PlacementPendingWarningMinutes.Value);
    private static TimeSpan PendingCriticalAge => PlacementProductiveService.MaxAssessingAge;

    private const string AdminRoute = "/admin/placement";

    public async Task<PlacementOpsSnapshot> GetSnapshotAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var effective = await settings.GetAsync(ct);
        var placement = effective.Placement;
        var bank = banks.Bank;

        var (ready, _) = assessment.GetReadiness();
        var problems = bank.ReadinessProblems();
        var gateDisabled = !OetLearner.Api.Services.TunableConfig.Tunables.PlacementReadinessGateEnabled.Value;

        PlacementRatingAvailability availability;
        try
        {
            availability = await rating.GetAvailabilityAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Placement ops: rating availability could not be read.");
            availability = new PlacementRatingAvailability();
        }

        var betaEmailCount = string.IsNullOrWhiteSpace(placement.BetaEmails)
            ? 0
            : placement.BetaEmails
                .Split(new[] { ',', ';', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Length;

        var truth = new PlacementOpsTruth(
            Enabled: placement.PlacementEnabled,
            BetaOnly: placement.BetaOnly,
            BetaEmailCount: betaEmailCount,
            RetentionDays: placement.RetentionDays,
            RulesetVersion: bank.RulesetVersion,
            MethodVersion: PlacementMethod.Version,
            SpeakingPromptVersion: PlacementRatingService.SpeakingPromptVersion,
            WritingPromptVersion: PlacementRatingService.WritingPromptVersion,
            EngineReady: ready,
            ManifestChecksumsOk: bank.ManifestChecksumsOk,
            BankProblemCount: problems.Count,
            ReadinessGateDisabled: gateDisabled,
            SpeakingRaterConfigured: availability.Speaking,
            WritingRaterConfigured: availability.Writing);

        var sessions = await store.ListUpdatedSinceAsync(now.AddDays(-31), ct);
        var flags = await store.ListReviewFlagsAsync(ct);

        var processing = BuildProcessing(sessions, flags, now);
        var traffic = BuildTraffic(sessions, now);
        var cost = await BuildCostAsync(sessions, now, ct);
        var tracking = (await BuildTrackingAsync(now, ct)) with { RecentAttempts = await BuildAttemptTracesAsync(sessions, ct) };
        var alerts = BuildAlerts(truth, processing, traffic, cost, tracking, now);

        return new PlacementOpsSnapshot(now.ToString("o", CultureInfo.InvariantCulture), truth, processing, traffic, cost, tracking, alerts);
    }

    /// <summary>Only the alert list (the admin alert center).</summary>
    public async Task<IReadOnlyList<PlacementOpsAlert>> GetAlertsAsync(CancellationToken ct) =>
        (await GetSnapshotAsync(ct)).Alerts;

    // ── Processing ───────────────────────────────────────────────────────────

    private static bool TryParse(string? text, out DateTimeOffset value)
    {
        if (!string.IsNullOrWhiteSpace(text)
            && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
        {
            value = parsed.ToUniversalTime();
            return true;
        }
        value = default;
        return false;
    }

    private static IEnumerable<PlacementProductiveState> ProductiveStates(PlacementSessionState session)
    {
        yield return session.SpkState;
        yield return session.WrtState;
    }

    private static int? Percentile(List<double> sorted, double p)
    {
        if (sorted.Count == 0) return null;
        var index = (int)Math.Ceiling(p * sorted.Count) - 1;
        index = Math.Min(Math.Max(index, 0), sorted.Count - 1);
        return (int)Math.Round(sorted[index]);
    }

    private static PlacementOpsProcessing BuildProcessing(
        IReadOnlyList<PlacementSessionState> sessions,
        IReadOnlyList<PlacementReviewFlag> flags,
        DateTimeOffset now)
    {
        var cutoff = now.AddDays(-30);
        var pending = 0;
        double? oldest = null;
        var latencies = new List<double>();
        var timedOut = 0;
        var rated = 0;
        var toPerson = 0;
        var waitingForRetry = 0;
        var exhausted = 0;
        DateTimeOffset? nextRetry = null;
        var retryReasons = new Dictionary<string, int>(StringComparer.Ordinal);
        var retryTasks = new List<PlacementOpsRetryTask>();

        foreach (var session in sessions)
        {
            foreach (var state in ProductiveStates(session))
            {
                foreach (var taskId in state.SubmittedTasks)
                {
                    state.TaskMeta.TryGetValue(taskId, out var meta);
                    var known = TryParse(meta?.SubmittedAt, out var submittedAt);
                    var ratings = state.Ratings.Where(r => string.Equals(r.TaskId, taskId, StringComparison.Ordinal)).ToList();
                    var hasLive = ratings.Any(r => r.SupersededBy == null);

                    if (meta is { RatingAttemptLog.Count: > 0 })
                    {
                        var log = meta.RatingAttemptLog!;
                        string retryStatus;
                        if (hasLive)
                        {
                            var firstRating = ratings.OrderBy(r => r.CreatedAt, StringComparer.Ordinal).First();
                            retryStatus = firstRating.Rater == "pending_review" || !firstRating.Usable || firstRating.HumanReviewStatus == "queued"
                                ? "sent_to_person"
                                : "rated";
                        }
                        else
                        {
                            retryStatus = string.IsNullOrEmpty(meta.NextRatingAttemptAt) ? "pending" : "waiting";
                        }
                        retryTasks.Add(new PlacementOpsRetryTask(
                            session.SessionId.Length > 8 ? session.SessionId[..8] : session.SessionId,
                            state.Module,
                            taskId,
                            retryStatus,
                            meta.RatingAttempts,
                            log[0].At,
                            meta.LastRatingError,
                            meta.LastRatingErrorAt,
                            retryStatus == "waiting" ? meta.NextRatingAttemptAt : null,
                            log.Skip(Math.Max(0, log.Count - 12)).Select(e => new PlacementOpsRetryAttempt(e.At, e.Reason, e.Detail)).ToList()));
                    }

                    if (!hasLive)
                    {
                        // Held for the automatic retry (a temporary provider error): waiting on purpose. It stays
                        // in the pending count and the retry alert for as long as it is held, however old it is.
                        var retryAt = meta?.NextRatingAttemptAt;
                        var heldForRetry = !string.IsNullOrEmpty(retryAt);

                        // An abandoned attempt older than the rating sweep's window is history, not a queue:
                        // counting it would raise a stuck-assessment alert for ever. A held task is never
                        // abandoned, so the look-back never hides it.
                        if (!heldForRetry && known && now - submittedAt > PendingWindow) continue;

                        pending++;

                        // Waiting on purpose, so it never counts toward the "assessments are not finishing" age.
                        if (heldForRetry)
                        {
                            waitingForRetry++;
                            if (TryParse(retryAt, out var nextAt) && (nextRetry is null || nextAt < nextRetry))
                            {
                                nextRetry = nextAt;
                            }
                            var lastError = meta?.LastRatingError;
                            var why = string.IsNullOrWhiteSpace(lastError) ? "unknown" : lastError!;
                            retryReasons[why] = retryReasons.TryGetValue(why, out var seen) ? seen + 1 : 1;
                            continue;
                        }

                        if (known)
                        {
                            var age = (now - submittedAt).TotalSeconds;
                            if (oldest == null || age > oldest) oldest = age;
                        }
                        continue;
                    }

                    if (!known || submittedAt < cutoff) continue;

                    // The first rating of the task is the automated assessment; later ones are staff re-scores.
                    var first = ratings.OrderBy(r => r.CreatedAt, StringComparer.Ordinal).First();
                    rated++;
                    if (first.Rater == "pending_review" || !first.Usable || first.HumanReviewStatus == "queued")
                    {
                        toPerson++;
                    }
                    if (TryParse(first.CreatedAt, out var ratedAt))
                    {
                        if (string.Equals(first.UnusableReason, "rating_timed_out", StringComparison.Ordinal))
                        {
                            timedOut++;
                        }
                        else if (string.Equals(first.UnusableReason, "rating_retries_exhausted", StringComparison.Ordinal))
                        {
                            exhausted++;
                        }
                        else if (first.Rater != "human")
                        {
                            latencies.Add(Math.Max((ratedAt - submittedAt).TotalSeconds, 0));
                        }
                    }
                }
            }
        }

        latencies.Sort();
        var reviewSessions = flags.Select(f => f.SessionId).Distinct(StringComparer.Ordinal).Count();

        return new PlacementOpsProcessing(
            PendingTasks: pending,
            OldestPendingSeconds: oldest == null ? null : (int)Math.Round(oldest.Value),
            OpenReviewSessions: reviewSessions,
            OpenReviewEntries: flags.Count,
            AssessedTasks30d: latencies.Count,
            MedianSeconds: Percentile(latencies, 0.5),
            P95Seconds: Percentile(latencies, 0.95),
            TimedOutToReview30d: timedOut,
            WaitingForRetry: waitingForRetry,
            NextRetryAt: nextRetry?.ToString("o", CultureInfo.InvariantCulture),
            RetryReasons: retryReasons,
            RetriesExhausted30d: exhausted,
            RatedTasks30d: rated,
            HumanReviewTasks30d: toPerson,
            HumanReviewRate30dPercent: rated == 0 ? null : Math.Round(100.0 * toPerson / rated, 1),
            RetryTasks: retryTasks.OrderByDescending(t => t.LastErrorAt ?? string.Empty, StringComparer.Ordinal).Take(60).ToList());
    }

    // ── Traffic and media ────────────────────────────────────────────────────

    private static PlacementOpsTraffic BuildTraffic(IReadOnlyList<PlacementSessionState> sessions, DateTimeOffset now)
    {
        var cutoff = now.AddDays(-7);
        var started = 0;
        var completed = 0;
        var exclusions = 0;
        var answered = 0;
        var uploadFailures = 0;
        var autosaveErrors = 0;
        var autoSubmits = 0;
        var late = 0;
        var devices = new Dictionary<string, int>(StringComparer.Ordinal);
        var events = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var session in sessions)
        {
            if (!TryParse(session.CreatedAt, out var created) || created < cutoff) continue;

            started++;
            if (session.ResultReport is { ProfileType: "full" }) completed++;
            devices[session.DeviceClass] = devices.TryGetValue(session.DeviceClass, out var d) ? d + 1 : 1;

            foreach (var mod in new[] { session.LsState, session.RdState, session.LsnState })
            {
                exclusions += mod.TechnicalExclusions.Count;
                answered += mod.Responses.Count;
            }
            foreach (var meta in session.SpkState.TaskMeta.Values) uploadFailures += meta.UploadFailures;
            foreach (var meta in session.WrtState.TaskMeta.Values)
            {
                autosaveErrors += meta.AutosaveErrors;
                if (meta.AutoSubmitted) autoSubmits++;
                if (meta.LateMs > 0) late++;
            }
            foreach (var pair in session.ClientEvents)
            {
                events[pair.Key] = events.TryGetValue(pair.Key, out var seen) ? seen + pair.Value : pair.Value;
            }
        }

        var requests10m = PlacementOpsMetrics.Count(PlacementOpsMetrics.Request, TimeSpan.FromMinutes(10), now);
        var errors10m = PlacementOpsMetrics.Count(PlacementOpsMetrics.Request5xx, TimeSpan.FromMinutes(10), now);
        var delivered15m = PlacementOpsMetrics.Count(PlacementOpsMetrics.UnitDelivered, TimeSpan.FromMinutes(15), now);
        var technical15m = PlacementOpsMetrics.Count(PlacementOpsMetrics.MediaTechnical, TimeSpan.FromMinutes(15), now);

        // Top browser events only, so the report stays readable.
        var topEvents = events.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal)
            .Take(12).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);

        return new PlacementOpsTraffic(
            Requests10m: requests10m,
            Errors5xx10m: errors10m,
            ErrorRate10mPercent: requests10m == 0 ? 0 : Math.Round(100.0 * errors10m / requests10m, 2),
            UnitsDelivered15m: delivered15m,
            MediaTechnical15m: technical15m,
            MediaTechnicalRate15mPercent: delivered15m == 0 ? 0 : Math.Round(100.0 * technical15m / delivered15m, 2),
            UploadsStored15m: PlacementOpsMetrics.Count(PlacementOpsMetrics.UploadStored, TimeSpan.FromMinutes(15), now),
            UploadsRejectedFormat15m: PlacementOpsMetrics.Count(PlacementOpsMetrics.UploadRejectedFormat, TimeSpan.FromMinutes(15), now),
            NotReady10m: PlacementOpsMetrics.Count(PlacementOpsMetrics.NotReady, TimeSpan.FromMinutes(10), now),
            SessionsStarted7d: started,
            SessionsCompleted7d: completed,
            TechnicalExclusions7d: exclusions,
            UnitsAnswered7d: answered,
            UploadFailuresReported7d: uploadFailures,
            AutosaveErrorsReported7d: autosaveErrors,
            WritingAutoSubmits7d: autoSubmits,
            WritingLateSubmits7d: late,
            DeviceClasses7d: devices,
            ClientEvents7d: topEvents);
    }

    // ── Cost ─────────────────────────────────────────────────────────────────

    private static DateTimeOffset? AttemptCompletedAt(PlacementSessionState session)
    {
        if (session.SpkState.Status != "complete" || session.WrtState.Status != "complete") return null;
        DateTimeOffset? latest = null;
        foreach (var text in new[] { session.SpkState.CompletedAt, session.WrtState.CompletedAt, session.CreatedAt })
        {
            if (TryParse(text, out var value) && (latest == null || value > latest))
            {
                latest = value;
            }
        }
        return latest;
    }

    private async Task<PlacementOpsCost> BuildCostAsync(
        IReadOnlyList<PlacementSessionState> sessions, DateTimeOffset now, CancellationToken ct)
    {
        var since = now.AddDays(-31);
        var rows = await db.AiUsageRecords
            .AsNoTracking()
            .Where(r => (r.FeatureCode == AiFeatureCodes.PlacementSpeakingRate
                    || r.FeatureCode == AiFeatureCodes.PlacementSpeakingListen
                    || r.FeatureCode == AiFeatureCodes.PlacementWritingRate)
                && r.CreatedAt >= since)
            .Select(r => new
            {
                r.FeatureCode,
                r.CreatedAt,
                r.PromptTokens,
                r.CompletionTokens,
                r.CostEstimateUsd,
                r.Outcome,
            })
            .ToListAsync(ct);

        var completions = sessions
            .Select(AttemptCompletedAt)
            .Where(t => t != null)
            .Select(t => t!.Value)
            .ToList();

        PlacementOpsCostWindow Window(DateTimeOffset from, DateTimeOffset to)
        {
            var attempts = completions.Count(t => t >= from && t < to);
            var speaking = rows.Where(r => (r.FeatureCode == AiFeatureCodes.PlacementSpeakingRate || r.FeatureCode == AiFeatureCodes.PlacementSpeakingListen)
                    && r.CreatedAt >= from && r.CreatedAt < to)
                .Sum(r => r.CostEstimateUsd);
            var writing = rows.Where(r => r.FeatureCode == AiFeatureCodes.PlacementWritingRate && r.CreatedAt >= from && r.CreatedAt < to)
                .Sum(r => r.CostEstimateUsd);
            var total = speaking + writing;
            return new PlacementOpsCostWindow(
                attempts,
                Math.Round(speaking, 4),
                Math.Round(writing, 4),
                Math.Round(total, 4),
                attempts == 0 ? null : Math.Round(total / attempts, 4));
        }

        return new PlacementOpsCost(
            SpeakingCalls30d: rows.Count(r => r.FeatureCode == AiFeatureCodes.PlacementSpeakingRate),
            WritingCalls30d: rows.Count(r => r.FeatureCode == AiFeatureCodes.PlacementWritingRate),
            FailedCalls30d: rows.Count(r => r.Outcome != AiCallOutcome.Success),
            PromptTokens30d: rows.Sum(r => (long)r.PromptTokens),
            CompletionTokens30d: rows.Sum(r => (long)r.CompletionTokens),
            Last24h: Window(now.AddHours(-24), now.AddMinutes(1)),
            Baseline14d: Window(now.AddDays(-15), now.AddHours(-24)),
            Last30d: Window(now.AddDays(-30), now.AddMinutes(1)),
            // The raters are on the OpenCode subscription, priced per token on the provider row. The price is the row's
            // own, so it is never "unset" here.
            SpeakingPriceMissing: false,
            SpeakingAudioSeconds30d: SubmittedAudioSeconds(sessions, now.AddDays(-30)));
    }

    /// <summary>Seconds of Speaking audio that was submitted for assessment (the rated recording of
    /// each task) in attempts started since <paramref name="since"/>, from the durations measured at
    /// upload. A recording whose duration could not be measured adds nothing.</summary>
    private static double SubmittedAudioSeconds(IReadOnlyList<PlacementSessionState> sessions, DateTimeOffset since)
    {
        double total = 0;
        foreach (var session in sessions)
        {
            if (!TryParse(session.CreatedAt, out var created) || created < since) continue;
            foreach (var pair in session.SpkState.AudioPaths)
            {
                if (!session.SpkState.Uploads.TryGetValue(pair.Key, out var attempts)) continue;
                var upload = attempts.FirstOrDefault(u => string.Equals(u.StoragePath, pair.Value, StringComparison.Ordinal));
                if (upload?.DurationSec is { } seconds && seconds > 0) total += seconds;
            }
        }
        return Math.Round(total, 1);
    }

    // ── Request tracking (owner order 2026-10-21) ────────────────────────────

    private async Task<PlacementOpsTracking> BuildTrackingAsync(DateTimeOffset now, CancellationToken ct)
    {
        var since = now.AddDays(-30);
        var rows = await db.AiUsageRecords
            .AsNoTracking()
            .Where(r => (r.FeatureCode == AiFeatureCodes.PlacementSpeakingRate
                    || r.FeatureCode == AiFeatureCodes.PlacementSpeakingListen
                    || r.FeatureCode == AiFeatureCodes.PlacementWritingRate)
                && r.CreatedAt >= since)
            .OrderByDescending(r => r.CreatedAt)
            .Select(r => new
            {
                r.FeatureCode, r.ProviderId, r.Model, r.CreatedAt, r.Outcome, r.ErrorCode, r.ErrorMessage, r.PolicyTrace,
                r.LatencyMs, r.PromptTokens, r.CompletionTokens, r.CostEstimateUsd,
            })
            .ToListAsync(ct);

        var day = now.AddHours(-24);
        var failures = rows.Where(r => r.Outcome != AiCallOutcome.Success).ToList();
        var byReason = failures
            .GroupBy(r => string.IsNullOrWhiteSpace(r.ErrorCode) ? "unknown" : r.ErrorCode!, StringComparer.Ordinal)
            .OrderByDescending(g => g.Count())
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var lastSuccess = rows.FirstOrDefault(r => r.Outcome == AiCallOutcome.Success);

        // Per route: the same feature served by different providers is different rows, so the fallback share and the
        // success rate of the zero-cost primary are both readable.
        // The second rater (GLM) is the same feature and provider as DeepSeek, told apart by the model the call used.
        static bool IsPrimaryRater(string? model) => string.Equals(model, PlacementRatingService.RatingModel, StringComparison.OrdinalIgnoreCase);
        (string Route, string Label, string Feature, string Provider, Func<string?, bool> Model)[] definitions =
        [
            ("speaking_listen", "Speaking: MiMo listens (OpenCode)", AiFeatureCodes.PlacementSpeakingListen, PlacementRatingService.SpeakingProviderCode, _ => true),
            ("speaking_rate", "Speaking: DeepSeek V4.1 Flash rates (OpenCode)", AiFeatureCodes.PlacementSpeakingRate, PlacementRatingService.SpeakingProviderCode, IsPrimaryRater),
            ("speaking_rate_second", "Speaking: second rater when DeepSeek fails (OpenCode)", AiFeatureCodes.PlacementSpeakingRate, PlacementRatingService.SpeakingProviderCode, m => !IsPrimaryRater(m)),
            ("writing_rate", "Writing: DeepSeek V4.1 Flash rates (OpenCode)", AiFeatureCodes.PlacementWritingRate, PlacementRatingService.WritingProviderCode, IsPrimaryRater),
            ("writing_rate_second", "Writing: second rater when DeepSeek fails (OpenCode)", AiFeatureCodes.PlacementWritingRate, PlacementRatingService.WritingProviderCode, m => !IsPrimaryRater(m)),
        ];
        double? Rate(int part, int whole) => whole == 0 ? null : Math.Round(100.0 * part / whole, 1);
        var routeStats = new List<PlacementOpsRouteStat>();
        foreach (var definition in definitions)
        {
            var set = rows.Where(r => r.FeatureCode == definition.Feature
                && string.Equals(r.ProviderId, definition.Provider, StringComparison.OrdinalIgnoreCase)
                && definition.Model(r.Model)).ToList();
            var ok = set.Where(r => r.Outcome == AiCallOutcome.Success).ToList();
            var set24 = set.Where(r => r.CreatedAt >= day).ToList();
            var latencies = ok.Select(r => (double)r.LatencyMs).OrderBy(x => x).ToList();
            routeStats.Add(new PlacementOpsRouteStat(
                definition.Route, definition.Label, definition.Provider,
                set.Count, ok.Count, Rate(ok.Count, set.Count),
                set24.Count, set24.Count(r => r.Outcome == AiCallOutcome.Success), Rate(set24.Count(r => r.Outcome == AiCallOutcome.Success), set24.Count),
                Percentile(latencies, 0.5), Percentile(latencies, 0.95),
                set.Sum(r => (long)r.PromptTokens + r.CompletionTokens),
                Math.Round(set.Sum(r => r.CostEstimateUsd), 4)));
        }
        PlacementOpsRouteStat RouteOf(string key) => routeStats.First(r => r.Route == key);
        double? Combined(params string[] keys)
        {
            var calls = keys.Sum(k => RouteOf(k).Calls30d);
            var good = keys.Sum(k => RouteOf(k).Succeeded30d);
            return Rate(good, calls);
        }
        double? FallbackShare(string primary, string fallback)
        {
            var whole = RouteOf(primary).Succeeded30d + RouteOf(fallback).Succeeded30d;
            return Rate(RouteOf(fallback).Succeeded30d, whole);
        }
        // Every route is on OpenCode: one subscription, one provider. The fallback shares are the part of the successful
        // ratings that the second rater made because DeepSeek failed.
        var openCodeCalls30d = routeStats.Sum(r => r.Calls30d);
        var openCodeTokens30d = routeStats.Sum(r => r.Tokens30d);
        var openCodeCost30d = routeStats.Sum(r => r.CostUsd30d);
        var openCodeCalls24h = routeStats.Sum(r => r.Calls24h);
        var summary = new PlacementOpsRouteSummary(
            Combined("speaking_listen", "speaking_rate"),
            Combined("writing_rate"),
            FallbackShare("writing_rate", "writing_rate_second"),
            FallbackShare("speaking_rate", "speaking_rate_second"),
            openCodeCalls30d, openCodeTokens30d, openCodeCost30d, openCodeCalls24h);

        return new PlacementOpsTracking(
            Calls24h: rows.Count(r => r.CreatedAt >= day),
            Failed24h: failures.Count(r => r.CreatedAt >= day),
            Calls30d: rows.Count,
            Failed30d: failures.Count,
            FailuresByReason30d: byReason,
            LastSuccessAt: lastSuccess?.CreatedAt.ToString("o", CultureInfo.InvariantCulture),
            RecentFailures: failures.Take(10)
                .Select(r => new PlacementOpsRequestFailure(
                    r.CreatedAt.ToString("o", CultureInfo.InvariantCulture),
                    r.FeatureCode,
                    string.IsNullOrWhiteSpace(r.ErrorCode) ? "unknown" : r.ErrorCode!,
                    r.ErrorMessage,
                    r.PolicyTrace))
                .ToList(),
            Routes: routeStats,
            Summary: summary);
    }

    // ── Per-attempt trace (owner order 2026-10-23: verify one real attempt end to end) ──

    private const int RecentAttemptSessions = 5;

    // A placement operation's resource id is "plc:" + 16 hex (session and task) + ":" + 12 hex + a step suffix:
    // "-l1"/"-l2" the listener and its backup, "-g" the second rater (Writing: "-f-g"), "-r2" the quick retry of any of them.
    private const int ResourceIdBaseLength = 33;

    private static string AttemptStepOf(string feature, string suffix)
    {
        var quickRetry = suffix.EndsWith("-r2", StringComparison.Ordinal);
        var tag = quickRetry ? suffix[..^3] : suffix;
        var step = feature == AiFeatureCodes.PlacementSpeakingListen
            ? (tag == "-l2" ? "Listener (backup model)" : "Listener")
            : (tag.EndsWith("-g", StringComparison.Ordinal) ? "Second rater" : "Rater");
        return quickRetry ? step + ", quick retry" : step;
    }

    /// <summary>The last few attempts, one row per submitted task. Unreadable usage data must never break the report, so a failure here
    /// yields an empty list.</summary>
    private async Task<IReadOnlyList<PlacementOpsAttemptTrace>> BuildAttemptTracesAsync(
        IReadOnlyList<PlacementSessionState> sessions, CancellationToken ct)
    {
        try
        {
            var recent = sessions
                .Where(s => s.SpkState.SubmittedTasks.Count + s.WrtState.SubmittedTasks.Count > 0)
                .OrderByDescending(s => s.CreatedAt, StringComparer.Ordinal)
                .Take(RecentAttemptSessions)
                .ToList();
            if (recent.Count == 0) return [];

            var sessionIds = recent.Select(s => s.SessionId).ToList();
            var savedStatus = (await db.PlacementResults.AsNoTracking()
                    .Where(r => sessionIds.Contains(r.SessionId))
                    .Select(r => new { r.SessionId, r.Status })
                    .ToListAsync(ct))
                .GroupBy(r => r.SessionId)
                .ToDictionary(g => g.Key, g => g.First().Status, StringComparer.Ordinal);

            var oldest = recent.Min(s => TryParse(s.CreatedAt, out var created) ? created : DateTimeOffset.MinValue);
            var usage = await db.AiUsageRecords.AsNoTracking()
                .Where(r => r.CreatedAt >= oldest && r.OperationId != null
                    && (r.FeatureCode == AiFeatureCodes.PlacementSpeakingRate
                        || r.FeatureCode == AiFeatureCodes.PlacementSpeakingListen
                        || r.FeatureCode == AiFeatureCodes.PlacementWritingRate))
                .Select(r => new { r.OperationId, r.FeatureCode, r.Model, r.CreatedAt, r.Outcome, r.ErrorCode, r.LatencyMs })
                .ToListAsync(ct);
            var operationIds = usage.Select(r => r.OperationId!).Distinct().ToList();
            var resourceByOperation = await db.AiOperations.AsNoTracking()
                .Where(o => operationIds.Contains(o.Id) && o.ResourceId != null)
                .Select(o => new { o.Id, o.ResourceId })
                .ToDictionaryAsync(o => o.Id, o => o.ResourceId!, ct);

            var callsByTask = new Dictionary<string, List<(DateTimeOffset At, PlacementOpsAttemptCall Call)>>(StringComparer.Ordinal);
            foreach (var row in usage)
            {
                if (!resourceByOperation.TryGetValue(row.OperationId!, out var resourceId)
                    || resourceId.Length < ResourceIdBaseLength || !resourceId.StartsWith("plc:", StringComparison.Ordinal))
                {
                    continue;
                }
                var key = resourceId[..20];
                if (!callsByTask.TryGetValue(key, out var list)) callsByTask[key] = list = new();
                list.Add((row.CreatedAt, new PlacementOpsAttemptCall(
                    row.CreatedAt.ToString("o", CultureInfo.InvariantCulture),
                    AttemptStepOf(row.FeatureCode, resourceId[ResourceIdBaseLength..]),
                    row.Model,
                    row.Outcome == AiCallOutcome.Success,
                    row.Outcome == AiCallOutcome.Success ? null : (string.IsNullOrWhiteSpace(row.ErrorCode) ? "unknown" : row.ErrorCode),
                    row.LatencyMs)));
            }

            var traces = new List<PlacementOpsAttemptTrace>();
            foreach (var session in recent)
            {
                foreach (var state in ProductiveStates(session))
                {
                    foreach (var taskId in state.SubmittedTasks.OrderBy(t => t, StringComparer.Ordinal))
                    {
                        state.TaskMeta.TryGetValue(taskId, out var meta);
                        var calls = callsByTask.TryGetValue(PlacementRatingService.ResourcePrefix(session.SessionId, taskId), out var found)
                            ? found.OrderBy(c => c.At).Select(c => c.Call).ToList()
                            : new List<PlacementOpsAttemptCall>();
                        var live = state.Ratings
                            .Where(r => string.Equals(r.TaskId, taskId, StringComparison.Ordinal) && r.SupersededBy == null)
                            .OrderByDescending(r => r.CreatedAt, StringComparer.Ordinal)
                            .FirstOrDefault();

                        var outcome = live is null
                            ? (string.IsNullOrEmpty(meta?.NextRatingAttemptAt) ? "pending" : "waiting")
                            : live.Rater == "pending_review" || !live.Usable || live.HumanReviewStatus == "queued" ? "sent_to_person" : "rated";
                        double? seconds = live is not null && TryParse(live.CreatedAt, out var ratedAt) && TryParse(meta?.SubmittedAt, out var submittedAt) && ratedAt >= submittedAt
                            ? Math.Round((ratedAt - submittedAt).TotalSeconds)
                            : null;

                        var listenerModel = calls
                            .Where(c => c.Step.StartsWith("Listener", StringComparison.Ordinal) && c.Succeeded)
                            .Select(c => c.Model)
                            .FirstOrDefault(m => !string.IsNullOrWhiteSpace(m));

                        traces.Add(new PlacementOpsAttemptTrace(
                            session.SessionId.Length > 8 ? session.SessionId[..8] : session.SessionId,
                            session.CreatedAt,
                            state.Module,
                            taskId,
                            meta?.SubmittedAt,
                            outcome,
                            listenerModel,
                            live is null ? null : live.Rater == "ai" ? (live.Model ?? "ai") : live.Rater,
                            seconds,
                            calls.Count(c => !c.Succeeded),
                            calls.Any(c => c.Step.StartsWith("Second rater", StringComparison.Ordinal) || c.Step.StartsWith("Listener (backup", StringComparison.Ordinal)),
                            savedStatus.GetValueOrDefault(session.SessionId),
                            calls));
                    }
                }
            }
            return traces;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Placement ops: the per-attempt trace could not be built.");
            return [];
        }
    }

    // ── Alert rules (closure specification, section 18.3) ────────────────────

    private static string Minutes(double seconds) =>
        seconds < 90 ? $"{seconds:0} s" : $"{seconds / 60.0:0.#} min";

    private static List<PlacementOpsAlert> BuildAlerts(
        PlacementOpsTruth truth,
        PlacementOpsProcessing processing,
        PlacementOpsTraffic traffic,
        PlacementOpsCost cost,
        PlacementOpsTracking tracking,
        DateTimeOffset now)
    {
        var alerts = new List<PlacementOpsAlert>();

        // (a) Engine readiness: the test is switched on but cannot start new attempts.
        if (truth.Enabled && !truth.EngineReady)
        {
            alerts.Add(new PlacementOpsAlert("placement_not_ready", "critical", "Placement test is not ready",
                $"The placement test is switched on but its readiness gate is closed ({truth.BankProblemCount} item-bank problem(s)); new attempts are refused."));
        }
        else if (traffic.NotReady10m >= NotReadyRepeatCount)
        {
            alerts.Add(new PlacementOpsAlert("placement_not_ready", "critical", "Placement attempts refused",
                $"{traffic.NotReady10m} attempt(s) were refused in the last 10 minutes because the engine was not ready."));
        }
        if (truth.Enabled && truth.ReadinessGateDisabled)
        {
            alerts.Add(new PlacementOpsAlert("placement_gate_disabled", "warning", "Readiness gate is bypassed",
                "The item-bank readiness gate is off (Admin > Settings > All backend tunables > Placement), so attempts can start on an unverified item bank. Turn it back on."));
        }

        // (b) More than 2 percent of placement requests failed over 10 minutes.
        if (traffic.Requests10m >= ErrorRateMinRequests && traffic.ErrorRate10mPercent > ErrorRateAlertPercent)
        {
            alerts.Add(new PlacementOpsAlert("placement_5xx_rate", "critical", "Placement server errors",
                $"{traffic.Errors5xx10m} of {traffic.Requests10m} placement requests failed with a server error in the last 10 minutes ({traffic.ErrorRate10mPercent:0.#}%)."));
        }

        // (c) Technical media replacement above 5 percent over 15 minutes.
        if (traffic.UnitsDelivered15m >= MediaRateMinUnits && traffic.MediaTechnicalRate15mPercent > MediaRateAlertPercent)
        {
            alerts.Add(new PlacementOpsAlert("placement_media_failures", "warning", "Listening / media failures",
                $"{traffic.MediaTechnical15m} of {traffic.UnitsDelivered15m} delivered items had to be replaced for a media problem in the last 15 minutes ({traffic.MediaTechnicalRate15mPercent:0.#}%)."));
        }

        // (d) Rejected recordings: the format error (the former engine's 415) should be zero.
        if (traffic.UploadsRejectedFormat15m >= RejectedUploadClusterCount)
        {
            alerts.Add(new PlacementOpsAlert("placement_upload_rejected", "critical", "Recordings refused as unsupported",
                $"{traffic.UploadsRejectedFormat15m} Speaking recordings were refused as an unsupported format in the last 15 minutes. A browser is sending a container the engine cannot read; check the server log for the signature and browser."));
        }

        // (e) Responses waiting for their assessment for too long.
        if (processing.OldestPendingSeconds is { } oldest)
        {
            var age = TimeSpan.FromSeconds(oldest);
            if (age >= PendingCriticalAge)
            {
                alerts.Add(new PlacementOpsAlert("placement_assessment_stuck", "critical", "Assessments are not finishing",
                    $"{processing.PendingTasks} response(s) are still waiting for their assessment; the oldest has waited {Minutes(oldest)}."));
            }
            else if (age >= PendingWarningAge || processing.PendingTasks - processing.WaitingForRetry >= 10)
            {
                alerts.Add(new PlacementOpsAlert("placement_assessment_slow", "warning", "Assessments are slow",
                    $"{processing.PendingTasks - processing.WaitingForRetry} response(s) are waiting for their assessment; the oldest has waited {Minutes(oldest)}."));
            }
        }
        else if (processing.PendingTasks - processing.WaitingForRetry >= 10)
        {
            alerts.Add(new PlacementOpsAlert("placement_assessment_slow", "warning", "Assessments are queuing",
                $"{processing.PendingTasks - processing.WaitingForRetry} response(s) are waiting for their assessment."));
        }

        // (e2) Responses held for the automatic retry after a temporary provider error. They are not lost and not
        // with a person: the rating sweep retries each one every 15 minutes (for up to a day) on its own.
        if (processing.WaitingForRetry > 0)
        {
            var reasons = string.Join(", ", processing.RetryReasons.OrderByDescending(p => p.Value).Take(3).Select(p => $"{p.Key} x{p.Value}"));
            alerts.Add(new PlacementOpsAlert("placement_provider_retrying", "warning", "Waiting for the AI provider",
                $"{processing.WaitingForRetry} response(s) are held for an automatic retry every 15 minutes after a temporary provider problem ({reasons}). Next attempt: {processing.NextRetryAt ?? "soon"}. Nothing needs doing unless this does not clear."));
        }
        if (processing.RetriesExhausted30d > 0)
        {
            alerts.Add(new PlacementOpsAlert("placement_retries_exhausted", "critical", "Automatic retries ran out",
                $"{processing.RetriesExhausted30d} response(s) in the last 30 days were still unrated after a day of automatic retries and were queued for human review. Check the OpenCode provider."));
        }

        // (e3) Request tracking: placement AI calls failing in the last day.
        if (tracking.Calls24h >= 4 && tracking.Failed24h * 4 >= tracking.Calls24h)
        {
            var top = tracking.FailuresByReason30d.Count == 0 ? "unknown" : tracking.FailuresByReason30d.First().Key;
            alerts.Add(new PlacementOpsAlert("placement_ai_failures", "warning", "Placement AI calls are failing",
                $"{tracking.Failed24h} of {tracking.Calls24h} placement AI calls failed in the last 24 hours (most common reason over 30 days: {top}). The Request tracking block lists each one."));
        }

        // (f) Cost per completed attempt above twice the recent stable baseline.
        var recent = cost.Last24h;
        var baseline = cost.Baseline14d;
        if (recent.CompletedAttempts >= CostSpikeMinAttempts
            && baseline.CompletedAttempts >= CostSpikeMinAttempts
            && recent.CostPerAttemptUsd is { } recentPer
            && baseline.CostPerAttemptUsd is { } baselinePer
            && baselinePer > 0m
            && recentPer > baselinePer * (decimal)CostSpikeFactor)
        {
            alerts.Add(new PlacementOpsAlert("placement_cost_spike", "warning", "Cost per placement attempt is up",
                $"The last 24 hours cost ${recentPer:0.000} per completed attempt against ${baselinePer:0.000} over the 14 days before (more than {CostSpikeFactor:0}x)."));
        }

        if (truth.Enabled && (!truth.SpeakingRaterConfigured || !truth.WritingRaterConfigured))
        {
            alerts.Add(new PlacementOpsAlert("placement_rater_missing", "warning", "Automated assessment is not fully configured",
                "Responses are queued for human review until the OpenCode provider is active with its key (Admin > AI providers)."));
        }
        if (cost.SpeakingPriceMissing)
        {
            alerts.Add(new PlacementOpsAlert("placement_speaking_price_missing", "info", "Speaking price is not set",
                "Speaking assessments recorded tokens but no cost, so the Speaking cost is under-counted. Set the price on the gemini-pronunciation-audio provider row."));
        }

        return alerts;
    }

    public static string AlertRoute => AdminRoute;
}

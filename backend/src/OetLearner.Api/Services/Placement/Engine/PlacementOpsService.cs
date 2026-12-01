using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Settings;
using Tun = OetLearner.Api.Services.TunableConfig.Tunables;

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
    IReadOnlyList<PlacementOpsRetryAttempt> Log,
    // The full session id (admin only, the same id the review console opens): the "Retry now" action needs it.
    string SessionId = "");

public sealed record PlacementOpsRetryAttempt(string At, string Reason, string? Detail);

/// <summary>The answer to an admin's "Retry now" on a held rating.</summary>
public sealed record PlacementOpsRetryNowResult(bool Accepted, string Message);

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
    double SpeakingAudioSeconds30d,
    // Recorded placement AI spend so far today and so far this month (UTC): the figures the spend alerts compare with.
    decimal SpendTodayUsd = 0m,
    decimal SpendMonthUsd = 0m);

// ── Measured cost report (owner specification C-02, 1 Dec 2026) ──────────────
// Every figure below is derived from recorded provider calls (AiUsageRecords joined to their operation by task) and the stored
// sessions. Nothing is a price list or an estimate: a number that cannot be measured is null ("not measured"), and a call that
// recorded tokens but no cost is counted as unpriced, so a cost shown beside it is a lower bound, never a silent zero.

/// <summary>A setting that changes what the placement test costs, with the value in force now.</summary>
public sealed record PlacementOpsCostLever(string Key, string Label, string Value, string Effect);

/// <summary>One skill: the recurring cost of a complete attempt for that skill alone. Listening and Reading are marked
/// deterministically, so their AI cost is exactly zero by construction.</summary>
public sealed record PlacementOpsSkillCost(
    string Skill,
    bool AiMarked,
    string Marking,
    int AiCalls,
    int FailedCalls,
    int UnpricedCalls,
    long PromptTokens,
    long CompletionTokens,
    double AudioSeconds,
    decimal SpendUsd,
    int SuccessfulAssessments,
    decimal? CostPerSuccessfulAssessmentUsd,
    decimal? MeanPerAttemptUsd,
    decimal? P95PerAttemptUsd,
    long? MeanDeliveredBytesPerAttempt,
    long? MeanStoredBytesPerAttempt);

/// <summary>A complete four-skill attempt: mean, 95th percentile and the fully loaded cost (every placement call, including
/// attempts that were never finished, divided by the completed ones).</summary>
public sealed record PlacementOpsAttemptCost(
    decimal? MeanUsd,
    decimal? P95Usd,
    decimal? MaxUsd,
    decimal? FullyLoadedMeanUsd,
    decimal SpendUsd30d,
    long? MeanStoredBytes,
    long? MeanDeliveredBytes);

/// <summary>What failures and retries cost. A follow-up call is one made only because an earlier call failed (the backup
/// listener, the second rater, the quick retry).</summary>
public sealed record PlacementOpsFailureCost(
    int TotalCalls,
    int FailedCalls,
    double? FailedSharePercent,
    decimal FailedCostUsd,
    decimal? CostPerFailedCallUsd,
    int FollowUpCalls,
    decimal FollowUpCostUsd,
    decimal? CostPerFollowUpCallUsd,
    int TasksRated,
    int TasksRetried,
    double? RetriedTaskSharePercent,
    int UnattributedCalls);

/// <summary>The cost of a number of completed tests at the measured mean, 95th percentile and fully loaded mean.</summary>
public sealed record PlacementOpsProjection(
    int CompletedTests,
    decimal? AtMeanUsd,
    decimal? AtP95Usd,
    decimal? AtFullyLoadedUsd,
    long? StoredBytes,
    long? DeliveredBytes);

/// <summary>Audio the platform keeps: shipped recordings and generated accent variants (sizes from the files and the audio index).</summary>
public sealed record PlacementOpsAudioStorage(
    int ShippedAssets,
    long ShippedBytes,
    int VariantsApproved,
    int VariantsPending,
    int VariantsRejected,
    long VariantBytes);

/// <summary>Spend and abuse figures next to the limits an admin has set (0 = off).</summary>
public sealed record PlacementOpsBudget(
    decimal SpendTodayUsd,
    decimal SpendMonthUsd,
    decimal SpendAlertDayUsd,
    decimal SpendAlertMonthUsd,
    int MaxStartsPer24h,
    int StartsLast24h,
    int LearnersStarting24h,
    int MaxStartsPerLearner24h);

public sealed record PlacementOpsCostReport(
    int WindowDays,
    int CompletedAttempts,
    bool EnoughData,
    int MinAttempts,
    string Note,
    bool PriceMissing,
    IReadOnlyList<PlacementOpsSkillCost> Skills,
    PlacementOpsAttemptCost Attempt,
    PlacementOpsFailureCost Failures,
    IReadOnlyList<PlacementOpsProjection> Projections,
    PlacementOpsAudioStorage Audio,
    PlacementOpsBudget Budget,
    IReadOnlyList<PlacementOpsCostLever> Levers);

public sealed record PlacementOpsSnapshot(
    string GeneratedAt,
    PlacementOpsTruth Truth,
    PlacementOpsProcessing Processing,
    PlacementOpsTraffic Traffic,
    PlacementOpsCost Cost,
    PlacementOpsTracking Tracking,
    IReadOnlyList<PlacementOpsAlert> Alerts,
    PlacementOpsCostReport? CostReport = null);

public sealed class PlacementOpsService(
    IPlacementSessionStore store,
    PlacementSeedBankProvider banks,
    PlacementAssessmentService assessment,
    IPlacementRatingService rating,
    IRuntimeSettingsProvider settings,
    PlacementAudioCatalog audioCatalog,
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
    private static decimal SpendAlertDayUsd => (decimal)Tun.PlacementSpendAlertDayUsd.Value;
    private static decimal SpendAlertMonthUsd => (decimal)Tun.PlacementSpendAlertMonthUsd.Value;
    private static double AiFailureAlertPercent => Tun.PlacementAiFailureAlertPercent.Value;
    private static int AiFailureMinCalls => Tun.PlacementAiFailureMinCalls.Value;

    private const string AdminRoute = "/admin/placement";

    public async Task<PlacementOpsSnapshot> GetSnapshotAsync(CancellationToken ct, bool includeCostReport = true)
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
        var usage = await LoadUsageAsync(now, ct);
        var cost = BuildCost(sessions, usage, now);
        var tracking = (await BuildTrackingAsync(now, ct)) with { RecentAttempts = await BuildAttemptTracesAsync(sessions, ct) };
        var alerts = BuildAlerts(truth, processing, traffic, cost, tracking, now);

        // The measured cost report is extra detail: if it cannot be built the rest of the report still stands.
        // The alert pass (every 5 minutes) only needs the spend lines, so it skips this heavier report.
        PlacementOpsCostReport? costReport = null;
        if (includeCostReport)
        {
            try
            {
                costReport = BuildCostReport(sessions, usage, cost, now);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Placement ops: the measured cost report could not be built.");
            }
        }

        return new PlacementOpsSnapshot(now.ToString("o", CultureInfo.InvariantCulture), truth, processing, traffic, cost, tracking, alerts, costReport);
    }

    /// <summary>"Retry now" for one held rating (an admin's explicit click, owner specification C-03 safe reprocessing). It only
    /// brings the stored next-attempt time forward; it never calls a provider itself. The rating sweep (every 2 minutes) then
    /// takes the one claim that every automatic attempt takes, so a double click, two admins or the schedule can never start
    /// the same attempt twice in this process. A response that is not held (it already has a rating, a person has it, or no
    /// automatic attempt has failed yet) is refused with the reason.</summary>
    public async Task<PlacementOpsRetryNowResult> RetryHeldRatingNowAsync(string? sessionId, string? taskId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(taskId))
        {
            return new PlacementOpsRetryNowResult(false, "Say which response to retry.");
        }

        for (var attempt = 0; attempt < 3; attempt++)
        {
            var loaded = await store.GetAsync(sessionId, ct);
            if (loaded is null)
            {
                return new PlacementOpsRetryNowResult(false, "That attempt no longer exists.");
            }

            var session = loaded.Session;
            var state = ProductiveStates(session).FirstOrDefault(s => s.SubmittedTasks.Contains(taskId));
            if (state is null)
            {
                return new PlacementOpsRetryNowResult(false, "That response was not submitted.");
            }
            if (state.Ratings.Any(r => r.SupersededBy == null && string.Equals(r.TaskId, taskId, StringComparison.Ordinal)))
            {
                return new PlacementOpsRetryNowResult(false, "That response already has its rating.");
            }
            if (!state.TaskMeta.TryGetValue(taskId, out var meta) || string.IsNullOrEmpty(meta.NextRatingAttemptAt))
            {
                return new PlacementOpsRetryNowResult(false, "That response is not waiting for an automatic retry: it is being rated right now, or a person has it.");
            }
            // An attempt another process has already claimed is pushed well past the retry interval: bringing it forward
            // would let a second process start a second rating, so it is left alone.
            if (TryParse(meta.NextRatingAttemptAt, out var dueAt) && TryParse(meta.LastRatingErrorAt, out var failedAt)
                && dueAt > failedAt.AddMinutes(Tun.PlacementRatingRetryMinutes.Value + 2))
            {
                return new PlacementOpsRetryNowResult(false, "An attempt is already running for this response.");
            }

            meta.NextRatingAttemptAt = clock.GetUtcNow().ToString("o", CultureInfo.InvariantCulture);
            session.StateVersion += 1;
            try
            {
                await store.SaveAsync(session, loaded.Version, ct);
            }
            catch (PlacementEngineException ex) when (ex.Kind == "conflict")
            {
                // Another writer got in first (the rating itself may have just landed): look again.
                await Task.Delay(Random.Shared.Next(20, 121), ct);
                continue;
            }

            logger.LogInformation(
                "Placement ops: an admin brought the automatic rating retry of session {SessionId} task {TaskId} forward.", sessionId, taskId);
            return new PlacementOpsRetryNowResult(true, "Done. The next automatic attempt starts within about 2 minutes.");
        }

        return new PlacementOpsRetryNowResult(false, "The attempt was updated at the same moment. Try again.");
    }

    /// <summary>Only the alert list (the admin alert center).</summary>
    public async Task<IReadOnlyList<PlacementOpsAlert>> GetAlertsAsync(CancellationToken ct) =>
        (await GetSnapshotAsync(ct, includeCostReport: false)).Alerts;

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
                            log.Skip(Math.Max(0, log.Count - 12)).Select(e => new PlacementOpsRetryAttempt(e.At, e.Reason, e.Detail)).ToList(),
                            session.SessionId));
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

    /// <summary>One recorded placement AI call. <see cref="ResourceId"/> is the resource id of the control-plane operation that
    /// made it ("plc:" + a hash of the session and task + ...), null when the call cannot be tied to a task.</summary>
    private sealed record UsageRow(
        string FeatureCode,
        DateTimeOffset CreatedAt,
        int PromptTokens,
        int CompletionTokens,
        decimal CostEstimateUsd,
        AiCallOutcome Outcome,
        string? ResourceId);

    private static bool IsSpeakingFeature(string featureCode) =>
        featureCode == AiFeatureCodes.PlacementSpeakingRate || featureCode == AiFeatureCodes.PlacementSpeakingListen;

    /// <summary>A call that succeeded and recorded tokens but no cost: the provider row has no price, so any cost shown for it is
    /// a lower bound, never a measured zero.</summary>
    private static bool IsUnpriced(UsageRow row) =>
        row.Outcome == AiCallOutcome.Success && row.PromptTokens + row.CompletionTokens > 0 && row.CostEstimateUsd <= 0m;

    /// <summary>Every placement AI call of the last 31 days, each with the resource id of its operation, so one pass over the
    /// usage log feeds both the cost windows and the measured cost report.</summary>
    private async Task<IReadOnlyList<UsageRow>> LoadUsageAsync(DateTimeOffset now, CancellationToken ct)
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
                r.OperationId,
            })
            .ToListAsync(ct);

        var operationIds = rows.Where(r => r.OperationId != null).Select(r => r.OperationId!).Distinct().ToList();
        var resourceByOperation = operationIds.Count == 0
            ? new Dictionary<string, string>()
            : await db.AiOperations.AsNoTracking()
                .Where(o => operationIds.Contains(o.Id) && o.ResourceId != null)
                .Select(o => new { o.Id, o.ResourceId })
                .ToDictionaryAsync(o => o.Id, o => o.ResourceId!, ct);

        return rows
            .Select(r => new UsageRow(
                r.FeatureCode,
                r.CreatedAt,
                r.PromptTokens,
                r.CompletionTokens,
                r.CostEstimateUsd,
                r.Outcome,
                r.OperationId != null && resourceByOperation.TryGetValue(r.OperationId, out var resourceId) ? resourceId : null))
            .ToList();
    }

    private static PlacementOpsCost BuildCost(
        IReadOnlyList<PlacementSessionState> sessions, IReadOnlyList<UsageRow> rows, DateTimeOffset now)
    {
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

        // Spend so far today and this month (UTC): what the admin-set spend alerts compare with.
        var utcNow = now.UtcDateTime;
        var dayStart = new DateTimeOffset(utcNow.Date, TimeSpan.Zero);
        var monthStart = new DateTimeOffset(utcNow.Year, utcNow.Month, 1, 0, 0, 0, TimeSpan.Zero);

        return new PlacementOpsCost(
            SpeakingCalls30d: rows.Count(r => r.FeatureCode == AiFeatureCodes.PlacementSpeakingRate),
            WritingCalls30d: rows.Count(r => r.FeatureCode == AiFeatureCodes.PlacementWritingRate),
            FailedCalls30d: rows.Count(r => r.Outcome != AiCallOutcome.Success),
            PromptTokens30d: rows.Sum(r => (long)r.PromptTokens),
            CompletionTokens30d: rows.Sum(r => (long)r.CompletionTokens),
            Last24h: Window(now.AddHours(-24), now.AddMinutes(1)),
            Baseline14d: Window(now.AddDays(-15), now.AddHours(-24)),
            Last30d: Window(now.AddDays(-30), now.AddMinutes(1)),
            // Measured, not assumed: a Speaking call that recorded tokens but no cost means the provider row has no price,
            // so the Speaking spend above is a lower bound.
            SpeakingPriceMissing: rows.Any(r => IsSpeakingFeature(r.FeatureCode) && IsUnpriced(r)),
            SpeakingAudioSeconds30d: SubmittedAudioSeconds(sessions, now.AddDays(-30)),
            SpendTodayUsd: Math.Round(rows.Where(r => r.CreatedAt >= dayStart).Sum(r => r.CostEstimateUsd), 4),
            SpendMonthUsd: Math.Round(rows.Where(r => r.CreatedAt >= monthStart).Sum(r => r.CostEstimateUsd), 4));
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

    // ── Measured cost report (owner specification C-02, 1 Dec 2026) ──────────

    private const int ReportWindowDays = 30;
    private const string TaskKeyPrefix = "plc:";

    // "plc:" + 16 hex characters: the part of a placement operation's resource id that is the same for every call
    // made for one session task (see PlacementRatingService.ResourcePrefix).
    private const int TaskKeyLength = 20;

    private static string? TaskKeyOf(string? resourceId) =>
        resourceId is { Length: >= TaskKeyLength } && resourceId.StartsWith(TaskKeyPrefix, StringComparison.Ordinal)
            ? resourceId[..TaskKeyLength]
            : null;

    /// <summary>A call made only because an earlier call failed: the backup listener, the second rater or the quick retry
    /// (the step suffix of its resource id, see <see cref="AttemptStepOf"/>).</summary>
    private static bool IsFollowUpCall(string? resourceId)
    {
        if (resourceId is null || resourceId.Length <= ResourceIdBaseLength) return false;
        var suffix = resourceId[ResourceIdBaseLength..];
        return suffix.EndsWith("-r2", StringComparison.Ordinal)
            || suffix.EndsWith("-g", StringComparison.Ordinal)
            || string.Equals(suffix, "-l2", StringComparison.Ordinal);
    }

    private static decimal? PercentileDecimal(IReadOnlyList<decimal> sorted, double p)
    {
        if (sorted.Count == 0) return null;
        var index = (int)Math.Ceiling(p * sorted.Count) - 1;
        index = Math.Min(Math.Max(index, 0), sorted.Count - 1);
        return Math.Round(sorted[index], 4);
    }

    private static long? MeanLong(IReadOnlyCollection<long> values) =>
        values.Count == 0 ? null : (long)Math.Round(values.Average());

    private static PlacementOpsSkillCost AiSkillCost(
        string skill,
        string marking,
        IReadOnlyList<UsageRow> skillRows,
        double audioSeconds,
        int successful,
        List<decimal> perAttempt,
        long? meanDelivered,
        long? meanStored)
    {
        var spend = skillRows.Sum(r => r.CostEstimateUsd);
        var sorted = perAttempt.OrderBy(c => c).ToList();
        return new PlacementOpsSkillCost(
            skill,
            true,
            marking,
            skillRows.Count,
            skillRows.Count(r => r.Outcome != AiCallOutcome.Success),
            skillRows.Count(r => IsUnpriced(r)),
            skillRows.Sum(r => (long)r.PromptTokens),
            skillRows.Sum(r => (long)r.CompletionTokens),
            audioSeconds,
            Math.Round(spend, 4),
            successful,
            successful == 0 ? null : Math.Round(spend / successful, 4),
            perAttempt.Count == 0 ? null : Math.Round(perAttempt.Average(), 4),
            PercentileDecimal(sorted, 0.95),
            meanDelivered,
            meanStored);
    }

    /// <summary>The settings that change what the placement test costs, with the value in force now.</summary>
    private static IReadOnlyList<PlacementOpsCostLever> CostLevers()
    {
        static string Whole(int value) => value.ToString(CultureInfo.InvariantCulture);
        static string OnOff(bool value) => value ? "On" : "Off";
        static string Money(double value) => value <= 0 ? "Off (0)" : "$" + value.ToString("0.##", CultureInfo.InvariantCulture);
        static string Limit(int value) => value <= 0 ? "Unlimited (0)" : Whole(value);

        return new List<PlacementOpsCostLever>
        {
            new PlacementOpsCostLever(Tun.PlacementRatingModel.Key, "Rater model", Tun.PlacementRatingModel.Value,
                "Rates every Writing response and every Speaking report. A cheaper model lowers the cost of every attempt."),
            new PlacementOpsCostLever(Tun.PlacementRatingEffort.Key, "Rater reasoning effort", Tun.PlacementRatingEffort.Value,
                "How deeply the rater thinks. A lower effort uses fewer tokens per rating."),
            new PlacementOpsCostLever(Tun.PlacementListenerModel.Key, "Listener model", Tun.PlacementListenerModel.Value,
                "Hears each Speaking recording once and writes the report the rater uses."),
            new PlacementOpsCostLever(Tun.PlacementListenerEffort.Key, "Listener reasoning effort", Tun.PlacementListenerEffort.Value,
                "How deeply the listener thinks. A lower effort uses fewer tokens per recording."),
            new PlacementOpsCostLever(Tun.PlacementSecondRaterEnabled.Key, "Second rater when the rater fails", OnOff(Tun.PlacementSecondRaterEnabled.Value),
                "On: a rating that failed is repeated once on the second rater (one more call). Off: it waits for the automatic retry instead."),
            new PlacementOpsCostLever(Tun.PlacementSecondRaterModel.Key, "Second rater model", Tun.PlacementSecondRaterModel.Value,
                "Used only after the rater fails."),
            new PlacementOpsCostLever(Tun.PlacementSpeakingMaxTokens.Key, "Speaking rating answer length", Whole(Tun.PlacementSpeakingMaxTokens.Value),
                "Output-length parameter of the Speaking rating call (includes reasoning tokens)."),
            new PlacementOpsCostLever(Tun.PlacementWritingMaxTokens.Key, "Writing rating answer length", Whole(Tun.PlacementWritingMaxTokens.Value),
                "Output-length parameter of the Writing rating call (includes reasoning tokens)."),
            new PlacementOpsCostLever(Tun.PlacementListenMaxTokens.Key, "Listening report answer length", Whole(Tun.PlacementListenMaxTokens.Value),
                "Output-length parameter of the Speaking listening call."),
            new PlacementOpsCostLever(Tun.PlacementMaxCandidateTextChars.Key, "Longest candidate text rated", Whole(Tun.PlacementMaxCandidateTextChars.Value),
                "A longer Writing text is cut to this before it is sent to the rater, so one response cannot cost without limit."),
            new PlacementOpsCostLever(Tun.PlacementMaxRecordingMb.Key, "Largest Speaking recording", Whole(Tun.PlacementMaxRecordingMb.Value) + " MB",
                "Largest recording the server accepts and stores."),
            new PlacementOpsCostLever(Tun.PlacementMaxInlineAudioMb.Key, "Largest recording rated automatically", Whole(Tun.PlacementMaxInlineAudioMb.Value) + " MB",
                "A larger recording is queued for a person instead of being sent to the listener."),
            new PlacementOpsCostLever(Tun.PlacementRatingRetryMinutes.Key, "Automatic retry interval", Whole(Tun.PlacementRatingRetryMinutes.Value) + " minutes",
                "A longer wait means fewer calls against a provider that is down."),
            new PlacementOpsCostLever(Tun.PlacementProviderGate.Key, "Parallel rating calls", Whole(Tun.PlacementProviderGate.Value),
                "Most provider calls in flight at once per process, so a burst of submissions cannot flood the provider."),
            new PlacementOpsCostLever(Tun.PlacementMaxStartsPer24h.Key, "Attempts one learner may start per 24 hours", Limit(Tun.PlacementMaxStartsPer24h.Value),
                "Abuse protection: stops one account from starting attempt after attempt. Off until the owner approves a number."),
            new PlacementOpsCostLever(Tun.PlacementSpendAlertDayUsd.Key, "Alert: spend per day", Money(Tun.PlacementSpendAlertDayUsd.Value),
                "Tells the admins when today's placement AI spend reaches this line. Alert only: nothing is stopped."),
            new PlacementOpsCostLever(Tun.PlacementSpendAlertMonthUsd.Key, "Alert: spend per month", Money(Tun.PlacementSpendAlertMonthUsd.Value),
                "Tells the admins when this month's placement AI spend reaches this line. Alert only: nothing is stopped."),
        };
    }

    private PlacementOpsCostReport BuildCostReport(
        IReadOnlyList<PlacementSessionState> sessions,
        IReadOnlyList<UsageRow> rows,
        PlacementOpsCost cost,
        DateTimeOffset now)
    {
        var bank = banks.Bank;
        var windowStart = now.AddDays(-ReportWindowDays);
        var windowRows = rows.Where(r => r.CreatedAt >= windowStart).ToList();
        var speakingRows = windowRows.Where(r => IsSpeakingFeature(r.FeatureCode)).ToList();
        var writingRows = windowRows.Where(r => r.FeatureCode == AiFeatureCodes.PlacementWritingRate).ToList();

        // What each session task cost, from every call recorded for it (failed calls and retries included).
        var costByTask = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (TaskKeyOf(row.ResourceId) is not { } key) continue;
            costByTask.TryGetValue(key, out var soFar);
            costByTask[key] = soFar + row.CostEstimateUsd;
        }

        // Successful assessments (a live, usable automated rating) and retried tasks, for tasks submitted in the window.
        var spkSuccessful = 0;
        var wrtSuccessful = 0;
        var tasksRated = 0;
        var tasksRetried = 0;
        foreach (var session in sessions)
        {
            foreach (var state in ProductiveStates(session))
            {
                foreach (var taskId in state.SubmittedTasks)
                {
                    state.TaskMeta.TryGetValue(taskId, out var meta);
                    if (!TryParse(meta?.SubmittedAt, out var submittedAt) || submittedAt < windowStart) continue;

                    var live = state.Ratings.FirstOrDefault(r => r.SupersededBy == null && string.Equals(r.TaskId, taskId, StringComparison.Ordinal));
                    if (live is not null) tasksRated++;
                    if (meta is { RatingAttempts: > 0 }) tasksRetried++;
                    if (live is { Rater: "ai", Usable: true })
                    {
                        if (ReferenceEquals(state, session.SpkState)) spkSuccessful++;
                        else wrtSuccessful++;
                    }
                }
            }
        }

        // Audio sizes: the shipped recording of an asset, or the clip an attempt would hear when an approved variant serves it.
        var sizeCache = new Dictionary<string, long>(StringComparer.Ordinal);
        long ShippedBytes(string assetId)
        {
            if (sizeCache.TryGetValue(assetId, out var known)) return known;
            long size = 0;
            try
            {
                var path = bank.Mp3PathFor(assetId);
                if (path is not null) size = new FileInfo(path).Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                size = 0;
            }
            sizeCache[assetId] = size;
            return size;
        }
        long AudioBytes(string assetId, string sessionId)
        {
            var choice = audioCatalog.ChooseFor(assetId, sessionId, null);
            return choice.VariantId is { } variantId ? (audioCatalog.Find(variantId)?.SizeBytes ?? 0L) : ShippedBytes(assetId);
        }

        // Per completed attempt (both productive parts finished in the window): cost, audio delivered and data stored.
        var spkCosts = new List<decimal>();
        var wrtCosts = new List<decimal>();
        var attemptCosts = new List<decimal>();
        var listeningDelivered = new List<long>();
        var speakingDelivered = new List<long>();
        var speakingStored = new List<long>();
        var writingStored = new List<long>();
        var attemptStored = new List<long>();
        var attemptDelivered = new List<long>();
        foreach (var session in sessions)
        {
            if (AttemptCompletedAt(session) is not { } completedAt || completedAt < windowStart) continue;

            decimal spkCost = 0m;
            foreach (var taskId in session.SpkState.SubmittedTasks)
            {
                costByTask.TryGetValue(PlacementRatingService.ResourcePrefix(session.SessionId, taskId), out var taskCost);
                spkCost += taskCost;
            }
            decimal wrtCost = 0m;
            foreach (var taskId in session.WrtState.SubmittedTasks)
            {
                costByTask.TryGetValue(PlacementRatingService.ResourcePrefix(session.SessionId, taskId), out var taskCost);
                wrtCost += taskCost;
            }
            spkCosts.Add(spkCost);
            wrtCosts.Add(wrtCost);
            attemptCosts.Add(spkCost + wrtCost);

            var lsnBytes = session.LsnState.Responses
                .Select(r => bank.FindItem(r.ItemId)?.StimulusId)
                .Where(stimulusId => !string.IsNullOrEmpty(stimulusId))
                .Distinct(StringComparer.Ordinal)
                .Sum(stimulusId => AudioBytes(stimulusId!, session.SessionId));
            var promptBytes = session.SpkState.TaskIds.Sum(spokenId => AudioBytes(spokenId, session.SessionId));
            var recordingBytes = session.SpkState.Uploads.Values.SelectMany(list => list).Sum(upload => upload.SizeBytes);
            var textBytes = session.WrtState.Drafts.Values.Sum(text => (long)System.Text.Encoding.UTF8.GetByteCount(text));
            listeningDelivered.Add(lsnBytes);
            speakingDelivered.Add(promptBytes);
            speakingStored.Add(recordingBytes);
            writingStored.Add(textBytes);
            attemptDelivered.Add(lsnBytes + promptBytes);
            attemptStored.Add(recordingBytes + textBytes);
        }

        var attempts = attemptCosts.Count;
        var sortedAttempts = attemptCosts.OrderBy(c => c).ToList();
        decimal? meanAttempt = attempts == 0 ? null : Math.Round(attemptCosts.Average(), 4);
        decimal? p95Attempt = PercentileDecimal(sortedAttempts, 0.95);
        decimal? maxAttempt = attempts == 0 ? null : Math.Round(sortedAttempts[attempts - 1], 4);
        var windowSpend = windowRows.Sum(r => r.CostEstimateUsd);
        decimal? fullyLoaded = attempts == 0 ? null : Math.Round(windowSpend / attempts, 4);
        var meanStored = MeanLong(attemptStored);
        var meanDelivered = MeanLong(attemptDelivered);

        var minAttempts = Tun.PlacementCostProjectionMinAttempts.Value;
        var enough = attempts >= minAttempts;
        var note = attempts == 0
            ? "No attempt was completed in the last 30 days yet, so there is nothing to average. The figures appear when attempts complete."
            : enough
                ? $"Based on {attempts} completed attempt(s) in the last 30 days."
                : $"Based on {attempts} completed attempt(s) in the last 30 days: not enough data yet (at least {minAttempts} are needed before a mean or a 95th percentile means much). The figures are indicative only.";

        var skills = new List<PlacementOpsSkillCost>
        {
            new PlacementOpsSkillCost("Listening", false, "Marked by the stored answer key: no AI call, so no AI cost.",
                0, 0, 0, 0, 0, 0.0, 0m, 0, null, null, null, MeanLong(listeningDelivered), null),
            new PlacementOpsSkillCost("Reading", false, "Marked by the stored answer key: no AI call, so no AI cost.",
                0, 0, 0, 0, 0, 0.0, 0m, 0, null, null, null, null, null),
            AiSkillCost(
                "Speaking", "Automated rating on the OpenCode subscription: one listening call and one rating call per recording.",
                speakingRows, cost.SpeakingAudioSeconds30d, spkSuccessful, spkCosts, MeanLong(speakingDelivered), MeanLong(speakingStored)),
            AiSkillCost(
                "Writing", "Automated rating on the OpenCode subscription: one rating call per response.",
                writingRows, 0.0, wrtSuccessful, wrtCosts, null, MeanLong(writingStored)),
        };

        var failedRows = windowRows.Where(r => r.Outcome != AiCallOutcome.Success).ToList();
        var followUpRows = windowRows.Where(r => IsFollowUpCall(r.ResourceId)).ToList();
        var failedCost = failedRows.Sum(r => r.CostEstimateUsd);
        var followUpCost = followUpRows.Sum(r => r.CostEstimateUsd);
        var failures = new PlacementOpsFailureCost(
            windowRows.Count,
            failedRows.Count,
            windowRows.Count == 0 ? null : Math.Round(100.0 * failedRows.Count / windowRows.Count, 1),
            Math.Round(failedCost, 4),
            failedRows.Count == 0 ? null : Math.Round(failedCost / failedRows.Count, 4),
            followUpRows.Count,
            Math.Round(followUpCost, 4),
            followUpRows.Count == 0 ? null : Math.Round(followUpCost / followUpRows.Count, 4),
            tasksRated,
            tasksRetried,
            tasksRated == 0 ? null : Math.Round(100.0 * tasksRetried / tasksRated, 1),
            windowRows.Count(r => TaskKeyOf(r.ResourceId) is null));

        var projections = new List<PlacementOpsProjection>();
        foreach (var volume in new[] { 100, 1000, 10000 })
        {
            projections.Add(new PlacementOpsProjection(
                volume,
                meanAttempt is { } meanValue ? Math.Round(meanValue * volume, 2) : null,
                p95Attempt is { } p95Value ? Math.Round(p95Value * volume, 2) : null,
                fullyLoaded is { } loadedValue ? Math.Round(loadedValue * volume, 2) : null,
                meanStored is { } storedValue ? storedValue * volume : null,
                meanDelivered is { } deliveredValue ? deliveredValue * volume : null));
        }

        var shippedAssets = 0;
        long shippedBytes = 0;
        foreach (var shippedId in bank.MediaManifest.Keys)
        {
            var size = ShippedBytes(shippedId);
            if (size <= 0) continue;
            shippedAssets++;
            shippedBytes += size;
        }
        var variants = audioCatalog.Snapshot();
        var audio = new PlacementOpsAudioStorage(
            shippedAssets,
            shippedBytes,
            variants.Count(v => string.Equals(v.Status, PlacementAudioStatus.Approved, StringComparison.Ordinal)),
            variants.Count(v => string.Equals(v.Status, PlacementAudioStatus.Pending, StringComparison.Ordinal)),
            variants.Count(v => string.Equals(v.Status, PlacementAudioStatus.Rejected, StringComparison.Ordinal)),
            variants.Sum(v => v.SizeBytes));

        // Abuse signal: how many attempts one learner started in the last 24 hours (the evidence for choosing a limit).
        var dayAgo = now.AddHours(-24);
        var recentStarts = sessions.Where(s => TryParse(s.CreatedAt, out var startedAt) && startedAt >= dayAgo).ToList();
        var startsPerLearner = recentStarts.GroupBy(s => s.CandidateUid, StringComparer.Ordinal).Select(g => g.Count()).ToList();
        var budget = new PlacementOpsBudget(
            cost.SpendTodayUsd,
            cost.SpendMonthUsd,
            SpendAlertDayUsd,
            SpendAlertMonthUsd,
            Tun.PlacementMaxStartsPer24h.Value,
            recentStarts.Count,
            startsPerLearner.Count,
            startsPerLearner.Count == 0 ? 0 : startsPerLearner.Max());

        return new PlacementOpsCostReport(
            ReportWindowDays,
            attempts,
            enough,
            minAttempts,
            note,
            windowRows.Any(r => IsUnpriced(r)),
            skills,
            new PlacementOpsAttemptCost(meanAttempt, p95Attempt, maxAttempt, fullyLoaded, Math.Round(windowSpend, 4), meanStored, meanDelivered),
            failures,
            projections,
            audio,
            budget,
            CostLevers());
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
        if (tracking.Calls24h >= AiFailureMinCalls && tracking.Failed24h * 100.0 >= tracking.Calls24h * AiFailureAlertPercent)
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

        // (f2) The spend lines an admin set (0 = off). Alert only: nothing is ever stopped, delayed or downgraded because of
        // a spend figure (owner directive: no AI token quotas).
        if (SpendAlertDayUsd > 0m && cost.SpendTodayUsd >= SpendAlertDayUsd)
        {
            alerts.Add(new PlacementOpsAlert("placement_spend_day", "warning", "Placement AI spend is over the daily line",
                $"Placement AI calls have cost ${cost.SpendTodayUsd:0.00} so far today (UTC), against the daily line of ${SpendAlertDayUsd:0.00} set in Admin > Settings > All backend tunables > Placement. Nothing is stopped; this is a heads-up."));
        }
        if (SpendAlertMonthUsd > 0m && cost.SpendMonthUsd >= SpendAlertMonthUsd)
        {
            alerts.Add(new PlacementOpsAlert("placement_spend_month", "warning", "Placement AI spend is over the monthly line",
                $"Placement AI calls have cost ${cost.SpendMonthUsd:0.00} so far this month (UTC), against the monthly line of ${SpendAlertMonthUsd:0.00} set in Admin > Settings > All backend tunables > Placement. Nothing is stopped; this is a heads-up."));
        }

        if (truth.Enabled && (!truth.SpeakingRaterConfigured || !truth.WritingRaterConfigured))
        {
            alerts.Add(new PlacementOpsAlert("placement_rater_missing", "warning", "Automated assessment is not fully configured",
                "Responses are queued for human review until the OpenCode provider is active with its key (Admin > AI providers)."));
        }
        if (cost.SpeakingPriceMissing)
        {
            alerts.Add(new PlacementOpsAlert("placement_speaking_price_missing", "info", "Speaking price is not set",
                "Speaking calls recorded tokens but no cost, so the Speaking cost is a lower bound (shown as 'price missing' in the cost report). Set the per-token price on the OpenCode provider row (Admin > AI providers)."));
        }

        return alerts;
    }

    public static string AlertRoute => AdminRoute;
}

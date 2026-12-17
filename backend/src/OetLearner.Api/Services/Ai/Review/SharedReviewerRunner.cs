using OetLearner.Api.Services.AiManagement;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Ai.Review;

/// <summary>Metadata about one shared-runner execution, surfaced through structured logs and metrics.</summary>
public sealed record SharedReviewerRunInfo(
    bool UsedApiFallback,
    string? FallbackReason,
    string? FinalProvider,
    int CodexAttempts,
    TimeSpan QueueWait,
    TimeSpan TotalDuration);

/// <summary>
/// The shared reviewer execution policy for GPT-6.1 Sol / Codex used by BOTH Writing and Speaking.
/// Order: bounded FIFO gate wait → Codex attempt phase (bounded attempts x per-attempt timeout, transient
/// retries only, one bounded wall-clock phase) → automatic fallback to the API reviewer route → the caller's
/// own failure semantics (Writing holds the letter; Speaking keeps the primary grade) only after BOTH fail.
/// Never waits for a quota reset: gate saturation, quota/auth/unavailable, timeout and retry exhaustion all
/// route to the API provider inside their own bounded budgets.
/// </summary>
public static class SharedReviewerRunner
{
    /// <summary>
    /// The backup reviewer account (admin <c>ai.reviewer_backup_provider</c>), or null when it is switched off.
    /// It is asked only after every enabled step of the saved plan has failed; it writes no order.
    /// </summary>
    public static string? BackupProvider()
    {
        var code = Tunables.AiReviewerBackupProvider.Value.Trim();
        return code.Length == 0 || string.Equals(code, "none", StringComparison.OrdinalIgnoreCase)
            || OetLearner.Api.Services.AiPipeline.AiPipelineDefaults.IsRetired(code)
            ? null
            : code;
    }

    /// <summary>
    /// The Codex-account steps of a resolved reviewer plan, in the order the runtime should try them
    /// (subscription-account rotation, owner directive 2026-10-10). A plan with no Codex step at all
    /// yields an empty list and the caller runs only its API fallback.
    /// </summary>
    public static IReadOnlyList<OetLearner.Api.Services.AiPipeline.AiPipelineResolvedHop> SubscriptionCodexHops(
        OetLearner.Api.Services.AiPipeline.AiPipelinePlan? plan)
        => plan is null
            ? []
            : plan.Hops
                .Where(h => OetLearner.Api.Services.AiPipeline.SubscriptionAccountGroups.GroupOf(h.Provider)
                    == OetLearner.Api.Services.AiPipeline.SubscriptionAccountGroups.Codex)
                .ToList();

    /// <summary>
    /// Runs <paramref name="codexAttempt"/> through the shared gate and <paramref name="apiFallback"/> on any
    /// bounded-policy exhaustion. Control-plane refusals (local quota, budget, feature policy, grounding,
    /// mock ban) and the caller's own cancellation are never failed over. Transient provider failures
    /// (timeout, network, overloaded, rate-limit, server error) retry once inside the Codex phase before the
    /// fallback; permanent ones (provider quota, auth, invalid request) fall back immediately.
    /// </summary>
    public static async Task<(T Value, SharedReviewerRunInfo Info)> RunAsync<T>(
        SharedReviewerOptions options,
        CodexReviewerGate gate,
        string assessmentType,
        string assessmentId,
        Func<CancellationToken, Task<T>> codexAttempt,
        Func<CancellationToken, Task<T>> apiFallback,
        ILogger logger,
        CancellationToken ct,
        bool codexEnabled = true,
        bool apiEnabled = true,
        bool apiFirst = false,
        // Package 32 / OET Mastery priority lane (owner directive 13 Oct 2026): the job takes a gate slot before any
        // standard waiter. Capacity, bounded wait and the API fallback are unchanged; default = the plain FIFO.
        bool priority = false,
        // How many Codex accounts the codexAttempt callback walks in turn. One attempt window covers all of them, so it is
        // CodexAttemptSeconds per account: with one shared window a slow first account left the next one a few seconds and it was
        // cancelled at the cap (paid API fallback on a review the second account could have answered).
        int codexHopCount = 1,
        // A Codex phase budget of the caller's own (null = the shared ai.reviewer_codex_budget_seconds). Speaking keeps the shared value.
        int? codexBudgetSeconds = null,
        // A run no candidate is waiting for (the admin re-review of a finished letter): its outcome neither parks Codex for
        // live letters nor takes the probe slot of a parked Codex.
        bool isolated = false,
        // The backup reviewer (owner choice C17, 17 Dec 2026): asked once, after every enabled step above has failed.
        Func<CancellationToken, Task<T>>? backup = null,
        int? backupSeconds = null)
    {
        // Owner directive 2026-10-09 (AI Pipeline Control Center): each reviewer step has its own switch and the
        // order can be swapped. Defaults reproduce the previous behaviour exactly (Codex, then the API fallback).
        var started = DateTimeOffset.UtcNow;
        var metrics = ReviewerQueueMetrics.Instance;
        string? fallbackReason = null;
        Exception? codexLast = null;
        Exception? apiLast = null;
        var codexAttempts = 0;
        var queueWait = TimeSpan.Zero;

        if (!codexEnabled && !apiEnabled && backup is null)
            throw new InvalidOperationException("Shared reviewer has no enabled step.");

        if (apiFirst && apiEnabled)
        {
            var (ok, value, last) = await RunApiPhaseAsync();
            if (ok)
            {
                metrics.ReviewCompleted(assessmentType, usedApiFallback: false, (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds);
                return (value!, new SharedReviewerRunInfo(false, null, options.ApiFallbackProvider, 0, queueWait, DateTimeOffset.UtcNow - started));
            }

            apiLast = last;
            fallbackReason = "api_failed";
        }

        if (codexEnabled && !isolated && CodexReviewerHealth.ShouldSkip(DateTimeOffset.UtcNow, TimeSpan.FromSeconds((codexBudgetSeconds ?? options.CodexBudgetSeconds) + 60)))
        {
            // Codex failed its last passes in a row: it is not asked again (and the review does not wait out another
            // 8-minute Codex budget) until one probe pass after the park has shown it works.
            fallbackReason = "codex_parked";
            if (!apiFirst) metrics.ApiFallbackStarted(assessmentType, fallbackReason);
            logger.LogWarning(
                "reviewer.codex.parked assessmentType={AssessmentType} assessmentId={AssessmentId}",
                assessmentType, assessmentId);
        }
        else if (codexEnabled)
        {
            // Bounded FIFO gate wait, then the Codex phase. The permit is held only for the Codex phase.
            (CodexReviewerPermit? permit, TimeSpan wait) = await TryEnterGateAsync(assessmentType, assessmentId, gate, ct);
            queueWait = wait;
            using (permit)
            {
                if (permit is not null)
                {
                    var (completed, value, last, attempts) = await RunCodexPhaseAsync();
                    codexAttempts = attempts;
                    if (isolated) { }
                    else if (completed) CodexReviewerHealth.Succeeded();
                    else CodexReviewerHealth.PhaseFailed(DateTimeOffset.UtcNow, last is not null && IsPermanent(last));
                    if (completed)
                    {
                        metrics.ReviewCompleted(assessmentType, usedApiFallback: false, (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds);
                        logger.LogInformation(
                            "reviewer.codex.success assessmentType={AssessmentType} assessmentId={AssessmentId} queueWaitMs={QueueWaitMs} codexAttempts={CodexAttempts} durationMs={DurationMs}",
                            assessmentType, assessmentId, (long)queueWait.TotalMilliseconds, codexAttempts,
                            (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds);
                        return (value!, new SharedReviewerRunInfo(apiFirst && fallbackReason is not null, fallbackReason, "writing-codex-sub", codexAttempts, queueWait, DateTimeOffset.UtcNow - started));
                    }

                    codexLast = last;
                    fallbackReason = last is null ? "codex_budget_exhausted" : ReasonOf(last);
                    if (!apiFirst) metrics.ApiFallbackStarted(assessmentType, fallbackReason);
                    logger.LogWarning(
                        "reviewer.codex.fallback assessmentType={AssessmentType} assessmentId={AssessmentId} reason={Reason} codexAttempts={CodexAttempts} errorClass={ErrorClass}",
                        assessmentType, assessmentId, fallbackReason, codexAttempts, ErrorClassOf(last));
                }
                else
                {
                    fallbackReason = "gate_saturated";
                    if (!apiFirst) metrics.ApiFallbackStarted(assessmentType, fallbackReason);
                    logger.LogWarning(
                        "reviewer.gate.saturated assessmentType={AssessmentType} assessmentId={AssessmentId} waitMs={WaitMs}",
                        assessmentType, assessmentId, (long)queueWait.TotalMilliseconds);
                }
            }
        }
        else
        {
            fallbackReason = "codex_disabled";
        }

        // The API step as the fallback (it never waits on Codex again). Every call goes through the gateway,
        // so it is always recorded in the usage and cost records.
        if (!apiFirst && apiEnabled)
        {
            var (ok, value, last) = await RunApiPhaseAsync();
            if (ok)
            {
                metrics.ReviewCompleted(assessmentType, usedApiFallback: true, (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds);
                logger.LogInformation(
                    "reviewer.api_fallback.success assessmentType={AssessmentType} assessmentId={AssessmentId} reason={Reason} fallbackProvider={Provider} durationMs={DurationMs}",
                    assessmentType, assessmentId, fallbackReason, options.ApiFallbackProvider,
                    (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds);
                return (value!, new SharedReviewerRunInfo(true, fallbackReason, options.ApiFallbackProvider, codexAttempts, queueWait, DateTimeOffset.UtcNow - started));
            }

            apiLast = last;
        }

        Exception? backupLast = null;
        if (backup is not null)
        {
            logger.LogWarning(
                "reviewer.backup.started assessmentType={AssessmentType} assessmentId={AssessmentId} reason={Reason}",
                assessmentType, assessmentId, fallbackReason);
            using var window = CancellationTokenSource.CreateLinkedTokenSource(ct);
            window.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, backupSeconds ?? options.ApiAttemptSeconds)));
            try
            {
                var value = await backup(window.Token);
                metrics.ReviewCompleted(assessmentType, usedApiFallback: true, (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds);
                return (value, new SharedReviewerRunInfo(true, fallbackReason, BackupProvider(), codexAttempts, queueWait, DateTimeOffset.UtcNow - started));
            }
            catch (Exception ex) when (IsFailoverable(ex, ct))
            {
                backupLast = ex;
                logger.LogWarning(
                    "reviewer.backup.failed assessmentType={AssessmentType} assessmentId={AssessmentId} errorClass={ErrorClass}",
                    assessmentType, assessmentId, ErrorClassOf(ex));
            }
        }

        metrics.ReviewCompleted(assessmentType, usedApiFallback: apiEnabled, (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds);
        throw new InvalidOperationException(
            $"Shared reviewer failed on every enabled step ({fallbackReason}).",
            codexLast is null && apiLast is null && backupLast is null
                ? null
                : new AggregateException(
                    new[] { codexLast, apiLast, backupLast }.OfType<Exception>().ToArray()));

        async Task<(bool Ok, T? Value, Exception? Last)> RunApiPhaseAsync()
        {
            Exception? lastApi = null;
            var apiAttempts = 0;
            for (var attempt = 0; attempt < Math.Max(1, options.ApiAttempts); attempt++)
            {
                apiAttempts++;
                using var apiTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(Math.Max(1, options.ApiAttemptSeconds)));
                using var apiLinked = CancellationTokenSource.CreateLinkedTokenSource(ct, apiTimeout.Token);
                try
                {
                    return (true, await apiFallback(apiLinked.Token), null);
                }
                catch (Exception ex) when (IsFailoverable(ex, ct))
                {
                    lastApi = ex;
                    logger.LogWarning(
                        "reviewer.api_fallback.attempt_failed assessmentType={AssessmentType} assessmentId={AssessmentId} attempt={Attempt} errorClass={ErrorClass}",
                        assessmentType, assessmentId, apiAttempts, ErrorClassOf(ex));
                }
            }

            return (false, default, lastApi);
        }

        async Task<(CodexReviewerPermit? Permit, TimeSpan Wait)> TryEnterGateAsync(
            string type, string id, CodexReviewerGate g, CancellationToken token)
        {
            var waitStart = DateTimeOffset.UtcNow;
            try
            {
                var p = await g.WaitAsync(type, id, token, priority);
                return (p, DateTimeOffset.UtcNow - waitStart);
            }
            catch (ReviewerCapacitySaturatedException)
            {
                return (null, DateTimeOffset.UtcNow - waitStart);
            }
        }

        async Task<(bool Completed, T? Value, Exception? Last, int Attempts)> RunCodexPhaseAsync()
        {
            var phaseDeadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(Math.Max(1, codexBudgetSeconds ?? options.CodexBudgetSeconds));
            Exception? phaseLast = null;
            var attempts = 0;
            for (var i = 0; i < Math.Max(1, options.CodexAttempts); i++)
            {
                var remaining = phaseDeadline - DateTimeOffset.UtcNow;
                // No time left in the phase: go to the API fallback rather than start an attempt that cannot finish.
                if (remaining <= TimeSpan.Zero) break;
                // A retry with less than a minimum window left is only ever cancelled (a wasted call): go to the API fallback instead.
                if (attempts > 0 && remaining < TimeSpan.FromSeconds(MinimumRetryWindowSeconds)) break;
                attempts++;

                using var phaseToken = CancellationTokenSource.CreateLinkedTokenSource(ct);
                phaseToken.CancelAfter(remaining);
                using var attemptTimeout = new CancellationTokenSource(
                    TimeSpan.FromSeconds(Math.Max(Math.Max(1, options.CodexAttemptSeconds) * (long)Math.Max(1, codexHopCount), codexBudgetSeconds ?? 0)));
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, phaseToken.Token, attemptTimeout.Token);
                try
                {
                    var v = await codexAttempt(linked.Token);
                    metrics.CodexOutcome(assessmentType, "success");
                    return (true, v, null, attempts);
                }
                catch (Exception ex) when (IsFailoverable(ex, ct))
                {
                    phaseLast = ex;
                    metrics.CodexOutcome(assessmentType, OutcomeOf(ex));
                    logger.LogWarning(
                        "reviewer.codex.attempt_failed assessmentType={AssessmentType} assessmentId={AssessmentId} attempt={Attempt} errorClass={ErrorClass}",
                        assessmentType, assessmentId, attempts, ErrorClassOf(ex));

                    if (IsPermanent(ex)) break;
                    // A window that ran out is a slow Codex lane, not a flaky one; repeating the walk only has the rest of the
                    // phase and is cancelled again (same rule as WritingGradeChain for a review hop).
                    if (ex is OperationCanceledException) break;
                    if (i + 1 < options.CodexAttempts && options.CodexRetryDelaySeconds > 0)
                    {
                        try { await Task.Delay(TimeSpan.FromSeconds(options.CodexRetryDelaySeconds), ct); }
                        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                    }
                }
            }

            return (false, default, phaseLast, attempts);
        }
    }

    private const int MinimumRetryWindowSeconds = 30;

    private static string ReasonOf(Exception ex) => ex switch
    {
        OperationCanceledException => "codex_timeout",
        _ => ErrorClassOf(ex) switch
        {
            "quota_exhausted" => "codex_quota",
            // A dead Codex login is not "unavailable" in the transient sense: nothing will fix it until someone signs the sidecar in
            // again, and every review falls back to the API meanwhile (45 of 45 Speaking reviews in the week to 19 Oct 2026). Its own
            // reason makes that visible in the trace, the run report and the reviewer dashboard.
            "auth" => "codex_auth_expired",
            "invalid_request" => "codex_invalid_request",
            "overloaded" or "rate_limited" or "server_error" => "codex_unavailable",
            "network" => "codex_unavailable",
            _ => "codex_failed",
        },
    };

    private static string ErrorClassOf(Exception? ex)
        => ex is null ? "none" : ex is OperationCanceledException ? "timeout" : AiProviderErrorParser.Classify(ex).ToCode();

    private static string OutcomeOf(Exception ex) => ex switch
    {
        OperationCanceledException => "timeout",
        _ => ErrorClassOf(ex) switch
        {
            "quota_exhausted" => "quota",
            "auth" or "invalid_request" or "network" or "server_error" or "overloaded" or "rate_limited" => "unavailable",
            _ => "other",
        },
    };

    private static bool IsPermanent(Exception ex)
        => ErrorClassOf(ex) is "quota_exhausted" or "auth" or "invalid_request";

    private static bool IsFailoverable(Exception ex, CancellationToken ct)
        => ex is not (
            AiQuotaDeniedException
            or AiBudgetExhaustedException
            or AiFeaturePolicyRefusedException
            or PromptNotGroundedException
            or MockAssessmentForbiddenException)
           && !(ex is OperationCanceledException && ct.IsCancellationRequested);
}

/// <summary>
/// Health memory of the Codex reviewer lane (in memory per process). A Codex pass that ends without a review, several in a
/// row, parks Codex: reviews go straight to the API route instead of each spending the whole Codex budget (up to 8 minutes)
/// first. A quota or credential failure parks at once. After the park ONE pass is let through as the probe; the first success
/// reopens the lane. Gate saturation is not a failure. Admin tunables ai.reviewer_codex_park_failures / _minutes.
/// </summary>
internal static class CodexReviewerHealth
{
    private static readonly object Gate = new();
    private static int _failures;
    private static DateTimeOffset _parkedUntil;

    public static bool ShouldSkip(DateTimeOffset now, TimeSpan probeWindow)
    {
        lock (Gate)
        {
            if (_parkedUntil == default) return false;
            if (now < _parkedUntil) return true;

            // Park over: this caller is the probe; everyone else stays parked until the probe finishes (or its window ends).
            _parkedUntil = now + probeWindow;
            return false;
        }
    }

    public static void Succeeded()
    {
        lock (Gate)
        {
            _failures = 0;
            _parkedUntil = default;
        }
    }

    public static void PhaseFailed(DateTimeOffset now, bool permanent)
    {
        lock (Gate)
        {
            _failures++;
            if (permanent || _failures >= Tunables.AiReviewerCodexParkFailures.Value)
                _parkedUntil = now.AddMinutes(Tunables.AiReviewerCodexParkMinutes.Value);
        }
    }

    public static (int Failures, DateTimeOffset? ParkedUntil) Snapshot()
    {
        lock (Gate) return (_failures, _parkedUntil == default ? null : _parkedUntil);
    }
}

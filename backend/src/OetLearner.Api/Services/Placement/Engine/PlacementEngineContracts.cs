using System.Text.Json.Serialization;

namespace OetLearner.Api.Services.Placement.Engine;

// ─────────────────────────────────────────────────────────────────────────────
// Native placement engine — service contracts.
//
// Layering (every class lives in OetLearner.Api.Services.Placement.Engine):
//
//   PlacementGateway (facade, existing public surface used by PlacementEndpoints)
//     ├─ PlacementAssessmentService   session lifecycle + Language Systems / Reading /
//     │                               Listening flow (units, scoring, confirmation)
//     ├─ PlacementProductiveService   Speaking / Writing / results / review / retention /
//     │                               inventory (uses IPlacementRatingService)
//     ├─ IPlacementRatingService      automated rating of a recording / a text
//     ├─ IPlacementSessionStore       persistence (optimistic concurrency)
//     └─ IPlacementRecordingStore     candidate recordings (IFileStorage)
//
// All timestamps are RFC 3339 strings (DateTimeOffset.UtcNow.ToString("o")).
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>A session row plus the version counter needed to write it back as a
/// compare-and-swap.</summary>
public sealed class PlacementLoadedSession
{
    public PlacementLoadedSession(PlacementSessionState session, long version)
    {
        Session = session;
        Version = version;
    }

    public PlacementSessionState Session { get; }
    public long Version { get; }
}

public interface IPlacementSessionStore
{
    /// <summary>The session or null when it does not exist.</summary>
    Task<PlacementLoadedSession?> GetAsync(string sessionId, CancellationToken ct);

    /// <summary>Insert a new session (version 1). A duplicate id throws a
    /// <see cref="PlacementEngineException"/> of kind "conflict".</summary>
    Task CreateAsync(PlacementSessionState session, CancellationToken ct);

    /// <summary>Overwrite the session if its stored version still equals
    /// <paramref name="expectedVersion"/>, then bump the version. A mismatch throws
    /// <see cref="PlacementEngineException"/> of kind "conflict" whose message
    /// contains the word "concurrently" ("Session was updated concurrently - please retry").</summary>
    Task SaveAsync(PlacementSessionState session, long expectedVersion, CancellationToken ct);

    /// <summary>Delete a session; false when it did not exist.</summary>
    Task<bool> DeleteAsync(string sessionId, CancellationToken ct);

    /// <summary>The candidate's sessions, newest first (at most <paramref name="take"/>).</summary>
    Task<IReadOnlyList<PlacementSessionState>> ListForCandidateAsync(string candidateUid, int take, CancellationToken ct);

    /// <summary>Every session (admin reports and the retention sweep). Pilot volume only.</summary>
    Task<IReadOnlyList<PlacementSessionState>> ListAllAsync(CancellationToken ct);

    /// <summary>Sessions written since <paramref name="since"/>, newest first (the rating sweep and the
    /// ops report only ever need recent work).</summary>
    Task<IReadOnlyList<PlacementSessionState>> ListUpdatedSinceAsync(DateTimeOffset since, CancellationToken ct);

    Task PushReviewFlagAsync(PlacementReviewFlag flag, CancellationToken ct);

    Task<IReadOnlyList<PlacementReviewFlag>> ListReviewFlagsAsync(CancellationToken ct);

    Task<bool> ReviewFlagExistsAsync(string sessionId, string flagType, CancellationToken ct);

    /// <summary>Remove the flags the retired review step left on one task (or, with a null task, on the whole session).
    /// Returns how many entries were removed.</summary>
    Task<int> ResolveReviewFlagsAsync(string sessionId, string? taskId, CancellationToken ct);

    /// <summary>Remove every leftover review-flag row of a deleted session.</summary>
    Task<int> DeleteReviewFlagsForSessionAsync(string sessionId, CancellationToken ct);
}

/// <summary>Who performed a staff action on a placement session (the platform admin user).</summary>
public sealed record PlacementActor(string? Id, string? Name);

/// <summary>One browser-reported event (see <c>PlacementProductiveService.ClientEventTypes</c>). The
/// code is a short machine string, the value an integer; neither is ever candidate content.</summary>
public sealed record PlacementClientEvent(string? Type, string? Module, string? TaskId, string? Code, int? Value);

/// <summary>Body returned when a Writing task's server clock is started or re-read.</summary>
public sealed class PlacementWritingStart
{
    [JsonPropertyName("taskId")] public string TaskId { get; set; } = string.Empty;
    [JsonPropertyName("startedAt")] public string StartedAt { get; set; } = string.Empty;
    [JsonPropertyName("deadlineAt")] public string DeadlineAt { get; set; } = string.Empty;
    [JsonPropertyName("serverNow")] public string ServerNow { get; set; } = string.Empty;
    [JsonPropertyName("timeLimitSeconds")] public int TimeLimitSeconds { get; set; }
}

/// <summary>What one rating-sweep pass saw and did.</summary>
public sealed record PlacementSweepResult(int SessionsScanned, int PendingTasks, int Restarted, int RetriesExhausted);

/// <summary>Where candidate recordings live (the platform file storage, never a raw path).</summary>
public interface IPlacementRecordingStore
{
    /// <summary>Store a recording and return its opaque file name (24 hex chars + "." + extension).</summary>
    Task<string> SaveAsync(byte[] bytes, string extension, CancellationToken ct);

    /// <summary>The recording bytes, or null when missing.</summary>
    Task<byte[]?> ReadAsync(string fileName, CancellationToken ct);

    Task<bool> DeleteAsync(string fileName, CancellationToken ct);
}

public sealed class PlacementCreateSessionParams
{
    public string? TargetGoal { get; set; }
    public string? TargetDetail { get; set; }
    public string? UiLanguage { get; set; }
    public PlacementAccommodations? Accommodations { get; set; }
    public string? DeviceClass { get; set; }
    /// <summary>"complete" (default) or a stand-alone skill test (<see cref="PlacementEntryModes"/>).</summary>
    public string? EntryMode { get; set; }

    /// <summary>True only for the trusted platform (the OET API acting for an
    /// admin-approved grant). A candidate can never set their own extra time.</summary>
    public bool MayGrantExtraTime { get; set; }
}

/// <summary>The extra time a new session actually applied (echoed so the platform
/// can confirm the grant reached the attempt before recording it as used).</summary>
public sealed class PlacementAccommodationsApplied
{
    public int ExtraTimePercent { get; set; }
    public string ApprovalId { get; set; } = string.Empty;
}

public sealed class PlacementCreateSessionResult
{
    public string SessionId { get; set; } = string.Empty;
    public string RulesetVersion { get; set; } = "unknown";
    public PlacementAccommodationsApplied? AccommodationsApplied { get; set; }
}

/// <summary>One answer in an objective submission.</summary>
public sealed class PlacementSingleResponse
{
    public string ItemId { get; set; } = string.Empty;
    public string? SelectedOptionId { get; set; }
    public long ResponseMs { get; set; }
    /// <summary>The browser submitted this answer because the timer ran out (telemetry only).</summary>
    public bool TimedOut { get; set; }
}

/// <summary>The success body of a responses / technical-report call:
/// <c>{accepted, next, state_version}</c>.</summary>
public sealed class PlacementNextUnitResult
{
    [JsonPropertyName("accepted")] public bool Accepted { get; set; } = true;
    [JsonPropertyName("next")] public PlacementDeliveryUnit? Next { get; set; }
    [JsonPropertyName("state_version")] public long StateVersion { get; set; }
}

// ── Speaking / Writing ───────────────────────────────────────────────────────

/// <summary>Outcome of storing one recording attempt.</summary>
public sealed class PlacementUploadResult
{
    [JsonPropertyName("status")] public string Status { get; set; } = "uploaded";
    [JsonPropertyName("storage_path")] public string StoragePath { get; set; } = string.Empty;
    [JsonPropertyName("metrics")] public PlacementAudioMetrics Metrics { get; set; } = new();
    /// <summary>Recording attempts used for this task so far (1 or 2).</summary>
    [JsonPropertyName("attempt")] public int Attempt { get; set; }
    [JsonPropertyName("max_attempts")] public int MaxAttempts { get; set; } = PlacementLimits.SpeakingMaxAttempts;
    [JsonPropertyName("attempts_left")] public int AttemptsLeft { get; set; }
}

/// <summary>Body returned to the candidate after a Speaking / Writing submission.</summary>
public sealed class PlacementSubmissionResult
{
    [JsonPropertyName("accepted")] public bool Accepted { get; set; } = true;
    [JsonPropertyName("task_id")] public string TaskId { get; set; } = string.Empty;
    /// <summary>"rated" | "assessing" | "not_assessable" (an honest outcome for a blank, silent or corrupt response).</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "assessing";
    /// <summary>True/false once a rating exists; null while the assessment is still running.</summary>
    [JsonPropertyName("usable")] public bool? Usable { get; set; }
    [JsonPropertyName("rating_id")] public string? RatingId { get; set; }
}

/// <summary>Progress of the Speaking / Writing assessments, polled by the result screen.</summary>
public sealed class PlacementResultStatus
{
    [JsonPropertyName("session_id")] public string SessionId { get; set; } = string.Empty;
    /// <summary>True when Speaking and Writing are both complete (submitted) - the original engine meaning.</summary>
    [JsonPropertyName("complete")] public bool Complete { get; set; }
    /// <summary>True when no submitted task is still being assessed (the full report is final).</summary>
    [JsonPropertyName("assessed")] public bool Assessed { get; set; }
    /// <summary>Tasks whose result is COMMITTED: a validated score, or an honest "could not be assessed" outcome. A task that is
    /// queued, running or waiting for a retry is never counted (owner brief 2 Dec 2026, B01).</summary>
    [JsonPropertyName("speaking_ratings")] public int SpeakingRatings { get; set; }
    [JsonPropertyName("writing_ratings")] public int WritingRatings { get; set; }
    [JsonPropertyName("speaking_submitted")] public int SpeakingSubmitted { get; set; }
    [JsonPropertyName("writing_submitted")] public int WritingSubmitted { get; set; }
    [JsonPropertyName("pending_assessment")] public int PendingAssessment { get; set; }
    /// <summary>How many of the pending tasks are waiting for an automatic retry after a provider problem (the candidate is told we keep trying).</summary>
    [JsonPropertyName("retrying")] public int Retrying { get; set; }
    /// <summary>When the earliest held task is tried again (ISO), if any.</summary>
    [JsonPropertyName("next_retry_at")] public string? NextRetryAt { get; set; }
    /// <summary>The server's clock when this was read; the countdown is drawn from it, never from the browser's clock.</summary>
    [JsonPropertyName("server_now")] public string ServerNow { get; set; } = string.Empty;
    /// <summary>When the final submission (or the stand-alone skill's submission) was stored: the start of the service clock.</summary>
    [JsonPropertyName("submitted_at")] public string? SubmittedAt { get; set; }
    /// <summary>The persisted server deadline of the service target (submission plus the target minutes). A refresh, an exit or a
    /// new sign-in never moves it.</summary>
    [JsonPropertyName("results_due_at")] public string? ResultsDueAt { get; set; }
    [JsonPropertyName("target_minutes")] public int TargetMinutes { get; set; }
    /// <summary>True once the target has passed and the result is still not ready: the screen says so honestly and the automatic
    /// recovery goes on. Never a restarted countdown.</summary>
    [JsonPropertyName("delayed")] public bool Delayed { get; set; }
    /// <summary>True when a task ended in a technical outcome the candidate can retry at no cost.</summary>
    [JsonPropertyName("can_retry")] public bool CanRetry { get; set; }
    /// <summary>Progress per skill (Speaking, Writing): how many submitted tasks have a committed result.</summary>
    [JsonPropertyName("skills")] public List<PlacementSkillProgress> Skills { get; set; } = new();
}

public sealed class PlacementSkillProgress
{
    /// <summary>"SPK" | "WRT".</summary>
    [JsonPropertyName("skill")] public string Skill { get; set; } = string.Empty;
    [JsonPropertyName("total")] public int Total { get; set; }
    [JsonPropertyName("committed")] public int Committed { get; set; }
    /// <summary>"waiting" | "assessing" | "retrying" | "done".</summary>
    [JsonPropertyName("state")] public string State { get; set; } = "waiting";
}

// ── Rating ───────────────────────────────────────────────────────────────────

public sealed class PlacementSpeakingRatingRequest
{
    public string SessionId { get; set; } = string.Empty;
    /// <summary>The candidate's user id (AiUsageRecord attribution).</summary>
    public string CandidateUid { get; set; } = string.Empty;
    public string TaskId { get; set; } = string.Empty;
    public string Route { get; set; } = PlacementRoutes.B1B2;
    public string TaskType { get; set; } = string.Empty;
    public string PromptText { get; set; } = string.Empty;
    public string? AudioScript { get; set; }
    public byte[]? AudioBytes { get; set; }
    /// <summary>How many earlier automatic attempts at this task ended in a temporary provider error. Informational:
    /// the rater does not change its route on it (DeepSeek, then the second rater, every time).</summary>
    public int PriorFailedAttempts { get; set; }
    /// <summary>"audio/wav" | "audio/mp4" | "audio/webm" | "application/octet-stream".</summary>
    public string AudioMime { get; set; } = "application/octet-stream";
    public PlacementAudioMetrics Metrics { get; set; } = new();
    /// <summary>The listener's report from an earlier attempt at this same recording, and the hash of that recording. When both
    /// match, the audio is not listened to (and paid for) again.</summary>
    public string? SavedListeningReport { get; set; }
    public string? SavedListeningAudioHash { get; set; }
    /// <summary>Set by the rating service: the report and recording hash of the listening step that just ran, so the caller saves
    /// them even when the rating step after it fails.</summary>
    public string? ListeningReportToSave { get; set; }
    public string? ListeningAudioHashToSave { get; set; }
}

public sealed class PlacementWritingRatingRequest
{
    public string SessionId { get; set; } = string.Empty;
    public string CandidateUid { get; set; } = string.Empty;
    public string TaskId { get; set; } = string.Empty;
    public string Route { get; set; } = PlacementRoutes.B1B2;
    public string TaskType { get; set; } = string.Empty;
    public string PromptText { get; set; } = string.Empty;
    public string CandidateText { get; set; } = string.Empty;
    /// <summary>How many automatic attempts at this task have already ended without a rating: it makes each attempt's
    /// provider operation id its own, so two server processes cannot both run (and bill) the same attempt.</summary>
    public int PriorFailedAttempts { get; set; }
}

/// <summary>Automated rating. Honest by construction: a rating is grounded in the real recording / text and produced by a
/// configured provider, or it is an honest "could not be assessed" outcome (<c>usable:false</c> with a reason), or the task is held
/// and retried automatically. Never simulated, never a human queue.</summary>
public interface IPlacementRatingService
{
    /// <summary>Never throws for provider problems (they become a held, automatically retried rating); only caller
    /// cancellation propagates.</summary>
    Task<PlacementProductiveRating> RateSpeakingAsync(PlacementSpeakingRatingRequest request, CancellationToken ct);

    Task<PlacementProductiveRating> RateWritingAsync(PlacementWritingRatingRequest request, CancellationToken ct);

    /// <summary>Whether an automated rater is configured right now (for the
    /// readiness endpoint). Cheap: it reads the OpenCode provider row and its key, no model call.</summary>
    Task<PlacementRatingAvailability> GetAvailabilityAsync(CancellationToken ct);

    /// <summary>On-demand admin check of the rating chain through the real provider (owner order 2026-10-21).
    /// <paramref name="stage"/> is <c>models</c> (the OpenCode row is active with a key), <c>writing</c> (one Writing rating on
    /// DeepSeek V4.1 Flash), <c>speaking</c> (MiMo listens, then DeepSeek rates, on <paramref name="sampleAudio"/>)
    /// or <c>all</c>; the stages are separate requests because a call can take a minute. Writes nothing
    /// but the usual usage rows; never runs on a schedule.</summary>
    Task<PlacementRatingLiveCheck> RunLiveCheckAsync(string stage, byte[]? sampleAudio, string? sampleMime, CancellationToken ct);
}

/// <summary>Outcome of <see cref="IPlacementRatingService.RunLiveCheckAsync"/>. Admin API body, so plain (camelCase) names.</summary>
public sealed class PlacementRatingLiveCheck
{
    public bool Ok { get; set; }
    public string CheckedAt { get; set; } = string.Empty;
    public string RaterModel { get; set; } = string.Empty;
    public string ListenerModel { get; set; } = string.Empty;
    public List<PlacementRatingLiveCheckStep> Steps { get; set; } = new();
}

public sealed class PlacementRatingLiveCheckStep
{
    /// <summary>facade_models | writing_rating | speaking_rating.</summary>
    public string Name { get; set; } = string.Empty;
    public bool Passed { get; set; }
    public bool Skipped { get; set; }
    public double Seconds { get; set; }
    /// <summary>A plain sentence: what was checked and what came back (never candidate content).</summary>
    public string Detail { get; set; } = string.Empty;
}

public sealed class PlacementRatingAvailability
{
    [JsonPropertyName("speaking")] public bool Speaking { get; set; }
    [JsonPropertyName("writing")] public bool Writing { get; set; }
    [JsonPropertyName("speaking_provider")] public string? SpeakingProvider { get; set; }
    [JsonPropertyName("writing_provider")] public string? WritingProvider { get; set; }
}

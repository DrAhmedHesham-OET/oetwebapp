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

    /// <summary>Remove the review-queue entries of one task (or, with a null task, of the whole session)
    /// once a person has scored or rescored it, so the queue shows only work still waiting. Returns how
    /// many entries were removed.</summary>
    Task<int> ResolveReviewFlagsAsync(string sessionId, string? taskId, CancellationToken ct);

    /// <summary>Remove every review-queue entry of a deleted session.</summary>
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
public sealed record PlacementSweepResult(int SessionsScanned, int PendingTasks, int Restarted, int QueuedForReview);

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
    /// <summary>"rated" | "assessing" | "pending_review" | "unusable_queued_for_review".</summary>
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
    [JsonPropertyName("speaking_ratings")] public int SpeakingRatings { get; set; }
    [JsonPropertyName("writing_ratings")] public int WritingRatings { get; set; }
    [JsonPropertyName("speaking_submitted")] public int SpeakingSubmitted { get; set; }
    [JsonPropertyName("writing_submitted")] public int WritingSubmitted { get; set; }
    [JsonPropertyName("pending_assessment")] public int PendingAssessment { get; set; }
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
    /// <summary>"audio/wav" | "audio/mp4" | "audio/webm" | "application/octet-stream".</summary>
    public string AudioMime { get; set; } = "application/octet-stream";
    public PlacementAudioMetrics Metrics { get; set; } = new();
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
}

/// <summary>Automated rating. Honest by construction: a rating is either grounded
/// in the real recording / text and produced by a configured provider, or it is a
/// <c>usable:false</c> "pending_review" placeholder. Never simulated.</summary>
public interface IPlacementRatingService
{
    /// <summary>Never throws for provider problems (they become a pending_review
    /// rating); only caller cancellation propagates.</summary>
    Task<PlacementProductiveRating> RateSpeakingAsync(PlacementSpeakingRatingRequest request, CancellationToken ct);

    Task<PlacementProductiveRating> RateWritingAsync(PlacementWritingRatingRequest request, CancellationToken ct);

    /// <summary>Whether an automated rater is configured right now (for the
    /// readiness endpoint). Cheap; no provider call.</summary>
    Task<PlacementRatingAvailability> GetAvailabilityAsync(CancellationToken ct);
}

public sealed class PlacementRatingAvailability
{
    [JsonPropertyName("speaking")] public bool Speaking { get; set; }
    [JsonPropertyName("writing")] public bool Writing { get; set; }
    [JsonPropertyName("speaking_provider")] public string? SpeakingProvider { get; set; }
    [JsonPropertyName("writing_provider")] public string? WritingProvider { get; set; }
}

using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Configuration;

/// <summary>
/// <c>RemoteJobs</c> configuration section (environment <c>RemoteJobs__&lt;Name&gt;</c>) for the
/// remote-worker boundary (OET-RWP/1 section 9.3). Everything is OFF by default: the master
/// switch and every per-kind switch are <c>FeatureFlags</c> rows that must exist and be enabled.
/// Secrets are never configuration (node and fleet tokens live hashed in the database).
/// </summary>
public sealed class RemoteJobsOptions
{
    public const string SectionName = "RemoteJobs";

    /// <summary>Protocol number the API speaks (N).</summary>
    public int CurrentProtocol { get; set; } = 1;

    /// <summary>Lowest protocol number the API still accepts (N-1, floor 1).</summary>
    public int MinProtocol { get; set; } = 1;

    public int LeaseSeconds { get; set; } = 120;
    public int HeartbeatEverySeconds { get; set; } = 20;
    public int NodeHeartbeatSeconds { get; set; } = 15;
    public int NodeStaleAfterSeconds { get; set; } = 45;
    public int NodeOfflineAfterSeconds { get; set; } = 600;
    public int MaxAttempts { get; set; } = 3;
    public int ReleaseLimit { get; set; } = 5;
    public int BackoffBaseSeconds { get; set; } = 5;
    public int BackoffMaxSeconds { get; set; } = 300;
    public int BackoffJitterPercent { get; set; } = 20;
    public int ReaperIntervalSeconds { get; set; } = 15;
    public int ReaperBatch { get; set; } = 100;
    public int FallbackAfterMinutes { get; set; } = 10;
    public int FallbackHardAfterMinutes { get; set; } = 60;
    public int JobRetentionDays { get; set; } = 30;
    public int DeferredResultRetentionDays { get; set; } = 7;

    /// <summary>
    /// Hours a prepared Speaking audio join (<c>media.speaking-join</c>, learner audio) may wait for its grade before the reaper deletes it.
    /// The grade deletes it the moment it uses it, and retention or an erasure of the clips deletes it too, so this is only the backstop.
    /// </summary>
    public int SpeakingJoinOutputTtlHours { get; set; } = 24;

    /// <summary>
    /// Hours the mp3 chunks of an extracted Live Class recording (<c>media.audio-extract</c>, learner voices) may outlive their job before
    /// the reaper deletes them. The transcription stage deletes them itself the moment the recording is transcribed; this is the
    /// backstop for a delete that failed (the transcript is already saved by then). A chunk that is gone before it was transcribed is
    /// simply extracted again.
    /// </summary>
    public int AudioExtractOutputTtlHours { get; set; } = 48;

    /// <summary>
    /// Minutes one Live Class transcribe run may spend transcribing extracted chunks before it queues a continuation and finishes. The
    /// background processor runs its jobs one after another, so a long run delays every job queued behind it: keep this to a few minutes
    /// (the continuation costs nothing, every chunk transcript is saved as it exists). Must stay well under the processor's 20-minute
    /// execution ceiling.
    /// </summary>
    public int LiveClassChunkRunBudgetMinutes { get; set; } = 4;

    public int IntegrityStrikeLimit { get; set; } = 3;
    public int StrikeWindowMinutes { get; set; } = 60;

    /// <summary>Placement fair-share gate (enable at two or more active nodes).</summary>
    public bool FairShareGate { get; set; }

    public int ClaimRatePerMinute { get; set; } = 60;
    public int TokenTtlDays { get; set; } = 30;
    public int FleetTokenTtlDays { get; set; } = 90;
    public int TokenRotationGraceSeconds { get; set; } = 3600;

    /// <summary>Optional CIDR allow-list for the fleet service plane (empty = no restriction).</summary>
    public string[] FleetAllowedCidrs { get; set; } = [];

    /// <summary>
    /// Fraction (0..1) of applied jobs re-checked in-process by the ai-worker after cutover
    /// (recommended 0.05). 0 disables sampling.
    /// </summary>
    public double VerifySampleRate { get; set; }

    /// <summary>Per-kind overrides, e.g. <c>RemoteJobs:Kinds:media.audio-extract:EngineVersion</c>.</summary>
    public Dictionary<string, RemoteKindOptions> Kinds { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Pinned engine string for a kind, or null when none is configured.</summary>
    public string? EngineVersionOverride(string kind)
        => Kinds.TryGetValue(kind, out var options) && !string.IsNullOrWhiteSpace(options.EngineVersion)
            ? options.EngineVersion.Trim()
            : null;

    /// <summary>
    /// Values clamped to ranges the state machine can honour (a typo must not brick leasing). Every numeric, timing and
    /// switch value is an admin tunable (Admin &gt; Settings &gt; All backend tunables, area "Workers and jobs"; owner
    /// directive 2026-10-23): the properties above are only the historic defaults and are no longer read. Only the two
    /// protocol numbers still come from configuration (they are the wire contract, not a tunable).
    /// </summary>
    public RemoteJobsOptions Normalized()
    {
        var current = Math.Max(1, CurrentProtocol);
        var sampleRate = Tunables.WorkerRemoteVerifySampleRate.Value;
        return new RemoteJobsOptions
        {
            CurrentProtocol = current,
            MinProtocol = Math.Clamp(MinProtocol, 1, current),
            LeaseSeconds = Math.Clamp(Tunables.WorkerRemoteLeaseSeconds.Value, 30, 900),
            HeartbeatEverySeconds = Math.Clamp(Tunables.WorkerRemoteHeartbeatEverySeconds.Value, 5, 300),
            NodeHeartbeatSeconds = Math.Clamp(Tunables.WorkerRemoteNodeHeartbeatSeconds.Value, 5, 300),
            NodeStaleAfterSeconds = Math.Clamp(Tunables.WorkerRemoteNodeStaleAfterSeconds.Value, 15, 3600),
            NodeOfflineAfterSeconds = Math.Clamp(Tunables.WorkerRemoteNodeOfflineAfterSeconds.Value, 60, 86400),
            MaxAttempts = Math.Clamp(Tunables.WorkerRemoteMaxAttempts.Value, 1, 10),
            ReleaseLimit = Math.Clamp(Tunables.WorkerRemoteReleaseLimit.Value, 0, 50),
            BackoffBaseSeconds = Math.Clamp(Tunables.WorkerRemoteBackoffBaseSeconds.Value, 1, 600),
            BackoffMaxSeconds = Math.Clamp(Tunables.WorkerRemoteBackoffMaxSeconds.Value, 1, 3600),
            BackoffJitterPercent = Math.Clamp(Tunables.WorkerRemoteBackoffJitterPercent.Value, 0, 100),
            ReaperIntervalSeconds = Math.Clamp(Tunables.WorkerRemoteReaperIntervalSeconds.Value, 5, 600),
            ReaperBatch = Math.Clamp(Tunables.WorkerRemoteReaperBatch.Value, 1, 1000),
            FallbackAfterMinutes = Math.Clamp(Tunables.WorkerRemoteFallbackAfterMinutes.Value, 1, 1440),
            FallbackHardAfterMinutes = Math.Clamp(Tunables.WorkerRemoteFallbackHardAfterMinutes.Value, 1, 10080),
            JobRetentionDays = Math.Clamp(Tunables.WorkerRemoteJobRetentionDays.Value, 1, 3650),
            DeferredResultRetentionDays = Math.Clamp(Tunables.WorkerRemoteDeferredResultRetentionDays.Value, 1, 365),
            SpeakingJoinOutputTtlHours = Math.Clamp(Tunables.WorkerRemoteSpeakingJoinTtlHours.Value, 1, 168),
            AudioExtractOutputTtlHours = Math.Clamp(Tunables.WorkerRemoteAudioExtractTtlHours.Value, 1, 720),
            LiveClassChunkRunBudgetMinutes = Math.Clamp(Tunables.WorkerRemoteLiveClassChunkBudgetMinutes.Value, 1, 15),
            IntegrityStrikeLimit = Math.Clamp(Tunables.WorkerRemoteIntegrityStrikeLimit.Value, 1, 100),
            StrikeWindowMinutes = Math.Clamp(Tunables.WorkerRemoteStrikeWindowMinutes.Value, 1, 1440),
            FairShareGate = Tunables.WorkerRemoteFairShareGate.Value,
            ClaimRatePerMinute = Math.Clamp(Tunables.WorkerRemoteClaimRatePerMinute.Value, 1, 6000),
            TokenTtlDays = Math.Clamp(Tunables.WorkerRemoteTokenTtlDays.Value, 1, 365),
            FleetTokenTtlDays = Math.Clamp(Tunables.WorkerRemoteFleetTokenTtlDays.Value, 1, 365),
            TokenRotationGraceSeconds = Math.Clamp(Tunables.WorkerRemoteTokenRotationGraceSeconds.Value, 0, 86400),
            // An admin value wins; with none set, the deployment list (RemoteJobs__FleetAllowedCidrs__N) stays in force so the fleet network restriction is never dropped.
            FleetAllowedCidrs = Tunables.WorkerRemoteFleetAllowedCidrs.Value.Count > 0 ? Tunables.WorkerRemoteFleetAllowedCidrs.Value.ToArray() : FleetAllowedCidrs,
            VerifySampleRate = double.IsNaN(sampleRate) ? 0d : Math.Clamp(sampleRate, 0d, 1d),
            Kinds = WithEnginePins(Kinds ?? new Dictionary<string, RemoteKindOptions>(StringComparer.Ordinal)),
        };
    }

    /// <summary>The admin-pinned engine strings win over any configured per-kind pin; a blank tunable leaves the configured/computed one.</summary>
    private static Dictionary<string, RemoteKindOptions> WithEnginePins(Dictionary<string, RemoteKindOptions> configured)
    {
        var merged = new Dictionary<string, RemoteKindOptions>(configured, StringComparer.Ordinal);
        Pin(merged, "pdf.extract", Tunables.WorkerRemoteEnginePdfExtract.Value);
        Pin(merged, "companion.index-prep", Tunables.WorkerRemoteEngineCompanionIndexPrep.Value);
        Pin(merged, "media.audio-extract", Tunables.WorkerRemoteEngineAudioExtract.Value);
        Pin(merged, "media.speaking-join", Tunables.WorkerRemoteEngineSpeakingJoin.Value);
        return merged;
    }

    private static void Pin(Dictionary<string, RemoteKindOptions> map, string kind, string value)
    {
        if (!string.IsNullOrWhiteSpace(value)) map[kind] = new RemoteKindOptions { EngineVersion = value.Trim() };
    }
}

public sealed class RemoteKindOptions
{
    /// <summary>Pinned engine version offered at claim (required for media kinds).</summary>
    public string? EngineVersion { get; set; }
}

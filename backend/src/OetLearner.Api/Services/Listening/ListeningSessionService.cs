using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;
using OetLearner.Api.Services;

namespace OetLearner.Api.Services.Listening;

/// <summary>
/// Listening V2 — server-authoritative session FSM. Handles the per-attempt
/// navigation state machine, the two-step confirm-token advance protocol
/// (R06.10), and the audio-resume grace window. Extracted from the legacy
/// monolithic <c>ListeningLearnerService</c> per planner Wave 2 §2.
///
/// Storage model:
///   - The full FSM payload lives in <c>ListeningAttempt.NavigationStateJson</c>
///     (jsonb on Postgres, TEXT on SQLite). NEVER LINQ-into this column —
///     always materialise the row, parse client-side.
///   - <c>WindowStartedAt</c> + <c>WindowDurationMs</c> are the wall-clock
///     anchors used to compute remaining time on resume.
///   - <c>AudioCueTimelineJson</c> records cue events (audit only).
/// </summary>
public sealed class ListeningSessionService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string[] CapturedPolicyProperties =
    [
        "previewMsA1", "previewMsA2", "previewMsC1", "previewMsC2",
        "reviewMsA1", "reviewMsA2", "reviewMsC1", "reviewMsC2FinalCbt", "reviewMsC2FinalPaper",
        "betweenSectionTransitionMs", "partBQuestionWindowMs", "confirmTokenTtlMs", "techReadinessTtlMs",
        "finalReviewAllPartsMsPaper", "oneWayLocksEnabled", "confirmDialogRequired",
        "unansweredWarningRequired", "highlightingEnabledPartA", "highlightingEnabledPartBC",
        "optionStrikethroughEnabled", "inAppZoomEnabled", "browserZoomAllowed",
        "annotationsPersistOnAdvance", "techReadinessRequired", "extraTimePct", "accessibilityModeEnabled",
        "shortAnswerNormalisation", "shortAnswerAcceptSynonyms", "screenReaderOptimised"
    ];

    /// <summary>WS2 — how long a passed pathway sound-check
    /// (<see cref="Domain.LearnerListeningProfile.AudioCheckPassedAt"/>) stays
    /// valid as the gate for strict Listening exams. Sized to comfortably span
    /// a single exam sitting + the lead-up; a learner who passed the check
    /// within this window may start without re-running it. Independent of the
    /// per-attempt <c>TechReadinessTtlMs</c>, which expires the recorded audio
    /// sound-check snapshot.</summary>
    public static int AudioCheckTtlMs => OetLearner.Api.Services.TunableConfig.Tunables.ContentLeftListeningAudioCheckValidHours.Value * 60 * 60 * 1000; // default 24 hours

    private readonly LearnerDbContext _db;
    private readonly ListeningModePolicyResolver _modes;
    private readonly ListeningConfirmTokenService _tokens;
    private readonly ListeningSequenceService _sequences;
    private readonly TimeProvider _clock;
    private readonly IListeningPolicyService? _policyService;

    public ListeningSessionService(
        LearnerDbContext db,
        ListeningModePolicyResolver modes,
        ListeningConfirmTokenService tokens,
        ListeningSequenceService sequences,
        TimeProvider clock,
        IListeningPolicyService? policyService = null)
    {
        _db = db;
        _modes = modes;
        _tokens = tokens;
        _sequences = sequences;
        _clock = clock;
        _policyService = policyService;
    }

    public async Task<SessionStateDto> GetStateAsync(string attemptId, string userId, CancellationToken ct)
    {
        var attempt = await LoadOwnedAttemptAsync(attemptId, userId, ct);
        var policy = await ResolveEffectivePolicyAsync(attempt, userId, ct);
        var mode = _modes.For(attempt.Mode);

        var nav = ParseNavigationState(attempt.NavigationStateJson);
        var shouldRepairNavigation = nav is null;
        nav ??= SeedDefaultNavigation(attempt, policy);

        // Persist the seeded state if it was missing or malformed — lazy backfill.
        if (shouldRepairNavigation)
        {
            attempt.NavigationStateJson = JsonSerializer.Serialize(nav);
            // Repairing a corrupt navigation payload must never restart an
            // already-running timer. Only initialize missing anchors (for
            // legacy rows that never had them); preserve both values on
            // refresh/reconnect so the authoritative deadline cannot move.
            attempt.WindowStartedAt ??= _clock.GetUtcNow();
            attempt.WindowDurationMs ??= await ComputeWindowMsAsync(attempt.PaperId, nav, policy, mode, _clock.GetUtcNow(), ct);
            await _db.SaveChangesAsync(ct);
        }

        return ToDto(attempt, nav, policy, mode);
    }

    public async Task<AdvanceResultDto> AdvanceAsync(
        string attemptId, string userId, AdvanceCommand cmd, CancellationToken ct)
    {
        var attempt = await LoadOwnedAttemptAsync(attemptId, userId, ct);
        EnsureAttemptNotOnAdminReviewHold(attempt);
        if (attempt.Status != ListeningAttemptStatus.InProgress)
        {
            return AdvanceResultDto.Rejected(
                "attempt-not-in-progress",
                $"Attempt {attemptId} is {attempt.Status} and cannot be advanced.");
        }

        var policy = await ResolveEffectivePolicyAsync(attempt, userId, ct);
        var mode = _modes.For(attempt.Mode);
        var nav = ParseNavigationState(attempt.NavigationStateJson)
                  ?? SeedDefaultNavigation(attempt, policy);
        var now = _clock.GetUtcNow();

        if (!ListeningFsmTransitions.IsClientReachableState(cmd.ToState))
        {
            return AdvanceResultDto.Rejected(
                "invalid-state",
                $"Cannot advance to unknown Listening state {cmd.ToState}.");
        }

        var needsTechReadiness = RequiresTechReadiness(nav.State, cmd.ToState, policy, mode);
        var needsAudioCheck = RequiresAudioCheck(nav.State, cmd.ToState, mode);
        // Owner Free Mocks (23 Sep 2026): the tagged free-sample paper has no
        // audio readiness / sound check — Start Exam starts the real exam
        // directly. Paid papers keep both gates unchanged.
        if ((needsTechReadiness || needsAudioCheck) && await IsFreeSamplePaperAsync(attempt.PaperId, ct))
        {
            needsTechReadiness = false;
            needsAudioCheck = false;
        }

        if (needsTechReadiness
            && !HasValidTechReadiness(attempt.TechReadinessJson, policy, now, out var readinessReason))
        {
            return AdvanceResultDto.Rejected(
                "tech-readiness-required",
                readinessReason);
        }

        // WS2 — strict Listening exams (Exam / OET@Home, OneWayLocks) require a
        // passed sound-check from the Listening flow before the learner can
        // leave intro. Practice / Learning / Diagnostic modes stay
        // ungated. Mirrors the audio sound-check gate above but reads the
        // learner's LearnerListeningProfile.AudioCheckPassedAt instead of the
        // per-attempt readiness snapshot.
        if (needsAudioCheck
            && !await HasValidAudioCheckAsync(userId, now, ct))
        {
            return AdvanceResultDto.Rejected(
                "audio-check-required",
                "Pass the Listening sound check before starting this exam. Run the sound check, then return here to begin.");
        }

        // Free-nav modes (Paper / Learning / Diagnostic): direct apply, no token.
        if (!mode.OneWayLocks)
        {
            var previousState = nav.State;
            nav = nav with { State = cmd.ToState };
            _db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid().ToString("N"),
                OccurredAt = now,
                ActorId = userId,
                ActorName = userId,
                Action = "listening.session.advance",
                ResourceType = "ListeningAttempt",
                ResourceId = attemptId,
                Details = JsonSerializer.Serialize(new { fromState = previousState, toState = cmd.ToState, mode = attempt.Mode, freeNav = true }),
            });
            await PersistNavigationAsync(attempt, nav, policy, mode, now, ct);
            return AdvanceResultDto.Applied(ToDto(attempt, nav, policy, mode));
        }

        // Strict modes: validate transition is the next-step on the linear path.
        var expectedNext = ListeningFsmTransitions.Next(nav.State);
        if (!string.Equals(cmd.ToState, expectedNext, StringComparison.Ordinal))
        {
            return AdvanceResultDto.Rejected(
                "invalid-transition",
                $"Cannot advance from {nav.State} to {cmd.ToState}; expected {expectedNext ?? "(end)"}.");
        }

        // R06.10 — two-step confirm-token protocol.
        if (mode.ConfirmDialogRequired)
        {
            if (string.IsNullOrWhiteSpace(cmd.ConfirmToken))
            {
                var token = _tokens.Issue(attempt.Id, nav.State, cmd.ToState, policy.ConfirmTokenTtlMs, now);
                return AdvanceResultDto.ConfirmRequired(token, policy.ConfirmTokenTtlMs);
            }

            var v = _tokens.Validate(cmd.ConfirmToken!, attempt.Id, nav.State, cmd.ToState, now);
            if (!v.IsValid)
                return AdvanceResultDto.Rejected("confirm-token-invalid", v.Reason ?? "invalid token");

            // H18: Consume the confirm token by immediately persisting a state
            // mutation (RowVersion bump). A concurrent replay that passes HMAC
            // validation will hit DbUpdateConcurrencyException on SaveChangesAsync
            // because the RowVersion will have already been incremented by the
            // first consumer.
            attempt.RowVersion++;
        }

        // Lock the from-state so we can never go back (R06.1).
        var newLocks = nav.Locks.Concat(new[] { nav.State }).Distinct().ToArray();
        var fromState = nav.State;
        nav = nav with { State = cmd.ToState, Locks = newLocks };

        _db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = now,
            ActorId = userId,
            ActorName = userId,
            Action = "listening.session.advance",
            ResourceType = "ListeningAttempt",
            ResourceId = attemptId,
            Details = JsonSerializer.Serialize(new { fromState, toState = cmd.ToState, mode = attempt.Mode, freeNav = false }),
        });

        try
        {
            await PersistNavigationAsync(attempt, nav, policy, mode, now, ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // H18: A concurrent request already consumed this token and advanced
            // the state. Reject the replay attempt cleanly instead of a 500.
            return AdvanceResultDto.Rejected("confirm-token-consumed",
                "This confirm token has already been used. Refresh session state.");
        }
        return AdvanceResultDto.Applied(ToDto(attempt, nav, policy, mode));
    }

    public async Task<TechReadinessDto> RecordTechReadinessAsync(
        string attemptId, string userId, TechReadinessCommand cmd, CancellationToken ct)
    {
        if (cmd.DurationMs < 0)
        {
            throw new ArgumentException("Probe duration must be zero or greater.", nameof(cmd));
        }

        var attempt = await LoadOwnedAttemptAsync(attemptId, userId, ct);
        EnsureAttemptNotOnAdminReviewHold(attempt);
        if (attempt.Status != ListeningAttemptStatus.InProgress)
        {
            throw new InvalidOperationException($"Attempt {attemptId} is {attempt.Status} and cannot accept readiness updates.");
        }

        var policy = await ResolveEffectivePolicyAsync(attempt, userId, ct);
        var now = _clock.GetUtcNow();

        // v1.1 §Technical requirements: real-exam device guidance is advisory
        // on this platform. Record the observed signals for candidate guidance,
        // support diagnostics, and admin review, but never reject a readiness
        // submission because of Bluetooth/wireless audio, screen dimensions, or
        // display scale. The separate AudioOk sound check remains the only
        // readiness value used by the strict intro → A1 preview gate.
        var outputBluetooth = TechReadinessAudioPolicy.LabelLooksBluetooth(cmd.AudioOutputDeviceLabel);
        var inputBluetooth = TechReadinessAudioPolicy.LabelLooksBluetooth(cmd.AudioInputDeviceLabel);
        var bluetoothDetected = outputBluetooth || inputBluetooth;

        var resolutionOk = cmd.ScreenWidth is null
            || cmd.ScreenHeight is null
            || (cmd.ScreenWidth >= TechReadinessAudioPolicy.MinScreenWidth
                && cmd.ScreenHeight >= TechReadinessAudioPolicy.MinScreenHeight);
        var scaleOk = cmd.DisplayScalePercent is null
            || cmd.DisplayScalePercent <= TechReadinessAudioPolicy.MaxDisplayScalePercent;

        var snapshot = new TechReadinessSnapshot(
            AudioOk: cmd.AudioOk,
            DurationMs: cmd.DurationMs,
            CheckedAt: now,
            AudioOutputDeviceLabel: NormalizeTelemetry(cmd.AudioOutputDeviceLabel, 256),
            AudioInputDeviceLabel: NormalizeTelemetry(cmd.AudioInputDeviceLabel, 256),
            ScreenWidth: cmd.ScreenWidth,
            ScreenHeight: cmd.ScreenHeight,
            DisplayScalePercent: cmd.DisplayScalePercent,
            DeviceType: NormalizeTelemetry(cmd.DeviceType, 32),
            AppVersion: NormalizeTelemetry(cmd.AppVersion, 64),
            BrowserName: NormalizeTelemetry(cmd.BrowserName, 64),
            BrowserVersion: NormalizeTelemetry(cmd.BrowserVersion, 64),
            NetworkEffectiveType: NormalizeTelemetry(cmd.NetworkEffectiveType, 32),
            NetworkDownlinkMbps: NormalizeNonNegative(cmd.NetworkDownlinkMbps),
            NetworkRttMs: NormalizeNonNegative(cmd.NetworkRttMs),
            NetworkSaveData: cmd.NetworkSaveData);

        attempt.TechReadinessJson = JsonSerializer.Serialize(snapshot, JsonOptions);
        attempt.LastActivityAt = now;

        _db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = now,
            ActorId = userId,
            ActorName = userId,
            Action = "listening.session.tech_readiness_recorded",
            ResourceType = "ListeningAttempt",
            ResourceId = attemptId,
            Details = JsonSerializer.Serialize(new
            {
                audioOk = cmd.AudioOk,
                durationMs = cmd.DurationMs,
                outputDevice = snapshot.AudioOutputDeviceLabel,
                inputDevice = snapshot.AudioInputDeviceLabel,
                deviceType = snapshot.DeviceType,
                appVersion = snapshot.AppVersion,
                browserName = snapshot.BrowserName,
                browserVersion = snapshot.BrowserVersion,
                networkEffectiveType = snapshot.NetworkEffectiveType,
                networkDownlinkMbps = snapshot.NetworkDownlinkMbps,
                networkRttMs = snapshot.NetworkRttMs,
                networkSaveData = snapshot.NetworkSaveData,
                bluetoothDetected,
                resolutionOk,
                scaleOk,
                technicalRequirementsGuidanceOnly = true,
            }),
        });

        await _db.SaveChangesAsync(ct);

        return new TechReadinessDto(
            AudioOk: snapshot.AudioOk,
            DurationMs: snapshot.DurationMs,
            CheckedAt: snapshot.CheckedAt,
            TtlMs: policy.TechReadinessTtlMs,
            AudioOutputDeviceLabel: snapshot.AudioOutputDeviceLabel,
            AudioInputDeviceLabel: snapshot.AudioInputDeviceLabel,
            BluetoothAudioDetected: bluetoothDetected,
            ResolutionMeetsMinimum: resolutionOk,
            DisplayScaleAcceptable: scaleOk,
            DeviceType: snapshot.DeviceType,
            AppVersion: snapshot.AppVersion,
            BrowserName: snapshot.BrowserName,
            BrowserVersion: snapshot.BrowserVersion,
            NetworkEffectiveType: snapshot.NetworkEffectiveType,
            NetworkDownlinkMbps: snapshot.NetworkDownlinkMbps,
            NetworkRttMs: snapshot.NetworkRttMs,
            NetworkSaveData: snapshot.NetworkSaveData,
            TechnicalRequirementsGuidanceOnly: true);
    }

    public async Task<AudioResumeDto> AudioResumeAsync(
        string attemptId, string userId, int cuePointMs, CancellationToken ct)
    {
        var attempt = await LoadOwnedAttemptAsync(attemptId, userId, ct);
        EnsureAttemptNotOnAdminReviewHold(attempt);
        var policy = await ResolveEffectivePolicyAsync(attempt, userId, ct);
        var mode = _modes.For(attempt.Mode);
        var nav = ParseNavigationState(attempt.NavigationStateJson)
                  ?? SeedDefaultNavigation(attempt, policy);
        var now = _clock.GetUtcNow();

        // Server already advanced past audio? Force-advance the client.
        var serverState = nav.State;
        if (!ListeningFsmTransitions.IsAudioState(serverState))
        {
            return new AudioResumeDto(
                Resume: false,
                ServerState: serverState,
                ResumeAtMs: 0,
                Reason: "server-past-audio");
        }

        // Inside grace window — resume cleanly.
        var elapsedMs = attempt.WindowStartedAt is { } ws
            ? (int)(now - ws).TotalMilliseconds
            : 0;
        var graceMs = 5000; // 5s tolerance per architect grace-window protocol.
        if (cuePointMs <= elapsedMs + graceMs)
        {
            return new AudioResumeDto(
                Resume: true,
                ServerState: serverState,
                ResumeAtMs: Math.Max(elapsedMs, cuePointMs),
                Reason: "in-window");
        }

        // Outside grace — force-advance to review and lock the audio state.
        var reviewState = ListeningFsmTransitions.Next(serverState);
        if (mode.OneWayLocks && reviewState is not null)
        {
            var locks = nav.Locks.Concat(new[] { serverState }).Distinct().ToArray();
            nav = nav with { State = reviewState, Locks = locks };
            await PersistNavigationAsync(attempt, nav, policy, mode, now, ct);
        }

        return new AudioResumeDto(
            Resume: false,
            ServerState: nav.State,
            ResumeAtMs: 0,
            Reason: "out-of-window");
    }

    // Internal helpers

    private async Task<ListeningAttempt> LoadOwnedAttemptAsync(string attemptId, string userId, CancellationToken ct)
    {
        var a = await _db.ListeningAttempts
            .FirstOrDefaultAsync(x => x.Id == attemptId && x.UserId == userId, ct)
            ?? throw new KeyNotFoundException($"Attempt {attemptId} not found.");
        return a;
    }

    private static void EnsureAttemptNotOnAdminReviewHold(ListeningAttempt attempt)
    {
        if (attempt.RequiresAdminReview)
        {
            throw ApiException.Conflict(
                "listening_attempt_requires_admin_review",
                "This Listening attempt is on hold because audio playback failed and requires administrator review before scoring.");
        }
    }

    private async Task<EffectiveListeningPolicy> ResolveEffectivePolicyAsync(
        ListeningAttempt attempt,
        string userId,
        CancellationToken ct)
    {
        if (TryReadCapturedSessionPolicy(attempt.PolicySnapshotJson, out var captured))
        {
            // A present but malformed captured policy must not fall back to a
            // newer, potentially more permissive live policy. Missing legacy
            // snapshots retain the compatibility path below.
            return captured ?? ListeningPolicyResolver.Resolve(null, null);
        }

        return await ResolveCurrentEffectivePolicyAsync(userId, ct);
    }

    private async Task<EffectiveListeningPolicy> ResolveCurrentEffectivePolicyAsync(string userId, CancellationToken ct)
    {
        var policy = _policyService is not null
            ? await _policyService.GetGlobalAsync(ct)
            : await _db.ListeningPolicies.FirstOrDefaultAsync(p => p.Id == "global", ct);
        var ovr = _policyService is not null
            ? await _policyService.GetUserOverrideAsync(userId, ct)
            : await _db.ListeningUserPolicyOverrides.FirstOrDefaultAsync(o => o.UserId == userId, ct);
        if (ovr?.ExpiresAt is DateTimeOffset expiresAt && expiresAt <= DateTimeOffset.UtcNow)
            ovr = null;
        return ListeningPolicyResolver.Resolve(policy, ovr);
    }

    private static bool TryReadCapturedSessionPolicy(
        string? policySnapshotJson,
        out EffectiveListeningPolicy? policy)
    {
        policy = null;
        if (string.IsNullOrWhiteSpace(policySnapshotJson)) return false;
        try
        {
            using var document = JsonDocument.Parse(policySnapshotJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("effectiveSessionPolicy", out var policyElement))
            {
                return false;
            }

            if (policyElement.ValueKind != JsonValueKind.Object
                || CapturedPolicyProperties.Any(property => !policyElement.TryGetProperty(property, out _)))
            {
                // The captured property is present but incomplete. Treat it as
                // a strict snapshot rather than falling back to a newer live
                // policy that could be more permissive.
                return true;
            }

            var parsed = JsonSerializer.Deserialize<EffectiveListeningPolicy>(policyElement.GetRawText(), JsonOptions);
            policy = parsed;
            return true;
        }
        catch (JsonException)
        {
            // The property was present but its value was malformed. Returning
            // true with a null output makes the caller select strict defaults.
            return policySnapshotJson.Contains("effectiveSessionPolicy", StringComparison.Ordinal);
        }
    }

    private static NavigationState? ParseNavigationState(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var state = JsonSerializer.Deserialize<NavigationState>(json);
            return state is null || !ListeningFsmTransitions.IsKnownState(state.State) || state.Locks is null
                ? null
                : state;
        }
        catch { return null; }
    }

    private static NavigationState SeedDefaultNavigation(ListeningAttempt attempt, EffectiveListeningPolicy policy)
        => attempt.Status == ListeningAttemptStatus.InProgress
            ? new(State: ListeningFsmTransitions.Intro, Locks: Array.Empty<string>())
            : new(State: ListeningFsmTransitions.Submitted, Locks: ListeningFsmTransitions.ForwardPath.ToArray());

    private static bool RequiresTechReadiness(
        string fromState,
        string toState,
        EffectiveListeningPolicy policy,
        IListeningModePolicy mode)
        => policy.TechReadinessRequired
           && mode.RequiresTechReadiness
           && string.Equals(fromState, ListeningFsmTransitions.Intro, StringComparison.Ordinal)
           && string.Equals(toState, ListeningFsmTransitions.A1Preview, StringComparison.Ordinal);

    private static bool HasValidTechReadiness(
        string? json,
        EffectiveListeningPolicy policy,
        DateTimeOffset now,
        out string reason)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            reason = "Audio readiness check is required before starting this Listening attempt.";
            return false;
        }

        TechReadinessSnapshot? snapshot;
        try
        {
            snapshot = JsonSerializer.Deserialize<TechReadinessSnapshot>(json, JsonOptions);
        }
        catch
        {
            reason = "Audio readiness check is invalid and must be repeated.";
            return false;
        }

        if (snapshot is null || !snapshot.AudioOk)
        {
            reason = "Audio readiness check must pass before starting this Listening attempt.";
            return false;
        }

        if (snapshot.CheckedAt.AddMilliseconds(policy.TechReadinessTtlMs) < now)
        {
            reason = "Audio readiness check has expired and must be repeated.";
            return false;
        }

        reason = string.Empty;
        return true;
    }

    /// <summary>WS2 — the sound-check gate only fires on the very first
    /// strict transition (<c>intro → a1_preview</c>) for OneWayLocks modes
    /// (Exam / OET@Home). Free-nav modes (Paper / Learning / Diagnostic) are
    /// never gated.</summary>
    private static bool RequiresAudioCheck(
        string fromState,
        string toState,
        IListeningModePolicy mode)
        => mode.OneWayLocks
           && string.Equals(fromState, ListeningFsmTransitions.Intro, StringComparison.Ordinal)
           && string.Equals(toState, ListeningFsmTransitions.A1Preview, StringComparison.Ordinal);

    /// <summary>WS2 — true when the learner has a pathway sound-check that
    /// passed within <see cref="AudioCheckTtlMs"/>. Reads the same
    /// <see cref="Domain.LearnerListeningProfile"/> row the Listening flow
    /// writes <c>AudioCheckPassedAt</c> onto. A missing profile (learner who
    /// never onboarded the Listening pathway) fails closed.</summary>
    private async Task<bool> HasValidAudioCheckAsync(
        string userId, DateTimeOffset now, CancellationToken ct)
    {
        var passedAt = await _db.LearnerListeningProfiles
            .AsNoTracking()
            .Where(p => p.UserId == userId)
            .Select(p => p.AudioCheckPassedAt)
            .FirstOrDefaultAsync(ct);

        return passedAt is { } at && at.AddMilliseconds(AudioCheckTtlMs) >= now;
    }

    private async Task<bool> IsFreeSamplePaperAsync(string paperId, CancellationToken ct)
        => OetLearner.Api.Services.Content.ContentEntitlementService.IsFreeSample(await _db.ContentPapers.AsNoTracking()
            .Where(p => p.Id == paperId)
            .Select(p => p.TagsCsv)
            .FirstOrDefaultAsync(ct));

    /// <summary>
    /// Resolve the per-state window in milliseconds.
    ///
    /// WS4: the window is read from the paper's authored exam-sequence when one
    /// exists; otherwise it is read from the canonical sequence the
    /// <see cref="ListeningSequenceService"/> derives from the effective policy.
    /// The derived sequence carries the SAME base durations the legacy switch
    /// produced, so a paper with a null <c>ListeningSequenceJson</c> is
    /// byte-identical to the prior behaviour. The <c>ExtraTimePct</c>
    /// multiplier is applied here exactly as it was before — once, on top of
    /// the base value — so neither the authored nor the derived path
    /// double-counts entitlement.
    /// </summary>
    private async Task<int> ComputeWindowMsAsync(
        string paperId, NavigationState nav,
        EffectiveListeningPolicy p, IListeningModePolicy mode, DateTimeOffset now, CancellationToken ct)
    {
        var state = nav.State;
        var authored = await _sequences.GetAsync(paperId, ct);
        var sequence = authored ?? _sequences.DeriveFromPolicy(p, mode);

        // Option B (owner, 16 Dec 2026): in a strict exam, the checking time after a section's audio is the section clock minus what the
        // audio already used, so a paper with a longer or shorter recording gets the right time. Attempts that began before this (no
        // anchor), authored sequences and an admin switch-off keep the fixed windows.
        if (authored is null && mode.OneWayLocks && nav.SectionOpenedAt is { } opened
            && Tunables.ListeningReviewFromSectionClock.Value
            && SectionClockSeconds(state) is { } clockSeconds)
        {
            var clockMs = ApplyExtraTime(p, clockSeconds * 1000);
            var usedMs = (long)Math.Max(0, (now - opened).TotalMilliseconds);
            return (int)Math.Clamp(clockMs - usedMs, 0, clockMs);
        }

        // The matching sequence item's duration is the base (pre extra-time)
        // window. If a hand-edited sequence somehow lacks the state, fall back
        // to the canonical base value so a live attempt can never stall.
        var baseMs = ListeningSequenceService.WindowMsForState(sequence, state)
                     ?? ListeningSequenceService.BaseWindowMs(state, p, mode);

        return ApplyExtraTime(p, baseMs);
    }

    /// <summary>The section clock of a timed section's checking state (null for any other state).</summary>
    internal static int? SectionClockSeconds(string state) => state switch
    {
        ListeningFsmTransitions.A1Review => Tunables.ListeningSectionClockSecondsA1.Value,
        ListeningFsmTransitions.A2Review => Tunables.ListeningSectionClockSecondsA2.Value,
        ListeningFsmTransitions.C1Review => Tunables.ListeningSectionClockSecondsC1.Value,
        ListeningFsmTransitions.C2Review => Tunables.ListeningSectionClockSecondsC2.Value,
        _ => null,
    };

    /// <summary>Extra-time entitlement multiplier — byte-identical to the
    /// legacy inline <c>Apply</c> in the old <c>ComputeWindowMs</c>.</summary>
    private static int ApplyExtraTime(EffectiveListeningPolicy p, int ms)
        => p.ExtraTimePct > 0
            ? (int)Math.Round(ms * (1.0 + p.ExtraTimePct / 100.0))
            : ms;

    private async Task PersistNavigationAsync(
        ListeningAttempt attempt, NavigationState nav,
        EffectiveListeningPolicy policy, IListeningModePolicy mode,
        DateTimeOffset now, CancellationToken ct)
    {
        // The section clock starts when its audio does: stamp it on entering a timed audio state, keep it through the checking state.
        if (nav.State is ListeningFsmTransitions.A1Audio or ListeningFsmTransitions.A2Audio
            or ListeningFsmTransitions.C1Audio or ListeningFsmTransitions.C2Audio)
            nav = nav with { SectionOpenedAt = now };
        attempt.NavigationStateJson = JsonSerializer.Serialize(nav);
        attempt.WindowStartedAt = now;
        attempt.WindowDurationMs = await ComputeWindowMsAsync(attempt.PaperId, nav, policy, mode, now, ct);
        attempt.LastActivityAt = now;
        await _db.SaveChangesAsync(ct);
    }

    private static SessionStateDto ToDto(
        ListeningAttempt a, NavigationState nav,
        EffectiveListeningPolicy policy, IListeningModePolicy mode)
    {
        var remainingMs = (a.WindowStartedAt is { } ws && a.WindowDurationMs is { } dur)
            ? Math.Max(0, dur - (int)(DateTimeOffset.UtcNow - ws).TotalMilliseconds)
            : 0;

        return new SessionStateDto(
            AttemptId: a.Id,
            Mode: mode.Mode,
            State: nav.State,
            Locks: nav.Locks,
            WindowDurationMs: a.WindowDurationMs ?? 0,
            WindowRemainingMs: remainingMs,
            ConfirmRequired: mode.ConfirmDialogRequired,
            FreeNavigation: mode.FreeNavigation,
            OneWayLocks: mode.OneWayLocks,
            UnansweredWarningRequired: mode.UnansweredWarningRequired,
            AnnotationsJson: a.AnnotationsJson);
    }

    // R08 — annotation persistence (highlights + strikethroughs).

    /// <summary>Hard cap on the per-attempt annotations payload. Larger
    /// payloads are rejected with <c>listening_annotations_too_large</c>. The
    /// limit is intentionally generous (64 KB) but bounded so a hostile
    /// client cannot stuff arbitrary blobs onto the attempt row.</summary>
    public static int MaxAnnotationsBytes => Tunables.ListeningAnnotationsMaxKb.Value * 1024;

    public async Task SaveAnnotationsAsync(
        string attemptId, string userId, string? annotationsJson, CancellationToken ct)
    {
        var attempt = await LoadOwnedAttemptAsync(attemptId, userId, ct);
        EnsureAttemptNotOnAdminReviewHold(attempt);
        if (attempt.Status != ListeningAttemptStatus.InProgress)
        {
            throw ApiException.Conflict(
                "listening_annotations_attempt_not_in_progress",
                "Annotations can only be saved while the attempt is in progress.");
        }

        var normalized = string.IsNullOrWhiteSpace(annotationsJson) ? null : annotationsJson;
        if (normalized is not null)
        {
            // Use UTF-8 byte length so single multibyte chars (e.g. learner
            // typed a non-Latin highlight label) count fairly.
            var bytes = System.Text.Encoding.UTF8.GetByteCount(normalized);
            if (bytes > MaxAnnotationsBytes)
            {
                throw ApiException.Validation(
                    "listening_annotations_too_large",
                    $"Annotations payload is {bytes} bytes; limit is {MaxAnnotationsBytes}.");
            }

            // Cheap shape guard — must parse as JSON. Avoids storing junk that
            // would crash the frontend on hydrate.
            try { using var _ = JsonDocument.Parse(normalized); }
            catch (JsonException)
            {
                throw ApiException.Validation(
                    "listening_annotations_invalid_json",
                    "Annotations payload must be valid JSON.");
            }
        }

        attempt.AnnotationsJson = normalized;
        attempt.LastActivityAt = _clock.GetUtcNow();

        _db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = _clock.GetUtcNow(),
            ActorId = userId,
            ActorName = userId,
            Action = "listening.session.annotations_saved",
            ResourceType = "ListeningAttempt",
            ResourceId = attemptId,
            Details = JsonSerializer.Serialize(new { bytesStored = normalized is not null ? System.Text.Encoding.UTF8.GetByteCount(normalized) : 0 }),
        });

        await _db.SaveChangesAsync(ct);
    }

    public async Task<string?> GetAnnotationsAsync(
        string attemptId, string userId, CancellationToken ct)
    {
        var attempt = await LoadOwnedAttemptAsync(attemptId, userId, ct);
        return attempt.AnnotationsJson;
    }

    private static string? NormalizeTelemetry(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var normalized = value.Trim();
        return normalized.Length <= maxLength ? normalized : normalized[..maxLength];
    }

    private static double? NormalizeNonNegative(double? value)
        => value is double v && double.IsFinite(v) && v >= 0 ? v : null;

    private static int? NormalizeNonNegative(int? value)
        => value is int v && v >= 0 ? v : null;
}

// DTOs

/// <summary>The one-way exam position. <c>SectionOpenedAt</c> is when the current timed section's audio started (null for attempts that began before the checking time followed the audio length).</summary>
public sealed record NavigationState(string State, string[] Locks, DateTimeOffset? SectionOpenedAt = null);

public sealed record AdvanceCommand(string ToState, string? ConfirmToken);

public sealed record TechReadinessCommand(
    bool AudioOk,
    int DurationMs,
    // v1.1 technical guidance telemetry. The client may enumerate
    // `navigator.mediaDevices` and report the active device label so the UI and
    // support tooling can explain real-exam recommendations. These fields are
    // never a platform launch gate.
    string? AudioOutputDeviceLabel = null,
    string? AudioInputDeviceLabel = null,
    int? ScreenWidth = null,
    int? ScreenHeight = null,
    int? DisplayScalePercent = null,
    string? DeviceType = null,
    string? AppVersion = null,
    string? BrowserName = null,
    string? BrowserVersion = null,
    string? NetworkEffectiveType = null,
    double? NetworkDownlinkMbps = null,
    int? NetworkRttMs = null,
    bool? NetworkSaveData = null);

public sealed record TechReadinessSnapshot(
    bool AudioOk,
    int DurationMs,
    DateTimeOffset CheckedAt,
    string? AudioOutputDeviceLabel = null,
    string? AudioInputDeviceLabel = null,
    int? ScreenWidth = null,
    int? ScreenHeight = null,
    int? DisplayScalePercent = null,
    string? DeviceType = null,
    string? AppVersion = null,
    string? BrowserName = null,
    string? BrowserVersion = null,
    string? NetworkEffectiveType = null,
    double? NetworkDownlinkMbps = null,
    int? NetworkRttMs = null,
    bool? NetworkSaveData = null);

public sealed record TechReadinessDto(
    bool AudioOk,
    int DurationMs,
    DateTimeOffset CheckedAt,
    int TtlMs,
    string? AudioOutputDeviceLabel = null,
    string? AudioInputDeviceLabel = null,
    bool BluetoothAudioDetected = false,
    bool ResolutionMeetsMinimum = true,
    bool DisplayScaleAcceptable = true,
    string? DeviceType = null,
    string? AppVersion = null,
    string? BrowserName = null,
    string? BrowserVersion = null,
    string? NetworkEffectiveType = null,
    double? NetworkDownlinkMbps = null,
    int? NetworkRttMs = null,
    bool? NetworkSaveData = null,
    bool TechnicalRequirementsGuidanceOnly = true);

/// <summary>
/// Configuration for advisory technical-readiness metadata. Centralised so a
/// single edit updates `RecordTechReadinessAsync` and the contract tests. The
/// values describe real-exam guidance; they do not authorize a launch block.
/// </summary>
public static class TechReadinessAudioPolicy
{
    public const int MinScreenWidth = 1920;
    public const int MinScreenHeight = 1080;
    public const int MaxDisplayScalePercent = 125;

    /// <summary>
    /// Case-insensitive regex applied to `audioOutputDeviceLabel` /
    /// `audioInputDeviceLabel`. Matches well-known Bluetooth / wireless device
    /// labels so candidate guidance and audit data can be more specific.
    /// </summary>
    public static readonly System.Text.RegularExpressions.Regex BluetoothDeviceLabelPattern =
        new(@"\b(bluetooth|airpods|beats|wireless|sony wf|sony wh|jabra|bose qc)\b",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    public static bool LabelLooksBluetooth(string? label)
        => !string.IsNullOrWhiteSpace(label) && BluetoothDeviceLabelPattern.IsMatch(label!);
}

public sealed record SessionStateDto(
    string AttemptId, string Mode, string State, string[] Locks,
    int WindowDurationMs, int WindowRemainingMs,
    bool ConfirmRequired, bool FreeNavigation, bool OneWayLocks,
    bool UnansweredWarningRequired,
    /// <summary>Listening V2 — R08 highlights + strikethroughs payload last
    /// persisted by the learner. Null when no annotations have been saved.
    /// Frontend hydrates `useListeningAnnotations` from this on mount.</summary>
    string? AnnotationsJson);

public sealed record AdvanceResultDto(
    string Outcome,                          // "applied" | "confirm-required" | "rejected"
    SessionStateDto? State,
    string? ConfirmToken,
    int? ConfirmTokenTtlMs,
    string? RejectionReason,
    string? RejectionDetail)
{
    public static AdvanceResultDto Applied(SessionStateDto state)
        => new("applied", state, null, null, null, null);
    public static AdvanceResultDto ConfirmRequired(string token, int ttlMs)
        => new("confirm-required", null, token, ttlMs, null, null);
    public static AdvanceResultDto Rejected(string reason, string detail)
        => new("rejected", null, null, null, reason, detail);
}

public sealed record AudioResumeDto(bool Resume, string ServerState, int ResumeAtMs, string Reason);

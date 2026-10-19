using System.Collections.Concurrent;

namespace OetLearner.Api.Services.Placement.Engine;

// ─────────────────────────────────────────────────────────────────────────────
// Placement engine - Speaking, Writing, results, review, retention and inventory
// (port of the standalone engine's services.rs from compute_receptive_profile to
// run_retention_sweep, plus the review / inventory handlers of api.rs).
//
// Files: this one holds session helpers, Speaking, Writing and the background
// rating pipeline; PlacementProductiveService.Results.cs the result reports and
// progress; PlacementProductiveService.Review.cs the staff review console,
// rescore, human score, retention and the bank inventory.
//
// Persistence rules (owner brief, "persist before rate"):
//   * a submission is written to the session FIRST;
//   * the automated rating then runs in the background, never inside the request,
//     so a slow or failing provider can neither lose a recording nor hold the
//     candidate on a spinner;
//   * every session write is a compare-and-swap with a bounded retry, so eight
//     ratings finishing at once cannot overwrite each other.
// Registered SCOPED; the background rating resolves a fresh instance from a new
// scope and never touches the request's scope, HttpContext or cancellation token.
// ─────────────────────────────────────────────────────────────────────────────

public sealed partial class PlacementProductiveService
{
    private const int MaxCasAttempts = 10;
    private const int MaxDraftChars = 20000;
    private const int SpeakingCompleteCap = 8;
    private const int WritingCompleteCap = 4;
    private const int MaxPreviousReports = 20;

    private static readonly TimeSpan InFlightStaleAfter = TimeSpan.FromMinutes(4);

    /// <summary>"sessionId:taskId" → when a background rating for it started.
    /// Process-wide on purpose: it stops the status poll from starting a second
    /// rating for a task whose rating is still running.</summary>
    private static readonly ConcurrentDictionary<string, DateTimeOffset> InFlight = new(StringComparer.Ordinal);

    private readonly IPlacementSessionStore _store;
    private readonly PlacementSeedBankProvider _banks;
    private readonly IPlacementRatingService _ratingService;
    private readonly IPlacementRecordingStore _recordings;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _clock;
    private readonly ILogger<PlacementProductiveService> _logger;

    public PlacementProductiveService(
        IPlacementSessionStore store,
        PlacementSeedBankProvider banks,
        IPlacementRatingService rating,
        IPlacementRecordingStore recordings,
        IServiceScopeFactory scopeFactory,
        TimeProvider clock,
        ILogger<PlacementProductiveService> logger)
    {
        _store = store;
        _banks = banks;
        _ratingService = rating;
        _recordings = recordings;
        _scopeFactory = scopeFactory;
        _clock = clock;
        _logger = logger;
    }

    // ── Shared helpers ───────────────────────────────────────────────────────

    private string Now() => _clock.GetUtcNow().ToString("o");

    private static string NewRatingId() => "rat_" + Guid.NewGuid().ToString("N").Substring(0, 12);

    private async Task<PlacementLoadedSession> LoadAsync(string sessionId, CancellationToken ct)
    {
        var loaded = await _store.GetAsync(sessionId, ct);
        if (loaded == null)
        {
            throw PlacementEngineException.NotFound("Session not found");
        }
        return loaded;
    }

    private static bool IsConcurrencyConflict(PlacementEngineException ex) =>
        ex.Kind == "conflict" && ex.Message.Contains("concurrently", StringComparison.OrdinalIgnoreCase);

    /// <summary>Load → mutate → compare-and-swap save, retried when another writer
    /// got in first. The mutator runs on a FRESH copy every attempt, so it must
    /// derive everything from the session it is given. Return false to skip the
    /// write (nothing changed). Returns the session as mutated.</summary>
    private async Task<PlacementSessionState> MutateIfAsync(
        string sessionId,
        Func<PlacementSessionState, bool> mutate,
        CancellationToken ct)
    {
        for (var attempt = 0; attempt < MaxCasAttempts; attempt++)
        {
            var loaded = await LoadAsync(sessionId, ct);
            var session = loaded.Session;
            if (!mutate(session))
            {
                return session;
            }

            try
            {
                await _store.SaveAsync(session, loaded.Version, ct);
                return session;
            }
            catch (PlacementEngineException ex) when (IsConcurrencyConflict(ex))
            {
                await Task.Delay(Random.Shared.Next(20, 121), ct);
            }
        }

        throw PlacementEngineException.Conflict("Session was updated concurrently - please retry");
    }

    private Task<PlacementSessionState> MutateAsync(
        string sessionId,
        Action<PlacementSessionState> mutate,
        CancellationToken ct) =>
        MutateIfAsync(
            sessionId,
            s =>
            {
                mutate(s);
                return true;
            },
            ct);

    private static PlacementProductiveState StateFor(PlacementSessionState session, string module) =>
        module == PlacementModules.Speaking ? session.SpkState : session.WrtState;

    private static bool HasLiveRating(PlacementProductiveState state, string taskId)
    {
        foreach (var r in state.Ratings)
        {
            if (r.SupersededBy == null && string.Equals(r.TaskId, taskId, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Submitted tasks that have no live rating row yet.</summary>
    private static List<string> PendingTaskIds(PlacementProductiveState state)
    {
        var pending = new List<string>();
        foreach (var taskId in state.SubmittedTasks)
        {
            if (!HasLiveRating(state, taskId))
            {
                pending.Add(taskId);
            }
        }
        return pending;
    }

    /// <summary>Derive the productive route from the three objective outcomes, once
    /// per session (the same median / lift rule the engine used). Returns true
    /// when the session changed.</summary>
    private static bool EnsureProductiveRoute(PlacementSessionState session)
    {
        if (session.ProductiveRoute != null)
        {
            return false;
        }

        var outcomes = new List<PlacementProductiveRoutePolicy.ModuleOutcome>
        {
            new PlacementProductiveRoutePolicy.ModuleOutcome
            {
                Module = PlacementModules.LanguageSystems,
                Band = session.LsState.Outcome?.Band,
                Range = session.LsState.Outcome?.Range,
            },
            new PlacementProductiveRoutePolicy.ModuleOutcome
            {
                Module = PlacementModules.Reading,
                Band = session.RdState.Outcome?.Band,
                Range = session.RdState.Outcome?.Range,
            },
            new PlacementProductiveRoutePolicy.ModuleOutcome
            {
                Module = PlacementModules.Listening,
                Band = session.LsnState.Outcome?.Band,
                Range = session.LsnState.Outcome?.Range,
            },
        };
        var decision = PlacementProductiveRoutePolicy.Calculate(outcomes);
        session.ProductiveRoute = decision.Route;
        session.Flags.AddRange(decision.Flags);
        return true;
    }

    private async Task DeleteQuietlyAsync(string fileName)
    {
        try
        {
            await _recordings.DeleteAsync(fileName, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not delete an unreferenced placement recording {FileName}", fileName);
        }
    }

    // ── Speaking ─────────────────────────────────────────────────────────────

    private static List<PlacementSpeakingTask> SpeakingTasksForRoute(
        PlacementSeedBank bank,
        string route,
        PlacementAccommodations accommodations)
    {
        var tasks = new List<PlacementSpeakingTask>();
        foreach (var task in bank.SpeakingTasks)
        {
            if (!string.Equals(task.Route, route, StringComparison.Ordinal))
            {
                continue;
            }
            if (accommodations.OralReadingAlternative && task.TaskType == "oral_reading")
            {
                continue;
            }
            tasks.Add(task);
        }
        return tasks;
    }

    /// <summary>The prompt text the candidate is served for a Speaking task. The
    /// model script (<c>AudioScript</c>) stays server-side, so it must not ride
    /// along inside the prompt either: a heard-only task gets the repeat
    /// instruction, a retell keeps its own instruction minus the quoted message,
    /// every other task reads as authored.</summary>
    private static string CandidateSpeakingPrompt(PlacementSpeakingTask task)
    {
        if (!task.CandidateSeesText)
        {
            return PlacementLimits.SpeakingRepeatInstruction;
        }

        if (task.Delivery == "audio_then_speak")
        {
            var script = task.AudioScript?.Trim();
            if (!string.IsNullOrEmpty(script))
            {
                var at = task.Prompt.IndexOf(script, StringComparison.Ordinal);
                if (at >= 0)
                {
                    var rawRest = task.Prompt.Substring(at + script.Length);
                    var start = 0;
                    while (start < rawRest.Length && (rawRest[start] == '"' || char.IsWhiteSpace(rawRest[start])))
                    {
                        start++;
                    }
                    var rest = rawRest.Substring(start).TrimEnd();
                    return rest.Length == 0
                        ? PlacementLimits.SpeakingRetellInstruction
                        : "Listen to the recording. " + rest;
                }
            }
        }

        return task.Prompt;
    }

    /// <summary>Produced prompt audio (sentence to repeat, retell message,
    /// interlocutor line), served like Listening audio; null when none exists.</summary>
    private static PlacementTaskAudio? PromptAudioFor(PlacementSeedBank bank, string taskId)
    {
        var hasManifest = bank.MediaManifest.TryGetValue(taskId, out var asset);
        if (!hasManifest && bank.Mp3PathFor(taskId) == null)
        {
            return null;
        }

        return new PlacementTaskAudio
        {
            StoragePath = "/api/media/audio/" + taskId + ".mp3",
            DurationSec = hasManifest && asset != null ? asset.DurationSec : 0.0,
        };
    }

    public async Task<List<PlacementSpeakingTask>> GetSpeakingTasksAsync(string sessionId, CancellationToken ct)
    {
        var bank = _banks.Bank;

        var session = await MutateIfAsync(
            sessionId,
            s =>
            {
                var changed = EnsureProductiveRoute(s);
                var routeNow = s.ProductiveRoute ?? PlacementRoutes.B1B2;
                var spk = s.SpkState;
                if (!string.Equals(spk.Route, routeNow, StringComparison.Ordinal))
                {
                    spk.Route = routeNow;
                    changed = true;
                }
                // A resumed, fully submitted assessment stays "complete".
                if (spk.Status != "in_progress" && spk.Status != "complete")
                {
                    spk.Status = "in_progress";
                    changed = true;
                }
                var ids = SpeakingTasksForRoute(bank, routeNow, s.Accommodations).Select(t => t.TaskId).ToList();
                if (!spk.TaskIds.SequenceEqual(ids))
                {
                    spk.TaskIds = ids;
                    changed = true;
                }
                return changed;
            },
            ct);

        var route = session.ProductiveRoute ?? PlacementRoutes.B1B2;
        var multiplier = PlacementUnitTiming.ExtraTimeMultiplier(session.Accommodations.EffectiveExtraTimePercent());
        var result = new List<PlacementSpeakingTask>();

        foreach (var task in SpeakingTasksForRoute(bank, route, session.Accommodations))
        {
            // On a resume the candidate is only handed what is still to do.
            if (session.SpkState.SubmittedTasks.Contains(task.TaskId))
            {
                continue;
            }

            var candidate = task.CloneForCandidate();
            // Prompt first: it reads the script, which the clone has already dropped.
            candidate.Prompt = CandidateSpeakingPrompt(task);
            candidate.Audio = PromptAudioFor(bank, task.TaskId);
            if (!task.CandidateSeesText && candidate.Audio == null)
            {
                _logger.LogError(
                    "Placement speaking task {TaskId} is audio-only but has no produced audio",
                    task.TaskId);
            }

            var timing = PlacementUnitTiming.SpeakingSeconds(task.TaskType, route);
            candidate.PrepSeconds = (int)Math.Round(timing.Prep * multiplier, MidpointRounding.AwayFromZero);
            candidate.MaxSpeakSeconds = timing.MaxSpeak;
            candidate.MaxAttempts = PlacementLimits.SpeakingMaxAttempts;
            candidate.AttemptsUsed = session.SpkState.Attempts.TryGetValue(task.TaskId, out var usedAttempts)
                ? usedAttempts
                : 0;
            candidate.LastStoragePath = session.SpkState.Uploads.TryGetValue(task.TaskId, out var storedAttempts)
                && storedAttempts.Count > 0
                    ? storedAttempts[storedAttempts.Count - 1].StoragePath
                    : null;
            result.Add(candidate);
        }

        return result;
    }

    /// <summary>Brief P0: at most two recording attempts per task. Throws when the
    /// task cannot take another recording; returns the attempts already made.</summary>
    private static int CheckUploadAllowed(PlacementProductiveState spk, string taskId)
    {
        if (!spk.TaskIds.Contains(taskId))
        {
            throw PlacementEngineException.Invalid("This task is not part of your Speaking assessment.");
        }
        if (spk.SubmittedTasks.Contains(taskId))
        {
            throw PlacementEngineException.Conflict("task already submitted");
        }

        var previous = spk.Uploads.TryGetValue(taskId, out var stored) ? stored.Count : 0;
        if (spk.Attempts.TryGetValue(taskId, out var counted) && counted > previous)
        {
            previous = counted;
        }
        if (previous >= PlacementLimits.SpeakingMaxAttempts)
        {
            throw PlacementEngineException.Limit("You have used both recording attempts for this task.");
        }
        return previous;
    }

    public async Task<PlacementUploadResult> StoreSpeakingRecordingAsync(
        string sessionId,
        string taskId,
        byte[] bytes,
        CancellationToken ct)
    {
        if (bytes == null || bytes.Length == 0)
        {
            throw PlacementEngineException.Invalid("The recording is empty.");
        }
        if (bytes.Length > PlacementLimits.MaxRecordingBytes)
        {
            throw PlacementEngineException.Invalid("The recording is too large (the limit is 20 MB).");
        }

        // The container is detected from the bytes; the name the client sent is never trusted.
        var extension = PlacementAudioProbe.ExtensionForBytes(bytes);
        if (extension == null)
        {
            throw PlacementEngineException.Invalid("unsupported recording format - upload webm, m4a/mp4, or wav");
        }

        // Refuse before storing anything, so a rejected upload leaves no file behind.
        var loaded = await LoadAsync(sessionId, ct);
        CheckUploadAllowed(loaded.Session.SpkState, taskId);

        var metrics = PlacementAudioProbe.Probe(bytes);
        var fileName = await _recordings.SaveAsync(bytes, extension, ct);
        var attemptNo = 0;

        try
        {
            await MutateIfAsync(
                sessionId,
                s =>
                {
                    var spk = s.SpkState;
                    // Re-checked on the fresh copy: two parallel uploads cannot both take the last attempt.
                    var previous = CheckUploadAllowed(spk, taskId);
                    attemptNo = previous + 1;

                    if (!spk.Uploads.TryGetValue(taskId, out var attempts))
                    {
                        attempts = new List<PlacementSpeakingUpload>();
                        spk.Uploads[taskId] = attempts;
                    }
                    attempts.Add(new PlacementSpeakingUpload
                    {
                        StoragePath = fileName,
                        Attempt = attemptNo,
                        UploadedAt = Now(),
                        DurationSec = metrics.DurationSec,
                        ClippingRatio = metrics.ClippingRatio,
                        SpeechRatio = metrics.SpeechRatio,
                        Container = metrics.Container,
                        MetricsProvenance = metrics.MetricsProvenance,
                        SizeBytes = metrics.SizeBytes,
                    });
                    spk.Attempts[taskId] = attemptNo;
                    return true;
                },
                ct);
        }
        catch (PlacementEngineException)
        {
            // The refusal happened before the session changed: the file is unreferenced.
            await DeleteQuietlyAsync(fileName);
            throw;
        }

        return new PlacementUploadResult
        {
            Status = "uploaded",
            StoragePath = fileName,
            Metrics = metrics,
            Attempt = attemptNo,
            MaxAttempts = PlacementLimits.SpeakingMaxAttempts,
            AttemptsLeft = Math.Max(0, PlacementLimits.SpeakingMaxAttempts - attemptNo),
        };
    }

    public async Task<PlacementSubmissionResult> SubmitSpeakingAsync(
        string sessionId,
        string taskId,
        string storagePath,
        CancellationToken ct)
    {
        var fileName = (storagePath ?? string.Empty).Trim();
        if (fileName.Length == 0
            || fileName.IndexOfAny(new[] { '/', '\\', ':' }) >= 0
            || fileName.Contains("..", StringComparison.Ordinal))
        {
            throw PlacementEngineException.Invalid(
                "a real uploaded recording is required - upload the recording first, then submit its storage_path");
        }

        // Persist the submission BEFORE rating: a provider failure or a crash can
        // never lose the candidate's recording.
        await MutateIfAsync(
            sessionId,
            s =>
            {
                var spk = s.SpkState;
                if (spk.SubmittedTasks.Contains(taskId))
                {
                    throw PlacementEngineException.Conflict("task already submitted");
                }
                if (!spk.TaskIds.Contains(taskId))
                {
                    throw PlacementEngineException.Invalid("This task is not part of your Speaking assessment.");
                }
                var matches = spk.Uploads.TryGetValue(taskId, out var attempts)
                    && attempts.Any(u => string.Equals(u.StoragePath, fileName, StringComparison.Ordinal));
                if (!matches)
                {
                    throw PlacementEngineException.Invalid(
                        "storage_path does not match a recording uploaded for this task - upload the recording first");
                }

                s.StateVersion += 1;
                spk.AudioPaths[taskId] = fileName;
                spk.SubmittedTasks.Add(taskId);
                if (spk.SubmittedTasks.Count >= Math.Min(spk.TaskIds.Count, SpeakingCompleteCap))
                {
                    spk.Status = "complete";
                }
                return true;
            },
            ct);

        StartBackgroundRating(sessionId, taskId, PlacementModules.Speaking);

        return new PlacementSubmissionResult
        {
            Accepted = true,
            TaskId = taskId,
            Status = "assessing",
            Usable = null,
            RatingId = null,
        };
    }

    // ── Writing ──────────────────────────────────────────────────────────────

    public async Task<List<PlacementWritingTask>> GetWritingTasksAsync(string sessionId, CancellationToken ct)
    {
        var bank = _banks.Bank;

        var session = await MutateIfAsync(
            sessionId,
            s =>
            {
                var changed = EnsureProductiveRoute(s);
                var routeNow = s.ProductiveRoute ?? PlacementRoutes.B1B2;
                var wrt = s.WrtState;
                if (!string.Equals(wrt.Route, routeNow, StringComparison.Ordinal))
                {
                    wrt.Route = routeNow;
                    changed = true;
                }
                if (wrt.Status != "in_progress" && wrt.Status != "complete")
                {
                    wrt.Status = "in_progress";
                    changed = true;
                }
                var ids = bank.WritingTasks
                    .Where(t => string.Equals(t.Route, routeNow, StringComparison.Ordinal) && t.ScoredInWritingLevel)
                    .Select(t => t.TaskId)
                    .ToList();
                if (!wrt.TaskIds.SequenceEqual(ids))
                {
                    wrt.TaskIds = ids;
                    changed = true;
                }
                return changed;
            },
            ct);

        var route = session.ProductiveRoute ?? PlacementRoutes.B1B2;
        var multiplier = PlacementUnitTiming.ExtraTimeMultiplier(session.Accommodations.EffectiveExtraTimePercent());
        var result = new List<PlacementWritingTask>();

        // Only the scored tasks are delivered: the unscored integrated diagnostic has
        // no produced audio yet and its prompt would spell out the transcription
        // target. The evidence rules score the same set.
        foreach (var task in bank.WritingTasks)
        {
            if (!string.Equals(task.Route, route, StringComparison.Ordinal) || !task.ScoredInWritingLevel)
            {
                continue;
            }
            if (session.WrtState.SubmittedTasks.Contains(task.TaskId))
            {
                continue;
            }

            var candidate = task.CloneForCandidate();
            var limit = PlacementUnitTiming.WritingSeconds(task.TaskType, route) ?? task.TimeLimitSeconds;
            candidate.TimeLimitSeconds = (int)Math.Round(limit * multiplier, MidpointRounding.AwayFromZero);
            result.Add(candidate);
        }

        return result;
    }

    public async Task SaveWritingDraftAsync(string sessionId, string taskId, string text, CancellationToken ct)
    {
        var body = text ?? string.Empty;
        if (body.Length > MaxDraftChars)
        {
            throw PlacementEngineException.Invalid("The draft is too long (the limit is 20000 characters).");
        }

        await MutateIfAsync(
            sessionId,
            s =>
            {
                var wrt = s.WrtState;
                if (wrt.SubmittedTasks.Contains(taskId))
                {
                    throw PlacementEngineException.Conflict("task already submitted");
                }
                if (!wrt.TaskIds.Contains(taskId))
                {
                    throw PlacementEngineException.Invalid("This task is not part of your Writing assessment.");
                }
                // Autosave fires often; an unchanged draft costs no write.
                if (wrt.Drafts.TryGetValue(taskId, out var existing) && string.Equals(existing, body, StringComparison.Ordinal))
                {
                    return false;
                }
                wrt.Drafts[taskId] = body;
                return true;
            },
            ct);
    }

    public async Task<PlacementSubmissionResult> SubmitWritingAsync(
        string sessionId,
        string taskId,
        string text,
        CancellationToken ct)
    {
        var body = text ?? string.Empty;
        if (body.Length > MaxDraftChars)
        {
            throw PlacementEngineException.Invalid("The response is too long (the limit is 20000 characters).");
        }

        // Persist the submission BEFORE rating (immutable from here).
        await MutateIfAsync(
            sessionId,
            s =>
            {
                var wrt = s.WrtState;
                if (wrt.SubmittedTasks.Contains(taskId))
                {
                    throw PlacementEngineException.Conflict("task already submitted");
                }
                if (!wrt.TaskIds.Contains(taskId))
                {
                    throw PlacementEngineException.Invalid("This task is not part of your Writing assessment.");
                }

                s.StateVersion += 1;
                wrt.Drafts[taskId] = body;
                wrt.SubmittedTasks.Add(taskId);
                if (wrt.SubmittedTasks.Count >= Math.Min(wrt.TaskIds.Count, WritingCompleteCap))
                {
                    wrt.Status = "complete";
                }
                return true;
            },
            ct);

        StartBackgroundRating(sessionId, taskId, PlacementModules.Writing);

        return new PlacementSubmissionResult
        {
            Accepted = true,
            TaskId = taskId,
            Status = "assessing",
            Usable = null,
            RatingId = null,
        };
    }

    // ── Background rating pipeline ───────────────────────────────────────────

    private static bool TryClaimInFlight(string key, DateTimeOffset now)
    {
        if (InFlight.TryAdd(key, now))
        {
            return true;
        }

        // A marker that is older than the stale window belongs to a rating that died
        // with its process (or hung); take it over, but only if nobody else just did.
        if (InFlight.TryGetValue(key, out var startedAt) && now - startedAt > InFlightStaleAfter)
        {
            return InFlight.TryUpdate(key, now, startedAt);
        }
        return false;
    }

    /// <summary>Start (or restart) the automated rating of one submitted task, off
    /// the request. A no-op while a rating for the same task is already running.</summary>
    private void StartBackgroundRating(string sessionId, string taskId, string module)
    {
        var key = sessionId + ":" + taskId;
        var startedAt = _clock.GetUtcNow();
        if (!TryClaimInFlight(key, startedAt))
        {
            return;
        }

        // Copy what the background work needs: it must not hold the request's instance.
        var scopeFactory = _scopeFactory;
        var logger = _logger;
        try
        {
            _ = Task.Run(() => RunBackgroundRatingAsync(scopeFactory, logger, sessionId, taskId, module, key, startedAt));
        }
        catch (Exception ex)
        {
            InFlight.TryRemove(new KeyValuePair<string, DateTimeOffset>(key, startedAt));
            _logger.LogError(ex, "Could not start the placement rating for session {SessionId} task {TaskId}", sessionId, taskId);
        }
    }

    private static async Task RunBackgroundRatingAsync(
        IServiceScopeFactory scopeFactory,
        ILogger logger,
        string sessionId,
        string taskId,
        string module,
        string key,
        DateTimeOffset startedAt)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var worker = scope.ServiceProvider.GetRequiredService<PlacementProductiveService>();
            await worker.RateAndAppendAsync(sessionId, taskId, module);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Placement background rating failed for session {SessionId} task {TaskId}", sessionId, taskId);
        }
        finally
        {
            // Removes the marker only if it is still ours (a stale takeover keeps its own).
            InFlight.TryRemove(new KeyValuePair<string, DateTimeOffset>(key, startedAt));
        }
    }

    /// <summary>Rate one submitted task and record the result. Runs in a background
    /// scope with no request cancellation token. A provider problem arrives as a
    /// pending_review rating from the rating service; any other failure here is
    /// logged and replaced by a locally built pending_review rating so the
    /// candidate never waits forever.</summary>
    private async Task RateAndAppendAsync(string sessionId, string taskId, string module)
    {
        var ct = CancellationToken.None;
        var route = PlacementRoutes.B1B2;
        PlacementProductiveRating rating;

        try
        {
            var loaded = await _store.GetAsync(sessionId, ct);
            if (loaded == null)
            {
                return;
            }
            var session = loaded.Session;
            var state = StateFor(session, module);
            route = state.Route ?? session.ProductiveRoute ?? PlacementRoutes.B1B2;

            // Not submitted (nothing to rate) or already rated (idempotent restart).
            if (!state.SubmittedTasks.Contains(taskId) || HasLiveRating(state, taskId))
            {
                return;
            }

            rating = await RateTaskAsync(session, taskId, module, route, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Placement rating failed for session {SessionId} task {TaskId}; queuing for human review", sessionId, taskId);
            rating = BuildPendingReview(sessionId, taskId, module, route);
        }

        NormalizeRating(rating, sessionId, taskId, module, route);
        var added = await AppendRatingAsync(sessionId, taskId, module, rating, ct);
        if (added)
        {
            await PushRatingFlagAsync(sessionId, taskId, module, rating, ct);
        }
    }

    private async Task<PlacementProductiveRating> RateTaskAsync(
        PlacementSessionState session,
        string taskId,
        string module,
        string route,
        CancellationToken ct)
    {
        if (module == PlacementModules.Speaking)
        {
            return await RateSpeakingTaskAsync(session, taskId, route, ct);
        }
        return await RateWritingTaskAsync(session, taskId, route, ct);
    }

    private async Task<PlacementProductiveRating> RateSpeakingTaskAsync(
        PlacementSessionState session,
        string taskId,
        string route,
        CancellationToken ct)
    {
        var bank = _banks.Bank;
        var task = bank.SpeakingTasks.FirstOrDefault(t => string.Equals(t.TaskId, taskId, StringComparison.Ordinal));
        var spk = session.SpkState;

        byte[]? audio = null;
        PlacementSpeakingUpload? upload = null;
        if (spk.AudioPaths.TryGetValue(taskId, out var fileName) && !string.IsNullOrEmpty(fileName))
        {
            if (spk.Uploads.TryGetValue(taskId, out var attempts))
            {
                upload = attempts.FirstOrDefault(u => string.Equals(u.StoragePath, fileName, StringComparison.Ordinal));
            }
            audio = await _recordings.ReadAsync(fileName, ct);
            if (audio == null)
            {
                _logger.LogWarning(
                    "Placement recording {FileName} for session {SessionId} task {TaskId} is no longer stored",
                    fileName,
                    session.SessionId,
                    taskId);
            }
        }

        // Metrics are what was measured at upload time; a missing sidecar falls back to
        // measuring the stored bytes, and with neither they stay honestly unmeasured.
        var metrics = new PlacementAudioMetrics();
        if (upload != null)
        {
            metrics.DurationSec = upload.DurationSec;
            metrics.ClippingRatio = upload.ClippingRatio;
            metrics.SpeechRatio = upload.SpeechRatio;
            metrics.Container = upload.Container;
            metrics.MetricsProvenance = upload.MetricsProvenance;
            metrics.SizeBytes = upload.SizeBytes;
        }
        else if (audio != null)
        {
            metrics = PlacementAudioProbe.Probe(audio);
        }

        var mime = metrics.Container switch
        {
            "wav" => "audio/wav",
            "mp4" => "audio/mp4",
            "webm" => "audio/webm",
            _ => "application/octet-stream",
        };

        var request = new PlacementSpeakingRatingRequest
        {
            SessionId = session.SessionId,
            CandidateUid = session.CandidateUid,
            TaskId = taskId,
            Route = route,
            TaskType = task != null ? task.TaskType : "extended_response",
            PromptText = task != null ? task.Prompt : "Speak on the given topic.",
            AudioScript = task?.AudioScript,
            AudioBytes = audio,
            AudioMime = mime,
            Metrics = metrics,
        };
        return await _ratingService.RateSpeakingAsync(request, ct);
    }

    private async Task<PlacementProductiveRating> RateWritingTaskAsync(
        PlacementSessionState session,
        string taskId,
        string route,
        CancellationToken ct)
    {
        var bank = _banks.Bank;
        var task = bank.WritingTasks.FirstOrDefault(t => string.Equals(t.TaskId, taskId, StringComparison.Ordinal));
        var text = session.WrtState.Drafts.TryGetValue(taskId, out var stored) ? stored : string.Empty;

        var request = new PlacementWritingRatingRequest
        {
            SessionId = session.SessionId,
            CandidateUid = session.CandidateUid,
            TaskId = taskId,
            Route = route,
            TaskType = task != null ? task.TaskType : "extended_response",
            PromptText = task != null ? task.Prompt : "Write an essay.",
            CandidateText = text,
        };
        var rating = await _ratingService.RateWritingAsync(request, ct);

        // Behavioural check (engine docs 05 section 2.4): flag boilerplate-style text for a human.
        if (text.Length > 150
            && text.Contains("Furthermore, it is indisputable", StringComparison.Ordinal)
            && !rating.Flags.Contains("ai_suspect_review"))
        {
            rating.Flags.Add("ai_suspect_review");
        }
        return rating;
    }

    /// <summary>A rating row built locally when the automated rating could not be
    /// produced at all: unusable, queued for a human, never a guessed score.</summary>
    private PlacementProductiveRating BuildPendingReview(string sessionId, string taskId, string module, string route)
    {
        return new PlacementProductiveRating
        {
            RatingId = NewRatingId(),
            SessionId = sessionId,
            TaskId = taskId,
            Module = module,
            Route = route,
            Rater = "pending_review",
            Model = null,
            PromptVersion = "pending_review",
            Usable = false,
            UnusableReason = "rating_failed",
            Rationale = "The automated assessment could not be completed; this response is queued for human review.",
            Flags = new List<string> { "pending_review" },
            CreatedAt = Now(),
            HumanReviewStatus = "queued",
        };
    }

    /// <summary>Make sure a rating row carries the identity the session needs,
    /// whatever the rating service filled in.</summary>
    private void NormalizeRating(
        PlacementProductiveRating rating,
        string sessionId,
        string taskId,
        string module,
        string route)
    {
        if (string.IsNullOrWhiteSpace(rating.RatingId))
        {
            rating.RatingId = NewRatingId();
        }
        rating.SessionId = sessionId;
        rating.TaskId = taskId;
        rating.Module = module;
        rating.Route = route;
        rating.SupersededBy = null;
        if (string.IsNullOrWhiteSpace(rating.CreatedAt))
        {
            rating.CreatedAt = Now();
        }
        // An unusable rating always goes to the review queue, so it is queued.
        if (!rating.Usable && rating.HumanReviewStatus == "none")
        {
            rating.HumanReviewStatus = "queued";
        }
    }

    /// <summary>Add the rating to the session unless the task already has a live one
    /// (idempotent: a restarted or duplicated rating never creates a second row).
    /// Returns true when this call added it.</summary>
    private async Task<bool> AppendRatingAsync(
        string sessionId,
        string taskId,
        string module,
        PlacementProductiveRating rating,
        CancellationToken ct)
    {
        var added = false;
        await MutateIfAsync(
            sessionId,
            s =>
            {
                added = false;
                var state = StateFor(s, module);
                if (HasLiveRating(state, taskId))
                {
                    return false;
                }
                state.Ratings.Add(rating.Clone());
                s.StateVersion += 1;
                added = true;
                return true;
            },
            ct);
        return added;
    }

    private async Task PushRatingFlagAsync(
        string sessionId,
        string taskId,
        string module,
        PlacementProductiveRating rating,
        CancellationToken ct)
    {
        // Human review only for uncertain or technical cases (brief P0): the informational
        // audio_metrics_partial flag alone, which every browser recording carries, queues nothing.
        if (rating.Usable && !PlacementRatingService.NeedsHumanReview(rating.Flags))
        {
            return;
        }

        try
        {
            string flagType;
            var reviewFlag = rating.Flags.FirstOrDefault(f => !string.Equals(f, "audio_metrics_partial", StringComparison.Ordinal));
            if (reviewFlag != null)
            {
                flagType = reviewFlag;
            }
            else
            {
                flagType = module == PlacementModules.Speaking ? "unusable_audio" : "flagged_writing";
            }

            await _store.PushReviewFlagAsync(
                new PlacementReviewFlag
                {
                    SessionId = sessionId,
                    TaskId = taskId,
                    FlagType = flagType,
                    Module = module,
                    Details = "Task " + taskId + ": " + rating.Rationale,
                    Timestamp = Now(),
                },
                ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The rating is already stored; a failed queue push must not undo it.
            _logger.LogWarning(ex, "Could not queue the review flag for session {SessionId} task {TaskId}", sessionId, taskId);
        }
    }

    /// <summary>Restart the rating of every submitted task that still has none
    /// (a crashed process, a lost background task). Returns the session as loaded.</summary>
    private async Task<PlacementSessionState> EnsureRatingsAsync(string sessionId, CancellationToken ct)
    {
        var loaded = await LoadAsync(sessionId, ct);
        var session = loaded.Session;

        foreach (var pendingSpeaking in PendingTaskIds(session.SpkState))
        {
            StartBackgroundRating(sessionId, pendingSpeaking, PlacementModules.Speaking);
        }
        foreach (var pendingWriting in PendingTaskIds(session.WrtState))
        {
            StartBackgroundRating(sessionId, pendingWriting, PlacementModules.Writing);
        }
        return session;
    }
}

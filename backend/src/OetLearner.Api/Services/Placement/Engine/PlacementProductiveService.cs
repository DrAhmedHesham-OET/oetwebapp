using System.Collections.Concurrent;
using System.Globalization;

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
    private static int MaxDraftChars => OetLearner.Api.Services.TunableConfig.Tunables.PlacementMaxDraftChars.Value;
    private const int SpeakingCompleteCap = 8;
    private const int WritingCompleteCap = 4;
    private const int MaxPreviousReports = 20;

    /// <summary>A rating marker older than this belongs to a rating that died with its process (or
    /// hung). It is longer than the provider call's own timeout (5 minutes) plus a wait at the
    /// 3-call provider gate, so a rating that is merely queued is never started a second time
    /// (a second call would be billed twice).</summary>
    private static TimeSpan InFlightStaleAfter => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.PlacementInFlightStaleMinutes.Value);

    /// <summary>How long a submitted task may wait for its automated rating before the sweep
    /// gives up and queues it for a person, so a response is never "being assessed" forever.</summary>
    public static TimeSpan MaxAssessingAge => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.PlacementMaxAssessingMinutes.Value);

    /// <summary>A submitted task with no rating after this long (and nothing in flight here) is restarted
    /// by the sweep, so a lost background task is recovered even when the candidate never returns. It is
    /// longer than the provider call's own 5-minute timeout, so a rating still running in ANOTHER
    /// process (a blue/green overlap) has already ended and is never started a second time.</summary>
    private static TimeSpan SweepRestartAfter => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.PlacementSweepRestartMinutes.Value);

    /// <summary>Owner order 2026-10-23: after a TEMPORARY provider error (a timeout, a busy or unreachable provider ...) the
    /// task is not sent to a person; the rating sweep retries it automatically every 15 minutes, for as long as it takes.</summary>
    public static TimeSpan RatingRetryInterval => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.PlacementRatingRetryMinutes.Value);

    /// <summary>Owner order 2026-10-23: "keep retrying until the task is achieved". The window is ten years, i.e. a held task is
    /// never sent to a person because retries ran out; only a result that is not a provider problem (an unreadable or empty
    /// recording, the model's own verdict) ever reaches a person.</summary>
    public static TimeSpan RatingRetryWindow => TimeSpan.FromDays(OetLearner.Api.Services.TunableConfig.Tunables.PlacementRatingRetryWindowDays.Value);

    /// <summary>"sessionId:taskId" → when a background rating for it started.
    /// Process-wide on purpose: it stops the status poll from starting a second
    /// rating for a task whose rating is still running.</summary>
    private static readonly ConcurrentDictionary<string, DateTimeOffset> InFlight = new(StringComparer.Ordinal);

    private readonly IPlacementSessionStore _store;
    private readonly PlacementSeedBankProvider _banks;
    private readonly IPlacementRatingService _ratingService;
    private readonly IPlacementRecordingStore _recordings;
    private readonly IPlacementPackGate _packGate;
    private readonly PlacementAudioCatalog _audioCatalog;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _clock;
    private readonly ILogger<PlacementProductiveService> _logger;

    public PlacementProductiveService(
        IPlacementSessionStore store,
        PlacementSeedBankProvider banks,
        IPlacementRatingService rating,
        IPlacementRecordingStore recordings,
        IPlacementPackGate packGate,
        PlacementAudioCatalog audioCatalog,
        IServiceScopeFactory scopeFactory,
        TimeProvider clock,
        ILogger<PlacementProductiveService> logger)
    {
        _store = store;
        _banks = banks;
        _ratingService = rating;
        _recordings = recordings;
        _packGate = packGate;
        _audioCatalog = audioCatalog;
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

    private static bool TryParseTime(string? text, out DateTimeOffset value)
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

    /// <summary>The per-task facts record for a task, created on first use.</summary>
    private static PlacementTaskMeta MetaFor(PlacementProductiveState state, string taskId)
    {
        if (!state.TaskMeta.TryGetValue(taskId, out var meta))
        {
            meta = new PlacementTaskMeta();
            state.TaskMeta[taskId] = meta;
        }
        return meta;
    }

    private static int CountWordsIn(string text)
    {
        var count = 0;
        var inWord = false;
        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch))
            {
                inWord = false;
            }
            else if (!inWord)
            {
                inWord = true;
                count++;
            }
        }
        return count;
    }

    private static int ClampCount(int? value, int max) => Math.Min(Math.Max(value ?? 0, 0), max);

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

    /// <summary>The task is held for the automatic retry schedule: a temporary provider error was recorded and the
    /// sweep (not the candidate's status poll) owns its next attempt.</summary>
    private static bool InRetryMode(PlacementProductiveState state, string taskId) =>
        state.TaskMeta.TryGetValue(taskId, out var meta) && !string.IsNullOrEmpty(meta.NextRatingAttemptAt);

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

    /// <summary>The Speaking set an attempt uses on a route: the one chosen when Speaking began, or the pilot
    /// set when the chosen set has no tasks on this route.</summary>
    private static string SpeakingFormInUse(PlacementSeedBank bank, PlacementSessionState session, string route)
    {
        var form = string.IsNullOrEmpty(session.SpkState.Form) ? PlacementForms.Default : session.SpkState.Form;
        var served = bank.SpeakingTasks.Any(t => string.Equals(t.Route, route, StringComparison.Ordinal)
            && string.Equals(t.FormOrDefault, form, StringComparison.Ordinal)
            && session.AllowsPack(t.PackId));
        return served ? form : PlacementForms.Default;
    }

    /// <summary>The Speaking tasks one attempt is served on a route: ONE complete set ("A" is the pilot bank;
    /// "B", ... come from content packs the attempt may use), in bank order.</summary>
    private static List<PlacementSpeakingTask> SpeakingTasksForRoute(
        PlacementSeedBank bank,
        PlacementSessionState session,
        string route)
    {
        var form = SpeakingFormInUse(bank, session, route);
        var tasks = new List<PlacementSpeakingTask>();
        foreach (var task in bank.SpeakingTasks)
        {
            if (!string.Equals(task.Route, route, StringComparison.Ordinal)
                || !string.Equals(task.FormOrDefault, form, StringComparison.Ordinal)
                || !session.AllowsPack(task.PackId))
            {
                continue;
            }
            if (session.Accommodations.OralReadingAlternative && task.TaskType == "oral_reading")
            {
                continue;
            }
            tasks.Add(task);
        }
        return tasks;
    }

    /// <summary>Choose the Speaking set for a new attempt: the set whose tasks this candidate has met least in
    /// their recent earlier attempts (so a retest is asked different questions), the pilot set first. A set is
    /// offered only when every recording it needs exists, because a pack ships none: its heard prompts need a
    /// clip a person listened to and approved. An attempt that predates sets and already has tasks keeps the set
    /// those tasks belong to.</summary>
    internal static string ChooseSpeakingForm(
        PlacementSeedBank bank,
        PlacementSessionState session,
        string route,
        Func<string, bool> hasApprovedClip)
    {
        var spk = session.SpkState;
        if (spk.TaskIds.Count > 0)
        {
            var issued = bank.SpeakingTasks.FirstOrDefault(t => string.Equals(t.TaskId, spk.TaskIds[0], StringComparison.Ordinal));
            return issued?.FormOrDefault ?? PlacementForms.Default;
        }

        var sets = bank.SpeakingTasks
            .Where(t => string.Equals(t.Route, route, StringComparison.Ordinal) && session.AllowsPack(t.PackId))
            .GroupBy(t => t.FormOrDefault, StringComparer.Ordinal)
            .Where(g => string.Equals(g.Key, PlacementForms.Default, StringComparison.Ordinal)
                || g.All(t => SpeakingPromptReady(bank, hasApprovedClip, t)))
            .Select(g => new { Form = g.Key, Seen = g.Count(t => session.PriorSeenTaskIds.Contains(t.TaskId)) })
            .OrderBy(x => x.Seen)
            .ThenBy(x => x.Form, StringComparer.Ordinal)
            .ToList();
        return sets.Count > 0 ? sets[0].Form : PlacementForms.Default;
    }

    /// <summary>True when a Speaking task can be served: it is read or spoken with no recording, or the
    /// recording it needs exists (shipped, or an approved clip).</summary>
    internal static bool SpeakingPromptReady(PlacementSeedBank bank, Func<string, bool> hasApprovedClip, PlacementSpeakingTask task)
    {
        var heard = !string.IsNullOrWhiteSpace(task.AudioScript) || !string.IsNullOrWhiteSpace(task.InterlocutorLine);
        return !heard || PromptAudioFor(bank, task.TaskId) != null || hasApprovedClip(task.TaskId);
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

    /// <summary>The prompt recording this attempt hears for a task: a clip a person listened to and approved,
    /// else the shipped recording; null when the task has none. A task from a content pack ships no recording: it
    /// is heard only through such a clip, and its own length sets the time budget.</summary>
    private PlacementTaskAudio? PromptAudioForAttempt(PlacementSeedBank bank, string taskId, string sessionId)
    {
        var shipped = PromptAudioFor(bank, taskId);
        if (shipped == null)
        {
            if (!_audioCatalog.HasApproved(taskId))
            {
                return null;
            }
            var clip = _audioCatalog.ChooseFor(taskId, sessionId, null);
            return new PlacementTaskAudio
            {
                StoragePath = "/api/media/audio/" + clip.FileName,
                DurationSec = clip.DurationSec ?? 0.0,
            };
        }
        var choice = _audioCatalog.ChooseFor(taskId, sessionId, shipped.DurationSec > 0.0 ? shipped.DurationSec : null);
        return new PlacementTaskAudio
        {
            StoragePath = "/api/media/audio/" + choice.FileName,
            DurationSec = choice.DurationSec ?? shipped.DurationSec,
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
                if (spk.StartedAt == null)
                {
                    spk.StartedAt = Now();
                    changed = true;
                }
                // ONE complete set of the route's eight tasks, chosen once and kept: a reload or another
                // device always gets the same tasks, and a retest is asked the set it has not met.
                if (string.IsNullOrEmpty(spk.Form))
                {
                    spk.Form = ChooseSpeakingForm(bank, s, routeNow, _audioCatalog.HasApproved);
                    changed = true;
                }
                var ids = SpeakingTasksForRoute(bank, s, routeNow).Select(t => t.TaskId).ToList();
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

        var routeTasks = SpeakingTasksForRoute(bank, session, route);
        var position = 0;
        foreach (var task in routeTasks)
        {
            position++;
            // On a resume the candidate is only handed what is still to do.
            if (session.SpkState.SubmittedTasks.Contains(task.TaskId))
            {
                continue;
            }

            var candidate = task.CloneForCandidate();
            candidate.ResponseNumber = position;
            candidate.ResponseTotal = routeTasks.Count;
            // Prompt first: it reads the script, which the clone has already dropped.
            candidate.Prompt = CandidateSpeakingPrompt(task);
            candidate.Audio = PromptAudioForAttempt(bank, task.TaskId, session.SessionId);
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

    /// <summary>Admin tunables (Admin > Settings > All backend tunables, area Placement): the intake floors.</summary>
    private static int MinRecordingBytes => OetLearner.Api.Services.TunableConfig.Tunables.PlacementMinRecordingBytes.Value;
    private static double MinRecordingSeconds => OetLearner.Api.Services.TunableConfig.Tunables.PlacementMinRecordingSeconds.Value;

    /// <summary>The earlier upload of this task that is byte-for-byte the recording now arriving, or null. The
    /// same recording sent again (the first reply was lost on the way back, so the browser retries the take it
    /// still holds) must be the SAME attempt, never a second one: a technical failure cannot cost the candidate
    /// a recording. Compared by size first, then by content, so two different takes are never merged.</summary>
    private async Task<PlacementSpeakingUpload?> FindIdenticalUploadAsync(
        PlacementProductiveState spk,
        string taskId,
        byte[] bytes,
        CancellationToken ct)
    {
        if (!spk.Uploads.TryGetValue(taskId, out var attempts))
        {
            return null;
        }
        foreach (var earlier in attempts)
        {
            if (earlier.SizeBytes != bytes.LongLength)
            {
                continue;
            }
            var stored = await _recordings.ReadAsync(earlier.StoragePath, ct);
            if (stored != null && stored.AsSpan().SequenceEqual(bytes))
            {
                return earlier;
            }
        }
        return null;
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
        // An empty or corrupt capture is not a low-proficiency answer: refuse it before anything is stored or
        // counted, so the candidate records again and still has both recordings.
        if (bytes.Length < MinRecordingBytes)
        {
            throw PlacementEngineException.Invalid(
                "That recording is empty or too short to assess. It was not counted as one of your recordings - please record it again.");
        }

        // The container is detected from the bytes; the name the client sent is never trusted.
        var extension = PlacementAudioProbe.ExtensionForBytes(bytes);
        if (extension == null)
        {
            throw PlacementEngineException.Invalid("unsupported recording format - upload webm, m4a/mp4, or wav");
        }

        // Refuse before storing anything, so a rejected upload leaves no file behind.
        var loaded = await LoadAsync(sessionId, ct);

        // The same recording again (a retry after a lost reply): answer with the attempt it already is.
        var repeated = await FindIdenticalUploadAsync(loaded.Session.SpkState, taskId, bytes, ct);
        if (repeated != null)
        {
            return new PlacementUploadResult
            {
                Status = "uploaded",
                StoragePath = repeated.StoragePath,
                Metrics = new PlacementAudioMetrics
                {
                    DurationSec = repeated.DurationSec,
                    ClippingRatio = repeated.ClippingRatio,
                    SpeechRatio = repeated.SpeechRatio,
                    Container = repeated.Container,
                    MetricsProvenance = repeated.MetricsProvenance,
                    SizeBytes = repeated.SizeBytes,
                },
                Attempt = repeated.Attempt,
                MaxAttempts = PlacementLimits.SpeakingMaxAttempts,
                AttemptsLeft = Math.Max(0, PlacementLimits.SpeakingMaxAttempts - repeated.Attempt),
            };
        }

        CheckUploadAllowed(loaded.Session.SpkState, taskId);

        var metrics = PlacementAudioProbe.Probe(bytes);
        // Only a length the server really measured can refuse a recording; an unmeasured length never does.
        if (metrics.DurationSec is { } measuredSeconds && measuredSeconds < MinRecordingSeconds)
        {
            throw PlacementEngineException.Invalid(
                "That recording was too short to assess. It was not counted as one of your recordings - please record it again and speak for a little longer.");
        }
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
        int uploadFailures,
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
        var alreadyAccepted = false;
        await MutateIfAsync(
            sessionId,
            s =>
            {
                alreadyAccepted = false;
                var spk = s.SpkState;
                if (spk.SubmittedTasks.Contains(taskId))
                {
                    // The same recording submitted again (a double tap, or the first reply was lost on the way
                    // back) is already accepted: it is not an error and never a second assessment. A DIFFERENT
                    // recording for a submitted task is still refused.
                    if (spk.AudioPaths.TryGetValue(taskId, out var acceptedPath)
                        && string.Equals(acceptedPath, fileName, StringComparison.Ordinal))
                    {
                        alreadyAccepted = true;
                        return false;
                    }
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
                var meta = MetaFor(spk, taskId);
                meta.SubmittedAt = Now();
                meta.UploadFailures = ClampCount(uploadFailures, 100);
                if (spk.SubmittedTasks.Count >= Math.Min(spk.TaskIds.Count, SpeakingCompleteCap))
                {
                    spk.Status = "complete";
                    spk.CompletedAt ??= Now();
                }
                return true;
            },
            ct);

        // A repeated submit of the same recording starts nothing: the first submit owns the one assessment
        // (and a held retry keeps its own schedule), so a double tap can never be billed twice.
        if (!alreadyAccepted)
        {
            StartBackgroundRating(sessionId, taskId, PlacementModules.Speaking);
        }

        return new PlacementSubmissionResult
        {
            Accepted = true,
            TaskId = taskId,
            Status = "assessing",
            Usable = null,
            RatingId = null,
        };
    }

    /// <summary>A Speaking response whose recording is not on the server (both attempts are used, yet no
    /// stored file can be submitted). The candidate must never be stuck on it: the response is closed as
    /// an honest unusable response queued for a person - never a guessed score - and the assessment goes
    /// on. A stored recording is never discarded this way; it must be submitted. Attempts that failed in
    /// the browser never reach the server, so it cannot count them: the screen offers this only once
    /// both are used, and misuse costs only the caller's own response (queued, at most once per task).</summary>
    public async Task<PlacementSubmissionResult> ReportSpeakingRecordingUnavailableAsync(
        string sessionId,
        string taskId,
        CancellationToken ct)
    {
        var session = await MutateIfAsync(
            sessionId,
            s =>
            {
                var spk = s.SpkState;
                if (!spk.TaskIds.Contains(taskId))
                {
                    throw PlacementEngineException.Invalid("This task is not part of your Speaking assessment.");
                }
                if (spk.SubmittedTasks.Contains(taskId))
                {
                    throw PlacementEngineException.Conflict("task already submitted");
                }
                if (spk.Uploads.TryGetValue(taskId, out var stored) && stored.Count > 0)
                {
                    throw PlacementEngineException.Invalid("A saved recording exists for this response - submit it instead.");
                }

                s.StateVersion += 1;
                spk.SubmittedTasks.Add(taskId);
                var meta = MetaFor(spk, taskId);
                meta.SubmittedAt = Now();
                if (spk.SubmittedTasks.Count >= Math.Min(spk.TaskIds.Count, SpeakingCompleteCap))
                {
                    spk.Status = "complete";
                    spk.CompletedAt ??= Now();
                }
                return true;
            },
            ct);

        var route = session.SpkState.Route ?? session.ProductiveRoute ?? PlacementRoutes.B1B2;
        var rating = BuildPendingReview(sessionId, taskId, PlacementModules.Speaking, route);
        rating.UnusableReason = "recording_unavailable";
        rating.Rationale = "The recording for this response could not be found, so it is queued for human review.";
        rating.Flags = new List<string> { "recording_unavailable" };
        NormalizeRating(rating, sessionId, taskId, PlacementModules.Speaking, route);

        var added = await AppendRatingAsync(sessionId, taskId, PlacementModules.Speaking, rating, ct);
        if (added)
        {
            _logger.LogWarning(
                "Placement speaking recording unavailable: session {SessionId} task {TaskId}; queued for human review",
                sessionId, taskId);
            await PushRatingFlagAsync(sessionId, taskId, PlacementModules.Speaking, rating, ct);
        }

        return new PlacementSubmissionResult
        {
            Accepted = true,
            TaskId = taskId,
            Status = "unusable_queued_for_review",
            Usable = false,
            RatingId = rating.RatingId,
        };
    }

    // ── Writing ──────────────────────────────────────────────────────────────

    /// <summary>The scored Writing tasks one attempt is served: ONE complete set of the route's tasks
    /// ("A" is the pilot bank; "B", ... come from content packs the attempt may use). Bank order, so
    /// the task types keep the order functional, mediation, extended.</summary>
    private static List<PlacementWritingTask> WritingTasksForAttempt(PlacementSeedBank bank, PlacementSessionState session, string route)
    {
        var form = string.IsNullOrEmpty(session.WrtState.Form) ? PlacementForms.Default : session.WrtState.Form;
        return bank.WritingTasks
            .Where(t => t.ScoredInWritingLevel
                && string.Equals(t.Route, route, StringComparison.Ordinal)
                && string.Equals(t.FormOrDefault, form, StringComparison.Ordinal)
                && session.AllowsPack(t.PackId))
            .ToList();
    }

    /// <summary>Choose the Writing set for a new attempt: the set whose tasks this candidate has met least
    /// in their recent earlier attempts (so a retest sees different tasks), the pilot set first. An
    /// attempt that predates sets and already has tasks keeps the set those tasks belong to.</summary>
    internal static string ChooseWritingForm(PlacementSeedBank bank, PlacementSessionState session, string route)
    {
        var wrt = session.WrtState;
        if (wrt.TaskIds.Count > 0)
        {
            var issued = bank.WritingTasks.FirstOrDefault(t => string.Equals(t.TaskId, wrt.TaskIds[0], StringComparison.Ordinal));
            return issued?.FormOrDefault ?? PlacementForms.Default;
        }

        var sets = bank.WritingTasks
            .Where(t => t.ScoredInWritingLevel
                && string.Equals(t.Route, route, StringComparison.Ordinal)
                && session.AllowsPack(t.PackId))
            .GroupBy(t => t.FormOrDefault, StringComparer.Ordinal)
            .Select(g => new { Form = g.Key, Seen = g.Count(t => session.PriorSeenTaskIds.Contains(t.TaskId)) })
            .OrderBy(x => x.Seen)
            .ThenBy(x => x.Form, StringComparer.Ordinal)
            .ToList();
        return sets.Count > 0 ? sets[0].Form : PlacementForms.Default;
    }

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
                if (wrt.StartedAt == null)
                {
                    wrt.StartedAt = Now();
                    changed = true;
                }
                // ONE complete set of the route's tasks, chosen once and kept: a reload or another device
                // always gets the same tasks, and a retest is served the set it has not met.
                if (string.IsNullOrEmpty(wrt.Form))
                {
                    wrt.Form = ChooseWritingForm(bank, s, routeNow);
                    changed = true;
                }
                var ids = WritingTasksForAttempt(bank, s, routeNow).Select(t => t.TaskId).ToList();
                if (!wrt.TaskIds.SequenceEqual(ids))
                {
                    wrt.TaskIds = ids;
                    changed = true;
                }
                return changed;
            },
            ct);

        var route = session.ProductiveRoute ?? PlacementRoutes.B1B2;
        var result = new List<PlacementWritingTask>();
        var serverNow = Now();

        // Only the scored tasks are delivered: the unscored integrated diagnostic has
        // no produced audio yet and its prompt would spell out the transcription
        // target. The evidence rules score the same set.
        foreach (var task in WritingTasksForAttempt(bank, session, route))
        {
            if (session.WrtState.SubmittedTasks.Contains(task.TaskId))
            {
                continue;
            }

            var candidate = task.CloneForCandidate();
            candidate.TimeLimitSeconds = WritingLimitSeconds(task, route, session.Accommodations);
            candidate.ServerNow = serverNow;
            if (session.WrtState.TaskMeta.TryGetValue(task.TaskId, out var meta) && meta.StartedAt != null)
            {
                candidate.StartedAt = meta.StartedAt;
                candidate.DeadlineAt = meta.DeadlineAt;
            }
            // The text the server last autosaved, so another device or a cleared browser resumes it.
            if (session.WrtState.Drafts.TryGetValue(task.TaskId, out var savedDraft) && savedDraft.Length > 0)
            {
                candidate.Draft = savedDraft;
            }
            result.Add(candidate);
        }

        return result;
    }

    /// <summary>The time allowance of a Writing task in seconds: the route's limit for the task type
    /// (or the task's own), times any admin-approved extra time. Server-owned.</summary>
    private static int WritingLimitSeconds(PlacementWritingTask task, string route, PlacementAccommodations accommodations)
    {
        var multiplier = PlacementUnitTiming.ExtraTimeMultiplier(accommodations.EffectiveExtraTimePercent());
        var limit = PlacementUnitTiming.WritingSeconds(task.TaskType, route) ?? task.TimeLimitSeconds;
        return (int)Math.Round(limit * multiplier, MidpointRounding.AwayFromZero);
    }

    /// <summary>Start the server clock on a Writing task, once. The first call stamps the start and
    /// the deadline; a later call (a refresh, another device) returns the same stamp, so clearing the
    /// browser's storage can never hand the candidate a fresh clock. A task that was already
    /// submitted cannot be started.</summary>
    public async Task<PlacementWritingStart> StartWritingTaskAsync(string sessionId, string taskId, CancellationToken ct)
    {
        var bank = _banks.Bank;
        var limitSeconds = 0;
        PlacementTaskMeta? stamped = null;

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
                var task = bank.WritingTasks.FirstOrDefault(t => string.Equals(t.TaskId, taskId, StringComparison.Ordinal))
                    ?? throw PlacementEngineException.NotFound("Writing task not found");
                var route = wrt.Route ?? s.ProductiveRoute ?? PlacementRoutes.B1B2;
                limitSeconds = WritingLimitSeconds(task, route, s.Accommodations);

                var meta = MetaFor(wrt, taskId);
                stamped = meta;
                if (meta.StartedAt != null)
                {
                    return false;
                }
                var now = _clock.GetUtcNow();
                meta.StartedAt = now.ToString("o");
                meta.DeadlineAt = now.AddSeconds(limitSeconds).ToString("o");
                return true;
            },
            ct);

        var current = stamped ?? new PlacementTaskMeta();
        return new PlacementWritingStart
        {
            TaskId = taskId,
            StartedAt = current.StartedAt ?? Now(),
            DeadlineAt = current.DeadlineAt ?? Now(),
            ServerNow = Now(),
            TimeLimitSeconds = limitSeconds,
        };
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
        bool autoSubmitted,
        int autosaveErrors,
        CancellationToken ct)
    {
        var body = text ?? string.Empty;
        if (body.Length > MaxDraftChars)
        {
            throw PlacementEngineException.Invalid("The response is too long (the limit is 20000 characters).");
        }
        var words = CountWordsIn(body);

        // Persist the submission BEFORE rating (immutable from here). A submission that arrives after
        // the server deadline is still accepted - the candidate is never trapped or their text
        // discarded - but its lateness is recorded for the reviewer.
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

                var now = _clock.GetUtcNow();
                var meta = MetaFor(wrt, taskId);
                meta.SubmittedAt = now.ToString("o");
                meta.AutoSubmitted = autoSubmitted;
                meta.AutosaveErrors = ClampCount(autosaveErrors, 1000);
                meta.WordCount = words;
                meta.LateMs = 0;
                if (TryParseTime(meta.DeadlineAt, out var deadline))
                {
                    var late = (long)(now - deadline).TotalMilliseconds;
                    meta.LateMs = late > PlacementLimits.GraceWindowMs ? late : 0;
                }

                if (wrt.SubmittedTasks.Count >= Math.Min(wrt.TaskIds.Count, WritingCompleteCap))
                {
                    wrt.Status = "complete";
                    wrt.CompletedAt ??= now.ToString("o");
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
            // An unexpected failure (a store or storage hiccup, not the candidate's work) is held for the
            // automatic retry like a provider error, instead of sending the response to a person at once.
            _logger.LogError(ex, "Placement rating failed unexpectedly for session {SessionId} task {TaskId}; holding it for the automatic retry", sessionId, taskId);
            rating = BuildPendingReview(sessionId, taskId, module, route);
            rating.UnusableReason = "rating_internal_error";
            rating.RetryableFailure = true;
        }

        NormalizeRating(rating, sessionId, taskId, module, route);
        if (rating.RetryableFailure && await HoldForRetryAsync(sessionId, taskId, module, rating, ct))
        {
            return;
        }

        bool added;
        try
        {
            added = await AppendRatingAsync(sessionId, taskId, module, rating, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The submission is already stored, so nothing is lost: the sweep (and the next status
            // poll) restarts the rating. Logged loudly because a persistent store failure is an outage.
            _logger.LogError(ex, "Could not store the placement rating for session {SessionId} task {TaskId}; the sweep will retry", sessionId, taskId);
            return;
        }
        if (added)
        {
            await PushRatingFlagAsync(sessionId, taskId, module, rating, ct);
            await FinalizeIfAssessedAsync(sessionId, ct);
        }
    }

    /// <summary>When the last submitted task has its rating, store the candidate's finished result in the history
    /// (the dashboard and history read it) and send the result-ready notification, so a candidate who left the page
    /// finds the result without opening it first (owner order 2026-10-21). Idempotent: a finished result is stored
    /// as it is, and the notification is deduplicated per session. Never throws: the rating is already saved.</summary>
    private async Task FinalizeIfAssessedAsync(string sessionId, CancellationToken ct)
    {
        try
        {
            var loaded = await _store.GetAsync(sessionId, ct);
            if (loaded is null)
            {
                return;
            }
            var session = loaded.Session;
            var complete = PlacementScope.IsDone(session);
            if (!complete || PendingTaskIds(session.SpkState).Count > 0 || PendingTaskIds(session.WrtState).Count > 0)
            {
                return;
            }

            var report = await ComputeFullResultAsync(sessionId, ct);
            if (report.Processing)
            {
                return;
            }

            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<OetLearner.Api.Data.LearnerDbContext>();
            using var document = System.Text.Json.JsonSerializer.SerializeToDocument(report, PlacementJson.Options);
            await PlacementResultStore.UpsertAsync(db, session.CandidateUid, sessionId, document.RootElement, ct);

            var notifications = scope.ServiceProvider.GetRequiredService<NotificationService>();
            await notifications.CreateForLearnerAsync(
                OetLearner.Api.Domain.NotificationEventKey.LearnerPlacementResultReady,
                session.CandidateUid,
                "placement_result",
                sessionId,
                "result",
                new Dictionary<string, object?> { ["actionPath"] = "/placement-test/history" },
                ct);
            _logger.LogInformation("Placement result stored and the candidate notified for session {SessionId}.", sessionId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Could not store the finished placement result or notify the candidate for session {SessionId}; it appears when they next open it.", sessionId);
        }
    }

    /// <summary>A temporary provider error ended the attempt: keep the task waiting and schedule the next automatic
    /// attempt 15 minutes out (recording how many attempts failed and why, which the operations card shows). Returns
    /// true when the task is being held. Returns false when it cannot be held any longer - it has been retried for a
    /// whole <see cref="RatingRetryWindow"/> - in which case <paramref name="rating"/> is turned into the honest
    /// queued-for-review row and the caller stores it.</summary>
    private async Task<bool> HoldForRetryAsync(
        string sessionId,
        string taskId,
        string module,
        PlacementProductiveRating rating,
        CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        var reason = string.IsNullOrWhiteSpace(rating.UnusableReason) ? "rating_provider_unavailable" : rating.UnusableReason!;
        if (reason.Length > 64) reason = reason[..64];
        var detail = rating.FailureDetail ?? string.Empty;
        if (detail.Length > 220) detail = detail[..220];
        var held = false;
        var attempts = 0;
        var next = now.Add(RatingRetryInterval);

        try
        {
            await MutateIfAsync(
                sessionId,
                s =>
                {
                    held = false;
                    attempts = 0;
                    var state = StateFor(s, module);
                    if (!state.SubmittedTasks.Contains(taskId) || HasLiveRating(state, taskId))
                    {
                        return false;
                    }

                    var meta = MetaFor(state, taskId);
                    meta.RatingAttempts += 1;
                    attempts = meta.RatingAttempts;
                    meta.LastRatingError = reason;
                    meta.LastRatingErrorAt = now.ToString("o");
                    meta.RatingAttemptLog ??= new List<PlacementRatingAttemptLogEntry>();
                    meta.RatingAttemptLog.Add(new PlacementRatingAttemptLogEntry { At = now.ToString("o"), Reason = reason, Detail = string.IsNullOrEmpty(detail) ? null : detail });
                    if (meta.RatingAttemptLog.Count > 100)
                    {
                        meta.RatingAttemptLog.RemoveRange(0, meta.RatingAttemptLog.Count - 100);
                    }
                    s.StateVersion += 1;
                    if (TryParseTime(meta.SubmittedAt, out var submittedAt) && now - submittedAt >= RatingRetryWindow)
                    {
                        meta.NextRatingAttemptAt = null;
                        return true;
                    }

                    meta.NextRatingAttemptAt = next.ToString("o");
                    held = true;
                    return true;
                },
                ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Nothing could be stored: the task simply stays pending, so the sweep restarts it. Never a person.
            _logger.LogError(ex, "Could not schedule the automatic rating retry for session {SessionId} task {TaskId}; the sweep will restart it", sessionId, taskId);
            return true;
        }

        if (held)
        {
            _logger.LogWarning(
                "Placement rating for session {SessionId} task {TaskId} hit a temporary provider error ({Reason}); automatic attempt {Attempts} failed, next attempt at {Next:O}.",
                sessionId, taskId, reason, attempts, next);
            return true;
        }

        if (attempts == 0)
        {
            // Rated or withdrawn meanwhile: nothing to hold and nothing to store.
            return true;
        }

        _logger.LogWarning(
            "Placement rating for session {SessionId} task {TaskId} still failing after {Attempts} automatic attempts over {Window}; queued for human review (last reason {Reason}).",
            sessionId, taskId, attempts, RatingRetryWindow, reason);
        rating.RetryableFailure = false;
        rating.UnusableReason = "rating_retries_exhausted";
        rating.Rationale = "The automated assessment could not be completed after repeated automatic retries, so this response is queued for human review.";
        return false;
    }

    private static bool IsRatingInFlight(string sessionId, string taskId, DateTimeOffset now) =>
        InFlight.TryGetValue(sessionId + ":" + taskId, out var startedAt) && now - startedAt <= InFlightStaleAfter;

    /// <summary>One pass of the rating sweep (run by <see cref="PlacementRatingSweepWorker"/>): restart
    /// the automated rating of a submitted task that has none (a lost background task, a restarted
    /// process) even when the candidate never comes back, and queue for a person any task that has
    /// waited past <see cref="MaxAssessingAge"/>, so nothing is "being assessed" forever.</summary>
    public async Task<PlacementSweepResult> SweepPendingRatingsAsync(CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        var sessions = await _store.ListUpdatedSinceAsync(now.AddDays(-3), ct);
        var pending = 0;
        var restarted = 0;
        var queued = 0;

        foreach (var session in sessions)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var module in new[] { PlacementModules.Speaking, PlacementModules.Writing })
            {
                var state = StateFor(session, module);
                foreach (var taskId in PendingTaskIds(state))
                {
                    pending++;
                    state.TaskMeta.TryGetValue(taskId, out var meta);
                    var known = TryParseTime(meta?.SubmittedAt, out var submittedAt);
                    var age = known ? now - submittedAt : TimeSpan.Zero;
                    var inFlight = IsRatingInFlight(session.SessionId, taskId, now);

                    // A task held for the automatic retry schedule (a temporary provider error): the sweep owns
                    // it. It is NOT queued for a person at 30 minutes of age; it is retried when its time comes, and
                    // only after the whole retry window has passed (a safety net for a lost attempt).
                    if (InRetryMode(state, taskId))
                    {
                        if (inFlight)
                        {
                            continue;
                        }
                        if (known && age > RatingRetryWindow + InFlightStaleAfter)
                        {
                            try
                            {
                                if (await QueueTimedOutRatingAsync(session, taskId, module, ct))
                                {
                                    queued++;
                                }
                            }
                            catch (Exception ex) when (ex is not OperationCanceledException)
                            {
                                _logger.LogWarning(ex, "Placement sweep could not queue session {SessionId} task {TaskId} for review", session.SessionId, taskId);
                            }
                            continue;
                        }
                        if (TryParseTime(meta?.NextRatingAttemptAt, out var retryAt) && retryAt <= now
                            && await ClaimRetryAsync(session.SessionId, taskId, module, now, ct))
                        {
                            _logger.LogInformation(
                                "Placement sweep: automatic rating attempt {Attempt} for session {SessionId} task {TaskId} (last reason {Reason}).",
                                (meta?.RatingAttempts ?? 0) + 1, session.SessionId, taskId, meta?.LastRatingError);
                            StartBackgroundRating(session.SessionId, taskId, module);
                            restarted++;
                        }
                        continue;
                    }

                    if (known && age > MaxAssessingAge && !inFlight)
                    {
                        try
                        {
                            if (await QueueTimedOutRatingAsync(session, taskId, module, ct))
                            {
                                queued++;
                            }
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            _logger.LogWarning(ex, "Placement sweep could not queue session {SessionId} task {TaskId} for review", session.SessionId, taskId);
                        }
                        continue;
                    }

                    if (!inFlight && (!known || age > SweepRestartAfter))
                    {
                        StartBackgroundRating(session.SessionId, taskId, module);
                        restarted++;
                    }
                }
            }
        }

        return new PlacementSweepResult(sessions.Count, pending, restarted, queued);
    }

    /// <summary>Claims one scheduled automatic attempt: pushes the task's next-attempt time out past a whole attempt
    /// (the stale window) so a second API process, or the next sweep, does not start the same attempt. If the attempt
    /// then fails the usual way, HoldForRetryAsync sets the next time to 15 minutes after that failure; if the attempt
    /// dies silently, the sweep tries again when this claim runs out. Returns true when this call won the claim.</summary>
    private async Task<bool> ClaimRetryAsync(string sessionId, string taskId, string module, DateTimeOffset now, CancellationToken ct)
    {
        var claimed = false;
        try
        {
            await MutateIfAsync(
                sessionId,
                s =>
                {
                    claimed = false;
                    var state = StateFor(s, module);
                    if (HasLiveRating(state, taskId) || !state.TaskMeta.TryGetValue(taskId, out var meta))
                    {
                        return false;
                    }
                    if (!TryParseTime(meta.NextRatingAttemptAt, out var due) || due > now)
                    {
                        return false;
                    }

                    meta.NextRatingAttemptAt = now.Add(InFlightStaleAfter).ToString("o");
                    s.StateVersion += 1;
                    claimed = true;
                    return true;
                },
                ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Placement sweep could not claim the automatic retry of session {SessionId} task {TaskId}", sessionId, taskId);
            return false;
        }
        return claimed;
    }

    /// <summary>Give up on a rating that never arrived: an honest, unusable, queued-for-review row (never
    /// a guessed score). Idempotent - a rating that landed meanwhile wins.</summary>
    private async Task<bool> QueueTimedOutRatingAsync(PlacementSessionState session, string taskId, string module, CancellationToken ct)
    {
        var route = StateFor(session, module).Route ?? session.ProductiveRoute ?? PlacementRoutes.B1B2;
        var rating = BuildPendingReview(session.SessionId, taskId, module, route);
        rating.UnusableReason = "rating_timed_out";
        rating.Rationale = "The automated assessment did not finish in time; this response is queued for human review.";
        NormalizeRating(rating, session.SessionId, taskId, module, route);

        var added = await AppendRatingAsync(session.SessionId, taskId, module, rating, ct);
        if (added)
        {
            _logger.LogWarning("Placement rating timed out for session {SessionId} task {TaskId}; queued for human review", session.SessionId, taskId);
            await PushRatingFlagAsync(session.SessionId, taskId, module, rating, ct);
            await FinalizeIfAssessedAsync(session.SessionId, ct);
        }
        return added;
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
            PriorFailedAttempts = spk.TaskMeta.TryGetValue(taskId, out var attemptMeta) ? attemptMeta.RatingAttempts : 0,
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
            RubricVersion = PlacementMethod.Version,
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
                // The retry schedule ends with the rating; the attempt count and last error stay as history.
                if (state.TaskMeta.TryGetValue(taskId, out var retryMeta))
                {
                    retryMeta.NextRatingAttemptAt = null;
                }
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

        // A task held for the automatic retry schedule is left to the sweep: starting it here on every status
        // poll would hammer a provider that just failed and break the 15-minute rhythm.
        foreach (var pendingSpeaking in PendingTaskIds(session.SpkState))
        {
            if (InRetryMode(session.SpkState, pendingSpeaking)) continue;
            StartBackgroundRating(sessionId, pendingSpeaking, PlacementModules.Speaking);
        }
        foreach (var pendingWriting in PendingTaskIds(session.WrtState))
        {
            if (InRetryMode(session.WrtState, pendingWriting)) continue;
            StartBackgroundRating(sessionId, pendingWriting, PlacementModules.Writing);
        }
        return session;
    }
}

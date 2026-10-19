using System.Globalization;

namespace OetLearner.Api.Services.Placement.Engine;

// Staff review console, rescore, human score, retention and the bank inventory
// (port of the review handlers of api.rs, rescore_session / human_score_session /
// run_retention_sweep of services.rs and inventory_json). The endpoint layer has
// already authorised the caller as staff; nothing here checks a role.
//
// JSON note: every object returned from this file uses snake_case member names and
// dictionaries for anything whose keys are data (module codes, bands), so the
// shape is identical whichever naming policy the HTTP serializer applies.

public sealed partial class PlacementProductiveService
{
    private const int ThinBandItems = 9;
    private const int ThinSubskillItems = 2;
    private const double OverRepresentedShare = 0.45;

    private static readonly string[] ReadingSubskillKeys = { "detail", "gist", "inference", "cohesion", "synthesis", "stance" };
    private static readonly string[] ListeningSubskillKeys = { "detail", "gist", "inference", "attitude", "discourse" };

    // ── Review queue and console ─────────────────────────────────────────────

    public async Task<IReadOnlyList<PlacementReviewFlag>> GetReviewQueueAsync(CancellationToken ct)
    {
        return await _store.ListReviewFlagsAsync(ct);
    }

    /// <summary>One rating per task the session has rated (Speaking, then Writing),
    /// in the order each task was first rated: the task's newest live rating, else
    /// its newest. A rescore or human score supersedes the older rating but the task
    /// keeps its place, so the console's task picker does not reshuffle.</summary>
    private static List<PlacementProductiveRating> ReviewTaskRatings(PlacementSessionState session)
    {
        var all = new List<PlacementProductiveRating>();
        all.AddRange(session.SpkState.Ratings);
        all.AddRange(session.WrtState.Ratings);

        var order = new List<string>();
        foreach (var rated in all)
        {
            if (!order.Contains(rated.TaskId))
            {
                order.Add(rated.TaskId);
            }
        }

        var result = new List<PlacementProductiveRating>();
        foreach (var taskId in order)
        {
            PlacementProductiveRating? newestLive = null;
            PlacementProductiveRating? newestAny = null;
            foreach (var candidate in all)
            {
                if (!string.Equals(candidate.TaskId, taskId, StringComparison.Ordinal))
                {
                    continue;
                }
                newestAny = candidate;
                if (candidate.SupersededBy == null)
                {
                    newestLive = candidate;
                }
            }
            var pick = newestLive ?? newestAny;
            if (pick != null)
            {
                result.Add(pick);
            }
        }
        return result;
    }

    /// <summary>Where a task stands for the console's task picker: pending_review
    /// (queued, no automated score), unusable (the usability gate refused the
    /// capture), human_scored, else rated.</summary>
    private static string ReviewTaskStatus(PlacementProductiveRating rating)
    {
        if (rating.Rater == "pending_review")
        {
            return "pending_review";
        }
        if (rating.Rater == "human")
        {
            return "human_scored";
        }
        if (!rating.Usable)
        {
            return "unusable";
        }
        return "rated";
    }

    /// <summary>The rating a reviewer opens: the named task's, or - with no task
    /// named - the first task that needs a human, else the first task.</summary>
    private static PlacementProductiveRating? ReviewRating(PlacementSessionState session, string? taskId)
    {
        var tasks = ReviewTaskRatings(session);
        if (!string.IsNullOrWhiteSpace(taskId))
        {
            return tasks.FirstOrDefault(r => string.Equals(r.TaskId, taskId, StringComparison.Ordinal));
        }

        var needsHuman = tasks.FirstOrDefault(r => ReviewTaskStatus(r) is "pending_review" or "unusable");
        return needsHuman ?? tasks.FirstOrDefault();
    }

    private static string ReviewTaskType(PlacementSeedBank bank, PlacementProductiveRating rating)
    {
        if (rating.Module == PlacementModules.Speaking)
        {
            var speaking = bank.SpeakingTasks.FirstOrDefault(t => string.Equals(t.TaskId, rating.TaskId, StringComparison.Ordinal));
            return speaking != null ? speaking.TaskType : "unknown";
        }
        var writing = bank.WritingTasks.FirstOrDefault(t => string.Equals(t.TaskId, rating.TaskId, StringComparison.Ordinal));
        return writing != null ? writing.TaskType : "unknown";
    }

    private static string? ReviewTaskPrompt(PlacementSeedBank bank, PlacementProductiveRating rating)
    {
        if (rating.Module == PlacementModules.Speaking)
        {
            var speaking = bank.SpeakingTasks.FirstOrDefault(t => string.Equals(t.TaskId, rating.TaskId, StringComparison.Ordinal));
            return speaking?.Prompt;
        }
        var writing = bank.WritingTasks.FirstOrDefault(t => string.Equals(t.TaskId, rating.TaskId, StringComparison.Ordinal));
        return writing?.Prompt;
    }

    /// <summary>The review console's view of one task: everything comes from the real
    /// session record and the real bank, so a reviewer sees exactly what the
    /// candidate saw or heard, or an explicit null. Null when the session or the
    /// rating does not exist.</summary>
    public async Task<object?> GetReviewSessionAsync(string sessionId, string? taskId, CancellationToken ct)
    {
        var loaded = await _store.GetAsync(sessionId, ct);
        if (loaded == null)
        {
            return null;
        }

        var session = loaded.Session;
        var rating = ReviewRating(session, taskId);
        if (rating == null)
        {
            return null;
        }

        var bank = _banks.Bank;
        var hasRecording = rating.Module == PlacementModules.Speaking
            && session.SpkState.AudioPaths.ContainsKey(rating.TaskId);
        string? audioUrl = null;
        if (hasRecording)
        {
            audioUrl = "/v1/admin/placement/review/" + Uri.EscapeDataString(sessionId)
                + "/audio/" + Uri.EscapeDataString(rating.TaskId);
        }

        string? draft = null;
        if (session.WrtState.Drafts.TryGetValue(rating.TaskId, out var storedDraft))
        {
            draft = storedDraft;
        }

        var attemptsUsed = session.SpkState.Attempts.TryGetValue(rating.TaskId, out var usedCount) ? usedCount : 0;
        var attemptCount = session.SpkState.Uploads.TryGetValue(rating.TaskId, out var uploadList) ? uploadList.Count : 0;

        var tasks = ReviewTaskRatings(session)
            .Select(r => new
            {
                task_id = r.TaskId,
                module = r.Module,
                task_type = ReviewTaskType(bank, r),
                status = ReviewTaskStatus(r),
                has_recording = r.Module == PlacementModules.Speaking && session.SpkState.AudioPaths.ContainsKey(r.TaskId),
            })
            .ToList();

        var enemyConflicts = session.Flags
            .Where(f => f.StartsWith("enemy_conflict:", StringComparison.Ordinal))
            .ToList();

        return new
        {
            session_id = sessionId,
            task_id = rating.TaskId,
            module = rating.Module,
            task_type = ReviewTaskType(bank, rating),
            rating_id = rating.RatingId,
            rater = rating.Rater,
            task_prompt = ReviewTaskPrompt(bank, rating),
            candidate_audio_url = audioUrl,
            candidate_draft = draft,
            transcript = rating.Transcript,
            keystroke_wpm = (int?)null,
            paste_bursts = 0,
            at_lower = rating.AtLower,
            at_upper = rating.AtUpper,
            ai_rationale = rating.Rationale,
            flags = session.Flags,
            enemy_conflicts = enemyConflicts,
            // The exact trait keys of this task's module: the only valid keys of a human score.
            traits = PlacementTraits.ForModule(rating.Module),
            // Recording attempts the candidate made for this task (Speaking only).
            attempts_used = attemptsUsed,
            attempt_count = attemptCount,
            max_attempts = PlacementLimits.SpeakingMaxAttempts,
            // Every rated task of the session, for the console's task picker.
            tasks,
        };
    }

    private static bool IsBareFileName(string fileName) =>
        fileName.Length > 0
        && fileName.IndexOfAny(new[] { '/', '\\', ':' }) < 0
        && !fileName.Contains("..", StringComparison.Ordinal);

    private static string RecordingContentType(string fileName)
    {
        var extension = Path.GetExtension(fileName).TrimStart('.').ToLowerInvariant();
        switch (extension)
        {
            case "webm": return "audio/webm";
            case "m4a":
            case "mp4": return "audio/mp4";
            case "wav": return "audio/wav";
            default: return "application/octet-stream";
        }
    }

    /// <summary>The recording that was submitted for a task, for reviewer playback.
    /// Null when the session, the task's recording or the stored file is missing -
    /// never a stand-in.</summary>
    public async Task<(string ContentType, byte[] Bytes)?> GetReviewRecordingAsync(
        string sessionId,
        string taskId,
        CancellationToken ct)
    {
        var loaded = await _store.GetAsync(sessionId, ct);
        if (loaded == null)
        {
            return null;
        }
        if (!loaded.Session.SpkState.AudioPaths.TryGetValue(taskId, out var fileName) || string.IsNullOrEmpty(fileName))
        {
            return null;
        }
        // Path-traversal guard: the stored value must be a bare file name.
        if (!IsBareFileName(fileName))
        {
            return null;
        }

        var bytes = await _recordings.ReadAsync(fileName, ct);
        if (bytes == null)
        {
            return null;
        }
        return (RecordingContentType(fileName), bytes);
    }

    // ── Rescore ──────────────────────────────────────────────────────────────

    private static string? DefaultRescoreTask(PlacementSessionState session)
    {
        if (session.SpkState.Ratings.Count > 0)
        {
            return session.SpkState.Ratings[session.SpkState.Ratings.Count - 1].TaskId;
        }
        if (session.WrtState.Ratings.Count > 0)
        {
            return session.WrtState.Ratings[session.WrtState.Ratings.Count - 1].TaskId;
        }
        return null;
    }

    private static string? ModuleOfTask(PlacementSessionState session, string taskId)
    {
        if (session.SpkState.SubmittedTasks.Contains(taskId)
            || session.SpkState.Ratings.Any(r => string.Equals(r.TaskId, taskId, StringComparison.Ordinal)))
        {
            return PlacementModules.Speaking;
        }
        if (session.WrtState.SubmittedTasks.Contains(taskId)
            || session.WrtState.Ratings.Any(r => string.Equals(r.TaskId, taskId, StringComparison.Ordinal)))
        {
            return PlacementModules.Writing;
        }
        return null;
    }

    private static PlacementProductiveRating? FindLiveRating(PlacementSessionState session, string taskId)
    {
        foreach (var r in session.SpkState.Ratings)
        {
            if (r.SupersededBy == null && string.Equals(r.TaskId, taskId, StringComparison.Ordinal))
            {
                return r;
            }
        }
        foreach (var r in session.WrtState.Ratings)
        {
            if (r.SupersededBy == null && string.Equals(r.TaskId, taskId, StringComparison.Ordinal))
            {
                return r;
            }
        }
        return null;
    }

    /// <summary>Re-rate a submitted task from its stored recording or text through
    /// the rating service: the live rating is superseded (and kept), the new rating
    /// becomes live and the full result is recomputed. A rescore that cannot produce
    /// a usable rating keeps the existing one, and a human score is never replaced
    /// by an automated rating.</summary>
    public async Task<object> RescoreAsync(
        string sessionId,
        string? taskId,
        string? rubricVersion,
        string? reason,
        CancellationToken ct)
    {
        var rescoreReason = string.IsNullOrWhiteSpace(reason) ? "Reviewer requested rescore" : reason.Trim();

        var loaded = await LoadAsync(sessionId, ct);
        var session = loaded.Session;

        var requested = string.IsNullOrWhiteSpace(taskId) ? DefaultRescoreTask(session) : taskId.Trim();
        string target = requested ?? throw PlacementEngineException.NotFound("No rating found for task to rescore");
        string module = ModuleOfTask(session, target)
            ?? throw PlacementEngineException.NotFound("No rating found for task to rescore");

        var state = StateFor(session, module);
        var live = FindLiveRating(session, target);
        if (live != null && live.Rater == "human")
        {
            throw PlacementEngineException.Invalid(
                "This task already has a human score. Record a new human score instead of rescoring it.");
        }
        if (live == null && !state.SubmittedTasks.Contains(target))
        {
            throw PlacementEngineException.NotFound("No rating found for task to rescore");
        }

        var route = state.Route ?? session.ProductiveRoute ?? PlacementRoutes.B1B2;
        var newRating = await RateTaskAsync(session, target, module, route, ct);
        NormalizeRating(newRating, sessionId, target, module, route);

        if (!newRating.Usable)
        {
            var why = string.IsNullOrWhiteSpace(newRating.UnusableReason) ? "no reason given" : newRating.UnusableReason;
            throw PlacementEngineException.Unavailable(
                "The rescore did not produce a usable rating (" + why + "). The existing rating was kept.");
        }

        newRating.RegenerationReason = rescoreReason;
        if (!string.IsNullOrWhiteSpace(rubricVersion))
        {
            newRating.RubricVersion = rubricVersion.Trim();
        }

        await MutateIfAsync(
            sessionId,
            s =>
            {
                var current = StateFor(s, module);
                foreach (var existing in current.Ratings)
                {
                    if (existing.SupersededBy != null || !string.Equals(existing.TaskId, target, StringComparison.Ordinal))
                    {
                        continue;
                    }
                    if (existing.Rater == "human")
                    {
                        throw PlacementEngineException.Conflict(
                            "A human score was recorded while the rescore was running; the rescore was discarded.");
                    }
                    existing.SupersededBy = newRating.RatingId;
                }
                current.Ratings.Add(newRating.Clone());
                s.StateVersion += 1;
                return true;
            },
            ct);

        await PushRatingFlagAsync(sessionId, target, module, newRating, ct);
        await ComputeFullResultAsync(sessionId, ct);

        return new
        {
            status = "rescored",
            rating_id = newRating.RatingId,
            rubric_version = newRating.RubricVersion,
            regeneration_reason = newRating.RegenerationReason,
            session_id = sessionId,
            module = newRating.Module,
        };
    }

    // ── Human score ──────────────────────────────────────────────────────────

    /// <summary>A human score is valid for a module only when each score set carries
    /// exactly the module's rubric traits with whole-number scores 0..5. The evidence
    /// rules read the traits by name, so a stray or missing key would be counted as 0
    /// or ignored; the message lists the valid traits.</summary>
    private static void CheckHumanScores(string module, Dictionary<string, int> atLower, Dictionary<string, int> atUpper)
    {
        var traits = PlacementTraits.ForModule(module);
        CheckScoreSet("at_lower", atLower, traits);
        CheckScoreSet("at_upper", atUpper, traits);
    }

    private static void CheckScoreSet(string label, Dictionary<string, int>? scores, string[] traits)
    {
        if (scores == null || scores.Count != traits.Length || !traits.All(t => scores.ContainsKey(t)))
        {
            var traitList = string.Join(", ", traits);
            throw PlacementEngineException.Invalid(label + " must score exactly these traits: " + traitList);
        }
        foreach (var pair in scores)
        {
            if (pair.Value < 0 || pair.Value > PlacementTraits.ScoreMax)
            {
                throw PlacementEngineException.Invalid(
                    label + "." + pair.Key + " is " + pair.Value.ToString(CultureInfo.InvariantCulture)
                    + ": every trait score must be a whole number from 0 to "
                    + PlacementTraits.ScoreMax.ToString(CultureInfo.InvariantCulture));
            }
        }
    }

    /// <summary>Record a human score for one task: a new "human" rating that
    /// supersedes the task's live rating (the original stays). The task must have a
    /// live rating (NotFound otherwise); bad scores or an empty rationale are Invalid.</summary>
    public async Task<object> HumanScoreAsync(
        string sessionId,
        string taskId,
        Dictionary<string, int> atLower,
        Dictionary<string, int> atUpper,
        string rationale,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rationale))
        {
            throw PlacementEngineException.Invalid("A rationale is required for a human score.");
        }

        var loaded = await LoadAsync(sessionId, ct);
        var liveRating = FindLiveRating(loaded.Session, taskId)
            ?? throw PlacementEngineException.NotFound("No rating found for task " + taskId);

        var module = liveRating.Module;
        var route = liveRating.Route;
        var transcript = liveRating.Transcript;
        CheckHumanScores(module, atLower, atUpper);

        var humanRatingId = "rat_human_" + Guid.NewGuid().ToString("N").Substring(0, 10);
        var scoredAt = Now();

        await MutateIfAsync(
            sessionId,
            s =>
            {
                var current = StateFor(s, module);
                var superseded = false;
                foreach (var existing in current.Ratings)
                {
                    if (existing.SupersededBy == null && string.Equals(existing.TaskId, taskId, StringComparison.Ordinal))
                    {
                        existing.SupersededBy = humanRatingId;
                        superseded = true;
                    }
                }
                if (!superseded)
                {
                    throw PlacementEngineException.NotFound("No rating found for task " + taskId);
                }

                current.Ratings.Add(new PlacementProductiveRating
                {
                    RatingId = humanRatingId,
                    SessionId = sessionId,
                    TaskId = taskId,
                    Module = module,
                    Route = route,
                    Rater = "human",
                    Model = null,
                    PromptVersion = "human_review@v1.0",
                    RubricVersion = "2.0.0-beta",
                    BenchmarkSet = "pilot-v2",
                    Usable = true,
                    UnusableReason = null,
                    AtLower = new Dictionary<string, int>(atLower),
                    AtUpper = new Dictionary<string, int>(atUpper),
                    // Kept from the rating it replaces, so the console still shows what was said.
                    Transcript = transcript,
                    Rationale = rationale,
                    Flags = new List<string>(),
                    CreatedAt = scoredAt,
                    SupersededBy = null,
                    RegenerationReason = "Human expert review adjustment",
                    HumanReviewStatus = "reviewed",
                });
                s.StateVersion += 1;
                return true;
            },
            ct);

        await ComputeFullResultAsync(sessionId, ct);

        return new
        {
            status = "human_scored",
            rating_id = humanRatingId,
            rater = "human",
            session_id = sessionId,
            task_id = taskId,
        };
    }

    // ── Retention ────────────────────────────────────────────────────────────

    /// <summary>The per-session retention decision: older than the retention window
    /// AND carrying no reviewer flags (flagged sessions are kept for review). The
    /// extra-time-ignored flag does not count - any caller can set it just by asking
    /// for extra time. An unparseable timestamp never prunes.</summary>
    private static bool RetentionShouldPrune(string createdAt, IEnumerable<string> flags, DateTimeOffset now)
    {
        if (!DateTimeOffset.TryParse(createdAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var created))
        {
            return false;
        }

        var ageDays = (int)(now - created).TotalDays;
        if (ageDays <= PlacementLimits.RetentionDays)
        {
            return false;
        }

        foreach (var flag in flags)
        {
            if (!string.Equals(flag, PlacementLimits.ExtraTimeIgnoredFlag, StringComparison.Ordinal))
            {
                return false;
            }
        }
        return true;
    }

    private static void CollectRecordingFiles(PlacementSessionState session, List<string> files)
    {
        foreach (var path in session.SpkState.AudioPaths.Values)
        {
            if (IsBareFileName(path) && !files.Contains(path))
            {
                files.Add(path);
            }
        }
        foreach (var attempts in session.SpkState.Uploads.Values)
        {
            foreach (var upload in attempts)
            {
                if (IsBareFileName(upload.StoragePath) && !files.Contains(upload.StoragePath))
                {
                    files.Add(upload.StoragePath);
                }
            }
        }
    }

    /// <summary>Data-minimisation sweep. A session with a stored result keeps its
    /// result and loses only its recordings (references cleared first, files then
    /// deleted, so a failure never leaves a dangling reference); an abandoned,
    /// flag-free session is deleted wholly. Returns the sessions seen and the
    /// sessions fully deleted.</summary>
    public async Task<(int TotalBefore, int Pruned)> RunRetentionSweepAsync(CancellationToken ct)
    {
        var sessions = await _store.ListAllAsync(ct);
        var totalBefore = sessions.Count;
        var now = _clock.GetUtcNow();
        var pruned = 0;

        foreach (var listed in sessions)
        {
            ct.ThrowIfCancellationRequested();
            if (!RetentionShouldPrune(listed.CreatedAt, listed.Flags, now))
            {
                continue;
            }

            var sessionId = listed.SessionId;
            try
            {
                var files = new List<string>();

                if (listed.ResultReport != null)
                {
                    var cleared = false;
                    await MutateIfAsync(
                        sessionId,
                        s =>
                        {
                            files.Clear();
                            cleared = false;
                            if (s.ResultReport == null || !RetentionShouldPrune(s.CreatedAt, s.Flags, now))
                            {
                                return false;
                            }
                            if (s.SpkState.AudioPaths.Count == 0 && s.SpkState.Uploads.Count == 0)
                            {
                                return false;
                            }
                            CollectRecordingFiles(s, files);
                            s.SpkState.AudioPaths.Clear();
                            s.SpkState.Uploads.Clear();
                            cleared = true;
                            return true;
                        },
                        ct);

                    if (cleared)
                    {
                        foreach (var file in files)
                        {
                            await DeleteQuietlyAsync(file);
                        }
                    }
                    continue;
                }

                // Abandoned session: re-read it so a result that just landed is never lost.
                var fresh = await _store.GetAsync(sessionId, ct);
                if (fresh == null
                    || fresh.Session.ResultReport != null
                    || !RetentionShouldPrune(fresh.Session.CreatedAt, fresh.Session.Flags, now))
                {
                    continue;
                }
                CollectRecordingFiles(fresh.Session, files);
                if (await _store.DeleteAsync(sessionId, ct))
                {
                    pruned++;
                    foreach (var file in files)
                    {
                        await DeleteQuietlyAsync(file);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One bad session must not stop the sweep.
                _logger.LogWarning(ex, "Placement retention could not process session {SessionId}", sessionId);
            }
        }

        return (totalBefore, pruned);
    }

    // ── Inventory ────────────────────────────────────────────────────────────

    /// <summary>An item is operational (would actually be served) unless the boot
    /// audio check excluded its stimulus.</summary>
    private static bool IsOperational(PlacementSeedBank bank, PlacementObjectiveItem item) =>
        item.StimulusId == null || !bank.ExcludedStimuli.Contains(item.StimulusId);

    /// <summary>Route x task-type counts, routes in order, task types in seed order.
    /// Every productive task of a route is served, so active equals total.</summary>
    private static List<object> ProductiveInventory(IEnumerable<(string Route, string TaskType)> tasks)
    {
        var cells = new List<(string Route, string TaskType, int Total)>();
        foreach (var task in tasks)
        {
            var index = cells.FindIndex(c => c.Route == task.Route && c.TaskType == task.TaskType);
            if (index >= 0)
            {
                var existing = cells[index];
                cells[index] = (existing.Route, existing.TaskType, existing.Total + 1);
            }
            else
            {
                cells.Add((task.Route, task.TaskType, 1));
            }
        }

        var rows = new List<object>();
        foreach (var cell in cells.OrderBy(c => PlacementRoutes.Index(c.Route)))
        {
            rows.Add(new { route = cell.Route, task_type = cell.TaskType, total = cell.Total, active = cell.Total });
        }
        return rows;
    }

    private static void AddOverRepresented(List<object> sink, string module, string unit, IEnumerable<string?> domains)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var total = 0;
        foreach (var domain in domains)
        {
            total++;
            if (string.IsNullOrWhiteSpace(domain))
            {
                continue;
            }
            counts[domain] = counts.TryGetValue(domain, out var seen) ? seen + 1 : 1;
        }
        if (total == 0)
        {
            return;
        }

        foreach (var pair in counts.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal))
        {
            var share = (double)pair.Value / total;
            if (share >= OverRepresentedShare)
            {
                sink.Add(new
                {
                    module,
                    domain = pair.Key,
                    unit,
                    count = pair.Value,
                    total,
                    share = Math.Round(share, 3),
                });
            }
        }
    }

    /// <summary>What the bank holds and what would actually be served: module x band
    /// counts (zero cells included), route x task-type counts, plus the closure-brief
    /// matrix - module x band x sub-skill, Language Systems grammar/vocabulary split,
    /// thin cells and over-represented domains.</summary>
    public Task<object> GetInventoryAsync(CancellationToken ct)
    {
        var bank = _banks.Bank;

        var objective = new List<object>();
        var thin = new List<object>();

        var objectiveModules = new[]
        {
            PlacementModules.LanguageSystems,
            PlacementModules.Reading,
            PlacementModules.Listening,
        };
        foreach (var module in objectiveModules)
        {
            var items = bank.ItemsFor(module);
            foreach (var band in PlacementBands.All)
            {
                var total = 0;
                var active = 0;
                foreach (var item in items)
                {
                    if (!string.Equals(item.Band, band, StringComparison.Ordinal))
                    {
                        continue;
                    }
                    total++;
                    if (IsOperational(bank, item))
                    {
                        active++;
                    }
                }
                objective.Add(new { module, band, total, active, inactive = total - active });

                if (active < ThinBandItems)
                {
                    thin.Add(new
                    {
                        module,
                        band,
                        subskill = (string?)null,
                        count = active,
                        reason = "fewer than " + ThinBandItems.ToString(CultureInfo.InvariantCulture)
                            + " operational items at this band - no slack for a boundary block",
                    });
                }
            }
        }

        // Reading and Listening: module -> band -> sub-skill -> operational item count.
        var subskillMatrix = new Dictionary<string, Dictionary<string, Dictionary<string, int>>>(StringComparer.Ordinal);
        foreach (var module in new[] { PlacementModules.Reading, PlacementModules.Listening })
        {
            var canonicalKeys = module == PlacementModules.Reading ? ReadingSubskillKeys : ListeningSubskillKeys;
            var byBand = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);

            foreach (var band in PlacementBands.All)
            {
                var counts = new Dictionary<string, int>(StringComparer.Ordinal);
                var unmapped = 0;
                foreach (var item in bank.ItemsFor(module))
                {
                    if (!string.Equals(item.Band, band, StringComparison.Ordinal) || !IsOperational(bank, item))
                    {
                        continue;
                    }
                    var subskill = PlacementReportEnricher.SubskillFor(module, item.EvidenceFocus);
                    if (subskill == null)
                    {
                        unmapped++;
                        continue;
                    }
                    counts[subskill] = counts.TryGetValue(subskill, out var soFar) ? soFar + 1 : 1;
                }

                var cell = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var key in canonicalKeys)
                {
                    if (counts.TryGetValue(key, out var keyed))
                    {
                        cell[key] = keyed;
                    }
                }
                foreach (var pair in counts.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    if (!cell.ContainsKey(pair.Key))
                    {
                        cell[pair.Key] = pair.Value;
                    }
                }
                if (unmapped > 0)
                {
                    cell["unmapped"] = unmapped;
                }
                byBand[band] = cell;

                foreach (var pair in cell)
                {
                    if (pair.Key == "unmapped" || pair.Value >= ThinSubskillItems)
                    {
                        continue;
                    }
                    thin.Add(new
                    {
                        module,
                        band,
                        subskill = (string?)pair.Key,
                        count = pair.Value,
                        reason = "fewer than " + ThinSubskillItems.ToString(CultureInfo.InvariantCulture)
                            + " operational items for this sub-skill at this band - one withdrawn item leaves it unmeasured",
                    });
                }
            }
            subskillMatrix[module] = byBand;
        }

        // Language Systems: band -> grammar / vocabulary split (D-032: by construct).
        var lsConstructs = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
        foreach (var band in PlacementBands.All)
        {
            var grammar = 0;
            var vocabulary = 0;
            var unlabelled = 0;
            foreach (var item in bank.LsItems)
            {
                if (!string.Equals(item.Band, band, StringComparison.Ordinal) || !IsOperational(bank, item))
                {
                    continue;
                }
                if (string.IsNullOrWhiteSpace(item.Construct))
                {
                    unlabelled++;
                }
                else if (PlacementResultAssembler.VocabularyConstructs.Contains(item.Construct))
                {
                    vocabulary++;
                }
                else
                {
                    grammar++;
                }
            }
            var split = new Dictionary<string, int>(StringComparer.Ordinal);
            split["grammar"] = grammar;
            split["vocabulary"] = vocabulary;
            split["unlabelled"] = unlabelled;
            lsConstructs[band] = split;
        }

        // A single domain carrying 45% or more of a module's content skews the topic mix.
        var overRepresented = new List<object>();
        AddOverRepresented(
            overRepresented,
            PlacementModules.LanguageSystems,
            "items",
            bank.LsItems.Where(i => IsOperational(bank, i)).Select(i => i.Domain));
        AddOverRepresented(
            overRepresented,
            PlacementModules.Reading,
            "stimuli",
            bank.RdStimuli.Select(s => s.Domain));
        AddOverRepresented(
            overRepresented,
            PlacementModules.Listening,
            "stimuli",
            bank.LsnStimuli.Where(s => !bank.ExcludedStimuli.Contains(s.StimulusId)).Select(s => s.Domain));

        var totals = new Dictionary<string, int>(StringComparer.Ordinal);
        totals["LS"] = bank.LsItems.Count;
        totals["RD"] = bank.RdItems.Count;
        totals["LSN"] = bank.LsnItems.Count;
        totals["SPK"] = bank.SpeakingTasks.Count;
        totals["WRT"] = bank.WritingTasks.Count;

        var subskillKeys = new Dictionary<string, string[]>(StringComparer.Ordinal);
        subskillKeys[PlacementModules.Reading] = ReadingSubskillKeys;
        subskillKeys[PlacementModules.Listening] = ListeningSubskillKeys;

        object inventory = new
        {
            generated_at = Now(),
            ruleset_version = bank.RulesetVersion,
            objective,
            speaking = ProductiveInventory(bank.SpeakingTasks.Select(t => (t.Route, t.TaskType))),
            writing = ProductiveInventory(bank.WritingTasks.Select(t => (t.Route, t.TaskType))),
            totals,
            subskill_matrix = subskillMatrix,
            subskill_keys = subskillKeys,
            ls_constructs = lsConstructs,
            thin_cells = thin,
            over_represented = overRepresented,
        };
        return Task.FromResult(inventory);
    }
}

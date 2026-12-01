using System.Globalization;

namespace OetLearner.Api.Services.Placement.Engine;

// ─────────────────────────────────────────────────────────────────────────────
// Session lifecycle and the objective flow (Language Systems, Reading,
// Listening): unit delivery, scoring, the §4.1 locator and the §4.2 adjacent-band
// confirmation phase. Port of the engine's services.rs (create_session,
// get_next_unit, submit_responses, start_unit, report_technical_failure,
// advance_confirmation). One deliberate structural change: delivery works on the
// in-memory session and each public call persists ONCE (the original stored and
// reloaded between the submit and the next delivery), so a submission can never
// be recorded without the next unit being recorded with it.
//
// The legacy locator-only finalisation path (FEATURE_CONFIRMATION_BLOCKS=false)
// is not ported: confirmation blocks are always on (decision D-024).
// ─────────────────────────────────────────────────────────────────────────────

public sealed class PlacementAssessmentService
{
    private const int ConfirmBlockSize = 5;
    private const int BoundaryBlockSize = 4;
    private const int ExtensionBlockSize = 4;
    private const int DescentBlockSize = 4;
    private const int AberrantRecheckSize = 2;

    /// <summary>How many of a candidate's latest earlier attempts are read when a retest chooses items.</summary>
    internal const int PriorAttemptsConsidered = 3;

    /// <summary>Earlier attempts older than this no longer count as "seen" (a long gap is a fresh start).</summary>
    internal const int PriorSeenWindowDays = 180;

    private readonly IPlacementSessionStore _store;
    private readonly PlacementSeedBankProvider _banks;
    private readonly IPlacementPackGate _packGate;
    private readonly PlacementAudioCatalog _audio;
    private readonly TimeProvider _clock;
    private readonly ILogger<PlacementAssessmentService> _logger;

    public PlacementAssessmentService(
        IPlacementSessionStore store,
        PlacementSeedBankProvider banks,
        IPlacementPackGate packGate,
        PlacementAudioCatalog audio,
        TimeProvider clock,
        ILogger<PlacementAssessmentService> logger)
    {
        _store = store;
        _banks = banks;
        _packGate = packGate;
        _audio = audio;
        _clock = clock;
        _logger = logger;
    }

    private string Now() => _clock.GetUtcNow().ToString("o", CultureInfo.InvariantCulture);

    private async Task<PlacementLoadedSession> LoadAsync(string sessionId, CancellationToken ct)
    {
        var loaded = await _store.GetAsync(sessionId, ct);
        if (loaded == null)
        {
            throw PlacementEngineException.NotFound("Session not found");
        }
        return loaded;
    }

    // ── Readiness ────────────────────────────────────────────────────────────

    /// <summary>The approved-form gate: new sessions start only when the bank is the
    /// approved, checksum-verified bank with every band deliverable.
    /// The admin tunable <c>placement.readiness_gate_enabled</c> set to off disables the gate (rollback path).</summary>
    public (bool Ready, object Checks) GetReadiness()
    {
        var bank = _banks.Bank;
        var problems = bank.ReadinessProblems();
        var gateDisabled = !OetLearner.Api.Services.TunableConfig.Tunables.PlacementReadinessGateEnabled.Value;
        var loaded = bank.LsItems.Count > 0 && bank.RdItems.Count > 0 && bank.LsnItems.Count > 0;
        var ready = problems.Count == 0 || gateDisabled;
        var checks = new
        {
            item_bank_loaded = loaded,
            manifest_checksums_ok = bank.ManifestChecksumsOk,
            ruleset_version = bank.RulesetVersion,
            bank_problems = problems,
            gate_disabled = gateDisabled,
            audio_excluded_stimuli = bank.ExcludedStimuli.Count,
        };
        return (ready, checks);
    }

    // ── Session creation ─────────────────────────────────────────────────────

    /// <summary>Normalise a chosen goal to one of <see cref="PlacementLimits.Goals"/>.
    /// The original engine's names are accepted too. Unknown goals are rejected, not guessed.</summary>
    public static string NormalizeGoal(string? requested)
    {
        if (string.IsNullOrWhiteSpace(requested)) return PlacementLimits.DefaultGoal;
        var g = requested.Trim();
        if (g.Equals("General", StringComparison.OrdinalIgnoreCase)) return "General English";
        if (g.Equals("TOEFL iBT", StringComparison.OrdinalIgnoreCase)) return "TOEFL";
        if (g.Equals("PTE Academic", StringComparison.OrdinalIgnoreCase)) return "PTE";
        foreach (var goal in PlacementLimits.Goals)
        {
            if (goal.Equals(g, StringComparison.OrdinalIgnoreCase)) return goal;
        }
        throw PlacementEngineException.Invalid("Choose one of: " + string.Join(", ", PlacementLimits.Goals) + ".");
    }

    /// <summary>The device class is client-asserted telemetry, so it is bounded to the three classes the
    /// app reports; anything else is stored as "desktop" rather than free text.</summary>
    internal static string NormalizeDeviceClass(string? requested)
    {
        var value = (requested ?? string.Empty).Trim().ToLowerInvariant();
        return value is "mobile" or "tablet" or "desktop" ? value : "desktop";
    }

    private static string? CleanGoalDetail(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail)) return null;
        var chars = detail.Trim().Where(c => !char.IsControl(c)).ToArray();
        var text = new string(chars).Trim();
        if (text.Length == 0) return null;
        return text.Length > PlacementLimits.MaxGoalDetailLength ? text.Substring(0, PlacementLimits.MaxGoalDetailLength) : text;
    }

    /// <summary>The accommodations to store at creation, and whether an extra-time
    /// request from a caller who may not grant it was dropped (D-034).</summary>
    private static (PlacementAccommodations Accommodations, bool RequestIgnored) ResolveAccommodations(
        PlacementAccommodations? requested,
        bool mayGrantExtraTime)
    {
        var acc = requested ?? new PlacementAccommodations();

        if (!mayGrantExtraTime)
        {
            var asked = acc.ExtendedTime || acc.ExtraTimePercent > 0 || acc.ExtraTimeApproval != null;
            acc.ExtendedTime = false;
            acc.ExtraTimePercent = 0;
            acc.ExtraTimeApproval = null;
            return (acc, asked);
        }

        var percent = Math.Min(Math.Max(acc.ExtraTimePercent, 0), PlacementAccommodations.MaxExtraTimePercent);
        if (percent == 0 && acc.ExtendedTime)
        {
            percent = PlacementAccommodations.LegacyExtendedTimePercent;
        }
        acc.ExtraTimePercent = percent;
        acc.ExtendedTime = percent > 0;

        if (percent == 0)
        {
            acc.ExtraTimeApproval = null;
        }
        else
        {
            var approval = acc.ExtraTimeApproval
                ?? throw PlacementEngineException.Invalid(
                    "extra_time_approval_required: extra time needs an approval record (approvalId, approvedBy, approvedAt)");
            acc.ExtraTimeApproval = CheckedApproval(approval);
        }
        return (acc, false);
    }

    private static PlacementExtraTimeApproval CheckedApproval(PlacementExtraTimeApproval approval)
    {
        var approvalId = (approval.ApprovalId ?? string.Empty).Trim();
        var approvedBy = (approval.ApprovedBy ?? string.Empty).Trim();
        var approvedAt = (approval.ApprovedAt ?? string.Empty).Trim();
        if (approvalId.Length == 0 || approvedBy.Length == 0 || approvedAt.Length == 0)
        {
            throw PlacementEngineException.Invalid("extra_time_approval_required: approvalId, approvedBy and approvedAt must all be non-empty");
        }
        if (approvalId.Length > 128 || approvedBy.Length > 128)
        {
            throw PlacementEngineException.Invalid("extra_time_approval_invalid: approvalId and approvedBy are at most 128 characters");
        }
        if (!DateTimeOffset.TryParse(approvedAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            throw PlacementEngineException.Invalid("extra_time_approval_invalid: approvedAt must be an RFC 3339 timestamp");
        }
        var name = string.IsNullOrWhiteSpace(approval.ApprovedByName) ? null : approval.ApprovedByName.Trim();
        if (name != null && name.Length > 200)
        {
            throw PlacementEngineException.Invalid("extra_time_approval_invalid: approvedByName is at most 200 characters");
        }
        return new PlacementExtraTimeApproval
        {
            ApprovalId = approvalId,
            ApprovedBy = approvedBy,
            ApprovedByName = name,
            ApprovedAt = approvedAt,
        };
    }

    public async Task<PlacementCreateSessionResult> CreateSessionAsync(
        string candidateUid,
        PlacementCreateSessionParams parameters,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(candidateUid) || candidateUid.Length > 128)
        {
            throw PlacementEngineException.Invalid("A valid candidate is required.");
        }

        var (ready, checks) = GetReadiness();
        if (!ready)
        {
            throw PlacementEngineException.Unavailable(
                "assessment_not_ready: the approved item bank is not available for new sessions");
        }

        var goal = NormalizeGoal(parameters.TargetGoal);
        var entryMode = PlacementEntryModes.Normalize(parameters.EntryMode);
        if (PlacementEntryModes.IsScoped(entryMode) && !OetLearner.Api.Services.TunableConfig.Tunables.PlacementStandaloneTestsEnabled.Value)
        {
            throw PlacementEngineException.Unavailable(
                "The single-skill tests are not available right now. Please start the Complete Placement Test instead.");
        }
        // Abuse protection (admin tunable, off by default until the owner approves a number from the Cost report): the most
        // attempts one learner may START in a rolling 24 hours. Resuming an open attempt never reaches this point.
        var maxStarts = OetLearner.Api.Services.TunableConfig.Tunables.PlacementMaxStartsPer24h.Value;
        if (maxStarts > 0)
        {
            var latestStarts = await _store.ListForCandidateAsync(candidateUid, maxStarts, ct);
            var windowStart = _clock.GetUtcNow().AddHours(-24);
            var startedInWindow = latestStarts.Count(s =>
                DateTimeOffset.TryParse(s.CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var startedAt)
                && startedAt >= windowStart);
            if (startedInWindow >= maxStarts)
            {
                throw PlacementEngineException.Limit(
                    "You have started the placement test several times in the last 24 hours. Finish the attempt you have open, or try again tomorrow.");
            }
        }

        var (accommodations, extraTimeIgnored) = ResolveAccommodations(parameters.Accommodations, parameters.MayGrantExtraTime);

        var sessionId = "ses_" + Guid.NewGuid().ToString("N").Substring(0, 16);
        var now = Now();
        var session = new PlacementSessionState
        {
            SessionId = sessionId,
            CandidateUid = candidateUid,
            Mode = "free_beta",
            EntryMode = entryMode,
            MethodVersion = PlacementMethod.Version,
            DeviceClass = NormalizeDeviceClass(parameters.DeviceClass),
            TargetGoal = goal,
            TargetDetail = CleanGoalDetail(parameters.TargetDetail),
            UiLanguage = string.IsNullOrWhiteSpace(parameters.UiLanguage) ? "en" : parameters.UiLanguage!.Trim(),
            Accommodations = accommodations,
            Flags = extraTimeIgnored ? new List<string> { PlacementLimits.ExtraTimeIgnoredFlag } : new List<string>(),
            CreatedAt = now,
            StateVersion = 1,
        };

        if (accommodations.ExtraTimeApproval != null)
        {
            _logger.LogInformation(
                "Placement extra time granted: session {SessionId} {Percent}% approval {ApprovalId}",
                sessionId, accommodations.ExtraTimePercent, accommodations.ExtraTimeApproval.ApprovalId);
        }

        // Which content packs this attempt may use is decided once, here, and kept for its whole life.
        session.ActivePackIds = await _packGate.ActivePackIdsAsync(_banks.Bank, ct);
        // What this candidate met in their recent earlier attempts, so a retest prefers items they have not seen.
        await FillPriorSeenAsync(session, candidateUid, ct);

        await _store.CreateAsync(session, ct);

        PlacementAccommodationsApplied? applied = null;
        if (accommodations.ExtraTimeApproval != null && accommodations.ExtraTimePercent > 0)
        {
            applied = new PlacementAccommodationsApplied
            {
                ExtraTimePercent = accommodations.ExtraTimePercent,
                ApprovalId = accommodations.ExtraTimeApproval.ApprovalId,
            };
        }

        return new PlacementCreateSessionResult
        {
            SessionId = sessionId,
            RulesetVersion = _banks.Bank.RulesetVersion,
            AccommodationsApplied = applied,
        };
    }

    /// <summary>Record the item and task ids the candidate met in their latest earlier attempts (inside the
    /// window) on the new session. Retest forms with low overlap come from preferring everything else:
    /// the preference is soft, so a thin band still delivers and never borrows another band.</summary>
    private async Task FillPriorSeenAsync(PlacementSessionState session, string candidateUid, CancellationToken ct)
    {
        try
        {
            var earlier = await _store.ListForCandidateAsync(candidateUid, PriorAttemptsConsidered, ct);
            var cutoff = _clock.GetUtcNow().AddDays(-PriorSeenWindowDays);
            foreach (var attempt in earlier)
            {
                if (!DateTimeOffset.TryParse(attempt.CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var created)
                    || created < cutoff)
                {
                    continue;
                }

                foreach (var module in new[] { PlacementModules.LanguageSystems, PlacementModules.Reading, PlacementModules.Listening })
                {
                    var state = attempt.ObjectiveState(module);
                    if (state == null) continue;
                    foreach (var itemId in state.UsedItemIds)
                    {
                        session.PriorSeenItemIds.Add(itemId);
                    }
                }
                foreach (var taskId in attempt.SpkState.TaskIds)
                {
                    session.PriorSeenTaskIds.Add(taskId);
                }
                foreach (var taskId in attempt.WrtState.TaskIds)
                {
                    session.PriorSeenTaskIds.Add(taskId);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A preference only: if the history cannot be read, the attempt starts without it.
            _logger.LogWarning(ex, "Placement retest history could not be read for a new attempt.");
        }
    }

    // ── Session state ────────────────────────────────────────────────────────

    /// <summary>Throws NotFound / Forbidden unless the session exists and belongs to the candidate.</summary>
    public async Task<PlacementSessionState> AssertOwnerAsync(string sessionId, string candidateUid, CancellationToken ct)
    {
        var loaded = await LoadAsync(sessionId, ct);
        if (!string.Equals(loaded.Session.CandidateUid, candidateUid, StringComparison.Ordinal))
        {
            throw PlacementEngineException.Forbidden("not your session");
        }
        return loaded.Session;
    }

    /// <summary>The part (1-5) the candidate is on, or 6 when every part is complete.</summary>
    public static int CurrentPart(PlacementSessionState s) => PlacementScope.CurrentPart(s);

    /// <summary>True when the stored report is a finished result: the profile of a complete attempt ("full") or of an
    /// attempt that covered only some skills ("skill"). A "foundation_receptive" or "partial" report is progress only.</summary>
    internal static bool IsResultProfile(PlacementResultReport? report) =>
        report != null && (report.ProfileType == "full" || report.ProfileType == "skill");

    public static object StateBody(PlacementSessionState s, string rulesetVersion)
    {
        var a = s.Accommodations;
        return new
        {
            session_id = s.SessionId,
            candidate_uid = s.CandidateUid,
            mode = s.Mode,
            entry_mode = s.EntryMode,
            finished_early = s.FinishedEarly,
            device_class = s.DeviceClass,
            state_version = s.StateVersion,
            target_goal = s.TargetGoal,
            target_detail = s.TargetDetail,
            ui_language = s.UiLanguage,
            accommodations = new
            {
                extended_time = a.ExtendedTime,
                extra_time_percent = a.ExtraTimePercent,
                transcript_access = a.TranscriptAccess,
                oral_reading_alternative = a.OralReadingAlternative,
                high_contrast = a.HighContrast,
                text_scale = a.TextScale,
                spacing = a.Spacing,
                keyboard_only = a.KeyboardOnly,
            },
            flags = s.Flags,
            created_at = s.CreatedAt,
            ruleset_version = rulesetVersion,
            method_version = PlacementMethod.IsLegacy(s.MethodVersion) ? PlacementMethod.LegacyVersion : s.MethodVersion,
            ls_status = s.LsState.Status,
            rd_status = s.RdState.Status,
            lsn_status = s.LsnState.Status,
            spk_status = s.SpkState.Status,
            wrt_status = s.WrtState.Status,
            current_part = CurrentPart(s),
            // `has_result` means "the FULL result exists" (a receptive-only report must not
            // make every later resume jump to the final profile).
            has_result = IsResultProfile(s.ResultReport),
        };
    }

    public async Task<object> GetSessionStateAsync(string sessionId, CancellationToken ct)
    {
        var loaded = await LoadAsync(sessionId, ct);
        return StateBody(loaded.Session, _banks.Bank.RulesetVersion);
    }

    /// <summary>The candidate's newest unfinished attempt (cross-device resume), or null.</summary>
    public async Task<object?> GetActiveSessionAsync(string candidateUid, CancellationToken ct)
    {
        var recent = await _store.ListForCandidateAsync(candidateUid, 5, ct);
        var cutoff = _clock.GetUtcNow().AddDays(-14);
        foreach (var s in recent)
        {
            // A full result that is still being assessed stays resumable, so "Show results so far" (or opening a
            // being-assessed result from history) then reloading returns the candidate to the live report instead
            // of the goal step. A settled full result is finished.
            var finished = IsResultProfile(s.ResultReport) && !s.ResultReport!.Processing;
            if (finished) continue;
            if (DateTimeOffset.TryParse(s.CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var created) && created < cutoff)
            {
                continue;
            }
            return StateBody(s, _banks.Bank.RulesetVersion);
        }
        return null;
    }

    /// <summary>One line for each way of taking the test (the complete test and the four stand-alone skill tests):
    /// where the candidate's newest attempt of that kind stands. It drives the landing page, so every skill shows
    /// "not started", "in progress", "submitted" (being assessed) or "result available" with the attempt to open.</summary>
    public async Task<IReadOnlyList<object>> GetOverviewAsync(string candidateUid, CancellationToken ct)
    {
        var recent = await _store.ListForCandidateAsync(candidateUid, 40, ct);
        var cutoff = _clock.GetUtcNow().AddDays(-14);
        var lines = new List<object>();
        foreach (var mode in PlacementEntryModes.All)
        {
            PlacementSessionState? open = null;
            PlacementSessionState? finished = null;
            foreach (var s in recent)
            {
                if (!string.Equals(s.EntryMode, mode, StringComparison.Ordinal))
                {
                    continue;
                }
                var isFinished = IsResultProfile(s.ResultReport) && !s.ResultReport!.Processing;
                if (isFinished)
                {
                    finished ??= s;
                    continue;
                }
                var recentEnough = DateTimeOffset.TryParse(s.CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var created)
                    && created >= cutoff;
                if (recentEnough)
                {
                    open ??= s;
                }
            }

            var shown = open ?? finished;
            var totalParts = 0;
            var completedParts = 0;
            if (shown != null)
            {
                for (var part = 1; part <= 5; part++)
                {
                    if (!PlacementScope.Includes(shown, part))
                    {
                        continue;
                    }
                    totalParts++;
                    var status = part switch
                    {
                        1 => shown.LsState.Status,
                        2 => shown.RdState.Status,
                        3 => shown.LsnState.Status,
                        4 => shown.SpkState.Status,
                        _ => shown.WrtState.Status,
                    };
                    if (string.Equals(status, "complete", StringComparison.Ordinal))
                    {
                        completedParts++;
                    }
                }
            }

            // Every part done and nothing waiting for an assessment (a stand-alone Reading or Listening test): the result
            // is ready to open, even though it is only computed and stored when it is first opened.
            var openIsReady = open != null
                && PlacementScope.IsDone(open)
                && open.SpkState.SubmittedTasks.Count == 0
                && open.WrtState.SubmittedTasks.Count == 0;

            lines.Add(new
            {
                mode,
                status = open != null
                    ? (openIsReady ? "result_available" : PlacementScope.IsDone(open) ? "submitted" : "in_progress")
                    : (finished != null ? "result_available" : "not_started"),
                session_id = shown?.SessionId,
                result_session_id = finished?.SessionId,
                completed_parts = completedParts,
                total_parts = totalParts,
            });
        }
        return lines;
    }

    public Task<bool> DeleteSessionAsync(string sessionId, CancellationToken ct) => _store.DeleteAsync(sessionId, ct);

    // ── Timing helpers ───────────────────────────────────────────────────────

    private static double TimeMultiplier(PlacementSessionState s) =>
        PlacementUnitTiming.ExtraTimeMultiplier(s.Accommodations.EffectiveExtraTimePercent());

    private string DeadlineAfter(DateTimeOffset from, double seconds) =>
        from.AddMilliseconds(Math.Round(seconds * 1000.0)).ToString("o", CultureInfo.InvariantCulture);

    private PlacementDeliveryUnit NewUnit(List<PlacementItemPayload> items, double timeBudgetSec, DateTimeOffset now) => new()
    {
        Items = items,
        DeadlineAt = DeadlineAfter(now, timeBudgetSec + PlacementUnitTiming.UnstartedLeadAllowanceSec),
        ModuleComplete = false,
        TimeBudgetSec = timeBudgetSec,
    };

    private PlacementDeliveryUnit ModuleCompleteUnit()
    {
        var now = _clock.GetUtcNow();
        var unit = NewUnit(new List<PlacementItemPayload>(), 0.0, now);
        unit.DeadlineAt = now.ToString("o", CultureInfo.InvariantCulture);
        unit.ModuleComplete = true;
        return unit;
    }

    private static double? ListeningAudioDuration(PlacementSeedBank bank, string stimulusId)
    {
        if (bank.MediaManifest.TryGetValue(stimulusId, out var asset) && asset.DurationSec > 0.0)
        {
            return asset.DurationSec;
        }
        var stimulus = bank.LsnStimuli.FirstOrDefault(s => s.StimulusId == stimulusId);
        if (stimulus != null && stimulus.EstDurationSec > 0.0)
        {
            return stimulus.EstDurationSec;
        }
        return null;
    }

    // ── Enemy groups and selection ───────────────────────────────────────────

    private static List<string> EnemyConflictsFor(PlacementSeedBank bank, HashSet<string> used)
    {
        var conflicts = new List<string>();
        foreach (var g in bank.EnemyGroups)
        {
            var hits = g.Members.Where(m => used.Contains(m)).ToList();
            if (hits.Count >= 2)
            {
                conflicts.Add($"enemy_conflict:{g.Family}:{hits.Count}:{string.Join("+", hits)}");
            }
        }
        return conflicts;
    }

    /// <summary>The stimulus at the band whose items are ALL unused, skipping audio-unhealthy stimuli and
    /// packs this attempt does not use. A stimulus the candidate has not met in an earlier attempt comes
    /// first (low overlap between forms); among those, the least exposed (scored by its most-exposed
    /// member) wins.</summary>
    internal static string? SelectStimulusId(
        IEnumerable<(string Id, string Band, List<string> Items, string? PackId)> stimuli,
        string band,
        HashSet<string> used,
        PlacementSeedBank bank,
        PlacementSessionState session,
        PlacementAudioCatalog? audio = null)
    {
        string? best = null;
        var bestSeen = int.MaxValue;
        var bestExposure = int.MaxValue;
        foreach (var s in stimuli)
        {
            if (s.Band != band) continue;
            if (!session.AllowsPack(s.PackId)) continue;
            // A stimulus whose shipped recording is missing or unhealthy is held back, unless a clip a person
            // listened to and approved exists: that clip is what would be played.
            if (bank.ExcludedStimuli.Contains(s.Id) && (audio == null || !audio.HasApproved(s.Id))) continue;
            if (s.Items.Any(id => used.Contains(id))) continue;
            var seen = s.Items.Any(id => session.PriorSeenItemIds.Contains(id)) ? 1 : 0;
            var exposure = 0;
            foreach (var id in s.Items)
            {
                var e = bank.ExposureOf(id);
                if (e > exposure) exposure = e;
            }
            if (seen < bestSeen || (seen == bestSeen && exposure < bestExposure))
            {
                best = s.Id;
                bestSeen = seen;
                bestExposure = exposure;
            }
        }
        return best;
    }

    /// <summary>The items of one confirmation unit. Language Systems takes one item. Reading and
    /// Listening take the next candidate and then only its stimulus-mates, so a unit never mixes items of
    /// two stimuli (the unit shows one text, or plays one clip).</summary>
    private static List<PlacementObjectiveItem> PickConfirmationItems(
        List<PlacementObjectiveItem> candidates,
        string moduleName,
        int want)
    {
        if (candidates.Count == 0 || want <= 0)
        {
            return new List<PlacementObjectiveItem>();
        }
        if (moduleName == PlacementModules.LanguageSystems)
        {
            return candidates.Take(want).ToList();
        }

        var first = candidates[0];
        var picked = new List<PlacementObjectiveItem> { first };
        foreach (var other in candidates.Skip(1))
        {
            if (picked.Count >= want) break;
            if (first.StimulusId != null && string.Equals(other.StimulusId, first.StimulusId, StringComparison.Ordinal))
            {
                picked.Add(other);
            }
        }
        return picked;
    }

    private static PlacementItemPayload Payload(PlacementObjectiveItem item, string module, string sessionId)
    {
        var (shuffled, _) = PlacementObjectiveScoring.ShuffleOptions(item, sessionId);
        return new PlacementItemPayload
        {
            ItemId = item.ItemId,
            Module = module,
            Stem = item.Stem,
            Options = shuffled,
        };
    }

    // ── Unit delivery (in memory; callers persist) ───────────────────────────

    /// <summary>Deliver the next unit for a module, mutating the in-memory session.
    /// Handles the §4.2 confirmation phase and the §4.1 locator phase. Null means
    /// nothing could be delivered (locator band exhausted).</summary>
    private PlacementDeliveryUnit? DeliverNextUnit(PlacementSessionState session, string moduleName, PlacementSeedBank bank)
    {
        var unit = DeliverNextUnitCore(session, moduleName, bank);
        if (unit is { ModuleComplete: false })
        {
            // The question number the candidate sees comes from the server (answered items + 1), stored with the
            // delivered unit, so a reload or another device shows the same numbers instead of starting again at 1.
            var firstNumber = (session.ObjectiveState(moduleName)?.Responses.Count ?? 0) + 1;
            unit.FirstNumber = firstNumber;
            var stored = session.ObjectiveState(moduleName)?.CurrentDeliveryUnit;
            if (stored != null)
            {
                stored.FirstNumber = firstNumber;
            }
        }
        return unit;
    }

    private PlacementDeliveryUnit? DeliverNextUnitCore(PlacementSessionState session, string moduleName, PlacementSeedBank bank)
    {
        var mod = session.ObjectiveState(moduleName);
        if (mod == null) return null;
        var mult = TimeMultiplier(session);

        // ---- §4.2 confirmation blocks (delivered exactly like locator units) ----
        if (mod.ConfirmationActive && mod.Bracket != null && mod.Bracket.Length == 2)
        {
            var lowerB = mod.Bracket[0];
            var upperB = mod.Bracket[1];

            // Bounded: every extra block runs at most once, so the stage chain is finite.
            for (var guard = 0; guard < 16; guard++)
            {
                var stage = mod.ConfirmationStage;
                var remaining = mod.ConfirmRemaining;

                var wantBand = stage switch
                {
                    "lower" => lowerB,
                    "upper" => upperB,
                    "boundary" => upperB,
                    "extension" => PlacementBands.Next(upperB) ?? PlacementBands.C2,
                    "descent" => PlacementBands.Prev(lowerB) ?? PlacementBands.PreA1,
                    "aberrant_recheck" => upperB,
                    _ => lowerB,
                };

                // Confirmation evidence must come from the wanted band only: when it is
                // exhausted we mark a shortfall and advance with the evidence in hand,
                // NEVER substituting another band (that would fabricate confirmation).
                var slice = moduleName == PlacementModules.LanguageSystems ? 1 : 2;
                var candidates = bank.ItemsFor(moduleName)
                    .Where(i => i.Band == wantBand
                        && !mod.UsedItemIds.Contains(i.ItemId)
                        && session.AllowsPack(i.PackId)
                        && !(i.StimulusId != null && bank.ExcludedStimuli.Contains(i.StimulusId) && !_audio.HasApproved(i.StimulusId)))
                    .OrderBy(i => session.PriorSeenItemIds.Contains(i.ItemId) ? 1 : 0)
                    .ThenBy(i => bank.ExposureOf(i.ItemId))
                    .ToList();
                var want = Math.Max(Math.Min(Math.Min(remaining, candidates.Count), slice), 1);
                var picked = PickConfirmationItems(candidates, moduleName, want);

                if (picked.Count == 0)
                {
                    _logger.LogWarning(
                        "Placement confirmation bank exhausted: session {SessionId} module {Module} stage {Stage} band {Band}",
                        session.SessionId, moduleName, stage, wantBand);
                    mod.ConfirmShortfall = true;
                    mod.ConfirmRemaining = 0;
                    var (advanced, cap) = AdvanceConfirmationState(mod);
                    if (cap != null && !session.Flags.Contains("confidence_capped"))
                    {
                        session.Flags.Add("confidence_capped");
                    }
                    if (advanced != null)
                    {
                        continue; // deliver the next block in this same call
                    }
                    // Finalised on the evidence in hand: the client may finish the module.
                    mod.CurrentDeliveryUnit = null;
                    return ModuleCompleteUnit();
                }

                foreach (var it in picked)
                {
                    mod.UsedItemIds.Add(it.ItemId);
                    bank.BumpExposure(it.ItemId);
                }
                mod.ConfirmRemaining = Math.Max(remaining - picked.Count, 0);

                var items = new List<PlacementItemPayload>();
                string? stimulusId = null;
                string? stimulusText = null;
                string? stimulusType = null;
                string? audioUrl = null;

                foreach (var it in picked)
                {
                    items.Add(Payload(it, moduleName, session.SessionId));
                    if (moduleName == PlacementModules.Reading)
                    {
                        var stim = bank.RdStimuli.FirstOrDefault(s => s.ItemIds.Contains(it.ItemId));
                        if (stim != null)
                        {
                            stimulusId = stim.StimulusId;
                            stimulusText = stim.Text;
                            stimulusType = stim.StimulusType;
                        }
                    }
                    else if (moduleName == PlacementModules.Listening)
                    {
                        var stim = bank.LsnStimuli.FirstOrDefault(s => s.ItemIds.Contains(it.ItemId));
                        if (stim != null)
                        {
                            stimulusId = stim.StimulusId;
                            audioUrl = $"/api/media/audio/{stim.StimulusId}.mp3";
                        }
                    }
                }

                var isLsn = moduleName == PlacementModules.Listening;
                double? audioDuration = null;
                if (isLsn && stimulusId != null)
                {
                    // The recording this attempt hears: a clip a person listened to and approved, else the shipped one.
                    var choice = _audio.ChooseFor(stimulusId, session.SessionId, ListeningAudioDuration(bank, stimulusId));
                    audioUrl = "/api/media/audio/" + choice.FileName;
                    audioDuration = choice.DurationSec;
                }
                var budget = PlacementUnitTiming.ObjectiveBudgetSec(moduleName, wantBand, items.Count, audioDuration) * mult;

                var unit = NewUnit(items, budget, _clock.GetUtcNow());
                unit.StimulusId = stimulusId;
                unit.StimulusText = stimulusText;
                unit.StimulusType = stimulusType;
                unit.AudioUrl = audioUrl;
                unit.AudioDurationSec = audioDuration;
                unit.MaxPlays = isLsn ? PlacementUnitTiming.LsnMaxPlays : null;
                mod.CurrentDeliveryUnit = unit;
                return unit.Clone();
            }

            mod.CurrentDeliveryUnit = null;
            return ModuleCompleteUnit();
        }

        // ---- Locator phase ----
        switch (moduleName)
        {
            case PlacementModules.LanguageSystems:
            {
                mod.Status = "in_progress";
                var band = mod.Locator.Band;
                var item = bank.LsItems
                    .Where(i => i.Band == band && !mod.UsedItemIds.Contains(i.ItemId) && session.AllowsPack(i.PackId))
                    .OrderBy(i => session.PriorSeenItemIds.Contains(i.ItemId) ? 1 : 0)
                    .ThenBy(i => bank.ExposureOf(i.ItemId))
                    .FirstOrDefault();
                if (item == null) return null;

                mod.UsedItemIds.Add(item.ItemId);
                bank.BumpExposure(item.ItemId);

                var budget = PlacementUnitTiming.ObjectiveBudgetSec(PlacementModules.LanguageSystems, band, 1, null) * mult;
                var unit = NewUnit(new List<PlacementItemPayload> { Payload(item, PlacementModules.LanguageSystems, session.SessionId) }, budget, _clock.GetUtcNow());
                mod.CurrentDeliveryUnit = unit;
                return unit.Clone();
            }
            case PlacementModules.Reading:
            {
                mod.Status = "in_progress";
                var band = mod.Locator.Band;
                var id = SelectStimulusId(
                    bank.RdStimuli.Select(s => (s.StimulusId, s.Band, s.ItemIds, s.PackId)), band, mod.UsedItemIds, bank, session);
                if (id == null) return null;
                var stim = bank.RdStimuli.First(s => s.StimulusId == id);

                foreach (var itemId in stim.ItemIds)
                {
                    mod.UsedItemIds.Add(itemId);
                    bank.BumpExposure(itemId);
                }

                var items = new List<PlacementItemPayload>();
                foreach (var itemId in stim.ItemIds)
                {
                    var it = bank.RdItems.FirstOrDefault(i => i.ItemId == itemId);
                    if (it != null) items.Add(Payload(it, PlacementModules.Reading, session.SessionId));
                }

                var budget = PlacementUnitTiming.ObjectiveBudgetSec(PlacementModules.Reading, band, items.Count, null) * mult;
                var unit = NewUnit(items, budget, _clock.GetUtcNow());
                unit.StimulusId = stim.StimulusId;
                unit.StimulusText = stim.Text;
                unit.StimulusType = stim.StimulusType;
                mod.CurrentDeliveryUnit = unit;
                return unit.Clone();
            }
            case PlacementModules.Listening:
            {
                mod.Status = "in_progress";
                var band = mod.Locator.Band;
                var id = SelectStimulusId(
                    bank.LsnStimuli.Select(s => (s.StimulusId, s.Band, s.ItemIds, s.PackId)), band, mod.UsedItemIds, bank, session, _audio);
                if (id == null) return null;
                var stim = bank.LsnStimuli.First(s => s.StimulusId == id);

                foreach (var itemId in stim.ItemIds)
                {
                    mod.UsedItemIds.Add(itemId);
                    bank.BumpExposure(itemId);
                }

                var items = new List<PlacementItemPayload>();
                foreach (var itemId in stim.ItemIds)
                {
                    var it = bank.LsnItems.FirstOrDefault(i => i.ItemId == itemId);
                    if (it != null) items.Add(Payload(it, PlacementModules.Listening, session.SessionId));
                }

                // The recording this attempt hears: a clip a person listened to and approved, else the shipped one.
                var choice = _audio.ChooseFor(stim.StimulusId, session.SessionId, ListeningAudioDuration(bank, stim.StimulusId));
                var audioDuration = choice.DurationSec;
                var budget = PlacementUnitTiming.ObjectiveBudgetSec(PlacementModules.Listening, band, items.Count, audioDuration) * mult;
                var unit = NewUnit(items, budget, _clock.GetUtcNow());
                unit.StimulusId = stim.StimulusId;
                unit.StimulusText = null; // the script is strictly hidden from the candidate
                unit.StimulusType = "Conversation";
                unit.AudioUrl = "/api/media/audio/" + choice.FileName;
                unit.AudioDurationSec = audioDuration;
                unit.MaxPlays = PlacementUnitTiming.LsnMaxPlays;
                mod.CurrentDeliveryUnit = unit;
                return unit.Clone();
            }
            default:
                return null;
        }
    }

    /// <summary>Session flag recorded when a unit's clock was restarted for a candidate who came back after it ran out.</summary>
    internal const string UnitClockRecoveredFlag = "unit_clock_recovered";

    private const int ConcurrentUpdateAttempts = 6;

    /// <summary>True for the compare-and-swap loss the session store reports when another request of the same
    /// attempt saved the session first.</summary>
    private static bool IsConcurrentUpdate(PlacementEngineException ex) =>
        string.Equals(ex.Kind, "conflict", StringComparison.Ordinal)
        && ex.Message.Contains("concurrently", StringComparison.OrdinalIgnoreCase);

    /// <summary>Runs one load-change-save operation again, from a fresh load, when another request of the same
    /// attempt saved first. The browser reports "audio started" and "play counted" within milliseconds of each
    /// other, and without this the loser was refused and the candidate later could not submit. Only idempotent
    /// operations use it; any other failure is raised at once.</summary>
    private static async Task<T> WithConcurrentRetryAsync<T>(Func<Task<T>> operation, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await operation();
            }
            catch (PlacementEngineException ex) when (attempt < ConcurrentUpdateAttempts && IsConcurrentUpdate(ex))
            {
                await Task.Delay(TimeSpan.FromMilliseconds((30 * attempt) + Random.Shared.Next(0, 40)), ct);
            }
        }
    }

    public Task<PlacementDeliveryUnit?> GetNextUnitAsync(string sessionId, string moduleName, CancellationToken ct) =>
        WithConcurrentRetryAsync(() => GetNextUnitOnceAsync(sessionId, moduleName, ct), ct);

    private async Task<PlacementDeliveryUnit?> GetNextUnitOnceAsync(string sessionId, string moduleName, CancellationToken ct)
    {
        if (!PlacementModules.IsObjective(moduleName))
        {
            throw PlacementEngineException.Invalid("Invalid objective module");
        }
        var loaded = await LoadAsync(sessionId, ct);
        var session = loaded.Session;
        // A module that already finished is never re-opened by a late or repeated start: it answers
        // "module complete" and changes nothing.
        if (session.ObjectiveState(moduleName)?.Status == "complete")
        {
            return ModuleCompleteUnit();
        }

        // A reload, a second tab or another device re-opens the unit that is already delivered and
        // still inside its deadline instead of burning a fresh set of items: the server's active
        // session is the source of truth and the candidate resumes exactly where they were.
        // A unit whose items were already answered is never handed out again (the locator can leave an
        // answered unit as the "current" one when a band runs out of items), so nothing scores twice.
        var openModule = session.ObjectiveState(moduleName);
        var open = openModule?.CurrentDeliveryUnit;
        if (open != null
            && !open.ModuleComplete
            && open.Items.Count > 0
            && !openModule!.Responses.Any(r => open.Items.Any(i => string.Equals(i.ItemId, r.ItemId, StringComparison.Ordinal))))
        {
            var openNow = _clock.GetUtcNow();
            // A unit whose clock has not started (the audio never began, or its start was never acknowledged)
            // cannot have run out of time: it is handed out again unchanged and nothing is skipped.
            if (open.StartedAt == null || IsWithinDeadline(open, openNow))
            {
                return open.Clone();
            }

            // The clock ran out while the candidate was away (a closed page, a lost connection). The unit is
            // never dropped silently: it comes back once with a fresh clock, and the plays already used stay used.
            if (open.Recovered < 1)
            {
                open.Recovered += 1;
                open.StartedAt = null;
                open.DeadlineAt = DeadlineAfter(openNow, open.TimeBudgetSec + PlacementUnitTiming.UnstartedLeadAllowanceSec);
                if (!session.Flags.Contains(UnitClockRecoveredFlag))
                {
                    session.Flags.Add(UnitClockRecoveredFlag);
                }
                session.StateVersion += 1;
                await _store.SaveAsync(session, loaded.Version, ct);
                return open.Clone();
            }

            // A second expiry is an ordinary late answer: recorded as unanswered (never silently dropped),
            // exactly as a late submission is, and the engine moves on to the next unit.
            var unanswered = open.Items
                .Select(i => new PlacementSingleResponse
                {
                    ItemId = i.ItemId,
                    SelectedOptionId = null,
                    ResponseMs = (long)Math.Round(open.TimeBudgetSec * 1000.0),
                    TimedOut = true,
                })
                .ToList();
            var late = await SubmitResponsesOnceAsync(sessionId, unanswered, 0, ct);
            return late.Next;
        }

        var unit = DeliverNextUnit(session, moduleName, _banks.Bank);
        if (unit is { ModuleComplete: false })
        {
            PlacementOpsMetrics.Record(PlacementOpsMetrics.UnitDelivered);
        }
        StampPartTimes(session);
        // The delivery must be persisted before it is handed out: used-item marks live
        // only in the session, so a failed write means the candidate never saw this unit.
        await _store.SaveAsync(session, loaded.Version, ct);
        return unit;
    }

    /// <summary>True while a delivered unit can still be answered (its deadline plus the 3 s grace).
    /// An unparseable deadline counts as open - a unit is never discarded on a formatting doubt.</summary>
    private static bool IsWithinDeadline(PlacementDeliveryUnit unit, DateTimeOffset now)
    {
        if (!DateTimeOffset.TryParse(unit.DeadlineAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var deadline))
        {
            return true;
        }
        return (now - deadline).TotalMilliseconds <= PlacementLimits.GraceWindowMs;
    }

    /// <summary>Stamp when each objective part first started and when it ended (telemetry for the
    /// part start/end timings the closure specification requires). Idempotent.</summary>
    private void StampPartTimes(PlacementSessionState session)
    {
        foreach (var moduleName in new[] { PlacementModules.LanguageSystems, PlacementModules.Reading, PlacementModules.Listening })
        {
            var mod = session.ObjectiveState(moduleName);
            if (mod == null) continue;
            if (mod.StartedAt == null && (mod.Status != "pending" || mod.CurrentDeliveryUnit != null))
            {
                mod.StartedAt = Now();
            }
            if (mod.CompletedAt == null && mod.Status == "complete")
            {
                mod.CompletedAt = Now();
            }
        }
    }

    // ── Submission ───────────────────────────────────────────────────────────

    /// <summary>Raised when a Listening unit is submitted before its audio start reached the server. The facade
    /// turns it into the friendly <c>placement_audio_not_started</c> answer the browser retries.</summary>
    internal const string AudioNotStartedMessage =
        "audio_not_started: the start of this unit's audio has not reached the server yet.";

    public Task<PlacementNextUnitResult> SubmitResponsesAsync(
        string sessionId,
        IReadOnlyList<PlacementSingleResponse> items,
        int replayCount,
        CancellationToken ct) =>
        WithConcurrentRetryAsync(() => SubmitResponsesOnceAsync(sessionId, items, replayCount, ct), ct);

    private async Task<PlacementNextUnitResult> SubmitResponsesOnceAsync(
        string sessionId,
        IReadOnlyList<PlacementSingleResponse> items,
        int replayCount,
        CancellationToken ct)
    {
        if (items.Count == 0)
        {
            throw PlacementEngineException.Invalid("No responses submitted");
        }

        var firstId = items[0].ItemId ?? string.Empty;
        var moduleName = firstId.StartsWith("LSN-", StringComparison.Ordinal) ? PlacementModules.Listening
            : firstId.StartsWith("RD-", StringComparison.Ordinal) ? PlacementModules.Reading
            : PlacementModules.LanguageSystems;

        var loaded = await LoadAsync(sessionId, ct);
        var session = loaded.Session;
        var bank = _banks.Bank;
        var mod = session.ObjectiveState(moduleName)
            ?? throw PlacementEngineException.Invalid("Invalid objective module");

        var nowTs = _clock.GetUtcNow();
        if (!string.IsNullOrEmpty(session.LastResponseTime)
            && DateTimeOffset.TryParse(session.LastResponseTime, CultureInfo.InvariantCulture, DateTimeStyles.None, out var prev)
            && (nowTs - prev).TotalMilliseconds < 750)
        {
            session.Flags.Add("rapid_response_burst");
        }
        session.LastResponseTime = nowTs.ToString("o", CultureInfo.InvariantCulture);
        session.StateVersion += 1;

        // Reject (409) any item that is not part of the currently delivered unit - a stale
        // double-submit racing the module advance must never score against the wrong unit.
        var currentIds = mod.CurrentDeliveryUnit == null
            ? new HashSet<string>(StringComparer.Ordinal)
            : new HashSet<string>(mod.CurrentDeliveryUnit.Items.Select(i => i.ItemId), StringComparer.Ordinal);
        foreach (var r in items)
        {
            if (!currentIds.Contains(r.ItemId))
            {
                throw PlacementEngineException.Conflict(
                    $"Item {r.ItemId} is not part of the currently delivered unit for {moduleName}");
            }
        }

        // Mandatory first play: a Listening unit's audio must have been reported as started
        // (unit/start) before a scored submission is accepted.
        if (mod.CurrentDeliveryUnit != null && mod.CurrentDeliveryUnit.AudioUrl != null && mod.CurrentDeliveryUnit.StartedAt == null)
        {
            if (mod.CurrentDeliveryUnit.PlaysUsed > 0)
            {
                // The audio demonstrably began (a play is recorded) but its start acknowledgement was lost or lost a
                // race with the play report. The recorded play is the proof, so the start is stamped now and the
                // candidate's answers are accepted instead of being refused for a bookkeeping gap.
                MarkUnitStarted(mod.CurrentDeliveryUnit, nowTs, DeadlineAfter);
            }
            else
            {
                throw PlacementEngineException.Invalid(AudioNotStartedMessage);
            }
        }

        foreach (var c in EnemyConflictsFor(bank, mod.UsedItemIds))
        {
            if (!mod.EnemyConflicts.Contains(c)) mod.EnemyConflicts.Add(c);
            if (!session.Flags.Contains(c)) session.Flags.Add(c);
        }

        // Server-side deadline with a 3-second grace window: later arrivals are recorded as
        // omissions (a network stall is not a proficiency signal). The client never decides.
        var deadlineExceeded = false;
        if (mod.CurrentDeliveryUnit != null
            && DateTimeOffset.TryParse(mod.CurrentDeliveryUnit.DeadlineAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var deadline))
        {
            deadlineExceeded = (nowTs - deadline).TotalMilliseconds > PlacementLimits.GraceWindowMs;
        }

        foreach (var r in items)
        {
            if (!bank.RestrictedKeys.TryGetValue(r.ItemId, out var key))
            {
                throw PlacementEngineException.Invalid($"Restricted key not found for item {r.ItemId}");
            }

            var bankItem = bank.FindItem(r.ItemId);
            var permutation = bankItem != null
                ? PlacementObjectiveScoring.ShuffleOptions(bankItem, sessionId).Permutation
                : new List<string>();

            // Past grace: the answer is recorded as omitted (scored incorrect for routing).
            var effectiveSelected = deadlineExceeded ? null : r.SelectedOptionId;
            var scoring = PlacementObjectiveScoring.ScoreResponse(r.ItemId, effectiveSelected, key, r.ResponseMs);
            var record = new PlacementObjectiveResponse
            {
                ResponseId = "resp_" + Guid.NewGuid().ToString("N").Substring(0, 12),
                SessionId = sessionId,
                ItemId = r.ItemId,
                Module = moduleName,
                Band = key.Band,
                Permutation = permutation,
                SelectedOptionId = effectiveSelected,
                Omitted = scoring.Omitted,
                Correct = scoring.Correct,
                ResponseMs = r.ResponseMs,
                ReplayCount = replayCount,
                SubmittedAt = _clock.GetUtcNow().ToString("o", CultureInfo.InvariantCulture),
                Purpose = "adaptive_routing",
                TimedOut = r.TimedOut,
            };
            if (deadlineExceeded)
            {
                record.Omitted = true;
                record.Correct = false;
                record.Purpose = "grace_expired_omission";
            }
            mod.Responses.Add(record);
            mod.CurrentPairScores.Add(scoring.Correct && !deadlineExceeded);
        }

        PlacementDeliveryUnit? next;

        if (mod.ConfirmationActive)
        {
            // ---- §4.2: score into the block counters, not the locator ----
            var stage = mod.ConfirmationStage;
            var n = mod.CurrentPairScores.Count;
            var correct = mod.CurrentPairScores.Count(x => x);
            mod.CurrentPairScores.Clear();
            switch (stage)
            {
                case "lower":
                    mod.LowerCorrect += correct;
                    mod.LowerTotal += n;
                    break;
                case "upper":
                    mod.UpperCorrect += correct;
                    mod.UpperTotal += n;
                    break;
                case "boundary":
                    mod.BoundaryCorrect += correct;
                    mod.BoundaryTotal += n;
                    break;
                case "extension":
                    mod.ExtensionCorrect += correct;
                    mod.ExtensionTotal += n;
                    break;
                case "descent":
                    mod.DescentCorrect += correct;
                    mod.DescentTotal += n;
                    break;
                case "aberrant_recheck":
                    mod.RecheckCorrect += correct;
                    mod.RecheckTotal += n;
                    break;
            }

            if (mod.ConfirmRemaining > 0)
            {
                next = DeliverNextUnit(session, moduleName, bank);
            }
            else
            {
                var nextStage = AdvanceConfirmation(session, moduleName);
                next = nextStage != null ? DeliverNextUnit(session, moduleName, bank) : ModuleCompleteUnit();
            }

            StampPartTimes(session);
            await _store.SaveAsync(session, loaded.Version, ct);
            return new PlacementNextUnitResult { Next = next, StateVersion = session.StateVersion };
        }

        // ---- Locator unit completion ----
        // LS: 2 items per pair (1 when waiting for the tie). RD/LSN: 2 items per testlet.
        bool unitComplete;
        if (moduleName == PlacementModules.LanguageSystems)
        {
            unitComplete = mod.Locator.WaitingTie ? mod.CurrentPairScores.Count > 0 : mod.CurrentPairScores.Count >= 2;
        }
        else
        {
            unitComplete = mod.CurrentPairScores.Count >= 2 || (mod.Locator.WaitingTie && mod.CurrentPairScores.Count > 0);
        }

        if (!unitComplete)
        {
            next = DeliverNextUnit(session, moduleName, bank);
            StampPartTimes(session);
            await _store.SaveAsync(session, loaded.Version, ct);
            return new PlacementNextUnitResult { Next = next, StateVersion = session.StateVersion };
        }

        int scoreVal;
        if (mod.Locator.WaitingTie)
        {
            scoreVal = mod.CurrentPairScores.Count > 0 && mod.CurrentPairScores[0] ? 1 : 0;
        }
        else
        {
            scoreVal = mod.CurrentPairScores.Take(2).Count(x => x);
        }
        mod.CurrentPairScores.Clear();

        var step = PlacementRouting.StepLocator(mod.Locator, scoreVal);
        if (!step.IsBracket)
        {
            next = DeliverNextUnit(session, moduleName, bank);
            StampPartTimes(session);
            await _store.SaveAsync(session, loaded.Version, ct);
            return new PlacementNextUnitResult { Next = next, StateVersion = session.StateVersion };
        }

        // The locator bracket is the START of the confirmation phase, not the outcome.
        mod.Bracket = step.Bracket;
        mod.ConfirmationStage = "lower";
        mod.ConfirmRemaining = ConfirmBlockSize;

        var scorings = mod.Responses.Select(r => new PlacementObjectiveScoring.Scoring
        {
            ItemId = r.ItemId,
            Correct = r.Correct,
            Omitted = r.Omitted,
            ResponseMs = r.ResponseMs,
        }).ToList();
        session.Flags.AddRange(PlacementObjectiveScoring.CheckEffortFlags(scorings));

        next = DeliverNextUnit(session, moduleName, bank);
        StampPartTimes(session);
        await _store.SaveAsync(session, loaded.Version, ct);
        return new PlacementNextUnitResult { Next = next, StateVersion = session.StateVersion };
    }

    // ── Unit start / technical failure ───────────────────────────────────────

    private static bool MarkUnitStarted(PlacementDeliveryUnit unit, DateTimeOffset now, Func<DateTimeOffset, double, string> deadlineAfter)
    {
        if (unit.StartedAt != null) return false;
        unit.StartedAt = now.ToString("o", CultureInfo.InvariantCulture);
        if (unit.TimeBudgetSec > 0.0)
        {
            unit.DeadlineAt = deadlineAfter(now, unit.TimeBudgetSec);
        }
        return true;
    }

    /// <summary>Start the timer on the module's current unit (D-030): idempotent, never
    /// extends an already-started deadline.</summary>
    public Task<PlacementDeliveryUnit> StartUnitAsync(string sessionId, string moduleName, CancellationToken ct) =>
        WithConcurrentRetryAsync(() => StartUnitOnceAsync(sessionId, moduleName, ct), ct);

    private async Task<PlacementDeliveryUnit> StartUnitOnceAsync(string sessionId, string moduleName, CancellationToken ct)
    {
        var loaded = await LoadAsync(sessionId, ct);
        var session = loaded.Session;
        var mod = session.ObjectiveState(moduleName)
            ?? throw PlacementEngineException.Invalid("Invalid objective module");
        var noUnit = PlacementEngineException.NotFound($"No unit is currently delivered for {moduleName}");
        if (mod.Status == "complete") throw noUnit;
        var unit = mod.CurrentDeliveryUnit;
        if (unit == null || unit.ModuleComplete) throw noUnit;

        if (!MarkUnitStarted(unit, _clock.GetUtcNow(), DeadlineAfter))
        {
            return unit.Clone();
        }
        var started = unit.Clone();
        session.StateVersion += 1;
        await _store.SaveAsync(session, loaded.Version, ct);
        return started;
    }

    /// <summary>Records one start of the current unit's audio, so the replay allowance survives a reload. The
    /// client sends the unit key it is playing; a report for a unit that is no longer current is ignored (it
    /// never consumes the next unit's allowance).</summary>
    public Task<PlacementDeliveryUnit> RecordUnitPlayAsync(
        string sessionId, string moduleName, string? unitKey, int? playNumber, CancellationToken ct) =>
        WithConcurrentRetryAsync(() => RecordUnitPlayOnceAsync(sessionId, moduleName, unitKey, playNumber, ct), ct);

    /// <param name="playNumber">The play the browser is reporting (1 = first, 2 = second). When given, the report is
    /// idempotent: a repeated or retried report of the same play never counts twice, and a play whose earlier report
    /// was lost is still counted. Without it the report adds one (older browser builds).</param>
    private async Task<PlacementDeliveryUnit> RecordUnitPlayOnceAsync(
        string sessionId, string moduleName, string? unitKey, int? playNumber, CancellationToken ct)
    {
        var loaded = await LoadAsync(sessionId, ct);
        var session = loaded.Session;
        var mod = session.ObjectiveState(moduleName)
            ?? throw PlacementEngineException.Invalid("Invalid objective module");
        var noUnit = PlacementEngineException.NotFound($"No unit is currently delivered for {moduleName}");
        if (mod.Status == "complete") throw noUnit;
        var unit = mod.CurrentDeliveryUnit;
        if (unit == null || unit.ModuleComplete) throw noUnit;

        var currentKey = string.Join('|', unit.Items.Select(i => i.ItemId));
        if (!string.IsNullOrEmpty(unitKey) && !string.Equals(unitKey, currentKey, StringComparison.Ordinal))
        {
            return unit.Clone();
        }

        var maxPlays = unit.MaxPlays ?? 2;
        var changed = false;

        // Reported audio is proof that playback began, so the unit's clock is stamped here too: a start
        // acknowledgement that was lost can never leave the unit looking as if its audio never played.
        if (MarkUnitStarted(unit, _clock.GetUtcNow(), DeadlineAfter))
        {
            changed = true;
        }

        var wanted = playNumber.HasValue ? Math.Min(Math.Max(playNumber.Value, 1), maxPlays) : unit.PlaysUsed + 1;
        if (wanted > unit.PlaysUsed && unit.PlaysUsed < maxPlays)
        {
            unit.PlaysUsed = wanted;
            changed = true;
        }

        if (!changed)
        {
            return unit.Clone();
        }
        var played = unit.Clone();
        session.StateVersion += 1;
        await _store.SaveAsync(session, loaded.Version, ct);
        return played;
    }

    /// <summary>Record the current unit as a technical exclusion (D-030): nothing is
    /// scored, nothing lands in <c>responses</c>, and the items stay used so they are
    /// never re-served. Returns the report count, or null when there is no current unit.</summary>
    private static int? ExcludeCurrentUnit(PlacementObjectiveState mod, string reason, string reportedAt)
    {
        if (mod.Status == "complete") return null;
        var unit = mod.CurrentDeliveryUnit;
        if (unit == null || unit.ModuleComplete) return null;
        mod.CurrentDeliveryUnit = null;
        if (mod.ConfirmationActive)
        {
            mod.ConfirmRemaining += unit.Items.Count;
        }
        mod.TechnicalExclusions.Add(new PlacementTechnicalExclusion
        {
            ItemIds = unit.Items.Select(i => i.ItemId).ToList(),
            StimulusId = unit.StimulusId,
            Reason = reason,
            ReportedAt = reportedAt,
        });
        return mod.TechnicalExclusions.Count;
    }

    /// <summary>Close a module that cannot collect evidence because of media failures:
    /// no band, no range - an honest insufficient-evidence outcome.</summary>
    private static void FinalizeTechnical(PlacementObjectiveState mod)
    {
        mod.CurrentDeliveryUnit = null;
        mod.CurrentPairScores.Clear();
        mod.ConfirmRemaining = 0;
        mod.Status = "complete";
        mod.ConfirmationStage = "complete";
        mod.Outcome = new PlacementConfirmationOutcome
        {
            Band = null,
            Range = null,
            Notes = new List<string>
            {
                "Technical media problems prevented enough evidence being collected in this module, so no band is reported.",
            },
            Flags = new List<string> { PlacementLimits.TechnicalFlag },
            EvidenceShortfall = true,
            ConfidenceCap = "Low",
        };
    }

    /// <summary>The client could not play the current unit's media (D-030). The unit is
    /// excluded from scoring and a replacement is delivered; the third report in one
    /// module closes it as insufficient evidence instead of looping.</summary>
    public async Task<PlacementNextUnitResult> ReportTechnicalFailureAsync(
        string sessionId,
        string moduleName,
        string reason,
        CancellationToken ct)
    {
        if (!PlacementLimits.TechnicalReasons.Contains(reason))
        {
            throw PlacementEngineException.Invalid("reason must be one of: " + string.Join(", ", PlacementLimits.TechnicalReasons));
        }

        var loaded = await LoadAsync(sessionId, ct);
        var session = loaded.Session;
        var mod = session.ObjectiveState(moduleName)
            ?? throw PlacementEngineException.Invalid("Invalid objective module");

        var reports = ExcludeCurrentUnit(mod, reason, Now());
        if (reports == null)
        {
            throw PlacementEngineException.NotFound($"No unit is currently delivered for {moduleName}");
        }
        _logger.LogWarning(
            "Placement technical media failure: session {SessionId} module {Module} reason {Reason} report {Report}",
            sessionId, moduleName, reason, reports.Value);
        PlacementOpsMetrics.Record(PlacementOpsMetrics.MediaTechnical);

        if (!session.Flags.Contains(PlacementLimits.TechnicalFlag))
        {
            session.Flags.Add(PlacementLimits.TechnicalFlag);
        }
        session.StateVersion += 1;

        PlacementDeliveryUnit? next;
        if (reports.Value >= PlacementLimits.MaxTechnicalReportsPerModule)
        {
            FinalizeTechnical(mod);
            next = ModuleCompleteUnit();
        }
        else
        {
            next = DeliverNextUnit(session, moduleName, _banks.Bank);
            if (next == null)
            {
                // The locator band has nothing left to deliver: close honestly.
                FinalizeTechnical(mod);
                next = ModuleCompleteUnit();
            }
        }

        StampPartTimes(session);
        await _store.SaveAsync(session, loaded.Version, ct);
        return new PlacementNextUnitResult { Next = next, StateVersion = session.StateVersion };
    }

    // ── §4.2 confirmation stage machine ──────────────────────────────────────

    private static Dictionary<string, int> PairResultsFrom(PlacementObjectiveState mod)
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var ev in mod.Locator.Trace)
        {
            if (ev.Kind == "pair") map[ev.Band] = ev.Correct;
        }
        return map;
    }

    private static PlacementBlockEvidence? BlockOrNull(int correct, int total) =>
        total > 0 ? new PlacementBlockEvidence(correct, total) : null;

    private const string NoEvidenceNote =
        "There were not enough items available at this level to confirm a band, so no band is reported.";

    /// <summary>A confirmation block that holds no answered item at all (its band's bank was exhausted or
    /// every item was excluded for technical reasons) is no evidence: the honest outcome is insufficient
    /// evidence, never a band inferred from an empty block and never an item borrowed from another band.</summary>
    private static bool HasEmptyPrimaryBlock(PlacementBlockEvidence lowerEv, PlacementBlockEvidence upperEv) =>
        lowerEv.Size == 0 || upperEv.Size == 0;

    private static PlacementConfirmationOutcome NoEvidenceOutcome() => new()
    {
        Band = null,
        Range = null,
        Notes = new List<string> { NoEvidenceNote },
        Flags = new List<string> { "evidence_shortfall" },
        EvidenceShortfall = true,
        ConfidenceCap = "Low",
    };

    private static PlacementConfirmationOutcome FinalOutcome(
        PlacementObjectiveState mod,
        string l,
        string u,
        PlacementBlockEvidence lowerEv,
        PlacementBlockEvidence upperEv,
        Dictionary<string, int> pairResults)
    {
        if (HasEmptyPrimaryBlock(lowerEv, upperEv))
        {
            return NoEvidenceOutcome();
        }
        return PlacementRouting.EvaluateConfirmation(
            l,
            u,
            lowerEv,
            upperEv,
            pairResults,
            BlockOrNull(mod.BoundaryCorrect, mod.BoundaryTotal),
            BlockOrNull(mod.ExtensionCorrect, mod.ExtensionTotal),
            BlockOrNull(mod.DescentCorrect, mod.DescentTotal),
            BlockOrNull(mod.RecheckCorrect, mod.RecheckTotal),
            mod.ConfirmShortfall);
    }

    /// <summary>Advance the confirmation phase by one stage after a block completes, or
    /// finalise the module outcome. Returns the next stage name, or null when the outcome
    /// is final.</summary>
    private static string? AdvanceConfirmation(PlacementSessionState session, string moduleName)
    {
        var mod = session.ObjectiveState(moduleName);
        if (mod == null) return null;
        var (next, cap) = AdvanceConfirmationState(mod);
        if (cap != null && !session.Flags.Contains("confidence_capped"))
        {
            session.Flags.Add("confidence_capped");
        }
        return next;
    }

    /// <summary>Module-state form of the stage machine, callable when the module's state is
    /// already held (for example when a block's bank is exhausted). Returns the next stage
    /// and the confidence cap of a final outcome.</summary>
    private static (string? Next, string? Cap) AdvanceConfirmationState(PlacementObjectiveState mod)
    {
        if (mod.Bracket == null || mod.Bracket.Length != 2) return (null, null);
        var l = mod.Bracket[0];
        var u = mod.Bracket[1];

        switch (mod.ConfirmationStage)
        {
            case "lower":
                mod.ConfirmationStage = "upper";
                mod.ConfirmRemaining = ConfirmBlockSize;
                return ("upper", null);

            case "upper":
            {
                var lowerEv = new PlacementBlockEvidence(mod.LowerCorrect, mod.LowerTotal);
                var upperEv = new PlacementBlockEvidence(mod.UpperCorrect, mod.UpperTotal);
                var pairResults = PairResultsFrom(mod);

                if (HasEmptyPrimaryBlock(lowerEv, upperEv))
                {
                    // No extra block can rescue an empty primary block: close honestly.
                    var noEvidence = FinalOutcome(mod, l, u, lowerEv, upperEv, pairResults);
                    mod.Outcome = noEvidence;
                    mod.Status = "complete";
                    mod.ConfirmationStage = "complete";
                    return (null, noEvidence.ConfidenceCap);
                }

                var provisional = PlacementRouting.EvaluateConfirmation(
                    l, u, lowerEv, upperEv, pairResults, null, null, null, null, mod.ConfirmShortfall);

                // What extra block, if any, does the evidence need?
                if (provisional.Flags.Contains("aberrant_pattern"))
                {
                    // Non-monotonic: a 2-item recheck, only if not already collected.
                    if (mod.RecheckTotal == 0)
                    {
                        mod.ConfirmationStage = "aberrant_recheck";
                        mod.ConfirmRemaining = AberrantRecheckSize;
                        return ("aberrant_recheck", null);
                    }
                }
                else if (lowerEv.IsStrong && upperEv.IsBorderline)
                {
                    if (mod.BoundaryTotal == 0)
                    {
                        mod.ConfirmationStage = "boundary";
                        mod.ConfirmRemaining = BoundaryBlockSize;
                        return ("boundary", null);
                    }
                }
                else if (lowerEv.IsStrong && upperEv.IsStrong && u != PlacementBands.C2)
                {
                    if (mod.ExtensionTotal == 0 && upperEv.Proportion < 1.0)
                    {
                        mod.ConfirmationStage = "extension";
                        mod.ConfirmRemaining = ExtensionBlockSize;
                        return ("extension", null);
                    }
                }
                else if (!lowerEv.IsStrong && l != PlacementBands.PreA1)
                {
                    // Descent confirmation unless the locator already established the floor (2/2 below).
                    var prev = PlacementBands.Prev(l) ?? PlacementBands.PreA1;
                    var locatorFloor = mod.Locator.Trace.Any(ev => ev.Kind == "pair" && ev.Band == prev && ev.Correct == 2);
                    if (!locatorFloor && mod.DescentTotal == 0)
                    {
                        mod.ConfirmationStage = "descent";
                        mod.ConfirmRemaining = DescentBlockSize;
                        return ("descent", null);
                    }
                }

                var outcome = FinalOutcome(mod, l, u, lowerEv, upperEv, pairResults);
                var cap = outcome.ConfidenceCap;
                mod.Outcome = outcome;
                mod.Status = "complete";
                mod.ConfirmationStage = "complete";
                return (null, cap);
            }

            case "boundary":
            case "extension":
            case "descent":
            case "aberrant_recheck":
            {
                var lowerEv = new PlacementBlockEvidence(mod.LowerCorrect, mod.LowerTotal);
                var upperEv = new PlacementBlockEvidence(mod.UpperCorrect, mod.UpperTotal);
                var outcome = FinalOutcome(mod, l, u, lowerEv, upperEv, PairResultsFrom(mod));
                var cap = outcome.ConfidenceCap;
                mod.Outcome = outcome;
                mod.Status = "complete";
                mod.ConfirmationStage = "complete";
                return (null, cap);
            }

            default:
                return (null, null);
        }
    }
}

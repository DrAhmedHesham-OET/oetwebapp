namespace OetLearner.Api.Services.Placement.Engine;

// Result reports and progress (port of compute_receptive_profile, compute_full_result
// and get_results_status, plus the "still being assessed" state of the async rating).

public sealed partial class PlacementProductiveService
{
    private const string IncompleteModuleNote =
        "This module was not completed - no band can be reported from the evidence collected.";

    private const string TranscriptAccessListeningNote =
        "Listening reported not measured under transcript-access accommodation pathway";

    private const string ProfileInconsistencyFlag = "profile_inconsistency";

    // ── Skill inputs ─────────────────────────────────────────────────────────

    /// <summary>RD/LSN status: no outcome = not measured; an outcome with neither
    /// band nor range (the technical close) = insufficient evidence.</summary>
    private static string ObjectiveSkillStatus(PlacementConfirmationOutcome? outcome)
    {
        if (outcome == null)
        {
            return "not_measured";
        }
        if (outcome.Band == null && outcome.Range == null)
        {
            return "insufficient_evidence";
        }
        return "measured";
    }

    /// <summary>A module that never completed is reported as not measured: a default
    /// band here would fabricate a proficiency claim the candidate never earned.</summary>
    private static PlacementSkillInput ObjectiveSkillInput(
        string skill,
        PlacementConfirmationOutcome? outcome,
        bool notMeasuredByAccommodation)
    {
        var flags = outcome != null ? new List<string>(outcome.Flags) : new List<string>();
        // The confirmation phase could not collect all of its evidence (an exhausted band, a media
        // failure): the report lowers its confidence and says so, in the reason the assembler words.
        if (outcome is { EvidenceShortfall: true } && !flags.Contains("evidence_shortfall"))
        {
            flags.Add("evidence_shortfall");
        }

        if (notMeasuredByAccommodation)
        {
            return new PlacementSkillInput
            {
                Skill = skill,
                Status = "not_measured",
                Band = null,
                Range = null,
                Notes = new List<string> { TranscriptAccessListeningNote },
                Flags = flags,
            };
        }

        return new PlacementSkillInput
        {
            Skill = skill,
            Status = ObjectiveSkillStatus(outcome),
            Band = outcome?.Band,
            Range = outcome?.Range,
            Notes = outcome != null ? new List<string>(outcome.Notes) : new List<string> { IncompleteModuleNote },
            Flags = flags,
        };
    }

    /// <summary>Units excluded from scoring for a media failure, across the three objective parts.</summary>
    private static int TechnicalReplacementCount(PlacementSessionState session) =>
        session.LsState.TechnicalExclusions.Count
        + session.RdState.TechnicalExclusions.Count
        + session.LsnState.TechnicalExclusions.Count;

    private static PlacementSkillInput NotYetCompletedSkill(string skill) => new()
    {
        Skill = skill,
        Status = "not_measured",
        Band = null,
        Range = null,
        Notes = new List<string> { "Productive module not yet completed" },
        Flags = new List<string>(),
    };

    /// <summary>True when a live rating is an honest "could not be assessed" outcome (blank, silent, unreadable, not English):
    /// that response is why a productive skill lacks evidence. A scored rating already counts toward the band, so it never
    /// triggers the note.</summary>
    private static bool HasUnassessedResponse(PlacementProductiveState state)
    {
        foreach (var r in state.Ratings)
        {
            if (r.SupersededBy == null && !r.Usable)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>The skill's notes, led by the "could not be assessed" note when an unassessable response is why the skill is not
    /// measured (leading, so a client that only shows the first note still shows it).</summary>
    private static List<string> WithAssessmentNote(List<string> notes, string status, bool unassessed)
    {
        var result = new List<string>(notes);
        if (unassessed && status != "measured" && !result.Contains(PlacementLimits.NotAssessableNote))
        {
            result.Insert(0, PlacementLimits.NotAssessableNote);
        }
        return result;
    }

    private static PlacementSkillInput ProductiveSkillInput(
        string skill,
        PlacementEvidenceRules.Decision decision,
        PlacementProductiveState state)
    {
        // A submitted task with no rating yet: the skill is still being assessed.
        // Never a band from partial evidence, and never "processing" for a task
        // that was not submitted.
        if (PendingTaskIds(state).Count > 0)
        {
            return new PlacementSkillInput
            {
                Skill = skill,
                Status = "processing",
                Band = null,
                Range = null,
                Notes = new List<string>
                {
                    PendingTaskIds(state).Any(t => IsExhausted(state, t)) ? PlacementLimits.TechnicalNote : PlacementLimits.AssessingNote,
                },
                Flags = new List<string>(),
            };
        }

        return new PlacementSkillInput
        {
            Skill = skill,
            Status = decision.Status,
            Band = decision.Band,
            Range = null,
            Notes = WithAssessmentNote(decision.Notes, decision.Status, HasUnassessedResponse(state)),
            Flags = new List<string>(decision.Flags),
        };
    }

    // ── Language Systems diagnostics ─────────────────────────────────────────

    /// <summary>Construct strengths / weaknesses from the Language Systems answers
    /// (shared by the receptive and the full result).</summary>
    private static (List<string> Strong, List<string> Weak) LsConstructDiagnostics(
        PlacementSessionState session,
        PlacementSeedBank bank)
    {
        var strong = new List<string>();
        var weak = new List<string>();
        foreach (var response in session.LsState.Responses)
        {
            var item = bank.FindItem(response.ItemId);
            if (item == null || string.IsNullOrEmpty(item.Construct))
            {
                continue;
            }
            if (response.Correct)
            {
                if (!strong.Contains(item.Construct))
                {
                    strong.Add(item.Construct);
                }
            }
            else if (!weak.Contains(item.Construct))
            {
                weak.Add(item.Construct);
            }
        }

        // No answered construct is no diagnostic: the lists stay empty rather than being filled with
        // generic examples the candidate never produced evidence for.
        return (strong, weak);
    }

    /// <summary>Grammar / vocabulary breakdown from the answered Language Systems
    /// items: omitted items say nothing about a construct, and technical exclusions
    /// never reach the response list.</summary>
    private static PlacementLanguageSystemsBreakdown LsBreakdown(PlacementSessionState session, PlacementSeedBank bank)
    {
        var answered = new List<(string Construct, bool Correct)>();
        foreach (var response in session.LsState.Responses)
        {
            if (response.Omitted)
            {
                continue;
            }
            var item = bank.FindItem(response.ItemId);
            if (item == null || string.IsNullOrEmpty(item.Construct))
            {
                continue;
            }
            answered.Add((item.Construct, response.Correct));
        }
        return PlacementResultAssembler.LanguageSystemsBreakdown(answered);
    }

    private static PlacementLanguageSystemsDiagnostic BuildLsDiagnostic(PlacementSessionState session, PlacementSeedBank bank)
    {
        var outcome = session.LsState.Outcome;
        var diagnostics = LsConstructDiagnostics(session, bank);
        return new PlacementLanguageSystemsDiagnostic
        {
            Band = outcome?.Band,
            Range = outcome?.Range,
            ConstructsStrong = diagnostics.Strong,
            ConstructsWeak = diagnostics.Weak,
        };
    }

    /// <summary>Attach the breakdown, the generated-at stamp and the additive
    /// sections AFTER bands, headline and confidence are final, so none of them can
    /// move a band. The breakdown is wording-scanned like the rest of the report.</summary>
    private void FinishReport(PlacementResultReport report, PlacementSessionState session, PlacementSeedBank bank)
    {
        var breakdown = LsBreakdown(session, bank);
        PlacementWordingPolicy.ScanCandidateCopy(PlacementJson.Serialize(breakdown));
        report.Diagnostics.LanguageSystemsBreakdown = breakdown;
        report.GeneratedAt = Now();
        PlacementReportEnricher.Enrich(report, session, id => bank.FindItem(id), bank.RulesetVersion);
        report.MethodVersion = ReportMethodVersion(session);
    }

    /// <summary>The assessment method a report is stamped with: the method the attempt started under,
    /// raised to the current one when any live rating was scored under the six-trait rubric (a rescore
    /// of an older attempt), so the stamp always says what the productive evidence was scored with.</summary>
    private static string ReportMethodVersion(PlacementSessionState session)
    {
        foreach (var rating in session.SpkState.Ratings.Concat(session.WrtState.Ratings))
        {
            if (rating.SupersededBy == null && !PlacementMethod.IsLegacy(rating.RubricVersion))
            {
                return PlacementMethod.Version;
            }
        }
        return PlacementMethod.IsLegacy(session.MethodVersion) ? PlacementMethod.LegacyVersion : session.MethodVersion;
    }

    /// <summary>True when the stored report is the candidate's finished full result: both productive
    /// modules submitted in full, every submitted task rated, nothing still processing. A finished result
    /// is returned exactly as stored - re-reading it never re-derives it under newer code or a newer
    /// rubric, so a later recalibration cannot silently rewrite what an old result meant. Only an
    /// explicit staff action (a rescore or a human score) refreshes it.</summary>
    internal static bool IsFinalFullReport(PlacementSessionState session)
    {
        var report = session.ResultReport;
        return report is { Processing: false }
            && PlacementAssessmentService.IsResultProfile(report)
            && !report.Skills.Any(s => s.Status == "processing")
            && PlacementScope.IsDone(session)
            && PendingTaskIds(session.SpkState).Count == 0
            && PendingTaskIds(session.WrtState).Count == 0;
    }

    /// <summary>A skill the attempt did not cover (or never reached): not measured, said plainly, never a level and
    /// never "insufficient evidence", so the candidate knows to take it rather than that it went badly.</summary>
    private static PlacementSkillInput NotAssessedSkill(string skill) => new()
    {
        Skill = skill,
        Status = "not_measured",
        Band = null,
        Range = null,
        Notes = new List<string>
        {
            "Not assessed in this attempt. Take this skill's own test, or the Complete Placement Test, to add it to your profile.",
        },
        Flags = new List<string>(),
    };

    /// <summary>A productive part the candidate never started (skipped, or the attempt was finished without it).</summary>
    private static bool NeverStarted(PlacementProductiveState state) =>
        state.SubmittedTasks.Count == 0 && state.Status != "complete";

    /// <summary>True when two reports differ only by their generated-at stamp.</summary>
    private static bool SameReportContent(PlacementResultReport existing, PlacementResultReport fresh)
    {
        var original = fresh.GeneratedAt;
        try
        {
            fresh.GeneratedAt = existing.GeneratedAt;
            return string.Equals(
                PlacementJson.Serialize(existing),
                PlacementJson.Serialize(fresh),
                StringComparison.Ordinal);
        }
        finally
        {
            fresh.GeneratedAt = original;
        }
    }

    /// <summary>Store the report on the session, rotating the previous one into the
    /// history. A recompute that changes nothing (the result screen polls) writes
    /// nothing, so the history holds real changes only. Returns true when the
    /// session changed.</summary>
    private static bool StoreReport(PlacementSessionState session, PlacementResultReport report, bool otherChanges)
    {
        var existing = session.ResultReport;
        if (existing != null && !otherChanges && SameReportContent(existing, report))
        {
            return false;
        }

        if (existing != null)
        {
            session.PreviousReports.Add(existing);
            while (session.PreviousReports.Count > MaxPreviousReports)
            {
                session.PreviousReports.RemoveAt(0);
            }
        }
        session.ResultReport = report;
        return true;
    }

    // ── Receptive profile ────────────────────────────────────────────────────

    private PlacementResultReport BuildReceptiveReport(PlacementSessionState session, PlacementSeedBank bank)
    {
        var skills = new List<PlacementSkillInput>
        {
            ObjectiveSkillInput("RD", session.RdState.Outcome, false),
            ObjectiveSkillInput("LSN", session.LsnState.Outcome, session.Accommodations.TranscriptAccess),
            NotYetCompletedSkill("SPK"),
            NotYetCompletedSkill("WRT"),
        };

        var report = PlacementResultAssembler.Assemble(new PlacementAssemblyInput
        {
            SessionId = session.SessionId,
            ProfileType = "foundation_receptive",
            Skills = skills,
            LsDiagnostic = BuildLsDiagnostic(session, bank),
            ListenToWrite = null,
            TargetGoal = session.TargetGoal,
            SessionFlags = new List<string>(session.Flags),
            TechnicalReplacements = TechnicalReplacementCount(session),
        });
        FinishReport(report, session, bank);
        return report;
    }

    public async Task<PlacementResultReport> ComputeReceptiveProfileAsync(string sessionId, CancellationToken ct)
    {
        var bank = _banks.Bank;
        var box = new PlacementResultReport?[1];

        await MutateIfAsync(
            sessionId,
            s =>
            {
                var report = BuildReceptiveReport(s, bank);
                box[0] = report;

                // A receptive-only profile never replaces a stored finished result.
                if (PlacementAssessmentService.IsResultProfile(s.ResultReport))
                {
                    return false;
                }
                return StoreReport(s, report, false);
            },
            ct);

        return box[0] ?? throw new InvalidOperationException("The receptive profile was not computed.");
    }

    // ── Full result ──────────────────────────────────────────────────────────

    /// <param name="profileTypeOverride">"partial" for a progress report that is shown but never stored; otherwise the
    /// profile type follows what the attempt covered: "full" only when it covered all four skills.</param>
    private PlacementResultReport BuildFullReport(
        PlacementSessionState session,
        PlacementSeedBank bank,
        out bool mismatch,
        string? profileTypeOverride = null)
    {
        var route = session.ProductiveRoute ?? PlacementRoutes.B1B2;
        var lsOutcome = session.LsState.Outcome;
        var rdOutcome = session.RdState.Outcome;
        var lsnOutcome = session.LsnState.Outcome;

        // Live, usable ratings paired with their bank task.
        var speakingPairs = new List<(PlacementSpeakingTask Task, PlacementProductiveRating Rating)>();
        foreach (var rating in session.SpkState.Ratings)
        {
            if (rating.SupersededBy != null || !rating.Usable)
            {
                continue;
            }
            var task = bank.SpeakingTasks.FirstOrDefault(t => string.Equals(t.TaskId, rating.TaskId, StringComparison.Ordinal));
            if (task != null)
            {
                speakingPairs.Add((task, rating));
            }
        }
        var writingPairs = new List<(PlacementWritingTask Task, PlacementProductiveRating Rating)>();
        foreach (var rating in session.WrtState.Ratings)
        {
            if (rating.SupersededBy != null || !rating.Usable)
            {
                continue;
            }
            var task = bank.WritingTasks.FirstOrDefault(t => string.Equals(t.TaskId, rating.TaskId, StringComparison.Ordinal));
            if (task != null)
            {
                writingPairs.Add((task, rating));
            }
        }

        var speakingDecision = PlacementEvidenceRules.EvaluateSpeaking(speakingPairs, route);
        var writingDecision = PlacementEvidenceRules.EvaluateWriting(writingPairs, route);

        var speakingSkill = ProductiveSkillInput("SPK", speakingDecision, session.SpkState);
        var writingSkill = ProductiveSkillInput("WRT", writingDecision, session.WrtState);

        // A skill the attempt does not cover (a stand-alone test of another skill), or a productive part the candidate
        // never started, is reported as not assessed: never a level, and never mistaken for a poor result.
        var skills = new List<PlacementSkillInput>
        {
            PlacementScope.Includes(session, 2) ? ObjectiveSkillInput("RD", rdOutcome, false) : NotAssessedSkill("RD"),
            PlacementScope.Includes(session, 3)
                ? ObjectiveSkillInput("LSN", lsnOutcome, session.Accommodations.TranscriptAccess)
                : NotAssessedSkill("LSN"),
            PlacementScope.Includes(session, 4) && !NeverStarted(session.SpkState) ? speakingSkill : NotAssessedSkill("SPK"),
            PlacementScope.Includes(session, 5) && !NeverStarted(session.WrtState) ? writingSkill : NotAssessedSkill("WRT"),
        };

        // Productive vs receptive mismatch (engine docs 05 section 2.4): any receptive
        // band two or more bands from any productive band. A skill that is still
        // being assessed has no band yet and cannot take part.
        var receptiveBands = new List<int>();
        AddBandIndex(receptiveBands, rdOutcome?.Band);
        AddBandIndex(receptiveBands, lsnOutcome?.Band);
        AddBandIndex(receptiveBands, lsOutcome?.Band);

        var productiveBands = new List<int>();
        if (speakingSkill.Status != "processing")
        {
            AddBandIndex(productiveBands, speakingDecision.Band);
        }
        if (writingSkill.Status != "processing")
        {
            AddBandIndex(productiveBands, writingDecision.Band);
        }

        mismatch = false;
        foreach (var receptive in receptiveBands)
        {
            foreach (var productive in productiveBands)
            {
                if (Math.Abs(receptive - productive) >= 2)
                {
                    mismatch = true;
                }
            }
        }
        if (mismatch && !session.Flags.Contains(ProfileInconsistencyFlag))
        {
            session.Flags.Add(ProfileInconsistencyFlag);
        }

        var report = PlacementResultAssembler.Assemble(new PlacementAssemblyInput
        {
            SessionId = session.SessionId,
            ProfileType = profileTypeOverride ?? (PlacementScope.CoversAllSkills(session) ? "full" : "skill"),
            Skills = skills,
            LsDiagnostic = BuildLsDiagnostic(session, bank),
            // Reportable only when the real comparison has run; this build has no
            // listen-to-write flow, so it stays absent rather than canned.
            ListenToWrite = null,
            TargetGoal = session.TargetGoal,
            SessionFlags = new List<string>(session.Flags),
            TechnicalReplacements = TechnicalReplacementCount(session),
        });
        FinishReport(report, session, bank);
        return report;
    }

    private static void AddBandIndex(List<int> sink, string? band)
    {
        if (band == null)
        {
            return;
        }
        var index = PlacementBands.Index(band);
        if (index >= 0)
        {
            sink.Add(index);
        }
    }

    /// <param name="refresh">True only for an explicit staff action (rescore, human score): rebuild the
    /// report from the current ratings even when a finished result is already stored. A candidate
    /// reading their result never refreshes it.</param>
    public async Task<PlacementResultReport> ComputeFullResultAsync(string sessionId, CancellationToken ct, bool refresh = false)
    {
        // Restart any rating that was lost with a crashed process before reporting.
        await EnsureRatingsAsync(sessionId, ct);

        var bank = _banks.Bank;
        var box = new PlacementResultReport?[1];

        await MutateIfAsync(
            sessionId,
            s =>
            {
                if (!refresh && IsFinalFullReport(s))
                {
                    box[0] = s.ResultReport;
                    return false;
                }

                var flagsBefore = s.Flags.Count;
                var report = BuildFullReport(s, bank, out _);
                box[0] = report;
                // An attempt that is not finished is never stored as a result: a candidate who left a part undone
                // keeps an open attempt to return to. (A complete attempt that covered every skill is "full".)
                if (report.ProfileType != "full" && !PlacementScope.IsDone(s))
                {
                    // Labelled as progress, so the history is not given a row for an attempt that is still open.
                    report.ProfileType = "partial";
                    return false;
                }
                return StoreReport(s, report, s.Flags.Count != flagsBefore);
            },
            ct);

        return box[0] ?? throw new InvalidOperationException("The full result was not computed.");
    }

    /// <summary>The report "so far" for an attempt that is still open: every skill that has evidence, every other
    /// skill labelled as not assessed, no overall level. It is built fresh on every call and never stored, so reading
    /// it can never finish the attempt or change a stored result.</summary>
    public async Task<PlacementResultReport> ComputeProgressReportAsync(string sessionId, CancellationToken ct)
    {
        var session = await EnsureRatingsAsync(sessionId, ct);
        if (PlacementAssessmentService.IsResultProfile(session.ResultReport) && IsFinalFullReport(session))
        {
            return session.ResultReport!;
        }
        return BuildFullReport(session, _banks.Bank, out _, "partial");
    }

    /// <summary>The candidate finishes a complete attempt with the parts they have done. What is done is reported and
    /// every other skill is labelled as not assessed. Idempotent; a stand-alone test cannot be "finished early" (it has
    /// one part), and a part still being assessed keeps the result "being assessed" until it is rated.</summary>
    public async Task<bool> FinishAttemptAsync(string sessionId, CancellationToken ct)
    {
        var session = await MutateIfAsync(
            sessionId,
            s =>
            {
                if (PlacementEntryModes.IsScoped(s.EntryMode) || s.FinishedEarly)
                {
                    return false;
                }
                s.FinishedEarly = true;
                StampServiceClock(s);
                s.StateVersion += 1;
                return true;
            },
            ct);
        var done = PlacementScope.IsDone(session);
        if (done)
        {
            await FinalizeIfAssessedAsync(sessionId, ct);
        }
        return done;
    }

    // ── Progress ─────────────────────────────────────────────────────────────

    /// <summary>Progress of the automatic assessment. Counts are COMMITTED results only (a validated score or an honest "could
    /// not be assessed" outcome); a queued, running or held task is never counted. The deadline is the persisted server clock.</summary>
    public async Task<PlacementResultStatus> GetResultStatusAsync(string sessionId, CancellationToken ct)
    {
        var session = await EnsureRatingsAsync(sessionId, ct);
        var now = _clock.GetUtcNow();

        var pending = PendingTaskIds(session.SpkState).Count + PendingTaskIds(session.WrtState).Count;
        var retrying = 0;
        var canRetry = false;
        DateTimeOffset? nextRetry = null;
        foreach (var state in new[] { session.SpkState, session.WrtState })
        {
            foreach (var taskId in PendingTaskIds(state))
            {
                if (!state.TaskMeta.TryGetValue(taskId, out var meta))
                {
                    continue;
                }
                if (meta.RatingExhausted)
                {
                    canRetry = true;
                }
                else if (!string.IsNullOrEmpty(meta.NextRatingAttemptAt))
                {
                    retrying++;
                    if (TryParseTime(meta.NextRatingAttemptAt, out var at) && (nextRetry is null || at < nextRetry))
                    {
                        nextRetry = at;
                    }
                }
            }
        }

        var complete = PlacementScope.IsDone(session);
        var skills = new List<PlacementSkillProgress>();
        if (PlacementScope.Includes(session, 4))
        {
            skills.Add(SkillProgress("SPK", session.SpkState));
        }
        if (PlacementScope.Includes(session, 5))
        {
            skills.Add(SkillProgress("WRT", session.WrtState));
        }

        // The service clock: stamped on the session at the final submission. An attempt submitted before the clock existed
        // derives it from its last stored submission, so the same deadline is shown on every read.
        DateTimeOffset? submittedAt = TryParseTime(session.AssessmentSubmittedAt, out var stamped) ? stamped : null;
        DateTimeOffset? dueAt = TryParseTime(session.ResultsDueAt, out var due) ? due : null;
        if (complete && dueAt is null)
        {
            foreach (var meta in session.SpkState.TaskMeta.Values.Concat(session.WrtState.TaskMeta.Values))
            {
                if (TryParseTime(meta.SubmittedAt, out var t) && (submittedAt is null || t > submittedAt))
                {
                    submittedAt = t;
                }
            }
            if (submittedAt is not null)
            {
                dueAt = submittedAt.Value.Add(ResultsTarget);
            }
        }

        return new PlacementResultStatus
        {
            SessionId = sessionId,
            // Every part of the attempt was submitted in full (for a complete test: both productive modules after
            // the objective parts; for a stand-alone test: its one part), or the candidate chose to finish early.
            Complete = complete,
            // True when no submitted task is still waiting for its rating.
            Assessed = pending == 0,
            SpeakingRatings = CommittedCount(session.SpkState),
            WritingRatings = CommittedCount(session.WrtState),
            SpeakingSubmitted = session.SpkState.SubmittedTasks.Count,
            WritingSubmitted = session.WrtState.SubmittedTasks.Count,
            PendingAssessment = pending,
            Retrying = retrying,
            NextRetryAt = nextRetry?.ToString("o", System.Globalization.CultureInfo.InvariantCulture),
            ServerNow = now.ToString("o", System.Globalization.CultureInfo.InvariantCulture),
            SubmittedAt = submittedAt?.ToString("o", System.Globalization.CultureInfo.InvariantCulture),
            ResultsDueAt = dueAt?.ToString("o", System.Globalization.CultureInfo.InvariantCulture),
            TargetMinutes = (int)Math.Round(ResultsTarget.TotalMinutes),
            Delayed = complete && pending > 0 && dueAt is not null && now > dueAt,
            CanRetry = canRetry,
            Skills = skills,
        };
    }

    /// <summary>Live ratings that are real results: a stored placeholder of the retired review step is not one.</summary>
    private static int CommittedCount(PlacementProductiveState state) =>
        state.Ratings.Count(r => r.SupersededBy == null && !IsLegacyReviewRating(r));

    private static PlacementSkillProgress SkillProgress(string skill, PlacementProductiveState state)
    {
        var total = state.SubmittedTasks.Count;
        var committed = Math.Min(CommittedCount(state), total);
        var pendingIds = PendingTaskIds(state);
        string label;
        if (total == 0)
        {
            label = "waiting";
        }
        else if (pendingIds.Count == 0)
        {
            label = "done";
        }
        else if (pendingIds.Any(t => state.TaskMeta.TryGetValue(t, out var m) && (m.RatingExhausted || !string.IsNullOrEmpty(m.NextRatingAttemptAt))))
        {
            label = "retrying";
        }
        else
        {
            label = "assessing";
        }
        return new PlacementSkillProgress { Skill = skill, Total = total, Committed = committed, State = label };
    }
}

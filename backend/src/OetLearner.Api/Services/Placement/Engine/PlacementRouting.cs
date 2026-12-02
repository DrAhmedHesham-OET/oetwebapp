using System.Text;

namespace OetLearner.Api.Services.Placement.Engine;

// ─────────────────────────────────────────────────────────────────────────────
// Pure routing, scoring and evidence rules (no I/O, no clock, no randomness).
// Port of the engine's shared crate: routing.rs, objective_scoring.rs,
// productive_route.rs and evidence_rules.rs. Behaviour is deliberately
// identical; every threshold below is a pre-calibration operational hypothesis
// (seed/routing_ruleset_v2beta.json), not a validated cut score.
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>Result of advancing the §4.1 locator by one scored unit.</summary>
public sealed class PlacementLocatorStep
{
    /// <summary>"next_pair" | "next_tie" | "bracket".</summary>
    public string Kind { get; init; } = "next_pair";

    /// <summary>The band the next pair/tie is drawn from (next_pair / next_tie).</summary>
    public string? Band { get; init; }

    /// <summary>[lower, upper] when <see cref="Kind"/> is "bracket".</summary>
    public string[]? Bracket { get; init; }

    public List<string> Flags { get; init; } = new();

    public bool IsBracket => Kind == "bracket";
}

public static class PlacementRouting
{
    private static PlacementLocatorStep Bracket(string lower, string upper, params string[] flags) => new()
    {
        Kind = "bracket",
        Bracket = new[] { lower, upper },
        Flags = flags.ToList(),
    };

    /// <summary>
    /// Advance the locator by one step. When <c>WaitingTie</c> is false,
    /// <paramref name="c"/> is the pair score out of 2; when true it is the tie
    /// item score out of 1.
    /// </summary>
    public static PlacementLocatorStep StepLocator(PlacementLocatorState state, int c)
    {
        if (state.WaitingTie)
        {
            state.Used += 1;
            state.WaitingTie = false;
            state.Trace.Add(new PlacementLocatorEvent
            {
                Band = state.Band,
                ItemIds = new List<string>(),
                Correct = c,
                Kind = "tie",
            });

            if (c == 1)
            {
                // Tie correct → [band, band + 1]
                if (state.Band == PlacementBands.C1)
                {
                    return Bracket(PlacementBands.C1, PlacementBands.C2, "c2_provisional");
                }
                var nextBand = PlacementBands.Next(state.Band) ?? PlacementBands.C2;
                return Bracket(state.Band, nextBand);
            }

            // Tie incorrect → [band - 1, band]
            if (state.Band == PlacementBands.A1)
            {
                return Bracket(PlacementBands.PreA1, PlacementBands.A1, "preA1_confirmation");
            }
            var prevBand = PlacementBands.Prev(state.Band) ?? PlacementBands.PreA1;
            return Bracket(prevBand, state.Band);
        }

        state.Used += 2;
        state.PairResults[state.Band] = c;
        state.Trace.Add(new PlacementLocatorEvent
        {
            Band = state.Band,
            ItemIds = new List<string>(),
            Correct = c,
            Kind = "pair",
        });

        if (c == 2)
        {
            if (state.Band == PlacementBands.C1 || state.Band == PlacementBands.C2)
            {
                return Bracket(PlacementBands.C1, PlacementBands.C2, "c2_provisional");
            }
            var nextB = PlacementBands.Next(state.Band);
            if (nextB != null)
            {
                if (state.PairResults.TryGetValue(nextB, out var above) && above == 0)
                {
                    // Reversal: came down, now 2/2.
                    return Bracket(state.Band, nextB);
                }
                state.Band = nextB;
                state.Direction = "up";
            }
        }
        else if (c == 0)
        {
            if (state.Band == PlacementBands.A1)
            {
                return Bracket(PlacementBands.PreA1, PlacementBands.A1, "preA1_confirmation");
            }
            var prevB = PlacementBands.Prev(state.Band);
            if (prevB != null)
            {
                if (state.PairResults.TryGetValue(prevB, out var below) && below == 2)
                {
                    // Reversal: came up, now 0/2.
                    return Bracket(prevB, state.Band);
                }
                state.Band = prevB;
                state.Direction = "down";
            }
        }
        else
        {
            // c == 1 → a same-band tie item is required.
            state.WaitingTie = true;
            return new PlacementLocatorStep { Kind = "next_tie", Band = state.Band };
        }

        if (state.Used >= 8)
        {
            var flags = new List<string> { "boundary_confirmation" };
            string lower;
            string upper;
            if (state.Direction == "up")
            {
                lower = PlacementBands.Prev(state.Band) ?? PlacementBands.PreA1;
                upper = state.Band;
            }
            else
            {
                lower = state.Band;
                upper = PlacementBands.Next(state.Band) ?? PlacementBands.C2;
            }
            if (upper == PlacementBands.C2)
            {
                flags.Add("c2_provisional");
            }
            return new PlacementLocatorStep
            {
                Kind = "bracket",
                Bracket = new[] { lower, upper },
                Flags = flags,
            };
        }

        return new PlacementLocatorStep { Kind = "next_pair", Band = state.Band };
    }

    private static PlacementConfirmationOutcome Outcome(
        string? band,
        string[]? range,
        List<string> notes,
        List<string> flags,
        bool evidenceShortfall,
        string? confidenceCap) => new()
    {
        Band = band,
        Range = range,
        Notes = notes,
        Flags = flags,
        EvidenceShortfall = evidenceShortfall,
        ConfidenceCap = confidenceCap,
    };

    /// <summary>
    /// Evaluate the §4.2 adjacent-band confirmation phase (docs/04 §2). Block
    /// arguments are null when that block was never delivered.
    /// </summary>
    public static PlacementConfirmationOutcome EvaluateConfirmation(
        string lowerBand,
        string upperBand,
        PlacementBlockEvidence lower,
        PlacementBlockEvidence upper,
        IReadOnlyDictionary<string, int> pairResults,
        PlacementBlockEvidence? boundary,
        PlacementBlockEvidence? extension,
        PlacementBlockEvidence? descent,
        PlacementBlockEvidence? aberrantRecheck,
        bool evidenceShortfall)
    {
        var l = lowerBand;
        var u = upperBand;
        var notes = new List<string>();
        var flags = new List<string>();
        string? confidenceCap = null;

        var cl = lower.Correct;
        var cu = upper.Correct;
        var plStrong = lower.IsStrong;
        var puStrong = upper.IsStrong;
        var puWeak = upper.IsWeak;
        var puBorderline = upper.IsBorderline;

        // 1. Non-monotonic check: cU - cL >= 3.
        if (cu - cl >= 3)
        {
            flags.Add("aberrant_pattern");
            confidenceCap = "Low";

            if (aberrantRecheck != null && aberrantRecheck.Size >= 2 && aberrantRecheck.Proportion >= 0.75)
            {
                notes.Add("upper possible; non-monotonic pattern");
                return Outcome(l, null, notes, flags, evidenceShortfall, confidenceCap);
            }
            // 1b fallback: an unresolved range, never a guessed band.
            return Outcome(null, new[] { l, u }, notes, flags, evidenceShortfall, confidenceCap);
        }

        // 2. strong(pL) and weak(pU).
        if (plStrong && puWeak)
        {
            notes.Add("upper not supported");
            return Outcome(l, null, notes, flags, evidenceShortfall, confidenceCap);
        }

        // 3. strong(pL) and borderline(pU).
        if (plStrong && puBorderline)
        {
            if (boundary != null)
            {
                if (boundary.Size < 2)
                {
                    notes.Add("upper possible");
                    flags.Add("boundary_unresolved");
                    confidenceCap = "Low";
                    return Outcome(l, null, notes, flags, evidenceShortfall, confidenceCap);
                }

                var threshold = (int)Math.Ceiling(0.75 * boundary.Size);
                if (boundary.Correct >= threshold)
                {
                    return Outcome(u, null, notes, flags, evidenceShortfall, confidenceCap);
                }
                notes.Add("upper possible");
                return Outcome(l, null, notes, flags, evidenceShortfall, confidenceCap);
            }

            notes.Add("upper possible");
            flags.Add("boundary_unresolved");
            confidenceCap = "Low";
            return Outcome(l, null, notes, flags, evidenceShortfall, confidenceCap);
        }

        // 4. strong(pL) and strong(pU).
        if (plStrong && puStrong)
        {
            if (u == PlacementBands.C2)
            {
                notes.Add("provisional C2-level evidence");
                return Outcome(PlacementBands.C2, null, notes, flags, evidenceShortfall, confidenceCap);
            }
            if (extension != null)
            {
                var threshold = (int)Math.Ceiling(0.75 * extension.Size);
                if (extension.Size >= 2 && extension.Correct >= threshold)
                {
                    notes.Add("upper end of band; next band possible");
                    flags.Add("extension_strong");
                }
            }
            return Outcome(u, null, notes, flags, evidenceShortfall, confidenceCap);
        }

        // 5. not strong(pL) (lower < 0.8).
        if (l == PlacementBands.PreA1)
        {
            flags.Add("floor_unresolved");
            confidenceCap = "Low";
            return Outcome(PlacementBands.PreA1, null, notes, flags, evidenceShortfall, confidenceCap);
        }

        var prevBand = PlacementBands.Prev(l) ?? PlacementBands.PreA1;
        if (pairResults.TryGetValue(prevBand, out var prevPair) && prevPair == 2)
        {
            if (lower.Proportion >= 0.6)
            {
                notes.Add("lower possible");
            }
            return Outcome(prevBand, null, notes, flags, evidenceShortfall, confidenceCap);
        }

        if (descent != null)
        {
            if (descent.Size < 2)
            {
                flags.Add("floor_unresolved");
                confidenceCap = "Low";
            }
            else if (descent.IsStrong)
            {
                if (lower.Proportion >= 0.6)
                {
                    notes.Add("lower possible");
                }
            }
            else
            {
                flags.Add("floor_unresolved");
                confidenceCap = "Low";
            }
        }
        else
        {
            flags.Add("floor_unresolved");
            confidenceCap = "Low";
        }

        if (puStrong)
        {
            flags.Add("inconsistent_pattern");
            confidenceCap = "Low";
        }

        return Outcome(prevBand, null, notes, flags, evidenceShortfall, confidenceCap);
    }
}

/// <summary>Objective item scoring, deterministic option order and effort flags.</summary>
public static class PlacementObjectiveScoring
{
    public sealed class Scoring
    {
        public string ItemId { get; init; } = string.Empty;
        public bool Correct { get; init; }
        public bool Omitted { get; init; }
        public long ResponseMs { get; init; }
    }

    public static Scoring ScoreResponse(string itemId, string? selectedOptionId, PlacementRestrictedKey key, long responseMs)
    {
        if (selectedOptionId != null)
        {
            return new Scoring
            {
                ItemId = itemId,
                Correct = selectedOptionId == key.KeyOptionId,
                Omitted = false,
                ResponseMs = responseMs,
            };
        }
        return new Scoring { ItemId = itemId, Correct = false, Omitted = true, ResponseMs = responseMs };
    }

    /// <summary>FNV-1a over both strings' UTF-8 bytes (deterministic RNG seed).</summary>
    private static ulong HashStrings(string s1, string s2)
    {
        ulong h = 0xcbf29ce484222325UL;
        foreach (var b in Encoding.UTF8.GetBytes(s1))
        {
            h ^= b;
            h = unchecked(h * 0x100000001b3UL);
        }
        foreach (var b in Encoding.UTF8.GetBytes(s2))
        {
            h ^= b;
            h = unchecked(h * 0x100000001b3UL);
        }
        return h;
    }

    /// <summary>Deterministic Fisher–Yates shuffle (xorshift64) seeded by session
    /// and item, so the order delivered is the order recorded and re-derivable.</summary>
    public static (List<PlacementOption> Options, List<string> Permutation) ShuffleOptions(
        PlacementObjectiveItem item,
        string sessionId)
    {
        var rng = HashStrings(sessionId, item.ItemId);
        if (rng == 0)
        {
            rng = 0x853c49e6748fea9bUL;
        }

        var options = item.Options
            .Select(o => new PlacementOption { OptionId = o.OptionId, Text = o.Text })
            .ToList();
        var n = options.Count;
        for (var i = n - 1; i >= 1; i--)
        {
            unchecked
            {
                rng ^= rng << 13;
                rng ^= rng >> 7;
                rng ^= rng << 17;
            }
            var j = (int)(rng % (ulong)(i + 1));
            (options[i], options[j]) = (options[j], options[i]);
        }

        var permutation = options.Select(o => o.OptionId).ToList();
        return (options, permutation);
    }

    /// <summary>Effort flags from a module's response sequence.</summary>
    public static List<string> CheckEffortFlags(IReadOnlyList<Scoring> responses)
    {
        var flags = new List<string>();

        // 3 or more omissions in a module.
        if (responses.Count(r => r.Omitted) >= 3)
        {
            flags.Add("effort_omissions");
        }

        // 5 or more consecutive answers faster than 1.5 s.
        var rapidStreak = 0;
        var hasRapid = false;
        foreach (var r in responses)
        {
            if (r.ResponseMs < 1500)
            {
                rapidStreak++;
                if (rapidStreak >= 5)
                {
                    hasRapid = true;
                    break;
                }
            }
            else
            {
                rapidStreak = 0;
            }
        }
        if (hasRapid)
        {
            flags.Add("effort_rapid");
        }

        return flags;
    }
}

/// <summary>Choose the Speaking/Writing route from the three objective outcomes.</summary>
public static class PlacementProductiveRoutePolicy
{
    public sealed class ModuleOutcome
    {
        public string Module { get; init; } = string.Empty;
        public string? Band { get; init; }
        public string[]? Range { get; init; }
    }

    public sealed class RouteResult
    {
        public string Route { get; init; } = PlacementRoutes.B1B2;
        public bool Lifted { get; init; }
        public bool WideWindow { get; init; }
        public List<string> Basis { get; init; } = new();
        public string? ConfidenceCap { get; init; }
        public List<string> Flags { get; init; } = new();
    }

    private static int? RouteIndexOf(ModuleOutcome outcome)
    {
        var band = outcome.Band ?? (outcome.Range != null && outcome.Range.Length > 0 ? outcome.Range[0] : null);
        if (band == null) return null;
        var idx = PlacementBands.Index(band);
        if (idx < 0) return null;
        return Math.Min(idx, 5);
    }

    public static RouteResult Calculate(IReadOnlyList<ModuleOutcome> outcomes)
    {
        var flags = new List<string>();
        var basis = new List<string>();
        var valid = new List<int>();
        int? ls = null;
        int? rd = null;
        int? lsn = null;

        foreach (var outcome in outcomes)
        {
            var idx = RouteIndexOf(outcome);
            if (idx == null) continue;
            basis.Add($"{outcome.Module}: {idx.Value}");
            valid.Add(idx.Value);
            switch (outcome.Module)
            {
                case "LS": ls = idx; break;
                case "RD": rd = idx; break;
                case "LSN": lsn = idx; break;
            }
        }

        if (valid.Count == 0)
        {
            flags.Add("productive_route_default");
            return new RouteResult
            {
                Route = PlacementRoutes.B1B2,
                Lifted = false,
                WideWindow = false,
                Basis = basis,
                ConfidenceCap = "Low",
                Flags = flags,
            };
        }

        valid.Sort();

        // Median: three → middle; two → lower; one → itself.
        var r = valid.Count == 3 ? valid[1] : valid[0];

        var lifted = false;
        if (ls.HasValue && rd.HasValue && lsn.HasValue && rd.Value > ls.Value && lsn.Value > ls.Value)
        {
            r = Math.Min(Math.Max(r, ls.Value + 1), 5);
            lifted = true;
        }

        var minIdx = valid[0];
        var maxIdx = valid[valid.Count - 1];
        var wideWindow = false;
        string? cap = null;
        if (maxIdx - minIdx >= 2)
        {
            wideWindow = true;
            cap = "Low";
            flags.Add("wide_window");
        }

        return new RouteResult
        {
            Route = PlacementRoutes.FromIndex(r) ?? PlacementRoutes.B1B2,
            Lifted = lifted,
            WideWindow = wideWindow,
            Basis = basis,
            ConfidenceCap = cap,
            Flags = flags,
        };
    }
}

/// <summary>Productive evidence rules (docs/05): a measured band needs enough
/// usable, independent ratings; otherwise the skill is honestly unmeasured.</summary>
public static class PlacementEvidenceRules
{
    public sealed class Decision
    {
        /// <summary>"measured" | "insufficient_evidence".</summary>
        public string Status { get; init; } = "insufficient_evidence";
        public string? Band { get; init; }
        public List<string> Notes { get; init; } = new();
        public List<string> Flags { get; init; } = new();
        public string? ConfidenceCap { get; init; }
    }

    private static double TraitMean(IReadOnlyDictionary<string, int> scores, IReadOnlyList<string> traits)
    {
        if (traits.Count == 0) return 0.0;
        double sum = 0.0;
        var count = 0;
        foreach (var t in traits)
        {
            if (scores.TryGetValue(t, out var score))
            {
                sum += score;
                count++;
            }
        }
        return count == 0 ? 0.0 : sum / count;
    }

    private static int Score(IReadOnlyDictionary<string, int> scores, string trait) =>
        scores.TryGetValue(trait, out var v) ? v : 0;

    private static Decision Insufficient(string note, string flag) => new()
    {
        Status = "insufficient_evidence",
        Band = null,
        Notes = new List<string> { note },
        Flags = new List<string> { flag },
        ConfidenceCap = "Low",
    };

    public static Decision EvaluateSpeaking(
        IReadOnlyList<(PlacementSpeakingTask Task, PlacementProductiveRating Rating)> responses,
        string route)
    {
        var notes = new List<string>();
        var flags = new List<string>();
        string? cap = null;

        var spont = responses.Where(p => p.Task.SpontaneousOrInteractive && p.Rating.Usable).ToList();
        if (spont.Count < 3)
        {
            return Insufficient("fewer than 3 usable spontaneous responses", "insufficient_spontaneous_speech");
        }

        // Method 2.1.0-beta adds coherence to the spontaneous mean. A rating scored under the
        // five-trait rubric has no coherence entry; TraitMean skips an absent trait, so it is
        // read exactly as it always was.
        string[] defaultTraits = { "intelligibility", "fluency", "grammar", "vocabulary", "coherence", "communication" };
        string[] orTraits = { "intelligibility", "fluency" };
        string[] srTraits = { "intelligibility", "fluency", "communication" };

        var lowerMeans = new List<double>();
        var upperMeans = new List<double>();
        var commAtLeast3Lower = 0;
        var upperCoreMinAtLeast2 = true;
        var independentUpperMeets = new HashSet<string>();

        foreach (var (task, rating) in spont)
        {
            var traits = task.TaskType switch
            {
                "oral_reading" => orTraits,
                "sentence_reconstruction" => srTraits,
                _ => defaultTraits,
            };

            var meanLower = TraitMean(rating.AtLower, traits);
            var meanUpper = TraitMean(rating.AtUpper, traits);
            lowerMeans.Add(meanLower);
            upperMeans.Add(meanUpper);

            if (Score(rating.AtLower, "communication") >= 3)
            {
                commAtLeast3Lower++;
            }

            var g = Score(rating.AtUpper, "grammar");
            var v = Score(rating.AtUpper, "vocabulary");
            var c = Score(rating.AtUpper, "communication");
            if (g < 2 || v < 2 || c < 2)
            {
                upperCoreMinAtLeast2 = false;
            }

            if (meanUpper >= 3.0)
            {
                // INT1 and INT2 share one task group (independence).
                independentUpperMeets.Add(task.TaskGroup);
            }
        }

        var meanSpontLower = lowerMeans.Sum() / lowerMeans.Count;
        var meanSpontUpper = upperMeans.Sum() / upperMeans.Count;

        var lowerMeets = meanSpontLower >= 2.75 && commAtLeast3Lower >= 2;
        var upperMeets = meanSpontUpper >= 3.0 && upperCoreMinAtLeast2 && independentUpperMeets.Count >= 2;

        if (upperMeets && lowerMeets)
        {
            return new Decision { Status = "measured", Band = PlacementRoutes.UpperBand(route), Notes = notes, Flags = flags, ConfidenceCap = cap };
        }
        if (lowerMeets)
        {
            return new Decision { Status = "measured", Band = PlacementRoutes.LowerBand(route), Notes = notes, Flags = flags, ConfidenceCap = cap };
        }

        // Below-route check.
        if (spont.Count >= 3 && meanSpontLower >= 1.75)
        {
            var prev = PlacementBands.Prev(PlacementRoutes.LowerBand(route)) ?? PlacementBands.PreA1;
            notes.Add("below_route");
            flags.Add("below_route");
            cap = "Low";
            return new Decision { Status = "measured", Band = prev, Notes = notes, Flags = flags, ConfidenceCap = cap };
        }

        // Enough usable spontaneous responses were rated and all of them are weak: that is a measured result at the floor
        // (owner brief 2 Dec 2026: every valid response is assessed, a weak one is never "insufficient evidence").
        notes.Add("below_route");
        flags.Add("below_route");
        return new Decision { Status = "measured", Band = PlacementBands.PreA1, Notes = notes, Flags = flags, ConfidenceCap = "Low" };
    }

    public static Decision EvaluateWriting(
        IReadOnlyList<(PlacementWritingTask Task, PlacementProductiveRating Rating)> responses,
        string route)
    {
        var notes = new List<string>();
        var flags = new List<string>();
        string? cap = null;

        var scored = responses.Where(p => p.Task.ScoredInWritingLevel && p.Rating.Usable).ToList();
        if (scored.Count < 2)
        {
            return Insufficient("fewer than 2 usable scored writing tasks", "insufficient_writing_evidence");
        }

        // Method 2.1.0-beta scores cohesion and register as traits of their own; a rating scored
        // under the five-trait rubric carries mechanics_register instead. A trait a rating does
        // not carry is skipped by TraitMean, so each rating is averaged over what it was scored on.
        string[] traits = { "task_fulfilment", "organisation", "cohesion", "grammar", "vocabulary", "register", "mechanics_register" };

        var lowerMeetingTasks = 0;
        var upperMeetingTasks = 0;
        var upperCoreOk = true;
        var lowerMeans = new List<double>();

        foreach (var (_, rating) in scored)
        {
            var meanLower = TraitMean(rating.AtLower, traits);
            var meanUpper = TraitMean(rating.AtUpper, traits);
            lowerMeans.Add(meanLower);

            var tfLower = Score(rating.AtLower, "task_fulfilment");
            if (meanLower >= 2.75 && tfLower >= 3)
            {
                lowerMeetingTasks++;
            }
            if (meanUpper >= 3.0)
            {
                upperMeetingTasks++;
            }

            var tfUpper = Score(rating.AtUpper, "task_fulfilment");
            var orgUpper = Score(rating.AtUpper, "organisation");
            if (tfUpper < 2 || orgUpper < 2)
            {
                upperCoreOk = false;
            }
        }

        var lowerMeets = lowerMeetingTasks >= 2;
        var upperMeets = upperMeetingTasks >= 2 && upperCoreOk;

        if (upperMeets && lowerMeets)
        {
            return new Decision { Status = "measured", Band = PlacementRoutes.UpperBand(route), Notes = notes, Flags = flags, ConfidenceCap = cap };
        }
        if (lowerMeets)
        {
            return new Decision { Status = "measured", Band = PlacementRoutes.LowerBand(route), Notes = notes, Flags = flags, ConfidenceCap = cap };
        }

        var meanScoredLower = lowerMeans.Sum() / lowerMeans.Count;
        if (scored.Count >= 2 && meanScoredLower >= 1.75)
        {
            var prev = PlacementBands.Prev(PlacementRoutes.LowerBand(route)) ?? PlacementBands.PreA1;
            notes.Add("below_route");
            flags.Add("below_route");
            cap = "Low";
            return new Decision { Status = "measured", Band = prev, Notes = notes, Flags = flags, ConfidenceCap = cap };
        }

        // Enough usable scored writing was rated and it is weak: a measured result at the floor, never "insufficient evidence".
        notes.Add("below_route");
        flags.Add("below_route");
        return new Decision { Status = "measured", Band = PlacementBands.PreA1, Notes = notes, Flags = flags, ConfidenceCap = "Low" };
    }
}

/// <summary>Per-module timing table (owner production spec 18 Sep 2026 §4,
/// decision D-028). One table feeds both the locator and the confirmation path
/// so a unit's allowance depends only on module, band, size and audio.</summary>
public static class PlacementUnitTiming
{
    public const double LsSecPerItem = 45.0;

    /// <summary>Reading: seconds per two-item testlet by band index (Pre-A1 … C2).</summary>
    public static readonly double[] RdTestletSec = { 75.0, 90.0, 135.0, 165.0, 210.0, 240.0, 270.0 };

    public const double RdMinSec = 45.0;
    public const int LsnMaxPlays = 2;
    public const double LsnSecPerItem = 30.0;
    public const double LsnFixedSec = 15.0;
    public const double LsnMinSec = 90.0;
    public const double LsnUnknownAudioSec = 60.0;

    /// <summary>Added to the deadline of a unit the client has not started, so
    /// load and buffering time is never charged to the candidate.</summary>
    public const double UnstartedLeadAllowanceSec = 120.0;

    public static double ExtraTimeMultiplier(int percent) =>
        1.0 + Math.Min(Math.Max(percent, 0), PlacementAccommodations.MaxExtraTimePercent) / 100.0;

    /// <summary>A unit's allowance in seconds BEFORE the accommodation multiplier.</summary>
    public static double ObjectiveBudgetSec(string module, string band, int nItems, double? audioDurationSec)
    {
        var n = Math.Max(nItems, 1);
        switch (module)
        {
            case "LS":
                return LsSecPerItem * n;
            case "RD":
            {
                var idx = Math.Max(PlacementBands.Index(band), 0);
                return Math.Max(RdTestletSec[idx] * n / 2.0, RdMinSec);
            }
            default:
            {
                var audio = audioDurationSec.HasValue && audioDurationSec.Value > 0.0
                    ? audioDurationSec.Value
                    : LsnUnknownAudioSec;
                return Math.Max(audio * LsnMaxPlays + LsnSecPerItem * n + LsnFixedSec, LsnMinSec);
            }
        }
    }

    private static int RouteScaled(int lo, int hi, string route)
    {
        var idx = Math.Max(PlacementRoutes.Index(route), 0);
        return lo + (hi - lo) * idx / (PlacementRoutes.All.Length - 1);
    }

    /// <summary>Speaking (prep, max speak) seconds by task type, route-adjusted.</summary>
    public static (int Prep, int MaxSpeak) SpeakingSeconds(string taskType, string route)
    {
        var (prep, lo, hi) = taskType switch
        {
            "retell_summarise" or "extended_response" => (30, 45, 90),
            "simulated_interaction" => (10, 30, 45),
            "oral_reading" => (20, 20, 30),
            "sentence_reconstruction" => (10, 20, 30),
            _ => (15, 20, 30),
        };
        return (prep, RouteScaled(lo, hi, route));
    }

    /// <summary>Writing time limit for the three scored task types; null for
    /// the unscored integrated diagnostic (keep the task's own limit).</summary>
    public static int? WritingSeconds(string taskType, string route)
    {
        switch (taskType)
        {
            case "functional_communication": return RouteScaled(300, 420, route);
            case "mediation_synthesis": return RouteScaled(420, 600, route);
            case "extended_response": return RouteScaled(600, 780, route);
            default: return null;
        }
    }
}

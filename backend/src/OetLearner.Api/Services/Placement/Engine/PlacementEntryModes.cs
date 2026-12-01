namespace OetLearner.Api.Services.Placement.Engine;

// One engine, five entry points (final specification 1 Dec 2026, M-01): the Complete Placement Test and four
// stand-alone skill tests. A stand-alone test is the same engine with the same question bank, rubrics and scoring,
// run for one part only; nothing about marking differs. An attempt stored before this existed has no entry mode and
// is a complete attempt.

/// <summary>The five ways a placement attempt can be started.</summary>
public static class PlacementEntryModes
{
    public const string Complete = "complete";
    public const string Listening = "listening";
    public const string Reading = "reading";
    public const string Speaking = "speaking";
    public const string Writing = "writing";

    public static readonly string[] All = { Complete, Listening, Reading, Speaking, Writing };

    /// <summary>A requested mode, or the complete test when none is given. An unknown mode is rejected, not guessed.</summary>
    public static string Normalize(string? requested)
    {
        if (string.IsNullOrWhiteSpace(requested))
        {
            return Complete;
        }
        var value = requested.Trim();
        foreach (var mode in All)
        {
            if (mode.Equals(value, StringComparison.OrdinalIgnoreCase))
            {
                return mode;
            }
        }
        throw PlacementEngineException.Invalid("Choose one of: " + string.Join(", ", All) + ".");
    }

    /// <summary>True for the four stand-alone skill tests.</summary>
    public static bool IsScoped(string? mode) =>
        !string.IsNullOrEmpty(mode) && !string.Equals(mode, Complete, StringComparison.Ordinal);

    /// <summary>Whether a part (1 Language Systems, 2 Reading, 3 Listening, 4 Speaking, 5 Writing) belongs to an attempt
    /// of this mode. A stand-alone test runs exactly one part; the complete test runs all five.</summary>
    public static bool IncludesPart(string? mode, int part) => mode switch
    {
        Listening => part == 3,
        Reading => part == 2,
        Speaking => part == 4,
        Writing => part == 5,
        _ => part >= 1 && part <= 5,
    };
}

/// <summary>What an attempt still has to do, from its entry mode and part statuses.</summary>
public static class PlacementScope
{
    public static bool Includes(PlacementSessionState session, int part) =>
        PlacementEntryModes.IncludesPart(session.EntryMode, part);

    private static string StatusOf(PlacementSessionState session, int part) => part switch
    {
        1 => session.LsState.Status,
        2 => session.RdState.Status,
        3 => session.LsnState.Status,
        4 => session.SpkState.Status,
        5 => session.WrtState.Status,
        _ => "pending",
    };

    /// <summary>The part (1-5) the candidate is on, which is the first part of the attempt that is not complete, or 6
    /// when every part of the attempt is complete.</summary>
    public static int CurrentPart(PlacementSessionState session)
    {
        for (var part = 1; part <= 5; part++)
        {
            if (Includes(session, part) && !string.Equals(StatusOf(session, part), "complete", StringComparison.Ordinal))
            {
                return part;
            }
        }
        return 6;
    }

    /// <summary>True when the attempt has nothing left to do: every part of it is complete, or (complete test only)
    /// the candidate chose to finish with the parts they had done.</summary>
    public static bool IsDone(PlacementSessionState session) =>
        CurrentPart(session) == 6
        || (!PlacementEntryModes.IsScoped(session.EntryMode) && session.FinishedEarly);

    /// <summary>True when the attempt covered all four skills and every part is complete. Only such an attempt can carry an
    /// overall profile; any other attempt reports the skills it covered and labels the rest as not assessed.</summary>
    public static bool CoversAllSkills(PlacementSessionState session) =>
        !PlacementEntryModes.IsScoped(session.EntryMode) && CurrentPart(session) == 6;
}

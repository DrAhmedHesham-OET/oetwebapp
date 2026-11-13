namespace OetLearner.Api.Services.AiCommandCentre.Playground;

/// <summary>The routing decision of Smart mode. <c>RoutingBasis</c> is always "rules": benchmark-driven routing waits for representative evaluation data (MODEL-06).</summary>
public sealed record AiccPgSmartRoute(
    string Complexity, int Score, IReadOnlyList<string> Reasons, string? Provider, string? Model, string? Effort, string ProfileUsed, string RoutingBasis, string Notice)
{
    public bool HasRoute => Provider is not null && Model is not null;
}

/// <summary>
/// The pure half of Smart mode (MODEL-06): rules-based initial routing by task complexity from the profile table the owner set in the Tunables
/// page. A task scores points for its length, its number of constraints, a structured (JSON) result and reasoning keywords; a score of three or more
/// is complex, one or more is standard, otherwise simple. There is no learning and no benchmark here, by design: the rule is exactly what this file
/// and the three profile tunables say.
/// </summary>
public static class AiccPgSmartRouter
{
    public const string Simple = "simple";
    public const string Standard = "standard";
    public const string Complex = "complex";
    public const string Basis = "rules";

    public const string BasisNotice =
        "Smart mode routes by rules only: the task's size, constraints, output type and reasoning keywords pick a profile from the table on the Tunables page. " +
        "Benchmark-driven routing is not available until representative evaluation data exists, so no model is chosen because it 'scored well'.";

    public static (string Complexity, int Score, IReadOnlyList<string> Reasons) Classify(
        string prompt, string? knowledge, string? constraints, string outputType, IReadOnlyList<string> keywords,
        int standardMinChars, int complexMinChars, int constraintLinesLimit)
    {
        var reasons = new List<string>();
        var score = 0;
        var length = prompt.Length + (knowledge?.Length ?? 0) + (constraints?.Length ?? 0);
        if (complexMinChars <= standardMinChars) complexMinChars = standardMinChars + 1;

        if (length >= complexMinChars)
        {
            score += 3;
            reasons.Add($"The input is {length:N0} characters, at or above the complex threshold of {complexMinChars:N0}.");
        }
        else if (length >= standardMinChars)
        {
            score += 1;
            reasons.Add($"The input is {length:N0} characters, at or above the standard threshold of {standardMinChars:N0}.");
        }
        else
        {
            reasons.Add($"The input is short ({length:N0} characters).");
        }

        var constraintLines = string.IsNullOrWhiteSpace(constraints)
            ? 0
            : constraints.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;
        if (constraintLines >= constraintLinesLimit)
        {
            score += 1;
            reasons.Add($"There are {constraintLines} constraint lines (the threshold is {constraintLinesLimit}).");
        }

        if (outputType == "json")
        {
            score += 1;
            reasons.Add("A structured (JSON) result was requested.");
        }

        var haystack = prompt.ToLowerInvariant();
        var matched = keywords.FirstOrDefault(k => k.Length > 0 && haystack.Contains(k.ToLowerInvariant(), StringComparison.Ordinal));
        if (matched is not null)
        {
            score += 2;
            reasons.Add($"The task mentions \"{matched}\", which the rules treat as multi-step reasoning.");
        }

        var complexity = score >= 3 ? Complex : score >= 1 ? Standard : Simple;
        return (complexity, score, reasons);
    }

    /// <summary>Picks the profile for a complexity. A blank profile falls to the nearest configured one, never to a cheaper one than the owner set for a harder task.</summary>
    public static (string? Provider, string? Model, string? Effort, string Used) Resolve(string complexity, string simpleProfile, string standardProfile, string complexProfile)
    {
        var order = complexity switch
        {
            Simple => new[] { (Name: Simple, Value: simpleProfile), (Name: Standard, Value: standardProfile), (Name: Complex, Value: complexProfile) },
            Standard => new[] { (Name: Standard, Value: standardProfile), (Name: Complex, Value: complexProfile), (Name: Simple, Value: simpleProfile) },
            _ => new[] { (Name: Complex, Value: complexProfile), (Name: Standard, Value: standardProfile), (Name: Simple, Value: simpleProfile) },
        };

        foreach (var candidate in order)
        {
            var parsed = ParseProfile(candidate.Value);
            if (parsed is not null) return (parsed.Value.Provider, parsed.Value.Model, parsed.Value.Effort, candidate.Name);
        }

        return (null, null, null, "none");
    }

    /// <summary>Reads "provider|model|effort" (the effort is optional). Returns null when the provider or model is missing.</summary>
    public static (string Provider, string Model, string? Effort)? ParseProfile(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var parts = value.Split('|', StringSplitOptions.TrimEntries);
        if (parts.Length < 2 || parts[0].Length == 0 || parts[1].Length == 0) return null;
        string? effort = parts.Length >= 3 && parts[2].Length > 0 ? parts[2].ToLowerInvariant() : null;
        return (parts[0].ToLowerInvariant(), parts[1], effort);
    }
}

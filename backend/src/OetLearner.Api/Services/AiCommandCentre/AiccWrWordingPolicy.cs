using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre;

/// <summary>Writing release rule (owner handoff, 19 Dec 2026): material clinical or factual findings are blockers, while pure wording suggestions
/// (house-style preferences, British-English style notes and length guides) are surfaced separately and never hold an otherwise clean Writing
/// Factory version. A version whose only open findings are wording suggestions can be approved normally (no override), provided its latest
/// independent review completed without degradation and no blocking finding remains. Speaking keeps its own review verdict rules.</summary>
public static class AiccWrWordingPolicy
{
    private static readonly HashSet<string> WordingCategories = new(StringComparer.OrdinalIgnoreCase) { "house_style", "language", "length_guide" };

    /// <summary>True for a wording suggestion: category house_style, language or length_guide (or a validator issue tagged HOUSE_STYLE), never critical or high.</summary>
    public static bool IsWordingSuggestion(string? severity, string? category, string? explanation)
    {
        if (severity is AiccSeverities.Critical or AiccSeverities.High) return false;
        if (WordingCategories.Contains((category ?? "").Trim())) return true;
        var text = (explanation ?? "").TrimStart();
        return text.StartsWith("[" + Writing.AiccWrConstants.ClassHouseStyle + "]", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True for a low-priority comment that never blocks a clean approval on its own (a wording suggestion or any low finding).</summary>
    public static bool IsAdvisory(string? severity, string? category, string? explanation)
        => severity == AiccSeverities.Low || IsWordingSuggestion(severity, category, explanation);

    /// <summary>True when the finding is a material blocker for a Writing task: critical/high, or medium and not a wording suggestion, or a
    /// never-overridable category.</summary>
    public static bool IsMaterialBlocker(string? severity, string? category, string? explanation)
    {
        if (severity is AiccSeverities.Critical or AiccSeverities.High) return true;
        if (AiccFindingCategories.NeverOverridable.Contains((category ?? "").Trim())) return true;
        return severity == AiccSeverities.Medium && !IsWordingSuggestion(severity, category, explanation);
    }

    /// <summary>True when an open list contains at least one material blocker. Any critical/high, any medium that is not wording, any
    /// never-overridable category.</summary>
    public static bool HasMaterialBlocker(IEnumerable<(string Severity, string Category, string Explanation)> open)
        => open.Any(f => IsMaterialBlocker(f.Severity, f.Category, f.Explanation));

    /// <summary>Clean approval by wording-suggestion only (no override): the version is a reviewed outcome whose latest independent review
    /// completed without degradation, it has open findings, none is a material blocker, and (for a version that is not already a PASS) every
    /// medium-or-higher open finding is a wording suggestion. Pure so the approval status and the approval action can never disagree.</summary>
    public static bool WordingOnlyCleanApproval(string status, bool reviewCompleted, bool reviewDegraded, IEnumerable<(string Severity, string Category, string Explanation)> open)
    {
        if (!reviewCompleted || reviewDegraded) return false;
        if (status is not (AiccAssetStatuses.NeedsRevision or AiccAssetStatuses.Blocked)) return false;
        var list = open.ToList();
        if (list.Count == 0) return false;
        return !HasMaterialBlocker(list);
    }
}

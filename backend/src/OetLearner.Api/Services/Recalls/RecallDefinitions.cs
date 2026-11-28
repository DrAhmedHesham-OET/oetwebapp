using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Recalls;

/// <summary>
/// What a learner is shown as a word's definition (owner decision 28 Nov 2026): a generic filler sentence is not a
/// definition, so it shows as none. The stored text is never changed, so admins still see which words need one.
/// </summary>
public static class RecallDefinitions
{
    /// <summary>The sentence beginnings that mark filler (admin tunable <c>recalls.placeholder_definitions</c>).</summary>
    public static IReadOnlyList<string> PlaceholderStarts()
        => Tunables.RecallPlaceholderDefinitions.Value
            .Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The definition, or an empty string when there is no real one.</summary>
    public static string Visible(string? definition)
    {
        var text = definition?.Trim() ?? string.Empty;
        return PlaceholderStarts().Any(start => text.StartsWith(start, StringComparison.OrdinalIgnoreCase))
            ? string.Empty
            : text;
    }
}

using System.Text.RegularExpressions;

namespace OetLearner.Api.Services.Listening;

/// <summary>
/// Small pure helpers for a Listening answer key (spec LIS-05 / LIS-06).
///
/// <para>
/// The structured key is <c>CorrectAnswerJson</c> (canonical answer) plus <c>AcceptedSynonymsJson</c> (every
/// alternative the paper's printed answer key allows). The explanation text "Printed answer key: a / b, c" is a
/// rendering of those same two fields, not a second source: the audit compares the two so a printed alternative that
/// is missing from the structured list is reported instead of silently ignored at marking time.
/// </para>
/// </summary>
public static class ListeningAnswerKey
{
    public const string PrintedKeyPrefix = "Printed answer key:";

    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));

    /// <summary>
    /// True when an explanation only restates the printed key ("Printed answer key: C"). It adds nothing the learner
    /// cannot already see beside the correct answer, so the review does not present it as an explanation.
    /// </summary>
    public static bool IsPrintedKeyOnly(string? explanation)
    {
        if (string.IsNullOrWhiteSpace(explanation)) return false;
        var trimmed = explanation.Trim();
        return trimmed.StartsWith(PrintedKeyPrefix, StringComparison.OrdinalIgnoreCase)
            && trimmed.IndexOf('\n') < 0;
    }

    /// <summary>Compare form of an answer: whitespace collapsed, trimmed, lower-cased.</summary>
    public static string Normalize(string? value)
        => Whitespace.Replace((value ?? string.Empty).Trim(), " ").ToLowerInvariant();

    /// <summary>
    /// Every answer the printed key lists: the canonical answer first, then its alternatives. The explanation joins
    /// them as "canonical / alt1, alt2", so it is split on the first " / " and then on ", ".
    /// </summary>
    public static IReadOnlyList<string> PrintedTokens(string? explanation)
    {
        if (!IsPrintedKeyOnly(explanation)) return Array.Empty<string>();

        var body = explanation!.Trim()[PrintedKeyPrefix.Length..].Trim();
        if (body.Length == 0) return Array.Empty<string>();

        var tokens = new List<string>();
        var slash = body.IndexOf(" / ", StringComparison.Ordinal);
        if (slash < 0)
        {
            tokens.Add(body);
            return tokens;
        }

        tokens.Add(body[..slash].Trim());
        foreach (var alternative in body[(slash + 3)..].Split(", ", StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = alternative.Trim();
            if (trimmed.Length > 0) tokens.Add(trimmed);
        }

        return tokens;
    }

    /// <summary>Alternatives to the canonical answer, de-duplicated ignoring case, in authored order.</summary>
    public static IReadOnlyList<string> Alternatives(string? canonical, IEnumerable<string> accepted)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var canonicalKey = Normalize(canonical);
        if (canonicalKey.Length > 0) seen.Add(canonicalKey);

        var result = new List<string>();
        foreach (var candidate in accepted)
        {
            var key = Normalize(candidate);
            if (key.Length == 0 || !seen.Add(key)) continue;
            result.Add(candidate.Trim());
        }

        return result;
    }
}

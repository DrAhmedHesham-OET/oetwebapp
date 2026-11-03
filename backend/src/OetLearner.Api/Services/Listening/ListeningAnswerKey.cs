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

    /// <summary>
    /// The printed forms with the stored canonical answer as the anchor. A canonical answer that is itself a slash list
    /// ("Yellow / Jaundiced", "146 / 102") makes the plain split above cut it in the wrong place; when the printed key
    /// starts with the canonical answer, that whole text is the first form and the alternatives follow it.
    /// </summary>
    public static IReadOnlyList<string> PrintedTokens(string? explanation, string? canonical)
    {
        if (!IsPrintedKeyOnly(explanation)) return Array.Empty<string>();

        var body = explanation!.Trim()[PrintedKeyPrefix.Length..].Trim();
        var key = (canonical ?? string.Empty).Trim();
        if (key.Length == 0
            || !body.StartsWith(key, StringComparison.OrdinalIgnoreCase)
            || (body.Length > key.Length && !body[key.Length..].StartsWith(" / ", StringComparison.Ordinal)))
        {
            return PrintedTokens(explanation);
        }

        var tokens = new List<string> { key };
        if (body.Length > key.Length)
        {
            foreach (var alternative in body[(key.Length + 3)..].Split(", ", StringSplitOptions.RemoveEmptyEntries))
            {
                var trimmed = alternative.Trim();
                if (trimmed.Length > 0) tokens.Add(trimmed);
            }
        }

        return tokens;
    }

    /// <summary>
    /// The printed forms no stored answer covers. The explanation joins the alternatives with ", ", so an alternative that
    /// itself holds a comma ("All vital signs blood pressure, chest") arrives in pieces: consecutive pieces that together
    /// spell a stored form (longest first) count as that form. A piece that is part of no stored form is still reported.
    /// </summary>
    public static IReadOnlyList<string> UncoveredPrintedTokens(IReadOnlyList<string> printed, IReadOnlySet<string> storedKeys)
    {
        var uncovered = new List<string>();
        for (var i = 0; i < printed.Count; i++)
        {
            var end = -1;
            for (var j = printed.Count - 1; j >= i && end < 0; j--)
            {
                if (storedKeys.Contains(Normalize(string.Join(", ", printed.Skip(i).Take(j - i + 1))))) end = j;
            }

            if (end < 0) uncovered.Add(printed[i]);
            else i = end;
        }

        return uncovered;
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

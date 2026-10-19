using System.Text.RegularExpressions;
using OetLearner.Api.Contracts;

namespace OetLearner.Api.Services.Speaking;

/// <summary>
/// Two criteria that cite the SAME moment of the transcript as their evidence (owner request 19 Oct 2026, calibration item 14:
/// was one candidate mistake or missed cue effectively penalised under more than one criterion?). <c>SharedQuotes</c> counts
/// quote pairs that are identical once normalised; <c>OverlappingSpans</c> counts quote pairs that point at overlapping text
/// (identical pairs included). <c>BothBelowMax</c> is true when neither criterion received full marks, so the shared moment
/// may have cost both. Heuristic by design: a quote does not say whether it is a strength or a weakness, so this flags where
/// to look, it never proves a double penalty. Numbers and criterion codes only, never a quote or any transcript text.
/// </summary>
public sealed record SpeakingCriterionOverlap(
    string A, string B, int ScoreA, int MaxA, int ScoreB, int MaxB, int SharedQuotes, int OverlappingSpans, bool BothBelowMax);

/// <summary>The stage-by-stage state of one grade the report cannot rebuild from the final scores: the nine scores after the
/// secondary review but before the audio judge replaced Intelligibility, and the evidence overlap in Claude's own grade and in
/// the merged one. Numbers and codes only.</summary>
public sealed record SpeakingGradeStageTrace(
    IReadOnlyDictionary<string, int> AfterReviewScores,
    IReadOnlyList<SpeakingCriterionOverlap> PrimaryOverlap,
    IReadOnlyList<SpeakingCriterionOverlap> FinalOverlap);

internal static class SpeakingEvidenceOverlap
{
    private static readonly string[] Codes =
    [
        "intelligibility", "fluency", "appropriateness", "grammarExpression",
        "relationshipBuilding", "patientPerspective", "structure",
        "informationGathering", "informationGiving",
    ];

    private static readonly Regex NonWord = new(@"[^\p{L}\p{N}]+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static IReadOnlyList<SpeakingCriterionOverlap> Compute(
        IReadOnlyDictionary<string, CriterionScore> criteria, string transcriptText)
    {
        var haystack = Normalise(transcriptText);
        var quotesByCode = new Dictionary<string, List<(string Text, int Start, int End)>>(StringComparer.Ordinal);
        foreach (var code in Codes)
        {
            if (!criteria.TryGetValue(code, out var criterion)) continue;
            var located = new List<(string, int, int)>();
            foreach (var quote in criterion.EvidenceQuotes ?? [])
            {
                var text = Normalise(quote);
                if (text.Length == 0) continue;
                var at = haystack.Length == 0 ? -1 : haystack.IndexOf(text, StringComparison.Ordinal);
                located.Add((text, at, at < 0 ? -1 : at + text.Length));
            }

            quotesByCode[code] = located;
        }

        var overlaps = new List<SpeakingCriterionOverlap>();
        for (var i = 0; i < Codes.Length; i++)
        {
            for (var j = i + 1; j < Codes.Length; j++)
            {
                if (!quotesByCode.TryGetValue(Codes[i], out var left) || !quotesByCode.TryGetValue(Codes[j], out var right)) continue;

                int shared = 0, spans = 0;
                foreach (var a in left)
                {
                    foreach (var b in right)
                    {
                        var identical = string.Equals(a.Text, b.Text, StringComparison.Ordinal);
                        var overlapping = a.Start >= 0 && b.Start >= 0 && a.Start < b.End && b.Start < a.End;
                        if (identical) shared++;
                        if (identical || overlapping) spans++;
                    }
                }

                if (spans == 0) continue;
                var ca = criteria[Codes[i]];
                var cb = criteria[Codes[j]];
                overlaps.Add(new SpeakingCriterionOverlap(
                    Codes[i], Codes[j], ca.Score, ca.MaxScore, cb.Score, cb.MaxScore, shared, spans,
                    ca.Score < ca.MaxScore && cb.Score < cb.MaxScore));
            }
        }

        return overlaps;
    }

    private static string Normalise(string? value)
        => string.IsNullOrWhiteSpace(value) ? string.Empty : NonWord.Replace(value.ToLowerInvariant(), " ").Trim();
}

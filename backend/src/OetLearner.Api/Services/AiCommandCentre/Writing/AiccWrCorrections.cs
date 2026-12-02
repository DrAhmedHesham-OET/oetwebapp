using System.Text.RegularExpressions;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

public sealed record AiccWrCorrectionEdit(string SentenceId, string Before, string After);

/// <summary>A validator finding that has exactly one correct wording, offered as "Apply this correction": a free, exact text replacement in the named
/// model-answer sentences, saved as a NEW draft version (the earlier version and its approval never change).</summary>
public sealed record AiccWrCorrection(string Id, string RuleId, string Label, IReadOnlyList<AiccWrCorrectionEdit> Edits);

/// <summary>The one-click corrections of a Writing version. Only findings with a single exact replacement are offered: the patient's full name after
/// the Re: line (WA-12: title + surname) and an American spelling with a listed British form. Pure: no I/O, no model call.</summary>
public static class AiccWrCorrections
{
    public const string FullNameId = "wa12-full-name";
    public const string SpellingPrefix = "spelling-";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    // A title written just before the matched name ("Mrs Sarah Thompson"): the title stays and only the first (and middle) name goes.
    private static readonly Regex TitleBefore = new(
        @"\b(?:Mr|Mrs|Ms|Miss|Mx|Dr|Master|Prof|Professor)\.?\s+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, Timeout);

    public static IReadOnlyList<AiccWrCorrection> Find(AiccWrContent content)
    {
        var letter = content.ModelAnswer;
        if (letter is null || letter.Sentences.Count == 0) return [];
        var found = new List<AiccWrCorrection>();
        try
        {
            if (FullName(content, letter) is { } wa12) found.Add(wa12);
            found.AddRange(Spelling(letter));
        }
        catch (RegexMatchTimeoutException)
        {
            // A correction that cannot be worked out in time is not offered; the finding itself still shows.
        }

        // One edit may change at most the edit limit's number of sentences (the same limit as a scoped edit).
        return found.Where(c => c.Edits.Count <= AiccWrEditApplier.MaxTargets).ToList();
    }

    private static AiccWrCorrection? FullName(AiccWrContent c, AiccWrLetter letter)
    {
        if (AiccWrAnalyser.FullNamePattern(c) is not { } name) return null;
        var (pattern, first, last) = name;
        var title = (c.Skeleton?.Patient.Title ?? "").Trim();
        if (title.Length == 0)
            title = (c.Skeleton?.Patient.Name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(AiccWrAnalyser.IsNameTitle) ?? "";

        var edits = new List<AiccWrCorrectionEdit>();
        foreach (var s in letter.Sentences)
        {
            var noTitle = false;
            var after = pattern.Replace(s.Text, m =>
            {
                var surname = m.Value[^last.Length..];
                if (TitleBefore.IsMatch(s.Text[..m.Index])) return surname;
                if (title.Length == 0)
                {
                    noTitle = true;
                    return m.Value;
                }

                return title + " " + surname;
            });
            // With no title recorded anywhere there is no single exact wording, so nothing is offered.
            if (noTitle) return null;
            if (!string.Equals(after, s.Text, StringComparison.Ordinal)) edits.Add(new AiccWrCorrectionEdit(s.Id, s.Text, after));
        }

        return edits.Count == 0
            ? null
            : new AiccWrCorrection(FullNameId, "WA-12", $"Replace the full name ({first} {last}) with title and surname", edits);
    }

    private static IEnumerable<AiccWrCorrection> Spelling(AiccWrLetter letter)
    {
        foreach (var rule in AiccWrAnalyser.SpellingRules())
        {
            var edits = new List<AiccWrCorrectionEdit>();
            var exact = true;
            foreach (var s in letter.Sentences)
            {
                var after = rule.Pattern.Replace(s.Text, m =>
                {
                    // Only the word itself or its plural has one exact British form ("colors" -> "colours"); "centered" does not ("centred").
                    var suffix = m.Value[rule.American.Length..];
                    if (suffix.Length > 0 && !string.Equals(suffix, "s", StringComparison.OrdinalIgnoreCase))
                    {
                        exact = false;
                        return m.Value;
                    }

                    var british = char.IsUpper(m.Value[0]) ? char.ToUpperInvariant(rule.British[0]) + rule.British[1..] : rule.British;
                    return british + suffix;
                });
                if (!string.Equals(after, s.Text, StringComparison.Ordinal)) edits.Add(new AiccWrCorrectionEdit(s.Id, s.Text, after));
            }

            if (exact && edits.Count > 0)
                yield return new AiccWrCorrection(SpellingPrefix + rule.American.ToLowerInvariant(), "british-spelling", $"Change '{rule.American}' to '{rule.British}'", edits);
        }
    }
}

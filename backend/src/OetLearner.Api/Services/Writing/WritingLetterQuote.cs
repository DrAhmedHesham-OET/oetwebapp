using System.Text;
using System.Text.RegularExpressions;

namespace OetLearner.Api.Services.Writing;

/// <summary>
/// Is a finding's quoted wording really the candidate's own text? (owner QA report "Writing marking and case-notes accuracy
/// check", 30 Nov 2026, Finding B.) Three Content corrections showed sentences in the "your letter" slot that the candidate
/// never wrote ("He has been advised to immediately stop smoking and reduce his alcohol intake."): they were the grader's
/// own wording of facts the letter left out. The candidate projection uses this to put ONLY letter text in that slot and to
/// label an omission "Missing from your letter" with the sentence to add shown separately.
/// <para>
/// A quote counts as letter text when, ignoring case, spacing, quotation marks and punctuation, it occurs in the letter (an
/// ellipsis splits it into parts that must occur in order). No fuzzy matching: a paraphrase is not the candidate's text.
/// Pure: no I/O, never throws.
/// </para>
/// </summary>
internal static class WritingLetterQuote
{
    private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled;

    private static readonly Regex Ellipsis = new(@"\.{3,}|…|\[\s*\.{3}\s*\]", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex NonAlphanumeric = new(@"[^\p{L}\p{N}]+", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // The message says the LETTER leaves something out (an omission), not that the wording is wrong.
    private static readonly Regex OmissionCue = new(
        @"\b(?:omit(?:s|ted|ting)?|omission|leaves?\s+out|left\s+out|no\s+mention|not\s+mention\w*|fails?\s+to\s+(?:mention|include|state|say|report|give|explain|record|note|tell)"
        + @"|(?:letter|response|candidate|it)\s+(?:does|did)\s+not\s+(?:say|state|mention|include|report|give|explain|record|note|tell|convey|cover|specify|refer)"
        + @"|(?:missing|absent)\s+(?:from|in)\s+(?:the|your)\s+letter|not\s+(?:\w+\s+)?(?:included|mentioned|stated|given|reported|conveyed)\s+(?:in|from)\s+(?:the|your)\s+letter"
        + @"|(?:the|your)\s+letter\s+(?:should|needs?\s+to|must)\s+(?:also\s+)?(?:include|mention|state|say|report))\b",
        Opts);

    /// <summary>
    /// True when <paramref name="quote"/> is the candidate's own wording. With no letter to compare against, a non-empty
    /// quote is kept as it is (nothing is ever hidden on a guess).
    /// </summary>
    internal static bool IsInLetter(string? letter, string? quote)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(quote)) return false;
            if (string.IsNullOrWhiteSpace(letter)) return true;

            var haystack = Plain(letter);
            var at = 0;
            var any = false;
            foreach (var part in Ellipsis.Split(quote))
            {
                var needle = Plain(part);
                if (needle.Length == 0) continue;
                var found = haystack.IndexOf(needle, at, StringComparison.Ordinal);
                if (found < 0) return false;
                // Step back one: the padding space that closes this part may open the next one.
                at = found + needle.Length - 1;
                any = true;
            }

            return any;
        }
        catch (Exception)
        {
            // Never hide a quote because of an internal fault.
            return true;
        }
    }

    /// <summary>True when the explanation says the letter leaves something out.</summary>
    internal static bool IsOmission(string? message)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(message) && OmissionCue.IsMatch(message);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Lower-case letters and digits only, words separated by one space and padded, so a match is whole words.</summary>
    private static string Plain(string text)
    {
        var s = NonAlphanumeric.Replace(text.Normalize(NormalizationForm.FormKC).ToLowerInvariant(), " ").Trim();
        return s.Length == 0 ? string.Empty : " " + s + " ";
    }
}

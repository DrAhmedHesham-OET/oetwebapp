using System.Globalization;
using System.Text;

namespace OetLearner.Api.Services.AiAssistant;

/// <summary>Word-level scoring of a transcript against a known reference text.</summary>
internal static class ComparisonTextMetrics
{
    internal readonly record struct WordErrorResult(double Rate, int ReferenceWords, int Errors);

    /// <summary>
    /// Word error rate: (substitutions + deletions + insertions) / reference words, after a light
    /// normalisation that does not change meaning: case, punctuation (Latin and Arabic), Arabic
    /// diacritics and tatweel, and the alef variants. Numbers are compared as written, so "290" and
    /// "two hundred and ninety" count as an error - which is the honest answer for a score read aloud.
    /// </summary>
    internal static WordErrorResult WordErrorRate(string reference, string hypothesis)
    {
        var r = Tokenise(reference);
        var h = Tokenise(hypothesis);
        if (r.Count == 0) return new WordErrorResult(h.Count == 0 ? 0 : 1, 0, h.Count);

        // Classic edit distance over word tokens, two rolling rows.
        var previous = new int[h.Count + 1];
        var current = new int[h.Count + 1];
        for (var j = 0; j <= h.Count; j++) previous[j] = j;

        for (var i = 1; i <= r.Count; i++)
        {
            current[0] = i;
            for (var j = 1; j <= h.Count; j++)
            {
                var cost = string.Equals(r[i - 1], h[j - 1], StringComparison.Ordinal) ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }

            (previous, current) = (current, previous);
        }

        var errors = previous[h.Count];
        return new WordErrorResult(Math.Round((double)errors / r.Count, 4), r.Count, errors);
    }

    private static List<string> Tokenise(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var raw in (text ?? string.Empty).Normalize(NormalizationForm.FormKC).ToLowerInvariant())
        {
            var ch = raw;
            // Arabic diacritics (fatha ... sukun, superscript alef) and tatweel carry no word identity.
            if (ch is >= 'ً' and <= 'ٟ' or 'ٰ' or 'ـ') continue;
            ch = ch switch
            {
                'أ' or 'إ' or 'آ' => 'ا', // alef variants -> alef
                'ى' => 'ي',                          // alef maksura -> ya
                _ => ch,
            };

            var category = CharUnicodeInfo.GetUnicodeCategory(ch);
            var isPunctuation = category is UnicodeCategory.ConnectorPunctuation
                or UnicodeCategory.DashPunctuation or UnicodeCategory.OpenPunctuation
                or UnicodeCategory.ClosePunctuation or UnicodeCategory.InitialQuotePunctuation
                or UnicodeCategory.FinalQuotePunctuation or UnicodeCategory.OtherPunctuation
                or UnicodeCategory.MathSymbol or UnicodeCategory.CurrencySymbol or UnicodeCategory.ModifierSymbol
                or UnicodeCategory.OtherSymbol;
            sb.Append(isPunctuation ? ' ' : ch);
        }

        return sb.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList();
    }
}

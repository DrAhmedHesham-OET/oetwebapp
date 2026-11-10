using System.Text;
using System.Text.RegularExpressions;

namespace OetLearner.Api.Services.Writing.Paper;

/// <summary>
/// Recognises the PRINTED furniture of an OET answer booklet in a handwriting read (incident 10 Nov 2026,
/// docs/WRITING-PAPER-BOOKLET-INCIDENT-2026-11-10.md): the instruction header ("Please record your answer on this page
/// within the lines provided." / "(Only answers on Page 2 and Page 3 ... will be marked.)"), the booklet title and
/// candidate-number header, page numbers ("2/4", "Page 2 of 4") and the SAMPLE watermark.
///
/// <para>
/// This is the BACKSTOP, never the only protection: the main evidence is provenance (the second read labels every line it
/// sees as handwritten or printed, and the independent photo check confirms the transcript against the photographs).
/// Matching is by word families and tolerant patterns, so a different booklet version ("Page 1 and Page 2" vs
/// "Page 2 and Page 3"), a different page count or an OCR distortion ("Pleaserecord yuor answer") is still recognised.
/// A line the second read says the candidate HANDWROTE is never removed here: it is kept and reported as suspicious, so a
/// candidate who genuinely writes instruction-like words keeps them unless the photo check proves they are printed.
/// </para>
/// Pure and deterministic: no I/O, no AI call.
/// </summary>
public static class WritingPaperBookletFilter
{
    public const string ReasonBooklet = "Printed answer-booklet text (instructions, header, page number or watermark), not the candidate's writing.";
    public const string ReasonPrintedByRead = "The independent read saw this line as printed on the page, not handwritten.";

    /// <summary>One line taken out of a read, with why.</summary>
    public sealed record Removed(string Line, string Family, string Reason);

    /// <param name="Text">The read with booklet text removed (line breaks kept).</param>
    /// <param name="Removed">Every removed line or sentence.</param>
    /// <param name="Suspicious">Booklet-like lines KEPT because the second read says they are handwritten; the photo check decides.</param>
    public sealed record Result(string Text, IReadOnlyList<Removed> Removed, IReadOnlyList<string> Suspicious);

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(2);

    private static Regex Rx(string pattern)
        => new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);

    // "Please record your answer(s) on this page (within the lines provided)." in any version, spacing or bracket style.
    private static readonly Regex RecordAnswer = Rx(
        @"\(?\s*please\s*record\s*(?:your|yuor|you)\s*answers?\b[^.()\n]{0,70}?(?:\.|(?=\()|$)\s*\)?");

    // "(Only answers on Page 1 and Page 2 [within the lines provided] will be marked.)" in any version.
    private static readonly Regex OnlyAnswersMarked = Rx(
        @"\(?\s*only\s*answers?\b[^()\n]{0,110}?\bmarked\b\s*\.?\s*\)?\.?");

    private static readonly Regex AnswerBooklet = Rx(@"\banswer\s*booklet\b|\bwriting\s*sub[\s\-]*test\b|\bcandidate\s*(?:no\.?|number)\b");
    private static readonly Regex OetHeader = Rx(@"^\W*oet\b.{0,60}$");
    // A bare "2/4" is deliberately NOT here: alone on a line it can be the candidate's short date ("3/11"). The second
    // read's printed list removes a printed "2/4" by provenance instead.
    private static readonly Regex PageNumber = Rx(
        @"^\W*(?:page\s*\d{1,2}(?:\s*(?:/|of)\s*\d{1,2})?|\d{1,2}\s*of\s*\d{1,2}|[\-–—]\s*\d{1,2}\s*[\-–—])\W*$");
    private static readonly Regex Watermark = Rx(@"^\W*(?:sample\W*)+$");
    private static readonly Regex OtherFurniture = Rx(
        @"^\W*(?:please\s*turn\s*over|p\.?\s*t\.?\s*o\.?|end\s*of\s*(?:the\s*)?writing\s*sub[\s\-]*test|do\s*not\s*write\s*(?:in|outside|below|above)\b.{0,40}|for\s*(?:official|office|examiner)\s*use\s*only.{0,20}|blank\s*page|this\s*page\s*(?:is\s*)?intentionally\s*(?:left\s*)?blank)\W*$");

    private static readonly string[] RecordFamily = ["please", "record", "your", "answer", "page", "within", "lines", "provided"];
    private static readonly string[] MarkedFamily = ["only", "answers", "page", "within", "lines", "provided", "will", "marked"];

    /// <summary>The booklet family a single line belongs to, or null when it reads as ordinary letter text.</summary>
    public static string? FamilyOf(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        var t = line.Trim();
        try
        {
            if (RecordAnswer.IsMatch(t)) return "instruction";
            if (OnlyAnswersMarked.IsMatch(t)) return "instruction";
            if (Watermark.IsMatch(t)) return "watermark";
            if (PageNumber.IsMatch(t)) return "page_number";
            if (OtherFurniture.IsMatch(t)) return "page_furniture";
            var words = Words(t);
            if (AnswerBooklet.IsMatch(t) && words.Count <= 14) return "booklet_header";
            if (OetHeader.IsMatch(t) && words.Count <= 10 && words.Any(w => w is "writing" or "booklet" or "test")) return "booklet_header";
            // Heavily distorted instruction lines: enough of the instruction's own words, nearly spelled, in a short line.
            if (words.Count <= 18 && FuzzyHits(words, RecordFamily) >= 5 && words.Any(w => Near(w, "record"))) return "instruction";
            if (words.Count <= 22 && FuzzyHits(words, MarkedFamily) >= 5 && words.Any(w => Near(w, "marked"))) return "instruction";
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
        return null;
    }

    /// <summary>True when the text holds printed booklet wording anywhere (a sentence inside a longer line counts).</summary>
    public static bool ContainsBookletText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        try
        {
            if (RecordAnswer.IsMatch(text) || OnlyAnswersMarked.IsMatch(text)) return true;
        }
        catch (RegexMatchTimeoutException)
        {
            return true;
        }
        return text.Replace("\r\n", "\n").Split('\n').Any(l => FamilyOf(l) is not null);
    }

    /// <summary>
    /// Removes printed booklet text from one read of one page.
    /// <paramref name="printedEvidence"/>: lines the second read saw as printed on this page (removed when this read has them).
    /// <paramref name="handwrittenEvidence"/>: lines the second read saw as handwritten (a booklet-like line that matches one is kept and reported).
    /// </summary>
    public static Result Strip(string? text, IReadOnlyCollection<string>? printedEvidence = null, IReadOnlyCollection<string>? handwrittenEvidence = null)
    {
        var removed = new List<Removed>();
        var suspicious = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return new Result(string.Empty, removed, suspicious);

        var printed = (printedEvidence ?? []).Select(Norm).Where(n => n.Length >= 2).ToHashSet(StringComparer.Ordinal);
        var handwritten = (handwrittenEvidence ?? []).Select(Norm).Where(n => n.Length > 0).ToHashSet(StringComparer.Ordinal);
        var kept = new List<string>();

        foreach (var rawLine in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = rawLine;
            var norm = Norm(line);
            if (norm.Length == 0)
            {
                kept.Add(line);
                continue;
            }

            var family = FamilyOf(line);
            var writtenByHand = handwritten.Contains(norm);
            if (family is not null)
            {
                if (writtenByHand && !printed.Contains(norm))
                {
                    suspicious.Add(line.Trim());
                    kept.Add(line);
                    continue;
                }
                // A booklet sentence glued to handwriting on one OCR line: only the printed sentence goes.
                var cut = CutInstructionSentences(line);
                if (family == "instruction" && Norm(cut).Length >= 12)
                {
                    removed.Add(new Removed(line.Trim(), family, ReasonBooklet));
                    kept.Add(cut);
                    continue;
                }
                removed.Add(new Removed(line.Trim(), family, ReasonBooklet));
                continue;
            }

            if (!writtenByHand && printed.Count > 0 && MatchesPrinted(norm, printed))
            {
                removed.Add(new Removed(line.Trim(), "printed", ReasonPrintedByRead));
                continue;
            }
            kept.Add(line);
        }

        var joined = string.Join('\n', kept);
        joined = Regex.Replace(joined, @"\n{3,}", "\n\n", RegexOptions.CultureInvariant, RegexTimeout);
        return new Result(joined.Trim(), removed, suspicious);
    }

    private static string CutInstructionSentences(string line)
    {
        try
        {
            var cut = OnlyAnswersMarked.Replace(RecordAnswer.Replace(line, " "), " ");
            return Regex.Replace(cut, @"[ \t]{2,}", " ", RegexOptions.CultureInvariant, RegexTimeout).Trim();
        }
        catch (RegexMatchTimeoutException)
        {
            return string.Empty;
        }
    }

    private static bool MatchesPrinted(string norm, HashSet<string> printed)
    {
        if (printed.Contains(norm)) return true;
        // OCR spacing and punctuation differ between the two reads: a near-identical printed line is the same line.
        foreach (var p in printed)
        {
            var longer = Math.Max(p.Length, norm.Length);
            if (longer < 8) continue;
            if (Math.Abs(p.Length - norm.Length) > longer / 5) continue;
            if (Levenshtein(p, norm, longer / 6) <= longer / 6) return true;
        }
        return false;
    }

    /// <summary>Lower-case letters and digits only (spaces dropped): the comparison key of a line.</summary>
    public static string Norm(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    private static List<string> Words(string text)
        => Regex.Matches(text.ToLowerInvariant(), @"[a-z]+", RegexOptions.CultureInvariant, RegexTimeout)
            .Select(m => m.Value)
            .ToList();

    private static int FuzzyHits(IReadOnlyList<string> words, IReadOnlyList<string> family)
        => family.Count(f => words.Any(w => Near(w, f)));

    private static bool Near(string word, string target)
        => word == target || (target.Length >= 5 && Math.Abs(word.Length - target.Length) <= 1 && Levenshtein(word, target, 1) <= 1);

    /// <summary>Edit distance with an early exit once it exceeds <paramref name="cap"/>.</summary>
    internal static int Levenshtein(string a, string b, int cap)
    {
        if (a == b) return 0;
        if (a.Length == 0) return b.Length;
        if (b.Length == 0) return a.Length;
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            var rowMin = cur[0];
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
                if (cur[j] < rowMin) rowMin = cur[j];
            }
            if (rowMin > cap) return cap + 1;
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }
}

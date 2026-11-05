using System.Text.RegularExpressions;

namespace OetLearner.Api.Services.Writing;

/// <summary>One page of a case-note PDF as the answer guard sees it.</summary>
/// <param name="Flagged">The page reads as a model answer / sample letter / marking page and is withheld from candidates.</param>
/// <param name="NeedsReview">The page looks answer-like but cannot be removed safely (it also carries task wording, or no
/// earlier page carries the task). It is NOT removed: an admin decides.</param>
/// <param name="Reasons">Machine codes: <c>explicit_marker</c>, <c>letter_shape</c>, <c>letter_prose</c>, <c>no_text</c>, ...</param>
public sealed record WritingCaseNotePageVerdict(
    int PageNumber,
    bool Flagged,
    bool NeedsReview,
    IReadOnlyList<string> Reasons,
    int WordCount,
    string Preview);

/// <summary>
/// P0 content-integrity guard (owner Final Fix Pack, 17 Oct 2026): a candidate's case-note PDF must never carry a model
/// answer, sample letter, marking note or answer key. The Pharmacy "Alistair Monroe" case showed a complete sample letter
/// on page 4 of the question paper during Reading Time. Hiding a page in the viewer is not a fix, so the SERVER withholds
/// the page from every candidate response (see <see cref="WritingCaseNotePdfService"/>).
///
/// Detection is deliberately conservative: a page is only withheld when it is clearly a finished letter or carries an
/// explicit "model answer" style marker, AND an EARLIER page carries the task wording (so a real notes page, or an
/// incoming letter quoted in the notes, is never silently dropped). Anything ambiguous is flagged for an admin to review
/// instead of removed. Pure: no I/O, never throws.
/// </summary>
public static class WritingCaseNoteAnswerGuard
{
    /// <summary>Bump when the rules change: cached candidate copies are keyed on it.</summary>
    public const string DetectorVersion = "case-note-answer-guard.2026-11-05.2";

    private const RegexOptions Opts =
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline | RegexOptions.Compiled;

    // A whole line that is a greeting: anything up to a comma or colon, or, without punctuation ("Dear Ms Seaborn"), only
    // a name-shaped line (capitalised words, a few surname particles, "or"/"and"/"/"), so a notes sentence that happens to
    // start with "Dear" never counts. Case is enforced only on the unpunctuated form.
    private static readonly Regex Salutation = new(
        @"^\s*Dear\s+(?:[^\r\n,:]{1,60}[,:]"
        + @"|(?-i:\p{Lu}[\p{L}.'’/-]*)(?:[ \t]+(?:(?-i:\p{Lu}[\p{L}.'’/-]*|or|and|de|del|der|van|von|la|le|al|el|bin|ibn)|/|&)){0,6})\s*$",
        Opts);

    private static readonly Regex SignOff = new(
        @"^\s*(?:Yours\s+(?:sincerely|faithfully|truly)|Sincerely(?:\s+yours)?|(?:Kind|Best|Warm)\s+(?:regards|wishes))\b",
        Opts);

    private static readonly Regex ExplicitMarker = new(
        @"\b(?:model\s+answers?|sample\s+(?:answer|letter|response)|exemplar(?:\s+(?:answer|letter))?|answer\s+key"
        + @"|marking\s+(?:guide|notes|scheme)|examiner'?s?\s+(?:notes|comments|report)|tutor'?s?\s+(?:comments?|notes?|commentary)"
        + @"|suggested\s+(?:answer|letter)|band\s+[a-e]\s+(?:answer|letter|response))\b",
        Opts);

    private static readonly string[] LetterPhrases =
    [
        "i am writing to", "i would be grateful", "thank you for", "please do not hesitate", "should you have any",
        "should there be any", "i trust this", "kindly do not hesitate", "i look forward", "i am writing regarding",
        "i would appreciate", "please find",
    ];

    // Distinct task-wording signals. A real task page carries most of them; an answer page carries at most one.
    private static readonly Regex[] TaskSignals =
    [
        new(@"\bwriting\s+(?:sub-?test|task)\b", Opts),
        new(@"\busing\s+the\s+information\s+in\s+the\s+case\s+notes\b", Opts),
        new(@"\bwrite\s+a\s+letter\b", Opts),
        new(@"\bin\s+your\s+answer\b", Opts),
        new(@"\bdo\s+not\s+use\s+note\s+form\b|\bexpand\s+the\s+relevant\s+notes\b", Opts),
        new(@"\bcase\s+notes?\b", Opts),
        new(@"\btime\s+allowed\b|\breading\s+time\b", Opts),
        new(@"\bthe\s+body\s+of\s+your\s+letter\b|\bapproximately\s+\d{3}\s*(?:[-–]|to)\s*\d{3}\s+words\b", Opts),
    ];

    /// <summary>A page with this many distinct task signals is the task anchor (only LATER pages may be withheld).</summary>
    private const int AnchorTaskSignals = 2;

    /// <summary>An answer-like page that ALSO carries this much task wording is mixed content: review, never remove.</summary>
    private const int StrongTaskSignals = 3;

    private static readonly Regex DateLine = new(
        @"^\s*\d{1,2}(?:st|nd|rd|th)?\s+[A-Za-z]{3,9}\.?\s+\d{4}\s*$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>Classifies every page of one PDF. <paramref name="pageTexts"/> index 0 is page 1.</summary>
    public static IReadOnlyList<WritingCaseNotePageVerdict> ClassifyPages(IReadOnlyList<string> pageTexts)
    {
        if (pageTexts.Count == 0) return [];

        var raw = new List<(int Number, string Text, int Words, int Task, List<string> Reasons)>(pageTexts.Count);
        for (var i = 0; i < pageTexts.Count; i++)
        {
            var text = pageTexts[i] ?? string.Empty;
            raw.Add((i + 1, text, CountWords(text), TaskSignalCount(text), AnswerReasons(text)));
        }

        // The task anchor: the first page that carries the task wording. Only pages AFTER it may be withheld.
        var anchor = raw.FindIndex(p => p.Task >= AnchorTaskSignals);

        var verdicts = new List<WritingCaseNotePageVerdict>(raw.Count);
        for (var i = 0; i < raw.Count; i++)
        {
            var (number, text, words, task, reasons) = raw[i];
            var finalReasons = new List<string>(reasons);
            var flagged = false;
            var review = false;

            if (words == 0)
            {
                finalReasons.Add("no_text");
            }
            else if (reasons.Count > 0)
            {
                if (task >= StrongTaskSignals)
                {
                    review = true;
                    finalReasons.Add("task_wording_on_page");
                }
                else if (anchor >= 0 && i > anchor)
                {
                    flagged = true;
                }
                else
                {
                    review = true;
                    finalReasons.Add("no_earlier_task_page");
                }
            }

            verdicts.Add(new WritingCaseNotePageVerdict(number, flagged, review, finalReasons, words, Preview(text)));
        }

        return verdicts;
    }

    private static readonly Regex OcrImage = new(@"!\[[^\]]*\]\([^)]*\)", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex OcrLinePrefix = new(
        @"^[ \t]*(?:(?:#{1,6}|>|[-+])[ \t]+)+", RegexOptions.Multiline | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// OCR answers in Markdown ("**Dear Dr Still,**", "# Heading", table pipes, image links). The rules above are anchored on line
    /// starts and ends, so the markup goes before a page is classified. Lines are kept. Pure: no I/O, never throws.
    /// </summary>
    public static string PlainTextFromOcr(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return string.Empty;
        var text = OcrImage.Replace(markdown, " ");
        text = text.Replace("*", string.Empty, StringComparison.Ordinal)
            .Replace("__", string.Empty, StringComparison.Ordinal)
            .Replace("|", " ", StringComparison.Ordinal)
            .Replace("\\", string.Empty, StringComparison.Ordinal);
        return OcrLinePrefix.Replace(text, string.Empty).Trim();
    }

    private static List<string> AnswerReasons(string text)
    {
        var reasons = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return reasons;

        var lower = text.ToLowerInvariant();
        var salutation = Salutation.IsMatch(text);
        var signOff = SignOff.IsMatch(text);
        var phrases = LetterPhrases.Count(p => lower.Contains(p, StringComparison.Ordinal));
        var words = CountWords(text);

        if (ExplicitMarker.IsMatch(text)) reasons.Add("explicit_marker");
        if (salutation && signOff) reasons.Add("letter_shape");
        else if ((salutation || signOff) && phrases >= 2 && words >= 80) reasons.Add("letter_prose");
        return reasons;
    }

    private static int TaskSignalCount(string text)
        => string.IsNullOrWhiteSpace(text) ? 0 : TaskSignals.Count(rx => rx.IsMatch(text));

    private static int CountWords(string text)
        => string.IsNullOrWhiteSpace(text)
            ? 0
            : text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    private static string Preview(string text)
    {
        var flat = Regex.Replace(text ?? string.Empty, @"\s+", " ", RegexOptions.CultureInvariant).Trim();
        return flat.Length <= 110 ? flat : flat[..110] + "...";
    }

    /// <summary>
    /// Stored case-note sentences are the second copy of the notes (candidate DTOs, the grader's source snapshot). When a
    /// whole letter (salutation ... sign-off and the name lines after it) was extracted into them, this returns the
    /// indices to drop; an empty list means nothing leaked. Needs both a salutation and a LATER sign-off with a body in
    /// between, so a single quoted "Dear ..." never removes anything.
    /// </summary>
    public static IReadOnlyList<int> LeakedLineIndices(IReadOnlyList<string> lines)
    {
        var start = -1;
        var end = -1;
        for (var i = 0; i < lines.Count && end < 0; i++)
        {
            var line = lines[i] ?? string.Empty;
            if (start < 0)
            {
                if (Salutation.IsMatch(line)) start = i;
                continue;
            }

            if (SignOff.IsMatch(line) && i - start >= 4) end = i;
        }

        if (start < 0 || end < 0) return [];

        var from = start;
        if (from > 0 && DateLine.IsMatch(lines[from - 1] ?? string.Empty)) from--;
        var to = Math.Min(lines.Count - 1, end + 3);

        var removed = new List<int>(to - from + 1);
        for (var i = from; i <= to; i++) removed.Add(i);
        return removed;
    }

    /// <summary>Drops the leaked letter block from an ordered list of case-note rows; returns the input when nothing leaked.</summary>
    public static IReadOnlyList<T> WithoutLeakedLetter<T>(IReadOnlyList<T> rows, Func<T, string> text)
    {
        if (rows.Count < 5) return rows;
        var leaked = LeakedLineIndices(rows.Select(text).ToList());
        if (leaked.Count == 0) return rows;

        var drop = new HashSet<int>(leaked);
        return rows.Where((_, index) => !drop.Contains(index)).ToList();
    }
}

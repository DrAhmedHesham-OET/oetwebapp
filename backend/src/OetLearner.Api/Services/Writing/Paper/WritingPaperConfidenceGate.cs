using System.Text;
using System.Text.RegularExpressions;

namespace OetLearner.Api.Services.Writing.Paper;

/// <summary>One page as read by the two independent reads. <see cref="Secondary"/> is null when no second read ran.
/// <see cref="SecondaryIncomplete"/>: the provider said the second read stopped before the end of the page.
/// <see cref="PrintedLines"/> / <see cref="HandwrittenLines"/> / <see cref="UncertainLines"/>: the second read's provenance of each
/// line it saw (null when it gave none). <see cref="ExcludedReason"/>: the page is not part of the letter (case notes, a duplicate
/// photo) and is left out of the transcript. <see cref="Order"/>: the page's place in the letter when it differs from upload order.</summary>
public sealed record PaperPageRead(
    int PageNo,
    string? Primary,
    string? Secondary,
    bool SecondaryIncomplete = false,
    IReadOnlyList<string>? PrintedLines = null,
    IReadOnlyList<string>? HandwrittenLines = null,
    IReadOnlyList<string>? UncertainLines = null,
    string? ExcludedReason = null,
    int Order = 0);

/// <summary>A span the gate could not confirm (or a struck-through span kept as evidence).</summary>
public sealed record PaperSpan(int Page, string Kind, string Text, string Reason);

/// <param name="ShortReadPercent">A second read shorter than this share of read 1 counts as incomplete whatever finish reason it
/// reported; 0 turns the check off.</param>
/// <param name="MarkOnSecondRead">A page's transcript is its second read when that read finished the page; read 1 stays as the
/// cross-check and the backup (owner order 5 Nov 2026).</param>
/// <param name="RepeatLimit">A line a read repeats this many times or more is a read that looped: every copy is removed before
/// the reads are compared and counted; 0 turns the check off.</param>
/// <param name="FilterBooklet">Printed answer-booklet text and every line the second read saw as printed are removed from both reads
/// before anything is compared, counted or marked (incident 10 Nov 2026).</param>
public sealed record PaperGateOptions(
    bool SecondReadAvailable,
    int DriftThresholdPercent,
    bool PrimaryFailedEverywhere = false,
    int ShortReadPercent = 0,
    bool MarkOnSecondRead = false,
    int RepeatLimit = 0,
    bool FilterBooklet = false);

/// <param name="SecondReadPages">The pages whose transcript came from the second read.</param>
/// <param name="Excluded">Every span left out of the transcript as not the candidate's writing (printed booklet text, printed lines,
/// a page that is not part of the letter), with why: the audit evidence that printed text never reached the grader.</param>
public sealed record PaperGateResult(
    bool Pass,
    string Transcript,
    IReadOnlyList<PaperSpan> Flags,
    IReadOnlyList<PaperSpan> CrossedOut,
    IReadOnlyList<int> BlankPages,
    double DriftPercent,
    IReadOnlyList<int> SecondReadPages,
    IReadOnlyList<PaperSpan> Excluded);

/// <summary>
/// The handwriting confidence gate (Paper-Based Writing, docs/WRITING-PAPER-BASED.md section 3).
///
/// <para>
/// Pure and deterministic: no I/O, no AI call. It decides whether the transcript of an uploaded
/// handwritten letter may be handed to the existing Writing grader. The rule is "never silently
/// score an uncertain clinical value": every high-risk token (dose with unit, frequency
/// abbreviation, date, negation, bare number) must agree between two independent reads, an
/// illegible marker or an ambiguous strike-through holds the attempt, and ordinary-text drift
/// above the admin threshold holds it too. With only one read available, any high-risk token
/// holds the attempt. A second read that stopped before the end of the page is INCOMPLETE, not a
/// disagreement: the page is flagged <see cref="KindSecondReadIncomplete"/>, it adds nothing to the
/// drift, and read 1's high-risk tokens are reported as unconfirmed rather than contradicted.
/// The gate never rewrites the candidate's words: it only removes
/// non-text OCR artefacts (image placeholders), lines a read repeated in a loop, and struck-through text that read 1 already left out.
/// </para>
/// </summary>
public static class WritingPaperConfidenceGate
{
    public const string OcrVersion = "paper-ocr.2026-11-10.1";

    /// <summary>Candidate-safe wording for any hold.</summary>
    public const string CandidateHoldMessage =
        "We are checking parts of your handwritten letter to ensure an accurate assessment.";

    public const string KindSecondReadIncomplete = "second_read_incomplete";
    public const string KindReadLoop = "read_loop";
    /// <summary>A line whose author is not settled (booklet-like wording the second read saw as handwriting, or a line it could not place): the photo check decides.</summary>
    public const string KindSourceUnconfirmed = "source_unconfirmed";
    /// <summary>A page left out of the letter (case notes, a duplicate photo): the photo check confirms nothing of the letter is on it.</summary>
    public const string KindExcludedPage = "excluded_page";
    public const string KindBookletText = "booklet_text";
    public const string KindPrintedText = "printed_text";

    public const string ReasonSuspiciousHandwriting = "Reads like printed booklet text, but the independent read saw it as handwriting: it is kept and must be confirmed against the photograph.";
    public const string ReasonUncertainOrigin = "The independent read could not tell whether this line is printed or handwritten.";

    // The stored reasons say which way a high-risk token failed; WritingPaperGraderNote reads them (older rows carry the same first two).
    public const string ReasonUnconfirmed = "Found by the handwriting read but not confirmed by the independent read.";
    public const string ReasonIndependentOnly = "Found by the independent read but not by the handwriting read.";
    public const string ReasonBeyondSecondRead = "Found by the handwriting read; the independent read stopped before the end of this page, so it is not confirmed.";

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(2);

    private static Regex Rx(string pattern, RegexOptions extra = RegexOptions.None)
        => new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | extra, RegexTimeout);

    private static readonly Regex DoseUnit = Rx(
        @"(?<![\w.,])(?<n>\d+(?:[.,]\d+)?)\s?(?<u>mcg|µg|ug|mg|kg|ml|iu|units?|mmol|mmhg|bpm|cm|mm|g|l)\b");

    private static readonly Regex DosePercent = Rx(
        @"(?<![\w.,])(?<n>\d+(?:[.,]\d+)?)\s?(?<u>%|°\s?c)");

    private static readonly Regex Frequency = Rx(
        @"\b(?<f>qd|qid|qds|qod|bd|bid|tds|tid|prn|od|os|ou|nocte|mane|stat)\b");

    private static readonly Regex DateNumeric = Rx(
        @"(?<![\w/.-])(?:0?[1-9]|[12]\d|3[01])(?:[/\-](?:0?[1-9]|1[0-2])(?:[/\-]\d{2,4})?|\.(?:0?[1-9]|1[0-2])\.\d{2,4})(?![\w/-])");

    // Blood-pressure style ratios (120/80): judged as one value, never as a dose "80 mmHg" plus an unchecked "120".
    private static readonly Regex Ratio = Rx(
        @"(?<![\w/.,-])(?:[4-9]\d|[1-3]\d{2})/\d{2,3}(?![\w/%-])");

    private static readonly Regex DateWords = Rx(
        @"\b\d{1,2}(?:st|nd|rd|th)?\s+(?:jan|feb|mar|apr|may|jun|jul|aug|sep|sept|oct|nov|dec)[a-z]*\.?(?:\s+\d{2,4})?\b");

    private static readonly Regex Negation = Rx(
        @"\b(?<neg>no|not|nil|denies|denied|without|never|negative|absent)\s+(?<w>[a-z][a-z\-]*)");

    private static readonly Regex BareNumber = Rx(
        @"(?<![\w/.,-])\d+(?:[.,]\d+)?(?![\w/.,%-])");

    // The struck text can itself hold a marker ("[crossed out: [?]]").
    private static readonly Regex CrossedOutMarker = Rx(@"\[\s*crossed[\s\-]*out\s*:?\s*(?<t>(?:[^\[\]]|\[[^\]]*\])*)\]", RegexOptions.Singleline);
    private static readonly Regex StrikeMarkdown = new(@"~~(?<t>[^~]+)~~", RegexOptions.CultureInvariant, RegexTimeout);
    private static readonly Regex IllegibleMarker = Rx(@"\[\s*(?:\?|illegible[^\]]*|unclear[^\]]*)\s*\]");
    private static readonly Regex ImagePlaceholder = new(@"^\s*!\[[^\]]*\]\([^)]*\)\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant, RegexTimeout);
    private static readonly Regex WordToken = new(@"\p{L}+", RegexOptions.CultureInvariant, RegexTimeout);

    private sealed record RiskToken(string Kind, string Norm, string Display);

    public static PaperGateResult Evaluate(IReadOnlyList<PaperPageRead> pages, PaperGateOptions options)
    {
        var flags = new List<PaperSpan>();
        var crossedOut = new List<PaperSpan>();
        var excluded = new List<PaperSpan>();
        var blank = new List<int>();
        var secondReadPages = new List<int>();
        var transcript = new StringBuilder();
        double driftDiff = 0;
        double driftDen = 0;

        foreach (var page in pages.OrderBy(p => p.Order > 0 ? p.Order : p.PageNo).ThenBy(p => p.PageNo))
        {
            if (page.ExcludedReason is { } excludedReason)
            {
                excluded.Add(new PaperSpan(page.PageNo, KindExcludedPage, string.Empty, excludedReason));
                flags.Add(new PaperSpan(page.PageNo, KindExcludedPage, string.Empty,
                    excludedReason + " It was left out of the letter; the photo check must confirm none of the letter is on it."));
                continue;
            }

            var primaryText = Clean(page.Primary);
            var secondaryText = Clean(page.Secondary);
            if (options.FilterBooklet)
            {
                // Printed text never reaches the comparison: left in read 1 only, it made a correct second read look cut off
                // (58% coverage on 9 Nov 2026) and the page was marked on read 1, booklet instructions and all.
                var strippedPrimary = WritingPaperBookletFilter.Strip(primaryText, page.PrintedLines, page.HandwrittenLines);
                var strippedSecondary = WritingPaperBookletFilter.Strip(secondaryText, page.PrintedLines, page.HandwrittenLines);
                primaryText = strippedPrimary.Text;
                secondaryText = strippedSecondary.Text;
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var removed in strippedPrimary.Removed.Concat(strippedSecondary.Removed))
                {
                    if (!seen.Add(WritingPaperBookletFilter.Norm(removed.Line))) continue;
                    excluded.Add(new PaperSpan(page.PageNo, removed.Family == "printed" ? KindPrintedText : KindBookletText, removed.Line, removed.Reason));
                }
                foreach (var line in strippedPrimary.Suspicious.Concat(strippedSecondary.Suspicious).Distinct(StringComparer.Ordinal))
                {
                    flags.Add(new PaperSpan(page.PageNo, KindSourceUnconfirmed, line, ReasonSuspiciousHandwriting));
                }
            }
            foreach (var line in (page.UncertainLines ?? []).Where(l => !string.IsNullOrWhiteSpace(l)).Distinct(StringComparer.Ordinal))
            {
                flags.Add(new PaperSpan(page.PageNo, KindSourceUnconfirmed, line.Trim(), ReasonUncertainOrigin));
            }

            var (primaryRaw, primaryLooped) = DropLoopedLines(primaryText, options.RepeatLimit);
            var (secondaryRaw, secondaryLooped) = DropLoopedLines(secondaryText, options.RepeatLimit);
            foreach (var line in primaryLooped.Concat(secondaryLooped).Distinct(StringComparer.Ordinal))
            {
                flags.Add(new PaperSpan(page.PageNo, KindReadLoop, line, "A read repeated this line many times, so every copy was removed."));
            }

            // A cut-off second read cannot stand in for a page read 1 could not read: the letter would be graded on part of a page.
            if (primaryRaw.Length == 0 && (secondaryRaw.Length == 0 || page.SecondaryIncomplete))
            {
                blank.Add(page.PageNo);
                continue;
            }

            var usedFallback = primaryRaw.Length == 0;
            if (usedFallback)
            {
                flags.Add(new PaperSpan(page.PageNo, "fallback_read", string.Empty,
                    "The handwriting read produced no text for this page; the independent read stands in and must be verified."));
            }

            var (primary, primaryStruck) = StripStruck(primaryRaw);
            var (secondary, secondaryStruck) = StripStruck(secondaryRaw);
            var coverage = CoveragePercent(primary, secondary);
            var secondStopped = page.SecondaryIncomplete || coverage < options.ShortReadPercent;
            var fromSecond = usedFallback
                || (options.MarkOnSecondRead && options.SecondReadAvailable && secondary.Length > 0 && !secondStopped);
            var basis = fromSecond ? secondary : primary;
            if (fromSecond) secondReadPages.Add(page.PageNo);

            foreach (var struck in primaryStruck.Concat(secondaryStruck).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                crossedOut.Add(new PaperSpan(page.PageNo, "crossed_out", struck, "Struck through by the candidate; kept as evidence and excluded from the assessed text."));
                var normStruck = NormalizeForCompare(struck);
                if (normStruck.Length >= 3 && !usedFallback && NormalizeForCompare(basis).Contains(normStruck, StringComparison.Ordinal))
                {
                    flags.Add(new PaperSpan(page.PageNo, "crossed_out", struck,
                        "Struck-through text also appears in the transcript; the final intended wording must be verified."));
                }
            }

            foreach (Match marker in IllegibleMarker.Matches(primaryRaw + "\n" + secondaryRaw))
            {
                flags.Add(new PaperSpan(page.PageNo, "illegible", marker.Value, "A part of this page could not be read."));
            }

            if (options.SecondReadAvailable && primary.Length > 0 && secondary.Length > 0)
            {
                if (secondStopped)
                {
                    flags.Add(new PaperSpan(page.PageNo, KindSecondReadIncomplete, $"covers about {coverage}% of this page",
                        "The independent read stopped before the end of this page, so the rest of the page has only one read."));
                    CompareRisk(page.PageNo, primary, DropCutTail(secondary), flags, secondIncomplete: true);
                }
                else
                {
                    CompareRisk(page.PageNo, primary, secondary, flags, secondIncomplete: false);
                    var (diff, den) = WordDrift(primary, secondary);
                    driftDiff += diff;
                    driftDen += den;
                }
            }
            else
            {
                var risky = ExtractRisk(basis).Where(t => t.Kind != "number").ToList();
                if (risky.Count > 0)
                {
                    flags.Add(new PaperSpan(page.PageNo, "unverified_high_risk",
                        string.Join(", ", risky.Select(t => t.Display).Distinct(StringComparer.OrdinalIgnoreCase).Take(8)),
                        "Only one read was available for this page and it contains clinical values that must be confirmed."));
                }
            }

            if (transcript.Length > 0) transcript.Append("\n\n");
            transcript.Append(basis.Trim());
        }

        var driftPercent = driftDen <= 0 ? 0d : Math.Round(driftDiff * 100d / driftDen, 1);
        if (driftPercent > Math.Max(1, options.DriftThresholdPercent))
        {
            flags.Add(new PaperSpan(0, "drift", $"{driftPercent:0.#}%",
                "The two reads disagree on ordinary words more than the allowed threshold."));
        }

        if (options.PrimaryFailedEverywhere && flags.All(f => f.Kind != "fallback_read"))
        {
            flags.Add(new PaperSpan(0, "fallback_read", string.Empty,
                "The handwriting read was unavailable; the independent read stands in and must be verified."));
        }

        return new PaperGateResult(
            Pass: flags.Count == 0 && blank.Count == 0 && transcript.Length > 0,
            Transcript: transcript.ToString(),
            Flags: flags,
            CrossedOut: crossedOut,
            BlankPages: blank,
            DriftPercent: driftPercent,
            SecondReadPages: secondReadPages,
            Excluded: excluded);
    }

    /// <summary>Whole-word count of the verified transcript (the grader's word count).</summary>
    public static int CountWords(string text)
        => string.IsNullOrWhiteSpace(text)
            ? 0
            : text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    // ── internals ─────────────────────────────────────────────────────────────

    private static string Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var cleaned = text.Replace("\r\n", "\n").Replace('\r', '\n');
        cleaned = ImagePlaceholder.Replace(cleaned, string.Empty);
        return cleaned.Trim();
    }

    private static (string Text, List<string> Looped) DropLoopedLines(string text, int limit)
    {
        var looped = new List<string>();
        if (limit <= 0 || text.Length == 0) return (text, looped);

        var lines = text.Split('\n');
        looped.AddRange(lines
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .GroupBy(line => line, StringComparer.Ordinal)
            .Where(group => group.Count() >= limit)
            .Select(group => group.Key));
        if (looped.Count == 0) return (text, looped);

        var kept = lines.Where(line => !looped.Contains(line.Trim(), StringComparer.Ordinal));
        return (string.Join('\n', kept).Trim(), looped);
    }

    private static (string Text, List<string> Struck) StripStruck(string text)
    {
        var struck = new List<string>();
        var stripped = CrossedOutMarker.Replace(text, m =>
        {
            var inner = m.Groups["t"].Value.Trim();
            if (inner.Length > 0) struck.Add(inner);
            return " ";
        });
        stripped = StrikeMarkdown.Replace(stripped, m =>
        {
            var inner = m.Groups["t"].Value.Trim();
            if (inner.Length > 0) struck.Add(inner);
            return " ";
        });
        // Collapse the gap the removed span leaves without touching line breaks.
        stripped = Regex.Replace(stripped, @"[ \t]{2,}", " ", RegexOptions.CultureInvariant, RegexTimeout);
        return (stripped.Trim(), struck);
    }

    private static string NormalizeForCompare(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    private static List<RiskToken> ExtractRisk(string text)
    {
        var tokens = new List<RiskToken>();

        foreach (Match m in Ratio.Matches(text))
        {
            tokens.Add(new RiskToken("ratio", m.Value, m.Value.Trim()));
        }
        text = Ratio.Replace(text, " ");

        foreach (Match m in DoseUnit.Matches(text))
        {
            var unit = m.Groups["u"].Value.ToLowerInvariant();
            if (unit == "units") unit = "unit";
            tokens.Add(new RiskToken("dose", NormalizeNumber(m.Groups["n"].Value) + unit, m.Value.Trim()));
        }
        foreach (Match m in DosePercent.Matches(text))
        {
            var unit = m.Groups["u"].Value.ToLowerInvariant().Replace(" ", string.Empty);
            tokens.Add(new RiskToken("dose", NormalizeNumber(m.Groups["n"].Value) + unit, m.Value.Trim()));
        }
        // A value that is part of a dose is judged as that dose only (never also as a date or a bare number).
        var remaining = DosePercent.Replace(DoseUnit.Replace(text, " "), " ");

        foreach (Match m in Frequency.Matches(text))
        {
            tokens.Add(new RiskToken("frequency", m.Groups["f"].Value.ToUpperInvariant(), m.Value.Trim()));
        }

        foreach (Match m in DateWords.Matches(remaining))
        {
            var norm = Regex.Replace(m.Value.ToLowerInvariant(), @"(?<=\d)(st|nd|rd|th)|[\s.]", string.Empty,
                RegexOptions.CultureInvariant, RegexTimeout);
            tokens.Add(new RiskToken("date", norm, m.Value.Trim()));
        }
        remaining = DateWords.Replace(remaining, " ");
        foreach (Match m in DateNumeric.Matches(remaining))
        {
            tokens.Add(new RiskToken("date", m.Value.Replace('-', '/').Replace('.', '/'), m.Value.Trim()));
        }
        remaining = DateNumeric.Replace(remaining, " ");

        foreach (Match m in Negation.Matches(text))
        {
            tokens.Add(new RiskToken("negation",
                m.Groups["neg"].Value.ToLowerInvariant() + " " + m.Groups["w"].Value.ToLowerInvariant(),
                m.Value.Trim()));
        }

        foreach (Match m in BareNumber.Matches(remaining))
        {
            tokens.Add(new RiskToken("number", NormalizeNumber(m.Value), m.Value.Trim()));
        }

        return tokens;
    }

    private static string NormalizeNumber(string value) => value.Replace(',', '.');

    private static int CoveragePercent(string primary, string secondary)
    {
        var whole = NormalizeForCompare(primary).Length;
        return whole == 0 ? 100 : NormalizeForCompare(secondary).Length * 100 / whole;
    }

    private static readonly char[] Whitespace = [' ', '\t', '\n'];

    /// <summary>
    /// Removes the last three words of a cut-off read, because the cut can fall inside a dose ("75 m") or a date ("12 Ap"),
    /// which would otherwise read as a token read 1 never had. Three is the longest high-risk token ("12 April 2026").
    /// </summary>
    private static string DropCutTail(string text)
    {
        var end = text.TrimEnd().Length;
        for (var dropped = 0; dropped < 3 && end > 0; dropped++)
        {
            var gap = text.LastIndexOfAny(Whitespace, end - 1);
            end = gap < 0 ? 0 : text[..gap].TrimEnd().Length;
        }
        return text[..end];
    }

    private static void CompareRisk(int pageNo, string primary, string secondary, List<PaperSpan> flags, bool secondIncomplete)
    {
        var a = ExtractRisk(primary).GroupBy(t => (t.Kind, t.Norm)).ToDictionary(g => g.Key, g => g.ToList());
        var b = ExtractRisk(secondary).GroupBy(t => (t.Kind, t.Norm)).ToDictionary(g => g.Key, g => g.ToList());

        foreach (var key in a.Keys.Union(b.Keys))
        {
            var countA = a.TryGetValue(key, out var la) ? la.Count : 0;
            var countB = b.TryGetValue(key, out var lb) ? lb.Count : 0;
            if (countA == countB) continue;

            var display = (countA > 0 ? la![0].Display : lb![0].Display);
            var reason = countA > countB
                ? secondIncomplete ? ReasonBeyondSecondRead : ReasonUnconfirmed
                : ReasonIndependentOnly;
            flags.Add(new PaperSpan(pageNo, key.Kind, display, reason));
        }
    }

    private static (double Diff, double Den) WordDrift(string a, string b)
    {
        var ca = WordCounts(a);
        var cb = WordCounts(b);
        double diff = 0;
        foreach (var word in ca.Keys.Union(cb.Keys))
        {
            var x = ca.TryGetValue(word, out var vx) ? vx : 0;
            var y = cb.TryGetValue(word, out var vy) ? vy : 0;
            diff += Math.Abs(x - y);
        }
        var den = Math.Max(ca.Values.Sum(), cb.Values.Sum());
        return (diff, den);
    }

    private static Dictionary<string, int> WordCounts(string text)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (Match m in WordToken.Matches(text))
        {
            var w = m.Value.ToLowerInvariant();
            counts[w] = counts.TryGetValue(w, out var c) ? c + 1 : 1;
        }
        return counts;
    }

    // ── on-demand golden cases (admin self-check; never CI, never a provider call) ──

    public sealed record SelfCheckCase(string Name, string Expected, string Actual, bool Passed);

    public static IReadOnlyList<SelfCheckCase> RunSelfCheck()
    {
        var cases = new List<SelfCheckCase>();
        const string baseText = "Dear Dr Smith,\n\nI am writing to refer Mrs Jones, a 54-year-old woman who presented on 12/04 with chest pain. She takes aspirin 75 mg once daily and has no allergy.";

        void Check(string name, string expected, string? primary, string? secondary, bool second = true, int drift = 12)
        {
            var result = Evaluate(
                [new PaperPageRead(1, primary, secondary)],
                new PaperGateOptions(second, drift));
            var actual = result.Pass ? "pass" : "hold";
            cases.Add(new SelfCheckCase(name, expected, actual, actual == expected));
        }

        Check("Identical reads pass", "pass", baseText, baseText);
        Check("QD vs QID disagreement is held", "hold",
            baseText + " Metformin QD.", baseText + " Metformin QID.");
        Check("1 mg vs 10 mg is held", "hold",
            baseText.Replace("75 mg", "1 mg"), baseText.Replace("75 mg", "10 mg"));
        Check("12/04 vs 12/07 is held", "hold",
            baseText, baseText.Replace("12/04", "12/07"));
        Check("no allergy vs allergy is held", "hold",
            baseText, baseText.Replace("has no allergy", "has allergy"));
        Check("OD vs OS (eye) is held", "hold",
            baseText + " Drops to OD.", baseText + " Drops to OS.");
        Check("Illegible marker is held", "hold",
            baseText.Replace("chest", "[?]"), baseText);
        Check("Struck-through text that read 1 also contains is held", "hold",
            baseText + " She smokes ten cigarettes.", baseText + " [crossed out: She smokes ten cigarettes.]");
        Check("Struck-through text read 1 already left out is excluded and passes", "pass",
            baseText, baseText + " [crossed out: She smokes ten cigarettes.]");
        Check("Misspellings are kept and pass when both reads agree", "pass",
            baseText.Replace("refer", "refar"), baseText.Replace("refer", "refar"));
        Check("Small ordinary-text drift passes", "pass",
            baseText + " She is otherwise well and lives with her husband in a rented flat.",
            baseText + " She is otherwise well and lives with her husband in a rented house.");
        Check("Large ordinary-text drift is held", "hold",
            "Dear Dr Smith I would like you to see Mrs Jones for review of her longstanding palpitations and dizziness.",
            "Dear Dr Brown please assess Mr Patel regarding recurrent headaches nausea and visual disturbance.");
        Check("Single read with a clinical value is held", "hold", baseText, null, second: false);
        Check("Single read with no clinical value passes", "pass",
            "Dear Dr Smith, thank you for seeing Mrs Jones. Kind regards.", null, second: false);

        var blank = Evaluate([new PaperPageRead(1, null, null)], new PaperGateOptions(true, 12));
        cases.Add(new SelfCheckCase("A page with no text in either read is a retake, not a score", "retake",
            blank.BlankPages.Count == 1 && !blank.Pass ? "retake" : "other", blank.BlankPages.Count == 1 && !blank.Pass));

        void CheckIncomplete(string name, PaperPageRead page, PaperGateOptions options)
        {
            var result = Evaluate([page], options);
            var incomplete = !result.Pass
                && result.Flags.Any(f => f.Kind == KindSecondReadIncomplete)
                && result.Flags.All(f => f.Kind != "drift")
                && result.DriftPercent == 0;
            cases.Add(new SelfCheckCase(name, "incomplete", incomplete ? "incomplete" : "other", incomplete));
        }

        var firstHalf = baseText[..(baseText.Length / 2)];
        CheckIncomplete("A second read the provider cut off is incomplete, not drift",
            new PaperPageRead(1, baseText, firstHalf, SecondaryIncomplete: true), new PaperGateOptions(true, 12));
        CheckIncomplete("A second read far shorter than read 1 is incomplete even on a normal finish",
            new PaperPageRead(1, baseText, firstHalf), new PaperGateOptions(true, 12, ShortReadPercent: 70));

        var cutFallback = Evaluate([new PaperPageRead(1, null, baseText, SecondaryIncomplete: true)], new PaperGateOptions(true, 12));
        cases.Add(new SelfCheckCase("A cut-off second read never stands in for a page read 1 could not read", "retake",
            cutFallback.BlankPages.Count == 1 ? "retake" : "other", cutFallback.BlankPages.Count == 1));

        const string firstRead = "Metoprolol 5mg was prescribed for hypertension.";
        const string secondRead = "Metoprolol 50mg was prescribed for hypertention.";
        var marked = Evaluate([new PaperPageRead(1, firstRead, secondRead)], new PaperGateOptions(true, 90, MarkOnSecondRead: true));
        var markedOnSecond = marked.Transcript == secondRead && marked.SecondReadPages.Contains(1);
        cases.Add(new SelfCheckCase("A finished second read is the transcript when the setting is on", "second read",
            markedOnSecond ? "second read" : "other", markedOnSecond));

        var stopped = Evaluate(
            [new PaperPageRead(1, firstRead, secondRead, SecondaryIncomplete: true)],
            new PaperGateOptions(true, 90, MarkOnSecondRead: true));
        var keptFirst = stopped.Transcript == firstRead && stopped.SecondReadPages.Count == 0;
        cases.Add(new SelfCheckCase("A second read that stopped early never replaces read 1", "first read",
            keptFirst ? "first read" : "other", keptFirst));

        var loop = string.Join('\n', Enumerable.Repeat("- 1/2/94", 40));
        var unlooped = Evaluate(
            [new PaperPageRead(1, loop + "\n" + firstRead, secondRead)],
            new PaperGateOptions(true, 90, RepeatLimit: 5));
        var loopRemoved = unlooped.Transcript == firstRead && unlooped.Flags.Any(f => f.Kind == KindReadLoop);
        cases.Add(new SelfCheckCase("A line a read repeated in a loop is removed and flagged", "removed",
            loopRemoved ? "removed" : "other", loopRemoved));
        return cases;
    }
}

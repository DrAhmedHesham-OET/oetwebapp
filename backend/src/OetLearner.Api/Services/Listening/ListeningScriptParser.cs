using System.Text;
using System.Text.RegularExpressions;

namespace OetLearner.Api.Services.Listening;

/// <summary>
/// Splits the text of a paper's Audio Script PDF into Part A, Part B and Part C so a
/// candidate can read the script of exactly what they submitted (spec LIS-01 / LIS-02).
///
/// <para>
/// Deterministic and source-first: the only input is the text already cached on the paper
/// for its own Audio Script asset. Nothing is generated, inferred or borrowed from another
/// paper. When the three parts cannot be located with plausible sizes the result is
/// <see cref="ListeningScriptStatus.WholeOnly"/>, never a guess: a separate part is then
/// refused rather than shown with another part's text.
/// </para>
///
/// <para>
/// Boundaries are found from what is spoken, which is the same in every printed layout:
/// Part B opens with "you'll hear six different extracts", Part C with "two different
/// extracts" after it, the second consultation with "extract two ... questions 13 to 24" and
/// the second presentation with "extract two ... questions 37 to 42". Timed speaker captions
/// (<c>00:01:07 SPK_1 ...</c>) are first turned into one line per speaker turn.
/// </para>
/// </summary>
public static class ListeningScriptParser
{
    /// <summary>Bump when the parsing rules change, so audit output says which rules produced it.</summary>
    public const int Version = 1;

    private const int MinPartAChars = 3_500;
    private const int MinPartBChars = 2_500;
    private const int MinPartCChars = 2_500;

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(3);

    private const RegexOptions Ci = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const RegexOptions CiMultiline = Ci | RegexOptions.Multiline;

    private static Regex Rx(string pattern, RegexOptions options) => new(pattern, options, MatchTimeout);

    // ── Cleaning ────────────────────────────────────────────────────────────
    private static readonly Regex PageOf = Rx(@"[ \t]*\bPage\s+\d+\s+of\s+\d+\b[ \t]*", Ci);
    private static readonly Regex FurnitureLine = Rx(@"^.*(?:occupationalenglishtest\.org|Cambridge Boxhill|ABN 51 988 559 414|Scanned (?:by|with) CamScanner).*$", CiMultiline);
    // Printed-book page footer left by a scan: "62 PRACTICE TEST 1" or "PRACTICE TEST 1 69".
    private static readonly Regex BookFooter = Rx(@"^[ \t]*(?:\d{1,3}[ \t]+)?PRACTICE TEST \d+(?:[ \t]+\d{1,3})?[ \t]*$", CiMultiline);
    private static readonly Regex OetHeader = Rx(@"^[ \t]*Occupational English Test \(OET\)[ \t]*[-–—]+[ \t]*Listening Audio Script[ \t]*$", CiMultiline);
    private static readonly Regex NovaHeader = Rx(@"^[ \t]*NOVA PRACTICE SERIES[ \t]*[-–—]+[ \t]*LISTENING TEST \d+(?: AUDIO SCRIPT)?[ \t]*$", CiMultiline);
    private static readonly Regex StrayNumber = Rx(@"^[ \t]*\d{1,3}[ \t]*$", CiMultiline);
    private static readonly Regex MarkdownImage = Rx(@"!\[[^\]]*\]\([^)]*\)", Ci);
    private static readonly Regex MarkdownBold = Rx(@"(?<!\*)\*\*(?!\*)|__", Ci);
    private static readonly Regex MarkdownHeading = Rx(@"^[ \t]{0,3}#{1,6}[ \t]*", CiMultiline);
    private static readonly Regex PauseCue = Rx(@"(?<!\w)(pau\s?se\s*:\s*\d+\s*(?:seconds?|secs?|minutes?))", Ci);
    // The extract-start sound, written as a line of its own between extracts. Inside a sentence ("... you'll hear this
    // sound: ---***---.") it stays in the sentence: a marker followed by a full stop is not split out of its line.
    private static readonly Regex SoundMarker = Rx(@"-{2,}\*{3}-{2,}(?![.\w])", Ci);
    private static readonly Regex Whitespace = Rx(@"\s+", Ci);
    private static readonly Regex MultiSpace = Rx(@"[ \t]{2,}", Ci);

    // ── Timed speaker captions ─────────────────────────────────────────────
    private static readonly Regex CaptionToken = Rx(@"(\d{2}:\d{2}:\d{2})\s+SPK_(\d+)\s+", Ci);

    // ── Part anchors ───────────────────────────────────────────────────────
    private static readonly Regex SixExtracts = Rx(@"six\s+different\s+extracts", Ci);
    private static readonly Regex TwoExtracts = Rx(@"two\s+different\s+extracts", Ci);
    private static readonly Regex PartBLabel = Rx(@"par\s?t\s*b\b", Ci);
    private static readonly Regex PartCLabel = Rx(@"par\s?t\s*c\b", Ci);
    private static readonly Regex PartBLine = Rx(@"^(?:[ \t]*N:[ \t]*)?part\s*b\b", CiMultiline);
    private static readonly Regex PartCLine = Rx(@"^(?:[ \t]*N:[ \t]*)?part\s*c\b", CiMultiline);
    private static readonly Regex Question25 = Rx(@"(?:now\s+look\s+at\s+)?question\s*25\b", Ci);
    private static readonly Regex ExtractOneQuestion31 = Rx(@"extract\s*(?:one|1)\b[^\n]{0,20}questions?\W{0,3}\s*31", Ci);

    private static readonly Regex[] PartA2Anchors =
    {
        Rx(@"now\s+look\s+at\s+the\s+notes\s+for\s+extract\s+(?:two|2)\b", Ci),
        Rx(@"extract\s*(?:two|2)\b[^\n]{0,24}questions?\W{0,3}\s*13", Ci),
        Rx(@"questions?\W{0,3}\s*13\s*(?:to|-|–)\s*24", Ci),
    };

    private static readonly Regex[] PartC2Anchors =
    {
        Rx(@"now\s+(?:turn\s+over\s+and\s+)?look\s+at\s+extract\s+(?:two|2)\b", Ci),
        Rx(@"extract\s*(?:two|2)\b[^\n]{0,24}questions?\W{0,3}\s*37", Ci),
        Rx(@"questions?\W{0,3}\s*37\s*(?:to|-|–)\s*42", Ci),
    };

    // ── Speaker turns ──────────────────────────────────────────────────────
    // Upper-case only on purpose (no IgnoreCase): splits "NURSE A: ... NURSE B: ..." that a printed script
    // sometimes runs together on one line, without touching ordinary sentences that contain a colon.
    private static readonly Regex InlineLabelSplit = new(
        @"\s+(?=[A-Z][A-Z0-9'’&./_-]{1,24}(?: [A-Z][A-Z0-9'’&./_-]{0,24}){0,2}:\s)",
        RegexOptions.CultureInvariant,
        MatchTimeout);

    private static readonly Regex LabelOnly = Rx(@"^(?<label>[A-Za-z][A-Za-z0-9_ .'’()&/-]{0,28}):$", Ci);
    private static readonly Regex Labelled = Rx(@"^(?<label>[A-Za-z][A-Za-z0-9_ .'’()&/-]{0,28}?):\s+(?<rest>\S.*)$", Ci);
    private static readonly Regex LeadingLabel = Rx(@"^(?<label>[A-Za-z][A-Za-z0-9_ .'’()&/-]{0,28}):[ \t]", Ci);
    private static readonly Regex CueLine = Rx(@"^(?:pau\s?se\b[^\n]{0,40}?\d+\s*(?:seconds?|secs?|minutes?)\.?|-{2,}\*{3}-{2,})$", Ci);
    private static readonly Regex Abbreviation = Rx(@"\b(?:Mr|Mrs|Ms|Dr|Prof|St|No|vs|etc)\.$", Ci);
    private static readonly Regex QuestionStart = Rx(@"^(?:now\s+look\s+at\s+)?question\s*(?<n>\d{2})\b", Ci);
    private static readonly Regex ColonQuestionHeading = Rx(@"^question\s*\d{2}\s*:", Ci);

    private static readonly HashSet<string> NotLabelFirstWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "extract", "part", "question", "questions", "page", "pause", "note", "notes", "you", "now", "for",
        "section", "tip", "example", "answer", "answers", "text", "time", "total", "step", "task",
        "summary", "instructions", "figure", "table",
    };

    /// <summary>Parse the cached text of a paper's Audio Script asset.</summary>
    public static ListeningScriptDocument Parse(string? scriptText)
    {
        var state = ListeningScriptTextQuality.Assess(scriptText);
        var length = scriptText?.Length ?? 0;
        switch (state)
        {
            case ListeningScriptTextState.Missing:
            case ListeningScriptTextState.Weak:
                return Failed(ListeningScriptStatus.NoText, length, $"text_{state.ToString().ToLowerInvariant()}");
            case ListeningScriptTextState.Squashed:
            case ListeningScriptTextState.Damaged:
            case ListeningScriptTextState.Unstructured:
                return Failed(ListeningScriptStatus.Unreadable, length, $"text_{state.ToString().ToLowerInvariant()}");
        }

        try
        {
            return ListeningScriptMarkers.IsMarked(scriptText)
                ? ParseMarked(scriptText!)
                : ParseCore(scriptText!);
        }
        catch (RegexMatchTimeoutException)
        {
            return Failed(ListeningScriptStatus.Unreadable, length, "parser_timeout");
        }
    }

    private static ListeningScriptDocument Failed(string status, int length, string issue)
        => new(status, "none", Array.Empty<ListeningScriptSection>(), new[] { issue }, length);

    /// <summary>
    /// A script transcribed from the paper's own audio (<see cref="ListeningScriptMarkers"/>): every section sits under
    /// its own marker, so nothing is located by anchors. It is verified only when Part A, Part B and Part C are each
    /// present and not empty; otherwise it is reported whole-only and a separate part is refused, never guessed.
    /// </summary>
    private static ListeningScriptDocument ParseMarked(string raw)
    {
        var sections = new List<ListeningScriptSection>();
        foreach (var (code, body) in ListeningScriptMarkers.Split(raw))
        {
            var part = code[..1];
            var title = code.Length == 2 ? $"Part {part} · Extract {code[1]}" : $"Part {part}";
            var section = Section(code, part, title, body, headings: code == "B");

            // A Part B recording that does not announce its extracts ("Now look at question 26") still has six, each
            // introduced by the narrator ("You hear a doctor and a nurse ..."): when exactly six introductions are found each
            // is headed, question 25 to 30 in order. Only a transcript written from the audio gets this; the headings of a
            // printed script are never inferred.
            if (code == "B" && section.Lines.All(line => line.Kind != "heading"))
            {
                section = section with { Lines = WithIntroHeadings(section.Lines) };
            }

            sections.Add(section);
        }

        var issues = new List<string>();
        foreach (var required in new[] { "A", "B", "C" })
        {
            if (sections.All(section => section.Part != required)) issues.Add($"part_{required.ToLowerInvariant()}_not_found");
        }

        if (sections.Any(section => section.Lines.Count == 0)) issues.Add("empty_section");

        return issues.Count == 0
            ? new ListeningScriptDocument(ListeningScriptStatus.Verified, "text", sections, Array.Empty<string>(), raw.Length)
            : new ListeningScriptDocument(ListeningScriptStatus.WholeOnly, "text", Array.Empty<ListeningScriptSection>(), issues, raw.Length);
    }

    private static ListeningScriptDocument ParseCore(string raw)
    {
        var (lines, family) = ToLines(Clean(raw));
        var text = string.Join('\n', lines);
        var issues = new List<string>();

        var (b, c) = FindPartAnchors(text);
        if (b is null) issues.Add("part_b_not_found");
        if (c is null) issues.Add("part_c_not_found");

        if (b is int bStart && c is int cStart)
        {
            if (bStart < MinPartAChars) issues.Add("part_a_too_short");
            if (cStart - bStart < MinPartBChars) issues.Add("part_b_too_short");
            if (text.Length - cStart < MinPartCChars) issues.Add("part_c_too_short");

            if (issues.Count == 0)
            {
                var sections = BuildSections(text, bStart, cStart);
                if (sections.All(section => section.Lines.Count > 0))
                {
                    return new ListeningScriptDocument(
                        ListeningScriptStatus.Verified, family, sections, Array.Empty<string>(), text.Length);
                }

                issues.Add("empty_section");
            }
        }

        return new ListeningScriptDocument(
            ListeningScriptStatus.WholeOnly, family, Array.Empty<ListeningScriptSection>(), issues, text.Length);
    }

    private static List<ListeningScriptSection> BuildSections(string text, int bStart, int cStart)
    {
        var sections = new List<ListeningScriptSection>();

        var a2 = FindA2(text, bStart);
        if (a2 is int a2Start)
        {
            sections.Add(Section("A1", "A", "Part A · Extract 1", Slice(text, 0, a2Start), headings: false));
            sections.Add(Section("A2", "A", "Part A · Extract 2", Slice(text, a2Start, bStart), headings: false));
        }
        else
        {
            sections.Add(Section("A", "A", "Part A", Slice(text, 0, bStart), headings: false));
        }

        sections.Add(Section("B", "B", "Part B", Slice(text, bStart, cStart), headings: true));

        var c2 = FindC2(text, cStart);
        if (c2 is int c2Start)
        {
            sections.Add(Section("C1", "C", "Part C · Extract 1", Slice(text, cStart, c2Start), headings: false));
            sections.Add(Section("C2", "C", "Part C · Extract 2", Slice(text, c2Start, text.Length), headings: false));
        }
        else
        {
            sections.Add(Section("C", "C", "Part C", Slice(text, cStart, text.Length), headings: false));
        }

        return sections;
    }

    private static ListeningScriptSection Section(string code, string part, string title, string block, bool headings)
    {
        var lines = BuildLines(block);
        if (headings) lines = WithQuestionHeadings(lines);
        return new ListeningScriptSection(code, part, title, lines);
    }

    // ── Cleaning ───────────────────────────────────────────────────────────
    private static string Clean(string raw)
    {
        var t = raw
            .Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Replace(' ', ' ')
            .Replace('\t', ' ')
            .Replace('\f', '\n')
            .Replace("�", string.Empty);

        // Recognised-text (OCR) markdown remnants.
        t = MarkdownImage.Replace(t, string.Empty);
        t = MarkdownBold.Replace(t, string.Empty);
        t = MarkdownHeading.Replace(t, string.Empty);

        // Page furniture.
        t = PageOf.Replace(t, " ");
        t = FurnitureLine.Replace(t, string.Empty);
        t = BookFooter.Replace(t, string.Empty);
        t = OetHeader.Replace(t, string.Empty);
        t = NovaHeader.Replace(t, string.Empty);
        t = StrayNumber.Replace(t, string.Empty);

        // Pause lengths and the sound marker stand on their own line so they read as cues.
        t = PauseCue.Replace(t, "\n$1\n");
        t = SoundMarker.Replace(t, "\n$0\n");
        return t;
    }

    private static (List<string> Lines, string Family) ToLines(string cleaned)
    {
        var matches = CaptionToken.Matches(cleaned);
        if (matches.Count >= 20)
        {
            var segments = new List<(string Speaker, StringBuilder Text)>();
            var pre = Collapse(cleaned[..matches[0].Index]);
            if (pre.Length > 0) segments.Add((string.Empty, new StringBuilder(pre)));

            for (var i = 0; i < matches.Count; i++)
            {
                var match = matches[i];
                var bodyStart = match.Index + match.Length;
                var bodyEnd = i + 1 < matches.Count ? matches[i + 1].Index : cleaned.Length;
                var body = Collapse(cleaned.Substring(bodyStart, bodyEnd - bodyStart));
                if (body.Length == 0) continue;

                var label = "SPK_" + match.Groups[2].Value;
                if (segments.Count > 0 && segments[^1].Speaker == label)
                {
                    segments[^1].Text.Append(' ').Append(body);
                }
                else
                {
                    segments.Add((label, new StringBuilder(body)));
                }
            }

            var captionLines = segments
                .Select(segment => segment.Speaker.Length == 0
                    ? segment.Text.ToString()
                    : $"{segment.Speaker}: {segment.Text}")
                .ToList();
            return (captionLines, "caption");
        }

        var lines = new List<string>();
        foreach (var rawLine in cleaned.Split('\n'))
        {
            var line = MultiSpace.Replace(rawLine, " ").Trim();
            if (line.Length > 0) lines.Add(line);
        }

        return (lines, "text");
    }

    private static string Collapse(string value) => Whitespace.Replace(value, " ").Trim();

    // ── Anchors ────────────────────────────────────────────────────────────
    private static (int? B, int? C) FindPartAnchors(string text)
    {
        int? b = null;
        var six = SixExtracts.Match(text);
        if (six.Success)
        {
            b = LabelBefore(text, six.Index, PartBLabel, 0) ?? SentenceStart(text, six.Index);
        }
        else
        {
            var line = PartBLine.Match(text);
            if (line.Success)
            {
                b = line.Index;
            }
            else
            {
                var question = Question25.Match(text);
                if (question.Success) b = SentenceStart(text, question.Index);
            }
        }

        if (b is null) return (null, null);

        int? c = null;
        var two = TwoExtracts.Match(text, b.Value);
        if (two.Success)
        {
            c = LabelBefore(text, two.Index, PartCLabel, b.Value) ?? SentenceStart(text, two.Index);
        }

        if (c is null)
        {
            var line = PartCLine.Match(text, b.Value);
            if (line.Success) c = line.Index;
        }

        if (c is null)
        {
            var first = ExtractOneQuestion31.Match(text, b.Value);
            if (first.Success) c = SentenceStart(text, first.Index);
        }

        if (c is int found && found <= b.Value) c = null;
        return (b, c);
    }

    private static int? FindA2(string text, int partBStart)
    {
        const int skip = 1_500;
        if (partBStart <= skip + 500) return null;

        var region = text.Substring(0, partBStart);
        int? best = null;
        foreach (var anchor in PartA2Anchors)
        {
            var match = anchor.Match(region, skip);
            if (!match.Success) continue;
            var cut = SentenceStart(text, match.Index);
            if (cut < 1_000) continue;
            if (best is null || cut < best.Value) best = cut;
        }

        return best;
    }

    private static int? FindC2(string text, int partCStart)
    {
        const int skip = 1_200;
        if (text.Length - partCStart <= skip + 500) return null;

        int? best = null;
        foreach (var anchor in PartC2Anchors)
        {
            var match = anchor.Match(text, partCStart + skip);
            if (!match.Success) continue;
            var cut = SentenceStart(text, match.Index);
            if (cut <= partCStart + 500) continue;
            if (best is null || cut < best.Value) best = cut;
        }

        return best;
    }

    /// <summary>The nearest <paramref name="label"/> match in the 220 characters before <paramref name="index"/>.</summary>
    private static int? LabelBefore(string text, int index, Regex label, int floor)
    {
        var from = Math.Max(floor, index - 220);
        var length = index - from;
        if (length <= 0) return null;

        var back = text.Substring(from, length);
        Match? last = null;
        foreach (Match match in label.Matches(back)) last = match;
        return last is null ? null : from + last.Index;
    }

    /// <summary>Start of the sentence (or line) that contains <paramref name="index"/>.</summary>
    private static int SentenceStart(string text, int index)
    {
        for (var i = Math.Min(index, text.Length) - 1; i >= 0; i--)
        {
            var ch = text[i];
            if (ch == '\n') return i + 1;
            if ((ch == '.' || ch == '?' || ch == '!') && i + 1 < text.Length && char.IsWhiteSpace(text[i + 1]))
            {
                var start = i + 1;
                while (start < index && char.IsWhiteSpace(text[start])) start++;
                return start;
            }
        }

        return 0;
    }

    /// <summary>
    /// <c>text[start..end]</c>. When the cut falls inside a speaker's line, the speaker label is repeated so the
    /// section does not open mid-turn without saying who is talking.
    /// </summary>
    private static string Slice(string text, int start, int end)
    {
        var body = text.Substring(start, end - start);
        return start > 0 ? SpeakerPrefix(text, start) + body : body;
    }

    private static string SpeakerPrefix(string text, int cut)
    {
        var lineStart = text.LastIndexOf('\n', cut - 1) + 1;
        if (lineStart >= cut) return string.Empty;

        var head = text.Substring(lineStart, cut - lineStart);
        var match = LeadingLabel.Match(head);
        if (!match.Success || !IsSpeakerLabel(match.Groups["label"].Value)) return string.Empty;
        return match.Groups["label"].Value.Trim() + ": ";
    }

    // ── Lines ──────────────────────────────────────────────────────────────
    private static List<ListeningScriptLine> BuildLines(string block)
    {
        var lines = new List<ListeningScriptLine>();
        string? speaker = null;       // speaker of the open turn
        string? carry = null;         // speaker an unlabelled paragraph continues
        string? pendingLabel = null;  // a label that stood alone on its line
        StringBuilder? text = null;

        void Flush()
        {
            if (text is null) return;
            var value = text.ToString().Trim();
            if (value.Length > 0) lines.Add(new ListeningScriptLine("turn", speaker, value));
            text = null;
        }

        foreach (var rawLine in block.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0) continue;

            foreach (var piece in InlineLabelSplit.Split(line))
            {
                var l = piece.Trim();
                if (l.Length == 0) continue;

                if (IsCue(l))
                {
                    Flush();
                    pendingLabel = null;
                    carry = null;
                    lines.Add(new ListeningScriptLine("cue", null, l));
                    continue;
                }

                var only = LabelOnly.Match(l);
                if (only.Success && IsSpeakerLabel(only.Groups["label"].Value))
                {
                    Flush();
                    pendingLabel = only.Groups["label"].Value.Trim();
                    continue;
                }

                var labelled = Labelled.Match(l);
                if (labelled.Success && IsSpeakerLabel(labelled.Groups["label"].Value))
                {
                    Flush();
                    pendingLabel = null;
                    speaker = DisplayLabel(labelled.Groups["label"].Value.Trim());
                    carry = speaker;
                    text = new StringBuilder(labelled.Groups["rest"].Value.Trim());
                    continue;
                }

                if (pendingLabel is not null)
                {
                    Flush();
                    speaker = DisplayLabel(pendingLabel);
                    carry = speaker;
                    pendingLabel = null;
                    text = new StringBuilder(l);
                    continue;
                }

                if (text is null)
                {
                    speaker = carry;
                    text = new StringBuilder(l);
                    continue;
                }

                if (ContinuesPrevious(text.ToString(), l))
                {
                    var previous = text.ToString();
                    text.Append(previous.EndsWith('-') && char.IsLower(l[0]) ? string.Empty : " ").Append(l);
                }
                else
                {
                    Flush();
                    speaker = carry;
                    text = new StringBuilder(l);
                }
            }
        }

        Flush();
        return lines;
    }

    private static bool ContinuesPrevious(string previous, string next)
    {
        var trimmed = previous.TrimEnd();
        if (trimmed.Length == 0) return true;
        if (char.IsLower(next[0])) return true;

        var last = trimmed[^1];
        var endsSentence = last is '.' or '?' or '!' or '…' or '"' or '”' or '’' or ')' or ']';
        if (!endsSentence) return true;
        return Abbreviation.IsMatch(trimmed);
    }

    private static bool IsCue(string line)
    {
        if (CueLine.IsMatch(line)) return true;
        return line.Length < 90
            && line[0] == '['
            && line[^1] == ']'
            && (line.Contains("pause", StringComparison.OrdinalIgnoreCase)
                || line.Contains("beep", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsSpeakerLabel(string label)
    {
        var words = label.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || words.Length > 4) return false;
        if (NotLabelFirstWords.Contains(words[0])) return false;
        foreach (var word in words)
        {
            var first = word[0];
            if (!(char.IsUpper(first) || char.IsDigit(first) || first == '(')) return false;
        }

        return true;
    }

    private static string DisplayLabel(string label)
    {
        var trimmed = label.Trim();
        if (trimmed.StartsWith("SPK_", StringComparison.OrdinalIgnoreCase)) return "Speaker " + trimmed[4..];

        if (trimmed.Length == 1)
        {
            return char.ToUpperInvariant(trimmed[0]) switch
            {
                'F' => "Female",
                'M' => "Male",
                'N' => "Narrator",
                _ => trimmed,
            };
        }

        var hasLower = false;
        var hasUpper = false;
        foreach (var ch in trimmed)
        {
            if (char.IsLower(ch)) hasLower = true;
            else if (char.IsUpper(ch)) hasUpper = true;
        }

        if (!hasUpper || hasLower) return trimmed;

        var words = trimmed
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(word => word.Length <= 1 ? word : char.ToUpperInvariant(word[0]) + word[1..].ToLowerInvariant());
        return string.Join(' ', words);
    }

    private static readonly Regex ExtractIntro = Rx(@"^you\s+hear\s+(?:an?|two|three|the)\b", Ci);

    /// <summary>
    /// Part B of a recording that does not announce its extracts: when exactly six narrator lines introduce an extract
    /// ("You hear a doctor and a nurse ...") each gets its heading, "Question 25" to "Question 30" in order, placed before
    /// the announcement line that directly precedes the introduction when there is one. Any other count leaves the section
    /// as one continuous block (never half-labelled).
    /// </summary>
    private static List<ListeningScriptLine> WithIntroHeadings(IReadOnlyList<ListeningScriptLine> lines)
    {
        var starts = new List<int>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Kind == "turn"
                && string.Equals(lines[i].Speaker, "Narrator", StringComparison.OrdinalIgnoreCase)
                && ExtractIntro.IsMatch(lines[i].Text))
            {
                starts.Add(i);
            }
        }

        var result = new List<ListeningScriptLine>(lines.Count + 6);
        if (starts.Count != 6)
        {
            result.AddRange(lines);
            return result;
        }

        var headAt = starts
            .Select(start => start > 0 && lines[start - 1].Kind == "turn" && QuestionStart.IsMatch(lines[start - 1].Text) ? start - 1 : start)
            .ToList();
        var next = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            if (next < headAt.Count && i == headAt[next])
            {
                result.Add(new ListeningScriptLine("heading", null, $"Question {25 + next}"));
                next++;
            }

            result.Add(lines[i]);
        }

        return result;
    }

    /// <summary>
    /// Part B is six separate extracts. When every "Question 25 ... Question 30" announcement is found in order the
    /// section gets a heading before each one; otherwise it is left as one continuous section, never half-labelled.
    /// </summary>
    private static List<ListeningScriptLine> WithQuestionHeadings(List<ListeningScriptLine> lines)
    {
        var order = new[] { 25, 26, 27, 28, 29, 30 };
        var found = new int[order.Length];
        var next = 0;
        for (var i = 0; i < lines.Count && next < order.Length; i++)
        {
            if (lines[i].Kind != "turn") continue;
            var match = QuestionStart.Match(lines[i].Text);
            if (!match.Success) continue;
            if (int.TryParse(match.Groups["n"].Value, out var number) && number == order[next])
            {
                found[next] = i;
                next++;
            }
        }

        if (next < order.Length) return lines;

        var result = new List<ListeningScriptLine>(lines.Count + order.Length);
        var cursor = 0;
        for (var k = 0; k < order.Length; k++)
        {
            for (; cursor < found[k]; cursor++) result.Add(lines[cursor]);

            var line = lines[found[k]];
            if (ColonQuestionHeading.IsMatch(line.Text))
            {
                result.Add(line with { Kind = "heading", Speaker = null });
            }
            else
            {
                result.Add(new ListeningScriptLine("heading", null, $"Question {order[k]}"));
                result.Add(line);
            }

            cursor = found[k] + 1;
        }

        for (; cursor < lines.Count; cursor++) result.Add(lines[cursor]);
        return result;
    }
}

using System.Text;

namespace OetLearner.Api.Services.Writing.Paper;

/// <summary>
/// One word (or one short line) put to the owner (owner directive 13 Nov 2026, docs/WRITING-PAPER-WORD-REVIEW-2026-11-13.md). It lives in the
/// attempt's own flags, so a word-review task needs no table. It holds the word, one or two words of context, where it is on the page and what
/// the reads said: never the letter.
/// </summary>
public sealed class WordReviewItem
{
    public string Id { get; set; } = string.Empty;
    public int Page { get; set; }
    /// <summary>1-based line among the page's handwritten lines; 0 when the line is not known.</summary>
    public int Line { get; set; }
    public string Kind { get; set; } = "word";
    public bool HighRisk { get; set; }
    /// <summary>word | line (a whole line whose author is unclear).</summary>
    public string Origin { get; set; } = "word";
    /// <summary>The reading that is in the transcript.</summary>
    public string Text { get; set; } = string.Empty;
    /// <summary>The best other reading (the photo check's, then the blind re-read's) that the owner may confirm in one click.</summary>
    public string? Suggestion { get; set; }
    public List<string> Alternatives { get; set; } = [];
    public string Before { get; set; } = string.Empty;
    public string After { get; set; } = string.Empty;
    /// <summary>Which occurrence of <see cref="Text"/> in the transcript this is (0-based).</summary>
    public int Occurrence { get; set; }
    /// <summary>[ymin,xmin,ymax,xmax] on a 0-1000 grid of the page, or null when the position is not known.</summary>
    public int[]? Box { get; set; }
    /// <summary>
    /// An ESTIMATE of the word's own span inside the line box (the line's share of characters, padded). Null when the word cannot be placed
    /// inside its line, so the page then shows the whole line and says so instead of a falsely precise box.
    /// </summary>
    public int[]? WordBox { get; set; }
    public int WideSteps { get; set; }
    /// <summary>open | confirmed | entered | struck (crossed out, excluded) | illegible | removed (printed or not the candidate's) | memory | auto.</summary>
    public string Status { get; set; } = "open";
    public string? ResolvedText { get; set; }
    public string? ResolvedBy { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    /// <summary>How the word was settled: owner | memory_exact | writer_memory | global_memory | crop_reread | ...</summary>
    public string? Source { get; set; }
    public string? Note { get; set; }
    public Guid? MemoryId { get; set; }
    /// <summary>What the blind re-read said (audit; shown to the owner as one more reading).</summary>
    public string? BlindText { get; set; }
    /// <summary>The memory keys this word was matched on, kept so the owner's decision is saved under exactly the key it was looked up by.</summary>
    public string AltKey { get; set; } = string.Empty;
    public string BoxKey { get; set; } = "none";
    public string PageSha256 { get; set; } = string.Empty;
    /// <summary>Another candidate's verified entry that matched this word in shadow mode: the owner's decision is compared with it afterwards.</summary>
    public Guid? ShadowMemoryId { get; set; }
}

/// <summary>The word-review task of one attempt. Status: open | resolved | cancelled.</summary>
public sealed class WordReviewState
{
    public string Status { get; set; } = "open";
    public int Round { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? NotifiedAt { get; set; }
    public DateTimeOffset? ReminderAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public List<WordReviewItem> Items { get; set; } = [];
    /// <summary>The transcript as it was when the owner's decisions were first applied, so a decision changed afterwards is applied to the original reading, never on top of an earlier edit.</summary>
    public string? BaseTranscript { get; set; }
}

/// <summary>
/// One uncertain word on its way through the internal resolution: what the reads, the photo check and the blind re-read said, and whether the
/// pure resolver could settle it. Never shown to a candidate.
/// </summary>
public sealed class WordIssue
{
    public int Page { get; set; }
    public string Kind { get; set; } = "word";
    /// <summary>The reading the reads or the check gave (the transcript's wording where the issue came from the photo check).</summary>
    public string Text { get; set; } = string.Empty;
    public string? CheckSeen { get; set; }
    /// <summary>confirmed | different | unclear | none | printed | not_on_page.</summary>
    public string CheckStatus { get; set; } = "none";
    public string Note { get; set; } = string.Empty;
    public string? BlindText { get; set; }
    public bool BlindLegible { get; set; }
    public bool BlindStruck { get; set; }
    public string? BlindOrigin { get; set; }
    public string? ResolvedText { get; set; }
    public bool Remove { get; set; }
    public string? Basis { get; set; }
    public bool Resolved => Remove || ResolvedText is not null;
}

/// <summary>Pure rules of the internal word resolution (no I/O, no model call). Owner directive 13 Nov 2026.</summary>
internal static class WritingPaperWordRules
{
    public static bool IsHighRisk(string? kind) => kind is "dose" or "frequency" or "date" or "number" or "ratio" or "negation";

    /// <summary>One or two words either side of a word, as the memory stores and compares them (never more of the letter than that).</summary>
    public static string ContextOf(string before, string after)
    {
        var b = (before ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var a = (after ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', b.Skip(Math.Max(0, b.Length - 2))) + " | " + string.Join(' ', a.Take(2));
    }

    /// <summary>The same reading apart from case, spaces, hyphens, dashes and apostrophes. Digits, dots and slashes still count, so "13/06/2020" and "18/06/2020" differ.</summary>
    public static string Loose(string? s)
    {
        var sb = new StringBuilder();
        foreach (var ch in (s ?? string.Empty).Trim().TrimEnd('.', ',', ';', ':'))
        {
            if (char.IsWhiteSpace(ch) || ch is '-' or '‐' or '‑' or '–' or '—' or '\'' or '’') continue;
            sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    public static bool Same(string? a, string? b)
    {
        var x = Loose(a);
        return x.Length > 0 && x == Loose(b);
    }

    /// <summary>
    /// Settles one issue from the independent image readings, or leaves it for the owner. Nothing here uses the sentence's meaning to change a
    /// reading: a reading is only ever taken from what the photograph was read to show.
    /// </summary>
    /// <param name="writerText">A word verified earlier for THIS candidate's handwriting with the same readings: supporting evidence only.</param>
    /// <param name="globalText">A word verified for ANOTHER candidate with the same readings, only when reuse across candidates is on and proven.</param>
    public static bool Decide(WordIssue issue, string? writerText = null, string? globalText = null)
    {
        issue.ResolvedText = null;
        issue.Remove = false;
        issue.Basis = null;
        var blind = issue.BlindLegible ? issue.BlindText : null;
        var highRisk = IsHighRisk(issue.Kind);

        // A line whose author is unclear: the check and the blind read must both say it is printed before it is taken out.
        if (issue.Kind == "line_origin")
        {
            if (issue.BlindOrigin == "printed" && issue.CheckStatus == "printed")
            {
                issue.Remove = true;
                issue.Basis = "two image readings agree the line is printed";
                return true;
            }
            if (issue.CheckStatus == "not_on_page" && blind is not null && issue.BlindOrigin != "printed" && Same(blind, issue.Text))
            {
                issue.ResolvedText = issue.Text;
                issue.Basis = "the blind re-read found the line on the page in handwriting";
                return true;
            }
            return false;
        }

        // Struck-through text that is also in the transcript: out only when the region itself reads as struck through.
        if (issue.Kind == "crossed_out")
        {
            if (issue.BlindStruck)
            {
                issue.Remove = true;
                issue.Basis = "the blind re-read saw the words crossed out";
                return true;
            }
            return false;
        }

        // A line the second read could not place (booklet-like wording kept as handwriting): kept only when read as handwriting that matches.
        if (issue.Kind == "source_unconfirmed")
        {
            if (issue.BlindOrigin == "printed" && issue.CheckStatus != "confirmed")
            {
                issue.Remove = true;
                issue.Basis = "the blind re-read saw the line as printed and the photo check could not confirm it";
                return true;
            }
            if (blind is not null && issue.BlindOrigin != "printed" && Same(blind, issue.Text))
            {
                issue.ResolvedText = issue.Text;
                issue.Basis = "the blind re-read read the line as the candidate's handwriting";
                return true;
            }
            return false;
        }

        if (blind is null) return false;

        // Another candidate's verified word settles this one only when this photograph's blind read says the same word (never alone).
        if (!highRisk && globalText is { Length: > 0 } && Same(globalText, blind))
        {
            issue.ResolvedText = blind;
            issue.Basis = "a verified example agrees with the blind re-read of this photograph";
            return true;
        }

        if (issue.Kind == "illegible")
        {
            // "[?]": taken only when the photo check and the blind re-read give the same word.
            if (issue.CheckStatus == "different" && !string.IsNullOrWhiteSpace(issue.CheckSeen) && Same(blind, issue.CheckSeen))
            {
                issue.ResolvedText = blind;
                issue.Basis = "the photo check and the blind re-read agree";
                return true;
            }
            if (!highRisk && writerText is { Length: > 0 } && Same(writerText, blind))
            {
                issue.ResolvedText = blind;
                issue.Basis = "the blind re-read matches a word verified for this candidate's handwriting";
                return true;
            }
            return false;
        }

        var agreesTranscript = Same(blind, issue.Text);
        var agreesCheck = issue.CheckStatus == "different" && !string.IsNullOrWhiteSpace(issue.CheckSeen) && Same(blind, issue.CheckSeen);

        if (agreesCheck)
        {
            issue.ResolvedText = blind;
            issue.Basis = "the photo check and the blind re-read agree";
            return true;
        }
        if (agreesTranscript)
        {
            // A date, dose, frequency, ratio, number or negation is never settled by a split vote: the reads already disagreed about it,
            // so a blind read that joins the transcript's side is two readings against one. It counts only when the photo check
            // abstained ("unclear"); a check that disagreed, or no check at all, leaves it to the owner.
            if (highRisk && issue.CheckStatus != "unclear") return false;
            issue.ResolvedText = issue.Text;
            issue.Basis = "the blind re-read agrees with the transcript";
            return true;
        }
        if (!highRisk && writerText is { Length: > 0 } && Same(writerText, blind))
        {
            issue.ResolvedText = blind;
            issue.Basis = "the blind re-read matches a word verified for this candidate's handwriting";
            return true;
        }
        return false;
    }

    // ── memory keys ───────────────────────────────────────────────────────────

    /// <summary>The key a word pattern is matched on: its kind and the normalised, sorted readings the reads gave ("date|13/06/2020|18/06/2020").</summary>
    public static string AltKey(string kind, IEnumerable<string?> readings)
    {
        var parts = readings.Select(Loose).Where(s => s.Length > 0).Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToList();
        var key = kind + "|" + string.Join("|", parts);
        return key.Length <= 200 ? key : key[..200];
    }

    /// <summary>The box grown on every side by <paramref name="steps"/> steps of <paramref name="percentPerStep"/> percent of the page (the owner's "show wider crop").</summary>
    public static int[]? Widen(int[]? box, int steps, int percentPerStep)
    {
        if (box is not { Length: 4 }) return box;
        var grow = Math.Max(0, steps) * Math.Max(0, percentPerStep) * 10;
        return [Math.Max(0, box[0] - grow), Math.Max(0, box[1] - grow), Math.Min(1000, box[2] + grow), Math.Min(1000, box[3] + grow)];
    }

    /// <summary>
    /// Where a word probably sits on its line: the line box narrowed to the word's share of the line's characters, padded a little. Handwriting is
    /// not monospaced, so this is an estimate and the page labels it approximate. Null unless the word is found exactly once in the line and is
    /// clearly narrower than the line (otherwise the line box already is the word's place).
    /// </summary>
    public static int[]? WordBoxIn(int[]? lineBox, string? lineText, string? reading)
    {
        if (lineBox is not { Length: 4 } || string.IsNullOrWhiteSpace(lineText) || string.IsNullOrWhiteSpace(reading)) return null;
        var text = lineText.Trim();
        var word = reading.Trim();
        var at = text.IndexOf(word, StringComparison.OrdinalIgnoreCase);
        if (at < 0 || text.IndexOf(word, at + 1, StringComparison.OrdinalIgnoreCase) >= 0) return null;
        var width = lineBox[3] - lineBox[1];
        if (width <= 0 || lineBox[2] <= lineBox[0]) return null;
        var pad = Math.Max(10, width * 4 / 100);
        var x0 = Math.Clamp(lineBox[1] + (int)((long)width * at / text.Length) - pad, lineBox[1], lineBox[3]);
        var x1 = Math.Clamp(lineBox[1] + (int)((long)width * (at + word.Length) / text.Length) + pad, lineBox[1], lineBox[3]);
        if (x1 <= x0 || x1 - x0 >= width * 85 / 100) return null;
        return new[] { lineBox[0], x0, lineBox[2], x1 };
    }

    /// <summary>The crop on a coarse 20-unit grid, so a re-read of the same photograph with a slightly different box still matches.</summary>
    public static string BoxKey(int[]? box)
        => box is { Length: 4 } ? string.Join(",", box.Select(v => Math.Clamp(v, 0, 1000) / 20)) : "none";

    // ── locating a word in the transcript ─────────────────────────────────────

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c);

    public static List<int> Occurrences(string transcript, string text)
    {
        var found = new List<int>();
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(transcript)) return found;
        var from = 0;
        while (from <= transcript.Length - text.Length)
        {
            var i = transcript.IndexOf(text, from, StringComparison.Ordinal);
            if (i < 0) break;
            var end = i + text.Length;
            var leftOk = i == 0 || !IsWordChar(text[0]) || !IsWordChar(transcript[i - 1]);
            var rightOk = end >= transcript.Length || !IsWordChar(text[^1]) || !IsWordChar(transcript[end]);
            if (leftOk && rightOk) found.Add(i);
            from = i + Math.Max(1, text.Length);
        }
        return found;
    }

    private static readonly char[] Blanks = [' ', '\t', '\r', '\n'];

    /// <summary>An illegible-word marker such as "[?]" or "[illegible]": already says "not read", so nothing is rewritten.</summary>
    private static bool IsMarker(string text)
    {
        var t = text.Trim();
        return t.Length >= 3 && t[0] == '[' && t[^1] == ']';
    }

    public static string ContextBefore(string transcript, int start, int words = 3)
    {
        var head = transcript[..Math.Clamp(start, 0, transcript.Length)];
        var parts = head.Split(Blanks, StringSplitOptions.RemoveEmptyEntries);
        var take = parts.Skip(Math.Max(0, parts.Length - words)).ToArray();
        var joined = string.Join(' ', take);
        return joined.Length <= 120 ? joined : joined[^120..];
    }

    public static string ContextAfter(string transcript, int end, int words = 3)
    {
        var tail = transcript[Math.Clamp(end, 0, transcript.Length)..];
        var parts = tail.Split(Blanks, StringSplitOptions.RemoveEmptyEntries);
        var joined = string.Join(' ', parts.Take(words));
        return joined.Length <= 120 ? joined : joined[..120];
    }

    /// <summary>
    /// Where this item sits in the CURRENT transcript: the occurrence of its reading whose neighbouring words match best, then the stored
    /// occurrence number, then the only occurrence. Null when the reading is no longer in the transcript.
    /// </summary>
    public static int? Locate(string transcript, WordReviewItem item)
    {
        var at = Occurrences(transcript, item.Text);
        if (at.Count == 0) return null;
        if (at.Count == 1) return at[0];
        var wantBefore = Loose(item.Before);
        var wantAfter = Loose(item.After);
        var best = -1;
        var bestScore = -1;
        for (var k = 0; k < at.Count; k++)
        {
            var score = 0;
            if (wantBefore.Length > 0 && Loose(ContextBefore(transcript, at[k])).EndsWith(wantBefore, StringComparison.Ordinal)) score += 2;
            if (wantAfter.Length > 0 && Loose(ContextAfter(transcript, at[k] + item.Text.Length)).StartsWith(wantAfter, StringComparison.Ordinal)) score += 2;
            if (k == item.Occurrence) score += 1;
            if (score > bestScore) { bestScore = score; best = k; }
        }
        return best >= 0 ? at[best] : at[Math.Clamp(item.Occurrence, 0, at.Count - 1)];
    }

    /// <summary>
    /// Applies every decided item to the transcript at its own span and nowhere else (unchanged words stay as they were). An item whose reading
    /// is no longer in the transcript is left alone and reported in <paramref name="notApplied"/>. Pure.
    /// </summary>
    public static string Apply(string transcript, IReadOnlyList<WordReviewItem> items, List<string> notApplied)
    {
        var edits = new List<(int Start, int Length, string Replacement, bool WholeLine)>();
        foreach (var item in items)
        {
            var wantsEdit = item.Status switch
            {
                "confirmed" or "entered" or "memory" or "auto" => item.ResolvedText is not null && item.ResolvedText != item.Text,
                "removed" or "struck" => true,
                // An unreadable word is never kept as a guess: its span becomes the "[?]" marker the grader already treats as not the candidate's error.
                "illegible" => item.Origin != "line" && !IsMarker(item.Text),
                _ => false,
            };
            if (!wantsEdit) continue;
            var at = Locate(transcript, item);
            if (at is null)
            {
                notApplied.Add($"page {item.Page}: \"{item.Text}\"");
                continue;
            }
            var dropped = item.Status is "removed" or "struck";
            edits.Add((at.Value, item.Text.Length, dropped ? string.Empty : item.Status == "illegible" ? "[?]" : item.ResolvedText ?? string.Empty,
                dropped && item.Origin == "line"));
        }

        // From the end backwards, so an earlier edit never moves a later one. Two edits on the same span: the first stands.
        var text = transcript;
        var lastStart = int.MaxValue;
        foreach (var edit in edits.OrderByDescending(e => e.Start))
        {
            if (edit.Start + edit.Length > lastStart) continue;
            var start = edit.Start;
            var length = edit.Length;
            if (edit.WholeLine)
            {
                // A removed line takes its own line break with it.
                if (start + length < text.Length && text[start + length] == '\n') length++;
                else if (start > 0 && text[start - 1] == '\n') { start--; length++; }
            }
            text = text[..start] + edit.Replacement + text[(start + length)..];
            lastStart = edit.Start;
        }
        return System.Text.RegularExpressions.Regex.Replace(text, @"[ \t]{2,}", " ", System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2))
            .Replace("\n\n\n", "\n\n").Trim();
    }
}

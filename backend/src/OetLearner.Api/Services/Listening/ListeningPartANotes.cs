using System.Text;
using System.Text.RegularExpressions;

namespace OetLearner.Api.Services.Listening;

/// <summary>
/// Part A is a note-completion task: the candidate fills gaps in the printed notes. The review of a Part A
/// question must therefore show the printed note line the gap belongs to, not a generic question.
///
/// <para>
/// Some papers carry a placeholder stem on every Part A item ("See PDF", or one generic sentence repeated for all
/// twenty-four), so two unrelated answers appeared under the same prompt (spec LIS-07). The authoritative source is
/// the extract's authored note body (<c>ListeningExtract.NotesBodyMarkdown</c>): the Nth gap binds to the Nth Part A
/// question of that extract, exactly as the exam player renders it. This class reads that body only; it never
/// invents wording, and a body whose gaps do not line up with the questions yields no prompt at all.
/// </para>
/// </summary>
public static class ListeningPartANotes
{
    private const int MaxPromptLength = 240;

    private static readonly Regex GapRun = new(@"_{4,}", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
    private static readonly Regex GenericPrompt = new(
        @"^what does the speaker identify as the main clinical priority\??$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(2));

    /// <summary>True when a Part A prompt is empty or one of the known placeholders.</summary>
    public static bool IsPlaceholderPrompt(string? prompt)
    {
        var trimmed = (prompt ?? string.Empty).Trim();
        if (trimmed.Length == 0) return true;
        if (trimmed.Equals("See PDF", StringComparison.OrdinalIgnoreCase)) return true;
        return GenericPrompt.IsMatch(trimmed);
    }

    /// <summary>Neutral wording for a gap whose note line cannot be read; it claims nothing about the content.</summary>
    public static string FallbackPrompt(string extractCode, int gapNumber)
    {
        var extract = extractCode.Equals("A2", StringComparison.OrdinalIgnoreCase) ? "Extract 2" : "Extract 1";
        return $"Note-completion gap {gapNumber} ({extract})";
    }

    /// <summary>
    /// One prompt per gap, in note order. The target gap is shown as <c>(question number) ____</c>; any other gap on
    /// the same line stays a plain <c>____</c>. A bullet is prefixed with its section line (and, for a sub-bullet, its
    /// parent bullet) so a bare "____ – not effective" still says what it is about.
    /// </summary>
    /// <param name="notesBody">The authored note body for one Part A extract.</param>
    /// <param name="questionNumbers">The extract's question numbers in ascending order, one per gap.</param>
    public static IReadOnlyList<string> BuildGapPrompts(string? notesBody, IReadOnlyList<int> questionNumbers)
    {
        var prompts = new List<string>();
        if (string.IsNullOrWhiteSpace(notesBody)) return prompts;

        var context = string.Empty;      // nearest line that is not a bullet
        var parentBullet = string.Empty; // nearest level-1 bullet
        var gapOrdinal = 0;

        foreach (var raw in notesBody.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var trimmed = raw.Trim();
            if (trimmed == "---") continue;

            var kind = Classify(raw, out var level, out var body);
            var gapsInLine = GapRun.Matches(body).Count;

            if (gapsInLine > 0)
            {
                for (var gap = 0; gap < gapsInLine; gap++)
                {
                    var number = gapOrdinal < questionNumbers.Count ? questionNumbers[gapOrdinal] : gapOrdinal + 1;
                    var parts = new List<string>();
                    if (kind == LineKind.Bullet)
                    {
                        if (context.Length > 0) parts.Add(context);
                        if (level == 2 && parentBullet.Length > 0) parts.Add(parentBullet);
                    }

                    parts.Add(RenderLine(body, gap, number));
                    prompts.Add(Truncate(string.Join(" › ", parts)));
                    gapOrdinal++;
                }
            }

            var plain = Plain(body);
            if (kind != LineKind.Bullet)
            {
                context = plain;
                parentBullet = string.Empty;
            }
            else if (level == 1)
            {
                parentBullet = plain;
            }
        }

        return prompts;
    }

    private enum LineKind
    {
        Heading,
        Bullet,
        Context,
    }

    private static LineKind Classify(string raw, out int level, out string body)
    {
        level = 0;
        var trimmedStart = raw.TrimStart();

        if (trimmedStart.StartsWith('#'))
        {
            body = trimmedStart.TrimStart('#').Trim();
            return LineKind.Heading;
        }

        if (trimmedStart.StartsWith("- ", StringComparison.Ordinal))
        {
            var indent = raw.Length - trimmedStart.Length;
            level = indent >= 2 ? 2 : 1;
            body = trimmedStart[2..].Trim();
            return LineKind.Bullet;
        }

        body = raw.Trim();
        return LineKind.Context;
    }

    /// <summary>The line with the target gap numbered and every other gap left as a plain blank.</summary>
    private static string RenderLine(string body, int targetGap, int number)
    {
        var builder = new StringBuilder(body.Length + 8);
        var cursor = 0;
        var index = 0;
        foreach (Match match in GapRun.Matches(body))
        {
            builder.Append(body, cursor, match.Index - cursor);
            builder.Append(index == targetGap ? $"({number}) ____" : "____");
            cursor = match.Index + match.Length;
            index++;
        }

        builder.Append(body, cursor, body.Length - cursor);
        return builder.ToString().Trim();
    }

    private static string Plain(string body) => GapRun.Replace(body, "____").Trim();

    private static string Truncate(string value)
        => value.Length <= MaxPromptLength ? value : value[..(MaxPromptLength - 1)].TrimEnd() + "…";
}

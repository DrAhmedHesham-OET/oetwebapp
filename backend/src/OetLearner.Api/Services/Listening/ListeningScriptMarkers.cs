using System.Text;
using System.Text.RegularExpressions;

namespace OetLearner.Api.Services.Listening;

/// <summary>
/// Layout of a Listening script that was transcribed from a paper's own audio instead of being read from a PDF.
///
/// <para>
/// A printed script is split into sections by finding what is spoken at each boundary (see
/// <see cref="ListeningScriptParser"/>). A transcript made per audio section needs no such guess: every section is
/// written under its own marker, so Part A, Part B and Part C are exactly the audio they came from.
/// </para>
///
/// <code>
/// [[OET-LISTENING-SCRIPT v1 source=audio-transcript ...]]
/// [[SECTION A1]]
/// Narrator: ...
/// [[SECTION A2]]
/// ...
/// </code>
///
/// The first line is provenance (what produced the text, when, with which model and prompt revision). Anything before
/// the first section marker is ignored by the parser.
/// </summary>
public static class ListeningScriptMarkers
{
    public const string HeaderPrefix = "[[OET-LISTENING-SCRIPT";

    private static readonly Regex SectionLine = new(
        @"^\[\[SECTION (A1|A2|A|B|C1|C2|C)\]\][ \t]*$",
        RegexOptions.CultureInvariant | RegexOptions.Multiline,
        TimeSpan.FromSeconds(2));

    /// <summary>True when the text starts with the provenance header written by <see cref="Build"/>.</summary>
    public static bool IsMarked(string? text)
        => !string.IsNullOrWhiteSpace(text)
            && text.AsSpan().TrimStart().StartsWith(HeaderPrefix.AsSpan(), StringComparison.Ordinal);

    /// <summary>A numeric field of the provenance header (for example <c>revision=1</c>); 0 when the field is absent.</summary>
    public static int ReadHeaderNumber(string? text, string key)
    {
        if (!IsMarked(text)) return 0;

        var firstLine = text!.TrimStart().Split('\n', 2)[0];
        var match = Regex.Match(
            firstLine,
            $@"\b{Regex.Escape(key)}=(\d+)\b",
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));
        return match.Success && int.TryParse(match.Groups[1].Value, out var value) ? value : 0;
    }

    /// <summary>A text field of the provenance header (for example <c>model=gemini-3.5-flash+gemini-3.8-flash</c>); null when the field is absent.</summary>
    public static string? ReadHeaderValue(string? text, string key)
    {
        if (!IsMarked(text)) return null;

        var firstLine = text!.TrimStart().Split('\n', 2)[0];
        var match = Regex.Match(
            firstLine,
            $@"\b{Regex.Escape(key)}=([^\s\]]+)",
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));
        return match.Success ? match.Groups[1].Value : null;
    }

    /// <summary>The sections of a marked script in the order they were written; empty when there is none.</summary>
    public static IReadOnlyList<(string Code, string Body)> Split(string text)
    {
        var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        var matches = SectionLine.Matches(normalized);
        var sections = new List<(string Code, string Body)>(matches.Count);
        for (var i = 0; i < matches.Count; i++)
        {
            var start = matches[i].Index + matches[i].Length;
            var end = i + 1 < matches.Count ? matches[i + 1].Index : normalized.Length;
            sections.Add((matches[i].Groups[1].Value, normalized.Substring(start, end - start).Trim()));
        }

        return sections;
    }

    /// <summary>The stored text for a set of transcribed sections, with its provenance header.</summary>
    public static string Build(string header, IEnumerable<(string Code, string Body)> sections)
    {
        var builder = new StringBuilder();
        builder.Append(header.Trim()).Append('\n');
        foreach (var (code, body) in sections)
        {
            builder.Append("[[SECTION ").Append(code).Append("]]\n").Append(body.Trim()).Append('\n');
        }

        return builder.ToString();
    }
}

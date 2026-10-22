using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OetLearner.Api.Services.Listening;

/// <summary>How many of a Part A section's authored answers are heard in its transcript.</summary>
/// <param name="MissingQuestionNumbers">Questions whose answer (or any authored alternative) does not occur in the transcript.</param>
public sealed record AnswerKeyCoverage(int Total, int Hits, IReadOnlyList<int> MissingQuestionNumbers);

/// <summary>
/// Pure checks on a transcript that was produced from a paper's audio. Nothing here calls a provider or the database,
/// so every figure it yields can be reproduced from the stored text.
///
/// <para>
/// They are evidence, not proof: a Part A answer that is heard in the transcript shows the audio and the answer key
/// belong together; two recognisers that agree on the words show neither invented them. A figure below its threshold
/// is reported to the owner and, when severe, stops the transcript from being stored.
/// </para>
/// </summary>
public static class ListeningScriptTranscriptChecks
{
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(3);
    private const RegexOptions Invariant = RegexOptions.CultureInvariant;

    // [pause: 30 seconds], [beep], [?], [inaudible]
    private static readonly Regex Bracketed = new(@"\[[^\]\n]{0,80}\]", Invariant, MatchTimeout);

    // "Doctor: ", "Dr Ericson: ", "Nurse A: " at the start of a line.
    private static readonly Regex SpeakerPrefix = new(
        @"^[ \t]*[A-Z][A-Za-z0-9'’&./()-]*(?: [A-Za-z0-9'’&./()-]+){0,3}:[ \t]+",
        Invariant | RegexOptions.Multiline,
        MatchTimeout);

    private static readonly Regex LabelledLine = new(
        @"^[A-Z][A-Za-z0-9'’&./()-]*(?: [A-Za-z0-9'’&./()-]+){0,3}:\s+\S",
        Invariant,
        MatchTimeout);

    private static readonly Regex NotWord = new(@"[^\p{L}\p{N}\s]", Invariant, MatchTimeout);
    private static readonly Regex Spaces = new(@"\s+", Invariant, MatchTimeout);

    private static readonly Regex UncertainMark = new(
        @"\[\?\]|\[(?:inaudible|unclear)[^\]\n]{0,40}\]",
        Invariant | RegexOptions.IgnoreCase,
        MatchTimeout);

    private static readonly Dictionary<string, string> NumberWords = new(StringComparer.Ordinal)
    {
        ["zero"] = "0", ["one"] = "1", ["two"] = "2", ["three"] = "3", ["four"] = "4", ["five"] = "5",
        ["six"] = "6", ["seven"] = "7", ["eight"] = "8", ["nine"] = "9", ["ten"] = "10", ["eleven"] = "11",
        ["twelve"] = "12", ["thirteen"] = "13", ["fourteen"] = "14", ["fifteen"] = "15", ["sixteen"] = "16",
        ["seventeen"] = "17", ["eighteen"] = "18", ["nineteen"] = "19", ["twenty"] = "20", ["thirty"] = "30",
        ["forty"] = "40", ["fifty"] = "50", ["sixty"] = "60", ["seventy"] = "70", ["eighty"] = "80",
        ["ninety"] = "90", ["hundred"] = "100",
    };

    /// <summary>
    /// The comparable form of a text: cues and speaker labels removed, lower-cased, punctuation gone, spoken numbers as
    /// digits ("twenty five" and "25" both become <c>25</c>). Both sides of every comparison go through the same form.
    /// </summary>
    public static List<string> Tokens(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new List<string>();

        var t = Bracketed.Replace(text, " ");
        t = SpeakerPrefix.Replace(t, " ");
        t = t.ToLowerInvariant()
            .Replace("’", string.Empty)
            .Replace("'", string.Empty)
            .Replace('-', ' ')
            .Replace('–', ' ')
            .Replace('—', ' ');
        t = NotWord.Replace(t, " ");
        t = Spaces.Replace(t, " ").Trim();
        if (t.Length == 0) return new List<string>();

        var mapped = new List<string>();
        foreach (var token in t.Split(' '))
        {
            mapped.Add(NumberWords.TryGetValue(token, out var digits) ? digits : token);
        }

        return MergeTensAndUnits(mapped);
    }

    // "twenty" + "five" -> 25, so a transcript that says "twenty five" matches an answer written "25".
    private static List<string> MergeTensAndUnits(List<string> tokens)
    {
        var result = new List<string>(tokens.Count);
        for (var i = 0; i < tokens.Count; i++)
        {
            if (i + 1 < tokens.Count
                && tokens[i].Length == 2
                && tokens[i + 1].Length == 1
                && int.TryParse(tokens[i], NumberStyles.None, CultureInfo.InvariantCulture, out var tens)
                && int.TryParse(tokens[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var units)
                && tens is >= 20 and <= 90
                && tens % 10 == 0
                && units is >= 1 and <= 9)
            {
                result.Add((tens + units).ToString(CultureInfo.InvariantCulture));
                i++;
                continue;
            }

            result.Add(tokens[i]);
        }

        return result;
    }

    /// <summary>Spoken words in a section, cues and speaker labels excluded.</summary>
    public static int CountWords(string? text) => Tokens(text).Count;

    /// <summary>Places the transcriber itself marked as uncertain: <c>[?]</c>, <c>[inaudible]</c>, <c>[unclear]</c>.</summary>
    public static int CountUncertain(string? text)
        => string.IsNullOrEmpty(text) ? 0 : UncertainMark.Matches(text).Count;

    /// <summary>Share of non-cue lines that open with a speaker label (a transcript with no labels cannot be split into turns).</summary>
    public static double LabelledLineRatio(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0d;

        var total = 0;
        var labelled = 0;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('[') && line.EndsWith(']')) continue;
            total++;
            if (LabelledLine.IsMatch(line)) labelled++;
        }

        return total == 0 ? 0d : (double)labelled / total;
    }

    /// <summary>
    /// The speaker turns of a section: each non-cue line that opens with a speaker label, with its speaker and spoken words.
    /// A section a model wrote as ONE long narrator line has one turn, however many people speak in it.
    /// </summary>
    public static IReadOnlyList<(string Speaker, int Words)> Turns(string? text)
    {
        var turns = new List<(string Speaker, int Words)>();
        if (string.IsNullOrWhiteSpace(text)) return turns;

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || (line.StartsWith('[') && line.EndsWith(']'))) continue;

            var colon = line.IndexOf(':');
            if (colon <= 0 || !LabelledLine.IsMatch(line)) continue;
            turns.Add((line[..colon].Trim(), CountWords(line[(colon + 1)..])));
        }

        return turns;
    }

    public static bool ContainsPhrase(IReadOnlyList<string> haystack, IReadOnlyList<string> needle)
    {
        if (needle.Count == 0 || needle.Count > haystack.Count) return false;

        for (var i = 0; i <= haystack.Count - needle.Count; i++)
        {
            var j = 0;
            while (j < needle.Count && string.Equals(haystack[i + j], needle[j], StringComparison.Ordinal)) j++;
            if (j == needle.Count) return true;
        }

        return false;
    }

    /// <summary>For each question, whether the answer or any authored alternative is spoken in the section.</summary>
    public static AnswerKeyCoverage CoverAnswers(
        string? sectionText,
        IEnumerable<(int Number, IReadOnlyList<string> Variants)> answers)
    {
        var tokens = Tokens(sectionText);
        var missing = new List<int>();
        var total = 0;
        foreach (var (number, variants) in answers)
        {
            total++;
            var heard = false;
            foreach (var variant in variants)
            {
                var needle = Tokens(variant);
                if (needle.Count > 0 && ContainsPhrase(tokens, needle))
                {
                    heard = true;
                    break;
                }
            }

            if (!heard) missing.Add(number);
        }

        return new AnswerKeyCoverage(total, total - missing.Count, missing);
    }

    /// <summary>
    /// Agreement of two token sequences: twice the longest common subsequence over the combined length (1 = identical).
    /// Two independent recognisers hearing the same audio agree closely; a hallucinated or truncated transcript does not.
    /// </summary>
    public static double Agreement(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        if (a.Count == 0 || b.Count == 0) return 0d;

        var previous = new int[b.Count + 1];
        var current = new int[b.Count + 1];
        for (var i = 1; i <= a.Count; i++)
        {
            for (var j = 1; j <= b.Count; j++)
            {
                current[j] = string.Equals(a[i - 1], b[j - 1], StringComparison.Ordinal)
                    ? previous[j - 1] + 1
                    : Math.Max(previous[j], current[j - 1]);
            }

            (previous, current) = (current, previous);
            Array.Clear(current);
        }

        return 2d * previous[b.Count] / (a.Count + b.Count);
    }

    /// <summary>The canonical answer followed by every authored alternative, from the two stored answer fields.</summary>
    public static IReadOnlyList<string> ReadAnswerVariants(string? correctAnswerJson, string? acceptedSynonymsJson)
    {
        var variants = new List<string>();
        AddStrings(variants, correctAnswerJson);
        AddStrings(variants, acceptedSynonymsJson);
        return variants;
    }

    private static void AddStrings(List<string> into, string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return;

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.String)
            {
                AddTrimmed(into, root.GetString());
            }
            else if (root.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in root.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String) AddTrimmed(into, item.GetString());
                    else if (item.ValueKind == JsonValueKind.Number) AddTrimmed(into, item.GetRawText());
                }
            }
            else if (root.ValueKind == JsonValueKind.Number)
            {
                AddTrimmed(into, root.GetRawText());
            }
        }
        catch (JsonException)
        {
            // Stored as plain text rather than JSON.
            AddTrimmed(into, json);
        }
    }

    private static void AddTrimmed(List<string> into, string? value)
    {
        var trimmed = value?.Trim();
        if (!string.IsNullOrEmpty(trimmed)) into.Add(trimmed);
    }
}

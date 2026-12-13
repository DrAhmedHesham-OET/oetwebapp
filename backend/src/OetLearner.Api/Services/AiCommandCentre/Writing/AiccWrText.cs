using System.Globalization;
using System.Text.RegularExpressions;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

public sealed record AiccWrWordCountReport(int BodyWords, int Min, int Max, bool WithinBand, int Delta, string Convention);

/// <summary>The ONE word-count convention for a Model Answer (owner brief 5 Dec 2026, W-03/W-08): the LETTER BODY ONLY (introduction to closure; not
/// the date, address block, salutation, Re: line, closing or sign-off), counted by the Model Answer publish gate's own rule
/// (<see cref="WritingModelAnswerWordCounter"/>), because that gate is what blocks approval. The studio, the PDF and the gate therefore show the
/// same number. Before this, the studio counted whitespace tokens and showed 200 while the gate counted 201 for the same letter ("37.8" and
/// "mg/dL" are two words to the gate). Candidate grading keeps its own whitespace count, which is information only and never reduces a score.</summary>
public static class AiccWrWordCount
{
    public const string ConventionText = "Letter body only, counted by the Model Answer publish gate's rule (a decimal such as 37.8 or a unit such as mg/dL counts as two words).";

    /// <summary>The definition printed next to the count on the Model Answer PDF.</summary>
    public const string DefinitionText = "body only: the address, date, salutation, Re: line, closing and signature are not counted";

    /// <summary>Whitespace-delimited tokens of any text (the candidate-grading rule).</summary>
    public static int Count(string? text)
        => string.IsNullOrWhiteSpace(text) ? 0 : WritingSubmissionEvaluationPipeline.CountWords(text);

    /// <summary>The body words of a structured letter: its sentences, in order, by the publish gate's rule.</summary>
    public static int BodyWords(AiccWrLetter? letter)
        => letter is null ? 0 : WritingModelAnswerWordCounter.CountWords(string.Join(' ', letter.Sentences.Select(s => s.Text)));

    /// <summary>The body words of a full letter given as plain text (an existing approved model answer): the text between the Re:/Dear line and the sign-off.</summary>
    public static int BodyWordsOfLetterText(string? letterText)
        => WritingModelAnswerWordCounter.CountBodyWords(letterText);

    /// <summary>The same body counted by whitespace tokens (the candidate-grading rule). Kept only so the revalidation report can show the difference.</summary>
    public static int LegacyBodyWords(string? letterText) => Count(WritingModelAnswerWordCounter.ExtractBody(letterText));

    public static AiccWrWordCountReport Report(int words)
    {
        var min = Tunables.AiccWrWordMin.Value;
        var max = Tunables.AiccWrWordMax.Value;
        var delta = words < min ? words - min : words > max ? words - max : 0;
        return new AiccWrWordCountReport(words, min, max, words >= min && words <= max, delta, ConventionText);
    }

    /// <summary>Severity of a count: null inside the band, and Low outside it. WA-08 (owner decision, 13 Dec 2026): the band is the
    /// target, not a rule, so an out-of-band body is reported as information and never blocks a version or a clean pass.</summary>
    public static string? SeverityFor(int words)
    {
        var report = Report(words);
        return report.WithinBand ? null : AiccSeverities.Low;
    }

    /// <summary>The body length by BOTH counters (the plain whitespace count and the platform gate's own count, which counts a hyphenated word more strictly) and how
    /// many words it is outside the band by the stricter of the two (0 when it is inside by both). A model cannot count its own words, and a live draft was blocked
    /// at 201 words by one counter while the other said 200.</summary>
    public static (int Plain, int Platform, int Outside) Measure(AiccWrLetter? letter)
    {
        if (letter is null) return (0, 0, 0);
        var min = Tunables.AiccWrWordMin.Value;
        var max = Tunables.AiccWrWordMax.Value;
        var plain = Count(string.Join(' ', letter.Sentences.Select(s => s.Text)));
        var platform = BodyWords(letter);
        var high = Math.Max(plain, platform);
        var low = Math.Min(plain, platform);
        var outside = high > max ? high - max : low < min ? min - low : 0;
        return (plain, platform, outside);
    }

    /// <summary>The repair instruction for a letter that is outside the band by either counter: both exact counts, the middle of the band to aim for, how many words to
    /// change and every sentence's length. <paramref name="scopeNote"/> is added when the change must stay inside what an edit was asked to touch. Null when the
    /// letter is inside the band by both counters.</summary>
    public static string? RepairHint(AiccWrLetter letter, string? scopeNote = null)
    {
        var (plain, platform, outside) = Measure(letter);
        if (outside == 0) return null;
        var min = Tunables.AiccWrWordMin.Value;
        var max = Tunables.AiccWrWordMax.Value;
        var high = Math.Max(plain, platform);
        var mid = (min + max) / 2;
        var action = high > max ? $"Remove at least {high - max + 3} words" : $"Add at least {min - Math.Min(plain, platform) + 3} words";
        var perSentence = string.Join(", ", letter.Sentences.Select(s => $"{s.Id}={Count(s.Text)}"));
        return $"modelAnswer: word count. The platform's counter reads {platform} words and the plain whitespace count reads {plain}; BOTH must be {min} to {max}. Aim for about {mid} words so a small miscount cannot push it outside. {action}, changing as few sentences as possible and keeping every fact and source reference. Words per sentence now: {perSentence}."
               + (string.IsNullOrWhiteSpace(scopeNote) ? string.Empty : " " + scopeNote);
    }
}

public sealed record AiccWrDateRef(int Day, int Month, int? Year, string Raw);

public sealed record AiccWrMeasure(string Value, string Unit, string Raw);

/// <summary>Pulls dates, doses and measurements, and plain numbers out of free text so a model-answer sentence can be compared with the case
/// notes it cites. Pure. Dates are read day first (the OET case-note convention); two-digit years follow the usual pivot.</summary>
public static class AiccWrQuantities
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);
    private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static readonly string[] MonthNames =
        ["january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december"];

    private static readonly Regex WrittenDate = new(
        @"\b(?<d>\d{1,2})(?:st|nd|rd|th)?\s+(?<m>January|February|March|April|May|June|July|August|September|October|November|December|Jan|Feb|Mar|Apr|Jun|Jul|Aug|Sept|Sep|Oct|Nov|Dec)\.?(?:\s*,?\s*(?<y>\d{4}))?\b",
        Opts, Timeout);

    private static readonly Regex NumericDate = new(@"(?<![\d/.])(?<d>\d{1,2})[/.](?<m>\d{1,2})[/.](?<y>\d{4}|\d{2})(?![\d/])", Opts, Timeout);

    private static readonly Regex TimeOfDay = new(@"\b\d{1,2}(?:[:.]\d{2})?\s*(?:am|pm)\b|\b\d{1,2}:\d{2}\b", Opts, Timeout);

    private const string UnitPattern =
        @"(?:mmol/l|mg/dl|g/l|mmhg|mcg|µg|μg|mg|ug|kg|ml|cm|mm|bpm|kpa|iu|units?|°\s?c|°\s?f|g|%)";

    private static readonly Regex Measure = new(
        @"(?<![\d.,])(?<v>\d+(?:\.\d+)?)\s*(?<u>" + UnitPattern + @")(?![A-Za-z])", Opts, Timeout);

    private static readonly Regex Digits = new(@"(?<![\d.,])(?:\d{1,3}(?:,\d{3})+(?:\.\d+)?|\d+(?:\.\d+)?)", Opts, Timeout);

    private static readonly Regex Words = new(
        @"\b(?:(?<t>twenty|thirty|forty|fifty|sixty|seventy|eighty|ninety)(?:[-\s](?<u>one|two|three|four|five|six|seven|eight|nine))?|(?<w>zero|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen))\b",
        Opts, Timeout);

    private static readonly Dictionary<string, int> Small = new(StringComparer.OrdinalIgnoreCase)
    {
        ["zero"] = 0, ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5, ["six"] = 6, ["seven"] = 7, ["eight"] = 8,
        ["nine"] = 9, ["ten"] = 10, ["eleven"] = 11, ["twelve"] = 12, ["thirteen"] = 13, ["fourteen"] = 14, ["fifteen"] = 15,
        ["sixteen"] = 16, ["seventeen"] = 17, ["eighteen"] = 18, ["nineteen"] = 19,
    };

    private static readonly Dictionary<string, int> Tens = new(StringComparer.OrdinalIgnoreCase)
    {
        ["twenty"] = 20, ["thirty"] = 30, ["forty"] = 40, ["fifty"] = 50, ["sixty"] = 60, ["seventy"] = 70, ["eighty"] = 80, ["ninety"] = 90,
    };

    public static string NormaliseNumber(string raw)
    {
        var clean = raw.Replace(",", "");
        return decimal.TryParse(clean, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
            ? d.ToString("0.############################", CultureInfo.InvariantCulture)
            : clean;
    }

    private static string NormaliseUnit(string raw)
    {
        var u = raw.Replace(" ", "").ToLowerInvariant();
        return u switch
        {
            "µg" or "μg" or "ug" => "mcg",
            "unit" => "units",
            "°c" => "°c",
            "°f" => "°f",
            _ => u,
        };
    }

    private static int FullYear(int raw) => raw >= 100 ? raw : raw <= 69 ? 2000 + raw : 1900 + raw;

    private static int? MonthNumber(string raw)
    {
        var key = raw.Trim().TrimEnd('.').ToLowerInvariant();
        for (var i = 0; i < MonthNames.Length; i++)
            if (MonthNames[i] == key || (key.Length >= 3 && MonthNames[i].StartsWith(key, StringComparison.Ordinal))) return i + 1;
        return null;
    }

    public static IReadOnlyList<AiccWrDateRef> Dates(string? text)
    {
        var list = new List<AiccWrDateRef>();
        if (string.IsNullOrWhiteSpace(text)) return list;
        try
        {
            foreach (Match m in WrittenDate.Matches(text))
            {
                if (MonthNumber(m.Groups["m"].Value) is not { } month) continue;
                int? year = m.Groups["y"].Success ? int.Parse(m.Groups["y"].Value, CultureInfo.InvariantCulture) : null;
                list.Add(new AiccWrDateRef(int.Parse(m.Groups["d"].Value, CultureInfo.InvariantCulture), month, year, m.Value));
            }

            foreach (Match m in NumericDate.Matches(text))
            {
                var day = int.Parse(m.Groups["d"].Value, CultureInfo.InvariantCulture);
                var month = int.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture);
                if (day is < 1 or > 31 || month is < 1 or > 12) continue;
                list.Add(new AiccWrDateRef(day, month, FullYear(int.Parse(m.Groups["y"].Value, CultureInfo.InvariantCulture)), m.Value));
            }
        }
        catch (RegexMatchTimeoutException)
        {
            // A pathological text yields no dates; the other checks still run.
        }

        return list;
    }

    /// <summary>True when two date readings are the same day and month, and the same year when both state one.</summary>
    public static bool SameDate(AiccWrDateRef a, AiccWrDateRef b)
        => a.Day == b.Day && a.Month == b.Month && (a.Year is null || b.Year is null || a.Year == b.Year);

    /// <summary>Doses and measurements: a number with a unit. Unit names are normalised (µg, ug and mcg are one unit).</summary>
    public static IReadOnlyList<AiccWrMeasure> Measures(string? text)
    {
        var list = new List<AiccWrMeasure>();
        if (string.IsNullOrWhiteSpace(text)) return list;
        try
        {
            foreach (Match m in Measure.Matches(text))
                list.Add(new AiccWrMeasure(NormaliseNumber(m.Groups["v"].Value), NormaliseUnit(m.Groups["u"].Value), m.Value.Trim()));
        }
        catch (RegexMatchTimeoutException)
        {
            // See Dates.
        }

        return list;
    }

    private static string StripDatesAndTimes(string text)
    {
        try
        {
            text = WrittenDate.Replace(text, " ");
            text = NumericDate.Replace(text, " ");
            return TimeOfDay.Replace(text, " ");
        }
        catch (RegexMatchTimeoutException)
        {
            return text;
        }
    }

    /// <summary>Plain numbers in a text, dates and clock times removed first. <paramref name="includeWords"/> adds numbers written as words
    /// (a model answer spells descriptive numbers out; the notes keep digits). <paramref name="includeOne"/> keeps "one", which is also a
    /// pronoun, so a sentence reading uses false and a case-note reading uses true.</summary>
    public static IReadOnlySet<string> Numbers(string? text, bool includeWords, bool includeOne)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(text)) return set;
        var stripped = StripDatesAndTimes(text);
        try
        {
            foreach (Match m in Digits.Matches(stripped)) set.Add(NormaliseNumber(m.Value));
            // A note's "vomited twice" states the figure 2. Case-note reading only: a letter's "twice daily" is nothing to prove.
            if (includeWords && includeOne && Regex.IsMatch(stripped, @"\btwice\b", Opts, Timeout)) set.Add("2");
            if (includeWords)
            {
                foreach (Match m in Words.Matches(stripped))
                {
                    if (m.Groups["t"].Success)
                    {
                        var value = Tens[m.Groups["t"].Value];
                        if (m.Groups["u"].Success) value += Small[m.Groups["u"].Value];
                        set.Add(value.ToString(CultureInfo.InvariantCulture));
                    }
                    else if (m.Groups["w"].Success)
                    {
                        var word = m.Groups["w"].Value;
                        if (!includeOne && word.Equals("one", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!includeOne && word.Equals("zero", StringComparison.OrdinalIgnoreCase)) continue;
                        set.Add(Small[word].ToString(CultureInfo.InvariantCulture));
                    }
                }
            }
        }
        catch (RegexMatchTimeoutException)
        {
            // See Dates.
        }

        return set;
    }

    private static readonly Regex AgePhrase = new(@"\b(?<a>\d{1,3})[-\s]years?[-\s]old\b|\baged\s+(?<b>\d{1,3})\b", Opts, Timeout);

    /// <summary>Ages a sentence states ("a 45-year-old", "aged 45"), as numbers: they may be computed from a date of birth rather than quoted.</summary>
    public static IReadOnlySet<string> StatedAges(string? text)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(text)) return set;
        try
        {
            foreach (Match m in AgePhrase.Matches(text))
                set.Add(NormaliseNumber(m.Groups["a"].Success ? m.Groups["a"].Value : m.Groups["b"].Value));
        }
        catch (RegexMatchTimeoutException)
        {
            // See Dates.
        }

        return set;
    }
}


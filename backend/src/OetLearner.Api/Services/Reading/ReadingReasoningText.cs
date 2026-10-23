using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Reading;

/// <summary>One answer option of a Reading question as the candidate sees it.</summary>
public sealed record ReadingOptionView(string Key, string Text);

/// <summary>Parsing of <see cref="ReadingQuestion.OptionsJson"/>, <see cref="ReadingQuestion.CorrectAnswerJson"/> and the public numbering.</summary>
public static class ReadingQuestionOptions
{
    /// <summary>
    /// Options keyed A, B, C ... by position. A string that is only the key letter (Part A matching stores
    /// <c>["A","B","C","D"]</c>) has empty text: the letter is the whole option.
    /// </summary>
    public static IReadOnlyList<ReadingOptionView> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<ReadingOptionView>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var list = new List<ReadingOptionView>();
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                var index = 0;
                foreach (var element in doc.RootElement.EnumerateArray())
                {
                    var key = LetterFor(index);
                    string? text = null;
                    if (element.ValueKind == JsonValueKind.String)
                    {
                        text = element.GetString();
                    }
                    else if (element.ValueKind == JsonValueKind.Object)
                    {
                        var value = ReadString(element, "value") ?? ReadString(element, "letter");
                        text = ReadString(element, "label") ?? ReadString(element, "text") ?? ReadString(element, "title") ?? value;
                        if (value is { Length: 1 } && char.IsLetter(value[0])) key = value.ToUpperInvariant();
                    }

                    index++;
                    text = (text ?? string.Empty).Trim();
                    if (text.Length == 1 && string.Equals(text, key, StringComparison.OrdinalIgnoreCase)) text = string.Empty;
                    list.Add(new ReadingOptionView(key, text));
                }
            }
            else if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in doc.RootElement.EnumerateObject())
                {
                    if (property.Name.Length == 1 && char.IsLetter(property.Name[0]) && property.Value.ValueKind == JsonValueKind.String)
                    {
                        list.Add(new ReadingOptionView(property.Name.ToUpperInvariant(), property.Value.GetString()?.Trim() ?? string.Empty));
                    }
                }
            }

            return list;
        }
        catch (JsonException)
        {
            return Array.Empty<ReadingOptionView>();
        }
    }

    /// <summary>Every form the approved key lists (a string, or an array of strings). First = the primary answer.</summary>
    public static IReadOnlyList<string> DecodeAnswers(string? correctAnswerJson, string? acceptedSynonymsJson = null)
    {
        var answers = new List<string>();
        AddJsonStrings(answers, correctAnswerJson);
        AddJsonStrings(answers, acceptedSynonymsJson);
        return answers
            .Select(a => a.Trim())
            .Where(a => a.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>The number printed on the candidate's paper: Part C runs 7-22, so it is the internal order + 6.</summary>
    public static int PublicNumber(string partCode, int displayOrder)
        => string.Equals(partCode, "C", StringComparison.OrdinalIgnoreCase) ? displayOrder + 6 : displayOrder;

    private static void AddJsonStrings(List<string> into, string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            switch (doc.RootElement.ValueKind)
            {
                case JsonValueKind.String:
                    into.Add(doc.RootElement.GetString() ?? string.Empty);
                    break;
                case JsonValueKind.Array:
                    foreach (var element in doc.RootElement.EnumerateArray())
                    {
                        if (element.ValueKind == JsonValueKind.String) into.Add(element.GetString() ?? string.Empty);
                        else if (element.ValueKind == JsonValueKind.Number) into.Add(element.ToString());
                    }
                    break;
                case JsonValueKind.Number:
                    into.Add(doc.RootElement.ToString());
                    break;
            }
        }
        catch (JsonException)
        {
            into.Add(json.Trim());
        }
    }

    private static string LetterFor(int index) => ((char)('A' + Math.Min(index, 25))).ToString();

    private static string? ReadString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}

/// <summary>Outcome of checking a quotation against the exam paper's own text.</summary>
public sealed record ReadingQuoteCheck(bool Ok, string Mode, double Coverage, string? FailedFragment);

/// <summary>
/// Deterministic helpers behind the Reading "Source Evidence &amp; Reasoning" pipeline: text normalisation, the
/// verbatim-quotation check, the question fingerprint and the placeholder detector. No model, no database.
/// </summary>
public static class ReadingReasoningText
{
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex TokenPattern = new(@"[\p{L}\p{N}]+", RegexOptions.Compiled);
    private static readonly Regex EllipsisSplit = new(@"\s*(?:…|\.{3}|\[\s*\.\.\.\s*\])\s*", RegexOptions.Compiled);
    private static readonly Regex KeyOnlyWording = new(@"\b(?:printed|official|answer)[\s-]+key\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// Lower-cases, folds ligatures and typographic quotes/dashes (the PDF text layer and a model reply disagree on
    /// them), drops zero-width characters and collapses every run of whitespace.
    /// </summary>
    public static string Normalise(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var sb = new StringBuilder(text.Length);
        foreach (var raw in SafeFold(text))
        {
            var ch = raw switch
            {
                '‘' or '’' or 'ʼ' => '\'',
                '“' or '”' => '"',
                '‐' or '‑' or '‒' or '–' or '—' or '−' => '-',
                '­' or '​' or '‌' or '‍' or '﻿' => '\0',
                _ => raw,
            };
            if (ch == '\0') continue;
            sb.Append(char.IsWhiteSpace(ch) ? ' ' : char.ToLowerInvariant(ch));
        }

        return Whitespace.Replace(sb.ToString(), " ").Trim();
    }

    /// <summary>NFKC folds ligatures; a lone surrogate in a garbled PDF text layer makes it throw, so fall back to the raw text.</summary>
    private static string SafeFold(string text)
    {
        try { return text.Normalize(NormalizationForm.FormKC); }
        catch (ArgumentException) { return text; }
    }

    public static string[] Tokenise(string normalised)
        => TokenPattern.Matches(normalised).Select(m => m.Value).ToArray();

    public static string Sha256Hex(string value)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    /// <summary>The paper text the evidence is checked against, collapsed to single spaces (kept readable for the model).</summary>
    public static string CollapseForPrompt(string? text)
        => Whitespace.Replace((text ?? string.Empty).Replace(' ', ' '), " ").Trim();

    /// <summary>Short stable version of a source text: changes only when the words change.</summary>
    public static string SourceVersion(string? sourceText)
        => Sha256Hex(Normalise(sourceText))[..12];

    /// <summary>Short stable version of the approved key and its accepted forms.</summary>
    public static string AnswerKeyVersion(ReadingQuestion question)
        => Sha256Hex((question.CorrectAnswerJson ?? string.Empty) + "\u001f" + (question.AcceptedSynonymsJson ?? string.Empty))[..12];

    /// <summary>
    /// Identity of the question a reasoning row was written for: part, order, type, stem, options, approved key and accepted
    /// forms. A changed question or key therefore stops the stored row being served at once.
    /// </summary>
    public static string QuestionFingerprint(ReadingQuestion question, string partCode)
        => Sha256Hex(string.Join(
            '\u001f',
            "rq1",
            partCode,
            question.DisplayOrder,
            (int)question.QuestionType,
            Normalise(question.Stem),
            Normalise(question.OptionsJson),
            question.CorrectAnswerJson ?? string.Empty,
            question.AcceptedSynonymsJson ?? string.Empty));

    /// <summary>True for a missing, very short or key-only explanation ("Printed key Sample 3 Part A Q1 = B").</summary>
    public static bool IsKeyOnlyPlaceholder(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return true;
        var trimmed = text.Trim();
        return trimmed.Length < 25 || KeyOnlyWording.IsMatch(trimmed);
    }

    public static bool MentionsKeyWording(string? text)
        => !string.IsNullOrWhiteSpace(text) && KeyOnlyWording.IsMatch(text);

    private static readonly Regex RuleIdMark = new(
        @"\s*\(\s*R\d{1,2}(?:\.\d+)?(?:\s*[,;/&]\s*R?\d{1,2}(?:\.\d+)?)*\s*\)", RegexOptions.Compiled);
    private static readonly Regex GeneratorMark = new(
        @"\bAI[\s-]*generated(?:\s+advisory)?(?:\s+(?:reasoning|explanation|note))?\s*[:.\-–—]*\s*",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex AdvisoryWord = new(@"\badvisory\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex BareRuleId = new(@"\bR\d{2}\.\d+\b", RegexOptions.Compiled);
    private static readonly Regex GroundedInRule = new(
        @"(?:\b(?:this|it)\s+is\s+)?\b(?:grounded\s+in|based\s+on|per|see|under|applying|applies)\s+R\d{2}\.\d+(?:\s*(?:,|and|&)\s*R?\d{2}\.\d+)*\s*[.;,]?",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex AdvisorySentence = new(
        @"(?<=^|[.!?]\s)[^.!?]*\b(?:advisory|does\s+not\s+(?:change|affect)\s+(?:your\s+)?(?:marks?|scores?)|not\s+a\s+replacement\s+for)\b[^.!?]*[.!?]?\s*",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex PageNumber = new(
        @"\s*[,;(]?\s*\bpages?\s+\d+(?:\s*[-–]\s*\d+)?\)?",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>A reference without the page number the model likes to add ("Text C, treatment section, page 407").</summary>
    public static string StripPageNumber(string? reference)
        => PageNumber.Replace(reference ?? string.Empty, string.Empty).Trim().TrimEnd(',', ';', ' ');

    /// <summary>
    /// The model talking about its own input instead of the paper ("the supplied extraction", "cannot be provided").
    /// A bare "extraction" or "garbled" is the paper's own word (pentane extraction, biocompatibility extraction, slurred or
    /// garbled speech), so only the phrases that can only mean the input are matched here.
    /// </summary>
    private static readonly Regex MetaWording = new(
        @"\b(?:extracted\s+text|text\s+layer|supplied\s+(?:text|excerpt|extraction)|the\s+extraction|cannot\s+be\s+provided|without\s+inventing|\bOCR\b|garbled\s+(?:text|extraction)|the\s+text\s+is\s+garbled)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// Removes what a grounded prompt makes a model add and a candidate must never see: rule ids such as "(R05.1)" and
    /// "AI-generated advisory" labels. Applied to the model's own words, never to the quotation from the paper.
    /// </summary>
    public static string StripGeneratorMarks(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var cleaned = RuleIdMark.Replace(text, string.Empty);
        cleaned = GroundedInRule.Replace(cleaned, " ");
        cleaned = BareRuleId.Replace(cleaned, string.Empty);
        // Labels first ("AI-generated advisory: <the real sentence>"): only then is a sentence that still says "advisory" a
        // disclaimer ("This explanation is advisory and does not change your marks"), which is dropped whole.
        cleaned = GeneratorMark.Replace(cleaned, " ");
        cleaned = AdvisorySentence.Replace(cleaned, string.Empty);
        cleaned = Whitespace.Replace(cleaned, " ").Trim();
        return cleaned.TrimStart(':', '-', '–', '—', ' ');
    }

    /// <summary>True if the text still carries a rule id or an advisory / AI-generated label.</summary>
    public static bool HasGeneratorMarks(string? text)
        => !string.IsNullOrWhiteSpace(text)
           && (RuleIdMark.IsMatch(text) || BareRuleId.IsMatch(text) || GeneratorMark.IsMatch(text) || AdvisoryWord.IsMatch(text)
               || MetaWording.IsMatch(text));

    /// <summary>Letters and digits only: lets a quotation match a text layer that runs words together or spaces letters apart.</summary>
    public static string CompactAlphanumeric(string normalised)
    {
        var sb = new StringBuilder(normalised.Length);
        foreach (var ch in normalised)
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(ch);
        }

        return sb.ToString();
    }

    /// <summary>
    /// True when the text still has the PDF's letter-spacing ("T r ea tmen t"): a large share of one-letter words other than
    /// "a" and "I". A candidate must never be shown it as a quotation. A single letter that belongs to an abbreviation or a
    /// hyphenated code is not letter-spacing — "e.g." (e, g), "SP-B and SP-C" (b, c) and "i.v." are ordinary print — so those
    /// are not counted.
    /// </summary>
    public static bool LooksLetterSpaced(string? text)
    {
        var normalised = Normalise(text);
        if (normalised.Length == 0) return false;
        var tokens = 0;
        var singles = 0;
        foreach (Match match in TokenPattern.Matches(normalised))
        {
            tokens++;
            if (match.Length != 1 || !char.IsLetter(match.Value[0]) || match.Value is "a" or "i") continue;
            // The character in front of the letter: a full stop ("e.g."), a hyphen or slash ("SP-B", "i/v") or an opening
            // bracket with a spaced code ("( b") is part of printed shorthand, not of a letter-spaced word.
            var at = match.Index - 1;
            while (at >= 0 && normalised[at] == ' ') at--;
            if (at >= 0 && normalised[at] is '.' or '-' or '/') continue;
            singles++;
        }

        return tokens >= 6 && singles / (double)tokens > 0.15;
    }

    /// <summary>
    /// Every fragment of <paramref name="evidence"/> (separated by "…" or "...") must be found in the paper text: as an exact
    /// substring, or with every word present in order inside a short window of the source (the PDF text layer interleaves
    /// columns, so a sentence is not always contiguous).
    ///
    /// <para>
    /// A bullet list in the paper is written with an ellipsis between its items ("Hydrocolloids … concerns about use for
    /// infected wounds"), so one side of that ellipsis is a single word or a two-word heading. Those short fragments are
    /// verified like any other rather than refused as "too short": the quotation as a whole must still hold at least five
    /// words and one fragment of at least three words, and every fragment must be found in the paper.
    /// </para>
    /// </summary>
    public static ReadingQuoteCheck CheckQuote(string? evidence, string sourceNormalised, string[] sourceTokens)
    {
        var fragments = EllipsisSplit.Split(evidence ?? string.Empty)
            .Select(f => f.Trim().Trim('"', '“', '”', '\'', ' '))
            .Where(f => f.Length > 0)
            .ToList();
        if (fragments.Count == 0) return new ReadingQuoteCheck(false, "none", 0, null);

        var mode = "exact";
        var worst = 1.0;
        var totalTokens = 0;
        var longest = 0;
        string? sourceCompact = null;
        foreach (var fragment in fragments)
        {
            var normalised = Normalise(fragment);
            var tokens = Tokenise(normalised);
            if (tokens.Length == 0) continue;
            totalTokens += tokens.Length;
            longest = Math.Max(longest, tokens.Length);
            if (sourceNormalised.Contains(normalised, StringComparison.Ordinal)) continue;

            // The PDF text layer sometimes runs words together or spaces letters apart; a quotation written as it should
            // read still matches when only letters and digits are compared. Only a substantial phrase is compared this way.
            sourceCompact ??= CompactAlphanumeric(sourceNormalised);
            var compact = CompactAlphanumeric(normalised);
            if (tokens.Length >= 3 && compact.Length >= 12 && sourceCompact.Contains(compact, StringComparison.Ordinal))
            {
                if (mode == "exact") mode = "spaced";
                continue;
            }

            var coverage = BestWindowCoverage(tokens, sourceTokens);
            if (coverage < 0.9) return new ReadingQuoteCheck(false, "none", coverage, fragment);
            mode = "windowed";
            worst = Math.Min(worst, coverage);
        }

        // A quotation of scattered short words proves nothing; it must still contain one real phrase.
        if (totalTokens < 5 || longest < 3) return new ReadingQuoteCheck(false, "short", 0, null);
        return new ReadingQuoteCheck(true, mode, mode == "windowed" ? worst : 1.0, null);
    }

    /// <summary>Best fraction of <paramref name="quote"/> tokens found in order within a bounded window of the source.</summary>
    private static double BestWindowCoverage(string[] quote, string[] source)
    {
        if (quote.Length == 0 || source.Length == 0) return 0;
        var best = 0.0;
        var startTokens = new HashSet<string>(quote.Take(3), StringComparer.Ordinal);
        for (var start = 0; start < source.Length; start++)
        {
            if (!startTokens.Contains(source[start])) continue;
            var j = 0;
            var p = start;
            var matched = 0;
            var limit = start + quote.Length * 2 + 20;
            while (j < quote.Length && p < source.Length && p <= limit)
            {
                if (source[p] == quote[j])
                {
                    matched++;
                    j++;
                    p++;
                    continue;
                }

                var found = -1;
                for (var k = 1; k <= 8 && p + k < source.Length; k++)
                {
                    if (source[p + k] == quote[j]) { found = p + k; break; }
                }

                if (found >= 0)
                {
                    matched++;
                    j++;
                    p = found + 1;
                }
                else
                {
                    j++;
                }
            }

            best = Math.Max(best, matched / (double)quote.Length);
            if (best >= 0.999) break;
        }

        return best;
    }
}

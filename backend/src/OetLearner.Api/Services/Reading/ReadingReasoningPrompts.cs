using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Reading;

/// <summary>Everything the reasoning prompt and the validator need to know about one question. Built from the stored question only.</summary>
public sealed record ReadingReasoningBrief(
    string QuestionId,
    string PartCode,
    int QuestionNumber,
    ReadingQuestionType QuestionType,
    string Stem,
    IReadOnlyList<ReadingOptionView> Options,
    IReadOnlyList<string> Answers,
    string? AuthoredEvidence,
    string? AuthoredRationale)
{
    public string PrimaryAnswer => Answers.Count > 0 ? Answers[0] : string.Empty;

    public bool IsMatching => QuestionType == ReadingQuestionType.MatchingTextReference;

    public bool IsMultipleChoice => QuestionType is ReadingQuestionType.MultipleChoice3
        or ReadingQuestionType.MultipleChoice4
        or ReadingQuestionType.MultipleChoiceFlexible;

    public string? PrimaryOptionText => Options
        .FirstOrDefault(o => string.Equals(o.Key, PrimaryAnswer, StringComparison.OrdinalIgnoreCase))?.Text;

    public static ReadingReasoningBrief From(ReadingQuestion question, string partCode)
    {
        var authoredEvidence = ReadingReasoningText.IsKeyOnlyPlaceholder(question.EvidenceSentence) ? null : question.EvidenceSentence!.Trim();
        var authoredRationale = ReadingReasoningText.IsKeyOnlyPlaceholder(question.ExplanationMarkdown) ? null : question.ExplanationMarkdown!.Trim();
        return new ReadingReasoningBrief(
            question.Id,
            partCode,
            ReadingQuestionOptions.PublicNumber(partCode, question.DisplayOrder),
            question.QuestionType,
            (question.Stem ?? string.Empty).Trim(),
            ReadingQuestionOptions.Parse(question.OptionsJson),
            ReadingQuestionOptions.DecodeAnswers(question.CorrectAnswerJson, question.AcceptedSynonymsJson),
            authoredEvidence,
            authoredRationale);
    }
}

/// <summary>The model's structured reasoning for one question, before and after validation.</summary>
public sealed record ReadingReasoningDraft(
    string SourceReference,
    string SourceEvidence,
    string Meaning,
    string WhyCorrect,
    string? WhyNotOthers);

public sealed record ReadingReasoningVerdict(bool Ok, string? Reason, string? Detail, string? QuoteMode);

/// <summary>Prompt text for the authoring-time reasoning pipeline and parsing of the model's replies.</summary>
public static class ReadingReasoningPrompts
{
    public const string GenerateTemplateId = "reading.reasoning.v1";
    public const string SupportTemplateId = "reading.reasoning-check.v1";

    /// <summary>Version stamped on every stored row; bump when the prompt or the validator rules change meaningfully.</summary>
    public const string PromptBase = "reading-reasoning-2026-10-23.3";

    /// <summary>Bump when only the cleaning or the checks change: held questions are tried again, written text is kept.</summary>
    public const string ChecksRevision = "c2";

    public const string PromptVersion = PromptBase + "+" + ChecksRevision;

    /// <summary>True when the stored version was written by the current prompt, whatever the checks revision.</summary>
    public static bool SamePrompt(string? stored)
        => stored is not null && string.Equals(stored.Split('+')[0], PromptBase, StringComparison.Ordinal);

    private static int MaxSourceCharacters => Tunables.ReadingReasoningMaxSourceChars.Value;

    public static string BuildGenerationPrompt(ReadingReasoningBrief brief, string sourceText, string? retryHint)
    {
        // shared_first (admin switch, off by default) puts the exam text in front of the question so a provider that remembers
        // the unchanged start of a request can reuse it across the questions of a part. The question block itself is unchanged.
        var sharedFirst = Tunables.ReadingReasoningPromptSharedFirst;
        var sb = new StringBuilder();
        sb.AppendLine("You are preparing the \"Source Evidence & Reasoning\" panel an OET Reading candidate reads after finishing a practice paper.");
        sb.AppendLine("The approved answer below is FIXED and correct. Do not question, change or hedge it: reason about it.");
        sb.AppendLine(sharedFirst
            ? "Use ONLY the exam text supplied below, before the question. Never use outside knowledge and never invent wording."
            : "Use ONLY the exam text supplied at the end. Never use outside knowledge and never invent wording.");
        sb.AppendLine();
        if (sharedFirst)
        {
            AppendExamText(sb, brief, sourceText);
            AppendQuestionBlock(sb, brief);
        }
        else
        {
            AppendQuestionBlock(sb, brief);
            AppendExamText(sb, brief, sourceText);
        }

        sb.AppendLine("Reply with ONE JSON object and nothing else, with exactly these fields:");
        sb.AppendLine("{");
        sb.AppendLine("  \"sourceReference\": \"where in the exam text the evidence is, e.g. 'Text C', 'Extract 3', 'Text 1, paragraph 4'\",");
        sb.AppendLine("  \"sourceEvidence\": \"the exact words from the exam text that support the approved answer, copied character for character; if you need two separate stretches join them with ' … '; 8 to 60 words in total\",");
        sb.AppendLine("  \"meaning\": \"one or two plain-English sentences: what the writer means in context\",");
        sb.AppendLine("  \"whyCorrect\": \"two or three sentences: how that meaning establishes the approved answer, naming the wording of the question or option it matches\",");
        sb.AppendLine("  \"whyNotOthers\": \"one or two sentences on the most tempting wrong option and why the text rules it out; an empty string when there is none or the question is not multiple choice\"");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("Rules:");
        sb.AppendLine("- Quote only wording that appears in the exam text above. Keep every word and punctuation mark as printed; do not shorten it inside a sentence or reword it.");
        sb.AppendLine("- The PDF text layer sometimes runs words together (\"thepharmacological\") or spaces letters apart (\"T r ea tmen t\"). Write the quotation as it should read, with normal spacing: the check compares letters and digits only, so correct spacing is always accepted.");
        sb.AppendLine("- Write plain prose for a candidate. Do not cite rule ids (such as R05.1), do not add labels like 'advisory' or 'AI-generated', and do not mention page numbers.");
        sb.AppendLine("- Never write 'printed key', 'answer key' or 'official key', and never refer to a key. Never mention AI or a model, an extraction, a text layer or OCR.");
        sb.AppendLine("- If the exam text above does not contain the passage this question relies on, do not explain the problem and do not guess: reply with exactly {\"insufficientText\": true}.");
        sb.AppendLine("- Never give the answer letter or the answer word as the whole explanation.");
        sb.AppendLine("- Plain, confident British English a candidate can learn from. No filler such as 'because this is in the text'.");
        if (!string.IsNullOrWhiteSpace(retryHint))
        {
            sb.AppendLine();
            sb.AppendLine($"A previous draft was rejected: {retryHint} Correct that problem.");
        }

        return sb.ToString();
    }

    /// <summary>The question, its options, the approved answer, the authored hints and the part guidance, each followed by a blank line.</summary>
    private static void AppendQuestionBlock(StringBuilder sb, ReadingReasoningBrief brief)
    {
        sb.AppendLine($"PART {brief.PartCode}, QUESTION {brief.QuestionNumber} ({brief.QuestionType})");
        sb.AppendLine($"QUESTION: {brief.Stem}");
        if (brief.Options.Count > 0)
        {
            sb.AppendLine("OPTIONS:");
            foreach (var option in brief.Options)
            {
                sb.AppendLine(string.IsNullOrWhiteSpace(option.Text) ? $"  {option.Key}" : $"  {option.Key}. {option.Text}");
            }
        }

        if (brief.IsMultipleChoice || brief.IsMatching)
        {
            var optionText = string.IsNullOrWhiteSpace(brief.PrimaryOptionText) ? string.Empty : $" - {brief.PrimaryOptionText}";
            sb.AppendLine($"APPROVED ANSWER: {brief.PrimaryAnswer}{optionText}");
        }
        else
        {
            sb.AppendLine($"APPROVED ANSWER: {string.Join(" / ", brief.Answers)}");
        }

        if (!string.IsNullOrWhiteSpace(brief.AuthoredEvidence))
            sb.AppendLine($"AUTHOR'S NOTE ON THE EVIDENCE (a hint only; verify it against the exam text): {Trim(brief.AuthoredEvidence, 600)}");
        if (!string.IsNullOrWhiteSpace(brief.AuthoredRationale))
            sb.AppendLine($"AUTHOR'S NOTE ON THE REASONING (a hint only; do not copy its wording): {Trim(brief.AuthoredRationale, 800)}");

        sb.AppendLine();
        sb.AppendLine(PartGuidance(brief));
        sb.AppendLine();
    }

    /// <summary>The paper's own text for the part, fenced, followed by a blank line. Identical for every question of the part.</summary>
    private static void AppendExamText(StringBuilder sb, ReadingReasoningBrief brief, string sourceText)
    {
        sb.AppendLine($"EXAM TEXT (Part {brief.PartCode} question paper, extracted from the PDF; columns may be interleaved and line breaks may be wrong):");
        sb.AppendLine("<<<");
        sb.AppendLine(Trim(sourceText, MaxSourceCharacters));
        sb.AppendLine(">>>");
        sb.AppendLine();
    }

    public static string BuildSupportPrompt(ReadingReasoningBrief brief, ReadingReasoningDraft draft)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Below is an OET Reading question with its options, then a quotation from the exam text and its plain-English meaning.");
        sb.AppendLine("Using ONLY that quotation and meaning (no outside knowledge), decide which option they support best.");
        sb.AppendLine();
        sb.AppendLine($"QUESTION: {brief.Stem}");
        sb.AppendLine("OPTIONS:");
        foreach (var option in brief.Options) sb.AppendLine($"  {option.Key}. {option.Text}");
        sb.AppendLine();
        sb.AppendLine($"EVIDENCE: \"{draft.SourceEvidence}\"");
        sb.AppendLine($"MEANING: {draft.Meaning}");
        sb.AppendLine();
        sb.AppendLine("Reply with ONE JSON object and nothing else: {\"option\": \"<letter>\", \"confidence\": \"high|medium|low\"}");
        return sb.ToString();
    }

    /// <summary>The model's own words without rule ids or advisory / AI-generated labels; the quotation is left exactly as written.</summary>
    public static ReadingReasoningDraft Clean(ReadingReasoningDraft draft)
        => draft with
        {
            SourceReference = ReadingReasoningText.StripPageNumber(ReadingReasoningText.StripGeneratorMarks(draft.SourceReference)),
            Meaning = ReadingReasoningText.StripGeneratorMarks(draft.Meaning),
            WhyCorrect = ReadingReasoningText.StripGeneratorMarks(draft.WhyCorrect),
            WhyNotOthers = string.IsNullOrWhiteSpace(draft.WhyNotOthers)
                ? null
                : ReadingReasoningText.StripGeneratorMarks(draft.WhyNotOthers),
        };

    /// <summary>The model's agreed signal that the exam text lacks the passage the question relies on.</summary>
    public static bool ReportsInsufficientText(string? completion)
        => !string.IsNullOrWhiteSpace(completion)
           && Regex.IsMatch(completion, "\"insufficientText\"\\s*:\\s*true", RegexOptions.IgnoreCase);

    public static ReadingReasoningDraft? ParseDraft(string? completion)
    {
        if (string.IsNullOrWhiteSpace(completion)) return null;
        var json = ExtractJson(completion);
        if (json is null) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            var reference = AiReplyParsing.SafeString(root, "sourceReference")?.Trim();
            var evidence = AiReplyParsing.SafeString(root, "sourceEvidence")?.Trim();
            var meaning = AiReplyParsing.SafeString(root, "meaning")?.Trim();
            var why = AiReplyParsing.SafeString(root, "whyCorrect")?.Trim();
            var others = AiReplyParsing.SafeString(root, "whyNotOthers")?.Trim();
            if (string.IsNullOrWhiteSpace(reference) || string.IsNullOrWhiteSpace(evidence)
                || string.IsNullOrWhiteSpace(meaning) || string.IsNullOrWhiteSpace(why))
            {
                return null;
            }

            return new ReadingReasoningDraft(reference, evidence, meaning, why, string.IsNullOrWhiteSpace(others) ? null : others);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The option letter the support check chose, and whether the model was unsure.</summary>
    public static (string? Option, bool LowConfidence) ParseSupportReply(string? completion)
    {
        if (string.IsNullOrWhiteSpace(completion)) return (null, true);
        var json = ExtractJson(completion);
        if (json is null) return (null, true);
        try
        {
            using var doc = JsonDocument.Parse(json);
            var option = AiReplyParsing.SafeString(doc.RootElement, "option")?.Trim().ToUpperInvariant();
            var confidence = AiReplyParsing.SafeString(doc.RootElement, "confidence")?.Trim().ToLowerInvariant();
            // "B", "B.", "Option B": the first standalone option letter.
            var letter = option is null ? null : Regex.Match(option, @"\b([A-F])\b").Groups[1].Value;
            return (string.IsNullOrWhiteSpace(letter) ? null : letter, confidence == "low");
        }
        catch (JsonException)
        {
            return (null, true);
        }
    }

    /// <summary>
    /// Deterministic checks a draft must pass before a candidate can see it: complete fields, no key-only wording, the
    /// quotation found in the exam text, and the type-specific link between the evidence and the approved answer.
    /// </summary>
    public static ReadingReasoningVerdict Validate(
        ReadingReasoningBrief brief,
        ReadingReasoningDraft draft,
        string sourceNormalised,
        string[] sourceTokens)
    {
        if (draft.SourceReference.Length > 200)
            return Fail("too_long", "The source reference is longer than 200 characters.");
        if (Words(draft.SourceEvidence) > 120 || Words(draft.Meaning) > 90 || Words(draft.WhyCorrect) > 140 || Words(draft.WhyNotOthers) > 100)
            return Fail("too_long", "A field is longer than the limit for a candidate-facing panel.");
        if (Words(draft.WhyCorrect) < 8 || Words(draft.Meaning) < 5)
            return Fail("too_thin", "The meaning or the reasoning is too short to teach anything.");

        // The quotation is the paper's own wording (a passage may legitimately mention a key or AI): only what the model wrote is checked.
        foreach (var field in new[] { draft.SourceReference, draft.Meaning, draft.WhyCorrect, draft.WhyNotOthers })
        {
            if (ReadingReasoningText.MentionsKeyWording(field) || ForbiddenWording.IsMatch(field ?? string.Empty))
                return Fail("forbidden_wording", "A field refers to a key or to the generator.");
        }

        foreach (var field in new[] { draft.SourceReference, draft.Meaning, draft.WhyCorrect, draft.WhyNotOthers })
        {
            if (ReadingReasoningText.HasGeneratorMarks(field))
                return Fail("forbidden_wording", "A field still carries a rule id or an advisory / AI-generated label.");
        }

        if (ReadingReasoningText.LooksLetterSpaced(draft.SourceEvidence))
            return Fail("evidence_garbled", "The quotation still has the PDF's letter-spacing; write the words as they should read.");

        var quote = ReadingReasoningText.CheckQuote(draft.SourceEvidence, sourceNormalised, sourceTokens);
        if (!quote.Ok)
        {
            return Fail(
                "quote_not_in_source",
                quote.Mode == "short"
                    ? "The quotation is too short to verify: it needs at least five words and one phrase of three words."
                    : quote.FailedFragment is null
                        ? "The quotation is missing."
                        : $"These words were not found in the exam text: \"{Trim(quote.FailedFragment, 140)}\".");
        }

        if (brief.IsMatching)
        {
            var letter = brief.PrimaryAnswer.Trim().ToUpperInvariant();
            var match = TextReference.Match(draft.SourceReference);
            if (!match.Success)
                return Fail("reference_missing", "The reference does not name a text (for example 'Text C').");
            if (!string.Equals(match.Groups[1].Value, letter, StringComparison.OrdinalIgnoreCase))
                return Fail("reference_mismatch", $"The reference names Text {match.Groups[1].Value.ToUpperInvariant()} but the approved answer is Text {letter}.");
        }
        else if (!brief.IsMultipleChoice)
        {
            if (!AnswerInEvidence(brief.Answers, draft.SourceEvidence))
                return Fail("answer_not_in_evidence", "None of the approved answer words appear in the quotation.");
        }
        else if (!brief.Options.Any(o => string.Equals(o.Key, brief.PrimaryAnswer, StringComparison.OrdinalIgnoreCase)))
        {
            return Fail("key_not_in_options", "The approved answer is not one of the stored options (a data defect).");
        }

        return new ReadingReasoningVerdict(true, null, null, quote.Mode);
    }

    /// <summary>A bare or fenced JSON object, or the outermost braces of a reply that wraps it in prose.</summary>
    private static string? ExtractJson(string completion)
    {
        var json = AiReplyParsing.ExtractFencedJsonObject(completion);
        if (json is not null) return json;
        var open = completion.IndexOf('{');
        var close = completion.LastIndexOf('}');
        return open >= 0 && close > open ? completion[open..(close + 1)] : null;
    }

    private static readonly Regex TextReference = new(@"\btext\s*([A-D])\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex ForbiddenWording = new(@"\bas an ai\b|\blanguage model\b|\bartificial intelligence\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static bool AnswerInEvidence(IReadOnlyList<string> answers, string evidence)
    {
        var evidenceNormalised = ExpandContractions(ReadingReasoningText.Normalise(evidence));
        var evidenceCompact = Compact(evidenceNormalised);
        foreach (var answer in answers)
        {
            var normalised = ExpandContractions(ReadingReasoningText.Normalise(answer));
            if (normalised.Length == 0) continue;
            // A very short answer ("A", "5", "no") must be a word of its own, not a fragment of another word.
            if (normalised.Length < 4)
            {
                if (Regex.IsMatch(evidenceNormalised, @"(?<![\p{L}\p{N}])" + Regex.Escape(normalised) + @"(?![\p{L}\p{N}])")) return true;
                continue;
            }

            if (evidenceNormalised.Contains(normalised, StringComparison.Ordinal)) return true;
            var compact = Compact(normalised);
            if (compact.Length >= 2 && evidenceCompact.Contains(compact, StringComparison.Ordinal)) return true;
        }

        // The printed key and the paper's text often differ only in form: "1-2 weeks" / "1 to 2 weeks", "Three years (of age)" /
        // "three years of age", "illnesses" / "illness", "evaluate other causes" / "evaluate for other causes", "a / b" alternatives.
        // Every content word of one alternative must still be a word of the quotation (same stem); a paraphrase or a different
        // number stays held.
        var evidenceWords = ReadingReasoningText.Tokenise(evidenceNormalised).Select(StemToken).ToList();
        foreach (var answer in answers)
        {
            foreach (var alternative in AnswerAlternatives(answer))
            {
                var needed = ContentWords(alternative);
                if (needed.Count > 0 && needed.All(word => evidenceWords.Any(seen => SameWord(word, seen)))) return true;
            }
        }

        return false;
    }

    private static readonly HashSet<string> AnswerStopWords = new(StringComparer.Ordinal)
    {
        "a", "an", "the", "of", "for", "to", "in", "on", "at", "and", "or", "is", "are", "be", "with", "by", "as", "that", "this", "it", "if", "they", "them", "their",
    };

    private static readonly Dictionary<string, string> NumberWords = new(StringComparer.Ordinal)
    {
        ["zero"] = "0", ["one"] = "1", ["two"] = "2", ["three"] = "3", ["four"] = "4", ["five"] = "5", ["six"] = "6", ["seven"] = "7",
        ["eight"] = "8", ["nine"] = "9", ["ten"] = "10", ["eleven"] = "11", ["twelve"] = "12", ["twenty"] = "20",
    };

    private static readonly Regex Parenthetical = new(@"\([^)]*\)", RegexOptions.Compiled);

    /// <summary>
    /// "isn't" and "is not" are the same words, so a quotation that prints the contracted form still holds the approved
    /// answer. Applied inside this check only: the paper's stored version and the quote check must not change. Only the real
    /// negatives are listed, so an ordinary word that happens to end in "nt" is never rewritten.
    /// </summary>
    private static readonly Regex NegationContraction = new(
        @"\b(is|are|was|were|do|does|did|has|have|had|would|could|should|must|need|ca|wo|sha|ai)n['’]?t\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static string ExpandContractions(string value)
        => NegationContraction.Replace(value, m => m.Groups[1].Value.ToLowerInvariant() switch
        {
            "ca" => "can not",
            "wo" => "will not",
            "sha" => "shall not",
            "ai" => "is not",
            var stem => stem + " not",
        });

    private static string StemToken(string token)
    {
        if (NumberWords.TryGetValue(token, out var digit)) return digit;
        return token.Length > 3 && token.EndsWith('s') ? token[..^1] : token;
    }

    /// <summary>"a ; b" and "a / b" are alternatives; words in brackets are optional, so the bracket-free form is the one required.</summary>
    private static IEnumerable<string> AnswerAlternatives(string answer)
        => answer.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .SelectMany(part => part.Split(" / ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(part => Parenthetical.Replace(part, " ").Replace("(", " ").Replace(")", " "));

    private static List<string> ContentWords(string text)
        => ReadingReasoningText.Tokenise(ReadingReasoningText.Normalise(text))
            .Where(word => !AnswerStopWords.Contains(word) && (word.Length > 1 || char.IsDigit(word[0])))
            .Select(StemToken)
            .ToList();

    /// <summary>The same word: equal, or sharing the first five letters (illness / illnesses, tolerate / tolerance).</summary>
    private static bool SameWord(string a, string b)
        => a == b || (a.Length >= 5 && b.Length >= 5 && string.CompareOrdinal(a, 0, b, 0, 5) == 0);

    private static string Compact(string text) => Regex.Replace(text, @"[\s\-]+", string.Empty);

    private static string PartGuidance(ReadingReasoningBrief brief)
    {
        if (brief.IsMatching)
        {
            return "GUIDANCE (Part A matching): the approved answer is the letter of the text that holds the requested information. "
                + "Name 'Text " + brief.PrimaryAnswer.ToUpperInvariant() + "' in sourceReference, quote the sentence or phrase in that text that gives the information, "
                + "and explain the match in whyCorrect. Use whyNotOthers only if another text is a likely trap.";
        }

        return brief.PartCode switch
        {
            "A" => "GUIDANCE (Part A completion): the approved answer words come from one of the four texts. Name the text and its heading or line in sourceReference, "
                + "quote the passage wording that contains the approved answer words exactly, and explain in whyCorrect how that wording fills the gap and fits its word limit and form. "
                + "Leave whyNotOthers empty.",
            "B" => "GUIDANCE (Part B): the question belongs to one short workplace extract. Name it ('Extract " + brief.QuestionNumber + "'). Quote the key wording; "
                + "in meaning give the practical meaning, purpose or instruction of the extract; in whyCorrect show how that meaning establishes the approved option; "
                + "in whyNotOthers explain the most tempting distractor.",
            _ => "GUIDANCE (Part C): the question concerns one of two long texts, usually one paragraph. Name the text and paragraph (for example 'Text 1, paragraph 3'). "
                + "Quote the lines that show the writer's view, attitude, purpose, reference or inference; in meaning state the writer's intended meaning in context; "
                + "in whyCorrect explain why that meaning gives the approved option; in whyNotOthers explain the most tempting wrong option.",
        };
    }

    private static ReadingReasoningVerdict Fail(string reason, string detail) => new(false, reason, detail, null);

    private static int Words(string? text)
        => string.IsNullOrWhiteSpace(text) ? 0 : text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    private static string Trim(string value, int max) => value.Length <= max ? value : value[..max];
}

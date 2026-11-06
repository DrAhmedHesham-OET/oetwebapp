using System.Text.RegularExpressions;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Writing;

/// <summary>What the guard decided about one grader or reviewer finding.</summary>
/// <param name="Kind">person_descriptor_register | age_notation | measurement_notation (admin audit only).</param>
/// <param name="Message">Neutral candidate-facing replacement text; it never asserts a fault.</param>
/// <param name="Criterion">A criterion the finding belongs to instead (relevance points are Conciseness &amp; Clarity), or null to keep it.</param>
/// <param name="KeepFix">True when the original Suggested fix stays (an optional alternative); false when the fix would only change valid wording.</param>
public sealed record WritingValidWordingVerdict(string Kind, string Message, string? Criterion, bool KeepFix);

/// <summary>
/// The valid-wording firewall in code (owner brief 5 Nov 2026, "Writing grading parity across professions").
/// A grader or reviewer finding that calls valid, professional English a fault is coaching at most, in EVERY profession:
/// <list type="bullet">
/// <item>a person descriptor ("lady", "woman", "gentleman") is a register choice, never a grammar fault;</item>
/// <item>a correctly written age ("a 20-year-old woman", "aged 20", "she is 20 years old") is never a number-format fault;</item>
/// <item>a correctly spaced value and unit ("70 kg", "37.8 °C") is never a number-format or unit fault.</item>
/// </list>
/// Pure and deterministic, so it gives the same answer on the primary grade, on the reviewer's reply and on a regrade.
/// It is deliberately narrow: it acts only when (a) the quoted wording is demonstrably valid, (b) the message complains
/// about format or formality, and (c) the message names no real defect (grammar, spelling, a source contradiction, an
/// invented fact, a demeaning tone). Anything else is left to the grader and the reviewer. It never touches a
/// deterministic rule finding or a Critical finding proven by the case notes.
/// </summary>
public static class WritingValidWordingGuard
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(250);
    private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled;

    // ---- shared: a message that names a genuine defect is never suppressed ----
    private static readonly Regex RealDefect = new(
        @"\b(?:grammar|grammatical|ungrammatical|spelling|spelt|misspel\w*|articles?|capitali[sz]\w*|tenses?|plural|singular|punctuation|commas?|full stops?|incomplete|unfinished|noun phrase|missing|wrong|incorrect(?:ly)?|invent\w*|unsupported|fabricat\w*|contradict\w*|mismatch\w*|does not (?:match|appear|say|record|state|mention)|not (?:in|recorded|stated|supported|found)|case[- ]?notes?|source|notes|date of birth|dob|born|inconsistent|ambiguous|unclear|offensive|derogatory|demeaning|patroni[sz]\w*|dismissive|disrespectful|judg\w*ment\w*|stereotyp\w*|abbreviat\w*)\b",
        Opts, Timeout);

    // ---- person descriptor register ----
    private static readonly Regex DescriptorWord = new(@"\b(?:lad(?:y|ies)|gentlem[ae]n)\b", Opts, Timeout);

    private static readonly Regex FormalityComplaint = new(
        @"\b(?:informal|social|colloquial|less formal|more formal|non-clinical|register|neutral|professional (?:term|word|wording)|clinical (?:term|word|wording)|formal (?:term|word))\b",
        Opts, Timeout);

    private static readonly Regex RelevanceComplaint = new(
        @"\b(?:marital|married|single|divorced|widow\w*|relevan\w*|irrelevan\w*|adds nothing|not needed|unnecessary|does not (?:affect|inform|help)|no bearing)\b",
        Opts, Timeout);

    // ---- age notation ----
    // The forms that are correct English: attributive with hyphens ("a 20-year-old"), "aged 20", predicative "is 20 years old".
    private static readonly Regex AgeCorrect = new(
        @"\b\d{1,3}-year-olds?\b|\baged?\s+\d{1,3}\b|\b(?:is|was|are|were)\s+\d{1,3}\s+years?\s+(?:old|of\s+age)\b",
        Opts, Timeout);

    // The forms that really are wrong: a missing hyphen before a noun, or a hyphenated plural.
    private static readonly Regex AgeWrong = new(
        @"\b(?:a|an|the)\s+\d{1,3}\s+years?\s+old\b|\b\d{1,3}-years-old\b|\b\d{1,3}\s+year-old\b|\b\d{1,3}-year\s+old\b",
        Opts, Timeout);

    private static readonly Regex FormatComplaint = new(
        @"\b(?:in words|spelled out|spelt out|written out|spell(?:ed)? the number|numerals?|digits?|number format|numbers? (?:should|must)|hyphen\w*|space\s+(?:between|before|after)|spacing)\b",
        Opts, Timeout);

    // ---- measurement notation ----
    private const string Unit = @"(?:kg|g|mg|mcg|µg|ml|mL|l|L|cm|mm|m|mmHg|bpm|mmol/L|mg/dL|breaths/min|units?|IU|kg/m²|kg/m2)";

    // One ordinary space, or the degree sign form ("37.8 °C").
    private static readonly Regex MeasurementCorrect = new(
        @"\b(?:\d+(?:[.,]\d+)?/)?\d+(?:[.,]\d+)?\s" + Unit + @"\b|\b\d+(?:[.,]\d+)?\s°\s?C\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Compiled, Timeout);

    // A value jammed against its unit really is a spacing fault ("70kg"), so it is never covered.
    private static readonly Regex MeasurementUnspaced = new(
        @"\b\d+(?:[.,]\d+)?" + Unit + @"\b|\b\d+(?:[.,]\d+)?°\s?C\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Compiled, Timeout);

    private static readonly Regex DescriptiveCountNoun = new(
        @"\b\d+\s+(?:days?|weeks?|months?|years?|hours?|minutes?|nights?|times|children|cigarettes|drinks|episodes|attacks)\b",
        Opts, Timeout);

    private static readonly Regex MeasurementFormatComplaint = new(
        @"\b(?:in words|spelled out|spelt out|written out|numerals?|digits?|number format|space\s+(?:between|before|after)|spacing)\b",
        Opts, Timeout);

    /// <summary>
    /// The verdict for one finding, or null when the finding must be left to the grader and the reviewer.
    /// </summary>
    public static WritingValidWordingVerdict? Check(string? quote, string? message, string? letter = null)
    {
        if (string.IsNullOrWhiteSpace(message) || !Tunables.WritingValidWordingGuardEnabled.Value) return null;
        try
        {
            // The quote must be the candidate's own wording. A grader that "tidied" a faulty quote ("70kg" shown as
            // "70 kg") must not turn a real fault into valid wording.
            if (letter is not null && !string.IsNullOrWhiteSpace(quote) && !Squash(letter).Contains(Squash(quote), StringComparison.OrdinalIgnoreCase)) return null;
            return CheckInner(quote ?? string.Empty, message);
        }
        catch (RegexMatchTimeoutException)
        {
            return null; // a guard never invents a verdict
        }
    }

    // The complaint must be about the valid token itself: once it is taken out of the quote, no other number may remain
    // ("aged 20, was given 2 tablets" could be a complaint about the 2).
    private static bool OnlyValidToken(string quote, Regex valid)
        => !Regex.IsMatch(valid.Replace(quote, " "), @"\d", RegexOptions.CultureInvariant, Timeout);

    private static string Squash(string text)
        => Regex.Replace(
            text.Replace('‘', '\'').Replace('’', '\'').Replace('“', '"').Replace('”', '"'),
            @"\s+", " ", RegexOptions.CultureInvariant, Timeout).Trim();

    private static WritingValidWordingVerdict? CheckInner(string quote, string message)
    {
        if (RealDefect.IsMatch(message)) return null;

        // 1. Person descriptor register ("a 20-year-old married lady").
        if (DescriptorWord.IsMatch(message) && DescriptorWord.IsMatch(quote) && FormalityComplaint.IsMatch(message))
        {
            var relevance = RelevanceComplaint.IsMatch(message);
            var text = "Optional wording choice: \"woman\" is the more neutral term in many clinical letters, but \"lady\" is not an error and does not lower your score."
                + (relevance
                    ? " Personal details such as marital status are worth including only when they help the reader act on the request."
                    : string.Empty);
            return new WritingValidWordingVerdict("person_descriptor_register", text, relevance ? "conciseness_clarity" : null, KeepFix: true);
        }

        // 2. A correctly written age called a number-format fault.
        if (AgeCorrect.IsMatch(quote) && !AgeWrong.IsMatch(quote) && !MeasurementUnspaced.IsMatch(quote)
            && OnlyValidToken(quote, AgeCorrect) && FormatComplaint.IsMatch(message))
        {
            return new WritingValidWordingVerdict(
                "age_notation",
                "The age is written correctly (for example \"a 20-year-old woman\", \"aged 20\" or \"is 20 years old\"). Digits are the right form for a patient's age, so no change is needed.",
                Criterion: null,
                KeepFix: false);
        }

        // 3. A correctly spaced value and unit called a number-format or spacing fault.
        if (MeasurementCorrect.IsMatch(quote)
            && !MeasurementUnspaced.IsMatch(quote)
            && !DescriptiveCountNoun.IsMatch(quote)
            && OnlyValidToken(quote, MeasurementCorrect)
            && MeasurementFormatComplaint.IsMatch(message))
        {
            return new WritingValidWordingVerdict(
                "measurement_notation",
                "The value and its unit are written correctly (for example \"70 kg\" or \"37.8 °C\"). Digits with a space before the unit are the right form for a clinical measurement, so no change is needed.",
                Criterion: null,
                KeepFix: false);
        }

        return null;
    }

    // ---- quote anchoring (T08) ----
    // A description of an omission ("[Omitted] closing phrase", "(no Re: line)") quotes nothing from the letter.
    private static readonly Regex OmissionMarker = new(@"^\W*(?:omitted|omission|missing|absent|no|not|without)\b", Opts, Timeout);
    private static readonly Regex Word = new(@"[\p{L}\p{N}]+", RegexOptions.CultureInvariant, Timeout);

    /// <summary>
    /// True when a finding's quote cannot be matched to the letter, the case notes or the task: fewer than 60% of its words
    /// appear in any of them. A hint for the reviewer (a fabricated or mismatched quote), never an automatic removal: an
    /// omission is legitimately quoted from the case notes, and a long quote may carry an ellipsis.
    /// </summary>
    public static bool QuoteIsUnanchored(string? quote, string letter, string caseNotes, string task)
    {
        var q = (quote ?? string.Empty).Trim();
        if (q.Length == 0) return false;
        try
        {
            if (OmissionMarker.IsMatch(q)) return false;
            var words = Word.Matches(q).Select(m => m.Value).ToList();
            if (words.Count < 4) return false;
            var known = new HashSet<string>(
                Word.Matches(letter + " " + caseNotes + " " + task).Select(m => m.Value), StringComparer.OrdinalIgnoreCase);
            return words.Count(known.Contains) < 0.6 * words.Count;
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    /// <summary>A rule id whose finding the case notes or the task prove (a source-fact check): never coaching.</summary>
    public static bool IsSourceFactRule(string? ruleId)
        => WritingRuleProvenance.TryGet(WritingAssessmentV11RuleEngine.ResolveCheckId(ruleId), out var provenance)
            && provenance.Tag == WritingProvenanceTags.SourceFactTask;

    /// <summary>
    /// Applies the verdict to a finding: advisory (zero score effect), neutral message, and the criterion a relevance point
    /// belongs to. An already-advisory finding keeps its severity. Returns the finding unchanged when there is no verdict,
    /// or when it is a deterministic rule finding or a source-fact Critical.
    /// </summary>
    public static WritingAssessmentRuleFinding Apply(WritingAssessmentRuleFinding finding, out WritingValidWordingVerdict? verdict, string? letter = null)
    {
        verdict = null;
        if (!WritingCandidateSeverityPolicy.IsGraderRuleId(finding.RuleId)) return finding;
        if (IsSourceFactRule(finding.RuleId) || string.Equals(finding.ProvenanceTag, WritingProvenanceTags.SourceFactTask, StringComparison.Ordinal)) return finding;

        verdict = Check(finding.Quote, finding.Message, letter);
        if (verdict is null) return finding;

        var criterion = verdict.Criterion ?? finding.PrimaryCriterionCode;
        return finding with
        {
            Severity = WritingCandidateSeverityPolicy.Info,
            CandidateBehavior = WritingCandidateBehaviors.CoachingOnly,
            Message = verdict.Message,
            // "Keep it as written" shows as the candidate's own wording; a missing fix would fall back to a generic rewrite request.
            FixSuggestion = verdict.KeepFix && !string.IsNullOrWhiteSpace(finding.FixSuggestion) ? finding.FixSuggestion : finding.Quote,
            PrimaryCriterionCode = criterion,
            Category = WritingSubmissionEvaluationPipeline.AiCategoryForCriterion(criterion),
        };
    }
}

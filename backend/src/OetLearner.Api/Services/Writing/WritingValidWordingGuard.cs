using System.Text.RegularExpressions;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Writing;

/// <summary>What the guard decided about one grader or reviewer finding.</summary>
/// <param name="Kind">person_descriptor_register | age_notation | measurement_notation | clinical_value_wording | family_history_wording | diagnostic_introduction (admin audit only).</param>
/// <param name="Message">Neutral candidate-facing replacement text; it never asserts a fault.</param>
/// <param name="Criterion">A criterion the finding belongs to instead (relevance points are Conciseness &amp; Clarity), or null to keep it.</param>
/// <param name="KeepFix">True when the original Suggested fix stays (an optional alternative); false when the fix would only change valid wording.</param>
/// <param name="Fix">A computed replacement for the Suggested fix (the candidate's own wording in conventional notation); null keeps the rule above.</param>
public sealed record WritingValidWordingVerdict(string Kind, string Message, string? Criterion, bool KeepFix, string? Fix = null);

/// <summary>
/// The valid-wording firewall in code (owner brief 5 Nov 2026, "Writing grading parity across professions").
/// A grader or reviewer finding that calls valid, professional English a fault is coaching at most, in EVERY profession:
/// <list type="bullet">
/// <item>a person descriptor ("lady", "woman", "gentleman") is a register choice, never a grammar fault;</item>
/// <item>a correctly written age ("a 20-year-old woman", "aged 20", "she is 20 years old") is never a number-format fault;</item>
/// <item>a correctly spaced value and unit ("70 kg", "37.8 °C") is never a number-format or unit fault;</item>
/// <item>(owner brief 25 Nov 2026, WA-01..WA-04) "at" and "of" before a result or vital-sign value, "HbA1c at 10%" / "an HbA1c level of
/// 10%" / "an HbA1c of 10%", HBA1C and LDLC for a clinician, a family history "in", "related to" or "through" a named relative, and
/// "who has presented with symptoms suggestive of / consistent with ..." are accepted variants, never an error and never a
/// conciseness fault.</item>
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
    /// <paramref name="fix"/> is the finding's Suggested fix: the report that "at" should become "of" is often only in the fix.
    /// </summary>
    public static WritingValidWordingVerdict? Check(string? quote, string? message, string? letter = null, string? fix = null)
    {
        if (string.IsNullOrWhiteSpace(message) || !Tunables.WritingValidWordingGuardEnabled.Value) return null;
        try
        {
            // The quote must be the candidate's own wording. A grader that "tidied" a faulty quote ("70kg" shown as
            // "70 kg") must not turn a real fault into valid wording.
            if (letter is not null && !string.IsNullOrWhiteSpace(quote) && !QuoteInLetter(quote, letter)) return null;
            return CheckInner(quote ?? string.Empty, message, fix ?? string.Empty, letter);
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

    private static readonly Regex QuoteEllipsis = new(@"\s*(?:\.{3}|…)\s*", RegexOptions.CultureInvariant, Timeout);

    // A grader joins two separate stretches of the letter with an ellipsis ("HBA1C at 10% ... LDLC at 3.7"): every stretch must be the
    // candidate's own wording, in the letter.
    private static bool QuoteInLetter(string quote, string letter)
    {
        var squashed = Squash(letter);
        var pieces = QuoteEllipsis.Split(Squash(quote)).Where(p => p.Length > 0).ToList();
        return pieces.Count > 0 && pieces.All(p => squashed.Contains(p, StringComparison.OrdinalIgnoreCase));
    }

    private static string Squash(string text)
        => Regex.Replace(
            text.Replace('‘', '\'').Replace('’', '\'').Replace('“', '"').Replace('”', '"'),
            @"\s+", " ", RegexOptions.CultureInvariant, Timeout).Trim();

    private static WritingValidWordingVerdict? CheckInner(string quote, string message, string fix, string? letter)
    {
        // The owner-taught constructions (WA-01..WA-04) carry their own defect screen: their complaints legitimately use words
        // ("abbreviation", "capitalisation", "article") that the general screen below treats as a real defect.
        if (CheckOwnerTaught(quote, message, fix, letter) is { } taught) return taught;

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

    // ---- owner-taught clinical wording (owner brief 25 Nov 2026, WA-01..WA-04) ----
    // The quote must be the candidate's own wording AND hold a recognised construction; the message must then complain only
    // about that construction. Anything else (a changed value or unit, a wrong relative, an unsupported certainty, an unclear
    // abbreviation, an ungrammatical frame) is left to the grader and the reviewer, so no blanket exemption exists.

    private static WritingValidWordingVerdict? CheckOwnerTaught(string quote, string message, string fix, string? letter)
    {
        if (string.IsNullOrWhiteSpace(quote) || quote.Length > 240) return null;
        return ClinicalValueWording(quote, message, fix, letter) ?? FamilyHistoryWording(quote, message) ?? DiagnosticIntroduction(quote, message);
    }

    // WA-01 (at / of) and WA-02 (HbA1c, LDL-C and the article): a value, its preposition and the abbreviation notation.
    private const string Val = @"\d+(?:[.,]\d+)*(?:/\d+(?:[.,]\d+)*)?";

    private const string ResultWord =
        @"(?:H[bB][aA]1[cC]|(?:LDL|HDL)(?:[-\s]?[cC])?|cholesterol|glucose|BSL|BGL|creatinine|eGFR|potassium|sodium|haemoglobin|hemoglobin|CRP|ESR|INR|TSH|ferritin|urea|bilirubin|albumin|count|pressure|BP|pulse|rate|temperature|saturations?|SpO2|weight|BMI|level|reading|result|value)s?";

    private static readonly Regex ValueFrame = new(@"\b(?<prep>at|of)\s+(?<val>" + Val + @")", Opts, Timeout);
    private static readonly Regex ClauseBreak = new(@"(?<!\d)[.;:!?](?!\d)|\.{2,}|…", RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex FrameWord = new(@"[\p{L}\p{N}]+(?:-[\p{L}\p{N}]+)*", RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex ResultToken = new(@"^" + ResultWord + @"$", Opts, Timeout);
    private static readonly Regex Determiner = new(@"\b(?:a|an|the|her|his|their|its)\b", Opts, Timeout);
    private static readonly Regex AtVerb = new(
        @"^(?:was|were|is|are|remained|remains|remain|stayed|stays|stood|stands|measured|recorded|reported|rose|fell|peaked|increased|decreased|came|held|persisted|reached|revealed|showed)$",
        Opts, Timeout);

    private static readonly Regex NotationToken = new(@"\bH[bB][aA]1[cC]\b|\bLDL[-\s]?[cC]\b", Opts, Timeout);
    private static readonly Regex HbA1cToken = new(@"\bH[bB][aA]1[cC]\b", Opts, Timeout);
    private static readonly Regex LdlToken = new(@"\bLDL[-\s]?[cC]\b", Opts, Timeout);
    private static readonly Regex VowelSoundA = new(@"\ba\s+(?:H[bB][aA]1[cC]|LDL|HDL)", Opts, Timeout);
    private static readonly Regex NumberToken = new(@"\d+(?:[.,]\d+)*", RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex UnitToken = new(
        @"(?<![\p{L}])(?:%|mmol/mol|mmol/L|µmol/L|umol/L|mmol|mg/dL|mg/L|mg|ng/mL|ng/L|µg/L|mcg/L|g/dL|g/L|g|IU/L|U/L|IU|mmHg|kg/m²|kg|bpm|breaths/min|mL|cm|mm)(?![\p{L}])",
        Opts, Timeout);

    // What the complaint must be about for the notation and article branches: HbA1c, LDL or the word "level". A capitalisation or
    // article claim about anything else in the same quote ("Dr Smith", "the patient") is a different finding and is never demoted here.
    private static readonly Regex NotationTopic = new(@"\bH[bB][aA]1[cC]\b|\bLDL\b|\bglyc\w*", Opts, Timeout);
    private static readonly Regex LevelWord = new(@"\blevel\b", Opts, Timeout);

    // A recipient who is not a clinician (an employer, a school, a council, a manager): the letter's recipient block, before "Dear".
    private static readonly Regex NonClinicalRecipient = new(
        @"\b(?:school|teacher|principal|head\s?teacher|employer|human\s+resources|HR|manager|social\s+worker|carer|solicitor|lawyer|insurer|insurance|council|housing|case\s+manager|company|pty|ltd|university|college|human\s+services|department\s+of\s+education)\b",
        Opts, Timeout);

    private static bool NonClinicalReader(string? letter)
    {
        if (string.IsNullOrWhiteSpace(letter)) return false;
        var dear = letter.IndexOf("Dear", StringComparison.OrdinalIgnoreCase);
        var header = dear >= 0 ? letter[..dear] : letter[..Math.Min(letter.Length, 400)];
        return NonClinicalRecipient.IsMatch(header);
    }

    private static readonly Regex PrepComplaint = new(
        @"\bpreposition\w*\b|['""“‘’]\s*(?:at|of)\s*['""”’]|\b(?:at|of)\s*(?:/|vs\.?|versus|or|instead\s+of|rather\s+than)\s*(?:at|of)\b|\b(?:replac\w*|chang\w*|swap\w*|substitut\w*)\s+(?:at|of)\s+(?:with|to|by|for)\s+(?:at|of)\b",
        Opts, Timeout);

    private static readonly Regex ArticleComplaint = new(
        @"\b(?:articles?|countable|uncountable|a/an)\b|\b(?:add\w*|insert\w*|remov\w*|delet\w*|omit\w*|drop\w*|missing|includ\w*)\s+(?:the\s+)?(?:word\s+)?['""“‘]?level\b|['""“‘]level['""”’]?\s+(?:is|should|must|needs?)\b",
        Opts, Timeout);

    private static readonly Regex NotationComplaint = new(
        @"\babbreviat\w*|\bcapitali[sz]\w*|\bhyphen\w*|\bconventional\b|\bstandard\s+(?:notation|form|abbreviation|spelling|presentation)\b|\bspell(?:ed|t)?\s+out\b|\bexpand\w*|\bnormali[sz]\w*|\bfull\s+(?:term|form|name)\b|\bwrite\s+(?:it\s+)?(?:as|in\s+full)\b|\buse\s+['""“‘]?(?:HbA1c|LDL)",
        Opts, Timeout);

    // A reader who may not know the abbreviation changes the question: expansion can then be a real point.
    private static readonly Regex LayReaderClaim = new(
        @"\b(?:lay\w*|non-?specialist|non-?clinical|general\s+(?:reader|audience|public)|members?\s+of\s+the\s+public|school|teacher|employer|social\s+worker|carer|(?:may|might|will|would|does|do|did|could)\s+not\s+(?:know|understand|recogni[sz]e)|unfamiliar|not\s+familiar|not\s+everyone|not\s+all\s+readers|cannot\s+understand|can't\s+understand|(?:hard|difficult)\s+to\s+understand)\b",
        Opts, Timeout);

    // "Missing an article" / "missing the word level" is the T02 complaint itself, not a separate defect.
    private static readonly Regex MissingFrameWord = new(
        @"\b(?:missing|omitted|absent|lacks?|needs?|requires?)\s+(?:an?\s+|the\s+)?(?:article|['""“‘]?level['""”’]?)\b|\b(?:the\s+word\s+)?['""“‘]?(?:level|article)['""”’]?\s+(?:is|was)\s+(?:missing|omitted|absent)\b",
        Opts, Timeout);

    // The general defect list (RealDefect) minus the words these complaints legitimately use: article, capitalisation and
    // abbreviation. A grammar or "wrong" claim still blocks, unless it is about the preposition or article itself (FrameTalk).
    // A changed value or unit is also caught by the number and unit comparison.
    private static readonly Regex ClinicalDefect = new(
        @"\b(?:grammar|grammatical|ungrammatical|spelling|spelt|misspel\w*|tenses?|plural|singular|punctuation|commas?|full stops?|incomplete|unfinished|noun phrase|missing|wrong|incorrect(?:ly)?|invent\w*|unsupported|fabricat\w*|contradict\w*|mismatch\w*|does not (?:match|appear|say|record|state|mention)|not (?:in|recorded|stated|supported|found)|case[- ]?notes?|source|notes|date of birth|dob|born|inconsistent|ambiguous|unclear|offensive|derogatory|demeaning|patroni[sz]\w*|dismissive|disrespectful|judg\w*ment\w*|stereotyp\w*)\b",
        Opts, Timeout);

    // "Wrong preposition", "'of' is grammatically incorrect", "the article is wrong": the claim these rules reject, about the frame
    // itself. Removed before the defect screen so that only a defect about something ELSE in the message blocks the verdict.
    private const string FrameFault = @"(?:grammatically|grammatical|ungrammatical|incorrect(?:ly)?|wrong|awkward|inappropriate|improper|unnatural|error|mistake)";

    private static readonly Regex FrameTalk = new(
        @"\b(?:" + FrameFault + @"\b\s+)+(?:use\s+of\s+|choice\s+of\s+)?(?:the\s+)?(?:preposition|article|['""“‘](?:at|of|level)['""”’])"
        + @"|\b(?:preposition|article)\b[^.;]{0,20}?\b(?:is|are|was|seems?|looks?)\s+(?:" + FrameFault + @"\b\s*)+"
        + @"|['""“‘](?:at|of|level)['""”’]\s+(?:is|are|was|seems?|looks?)\s+(?:" + FrameFault + @"\b\s*)+",
        Opts, Timeout);

    private static HashSet<string> Numbers(string text)
        => NumberToken.Matches(NotationToken.Replace(text, " ")).Select(m => m.Value).ToHashSet(StringComparer.Ordinal);

    private static HashSet<string> Units(string text)
        => UnitToken.Matches(text).Select(m => m.Value.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);

    // A value frame is valid when its preposition suits the result or vital-sign noun that it hangs on: "of" needs the noun
    // phrase right before it and a determiner ("an HbA1c of 10%", "a blood pressure of 140/90 mmHg"); "at" takes the noun or
    // a copular or reporting verb after it ("HbA1c at 10%", "blood pressure remained at 140/90 mmHg"). Everything else
    // ("remained of 140/90 mmHg") is a genuine ungrammatical frame and is never covered.
    private static bool ValidFrame(string quote, Match frame)
    {
        var words = FrameWord.Matches(ClauseBreak.Split(quote[..frame.Index]).Last()).Select(m => m.Value).ToList();
        if (words.Count == 0) return false;
        var last = words[^1];
        if (frame.Groups["prep"].Value.Equals("of", StringComparison.OrdinalIgnoreCase))
        {
            return ResultToken.IsMatch(last) && Determiner.IsMatch(string.Join(' ', words.Skip(Math.Max(0, words.Count - 6))));
        }

        return ResultToken.IsMatch(last)
            || (AtVerb.IsMatch(last) && words.Take(words.Count - 1).Any(w => ResultToken.IsMatch(w)));
    }

    // "at" became "of" (or the reverse) on the same value: the Suggested fix alone carries the complaint.
    private static bool PrepositionSwapped(string quote, string fix)
    {
        if (fix.Length == 0) return false;
        var before = ValueFrame.Matches(quote).GroupBy(m => m.Groups["val"].Value)
            .ToDictionary(g => g.Key, g => g.Select(m => m.Groups["prep"].Value.ToLowerInvariant()).ToHashSet(), StringComparer.Ordinal);
        return ValueFrame.Matches(fix).Any(m => before.TryGetValue(m.Groups["val"].Value, out var preps)
            && !preps.Contains(m.Groups["prep"].Value.ToLowerInvariant()));
    }

    private static WritingValidWordingVerdict? ClinicalValueWording(string quote, string message, string fix, string? letter)
    {
        var frames = ValueFrame.Matches(quote).ToList();
        var tokens = NotationToken.Matches(quote).Count;
        if (frames.Count == 0 && tokens == 0) return null;

        var prep = PrepComplaint.IsMatch(message) || PrepositionSwapped(quote, fix);
        var article = ArticleComplaint.IsMatch(message) && (NotationTopic.IsMatch(message) || LevelWord.IsMatch(message));
        var notation = NotationComplaint.IsMatch(message) && NotationTopic.IsMatch(message);
        if (!prep && !article && !notation) return null;

        // Every complaint must be about something the quote really holds and that is valid.
        if ((prep || article) && (frames.Count == 0 || !frames.All(f => ValidFrame(quote, f)))) return null;
        if (notation && tokens == 0) return null;
        // A reader who may not know the abbreviation (said in the message, or a non-clinician recipient in the letter) keeps the whole finding.
        if (VowelSoundA.IsMatch(quote) || LayReaderClaim.IsMatch(message) || (notation && NonClinicalReader(letter))) return null;

        var screened = MissingFrameWord.Replace(FrameTalk.Replace(message, " "), " ");
        if (ClinicalDefect.IsMatch(screened)) return null;

        // The complaint may not be about a different value or unit than the one the candidate wrote.
        if (!Numbers(message).IsSubsetOf(Numbers(quote)) || !Units(message).IsSubsetOf(Units(quote))) return null;

        var parts = new List<string>();
        string? tip = null;
        if (notation)
        {
            var names = new List<string>();
            if (HbA1cToken.IsMatch(quote)) names.Add("\"HbA1c\"");
            if (LdlToken.IsMatch(quote)) names.Add("\"LDL-C\"");
            parts.Add($"Optional notation tip: the conventional form{(names.Count > 1 ? "s are " : " is ")}{string.Join(" and ", names)}. The abbreviation is clear to a clinician, so there is no need to expand or change it, and your score is not affected.");
            tip = LdlToken.Replace(HbA1cToken.Replace(quote, "HbA1c"), "LDL-C");
        }

        if (prep)
        {
            parts.Add("Both \"at\" and \"of\" are correct ways to report a result or a vital sign, depending on the sentence, so no change is needed. Keep the value and unit exactly as in the case notes.");
        }

        if (article)
        {
            parts.Add("Forms such as \"HbA1c at 10%\", \"an HbA1c level of 10%\" and \"an HbA1c of 10%\" are all correct English: there is no need to add or remove \"level\" or an article.");
        }

        return new WritingValidWordingVerdict("clinical_value_wording", string.Join(' ', parts), Criterion: null, KeepFix: false, Fix: tip);
    }

    // WA-03: a family history "in", "related to" or "through" a clearly named relative.
    private static readonly Regex FamilyExpression = new(
        @"\b(?:in|related\s+to|through)\s+(?<own>her|his|their|the\s+patient's)\s+(?<rel>(?:(?:maternal|paternal)\s+)?(?:mother|father|sister|brother|parents?|siblings?|grandmother|grandfather|grandparents?|aunt|uncle|son|daughter|cousin))\b",
        Opts, Timeout);

    private static readonly Regex FamilyHistoryWord = new(@"\bfamily\b|\brelatives?\b", Opts, Timeout);

    private static readonly Regex ConcisenessComplaint = new(
        @"\b(?:word(?:y|ier|iest|iness)|verbose|verbosity|lengthy|lengthier|longer|long-?winded|concise\w*|redundan\w*|unnecessar\w*|superfluous|shorten\w*|shorter|simpl(?:er|ify|ified|ification)|streamlin\w*|tighten\w*|trim\w*|compress\w*|succinct\w*|brief(?:er)?|direct(?:ly)?|remov\w*|delet\w*|omit\w*|drop\w*)\b",
        Opts, Timeout);

    // Real relevance, ambiguity or accuracy complaints stay: only the conciseness complaint is demoted.
    private static readonly Regex IrrelevantInfo = new(
        @"\b(?:irrelevan\w*|not relevant|no (?:clinical )?relevance|adds nothing|no bearing|not needed|not required|unneeded|unnecessary|not necessary|redundant|superfluous|(?:can|could|should)\s+be\s+(?:removed|omitted|deleted|dropped)|does not (?:affect|inform|help))\b",
        Opts, Timeout);

    private static WritingValidWordingVerdict? FamilyHistoryWording(string quote, string message)
    {
        var expression = FamilyExpression.Match(quote);
        if (!expression.Success) return null;
        if (!FamilyHistoryWord.IsMatch(quote) && !FamilyHistoryWord.IsMatch(message)) return null;
        if (!ConcisenessComplaint.IsMatch(message) || RealDefect.IsMatch(message) || IrrelevantInfo.IsMatch(message)) return null;

        var relative = expression.Groups["own"].Value + " " + expression.Groups["rel"].Value;
        return new WritingValidWordingVerdict(
            "family_history_wording",
            $"Optional wording choice: \"in {relative}\" is the most idiomatic form, but \"related to {relative}\" and \"through {relative}\" are also clear when the affected relative is obvious. Your wording is valid and does not lower your score.",
            Criterion: null, KeepFix: false);
    }

    // WA-04: "symptoms / features suggestive of / consistent with" keeps the diagnostic uncertainty the notes support.
    private static readonly Regex DiagnosticPhrase = new(
        @"\b(?:symptoms|features|signs)\s+(?:that\s+are\s+)?(?<ph>suggestive\s+of|consistent\s+with)\b",
        Opts, Timeout);

    private static readonly Regex CertaintyClaim = new(@"\b(?:confirm\w*|certain\w*|overstat\w*|upgrad\w*|definit\w*)\b", Opts, Timeout);

    private static WritingValidWordingVerdict? DiagnosticIntroduction(string quote, string message)
    {
        var phrase = DiagnosticPhrase.Match(quote);
        if (!phrase.Success) return null;
        if (!ConcisenessComplaint.IsMatch(message) || RealDefect.IsMatch(message) || IrrelevantInfo.IsMatch(message) || CertaintyClaim.IsMatch(message)) return null;

        var used = Regex.Replace(phrase.Groups["ph"].Value, @"\s+", " ");
        return new WritingValidWordingVerdict(
            "diagnostic_introduction",
            $"Your introduction is valid: \"{used}\" is an acceptable way to introduce a clinical picture, and it keeps the level of diagnostic certainty the case notes support. Keep the uncertainty as it is; this does not lower your score.",
            Criterion: null, KeepFix: false);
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

    /// <summary>The Suggested fix a demoted finding keeps: the computed notation tip, the grader's optional alternative, or the candidate's own wording.</summary>
    public static string? FixFor(WritingValidWordingVerdict verdict, string? originalFix, string? quote)
        => verdict.Fix ?? (verdict.KeepFix && !string.IsNullOrWhiteSpace(originalFix) ? originalFix : quote);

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

        verdict = Check(finding.Quote, finding.Message, letter, finding.FixSuggestion);
        if (verdict is null) return finding;

        var criterion = verdict.Criterion ?? finding.PrimaryCriterionCode;
        return finding with
        {
            Severity = WritingCandidateSeverityPolicy.Info,
            CandidateBehavior = WritingCandidateBehaviors.CoachingOnly,
            Message = verdict.Message,
            // "Keep it as written" shows as the candidate's own wording; a missing fix would fall back to a generic rewrite request.
            FixSuggestion = FixFor(verdict, finding.FixSuggestion, finding.Quote),
            PrimaryCriterionCode = criterion,
            Category = WritingSubmissionEvaluationPipeline.AiCategoryForCriterion(criterion),
        };
    }
}

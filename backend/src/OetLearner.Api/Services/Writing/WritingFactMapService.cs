using System.Text.RegularExpressions;

namespace OetLearner.Api.Services.Writing;

public sealed record WritingFactEvidence(
    string FactText,
    string SourceReference,
    string Classification,
    string CandidateStatus,
    string? CandidateExcerpt,
    string Explanation);

public sealed record WritingFactMap(IReadOnlyList<WritingFactEvidence> Facts)
{
    public IReadOnlyList<WritingFactEvidence> RequiredFacts
        => Facts.Where(x => x.Classification == "required").ToArray();
}

/// <summary>
/// Conservative case-note map. It only treats text from the supplied case notes
/// as factual evidence; candidate-only clinical claims are classified as
/// invented rather than being added to the fact map.
/// </summary>
public static class WritingFactMapService
{
    // Source grounding: a claim is "invented" only when the letter says it and NONE of the forms the case notes use for
    // it is present. Word-bounded ("hives" is not HIV) and synonym-aware ("diabetic", "T2DM", "CVA", "seizures", "LMP").
    private static readonly (string Claim, Regex InLetter, Regex InSource)[] ClinicalClaims =
    [
        ("diabetes", Rx(@"\bdiabet\w*"), Rx(@"\bdiabet\w*|\bt[12]dm\b|\bniddm\b|\biddm\b")),
        ("cancer", Rx(@"\bcancer\w*"), Rx(@"\bcancer\w*|carcinoma|\bmalignan\w*|\bneoplas\w*")),
        ("hiv", Rx(@"\bhiv\b"), Rx(@"\bhiv\b")),
        ("pregnancy", Rx(@"\bpregnan\w*"), Rx(@"\bpregnan\w*|\bgravid\w*|\bantenatal\b|\bgestation\w*")),
        ("renal failure", Rx(@"\brenal\s+failure\b"), Rx(@"\brenal\s+(?:failure|impairment|insufficiency)\b|\bkidney\s+(?:failure|disease)\b|\bckd\b|\besrf\b")),
        ("stroke", Rx(@"\bstroke\b"), Rx(@"\bstroke\b|\bcva\b|cerebrovascular")),
        ("epilepsy", Rx(@"\bepilep\w*"), Rx(@"\bepilep\w*|\bseizure\w*|\bconvuls\w*")),
        ("myocardial infarction", Rx(@"\bmyocardial\s+infarct\w*"), Rx(@"\bmyocardial\s+infarct\w*|\bstemi\b|\bnstemi\b|\bheart\s+attack\b")),
        ("heart attack", Rx(@"\bheart\s+attack\b"), Rx(@"\bheart\s+attack\b|\bmyocardial\s+infarct\w*|\bstemi\b|\bnstemi\b")),
    ];

    private static Regex Rx(string pattern)
        => new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly string[] RequiredWords =
    ["diagnosis", "symptom", "finding", "management", "medicine", "medication", "treatment", "follow", "referral", "request", "allergy", "asthma", "eczema", "hay fever", "smoking", "alcohol", "drink"];

    public static WritingFactMap Build(
        string caseNotes,
        string candidateLetter,
        string recipientCategory,
        string? letterType = null)
    {
        var source = caseNotes ?? string.Empty;
        var candidate = candidateLetter ?? string.Empty;
        var facts = new List<WritingFactEvidence>();
        var sourceLines = source.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        for (var index = 0; index < sourceLines.Length; index++)
        {
            var factText = sourceLines[index].Trim();
            if (factText.Length == 0) continue;
            var classification = ClassifyFact(factText, recipientCategory, letterType);
            var included = CandidateIncludesFact(factText, candidate);
            var status = classification == "excluded"
                ? included ? "irrelevant" : "not_required"
                : included
                    ? "included_accurately"
                    : classification == "required" ? "missing" : "not_required";
            facts.Add(new WritingFactEvidence(
                factText,
                $"case-note-line:{index + 1}",
                classification,
                status,
                included ? FindCandidateExcerpt(factText, candidate) : null,
                included ? "The candidate included a matching case-note fact." : "The candidate did not include this fact."));
        }

        var atopicCondition = Regex.IsMatch(source, @"\b(?:asthma|eczema|hay fever)\b", RegexOptions.IgnoreCase);
        var hasAllergyFact = Regex.IsMatch(source, @"\ballerg(?:y|ies|ic)\b", RegexOptions.IgnoreCase);
        if (atopicCondition && !hasAllergyFact)
        {
            var included = candidate.Contains("allerg", StringComparison.OrdinalIgnoreCase);
            facts.Add(new WritingFactEvidence(
                "Allergy status (required because an atopic condition is present)",
                "case-note-derived:atopic-condition",
                "required",
                included ? "included_accurately" : "missing",
                included ? FindCandidateExcerpt("allergy", candidate) : null,
                "The specification requires allergy status for asthma, eczema, and hay fever regardless of recipient."));
        }

        foreach (var (claim, inLetter, inSource) in ClinicalClaims)
        {
            if (inSource.IsMatch(source) || !inLetter.IsMatch(candidate)) continue;
            facts.Add(new WritingFactEvidence(
                claim,
                "candidate-letter",
                "prohibited",
                "invented",
                FindCandidateExcerpt(claim, candidate),
                "This clinical claim is not traceable to the supplied case notes."));
        }

        return new WritingFactMap(facts);
    }

    private static string ClassifyFact(string fact, string recipientCategory, string? letterType)
    {
        if (string.Equals(letterType, "discharge", StringComparison.OrdinalIgnoreCase)
            && Regex.IsMatch(fact, @"\bfamily history\b|\bsocial history\b|\bsmoking\b|\balcohol\b|\bdrinking\b|\boccupation\b|\bprevious medical history\b", RegexOptions.IgnoreCase))
            return "excluded";
        if (Regex.IsMatch(fact, @"\bfamily history\b|\boccupation\b|\bsocial history\b", RegexOptions.IgnoreCase))
            return "semi_relevant";
        if (Regex.IsMatch(fact, @"\ballerg(?:y|ies|ic)\b", RegexOptions.IgnoreCase)
            && string.Equals(letterType, "discharge", StringComparison.OrdinalIgnoreCase)
            && !Regex.IsMatch(fact, @"\b(?:treatment|treated|medication|medicine|prescribed|influenced)\b", RegexOptions.IgnoreCase))
            return "semi_relevant";
        if (Regex.IsMatch(fact, @"\bsmoking\b|\balcohol\b|\bdrinking\b", RegexOptions.IgnoreCase)
            && string.Equals(recipientCategory, "occupational_therapist", StringComparison.OrdinalIgnoreCase))
            return "semi_relevant";
        return RequiredWords.Any(word => fact.Contains(word, StringComparison.OrdinalIgnoreCase))
            ? "required"
            : "semi_relevant";
    }

    private static bool CandidateIncludesFact(string fact, string candidate)
    {
        var normalizedFact = fact.ToLowerInvariant();
        if (normalizedFact.Contains("allerg"))
            return candidate.Contains("allerg", StringComparison.OrdinalIgnoreCase);
        var words = Regex.Matches(normalizedFact, @"[a-z]{4,}")
            .Select(match => match.Value)
            // Case-note label words carry no clinical content: a fact whose
            // only remaining keyword is e.g. "asthma" must match a candidate
            // that mentions asthma even without repeating the label.
            .Where(word => word is not ("status" or "negative" or "positive" or "patient" or "history" or "present" or "diagnosis" or "diagnosed"))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (words.Length == 0) return candidate.Contains(fact, StringComparison.OrdinalIgnoreCase);
        var hits = words.Count(word => candidate.Contains(word, StringComparison.OrdinalIgnoreCase));
        return hits >= Math.Min(2, words.Length);
    }

    private static string? FindCandidateExcerpt(string fact, string candidate)
    {
        var keyword = Regex.Match(fact, @"[A-Za-z]{4,}").Value;
        if (keyword.Length == 0) return null;
        var match = Regex.Match(candidate, $@"[^.\n]*{Regex.Escape(keyword)}[^.\n]*", RegexOptions.IgnoreCase);
        return match.Success ? match.Value.Trim() : null;
    }

    // ---- Coverage reconciliation: the admin "Assess a candidate letter" path only (owner brief 5 Dec 2026, W-06). Candidate grading never calls it. ----

    public const string StatusIncludedAltered = "included_altered";
    public const string StatusPartiallyIncluded = "partially_included";

    private static readonly TimeSpan ReconcileTimeout = TimeSpan.FromSeconds(1);
    private const RegexOptions ReconcileOpts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static Regex R(string pattern) => new(pattern, ReconcileOpts, ReconcileTimeout);

    private const string MonthPattern = @"(?:jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)[a-z]*\.?";

    // Dates, years, times and clinical durations ("3/7" = three days) are often rewritten in a letter, so their figures are not compared.
    private static readonly Regex[] NotCompared =
    [
        R(@"^\s*(?:\d{1,3}[.)]|[-*])\s+"),
        R(@"\b\d{1,2}[/.\-]\d{1,2}[/.\-]\d{2,4}\b"),
        R(@"\b\d{1,2}(?:st|nd|rd|th)?\s+" + MonthPattern + @",?(?:\s+\d{2,4})?\b"),
        R(@"\b" + MonthPattern + @"\s+\d{1,2}(?:st|nd|rd|th)?\b(?:,?\s+\d{2,4}\b)?"),
        R(@"\b(?:19|20)\d{2}\b"),
        R(@"\b\d{1,2}/(?:7|12|52)\b"),
        R(@"\b\d{1,2}[.:]\d{2}\s*(?:am|pm|a\.m\.|p\.m\.)"),
        R(@"\b\d{1,2}:\d{2}\b"),
        R(@"\b\d{1,2}\s*(?:am|pm|a\.m\.|p\.m\.)"),
    ];

    // A figure glued to letters (HbA1c, SpO2, T2DM) is part of a name, not a value.
    private static readonly Regex Figure = R(@"(?<![A-Za-z0-9.])\d+(?:\.\d+)?");
    private static readonly Regex Token = R(@"[a-z][a-z0-9]{2,}");
    private static readonly Regex PartSplit = R(@";|\s+-\s+|,");

    private static readonly Dictionary<string, string> NumberWords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["one"] = "1", ["two"] = "2", ["three"] = "3", ["four"] = "4", ["five"] = "5", ["six"] = "6", ["seven"] = "7", ["eight"] = "8", ["nine"] = "9",
        ["ten"] = "10", ["eleven"] = "11", ["twelve"] = "12", ["thirteen"] = "13", ["fourteen"] = "14", ["fifteen"] = "15", ["sixteen"] = "16",
        ["seventeen"] = "17", ["eighteen"] = "18", ["nineteen"] = "19", ["twenty"] = "20", ["thirty"] = "30", ["forty"] = "40", ["fifty"] = "50",
        ["sixty"] = "60", ["seventy"] = "70", ["eighty"] = "80", ["ninety"] = "90", ["once"] = "1", ["twice"] = "2",
    };

    // Words that carry no clinical content of their own: case-note labels and joining words.
    private static readonly HashSet<string> NoContent = new(StringComparer.OrdinalIgnoreCase)
    {
        "and", "the", "for", "with", "from", "that", "this", "have", "has", "had", "were", "was", "been", "will", "are", "not", "but", "his", "her", "hers",
        "she", "him", "they", "their", "them", "also", "into", "onto", "over", "under", "after", "before", "since", "about", "than", "then", "when", "which",
        "who", "per", "due", "patient", "status", "negative", "positive", "history", "present", "diagnosis", "diagnosed", "daily", "noted", "states",
    };

    /// <summary>
    /// Checks each case-note line the letter was found to include against the letter and the score-bearing findings. A line whose sentence in the letter is
    /// corrected by a Content, Purpose or Conciseness finding becomes <c>included_altered</c> (the finding gets the line as its <c>SourceReference</c>); a line
    /// with several parts (split at ";", " - " or ",") of which only some appear becomes <c>partially_included</c>, naming the missing parts; a figure in the
    /// line that the letter does not contain makes it <c>included_altered</c>. Language, genre and layout findings do not change a fact. Missing lines are
    /// left as they are. Pure: no score, grade or finding text changes.
    /// </summary>
    public static (IReadOnlyList<WritingLetterAssessmentFact> Facts, IReadOnlyList<WritingLetterAssessmentFinding> Findings) Reconcile(
        IReadOnlyList<WritingLetterAssessmentFact> facts, string? letterText, IReadOnlyList<WritingLetterAssessmentFinding> findings)
    {
        var letter = letterText ?? string.Empty;
        var outFindings = findings.ToList();
        var outFacts = new List<WritingLetterAssessmentFact>(facts.Count);
        if (letter.Trim().Length == 0) return (facts, findings);
        try
        {
            var sentences = Sentences(letter);
            var letterFigures = Figures(letter, letterSide: true);
            foreach (var fact in facts)
            {
                if (fact.CandidateStatus != "included_accurately" || !fact.SourceReference.StartsWith("case-note-line:", StringComparison.Ordinal))
                {
                    outFacts.Add(fact);
                    continue;
                }

                // 1. A score-bearing finding on the sentence that carries this line.
                var sentence = MatchedSentence(fact.FactText, letter, sentences);
                var altering = new List<int>();
                if (sentence is { } span)
                {
                    for (var i = 0; i < outFindings.Count; i++)
                    {
                        if (AltersFacts(outFindings[i]) && Overlaps(outFindings[i], letter, span)) altering.Add(i);
                    }
                }

                // 2. The parts of a compound line that do not appear in the letter.
                var parts = PartSplit.Split(fact.FactText).Select(p => p.Trim()).Where(p => Keywords(p).Count > 0 || Figures(p, letterSide: false).Count > 0).ToList();
                var missingParts = parts.Count >= 2 ? parts.Where(p => !PartCovered(p, letter, letterFigures)).ToList() : [];
                if (missingParts.Count == parts.Count) missingParts = [];
                var coveredText = missingParts.Count == 0 ? fact.FactText : string.Join(" ", parts.Except(missingParts));

                // 3. A figure in the notes that the letter does not contain.
                var missingFigures = Figures(coveredText, letterSide: false).Where(n => !letterFigures.Contains(n)).Distinct().ToList();

                if (altering.Count > 0)
                {
                    var first = outFindings[altering[0]];
                    foreach (var i in altering)
                        if (outFindings[i].SourceReference is null) outFindings[i] = outFindings[i] with { SourceReference = fact.SourceReference };
                    var said = string.IsNullOrWhiteSpace(first.Quote) ? Clip(first.Message, 160) : "\"" + Clip(first.Quote!, 60) + "\": " + Clip(first.Message, 160);
                    outFacts.Add(fact with
                    {
                        CandidateStatus = StatusIncludedAltered,
                        Explanation = "Included, but a correction changes it: " + said.TrimEnd('.') + "." + MissingNote(missingParts),
                    });
                }
                else if (missingFigures.Count > 0)
                {
                    outFacts.Add(fact with
                    {
                        CandidateStatus = StatusIncludedAltered,
                        Explanation = "Included, but the figure" + (missingFigures.Count == 1 ? " " : "s ") + string.Join(", ", missingFigures)
                                      + " from the case notes " + (missingFigures.Count == 1 ? "does" : "do") + " not appear in the letter." + MissingNote(missingParts),
                    });
                }
                else if (missingParts.Count > 0)
                {
                    outFacts.Add(fact with
                    {
                        CandidateStatus = StatusPartiallyIncluded,
                        Explanation = "Partly included." + MissingNote(missingParts),
                    });
                }
                else
                {
                    outFacts.Add(fact);
                }
            }
        }
        catch (RegexMatchTimeoutException)
        {
            // A pathological text: the coverage stays as the fact map found it.
            return (facts, findings);
        }

        return (outFacts, outFindings);
    }

    private static string MissingNote(IReadOnlyList<string> missingParts)
        => missingParts.Count == 0 ? string.Empty : " Not found in the letter: " + string.Join("; ", missingParts.Select(p => Clip(p, 80))) + ".";

    private static string Clip(string value, int max) => value.Length <= max ? value.Trim() : value[..max].Trim() + "...";

    /// <summary>A score-bearing error on Content, Purpose or Conciseness and clarity (the criteria that judge what the letter says), not a grouped duplicate.</summary>
    private static bool AltersFacts(WritingLetterAssessmentFinding f)
    {
        if (f.IsGroupedDuplicate || f.Classification != WritingFindingClassifications.Error) return false;
        var c = (f.Criterion ?? string.Empty).ToLowerInvariant();
        return !(c.Contains("language") || c.Contains("genre") || c.Contains("organis") || c.Contains("organiz") || c.Contains("layout"));
    }

    private static bool Overlaps(WritingLetterAssessmentFinding f, string letter, (int Start, int End) span)
    {
        if (f.StartOffset is { } s && f.EndOffset is { } e && e > s && e <= letter.Length) return s < span.End && e > span.Start;
        var quote = (f.Quote ?? string.Empty).Trim();
        return quote.Length > 0 && letter[span.Start..span.End].Contains(quote, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The letter split into sentences (a full stop between two digits, as in 37.8, does not end one).</summary>
    private static List<(int Start, int End)> Sentences(string text)
    {
        var spans = new List<(int Start, int End)>();
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var decimalPoint = c == '.' && i > 0 && i + 1 < text.Length && char.IsDigit(text[i - 1]) && char.IsDigit(text[i + 1]);
            if (!(c is '!' or '?' or '\n' || (c == '.' && !decimalPoint))) continue;
            if (text[start..(i + 1)].Trim().Length > 0) spans.Add((start, i + 1));
            start = i + 1;
        }

        if (start < text.Length && text[start..].Trim().Length > 0) spans.Add((start, text.Length));
        return spans;
    }

    private static List<string> Keywords(string text)
        => Token.Matches(text.ToLowerInvariant()).Select(m => m.Value).Where(w => !NoContent.Contains(w)).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>True when the letter has a word that starts like the keyword ("request" finds "requested", "diabetes" finds "diabetic").</summary>
    private static bool HasWord(string text, string keyword)
    {
        var stem = keyword.Length > 5 ? keyword[..5] : keyword;
        var pattern = keyword.Length <= 3 ? @"\b" + Regex.Escape(keyword) + @"\b" : @"\b" + Regex.Escape(stem);
        return Regex.IsMatch(text, pattern, ReconcileOpts, ReconcileTimeout);
    }

    private static (int Start, int End)? MatchedSentence(string fact, string letter, IReadOnlyList<(int Start, int End)> sentences)
    {
        var keywords = Keywords(fact);
        if (keywords.Count == 0) return null;
        (int Start, int End)? best = null;
        var bestHits = 0;
        foreach (var span in sentences)
        {
            var text = letter[span.Start..span.End];
            var hits = keywords.Count(k => HasWord(text, k));
            if (hits > bestHits)
            {
                bestHits = hits;
                best = span;
            }
        }

        return best;
    }

    private static bool PartCovered(string part, string letter, IReadOnlySet<string> letterFigures)
    {
        var keywords = Keywords(part);
        if (keywords.Count > 0)
        {
            var hits = keywords.Count(k => HasWord(letter, k));
            return hits >= Math.Max(1, (keywords.Count + 1) / 2);
        }

        var figures = Figures(part, letterSide: false);
        return figures.Count > 0 && figures.All(letterFigures.Contains);
    }

    /// <summary>The figures of a text as normalised strings ("07" is "7"). On the notes side dates, years, times and durations are left out; on the letter
    /// side the number words one to ninety count as figures too.</summary>
    private static HashSet<string> Figures(string text, bool letterSide)
    {
        var value = text;
        if (!letterSide)
        {
            foreach (var rx in NotCompared) value = rx.Replace(value, " ");
        }

        var figures = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in Figure.Matches(value)) figures.Add(NormaliseFigure(m.Value));
        if (letterSide)
        {
            foreach (Match m in Token.Matches(value))
                if (NumberWords.TryGetValue(m.Value, out var digits)) figures.Add(digits);
        }

        return figures;
    }

    private static string NormaliseFigure(string raw)
    {
        var whole = raw.Split('.')[0].TrimStart('0');
        var dot = raw.IndexOf('.');
        return (whole.Length == 0 ? "0" : whole) + (dot >= 0 ? raw[dot..] : string.Empty);
    }
}

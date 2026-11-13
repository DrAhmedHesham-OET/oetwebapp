using System.Globalization;
using System.Text.RegularExpressions;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

public sealed record AiccWrSentenceEvidence(
    string Id, string ParagraphRole, int Words, IReadOnlyList<int> SourceRefs, IReadOnlyList<int> InvalidRefs, bool Supported, IReadOnlyList<string> Flags);

/// <summary>Status is included (a sentence cites it), excluded (not cited and not essential), missing (essential and not cited) or
/// not_evaluated (there is no model answer yet).</summary>
public sealed record AiccWrNoteEvidence(int N, string Relevance, string Status, string Reason, IReadOnlyList<string> UsedBySentences);

public sealed record AiccWrEvidenceReport(
    IReadOnlyList<AiccWrSentenceEvidence> Sentences, IReadOnlyList<AiccWrNoteEvidence> Notes,
    IReadOnlyList<int> MissingEssential, IReadOnlyList<int> IncludedIrrelevant, IReadOnlyList<string> UnsupportedSentences,
    int Included, int Excluded, int Missing, AiccWrWordCountReport WordCount, IReadOnlyList<AiccValidationIssue> Issues);

/// <summary>The evidence map of a model answer (spec section 06): which case-note lines each sentence rests on, which lines are included,
/// excluded (with the reason) or missing, sentences with no or invalid source, and exact date, dose, frequency and measurement mismatches
/// between a sentence and the lines it cites. Pure and deterministic: no I/O, no model call. These are OFFICIAL_CRITERION checks of Content
/// accuracy against the notes, plus clearly labelled review aids.</summary>
public static class AiccWrEvidenceMap
{
    private sealed class Ctx
    {
        public Dictionary<int, AiccWrNote> Notes { get; } = [];
        public Dictionary<int, IReadOnlyList<AiccWrDateRef>> Dates { get; } = [];
        public Dictionary<int, IReadOnlyList<AiccWrMeasure>> Measures { get; } = [];
        public Dictionary<int, IReadOnlySet<string>> Numbers { get; } = [];
        public Dictionary<int, IReadOnlyList<ClinicalAbbreviationGlossary.FrequencyMention>> Frequencies { get; } = [];
        public List<AiccWrDateRef> AllowedDates { get; } = [];
        public HashSet<string> Ages { get; } = new(StringComparer.Ordinal);
    }

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];

    private static AiccValidationIssue Issue(string severity, string category, string anchor, string quote, string ruleClass, string message)
        => new(severity, category, anchor, quote, AiccWrConstants.Tag(ruleClass, message));

    public static AiccWrEvidenceReport Build(AiccWrContent content)
    {
        var issues = new List<AiccValidationIssue>();
        var letter = content.ModelAnswer;
        var ctx = new Ctx();
        foreach (var note in content.Notes) ctx.Notes.TryAdd(note.N, note);
        foreach (var (n, note) in ctx.Notes)
        {
            ctx.Dates[n] = AiccWrQuantities.Dates(note.Text);
            ctx.Measures[n] = AiccWrQuantities.Measures(note.Text);
            ctx.Numbers[n] = AiccWrQuantities.Numbers(note.Text, includeWords: true, includeOne: true);
            ctx.Frequencies[n] = ClinicalAbbreviationGlossary.FindFrequencies(note.Text);
        }

        foreach (var d in AiccWrQuantities.Dates(content.Task.TodayDate)) ctx.AllowedDates.Add(d);
        if (AiccWrFactSkeletonValidator.TryDate(content.Skeleton?.LetterDate, out var ld))
            ctx.AllowedDates.Add(new AiccWrDateRef(ld.Day, ld.Month, ld.Year, ld.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        CollectAges(content, ctx);

        if (letter is null || letter.Sentences.Count == 0)
        {
            var idle = content.Notes
                .Select(n => new AiccWrNoteEvidence(n.N, n.Relevance, "not_evaluated", "There is no model answer yet.", []))
                .ToList();
            return new AiccWrEvidenceReport([], idle, [], [], [], 0, 0, 0, AiccWrWordCount.Report(0), issues);
        }

        var sentenceEvidence = new List<AiccWrSentenceEvidence>();
        var usedBy = new Dictionary<int, List<string>>();
        var unsupported = new List<string>();

        for (var i = 0; i < letter.Sentences.Count; i++)
        {
            var s = letter.Sentences[i];
            var anchor = $"modelAnswer.sentences[{i}].text";
            var quote = Clip(s.Text, 160);
            var valid = s.SourceRefs.Where(ctx.Notes.ContainsKey).Distinct().ToList();
            var invalid = s.SourceRefs.Where(r => !ctx.Notes.ContainsKey(r)).Distinct().ToList();
            var flags = new List<string>();

            foreach (var r in valid)
            {
                if (!usedBy.TryGetValue(r, out var users)) usedBy[r] = users = [];
                users.Add(s.Id);
            }

            foreach (var r in invalid)
            {
                flags.Add($"invalid_ref_{r}");
                issues.Add(Issue(AiccSeverities.High, "inconsistency", anchor, quote, AiccWrConstants.ClassIntegrity,
                    $"Sentence {s.Id} cites case-note line {r}, which does not exist."));
            }

            var supported = valid.Count > 0 || s.ParagraphRole == AiccWrConstants.RoleContact;
            if (valid.Count == 0 && s.ParagraphRole != AiccWrConstants.RoleContact)
            {
                flags.Add("no_source_reference");
                unsupported.Add(s.Id);
                if (s.ParagraphRole == AiccWrConstants.RoleRequest)
                    issues.Add(Issue(AiccSeverities.Medium, "rule_violation", anchor, quote, AiccWrConstants.ClassOfficial,
                        $"The request in sentence {s.Id} is not tied to any case-note line that plans the action (a request must rest on a planned step in the notes)."));
                else if (s.ParagraphRole == AiccWrConstants.RoleIntroduction)
                    issues.Add(Issue(AiccSeverities.Medium, "unsupported_clinical_fact", anchor, quote, AiccWrConstants.ClassOfficial,
                        $"Introduction sentence {s.Id} cites no case-note line; check that it adds no fact the notes do not hold."));
                else
                    issues.Add(Issue(AiccSeverities.High, "unsupported_clinical_fact", anchor, quote, AiccWrConstants.ClassOfficial,
                        $"Sentence {s.Id} cites no case-note line, so its content is unsupported by the notes."));
            }

            if (valid.Count > 0)
            {
                CheckDates(s, anchor, quote, valid, ctx, issues, flags);
                var doseValues = CheckMeasures(s, anchor, quote, valid, ctx, issues, flags);
                CheckFrequency(s, anchor, quote, valid, ctx, doseValues.Count > 0, issues, flags);
                CheckNumbers(s, anchor, quote, valid, ctx, doseValues, issues, flags);

                if (content.Recipient.KnowsPatient == true && valid.All(r => ctx.Notes[r].Relevance == AiccWrConstants.RelevanceBackground))
                {
                    flags.Add("known_reader_background");
                    issues.Add(Issue(AiccSeverities.Low, "house_style", anchor, quote, AiccWrConstants.ClassHouseStyle,
                        $"Sentence {s.Id} restates background the recipient already knows (review aid: keep only what is new, changed or needed for the request)."));
                }
            }

            sentenceEvidence.Add(new AiccWrSentenceEvidence(s.Id, s.ParagraphRole, AiccWrWordCount.Count(s.Text), valid, invalid, supported && invalid.Count == 0, flags));
        }

        var noteEvidence = new List<AiccWrNoteEvidence>();
        var missing = new List<int>();
        var includedIrrelevant = new List<int>();
        for (var idx = 0; idx < content.Notes.Count; idx++)
        {
            var note = content.Notes[idx];
            if (usedBy.TryGetValue(note.N, out var users))
            {
                noteEvidence.Add(new AiccWrNoteEvidence(note.N, note.Relevance, "included", "Cited by " + string.Join(", ", users) + ".", users));
                if (note.Relevance == AiccWrConstants.RelevanceIrrelevant)
                {
                    includedIrrelevant.Add(note.N);
                    var first = 0;
                    for (var k = 0; k < letter.Sentences.Count; k++)
                    {
                        if (letter.Sentences[k].Id == users[0])
                        {
                            first = k;
                            break;
                        }
                    }

                    issues.Add(Issue(AiccSeverities.Medium, "rule_violation", $"modelAnswer.sentences[{first}].text",
                        Clip(letter.Sentences[first].Text, 160), AiccWrConstants.ClassOfficial,
                        $"Case-note line {note.N} is tagged irrelevant but the answer uses it (inclusion of an irrelevant fact)."));
                }

                continue;
            }

            if (note.Relevance == AiccWrConstants.RelevanceEssential)
            {
                missing.Add(note.N);
                noteEvidence.Add(new AiccWrNoteEvidence(note.N, note.Relevance, "missing", "Essential line not used by any sentence.", []));
                issues.Add(Issue(AiccSeverities.Medium, "rule_violation", $"caseNotes[{idx}].text", Clip(note.Text, 160), AiccWrConstants.ClassOfficial,
                    $"Essential case-note line {note.N} is not used by the model answer (omitted essential fact)."));
                continue;
            }

            var reason = note.Relevance switch
            {
                AiccWrConstants.RelevanceSupporting => "Left out: a supporting detail. Check that the request does not need it.",
                AiccWrConstants.RelevanceBackground => "Left out: background the reader does not need for the task.",
                AiccWrConstants.RelevanceIrrelevant => "Left out: irrelevant by design.",
                _ => "Left out: this line has no relevance label yet.",
            };
            noteEvidence.Add(new AiccWrNoteEvidence(note.N, note.Relevance, "excluded", reason, []));
        }

        CheckDuplicatedRequest(content, letter, issues);

        return new AiccWrEvidenceReport(
            sentenceEvidence, noteEvidence, missing, includedIrrelevant, unsupported,
            noteEvidence.Count(n => n.Status == "included"), noteEvidence.Count(n => n.Status == "excluded"), missing.Count,
            AiccWrWordCount.Report(AiccWrWordCount.BodyWords(letter)), issues);
    }

    private static void CollectAges(AiccWrContent content, Ctx ctx)
    {
        var patient = content.Skeleton?.Patient;
        if (patient is null) return;
        if (patient.Age is { } given) ctx.Ages.Add(given.ToString(CultureInfo.InvariantCulture));
        if (AiccWrFactSkeletonValidator.TryDate(patient.DateOfBirth, out var dob))
        {
            var reference = AiccWrFactSkeletonValidator.TryDate(content.Skeleton!.LetterDate, out var letterDate) ? letterDate : DateOnly.FromDateTime(DateTime.UtcNow);
            ctx.Ages.Add(AiccWrFactSkeletonValidator.AgeOn(dob, reference).ToString(CultureInfo.InvariantCulture));
        }
    }

    private static string DatesText(IEnumerable<AiccWrDateRef> dates) => string.Join(", ", dates.Select(d => d.Raw).Distinct());

    private static void CheckDates(
        AiccWrSentence s, string anchor, string quote, List<int> valid, Ctx ctx, List<AiccValidationIssue> issues, List<string> flags)
    {
        var inRefs = valid.SelectMany(n => ctx.Dates[n]).ToList();
        foreach (var date in AiccWrQuantities.Dates(s.Text))
        {
            if (inRefs.Any(x => AiccWrQuantities.SameDate(date, x))) continue;
            if (ctx.AllowedDates.Any(x => AiccWrQuantities.SameDate(date, x))) continue;
            var elsewhere = ctx.Dates.Where(kv => !valid.Contains(kv.Key) && kv.Value.Any(x => AiccWrQuantities.SameDate(date, x))).Select(kv => kv.Key).ToList();
            if (elsewhere.Count > 0)
            {
                flags.Add("date_in_other_line");
                issues.Add(Issue(AiccSeverities.Low, "inconsistency", anchor, date.Raw, AiccWrConstants.ClassIntegrity,
                    $"The date '{date.Raw}' in sentence {s.Id} is in case-note line {string.Join(", ", elsewhere)} but the sentence does not cite it."));
            }
            else if (inRefs.Count > 0)
            {
                flags.Add("date_mismatch");
                issues.Add(Issue(AiccSeverities.High, "source_contradiction", anchor, date.Raw, AiccWrConstants.ClassOfficial,
                    $"The date '{date.Raw}' in sentence {s.Id} differs from the date(s) in the cited note(s): {DatesText(inRefs)}."));
            }
            else
            {
                flags.Add("date_unsupported");
                issues.Add(Issue(AiccSeverities.High, "unsupported_clinical_fact", anchor, date.Raw, AiccWrConstants.ClassOfficial,
                    $"The date '{date.Raw}' in sentence {s.Id} is not in the cited notes or in any case-note line."));
            }
        }
    }

    /// <summary>Doses and measurements. Returns the numeric values it judged, so the plain-number check does not judge them again.</summary>
    private static HashSet<string> CheckMeasures(
        AiccWrSentence s, string anchor, string quote, List<int> valid, Ctx ctx, List<AiccValidationIssue> issues, List<string> flags)
    {
        var judged = new HashSet<string>(StringComparer.Ordinal);
        var inRefs = valid.SelectMany(n => ctx.Measures[n]).ToList();
        foreach (var measure in AiccWrQuantities.Measures(s.Text))
        {
            judged.Add(measure.Value);
            if (inRefs.Any(x => x.Value == measure.Value && x.Unit == measure.Unit)) continue;
            if (inRefs.Any(x => x.Value == measure.Value))
            {
                flags.Add("unit_mismatch");
                var cited = inRefs.First(x => x.Value == measure.Value);
                issues.Add(Issue(AiccSeverities.High, "source_contradiction", anchor, measure.Raw, AiccWrConstants.ClassOfficial,
                    $"'{measure.Raw}' in sentence {s.Id} has a different unit from the cited note ('{cited.Raw}')."));
                continue;
            }

            // The note may write the same value without a recognisable unit ("37.8C"): the value is present, so it is accepted.
            if (valid.Any(n => ctx.Numbers[n].Contains(measure.Value))) continue;

            var elsewhere = ctx.Notes.Keys.Where(n => !valid.Contains(n) && (ctx.Numbers[n].Contains(measure.Value))).ToList();
            if (elsewhere.Count > 0)
            {
                flags.Add("value_in_other_line");
                issues.Add(Issue(AiccSeverities.Low, "inconsistency", anchor, measure.Raw, AiccWrConstants.ClassIntegrity,
                    $"'{measure.Raw}' in sentence {s.Id} is in case-note line {string.Join(", ", elsewhere)} but the sentence does not cite it."));
            }
            else
            {
                flags.Add("measure_unsupported");
                issues.Add(Issue(AiccSeverities.High, "unsupported_clinical_fact", anchor, measure.Raw, AiccWrConstants.ClassOfficial,
                    $"'{measure.Raw}' in sentence {s.Id} (a dose or measurement) is not in the cited notes or in any case-note line."));
            }
        }

        return judged;
    }

    /// <summary>Frequencies are compared by meaning, never by spelling: a letter is wrong only when its frequency matches none the cited notes give.</summary>
    private static void CheckFrequency(
        AiccWrSentence s, string anchor, string quote, List<int> valid, Ctx ctx, bool hasDose, List<AiccValidationIssue> issues, List<string> flags)
    {
        if (!hasDose) return;
        var letterFrequencies = ClinicalAbbreviationGlossary.FindFrequencies(s.Text);
        if (letterFrequencies.Count == 0) return;
        var noteKeys = valid.SelectMany(n => ctx.Frequencies[n]).Select(f => f.Key).Distinct().ToList();
        if (noteKeys.Count == 0) return;
        foreach (var f in letterFrequencies)
        {
            if (noteKeys.Any(k => ClinicalAbbreviationGlossary.AreCompatible(f.Key, k))) continue;
            flags.Add("frequency_mismatch");
            issues.Add(Issue(AiccSeverities.High, "source_contradiction", anchor, f.Raw, AiccWrConstants.ClassOfficial,
                $"The frequency '{f.Raw}' ({ClinicalAbbreviationGlossary.Describe(f.Key)}) in sentence {s.Id} matches none of the cited notes ({string.Join(", ", noteKeys.Select(ClinicalAbbreviationGlossary.Describe))})."));
        }
    }

    private static void CheckNumbers(
        AiccWrSentence s, string anchor, string quote, List<int> valid, Ctx ctx, HashSet<string> alreadyJudged,
        List<AiccValidationIssue> issues, List<string> flags)
    {
        var stated = AiccWrQuantities.StatedAges(s.Text);
        foreach (var number in AiccWrQuantities.Numbers(s.Text, includeWords: true, includeOne: false))
        {
            if (alreadyJudged.Contains(number)) continue;
            if (stated.Contains(number) && ctx.Ages.Contains(number)) continue;
            if (valid.Any(n => ctx.Numbers[n].Contains(number))) continue;
            var elsewhere = ctx.Notes.Keys.Where(n => !valid.Contains(n) && ctx.Numbers[n].Contains(number)).ToList();
            if (elsewhere.Count > 0)
            {
                flags.Add("number_in_other_line");
                issues.Add(Issue(AiccSeverities.Low, "inconsistency", anchor, quote, AiccWrConstants.ClassIntegrity,
                    $"The number {number} in sentence {s.Id} is in case-note line {string.Join(", ", elsewhere)} but the sentence does not cite it."));
            }
            else
            {
                flags.Add("number_unsupported");
                issues.Add(Issue(AiccSeverities.Medium, "unsupported_clinical_fact", anchor, quote, AiccWrConstants.ClassOfficial,
                    $"The number {number} in sentence {s.Id} is not in the cited notes or in any case-note line (a converted or invented figure)."));
            }
        }
    }

    // ── Duplicated request (a heuristic review aid, never a candidate rule) ─────────────────────────────

    private static readonly (string Concept, string[] Stems)[] Concepts =
    [
        ("assess", new[] { "assess", "review", "evaluat", "opinion", "examin" }),
        ("manage", new[] { "manag", "treat", "ongoing care", "care of" }),
        ("monitor", new[] { "monitor", "follow-up", "follow up", "surveillance", "observe" }),
        ("advise", new[] { "advis", "advice", "guidance", "recommend" }),
        ("investigate", new[] { "investigat", "test", "scan", "imaging", "x-ray", "biopsy", "bloods" }),
        ("admit", new[] { "admit", "admission", "bed" }),
        ("refer", new[] { "refer" }),
    ];

    private static readonly string[] RequestMarkers = ["request", "grateful", "please", "kindly", "refer", "would appreciate", "could you", "ask you"];

    private static IReadOnlySet<string> ConceptsOf(string text)
    {
        var lowered = text.ToLowerInvariant();
        return Concepts.Where(c => c.Stems.Any(stem => lowered.Contains(stem, StringComparison.Ordinal))).Select(c => c.Concept).ToHashSet(StringComparer.Ordinal);
    }

    private static void CheckDuplicatedRequest(AiccWrContent content, AiccWrLetter letter, List<AiccValidationIssue> issues)
    {
        var intro = letter.Sentences.Select((s, i) => (s, i))
            .Where(x => x.s.ParagraphRole == AiccWrConstants.RoleIntroduction && RequestMarkers.Any(m => x.s.Text.Contains(m, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        var closure = letter.Sentences.Select((s, i) => (s, i))
            .Where(x => x.s.ParagraphRole == AiccWrConstants.RoleRequest)
            .ToList();
        if (intro.Count == 0 || closure.Count == 0) return;

        var introConcepts = intro.SelectMany(x => ConceptsOf(x.s.Text)).ToHashSet(StringComparer.Ordinal);
        foreach (var (sentence, index) in closure)
        {
            var shared = ConceptsOf(sentence.Text).Where(introConcepts.Contains).ToList();
            if (shared.Count == 0) continue;
            var introWords = ContentWords(string.Join(' ', intro.Select(x => x.s.Text)), content);
            var closureWords = ContentWords(sentence.Text, content);
            var union = introWords.Union(closureWords).Count();
            var jaccard = union == 0 ? 0 : (double)introWords.Intersect(closureWords).Count() / union;
            if (shared.Count >= 2 || jaccard >= Tunables.AiccWrDuplicateRequestOverlap.Value)
                issues.Add(Issue(AiccSeverities.Medium, "house_style", $"modelAnswer.sentences[{index}].text", Clip(sentence.Text, 160), AiccWrConstants.ClassHouseStyle,
                    $"The closure request in {sentence.Id} may repeat the introduction's request ({string.Join(", ", shared)}). The house rule is one functional request, never in both (heuristic: a person decides)."));
        }
    }

    private static readonly HashSet<string> Stop = new(StringComparer.Ordinal)
    {
        "that", "this", "with", "from", "have", "been", "would", "could", "should", "grateful", "please", "kindly", "about", "which",
        "their", "there", "will", "your", "regarding", "following", "further", "also", "writing", "request", "requested", "when", "them",
    };

    private static HashSet<string> ContentWords(string text, AiccWrContent content)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in new[] { content.Skeleton?.Patient.Name, content.Recipient.Name })
            foreach (var part in (source ?? "").Split(new[] { ' ', ',', '.' }, StringSplitOptions.RemoveEmptyEntries)) names.Add(part);
        return Regex.Matches(text.ToLowerInvariant(), "[a-z]{4,}").Select(m => m.Value).Where(w => !Stop.Contains(w) && !names.Contains(w)).ToHashSet(StringComparer.Ordinal);
    }
}

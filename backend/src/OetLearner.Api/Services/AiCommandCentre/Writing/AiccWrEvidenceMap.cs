using System.Globalization;
using System.Text.RegularExpressions;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;
using OetLearner.Api.Services.Writing;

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
        /// <summary>First word of every medicine the fact skeleton lists.</summary>
        public List<string> Medicines { get; } = [];
        /// <summary>Dates of the heading each fact line sits under.</summary>
        public Dictionary<int, IReadOnlyList<AiccWrDateRef>> HeadingDates { get; set; } = [];
        /// <summary>The day the letter is written.</summary>
        public List<AiccWrDateRef> Today { get; } = [];
    }

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];

    private static AiccValidationIssue Issue(string severity, string category, string anchor, string quote, string ruleClass, string message)
        => new(severity, category, anchor, quote, AiccWrConstants.Tag(ruleClass, message));

    public static AiccWrEvidenceReport Build(AiccWrContent content)
    {
        var issues = new List<AiccValidationIssue>();
        var letter = content.ModelAnswer;
        var ctx = new Ctx();
        // A section heading is layout, not a patient fact: it is never a source a sentence can rest on and is not counted as included, excluded or missing.
        // A date-only encounter header still dates the lines under it, so its date is one a sentence may state.
        var headings = new HashSet<int>();
        ctx.HeadingDates = DatedHeadings(content.Notes);
        foreach (var note in content.Notes)
        {
            if (!note.IsHeading)
            {
                ctx.Notes.TryAdd(note.N, note);
                continue;
            }

            headings.Add(note.N);
            ctx.AllowedDates.AddRange(AiccWrQuantities.Dates(note.Text));
        }

        ctx.Medicines.AddRange((content.Skeleton?.Medications ?? [])
            .Select(m => (m.Name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "")
            .Where(w => w.Length > 2)
            .Distinct(StringComparer.OrdinalIgnoreCase));

        foreach (var (n, note) in ctx.Notes)
        {
            ctx.Dates[n] = AiccWrQuantities.Dates(note.Text);
            ctx.Measures[n] = AiccWrQuantities.Measures(note.Text);
            ctx.Numbers[n] = AiccWrQuantities.Numbers(note.Text, includeWords: true, includeOne: true);
            ctx.Frequencies[n] = ClinicalAbbreviationGlossary.FindFrequencies(note.Text);
        }

        ctx.Today.AddRange(AiccWrQuantities.Dates(content.Task.TodayDate));
        if (AiccWrFactSkeletonValidator.TryDate(content.Skeleton?.LetterDate, out var ld))
            ctx.Today.Add(new AiccWrDateRef(ld.Day, ld.Month, ld.Year, ld.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        ctx.AllowedDates.AddRange(ctx.Today);
        CollectAges(content, ctx);

        if (letter is null || letter.Sentences.Count == 0)
        {
            var idle = content.Notes
                .Where(n => !n.IsHeading)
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
                    headings.Contains(r)
                        ? $"Sentence {s.Id} cites case-note line {r}, which is a section heading, not a patient fact: cite the fact line(s) under it."
                        : $"Sentence {s.Id} cites case-note line {r}, which does not exist."));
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

            // Dates are checked even when a sentence cites nothing: an invented date must not get through on a missing reference.
            CheckDates(s, anchor, quote, valid, ctx, issues, flags);
            CheckMedicationDates(s, anchor, ctx, issues, flags);

            if (valid.Count > 0)
            {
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
            if (note.IsHeading) continue;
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
        CheckUrgentOngoingTreatment(content, letter, usedBy, issues);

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
            if (inRefs.Any(x => Supports(date, x, valid, ctx))) continue;
            if (ctx.AllowedDates.Any(x => Supports(date, x, valid, ctx))) continue;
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

    /// <summary>The source date supports the stated one: same day and month, and no year the source cannot give. A source without a year
    /// supports the letter's own year, the year before, or a year written on the supporting lines.</summary>
    private static bool Supports(AiccWrDateRef stated, AiccWrDateRef source, IReadOnlyCollection<int> lines, Ctx ctx)
    {
        if (!AiccWrQuantities.SameDate(stated, source)) return false;
        if (stated.Year is not { } year || source.Year is not null || ctx.Today.All(t => t.Year is null)) return true;
        return ctx.Today.Any(t => t.Year == year || t.Year == year + 1)
               || lines.Any(n => ctx.Notes[n].Text.Contains(year.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
    }

    private static readonly Regex MedicationDateCue = new(
        @"\b(?:(?:re)?start(?:ed)?|commenc\w*|initiat\w*|began|begun|since|prescribed|stop(?:ped)?|ceased|discontinu\w*|withheld|withdrawn|increased|reduced|changed|switched)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>A month with no day ("since March 2019").</summary>
    private static readonly Regex MonthOnly = new(
        @"\b(?:in|since|from|during|until)\s+(?<m>January|February|March|April|May|June|July|August|September|October|November|December)\b(?:\s+(?<y>\d{4}))?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static readonly string[] Clauses = [";", " and ", " but "];

    private static readonly Regex SectionHeading = new(
        @"\b(?:history|medications?|medicines?|drugs?|social|family|background|allerg\w*|patient)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>Which dated heading each fact line sits under. An undated sub-heading ("Plan:") stays inside its encounter; a new section
    /// ("Medications:", "Social history:") does not.</summary>
    internal static Dictionary<int, IReadOnlyList<AiccWrDateRef>> DatedHeadings(IReadOnlyList<AiccWrNote> notes)
    {
        var result = new Dictionary<int, IReadOnlyList<AiccWrDateRef>>();
        IReadOnlyList<AiccWrDateRef> current = [];
        foreach (var note in notes)
        {
            if (!note.IsHeading)
            {
                result.TryAdd(note.N, current);
                continue;
            }

            var dates = AiccWrQuantities.Dates(note.Text);
            if (dates.Count > 0 || Matches(SectionHeading, note.Text)) current = dates;
        }

        return result;
    }

    /// <summary>OW-012: a medicine's start or stop date must be recorded for THAT medicine (its own note line or the heading above it),
    /// not merely appear somewhere in the notes. Judged clause by clause, so another event's date in the sentence is left alone.</summary>
    private static void CheckMedicationDates(AiccWrSentence s, string anchor, Ctx ctx, List<AiccValidationIssue> issues, List<string> flags)
    {
        foreach (var clause in s.Text.Split(Clauses, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!Matches(MedicationDateCue, clause)) continue;
            var named = ctx.Medicines.Where(m => clause.Contains(m, StringComparison.OrdinalIgnoreCase)).ToList();
            if (named.Count == 0) continue;
            var lines = ctx.Notes.Values
                .Where(n => named.Any(m => n.Text.Contains(m, StringComparison.OrdinalIgnoreCase)))
                .Select(n => n.N)
                .ToList();
            // No note line names the medicine (a brand or class name): nothing to compare with.
            if (lines.Count == 0) continue;
            var recorded = lines.SelectMany(n => ctx.Dates[n].Concat(ctx.HeadingDates[n])).Concat(ctx.Today).ToList();

            void Unrecorded(string raw)
            {
                flags.Add("medication_date_unrecorded");
                issues.Add(Issue(AiccSeverities.High, "unsupported_clinical_fact", anchor, raw, AiccWrConstants.ClassOfficial,
                    $"The date '{raw}' in sentence {s.Id} is not recorded for {string.Join(", ", named)} in the case notes: state only a date, and only the precision, that the medicine's own note line, or the date heading above it, records."));
            }

            foreach (var date in AiccWrQuantities.Dates(clause))
                if (!recorded.Any(x => Supports(date, x, lines, ctx))) Unrecorded(date.Raw);

            foreach (Match m in MonthOnly.Matches(clause))
            {
                var name = m.Groups["m"].Value;
                var year = m.Groups["y"].Value;
                var month = DateTime.ParseExact(name, "MMMM", CultureInfo.InvariantCulture).Month;
                if (recorded.Any(x => x.Month == month && (year.Length == 0 || x.Year is null || x.Year.Value.ToString(CultureInfo.InvariantCulture) == year))) continue;
                var written = new Regex($@"\b(?:{name}|{name[..3]})\b|(?<!\d)0?{month}/(?=\d{{4}})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
                if (lines.Any(n => written.IsMatch(ctx.Notes[n].Text) && ctx.Notes[n].Text.Contains(year, StringComparison.Ordinal))) continue;
                Unrecorded(year.Length == 0 ? name : $"{name} {year}");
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

    // Duplicated request (a heuristic review aid, never a candidate rule)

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

    private static readonly System.Text.RegularExpressions.Regex Enclosure = new(
        @"^\s*(?:I\s+(?:have\s+)?(?:enclosed?|attach(?:ed)?)|(?:please\s+find\s+)?(?:enclosed|attached))\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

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
            // "I have enclosed his examination notes ... and treatment chart" asks for nothing (VET-05, 13 Dec 2026).
            .Where(x => !Enclosure.IsMatch(x.s.Text))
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

    // Urgent referral: ongoing treated conditions and current medicines (owner rule OWN-W-019 / WA-11)

    private static readonly TimeSpan RxTimeout = TimeSpan.FromSeconds(1);

    private static readonly Regex MedicationHeading = new(
        @"\b(?:medications?|medicines?|drugs?|meds|current treatment|regular treatment)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RxTimeout);

    private static readonly Regex DoseForm = new(
        @"\b\d+(?:\.\d+)?\s*(?:puffs?|tablets?|tabs?|capsules?|caps?|drops?|sprays?|patch(?:es)?|sachets?)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RxTimeout);

    private static readonly HashSet<string> DoseUnits = new(StringComparer.Ordinal) { "mg", "mcg", "g", "ml", "iu", "units" };

    private static bool Matches(Regex pattern, string text)
    {
        try
        {
            return pattern.IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static bool HasDose(string text)
        => AiccWrQuantities.Measures(text).Any(m => DoseUnits.Contains(m.Unit)) || Matches(DoseForm, text);

    /// <summary>An urgent reader usually needs the conditions the patient is being treated for and the current medicines with their doses (WA-11). This
    /// lists every current medicine the model answer neither names nor cites, once: High when its case-note line is not labelled background or
    /// irrelevant (a person reviews it: never insert irrelevant history blindly), Low and informational when the label already records why it was left out.
    /// Which medicines are current: the fact skeleton's medication list (status current, changed or not stated). A version with no skeleton medication
    /// list (an import) falls back to a heuristic on the notes: fact lines under a medications heading, or fact lines that carry a dose.</summary>
    private static void CheckUrgentOngoingTreatment(AiccWrContent content, AiccWrLetter letter, Dictionary<int, List<string>> usedBy, List<AiccValidationIssue> issues)
    {
        if (WritingLetterTypeTaxonomy.NormalizeCatalogueLetterType(content.LetterType) != WritingLetterTypeTaxonomy.UrgentReferral) return;

        var candidates = new List<(string Label, IReadOnlyList<AiccWrNote> Lines)>();
        var heuristic = content.Skeleton is null || content.Skeleton.Medications.Count == 0;
        if (!heuristic)
        {
            var facts = content.Notes.Where(n => !n.IsHeading).ToList();
            var letterText = string.Join(' ', letter.Sentences.Select(s => s.Text));
            foreach (var med in content.Skeleton!.Medications)
            {
                if (string.IsNullOrWhiteSpace(med.Name) || !(med.Status is null or "" or "current" or "changed")) continue;
                var firstWord = med.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
                if (letterText.Contains(firstWord, StringComparison.OrdinalIgnoreCase)) continue;
                var carrying = facts.Where(n => n.Text.Contains(firstWord, StringComparison.OrdinalIgnoreCase)).ToList();
                // A medicine no case-note line carries is already reported by the coverage check; one whose line a sentence cites is covered.
                if (carrying.Count == 0 || carrying.Any(n => usedBy.ContainsKey(n.N))) continue;
                var dose = string.Join(' ', new[] { med.Dose, med.Unit, med.Frequency }.Where(x => !string.IsNullOrWhiteSpace(x)));
                candidates.Add((dose.Length == 0 ? med.Name : med.Name + " " + dose, carrying));
            }
        }
        else
        {
            var underMedications = false;
            foreach (var note in content.Notes)
            {
                if (note.IsHeading)
                {
                    underMedications = Matches(MedicationHeading, note.Text);
                    continue;
                }

                if ((underMedications || HasDose(note.Text)) && !usedBy.ContainsKey(note.N)) candidates.Add((Clip(note.Text, 80), new[] { note }));
            }
        }

        if (candidates.Count == 0) return;

        static bool LeftOutByLabel(AiccWrNote n) => n.Relevance is AiccWrConstants.RelevanceBackground or AiccWrConstants.RelevanceIrrelevant;
        static string Describe((string Label, IReadOnlyList<AiccWrNote> Lines) c, bool withLabel)
            => c.Label + " (line " + string.Join(", ", c.Lines.Select(n => withLabel ? n.N + " labelled " + n.Relevance : n.N.ToString(CultureInfo.InvariantCulture))) + ")";

        var review = candidates.Where(c => !c.Lines.All(LeftOutByLabel)).ToList();
        var recorded = candidates.Where(c => c.Lines.All(LeftOutByLabel)).ToList();
        if (review.Count > 0)
            issues.Add(Issue(AiccSeverities.High, "rule_violation", "modelAnswer", "", AiccWrConstants.ClassHouseStyle,
                "Urgent referral: the model answer does not mention " + string.Join("; ", review.Select(c => Describe(c, false)))
                + ". Review whether the urgent reader needs these ongoing treated conditions and current medicines with doses (rule OWN-W-019 / WA-11). Do not insert irrelevant history blindly."
                + (heuristic ? " These lines were found by a medications heading or a dose in the notes (this version has no fact skeleton medication list), so a person confirms each one." : "")));
        if (recorded.Count > 0)
            issues.Add(Issue(AiccSeverities.Low, "house_style", "modelAnswer", "", AiccWrConstants.ClassHouseStyle,
                "Urgent referral, information only: the model answer leaves out " + string.Join("; ", recorded.Select(c => Describe(c, true)))
                + ". The relevance label of each line is the recorded reason for leaving it out (rule OWN-W-019 / WA-11)."));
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

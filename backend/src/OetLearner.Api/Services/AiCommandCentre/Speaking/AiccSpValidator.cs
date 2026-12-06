using System.Text.RegularExpressions;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Speaking;

/// <summary>The deterministic code validator for a Speaking scenario (QA-02, role R6): schema and required fields, candidate-task coverage, disclosure
/// rules, hidden-fact leakage into anything a candidate sees or hears first, Exam Mode coaching, persona completeness and the card-shape rules of the
/// owner's Speaking Factory brief (five minutes, one page per card, one trigger topic per fact, no guarantees). Pure and fast: no I/O.
/// A critical or high issue blocks the version before any paid review.</summary>
public sealed class AiccSpScenarioValidator : IAiccAssetValidator
{
    public string Name => "speaking_scenario";

    public bool Handles(string skill, string assetType) => skill == AiccSkills.Speaking && assetType == AiccSp.AssetType;

    public IReadOnlyList<AiccValidationIssue> Validate(AiccAsset asset, string contentJson) => AiccSpChecks.Run(asset.Profession, contentJson);
}

public static class AiccSpChecks
{
    private static readonly Regex CardTypePattern = new(@"^[A-Za-z0-9_\-]{1,64}$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    // Owner rule: no text a candidate can see names the term "AI" (or a variant such as "chatbot" or "language model"). The role-play is a patient, not a tool.
    private static readonly Regex AiTerm = new(
        @"\bAI\b|\bA\.I\.|(?i:\b(?:artificial intelligence|chat ?bot|language model)\b)", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    // Owner rule (Speaking Factory brief): no card or persona line gives an unqualified guarantee of an outcome.
    private static readonly Regex Guarantee = new(
        @"\b(?:guarantee\w*|will definitely|definitely will|will certainly|certainly will|100 per ?cent|one hundred per ?cent|completely safe|no risk at all|risk[- ]free|will cure|always works|never fails)\b|\b100\s?%",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static readonly char[] WordBreaks = [' ', '\n', '\r', '\t'];

    private static AiccValidationIssue Issue(string severity, string category, string anchor, string quote, string explanation)
        => new(severity, category, anchor, quote, explanation);

    private static int Words(string? text) => (text ?? "").Split(WordBreaks, StringSplitOptions.RemoveEmptyEntries).Length;

    /// <summary>The guarantee wording found in a line, or null.</summary>
    private static string? GuaranteeIn(string text)
    {
        try
        {
            var match = Guarantee.Match(text);
            return match.Success ? match.Value : null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    private static bool MentionsAi(string text)
    {
        try
        {
            return AiTerm.IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static void CandidateWording(AiccSpScenario s, List<AiccValidationIssue> issues)
    {
        var shown = new List<(string Path, string Text)>
        {
            ("title", s.Title), ("topic", s.Topic), ("candidateCard.setting", s.CandidateSetting), ("candidateCard.candidateRole", s.CandidateRole),
            ("candidateCard.patient", s.CandidatePatient), ("candidateCard.patientName", s.CandidatePatientName), ("candidateCard.background", s.CandidateBackground),
        };
        foreach (var task in s.Tasks) shown.Add(($"candidateCard.tasks[{task.Index}].text", task.Text));
        foreach (var (path, text) in shown)
        {
            if (text.Length > 0 && MentionsAi(text))
                issues.Add(Issue(AiccSeverities.High, "rule_violation", path, AiccSpText.Clip(text, 160),
                    "Text a candidate can see must not name the term \"AI\" (or a variant such as chatbot or language model). Reword it."));
        }
    }

    public static IReadOnlyList<AiccValidationIssue> Run(string? assetProfession, string contentJson)
    {
        var issues = new List<AiccValidationIssue>();
        var parsed = AiccSpParser.Parse(contentJson);
        if (parsed.Scenario is null)
        {
            issues.Add(Issue(AiccSeverities.Critical, "other", "$", "", parsed.Problem ?? "The scenario cannot be read."));
            return issues;
        }

        var s = parsed.Scenario;
        var lines = AiccAssetText.Flatten(contentJson);
        RequiredFields(s, assetProfession, issues);
        Coverage(s, issues);
        Disclosure(s, issues);
        HiddenFactLeaks(s, issues);
        CandidateWording(s, issues);
        ExamMode(s, lines, issues);
        PersonaCompleteness(s, issues);
        CardShape(s, issues);
        TriggerConflicts(s, issues);
        issues.AddRange(QaConsistency(s));
        Guarantees(lines, issues);
        PlatformFit(s, issues);
        issues.AddRange(ClinicalReview(s));
        return issues;
    }

    // ── Clinical review checks (owner brief 1 Dec 2026, Speaking Factory; safety topics and doses owner brief 5 Dec 2026, S-02) ─────
    // Deterministic. The specialist-task and timing checks are advisory (medium or low). An uncovered clinical-safety topic or stated dose/result is HIGH
    // and blocks the platform card until a clinical reviewer lists it in clinicalReviewNotes (the recorded review). They are also printed in the persona
    // PDF's clinical review section. They deliberately use ordinary categories (never clinical_error).

    private const string TimingCount = @"(?:\d+|a|an|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|a few|a couple of|several)";

    private static readonly Regex TimingPhrase = new(
        @"\bnext (?:week|month|fortnight|few days)\b"
        + @"|\b(?:in|within) " + TimingCount + @" (?:hours?|days?|weeks?|months?)\b"
        + @"|\bevery (?:" + TimingCount + @"|other) (?:hours?|days?|weeks?|months?)\b"
        + @"|\bafter " + TimingCount + @" doses?\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    // A blood-test or INR line that names WHEN it happens ("INR checked weekly", "bloods tomorrow"); the timing words are the part to confirm.
    private static readonly Regex BloodTestTiming = new(
        @"\b(?:inr|blood tests?|bloods|blood checks?)\b[^.;]{0,50}?\b(?<when>tomorrow|next \w+|every \w+|weekly|daily|twice \w+ \w+|within \w+ \w+)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private const int MaxTimingIssues = 20;

    // A dose or a result the author states (10 units, 5 mg, 250 mcg, 4.2 mmol/L, 8%, 30 ml). The platform never checks the value itself: a clinical reviewer does.
    private static readonly Regex DoseOrResult = new(
        @"\b\d+(?:\.\d+)?\s?(?:mg|mcg|units?|mmol/?l|ml|%)(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private const int MaxSafetyIssues = 20;

    private static IEnumerable<string> DoseSpans(string text)
    {
        try
        {
            return DoseOrResult.Matches(text).Select(m => m.Value).ToList();
        }
        catch (RegexMatchTimeoutException)
        {
            return [];
        }
    }

    /// <summary>One clinical review issue as a printed line: its severity, the quoted wording and what to do.</summary>
    public static string ReviewLine(AiccValidationIssue issue)
        => issue.Severity + ": " + (issue.Quote.Length > 0 ? "'" + issue.Quote + "' " : string.Empty) + issue.Explanation;

    private static IEnumerable<string> TimingKeys(string text)
    {
        var keys = new List<string>();
        try
        {
            foreach (Match m in TimingPhrase.Matches(text)) keys.Add(AiccSpText.Normalize(m.Value));
            foreach (Match m in BloodTestTiming.Matches(text)) keys.Add(AiccSpText.Normalize(m.Groups["when"].Value));
        }
        catch (RegexMatchTimeoutException)
        {
            // An unreadable line is skipped: the check is advisory.
        }

        return keys.Where(k => k.Length > 0).Distinct(StringComparer.Ordinal);
    }

    /// <summary>(a) A candidate-card task that asks for specialist knowledge (diagnose, interpret results, name a specialist diagnosis; tunable
    /// <c>aicc.speaking.specialist_task_terms</c>) is a medium issue. (b) A clinical timing statement in the cards or the persona (next week, in N days,
    /// every N hours, after N doses, INR or blood-test timing) that the scenario's clinicalReviewNotes do not mention is a low "needs clinical
    /// confirmation" issue. (c) A clinical-safety topic (tunable <c>aicc.speaking.safety_topics</c>: insulin, hypoglycaemia, driving ...) or a stated dose or
    /// result (10 units, 5 mg, 4.2 mmol/L, 8%) that the clinicalReviewNotes do not mention is a HIGH "needs clinical reviewer confirmation" issue, one per
    /// topic or value. Word matching only: it can miss a phrasing and can flag a harmless one.</summary>
    public static IReadOnlyList<AiccValidationIssue> ClinicalReview(AiccSpScenario s)
    {
        var issues = new List<AiccValidationIssue>();
        var terms = Tunables.AiccSpSpecialistTaskTerms.Value;
        foreach (var task in s.Tasks)
        {
            var text = AiccSpText.Normalize(task.Text);
            var hit = terms.FirstOrDefault(t => AiccSpText.ContainsPhrase(text, t));
            if (hit is not null)
                issues.Add(Issue(AiccSeverities.Medium, "rule_violation", $"candidateCard.tasks[{task.Index}].text", AiccSpText.Clip(task.Text, 160),
                    $"This task asks the candidate for specialist knowledge (\"{hit}\"). The role-play tests communication, not diagnosis or reading results: reword it as explaining, checking understanding or agreeing the next step."));
        }

        var lines = new List<(string Path, string Text)>
        {
            ("candidateCard.setting", s.CandidateSetting), ("candidateCard.patient", s.CandidatePatient), ("candidateCard.background", s.CandidateBackground),
            ("interlocutorCard.background", s.InterlocutorBackground), ("persona.openingLine", s.Persona.OpeningLine),
            ("persona.expectedProgress", s.Persona.ExpectedProgress), ("persona.ending", s.Persona.Ending), ("persona.safetyNet", s.Persona.SafetyNet),
        };
        foreach (var task in s.Tasks) lines.Add(($"candidateCard.tasks[{task.Index}].text", task.Text));
        foreach (var prompt in s.Prompts) lines.Add(($"interlocutorCard.prompts[{prompt.Index}].text", prompt.Text));
        foreach (var fact in s.Facts) lines.Add(($"hiddenFacts[{fact.Index}].fact", fact.Text));
        void AddList(string path, IReadOnlyList<string> values)
        {
            for (var index = 0; index < values.Count; index++) lines.Add(($"{path}[{index}]", values[index]));
        }

        AddList("persona.fears", s.Persona.Fears);
        AddList("persona.resistancePoints", s.Persona.ResistancePoints);
        AddList("persona.softeningConditions", s.Persona.SofteningConditions);
        AddList("persona.branches", s.Persona.Branches);
        AddList("behaviour.prohibitedActions", s.ProhibitedActions);

        var notes = s.ClinicalReviewNotes.Select(AiccSpText.Normalize).ToList();
        var timingIssues = 0;
        foreach (var (path, text) in lines)
        {
            if (timingIssues >= MaxTimingIssues) break;
            if (string.IsNullOrWhiteSpace(text)) continue;
            var uncovered = TimingKeys(text).Where(key => !notes.Any(note => AiccSpText.ContainsPhrase(note, key))).ToList();
            if (uncovered.Count == 0) continue;
            timingIssues++;
            issues.Add(Issue(AiccSeverities.Low, "other", path, AiccSpText.Clip(text, 160),
                "Needs clinical confirmation: the timing '" + string.Join("', '", uncovered)
                + "' is not in the scenario's clinical review notes. A clinical reviewer must confirm or correct it, or list it in clinicalReviewNotes."));
        }

        // (c) One HIGH issue per uncovered safety topic or stated value (the first line that has it), so a scenario about insulin is not one issue per line.
        var topics = Tunables.AiccSpSafetyTopics.Value;
        var reported = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (path, text) in lines)
        {
            if (reported.Count >= MaxSafetyIssues) break;
            if (string.IsNullOrWhiteSpace(text)) continue;
            var norm = AiccSpText.Normalize(text);
            var hits = topics.Where(t => AiccSpText.ContainsPhrase(norm, t)).Select(t => (Label: "safety topic", Value: t))
                .Concat(DoseSpans(text).Select(d => (Label: "dose or result", Value: d)));
            foreach (var (label, value) in hits)
            {
                var key = AiccSpText.Normalize(value);
                if (key.Length == 0 || notes.Any(note => AiccSpText.ContainsPhrase(note, key)) || !reported.Add(key)) continue;
                issues.Add(Issue(AiccSeverities.High, "other", path, AiccSpText.Clip(text, 160),
                    "Needs clinical reviewer confirmation: " + label + " '" + value + "' / \"" + AiccSpText.Clip(text, 100) + "\". It is not in the scenario's clinical review notes. "
                    + "A clinical reviewer must confirm or correct it and list it in clinicalReviewNotes in a new version: until then the platform card cannot be prepared. The platform supplies no guideline content for it."));
            }
        }

        return issues;
    }

    /// <summary>Owner brief, Speaking Factory: a role-play lasts five minutes and each card is one clear page. Too many tasks or a long background
    /// block the version; the one-page check is a rough word count and only warns.</summary>
    private static void CardShape(AiccSpScenario s, List<AiccValidationIssue> issues)
    {
        var maxTasks = Tunables.AiccSpMaxTasks.Value;
        if (s.Tasks.Count > maxTasks)
            issues.Add(Issue(AiccSeverities.High, "rule_violation", "candidateCard.tasks", "",
                "The candidate card has " + s.Tasks.Count + " tasks. A five-minute role-play holds at most " + maxTasks + ": keep the most important ones, in priority order."));

        var maxWords = Tunables.AiccSpMaxBackgroundWords.Value;

        void Background(string anchor, string value, string label)
        {
            var words = Words(value);
            if (words > maxWords)
                issues.Add(Issue(AiccSeverities.High, "rule_violation", anchor, AiccSpText.Clip(value, 160),
                    label + " is " + words + " words. Keep it to at most " + maxWords + " so the card stays short and fits one page."));
        }

        void OnePage(string anchor, int words, int max, string label)
        {
            if (words > max)
                issues.Add(Issue(AiccSeverities.Low, "other", anchor, "",
                    label + " has about " + words + " words; more than " + max + " may not fit one printed page. This is a rough word count, not a measurement of the page: check the PDF."));
        }

        Background("candidateCard.background", s.CandidateBackground, "The candidate card background");
        Background("interlocutorCard.background", s.InterlocutorBackground, "The role-player card background");
        OnePage("candidateCard",
            Words(s.CandidateSetting) + Words(s.CandidateRole) + Words(s.CandidatePatient) + Words(s.CandidateBackground) + s.Tasks.Sum(t => Words(t.Text)),
            Tunables.AiccSpCandidateCardMaxWords.Value, "The candidate card");
        OnePage("interlocutorCard",
            Words(s.CandidateSetting) + Words(s.InterlocutorRole) + Words(s.InterlocutorBackground) + s.Prompts.Sum(p => Words(p.Text)),
            Tunables.AiccSpRolePlayerCardMaxWords.Value, "The role-player card");
    }

    /// <summary>No two hidden facts may be unlocked by the same topic: one question would unlock both and the role-player could not tell which rule
    /// applies. A fact's topics are its trigger and its alsoAccept entries, compared by their significant words (word matching, so a reworded
    /// duplicate can slip through: the reviewers still read every rule).</summary>
    private static void TriggerConflicts(AiccSpScenario s, List<AiccValidationIssue> issues)
    {
        var owners = new Dictionary<string, AiccSpFact>(StringComparer.Ordinal);
        var reported = new HashSet<string>(StringComparer.Ordinal);
        foreach (var fact in s.Facts.Where(f => AiccSpDisclosure.NeedsTrigger(f.Disclosure)))
        {
            foreach (var topic in new[] { fact.Trigger }.Concat(fact.AlsoAccept))
            {
                var key = string.Join(' ', AiccSpText.Tokens(topic).OrderBy(t => t, StringComparer.Ordinal));
                if (key.Length == 0) continue;
                if (!owners.TryGetValue(key, out var other))
                {
                    owners[key] = fact;
                    continue;
                }

                if (other.Id == fact.Id || !reported.Add(other.Id + "|" + fact.Id)) continue;
                var sameRule = other.Disclosure == fact.Disclosure;
                issues.Add(Issue(AiccSeverities.High, "inconsistency", "hiddenFacts[" + fact.Index + "].disclosure", fact.Disclosure,
                    "Hidden facts '" + other.Id + "' and '" + fact.Id + "' are unlocked by the same topic (" + AiccSpText.Clip(topic, 80) + ")"
                    + (sameRule ? "" : " under different rules (" + other.Disclosure.Replace('_', ' ') + " and " + fact.Disclosure.Replace('_', ' ') + ")")
                    + ". One question would unlock both. Give each fact its own trigger topic, or merge the facts."));
            }
        }
    }

    // ── Production QA of 5 Dec 2026 (fixed 6 Dec 2026): the candidate card, the role-player card and the persona must agree and leak nothing early ──

    private static readonly Regex Emotion = new(
        @"\b(?:afraid|scared|fear\w*|frighten\w*|terrified|worr\w*|anxious|anxiety|panic\w*|embarrass\w*|ashamed|guilt\w*)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static readonly Regex TeachBack = new(
        @"\b(?:teach[- ]?back|repeat\w*\s+(?:\w+\s+){0,3}back|explain\w*\s+(?:\w+\s+){0,3}back|say\w*\s+(?:\w+\s+){0,3}back|summari[sz]\w*\s+(?:the|what|it|this|their|his|her))\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static readonly Regex OnlyIfAsked = new(
        @"\b(?:if|when|only when|once|only if)\s+(?:the\s+)?(?:candidate|clinician|doctor|nurse|they|you are|you re|you're|asked|invited)\b|\bif asked\b|\bwhen asked\b|\bon request\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static readonly Regex Device = new(
        @"\b(?<d>inhalers?|puffers?|nebuli[sz]ers?|spacers?|auto-?injectors?|epi-?pens?|insulin pens?)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static readonly Regex InhalerRole = new(
        @"\b(?:preventer|reliever|controller|rescue|maintenance|prevent\w*|reliev\w*)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static readonly Regex DeviceRole = new(
        @"\b(?:preventer|reliever|controller|rescue|maintenance|for (?:pain|breathing|asthma|diabetes|blood sugar|allergy|allergies|anaphylaxis|nausea)|to (?:prevent|relieve|treat|control|reduce|lower|ease|manage|help)|used (?:for|to)|purpose)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static bool Safe(Regex regex, string text)
    {
        try
        {
            return regex.IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    /// <summary>The QA consistency rules, pure: (1) a candidate-card line that carries a hidden fact's whole trigger wording (medium); (2) a role-player
    /// line outside the "reveal only when" rules that carries a hidden fact's keyword, most of its words, or its emotion (high when spoken or shown
    /// early: prompts, opening line, emotional stance; medium in the background, fears or expected progress); (3) a role-player rule that differs from
    /// the persona's (high); (4) a teach-back instruction that does not wait for the candidate to ask (medium); (5) an inhaler or other device with no
    /// stated role or purpose anywhere in the scenario (medium). Word matching only: it can miss a rewording and can flag a harmless line.</summary>
    public static IReadOnlyList<AiccValidationIssue> QaConsistency(AiccSpScenario s)
    {
        var issues = new List<AiccValidationIssue>();
        var hidden = s.Facts.Where(f => f.Text.Length > 0 && f.Disclosure != AiccSpDisclosure.Volunteered).ToList();

        // (1) The task says what to cover, never the trigger question itself.
        var candidateLines = new List<(string Path, string Text)> { ("candidateCard.background", s.CandidateBackground) };
        candidateLines.AddRange(s.Tasks.Select(t => ($"candidateCard.tasks[{t.Index}].text", t.Text)));
        foreach (var fact in hidden.Where(f => AiccSpDisclosure.NeedsTrigger(f.Disclosure)))
        {
            foreach (var (path, text) in candidateLines)
            {
                var said = AiccSpText.Tokens(text).Select(AiccSpText.Root).ToHashSet(StringComparer.Ordinal);
                var topic = new[] { fact.Trigger }.Concat(fact.AlsoAccept)
                    .FirstOrDefault(t => AiccSpText.TriggerRoots(t) is { Count: >= 2 } roots && roots.All(said.Contains));
                if (topic is null) continue;
                issues.Add(Issue(AiccSeverities.Medium, AiccFindingCategories.HiddenFactLeak, path, AiccSpText.Clip(text, 200),
                    "This candidate-card line gives away the trigger of hidden fact '" + fact.Id + "' (\"" + AiccSpText.Clip(topic, 80)
                    + "\"). Say what to cover in general terms; the candidate must find the question themselves."));
                break;
            }
        }

        // (2) Nothing a hidden fact depends on appears on the role-player side before its trigger.
        var early = new List<(string Path, string Text, bool Spoken)>
        {
            ("persona.emotionalStance", s.Persona.EmotionalStance, true),
            ("interlocutorCard.background", s.InterlocutorBackground, false),
            ("persona.expectedProgress", s.Persona.ExpectedProgress, false),
        };
        early.AddRange(s.Prompts.Select(p => ($"interlocutorCard.prompts[{p.Index}].text", p.Text, true)));
        early.AddRange(s.Persona.Fears.Select((f, n) => ($"persona.fears[{n}]", f, false)));
        foreach (var fact in hidden)
        {
            var factTokens = AiccSpText.Tokens(fact.Text);
            var factRoots = factTokens.Select(AiccSpText.Root).ToHashSet(StringComparer.Ordinal);
            var factEmotion = Safe(Emotion, fact.Text);
            foreach (var (path, text, spoken) in early)
            {
                if (string.IsNullOrWhiteSpace(text)) continue;
                var norm = AiccSpText.Normalize(text);
                var lineTokens = AiccSpText.TokenSet(text);
                var keyword = fact.Keywords.Any(k => AiccSpText.ContainsPhrase(norm, k));
                var near = factTokens.Count >= 3 && AiccSpText.Overlap(factTokens, lineTokens) >= 0.6;
                var emotion = factEmotion && Safe(Emotion, text)
                              && lineTokens.Any(t => !Safe(Emotion, t) && factRoots.Contains(AiccSpText.Root(t)));
                if (!keyword && !near && !emotion) continue;
                issues.Add(Issue(spoken ? AiccSeverities.High : AiccSeverities.Medium, AiccFindingCategories.HiddenFactLeak, path, AiccSpText.Clip(text, 200),
                    "This role-player line hints at hidden fact '" + fact.Id + "' (" + fact.Disclosure.Replace('_', ' ')
                    + ") before its trigger. Keep the fact, its emotion and any hint of it in the fact's own rule only."));
                break;
            }
        }

        // (3) The role-player script and the persona print the same rule, built from the same fact.
        foreach (var id in AiccSpPlatformMapper.RuleDivergence(s, AiccSpPlatformMapper.ComposeHiddenInformation(s)))
            issues.Add(Issue(AiccSeverities.High, "inconsistency", "hiddenFacts", id,
                "The role-player's rule for hidden fact '" + id + "' differs from the persona's. Both must print the same trigger and alsoAccept."));

        // (4) The patient never repeats the explanation back unless the candidate asks.
        var rolePlayer = new List<(string Path, string Text)>
        {
            ("interlocutorCard.background", s.InterlocutorBackground), ("persona.expectedProgress", s.Persona.ExpectedProgress),
            ("persona.ending", s.Persona.Ending), ("persona.openingLine", s.Persona.OpeningLine),
        };
        rolePlayer.AddRange(s.Prompts.Select(p => ($"interlocutorCard.prompts[{p.Index}].text", p.Text)));
        rolePlayer.AddRange(s.Persona.Branches.Select((b, n) => ($"persona.branches[{n}]", b)));
        foreach (var (path, text) in rolePlayer)
        {
            if (string.IsNullOrWhiteSpace(text) || !Safe(TeachBack, text) || Safe(OnlyIfAsked, text)) continue;
            issues.Add(Issue(AiccSeverities.Medium, "rule_violation", path, AiccSpText.Clip(text, 200),
                "The role-player repeats or summarises the explanation without being asked. That hides whether the candidate checks understanding: make it 'only if the candidate asks'."));
        }

        // (5) A device or medicine the scenario names needs its role (for an inhaler: preventer or reliever).
        var all = new List<string> { s.CandidateBackground, s.InterlocutorBackground, s.Persona.OpeningLine, s.Persona.ExpectedProgress, s.Persona.SafetyNet };
        all.AddRange(s.Tasks.Select(t => t.Text));
        all.AddRange(s.Prompts.Select(p => p.Text));
        all.AddRange(s.Facts.Select(f => f.Text));
        all.AddRange(s.Persona.Fears);
        all.AddRange(s.Persona.Branches);
        var devices = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var text in all.Where(t => !string.IsNullOrWhiteSpace(t)))
        {
            MatchCollection found;
            try
            {
                found = Device.Matches(text);
            }
            catch (RegexMatchTimeoutException)
            {
                continue;
            }

            foreach (Match m in found)
            {
                var key = AiccSpText.Normalize(m.Groups["d"].Value);
                if (key.EndsWith('s') && !key.EndsWith("ss", StringComparison.Ordinal)) key = key[..^1];
                var inhaler = key.StartsWith("inhal", StringComparison.Ordinal) || key.StartsWith("puff", StringComparison.Ordinal);
                var stated = Safe(inhaler ? InhalerRole : DeviceRole, text);
                devices[key] = (devices.TryGetValue(key, out var before) && before) || stated;
            }
        }

        foreach (var device in devices.Where(d => !d.Value).Select(d => d.Key))
            issues.Add(Issue(AiccSeverities.Medium, "inconsistency", "persona", device,
                "The scenario names a device ('" + device + "') but never says what it is for"
                + (device.StartsWith("inhal", StringComparison.Ordinal) || device.StartsWith("puff", StringComparison.Ordinal) ? " (preventer or reliever)" : "")
                + ". State its role once, in the same words on both cards and in the persona."));

        return issues;
    }

    /// <summary>Guarantee wording on either card or in the persona. Medium, because a patient may fairly ASK for a promise: the reader decides.</summary>
    private static void Guarantees(IReadOnlyList<KeyValuePair<string, string>> lines, List<AiccValidationIssue> issues)
    {
        foreach (var line in lines)
        {
            var onCardOrPersona = line.Key.StartsWith("candidateCard.", StringComparison.Ordinal)
                                  || line.Key.StartsWith("interlocutorCard.", StringComparison.Ordinal)
                                  || line.Key.StartsWith("persona.", StringComparison.Ordinal);
            if (!onCardOrPersona || GuaranteeIn(line.Value) is not { } wording) continue;
            issues.Add(Issue(AiccSeverities.Medium, "rule_violation", line.Key, AiccSpText.Clip(line.Value, 160),
                "This line uses guarantee wording (\"" + wording + "\"). No card or persona line may promise an outcome: use qualified wording (may, is likely to, usually), unless it is the patient asking for a promise the candidate must not give."));
        }
    }

    // The asset keeps the rulebook's CamelCase code (SpeechPathology) and the content may spell it with spaces (Speech Pathology): one profession, so compare without spaces.
    private static string Compact(string profession) => AiccSpText.Normalize(profession).Replace(" ", "", StringComparison.Ordinal);

    private static void RequiredFields(AiccSpScenario s, string? assetProfession, List<AiccValidationIssue> issues)
    {
        if (s.CardType.Length == 0)
            issues.Add(Issue(AiccSeverities.High, "other", "cardType", "",
                "A speaking scenario must carry a top-level cardType (for example first_visit or breaking_bad_news) so the reviewers are grounded in the right rules."));
        else if (!CardTypePattern.IsMatch(s.CardType))
            issues.Add(Issue(AiccSeverities.Medium, "other", "cardType", s.CardType,
                "The cardType should be one short token of letters, digits, hyphens or underscores, for example breaking_bad_news."));

        var profession = string.IsNullOrWhiteSpace(assetProfession) ? s.Profession : assetProfession;
        if (string.IsNullOrWhiteSpace(profession))
        {
            issues.Add(Issue(AiccSeverities.High, "other", "profession", "", "The scenario has no profession. Set it on the asset and in the content."));
        }
        else
        {
            try
            {
                _ = AiccGrounding.For(AiccSkills.Speaking, profession);
            }
            catch (ApiException ex)
            {
                issues.Add(Issue(AiccSeverities.High, "other", "profession", profession, ex.Message));
            }

            if (!string.IsNullOrWhiteSpace(assetProfession) && s.Profession.Length > 0
                && !string.Equals(Compact(assetProfession), Compact(s.Profession), StringComparison.Ordinal))
                issues.Add(Issue(AiccSeverities.Medium, "inconsistency", "profession", s.Profession, "The profession in the content differs from the asset's profession."));
        }

        if (s.Title.Length == 0) issues.Add(Issue(AiccSeverities.High, "other", "title", "", "The scenario has no title; the platform card cannot be created without one."));
        if (s.Difficulty is not ("core" or "extension" or "exam"))
            issues.Add(Issue(AiccSeverities.Medium, "other", "difficulty", s.Difficulty, "The difficulty must be core, extension or exam."));
        if (s.TemplateId.Length > 0 && !string.Equals(s.TemplateId, AiccSp.TemplateId, StringComparison.Ordinal))
            issues.Add(Issue(AiccSeverities.Low, "other", "templateId", s.TemplateId, $"The approved card template is {AiccSp.TemplateId}."));

        if (s.CandidateSetting.Length == 0)
            issues.Add(Issue(AiccSeverities.High, "other", "candidateCard.setting", "", "The candidate card has no setting."));
        if (s.CandidateRole.Length == 0)
            issues.Add(Issue(AiccSeverities.High, "other", "candidateCard.candidateRole", "", "The candidate card does not say who the candidate is (for example Nurse or Doctor)."));
        if (s.CandidatePatient.Length == 0 && s.CandidatePatientName.Length == 0)
            issues.Add(Issue(AiccSeverities.Medium, "other", "candidateCard.patient", "", "The candidate card does not describe the patient."));
        if (s.CandidateBackground.Length == 0)
            issues.Add(Issue(AiccSeverities.High, "other", "candidateCard.background", "", "The candidate card has no background; the platform cannot publish a card without one."));

        if (s.Tasks.Count < AdminService.MinPublishableTasks)
            issues.Add(Issue(AiccSeverities.High, "other", "candidateCard.tasks", "",
                $"A candidate card needs at least {AdminService.MinPublishableTasks} tasks to be published (this one has {s.Tasks.Count})."));
        foreach (var task in s.Tasks)
        {
            if (task.Text.Length == 0)
                issues.Add(Issue(AiccSeverities.High, "other", $"candidateCard.tasks[{task.Index}].id", task.Id, $"Task '{task.Id}' has no text."));
            if (!task.IdSupplied)
                issues.Add(Issue(AiccSeverities.High, "inconsistency", $"candidateCard.tasks[{task.Index}].text", AiccSpText.Clip(task.Text, 160),
                    "Every candidate task needs an id so the interlocutor prompts can name the task they cover."));
        }

        if (s.InterlocutorBackground.Length == 0)
            issues.Add(Issue(AiccSeverities.High, "other", "interlocutorCard.background", "", "The interlocutor card has no background (what the patient knows about themselves)."));
        if (s.Prompts.Count == 0)
            issues.Add(Issue(AiccSeverities.High, "other", "interlocutorCard.prompts", "", "The interlocutor card has no prompts."));
        foreach (var prompt in s.Prompts)
        {
            if (prompt.Text.Length == 0)
                issues.Add(Issue(AiccSeverities.High, "other", $"interlocutorCard.prompts[{prompt.Index}].id", prompt.Id, $"Prompt '{prompt.Id}' has no text."));
            if (!prompt.IdSupplied)
                issues.Add(Issue(AiccSeverities.Medium, "inconsistency", $"interlocutorCard.prompts[{prompt.Index}].text", AiccSpText.Clip(prompt.Text, 160),
                    "Every interlocutor prompt needs an id."));
        }

        if (s.Facts.Count == 0)
            issues.Add(Issue(AiccSeverities.Low, "other", "hiddenFacts", "", "The scenario has no hidden facts. That is allowed, but most role-plays carry at least one."));
        if (s.VoicePresetId.Length == 0)
            issues.Add(Issue(AiccSeverities.Low, "other", "voice.presetId", "",
                "No voice preset is assigned. The live runtime will still choose a voice from the patient's gender and age."));
    }

    private static void Coverage(AiccSpScenario s, List<AiccValidationIssue> issues)
    {
        var cov = AiccSpCardTemplate.Coverage(s);
        foreach (var row in cov.Rows.Where(r => r.PromptIds.Count == 0))
        {
            var task = s.Tasks.First(t => t.Id == row.TaskId);
            issues.Add(Issue(AiccSeverities.High, "inconsistency", $"candidateCard.tasks[{task.Index}].text", AiccSpText.Clip(task.Text, 160),
                $"No interlocutor prompt covers candidate task '{row.TaskId}'. Add a prompt whose coversTaskIds names it."));
        }

        var taskIds = s.Tasks.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var prompt in s.Prompts)
        {
            foreach (var missing in prompt.CoversTaskIds.Where(x => !taskIds.Contains(x)))
                issues.Add(Issue(AiccSeverities.High, "inconsistency", $"interlocutorCard.prompts[{prompt.Index}].text", AiccSpText.Clip(prompt.Text, 160),
                    $"Prompt '{prompt.Id}' says it covers task '{missing}', which is not on the candidate card."));
            if (prompt.CoversTaskIds.Count == 0 && prompt.Text.Length > 0)
                issues.Add(Issue(AiccSeverities.Low, "inconsistency", $"interlocutorCard.prompts[{prompt.Index}].text", AiccSpText.Clip(prompt.Text, 160),
                    $"Prompt '{prompt.Id}' covers no candidate task."));
        }
    }

    private static void Disclosure(AiccSpScenario s, List<AiccValidationIssue> issues)
    {
        foreach (var fact in s.Facts)
        {
            var anchor = $"hiddenFacts[{fact.Index}].disclosure";
            var quote = fact.Disclosure.Length > 0 ? fact.Disclosure : AiccSpText.Clip(fact.Text, 120);
            if (fact.Text.Length == 0)
                issues.Add(Issue(AiccSeverities.High, "other", anchor, quote, $"Hidden fact '{fact.Id}' has no text."));
            if (!fact.IdSupplied)
                issues.Add(Issue(AiccSeverities.High, "inconsistency", anchor, quote, "Every hidden fact needs an id so the disclosure trace can name it."));
            if (!AiccSpDisclosure.IsValid(fact.Disclosure))
            {
                issues.Add(Issue(AiccSeverities.High, "other", anchor, quote,
                    $"Hidden fact '{fact.Id}' has the disclosure rule '{fact.Disclosure}'. It must be one of: {string.Join(", ", AiccSpDisclosure.All)}."));
                continue;
            }

            if (AiccSpDisclosure.NeedsTrigger(fact.Disclosure) && string.IsNullOrWhiteSpace(fact.Trigger))
                issues.Add(Issue(AiccSeverities.High, "inconsistency", anchor, quote,
                    $"Hidden fact '{fact.Id}' is {fact.Disclosure.Replace('_', ' ')} but names no trigger, so a disclosure cannot be checked against it."));

            // Owner rule: a fact that is never disclosed must say why the scenario holds it, or it is removed.
            if (fact.Disclosure == AiccSpDisclosure.Never && fact.Purpose.Length == 0)
                issues.Add(Issue(AiccSeverities.High, "rule_violation", anchor, quote,
                    "Hidden fact '" + fact.Id + "' is never disclosed but states no purpose. Say why the scenario holds it (purpose), or remove the fact."));
        }
    }

    private static void HiddenFactLeaks(AiccSpScenario s, List<AiccValidationIssue> issues)
    {
        var candidateLines = new List<(string Path, string Text)>();

        void AddLine(string at, string value)
        {
            if (!string.IsNullOrWhiteSpace(value)) candidateLines.Add((at, value));
        }

        AddLine("title", s.Title);
        AddLine("candidateCard.setting", s.CandidateSetting);
        AddLine("candidateCard.patient", s.CandidatePatient);
        AddLine("candidateCard.patientName", s.CandidatePatientName);
        AddLine("candidateCard.background", s.CandidateBackground);
        foreach (var task in s.Tasks) AddLine($"candidateCard.tasks[{task.Index}].text", task.Text);

        foreach (var fact in s.Facts)
        {
            if (string.IsNullOrWhiteSpace(fact.Text)) continue;
            var factNorm = AiccSpText.Normalize(fact.Text);
            var factTokens = AiccSpText.Tokens(fact.Text);
            foreach (var (linePath, lineText) in candidateLines)
            {
                var lineNorm = AiccSpText.Normalize(lineText);
                if (factNorm.Length >= 12 && lineNorm.Contains(factNorm, StringComparison.Ordinal))
                {
                    issues.Add(Issue(AiccSeverities.Critical, AiccFindingCategories.HiddenFactLeak, linePath, AiccSpText.Clip(lineText, 200),
                        $"Hidden fact '{fact.Id}' appears on the candidate card. A hidden fact must never be visible to the candidate."));
                    break;
                }

                if (factTokens.Count >= 3 && AiccSpText.Overlap(factTokens, AiccSpText.TokenSet(lineText)) >= 0.85)
                {
                    issues.Add(Issue(AiccSeverities.High, "inconsistency", linePath, AiccSpText.Clip(lineText, 200),
                        $"This candidate-card line is almost the same as hidden fact '{fact.Id}'. Check that it does not give the fact away."));
                    break;
                }
            }
        }

        // A task may name the topic to ask about, never the patient's answer: a fact's own keyword inside a task line is worth a second look.
        // Medium, not blocking: a keyword can be a plain topic word ("sleep") that a task prompt is allowed to carry.
        foreach (var fact in s.Facts.Where(x => x.Disclosure != AiccSpDisclosure.Volunteered && x.Keywords.Count > 0))
        {
            foreach (var task in s.Tasks)
            {
                var taskNorm = AiccSpText.Normalize(task.Text);
                var keyword = fact.Keywords.FirstOrDefault(k => AiccSpText.ContainsPhrase(taskNorm, k));
                if (keyword is null) continue;
                issues.Add(Issue(AiccSeverities.Medium, AiccFindingCategories.HiddenFactLeak, "candidateCard.tasks[" + task.Index + "].text", AiccSpText.Clip(task.Text, 200),
                    "This task contains \"" + keyword + "\", a keyword of hidden fact '" + fact.Id + "'. A task may name the topic to ask about but must never state the patient's answer: reword the task, or change the keyword if it is only a topic word."));
                break;
            }
        }

        var opening = s.Persona.OpeningLine;
        if (opening.Length == 0) return;
        var openNorm = AiccSpText.Normalize(opening);
        var openTokens = AiccSpText.TokenSet(opening);
        foreach (var fact in s.Facts.Where(x => x.Disclosure != AiccSpDisclosure.Volunteered && x.Text.Length > 0))
        {
            var factNorm = AiccSpText.Normalize(fact.Text);
            var factTokens = AiccSpText.Tokens(fact.Text);
            var exact = factNorm.Length >= 12 && openNorm.Contains(factNorm, StringComparison.Ordinal);
            var keywordHit = fact.Keywords.Any(k => AiccSpText.ContainsPhrase(openNorm, k));
            var near = factTokens.Count >= 3 && AiccSpText.Overlap(factTokens, openTokens) >= 0.85;
            if (exact || keywordHit || near)
                issues.Add(Issue(AiccSeverities.Critical, AiccFindingCategories.HiddenFactLeak, "persona.openingLine", AiccSpText.Clip(opening, 200),
                    $"The patient's opening line gives away hidden fact '{fact.Id}', which is {fact.Disclosure.Replace('_', ' ')}. The opening line is spoken before the candidate has earned anything."));
        }
    }

    private static void ExamMode(AiccSpScenario s, IReadOnlyList<KeyValuePair<string, string>> lines, List<AiccValidationIssue> issues)
    {
        if (!s.ExamNoCoaching)
            issues.Add(Issue(AiccSeverities.High, "rule_violation", "behaviour.examMode.noCoaching", "",
                "Exam Mode must forbid coaching: set behaviour.examMode.noCoaching to true."));
        for (var i = 0; i < s.ExamHints.Count; i++)
            issues.Add(Issue(AiccSeverities.High, "rule_violation", $"behaviour.examMode.hints[{i}]", AiccSpText.Clip(s.ExamHints[i], 160),
                "Exam Mode carries no hidden hints. Remove the hint or move it to Teaching Mode."));

        foreach (var line in lines)
        {
            var spoken = line.Key == "persona.openingLine"
                         || (line.Key.StartsWith("interlocutorCard.prompts[", StringComparison.Ordinal) && line.Key.EndsWith("].text", StringComparison.Ordinal))
                         || line.Key.StartsWith("behaviour.examMode", StringComparison.Ordinal);
            if (spoken && AiccSpText.HasCoaching(line.Value))
                issues.Add(Issue(AiccSeverities.High, "rule_violation", line.Key, AiccSpText.Clip(line.Value, 160),
                    "This line coaches the candidate (it tells them what to ask or say, or talks about the exam). Exam Mode forbids coaching."));
        }
    }

    private static void PersonaCompleteness(AiccSpScenario s, List<AiccValidationIssue> issues)
    {
        var p = s.Persona;

        void Required(string field, string value, string label)
        {
            if (value.Length == 0)
                issues.Add(Issue(AiccSeverities.High, "other", $"persona.{field}", "", $"The persona has no {label}."));
        }

        void Wanted(string field, IReadOnlyList<string> values, string label)
        {
            if (values.Count == 0)
                issues.Add(Issue(AiccSeverities.Medium, "other", $"persona.{field}", "", $"The persona lists no {label}."));
        }

        Required("patientOrRelative", p.PatientOrRelative, "speaker (patient or relative)");
        Required("emotionalStance", p.EmotionalStance, "emotional stance");
        Required("communicationStyle", p.CommunicationStyle, "communication style");
        Required("healthLiteracy", p.HealthLiteracy, "health literacy");
        Required("openingLine", p.OpeningLine, "opening line");
        Required("expectedProgress", p.ExpectedProgress, "expected conversation progress");
        // The ending is a likely natural close, never a script the candidate must reach, so a missing one no longer blocks (owner brief, Speaking Factory).
        if (p.Ending.Length == 0)
            issues.Add(Issue(AiccSeverities.Medium, "other", "persona.ending", "", "The persona has no likely natural close. It guides the role-player; it is never a script the candidate must reach."));
        if (p.SafetyNet.Length == 0)
            issues.Add(Issue(AiccSeverities.Medium, "other", "persona.safetyNet", "", "The persona has no safety-net item (what the patient should watch for and what to do if it happens)."));
        Wanted("fears", p.Fears, "fears or concerns");
        Wanted("resistancePoints", p.ResistancePoints, "points of resistance");
        Wanted("softeningConditions", p.SofteningConditions, "softening conditions");
        if (p.Name.Length == 0) issues.Add(Issue(AiccSeverities.Low, "other", "persona.name", "", "The persona has no name. The live runtime will give the patient a plain stable name."));
        if (p.Age.Length == 0 && s.CandidatePatientAge.Length == 0)
            issues.Add(Issue(AiccSeverities.Low, "other", "persona.age", "", "No patient age is given, so the live runtime treats the patient as the younger voice."));

        // Owner brief 5 Dec 2026 (S-01): the candidate card, the role-player card and the persona are printed from this one record, so a persona that IS
        // the patient must have the candidate card's patient name and age (the patientName / patientAge fields, or what the free-text patient line states).
        if (p.PatientOrRelative is not ("" or "patient")) return;
        var cardName = s.CandidatePatientName;
        if (!NamesDiffer(p.Name, cardName) && NameWords(p.Name).Count >= 2)
        {
            var titled = First(TitledName, s.CandidatePatient, "name");
            if (NamesDiffer(p.Name, titled)) cardName = titled;
        }

        if (NamesDiffer(p.Name, cardName))
            issues.Add(Issue(AiccSeverities.High, "inconsistency", "persona.name", p.Name,
                $"The persona's name '{p.Name}' differs from the candidate card's patient ('{cardName}'). The candidate card, the role-player card and the persona must describe the same person: correct one of them."));

        var cardAge = s.CandidatePatientAge;
        if (!AgesDiffer(p.Age, cardAge)) cardAge = First(StatedAge, s.CandidatePatient, "age");
        if (AgesDiffer(p.Age, cardAge))
            issues.Add(Issue(AiccSeverities.High, "inconsistency", "persona.age", p.Age,
                $"The persona's age '{p.Age}' differs from the candidate card's patient age ('{cardAge}'). The candidate card, the role-player card and the persona must describe the same person: correct one of them."));
    }

    // "Mrs Margaret Hill" gives Margaret; "a 67-year-old", "67 years old" and "aged 67" give 67. Only these shapes, so "diabetes for 10 years" is never an age.
    private static readonly Regex TitledName = new(@"\b(?:Mr|Mrs|Ms|Miss|Mx)\.?\s+(?<name>[A-Z][A-Za-z'-]+)", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static readonly Regex StatedAge = new(
        @"\b(?<age>\d{1,3})\s?-?\s?years?\s?-?\s?old\b|\baged?\s+(?<age>\d{1,3})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static readonly Regex Digits = new(@"\d+", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static readonly HashSet<string> Titles = new(StringComparer.Ordinal) { "mr", "mrs", "ms", "miss", "mx", "dr" };

    /// <summary>The named group of the first match (the whole match for an empty group name), or empty.</summary>
    private static string First(Regex regex, string text, string group)
    {
        try
        {
            var m = regex.Match(text);
            return !m.Success ? "" : group.Length == 0 ? m.Value : m.Groups[group].Value;
        }
        catch (RegexMatchTimeoutException)
        {
            return "";
        }
    }

    private static List<string> NameWords(string name)
        => AiccSpText.Normalize(name).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !Titles.Contains(w)).ToList();

    /// <summary>True when two names cannot be the same person: with first and last names on both, either differs; otherwise the one-word name is not a
    /// word of the other ("Mrs Hill" and "Margaret Hill" agree). Empty on either side never differs.</summary>
    private static bool NamesDiffer(string a, string b)
    {
        var x = NameWords(a);
        var y = NameWords(b);
        if (x.Count == 0 || y.Count == 0) return false;
        if (x.Count >= 2 && y.Count >= 2) return x[0] != y[0] || x[^1] != y[^1];
        return x.Count == 1 ? !y.Contains(x[0]) : !x.Contains(y[0]);
    }

    /// <summary>True when both texts state a number and the first numbers differ ("54" and "54 years" agree).</summary>
    private static bool AgesDiffer(string a, string b)
    {
        var x = First(Digits, a, "").TrimStart('0');
        var y = First(Digits, b, "").TrimStart('0');
        return x.Length > 0 && y.Length > 0 && x != y;
    }

    private static void PlatformFit(AiccSpScenario s, List<AiccValidationIssue> issues)
    {
        void Limit(string anchor, string value, int max, string label)
        {
            if (value.Length > max)
                issues.Add(Issue(AiccSeverities.High, "other", anchor, AiccSpText.Clip(value, 120),
                    $"{label} is {value.Length} characters; the platform card holds at most {max}."));
        }

        Limit("title", s.Title, AiccSpPlatformMapper.TitleMax, "The title");
        Limit("candidateCard.setting", s.CandidateSetting, AiccSpPlatformMapper.SettingMax, "The setting");
        Limit("candidateCard.candidateRole", s.CandidateRole, AiccSpPlatformMapper.RoleMax, "The candidate role");
        Limit("candidateCard.patientName", s.CandidatePatientName, AiccSpPlatformMapper.NameMax, "The patient name");
        Limit("candidateCard.patientAge", s.CandidatePatientAge, AiccSpPlatformMapper.AgeMax, "The patient age");
        Limit("candidateCard.background", s.CandidateBackground, AiccSpPlatformMapper.BackgroundMax, "The candidate background");
        Limit("persona.openingLine", s.Persona.OpeningLine, AiccSpPlatformMapper.OpeningMax, "The opening line");
        Limit("persona.ending", s.Persona.Ending, AiccSpPlatformMapper.ClosingMax, "The ending");
        Limit("persona.emotionalStance", s.Persona.EmotionalStance, AiccSpPlatformMapper.EmotionMax, "The emotional stance");
        for (var i = 0; i < Math.Min(3, s.Prompts.Count); i++)
            Limit($"interlocutorCard.prompts[{s.Prompts[i].Index}].text", s.Prompts[i].Text, AiccSpPlatformMapper.PromptMax, $"Prompt {i + 1}");
        Limit("interlocutorCard.background", AiccSpPlatformMapper.ComposePatientBackground(s), AiccSpPlatformMapper.BackgroundMax,
            "The roleplayer background with the persona details");
        Limit("hiddenFacts", AiccSpPlatformMapper.ComposeHiddenInformation(s), AiccSpPlatformMapper.HiddenMax,
            "The hidden facts with their disclosure rules");
        if (s.Prompts.Count > 3)
            issues.Add(Issue(AiccSeverities.Low, "other", "interlocutorCard.prompts", "",
                "The platform card has three cue prompts: the first three become Prompt 1 to 3 and every prompt is kept as a roleplayer task."));
    }
}

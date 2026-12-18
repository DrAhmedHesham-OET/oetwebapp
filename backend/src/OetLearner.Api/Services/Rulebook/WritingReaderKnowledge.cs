using System.Text.RegularExpressions;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.Rulebook;

/// <summary>What the reader of a Writing letter already knows about the patient.</summary>
public enum WritingReaderRelationship
{
    /// <summary>Not a doctor who already treats the patient: a specialist meeting the patient for the first time, another
    /// professional, a care setting, the patient, a relative or the public.</summary>
    Other,
    /// <summary>A doctor the source identifies as the patient's own GP, referring doctor or treating specialist.</summary>
    KnownTreatingDoctor,
    /// <summary>A GP or doctor who is new to the patient: "new GP", "has no doctor yet", "introduce ... to Dr X".</summary>
    NewDoctor,
    /// <summary>The recipient is a GP, but neither the task nor the notes say whether they know the patient.</summary>
    Unclear,
}

public sealed record WritingReaderProfile(
    WritingReaderRelationship Relationship,
    string Evidence,
    string RecipientText,
    bool TaskAsksForHistory,
    bool TaskAsksForMedicines,
    bool IsGp = false)
{
    public bool ReaderKnowsPatient => Relationship == WritingReaderRelationship.KnownTreatingDoctor;

    public bool NeedsHumanReview => Relationship == WritingReaderRelationship.Unclear;

    public string Code => Relationship switch
    {
        WritingReaderRelationship.KnownTreatingDoctor => "known_treating_doctor",
        WritingReaderRelationship.NewDoctor => "new_doctor",
        WritingReaderRelationship.Unclear => "unclear",
        _ => "other",
    };
}

/// <summary>A letter sentence that restates background a reader who knows the patient already holds, and the case-note
/// line it comes from.</summary>
public sealed record WritingKnownBackgroundItem(string Sentence, string CaseNoteLine, string Category);

/// <summary>The reader check shown in every Model Answer validation report.</summary>
public sealed record WritingReaderReview(
    string Relationship,
    string Evidence,
    bool NeedsHumanReview,
    bool TaskAsksForHistory,
    bool TaskAsksForMedicines,
    IReadOnlyList<WritingKnownBackgroundItem> KnownBackground);

/// <summary>
/// Recipient-aware content selection (owner P0 brief "Writing Model Answers urgent audit", 3 Nov 2026; owner decisions
/// 4 Nov 2026). Before a Model Answer is written the Writing Task is read first to decide who the reader is to the
/// patient. A doctor who already knows the patient (the patient's own GP, the referring doctor, the patient's own
/// specialist) is not told established history, family or social history, habits, unchanged medicines or routine facts
/// they hold; a new doctor gets concise relevant background; an unclear relationship is flagged for human review.
/// <list type="bullet">
/// <item><see cref="Classify"/> decides the relationship from the task's recipient clause and the case notes. The
/// generator and the semantic validator receive it (<see cref="PromptSection"/>, <see cref="ValidatorChecklistItem"/>).</item>
/// <item><see cref="Review"/> lists the letter sentences that restate a background case-note line for a reader who knows
/// the patient. It is a review aid and NEVER blocks or deducts: whether a fact is new, changed, action-critical or
/// task-required is a relevance judgement (FINAL MASTER Writing Rulebook §8, R14.4: a deterministic detector cannot judge
/// relevance). The semantic validator, the reviewer and the owner's sign-off decide.</item>
/// <item>An explicit task requirement always wins: a task asking for history or current medicines is answered concisely,
/// never by deleting it.</item>
/// </list>
/// </summary>
public static class WritingReaderKnowledge
{
    private const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.CultureInvariant);
    private static readonly Regex Boilerplate = new(@"\b(?:In your answer|The body of your letter|Expand the relevant case notes)\b.*$", Opt | RegexOptions.Singleline);
    private static readonly Regex SentenceBreak = new(@"(?<!\b(?:Dr|Mr|Mrs|Ms|Prof|St|Rd|Ave|No)\.)(?<=[.!?])\s+(?=[A-Z])", RegexOptions.CultureInvariant);
    private static readonly Regex RecipientSentence = new(@"\b(?:write|writing|prepare|introduce|address(?:ed)?)\b", Opt);
    private static readonly Regex RecipientLead = new(@"\b(?:write|writing|letter|address(?:ed)?|referral|introduce\s+[^,]{1,60}?)\b[^.]*?\bto\b:?", Opt);
    private static readonly Regex PurposeClause = new(
        @",?\s+\b(?:outlining|outline|explaining|requesting|asking|informing|summari[sz]ing|discussing|detailing|reporting|recommending|suggesting|providing|advising|including|introducing|seeking|highlighting|describing|giving|regarding|about|concerning|who|which|to\s+(?:request|ask|inform|explain|outline|discuss|update|report|refer|seek))\b",
        Opt);

    private static readonly Regex GpWord = new(@"\bGP\b|\bG\.P\.|\bgeneral\s+practitioner\b|\bfamily\s+(?:doctor|physician|GP)\b|\bmedical\s+practitioner\b|\blocal\s+doctor\b", Opt);
    private static readonly Regex DoctorWord = new(@"\bDr\b|\bdoctor\b|\bphysician\b|\bconsultant\b|\bspecialist\b|\bsurgeon\b|\b\w+ologist\b|\b\w+iatrist\b|\bregistrar\b|\bdentist\b|\b\w+odontist\b", Opt);

    private static readonly Regex NewDoctorInTask = new(@"\bnew\s+(?:GP|G\.P\.|general\s+practitioner|doctor|family\s+doctor)\b", Opt);
    private static readonly Regex IntroduceVerb = new(@"\bintroduce\b", Opt);
    private static readonly Regex NewDoctorInNotes = new(
        @"\b(?:no|not\s+have\s+a|without\s+a|does\s+not\s+have\s+a)\s+(?:current\s+|regular\s+|usual\s+|local\s+)?(?:GP|G\.P\.|general\s+practitioner|family\s+doctor|doctor)\b|\bprevious\s+GP\b|\b(?:change|changing)\s+(?:her|his|their)\s+(?:GP|doctor)\b|\bnewly\s+(?:registered|enrolled)\b|\bnew\s+GP\b|\bwanted\s+to\s+change\b",
        Opt);

    private const string DoctorRole = @"(?:GP|G\.P\.|general\s+practitioner|doctor|medical\s+practitioner|physician|family\s+doctor|family\s+GP|specialist|consultant|surgeon|\w+ologist|\w+iatrist)";
    private static readonly Regex KnownPossessive = new(
        @"(?:\b[A-Za-z]+(?:['’]s|s['’])|\bpatients|\bclients)\s+(?:own\s+|regular\s+|usual\s+|local\s+|family\s+|treating\s+|current\s+)?" + DoctorRole + @"\b",
        Opt);
    private static readonly Regex KnownPronoun = new(@"\b(?:his|her|their)\s+(?:own\s+|regular\s+|usual\s+|family\s+|local\s+|treating\s+)?(?:GP|G\.P\.|general\s+practitioner|doctor|family\s+doctor|medical\s+practitioner)\b", Opt);
    private static readonly Regex KnownWord = new(@"\bregular\s+(?:GP|doctor)\b|\btreating\s+(?:doctor|GP|physician)\b", Opt);
    private static readonly Regex Referring = new(@"\breferring\s+(?:general\s+practitioner|GP|doctor|physician|clinician|practitioner)\b", Opt);
    private static readonly Regex DoctorName = new(@"\bDr\.?\s+([A-Z][A-Za-z'’\-]+)(?:\s+([A-Z][A-Za-z'’\-]+))?", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> NameStopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "General", "Practitioner", "Medical", "Consultant", "At", "Of", "The", "GP", "Emergency", "Clinic",
    };

    private static readonly Regex HistoryRequirement = new(@"\bhistory\b|\bbackground\b", Opt);
    private static readonly Regex MedicineRequirement = new(@"\bmedications?\b|\bmedicines?\b|\bprescriptions?\b|\bdrugs?\b", Opt);

    /// <summary>Decides who the reader is to the patient. The case notes may be one fact per line, optionally prefixed "- ".</summary>
    public static WritingReaderProfile Classify(string? taskText, string? caseNotesText, string? letterType = null)
    {
        var task = Boilerplate.Replace(Whitespace.Replace(taskText ?? string.Empty, " ").Trim(), string.Empty).Trim();
        var recipient = RecipientText(task);
        var notes = NoteLines(caseNotesText);
        var askHistory = HistoryRequirement.IsMatch(task);
        var askMedicines = MedicineRequirement.IsMatch(task);
        var isGp = GpWord.IsMatch(recipient);
        var isDoctor = isGp || DoctorWord.IsMatch(recipient);
        var surname = Surname(recipient);

        WritingReaderProfile Result(WritingReaderRelationship relationship, string evidence)
            => new(relationship, evidence, recipient, askHistory, askMedicines, isGp);

        if (isDoctor)
        {
            var fresh = NewDoctorInTask.Match(recipient);
            if (fresh.Success) return Result(WritingReaderRelationship.NewDoctor, "task: " + fresh.Value);
            if (isGp && IntroduceVerb.IsMatch(task)) return Result(WritingReaderRelationship.NewDoctor, "task: the patient is introduced to the doctor");
            var noDoctor = notes.FirstOrDefault(l => NewDoctorInNotes.IsMatch(l));
            if (noDoctor is not null) return Result(WritingReaderRelationship.NewDoctor, "case notes: " + Excerpt(noDoctor));
        }

        foreach (var cue in new[] { KnownPossessive, KnownPronoun, KnownWord })
        {
            var match = cue.Match(recipient);
            if (match.Success) return Result(WritingReaderRelationship.KnownTreatingDoctor, "task: " + match.Value);
        }
        var referring = Referring.Match(recipient);
        if (referring.Success) return Result(WritingReaderRelationship.KnownTreatingDoctor, "task: " + referring.Value);

        if (isDoctor && surname is not null)
        {
            var firstName = DoctorName.Match(recipient).Groups[1].Value;
            var name = @"Dr\.?\s+"
                + (firstName == surname ? string.Empty : "(?:" + Regex.Escape(firstName) + @"\s+)?")
                + Regex.Escape(surname) + @"\b";
            var role = @"\b(?:(?:his|her|their)\s+)?(?:regular|usual|own|treating|referring)\s+" + DoctorRole
                + @"\b|\b(?:his|her|their)\s+" + DoctorRole + @"\b";
            var relationship = new Regex(
                "(?:" + role + @"|\breferred\s+by\b)\s*[:,]?\s*" + name
                + "|" + name + @"\s*(?:[,:(]\s*|\s+is\s+)(?:" + role + ")", Opt);
            var line = notes.FirstOrDefault(l => relationship.IsMatch(l));
            if (line is not null) return Result(WritingReaderRelationship.KnownTreatingDoctor, "case notes: " + Excerpt(line));
        }

        if (isGp) return Result(WritingReaderRelationship.Unclear, "the task names a GP but neither the task nor the notes say whether they know the patient");
        return Result(WritingReaderRelationship.Other, string.Empty);
    }

    private static readonly Regex GpHandoverCue = new(
        @"\b(?:discharg\w*|update|follow[\s-]?up|handover|hand over)\b", Opt);

    /// <summary>
    /// The owner's GP discharge/update/follow-up handover scope (18 December 2026). The recipient must be a GP and
    /// the task, notes or letter type must describe a handover; a routine specialist referral is not in scope.
    /// </summary>
    public static bool IsGpHandover(string? taskText, string? caseNotesText, string? letterType = null)
    {
        var profile = Classify(taskText, caseNotesText, letterType);
        if (!profile.IsGp) return false;
        var legacy = WritingLetterTypeTaxonomy.ToLegacyLetterType(letterType);
        return string.Equals(legacy, "discharge", StringComparison.OrdinalIgnoreCase)
            || GpHandoverCue.IsMatch((taskText ?? string.Empty) + "\n" + (caseNotesText ?? string.Empty) + "\n" + (letterType ?? string.Empty));
    }

    private static string RecipientText(string task)
    {
        var parts = new List<string>();
        foreach (var sentence in SentenceBreak.Split(task))
        {
            if (!RecipientSentence.IsMatch(sentence)) continue;
            var lead = RecipientLead.Match(sentence);
            if (!lead.Success) continue;
            var rest = sentence[(lead.Index + lead.Length)..];
            var stop = PurposeClause.Match(rest);
            var part = (stop.Success ? rest[..stop.Index] : rest).Trim();
            if (part.Length > 0) parts.Add(part);
        }
        return string.Join(" | ", parts);
    }

    private static string? Surname(string recipient)
    {
        var m = DoctorName.Match(recipient);
        if (!m.Success) return null;
        return m.Groups[2].Success && !NameStopWords.Contains(m.Groups[2].Value) ? m.Groups[2].Value : m.Groups[1].Value;
    }

    private static List<string> NoteLines(string? caseNotesText)
        => (caseNotesText ?? string.Empty).Replace("\r\n", "\n").Split('\n')
            .Select(l => l.Trim().TrimStart('-', '•').Trim())
            .Where(l => l.Length > 0)
            .ToList();

    private static string Excerpt(string text) => text.Length > 140 ? text[..140] + "…" : text;

    // Known background: review aid, never a deduction (R14.4)

    private static readonly Regex BackgroundLabel = new(
        @"^\s*(?:(?:past\s+)?medical\s+(?:history|background|hx)|PMH|PMHx|past\s+history|social\s+(?:history|background|hx|situation)|family\s+(?:history|hx|background)|background|lifestyle|habits?|occupation|employment|hobbies|allerg(?:y|ies)|regular\s+medications?|drug\s+history)\s*[:\-]",
        Opt);
    private static readonly (string Category, Regex Term)[] BackgroundTerms =
    [
        ("living situation", new Regex(@"\blives?\s+(?:alone|with|independently|on\s+(?:her|his)\s+own)\b|\bliving\s+(?:alone|with)\b|\bwidow(?:er|ed)?\b|\bmarried\b|\bdivorced\b|\bno\s+children\b|\bgrandchildren\b", Opt)),
        ("habit", new Regex(@"\bsmok\w*\b|\bcigarettes?\b|\balcohol\b|\bstandard\s+drinks\b|\bplays?\s+(?:lawn\s+bowls|bowls|golf|tennis|football|soccer|cricket|netball|squash)\b|\bhobb(?:y|ies)\b|\blifestyle\b|\bstressful\s+job\b", Opt)),
        ("family history", new Regex(@"\bfamily\s+history\b|\b(?:mother|father|brother|sister|parents?)\s+(?:had|has|died|was\s+diagnosed)\b", Opt)),
        ("occupation", new Regex(@"\b(?:retired|pensioner|accountant|teacher|librarian|lawyer|engineer|builder|farmer|labourer|works?\s+as|worked\s+as|employed\s+as)\b", Opt)),
    ];
    // An unlabelled history line ("He has a history of gout.", "gout, diagnosed 2 years ago").
    private static readonly Regex HistoryLine = new(@"\bhistory\s+of\b|\bdiagnosed\b.*\bago\b|\bdiagnosed\s+(?:with|in)\b.*\b(?:19|20)\d{2}\b|\bsince\s+(?:19|20)\d{2}\b|\bin\s+remission\b", Opt);
    // The patient's identity line: the letter names the patient whatever else it says, so this line proves nothing about background.
    private static readonly Regex IdentityLine = new(@"^\s*(?:patient|name|client|resident)\b", Opt);
    // A medicine line of the notes: a dose, or a labelled medicines section.
    private static readonly Regex MedicineLine = new(@"\b\d+(?:\.\d+)?\s*(?:mg|mcg|micrograms?|g|ml|units?|tabs?|tablets?)\b|^\s*(?:current\s+|regular\s+)?(?:medications?|medicines?)\s*[:\-]", Opt);
    // The request paragraph and advice sentences are action content, never background.
    private static readonly Regex RequestParagraph = new(@"^\s*(?:[\w']+,\s*)?I\s+would\s+(?:be\s+grateful|appreciate)", Opt);
    private static readonly Regex AdviceSentence = new(@"\b(?:would\s+benefit|recommend\w*|advis\w*|suggest\w*|should)\b", Opt);
    private static readonly Regex ChangeCue = new(@"\b(?:recent(?:ly)?|now|new(?:ly)?|started|stopped|ceased|increased|reduced|changed|today|this\s+week|last\s+week|no\s+longer|has\s+become)\b", Opt);
    private static readonly Regex ContactOffer = new(@"hesitate\s+to\s+contact|contact\s+me\b", Opt);
    private static readonly Regex MeaningfulWord = new(@"[a-z]{4,}", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> CommonWords = new(StringComparer.Ordinal)
    {
        "with", "that", "this", "have", "been", "from", "were", "they", "their", "which", "also", "into", "after", "before",
        "patient", "daily", "twice", "once", "since", "years", "year", "months", "weeks", "about", "would", "could", "your",
    };

    /// <summary>The reader check for one letter: the relationship and, for a reader who knows the patient, the sentences
    /// that restate a background case-note line (not new, not changed). Never blocks; the reviewer decides.</summary>
    public static WritingReaderReview Review(string? taskText, IReadOnlyList<string> caseNoteLines, string? letterText, string? letterType)
    {
        var lines = caseNoteLines.Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        var profile = Classify(taskText, string.Join("\n", lines), letterType);
        var items = profile.ReaderKnowsPatient
            ? KnownBackground(lines, letterText ?? string.Empty)
            : new List<WritingKnownBackgroundItem>();
        return new WritingReaderReview(profile.Code, profile.Evidence, profile.NeedsHumanReview,
            profile.TaskAsksForHistory, profile.TaskAsksForMedicines, items);
    }

    private static List<WritingKnownBackgroundItem> KnownBackground(List<string> lines, string letterText)
    {
        var paragraphs = BodyParagraphs(letterText);
        var found = new List<WritingKnownBackgroundItem>();
        // The introduction and the request paragraph state the request; the contact offer carries no fact.
        foreach (var paragraph in paragraphs.Skip(1).Where(p => !ContactOffer.IsMatch(p) && !RequestParagraph.IsMatch(p)))
        {
            foreach (var sentence in SentenceBreak.Split(paragraph).Select(s => s.Trim()).Where(s => s.Length > 0 && !AdviceSentence.IsMatch(s)))
            {
                var words = Words(sentence);
                var scored = lines
                    .Select(line => (Line: line, Words: LineWords(line), Shared: LineWords(line).Count(words.Contains)))
                    .Where(x => x.Shared > 0)
                    .ToList();
                if (scored.Count == 0) continue;
                var top = scored.Max(x => x.Shared);
                // A sentence that matches a current-episode line as well as a background line is current content.
                var best = scored.Where(x => x.Shared == top).ToList();
                if (best.Any(x => ChangeCue.IsMatch(x.Line) || Category(x.Line, sentence) is null)) continue;
                var match = best[0];
                if (match.Shared < 2 && match.Shared * 2 < match.Words.Count) continue;
                found.Add(new WritingKnownBackgroundItem(Excerpt(sentence), Excerpt(match.Line), Category(match.Line, sentence)!));
            }
        }
        return found;
    }

    private static string? Category(string line, string sentence)
    {
        foreach (var (category, term) in BackgroundTerms)
        {
            if (term.IsMatch(line) && term.IsMatch(sentence)) return category;
        }
        var label = BackgroundLabel.Match(line);
        if (label.Success) return label.Value.Trim().TrimEnd(':', '-').Trim().ToLowerInvariant();
        return HistoryLine.IsMatch(line) ? "medical history" : null;
    }

    private static HashSet<string> Words(string text)
        => MeaningfulWord.Matches(text.ToLowerInvariant()).Select(m => m.Value).Where(w => !CommonWords.Contains(w)).ToHashSet(StringComparer.Ordinal);

    // A case-note line's own words without its section label ("Social background:", "Medical history:").
    private static HashSet<string> LineWords(string line)
    {
        var label = BackgroundLabel.Match(line);
        return Words(label.Success ? line[label.Length..] : line);
    }

    /// <summary>The letter's background lines: true when the notes hold none, or when the letter draws on at least one.</summary>
    internal static bool CoversBackground(IReadOnlyList<string> caseNoteLines, string? letterText)
    {
        var lines = caseNoteLines
            .Where(l => !IdentityLine.IsMatch(l) && (BackgroundLabel.IsMatch(l) || HistoryLine.IsMatch(l) || BackgroundTerms.Any(t => t.Term.IsMatch(l))))
            .ToList();
        return lines.Count == 0 || Draws(lines, letterText);
    }

    /// <summary>The notes' medicine lines: true when the notes hold none, or when the letter draws on at least one.</summary>
    internal static bool CoversMedicines(IReadOnlyList<string> caseNoteLines, string? letterText)
    {
        var lines = caseNoteLines.Where(l => MedicineLine.IsMatch(l)).ToList();
        return lines.Count == 0 || Draws(lines, letterText);
    }

    private static bool Draws(List<string> lines, string? letterText)
    {
        var words = Words(string.Join(" ", BodyParagraphs(letterText ?? string.Empty)));
        return lines.Any(line => LineWords(line).Any(words.Contains));
    }

    internal static List<string> BodyParagraphs(string letterText)
    {
        var lines = letterText.Replace("\r\n", "\n").Split('\n');
        var start = 0;
        var end = lines.Length;
        for (var i = 0; i < lines.Length; i++)
        {
            if (Regex.IsMatch(lines[i], @"^\s*(?:Dear\b|Re\s*:)", Opt)) start = i + 1;
            if (Regex.IsMatch(lines[i], @"^\s*Yours\s+(?:sincerely|faithfully)\b", Opt)) { end = i; break; }
        }
        if (end <= start) return [];
        return Regex.Split(string.Join("\n", lines[start..end]), @"\n\s*\n")
            .Select(p => Whitespace.Replace(p, " ").Trim())
            .Where(p => p.Length > 0)
            .ToList();
    }

    // Prompt text: the generator (before writing) and the semantic validator (after)

    /// <summary>The reader-aware content-selection step the Model Answer generator runs before it writes.</summary>
    public static string PromptSection(WritingReaderProfile profile)
    {
        var reader = profile.Relationship switch
        {
            WritingReaderRelationship.KnownTreatingDoctor =>
                "a doctor who ALREADY KNOWS the patient (" + profile.Evidence + "). Do not retell established medical history, family history, social history, habits, occupation, unchanged long-term medicines, previous prescriptions or routine facts this reader already holds. Include only (a) new or changed information, (b) information essential to the requested action or to safety, and (c) detail the task expressly requires, and keep even that concise. Unchanged medicines, smoking/alcohol and \"no known allergies\" are left out unless (a), (b) or (c) applies.",
            WritingReaderRelationship.NewDoctor =>
                "a doctor who is NEW to the patient (" + profile.Evidence + "). Give the concise, clinically relevant background this reader needs for safe continuation of care: the relevant diagnoses, current medicines with doses and allergies. Never a full history dump.",
            WritingReaderRelationship.Unclear =>
                "a GP whose relationship to the patient is NOT stated (" + profile.Evidence + "). Write for a reader who may not know the patient (concise relevant background only); this answer is flagged for human review of the reader.",
            _ =>
                "not a doctor who already treats the patient. Select only what this reader needs for their role, safety, continuity or the requested action. A care home or nurse-in-charge writing about its own resident already holds the resident's long-standing, unchanged diagnoses and non-drug allergies: leave them out, but state a drug allergy when the letter is about medicines.",
        };
        var mandates = new List<string>();
        if (profile.TaskAsksForHistory) mandates.Add("the task asks for history or background: give it concisely, focused on what bears on the request");
        if (profile.TaskAsksForMedicines) mandates.Add("the task mentions medication: cover the medication the task asks about, accurately and concisely");
        return $$"""
            READER AND CONTENT SELECTION (owner P0 brief 3 Nov 2026; owner decisions 4 Nov 2026) — do this BEFORE writing:
            1. Read the Writing Task first: profession, writer role, patient, recipient, letter type and the requested action.
            2. The reader is {{reader}}
            3. Classify every candidate fact as MUST INCLUDE (new or changed; essential to the requested action or to safety: new symptoms, adherence problems, adverse effects, interactions, current changes, recent investigations, functional change, management, follow-up, the request), MAY SUMMARISE (needed context, kept brief) or OMIT (already known to this reader, repetitive or unrelated). Write only the first two.
            4. Explicit task requirements always win{{(mandates.Count == 0 ? "" : ": " + string.Join("; ", mandates))}}. Never delete what the task asks for.
            5. Write a purpose-led letter: current issue, important findings or progression, changes or risks, then the request. Do not reproduce the order of the case notes. Keep 180-200 words by stating findings, the reasons for the request and safety advice, never by retelling what the reader already knows.
            6. Verify identity, dates, medicine names, doses and frequencies, findings, recipient, the reasons and every request against the case notes. Never invent or silently "correct" a fact.
            7. Apply rules 43, 44 and 45: the opening follows what the source proves (admission, discharge and its tense), each request is stated once and only when documented, and every sentence passes the relevance test.
            """;
    }

    /// <summary>The semantic validator's checklist line for the reader rule.</summary>
    public static string ValidatorChecklistItem(WritingReaderProfile profile) => profile.Relationship switch
    {
        WritingReaderRelationship.KnownTreatingDoctor =>
            "KNOWN READER (owner brief 3 Nov 2026) — the reader already knows the patient (" + profile.Evidence + "): report any established history, family or social history, habit, occupation, unchanged medicine, previous prescription or routine fact the letter retells that is not new or changed, not essential to the requested action or to safety, and not required by the task. Also report a task requirement (history, current medicines) that the letter fails to cover. Never report a new, changed, action-critical, safety or task-required fact.",
        WritingReaderRelationship.NewDoctor =>
            "KNOWN READER (owner brief 3 Nov 2026) — the reader is new to the patient (" + profile.Evidence + "): report missing background a new doctor needs for safe continuation of care, and any full history dump.",
        WritingReaderRelationship.Unclear =>
            "KNOWN READER (owner brief 3 Nov 2026) — the task names a GP but not whether they know the patient: report the relationship as needing human review (ruleId READER-UNCLEAR) and report any long history dump.",
        _ =>
            "KNOWN READER (owner brief 3 Nov 2026) — the reader does not already treat the patient: judge relevance for their role only (item 9).",
    };
}

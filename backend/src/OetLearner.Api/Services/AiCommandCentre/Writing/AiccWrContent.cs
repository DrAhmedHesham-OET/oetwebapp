using System.Text.Json;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

/// <summary>Names the Writing Factory uses: the one asset type, the job and step names, the document kinds it keeps in <c>AiccDocument</c>
/// and the vocabularies of its content. Strings, not enum ints, so a rename never reorders stored data.</summary>
public static class AiccWrConstants
{
    public const string AssetType = "writing_task";

    public const string JobKindFull = "writing_task";
    public const string JobKindModelAnswerOnly = "writing_model_answer";

    /// <summary>Case notes, task and recipient only (owner brief 5 Dec 2026, W-01): no model-answer call. The model answer can be added later from the saved
    /// case with <see cref="JobKindModelAnswerOnly"/>, which never regenerates the notes.</summary>
    public const string JobKindCaseNotesOnly = "writing_case_notes";

    public const string StepSkeleton = "wr.skeleton";
    public const string StepCaseNotes = "wr.case_notes";
    public const string StepModelAnswer = "wr.model_answer";
    public const string StepRelevance = "wr.relevance";
    public const string StepValidate = "wr.validate";

    public static readonly string[] FullSteps = [StepSkeleton, StepCaseNotes, StepModelAnswer, StepRelevance, StepValidate];
    public static readonly string[] ModelAnswerOnlySteps = [StepModelAnswer, StepRelevance, StepValidate];
    public static readonly string[] CaseNotesOnlySteps = [StepSkeleton, StepCaseNotes, StepRelevance, StepValidate];

    /// <summary>The job kind a request's mode names; anything unknown is the full job (case notes and model answer), as before.</summary>
    public static string JobKindOf(string? mode) => mode switch
    {
        JobKindModelAnswerOnly => JobKindModelAnswerOnly,
        JobKindCaseNotesOnly => JobKindCaseNotesOnly,
        _ => JobKindFull,
    };

    /// <summary>The steps a job of this kind runs. Case Notes Only never reaches the paid model-answer step.</summary>
    public static string[] StepsOf(string kind) => kind switch
    {
        JobKindModelAnswerOnly => ModelAnswerOnlySteps,
        JobKindCaseNotesOnly => CaseNotesOnlySteps,
        _ => FullSteps,
    };

    /// <summary>Document kinds this module keeps. <c>example_correction</c> and <c>correction_patch</c> reuse the shared kinds.</summary>
    public const string DocRelevanceReport = "relevance_report";
    public const string DocEditPreview = "edit_preview";
    public const string DocGenerationResult = "wr_generation_result";
    public const string DocImportExtraction = "wr_import_extraction";
    /// <summary>The recorded human decisions on blind-relevance disagreements of one version (RefId = version id). Never part of the version content or its hash.</summary>
    public const string DocRelevanceDecisions = "wr_relevance_decisions";
    /// <summary>The link from one approved version (RefId = version id) to the learner Writing Task made from it. Never part of the version content or its hash.</summary>
    public const string DocTaskLink = "wr_task_link";

    /// <summary>The publication target that makes the learner Writing Task live (TargetRef = the website task's scenario id).</summary>
    public const string TargetWebsiteTask = "website_task";

    /// <summary>Kinds of a case-note line. A heading ("Past medical history:", a date-only encounter header) is layout, not a patient fact: it carries
    /// no relevance label and is never counted, compared or cited. A stored line without a kind is a fact, so older versions read exactly as before.</summary>
    public const string NoteKindFact = "fact";
    public const string NoteKindHeading = "heading";

    public const string ExampleProposed = "proposed";
    public const string ExampleApproved = "approved";
    public const string ExampleRetired = "retired";

    public const string PreviewPending = "pending";
    public const string PreviewApplied = "applied";
    public const string PreviewInvalid = "invalid";

    public const string RelevanceEssential = "essential";
    public const string RelevanceSupporting = "supporting";
    public const string RelevanceBackground = "background";
    public const string RelevanceIrrelevant = "irrelevant";
    public const string RelevanceUnlabelled = "unlabelled";

    /// <summary>The four author-intended labels (WRITE-CN-03). An imported line starts as unlabelled until a person tags it.</summary>
    public static readonly string[] Relevances = [RelevanceEssential, RelevanceSupporting, RelevanceBackground, RelevanceIrrelevant];

    public const string RoleIntroduction = "introduction";
    public const string RolePresentation = "presentation";
    public const string RoleInvestigations = "investigations";
    public const string RoleTreatment = "treatment";
    public const string RoleBackground = "background";
    public const string RoleRequest = "request";
    public const string RoleContact = "contact";
    public const string RoleOther = "other";

    public static readonly string[] ParagraphRoles =
        [RoleIntroduction, RolePresentation, RoleInvestigations, RoleTreatment, RoleBackground, RoleRequest, RoleContact, RoleOther];

    /// <summary>Rule classes of spec section 06. Every deterministic finding names its class in its explanation, so a house-style preference is
    /// never read as a candidate penalty. AUTHORING_INTEGRITY marks engine checks on the generated data itself (dates, ages, doses).</summary>
    public const string OriginGenerated = "generated";
    public const string OriginImported = "imported";

    public const string ClassOfficial = "OFFICIAL_CRITERION";
    public const string ClassHouseStyle = "HOUSE_STYLE";
    public const string ClassIntegrity = "AUTHORING_INTEGRITY";

    public static string Tag(string ruleClass, string message) => $"[{ruleClass}] {message}";

    /// <summary>Free-text request fields are cut to this length (an admin setting) so a pathological request cannot grow a job row without limit.</summary>
    public static int MaxFieldChars => Tunables.AiccWrRequestFieldMaxChars.Value;
}

public sealed record AiccWrStructureProblem(string Anchor, string Message);

public sealed record AiccWrNote(int N, string Text, string Relevance, string Kind = AiccWrConstants.NoteKindFact)
{
    public bool IsHeading => Kind == AiccWrConstants.NoteKindHeading;
}

public sealed record AiccWrSentence(string Id, string ParagraphRole, string Text, IReadOnlyList<int> SourceRefs, int? Paragraph);

public sealed record AiccWrRecipient(string? Name, string? Role, bool? KnowsPatient, IReadOnlyList<string> Address);

public sealed record AiccWrTask(string? Instruction, string? WriterRole, string? TodayDate, string? Purpose, string? ExpectedAction);

public sealed record AiccWrLetter(
    IReadOnlyList<string> RecipientBlock, string? Date, string? Salutation, string? ReLine, string? Closing, string? SignOff,
    IReadOnlyList<AiccWrSentence> Sentences);

public sealed record AiccWrPatient(string? Title, string? Name, string? DateOfBirth, int? Age, string? Sex);

public sealed record AiccWrEvent(string Id, string? Date, string Kind, string Text);

public sealed record AiccWrMedication(
    string Id, string Name, string? Dose, string? Unit, string? Frequency, string? Route, string? StartDate, string? StopDate, string? Status);

public sealed record AiccWrFinding(string Id, string Text, string? Value, string? Unit, string? Date);

public sealed record AiccWrSkeleton(
    AiccWrPatient Patient, string? LetterDate, IReadOnlyList<AiccWrEvent> Events, IReadOnlyList<AiccWrMedication> Medications,
    IReadOnlyList<AiccWrFinding> Findings, string? WriterRole, string? RequestedAction);

public sealed record AiccWrContent(
    string? LetterType, string? Profession, string? Setting, AiccWrRecipient Recipient, AiccWrTask Task, AiccWrSkeleton? Skeleton,
    IReadOnlyList<AiccWrNote> Notes, AiccWrLetter? ModelAnswer, IReadOnlyList<AiccWrStructureProblem> StructureProblems,
    string Origin = AiccWrConstants.OriginGenerated);

/// <summary>Small helpers over <see cref="JsonElement"/> that never throw on a missing or differently typed property.</summary>
internal static class AiccWrJson
{
    public static string? Str(JsonElement el, string name)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(name, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null,
        };
    }

    public static int? Int(JsonElement el, string name)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n)) return n;
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var parsed)) return parsed;
        return null;
    }

    public static bool? Bool(JsonElement el, string name)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(name, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(v.GetString(), out var b) => b,
            _ => null,
        };
    }

    public static JsonElement? Obj(JsonElement el, string name)
        => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : null;

    public static IReadOnlyList<JsonElement> Items(JsonElement el, string name)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array) return [];
        return v.EnumerateArray().ToList();
    }

    public static IReadOnlyList<string> Strings(JsonElement el, string name)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(name, out var v)) return [];
        if (v.ValueKind == JsonValueKind.String)
        {
            var single = v.GetString();
            if (string.IsNullOrWhiteSpace(single)) return [];
            return [single];
        }

        if (v.ValueKind != JsonValueKind.Array) return [];
        var list = new List<string>();
        foreach (var item in v.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString())) list.Add(item.GetString()!);
            else if (item.ValueKind == JsonValueKind.Number) list.Add(item.GetRawText());
        }

        return list;
    }

    public static IReadOnlyList<int> Ints(JsonElement el, string name)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(name, out var v)) return [];
        var list = new List<int>();
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var single)) list.Add(single);
        else if (v.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in v.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var n)) list.Add(n);
                else if (item.ValueKind == JsonValueKind.String && int.TryParse(item.GetString(), out var parsed)) list.Add(parsed);
            }
        }

        return list;
    }
}

/// <summary>Reads the content JSON of a <c>writing_task</c> asset leniently: a missing or malformed section becomes an empty value plus a
/// structure problem, so a validator reports it instead of the reader throwing. Pure: no I/O.</summary>
public static class AiccWrContentReader
{
    public static AiccWrContent Read(string? contentJson)
    {
        var problems = new List<AiccWrStructureProblem>();
        if (string.IsNullOrWhiteSpace(contentJson))
        {
            problems.Add(new AiccWrStructureProblem("$", "The content is empty."));
            return Empty(problems);
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(contentJson);
        }
        catch (JsonException)
        {
            problems.Add(new AiccWrStructureProblem("$", "The content is not valid JSON."));
            return Empty(problems);
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                problems.Add(new AiccWrStructureProblem("$", "The content must be a JSON object."));
                return Empty(problems);
            }

            var recipient = ReadRecipient(root, problems);
            var task = ReadTask(root, problems);
            var skeleton = ReadSkeleton(root, problems);
            var notes = ReadNotes(root, problems);
            var answer = ReadLetter(root, problems);
            var origin = string.Equals(AiccWrJson.Str(root, "origin"), AiccWrConstants.OriginImported, StringComparison.OrdinalIgnoreCase)
                ? AiccWrConstants.OriginImported
                : AiccWrConstants.OriginGenerated;
            return new AiccWrContent(
                AiccWrJson.Str(root, "letterType"), AiccWrJson.Str(root, "profession"), AiccWrJson.Str(root, "setting"),
                recipient, task, skeleton, notes, answer, problems, origin);
        }
    }

    private static AiccWrContent Empty(List<AiccWrStructureProblem> problems)
        => new(null, null, null, new AiccWrRecipient(null, null, null, []), new AiccWrTask(null, null, null, null, null), null, [], null, problems);

    private static AiccWrRecipient ReadRecipient(JsonElement root, List<AiccWrStructureProblem> problems)
    {
        if (AiccWrJson.Obj(root, "recipient") is not { } r)
        {
            problems.Add(new AiccWrStructureProblem("recipient", "The recipient section is missing."));
            return new AiccWrRecipient(null, null, null, []);
        }

        return new AiccWrRecipient(AiccWrJson.Str(r, "name"), AiccWrJson.Str(r, "role"), AiccWrJson.Bool(r, "knowsPatient"), AiccWrJson.Strings(r, "address"));
    }

    private static AiccWrTask ReadTask(JsonElement root, List<AiccWrStructureProblem> problems)
    {
        if (AiccWrJson.Obj(root, "task") is not { } t)
        {
            problems.Add(new AiccWrStructureProblem("task", "The task section is missing."));
            return new AiccWrTask(null, null, null, null, null);
        }

        return new AiccWrTask(
            AiccWrJson.Str(t, "instruction"), AiccWrJson.Str(t, "writerRole"), AiccWrJson.Str(t, "todayDate"),
            AiccWrJson.Str(t, "purpose"), AiccWrJson.Str(t, "expectedAction"));
    }

    private static AiccWrSkeleton? ReadSkeleton(JsonElement root, List<AiccWrStructureProblem> problems)
    {
        if (AiccWrJson.Obj(root, "factSkeleton") is not { } s)
        {
            problems.Add(new AiccWrStructureProblem("factSkeleton", "The fact skeleton is missing."));
            return null;
        }

        var patient = AiccWrJson.Obj(s, "patient") is { } p
            ? new AiccWrPatient(AiccWrJson.Str(p, "title"), AiccWrJson.Str(p, "name"), AiccWrJson.Str(p, "dateOfBirth"), AiccWrJson.Int(p, "age"), AiccWrJson.Str(p, "sex"))
            : new AiccWrPatient(null, null, null, null, null);

        var events = AiccWrJson.Items(s, "events")
            .Select(e => new AiccWrEvent(AiccWrJson.Str(e, "id") ?? "", AiccWrJson.Str(e, "date"), (AiccWrJson.Str(e, "kind") ?? "other").ToLowerInvariant(), AiccWrJson.Str(e, "text") ?? ""))
            .ToList();
        var meds = AiccWrJson.Items(s, "medications")
            .Select(m => new AiccWrMedication(
                AiccWrJson.Str(m, "id") ?? "", AiccWrJson.Str(m, "name") ?? "", AiccWrJson.Str(m, "dose"), AiccWrJson.Str(m, "unit"),
                AiccWrJson.Str(m, "frequency"), AiccWrJson.Str(m, "route"), AiccWrJson.Str(m, "startDate"), AiccWrJson.Str(m, "stopDate"),
                AiccWrJson.Str(m, "status")?.ToLowerInvariant()))
            .ToList();
        var findings = AiccWrJson.Items(s, "findings")
            .Select(f => new AiccWrFinding(AiccWrJson.Str(f, "id") ?? "", AiccWrJson.Str(f, "text") ?? "", AiccWrJson.Str(f, "value"), AiccWrJson.Str(f, "unit"), AiccWrJson.Str(f, "date")))
            .ToList();
        var writerRole = AiccWrJson.Obj(s, "writer") is { } w ? AiccWrJson.Str(w, "role") : AiccWrJson.Str(s, "writerRole");
        return new AiccWrSkeleton(patient, AiccWrJson.Str(s, "letterDate"), events, meds, findings, writerRole, AiccWrJson.Str(s, "requestedAction"));
    }

    private static IReadOnlyList<AiccWrNote> ReadNotes(JsonElement root, List<AiccWrStructureProblem> problems)
    {
        var items = AiccWrJson.Items(root, "caseNotes");
        if (items.Count == 0) problems.Add(new AiccWrStructureProblem("caseNotes", "There are no case notes."));
        var notes = new List<AiccWrNote>();
        for (var i = 0; i < items.Count; i++)
        {
            var n = AiccWrJson.Int(items[i], "n");
            if (n is null) problems.Add(new AiccWrStructureProblem($"caseNotes[{i}].n", "The line has no number 'n'."));
            var text = AiccWrJson.Str(items[i], "text") ?? "";
            var relevance = (AiccWrJson.Str(items[i], "relevance") ?? AiccWrConstants.RelevanceUnlabelled).Trim().ToLowerInvariant();
            var heading = string.Equals(AiccWrJson.Str(items[i], "kind")?.Trim(), AiccWrConstants.NoteKindHeading, StringComparison.OrdinalIgnoreCase);
            notes.Add(new AiccWrNote(n ?? i + 1, text, relevance, heading ? AiccWrConstants.NoteKindHeading : AiccWrConstants.NoteKindFact));
        }

        return notes;
    }

    private static AiccWrLetter? ReadLetter(JsonElement root, List<AiccWrStructureProblem> problems)
    {
        if (AiccWrJson.Obj(root, "modelAnswer") is not { } m)
        {
            problems.Add(new AiccWrStructureProblem("modelAnswer", "The model answer section is missing."));
            return null;
        }

        var items = AiccWrJson.Items(m, "sentences");
        var sentences = new List<AiccWrSentence>();
        for (var i = 0; i < items.Count; i++)
        {
            var id = AiccWrJson.Str(items[i], "id") ?? "";
            if (id.Length == 0) problems.Add(new AiccWrStructureProblem($"modelAnswer.sentences[{i}].id", "The sentence has no id."));
            sentences.Add(new AiccWrSentence(
                id, (AiccWrJson.Str(items[i], "paragraphRole") ?? AiccWrConstants.RoleOther).Trim().ToLowerInvariant(),
                AiccWrJson.Str(items[i], "text") ?? "", AiccWrJson.Ints(items[i], "sourceRefs"), AiccWrJson.Int(items[i], "paragraph")));
        }

        if (sentences.Count == 0) problems.Add(new AiccWrStructureProblem("modelAnswer.sentences", "The model answer has no sentences."));
        return new AiccWrLetter(
            AiccWrJson.Strings(m, "recipientBlock"), AiccWrJson.Str(m, "date"), AiccWrJson.Str(m, "salutation"), AiccWrJson.Str(m, "reLine"),
            AiccWrJson.Str(m, "closing"), AiccWrJson.Str(m, "signOff"), sentences);
    }

    /// <summary>The paragraph runs of a letter: consecutive sentences with the same role and paragraph number form one paragraph.</summary>
    public static IReadOnlyList<IReadOnlyList<int>> ParagraphRuns(AiccWrLetter letter)
    {
        var runs = new List<IReadOnlyList<int>>();
        List<int>? current = null;
        for (var i = 0; i < letter.Sentences.Count; i++)
        {
            var s = letter.Sentences[i];
            var prev = i > 0 ? letter.Sentences[i - 1] : null;
            var sameRun = prev is not null && prev.ParagraphRole == s.ParagraphRole && prev.Paragraph == s.Paragraph;
            if (!sameRun || current is null)
            {
                current = [];
                runs.Add(current);
            }

            current.Add(i);
        }

        return runs;
    }

    /// <summary>The whole letter as plain text in the order a reader sees it: recipient block, date, salutation, Re: line, paragraphs, closing, sign-off.</summary>
    public static string LetterText(AiccWrLetter? letter)
    {
        if (letter is null) return "";
        // The layout the platform's Model Answer rulebook expects (the same text a stored Model Answer has): the address block comes first and is followed by one blank line,
        // the date stands alone with one blank line below it, the salutation and the Re: line stay consecutive, one blank line follows the Re: line and separates every
        // paragraph and the closing, and one blank line separates the closing phrase from the professional designation. Without these blank lines every generated letter
        // would fail the layout rules.
        var lines = new List<string>();
        if (letter.RecipientBlock.Count > 0)
        {
            lines.AddRange(letter.RecipientBlock);
            lines.Add("");
        }

        if (!string.IsNullOrWhiteSpace(letter.Date))
        {
            lines.Add(letter.Date!);
            lines.Add("");
        }

        if (!string.IsNullOrWhiteSpace(letter.Salutation)) lines.Add(letter.Salutation!);
        if (!string.IsNullOrWhiteSpace(letter.ReLine)) lines.Add(letter.ReLine!);
        foreach (var run in ParagraphRuns(letter))
        {
            lines.Add("");
            lines.Add(string.Join(' ', run.Select(i => letter.Sentences[i].Text)));
        }

        lines.Add("");
        if (!string.IsNullOrWhiteSpace(letter.Closing)) lines.Add(letter.Closing!);
        if (!string.IsNullOrWhiteSpace(letter.SignOff))
        {
            lines.Add("");
            lines.Add(letter.SignOff!);
        }

        return string.Join('\n', lines);
    }

    /// <summary>Resolves the asset's profession to the canonical rulebook name (for example "Medicine"), or null when it is not one the rulebooks know.</summary>
    public static string? CanonicalProfession(string? value)
        => OetLearner.Api.Services.Rulebook.RulebookProfessionParser.TryParse(value, out var p) ? p.ToString() : null;
}

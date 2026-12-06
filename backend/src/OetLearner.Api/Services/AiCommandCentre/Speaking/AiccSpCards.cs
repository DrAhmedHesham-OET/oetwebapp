using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OetLearner.Api.Contracts;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Speaking;

// Paired cards from ONE record (spec section 07): a deterministic template renders the Candidate Card from the candidate-safe fields only and the
// Interlocutor Card from the roleplayer fields, the coverage report proves that every candidate task has an interlocutor prompt, the print mapper
// feeds the export layer, and the platform mapper turns the same record into the existing RolePlayCard + InterlocutorScript fields.

public sealed record AiccSpCandidateCardView(
    string Template, string Title, string Setting, string CandidateRole, string Patient, string Background, IReadOnlyList<AiccSpTask> Tasks);

public sealed record AiccSpInterlocutorCardView(
    string Template, string Title, string Setting, string Role, string Background, IReadOnlyList<AiccSpPrompt> Prompts, AiccSpPersona Persona,
    IReadOnlyList<AiccSpFact> HiddenFacts, bool ExamNoCoaching, IReadOnlyList<string> ProhibitedActions);

public sealed record AiccSpCoverageRow(string TaskId, string TaskText, IReadOnlyList<string> PromptIds);

public sealed record AiccSpCoverageReport(
    bool Covered, IReadOnlyList<AiccSpCoverageRow> Rows, IReadOnlyList<string> UncoveredTaskIds, IReadOnlyList<string> UnknownTaskReferences,
    IReadOnlyList<string> PromptsWithoutTask);

public sealed record AiccSpCardPair(
    AiccSpCandidateCardView Candidate, AiccSpInterlocutorCardView Interlocutor, AiccSpCoverageReport Coverage, string ClinicalCoreHash);

public static class AiccSpCardTemplate
{
    /// <summary>Renders both cards from one scenario. The candidate card is built only from fields a candidate is allowed to see: it never receives a
    /// hidden fact, a disclosure rule, a persona detail or an interlocutor prompt, so it cannot leak what it was never given.</summary>
    public static AiccSpCardPair Render(AiccSpScenario s, string clinicalCoreHash)
    {
        var patient = s.CandidatePatient;
        if (patient.Length == 0)
            patient = string.Join(", ", new[] { s.CandidatePatientName, s.CandidatePatientAge }.Where(x => x.Length > 0));

        var candidate = new AiccSpCandidateCardView(
            AiccSp.TemplateId, s.Title, s.CandidateSetting, s.CandidateRole, patient, s.CandidateBackground, s.Tasks);
        var interlocutor = new AiccSpInterlocutorCardView(
            AiccSp.TemplateId, s.Title, s.CandidateSetting, s.InterlocutorRole, s.InterlocutorBackground, s.Prompts, s.Persona, s.Facts,
            s.ExamNoCoaching, s.ProhibitedActions);
        return new AiccSpCardPair(candidate, interlocutor, Coverage(s), clinicalCoreHash);
    }

    public static AiccSpCoverageReport Coverage(AiccSpScenario s)
    {
        var taskIds = s.Tasks.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        var rows = s.Tasks
            .Select(t => new AiccSpCoverageRow(
                t.Id, t.Text, s.Prompts.Where(p => p.CoversTaskIds.Contains(t.Id, StringComparer.Ordinal)).Select(p => p.Id).ToList()))
            .ToList();
        var uncovered = rows.Where(r => r.PromptIds.Count == 0).Select(r => r.TaskId).ToList();
        var unknown = s.Prompts
            .SelectMany(p => p.CoversTaskIds.Where(id => !taskIds.Contains(id)).Select(id => $"{p.Id} -> {id}"))
            .ToList();
        var withoutTask = s.Prompts.Where(p => p.CoversTaskIds.Count == 0).Select(p => p.Id).ToList();
        return new AiccSpCoverageReport(s.Tasks.Count > 0 && uncovered.Count == 0 && unknown.Count == 0, rows, uncovered, unknown, withoutTask);
    }
}

public static class AiccSpClinicalCore
{
    /// <summary>A hash over what must not change between persona variants of one scenario (F18, F17): the profession, setting, objectives, clinical
    /// core, the whole candidate card, the interlocutor background and each hidden fact's id and text. Persona, disclosure rules and prompt wording are
    /// deliberately outside it, so a variant that keeps this hash needs no clinical re-review of the unchanged parts.</summary>
    public static string Hash(string contentJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(contentJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return AiccHash.Sha256Hex("");
            var sb = new StringBuilder();
            sb.Append("profession=").Append(AiccSpJson.Str(root, "profession").ToLowerInvariant()).Append('\n');
            sb.Append("setting=").Append(AiccSpJson.Str(root, "setting")).Append('\n');
            sb.Append("objectives=");
            Canonical(Prop(root, "objectives"), sb);
            sb.Append("\nclinicalCore=");
            Canonical(Prop(root, "clinicalCore"), sb);
            sb.Append("\ncandidateCard=");
            Canonical(Prop(root, "candidateCard"), sb);
            sb.Append("\ninterlocutorBackground=").Append(AiccSpJson.Str(AiccSpJson.Obj(root, "interlocutorCard"), "background")).Append('\n');
            var facts = new List<(string Id, string Text)>();
            var arr = AiccSpJson.Arr(root, "hiddenFacts");
            if (arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    var text = AiccSpJson.Str(item, "fact");
                    if (text.Length == 0) text = AiccSpJson.Str(item, "text");
                    facts.Add((AiccSpJson.Str(item, "id"), text));
                }
            }

            foreach (var fact in facts.OrderBy(f => f.Id, StringComparer.Ordinal).ThenBy(f => f.Text, StringComparer.Ordinal))
                sb.Append("fact:").Append(fact.Id).Append('=').Append(fact.Text).Append('\n');
            return AiccHash.Sha256Hex(sb.ToString());
        }
        catch (JsonException)
        {
            return AiccHash.Sha256Hex("");
        }
    }

    private static JsonElement Prop(JsonElement el, string name)
        => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var v) ? v : default;

    private static void Canonical(JsonElement el, StringBuilder sb)
    {
        switch (el.ValueKind)
        {
            case JsonValueKind.Object:
                sb.Append('{');
                foreach (var property in el.EnumerateObject().OrderBy(q => q.Name, StringComparer.Ordinal))
                {
                    sb.Append(property.Name).Append(':');
                    Canonical(property.Value, sb);
                    sb.Append(',');
                }

                sb.Append('}');
                break;
            case JsonValueKind.Array:
                sb.Append('[');
                foreach (var item in el.EnumerateArray())
                {
                    Canonical(item, sb);
                    sb.Append(',');
                }

                sb.Append(']');
                break;
            case JsonValueKind.String:
                sb.Append('"').Append(el.GetString()).Append('"');
                break;
            case JsonValueKind.Undefined:
                break;
            default:
                sb.Append(el.GetRawText());
                break;
        }
    }
}

public sealed record AiccSpPlatformMapping(
    AdminRolePlayCardCreateRequest Card, AdminInterlocutorScriptUpsertRequest Script, string HiddenInformation, string PatientBackground,
    string MockDetailJson, IReadOnlyList<string> Warnings);

/// <summary>Turns the scenario into the fields of the existing RolePlayCard and InterlocutorScript. Hidden information goes ONLY into the interlocutor
/// script; the disclosure rules are written into it in words, so the live runtime (which is not modified) follows them from the script it already reads.</summary>
public static class AiccSpPlatformMapper
{
    public const int TitleMax = 200;
    public const int SettingMax = 160;
    public const int RoleMax = 256;
    public const int NameMax = 80;
    public const int AgeMax = 32;
    public const int BackgroundMax = 4000;
    public const int PromptMax = 500;
    public const int OpeningMax = 500;
    public const int ClosingMax = 500;
    public const int EmotionMax = 200;
    public const int HiddenMax = 2000;
    public const int RoleNotesMax = 500;

    /// <summary>The platform's profession slug for a profession name the rulebooks know (for example OccupationalTherapy gives occupational-therapy).</summary>
    public static string ProfessionSlug(string? professionName)
    {
        var (_, parsed) = AiccGrounding.For(AiccSkills.Speaking, professionName);
        return Regex.Replace(parsed.ToString(), "(?<!^)([A-Z])", "-$1").ToLowerInvariant();
    }

    public static string? PrimaryCategoryFor(string cardType)
    {
        var token = AiccSpText.Normalize(cardType).Replace(' ', '_');
        return token switch
        {
            "first_visit" => "First Visit",
            "follow_up" or "followup" or "second_visit" => "Second Visit / Follow-up",
            "already_known_patient" or "already_known" => "Already Known Patient",
            "examination" or "examination_card" => "Examination Card",
            "emergency" or "emergency_department" => "Emergency / Emergency Department",
            "breaking_bad_news" => "Breaking Bad News",
            "angry" or "angry_patient" => "Angry Patient",
            "reluctant" or "reluctant_patient" => "Reluctant Patient",
            _ => null,
        };
    }

    public static string ComposeHiddenInformation(AiccSpScenario s)
        // QA 6 Dec 2026: alsoAccept is never dropped, or the role-player's triggers become narrower than the persona's; an overlong text is blocked by the validator.
        => string.Join("\n", s.Facts.Select(f => "- " + f.Text + " [" + AiccSpDisclosure.Rule(f) + "]"));

    /// <summary>The ids of facts whose canonical rule (<see cref="AiccSpDisclosure.Rule"/>) is not printed word for word in the role-player's hidden information.</summary>
    public static IReadOnlyList<string> RuleDivergence(AiccSpScenario s, string rolePlayerHiddenInformation)
        => s.Facts.Where(f => !(rolePlayerHiddenInformation ?? "").Contains("[" + AiccSpDisclosure.Rule(f) + "]", StringComparison.Ordinal)).Select(f => f.Id).ToList();

    public static string ComposePatientBackground(AiccSpScenario s)
    {
        var sb = new StringBuilder(s.InterlocutorBackground.Trim());
        var p = s.Persona;

        void AddLine(string label, string value)
        {
            if (!string.IsNullOrWhiteSpace(value)) sb.Append('\n').Append(label).Append(": ").Append(value.Trim());
        }

        void AddList(string label, IReadOnlyList<string> values)
        {
            if (values.Count > 0) AddLine(label, string.Join("; ", values));
        }

        // The prohibited actions and the safety-net ride along only as far as the script field has room: they are cut, never the cause of an overflow,
        // so a scenario that fitted the platform card before these two lines existed still fits.
        void AddBounded(string label, string value)
        {
            var text = (value ?? "").Trim();
            if (text.Length == 0) return;
            var room = BackgroundMax - sb.Length - label.Length - 3;
            if (room < 20) return;
            sb.Append('\n').Append(label).Append(": ").Append(text.Length <= room ? text : text[..(room - 3)].TrimEnd() + "...");
        }

        AddLine("Communication style", p.CommunicationStyle);
        AddLine("Health literacy", p.HealthLiteracy);
        AddList("Fears and concerns", p.Fears);
        AddList("Points of resistance", p.ResistancePoints);
        AddList("Softens when", p.SofteningConditions);
        AddLine("Expected progress", p.ExpectedProgress);
        AddBounded("You must never", string.Join("; ", s.ProhibitedActions));
        AddBounded("Safety-net", p.SafetyNet);
        return sb.ToString().Trim();
    }

    private static string? NullIfBlank(string value) => string.IsNullOrWhiteSpace(value) ? null : value;

    public static AiccSpPlatformMapping Map(AiccSpScenario s, string? assetProfession)
    {
        var warnings = new List<string>();

        string Fit(string label, string value, int max)
        {
            var text = (value ?? "").Trim();
            if (text.Length <= max) return text;
            warnings.Add($"{label} is {text.Length} characters; the platform holds at most {max}.");
            return text[..max].TrimEnd();
        }

        var slug = ProfessionSlug(string.IsNullOrWhiteSpace(assetProfession) ? s.Profession : assetProfession);
        var hidden = ComposeHiddenInformation(s);
        var background = ComposePatientBackground(s);
        var topic = s.Topic.Length > 0 ? s.Topic : s.Title;
        var resistance = s.ResistanceLevel is "low" or "medium" or "high"
            ? s.ResistanceLevel
            : s.Persona.ResistancePoints.Count >= 3 ? "high" : s.Persona.ResistancePoints.Count == 2 ? "medium" : "low";
        var difficulty = s.Difficulty is "core" or "extension" or "exam" ? s.Difficulty : "core";
        string? roleNotes = null;
        if (s.Persona.PatientOrRelative.Length > 0 && s.Persona.PatientOrRelative != "patient")
            roleNotes = Fit("The role notes", $"{s.InterlocutorRole}: speaking for the patient.", RoleNotesMax);

        var card = new AdminRolePlayCardCreateRequest(
            ProfessionId: slug,
            ScenarioTitle: Fit("The title", s.Title, TitleMax),
            Setting: Fit("The setting", s.CandidateSetting, SettingMax),
            CandidateRole: Fit("The candidate role", s.CandidateRole, RoleMax),
            InterlocutorRole: Fit("The interlocutor role", s.InterlocutorRole, RoleMax),
            PatientName: NullIfBlank(Fit("The patient name", s.CandidatePatientName, NameMax)),
            PatientAge: NullIfBlank(Fit("The patient age", s.CandidatePatientAge, AgeMax)),
            Background: Fit("The candidate background", s.CandidateBackground, BackgroundMax),
            Task1: null, Task2: null, Task3: null, Task4: null, Task5: null,
            AllowedNotes: true,
            PrepTimeSeconds: Tunables.AiccSpCardPrepSeconds.Value,
            RolePlayTimeSeconds: Tunables.AiccSpCardRolePlaySeconds.Value,
            PatientEmotion: s.Persona.EmotionalStance.Length > 0 ? Fit("The emotional stance", s.Persona.EmotionalStance, RoleMax) : "neutral",
            CommunicationGoal: s.Objectives.Count > 0 ? Fit("The first objective", s.Objectives[0], RoleMax) : "Inform",
            ClinicalTopic: topic.Length > 0 ? Fit("The clinical topic", topic, RoleMax) : "general",
            Difficulty: difficulty,
            CriteriaFocus: null,
            Disclaimer: null,
            IsLiveTutorEligible: false,
            PrimaryCategory: PrimaryCategoryFor(s.CardType),
            Tasks: s.Tasks.Select(t => t.Text).ToArray());

        var prompts = s.Prompts.Select(p => p.Text).ToList();
        var script = new AdminInterlocutorScriptUpsertRequest(
            OpeningResponse: Fit("The opening line", s.Persona.OpeningLine, OpeningMax),
            Prompt1: prompts.Count > 0 ? Fit("Prompt 1", prompts[0], PromptMax) : null,
            Prompt2: prompts.Count > 1 ? Fit("Prompt 2", prompts[1], PromptMax) : null,
            Prompt3: prompts.Count > 2 ? Fit("Prompt 3", prompts[2], PromptMax) : null,
            HiddenInformation: Fit("The hidden facts with their disclosure rules", hidden, HiddenMax),
            ResistanceLevel: resistance,
            ClosingCue: Fit("The ending", s.Persona.Ending, ClosingMax),
            EmotionalState: Fit("The emotional state", s.Persona.EmotionalStance, EmotionMax),
            ProfessionRoleNotes: roleNotes,
            LayLanguageTriggers: s.LayLanguageTriggers.ToArray(),
            PatientBackground: Fit("The roleplayer background with the persona details", background, BackgroundMax),
            PatientTasks: prompts.ToArray());

        // The platform's speaking mock-set gate reads a candidateCard block from the content item; writing the same fields keeps a card placed in a
        // mock set valid without touching any other content.
        var mockDetail = JsonSupport.Serialize(new
        {
            candidateCard = new
            {
                setting = s.CandidateSetting,
                patientRole = s.InterlocutorRole,
                task = string.Join("; ", s.Tasks.Select(t => t.Text)),
                background = s.CandidateBackground,
            },
        });

        return new AiccSpPlatformMapping(card, script, hidden, background, mockDetail, warnings);
    }
}

/// <summary>The printable form of a scenario for the export layer. Block kinds: heading, paragraph, list and keyvalue (Text is the label and the single
/// Items entry is the value). <see cref="Map"/> is the combined document (three headed sections: the candidate card, the role-player card with setting,
/// role, background and prompts only, and the confidential internal persona); bulk export uses it, the Tutor Book uses <see cref="MapCards"/> (the two cards only). <see cref="MapPart"/> gives one of
/// the three as its own document, which the Library export saves as three separate files. The exam-style PDFs of <c>AiccOetPdf</c> are separate again.</summary>
public sealed class AiccSpPrintMapper : IAiccPrintMapper
{
    public bool Handles(string skill, string assetType) => skill == AiccSkills.Speaking && assetType == AiccSp.AssetType;

    /// <summary>One clinical fact as the internal persona prints it: the fact, its disclosure rule with the equivalent questions, and why it exists.</summary>
    private static string PersonaFactLine(AiccSpFact f)
        => f.Text + " [" + AiccSpDisclosure.Rule(f) + "]" + (f.Purpose.Length > 0 ? " Purpose: " + f.Purpose : "");

    /// <summary>The three separate outputs of one scenario (owner brief 1 Dec 2026): candidate card, role-player card and internal persona.</summary>
    public static readonly string[] Parts = ["candidate", "roleplayer", "persona"];

    public AiccPrintDocument Map(AiccAsset asset, AiccAssetVersion version) => Build(asset, version, null);

    /// <summary>One part only (<see cref="Parts"/>), for the separate Library export files. The combined <see cref="Map"/> is unchanged.</summary>
    public static AiccPrintDocument MapPart(AiccAsset asset, AiccAssetVersion version, string part) => Build(asset, version, part);

    /// <summary>What a Tutor Book prints of a scenario (owner brief 5 Dec 2026, S-01): the candidate card and the role-player card only, never the
    /// confidential persona, hidden facts or clinical review notes.</summary>
    public static AiccPrintDocument MapCards(AiccAsset asset, AiccAssetVersion version) => Build(asset, version, TutorBookPart);

    private const string TutorBookPart = "cards";

    private static AiccPrintDocument Build(AiccAsset asset, AiccAssetVersion version, string? part)
    {
        var parsed = AiccSpParser.Parse(version.ContentJson);
        var s = parsed.Scenario ?? throw ApiException.Validation("aicc_sp_unreadable", parsed.Problem ?? "The scenario cannot be read.");
        var coreHash = AiccSpClinicalCore.Hash(version.ContentJson);
        var pair = AiccSpCardTemplate.Render(s, coreHash);
        var c = pair.Candidate;
        var i = pair.Interlocutor;
        var candidate = new List<AiccPrintBlock>
        {
            new("heading", "Candidate card"),
            new("keyvalue", "Setting", [c.Setting]),
            new("keyvalue", "Your role", [c.CandidateRole]),
            new("keyvalue", "Patient", [c.Patient]),
            new("paragraph", c.Background),
            new("list", "Tasks", c.Tasks.Select(t => t.Text).ToList()),
        };
        // The role-player card: what the role-player needs on one page, and nothing of the internal persona.
        var roleplayer = new List<AiccPrintBlock>
        {
            new("heading", "Role-player card"),
            new("keyvalue", "Setting", [i.Setting]),
            new("keyvalue", "Role", [i.Role]),
            new("paragraph", i.Background),
            new("list", "Prompts", i.Prompts.Select(p => p.Text).ToList()),
        };
        // The internal persona: confidential, for the people who build and review the scenario. Never given to a candidate or printed on a card.
        var blocks = new List<AiccPrintBlock>
        {
            new("heading", "Internal persona (confidential)"),
            new("paragraph", "CONFIDENTIAL - INTERNAL. Not for candidates and not part of either card."),
            new("keyvalue", "Opening line", [i.Persona.OpeningLine]),
            new("keyvalue", "Emotional stance", [i.Persona.EmotionalStance]),
            new("keyvalue", "Communication style", [i.Persona.CommunicationStyle]),
            new("keyvalue", "Health literacy", [i.Persona.HealthLiteracy]),
            new("list", "Fears and concerns", i.Persona.Fears),
            new("list", "Points of resistance", i.Persona.ResistancePoints),
            new("list", "Softens when", i.Persona.SofteningConditions),
            new("keyvalue", "Expected progress", [i.Persona.ExpectedProgress]),
            new("keyvalue", "Likely natural close (not a script)", [i.Persona.Ending]),
            new("list", "Clinical facts and when they are disclosed", i.HiddenFacts.Select(PersonaFactLine).ToList()),
            new("list", "Prohibited actions", i.ProhibitedActions),
            new("keyvalue", "Exam Mode", [i.ExamNoCoaching ? "No coaching, no hidden hints." : "Coaching is not forbidden: fix this before release."]),
        };
        if (i.Persona.Branches.Count > 0) blocks.Add(new("list", "Branches", i.Persona.Branches));
        if (i.Persona.SafetyNet.Length > 0) blocks.Add(new("keyvalue", "Safety-net", [i.Persona.SafetyNet]));
        if (s.ClinicalReviewNotes.Count > 0) blocks.Add(new("list", "For the clinical reviewer to confirm", s.ClinicalReviewNotes));
        var checks = AiccSpChecks.ClinicalReview(s).Select(AiccSpChecks.ReviewLine).ToList();
        if (checks.Count > 0) blocks.Add(new("list", "Found by the clinical review checks", checks));

        var metadata = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["scenarioId"] = s.ScenarioId,
            ["version"] = version.VersionNumber.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["contentHash"] = version.ContentHash,
            ["clinicalCoreHash"] = coreHash,
            ["profession"] = asset.Profession ?? s.Profession,
            ["cardType"] = s.CardType,
            ["difficulty"] = s.Difficulty,
            ["templateId"] = AiccSp.TemplateId,
        };
        var subtitle = $"{asset.Profession ?? s.Profession} / {s.Setting}";
        (List<AiccPrintBlock> Blocks, string Label)? one = part switch
        {
            null => null,
            "candidate" => (candidate, "Candidate card"),
            "roleplayer" => (roleplayer, "Role-player card"),
            "persona" => (blocks, "Internal persona (confidential)"),
            TutorBookPart => (candidate.Concat(roleplayer).ToList(), "Role-play cards"),
            _ => throw ApiException.Validation("aicc_export_part_invalid", "The part must be candidate, roleplayer or persona."),
        };
        if (one is { } chosen)
        {
            metadata["part"] = part!;
            return new AiccPrintDocument($"{s.Title} - {chosen.Label}", subtitle, chosen.Blocks, metadata);
        }

        return new AiccPrintDocument(s.Title, subtitle, [.. candidate, .. roleplayer, .. blocks], metadata);
    }
}

/// <summary>Persona variants (F18, F17): the same approved clinical core with a new persona, new disclosure rules and reworded prompts. The clinical core is
/// copied from the source verbatim and the result is refused unless its clinical-core hash is identical to the source's.</summary>
public static class AiccSpVariantBuilder
{
    public sealed record Result(string ContentJson, string ClinicalCoreHash, string Title);

    /// <summary>The string value of a JSON node, or null when it is missing or not a string (never throws).</summary>
    private static string? S(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <param name="sourceJson">The source version's content.</param>
    /// <param name="patchJson">A JSON object with a <c>persona</c> object and optional <c>factRules</c> [{id, disclosure, trigger, alsoAccept, purpose, keywords}],
    /// <c>prompts</c> [{id, text}] and <c>resistance</c> (low, medium or high). Nothing else is read.</param>
    public static Result Build(string sourceJson, string patchJson, string? title, string sourceAssetId, string sourceVersionId)
    {
        JsonObject root;
        JsonObject patch;
        try
        {
            root = JsonNode.Parse(sourceJson) as JsonObject ?? throw ApiException.Validation("aicc_sp_variant_source", "The source scenario is not a JSON object.");
            patch = JsonNode.Parse(patchJson) as JsonObject ?? throw ApiException.Validation("aicc_sp_variant_patch", "The persona patch must be a JSON object.");
        }
        catch (JsonException)
        {
            throw ApiException.Validation("aicc_sp_variant_patch", "The persona patch is not valid JSON.");
        }

        var sourceHash = AiccSpClinicalCore.Hash(sourceJson);
        if (patch["persona"] is not JsonObject persona || persona.Count == 0)
            throw ApiException.Validation("aicc_sp_variant_persona", "A variant needs a persona object with the new persona.");

        root["persona"] = JsonNode.Parse(persona.ToJsonString());

        if (patch["factRules"] is JsonArray rules && root["hiddenFacts"] is JsonArray facts)
        {
            foreach (var ruleNode in rules)
            {
                if (ruleNode is not JsonObject rule) continue;
                var id = S(rule["id"]);
                if (string.IsNullOrWhiteSpace(id)) continue;
                foreach (var factNode in facts)
                {
                    if (factNode is not JsonObject fact || S(fact["id"]) != id) continue;
                    // Only the rule changes. The fact text and id stay exactly as approved.
                    foreach (var key in new[] { "disclosure", "trigger", "keywords", "alsoAccept", "purpose" })
                    {
                        if (rule[key] is { } ruleValue) fact[key] = JsonNode.Parse(ruleValue.ToJsonString());
                    }

                    // A new trigger without its own equivalents must not keep the source's: they were written for the old topic.
                    if (rule["trigger"] is not null && rule["alsoAccept"] is null) fact.Remove("alsoAccept");
                }
            }
        }

        if (patch["prompts"] is JsonArray promptPatches
            && root["interlocutorCard"] is JsonObject interlocutor && interlocutor["prompts"] is JsonArray prompts)
        {
            foreach (var patchNode in promptPatches)
            {
                if (patchNode is not JsonObject promptPatch) continue;
                var promptId = S(promptPatch["id"]);
                var promptText = S(promptPatch["text"]);
                if (string.IsNullOrWhiteSpace(promptId) || string.IsNullOrWhiteSpace(promptText)) continue;
                foreach (var promptNode in prompts)
                {
                    if (promptNode is JsonObject prompt && S(prompt["id"]) == promptId) prompt["text"] = promptText;
                }
            }
        }

        var level = S(patch["resistance"]);
        if (level is "low" or "medium" or "high")
        {
            if (root["behaviour"] is not JsonObject behaviour)
            {
                behaviour = new JsonObject();
                root["behaviour"] = behaviour;
            }

            behaviour["resistance"] = level;
        }

        var newTitle = string.IsNullOrWhiteSpace(title)
            ? $"{S(root["title"]) ?? "Scenario"} (variant)"
            : title.Trim();
        root["title"] = newTitle;
        root["scenarioId"] = Guid.NewGuid().ToString("N");
        root["version"] = 1;
        // A different person needs a different voice: the preset of the source is not carried over.
        root["voice"] = new JsonObject();
        root["variantOf"] = new JsonObject { ["assetId"] = sourceAssetId, ["versionId"] = sourceVersionId, ["clinicalCoreHash"] = sourceHash };
        // Remove any approval or review metadata so a variant never looks approved because its source was.
        if (root["assessment"] is JsonObject assessment)
        {
            assessment.Remove("approvedBy");
            assessment.Remove("reviewedBy");
        }

        var json = root.ToJsonString();
        var newHash = AiccSpClinicalCore.Hash(json);
        if (!string.Equals(newHash, sourceHash, StringComparison.Ordinal))
            throw ApiException.Conflict("aicc_sp_variant_core_changed", "The variant changed the clinical core. A persona variant may change only the persona, the disclosure rules, the prompt wording and the resistance.");
        return new Result(json, newHash, newTitle);
    }
}

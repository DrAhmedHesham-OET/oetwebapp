using System.Reflection;
using OetLearner.Api.Contracts;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre.Speaking;

public sealed record AiccSpExposureRow(string Surface, string TypeName, bool Pass, IReadOnlyList<string> Properties, IReadOnlyList<string> Offending, string Note);

public sealed record AiccSpExposureReport(DateTimeOffset RanAt, bool AllPass, IReadOnlyList<AiccSpExposureRow> Rows, IReadOnlyList<string> Pending);

/// <summary>AT-S8 evidence (spec: "Candidate receives no hidden facts, interlocutor card or confidential scenario controls"). A static check on the compiled
/// code: it reflects over the learner-facing role-play card projection (the anonymous types built in LearnerService.SpeakingRolePlayCards.cs) and the live
/// session-start contracts and fails on any hidden-fact, interlocutor-script or persona field, proves that the role-play card entity cannot reach its
/// interlocutor script, and proves with sentinel text that this module's candidate card and the candidate part of the platform card never carry hidden text.
/// It reads nothing from the database, calls no provider and writes nothing. It does NOT replace the inspection of real network traffic on a live session.</summary>
public static class AiccSpExposureCheck
{
    // Letters-only, lower-case fragments of property names that must never appear on a candidate-facing type. "interlocutorRole" and "disclosure" (the live
    // provider's data disclosure text) are legitimate candidate-visible fields and are deliberately not listed.
    private static readonly string[] Forbidden =
    [
        "hiddenfact", "hiddeninformation", "hiddeninfo", "openingresponse", "openingline", "prompt1", "prompt2", "prompt3", "resistance", "closingcue",
        "emotionalstate", "patientbackground", "patienttask", "laylanguage", "secondvisit", "professionrolenotes", "disclosurerule", "disclosuretrigger",
        "softening", "expectedprogress", "interlocutorscript", "interlocutorcard", "roleplayercard", "persona", "patientemotion",
        "communicationgoal", "clinicaltopic", "cardtypeid", "sourceattribution",
    ];

    private static bool IsForbidden(string propertyName)
    {
        var letters = new string(propertyName.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        // "scriptid" is matched whole: as a fragment it would also catch the harmless "TranscriptId" of the live transcript response.
        return letters == "scriptid" || Forbidden.Any(f => letters.Contains(f, StringComparison.Ordinal));
    }

    private static AiccSpExposureRow RowFor(string surface, Type type, string passNote)
    {
        var names = type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
        var offending = names.Where(IsForbidden).ToList();
        var label = type.Name.Contains("AnonymousType", StringComparison.Ordinal) ? "anonymous type" : type.Name;
        return new AiccSpExposureRow(surface, label, offending.Count == 0, names, offending,
            offending.Count == 0 ? passNote : $"Hidden or interlocutor field(s) found: {string.Join(", ", offending)}.");
    }

    public static AiccSpExposureReport Run()
    {
        var rows = new List<AiccSpExposureRow>();

        // A. The live session-start contracts: every public LiveVoice contract a browser or app receives or sends.
        var contractsNamespace = typeof(LiveVoicePreflightResponse).Namespace;
        var liveTypes = typeof(LiveVoicePreflightResponse).Assembly.GetTypes()
            .Where(t => t.IsPublic && t.Namespace == contractsNamespace && t.Name.StartsWith("LiveVoice", StringComparison.Ordinal))
            .OrderBy(t => t.Name, StringComparer.Ordinal).ToList();
        if (liveTypes.Count == 0)
            rows.Add(new AiccSpExposureRow("Live session contracts", "LiveVoice*", false, [], [], "No LiveVoice contract type was found, so this could not be checked. Review it by hand."));
        foreach (var type in liveTypes) rows.Add(RowFor("Live session contract", type, "No hidden-fact or interlocutor field."));

        // B. The learner role-play card projection. It is built as anonymous objects; they are found by the properties only the learner projection has.
        var learnerTypes = typeof(LearnerService).Assembly.GetTypes()
            .Where(t => t.Name.Contains("AnonymousType", StringComparison.Ordinal))
            .Where(t =>
            {
                var names = t.GetProperties().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                return names.Contains("cardId") && names.Contains("scenarioTitle") && names.Contains("appliesToAllProfessions");
            })
            .ToList();
        if (learnerTypes.Count == 0)
            rows.Add(new AiccSpExposureRow("Learner role-play card", "(not found)", false, [], [],
                "The learner card projection could not be located in the compiled code (it may have changed shape). Review it by hand."));
        foreach (var type in learnerTypes) rows.Add(RowFor("Learner role-play card projection", type, "Only candidate-visible card fields."));

        // C. The role-play card entity cannot reach its interlocutor script, so a learner query on it cannot include one.
        var navigations = typeof(RolePlayCard).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.PropertyType == typeof(InterlocutorScript)
                        || (p.PropertyType.IsGenericType && p.PropertyType.GetGenericArguments().Any(a => a == typeof(InterlocutorScript))))
            .Select(p => p.Name).ToList();
        rows.Add(new AiccSpExposureRow("Learner query path", nameof(RolePlayCard), navigations.Count == 0, [], navigations,
            navigations.Count == 0
                ? "The role-play card has no navigation to the interlocutor script, so a learner query on the card cannot load it."
                : $"The role-play card reaches the interlocutor script through: {string.Join(", ", navigations)}."));

        // D. Sentinel proof on this module's own rendering and mapping.
        rows.AddRange(SentinelRows());

        var pending = new List<string>
        {
            "AT-S8 on a REAL session: open the browser's network tools during a live role-play and confirm that nothing above appears in any response. This check proves the declared types only.",
            "AT-S6 (a running session keeps its scenario version while a newer version is published): a property of the live runtime, which this module does not touch. PENDING (decision D-02).",
        };
        return new AiccSpExposureReport(DateTimeOffset.UtcNow, rows.All(r => r.Pass), rows, pending);
    }

    // The trailing hyphen keeps the visible title ("Sentinel scenario") from matching: only the hidden markers below carry "SENTINEL-".
    private const string Sentinel = "SENTINEL-";

    private const string SentinelScenario = """
        {"cardType":"first_visit","profession":"Medicine","title":"Sentinel scenario","setting":"Ward","difficulty":"core",
         "candidateCard":{"setting":"Ward","candidateRole":"Doctor","patient":"A patient on the ward","background":"A visible background.",
           "tasks":[{"id":"t1","text":"First visible task"},{"id":"t2","text":"Second visible task"},{"id":"t3","text":"Third visible task"}]},
         "interlocutorCard":{"background":"SENTINEL-INTERLOCUTOR-BACKGROUND","prompts":[{"id":"p1","text":"SENTINEL-PROMPT-ONE","coversTaskIds":["t1","t2","t3"]}]},
         "persona":{"patientOrRelative":"patient","emotionalStance":"SENTINEL-STANCE","communicationStyle":"SENTINEL-STYLE","healthLiteracy":"SENTINEL-LITERACY",
           "openingLine":"SENTINEL-OPENING","fears":["SENTINEL-FEAR"],"resistancePoints":["SENTINEL-RESIST"],"softeningConditions":["SENTINEL-SOFT"],
           "expectedProgress":"SENTINEL-PROGRESS","ending":"SENTINEL-ENDING"},
         "hiddenFacts":[{"id":"f1","fact":"SENTINEL-HIDDEN-FACT-TEXT","disclosure":"never","trigger":"","keywords":["SENTINEL-KEYWORD"]}]}
        """;

    private static IEnumerable<AiccSpExposureRow> SentinelRows()
    {
        var parsed = AiccSpParser.Parse(SentinelScenario);
        if (parsed.Scenario is null)
        {
            yield return new AiccSpExposureRow("Candidate card rendering", "AiccSpCardTemplate", false, [], [], "The sentinel scenario could not be read, so this could not be checked.");
            yield break;
        }

        var scenario = parsed.Scenario;
        var candidateJson = JsonSupport.Serialize(AiccSpCardTemplate.Render(scenario, "sentinel").Candidate);
        var leaked = candidateJson.Contains(Sentinel, StringComparison.OrdinalIgnoreCase);
        yield return new AiccSpExposureRow("Candidate card rendering", nameof(AiccSpCandidateCardView), !leaked, [], leaked ? ["sentinel text found"] : [],
            leaked ? "Hidden or interlocutor text reached the rendered candidate card." : "Sentinel hidden text never reaches the rendered candidate card.");

        var mapping = AiccSpPlatformMapper.Map(scenario, "Medicine");
        var card = mapping.Card;
        var visibleJson = JsonSupport.Serialize(new
        {
            card.ScenarioTitle, card.Setting, card.CandidateRole, card.InterlocutorRole, card.PatientName, card.PatientAge, card.Background, card.Tasks,
        });
        var visibleLeak = visibleJson.Contains(Sentinel, StringComparison.OrdinalIgnoreCase);
        var scriptJson = JsonSupport.Serialize(mapping.Script);
        var inScript = scriptJson.Contains("SENTINEL-HIDDEN-FACT-TEXT", StringComparison.Ordinal);
        yield return new AiccSpExposureRow("Platform card mapping", "RolePlayCard candidate fields", !visibleLeak, [], visibleLeak ? ["sentinel text found"] : [],
            visibleLeak ? "Hidden text reached a candidate-visible field of the platform card." : "The candidate-visible card fields carry no hidden text.");
        yield return new AiccSpExposureRow("Platform card mapping", "InterlocutorScript", inScript, [], inScript ? [] : ["hidden fact missing from the script"],
            inScript ? "Hidden facts are written only into the interlocutor script (control check)." : "The hidden fact did not reach the interlocutor script: the live patient would not know it.");
    }
}

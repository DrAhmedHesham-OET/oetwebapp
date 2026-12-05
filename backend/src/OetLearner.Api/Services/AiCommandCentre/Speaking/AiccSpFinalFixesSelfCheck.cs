using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiCommandCentre.Library;

namespace OetLearner.Api.Services.AiCommandCentre.Speaking;

/// <summary>On-demand admin evidence for the Speaking part of the owner's 5 Dec 2026 brief ("Writing &amp; Speaking Factory - Final fixes and acceptance
/// criteria", S-01 to S-03). Every row runs the REAL pure function on an invented fixture: no database, no provider, no file. The PDF rows render in memory
/// and read the bytes back with PdfPig. Each detail states what was expected and what happened.</summary>
public static class AiccSpFinalFixesSelfCheck
{
    private const string Group = "Speaking final fixes (5 Dec 2026)";
    private const string VersionId = "c0ffee12d34db00b5e1fc0de00000001";

    public static void Run(Action<string, string, bool, string> check)
    {
        // S-01: the persona and the candidate card describe the same person.
        var clash = AiccSpChecks.Run("Medicine", Scenario("Margaret Hill", "67", "Mary Hill", "54", "She has come about her repeat prescription.", []));
        var nameClash = clash.Any(i => i.Severity == AiccSeverities.High && i.Category == "inconsistency" && i.Anchor == "persona.name");
        var ageClash = clash.Any(i => i.Severity == AiccSeverities.High && i.Category == "inconsistency" && i.Anchor == "persona.age");
        check(Group, "A persona name and age that differ from the candidate card are high inconsistency findings", nameClash && ageClash,
            $"Expected high persona.name and persona.age findings (persona Margaret Hill, 67; card Mary Hill, 54). Got name: {nameClash}, age: {ageClash}.");

        var same = AiccSpChecks.Run("Medicine", Scenario("Margaret Hill", "67", "Mrs Margaret Hill", "67 years", "She has come about her repeat prescription.", []));
        var falseClash = same.Where(i => i.Severity == AiccSeverities.High && i.Anchor is "persona.name" or "persona.age").Select(i => i.Anchor).ToList();
        check(Group, "A persona that matches the candidate card raises no name or age finding", falseClash.Count == 0,
            $"Expected none (persona Margaret Hill, 67; card Mrs Margaret Hill, 67 years). Got: {(falseClash.Count == 0 ? "none" : string.Join(", ", falseClash))}.");

        // S-02: a safety topic and a stated dose need a clinical reviewer unless the review notes already list them.
        const string insulin = "She started insulin last month and injects 10 units at night.";
        var uncovered = AiccSpChecks.ClinicalReview(Parse(Scenario("Margaret Hill", "67", "", "", insulin, [])))
            .Where(i => i.Severity == AiccSeverities.High).Select(i => i.Explanation).ToList();
        var topicHit = uncovered.Any(e => e.Contains("'insulin'", StringComparison.Ordinal));
        var doseHit = uncovered.Any(e => e.Contains("'10 units'", StringComparison.Ordinal));
        check(Group, "Insulin and '10 units' without clinical review notes are high clinical-safety findings", topicHit && doseHit,
            $"Expected high findings for 'insulin' and '10 units' (default aicc.speaking.safety_topics). Got {uncovered.Count} high: insulin {topicHit}, 10 units {doseHit}.");

        var covered = AiccSpChecks.ClinicalReview(Parse(Scenario("Margaret Hill", "67", "", "", insulin,
                ["Insulin regimen of 10 units at night: clinical reviewer to confirm."])))
            .Count(i => i.Severity == AiccSeverities.High);
        check(Group, "The same lines listed in the clinical review notes raise no high finding", covered == 0,
            $"Expected 0 high clinical-safety findings when the notes name insulin and 10 units. Got {covered}.");

        // S-01: the three PDFs of one version.
        var long14 = Enumerable.Range(1, 14).Select(n => $"Fact {n}: she describes in some detail how her week has gone, what she has noticed and what she would like to ask about at this visit.").ToArray();
        var personaJson = Scenario("Margaret Hill", "67", "", "", insulin, ["Insulin regimen of 10 units at night: clinical reviewer to confirm."], long14);
        PdfRows(check, personaJson, "persona");

        var longBackground = string.Join(' ', Enumerable.Repeat("She explains her situation at length, with many details of her daily routine and her worries.", 45));
        PdfRows(check, Scenario("Margaret Hill", "67", "", "", longBackground, [], interlocutorBackground: longBackground), "one-page");

        // S-01: the Tutor Book prints the two cards only.
        try
        {
            var (asset, version) = Fixture(personaJson);
            var book = AiccSpPrintMapper.MapCards(asset, version);
            var text = JsonSupport.Serialize(book.Blocks);
            var cards = book.Blocks.Any(b => b.Text == "Candidate card") && book.Blocks.Any(b => b.Text == "Role-player card");
            var leaks = new[] { "Internal persona", "I have come about my tablets", "She lives alone since her husband died", "clinical reviewer to confirm" }
                .Where(t => text.Contains(t, StringComparison.Ordinal)).ToList();
            check(Group, "The Tutor Book prints the candidate and role-player cards only", cards && leaks.Count == 0,
                $"Expected both card headings and no persona, hidden fact or review note. Got cards: {cards}; persona text found: {(leaks.Count == 0 ? "none" : string.Join(" | ", leaks))}.");
        }
        catch (Exception ex)
        {
            check(Group, "The Tutor Book prints the candidate and role-player cards only", false, $"Mapping failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void PdfRows(Action<string, string, bool, string> check, string json, string which)
    {
        try
        {
            var (asset, version) = Fixture(json);
            var ctx = new AiccLibVersionContext(asset, version, null, []);
            var scenario = Parse(json);
            var pair = AiccSpCardTemplate.Render(scenario, AiccSpClinicalCore.Hash(json));
            var candidate = Pages(AiccOetPdf.SpeakingCandidate(scenario, pair.Candidate, ctx));
            var rolePlayer = Pages(AiccOetPdf.SpeakingInterlocutor(scenario, pair.Interlocutor, ctx));
            if (which == "one-page")
            {
                check(Group, "A long candidate card and role-player card each stay one A4 page", candidate.Count == 1 && rolePlayer.Count == 1,
                    $"Expected 1 page each for a background of about 750 words. Got candidate {candidate.Count}, role-player {rolePlayer.Count}.");
                return;
            }

            var personaBytes = AiccOetPdf.SpeakingPersona(scenario, pair.Interlocutor, ctx);
            var persona = Pages(personaBytes);
            var last = persona.Count == 0 ? "" : persona[^1];
            check(Group, "The persona PDF renders and its last page is the whole review-only box, never a lone fragment",
                personaBytes.Length > 0 && last.Contains("REVIEWONLY", StringComparison.Ordinal),
                $"Expected a non-empty PDF whose last page carries the 'REVIEW ONLY - clinical reviewer' heading. Got {personaBytes.Length} bytes, {persona.Count} page(s), heading on last page: {last.Contains("REVIEWONLY", StringComparison.Ordinal)}.");

            var id = "VersionID" + VersionId[..8];
            bool Has(IReadOnlyList<string> pages) => pages.Count > 0 && pages.All(p => p.Contains(id, StringComparison.Ordinal));
            check(Group, "The candidate card, role-player card and persona carry the same short version id", Has(candidate) && Has(rolePlayer) && Has(persona),
                $"Expected 'Version ID {VersionId[..8]}' on every page of all three. Got candidate {Has(candidate)}, role-player {Has(rolePlayer)}, persona {Has(persona)}.");
        }
        catch (Exception ex)
        {
            check(Group, which == "one-page" ? "A long candidate card and role-player card each stay one A4 page" : "The persona PDF renders and its last page is the whole review-only box, never a lone fragment",
                false, $"Rendering failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>The text of each page with all whitespace removed (PdfPig does not always keep the spaces between words).</summary>
    private static List<string> Pages(byte[] pdf)
    {
        using var doc = UglyToad.PdfPig.PdfDocument.Open(pdf);
        var pages = new List<string>();
        for (var n = 1; n <= doc.NumberOfPages; n++) pages.Add(string.Concat((doc.GetPage(n).Text ?? "").Where(c => !char.IsWhiteSpace(c))));
        return pages;
    }

    private static AiccSpScenario Parse(string json) => AiccSpParser.Parse(json).Scenario ?? throw new InvalidOperationException("The self-check fixture cannot be read.");

    private static (AiccAsset Asset, AiccAssetVersion Version) Fixture(string json)
        => (new AiccAsset { Id = "selfcheck-asset", Skill = AiccSkills.Speaking, AssetType = AiccSp.AssetType, Profession = "Medicine", Title = "Self-check scenario", CreatedBy = "self-check" },
            new AiccAssetVersion { Id = VersionId, AssetId = "selfcheck-asset", VersionNumber = 1, Status = AiccAssetStatuses.Approved, ContentJson = json, ContentHash = AiccHash.Sha256Hex(json), Author = "self-check" });

    private static string Scenario(
        string personaName, string personaAge, string cardName, string cardAge, string background, string[] reviewNotes, string[]? extraFacts = null,
        string interlocutorBackground = "You are a retired teacher who lives near the practice.")
    {
        var facts = new List<object>
        {
            new { id = "f1", fact = "She lives alone since her husband died last year.", disclosure = "open_question", trigger = "home situation", keywords = new[] { "lives alone" } },
        };
        var n = 1;
        foreach (var extra in extraFacts ?? []) facts.Add(new { id = "f" + ++n, fact = extra, disclosure = "specific_question", trigger = "topic " + n, keywords = Array.Empty<string>() });
        return JsonSupport.Serialize(new
        {
            cardType = "first_visit", profession = "Medicine", title = "Self-check scenario", setting = "GP practice", difficulty = "core",
            candidateCard = new
            {
                setting = "GP practice", candidateRole = "Doctor", patient = "A patient attending the practice", patientName = cardName, patientAge = cardAge, background,
                tasks = new[] { new { id = "t1", text = "Find out how she is managing at home" }, new { id = "t2", text = "Explain the plan" }, new { id = "t3", text = "Agree the next step" } },
            },
            interlocutorCard = new
            {
                background = interlocutorBackground,
                prompts = new[] { new { id = "p1", text = "Ask what happens next.", coversTaskIds = new[] { "t1", "t2", "t3" } } },
            },
            persona = new
            {
                patientOrRelative = "patient", name = personaName, age = personaAge, emotionalStance = "worried", communicationStyle = "chatty", healthLiteracy = "moderate",
                openingLine = "I have come about my tablets.", fears = new[] { "being a burden" }, resistancePoints = new[] { "does not like change" },
                softeningConditions = new[] { "when she feels listened to" }, expectedProgress = "She relaxes once she understands the plan.", ending = "She thanks the doctor.",
                safetyNet = "Come back if she feels unwell.",
            },
            hiddenFacts = facts,
            clinicalReviewNotes = reviewNotes,
            behaviour = new { prohibitedActions = new[] { "never name a diagnosis" }, examMode = new { noCoaching = true } },
        });
    }
}

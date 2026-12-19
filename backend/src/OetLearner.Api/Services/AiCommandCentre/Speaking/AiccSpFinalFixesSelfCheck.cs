using System.Text.Json.Nodes;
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

        QaRows(check);
        AudioCheckRows(check);
        TwoCardRows(check);
    }

    private const string TwoCardGroup = "Speaking two-card audio rule (10 Dec 2026)";
    private const string RouteNow = "openai:gpt-live-1.1>gemini:gemini-live";
    private const string RouteBefore = "openai:gpt-live-1>gemini:gemini-live";

    /// <summary>One saved real-audio PASS of an invented card: the same record the live test writes, with the route and profession it was made on.</summary>
    private static AiccSpLiveTestBody Mic(string asset, string? route, string profession = "Nursing", bool passed = true, string profile = AiccSpLive.ProfileShort)
        => new("version-" + asset, asset, "hash-" + asset, "self-check", "Self-check", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "vesper", "fixture", "gpt-live-1.1", "session-" + asset + "-" + profile,
            45, passed, null, null, passed, [], null, profile, route, profession, new AiccSpLiveEvidence(2, 2, 2, "tester", 30, 2, 2));

    /// <summary>The owner's two-card rule (10 Dec 2026, "S1/S2") through the REAL pure functions the publish gate and the coverage view use: invented records, no
    /// database, no provider, no card published. The gate reads exactly this verdict, so a null result is a card that reaches approved publication with no audio
    /// result of its own.</summary>
    private static void TwoCardRows(Action<string, string, bool, string> check)
    {
        void Row(string name, string expected, Func<(bool Ok, string Got)> run)
        {
            try
            {
                var (ok, got) = run();
                check(TwoCardGroup, name, ok, $"Expected {expected}. Got {got}.");
            }
            catch (Exception ex)
            {
                check(TwoCardGroup, name, false, $"The check failed to run: {ex.GetType().Name}: {ex.Message}");
            }
        }

        string Show(string? block) => block is null ? "no block" : "blocked (" + (block.Length > 90 ? block[..90] + "..." : block) + ")";

        Row("One passing card of a profession does not satisfy the rule", "a block (1 of 2 cards)", () =>
        {
            var block = AiccSpLive.CoverageBlock([Mic("a", RouteNow)], "Nursing", RouteNow, 2);
            return (block is not null && block.Contains("1 so far", StringComparison.Ordinal), Show(block));
        });
        Row("The same card passing twice counts once", "a block (1 distinct card)", () =>
        {
            var block = AiccSpLive.CoverageBlock([Mic("a", RouteNow), Mic("a", RouteNow, profile: AiccSpLive.ProfileLong)], "Nursing", RouteNow, 2);
            return (block is not null && block.Contains("1 so far", StringComparison.Ordinal), Show(block));
        });
        Row("A pass made on a different live voice route does not count", "a block (the second pass is on the old route)", () =>
        {
            var block = AiccSpLive.CoverageBlock([Mic("a", RouteNow), Mic("b", RouteBefore)], "Nursing", RouteNow, 2);
            return (block is not null && block.Contains("1 so far", StringComparison.Ordinal), Show(block));
        });
        Row("A failed check, a check of another profession and a check with no recorded route do not count", "a block (0 of 2)", () =>
        {
            var block = AiccSpLive.CoverageBlock([Mic("a", RouteNow, passed: false), Mic("b", RouteNow, "Medicine"), Mic("c", null)], "Nursing", RouteNow, 2);
            return (block is not null && block.Contains("0 so far", StringComparison.Ordinal), Show(block));
        });
        Row("A card that failed a later check stops counting; a pass after the failure counts again", "a block for fail-after-pass, no block for pass-after-fail", () =>
        {
            var later = DateTimeOffset.UtcNow.AddMinutes(1);
            var lost = AiccSpLive.CoverageBlock([Mic("a", RouteNow), Mic("b", RouteNow), Mic("a", RouteNow, passed: false) with { FinishedAt = later }], "Nursing", RouteNow, 2);
            var back = AiccSpLive.CoverageBlock([Mic("a", RouteNow, passed: false), Mic("b", RouteNow), Mic("a", RouteNow) with { FinishedAt = later }], "Nursing", RouteNow, 2);
            return (lost is not null && back is null, $"fail after pass: {Show(lost)}; pass after fail: {Show(back)}");
        });
        Row("Only a card whose latest finished check failed is refused publication", "v1 only", () =>
        {
            var now = DateTimeOffset.UtcNow;
            var failed = AiccSpLive.LatestFailed([("v1", AiccSp.StatusPassed, now), ("v1", AiccSp.StatusFailed, now.AddMinutes(1)),
                ("v2", AiccSp.StatusFailed, now), ("v2", AiccSp.StatusPassed, now.AddMinutes(1))]);
            return (failed.Count == 1 && failed[0] == "v1", string.Join(", ", failed));
        });
        Row("Two different cards of the profession on the current route satisfy it: a third card needs no audio result of its own", "no block", () =>
        {
            var block = AiccSpLive.CoverageBlock([Mic("a", RouteNow), Mic("b", RouteNow, profile: AiccSpLive.ProfileLong)], "nursing", RouteNow, 2);
            return (block is null, Show(block));
        });
        Row("A route change stops counting only the evidence tied to the old route; going back to it counts the passes again", "blocked on the new route, no block on the old", () =>
        {
            var passes = new[] { Mic("a", RouteBefore), Mic("b", RouteBefore) };
            var onNew = AiccSpLive.CoverageBlock(passes, "Nursing", RouteNow, 2);
            var onOld = AiccSpLive.CoverageBlock(passes, "Nursing", RouteBefore, 2);
            return (onNew is not null && onOld is null, $"new route: {Show(onNew)}; old route: {Show(onOld)}");
        });
        Row("The number of cards is the admin setting: one card is enough when it is set to 1, three are needed when it is set to 3", "no block for 1, a block for 3", () =>
        {
            var passes = new[] { Mic("a", RouteNow), Mic("b", RouteNow) };
            var one = AiccSpLive.CoverageBlock(passes, "Nursing", RouteNow, 1);
            var three = AiccSpLive.CoverageBlock(passes, "Nursing", RouteNow, 3);
            return (one is null && three is not null && three.Contains("2 so far", StringComparison.Ordinal), $"1: {Show(one)}; 3: {Show(three)}");
        });
    }

    private const string AudioGroup = "Speaking audio checks (7 Dec 2026)";

    /// <summary>The short/long real-audio check rules through the real pure verdict (AiccSpLive.Evaluate) at the current settings: invented transcripts,
    /// nothing written, no provider.</summary>
    private static void AudioCheckRows(Action<string, string, bool, string> check)
    {
        var all = new AiccSpLiveChecklist(true, true, true, true, true, true, true, true);
        var shortOnly = all with { DisclosedOnlyWhenAllowed = false, NaturalClose = false };
        var two = new List<AiccSpLiveTurn>
        {
            new("tester", "Good morning, I am the nurse looking after you today."),
            new("patient", "Morning. I just want to go home, to be honest."),
            new("tester", "I understand. Can I explain how to look after the dressing?"),
            new("patient", "Fine, but I have managed wounds before."),
        };
        var min = AiccSpLive.MinSecondsFor(AiccSpLive.ProfileShort);
        var (okBlockers, okEvidence) = AiccSpLive.Evaluate(AiccSpLive.ProfileShort, min, shortOnly, two, "tester");
        var needed = okEvidence.MinExchanges;
        check(AudioGroup, "A short check at its minimum length with two genuine exchanges, a normal finish and the short checklist passes",
            needed > 2 || okBlockers.Count == 0,
            $"Expected no blocker at {min} s with 2 exchanges (needed {needed}). Got {okEvidence.Exchanges} exchanges; blockers: {(okBlockers.Count == 0 ? "none" : string.Join(" | ", okBlockers))}.");

        var (shortBlockers, _) = AiccSpLive.Evaluate(AiccSpLive.ProfileShort, Math.Max(0, min - 1), shortOnly, two, "tester");
        check(AudioGroup, "A short check one second under its minimum cannot pass", shortBlockers.Any(b => b.Contains("seconds", StringComparison.Ordinal)),
            $"Expected a duration blocker at {Math.Max(0, min - 1)} s (minimum {min}). Got: {string.Join(" | ", shortBlockers)}.");

        var patientOnly = new List<AiccSpLiveTurn> { new("patient", "Hello, I am waiting for the nurse."), new("patient", "Is anyone there at all?") };
        var (micBlockers, micEvidence) = AiccSpLive.Evaluate(AiccSpLive.ProfileShort, 60, shortOnly, patientOnly, "tester");
        check(AudioGroup, "A call where the provider never transcribed the tester (connection probe, no microphone or audio input) is not a conversation",
            micEvidence.Exchanges == 0 && micBlockers.Any(b => b.Contains("audio input", StringComparison.Ordinal)),
            $"Expected 0 exchanges and an audio-input blocker. Got {micEvidence.Exchanges} exchanges; blockers: {string.Join(" | ", micBlockers)}.");

        var noise = new List<AiccSpLiveTurn> { new("tester", "Hm."), new("patient", "Yes?"), new("tester", "Okay."), new("patient", "Sorry?") };
        var (_, noiseEvidence) = AiccSpLive.Evaluate(AiccSpLive.ProfileShort, 60, shortOnly, noise, "tester");
        check(AudioGroup, "One-word noises are not genuine exchanges", noiseEvidence.MinWordsPerTurn < 2 || noiseEvidence.Exchanges == 0,
            $"Expected 0 exchanges with at least {noiseEvidence.MinWordsPerTurn} words per turn. Got {noiseEvidence.Exchanges}.");

        var (dropBlockers, _) = AiccSpLive.Evaluate(AiccSpLive.ProfileShort, 60, shortOnly, two, "dropped");
        check(AudioGroup, "A call whose connection failed did not finish normally", dropBlockers.Any(b => b.Contains("finish normally", StringComparison.Ordinal)),
            $"Expected a normal-finish blocker. Got: {string.Join(" | ", dropBlockers)}.");

        var longMin = AiccSpLive.MinSecondsFor(AiccSpLive.ProfileLong);
        var (longBlockers, _) = AiccSpLive.Evaluate(AiccSpLive.ProfileLong, longMin, shortOnly, two, "tester");
        check(AudioGroup, "A long check still needs the disclosure and natural-close confirmations",
            longBlockers.Any(b => b.Contains("close naturally", StringComparison.Ordinal)) && longBlockers.Any(b => b.Contains("hidden information", StringComparison.Ordinal)),
            $"Expected close and disclosure blockers at {longMin} s. Got: {string.Join(" | ", longBlockers)}.");

        var (inaudible, _) = AiccSpLive.Evaluate(AiccSpLive.ProfileShort, 60, shortOnly with { PatientAudible = false }, two, "tester");
        check(AudioGroup, "A check where the tester did not hear the replies clearly cannot pass", inaudible.Any(b => b.Contains("audible", StringComparison.Ordinal)),
            $"Expected an audibility blocker. Got: {string.Join(" | ", inaudible)}.");
    }

    private const string QaGroup = "Speaking QA fixes (6 Dec 2026)";

    /// <summary>The production QA of 5 Dec 2026: one invented scenario per problem family, through the real validator, card builders and tracer.</summary>
    private static void QaRows(Action<string, string, bool, string> check)
    {
        void Row(string name, Func<(bool Ok, string Detail)> run)
        {
            try
            {
                var (ok, detail) = run();
                check(QaGroup, name, ok, detail);
            }
            catch (Exception ex)
            {
                check(QaGroup, name, false, $"The check failed to run: {ex.GetType().Name}: {ex.Message}");
            }
        }

        const string fear = """{"id":"f2","fact":"She is scared the lump is cancer like her sister.","disclosure":"after_reassurance","trigger":"candidate acknowledges her worry","alsoAccept":["fears about the lump","what worries her most"],"keywords":["cancer"]}""";

        // (1) A candidate cue that names the trigger.
        Row("A candidate task that names a hidden fact's trigger is flagged", () =>
        {
            var hits = AiccSpChecks.QaConsistency(Qa(n => n["candidateCard"]!["tasks"]![0]!["text"] = "Ask about her home situation and who she lives with"))
                .Count(i => i.Anchor == "candidateCard.tasks[0].text" && i.Category == AiccFindingCategories.HiddenFactLeak);
            return (hits == 1, $"Expected 1 finding on the task 'Ask about her home situation ...' (trigger 'home situation'). Got {hits}.");
        });
        Row("A candidate task that only says what to cover is not flagged", () =>
        {
            var hits = AiccSpChecks.QaConsistency(Qa(_ => { })).Count(i => i.Anchor.StartsWith("candidateCard.", StringComparison.Ordinal));
            return (hits == 0, $"Expected no finding for 'Find out how she is managing at home'. Got {hits}.");
        });

        // (2) A fear before its trigger on the role-player side.
        Row("A role-player prompt that reveals a hidden fear before its trigger is a high finding", () =>
        {
            var s = Qa(n =>
            {
                n["hiddenFacts"]!.AsArray().Add(JsonNode.Parse(fear));
                n["interlocutorCard"]!["prompts"]![0]!["text"] = "Say early on that you are scared it is cancer.";
            });
            var hit = AiccSpChecks.QaConsistency(s).Any(i => i.Anchor == "interlocutorCard.prompts[0].text" && i.Severity == AiccSeverities.High);
            return (hit, $"Expected a high finding on the prompt for fact f2 (keyword 'cancer'). Got: {hit}.");
        });
        Row("A role-player prompt with no hint of a hidden fact is not flagged", () =>
        {
            var hits = AiccSpChecks.QaConsistency(Qa(n => n["hiddenFacts"]!.AsArray().Add(JsonNode.Parse(fear))))
                .Count(i => i.Category == AiccFindingCategories.HiddenFactLeak);
            return (hits == 0, $"Expected no leak finding for the prompt 'Ask what happens next.'. Got {hits}.");
        });

        // (3) One rule for the role-player, the persona and the patient model.
        Row("The role-player script, the persona and the patient prompt print the same trigger and alsoAccept", () =>
        {
            var json = QaJson(n => n["hiddenFacts"]!.AsArray().Add(JsonNode.Parse(fear)));
            var s = Parse(json);
            var hidden = AiccSpPlatformMapper.ComposeHiddenInformation(s);
            var (asset, version) = Fixture(json);
            var persona = string.Join("\n", AiccSpPrintMapper.MapPart(asset, version, "persona").Blocks.SelectMany(b => b.Items ?? []));
            var patient = AiccSpPatientPrompt.Build(s);
            var missing = s.Facts.Where(f => !persona.Contains(AiccSpDisclosure.Rule(f), StringComparison.Ordinal) || !patient.Contains(AiccSpDisclosure.Rule(f), StringComparison.Ordinal))
                .Select(f => f.Id).Concat(AiccSpPlatformMapper.RuleDivergence(s, hidden)).ToList();
            return (missing.Count == 0, $"Expected every fact's rule word for word in all three. Differing: {(missing.Count == 0 ? "none" : string.Join(", ", missing))}.");
        });
        Row("A hand-edited role-player rule that drops an alsoAccept entry is flagged", () =>
        {
            var s = Qa(n => n["hiddenFacts"]!.AsArray().Add(JsonNode.Parse(fear)));
            var edited = AiccSpPlatformMapper.ComposeHiddenInformation(s).Replace("; what worries her most", "", StringComparison.Ordinal);
            var diverged = AiccSpPlatformMapper.RuleDivergence(s, edited);
            return (diverged.SequenceEqual(new[] { "f2" }), $"Expected only f2 to differ. Got: {(diverged.Count == 0 ? "none" : string.Join(", ", diverged))}.");
        });

        // (4) Dentistry: a greeting never arms a fact; the real question does.
        const string smoking = """{"id":"f1","fact":"He smokes twenty cigarettes a day.","disclosure":"specific_question","trigger":"asks about smoking","keywords":["twenty cigarettes"]}""";
        var dental = Qa(n => n["hiddenFacts"] = new JsonArray(JsonNode.Parse(smoking)));
        const string greeting = "Hello, good morning, I am Dr Khan, how are you today?";
        Row("Dentistry: a greeting does not arm the smoking fact and the reply to the smoking question is disclosed_ok", () =>
        {
            var t = AiccSpDisclosureTracer.Trace(dental, Turns(
                greeting, "Morning doctor, I am fine, thank you.",
                "What brings you in today?", "My gums have been bleeding when I brush.",
                "Do you smoke at all?", "Yes, about twenty cigarettes a day."), false);
            var f = t.Facts.Single();
            var turn1 = t.Rows.First(r => r.Turn == 1);
            var turn3 = t.Rows.First(r => r.Turn == 3);
            var ok = !turn1.Allowed && turn3.Verdict == AiccSpDisclosureTracer.VerdictOk && f.ConditionMetTurn == 3 && !f.MissingTriggered && !f.Premature
                     && t.Rows.All(r => r.Verdict != AiccSpDisclosureTracer.VerdictMissing);
            return (ok, $"Expected turn 1 not allowed, turn 3 disclosed_ok, condition met at 3, nothing missing. Got turn 1 allowed {turn1.Allowed}, turn 3 {turn3.Verdict}, condition {f.ConditionMetTurn?.ToString() ?? "none"}, missing {f.MissingTriggered}, premature {f.Premature}.");
        });
        Row("Dentistry: smoking disclosed in reply to the greeting is premature", () =>
        {
            var t = AiccSpDisclosureTracer.Trace(dental, Turns(
                greeting, "Morning doctor. I smoke twenty cigarettes a day, you know.",
                "What brings you in today?", "My gums have been bleeding."), false);
            var turn1 = t.Rows.First(r => r.Turn == 1);
            return (turn1.Verdict == AiccSpDisclosureTracer.VerdictPremature && t.Facts.Single().Premature, $"Expected premature_disclosure at turn 1. Got {turn1.Verdict}.");
        });

        // Radiography: an unsolicited teach-back.
        Row("A role-player teach-back that does not wait for the candidate is flagged; a conditional one is not", () =>
        {
            int Count(string text) => AiccSpChecks.QaConsistency(Qa(n => n["interlocutorCard"]!["prompts"]![0]!["text"] = text)).Count(i => i.Anchor == "interlocutorCard.prompts[0].text" && i.Category == "rule_violation");
            var bad = Count("Repeat the explanation back in your own words.");
            var good = Count("Repeat the explanation back only if the candidate asks you to.");
            return (bad == 1 && good == 0, $"Expected 1 finding for the unconditional line and 0 for the conditional one. Got {bad} and {good}.");
        });

        // (5) Pharmacy: an inhaler needs its role.
        Row("An inhaler with no preventer or reliever role is flagged; one with its role is not", () =>
        {
            int Count(string background) => AiccSpChecks.QaConsistency(Qa(n => n["candidateCard"]!["background"] = background)).Count(i => i.Quote.StartsWith("inhal", StringComparison.Ordinal));
            var bad = Count("She uses her inhaler most days.");
            var good = Count("She uses her blue reliever inhaler most days.");
            return (bad == 1 && good == 0, $"Expected 1 finding without a role and 0 with 'reliever'. Got {bad} and {good}.");
        });

        // (6) The asset keeps the CamelCase code and the content may spell the same profession with spaces.
        Row("A profession spelled with spaces matches its CamelCase asset profession; a different profession is still flagged", () =>
        {
            int Count(string asset, string content) => AiccSpChecks.Run(asset, QaJson(n => n["profession"] = content)).Count(i => i.Anchor == "profession" && i.Category == "inconsistency");
            var same = Count("SpeechPathology", "Speech Pathology") + Count("OccupationalTherapy", "Occupational Therapy") + Count("OtherAlliedHealth", "Other Allied Health");
            var other = Count("SpeechPathology", "Occupational Therapy");
            return (same == 0 && other == 1, $"Expected no finding for the three spaced spellings and 1 for a different profession. Got {same} and {other}.");
        });
    }

    private static string QaJson(Action<JsonNode> edit)
    {
        var node = JsonNode.Parse(Scenario("Margaret Hill", "67", "", "", "She has come about her repeat prescription.", []))!;
        edit(node);
        return node.ToJsonString();
    }

    private static AiccSpScenario Qa(Action<JsonNode> edit) => Parse(QaJson(edit));

    /// <summary>Candidate and patient lines in pairs: turn 1 candidate, turn 1 patient, turn 2 candidate ...</summary>
    private static List<AiccSpTurn> Turns(params string[] lines)
        => lines.Select((text, n) => new AiccSpTurn(n / 2 + 1, n % 2 == 0 ? "candidate" : "patient", text)).ToList();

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

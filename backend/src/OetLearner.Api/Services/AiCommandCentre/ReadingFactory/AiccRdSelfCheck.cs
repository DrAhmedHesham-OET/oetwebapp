using System.Text.Json.Nodes;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre.ReadingFactory;

/// <summary>
/// Planted-error proof for the factory checks (owner brief for the Reading and Listening factories, section 12), shown in the Command Centre
/// self-check. Invented papers go through the real automatic checks: a sound paper must raise nothing, each planted fault must block approval,
/// and each answer pattern must be listed without blocking. Nothing is written and no model is called.
/// </summary>
public static class AiccRdSelfCheck
{
    private const string Reading = "Factory planted errors (Reading)";
    private const string Listening = "Factory planted errors (Listening)";

    public static void Run(Action<string, string, bool, string> check)
    {
        var validator = new AiccRdValidator();
        IReadOnlyList<AiccValidationIssue> Issues(JsonObject paper) => validator.Validate(new AiccAsset(), paper.ToJsonString());
        static string Describe(IReadOnlyList<AiccValidationIssue> found)
            => found.Count == 0 ? "no finding" : string.Join("; ", found.Select(i => i.Severity + " " + i.Anchor));

        void Clean(string group, JsonObject paper)
        {
            // Answer-pattern notes depend on the admin's thresholds and never block; only a blocking finding here is a false alarm.
            var found = Issues(paper);
            check(group, "A sound paper is not blocked", found.All(i => i.Severity == AiccSeverities.Low), Describe(found));
        }

        void Blocks(string group, string name, JsonObject paper)
        {
            var found = Issues(paper);
            check(group, name, found.Any(i => i.Severity == AiccSeverities.High), Describe(found));
        }

        void Noted(string name, string pattern, JsonObject paper)
        {
            var found = Issues(paper);
            check(Reading, name, found.Any(i => i.Anchor == pattern) && found.All(i => i.Severity == AiccSeverities.Low), Describe(found));
        }

        check(Reading, "A saved draft with no part letter takes it from its questions",
            AiccRdStepBase.PartOf(PartB()).Letter == "B", AiccRdStepBase.PartOf(PartB()).Letter);
        var mislabelled = PartB();
        mislabelled["title"] = "Reading Part A: Notices";
        check(Reading, "A title saved with the wrong part letter prints the right one",
            AiccRdReport.Heading(mislabelled) == "Reading Part B: Notices", AiccRdReport.Heading(mislabelled) ?? "no title");
        Clean(Reading, PartB());
        var wrongSource = PartB();
        Item(wrongSource, 1)["text_ref"] = "B-1";
        Blocks(Reading, "A matching quote in the wrong extract blocks approval", wrongSource);

        var duplicate = PartB();
        Revised(duplicate, 1)["stem"] = Revised(duplicate, 0)["stem"]!.DeepClone();
        Blocks(Reading, "Repeating a question with shuffled options blocks approval", duplicate);
        var blank = PartB();
        Revised(blank, 0)["options"]!["C"] = " ";
        Blocks(Reading, "An empty distractor blocks approval", blank);

        var paper = PartB();
        Revised(paper, 0).Remove("key");
        Blocks(Reading, "A missing key blocks approval", paper);

        paper = PartB();
        Revised(paper, 0)["key"] = "D";
        Blocks(Reading, "A key that is not one of the options blocks approval", paper);

        paper = PartB();
        Item(paper, 0)["evidence"] = new JsonObject { ["quote"] = "words that are not in the extract" };
        Blocks(Reading, "An evidence quote that is not in its text blocks approval", paper);

        paper = PartB();
        Item(paper, 1)["number"] = 1;
        Blocks(Reading, "A repeated question number blocks approval", paper);

        paper = PartB();
        ((JsonObject)Revised(paper, 0)["options"]!).Remove("C");
        Blocks(Reading, "A question with too few options blocks approval", paper);

        paper = PartB();
        ((JsonArray)paper["texts"]!).RemoveAt(5);
        Blocks(Reading, "A missing extract blocks approval", paper);

        paper = PartB();
        Revised(paper, 0)["stem"] = "Why is AI used on this ward?";
        Blocks(Reading, "A banned word in candidate text blocks approval", paper);

        Noted("The same key letter every time is listed for the editor", "key_letter_pattern", PartB("AAAAAA"));
        Noted("A key that is always the longest option is listed for the editor", "option_tells", PartB(longKey: true));

        paper = PartB();
        Revised(paper, 0)["stem"] = "Which of these is NOT allowed?";
        Noted("A negative stem is listed for the editor", "negative_stems", paper);

        Clean(Listening, PartC());
        var titleOnly = PartC();
        Item(titleOnly, 0)["evidence"] = new JsonObject { ["quote"] = "Presentation 1" };
        Blocks(Listening, "A title cannot stand in for spoken evidence", titleOnly);
        var speakerOnly = PartC();
        Item(speakerOnly, 0)["evidence"] = new JsonObject { ["quote"] = "Dr Lee" };
        Blocks(Listening, "A speaker label cannot stand in for spoken evidence", speakerOnly);
        var repeated = AiccRdPatterns.PaperAlerts(PartB(), PartC(), [PartB("ABCAAC")]);
        var repeatedPart = PartC();
        for (var i = 0; i < 6; i++) Revised(repeatedPart, i + 6)["key"] = Revised(repeatedPart, i)["key"]!.DeepClone();
        check(Listening, "Repeated answers within a part need editorial review",
            AiccRdPatterns.PaperAlerts(PartB(), repeatedPart, []).Any(a => a.Contains("repeat the answer sequence", StringComparison.Ordinal)),
            "The second extract repeats the first sequence");
        var disputed = Item(PartB(), 0);
        disputed["gs"] = new JsonObject { ["solves"] = new JsonArray(
            new JsonObject { ["answer"] = "B", ["agrees"] = true }, null,
            new JsonObject { ["answer"] = "A", ["agrees"] = false }) };
        var summary = AiccRdReport.SolveSummary(disputed);
        check(Reading, "A missing response and a later dispute both remain visible",
            summary.Contains("No valid response") && summary.Contains("does not agree")
            && AiccRdReport.ReviewChecks([disputed]).Solver.Result == AiccRdReport.Hold, summary);
        var decision = new AiccDifficultyReview(true, true, true, true, "Example reference");
        check(Reading, "A shifted answer sequence needs a separate editorial review",
            repeated.Any(a => a.Contains("share an answer sequence", StringComparison.Ordinal))
            && !AiccRdPaperGate.PatternsReviewed(decision, repeated)
            && !AiccRdPaperGate.PatternsReviewed(decision with { PatternAlerts = repeated, PatternEvidence = "Old review" }, []),
            "Shifted sequence in a second paper");

        var note = new JsonObject { ["revised"] = new JsonObject { ["heading"] = "Visit on Tuesday", ["stem"] = "Day of visit ____", ["key"] = "Tuesday" } };
        check(Listening, "A heading that gives away the answer is flagged", AiccRdReport.PrintedInStem(note), "Note heading");
        var incomplete = Item(PartB(), 0);
        incomplete["rationale"] = "The notice gives this instruction.";
        incomplete["distractors"] = new JsonObject { ["A"] = new JsonObject { ["attraction"] = "Mentioned.", ["failure"] = "Cancelled." } };
        check(Reading, "A missing wrong answer explanation puts the question on hold", !AiccRdReport.Explained(incomplete, AiccRdPart.B), "Missing explanation");

        paper = PartC();
        var first = Item(paper, 0)["evidence"]!.DeepClone();
        Item(paper, 0)["evidence"] = Item(paper, 1)["evidence"]!.DeepClone();
        Item(paper, 1)["evidence"] = first;
        Blocks(Listening, "An answer heard before the one asked ahead of it blocks approval", paper);

        // Two turns too long to share one request, in two extracts: a sample voices only the first turn of the one it names.
        var turn = "A: " + new string('x', TunableConfig.Tunables.AiccListeningAudioSectionChars.Value * 3 / 4);
        var long2 = new JsonObject { ["texts"] = new JsonArray(
            new JsonObject { ["id"] = "C-1", ["body"] = turn + "\n" + turn }, new JsonObject { ["id"] = "C-2", ["body"] = turn }) };
        AiccRdAudioPart[] audio = [new("C", "v", "sha", long2)];
        AiccRdAudioPlan Sheet(bool sample) => new() { Sample = sample, Voices = new() { ["A"] = "voice" }, Timeline = [new("extract", null, "C-1", 0)] };
        var sampled = AiccRdAudioLayout.Build(Sheet(true), audio);
        var whole = AiccRdAudioLayout.Build(Sheet(false), audio);
        check(Listening, "An approval sample voices only the first request of each extract it names; the full programme needs every extract",
            sampled.Issues.Count == 0 && sampled.Segments.Count == 1 && whole.Segments.Count == 2 && whole.Issues.Count == 1,
            $"{sampled.Segments.Count} sample turns, {sampled.Issues.Count} issues; full {whole.Segments.Count} turns, {whole.Issues.Count} issues");

        // What the loader hands the platform: wrong-option notes and categories from either shape the writer uses, and the cue in ms.
        var wrong = Item(PartC(), 0);
        wrong["distractors"] = new JsonObject
        {
            ["B"] = new JsonObject { ["attraction"] = "Named.", ["failure"] = "Ruled out.", ["category"] = "Reused_Keyword" },
            ["C"] = "Never said.",
        };
        var loaded = AiccRdDraftPaperService.Question(wrong, false, (1200, 3400));
        check(Listening, "Wrong-option notes, categories and answer timings reach the platform paper",
            loaded.OptionDistractorWhy is [null, "Named. Ruled out.", "Never said."] && loaded.OptionDistractorCategory is [null, "reused_keyword", null]
                && loaded is { TranscriptEvidenceStartMs: 1200, TranscriptEvidenceEndMs: 3400 },
            string.Join(" | ", loaded.OptionDistractorWhy ?? []) + " / " + string.Join(" | ", loaded.OptionDistractorCategory ?? []));
    }

    private static JsonObject Item(JsonObject paper, int index) => (JsonObject)((JsonArray)paper["items"]!)[index]!;

    private static JsonObject Revised(JsonObject paper, int index) => (JsonObject)Item(paper, index)["revised"]!;

    private static JsonObject PartB(string keys = "BCAACB", bool longKey = false)
    {
        var texts = new JsonArray();
        var items = new JsonArray();
        for (var i = 1; i <= 6; i++)
        {
            texts.Add((JsonNode)new JsonObject
            {
                ["id"] = "B-" + i, ["title"] = "Extract " + i,
                ["body"] = $"Ward {i} staff label every sample at the bedside. Unlabelled tubes are thrown away.",
            });
            items.Add((JsonNode)Question("B", i, "B-" + i, keys[i - 1], "label every sample", longKey));
        }

        return new JsonObject { ["skill"] = AiccSkills.Reading, ["texts"] = texts, ["items"] = items };
    }

    private static JsonObject PartC()
    {
        string[][] points = [["alpha", "bravo", "charlie", "delta", "echo", "foxtrot"], ["golf", "hotel", "india", "juliet", "kilo", "lima"]];
        const string keys = "BCAACBCACCAB";
        var texts = new JsonArray();
        var items = new JsonArray();
        for (var t = 0; t < points.Length; t++)
        {
            var id = "C-" + (t + 1);
            texts.Add((JsonNode)new JsonObject
            {
                ["id"] = id, ["title"] = "Presentation " + (t + 1),
                ["body"] = string.Join('\n', points[t].Select(p => $"Dr Lee: The next point is {p}.")),
            });
            for (var i = 0; i < 6; i++)
            {
                var index = (t * 6) + i;
                items.Add((JsonNode)Question("C", 31 + index, id, keys[index], "point is " + points[t][i], longKey: false));
            }
        }

        return new JsonObject { ["skill"] = AiccSkills.Listening, ["texts"] = texts, ["items"] = items };
    }

    /// <summary>A three-option question whose key is neither the longest nor the shortest option, unless the longest is what is being planted.</summary>
    private static JsonObject Question(string part, int number, string textRef, char key, string quote, bool longKey)
    {
        var right = longKey ? "send a written summary to each registrar on the rota" : "phone the duty doctor";
        var wrong = new Queue<string>(new[] { "call a porter", longKey ? "phone the duty doctor" : "send an email to the registrar" });
        var options = new JsonObject();
        foreach (var letter in "ABC") options[letter.ToString()] = letter == key ? right : wrong.Dequeue();
        return new JsonObject
        {
            ["id"] = "q" + number, ["part"] = part, ["number"] = number, ["type"] = "MultipleChoice3", ["text_ref"] = textRef,
            ["revised"] = new JsonObject { ["stem"] = $"What should happen next in case {number}?", ["key"] = key.ToString(), ["options"] = options },
            ["evidence"] = new JsonObject { ["quote"] = quote },
        };
    }
}

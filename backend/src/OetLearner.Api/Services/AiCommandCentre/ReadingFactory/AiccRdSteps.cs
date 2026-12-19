using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiCommandCentre.Writing;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;
using static OetLearner.Api.Services.AiCommandCentre.ReadingFactory.AiccRdText;

namespace OetLearner.Api.Services.AiCommandCentre.ReadingFactory;

/// <summary>Which model writes and which one solves. The writer is the pinned bundle; the solver must be a different model family and never Claude.</summary>
public static class AiccRdModels
{
    public static string Family(string provider)
        => provider.Contains("claude", StringComparison.OrdinalIgnoreCase) || provider.Contains("anthropic", StringComparison.OrdinalIgnoreCase)
            ? "claude"
            : provider.Trim().ToLowerInvariant();

    public static AiccWrModelConfig Writer(AiccReleaseBundle bundle)
        => AiccWrStepSupport.ConfigOf(bundle)
           ?? throw ApiException.Conflict("aicc_bundle_no_model",
               "The pinned bundle does not name a provider and a model. Create a new bundle whose model configuration is {\"provider\":\"...\",\"model\":\"...\",\"reasoningEffort\":\"...\"}.");

    public static AiccWrModelConfig Solver(string writerProvider)
    {
        var provider = Tunables.AiccReadingSolverProvider.Value.Trim();
        if (Family(provider) == "claude" || Family(provider) == Family(writerProvider))
            throw ApiException.Conflict("aicc_rd_solver_family",
                $"The no-key solver '{provider}' must be a different model family from the writer and must not be a Claude provider. Change 'Reading and Listening factories: provider of the no-key solver' on the Tunables page.");
        return new AiccWrModelConfig(provider, Tunables.AiccReadingSolverModel.Value.Trim(), null);
    }
}

/// <summary>Common behaviour of the Part A steps: the source pack is loaded from private storage for every step, a refusal is a plain non-retryable
/// failure, and an unreadable model reply is asked for once more and then reported.</summary>
public abstract class AiccRdStepBase(IAiccRdSourceService source, IAiccModelCaller caller) : IAiccStepHandler
{
    public abstract string StepName { get; }

    public async Task<AiccStepResult> ExecuteAsync(AiccStepContext context, CancellationToken ct)
    {
        var skill = AiccSkills.Reading;
        try
        {
            skill = PartOf(State(context)).Skill;
            return await RunAsync(context, await source.LoadAsync(skill, ct), ct);
        }
        catch (ApiException ex)
        {
            return new AiccStepResult(false, null, ex.Message, Retryable: ex.Retryable);
        }
        catch (Exception ex) when (ex is RulebookNotFoundException or PromptNotGroundedException)
        {
            return new AiccStepResult(false, null, $"No platform {AiccRd.Name(skill)} rulebook can ground this call: {ex.Message}", Retryable: false);
        }
    }

    protected abstract Task<AiccStepResult> RunAsync(AiccStepContext ctx, AiccRdPack pack, CancellationToken ct);

    /// <summary>Everything the job knows so far: the previous step's output, else the job input.</summary>
    protected static JsonObject State(AiccStepContext ctx)
        => JsonNode.Parse(ctx.PreviousOutputJson ?? ctx.Job.InputJson) as JsonObject
           ?? throw ApiException.Conflict("aicc_step_state_missing", "The job's earlier result cannot be read.");

    /// <summary>The part of a writing prompt that is the same on every call (cached where the provider can).</summary>
    protected static string RulebookPrefix(AiccRdPack pack)
        => "RULEBOOK\n" + pack.Rulebook + "\n\nPRECEDENCE\n" + pack[AiccRdFiles.Precedence] + "\n\n";

    protected async Task<T> AskAsync<T>(AiccStepContext ctx, string purpose, string role, AiccWrModelConfig cfg, string prompt, string schema,
        int? cachePrefix, Func<AiccModelCallResult, T?> read, CancellationToken ct) where T : class
    {
        // Every reply is checked against this schema, so the model has to be shown it.
        prompt += "\n\nIO SCHEMA of the JSON asked for above (every name under \"required\" must be present; a schema of type array describes the answers list)\n" + schema;
        var received = "no JSON object";
        for (var call = 1; call <= 2; call++)
        {
            // Unique per run, attempt and call: the gateway refuses a repeated (resource, version), so a retried or resumed step must not reuse one.
            var reply = await caller.CallAsync(new AiccModelCallRequest(purpose, ctx.Job.AgentId, PartOf(State(ctx)).Skill, null, null, null, role,
                cfg.Provider, cfg.Model, cfg.Effort, prompt, ctx.Job.CreatedBy, $"rd:{ctx.Job.Id}:{role}", ctx.Job.Id, ctx.Step.Id,
                CallNumber: ctx.Job.Version * 100 + ctx.Step.AttemptCount * 10 + call, UserCachePrefixChars: cachePrefix,
                MaxOutputTokens: Tunables.AiccReadingMaxOutputTokens.Value), ct);
            if (read(reply) is { } value) return value;
            // Field names only, so the admin can see what was wrong without the content.
            if (ParseObject(reply.Completion) is { } got)
                received = "fields " + string.Join(", ", got.Select(p => p.Key).Take(8))
                           + (MissingRequired(got, schema) is { Count: > 0 } missing ? "; missing " + string.Join(", ", missing.Take(4)) : "");
        }

        throw ApiException.Conflict("aicc_rd_unreadable", $"The {role} reply was not the expected JSON, also after one retry (received: {received}). Resume the job to try again.");
    }

    /// <summary>A reply that skips or renames a question id would otherwise be read as "not guessed".</summary>
    protected static bool AnswersEvery(JsonArray answers, JsonArray questions)
    {
        var expected = Objects(questions).Select(q => Str(q, "id")).ToHashSet(StringComparer.Ordinal);
        return questions.Count == expected.Count && answers.Count == expected.Count
            && answers.All(answer => Str(answer, "id") is { Length: > 0 } id && expected.Remove(id));
    }

    // A hand-corrected draft sent for re-checking can arrive without "part"; its questions still say which part it is.
    protected internal static AiccRdPart PartOf(JsonObject state)
        => AiccRdPart.Of(Str(state, "part") ?? Str(Objects(state["items"]).FirstOrDefault(), "part"), Str(state, "skill"));

    /// <param name="labels">Passage labels by id, for the parts whose questions are printed under their own text. Never given for Part A,
    /// where the text is the answer.</param>
    protected static JsonObject Question(JsonObject item, IReadOnlyDictionary<string, string>? labels = null)
    {
        var question = new JsonObject
        {
            ["id"] = Str(item, "id"),
            ["number"] = Int(item, "number"),
            ["type"] = Str(item, "type"),
            ["stem"] = Str(item["revised"], "stem"),
            ["options"] = (item["revised"] as JsonObject)?["options"]?.DeepClone(),
        };
        if (labels is not null && labels.TryGetValue(Str(item, "text_ref") ?? "", out var label)) question["text"] = label;
        // A note-completion line is printed under its heading.
        if ((item["revised"] as JsonObject)?["heading"] is { } heading) question["heading"] = heading.DeepClone();
        return question;
    }
}

// rd.plan: the writer model turns the owner's topic commission into a blueprint a person accepts

public sealed class AiccRdPlanStep(IAiccRdSourceService source, IAiccModelCaller caller, LearnerDbContext db) : AiccRdStepBase(source, caller)
{
    public override string StepName => AiccRd.StepPlan;

    protected override async Task<AiccStepResult> RunAsync(AiccStepContext ctx, AiccRdPack pack, CancellationToken ct)
    {
        var commission = State(ctx);
        var part = PartOf(commission);
        var typePrefix = AiccRd.TypePrefix(part.Skill);
        var registers = await db.AiccAssets.AsNoTracking().Where(a => a.AssetType.StartsWith(typePrefix))
            .OrderByDescending(a => a.CreatedAt).Take(200).Select(a => new { a.Title, a.Topic }).ToListAsync(ct);
        var prefix = RulebookPrefix(pack);
        var prompt = prefix
                     + PromptBody(pack[AiccRdFiles.PlannerPrompt])
                         .Replace("{COMMISSION}", commission.ToJsonString())
                         .Replace("{REGISTERS}", JsonSupport.Serialize(registers))
                     + $"\n\nThis run builds Part {part.Letter} only: {part.Shape}. Plan only Part {part.Letter}: give blueprint.{part.BlueprintKey} with word_range and per_text_range as two numbers each and item_mix "
                     + $"as a count per item type ({part.ChoiceType ?? (part.Listening ? AiccRd.Gap : "MatchingTextReference, ShortAnswer, SentenceCompletion")}), "
                     + $"and a source plan for the Part {part.Letter} {(part.Listening ? "scripts" : "texts")}.";

        var plan = await AskAsync(ctx, AiccPurposes.Generation, "rd_planner", AiccRdModels.Writer(ctx.Bundle), prompt, pack[AiccRdFiles.PlannerIo], prefix.Length, reply =>
            ParseObject(reply.Completion) is { } o
            && MissingRequired(o, pack[AiccRdFiles.PlannerIo]).Count == 0
            && AiccRdBlueprint.Usable(o["blueprint"], part) ? o : null, ct);

        var paperId = Str(commission, "paperId") is { Length: > 0 } given ? given : Str(plan["blueprint"], "paper_id");
        if (string.IsNullOrWhiteSpace(paperId)) paperId = $"{part.SkillName.ToUpperInvariant()}-{part.Letter}-" + ctx.Job.Id[..Math.Min(8, ctx.Job.Id.Length)];
        var planned = new JsonObject
        {
            ["part"] = part.Letter,
            ["topic"] = Str(commission, "topic"),
            ["paperId"] = paperId.Length > 40 ? paperId[..40] : paperId,
            ["blueprint"] = plan["blueprint"]?.DeepClone(),
            ["sourcePlan"] = plan["source_plan"]?.DeepClone(),
            ["clashesChecked"] = plan["clashes_checked"]?.DeepClone(),
        };
        if (part.Listening) planned["skill"] = part.Skill;
        var body = planned.ToJsonString();

        var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Kind == AiccRd.DocBlueprint && d.RefId == ctx.Job.Id, ct);
        if (doc is null)
        {
            doc = new AiccDocument { Id = Guid.NewGuid().ToString("N"), Kind = AiccRd.DocBlueprint, RefId = ctx.Job.Id, CreatedBy = ctx.Job.CreatedBy, CreatedAt = DateTimeOffset.UtcNow };
            db.AiccDocuments.Add(doc);
        }

        doc.Status = "proposed";
        doc.BodyJson = body;
        doc.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return new AiccStepResult(true, body);
    }
}

// rd.passages: the part's texts; the code assigns ids and counts words

public sealed class AiccRdPassagesStep(IAiccRdSourceService source, IAiccModelCaller caller) : AiccRdStepBase(source, caller)
{
    public override string StepName => AiccRd.StepPassages;

    protected override async Task<AiccStepResult> RunAsync(AiccStepContext ctx, AiccRdPack pack, CancellationToken ct)
    {
        var state = State(ctx);
        var part = PartOf(state);
        var prefix = RulebookPrefix(pack);
        var prompt = prefix
                     + PromptBody(pack[AiccRdFiles.PassagePrompt])
                         .Replace("{BLUEPRINT}", state["blueprint"]?.ToJsonString() ?? "{}")
                         .Replace("{SOURCE_PLAN}", state["sourcePlan"]?.ToJsonString() ?? "[]")
                     + $"\n\nThis run builds Part {part.Letter} only. Return exactly {part.TextKeys.Count} passages with part \"{part.Letter}\", labelled {part.TextLabel(0)} to {part.TextLabel(part.TextKeys.Count - 1)}."
                     + (part.Listening ? " Each passage is the script of one recording: its body holds one speaker turn per line, written as 'Speaker: words'." : "");

        var written = await AskAsync(ctx, AiccPurposes.Generation, "rd_passage_writer", AiccRdModels.Writer(ctx.Bundle), prompt, pack[AiccRdFiles.PassageIo], prefix.Length, reply =>
        {
            if (ParseObject(reply.Completion) is not { } o || MissingRequired(o, pack[AiccRdFiles.PassageIo]).Count > 0) return null;
            var own = Objects(o["passages"]).Where(p => Str(p, "part") is null || Str(p, "part") == part.Letter).OrderBy(p => Str(p, "label"), StringComparer.OrdinalIgnoreCase).ToList();
            return own.Count == part.TextKeys.Count && own.All(p => !string.IsNullOrWhiteSpace(Str(p, "title")) && !string.IsNullOrWhiteSpace(Str(p, "body"))) ? own : null;
        }, ct);

        var passages = new JsonArray();
        for (var i = 0; i < written.Count; i++)
        {
            var p = written[i];
            passages.Add(new JsonObject
            {
                ["id"] = $"{part.Letter}-{part.TextKeys[i]}",
                ["part"] = part.Letter,
                ["label"] = part.TextLabel(i),
                ["title"] = Str(p, "title"),
                ["body"] = Str(p, "body"),
                ["word_count"] = CountWords(Str(p, "title"), Str(p, "body")),
                ["gs"] = new JsonObject
                {
                    ["status"] = "DRAFT",
                    ["document_type"] = Str(p, "document_type"),
                    ["clinical_claims"] = p["clinical_claims"]?.DeepClone(),
                    ["scenario_tags"] = p["scenario_tags"]?.DeepClone(),
                    ["argument_tags"] = p["argument_tags"]?.DeepClone(),
                },
            });
        }

        state["passages"] = passages;
        return new AiccStepResult(true, state.ToJsonString());
    }
}

// rd.items: the questions, keys and evidence quotes; the code keeps the key

public sealed class AiccRdItemsStep(IAiccRdSourceService source, IAiccModelCaller caller, LearnerDbContext db) : AiccRdStepBase(source, caller)
{
    public override string StepName => AiccRd.StepItems;

    protected override async Task<AiccStepResult> RunAsync(AiccStepContext ctx, AiccRdPack pack, CancellationToken ct)
    {
        var state = State(ctx);
        var part = PartOf(state);
        var texts = Objects(state["passages"])
            .Select(p => new JsonObject { ["id"] = Str(p, "id"), ["label"] = Str(p, "label"), ["title"] = Str(p, "title"), ["body"] = Str(p, "body") }).ToList();
        var prefix = RulebookPrefix(pack) + "RUBRIC\n" + pack[AiccRdFiles.Rubric] + "\n\nLABELLED EXAMPLES\n" + pack[AiccRdFiles.Exemplars] + "\n\n";

        // Long parts use one call per text. Keep completed batches on the step across interruptions and retries.
        var batches = part.PerText > 0
            ? texts.Select((t, i) => (Texts: new[] { t }, First: part.FirstNumber + i * part.PerText, Count: part.PerText, Role: $"rd_item_writer_{i + 1}")).ToList()
            : new[] { (Texts: texts.ToArray(), First: part.FirstNumber, Count: part.Items, Role: "rd_item_writer") }.ToList();

        var paperId = Str(state, "paperId") ?? part.SkillName.ToUpperInvariant() + "-" + part.Letter;
        var items = new JsonArray();
        var checkpoint = ctx.Step.OutputJson is null ? new JsonObject() : JsonNode.Parse(ctx.Step.OutputJson)!.AsObject();
        foreach (var batch in batches)
        {
            var passages = new JsonArray(batch.Texts.Select(t => (JsonNode?)t.DeepClone()).ToArray());
            var prompt = prefix
                         + PromptBody(pack[AiccRdFiles.ItemPrompt])
                             .Replace("{PASSAGES}", passages.ToJsonString())
                             .Replace("{BLUEPRINT}", state["blueprint"]?.ToJsonString() ?? "{}")
                             .Replace("{RUBRIC}", "(given above under RUBRIC)")
                             .Replace("{EXEMPLARS}", "(given above under LABELLED EXAMPLES)")
                         + ItemBrief(part, batch.First, batch.Count)
                         + "\nReturn one complete JSON object with an items array. Start with {\"items\":[ and end with ]}. "
                         + "Do not emit examples, separate objects or commentary. Make all options similar in register, specificity, "
                         + "length and grammatical fit. Check that no other question, common knowledge or distinctive wording gives away the answer.";

            var fingerprint = AiccHash.Sha256Hex(prompt + pack[AiccRdFiles.ItemIo]);
            if (checkpoint[batch.Role] is JsonObject saved)
            {
                if (Str(saved, "fingerprint") != fingerprint || saved["items"] is not JsonArray prior || prior.Count != batch.Count)
                    throw ApiException.Conflict("aicc_rd_batch_changed", "The saved questions no longer match the writing instructions. Review the source pack before resuming.");
                foreach (var item in prior) items.Add(item!.DeepClone());
                continue;
            }

            var written = await AskAsync(ctx, AiccPurposes.Generation, batch.Role, AiccRdModels.Writer(ctx.Bundle), prompt, pack[AiccRdFiles.ItemIo], prefix.Length, reply =>
            {
                if (ParseObject(reply.Completion) is not { } o || MissingRequired(o, pack[AiccRdFiles.ItemIo]).Count > 0) return null;
                var own = Objects(o["items"]).Where(i => Str(i, "part") is null || Str(i, "part") == part.Letter).OrderBy(i => Int(i, "number")).ToList();
                // Numbers must be distinct: they become the item ids the solver answers by.
                if (own.Count == 0 || own.Any(i => Int(i, "number") is null || string.IsNullOrWhiteSpace(Str(i["revised"], "stem")) || string.IsNullOrWhiteSpace(Str(i["revised"], "key")))
                    || own.Select(i => Int(i, "number")).Distinct().Count() != own.Count) return null;
                if (part.ChoiceType is null) return own.Count == batch.Count ? own : null;
                return own.Count == batch.Count && own.All(i => i["revised"] is JsonObject r && r["options"] is JsonObject options && options.Count == part.Options
                    && TextLetter(Str(r, "key")) is { } letter && options.ContainsKey(letter)) ? own : null;
            }, ct);

            for (var n = 0; n < written.Count; n++)
            {
                var i = written[n];
                var revised = i["revised"]?.DeepClone().AsObject() ?? new JsonObject();
                if (part.ChoiceType is not null) revised["key"] = TextLetter(Str(revised, "key"));
                // Reading Part A keeps the writer's numbers; every other part is numbered by the code, in the writer's order.
                var number = part.ChoiceType is null && !part.Listening ? Int(i, "number")!.Value : batch.First + n;
                items.Add(new JsonObject
                {
                    ["id"] = $"{paperId}-{part.Letter}{number:00}",
                    ["part"] = part.Letter,
                    ["number"] = number,
                    ["type"] = part.ChoiceType ?? (part.Listening ? AiccRd.Gap : Str(i, "type")),
                    ["text_ref"] = Str(i, "text_ref"),
                    ["revised"] = revised,
                    ["evidence"] = i["evidence"]?.DeepClone(),
                    ["rationale"] = i["rationale"]?.DeepClone(),
                    ["distractors"] = i["distractors"]?.DeepClone(),
                    ["gs"] = new JsonObject { ["status"] = "DRAFT", ["evidence_record"] = i["evidence_record"]?.DeepClone() },
                });
            }
            if (batches.Count > 1)
            {
                checkpoint[batch.Role] = new JsonObject
                {
                    ["fingerprint"] = fingerprint,
                    ["items"] = new JsonArray(items.TakeLast(batch.Count).Select(i => i!.DeepClone()).ToArray()),
                };
                ctx.Step.OutputJson = checkpoint.ToJsonString();
                await db.SaveChangesAsync(ct);
            }
        }

        state["items"] = items;
        return new AiccStepResult(true, state.ToJsonString());
    }

    private static string ItemBrief(AiccRdPart part, int first, int count)
    {
        if (part.ChoiceType is null && part.Listening)
            return $"\n\nThis run builds Part A only. Return exactly {count} items numbered {first} to {first + count - 1}, all on the one script given. text_ref is the id of that script. "
                   + "type is NoteCompletion. revised is {\"heading\": the note heading the line sits under, \"stem\": the printed note line with the gap written as ______, "
                   + "\"key\": the word or short phrase that fills the gap, \"accepted\": [other accepted written forms]}. The key is copied word for word from the script, "
                   + "the gaps follow the order in which the answers are heard, and no stem contains its own key. "
                   + "evidence is {\"quote\": words copied exactly from that script, \"location\": where they are}.";
        if (part.ChoiceType is null)
            return "\n\nThis run builds Part A only. Return only Part A items, numbered from 1. text_ref is the id of the passage the item rests on. "
                   + "type is MatchingTextReference, ShortAnswer or SentenceCompletion, in the numbers the blueprint's item_mix gives. "
                   + "revised is {\"stem\": the printed question or gapped sentence, \"key\": the single correct answer (the text letter for a matching item), "
                   + "\"accepted\": [other accepted written forms]}. A written key is copied word for word from its passage. "
                   + "evidence is {\"quote\": words copied exactly from that passage, \"location\": where they are}.";

        var letters = string.Join(", ", "ABCD".Take(part.Options).Select(l => $"\"{l}\": option text"));
        var coverage = part.Letter == "B" ? "exactly one item for each extract, in extract order" : "all on the one passage given, in the order their evidence appears in it";
        return $"\n\nThis run builds Part {part.Letter} only. Return exactly {count} items numbered {first} to {first + count - 1}: {coverage}. "
               + $"type is {part.ChoiceType}. text_ref is the id of the passage the item rests on. "
               + "revised is {\"stem\": the printed question, \"options\": {" + letters + "}, \"key\": the letter of the one correct option}. "
               + "evidence is {\"quote\": words copied exactly from that passage, \"location\": where they are}. "
               + "distractors is an object giving, for each wrong option letter, what makes it attractive and why it fails."
               // The platform will not publish a Listening paper until every wrong option carries one of these.
               + (part.Listening ? " Write each as {\"attraction\": ..., \"failure\": ..., \"category\": one of "
                   + string.Join(", ", OetLearner.Api.Services.Listening.ListeningStructureService.AllowedDistractorCategories) + "}." : "");
    }
}

// rd.solve: a different model family answers with no key

public sealed class AiccRdSolveStep(IAiccRdSourceService source, IAiccModelCaller caller) : AiccRdStepBase(source, caller)
{
    public override string StepName => AiccRd.StepSolve;

    protected override async Task<AiccStepResult> RunAsync(AiccStepContext ctx, AiccRdPack pack, CancellationToken ct)
    {
        var state = State(ctx);
        var solver = AiccRdModels.Solver(AiccRdModels.Writer(ctx.Bundle).Provider);
        var texts = string.Join("\n\n", Objects(state["passages"]).Select(p => $"{Str(p, "label")}: {Str(p, "title")}\n{Str(p, "body")}"));
        // Reading Part A never says which text a question is on: that is its answer. A listening gap belongs to one recording.
        var labels = PartOf(state) is { ChoiceType: null, Listening: false } ? null
            : Objects(state["passages"]).ToDictionary(p => Str(p, "id") ?? "", p => Str(p, "label") ?? "");
        var questions = new JsonArray(Objects(state["items"]).Select(i => (JsonNode?)Question(i, labels)).ToArray());
        var prompt = PromptBody(pack[AiccRdFiles.SolverPrompt]).Replace("{TEXTS}", texts).Replace("{QUESTIONS}", questions.ToJsonString())
                     + "\n\nReply with one JSON object {\"answers\": [...]} where answers is the list described above, one entry per question id, with each id copied exactly.";

        var answers = await AskAsync(ctx, AiccPurposes.Simulation, "rd_solver", solver, prompt, pack[AiccRdFiles.SolverIo], null, reply =>
        {
            if (AiccRdModels.Family(reply.Provider) == "claude")
                throw ApiException.Conflict("aicc_rd_solver_claude", "The no-key solve was answered by a Claude model, so it is void. Check the solver provider and the light-model routing.");
            var list = ParseArray(reply.Completion, "answers");
            return list is { Count: > 0 } && AnswersEvery(list, questions) && MissingRequired(list, pack[AiccRdFiles.SolverIo]).Count == 0 ? list : null;
        }, ct);

        state["solves"] = answers.DeepClone();
        return new AiccStepResult(true, state.ToJsonString());
    }
}

// rd.leak: can an answer be guessed from the question alone? A diagnostic, never proof of a key

public sealed class AiccRdLeakStep(IAiccRdSourceService source, IAiccModelCaller caller) : AiccRdStepBase(source, caller)
{
    public override string StepName => AiccRd.StepLeak;

    protected override async Task<AiccStepResult> RunAsync(AiccStepContext ctx, AiccRdPack pack, CancellationToken ct)
    {
        var state = State(ctx);
        // A matching question has nothing to guess from without the texts.
        var questions = new JsonArray(Objects(state["items"])
            .Where(i => !string.Equals(Str(i, "type"), AiccRd.Matching, StringComparison.OrdinalIgnoreCase))
            .Select(i => (JsonNode?)Question(i)).ToArray());
        if (questions.Count == 0)
        {
            state["leakage"] = new JsonArray();
            return new AiccStepResult(true, state.ToJsonString());
        }

        var solver = AiccRdModels.Solver(AiccRdModels.Writer(ctx.Bundle).Provider);
        var prompt = PromptBody(pack[AiccRdFiles.LeakPrompt]).Replace("{QUESTIONS}", questions.ToJsonString())
                     + "\n\nReply with one JSON object {\"answers\": [...]} where answers is the list described above, one entry per question id, with each id copied exactly.";
        var answers = await AskAsync(ctx, AiccPurposes.Simulation, "rd_leak", solver, prompt, pack[AiccRdFiles.LeakIo], null, reply =>
        {
            var list = ParseArray(reply.Completion, "answers");
            return list is { Count: > 0 } && AnswersEvery(list, questions) && MissingRequired(list, pack[AiccRdFiles.LeakIo]).Count == 0 ? list : null;
        }, ct);

        state["leakage"] = answers.DeepClone();
        return new AiccStepResult(true, state.ToJsonString());
    }
}

// rd.validate: code only. Builds the paper in the source's shape, judges it and saves a draft version

public sealed class AiccRdValidateStep(
    IAiccRdSourceService source, IAiccModelCaller caller, LearnerDbContext db, IAiccTransaction tx, IAiccAssetService assets) : AiccRdStepBase(source, caller)
{
    public override string StepName => AiccRd.StepValidate;

    protected override async Task<AiccStepResult> RunAsync(AiccStepContext ctx, AiccRdPack pack, CancellationToken ct)
    {
        // A retried step never creates a second asset for the same job.
        var existing = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Kind == AiccRd.DocResult && d.RefId == ctx.Job.Id, ct);
        if (existing is not null && JsonSupport.Deserialize<AiccRdResult?>(existing.BodyJson, null) is { } saved)
            return Done(saved);

        var state = State(ctx);
        var paper = BuildPaper(state);
        var planJobId = Str(state, "planJobId") ?? ctx.Job.Id;
        var calls = await db.AiccLedgerEntries.AsNoTracking()
            .Where(l => l.JobId == ctx.Job.Id || l.JobId == planJobId)
            .Select(l => new { l.InputUnits, l.OutputUnits, l.EstimatedCostUsd, l.ActualChargeUsd })
            .ToListAsync(ct);
        RecordCost(paper, calls.Count, calls.Sum(c => c.InputUnits), calls.Sum(c => c.OutputUnits), calls.Sum(c => c.EstimatedCostUsd),
            calls.Count > 0 && calls.All(c => c.ActualChargeUsd is not null) ? calls.Sum(c => c.ActualChargeUsd) : null);
        var (verdict, checks, matrix) = AiccRdReport.Evaluate(paper, state["blueprint"], pack[AiccRdFiles.Rules], pack[AiccRdFiles.PaperSchema]);

        var part = PartOf(state);
        var topic = Str(state, "topic") ?? "Part " + part.Letter;
        var title = $"{part.SkillName} Part {part.Letter}: " + topic;
        // The job was created and run by a person who held the Content Editor role. This actor cannot approve, stage or publish.
        var actor = new AiccActor(ctx.Job.CreatedBy, part.SkillName + " Factory", AiccActor.RoleContentEditor);
        var result = await tx.RunAsync(async () =>
        {
            var detail = await assets.CreateAssetAsync(new AiccCreateAssetRequest(
                part.Skill, null, part.AssetType, topic.Length > 256 ? topic[..256] : topic, null, title.Length > 256 ? title[..256] : title,
                paper.ToJsonString(), ctx.Bundle.Id, matrix.FirstOrDefault()?.Version ?? ctx.Bundle.RulebookVersion, false), actor, ct);
            var saving = new AiccRdResult(detail.Asset.Id, detail.Versions.OrderBy(v => v.VersionNumber).First().Id, verdict, checks, matrix);
            db.AiccDocuments.Add(new AiccDocument
            {
                Id = Guid.NewGuid().ToString("N"), Kind = AiccRd.DocResult, RefId = ctx.Job.Id, Status = verdict, BodyJson = JsonSupport.Serialize(saving),
                CreatedBy = ctx.Job.CreatedBy, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(ct);
            return saving;
        }, ct);
        return Done(result);
    }

    private static AiccStepResult Done(AiccRdResult result)
        => new(true, JsonSupport.Serialize(new { result.AssetId, result.VersionId, result.Verdict }), ResultAssetVersionId: result.VersionId);

    /// <summary>The ledger records cost per model call, not per question, so a question's record is an even share of the calls made for its part.</summary>
    internal static void RecordCost(JsonObject paper, int calls, long inputUnits, long outputUnits, decimal estimatedUsd, decimal? actualUsd)
    {
        var items = Objects(paper["items"]);
        paper["cost"] = new JsonObject
        {
            ["method"] = "Calls recorded for this job and its linked plan, if any. Each question carries an even share.",
            ["model_calls"] = calls,
            ["input_units"] = inputUnits,
            ["output_units"] = outputUnits,
            ["estimated_usd"] = Math.Round(estimatedUsd, 6),
            ["actual_charge_usd"] = actualUsd,
        };
        foreach (var item in items)
            if (item["gs"] is JsonObject gs)
                gs["cost"] = new JsonObject
                {
                    ["estimated_usd"] = Math.Round(estimatedUsd / items.Count, 6),
                    ["actual_charge_usd"] = actualUsd / items.Count,
                };
    }

    internal static JsonObject BuildPaper(JsonObject state)
    {
        var solves = Objects(state["solves"]).Where(s => Str(s, "id") is not null).GroupBy(s => Str(s, "id")!).ToDictionary(g => g.Key, g => g.First());
        var leaks = Objects(state["leakage"]).Where(s => Str(s, "id") is not null).GroupBy(s => Str(s, "id")!).ToDictionary(g => g.Key, g => g.First());
        var items = new JsonArray();
        foreach (var written in Objects(state["items"]))
        {
            var item = written.DeepClone().AsObject();
            var id = Str(item, "id") ?? "";
            if (item["gs"] is not JsonObject gs) item["gs"] = gs = new JsonObject();
            gs.Remove("solves");
            gs.Remove("leakage");
            if (solves.TryGetValue(id, out var solve))
            {
                var second = Str(solve, "second_defensible")?.Trim();
                var agrees = AiccRdReport.Agrees(item, Str(solve, "answer")) && (string.IsNullOrEmpty(second) || second.Equals("null", StringComparison.OrdinalIgnoreCase));
                gs["solves"] = new JsonArray(new JsonObject
                {
                    ["solver"] = "solver-1",
                    ["answer"] = Str(solve, "answer"),
                    ["confidence"] = Str(solve, "confidence"),
                    ["second_defensible"] = second,
                    ["agrees"] = agrees,
                });
                if (!agrees) gs["check"] = "HOLD";
            }
            else
            {
                gs["check"] = "HOLD";
            }

            if (leaks.TryGetValue(id, out var leak))
                gs["leakage"] = new JsonObject
                {
                    ["answer"] = Str(leak, "answer"),
                    ["confidence"] = Str(leak, "confidence"),
                    ["cue"] = leak["cue"]?.DeepClone(),
                    ["guessed"] = AiccRdReport.Agrees(item, Str(leak, "answer")),
                };
            items.Add(item);
        }

        var part = PartOf(state);
        var topic = Str(state, "topic") ?? "Part " + part.Letter;
        var paper = new JsonObject
        {
            ["paper_id"] = Str(state, "paperId") ?? part.SkillName.ToUpperInvariant() + "-" + part.Letter,
            ["skill"] = part.SkillName,
            ["title"] = $"{part.SkillName} Part {part.Letter}: " + topic,
            ["version"] = "draft-1",
            ["previous_version"] = null,
            ["topics"] = new JsonObject { [part.BlueprintKey] = topic },
            ["release_status"] = "DRAFT - NOT APPROVED",
            ["texts"] = state["passages"]?.DeepClone() ?? new JsonArray(),
            ["items"] = items,
        };

        var broken = AiccRdReport.PaperProblems(paper).Select(p => p.ItemId).ToHashSet();
        foreach (var item in Objects(paper["items"]))
            if (broken.Contains(Str(item, "id")) && item["gs"] is JsonObject gs) gs["check"] = "FAIL";
        return paper;
    }
}

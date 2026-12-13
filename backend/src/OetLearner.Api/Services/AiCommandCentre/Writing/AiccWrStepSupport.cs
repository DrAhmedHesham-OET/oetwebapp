using System.Text.Json;
using System.Text.Json.Nodes;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

public sealed record AiccWrModelConfig(string Provider, string Model, string? Effort);

public sealed record AiccWrReply(
    string? Json, IReadOnlyList<string> Problems, int Calls, decimal CostUsd, string Provider, string Model, IReadOnlyList<string> LedgerIds,
    // The rulebook rules the grounded prompt of these calls carried (null when it could not be read).
    AiccWrRulesApplied? Rules = null);

/// <summary>The cumulative state a generation job carries from step to step. Every step reads the previous step's output (the job service hands
/// it over, and resumes from the last succeeded step) and writes a superset, so a resumed job never repeats a step that already succeeded.</summary>
internal sealed class AiccWrState(JsonObject root)
{
    public JsonObject Root => root;

    public static AiccWrState From(AiccStepContext ctx)
    {
        if (!string.IsNullOrWhiteSpace(ctx.PreviousOutputJson) && JsonNode.Parse(ctx.PreviousOutputJson) is JsonObject existing && existing.ContainsKey("input"))
            return new AiccWrState(existing);
        var input = JsonNode.Parse(string.IsNullOrWhiteSpace(ctx.Job.InputJson) ? "{}" : ctx.Job.InputJson) ?? new JsonObject();
        return new AiccWrState(new JsonObject { ["input"] = input });
    }

    public string? Raw(string key) => root[key]?.ToJsonString();

    public void Set(string key, string rawJson) => root[key] = JsonNode.Parse(rawJson);

    public JsonObject Generation()
    {
        if (root["generation"] is JsonObject existing) return existing;
        var created = new JsonObject();
        root["generation"] = created;
        return created;
    }

    public void AddCall(string step, AiccWrReply reply)
    {
        var generation = Generation();
        if (generation["calls"] is not JsonArray calls)
        {
            calls = new JsonArray();
            generation["calls"] = calls;
        }

        var ids = new JsonArray();
        foreach (var id in reply.LedgerIds) ids.Add(id);
        calls.Add(new JsonObject
        {
            ["step"] = step, ["provider"] = reply.Provider, ["model"] = reply.Model, ["calls"] = reply.Calls,
            ["costUsd"] = reply.CostUsd, ["ledgerEntryIds"] = ids, ["rulesApplied"] = reply.Rules?.Count,
        });

        // Every step of one draft grounds on the same profession and letter type, so every step carries the same rule selection: it is kept once,
        // and each call entry above records its count.
        if (reply.Rules is { } rules) generation["rules"] = rules.ToJson();
    }

    public void AddNote(string note)
    {
        var generation = Generation();
        if (generation["notes"] is not JsonArray notes)
        {
            notes = new JsonArray();
            generation["notes"] = notes;
        }

        notes.Add(note);
    }

    public string Output() => root.ToJsonString();
}

/// <summary>Shared by the generation steps: the pinned bundle's model, the one grounded, ledgered model call with a bounded JSON repair, and the
/// approved-example lookup. Every paid call goes through <see cref="IAiccModelCaller"/>, which enforces the switches, the allowed providers and the
/// daily dollar limit and writes one ledger entry per call.</summary>
public sealed class AiccWrStepSupport(IAiccModelCaller caller, IAiccWrExampleService examples, IAiGatewayService gateway)
{
    public IAiccWrExampleService Examples => examples;

    /// <summary>Provider, model and reasoning effort of the pinned bundle. <paramref name="section"/> names an optional nested object (for example
    /// "blindRelevance") that overrides them, so the independent check can run on a different provider.</summary>
    public static AiccWrModelConfig? ConfigOf(AiccReleaseBundle bundle, string? section = null)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(bundle.ModelConfigJson) ? "{}" : bundle.ModelConfigJson);
            var root = doc.RootElement;
            string? provider = AiccWrJson.Str(root, "provider");
            string? model = AiccWrJson.Str(root, "model");
            string? effort = AiccWrJson.Str(root, "reasoningEffort") ?? AiccWrJson.Str(root, "effort");
            if (section is not null && AiccWrJson.Obj(root, section) is { } nested)
            {
                provider = AiccWrJson.Str(nested, "provider") ?? provider;
                model = AiccWrJson.Str(nested, "model") ?? model;
                effort = AiccWrJson.Str(nested, "reasoningEffort") ?? AiccWrJson.Str(nested, "effort") ?? effort;
            }

            return string.IsNullOrWhiteSpace(provider) || string.IsNullOrWhiteSpace(model)
                ? null
                : new AiccWrModelConfig(provider.Trim(), model.Trim(), string.IsNullOrWhiteSpace(effort) ? null : effort.Trim());
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The first JSON object inside a model reply (it may be wrapped in a code fence or a sentence), or null.</summary>
    public static string? ExtractJson(string? completion)
    {
        if (string.IsNullOrWhiteSpace(completion)) return null;
        var start = completion.IndexOf('{');
        var end = completion.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        var slice = completion[start..(end + 1)];
        try
        {
            using var doc = JsonDocument.Parse(slice);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? slice : null;
        }
        catch (JsonException)
        {
            // Text or a second object after the reply: read the first complete object.
            return FirstObject(completion[start..]);
        }
    }

    private static string? FirstObject(string text)
    {
        try
        {
            var reader = new Utf8JsonReader(System.Text.Encoding.UTF8.GetBytes(text));
            using var doc = JsonDocument.ParseValue(ref reader);
            return doc.RootElement.GetRawText();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Why a reply could not be read, for the repair request and the job's admin-only error: its length, the parser's own reason
    /// and its two ends.</summary>
    private static string Unreadable(string? completion)
    {
        var text = completion?.Trim() ?? string.Empty;
        var reason = "it holds no JSON object";
        var start = text.IndexOf('{');
        if (start >= 0)
        {
            try
            {
                using var _ = JsonDocument.Parse(text[start..]);
            }
            catch (JsonException ex)
            {
                reason = ex.Message.Length <= 200 ? ex.Message : ex.Message[..200];
            }
        }

        var head = text[..Math.Min(150, text.Length)];
        var tail = text[Math.Max(0, text.Length - 150)..];
        return $"The reply was not a single JSON object ({text.Length} characters; {reason}). It begins \"{head}\" and ends \"{tail}\".";
    }

    /// <summary>One model call that must return a JSON object satisfying <paramref name="check"/>. When it does not, the model is asked to repair
    /// it, at most <c>aicc.wr.max_repair_calls</c> times (default one): never an unbounded loop. The reply carries what is still wrong, if anything.
    /// <paramref name="operation"/> is the step's logical name (for example wr.case_notes) for the cost ledger. The prompt's stable opening is passed
    /// as the prompt-cache cut; a repair appends to the original prompt, so it keeps the same cut.</summary>
    public async Task<AiccWrReply> CallJsonAsync(
        AiccStepContext ctx, string purpose, string role, string operation, AiccWrModelConfig cfg, AiccWrJobInput input, AiccWrPrompt prompt,
        Func<JsonElement, IReadOnlyList<string>> check, CancellationToken ct)
    {
        var maxRepairs = Tunables.AiccWrMaxRepairCalls.Value;
        var ledgerIds = new List<string>();
        decimal cost = 0;
        var provider = cfg.Provider;
        var model = cfg.Model;
        var userInput = prompt.Text;
        var rules = AiccWrRuleSelection.For(gateway, input.Profession, input.LetterType,
            purpose == AiccPurposes.Review ? AiTaskMode.ReviewContent : AiTaskMode.GenerateAssetContent);
        string? json = null;
        IReadOnlyList<string> problems = [];
        var repairs = 0;
        var callNumber = Math.Max(1, ctx.Step.AttemptCount) * 10;

        while (true)
        {
            callNumber++;
            var call = await caller.CallAsync(new AiccModelCallRequest(
                purpose, AiccAgentTypes.WritingGenerator, AiccSkills.Writing, input.Profession, input.LetterType, null, role,
                cfg.Provider, cfg.Model, cfg.Effort, userInput, ctx.Job.CreatedBy, ctx.Job.Id,
                ctx.Job.Id, ctx.Step.Id, null, callNumber, UserCachePrefixChars: prompt.StableChars, Operation: operation), ct);
            ledgerIds.Add(call.LedgerEntryId);
            cost += call.CostUsd;
            provider = call.Provider;
            model = call.Model;

            json = ExtractJson(call.Completion);
            if (json is null)
            {
                problems = [Unreadable(call.Completion)];
            }
            else
            {
                using var doc = JsonDocument.Parse(json);
                problems = check(doc.RootElement);
            }

            if (problems.Count == 0 || repairs >= maxRepairs) break;
            repairs++;
            userInput = AiccWrPrompts.Repair(prompt.Text, json ?? call.Completion, problems);
        }

        return new AiccWrReply(json, problems, ledgerIds.Count, cost, provider, model, ledgerIds, rules);
    }
}

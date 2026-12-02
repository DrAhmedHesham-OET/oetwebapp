using System.Text.Json.Nodes;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Rulebook;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

/// <summary>The rulebook rules a Writing Factory call was given: the profession's rules that apply to the letter type, plus every rule that applies to
/// all letter types. The platform's grounded prompt already attaches only these (RulebookPromptBuilder.SelectApplicableRules); this records which they were.</summary>
public sealed record AiccWrRulesApplied(string RulebookVersion, int Count, IReadOnlyList<string> Ids)
{
    public JsonObject ToJson()
    {
        var ids = new JsonArray();
        foreach (var id in Ids) ids.Add(id);
        return new JsonObject { ["rulebookVersion"] = RulebookVersion, ["count"] = Count, ["ids"] = ids };
    }
}

public static class AiccWrRuleSelection
{
    /// <summary>The rules the grounded prompt of a Writing call for this profession and letter type carries, or null when no grounded prompt exists
    /// (an unknown profession or a missing rulebook: the call itself then refuses before spending). Pure: builds the prompt, calls no provider.</summary>
    public static AiccWrRulesApplied? For(IAiGatewayService gateway, string? profession, string? letterType, AiTaskMode task)
    {
        try
        {
            var (kind, parsed) = AiccGrounding.For(AiccSkills.Writing, profession);
            var meta = gateway.BuildGroundedPrompt(new AiGroundingContext { Kind = kind, Profession = parsed, LetterType = letterType, Task = task }).Metadata;
            return new AiccWrRulesApplied(meta.RulebookVersion, meta.AppliedRulesCount, meta.AppliedRuleIds.ToList());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Record-keeping only: a prompt that cannot be built here must never stop the run (the call itself refuses with its own message).
            return null;
        }
    }
}

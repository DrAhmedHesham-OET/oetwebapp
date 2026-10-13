using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Companion;

namespace OetLearner.Api.Services.AiTools.Tools;

/// <summary>
/// Saves or resets the learner's DURABLE teaching preferences from chat (SAMI
/// query bank 158, 159, 173).
///
/// <para>
/// Before this tool a learner could say "I want Arabic explanations but English
/// OET terms — remember that" and Sami would agree and then forget, because the
/// only writer of <see cref="CompanionPreference"/> was the settings screen.
/// </para>
///
/// <para>
/// Three guard rails, all from the query bank: (1) it is called only on an
/// explicit "remember" or "forget" — a request scoped to "today" or "this chat"
/// is followed in the conversation and never persisted, so a one-off never
/// overwrites a standing choice (159); (2) a reset clears the teaching
/// preferences only — scores, plans, errors and history are untouched (173);
/// (3) it honours the <c>companion_actions</c> kill switch like every action.
/// </para>
/// </summary>
public sealed class CompanionSetPreferenceTool(
    ICompanionContextResolver contexts,
    LearnerDbContext db) : IAiToolExecutor
{
    public string Code => "companion_set_preference";

    public string Description =>
        "Save or reset the learner's DURABLE teaching preferences: reply language (mixed, english, arabic) and explanation depth "
        + "(brief, standard, deep). Call ONLY when the learner explicitly asks you to remember a preference or to forget one. "
        + "A request limited to today or this chat is not durable: follow it in the conversation and do not call this tool. "
        + "A reset clears these two preferences only, never scores, plans, errors or history.";

    public AiToolCategory Category => AiToolCategory.Write;

    public string JsonSchemaArgs => """
    {
      "type":"object",
      "properties":{
        "language_mode":{"type":"string","enum":["mixed","english","arabic"]},
        "depth":{"type":"string","enum":["brief","standard","deep"]},
        "reset":{"type":"boolean"}
      },
      "additionalProperties":false
    }
    """;

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(ctx.UserId)) return CompanionToolGuards.NoUser();

        var context = await contexts.ResolveAsync(ctx.UserId!, null, ct);
        if (!context.ActionsEnabled) return CompanionToolGuards.ActionsOff();

        var reset = args.TryGetProperty("reset", out var resetElement) && resetElement.ValueKind == JsonValueKind.True;

        CompanionLanguageMode? language = null;
        if (args.TryGetProperty("language_mode", out var languageElement)
            && languageElement.ValueKind == JsonValueKind.String)
        {
            if (!Enum.TryParse<CompanionLanguageMode>(languageElement.GetString(), ignoreCase: true, out var parsed))
            {
                return new AiToolExecutionResult(AiToolOutcome.ArgsInvalid, null, "unknown_language_mode",
                    "language_mode must be mixed, english or arabic.");
            }

            language = parsed;
        }

        CompanionExplanationDepth? depth = null;
        if (args.TryGetProperty("depth", out var depthElement) && depthElement.ValueKind == JsonValueKind.String)
        {
            if (!Enum.TryParse<CompanionExplanationDepth>(depthElement.GetString(), ignoreCase: true, out var parsed))
            {
                return new AiToolExecutionResult(AiToolOutcome.ArgsInvalid, null, "unknown_depth",
                    "depth must be brief, standard or deep.");
            }

            depth = parsed;
        }

        if (!reset && language is null && depth is null)
        {
            return new AiToolExecutionResult(AiToolOutcome.ArgsInvalid, null, "nothing_to_save",
                "Provide language_mode, depth or reset.");
        }

        var row = await db.CompanionPreferences.FirstOrDefaultAsync(p => p.UserId == ctx.UserId, ct);
        if (row is null)
        {
            row = new CompanionPreference { UserId = ctx.UserId! };
            db.CompanionPreferences.Add(row);
        }

        if (reset)
        {
            row.LanguageMode = CompanionLanguageMode.Mixed;
            row.EnglishOnly = false;
            row.Depth = CompanionExplanationDepth.Standard;
        }
        else
        {
            if (language is { } mode)
            {
                row.LanguageMode = mode;
                // The legacy flag and the mode are kept in step, as the settings save does.
                row.EnglishOnly = mode == CompanionLanguageMode.English;
            }

            if (depth is { } chosen) row.Depth = chosen;
        }

        row.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
        {
            status = reset ? "reset" : "saved",
            language_mode = row.LanguageMode.ToString().ToLowerInvariant(),
            depth = row.Depth.ToString().ToLowerInvariant(),
        }));
    }
}

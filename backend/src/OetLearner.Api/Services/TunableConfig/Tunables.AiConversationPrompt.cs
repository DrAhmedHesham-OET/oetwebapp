namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Role-play (Conversation) prompt layout for the Anthropic prompt cache (owner programme 2026-10-24). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaAiConversationPrompt = "AI prompt cache";

    public static readonly Tunable<string> ConversationPromptContextPlacement = Choice(
        "conversation.prompt_context_placement", AreaAiConversationPrompt, "Role-play: where the session details go",
        "system (default): the scenario card, turn number, timers and the transcript so far sit in the instructions, as today. They change every turn, so Claude's prompt cache can never be read back for a role-play. user: the same details go in the learner's message instead, so the instructions stay identical for every turn of one profession and task and the cache can be read from the second turn. The model sees exactly the same facts either way. After switching to user, try one role-play and one end-of-session evaluation and check they behave as before, then look for conversation.reply cache reads on the Cache tab in AI Pipelines. While this is user, conversation.reply, conversation.opening and conversation.evaluation ignore the list called Features that never use the prompt cache, so this is the only switch to flip. Switching back to system restores the old layout instantly (within about 20 seconds); a call already in progress finishes the way it started. It changes the request only, never who answers, the score or any limit, and Writing and Speaking grading are not affected.",
        "system", ["system", "user"]);

    /// <summary>True when the owner has moved the role-play session details from the instructions into the user message.</summary>
    public static bool ConversationContextInUserMessage
        => string.Equals(ConversationPromptContextPlacement.Value, "user", StringComparison.OrdinalIgnoreCase);
}

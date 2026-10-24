namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Sami / assistant prompt layout for provider prompt caches (owner programme 2026-10-24). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaSamiPrompt = "AI prompt cache";

    public static readonly Tunable<string> SamiPromptLayout = Choice(
        "sami.prompt_layout", AreaSamiPrompt, "Sami: prompt layout",
        "legacy (default): Sami's instructions are sent exactly as today, with this turn's evidence, credits, screen position and verified lookups in the middle of them. They change on every turn, so a provider that remembers the unchanged start of a request can never reuse the part that follows them. stable_prefix: the fixed rules and the learner's profile come first and stay identical from turn to turn, and everything that changes per turn moves into a clearly marked block at the start of the learner's latest message, so the long unchanged start can be reused. The wording of every rule, the tools and who answers are unchanged. After switching to stable_prefix, run the admin Sami live run on a test learner and read the answers (the Sami self-check calls no model, so it cannot validate a prompt layout), then look for cached tokens on later turns on the Cache tab in AI Pipelines. Switching back to legacy restores the old layout within about 20 seconds; a turn already in progress finishes the way it started. Navigation, entitlement and boundary answers that need no model are not affected. It changes the request only, never a limit.",
        "legacy", ["legacy", "stable_prefix"]);

    /// <summary>True when the owner has moved Sami's per-turn details out of the instructions into the learner's latest message.</summary>
    public static bool SamiPromptStablePrefix
        => string.Equals(SamiPromptLayout.Value, "stable_prefix", StringComparison.OrdinalIgnoreCase);

    public static readonly Tunable<int> AiAssistantHistoryTrimStep = Int(
        "ai.assistant.history_trim_step", AreaSamiPrompt, "Assistant: history trim step",
        "0 (default): the assistant re-sends exactly the newest messages up to the context limit, so once a conversation is longer than the limit the start of the history moves forward by one message on every turn and a provider that remembers the unchanged start of a request can never reuse it. Above 0: the start of the history moves forward only in steps of this many messages, so it stays byte-identical for several turns in a row and can be reused. The window is then between the limit minus this step plus 1 and the limit, never larger than the limit. It never adds messages and never limits usage. Applies to every assistant (Sami, tutor and admin). Try 10 and look at cached tokens on the Cache tab in AI Pipelines.",
        0, 0, 50, "messages");

    public static readonly Tunable<int> AiAssistantTaskCompactionTargetPercent = Int(
        "ai.assistant.task_compaction_target_percent", AreaSamiPrompt, "Admin task: fold older steps down to",
        "100 (default): while a long admin task runs, older steps are folded into a short summary only just enough to fit the context limit, so the summary changes on almost every step and a provider that remembers the unchanged start of a request can never reuse it. Lower (for example 60): when the limit is reached, the older steps are folded down to this percent of the limit once, and the summary then stays unchanged until the limit is reached again, so many steps in a row can be reused. It bounds what the model re-reads in one task, never usage or the number of steps. Only admin tasks are affected.",
        100, 30, 100, "percent");

    public static readonly Tunable<int> SamiDocumentPagePinTurns = Int(
        "sami.document_page_pin_turns", AreaSamiPrompt, "Sami: keep document text in the reusable start",
        "0 (default, off). Above 0, and only with the stable_prefix prompt layout: for the first this-many learner messages after a document is attached, when every page of every attached document fits the document text size, the document text sits in the unchanging start of Sami's instructions instead of at the end of the latest message, so it can be reused from turn to turn. A longer document, or a conversation past this many messages, keeps today's behaviour (the pages chosen by the question, at the end of the latest message). After switching it on, open a conversation with a PDF and ask about two different pages. It changes where the text sits, never how much of it Sami may read.",
        0, 0, 50, "messages");
}

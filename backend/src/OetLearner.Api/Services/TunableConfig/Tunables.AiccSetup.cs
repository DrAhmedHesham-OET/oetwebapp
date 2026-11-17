namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// AI Command Centre, Readiness / Fix setup tunables (owner brief 17 Nov 2026, section 04 A; owner directive 2026-10-23: every backend knob is editable from the
/// admin panel). They decide only what the one-click Fix setup button proposes; nothing here switches anything on by itself.
/// </summary>
public static partial class Tunables
{
    private const string AreaAiccSetup = "AI Command Centre: Fix setup";

    public static readonly Tunable<IReadOnlyList<string>> AiccSetupPreferredProviders = Csv(
        "aicc.setup.preferred_providers", AreaAiccSetup, "Providers Fix setup may choose from, best first",
        "Provider codes (comma separated, best first) that Fix setup may use for the factory bundles and the independent reviewers. Only an active provider that already holds an API key is used. The first becomes the generator; the first two different ones become the reviewers, so Standard and Deep reviews (which need two providers) can run.",
        "anthropic,openai,gemini-text");

    public static readonly Tunable<string> AiccSetupDefaultEffort = Text(
        "aicc.setup.default_effort", AreaAiccSetup, "Reasoning effort Fix setup puts in a new bundle",
        "Applies to Anthropic models only. Blank (the default) = no extended thinking, which is the cheapest. Set low, medium, high, xhigh or max for deeper reasoning at a higher cost. A bundle can also be edited or replaced on the Agents tab.",
        "");

    public static readonly Tunable<double> AiccSetupProtectiveDailyCapUsd = Decimal(
        "aicc.setup.protective_daily_cap_usd", AreaAiccSetup, "Protective daily spend limit Fix setup applies (US dollars)",
        "When the Command Centre's daily spend limit is 0 (no limit), Fix setup sets it to this figure. A limit that is already set is never changed by Fix setup.",
        25, 1, 100000, "USD");
}

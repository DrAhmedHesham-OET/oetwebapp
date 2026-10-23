namespace OetLearner.Api.Services.TunableConfig;

/// <summary>AI gateway and pipeline tunables (backlog AI-*). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string Ai = "AI gateway";

    public static readonly Tunable<int> AiRawResponseRetentionDays = Int(
        "ai.raw_response_retention_days", Ai, "Raw provider response retention",
        "How long a captured raw provider response (encrypted) is kept before it expires.",
        7, 1, 90, "days");
}

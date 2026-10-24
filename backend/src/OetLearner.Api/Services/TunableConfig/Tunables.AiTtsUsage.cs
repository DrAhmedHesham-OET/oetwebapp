namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Cost estimate booked for each paid Listening speech call (owner programme 2026-10-24). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    public static readonly Tunable<double> AiTtsCostPer1kCharsUsd = Decimal(
        "ai.tts_usage.cost_per_1k_chars_usd", AreaAiTtsCache, "Speech audio: price per 1,000 characters",
        "Estimated price the voice provider charges for 1,000 characters of Listening audio. It is the cost shown in AI usage for each real speech call (default 0.30 USD, a pay-as-you-go list price; enter the rate of your own plan and voice model, 0 to 5). Audio served from the speech audio cache is not a provider call and records nothing. It changes the estimate booked for new calls only and never limits a call.",
        0.30, 0, 5, "USD per 1,000 characters");
}

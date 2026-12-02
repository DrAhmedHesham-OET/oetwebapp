namespace OetLearner.Api.Configuration;

/// <summary>
/// FX rate provider configuration. Production must set ApiKey (the Open Exchange Rates App ID,
/// in Admin > Settings > FX / Currency); without it there are no rates and no converted amounts
/// (the old offline reference table was retired on 2 Dec 2026).
/// </summary>
public sealed class FxOptions
{
    public string BaseCurrency { get; set; } = "USD";

    /// <summary>App id / API key for the upstream FX provider.</summary>
    public string? ApiKey { get; set; }

    /// <summary>Base URL for the upstream FX provider (openexchangerates.org API).</summary>
    public string? ApiBaseUrl { get; set; } = "https://openexchangerates.org/api";

    /// <summary>When true, all checkout amounts are FX-converted into the buyer's display currency.</summary>
    public bool DynamicPricingEnabled { get; set; } = false;
}

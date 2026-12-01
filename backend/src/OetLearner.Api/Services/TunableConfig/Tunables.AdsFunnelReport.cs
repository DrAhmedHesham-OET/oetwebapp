namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// Ads funnel report tunables (owner spec v1.2, 1 Dec 2026, page 15 "measure real sales"; docs/ADS-FUNNEL-2026-12-01.md):
/// the aggregated, privacy-safe funnel on Admin > Marketing analytics > Ads funnel.
/// </summary>
public static partial class Tunables
{
    private const string AreaAdsFunnelReport = "Ads funnel report";

    public static readonly Tunable<int> AdsFunnelMinGroup = Int(
        "marketing.ads_funnel_min_group", AreaAdsFunnelReport, "Smallest reported group",
        "A campaign or source with fewer orders and code requests than this is merged into \"(other)\" in the Ads funnel report, so a very small group cannot point to one buyer. Default 3.",
        3, 1, 50, "orders");
}

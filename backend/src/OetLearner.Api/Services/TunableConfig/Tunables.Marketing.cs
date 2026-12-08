namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Marketing Analytics tunables (owner brief 2026-11-01). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaMarketing = "Marketing";

    public static readonly Tunable<IReadOnlyList<string>> MarketingTestAccounts = Csv(
        "marketing.test_accounts", AreaMarketing, "Internal tester accounts",
        "Learner ids or sign-in emails, comma separated. Their sign-ups, checkouts, orders and refunds are left out of every Marketing Analytics report and export, and are never sent to Meta or Google. Use them for the pre-launch test purchases.",
        "");

    public static readonly Tunable<IReadOnlyList<string>> MarketingPublicConfigOrigins = Csv(
        "marketing.public_config_origins", AreaMarketing, "Websites allowed to read the tag IDs",
        "Exact origins (for example https://oetwithdrhesham.co.uk), comma separated, whose pages may read the GA4, Meta and TikTok IDs from /v1/public/marketing-config in the visitor's browser. The Web App and the ads page (Allowed web origins and Ads page web address) are always allowed. Any other site is refused. Applies within 20 s, no restart.",
        "https://oetwithdrhesham.co.uk,https://www.oetwithdrhesham.co.uk");

    public static readonly Tunable<int> MarketingExportMaxRows = Int(
        "marketing.export_max_rows", AreaMarketing, "Export row limit",
        "Most rows one report export may hold. A report with more rows is cut at this limit and says so in its export information.",
        50000, 100, 500000, "rows");

    public static readonly Tunable<int> MarketingMaxRangeDays = Int(
        "marketing.max_range_days", AreaMarketing, "Longest report date range",
        "Most days a Marketing Analytics report or export may cover in one request.",
        400, 7, 1100, "days");

    public static readonly Tunable<int> MarketingAbandonedAfterHours = Int(
        "marketing.abandoned_after_hours", AreaMarketing, "Checkout abandoned after",
        "A checkout still unpaid and not failed after this many hours is reported as abandoned instead of pending.",
        24, 1, 720, "hours");
}

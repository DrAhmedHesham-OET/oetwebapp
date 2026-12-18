namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Marketing tracking tunables: tag IDs, server-side purchase events and the sender (owner brief 2026-11-01). See <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    public static readonly Tunable<string> MarketingGa4MeasurementId = Text(
        "marketing.ga4_measurement_id", AreaMarketing, "Google Analytics measurement ID",
        "The GA4 web stream ID (starts with G-). The Web App loads Google Analytics with it, after consent, and purchase events are sent to it. Blank turns Google Analytics off in the Web App.",
        "G-PM9X3G8S3S");

    public static readonly Tunable<string> MarketingGoogleAdsId = Text(
        "marketing.google_ads_id", AreaMarketing, "Google Ads tag ID",
        "The Google Ads tag ID (starts with AW-). When set, the Web App configures the Google Ads tag next to Google Analytics, after consent, under Google Consent Mode, so ad clicks (gclid, gbraid, wbraid) are recognised and remarketing works. It sends NO purchase of its own: the one Google Ads sale conversion is the Google Analytics purchase imported into Google Ads (link the two accounts in Google Analytics > Admin > Product links), so a sale is never counted twice. Blank (default) = the Google Ads tag is not loaded.",
        "");

    public static readonly Tunable<string> MarketingMetaPixelId = Text(
        "marketing.meta_pixel_id", AreaMarketing, "Meta Pixel (dataset) ID",
        "The numeric Pixel or dataset ID from Meta Events Manager (dataset 'OET Website and App' in the portfolio 'Oet with Dr- Ahmed Hesham'). The Web App and the website load the Meta Pixel with it, after marketing consent, and server purchase events use it. Blank keeps the Meta Pixel off.",
        "1870691390955366");

    public static readonly Tunable<string> MarketingTikTokPixelId = Text(
        "marketing.tiktok_pixel_id", AreaMarketing, "TikTok Pixel ID",
        "The Pixel ID from TikTok Events Manager. The Web App (ads landing page and checkout) loads the TikTok Pixel with it only after marketing consent. Blank keeps the TikTok Pixel off.",
        "");

    public static readonly Tunable<bool> MarketingMetaServerEnabled = Bool(
        "marketing.meta_server_events_enabled", AreaMarketing, "Send paid orders to Meta (Conversions API)",
        "Sends each verified paid order to Meta once, with the same event ID as the browser Pixel so Meta counts it once. Needs the Pixel ID above and the Conversions API token saved on Marketing analytics. Only candidates who accepted marketing cookies are sent.",
        false);

    public static readonly Tunable<bool> MarketingGa4ServerEnabled = Bool(
        "marketing.ga4_server_events_enabled", AreaMarketing, "Send paid orders and refunds to Google Analytics",
        "Sends each verified paid order, and each recorded refund, to Google Analytics from the server. The browser never sends the purchase, so it cannot be counted twice. Needs the measurement ID above and the API secret saved on Marketing analytics. Only candidates who accepted analytics cookies are sent.",
        false);

    public static readonly Tunable<string> MarketingMetaTestEventCode = Text(
        "marketing.meta_test_event_code", AreaMarketing, "Meta test event code",
        "Leave blank for live. While testing, paste the code from Events Manager > Test events so server events show there instead of counting as real.",
        "");

    public static readonly Tunable<string> MarketingMetaGraphVersion = Text(
        "marketing.meta_graph_version", AreaMarketing, "Meta Graph API version",
        "The Graph API version used for the Conversions API, for example v23.0. Change it only when Meta retires the current one.",
        "v23.0");

    public static readonly Tunable<bool> MarketingTikTokServerEnabled = Bool(
        "marketing.tiktok_server_enabled", AreaMarketing, "Send paid orders to TikTok (Events API)",
        "Sends each verified paid order to TikTok once (the browser TikTok Pixel sends no purchase, so it is counted once; the event ID is purchase_<order> for de-duplication). Needs the TikTok Pixel ID and the Events API access token saved on Marketing analytics. Only candidates who accepted marketing cookies are sent. Refunds are not sent.",
        false);

    public static readonly Tunable<string> MarketingTikTokTestEventCode = Text(
        "marketing.tiktok_test_event_code", AreaMarketing, "TikTok test event code",
        "Leave blank for live. While testing, paste the code from TikTok Events Manager > your pixel > Test events so server events show there instead of counting as real.",
        "");

    public static readonly Tunable<string> MarketingTikTokApiVersion = Text(
        "marketing.tiktok_api_version", AreaMarketing, "TikTok Events API version",
        "The TikTok Business API version used for server events, for example v1.3. Change it only when TikTok retires the current one.",
        "v1.3");

    public static readonly Tunable<int> MarketingSenderIntervalMinutes = Int(
        "marketing.sender_interval_minutes", AreaMarketing, "Server event sender interval",
        "How often the sender looks for newly paid orders and retries failed sends.",
        5, 1, 120, "minutes");

    public static readonly Tunable<int> MarketingSenderLookbackDays = Int(
        "marketing.sender_lookback_days", AreaMarketing, "Server event lookback",
        "Orders paid longer ago than this are never sent. Meta rejects events older than 7 days.",
        7, 1, 7, "days");

    public static readonly Tunable<int> MarketingSenderMaxAttempts = Int(
        "marketing.sender_max_attempts", AreaMarketing, "Send attempts before giving up",
        "A send that keeps failing is retried with growing waits, then marked dead with its last error.",
        6, 1, 20, "attempts");

    public static readonly Tunable<int> MarketingContextWaitMinutes = Int(
        "marketing.sender_context_wait_minutes", AreaMarketing, "Wait for the browser context before skipping a send",
        "When a purchase has no analytics consent or Google client ID recorded yet (the browser has not reported it), the send is held and retried every 10 minutes for this long after the payment instead of being skipped for good. 0 = skip at once. Default 120.",
        120, 0, 1440, "minutes");

    public static readonly Tunable<int> MarketingGa4BackdateLimitHours = Int(
        "marketing.ga4_backdate_limit_hours", AreaMarketing, "Google Analytics purchase age limit",
        "A purchase is sent to Google Analytics only with its true payment time, and Google accepts a past time for at most 72 hours. A purchase older than this is not sent, is recorded as skipped with the reason and is listed as not recoverable in the purchase recovery report. Default 70, range 1 to 72.",
        70, 1, 72, "hours");

    public static readonly Tunable<int> MarketingMetaBackdateLimitHours = Int(
        "marketing.meta_backdate_limit_hours", AreaMarketing, "Meta purchase age limit",
        "Meta rejects a server event whose time is older than 7 days (168 hours). A purchase older than this is not sent, is recorded as skipped with the reason and is listed as not recoverable in the purchase recovery report. Default 160, range 1 to 168.",
        160, 1, 168, "hours");

    public static readonly Tunable<bool> MarketingReconcileApplyEnabled = Bool(
        "marketing.reconcile_apply_enabled", AreaMarketing, "Allow purchase recovery to queue sends",
        "The purchase recovery report (POST /v1/admin/marketing-analytics/reconcile-purchases) always previews. Only when this is on, and the request also confirms, does Apply put missing purchases back on the send queue. It never sends a purchase twice and never invents consent. Default off.",
        false);

    public static readonly Tunable<int> MarketingReconcileMaxOrdersPerRun = Int(
        "marketing.reconcile_max_orders_per_run", AreaMarketing, "Purchase recovery orders per run",
        "The most orders one purchase recovery call looks at, newest first. A request can ask for fewer, never more. Default 100, range 1 to 500.",
        100, 1, 500, "orders");
}

namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// Admin &gt; Email Campaigns tunables (owner handover V4.0, 8 Nov 2026). Every number, switch and address the campaign tool depends
/// on is editable from Admin &gt; Settings &gt; All backend tunables. See <see cref="Tunables"/>.
/// </summary>
public static partial class Tunables
{
    private const string AreaEmailCampaigns = "Email campaigns";

    public static readonly Tunable<bool> EmailCampaignSendingEnabled = Bool(
        "emailcampaign.sending_enabled", AreaEmailCampaigns, "Allow real campaign sends",
        "Master switch for sending campaign rounds to candidates. OFF by default: switch it on only after you have seen a real received test email, the audience counts and the provider allowance, and confirmed there is no extra cost. Test emails to yourself always work. Turning it off pauses delivery of any round already queued; nothing is lost.",
        false);

    public static readonly Tunable<int> EmailCampaignSendsPerMinute = Int(
        "emailcampaign.sends_per_minute", AreaEmailCampaigns, "Sending speed",
        "The most campaign emails sent per minute. A gentle speed protects the sender reputation and leaves room for sign-in codes and password resets.",
        60, 1, 600, "per minute");

    public static readonly Tunable<int> EmailCampaignWorkerIntervalSeconds = Int(
        "emailcampaign.worker_interval_seconds", AreaEmailCampaigns, "Sender check interval",
        "How often the sender looks for queued campaign emails, scheduled rounds and stuck messages.",
        5, 1, 60, "seconds");

    public static readonly Tunable<int> EmailCampaignMaxAttempts = Int(
        "emailcampaign.max_attempts", AreaEmailCampaigns, "Send attempts per person",
        "A message the mail server refused with a temporary error (4xx) or could not reach is tried again with growing waits, up to this many times in total. Any other failure is final and is never retried automatically, so nobody receives the same campaign email twice by accident.",
        3, 1, 10, "attempts");

    public static readonly Tunable<int> EmailCampaignStaleSendingMinutes = Int(
        "emailcampaign.stale_sending_minutes", AreaEmailCampaigns, "Stuck message timeout",
        "A message the sender picked up but never recorded as sent or failed (for example the server restarted mid-send) is marked 'failed - unconfirmed' after this long. It is never sent again automatically, because the mail server may already have accepted it.",
        15, 5, 240, "minutes");

    public static readonly Tunable<int> EmailCampaignMaxRoundSize = Int(
        "emailcampaign.max_round_size", AreaEmailCampaigns, "Largest single send round",
        "A safety ceiling on how many people one round may reach, however large 'All remaining' is.",
        5000, 1, 200000, "people");

    public static readonly Tunable<string> EmailCampaignDefaultAudience = Choice(
        "emailcampaign.default_audience", AreaEmailCampaigns, "Default audience for new campaigns",
        "'all_registered' reaches every verified account that has not unsubscribed or been suppressed (Google and Apple sign-ins included). 'opted_in' reaches only accounts that ticked the marketing box at sign-up. Each campaign can still choose its own.",
        "all_registered", ["all_registered", "opted_in"]);

    public static readonly Tunable<string> EmailCampaignReplyTo = Text(
        "emailcampaign.reply_to", AreaEmailCampaigns, "Reply-to mailbox",
        "Where a candidate's reply to a campaign email goes. Use a mailbox someone reads.",
        "support@oetwithdrhesham.co.uk");

    public static readonly Tunable<string> EmailCampaignSupportEmail = Text(
        "emailcampaign.support_email", AreaEmailCampaigns, "Support address in the footer",
        "The support contact shown in the footer of every campaign email.",
        "support@oetwithdrhesham.co.uk");

    public static readonly Tunable<string> EmailCampaignBrandName = Text(
        "emailcampaign.brand_name", AreaEmailCampaigns, "Brand name in the email header",
        "The name shown in the header and footer of every campaign email.",
        "OET with Dr Ahmed Hesham");

    public static readonly Tunable<string> EmailCampaignFooterCredit = Text(
        "emailcampaign.footer_credit", AreaEmailCampaigns, "Optional footer credit",
        "An optional discreet line at the very bottom, for example 'A ProHealth Digital LLC service'. Blank shows nothing.",
        "");

    public static readonly Tunable<string> EmailCampaignProviderLabel = Text(
        "emailcampaign.provider_label", AreaEmailCampaigns, "Mail provider and plan",
        "Plain-words name of the service that delivers campaign email, shown on the send review so the owner always sees what is being used.",
        "Brevo SMTP relay (Starter plan)");

    public static readonly Tunable<int> EmailCampaignCapacityRemaining = Int(
        "emailcampaign.capacity_remaining", AreaEmailCampaigns, "Provider emails left (as of the date below)",
        "How many emails the provider's plan still allowed on the 'as of' date below, read from the provider's own dashboard. The send review subtracts the campaign emails sent since then and the reserve below. Update it whenever you check the dashboard. A campaign larger than what is left is blocked so it can never cause an extra charge.",
        4386, 0, 100000000, "emails");

    public static readonly Tunable<string> EmailCampaignCapacityAsOf = Text(
        "emailcampaign.capacity_as_of", AreaEmailCampaigns, "Allowance date (YYYY-MM-DD)",
        "The date you read the figure above from the provider's dashboard.",
        "2026-11-08");

    public static readonly Tunable<string> EmailCampaignCapacityRenewsOn = Text(
        "emailcampaign.capacity_renews_on", AreaEmailCampaigns, "Allowance renews on (YYYY-MM-DD)",
        "When the provider's allowance resets. After this date the figure above is out of date and sending is blocked until you enter the new one.",
        "2026-11-23");

    public static readonly Tunable<int> EmailCampaignCapacityReserve = Int(
        "emailcampaign.capacity_reserve", AreaEmailCampaigns, "Emails kept back for sign-in codes",
        "Campaigns never use the last part of the allowance, so sign-in codes, email verification and password resets (which share the same allowance) always have room.",
        500, 0, 1000000, "emails");

    public static readonly Tunable<string> EmailCampaignCookieDomain = Text(
        "emailcampaign.cookie_domain", AreaEmailCampaigns, "Coupon hand-off cookie domain",
        "The parent domain the campaign link cookie is set on so a coupon survives a move between the website, the Web App and sign-in (for example '.oetwithdrhesham.co.uk'). Blank keeps it to the address that served the link.",
        ".oetwithdrhesham.co.uk");

    public static readonly Tunable<int> EmailCampaignCookieDays = Int(
        "emailcampaign.cookie_days", AreaEmailCampaigns, "How long a coupon waits after the click",
        "After a candidate clicks a campaign button, the campaign's coupon is offered at checkout for this many days.",
        14, 1, 90, "days");

    public static readonly Tunable<IReadOnlyList<string>> EmailCampaignAllowedHosts = Csv(
        "emailcampaign.allowed_external_hosts", AreaEmailCampaigns, "Approved external hosts",
        "Comma-separated website names a campaign button may link to besides your own sites, for example 'youtube.com, eventbrite.co.uk'. Blank allows any public https address that passes the link checks.",
        "");

    public static readonly Tunable<int> EmailCampaignTestMaxPerDay = Int(
        "emailcampaign.test_max_per_day", AreaEmailCampaigns, "Test emails per admin per day",
        "How many test emails one admin may send in 24 hours. Tests use the same provider allowance as real sends.",
        30, 1, 500, "tests");

    public static readonly Tunable<int> EmailCampaignImageMaxKb = Int(
        "emailcampaign.image_max_kb", AreaEmailCampaigns, "Poster size limit",
        "The largest poster image (JPG, PNG or WEBP) that can be uploaded. Large images load slowly on mobile.",
        2048, 100, 10240, "KB");
}

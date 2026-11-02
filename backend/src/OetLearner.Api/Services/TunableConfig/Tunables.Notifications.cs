namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// Notifications, e-mail reminders and admin alert thresholds (backlog EN-01 .. EN-06). Read at the point of use, so a change applies
/// within about 20 seconds. Defaults equal the values the code carried before 2026-10-23.
/// </summary>
public static partial class Tunables
{
    private const string AreaNotifications = "Notifications and email";

    // ── EN-01 notification inbox retention (used by the data-retention sweep) ──────────────────
    public static readonly Tunable<int> NotifyInboxRetentionDays = Int(
        "notify.inbox_retention_days", AreaNotifications, "Notification inbox retention",
        "Notifications in a learner's inbox older than this are deleted by the data-retention sweep. 0 turns the deletion off.", 180, 0, 3650, "days");

    public static readonly Tunable<int> NotifyInboxStaleUnreadDays = Int(
        "notify.inbox_stale_unread_days", AreaNotifications, "Unread notifications auto-read after",
        "Unread inbox items older than this are marked read so the bell badge does not stay at 99+. They stay visible under All. 0 turns it off.", 14, 0, 365, "days");

    // ── EN-02 maintenance-job thresholds ───────────────────────────────────────────────────────
    public static readonly Tunable<int> NotifyRenewalReminderDays = Int(
        "notify.renewal_reminder_days", AreaNotifications, "Renewal reminder lead time",
        "Active subscriptions renewing within this many days get a renewal reminder.", 7, 1, 60, "days");

    public static readonly Tunable<int> NotifySlaAlertLeadHours = Int(
        "notify.sla_alert_lead_hours", AreaNotifications, "Expert SLA warning lead time",
        "An expert is warned when a claimed review is due within this many hours.", 24, 1, 168, "hours");

    public static readonly Tunable<int> NotifyLowCreditThreshold = Int(
        "notify.low_credit_threshold", AreaNotifications, "Low review-credit nudge",
        "A learner with fewer review credits than this gets a top-up nudge (0 sends none).", 3, 0, 100, "credits");

    public static readonly Tunable<int> NotifyInactiveNudgeDays = Int(
        "notify.inactive_nudge_days", AreaNotifications, "Inactive learner nudge",
        "A learner with no activity for this many days gets a come-back nudge.", 7, 1, 365, "days");

    // ── EN-03 reminder schedules ───────────────────────────────────────────────────────────────
    public static readonly Tunable<int> NotifyStudyPlanTickMinutes = Int(
        "notify.study_plan_tick_minutes", AreaNotifications, "Study-plan reminder check interval",
        "How often study-plan reminders are checked. Keep it at 60 or less so every local hour is seen.", 15, 1, 60, "minutes");

    public static readonly Tunable<int> NotifyStudyPlanMaxLearnersPerTick = Int(
        "notify.study_plan_max_learners_per_tick", AreaNotifications, "Study-plan reminder learners per check",
        "Most learners with an active plan examined per check.", 500, 10, 5000, "learners");

    public static readonly Tunable<int> NotifyStudyPlanMorningHour = Int(
        "notify.study_plan_morning_hour", AreaNotifications, "Daily plan reminder hour",
        "Learner-local hour (0 to 23) of the daily 'today's plan is ready' reminder.", 8, 0, 23, "hour");

    public static readonly Tunable<int> NotifyStudyPlanDueHour = Int(
        "notify.study_plan_due_hour", AreaNotifications, "Task-due reminder hour",
        "Learner-local hour (0 to 23) of the reminder for plan tasks due today and still open.", 16, 0, 23, "hour");

    public static readonly Tunable<int> NotifyStudyPlanEveningHour = Int(
        "notify.study_plan_evening_hour", AreaNotifications, "Weak-skill nudge hour",
        "Learner-local hour (0 to 23) of the evening weak-skill nudge.", 20, 0, 23, "hour");

    public static readonly Tunable<int> NotifyMockReminderTickMinutes = Int(
        "notify.mock_reminder_tick_minutes", AreaNotifications, "Mock booking reminder check interval",
        "How often upcoming mock bookings are checked for a reminder. Must stay at 5 or less so the 30-minute reminder still lands in its window.", 5, 1, 5, "minutes");

    public static readonly Tunable<IReadOnlyList<string>> NotifyMockReminderOffsetsMinutes = Csv(
        "notify.mock_reminder_offsets_minutes", AreaNotifications, "Mock booking reminder times",
        "Minutes before a mock booking when a reminder is sent, separated by commas. Recognised times: 1440 (24 hours), 120 (2 hours), 60 (1 hour), 30 and 15 minutes. "
        + "A booking gets at most one reminder per listed time, and when several listed times are already past (a late booking) only the nearest one is sent, so nobody receives a burst. "
        + "The 60-minute reminder is a protected service notice. Default 1440,60.",
        "1440,60");

    public static readonly Tunable<int> NotifyMockReminderMaxBookingsPerTick = Int(
        "notify.mock_reminder_max_bookings_per_tick", AreaNotifications, "Mock reminder bookings per check",
        "Most upcoming mock bookings examined per check.", 500, 10, 5000, "bookings");

    public static readonly Tunable<int> NotifyDigestLocalHour = Int(
        "notify.digest_local_hour", AreaNotifications, "Notification digest hour",
        "Recipient-local hour (0 to 23) when the next-day notification digest is sent.", 8, 0, 23, "hour");

    // ── EN-04 delivery and feed caps ───────────────────────────────────────────────────────────
    public static readonly Tunable<int> NotifyFeedMaxItems = Int(
        "notify.feed_max_items", AreaNotifications, "Notification feed length",
        "Most notifications loaded into a learner's feed (older ones stay in the database).", 500, 50, 5000, "items");

    public static readonly Tunable<int> NotifyFeedMaxPageSize = Int(
        "notify.feed_max_page_size", AreaNotifications, "Notification page size limit",
        "Largest page of notifications (or admin notification rows) one request may ask for.", 100, 10, 500, "items");

    public static readonly Tunable<int> NotifyCampaignRecipientBatch = Int(
        "notify.campaign_recipient_batch", AreaNotifications, "Campaign recipients per batch",
        "How many recipients one notification campaign step processes at a time.", 500, 10, 5000, "recipients");

    public static readonly Tunable<int> NotifyEmailWebhookFallbackHours = Int(
        "notify.email_webhook_fallback_hours", AreaNotifications, "E-mail event attribution window",
        "When an e-mail provider event cannot be matched to a message, it is credited to the newest accepted e-mail of the last this-many hours.", 24, 1, 168, "hours");

    // ── EN-05 admin alert thresholds ───────────────────────────────────────────────────────────
    public static readonly Tunable<int> NotifyAlertStuckReviewHours = Int(
        "notify.alert_stuck_review_hours", AreaNotifications, "Stuck review alert",
        "A review request still queued after this many hours raises the Stuck Reviews alert.", 48, 1, 720, "hours");

    public static readonly Tunable<int> NotifyAlertPublishBacklogWarn = Int(
        "notify.alert_publish_backlog_warn", AreaNotifications, "Publish backlog warning",
        "The publish backlog alert turns from information to warning at this many waiting items.", 5, 1, 1000, "items");

    public static readonly Tunable<int> NotifyAlertDeviceChurnDays = Int(
        "notify.alert_device_churn_days", AreaNotifications, "Device-change alert window",
        "Device-change attempts blocked by the cooldown are counted over this many days.", 7, 1, 90, "days");

    public static readonly Tunable<int> NotifyAlertMassPlaybackSessions = Int(
        "notify.alert_mass_playback_sessions", AreaNotifications, "Mass playback alert",
        "An account that starts this many new video sessions in 24 hours raises the Mass Playback alert.", 40, 5, 1000, "sessions");

    public static readonly Tunable<int> NotifyAdminHealthWindowHours = Int(
        "notify.admin_health_window_hours", AreaNotifications, "Notification health window",
        "The admin notification health panel counts deliveries and failures over this many hours.", 24, 1, 720, "hours");

    public static readonly Tunable<int> NotifyAdminFailureQueueSize = Int(
        "notify.admin_failure_queue_size", AreaNotifications, "Failure queue rows shown",
        "How many recent failed deliveries the admin notification health panel lists.", 25, 5, 200, "rows");

    // ── EN-06 notification proof harness ───────────────────────────────────────────────────────
    public static readonly Tunable<bool> NotifyProofHarnessEnabled = Bool(
        "notify.proof_harness_enabled", AreaNotifications, "Notification proof harness",
        "Lets an admin trigger real test notifications to a chosen address for delivery proof. Leave off unless proving delivery; development builds always allow it.", false, configKey: "NotificationProofHarness:Enabled");
}

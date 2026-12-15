namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// Admin &gt; Webinars tunables (owner brief 21 Nov 2026, docs/WEBINARS.md). Every default, limit and wording the webinar module
/// relies on is editable from Admin &gt; Settings &gt; All backend tunables. Per-event wording lives on the webinar itself.
/// </summary>
public static partial class Tunables
{
    private const string AreaWebinars = "Webinars";

    public static readonly Tunable<int> WebinarWorkerIntervalSeconds = Int(
        "webinars.worker_interval_seconds", AreaWebinars, "Webinar worker interval",
        "How often the webinar worker sends queued invitations, retries Zoom registrations, sends reminders and reads attendance reports.",
        15, 5, 300, "seconds");

    public static readonly Tunable<int> WebinarEmailMaxAttempts = Int(
        "webinars.email_max_attempts", AreaWebinars, "Invitation send attempts",
        "A webinar email the mail server refused with a temporary error, or that could not be sent because the provider was unreachable, is tried again with growing waits up to this many times. After that it shows as failed in Admin with a Resend button.",
        6, 1, 20, "attempts");

    public static readonly Tunable<int> WebinarEmailStaleSendingMinutes = Int(
        "webinars.email_stale_sending_minutes", AreaWebinars, "Stuck invitation timeout",
        "An email the worker picked up but never recorded as sent or failed (for example the server restarted mid-send) is marked 'unconfirmed' after this long. It is never re-sent automatically, because the provider may already have delivered it; use Resend in Admin.",
        15, 5, 240, "minutes");

    public static readonly Tunable<int> WebinarZoomMaxAttempts = Int(
        "webinars.zoom_max_attempts", AreaWebinars, "Zoom registration attempts",
        "How many times the worker tries to create a registrant in Zoom (with growing waits) before the registration is shown as failed and an admin alert is raised. The registration itself is never lost.",
        10, 1, 50, "attempts");

    public static readonly Tunable<string> WebinarBrandName = Text(
        "webinars.brand_name", AreaWebinars, "Brand name in webinar emails",
        "Shown in the header of every webinar email.",
        "OET with Dr Ahmed Hesham");

    public static readonly Tunable<string> WebinarSupportEmail = Text(
        "webinars.support_email", AreaWebinars, "Support address ({{support_email}})",
        "The support contact shown in webinar emails and pages, and the value of {{support_email}}.",
        "support@oetwithdrhesham.co.uk");

    public static readonly Tunable<string> WebinarReplyTo = Text(
        "webinars.reply_to", AreaWebinars, "Reply-to mailbox",
        "Where a registrant's reply to a webinar email goes. Use a mailbox someone reads. Blank = the support address.",
        "support@oetwithdrhesham.co.uk");

    public static readonly Tunable<string> WebinarAlertEmail = Text(
        "webinars.alert_email", AreaWebinars, "Admin alert address",
        "Receives an alert when a webinar invitation or a Zoom registration fails for good, or an attendance sync keeps failing. Blank = the support address.",
        "support@oetwithdrhesham.co.uk");

    public static readonly Tunable<int> WebinarJoinMinutesBefore = Int(
        "webinars.join_minutes_before", AreaWebinars, "Join button opens before the start",
        "How many minutes before the start the Join button appears in the candidate's account.",
        15, 0, 1440, "minutes");

    public static readonly Tunable<int> WebinarJoinMinutesAfterEnd = Int(
        "webinars.join_minutes_after_end", AreaWebinars, "Join button stays after the scheduled end",
        "How many minutes after the scheduled end the Join button stays available (overruns).",
        30, 0, 600, "minutes");

    public static readonly Tunable<bool> WebinarPublicJoinEnabled = Bool(
        "webinars.public_join_enabled", AreaWebinars, "Public join link (no registration)",
        "On (default): the public join link of a webinar (shown on its Zoom tab) lets anyone who clicks it into the Zoom meeting without registering or filling in any form. Off: the link shows 'not available' and only the personal links from website registrations work.",
        true);

    public static readonly Tunable<int> WebinarPublicJoinHoursBefore = Int(
        "webinars.public_join_hours_before", AreaWebinars, "Public join link opens before the start",
        "How many hours before the start the public join link starts working. It stays open until the scheduled end plus the 'Join button stays after the scheduled end' minutes.",
        12, 1, 168, "hours");

    public static readonly Tunable<int> WebinarZoomCallTimeoutSeconds = Int(
        "webinars.zoom_call_timeout_seconds", AreaWebinars, "Zoom registrant call time limit",
        "How long one request to Zoom to create a registrant may take before it is stopped and tried once more on a fresh connection. A stuck call otherwise holds a visitor on the public join link for minutes.",
        15, 5, 60, "seconds");

    public static readonly Tunable<int> WebinarPublicJoinPerIpPerHour = Int(
        "webinars.public_join_per_ip_per_hour", AreaWebinars, "Public join clicks per network per hour",
        "The most new guest joins one network address may make in an hour (bot protection). A guest who comes back from the same browser is not counted again. Raise it if many people on one shared network join together.",
        60, 1, 5000, "joins");

    public static readonly Tunable<string> WebinarPublicJoinEmailDomain = Text(
        "webinars.public_join_email_domain", AreaWebinars, "Placeholder email domain for public-link guests",
        "Zoom needs an email for every joiner. Public-link guests get a made-up address on this domain (for example ab12cd34@public-join.oetwithdrhesham.co.uk). Nothing is ever sent to it. Change it only if Zoom refuses the default.",
        "public-join.oetwithdrhesham.co.uk");

    public static readonly Tunable<int> WebinarResendMaxPerDay = Int(
        "webinars.resend_max_per_day", AreaWebinars, "Self-service resends per registration per day",
        "How many times a registrant may ask for the invitation to be sent again within 24 hours (abuse protection). Admin resends are not limited.",
        3, 0, 20, "resends");

    public static readonly Tunable<int> WebinarResendMinIntervalMinutes = Int(
        "webinars.resend_min_interval_minutes", AreaWebinars, "Minimum gap between self-service resends",
        "A second resend request within this many minutes is refused politely.",
        5, 0, 1440, "minutes");

    public static readonly Tunable<int> WebinarRegistrationsPerIpPerHour = Int(
        "webinars.registrations_per_ip_per_hour", AreaWebinars, "Registrations per network per hour",
        "The most registration or resend requests one network address may make in an hour across all webinars (bot and spam protection).",
        20, 1, 1000, "requests");

    public static readonly Tunable<int> WebinarMinFormSeconds = Int(
        "webinars.min_form_seconds", AreaWebinars, "Minimum time to fill the form",
        "A registration submitted faster than this after the page loaded is treated as a bot and refused with a polite message.",
        3, 0, 60, "seconds");

    public static readonly Tunable<string> WebinarPrivacyPolicyVersion = Text(
        "webinars.privacy_policy_version", AreaWebinars, "Privacy notice version",
        "Recorded with every registration as the privacy notice the person saw. Change it whenever the privacy notice changes.",
        "2026-11-21");

    public static readonly Tunable<string> WebinarPrivacyNotice = Text(
        "webinars.privacy_notice", AreaWebinars, "Privacy notice under the form",
        "Shown under every registration form. Keep it short; it links to the full privacy policy.",
        "We use your details only to register you for this webinar, send your joining link and reminders, and report attendance. Marketing emails are sent only if you tick the box above. See our privacy policy.");

    public static readonly Tunable<string> WebinarPrivacyPolicyUrl = Text(
        "webinars.privacy_policy_url", AreaWebinars, "Privacy policy address",
        "The full privacy policy linked from the registration form.",
        "https://app.oetwithdrhesham.co.uk/privacy");

    public static readonly Tunable<string> WebinarMarketingConsentLabel = Text(
        "webinars.marketing_consent_label", AreaWebinars, "Marketing opt-in wording",
        "The optional, unticked opt-in on the registration form. Registration never depends on it.",
        "Yes, send me occasional emails about OET courses, offers and future webinars. I can unsubscribe at any time.");

    public static readonly Tunable<IReadOnlyList<string>> WebinarProfessions = Csv(
        "webinars.professions", AreaWebinars, "Profession choices",
        "The professions offered on the registration form and in the event editor, comma separated.",
        "Medicine,Nursing,Pharmacy,Physiotherapy,Dentistry,Allied Health,Other");

    public static readonly Tunable<string> WebinarDefaultTimeZone = Text(
        "webinars.default_time_zone", AreaWebinars, "Default event time zone",
        "The IANA time zone a new webinar starts with (for example Europe/London or Africa/Cairo). Each event can choose its own.",
        "Europe/London");

    public static readonly Tunable<string> WebinarDefaultPresenter = Text(
        "webinars.default_presenter", AreaWebinars, "Default presenter",
        "The presenter a new webinar starts with.",
        "Dr Ahmed Hesham");

    public static readonly Tunable<int> WebinarDefaultDurationMinutes = Int(
        "webinars.default_duration_minutes", AreaWebinars, "Default duration",
        "The duration a new webinar starts with.",
        60, 10, 600, "minutes");

    public static readonly Tunable<IReadOnlyList<string>> WebinarEmailExtraTimeZones = Csv(
        "webinars.email_extra_time_zones", AreaWebinars, "Time conversions shown in emails",
        "Besides the event's own time zone, webinar emails show the start time in these IANA time zones, comma separated (for example 'Europe/London,Africa/Cairo,Asia/Riyadh'). Blank shows only the event time zone.",
        "Europe/London,Africa/Cairo,Asia/Riyadh");

    public static readonly Tunable<string> WebinarDefaultReminderHours = Text(
        "webinars.default_reminder_hours", AreaWebinars, "Default reminders (hours before)",
        "Reminder times a new webinar starts with, in hours before the start, comma separated (for example '24,1').",
        "24,1");

    public static readonly Tunable<string> WebinarDefaultConfirmationSubject = Text(
        "webinars.default_confirmation_subject", AreaWebinars, "Default confirmation subject",
        "The confirmation subject a new webinar starts with. Variables: {{first_name}}, {{webinar_title}}, {{webinar_date}}, {{webinar_time}}, {{timezone}}.",
        "Your OET webinar registration is confirmed: {{webinar_title}}");

    public static readonly Tunable<string> WebinarDefaultConfirmationPreheader = Text(
        "webinars.default_confirmation_preheader", AreaWebinars, "Default confirmation preview text",
        "The inbox preview text a new webinar starts with.",
        "{{webinar_date}} at {{webinar_time}} ({{timezone}}). Your personal Zoom link is inside.");

    public static readonly Tunable<string> WebinarDefaultConfirmationBody = Text(
        "webinars.default_confirmation_body", AreaWebinars, "Default confirmation message",
        "The confirmation message a new webinar starts with. It must contain {{join_url}}. Variables: {{first_name}}, {{webinar_title}}, {{presenter}}, {{webinar_date}}, {{webinar_time}}, {{timezone}}, {{duration}}, {{join_url}}, {{support_email}}, {{calendar_url}}, {{account_url}}.",
        "Dear {{first_name}},\n\nYou are registered for **{{webinar_title}}** with {{presenter}}.\n\n**When:** {{webinar_date}} at {{webinar_time}} ({{timezone}}), {{duration}}.\n\n**Your personal joining link:** {{join_url}}\n\nThis link is personal to you, so please do not share it. Join a few minutes early from a quiet place with a stable connection; the Zoom app or a web browser both work.\n\n[Add to calendar]({{calendar_url}})\n\nQuestions? Email {{support_email}}.");

    public static readonly Tunable<string> WebinarDefaultCtaLabel = Text(
        "webinars.default_cta_label", AreaWebinars, "Default button label",
        "The Join button label a new webinar starts with.",
        "Join on Zoom");

    public static readonly Tunable<string> WebinarPendingSubject = Text(
        "webinars.pending_subject", AreaWebinars, "Pending-approval email subject",
        "Sent when Zoom holds a registration for approval. No joining link is included until it is approved.",
        "Your webinar registration is pending: {{webinar_title}}");

    public static readonly Tunable<string> WebinarPendingBody = Text(
        "webinars.pending_body", AreaWebinars, "Pending-approval email message",
        "Variables as for the confirmation email, except {{join_url}} (there is no link yet).",
        "Dear {{first_name}},\n\nThank you for registering for **{{webinar_title}}** on {{webinar_date}} at {{webinar_time}} ({{timezone}}).\n\nYour registration is **pending approval**. As soon as it is approved we will email your personal joining link.\n\nQuestions? Email {{support_email}}.");

    public static readonly Tunable<string> WebinarRescheduledSubject = Text(
        "webinars.rescheduled_subject", AreaWebinars, "Rescheduled email subject",
        "Sent to every active registrant when an admin reschedules a webinar and chooses to notify them.",
        "New date and time: {{webinar_title}}");

    public static readonly Tunable<string> WebinarRescheduledBody = Text(
        "webinars.rescheduled_body", AreaWebinars, "Rescheduled email message",
        "Variables as for the confirmation email plus {{previous_time}} and {{admin_message}}.",
        "Dear {{first_name}},\n\n**{{webinar_title}}** has moved. The previous time ({{previous_time}}) no longer applies.\n\n**New time:** {{webinar_date}} at {{webinar_time}} ({{timezone}}), {{duration}}.\n\n{{admin_message}}\n\n**Your joining link:** {{join_url}}\n\nQuestions? Email {{support_email}}.");

    public static readonly Tunable<string> WebinarUpdatedSubject = Text(
        "webinars.updated_subject", AreaWebinars, "New joining link email subject",
        "Sent when the Zoom session behind a webinar is replaced, so every registrant gets their new personal link.",
        "Your new joining link: {{webinar_title}}");

    public static readonly Tunable<string> WebinarUpdatedBody = Text(
        "webinars.updated_body", AreaWebinars, "New joining link email message",
        "Variables as for the confirmation email plus {{admin_message}}. The old link no longer works.",
        "Dear {{first_name}},\n\nThe Zoom session for **{{webinar_title}}** has changed, so your previous link no longer works.\n\n**When:** {{webinar_date}} at {{webinar_time}} ({{timezone}}).\n\n{{admin_message}}\n\n**Your new personal joining link:** {{join_url}}\n\nQuestions? Email {{support_email}}.");

    public static readonly Tunable<string> WebinarCancelledSubject = Text(
        "webinars.cancelled_subject", AreaWebinars, "Cancellation email subject",
        "Sent to every active registrant when an admin cancels a webinar and chooses to notify them.",
        "Cancelled: {{webinar_title}}");

    public static readonly Tunable<string> WebinarCancelledBody = Text(
        "webinars.cancelled_body", AreaWebinars, "Cancellation email message",
        "Variables: {{first_name}}, {{webinar_title}}, {{webinar_date}}, {{webinar_time}}, {{timezone}}, {{admin_message}}, {{support_email}}. No joining link is included.",
        "Dear {{first_name}},\n\nWe are sorry: **{{webinar_title}}**, planned for {{webinar_date}} at {{webinar_time}} ({{timezone}}), has been cancelled. Your joining link will not work.\n\n{{admin_message}}\n\nQuestions? Email {{support_email}}.");

    public static readonly Tunable<string> WebinarReminderSubject = Text(
        "webinars.reminder_subject", AreaWebinars, "Reminder email subject",
        "Variables as for the confirmation email plus {{starts_in}} (for example '24 hours').",
        "Starts in {{starts_in}}: {{webinar_title}}");

    public static readonly Tunable<string> WebinarReminderBody = Text(
        "webinars.reminder_body", AreaWebinars, "Reminder email message",
        "Variables as for the confirmation email plus {{starts_in}}. Must contain {{join_url}}.",
        "Dear {{first_name}},\n\nA reminder that **{{webinar_title}}** starts in {{starts_in}}: {{webinar_date}} at {{webinar_time}} ({{timezone}}).\n\n**Your personal joining link:** {{join_url}}\n\nQuestions? Email {{support_email}}.");

    public static readonly Tunable<string> WebinarDefaultFollowUpSubject = Text(
        "webinars.default_follow_up_subject", AreaWebinars, "Default thank-you subject",
        "The optional after-webinar email subject a new webinar starts with.",
        "Thank you for joining {{webinar_title}}");

    public static readonly Tunable<string> WebinarDefaultFollowUpBody = Text(
        "webinars.default_follow_up_body", AreaWebinars, "Default thank-you message",
        "Variables: {{first_name}}, {{webinar_title}}, {{recording_url}}, {{support_email}}, {{account_url}}.",
        "Dear {{first_name}},\n\nThank you for registering for **{{webinar_title}}**.\n\nIf the replay is available you can watch it here: {{recording_url}}\n\nQuestions? Email {{support_email}}.");

    public static readonly Tunable<int> WebinarAttendanceSyncDelayMinutes = Int(
        "webinars.attendance_sync_delay_minutes", AreaWebinars, "First attendance sync after the end",
        "Zoom publishes participant reports a little after a session ends. The first automatic attendance sync runs this long after the scheduled end.",
        45, 5, 1440, "minutes");

    public static readonly Tunable<int> WebinarAttendanceSyncRetryMinutes = Int(
        "webinars.attendance_sync_retry_minutes", AreaWebinars, "Attendance sync retry interval",
        "While a Zoom report is unavailable or incomplete, the worker tries again after this long.",
        60, 10, 1440, "minutes");

    public static readonly Tunable<int> WebinarAttendanceSyncMaxAttempts = Int(
        "webinars.attendance_sync_max_attempts", AreaWebinars, "Automatic attendance sync attempts",
        "After this many automatic tries the worker stops and the admin uses Re-sync. Registrants stay Unverified, never wrongly absent.",
        12, 1, 100, "attempts");

    public static readonly Tunable<IReadOnlyList<string>> WebinarAttendanceStaffEmails = Csv(
        "webinars.attendance_staff_emails", AreaWebinars, "Host and panelist emails",
        "Zoom participants with these emails (the host, co-hosts, panelists) are not counted as unmatched participants. Unmatched participants keep un-matched registrants Unverified instead of Not attended.",
        "");

    public static readonly Tunable<int> WebinarRetentionDays = Int(
        "webinars.registrant_retention_days", AreaWebinars, "Keep registrant personal data for",
        "Registrant names, emails and phone numbers are removed this many days after a webinar ends (counts and attendance totals stay). 0 keeps them until an admin erases them.",
        730, 0, 3650, "days");

    public static readonly Tunable<int> WebinarImageMaxKb = Int(
        "webinars.image_max_kb", AreaWebinars, "Poster and speaker photo size limit",
        "The largest poster or speaker photo (JPG, PNG or WEBP) that can be uploaded.",
        2048, 100, 10240, "KB");

    public static readonly Tunable<int> WebinarTestEmailsPerDay = Int(
        "webinars.test_emails_per_day", AreaWebinars, "Test emails per admin per day",
        "How many webinar test emails one admin may send in 24 hours.",
        30, 1, 500, "tests");
}

namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// Mock Examination Centre tunables (owner brief v1.0, 07 Dec 2026; docs/MOCK-EXAM-CENTRE-2026-12-07.md). The release
/// mode, staff test list, policy values, deadlines and worker timings are all editable from Admin &gt; Settings &gt; All
/// backend tunables. Prices, currency, validity, entitlement counts and eligible professions live on the Mock Exam
/// products themselves (Admin &gt; Mock Exams &gt; Products). Values marked "owner approval" must be confirmed before launch.
/// </summary>
public static partial class Tunables
{
    private const string AreaMockExams = "Mock Exams";

    public static readonly Tunable<string> MockExamsReleaseMode = Choice(
        "mockexams.release_mode", AreaMockExams, "Release mode",
        "coming_soon: every surface shows Coming Soon; checkout, content and exam APIs are blocked. staff_only: only the learner accounts listed in 'Staff test accounts' can buy and sit Mocks (QA). public: open to everyone. Public launch needs the owner's written approval.",
        "coming_soon", ["coming_soon", "staff_only", "public"]);

    public static readonly Tunable<IReadOnlyList<string>> MockExamsStaffEmails = Csv(
        "mockexams.staff_emails", AreaMockExams, "Staff test accounts",
        "Comma-separated learner e-mail addresses that may use the Mock Exam Centre while the release mode is staff_only. Ignored in the other modes.",
        "");

    public static readonly Tunable<string> MockExamsPolicyVersion = Text(
        "mockexams.policy_version", AreaMockExams, "Speaking booking policy version",
        "Stored with every acceptance of the reschedule/forfeit warning. Change it whenever the policy wording or limits change.",
        "2026-12-07.v1");

    public static readonly Tunable<int> MockExamsRescheduleLimit = Int(
        "mockexams.reschedule_limit", AreaMockExams, "Reschedules allowed per appointment (owner approval)",
        "How many times a candidate may move one real-mentor Speaking appointment. Shown to the candidate before booking. Exact value needs owner approval before launch.",
        1, 0, 10, "reschedules");

    public static readonly Tunable<int> MockExamsRescheduleMinNoticeHours = Int(
        "mockexams.reschedule_min_notice_hours", AreaMockExams, "Reschedule cut-off (owner approval)",
        "A candidate may reschedule only when the appointment starts at least this many hours from now. Shown to the candidate before booking. Exact value needs owner approval before launch.",
        24, 0, 336, "hours");

    public static readonly Tunable<string> MockExamsNoShowPolicy = Choice(
        "mockexams.no_show_policy", AreaMockExams, "Candidate no-show handling (owner approval)",
        "admin_review: a no-show recorded by the mentor waits for an admin decision (rebook or close); no penalty is applied automatically. forfeit: a confirmed candidate no-show closes Speaking as Not Completed. Never a fee.",
        "admin_review", ["admin_review", "forfeit"]);

    public static readonly Tunable<int> MockExamsNoShowGraceMinutes = Int(
        "mockexams.no_show_grace_minutes", AreaMockExams, "No-show grace period",
        "Minutes after the appointment start before the mentor may record a candidate no-show.",
        15, 0, 120, "minutes");

    public static readonly Tunable<int> MockExamsMentorSessionMinutes = Int(
        "mockexams.mentor_session_minutes", AreaMockExams, "Real-mentor Speaking appointment length",
        "Length of the calendar slot reserved for a two-card real-mentor Speaking exam. Only mentor slots at least this long are offered.",
        30, 20, 120, "minutes");

    public static readonly Tunable<int> MockExamsMentorLeadMinutes = Int(
        "mockexams.mentor_lead_minutes", AreaMockExams, "Gap after the written exam",
        "A real-mentor appointment must start at least this many minutes after the latest possible end of Listening, Reading and Writing, so it can never overlap them.",
        30, 0, 720, "minutes");

    public static readonly Tunable<int> MockExamsBookingHorizonDays = Int(
        "mockexams.booking_horizon_days", AreaMockExams, "Booking window",
        "How many days ahead mentor slots are offered.",
        30, 1, 180, "days");

    public static readonly Tunable<int> MockExamsDefaultValidityDays = Int(
        "mockexams.default_validity_days", AreaMockExams, "Default package validity (owner approval)",
        "Validity of a Mock Exam entitlement when its product does not set one. Products set their own validity.",
        180, 1, 1095, "days");

    public static readonly Tunable<int> MockExamsCompletionWindowDays = Int(
        "mockexams.completion_window_days", AreaMockExams, "Maximum completion window (owner approval)",
        "Days a candidate has to begin the timed exam after selecting routes. 0 means the entitlement expiry is the only limit.",
        0, 0, 365, "days");

    public static readonly Tunable<int> MockExamsStandardWritingSlaMinutes = Int(
        "mockexams.standard_writing_sla_minutes", AreaMockExams, "Standard Writing deadline",
        "Service-level target for a Standard Writing score after submission. Overdue items are escalated; a score is never invented to meet it.",
        15, 5, 1440, "minutes");

    public static readonly Tunable<int> MockExamsPersonalWritingSlaHours = Int(
        "mockexams.personal_writing_sla_hours", AreaMockExams, "Personal Writing deadline",
        "Deadline for Dr Ahmed Hesham's personal Writing assessment after submission.",
        24, 1, 168, "hours");

    public static readonly Tunable<int> MockExamsVirtualSpeakingSlaMinutes = Int(
        "mockexams.virtual_speaking_sla_minutes", AreaMockExams, "Virtual Speaking deadline",
        "Service-level target for the Live Virtual Patient Speaking score after the exam completes.",
        15, 5, 1440, "minutes");

    public static readonly Tunable<int> MockExamsMentorSpeakingSlaMinutes = Int(
        "mockexams.mentor_speaking_sla_minutes", AreaMockExams, "Real-mentor Speaking deadline",
        "Deadline for the mentor's Speaking assessment, counted from the END of the booked appointment (owner addendum v1.2: within one hour of the appointment ending).",
        60, 15, 1440, "minutes");

    public static readonly Tunable<IReadOnlyList<string>> MockExamsPersonalAssessorEmails = Csv(
        "mockexams.personal_assessor_emails", AreaMockExams, "Personal Writing assessors",
        "Admin e-mail addresses whose queue receives personal Writing assessments (Dr Ahmed Hesham). Blank = any admin with the Mock Exams assess permission.",
        "");

    public static readonly Tunable<IReadOnlyList<string>> MockExamsAlertEmails = Csv(
        "mockexams.alert_emails", AreaMockExams, "Overdue alert recipients",
        "E-mail addresses that receive an alert when an assessment passes its deadline or a booking notice cannot be delivered. Blank = no e-mail alert (the Admin dashboard still shows it).",
        "");

    public static readonly Tunable<IReadOnlyList<string>> MockExamsReminderOffsetsMinutes = Csv(
        "mockexams.reminder_offsets_minutes", AreaMockExams, "Appointment reminders",
        "Minutes before a real-mentor appointment when the candidate and mentor get a reminder (comma-separated).",
        "1440,60");

    public static readonly Tunable<int> MockExamsWorkerIntervalSeconds = Int(
        "mockexams.worker_interval_seconds", AreaMockExams, "Worker interval",
        "How often the Mock Exam worker closes expired sections, collects scores, escalates overdue assessments, provisions Zoom, sends reminders and delivers e-mails.",
        30, 10, 600, "seconds");

    public static readonly Tunable<int> MockExamsEmailMaxAttempts = Int(
        "mockexams.email_max_attempts", AreaMockExams, "E-mail delivery attempts",
        "A Mock Exam e-mail that fails is retried with growing waits up to this many times; the result itself is never regenerated.",
        6, 1, 20, "attempts");

    public static readonly Tunable<int> MockExamsWritingReadingSeconds = Int(
        "mockexams.writing_reading_seconds", AreaMockExams, "Writing reading time",
        "Reading time before the Writing letter can be typed.",
        300, 0, 900, "seconds");

    public static readonly Tunable<int> MockExamsWritingWritingSeconds = Int(
        "mockexams.writing_writing_seconds", AreaMockExams, "Writing time",
        "Writing time after the reading time. The letter is submitted automatically when it ends.",
        2400, 600, 3600, "seconds");

    public static readonly Tunable<int> MockExamsSubmitGraceSeconds = Int(
        "mockexams.submit_grace_seconds", AreaMockExams, "Submission grace",
        "Seconds after a server deadline during which a final save from the candidate's device is still accepted (network delay). Never adds working time.",
        20, 0, 120, "seconds");

    public static readonly Tunable<bool> MockExamsZoomEnabled = Bool(
        "mockexams.zoom_enabled", AreaMockExams, "Create Zoom meetings for mentor Speaking",
        "Uses the platform's Zoom integration to create one meeting per real-mentor appointment. Off: bookings still confirm and the join link shows as pending.",
        true);

    public static readonly Tunable<string> MockExamsBrandName = Text(
        "mockexams.brand_name", AreaMockExams, "Brand name on results",
        "Shown on the Mock Statement of Results PDF and e-mail.",
        "OET with Dr Ahmed Hesham");

    public static readonly Tunable<bool> MockExamsInterimEmails = Bool(
        "mockexams.interim_result_emails", AreaMockExams, "E-mail each assessed part before the final result",
        "On: when Dr Ahmed Hesham's Personal Writing or a mentor's Speaking assessment is published before the whole Mock is complete, the candidate gets a short 'your assessment is ready' e-mail with a dashboard link (no score in the e-mail). Off: the score still appears on the dashboard.",
        true);

    public static readonly Tunable<bool> MockExamsLegacyVerifiedBundleGate = Bool(
        "mockexams.legacy_verified_bundle_gate", AreaMockExams, "Legacy mocks: verified bundles only",
        "Off by default so every published legacy mock bundle keeps opening exactly as before. On: the legacy /mocks page lists and starts only a published bundle whose quality status is approved, whose source is not needs_review, and whose sections all point to published content papers. Enable after the owner QA and the per-bundle source/quality readback.",
        false);

    public static readonly Tunable<string> MockExamsAppBaseUrl = Text(
        "mockexams.app_base_url", AreaMockExams, "App address in e-mails",
        "Base address used for dashboard links in Mock Exam e-mails.",
        "https://app.oetwithdrhesham.co.uk");
}

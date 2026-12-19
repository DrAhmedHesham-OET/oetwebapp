namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Admin-configurable limits and demo-account rules for video-guide recording sessions.</summary>
public static partial class Tunables
{
    private const string AreaRecording = "Recording Sessions";

    public static readonly Tunable<bool> RecordingEnabled = Bool(
        "recording.enabled", AreaRecording, "Allow recording sessions",
        "Master switch for starting and claiming admin-issued recording sessions. Turning this off blocks new starts and claims immediately.",
        true);

    public static readonly Tunable<int> RecordingMinDurationMinutes = Int(
        "recording.min_duration_minutes", AreaRecording, "Minimum recording duration",
        "Shortest duration an admin may pick when starting a recording session.",
        5, 1, 60, "minutes");

    public static readonly Tunable<int> RecordingMaxDurationMinutes = Int(
        "recording.max_duration_minutes", AreaRecording, "Maximum recording duration",
        "Longest duration an admin may pick when starting a recording session. Default 240 minutes (4 hours).",
        240, 5, 720, "minutes");

    public static readonly Tunable<int> RecordingDefaultDurationMinutes = Int(
        "recording.default_duration_minutes", AreaRecording, "Default recording duration",
        "Initial duration selected in the Start recording session dialog.",
        60, 5, 720, "minutes");

    public static readonly Tunable<int> RecordingMaxLivePerAccount = Int(
        "recording.max_live_per_account", AreaRecording, "Max concurrent recording sessions per account",
        "How many pending or live recording sessions one account may have at the same time.",
        2, 1, 10, "sessions");

    public static readonly Tunable<int> RecordingMaxLiveGlobal = Int(
        "recording.max_live_global", AreaRecording, "Max concurrent recording sessions globally",
        "Total pending or live recording sessions allowed across all accounts at the same time.",
        10, 1, 50, "sessions");

    public static readonly Tunable<IReadOnlyList<string>> RecordingDemoAccountEmails = Csv(
        "recording.demo_account_emails", AreaRecording, "Demo accounts (skip real-account warning)",
        "Comma-separated email addresses or exact user IDs treated as demo/test accounts. Any account not listed requires explicit admin confirmation before starting a recording session.",
        "");

    public static readonly Tunable<IReadOnlyList<string>> RecordingDemoEmailDomains = Csv(
        "recording.demo_email_domains", AreaRecording, "Demo email domains (skip real-account warning)",
        "Comma-separated email domains (for example example.com) treated as demo/test accounts without the real-account warning.",
        "");

    public static readonly Tunable<int> RecordingFailedClaimLimitPerMin = Int(
        "recording.failed_claim_limit_per_min", AreaRecording, "Failed recording claim attempts per IP",
        "Maximum invalid recording-client credential attempts allowed per IP address per minute before returning 429.",
        30, 5, 300, "attempts/min");
}

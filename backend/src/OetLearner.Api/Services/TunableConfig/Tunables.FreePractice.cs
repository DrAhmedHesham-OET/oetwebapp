namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Free Practice Campaign tunables (briefs of 10 and 11 Nov 2026). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaFreePractice = "Free practice campaign";

    public static readonly Tunable<int> FreePracticeAllowance = Int(
        "free_practice.allowance", AreaFreePractice, "Default free practice credits per window",
        "The number pre-filled when a NEW free practice campaign is created (6 credits: Listening 1, Reading 1, Writing letter 2, Speaking card 2). A live campaign's own allowance is edited, versioned and audited on Admin > People & Billing > More > Marketing > Free practice campaign: changing this default never changes a campaign that already exists.",
        6, 1, 50, "credits");

    public static readonly Tunable<int> FreePracticeWindowHours = Int(
        "free_practice.window_hours", AreaFreePractice, "Default free practice window length",
        "The window length pre-filled for a NEW campaign: hours after an account's first free debit at which an unused window refreshes, and hours after the debit that used the allowance up at which an exhausted account may start free practice again. A live campaign's own window is edited on the Free practice campaign page. Always counted from the debit itself in UTC, never from midnight.",
        24, 1, 168, "hours");

    public static readonly Tunable<int> FreePracticeAlertWritingSpeakingUnits = Int(
        "free_practice.alert_writing_speaking_units_24h", AreaFreePractice, "Writing and Speaking free practice alert",
        "Optional spend guardrail. When the free credits spent on Writing and Speaking (the AI-marked skills) in the last 24 hours reach this number, the Free practice campaign page shows a warning. It only warns: it never changes a candidate's credits or blocks anyone. 0 turns the alert off.",
        0, 0, 1_000_000, "credits");
}

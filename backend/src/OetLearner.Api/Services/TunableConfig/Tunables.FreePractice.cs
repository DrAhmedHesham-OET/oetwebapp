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

    public static readonly Tunable<bool> FreePracticeSamplesInsidePool = Bool(
        "free_practice.samples_inside_pool", AreaFreePractice, "Free Mock Samples count inside the campaign pool",
        "On (the owner's rule of 11 Nov 2026): while an active campaign covers a candidate there is no separate Free Mock Sample, free-sample paper or Writing free-tier window; those items are ordinary practice that spend their normal credits from the campaign pool, so nothing is free beside the allowance. Off: a covered candidate keeps those separate free entitlements as well as the pool (only for an emergency or a campaign that is deliberately additive). Takes effect within about 20 seconds; a paused, ended or non-covering campaign never changes any candidate's own sample rules.",
        true);

    public static readonly Tunable<int> FreePracticeAlertWritingSpeakingUnits = Int(
        "free_practice.alert_writing_speaking_units_24h", AreaFreePractice, "Writing and Speaking free practice alert",
        "Optional spend guardrail. When the free credits spent on Writing and Speaking (the AI-marked skills) in the last 24 hours reach this number, the Free practice campaign page shows a warning. It only warns: it never changes a candidate's credits or blocks anyone. 0 turns the alert off.",
        0, 0, 1_000_000, "credits");
}

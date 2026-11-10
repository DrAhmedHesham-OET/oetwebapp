namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Free Practice Campaign tunables (brief of 10 Nov 2026). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaFreePractice = "Free practice campaign";

    public static readonly Tunable<int> FreePracticeAllowance = Int(
        "free_practice.allowance", AreaFreePractice, "Free practice attempts per window",
        "Combined free attempts across Listening, Reading, Writing and Speaking that one eligible account can start in one window. Fixed at 8 for the Black Friday 2026 launch: change it only on the owner's say-so. The ON/OFF switch itself is on Admin > Marketing > Free practice campaign.",
        8, 1, 50, "attempts");

    public static readonly Tunable<int> FreePracticeWindowHours = Int(
        "free_practice.window_hours", AreaFreePractice, "Free practice window length",
        "Hours after an account's first free attempt of a window at which the window refreshes, and hours after the last allowed attempt at which an exhausted account may start free practice again. Fixed at 24 for the launch. Always counted from the attempt itself in UTC, never from midnight.",
        24, 1, 168, "hours");
}

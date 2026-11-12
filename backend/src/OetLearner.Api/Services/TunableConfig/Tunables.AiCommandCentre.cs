namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// AI Command Centre tunables (owner specification v2.1, 12 Nov 2026; owner directive 2026-10-23: every backend knob is editable from
/// the admin panel). One file per area; see <see cref="Tunables"/>. Behaviour-changing switches ship in their safe position.
/// </summary>
public static partial class Tunables
{
    private const string AreaAiCommandCentre = "AI Command Centre";

    public static readonly Tunable<int> AiccJobMaxStepAttempts = Int(
        "aicc.job.max_step_attempts", AreaAiCommandCentre, "Attempts per job step",
        "How many times one job step may be tried before the step and its job are marked failed. A failed job resumes from the failed step; steps already done are never repeated.",
        3, 1, 10, "attempts");

    public static readonly Tunable<double> AiccJobDefaultSpendCapUsd = Decimal(
        "aicc.job.default_spend_cap_usd", AreaAiCommandCentre, "Default spend cap per job",
        "A job whose recorded provider cost reaches this many US dollars is stopped as blocked before its next paid step. 0 = no cap. A cap set on one job when it is created wins.",
        0, 0, 1000, "USD");
}

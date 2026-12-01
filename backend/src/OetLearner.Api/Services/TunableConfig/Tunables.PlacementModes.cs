namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// Placement test entry points (final specification 1 Dec 2026, M-01). One engine, five ways in: the Complete
/// Placement Test and four stand-alone skill tests. See <see cref="Tunables"/>.
/// </summary>
public static partial class Tunables
{
    public static readonly Tunable<bool> PlacementStandaloneTestsEnabled = Bool(
        "placement.standalone_tests_enabled", AreaPlacement, "Stand-alone skill tests",
        "On: candidates can start a Listening, Reading, Speaking or Writing test on its own, as well as the Complete Placement Test. Off: only the Complete Placement Test can be started; an attempt already started keeps working.",
        true);
}

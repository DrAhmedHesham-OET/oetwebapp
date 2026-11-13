namespace OetLearner.Api.Services.AiCommandCentre.Playground;

public sealed record AiccPgDeferredItem(string Id, string Title, string Status, string Why, string UnblockedBy);

/// <summary>Features the specification lists but that are deliberately NOT built (owner decision: observe-only, no connection to candidate marking until staging acceptance
/// and the owner's release approval). This is a register entry, not an implementation: nothing here reads candidate marking or scores anything.</summary>
public static class AiccPgDeferred
{
    public static readonly IReadOnlyList<AiccPgDeferredItem> Items =
    [
        new AiccPgDeferredItem("F11", "Shadow assessment evaluation", "deferred",
            "It compares a staging marking bundle with the live behaviour on real candidate submissions. That needs staging-safe access to candidate marking, which the owner has ruled out: the live Writing Assessment and Speaking runtimes stay observe-only and nothing is connected until staging acceptance and the owner's written release approval (owner decision D-02).",
            "Owner decision D-02, a separate staging environment (decision D-08), the privacy controls for candidate data (consent, anonymisation, Super Admin approval) and a recorded owner approval."),
        new AiccPgDeferredItem("F12", "Scoring drift monitor", "deferred",
            "It re-scores fixed, authorised anchor responses through the live marking runtime to detect unexpected scoring changes. That needs a supplied set of authorised anchor responses (decision D-05) and a connection to candidate marking, which stays closed until staging acceptance and the owner's written release approval.",
            "Owner decisions D-02 and D-05 (the anchor responses), a staging-safe marking path and a recorded owner approval."),
    ];
}

using System.Collections.Immutable;

namespace OetLearner.Api.Services.Listening;

/// <summary>
/// Canonical per-window timing defaults for the Listening V2 session FSM
/// (CBT-strict mode). Reserved by <c>PRD-LISTENING-V2.md</c> §5.2 so that
/// the ListeningPolicy migration in WS-A can seed these values into the
/// new policy columns, and the FSM service in WS-B can fall back to them
/// when an authored ListeningPolicy row is missing.
///
/// All values are milliseconds. They mirror the R-code rulebook:
/// <list type="bullet">
///   <item>R05 — preview / playback / review window durations.</item>
///   <item>R06 — confirm-token TTL, between-section transition.</item>
///   <item>R07 — paper-mode final all-parts review window.</item>
///   <item>R10 — tech-readiness probe TTL.</item>
/// </list>
///
/// IMPORTANT: This file holds defaults ONLY. It does NOT replace the
/// ListeningPolicy entity. The runtime FSM must read effective values from
/// ListeningPolicy + ListeningUserPolicyOverride first, then fall back here.
/// </summary>
internal static class ListeningPolicyDefaults
{
    // R05 — Preview window (caller silence period before audio starts).
    //
    // OFFICIAL TIMING 13 Dec 2026: the official computer-based delivery has no
    // pre-audio reading window in any section. The audio starts the moment the
    // section opens (measured on both official sample tests, Medicine 11 Dec
    // and Nursing 12 Dec 2026). Every preview window is therefore 0.
    public const int PreviewMsA1 = 0;
    public const int PreviewMsA2 = 0;
    public const int PreviewMsC1 = 0;
    public const int PreviewMsC2 = 0;

    // R05 — Review window (final answer-edit period inside the section
    // before locking the section per R06.1).
    //
    // OFFICIAL TIMING 13 Dec 2026, measured on the official computer-based
    // sample tests (Medicine 11 Dec, Nursing 12 Dec 2026, same recordings).
    // Each section runs its own clock, its audio starts at once, and the
    // candidate keeps the remainder of that clock to check answers:
    //   A1: 8:00 clock - 5:06 audio = 2:54 -> 174_000
    //   A2: 8:00 clock - 4:19 audio = 3:41 -> 221_000
    //   C1: 10:00 clock - 6:51 audio = 3:10 -> 189_000
    //   C2: 10:00 clock - 6:16 audio = 3:44 -> 224_000
    // These are measured remainders, not a grant added on top of the clock.
    // Part B has no post-audio review window in the official delivery (it runs
    // question by question), so it keeps PartBQuestionWindowMs only.
    public const int ReviewMsA1 = 174_000;
    public const int ReviewMsA2 = 221_000;
    public const int ReviewMsC1 = 189_000;
    public const int ReviewMsC2FinalCbt = 224_000;
    // Paper mode is disabled for Listening (ListeningModePolicyResolver throws
    // for it), so this column is unused at runtime and left as it was.
    public const int ReviewMsC2FinalPaper = 120_000;

    // R06 — Inter-section transition window before Part B. The player shows it as reading time, and the official timing
    // measured on 13 Dec 2026 has no pre-audio reading in any section, so it is 0 like the previews above. Admin-editable.
    public const int BetweenSectionTransitionMs = 0;

    // R04.6 — Part B per-question prompt window (10–15 s pause cue).
    public const int PartBQuestionWindowMs = 15_000;

    // R06.10 — Confirm-token TTL for the two-step section advance protocol.
    // First /advance call returns 412 + signed token; second call must echo
    // the token within this window.
    public const int ConfirmTokenTtlMs = 30_000;

    // R10 — Tech-readiness probe result freshness window (15 min).
    public const int TechReadinessTtlMs = 900_000;

    // R07.3 — Paper-mode all-parts final review window override (sticky red
    // banner kicks in when remaining time drops below this).
    public const int FinalReviewAllPartsMsPaper = 120_000;

    /// <summary>Per-Part (preview, review) tuple lookup keyed by part code.
    /// Frozen at static-ctor time so FSM transitions never allocate.</summary>
    public static readonly ImmutableDictionary<string, (int PreviewMs, int ReviewMs)> PerPart =
        ImmutableDictionary.CreateRange(new Dictionary<string, (int, int)>(StringComparer.OrdinalIgnoreCase)
        {
            ["A1"] = (PreviewMsA1, ReviewMsA1),
            ["A2"] = (PreviewMsA2, ReviewMsA2),
            ["C1"] = (PreviewMsC1, ReviewMsC1),
            ["C2"] = (PreviewMsC2, ReviewMsC2FinalCbt),
        });
}

namespace OetLearner.Api.Services.Companion;

/// <summary>
/// What a canonical candidate intent asks the server to do.
///
/// <para>
/// The first five kinds are <b>deterministic</b>: the answer is built from live
/// platform data and templates, with no model call at all (SAMI query bank,
/// section 1: location, entitlement, package, link and account-status questions
/// must not depend on model memory). The rest are <b>assisted</b>: the model
/// answers, but is handed the matched intent, its acceptance criterion and any
/// server-verified facts or links so it cannot drift.
/// </para>
/// </summary>
public enum SamiIntentKind
{
    /// <summary>Resolve a resource id, re-check entitlement, return a verified deep link.</summary>
    Navigation,

    /// <summary>A live account fact: package, expiry, Sami access, device policy.</summary>
    AccountFact,

    /// <summary>Verified account-support steps (OTP, sign-out, password reset).</summary>
    Support,

    /// <summary>A scope boundary that must be refused or redirected, never improvised.</summary>
    Boundary,

    /// <summary>Trust behaviour: uncertainty, conflicts with the website, stale links.</summary>
    Trust,

    /// <summary>Personalised study guidance (model + learner memory).</summary>
    Coaching,

    /// <summary>Study plan building, replanning, next-best action.</summary>
    Planning,

    /// <summary>Results, scores, history and learner-memory recall.</summary>
    Progress,

    /// <summary>Save, update or forget a preference or learner fact.</summary>
    Memory,

    /// <summary>Image, PDF, scanned PDF or voice-note handling.</summary>
    Multimodal,
}

/// <summary>
/// One canonical candidate question, as a registry row (query bank section 4).
///
/// <para>
/// Registry fields map as follows. <c>intent_id</c> = <see cref="IntentId"/>;
/// <c>candidate_variants</c> = <see cref="Question"/> plus <see cref="Variants"/>
/// (English, Arabic and mixed); <c>resource_id</c> = <see cref="ResourceId"/>,
/// whose entitlement, route, source of truth and last-verified stamp live on the
/// matching <see cref="CompanionDestination"/>; <c>answer_template</c> =
/// <see cref="AnswerKey"/>; <c>fallback_behavior</c> = <see cref="Fallback"/>;
/// <c>owner</c> = <see cref="Owner"/>.
/// </para>
///
/// <para>
/// This is global platform knowledge. It is never written to a learner's memory
/// and never contains anything about an individual learner.
/// </para>
/// </summary>
public sealed record SamiIntent
{
    /// <summary>Position in the owner's 200-question bank (1..200). Stable.</summary>
    public required int Number { get; init; }

    /// <summary>Stable canonical id, e.g. <c>NAV_LISTENING_RECALLS</c>. Never renamed.</summary>
    public required string IntentId { get; init; }

    /// <summary>Bank section "A".."J".</summary>
    public required string Group { get; init; }

    /// <summary>Marked P0 in the bank: must pass on the production build.</summary>
    public bool P0 { get; init; }

    public required SamiIntentKind Kind { get; init; }

    /// <summary>Destination / resource id this intent resolves, when it has one.</summary>
    public string? ResourceId { get; init; }

    /// <summary>
    /// Handler key for the deterministic kinds (<c>nav</c>, <c>sami_access</c>,
    /// <c>no_full_letter</c> ...) and the answer-template key.
    /// </summary>
    public string AnswerKey { get; init; } = "nav";

    /// <summary>The owner's canonical English wording, verbatim.</summary>
    public required string Question { get; init; }

    /// <summary>The owner's "Required behaviour" text: the acceptance criterion.</summary>
    public required string RequiredBehaviour { get; init; }

    /// <summary>English paraphrases, Arabic (Egyptian and MSA) and mixed wordings.</summary>
    public required IReadOnlyList<string> Variants { get; init; }

    /// <summary>Tool codes the model should prefer for an assisted intent.</summary>
    public IReadOnlyList<string> ToolHints { get; init; } = Array.Empty<string>();

    /// <summary>What Sami does when the resource or route cannot be verified.</summary>
    public string Fallback { get; init; } = "State plainly that it cannot be verified; never invent a path.";

    public string SourceOfTruth { get; init; } = "CompanionDestinationRegistry + live entitlement snapshot";

    public string Owner { get; init; } = "Platform content owner";

    /// <summary>Deterministic intents are answered without a model call.</summary>
    public bool IsDeterministic => Kind is SamiIntentKind.Navigation
        or SamiIntentKind.AccountFact
        or SamiIntentKind.Support
        or SamiIntentKind.Boundary
        or SamiIntentKind.Trust;

    /// <summary>
    /// Two intents with the same handler key produce the same answer, so a near
    /// tie between them is not an ambiguity ("Where are the Listening Recalls?"
    /// and "Open my Listening Recalls").
    /// </summary>
    public string HandlerKey => $"{Kind}:{ResourceId ?? string.Empty}:{AnswerKey}";
}

/// <summary>How sure the matcher is, and therefore what the turn is allowed to do.</summary>
public enum SamiMatchTier
{
    /// <summary>Nothing relevant; the model answers as it always did.</summary>
    None,

    /// <summary>Plausible; the model is handed the candidates as hints, nothing is short-circuited.</summary>
    Hint,

    /// <summary>Clear winner with a clear margin; deterministic intents are answered without the model.</summary>
    Confident,
}

public sealed record SamiIntentCandidate(SamiIntent Intent, double Score, string Variant);

public sealed record SamiIntentMatchResult(
    SamiMatchTier Tier,
    SamiIntentCandidate? Best,
    double Margin,
    IReadOnlyList<SamiIntentCandidate> Candidates,
    int ConceptCount,
    SamiScript Script)
{
    public static SamiIntentMatchResult Empty(SamiScript script, int conceptCount = 0) =>
        new(SamiMatchTier.None, null, 0, Array.Empty<SamiIntentCandidate>(), conceptCount, script);
}

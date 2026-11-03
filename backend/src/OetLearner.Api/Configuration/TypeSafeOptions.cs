using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Configuration;

/// <summary>
/// TypeSafe SystemOne (model "Jev") judgment calls — the direct, non-gateway
/// AI surface that returns typed judgments (Choice / Noul / Score) instead of
/// generated text. See <c>Services/Ai/TypeSafe/</c>.
///
/// <para>
/// Jev is a judgment layer, never a grader: it never overrides the
/// rulebook-grounded gateway verdicts, the deterministic WritingRuleEngine,
/// or the GEPA placement engine. Code owns every weight, threshold, and
/// pass/fail decision — the model only supplies probabilities.
/// </para>
///
/// <para>
/// ADMIN-CONFIGURABLE (owner directive 2026-10-23): every non-secret switch,
/// threshold, model pin and timing below is read from an admin tunable
/// (Admin &gt; Settings &gt; All backend tunables, area "TypeSafe / Jev",
/// <c>Services/TunableConfig/Tunables.AiMore.cs</c>) at each use, so a change applies
/// within seconds. The class stays the single object the Jev call sites already
/// receive through DI; its property getters read the tunables and the setters are
/// ignored (configuration binding still fills <see cref="ApiKey"/> and
/// <see cref="BaseUrl"/>, which are never tunables). The master switch and every
/// per-surface switch default to OFF.
/// </para>
///
/// <para>
/// The API key is server-side only and is read from configuration
/// (<c>TypeSafe__ApiKey</c> in the VPS <c>.env.production</c>, or the local
/// dev env). It must never appear in a client bundle, a log line, or a
/// tracked file. <see cref="Enabled"/> is the master kill-switch; every
/// judgment caller must treat a disabled/unavailable result as "carry on
/// without the judgment" — never as a learner-visible failure.
/// </para>
/// </summary>
public sealed class TypeSafeOptions
{
    public const string SectionName = "TypeSafe";

    /// <summary>Provider code used on AiUsageRecord rows (analytics grouping).</summary>
    public const string ProviderCode = "typesafe-jev";

    /// <summary>Master kill-switch. Default false — production must opt in
    /// explicitly (admin tunable "Jev master switch") after calibration.</summary>
    public bool Enabled { get => Tunables.AiTypeSafeEnabled.Value; set { } }

    /// <summary>Bearer key for <c>https://api.typesafe.ai</c>. Empty in the
    /// committed appsettings; the live value exists only in the VPS env.
    /// A secret: never a tunable.</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Pinned model id, deliberately NOT the <c>jev-latest</c>
    /// alias: judgment thresholds are tuned against a fixed version, and the
    /// alias can silently move under them. Bump deliberately.</summary>
    public string Model { get => Tunables.AiTypeSafeModel.Value; set { } }

    /// <summary>API base URL. Overridable for tests. An endpoint URL: never a tunable.</summary>
    public string BaseUrl { get; set; } = "https://api.typesafe.ai";

    /// <summary>Per-attempt HTTP timeout. Jev judgments are latency-sensitive
    /// guard/route calls; a slow answer is worthless, so this is tight.</summary>
    public int TimeoutSeconds { get => Tunables.AiTypeSafeTimeoutSeconds.Value; set { } }

    /// <summary>Extra attempts after the first on 429/529 only (exponential
    /// backoff). 401/422 are configuration bugs — never retried.</summary>
    public int MaxRetries { get => Tunables.AiTypeSafeMaxRetries.Value; set { } }

    /// <summary>TypeSafe price per input token in USD (2026-09 rate card:
    /// $42 per billion input tokens; output tokens are free). Used only to
    /// meter the budget hold on AiUsageRecord rows.</summary>
    public decimal CostPerInputTokenUsd { get => (decimal)Tunables.AiTypeSafeCostPerInputTokenUsd.Value; set { } }

    // ── Writing-pilot per-surface switches (all default OFF) ────────────────
    // Each Writing-pilot call site checks ITS OWN flag before spending any
    // jev tokens; flipping <see cref="Enabled"/> alone does nothing. Every
    // flag only ever turns on an advisory/guard surface — never a grader.

    /// <summary>Pre-gateway submission guard (parallel Nouls: injection /
    /// rule-evasion / abuse / gibberish). Negative gate only — it may block
    /// or flag for tutor review, never auto-pass anything.</summary>
    public bool WritingGuardEnabled { get => Tunables.AiTypeSafeWritingGuardEnabled.Value; set { } }

    /// <summary>Confidence-gated request routing on <c>/v1/ai/complete</c>
    /// for Writing kinds. When on AND the router answers with confidence at
    /// or above <see cref="RouteConfidenceThreshold"/>, the grounded prompt
    /// task and feature code are realigned to the routed target; otherwise
    /// the caller's explicit request stands untouched.</summary>
    public bool WritingRouteEnabled { get => Tunables.AiTypeSafeWritingRouteEnabled.Value; set { } }

    /// <summary>Post-grading citation verification (per AI finding: supported
    /// / contradicted / not-in-evidence). Contradicted or low-confidence
    /// findings record a reason on a closed tutor assignment for optional sampling.
    /// The result itself never waits for a tutor (owner order 4 Nov 2026).</summary>
    public bool WritingVerifyEnabled { get => Tunables.AiTypeSafeWritingVerifyEnabled.Value; set { } }

    /// <summary>Advisory per-criterion jev Scores merged into the grade's
    /// per-criterion feedback JSON as an extra <c>jevAdvisory</c> field per
    /// criterion. Display-only; the mapper ignores unknown fields, and no
    /// scoring path reads it.</summary>
    public bool WritingCriteriaEnabled { get => Tunables.AiTypeSafeWritingCriteriaEnabled.Value; set { } }

    /// <summary>Companion retrieval rerank: one jev Score per hybrid-search
    /// candidate (downstream of the entitlement prefilter) reorders the
    /// evidence by semantic relevance to the query. Ordering-only — never a
    /// filter of record, never touches grading, and a rerank outage keeps
    /// the original hybrid ordering.</summary>
    public bool CompanionRerankEnabled { get => Tunables.AiTypeSafeCompanionRerankEnabled.Value; set { } }

    /// <summary>Advisory conversation-turn judgment (stays-in-role /
    /// clinically-appropriate / unsafe Nouls) run alongside AI-patient reply
    /// generation. Informational only — never gates, scores, or ends a
    /// session.</summary>
    public bool ConversationAdvisoryEnabled { get => Tunables.AiTypeSafeConversationAdvisoryEnabled.Value; set { } }

    /// <summary>Owner decision 2 (Max-always-on): when false (default) a guard
    /// Block verdict is only recorded and flagged to a tutor while the letter is
    /// STILL graded by Max. Set true only with explicit owner approval, which
    /// restores the old behaviour of skipping the paid grade for that letter.</summary>
    public bool WritingGuardEnforced { get => Tunables.AiTypeSafeWritingGuardEnforced.Value; set { } }

    /// <summary>Writing pass/fail Noul cross-check beside the grader's verdict
    /// (<c>jev.writing.outcome</c>). Advisory: a flip only flags tutor review.</summary>
    public bool WritingOutcomeEnabled { get => Tunables.AiTypeSafeWritingOutcomeEnabled.Value; set { } }

    /// <summary>Writing finding classification (<c>jev.writing.findings</c>):
    /// criterion Choice and valid-alternative Noul per AI finding.</summary>
    public bool WritingFindingsEnabled { get => Tunables.AiTypeSafeWritingFindingsEnabled.Value; set { } }

    /// <summary>Speaking pre-grade readiness Nouls (<c>jev.speaking.readiness</c>).
    /// Negative flag only; never skips the pinned Max grade.</summary>
    public bool SpeakingReadinessEnabled { get => Tunables.AiTypeSafeSpeakingReadinessEnabled.Value; set { } }

    /// <summary>Speaking post-grade criterion cross-check
    /// (<c>jev.speaking.crosscheck</c>). Never changes a number.</summary>
    public bool SpeakingCrosscheckEnabled { get => Tunables.AiTypeSafeSpeakingCrosscheckEnabled.Value; set { } }

    /// <summary>Outcome cross-check: the Noul answer must be at least this far
    /// from 0.5 (i.e. confident either way) before a flip counts.</summary>
    public double OutcomeConfidenceThreshold { get => Tunables.AiTypeSafeOutcomeConfidenceThreshold.Value; set { } }

    /// <summary>Cross-checks: normalised distance (0..1 of the criterion scale)
    /// between the grader's score and Jev's position that counts as divergence.</summary>
    public double CrosscheckDivergenceThreshold { get => Tunables.AiTypeSafeCrosscheckDivergenceThreshold.Value; set { } }

    /// <summary>Cross-checks: minimum Jev confidence for a Score/Choice to be
    /// used at all; lower confidence is treated as no signal.</summary>
    public double CrosscheckConfidenceThreshold { get => Tunables.AiTypeSafeCrosscheckConfidenceThreshold.Value; set { } }

    /// <summary>Speaking readiness: any single readiness Noul at or above this
    /// flags the submission for tutor attention.</summary>
    public double ReadinessFlagThreshold { get => Tunables.AiTypeSafeReadinessFlagThreshold.Value; set { } }

    /// <summary>Writing helper need-routing (<c>jev.writing.coachneed</c>).</summary>
    public bool WritingCoachNeedEnabled { get => Tunables.AiTypeSafeWritingCoachNeedEnabled.Value; set { } }

    /// <summary>Conversation evaluation cross-check (<c>jev.conversation.crosscheck</c>).</summary>
    public bool ConversationCrosscheckEnabled { get => Tunables.AiTypeSafeConversationCrosscheckEnabled.Value; set { } }

    /// <summary>Pronunciation word-level Choice (<c>jev.pronunciation.words</c>).</summary>
    public bool PronunciationWordsEnabled { get => Tunables.AiTypeSafePronunciationWordsEnabled.Value; set { } }

    /// <summary>Owner-approved (2026-10-03) Jev replacement for the paid Writing
    /// Model Answer semantic validator (<c>jev.writing.modelreview</c>).</summary>
    public bool WritingModelReviewEnabled { get => Tunables.AiTypeSafeWritingModelReviewEnabled.Value; set { } }

    /// <summary>Listening Part A per-gap advisory verdict (<c>jev.listening.gaps</c>).</summary>
    public bool ListeningGapVerdictEnabled { get => Tunables.AiTypeSafeListeningGapVerdictEnabled.Value; set { } }

    /// <summary>Mock report weakness ranking (<c>jev.mock.weakness</c>).</summary>
    public bool MockWeaknessEnabled { get => Tunables.AiTypeSafeMockWeaknessEnabled.Value; set { } }

    /// <summary>Answer-key dispute triage (<c>jev.answerkey.triage</c>).</summary>
    public bool AnswerKeyTriageEnabled { get => Tunables.AiTypeSafeAnswerKeyTriageEnabled.Value; set { } }

    /// <summary>Extraction verification for admin drafts (<c>jev.extraction.verify</c>).</summary>
    public bool ExtractionVerifyEnabled { get => Tunables.AiTypeSafeExtractionVerifyEnabled.Value; set { } }

    /// <summary>Coach need-routing: a "nothing needed" Choice must reach this
    /// confidence before the coach LLM call may be skipped.</summary>
    public double CoachSkipConfidenceThreshold { get => Tunables.AiTypeSafeCoachSkipConfidenceThreshold.Value; set { } }

    public bool ResponseVerifyEnabled { get => Tunables.AiTypeSafeResponseVerifyEnabled.Value; set { } }
    public double ResponseConfidenceThreshold { get => Tunables.AiTypeSafeResponseConfidenceThreshold.Value; set { } }
    public bool DevelopmentTriageEnabled { get => Tunables.AiTypeSafeDevelopmentTriageEnabled.Value; set { } }
    public double DevelopmentConfidenceThreshold { get => Tunables.AiTypeSafeDevelopmentConfidenceThreshold.Value; set { } }

    /// <summary>Guard: any single guard Noul at or above this blocks the
    /// submission from reaching the paid AI grade (flagged to a human).</summary>
    public double GuardBlockThreshold { get => Tunables.AiTypeSafeGuardBlockThreshold.Value; set { } }

    /// <summary>Guard: at or above this (but below the block threshold) the
    /// submission proceeds but is logged for review calibration.</summary>
    public double GuardReviewThreshold { get => Tunables.AiTypeSafeGuardReviewThreshold.Value; set { } }

    /// <summary>Route: the router's Choice confidence must reach this before
    /// the routed target may override the caller's explicit request.</summary>
    public double RouteConfidenceThreshold { get => Tunables.AiTypeSafeRouteConfidenceThreshold.Value; set { } }

    /// <summary>Verify: a "supported" verdict below this confidence counts
    /// as unproven and flags the grade for tutor review, same as a
    /// contradicted verdict.</summary>
    public double VerifyConfidenceThreshold { get => Tunables.AiTypeSafeVerifyConfidenceThreshold.Value; set { } }

    /// <summary>Verify: maximum findings verified in one fan-out call. The
    /// state carries every finding, so this bounds the context; findings
    /// beyond the cap are left unverified rather than verified blind.</summary>
    public int VerifyMaxFindingsPerCall { get => Tunables.AiTypeSafeVerifyMaxFindingsPerCall.Value; set { } }

    /// <summary>Circuit breaker: consecutive failed sends (after in-call
    /// retries) before sends short-circuit platform-wide. Any success resets
    /// the streak. Callers already treat failures as fail-soft Unavailable,
    /// so an open breaker only saves the timeout wait.</summary>
    public int BreakerFailureThreshold { get => Tunables.AiTypeSafeBreakerFailureThreshold.Value; set { } }

    /// <summary>Circuit breaker: how long sends stay short-circuited after
    /// the failure threshold trips.</summary>
    public int BreakerCooldownSeconds { get => Tunables.AiTypeSafeBreakerCooldownSeconds.Value; set { } }
}

namespace OetLearner.Api.Services.AiPipeline;

/// <summary>One owner-ordered scheduled change that is created once (insert-only, by fixed id).</summary>
internal sealed record AiPipelineOwnerScheduleSeed(
    string Id,
    string StageKey,
    DateTimeOffset EffectiveAt,
    string Title,
    string Reason,
    IReadOnlyList<AiPipelineHop> Hops);

/// <summary>
/// The two scheduled changes the owner ordered on 2026-10-11 for the two grading stages:
///
/// <list type="number">
/// <item>NOW until 24 Oct 2026: Anthropic API (promotional credit) -> Claude Max pool -> Gemini API.</item>
/// <item>From 25 Oct 2026 00:00 UTC, automatically: Claude Max pool -> Anthropic API -> Gemini API (permanent).</item>
/// </list>
///
/// Gemini replaces Codex as the final grading fallback. Codex and Z.AI stay listed but SWITCHED OFF below it, so the
/// owner can see them, switch them back on from the admin page and prove with the self-check that they are no longer
/// called. Reviewers and live voice are not part of this change.
///
/// They are rows of <c>AiPipelineScheduledChanges</c>, not behaviour: once created they are ordinary admin-visible
/// scheduled changes that can be cancelled or replaced from /admin/ai-pipelines, and they are never re-created
/// (the fixed id is the idempotency key, so a cancelled or applied row stays gone).
/// </summary>
internal static class AiPipelineOwnerSchedules
{
    /// <summary>25 October 2026 00:00 UTC: the promotional period ends and the permanent order takes over.</summary>
    public static readonly DateTimeOffset PermanentOrderAt = new(2026, 10, 25, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Due immediately on first boot (any instant in the past); the first worker tick applies it.</summary>
    public static readonly DateTimeOffset PromoOrderAt = new(2026, 10, 11, 0, 0, 0, TimeSpan.Zero);

    public static IReadOnlyList<AiPipelineOwnerScheduleSeed> All { get; } = Build();

    private static List<AiPipelineOwnerScheduleSeed> Build()
    {
        var seeds = new List<AiPipelineOwnerScheduleSeed>();
        foreach (var stage in new[] { AiPipelineStageKeys.WritingGrade, AiPipelineStageKeys.SpeakingGrade })
        {
            var writing = stage == AiPipelineStageKeys.WritingGrade;
            var maxAttempts = writing ? 2 : 1;
            var maxSeconds = writing ? 420 : 900;
            var apiSeconds = writing ? 300 : 900;
            var geminiAttempts = writing ? 2 : 1;
            var geminiSeconds = writing ? 240 : 300;

            AiPipelineHop Api() => new(AiPipelineDefaults.ClaudeApiProvider, AiPipelineDefaults.ClaudeModel, true, 1, apiSeconds);
            AiPipelineHop Max1() => new(AiPipelineDefaults.MaxProvider, AiPipelineDefaults.ClaudeModel, true, maxAttempts, maxSeconds);
            AiPipelineHop Max2() => new(AiPipelineDefaults.MaxProvider2, AiPipelineDefaults.ClaudeModel, true, maxAttempts, maxSeconds);
            AiPipelineHop Gemini() => new(AiPipelineDefaults.GeminiProvider, AiPipelineDefaults.GeminiModel, true, geminiAttempts, geminiSeconds);
            AiPipelineHop CodexOff() => new(AiPipelineDefaults.CodexProvider, AiPipelineDefaults.CodexModel, false, maxAttempts, maxSeconds);
            AiPipelineHop ZaiOff() => new(AiPipelineDefaults.ZaiProvider, AiPipelineDefaults.ZaiModel, false, 1, 180);

            seeds.Add(new AiPipelineOwnerScheduleSeed(
                $"owner-20261011-promo-first-{stage}",
                stage,
                PromoOrderAt,
                "Use the Anthropic promotional credit first (until 24 Oct 2026)",
                "Owner order 11 Oct 2026: Anthropic API, then the Claude Max pool, then Gemini as the final fallback.",
                [Api(), Max1(), Max2(), Gemini(), CodexOff(), ZaiOff()]));

            seeds.Add(new AiPipelineOwnerScheduleSeed(
                $"owner-20261025-max-first-{stage}",
                stage,
                PermanentOrderAt,
                "Permanent order: Claude Max first (from 25 Oct 2026)",
                "Owner order 11 Oct 2026: from 25 Oct 2026 the Claude Max pool, then the Anthropic API, then Gemini as the final fallback.",
                [Max1(), Max2(), Api(), Gemini(), CodexOff(), ZaiOff()]));
        }

        return seeds;
    }
}

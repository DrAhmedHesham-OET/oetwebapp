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
/// The one scheduled change the owner ordered on 2026-10-11 and confirmed as PERMANENT on 2026-10-15:
///
/// <list type="number">
/// <item>Anthropic API (monthly credit) -> Claude Max pool -> Gemini API, for both grading stages.</item>
/// </list>
///
/// Gemini is the final grading fallback. Codex and Z.AI stay listed but SWITCHED OFF below it, so the owner can
/// see them, switch them back on from the admin page and prove with the self-check that they are no longer
/// called. Reviewers and live voice are not part of this change.
///
/// <para>
/// The 2026-10-11 "max-first from 25 Oct 2026" reversal is CANCELLED (owner directive 2026-10-15): the
/// permanent order is Anthropic API first. Its two seeds are gone from <see cref="All"/> and their fixed ids
/// are listed in <see cref="RetiredIds"/>, so <c>AiPipelineStore</c> cancels any row that already exists and
/// is still pending. The rows are never re-created (the fixed id is the idempotency key).
/// </para>
///
/// <para>
/// They are rows of <c>AiPipelineScheduledChanges</c>, not behaviour: once created they are ordinary
/// admin-visible scheduled changes that can be cancelled or replaced from /admin/ai-pipelines.
/// </para>
/// </summary>
internal static class AiPipelineOwnerSchedules
{
    /// <summary>25 October 2026 00:00 UTC: the instant the cancelled "max-first" reversal would have taken over.</summary>
    public static readonly DateTimeOffset PermanentOrderAt = new(2026, 10, 25, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Due immediately on first boot (any instant in the past); the first worker tick applies it.</summary>
    public static readonly DateTimeOffset PromoOrderAt = new(2026, 10, 11, 0, 0, 0, TimeSpan.Zero);

    public static IReadOnlyList<AiPipelineOwnerScheduleSeed> All { get; } = Build();

    /// <summary>
    /// The fixed ids of the cancelled 2026-10-25 "max-first" reversal. Kept here (not deleted) so
    /// <c>AiPipelineStore.SeedOwnerSchedulesAsync</c> can cancel any row that already exists and is still
    /// pending, instead of leaving it to flip the permanent order on 25 Oct 2026.
    /// </summary>
    public static IReadOnlyList<string> RetiredIds { get; } =
    [
        $"owner-20261025-max-first-{AiPipelineStageKeys.WritingGrade}",
        $"owner-20261025-max-first-{AiPipelineStageKeys.SpeakingGrade}",
    ];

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
                "Permanent order: Anthropic API first, then the Claude Max pool, then Gemini",
                "Owner order 2026-10-15 (FINAL, permanent): the paid Anthropic API first, then the Claude Max subscription pool, then Gemini as the final fallback. The credit guard demotes or skips the API hop once the monthly credit runs low.",
                [Api(), Max1(), Max2(), Gemini(), CodexOff(), ZaiOff()]));
        }

        return seeds;
    }
}

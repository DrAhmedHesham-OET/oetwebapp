using OetLearner.Api.Domain;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Playground;

/// <summary>
/// The one paid call Compare mode makes for its independent quality review. It follows exactly the same rules as <see cref="AiccModelCaller"/> for a review (the allowed
/// providers, the "Run independent model reviews" switch, the Writing $0 rule, the daily dollar limit, one grounded call, one ledger entry per physical call, success or failure),
/// with one difference: the grounded prompt uses <see cref="AiTaskMode.RateContent"/>, whose task text allows the 1 to 5 quality ratings and the verdict the comparison needs.
/// The shared review task text says "do not score", so using it would make the reviewer refuse or leave the ratings out. This is a quality rating of one test output:
/// it is never an OET score, grade or pass mark and no candidate is marked.
/// </summary>
public sealed class AiccPgRatingCaller(IAiGatewayService gateway, IAiccLedgerService ledger, IAiccSpendGuard guard, ILogger<AiccPgRatingCaller> logger) : IAiccModelCaller
{
    private const int MaxTokens = 16_000;
    private const int ThinkingMaxTokens = 64_000;

    public async Task<AiccModelCallResult> CallAsync(AiccModelCallRequest request, CancellationToken ct)
    {
        // Same routing as AiccModelCaller: a benchmark or comparison profile, then light-model routing (reviews only when the admin allows it).
        var operation = request.Operation ?? Operation;
        var r = AiccModelCaller.RouteLight(AiccRoutingOverride.Apply(request), operation);
        if (!AiccPgProviders.Allowed().Contains(r.Provider.ToLowerInvariant()))
            throw ApiException.Conflict("aicc_provider_not_allowed", $"The provider '{r.Provider}' is not in the allowed list (Tunables: Providers the Command Centre may call).");
        await guard.EnsureCanSpendAsync(r.Skill, AiccPurposes.Review, ct);
        // A-01 (owner brief 5 Dec 2026): the same funding gate as every other Command Centre call.
        await ledger.EnsureFundedAsync(r.Provider, ct);

        var (kind, profession) = AiccGrounding.For(r.Skill, r.Profession);
        var grounded = gateway.BuildGroundedPrompt(new AiGroundingContext
        {
            Kind = kind, Profession = profession, LetterType = r.LetterType, CardType = r.CardType, Task = AiTaskMode.RateContent,
        });
        var anthropic = r.Provider.Contains("anthropic", StringComparison.OrdinalIgnoreCase) || r.Provider.Contains("claude", StringComparison.OrdinalIgnoreCase);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(Tunables.AiccReviewCallTimeoutSeconds.Value));
        var started = DateTimeOffset.UtcNow;
        try
        {
            var result = await gateway.CompleteAsync(new AiGatewayRequest
            {
                Prompt = grounded,
                UserInput = r.UserInput,
                Provider = r.Provider,
                Model = r.Model,
                Temperature = 0,
                MaxTokens = anthropic && r.Effort is not null ? ThinkingMaxTokens : MaxTokens,
                EnableExtendedThinking = anthropic && r.Effort is not null,
                ThinkingEffort = anthropic ? r.Effort : null,
                ResponseFormatJson = anthropic ? null : "json_object",
                FeatureCode = AiFeatureCodes.AiccReview,
                PromptTemplateId = AiccModelCaller.FitColumn($"aicc.{AiccPurposes.Review}.{r.Role}.v1", 32),
                ResourceType = $"aicc_{AiccPurposes.Review}",
                ResourceId = AiccModelCaller.FitColumn(r.ResourceKey, 64),
                ResourceVersion = r.CallNumber,
                UserCachePrefixChars = r.UserCachePrefixChars,
                DisablePromptCache = AiccRoutingOverride.PromptCacheDisabled,
            }, cts.Token);

            var provider = string.IsNullOrWhiteSpace(result.ResolvedProvider) ? r.Provider : result.ResolvedProvider;
            var model = string.IsNullOrWhiteSpace(result.ResolvedModel) ? r.Model : result.ResolvedModel;
            var entry = await ledger.RecordAsync(AiccModelCaller.NewEntry(r, AiccPurposes.Review, operation, provider, model, result.Usage, result.EstimatedCostUsd, result.LatencyMs,
                "ok", null, result.UsageRecordId, started, result.RetryCount, null, request.Model, stopReason: result.StopReason), ct);
            return new AiccModelCallResult(result.Completion, provider, model, entry.Id, result.EstimatedCostUsd, result.LatencyMs, result.UsageRecordId);
        }
        catch (Exception ex) when (ex is not ApiException)
        {
            var timedOut = ex is OperationCanceledException && !ct.IsCancellationRequested;
            var latency = (int)Math.Min(int.MaxValue, (DateTimeOffset.UtcNow - started).TotalMilliseconds);
            logger.LogWarning(ex, "AI Command Centre Playground rating call for role {Role} on {Provider} failed.", r.Role, r.Provider);
            await ledger.RecordAsync(AiccModelCaller.NewEntry(r, AiccPurposes.Review, operation, r.Provider, r.Model, null, 0, latency, "error",
                timedOut ? "timeout" : ex.GetType().Name, null, started, 0, AiccLedgerDetail.SafeFailureReason(ex, timedOut), request.Model), CancellationToken.None);
            throw;
        }
    }

    /// <summary>The ledger operation of this caller: a quality rating (Compare mode, the letter-only assessment), never a review of an asset version.</summary>
    private const string Operation = "rating";
}

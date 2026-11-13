using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre;

public static class AiccPurposes
{
    public const string Review = "review";
    public const string Generation = "generation";
    public const string Simulation = "simulation";
}

/// <summary>Maps a Command Centre skill and profession to the platform rulebook the gateway grounds every call in.</summary>
public static class AiccGrounding
{
    public static (RuleKind Kind, ExamProfession Profession) For(string skill, string? profession)
    {
        var kind = skill switch
        {
            AiccSkills.Writing => RuleKind.Writing,
            AiccSkills.Speaking => RuleKind.Speaking,
            AiccSkills.Reading => RuleKind.Reading,
            _ => RuleKind.Listening,
        };
        var parsed = ExamProfession.Medicine;
        if (!string.IsNullOrWhiteSpace(profession))
        {
            var key = profession.Replace(" ", "").Replace("-", "");
            var name = Enum.GetNames<ExamProfession>().FirstOrDefault(n => string.Equals(n, key, StringComparison.OrdinalIgnoreCase));
            if (name is null)
                throw ApiException.Conflict("aicc_profession_unknown",
                    $"'{profession}' is not a profession the rulebooks know (for example Medicine, Nursing, Pharmacy, Physiotherapy, Dentistry). Correct the asset's profession.");
            parsed = Enum.Parse<ExamProfession>(name);
        }

        return (kind, parsed);
    }
}

/// <summary>The one place that decides whether the Command Centre may spend money now: the review or generation switch, the Writing $0 rule
/// switch, and the daily dollar limit read from the Command Centre's own ledger. Refusals are plain 409s that say which control to change.</summary>
public interface IAiccSpendGuard
{
    Task EnsureCanSpendAsync(string skill, string purpose, CancellationToken ct);
    Task<decimal> SpentTodayAsync(CancellationToken ct);
}

public sealed class AiccSpendGuard(LearnerDbContext db) : IAiccSpendGuard
{
    public async Task EnsureCanSpendAsync(string skill, string purpose, CancellationToken ct)
    {
        if (purpose == AiccPurposes.Review)
        {
            if (!Tunables.AiccReviewEnabled.Value)
                throw ApiException.Conflict("aicc_review_disabled", "Model reviews are switched off. Turn on 'Run independent model reviews' on the Tunables page when you want them.");
        }
        else if (!Tunables.AiccGenerationEnabled.Value)
        {
            throw ApiException.Conflict("aicc_generation_disabled", "Paid generation is switched off. Turn on 'Run paid content generation' on the Tunables page when you want it.");
        }

        if (skill == AiccSkills.Writing && !Tunables.AiccWritingPaidCallsAllowed.Value)
            throw ApiException.Conflict("aicc_writing_paid_off",
                "Paid provider calls for Writing content are off (the $0 Writing rule). Turn on 'Allow paid provider calls for Writing content' only if you decide to.");

        var cap = (decimal)Tunables.AiccDailySpendCapUsd.Value;
        if (cap > 0)
        {
            var spent = await SpentTodayAsync(ct);
            if (spent >= cap)
                throw ApiException.Conflict("aicc_daily_cap_reached",
                    $"Today's recorded spend ({spent:0.####} USD) has reached the daily limit of {cap:0.####} USD. Raise 'Daily spend limit' on the Tunables page, or wait for the next UTC day.");
        }
    }

    public async Task<decimal> SpentTodayAsync(CancellationToken ct)
    {
        var since = new DateTimeOffset(DateTimeOffset.UtcNow.Date, TimeSpan.Zero);
        var rows = await db.AiccLedgerEntries.AsNoTracking().Where(l => l.CreatedAt >= since)
            .Select(l => new { l.EstimatedCostUsd, l.ActualChargeUsd }).ToListAsync(ct);
        return rows.Sum(r => r.ActualChargeUsd ?? r.EstimatedCostUsd);
    }
}

public sealed record AiccModelCallRequest(
    string Purpose, string AgentId, string Skill, string? Profession, string? LetterType, string? CardType, string Role,
    string Provider, string Model, string? Effort, string UserInput, string ActorId, string ResourceKey,
    string? JobId = null, string? StepId = null, string? AssetVersionId = null, int CallNumber = 1);

public sealed record AiccModelCallResult(string Completion, string Provider, string Model, string LedgerEntryId, decimal CostUsd, int LatencyMs, string? UsageRecordId);

/// <summary>One grounded, provider-pinned, ledgered model call for generation, simulation and classification work (reviews use the same
/// rules inside <see cref="AiccReviewService"/>). It refuses before spending when a switch is off, the provider is not allowed or the daily limit is
/// reached, and writes exactly one ledger entry per physical call, success or failure.</summary>
public interface IAiccModelCaller
{
    Task<AiccModelCallResult> CallAsync(AiccModelCallRequest request, CancellationToken ct);
}

public sealed class AiccModelCaller(IAiGatewayService gateway, IAiccLedgerService ledger, IAiccSpendGuard guard, ILogger<AiccModelCaller> logger) : IAiccModelCaller
{
    private const int MaxTokens = 16_000;
    private const int ThinkingMaxTokens = 64_000;

    public async Task<AiccModelCallResult> CallAsync(AiccModelCallRequest r, CancellationToken ct)
    {
        var allowed = Tunables.AiccReviewAllowedProviders.Value.Select(p => p.Trim().ToLowerInvariant()).Where(p => p.Length > 0).ToHashSet(StringComparer.Ordinal);
        if (!allowed.Contains(r.Provider.ToLowerInvariant()))
            throw ApiException.Conflict("aicc_provider_not_allowed", $"The provider '{r.Provider}' is not in the allowed list (Tunables: Providers the Command Centre may call).");
        await guard.EnsureCanSpendAsync(r.Skill, r.Purpose, ct);

        var (kind, profession) = AiccGrounding.For(r.Skill, r.Profession);
        var task = r.Purpose == AiccPurposes.Review ? AiTaskMode.ReviewContent : AiTaskMode.GenerateAssetContent;
        var featureCode = r.Purpose switch
        {
            AiccPurposes.Review => AiFeatureCodes.AiccReview,
            AiccPurposes.Simulation => AiFeatureCodes.AiccSimulate,
            _ => AiFeatureCodes.AiccGenerate,
        };
        AiGroundedPrompt grounded;
        try
        {
            grounded = gateway.BuildGroundedPrompt(new AiGroundingContext
            {
                Kind = kind, Profession = profession, LetterType = r.LetterType, CardType = r.CardType, Task = task,
            });
        }
        catch (Exception ex) when (ex is PromptNotGroundedException or RulebookNotFoundException)
        {
            // Nothing was sent and nothing was spent: tell the admin what is missing instead of failing the request with a 500.
            logger.LogWarning(ex, "AI Command Centre call refused before spending: no grounded prompt for {Skill}.", r.Skill);
            throw ApiException.Conflict("aicc_not_grounded", $"No rulebook-grounded prompt exists for this {r.Skill} request (check the profession and letter or card type). Nothing was sent.");
        }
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
                Temperature = r.Purpose == AiccPurposes.Review ? 0 : 0.4,
                MaxTokens = anthropic && r.Effort is not null ? ThinkingMaxTokens : MaxTokens,
                EnableExtendedThinking = anthropic && r.Effort is not null,
                ThinkingEffort = anthropic ? r.Effort : null,
                ResponseFormatJson = anthropic ? null : "json_object",
                FeatureCode = featureCode,
                // The gateway's operation row stores these in varchar(32) / varchar(64): a longer role or key must never fail a paid call.
                PromptTemplateId = FitColumn($"aicc.{r.Purpose}.{r.Role}.v1", 32),
                ResourceType = $"aicc_{r.Purpose}",
                ResourceId = FitColumn(r.ResourceKey, 64),
                ResourceVersion = r.CallNumber,
            }, cts.Token);

            var provider = string.IsNullOrWhiteSpace(result.ResolvedProvider) ? r.Provider : result.ResolvedProvider;
            var model = string.IsNullOrWhiteSpace(result.ResolvedModel) ? r.Model : result.ResolvedModel;
            var entry = await ledger.RecordAsync(NewEntry(r, provider, model, result.Usage, result.EstimatedCostUsd, result.LatencyMs, "ok", null, result.UsageRecordId), ct);
            return new AiccModelCallResult(result.Completion, provider, model, entry.Id, result.EstimatedCostUsd, result.LatencyMs, result.UsageRecordId);
        }
        catch (Exception ex) when (ex is not ApiException)
        {
            var timedOut = ex is OperationCanceledException && !ct.IsCancellationRequested;
            var latency = (int)Math.Min(int.MaxValue, (DateTimeOffset.UtcNow - started).TotalMilliseconds);
            logger.LogWarning(ex, "AI Command Centre {Purpose} call for role {Role} on {Provider} failed.", r.Purpose, r.Role, r.Provider);
            await ledger.RecordAsync(NewEntry(r, r.Provider, r.Model, null, 0, latency, "error", timedOut ? "timeout" : ex.GetType().Name, null), CancellationToken.None);
            throw;
        }
    }

    /// <summary>Keeps a value inside a column length. A longer value keeps its start and ends with a short hash of the whole, so two long values stay distinct.</summary>
    internal static string FitColumn(string value, int max)
        => value.Length <= max ? value : value[..(max - 9)] + "~" + AiccHash.Sha256Hex(value)[..8];

    private static AiccLedgerEntry NewEntry(AiccModelCallRequest r, string provider, string model, AiUsage? usage, decimal cost, int latencyMs, string status, string? errorCode, string? usageRecordId)
        => new()
        {
            Id = Guid.NewGuid().ToString("N"), JobId = r.JobId, StepId = r.StepId, AgentId = r.AgentId, AssetVersionId = r.AssetVersionId,
            Kind = r.Purpose, Provider = provider, Model = model, ReasoningEffort = r.Effort,
            InputUnits = usage?.PromptTokens ?? 0, OutputUnits = usage?.CompletionTokens ?? 0, CachedUnits = usage?.CacheReadTokens ?? 0,
            LatencyMs = latencyMs, Status = status, ErrorCode = errorCode, EstimatedCostUsd = cost, UsageRecordId = usageRecordId,
            ActorId = r.ActorId, CreatedAt = DateTimeOffset.UtcNow,
        };
}

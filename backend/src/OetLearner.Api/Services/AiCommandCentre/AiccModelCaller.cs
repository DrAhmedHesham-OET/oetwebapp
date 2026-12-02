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

    /// <summary>The same checks for an action with a known estimate: it is refused when the spend already recorded plus the estimate would pass the daily or the monthly limit.</summary>
    Task EnsureCanSpendAsync(string skill, string purpose, decimal estimateUsd, CancellationToken ct);
    Task<decimal> SpentTodayAsync(CancellationToken ct);
    Task<decimal> SpentThisMonthAsync(CancellationToken ct);

    /// <summary>Null while the spend recorded plus <paramref name="estimateUsd"/> is inside both dollar limits; otherwise the refusal (which limit, how much is spent, which tunable).</summary>
    Task<AiccBudgetBlock?> BudgetBlockAsync(decimal estimateUsd, CancellationToken ct);
}

public sealed record AiccBudgetBlock(string Code, string Message);

/// <summary>The "this will cost about $X, continue?" rule (owner cost brief, 2 Dec 2026). Pure: the start services call it with their own estimate.</summary>
public static class AiccSpend
{
    public const string ConfirmCode = "aicc_confirm_spend";

    public static string Usd(decimal value) => value.ToString("0.00##", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Throws a 409 <c>aicc_confirm_spend</c> that carries the estimate when it is above the admin's confirmation limit and the request did not confirm it.</summary>
    public static void RequireConfirmation(decimal estimateUsd, bool confirmed, string what)
    {
        var limit = (decimal)Tunables.AiccSpendConfirmAboveUsd.Value;
        if (confirmed || estimateUsd <= limit) return;
        throw ApiException.Conflict(ConfirmCode,
            "This will cost about $" + Usd(estimateUsd) + " (" + what + "). Continue? Actions estimated above $" + Usd(limit)
            + " need this confirmation (Tunables: Ask before a paid action above).",
            [new ApiFieldError("estimateUsd", ConfirmCode, Usd(estimateUsd))]);
    }
}

public sealed class AiccSpendGuard(LearnerDbContext db) : IAiccSpendGuard
{
    public Task EnsureCanSpendAsync(string skill, string purpose, CancellationToken ct) => EnsureCanSpendAsync(skill, purpose, 0m, ct);

    public async Task EnsureCanSpendAsync(string skill, string purpose, decimal estimateUsd, CancellationToken ct)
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

        var block = await BudgetBlockAsync(estimateUsd, ct);
        if (block is not null) throw ApiException.Conflict(block.Code, block.Message);
    }

    public async Task<AiccBudgetBlock?> BudgetBlockAsync(decimal estimateUsd, CancellationToken ct)
    {
        var estimate = Math.Max(0m, estimateUsd);
        var daily = (decimal)Tunables.AiccDailySpendCapUsd.Value;
        if (daily > 0)
        {
            var spent = await SpentTodayAsync(ct);
            if (spent >= daily || spent + estimate > daily)
                return new AiccBudgetBlock("aicc_daily_cap_reached", Refusal("daily", "today", spent, estimate, daily,
                    "'Daily spend limit' (aicc.spend.daily_cap_usd)", "wait for the next UTC day"));
        }

        var monthly = (decimal)Tunables.AiccMonthlySpendCapUsd.Value;
        if (monthly > 0)
        {
            var spent = await SpentThisMonthAsync(ct);
            if (spent >= monthly || spent + estimate > monthly)
                return new AiccBudgetBlock("aicc_monthly_cap_reached", Refusal("monthly", "this UTC month", spent, estimate, monthly,
                    "'Monthly spend limit' (aicc.spend.monthly_cap_usd)", "wait for the next UTC month"));
        }

        return null;
    }

    private static string Refusal(string cap, string period, decimal spent, decimal estimate, decimal limit, string tunable, string wait)
    {
        var projected = estimate > 0
            ? " and this action is estimated at " + AiccSpend.Usd(estimate) + " USD, which would pass"
            : ", which has reached";
        return "Refused by the " + cap + " spend limit: " + AiccSpend.Usd(spent) + " USD is already recorded " + period + projected
            + " the limit of " + AiccSpend.Usd(limit) + " USD. Raise " + tunable + " on the Tunables page, or " + wait + ".";
    }

    public async Task<decimal> SpentTodayAsync(CancellationToken ct)
    {
        var since = new DateTimeOffset(DateTimeOffset.UtcNow.Date, TimeSpan.Zero);
        var rows = await db.AiccLedgerEntries.AsNoTracking().Where(l => l.CreatedAt >= since)
            .Select(l => new { l.EstimatedCostUsd, l.ActualChargeUsd }).ToListAsync(ct);
        return rows.Sum(r => r.ActualChargeUsd ?? r.EstimatedCostUsd);
    }

    public async Task<decimal> SpentThisMonthAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var since = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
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
            var entry = await ledger.RecordAsync(NewEntry(r, r.Purpose, OperationOf(r), provider, model, result.Usage, result.EstimatedCostUsd, result.LatencyMs, "ok", null,
                result.UsageRecordId, started, result.RetryCount, null), ct);
            return new AiccModelCallResult(result.Completion, provider, model, entry.Id, result.EstimatedCostUsd, result.LatencyMs, result.UsageRecordId);
        }
        catch (Exception ex) when (ex is not ApiException)
        {
            var timedOut = ex is OperationCanceledException && !ct.IsCancellationRequested;
            var latency = (int)Math.Min(int.MaxValue, (DateTimeOffset.UtcNow - started).TotalMilliseconds);
            logger.LogWarning(ex, "AI Command Centre {Purpose} call for role {Role} on {Provider} failed.", r.Purpose, r.Role, r.Provider);
            await ledger.RecordAsync(NewEntry(r, r.Purpose, OperationOf(r), r.Provider, r.Model, null, 0, latency, "error", timedOut ? "timeout" : ex.GetType().Name, null,
                started, 0, AiccLedgerDetail.SafeFailureReason(ex, timedOut)), CancellationToken.None);
            throw;
        }
    }

    /// <summary>Keeps a value inside a column length. A longer value keeps its start and ends with a short hash of the whole, so two long values stay distinct.</summary>
    internal static string FitColumn(string value, int max)
        => value.Length <= max ? value : value[..(max - 9)] + "~" + AiccHash.Sha256Hex(value)[..8];

    /// <summary>What the call was for, for the cost ledger: a generation step of a job, a one-off generation, an edit, a simulation or a review.</summary>
    private static string OperationOf(AiccModelCallRequest r)
        => r.Purpose != AiccPurposes.Generation ? r.Purpose
            : r.Role.Contains("edit", StringComparison.OrdinalIgnoreCase) ? "edit"
            : r.StepId is not null ? "generation_step" : "generation";

    /// <summary>One ledger row for one physical call. The detail (operation, role, cache-write tokens, start and finish, outcome, a safe failure reason, whether another
    /// provider than the one asked for served it, the correlation id) goes in <see cref="AiccLedgerEntry.DetailJson"/>; the ledger service adds the billing account and funding source.</summary>
    internal static AiccLedgerEntry NewEntry(
        AiccModelCallRequest r, string kind, string operation, string provider, string model, AiUsage? usage, decimal cost, int latencyMs,
        string status, string? errorCode, string? usageRecordId, DateTimeOffset started, int retries, string? failureReason)
    {
        var finished = DateTimeOffset.UtcNow;
        return new AiccLedgerEntry
        {
            Id = Guid.NewGuid().ToString("N"), JobId = r.JobId, StepId = r.StepId, AgentId = r.AgentId, AssetVersionId = r.AssetVersionId,
            Kind = kind, Provider = provider, Model = model, ReasoningEffort = r.Effort,
            InputUnits = usage?.PromptTokens ?? 0, OutputUnits = usage?.CompletionTokens ?? 0, CachedUnits = usage?.CacheReadTokens ?? 0,
            Retries = Math.Max(0, retries), LatencyMs = latencyMs, Status = status, ErrorCode = errorCode, EstimatedCostUsd = cost, UsageRecordId = usageRecordId,
            ActorId = r.ActorId, CreatedAt = finished,
            DetailJson = new AiccLedgerDetail(
                Operation: operation, Role: r.Role, CacheWriteTokens: usage?.CacheWriteTokens ?? 0, StartedAt: started, FinishedAt: finished,
                Outcome: status, FailureReason: failureReason,
                FallbackServed: !string.Equals(provider, r.Provider, StringComparison.OrdinalIgnoreCase),
                RequestedModel: string.Equals(model, r.Model, StringComparison.OrdinalIgnoreCase) ? null : r.Model,
                CorrelationId: r.ResourceKey).ToJson(),
        };
    }
}

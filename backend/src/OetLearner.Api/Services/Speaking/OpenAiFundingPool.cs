using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Speaking;

// OpenAI funding-priority pool for live voice (owner addendum 11 Dec 2026). Several authorised OpenAI accounts can fund
// live voice in a fixed order: the account with the LOWEST priority number is tried first, the configured key
// (LIVEVOICE__OPENAIAPIKEY, the paid account) is always the last resort. Nothing here is a second credential store: the
// keys are AiProviderAccount rows under the seeded container provider row "openai-funding", added, ordered, switched on
// and off and reset on Admin > AI Providers > Accounts (encrypted, audited, masked to the last four characters).
//
// Off by default (Tunables.SpeakingOpenAiFundingPoolEnabled): with the switch off every call uses the configured key,
// exactly as before. Only a provider answer that proves the account itself is unusable (quota or billing exhausted,
// credential refused) moves a session creation to the next account. A refused creation mints no session, so nothing is
// billed for it; a timeout or any other failure is never retried on another account (it could mint a second session).
// An exhausted account is parked for a tunable time and is tried first again when it passes, so promotional credit is
// used again after a genuine renewal; an admin can clear the park at once with Reset on the account.

/// <summary>The key one session creation uses. <see cref="AccountId"/> is null for the configured (paid) key.</summary>
public sealed record OpenAiFundingKey(string? AccountId, string Label, string Hint, string ApiKey);

public interface IOpenAiFundingPool
{
    /// <summary>The next pool account to try, skipping those already rejected in this creation, or null when the pool is
    /// off or has no usable account left: the caller then uses the configured key.</summary>
    Task<OpenAiFundingKey?> PickAsync(IReadOnlyCollection<string> skipAccountIds, CancellationToken ct);

    /// <summary>The provider refused this account as unusable (quota/billing exhausted, or credential refused).</summary>
    Task RejectAsync(OpenAiFundingKey key, bool credentialRefused, CancellationToken ct);

    /// <summary>The key that created a session, so the hang-up uses the same account. Null = use the configured key.</summary>
    Task<string?> KeyForAccountAsync(string accountId, CancellationToken ct);

    /// <summary>Masked identity of the configured key, for the session audit when the pool is on.</summary>
    OpenAiFundingKey Configured(string apiKey);

    bool Enabled { get; }
}

public sealed class OpenAiFundingPool(
    IAiProviderAccountRegistry accounts,
    LearnerDbContext db,
    IDataProtectionProvider dataProtection,
    OetLearner.Api.Services.AiPipeline.IOpenAiPoolRegistry? poolRegistry = null) : IOpenAiFundingPool
{
    /// <summary>Code of the seeded container row. It is never routed to: it only owns the accounts.</summary>
    public const string ProviderCode = "openai-funding";
    public const string ConfiguredLabel = "configured key (paid)";

    private const string ProtectorPurpose = "AiProvider.PlatformKey.v1";

    public bool Enabled => Tunables.SpeakingOpenAiFundingPoolEnabled.Value;

    public async Task<OpenAiFundingKey?> PickAsync(IReadOnlyCollection<string> skipAccountIds, CancellationToken ct)
    {
        if (!Enabled) return null;
        try
        {
            // Expiry-first order: accounts with an active grant whose expiry is nearest come before the rest;
            // inside one account's grants the grant editor already orders by expiry. Accounts without grants keep
            // their saved priority after the credited accounts, and the configured paid key stays the caller's last resort.
            // The owner-approved order (openai.pool.account_order) leads, and accounts whose grants have all expired are added
            // to the skip set: the order list alone only re-ranks, it never excludes an eligible account.
            IReadOnlyList<string>? order = null;
            IReadOnlyCollection<string> skip = skipAccountIds;
            if (poolRegistry is not null)
            {
                try
                {
                    var plan = await poolRegistry.GetOrderPlanAsync(ct);
                    order = plan.OrderedAccountIds;
                    if (plan.SkippedAccountIds.Count > 0) skip = skipAccountIds.Concat(plan.SkippedAccountIds).ToList();
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { order = null; skip = skipAccountIds; }
            }
            var slot = await accounts.PickAndReserveAsync(ProviderCode, skip, ct, order);
            return slot is null ? null : new OpenAiFundingKey(slot.AccountId, slot.Label, Hint(slot.ApiKey), slot.ApiKey);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // An unreadable pool never stops a learner: the configured key serves the session, as it did before the pool.
            return null;
        }
    }

    public Task RejectAsync(OpenAiFundingKey key, bool credentialRefused, CancellationToken ct)
        => key.AccountId is null
            ? Task.CompletedTask
            : accounts.RecordOutcomeAsync(
                key.AccountId,
                credentialRefused ? AiProviderAccountOutcome.Unauthorized : AiProviderAccountOutcome.RateLimited,
                TimeSpan.FromHours(Tunables.SpeakingOpenAiFundingParkHours.Value),
                ct);

    public async Task<string?> KeyForAccountAsync(string accountId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(accountId)) return null;
        var encrypted = await db.AiProviderAccounts.AsNoTracking()
            .Where(a => a.Id == accountId)
            .Select(a => a.EncryptedApiKey)
            .FirstOrDefaultAsync(ct);
        if (string.IsNullOrEmpty(encrypted)) return null;
        try { return dataProtection.CreateProtector(ProtectorPurpose).Unprotect(encrypted); }
        catch { return null; }
    }

    public OpenAiFundingKey Configured(string apiKey) => new(null, ConfiguredLabel, Hint(apiKey), apiKey);

    private static string Hint(string key) => key.Length >= 4 ? "…" + key[^4..] : "…";
}

using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Companion;

/// <summary>What the learner surface and the admin view are told about one learner's free Sami trial.</summary>
/// <param name="State"><c>active</c>, <c>exhausted</c> or <c>converted</c> (see <see cref="CompanionFreeTrialStates"/>).</param>
/// <param name="Used">Learner messages counted so far.</param>
/// <param name="Limit">The allowance (10).</param>
/// <param name="Remaining">Messages left (never negative).</param>
/// <param name="TextOnly">True while the restriction applies: no voice, image, PDF, document or file.</param>
/// <param name="ConvertedPlanName">The package that ended the trial, once converted.</param>
public sealed record CompanionFreeTrialInfo(
    string State,
    int Used,
    int Limit,
    int Remaining,
    bool TextOnly,
    string? ConvertedPlanName = null);

public static class CompanionFreeTrialStates
{
    public const string Active = "active";
    public const string Exhausted = "exhausted";
    public const string Converted = "converted";
}

/// <summary>
/// The Free Sami Trial (owner order D-016): 10 lifetime, text-only learner messages for a Candidate who has never
/// purchased a paid package. A commercial trial entitlement, not a token quota: it counts messages in its own table
/// and never touches <c>AiQuotaCounter</c> or any token cap.
/// </summary>
public interface ICompanionFreeTrialService
{
    /// <summary>
    /// True when this learner has never purchased a paid package, so the trial applies to them. A package that is
    /// paid but still awaiting verification (<c>Pending</c>), a trial-status subscription, an unpaid checkout
    /// scaffold (<c>Draft</c>) and the hidden add-on container do not count as a purchase.
    /// </summary>
    Task<bool> IsEligibleAsync(string userId, CancellationToken ct);

    /// <summary>The trial as it stands now. A learner who has not sent a message yet has used 0.</summary>
    Task<CompanionFreeTrialInfo> GetAsync(string userId, CancellationToken ct);

    /// <summary>
    /// Counts one learner message. False when the allowance is already used (a race with another thread of the
    /// same learner), in which case nothing is counted. Atomic under the row's concurrency token.
    /// </summary>
    Task<bool> TryReserveAsync(string userId, CancellationToken ct);

    /// <summary>Gives a counted message back when the turn failed before any reply was produced.</summary>
    Task RefundAsync(string userId, CancellationToken ct);

    /// <summary>
    /// Stamps the conversion the first time a package that includes Sami is seen on a learner who had a trial row,
    /// and returns the converted info. Null when the learner never used the trial.
    /// </summary>
    Task<CompanionFreeTrialInfo?> MarkConvertedAsync(string userId, string? planCode, string? planName, CancellationToken ct);
}

public sealed class CompanionFreeTrialService(LearnerDbContext db, ILogger<CompanionFreeTrialService> logger)
    : ICompanionFreeTrialService
{
    private const int MaxAttempts = 5;

    public async Task<bool> IsEligibleAsync(string userId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId)) return false;

        var purchased = await db.Subscriptions.AsNoTracking()
            .AnyAsync(s => s.UserId == userId
                && s.PlanId != Subscription.StandaloneAddonPlanId
                && s.Status != SubscriptionStatus.Pending
                && s.Status != SubscriptionStatus.Trial
                // Draft is the pre-payment checkout scaffold: it never confers entitlements and is not a purchase.
                && s.Status != SubscriptionStatus.Draft, ct);
        return !purchased;
    }

    public async Task<CompanionFreeTrialInfo> GetAsync(string userId, CancellationToken ct)
    {
        var row = await db.CompanionFreeTrials.AsNoTracking().FirstOrDefaultAsync(t => t.UserId == userId, ct);
        return ToInfo(row);
    }

    public async Task<bool> TryReserveAsync(string userId, CancellationToken ct)
    {
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var row = await db.CompanionFreeTrials.FirstOrDefaultAsync(t => t.UserId == userId, ct);
            var now = DateTimeOffset.UtcNow;

            if (row is null)
            {
                var startLimit = CompanionFreeTrial.DefaultLimit;
                if (startLimit <= 0) return false; // an admin set the free allowance to zero: no new trial starts

                row = new CompanionFreeTrial
                {
                    Id = Guid.NewGuid().ToString("N"),
                    UserId = userId,
                    MessagesUsed = 1,
                    MessageLimit = startLimit,
                    CreatedAt = now,
                    FirstMessageAt = now,
                    UpdatedAt = now,
                    Version = 1,
                };
                db.CompanionFreeTrials.Add(row);
                try
                {
                    await db.SaveChangesAsync(ct);
                    return true;
                }
                catch (DbUpdateException)
                {
                    // Another thread of the same learner created the row first (unique UserId): count on theirs.
                    db.Entry(row).State = EntityState.Detached;
                    continue;
                }
            }

            if (row.MessagesUsed >= row.MessageLimit) return false;

            row.MessagesUsed++;
            row.FirstMessageAt ??= now;
            if (row.MessagesUsed >= row.MessageLimit) row.ExhaustedAt = now;
            row.UpdatedAt = now;
            row.Version++;
            try
            {
                await db.SaveChangesAsync(ct);
                return true;
            }
            catch (DbUpdateConcurrencyException)
            {
                await db.Entry(row).ReloadAsync(ct);
            }
        }

        logger.LogWarning("Free Sami trial reservation gave up after {Attempts} contended attempts for {UserId}.", MaxAttempts, userId);
        return false;
    }

    public async Task RefundAsync(string userId, CancellationToken ct)
    {
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var row = await db.CompanionFreeTrials.FirstOrDefaultAsync(t => t.UserId == userId, ct);
            if (row is null || row.MessagesUsed <= 0) return;

            row.MessagesUsed--;
            if (row.MessagesUsed < row.MessageLimit) row.ExhaustedAt = null;
            row.UpdatedAt = DateTimeOffset.UtcNow;
            row.Version++;
            try
            {
                await db.SaveChangesAsync(ct);
                return;
            }
            catch (DbUpdateConcurrencyException)
            {
                await db.Entry(row).ReloadAsync(ct);
            }
        }
    }

    public async Task<CompanionFreeTrialInfo?> MarkConvertedAsync(
        string userId, string? planCode, string? planName, CancellationToken ct)
    {
        var row = await db.CompanionFreeTrials.FirstOrDefaultAsync(t => t.UserId == userId, ct);
        if (row is null) return null;

        if (row.ConvertedAt is null)
        {
            var now = DateTimeOffset.UtcNow;
            row.ConvertedAt = now;
            row.ConvertedPlanCode = Truncate(planCode, 64);
            row.ConvertedPlanName = Truncate(planName, 128);
            row.UpdatedAt = now;
            row.Version++;
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (Exception ex) when (ex is DbUpdateException)
            {
                // Display-only stamp: a lost race or a transient fault must never take a paying learner's gate down.
                logger.LogDebug(ex, "Free Sami trial conversion stamp skipped for {UserId}.", userId);
                db.Entry(row).State = EntityState.Detached;
            }
        }

        return ToInfo(row);
    }

    private static CompanionFreeTrialInfo ToInfo(CompanionFreeTrial? row)
    {
        var limit = row?.MessageLimit > 0 ? row.MessageLimit : CompanionFreeTrial.DefaultLimit;
        var used = Math.Clamp(row?.MessagesUsed ?? 0, 0, limit);
        var remaining = Math.Max(0, limit - used);
        if (row?.ConvertedAt is not null)
        {
            return new CompanionFreeTrialInfo(CompanionFreeTrialStates.Converted, used, limit, remaining, false, row.ConvertedPlanName);
        }

        return new CompanionFreeTrialInfo(
            remaining == 0 ? CompanionFreeTrialStates.Exhausted : CompanionFreeTrialStates.Active,
            used, limit, remaining, true);
    }

    private static string? Truncate(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Length <= max ? value : value[..max];
}

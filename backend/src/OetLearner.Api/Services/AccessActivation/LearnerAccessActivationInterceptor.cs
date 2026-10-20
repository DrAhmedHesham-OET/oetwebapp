using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AccessActivation;

/// <summary>
/// The single choke point for "a learner's access became usable". It watches every EF save and, in the SAME database
/// transaction, records one <see cref="LearnerAccessActivation"/> row (an outbox) for each genuine activation. Because it
/// sits under <c>SaveChanges</c> it covers every path with no per-endpoint wiring to forget: gateway checkout with
/// automatic fulfilment, payment approval, manual-payment approval, Mark Fulfilled, admin Quick Grant / manual
/// allocation, add-on and assessment-pack grants, restorations.
///
/// <para>Only a real state change creates a row:</para>
/// <list type="bullet">
///   <item>a subscription created Active/Trial (admin grant);</item>
///   <item>Draft to Active (verified payment, automatic fulfilment) and Pending to Active (approval / Mark Fulfilled);</item>
///   <item>Suspended / Cancelled / Expired back to Active (labelled "restored", never a new purchase);</item>
///   <item>a subscription item (add-on, assessment pack, credits package) created Active.</item>
/// </list>
/// <para>
/// A Primary change, a pending or draft order, a failed payment, a freeze or resume, a dunning recovery, an expiry edit
/// or a UI refresh touches none of these transitions and so never produces a row. The hidden stand-alone add-on
/// container is skipped (its items are the product).
/// </para>
///
/// <para>
/// The row carries identity and timing only; the worker (<see cref="LearnerAccessActivationService"/>) resolves the
/// product name and re-verifies that the access is usable before it says so. This class must never fail a save: every
/// failure is swallowed and logged, because losing a notice is recoverable (the admin ledger shows the gap) and losing a
/// payment or a grant is not.
/// </para>
/// </summary>
public sealed class LearnerAccessActivationInterceptor : SaveChangesInterceptor
{
    private static readonly AsyncLocal<int> SuppressDepth = new();

    /// <summary>Set once by the worker at start-up so swallowed failures leave a trace.</summary>
    public static ILogger? Log { get; set; }

    /// <summary>
    /// Silences capture for the current async flow (demo-data seeding, bulk imports) so no learner is e-mailed for
    /// rows nobody granted. Dispose to resume.
    /// </summary>
    public static IDisposable Suppress()
    {
        SuppressDepth.Value++;
        return new SuppressionScope();
    }

    private sealed class SuppressionScope : IDisposable
    {
        private bool disposed;

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            SuppressDepth.Value--;
        }
    }

    private sealed record Candidate(
        string UserId,
        string Kind,
        string EntityId,
        string ParentSubscriptionId,
        string Label,
        string Trigger,
        DateTimeOffset EffectiveAt);

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        // allowQueries: false means Stage never awaits an incomplete task, so this does not block.
        Stage(eventData.Context, allowQueries: false, CancellationToken.None).GetAwaiter().GetResult();
        return base.SavingChanges(eventData, result);
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        await Stage(eventData.Context, allowQueries: true, cancellationToken);
        return await base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private static async Task Stage(DbContext? context, bool allowQueries, CancellationToken ct)
    {
        if (context is null || SuppressDepth.Value > 0)
        {
            return;
        }

        try
        {
            if (context.Model.FindEntityType(typeof(LearnerAccessActivation)) is null)
            {
                return;
            }

            var candidates = Collect(context);
            if (candidates.Count == 0)
            {
                return;
            }

            var batchId = $"lab-{Guid.NewGuid():N}";
            var now = DateTimeOffset.UtcNow;
            var activations = context.Set<LearnerAccessActivation>();
            var staged = new HashSet<string>(StringComparer.Ordinal);

            foreach (var candidate in candidates)
            {
                var userId = candidate.UserId;
                if (string.IsNullOrEmpty(userId) && allowQueries && !string.IsNullOrEmpty(candidate.ParentSubscriptionId))
                {
                    // The parent subscription is outside this unit of work: look the owner up.
                    userId = await context.Set<Subscription>()
                        .AsNoTracking()
                        .Where(s => s.Id == candidate.ParentSubscriptionId)
                        .Select(s => s.UserId)
                        .FirstOrDefaultAsync(ct) ?? string.Empty;
                }

                if (string.IsNullOrEmpty(userId))
                {
                    continue;
                }

                // A row for this exact entitlement is already staged in this context (a re-save after a failed save that
                // did not clear the tracker): never stage a second one, the unique key would reject the whole save.
                if (activations.Local.Any(a => a.UserId == userId
                        && a.Kind == candidate.Kind
                        && a.EntityId == candidate.EntityId
                        && context.Entry(a).State == EntityState.Added))
                {
                    continue;
                }

                var version = allowQueries
                    ? await NextVersionAsync(activations, userId, candidate.Kind, candidate.EntityId, ct)
                    : Random.Shared.Next(1, int.MaxValue);
                var dedupeKey = $"{userId}|{candidate.Kind}|{candidate.EntityId}|v{version}";
                if (!staged.Add(dedupeKey))
                {
                    continue;
                }

                activations.Add(new LearnerAccessActivation
                {
                    Id = $"laa-{Guid.NewGuid():N}",
                    UserId = userId,
                    Kind = candidate.Kind,
                    EntityId = candidate.EntityId,
                    ActivationVersion = version,
                    DedupeKey = dedupeKey,
                    BatchId = batchId,
                    Label = candidate.Label,
                    Trigger = candidate.Trigger,
                    Status = LearnerAccessActivationStatuses.Pending,
                    EffectiveAt = candidate.EffectiveAt,
                    CreatedAt = now,
                });
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Bookkeeping must never fail a save.
            Log?.LogError(ex, "Learner access activation capture failed; the entitlement change itself is unaffected.");
        }
    }

    private static async Task<int> NextVersionAsync(
        DbSet<LearnerAccessActivation> activations,
        string userId,
        string kind,
        string entityId,
        CancellationToken ct)
    {
        try
        {
            var highest = await activations
                .AsNoTracking()
                .Where(a => a.UserId == userId && a.Kind == kind && a.EntityId == entityId)
                .Select(a => (int?)a.ActivationVersion)
                .MaxAsync(ct);
            return (highest ?? 0) + 1;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // A lookup failure must not lose the notice: a random version cannot collide in practice.
            return Random.Shared.Next(1, int.MaxValue);
        }
    }

    private static List<Candidate> Collect(DbContext context)
    {
        var candidates = new List<Candidate>();
        var items = new List<SubscriptionItem>();
        var owners = new Dictionary<string, string>(StringComparer.Ordinal);
        var now = DateTimeOffset.UtcNow;

        // One Entries() pass (one DetectChanges), like UserStateInvalidationInterceptor.
        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.Entity is Subscription tracked)
            {
                owners[tracked.Id] = tracked.UserId;
            }

            if (entry.State is not (EntityState.Added or EntityState.Modified))
            {
                continue;
            }

            switch (entry.Entity)
            {
                case Subscription subscription:
                    CollectSubscription(entry, subscription, now, candidates);
                    break;
                case SubscriptionItem item when entry.State == EntityState.Added:
                    items.Add(item);
                    break;
            }
        }

        foreach (var item in items)
        {
            if (item.Status != SubscriptionItemStatus.Active)
            {
                continue;
            }

            candidates.Add(new Candidate(
                owners.TryGetValue(item.SubscriptionId, out var owner) ? owner : string.Empty,
                LearnerAccessActivationKinds.Item,
                item.Id,
                item.SubscriptionId,
                LearnerAccessActivationLabels.New,
                LearnerAccessActivationTriggers.ItemAdded,
                item.StartsAt > now ? item.StartsAt : now));
        }

        return candidates;
    }

    private static void CollectSubscription(
        EntityEntry entry,
        Subscription subscription,
        DateTimeOffset now,
        List<Candidate> candidates)
    {
        // The hidden add-on container is not a product; its items are.
        if (string.Equals(subscription.PlanId, Subscription.StandaloneAddonPlanId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (subscription.Status is not (SubscriptionStatus.Active or SubscriptionStatus.Trial))
        {
            return;
        }

        string label;
        string trigger;
        if (entry.State == EntityState.Added)
        {
            label = LearnerAccessActivationLabels.New;
            trigger = LearnerAccessActivationTriggers.DirectGrant;
        }
        else
        {
            var status = entry.Property(nameof(Subscription.Status));
            if (!status.IsModified
                || status.OriginalValue is not SubscriptionStatus original
                || original == subscription.Status)
            {
                return;
            }

            switch (original)
            {
                case SubscriptionStatus.Draft:
                    label = LearnerAccessActivationLabels.New;
                    trigger = LearnerAccessActivationTriggers.PaymentAuto;
                    break;
                case SubscriptionStatus.Pending:
                    label = LearnerAccessActivationLabels.New;
                    trigger = LearnerAccessActivationTriggers.PendingReleased;
                    break;
                case SubscriptionStatus.Suspended:
                case SubscriptionStatus.Cancelled:
                case SubscriptionStatus.Expired:
                    label = LearnerAccessActivationLabels.Restored;
                    trigger = LearnerAccessActivationTriggers.Restored;
                    break;
                default:
                    // Trial/Active/FreezeRequested/Frozen/PastDue/Paused -> Active is a resume or a recovery, not new access.
                    return;
            }
        }

        candidates.Add(new Candidate(
            subscription.UserId,
            LearnerAccessActivationKinds.Subscription,
            subscription.Id,
            subscription.Id,
            label,
            trigger,
            subscription.StartedAt > now ? subscription.StartedAt : now));
    }
}

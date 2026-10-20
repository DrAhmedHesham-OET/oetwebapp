using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Data;

/// <summary>
/// Learner access-activation outbox (candidate "your access is ready" confirmation). Written by
/// <c>LearnerAccessActivationInterceptor</c> in the same transaction as the entitlement change and drained by
/// <c>LearnerAccessActivationWorker</c>.
/// </summary>
public partial class LearnerDbContext
{
    public DbSet<LearnerAccessActivation> LearnerAccessActivations => Set<LearnerAccessActivation>();

    partial void OnModelCreatingAccessActivations(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LearnerAccessActivation>(e =>
        {
            e.HasKey(x => x.Id);
            // The deduplication guarantee: one row per user + entitlement + activation version.
            e.HasIndex(x => x.DedupeKey).IsUnique();
            // Worker: "what is waiting to be delivered".
            e.HasIndex(x => new { x.Status, x.EffectiveAt });
            // Dashboard: "what has this learner not yet acknowledged".
            e.HasIndex(x => new { x.UserId, x.Status });
            // Worker: "which confirmation e-mails are held for an unverified address" - without a full scan of delivered rows.
            e.HasIndex(x => x.EmailState);
        });
    }
}

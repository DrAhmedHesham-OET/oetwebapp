using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Data;

// Native placement engine persistence. Hand-authored migration
// 20270212090000_AddPlacementEngine creates the tables and indexes (ADR 0001). The matching entries in
// LearnerDbContextModelSnapshot are hand-written and must stay identical to the configuration below:
// every property, MaxLength, jsonb mapping and index name, or `dotnet ef migrations
// has-pending-model-changes` fails. Change this file, the entities and the snapshot together.
public partial class LearnerDbContext
{
    public DbSet<PlacementEngineSession> PlacementEngineSessions => Set<PlacementEngineSession>();
    public DbSet<PlacementEngineReviewFlag> PlacementEngineReviewFlags => Set<PlacementEngineReviewFlag>();

    partial void OnModelCreatingPlacementEngine(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PlacementEngineSession>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.DataJson).HasColumnType("jsonb");
            entity.HasIndex(x => new { x.CandidateUid, x.CreatedAt });
        });

        modelBuilder.Entity<PlacementEngineReviewFlag>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.SessionId);
            entity.HasIndex(x => new { x.SessionId, x.FlagType });
        });
    }
}

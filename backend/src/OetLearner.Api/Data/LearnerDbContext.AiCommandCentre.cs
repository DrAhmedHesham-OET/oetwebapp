using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Data;

// AI Command Centre (owner specification v2.1, 12 Nov 2026). Hand-authored migration 20270312090000_AiCommandCentreFoundation
// (ModelSnapshot updated by hand). No foreign keys: every cross-table reference is a plain string id so a retired bundle,
// archived asset or purged job can never block an append-only audit or ledger row.
public partial class LearnerDbContext
{
    public DbSet<AiccAgent> AiccAgents => Set<AiccAgent>();
    public DbSet<AiccReleaseBundle> AiccReleaseBundles => Set<AiccReleaseBundle>();
    public DbSet<AiccEnvironmentPointer> AiccEnvironmentPointers => Set<AiccEnvironmentPointer>();
    public DbSet<AiccJob> AiccJobs => Set<AiccJob>();
    public DbSet<AiccJobStep> AiccJobSteps => Set<AiccJobStep>();
    public DbSet<AiccLedgerEntry> AiccLedgerEntries => Set<AiccLedgerEntry>();
    public DbSet<AiccAsset> AiccAssets => Set<AiccAsset>();
    public DbSet<AiccAssetVersion> AiccAssetVersions => Set<AiccAssetVersion>();
    public DbSet<AiccReviewRun> AiccReviewRuns => Set<AiccReviewRun>();
    public DbSet<AiccReviewerInputSnapshot> AiccReviewerInputSnapshots => Set<AiccReviewerInputSnapshot>();
    public DbSet<AiccFinding> AiccFindings => Set<AiccFinding>();
    public DbSet<AiccAdjudication> AiccAdjudications => Set<AiccAdjudication>();
    public DbSet<AiccApproval> AiccApprovals => Set<AiccApproval>();
    public DbSet<AiccPublication> AiccPublications => Set<AiccPublication>();
    public DbSet<AiccAuditEntry> AiccAuditEntries => Set<AiccAuditEntry>();
    public DbSet<AiccDocument> AiccDocuments => Set<AiccDocument>();

    // Money columns are pinned to the numeric precision the hand-authored migration created, so the model, the snapshot and
    // the real table agree instead of drifting to the decimal default.
    partial void OnModelCreatingAiCommandCentre(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AiccJob>(entity =>
        {
            entity.Property(x => x.EstimatedCostUsd).HasPrecision(12, 4);
            entity.Property(x => x.SpendCapUsd).HasPrecision(12, 4);
        });

        modelBuilder.Entity<AiccLedgerEntry>(entity =>
        {
            entity.Property(x => x.EstimatedCostUsd).HasPrecision(12, 6);
            entity.Property(x => x.ActualChargeUsd).HasPrecision(12, 6);
        });
    }
}

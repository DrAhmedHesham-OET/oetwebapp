using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Data;

/// <summary>AI Pipeline Control Center: saved per-stage provider order, its revision history,
/// and the operator-entered credit grants behind the usage dashboard.</summary>
public partial class LearnerDbContext
{
    public DbSet<AiPipelineStage> AiPipelineStages => Set<AiPipelineStage>();
    public DbSet<AiPipelineStageRevision> AiPipelineStageRevisions => Set<AiPipelineStageRevision>();
    public DbSet<AiCreditGrant> AiCreditGrants => Set<AiCreditGrant>();
    public DbSet<AiPipelineScheduledChange> AiPipelineScheduledChanges => Set<AiPipelineScheduledChange>();
    /// <summary>Durable reviewer performance rows (monitoring only; never on the candidate critical path).</summary>
    public DbSet<AiReviewerRun> AiReviewerRuns => Set<AiReviewerRun>();

    // Automated Daily AI Cost & Usage Report (owner directive 2026-10-15).
    public DbSet<AiCostReportSettings> AiCostReportSettings => Set<AiCostReportSettings>();
    public DbSet<AiCostReportRun> AiCostReportRuns => Set<AiCostReportRun>();
    public DbSet<AiCostReportDelivery> AiCostReportDeliveries => Set<AiCostReportDelivery>();

    // AI Pipeline Control Center phase 2: pins GrantUsd to the numeric(12,2) the
    // hand-authored 20270118090000_AddAiCreditGrants migration created, so the
    // model, the snapshot and the real table agree instead of drifting to the
    // decimal default precision.
    partial void OnModelCreatingAiPipeline(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AiCreditGrant>(entity =>
        {
            entity.Property(x => x.GrantUsd).HasPrecision(12, 2);
            entity.Property(x => x.ConsoleBalanceUsd).HasPrecision(12, 2);
            // Kind defaults to api_credit so every pre-existing row keeps its current meaning and the guard can
            // select API credits without scanning Cloud Session Credits (owner directive 2026-10-15).
            entity.Property(x => x.Kind).HasMaxLength(32).HasDefaultValue(AiCreditGrantKinds.ApiCredit);
        });

        modelBuilder.Entity<AiReviewerRun>(entity =>
        {
            // Score before/after the reviewer; pinned to numeric(12,2) so the model, snapshot and table agree.
            entity.Property(x => x.ScoreBefore).HasPrecision(12, 2);
            entity.Property(x => x.ScoreAfter).HasPrecision(12, 2);
        });
    }
}

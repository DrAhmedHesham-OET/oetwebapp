using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Data;

// Free Practice Campaign (10 Nov 2026): the campaign switch, its activation waves, the per-account enrolment, the allowance
// window and the promotional ledger. Hand-authored migration 20270310090000_FreePracticeCampaign (ModelSnapshot updated);
// 20270311090000_FreePracticeWeightedPolicy (11 Nov 2026) adds the campaign states, the weighted policy versions and the unit columns.
public partial class LearnerDbContext
{
    public DbSet<FreePracticeCampaign> FreePracticeCampaigns => Set<FreePracticeCampaign>();
    public DbSet<FreePracticeActivationWave> FreePracticeActivationWaves => Set<FreePracticeActivationWave>();
    public DbSet<FreePracticeEnrolment> FreePracticeEnrolments => Set<FreePracticeEnrolment>();
    public DbSet<FreePracticeWindow> FreePracticeWindows => Set<FreePracticeWindow>();
    public DbSet<FreePracticeUsage> FreePracticeUsages => Set<FreePracticeUsage>();
    public DbSet<FreePracticePolicyVersion> FreePracticePolicyVersions => Set<FreePracticePolicyVersion>();
    public DbSet<FreePracticeExclusion> FreePracticeExclusions => Set<FreePracticeExclusion>();

    partial void OnModelCreatingFreePractice(ModelBuilder modelBuilder)
    {
        // 5 Dec 2026: per-account exclusion (20270322090000_FreePracticeCohortsPeriodsExclusions); one block per campaign and account.
        modelBuilder.Entity<FreePracticeExclusion>()
            .HasIndex(x => new { x.CampaignId, x.UserId })
            .IsUnique();
        modelBuilder.Entity<FreePracticePolicyVersion>()
            .HasIndex(x => new { x.CampaignId, x.VersionNumber })
            .IsUnique();
        modelBuilder.Entity<FreePracticeActivationWave>()
            .HasIndex(x => new { x.CampaignId, x.SequenceNumber })
            .IsUnique();
        modelBuilder.Entity<FreePracticeEnrolment>()
            .HasIndex(x => new { x.CampaignId, x.UserId })
            .IsUnique();
        modelBuilder.Entity<FreePracticeWindow>()
            .HasIndex(x => new { x.CampaignId, x.UserId })
            .IsUnique();
        modelBuilder.Entity<FreePracticeUsage>()
            .HasIndex(x => new { x.CampaignId, x.AttemptKey })
            .IsUnique();
        modelBuilder.Entity<FreePracticeUsage>()
            .HasIndex(x => new { x.UserId, x.CreatedAt });
    }
}

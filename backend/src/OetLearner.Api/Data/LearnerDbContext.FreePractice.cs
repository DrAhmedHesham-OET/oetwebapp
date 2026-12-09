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

    // One-time 600-credit Free Practice Trial (8 Dec 2026), migration 20270328090000_FreeTrialOneTime.
    public DbSet<FreeTrialAccount> FreeTrialAccounts => Set<FreeTrialAccount>();
    public DbSet<FreeTrialLedgerEntry> FreeTrialLedgerEntries => Set<FreeTrialLedgerEntry>();
    public DbSet<FreeTrialReservation> FreeTrialReservations => Set<FreeTrialReservation>();
    public DbSet<FreeTrialContentItem> FreeTrialContentItems => Set<FreeTrialContentItem>();
    public DbSet<FreeTrialAccountLink> FreeTrialAccountLinks => Set<FreeTrialAccountLink>();
    public DbSet<FreeTrialEvent> FreeTrialEvents => Set<FreeTrialEvent>();

    // Admin control of the trial (9 Dec 2026), migration 20270330090000_FreeTrialAdminControl.
    public DbSet<FreeTrialPolicyVersion> FreeTrialPolicyVersions => Set<FreeTrialPolicyVersion>();
    public DbSet<FreeTrialOverride> FreeTrialOverrides => Set<FreeTrialOverride>();
    public DbSet<FreeTrialDeviceLink> FreeTrialDeviceLinks => Set<FreeTrialDeviceLink>();

    partial void OnModelCreatingFreePractice(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<FreeTrialPolicyVersion>().HasIndex(x => x.Version).IsUnique();
        modelBuilder.Entity<FreeTrialOverride>(entity =>
        {
            entity.HasIndex(x => x.EmailKey).IsUnique();
            entity.HasIndex(x => x.UserId);
        });
        modelBuilder.Entity<FreeTrialDeviceLink>(entity =>
        {
            entity.HasIndex(x => new { x.UserId, x.Kind, x.Hash }).IsUnique();
            entity.HasIndex(x => new { x.Kind, x.Hash });
            entity.HasIndex(x => x.LastSeenAt);
        });

        // One-time trial: one wallet per account (grant once), never negative, one ledger row per idempotency key, one hold per attempt.
        modelBuilder.Entity<FreeTrialAccount>(entity =>
        {
            entity.HasIndex(x => x.UserId).IsUnique();
            entity.HasIndex(x => new { x.Status, x.CreatedAt });
            entity.HasIndex(x => x.EmailHash);
            entity.HasIndex(x => x.IpHash);
            entity.HasIndex(x => x.DeviceHash);
            entity.HasIndex(x => x.FingerprintHash);
            entity.ToTable(t => t.HasCheckConstraint(
                "CK_FreeTrialAccounts_NonNegative", "\"Balance\" >= 0 AND \"Reserved\" >= 0 AND \"Spent\" >= 0"));
        });
        modelBuilder.Entity<FreeTrialLedgerEntry>(entity =>
        {
            entity.HasIndex(x => x.IdempotencyKey).IsUnique();
            entity.HasIndex(x => new { x.UserId, x.CreatedAt });
            entity.HasIndex(x => new { x.Kind, x.CreatedAt });
        });
        modelBuilder.Entity<FreeTrialReservation>(entity =>
        {
            entity.HasIndex(x => x.AttemptKey).IsUnique();
            entity.HasIndex(x => new { x.UserId, x.Status });
            entity.HasIndex(x => new { x.Status, x.CreatedAt });
        });
        modelBuilder.Entity<FreeTrialContentItem>()
            .HasIndex(x => new { x.Skill, x.ProfessionId, x.ContentId })
            .IsUnique();
        modelBuilder.Entity<FreeTrialAccountLink>(entity =>
        {
            entity.HasIndex(x => new { x.UserId, x.LinkedUserId }).IsUnique();
            entity.HasIndex(x => x.LinkedUserId);
        });
        modelBuilder.Entity<FreeTrialEvent>(entity =>
        {
            entity.HasIndex(x => new { x.Kind, x.CreatedAt });
            entity.HasIndex(x => new { x.UserId, x.CreatedAt });
        });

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

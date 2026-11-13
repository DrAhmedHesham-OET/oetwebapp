using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Data;

public partial class LearnerDbContext
{
    public DbSet<WritingPaperAttempt> WritingPaperAttempts => Set<WritingPaperAttempt>();
    public DbSet<WritingPaperPage> WritingPaperPages => Set<WritingPaperPage>();
    public DbSet<WritingPaperSettings> WritingPaperSettingsRows => Set<WritingPaperSettings>();
    public DbSet<WritingPaperAccessRule> WritingPaperAccessRules => Set<WritingPaperAccessRule>();
    public DbSet<WritingPaperVerifiedWord> WritingPaperVerifiedWords => Set<WritingPaperVerifiedWord>();

    partial void OnModelCreatingWritingPaper(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<WritingPaperAttempt>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.UserId, x.CreatedAt });
            e.HasIndex(x => new { x.UserId, x.ScenarioId });
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.SubmissionId);
        });

        modelBuilder.Entity<WritingPaperPage>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.AttemptId, x.PageNo });
            e.HasIndex(x => x.UserId);
        });

        modelBuilder.Entity<WritingPaperSettings>(e =>
        {
            e.HasKey(x => x.Id);
            e.ToTable("WritingPaperSettings");
        });

        modelBuilder.Entity<WritingPaperAccessRule>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.Scope, x.Key }).IsUnique();
        });

        modelBuilder.Entity<WritingPaperVerifiedWord>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.PageSha256, x.BoxKey });
            e.HasIndex(x => new { x.UserId, x.AltKey });
            e.HasIndex(x => new { x.AltKey, x.Status });
            e.HasIndex(x => x.AttemptId);
        });
    }
}

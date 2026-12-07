using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Data;

/// <summary>Mock Examination Centre (owner brief 07 Dec 2026): ledger, exclusive sets, sittings, assessments, mentors, bookings, results, outbox.</summary>
public partial class LearnerDbContext
{
    public DbSet<MockExamEntitlementLot> MockExamEntitlementLots => Set<MockExamEntitlementLot>();

    public DbSet<MockExamEntitlementUse> MockExamEntitlementUses => Set<MockExamEntitlementUse>();

    public DbSet<MockExamSet> MockExamSets => Set<MockExamSet>();

    public DbSet<MockExamSitting> MockExamSittings => Set<MockExamSitting>();

    public DbSet<MockExamSection> MockExamSections => Set<MockExamSection>();

    public DbSet<MockExamAssessment> MockExamAssessments => Set<MockExamAssessment>();

    public DbSet<MockExamMentor> MockExamMentors => Set<MockExamMentor>();

    public DbSet<MockExamBooking> MockExamBookings => Set<MockExamBooking>();

    public DbSet<MockExamResult> MockExamResults => Set<MockExamResult>();

    public DbSet<MockExamMessage> MockExamMessages => Set<MockExamMessage>();

    public DbSet<MockExamSittingEvent> MockExamSittingEvents => Set<MockExamSittingEvent>();

    public DbSet<MockExamCandidateProfile> MockExamCandidateProfiles => Set<MockExamCandidateProfile>();
}

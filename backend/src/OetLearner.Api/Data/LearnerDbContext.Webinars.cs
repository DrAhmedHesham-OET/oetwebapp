using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Data;

/// <summary>Webinars Management System (owner brief 21 Nov 2026): events, registrations, the email outbox and attendance evidence.</summary>
public partial class LearnerDbContext
{
    public DbSet<Webinar> Webinars => Set<Webinar>();

    public DbSet<WebinarRegistration> WebinarRegistrations => Set<WebinarRegistration>();

    public DbSet<WebinarMessage> WebinarMessages => Set<WebinarMessage>();

    public DbSet<WebinarAttendanceSegment> WebinarAttendanceSegments => Set<WebinarAttendanceSegment>();
}

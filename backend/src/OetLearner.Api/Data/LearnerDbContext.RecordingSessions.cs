using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Data;

public partial class LearnerDbContext
{
    public DbSet<RecordingClient> RecordingClients => Set<RecordingClient>();
    public DbSet<RecordingSession> RecordingSessions => Set<RecordingSession>();
}

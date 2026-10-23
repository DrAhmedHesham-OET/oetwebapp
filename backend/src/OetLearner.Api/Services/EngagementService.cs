using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Services.Performance;

namespace OetLearner.Api.Services;

/// <summary>
/// Learner engagement signals. The streak itself is NOT counted here any more: three separate pipelines (this one, the
/// gamification counter and the Reading pathway) kept three different numbers, and this one was never called at all. The one
/// authoritative Daily Learning Streak is derived from the learner's recorded study by <see cref="ILearnerStreakService"/>.
/// The invented "target-date probability" this service used to compute is retired with the rest of the unvalidated forecasts.
/// </summary>
public class EngagementService(LearnerDbContext db, ILearnerStreakService streaks)
{
    /// <summary>
    /// Records practice minutes without touching the streak (e.g., for passive activities).
    /// </summary>
    public async Task RecordActivityAsync(string userId, int durationMinutes, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null) return;

        user.TotalPracticeMinutes += Math.Max(0, durationMinutes);
        user.LastActiveAt = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Uses a streak freeze to cover one missed day of the Daily Learning Streak.
    /// Returns true if the freeze was applied, false if no freeze was available or none was needed.
    /// </summary>
    public Task<bool> UseStreakFreezeAsync(string userId, CancellationToken ct)
        => streaks.ApplyFreezeAsync(userId, ct);
}

using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Performance;

namespace OetLearner.Api.Services.Reading;

// ═════════════════════════════════════════════════════════════════════════════
// Streak Service — Reading Module Pathway WS5
//
// Tracks daily activity streaks per learner.  A day "qualifies" when the
// learner answers ≥8 questions.  CurrentStreak is the number of consecutive
// qualifying days up to and including today; LongestStreak is the all-time
// high watermark stored on the latest StreakRecord row.
// ═════════════════════════════════════════════════════════════════════════════

public interface IStreakService
{
    /// <summary>Record N questions answered today.  Creates or updates today's
    /// <see cref="StreakRecord"/> and recomputes the streak counters.</summary>
    Task RecordActivityAsync(string userId, int questionsAnswered, CancellationToken ct);

    /// <summary>Return the current streak status without mutating anything.</summary>
    Task<StreakStatusDto> GetStreakStatusAsync(string userId, CancellationToken ct);
}

public sealed record StreakStatusDto(
    int CurrentStreak,
    int LongestStreak,
    int QuestionsToday,
    bool StreakQualifiesForToday);

public sealed class StreakService(LearnerDbContext db, ILearnerStreakService streaks) : IStreakService
{
    /// <summary>Minimum questions per day to count as a streak day.</summary>
    private static int StreakThreshold => OetLearner.Api.Services.TunableConfig.Tunables.EngagementReadingStreakMinQuestions.Value;

    // ── RecordActivityAsync ───────────────────────────────────────────────────

    public async Task RecordActivityAsync(string userId, int questionsAnswered, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        // Upsert today's row
        var record = await db.StreakRecords
            .FirstOrDefaultAsync(r => r.UserId == userId && r.Date == today, ct);

        if (record is null)
        {
            record = new StreakRecord
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                Date = today,
                QuestionsAnsweredToday = 0
            };
            db.StreakRecords.Add(record);
        }

        record.QuestionsAnsweredToday += questionsAnswered;
        record.HasActivity = record.QuestionsAnsweredToday >= StreakThreshold;

        // Recompute CurrentStreak: count consecutive prior qualifying days
        int streak = record.HasActivity ? 1 : 0;

        if (record.HasActivity)
        {
            // Walk backwards from yesterday; stop at first gap
            var checkDate = today.AddDays(-1);
            while (true)
            {
                var prior = await db.StreakRecords
                    .AsNoTracking()
                    .FirstOrDefaultAsync(r => r.UserId == userId && r.Date == checkDate, ct);

                if (prior is null || !prior.HasActivity)
                    break;

                streak++;
                checkDate = checkDate.AddDays(-1);
            }
        }

        record.CurrentStreak = streak;
        record.LongestStreak = Math.Max(record.LongestStreak, streak);

        // Also update LongestStreak on any previous row that may hold a higher value
        // (safe because LongestStreak is monotonically non-decreasing on today's row)
        var previousBest = await db.StreakRecords
            .AsNoTracking()
            .Where(r => r.UserId == userId && r.Date < today)
            .MaxAsync(r => (int?)r.LongestStreak, ct) ?? 0;

        record.LongestStreak = Math.Max(record.LongestStreak, previousBest);

        await db.SaveChangesAsync(ct);
    }

    // ── GetStreakStatusAsync ──────────────────────────────────────────────────

    public async Task<StreakStatusDto> GetStreakStatusAsync(string userId, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var todayRecord = await db.StreakRecords
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.UserId == userId && r.Date == today, ct);

        // The streak itself is the ONE Daily Learning Streak shared with the Dashboard and Progress. This service only keeps
        // the Reading pathway's own signal: how many questions were answered today and whether that alone makes a streak day.
        var daily = await streaks.GetAsync(userId, null, ct);
        return new StreakStatusDto(
            daily.Current,
            daily.Longest,
            todayRecord?.QuestionsAnsweredToday ?? 0,
            todayRecord?.HasActivity ?? false);
    }
}

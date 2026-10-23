using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Performance;

/// <summary>One local calendar day of the last week and whether the learner studied on it.</summary>
public sealed record StreakDay(string Date, bool Active);

/// <summary>
/// The ONE Daily Learning Streak every surface reads (Dashboard, Progress, Achievements, the Reading pathway, Sami).
/// </summary>
/// <param name="Current">Consecutive local days of study ending today, or yesterday while today is still open.</param>
/// <param name="Longest">The longest run of consecutive study days in the learner's whole history.</param>
/// <param name="ActiveToday">True once the learner has done qualifying study on their local calendar day.</param>
/// <param name="LastActiveDate">Local date (yyyy-MM-dd) of the most recent study day, or null before the first one.</param>
/// <param name="Today">The learner's local date (yyyy-MM-dd) the streak was computed against.</param>
/// <param name="TimeZone">The IANA zone the local days were cut in (the learner's saved zone, UTC until one is known).</param>
/// <param name="FreezesAvailable">Streak freezes the learner can still use (a freeze covers one missed day).</param>
public sealed record DailyLearningStreak(
    int Current,
    int Longest,
    bool ActiveToday,
    string? LastActiveDate,
    string Today,
    string TimeZone,
    int FreezesAvailable,
    IReadOnlyList<StreakDay> Last7Days);

public interface ILearnerStreakService
{
    /// <param name="clientTimeZone">The browser's IANA zone. It is only used to capture the learner's zone ONCE, while the
    /// saved one is still the UTC default; afterwards the saved zone wins so every device cuts the same days.</param>
    Task<DailyLearningStreak> GetAsync(string userId, string? clientTimeZone, CancellationToken ct);

    /// <summary>Uses one streak freeze to cover exactly one missed day. False when none is available or none is needed.</summary>
    Task<bool> ApplyFreezeAsync(string userId, CancellationToken ct);
}

/// <summary>
/// The streak is DERIVED from the learner's own recorded study, never counted by an event handler that can be skipped,
/// repeated or run twice. Three separate pipelines used to keep three different numbers (a User mirror that nothing ever
/// wrote, a gamification counter and the Reading pathway's 8-question rule); this replaces all three.
///
/// A local calendar day is a study day when the learner SUBMITTED or FINISHED any of: a Listening or Reading paper (a full
/// test or a part practice), a Writing letter, a Speaking card or mock, a full-mock section, a legacy attempt, or when the
/// Reading pathway recorded an active day (its 8-question day, or a streak-freeze day). One timestamp or one hundred on the
/// same day is one study day, so repeats, reloads and a second device can never double-count. Days are cut in the learner's
/// own time zone, so a late-evening submission belongs to the day the learner lived it.
/// </summary>
public sealed class LearnerStreakService(LearnerDbContext db, TimeProvider clock) : ILearnerStreakService
{
    private const int MaxZoneIdLength = 64;
    private const string DefaultZone = "UTC";

    public async Task<DailyLearningStreak> GetAsync(string userId, string? clientTimeZone, CancellationToken ct)
    {
        var zone = await ResolveZoneAsync(userId, clientTimeZone, ct);
        var (days, today) = await LoadDaysAsync(userId, zone, ct);
        var freezes = await FreezesAvailableAsync(userId, ct);
        return Build(days, today, zone, freezes);
    }

    public async Task<bool> ApplyFreezeAsync(string userId, CancellationToken ct)
    {
        var zone = await ResolveZoneAsync(userId, null, ct);
        var (days, today) = await LoadDaysAsync(userId, zone, ct);

        // A freeze covers ONE missed day: yesterday has no study but the day before it has, so a run exists to protect.
        var yesterday = today.AddDays(-1);
        if (days.Contains(yesterday) || !days.Contains(yesterday.AddDays(-1)))
        {
            return false;
        }

        var streak = await db.LearnerStreaks.FindAsync([userId], ct);
        if (streak is null)
        {
            streak = new LearnerStreak
            {
                UserId = userId,
                CurrentStreak = 0,
                LongestStreak = 0,
                LastActiveDate = yesterday,
                StreakFreezeCount = 1,
                StreakFreezeUsedCount = 0,
            };
            db.LearnerStreaks.Add(streak);
        }

        if (streak.StreakFreezeCount - streak.StreakFreezeUsedCount <= 0)
        {
            return false;
        }

        var record = await db.StreakRecords.FirstOrDefaultAsync(r => r.UserId == userId && r.Date == yesterday, ct);
        if (record is null)
        {
            db.StreakRecords.Add(new StreakRecord
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                Date = yesterday,
                HasActivity = true,
                QuestionsAnsweredToday = 0,
                CurrentStreak = 0,
                LongestStreak = 0,
            });
        }
        else
        {
            record.HasActivity = true;
        }

        streak.StreakFreezeUsedCount++;
        streak.LastFreezeUsedDate = yesterday;
        await db.SaveChangesAsync(ct);
        return true;
    }

    private async Task<int> FreezesAvailableAsync(string userId, CancellationToken ct)
    {
        var row = await db.LearnerStreaks.AsNoTracking()
            .Where(s => s.UserId == userId)
            .Select(s => new { s.StreakFreezeCount, s.StreakFreezeUsedCount })
            .FirstOrDefaultAsync(ct);
        // A learner with no row yet still owns the one free freeze every account starts with.
        return row is null ? 1 : Math.Max(0, row.StreakFreezeCount - row.StreakFreezeUsedCount);
    }

    private async Task<TimeZoneInfo> ResolveZoneAsync(string userId, string? clientTimeZone, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        var saved = user?.Timezone;
        var savedZone = TryFindZone(saved);
        var savedIsDefault = savedZone is null || string.Equals(saved?.Trim(), DefaultZone, StringComparison.OrdinalIgnoreCase);

        // Capture the learner's real zone exactly once. After that the saved zone is authoritative, so two devices in two
        // zones can never disagree about which day a submission belongs to.
        if (user is not null && savedIsDefault && !string.IsNullOrWhiteSpace(clientTimeZone))
        {
            var candidate = clientTimeZone.Trim();
            var candidateZone = candidate.Length <= MaxZoneIdLength ? TryFindZone(candidate) : null;
            if (candidateZone is not null && !string.Equals(candidate, DefaultZone, StringComparison.OrdinalIgnoreCase))
            {
                user.Timezone = candidate;
                try
                {
                    await db.SaveChangesAsync(ct);
                    return candidateZone;
                }
                catch (DbUpdateException)
                {
                    // A concurrent request saved a zone first; fall through and use whatever is stored.
                    db.Entry(user).State = EntityState.Detached;
                }
            }
        }

        return savedZone ?? TimeZoneInfo.Utc;
    }

    private static TimeZoneInfo? TryFindZone(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id.Trim());
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return null;
        }
    }

    private async Task<(SortedSet<DateOnly> Days, DateOnly Today)> LoadDaysAsync(string userId, TimeZoneInfo zone, CancellationToken ct)
    {
        var instants = new List<DateTimeOffset>();

        void AddAll(IEnumerable<DateTimeOffset?> source)
        {
            foreach (var at in source)
            {
                if (at.HasValue)
                {
                    instants.Add(at.Value);
                }
            }
        }

        AddAll(await db.ListeningAttempts.AsNoTracking()
            .Where(a => a.UserId == userId && a.Status == ListeningAttemptStatus.Submitted && a.SubmittedAt != null)
            .Select(a => a.SubmittedAt)
            .ToListAsync(ct));
        AddAll(await db.ReadingAttempts.AsNoTracking()
            .Where(a => a.UserId == userId && a.Status == ReadingAttemptStatus.Submitted && a.SubmittedAt != null)
            .Select(a => a.SubmittedAt)
            .ToListAsync(ct));
        AddAll((await db.WritingSubmissions.AsNoTracking()
                .Where(s => s.UserId == userId)
                .Select(s => s.SubmittedAt)
                .ToListAsync(ct))
            .Select(at => (DateTimeOffset?)at));
        AddAll(await db.SpeakingSessions.AsNoTracking()
            .Where(s => s.UserId == userId && s.SubmittedAt != null)
            .Select(s => s.SubmittedAt)
            .ToListAsync(ct));
        AddAll(await db.SpeakingExamSessions.AsNoTracking()
            .Where(e => e.UserId == userId && e.CompletedAt != null)
            .Select(e => e.CompletedAt)
            .ToListAsync(ct));
        AddAll(await db.MockAttempts.AsNoTracking()
            .Where(m => m.UserId == userId && m.SubmittedAt != null)
            .Select(m => m.SubmittedAt)
            .ToListAsync(ct));
        AddAll(await db.Attempts.AsNoTracking()
            .Where(a => a.UserId == userId && a.SubmittedAt != null)
            .Select(a => a.SubmittedAt)
            .ToListAsync(ct));

        var now = clock.GetUtcNow();
        var today = LocalDay(now, zone);
        var days = new SortedSet<DateOnly>();
        foreach (var at in instants)
        {
            days.Add(LocalDay(at, zone));
        }

        // The Reading pathway's own day rows (its 8-question day and every streak-freeze day) are already local dates.
        foreach (var day in await db.StreakRecords.AsNoTracking()
                     .Where(r => r.UserId == userId && r.HasActivity)
                     .Select(r => r.Date)
                     .ToListAsync(ct))
        {
            days.Add(day);
        }

        // A clock-skewed or future-dated row never counts as study that has not happened yet.
        days.RemoveWhere(day => day > today);
        return (days, today);
    }

    // Always the Gregorian ISO date, whatever culture the server runs under.
    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DateOnly LocalDay(DateTimeOffset instant, TimeZoneInfo zone)
        => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);

    private static DailyLearningStreak Build(SortedSet<DateOnly> days, DateOnly today, TimeZoneInfo zone, int freezes)
    {
        var longest = 0;
        var run = 0;
        DateOnly? previous = null;
        foreach (var day in days)
        {
            run = previous is { } p && day.DayNumber - p.DayNumber == 1 ? run + 1 : 1;
            longest = Math.Max(longest, run);
            previous = day;
        }

        // Today still open: the streak is alive through yesterday and only ends if today also passes without study.
        var activeToday = days.Contains(today);
        var anchor = activeToday ? today : today.AddDays(-1);
        var current = 0;
        for (var day = anchor; days.Contains(day); day = day.AddDays(-1))
        {
            current++;
        }

        var week = Enumerable.Range(0, 7)
            .Select(offset => today.AddDays(offset - 6))
            .Select(day => new StreakDay(Iso(day), days.Contains(day)))
            .ToList();

        return new DailyLearningStreak(
            current,
            Math.Max(longest, current),
            activeToday,
            days.Count > 0 ? Iso(days.Max) : null,
            Iso(today),
            zone.Id,
            freezes,
            week);
    }
}

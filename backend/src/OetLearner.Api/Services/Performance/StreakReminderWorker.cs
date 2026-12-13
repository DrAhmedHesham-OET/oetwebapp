using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Performance;

/// <summary>
/// Sends <see cref="NotificationEventKey.LearnerStreakReminder"/> once per local day to a learner whose Daily Learning Streak
/// is running but who has not studied yet today, at the admin-set local hour. The streak comes ONLY from
/// <see cref="ILearnerStreakService"/>; this worker keeps no count of its own. Dedupe is the notification bucket
/// ("streak-yyyyMMdd"), so a restart or a second process never sends it twice. Quiet hours, the learner's own Motivation
/// preference and the channel switches are applied by <see cref="NotificationService"/>.
/// </summary>
public sealed class StreakReminderWorker(
    IServiceScopeFactory scopeFactory,
    TimeProvider clock,
    ILogger<StreakReminderWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(Random.Shared.Next(20, 90)), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (Tunables.StreakReminderEnabled.Value)
                {
                    var sent = await RunOnceAsync(stoppingToken);
                    if (sent > 0) logger.LogInformation("StreakReminderWorker sent {Count} streak reminders.", sent);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "StreakReminderWorker tick failed."); }

            try { await Task.Delay(Interval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var streaks = scope.ServiceProvider.GetRequiredService<ILearnerStreakService>();
        var notifications = scope.ServiceProvider.GetRequiredService<NotificationService>();
        var nowUtc = clock.GetUtcNow();
        var reminderHour = Tunables.StreakReminderLocalHour.Value;
        var minStreak = Tunables.StreakReminderMinStreak.Value;
        var activeSince = nowUtc.AddDays(-Tunables.StreakReminderActiveWithinDays.Value);

        var candidates = await db.Users
            .AsNoTracking()
            .Where(u => u.Role == ApplicationUserRoles.Learner && u.AccountStatus == "active" && u.LastActiveAt >= activeSince)
            .OrderByDescending(u => u.LastActiveAt)
            .Take(Tunables.StreakReminderMaxPerTick.Value)
            .Select(u => new { u.Id, u.Timezone })
            .ToListAsync(ct);

        // Only learners whose local clock is in the reminder hour right now; the streak read is the expensive part.
        var due = candidates.Where(c => LocalHour(nowUtc, c.Timezone) == reminderHour).Select(c => c.Id).ToList();
        if (due.Count == 0) return 0;

        // Study nudges are suppressed while a candidate's subscriptions are frozen (owner handover 2 Nov 2026).
        var frozen = await AccountFreezePauser.ActiveFreezeUserIdsAsync(db, due, ct);

        var sent = 0;
        foreach (var userId in due)
        {
            if (frozen.Contains(userId)) continue;
            try
            {
                var streak = await streaks.GetAsync(userId, clientTimeZone: null, ct);
                if (streak.ActiveToday || streak.Current < minStreak) continue;

                var days = streak.Current.ToString(System.Globalization.CultureInfo.InvariantCulture);
                await notifications.CreateForLearnerAsync(
                    NotificationEventKey.LearnerStreakReminder,
                    userId,
                    "streak",
                    userId,
                    $"streak-{streak.Today.Replace("-", string.Empty)}",
                    new Dictionary<string, object?>
                    {
                        ["title"] = Tunables.StreakReminderTitle.Value.Replace("{streak}", days),
                        ["message"] = Tunables.StreakReminderMessage.Value.Replace("{streak}", days),
                    },
                    ct);
                sent++;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                // One learner's failure (or a dedupe collision) never stops the rest.
                logger.LogDebug(ex, "Streak reminder skipped for one learner.");
            }
        }

        return sent;
    }

    private static int LocalHour(DateTimeOffset utc, string? timezoneId)
    {
        try { return TimeZoneInfo.ConvertTime(utc, TimeZoneInfo.FindSystemTimeZoneById(string.IsNullOrWhiteSpace(timezoneId) ? "UTC" : timezoneId)).Hour; }
        catch { return utc.Hour; }
    }
}

using System.Security.Claims;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Performance;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// What the desktop app may show as native notifications (owner plan 14 Dec 2026). Read-only: it reuses the in-app
/// notification feed, the learner's own push switch and quiet hours, and the ONE Daily Learning Streak. Nothing is stored;
/// the app remembers what it already showed.
/// </summary>
public static class DesktopNudgeEndpoints
{
    public static IEndpointRouteBuilder MapDesktopNudgeEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/me/desktop/nudges", async (
            HttpContext http,
            NotificationService notifications,
            ILearnerStreakService streaks,
            TimeProvider clock,
            CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var pollMinutes = Tunables.DesktopNudgePollMinutes.Value;
            if (!Tunables.DesktopNudgesEnabled.Value)
            {
                return Results.Ok(new { enabled = false, pollMinutes });
            }

            var accountId = http.User.FindFirstValue(AuthTokenService.AuthAccountIdClaimType);
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            var role = http.User.FindFirstValue(ClaimTypes.Role) ?? "learner";
            if (string.IsNullOrWhiteSpace(accountId) || string.IsNullOrWhiteSpace(userId))
            {
                return Results.Unauthorized();
            }

            var prefs = await notifications.GetPreferencesAsync(accountId, role, ct);
            var now = clock.GetUtcNow();
            var quiet = prefs.QuietHoursEnabled && NotificationScheduling.IsWithinQuietHours(
                now,
                prefs.Timezone,
                NotificationScheduling.ParseLocalTimeToMinutes(prefs.QuietHoursStartLocalTime),
                NotificationScheduling.ParseLocalTimeToMinutes(prefs.QuietHoursEndLocalTime));
            if (!prefs.GlobalPushEnabled || quiet)
            {
                return Results.Ok(new { enabled = false, pollMinutes, reason = prefs.GlobalPushEnabled ? "quiet_hours" : "opted_out" });
            }

            var feed = await notifications.GetFeedAsync(accountId, new NotificationFeedQuery(1, 5, UnreadOnly: true), ct);
            var unread = feed.Items.Select(i => new { i.Id, i.Title, i.Body, i.ActionUrl, i.CreatedAt });

            object? streakReminder = null;
            var streak = await streaks.GetAsync(userId, null, ct);
            if (streak.Current > 0 && !streak.ActiveToday && LocalHour(now, streak.TimeZone) >= Tunables.DesktopStreakReminderHour.Value)
            {
                var days = streak.Current.ToString(System.Globalization.CultureInfo.InvariantCulture);
                streakReminder = new
                {
                    key = $"streak:{streak.Today}",
                    title = Tunables.DesktopStreakReminderTitle.Value.Replace("{days}", days),
                    body = Tunables.DesktopStreakReminderBody.Value.Replace("{days}", days),
                    actionUrl = "/dashboard",
                };
            }

            return Results.Ok(new { enabled = true, pollMinutes, unreadCount = feed.UnreadCount, unread, streakReminder });
        })
        .RequireAuthorization("LearnerOnly")
        .RequireRateLimiting("PerUser");

        return app;
    }

    private static int LocalHour(DateTimeOffset utc, string timeZone)
    {
        try
        {
            return TimeZoneInfo.ConvertTime(utc, TimeZoneInfo.FindSystemTimeZoneById(timeZone)).Hour;
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return utc.Hour;
        }
    }
}

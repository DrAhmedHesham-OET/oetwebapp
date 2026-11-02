using System.Globalization;

namespace OetLearner.Api.Services.Billing;

/// <summary>
/// Europe/London wall-clock helpers for admin-facing schedule text (owner handover 2 Nov 2026, Part C). Every stored instant stays UTC;
/// this only turns an instant into the UK date and time an admin typed (with the right GMT or BST) and back. Modelled on
/// <see cref="OetLearner.Api.Services.AiReporting.CairoTime"/>.
/// </summary>
public static class LondonTime
{
    public const string Name = "Europe/London";

    public static readonly TimeZoneInfo Zone = Resolve();

    private static TimeZoneInfo Resolve()
    {
        foreach (var id in new[] { "Europe/London", "GMT Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (Exception) { /* try the next id */ }
        }

        return TimeZoneInfo.Utc;
    }

    /// <summary>The London wall-clock date and time of an instant.</summary>
    public static DateTime ToLondon(DateTimeOffset instant)
        => TimeZoneInfo.ConvertTimeFromUtc(instant.UtcDateTime, Zone);

    /// <summary><c>GMT</c> or <c>BST</c> at that instant (<c>UTC</c> only if the host cannot load the London zone).</summary>
    public static string Abbreviation(DateTimeOffset instant)
    {
        if (!Zone.SupportsDaylightSavingTime) return "UTC";
        // Decided from the instant itself, so the repeated hour when clocks go back is labelled correctly (BST first, then GMT).
        return Zone.IsDaylightSavingTime(instant) ? "BST" : "GMT";
    }

    /// <summary>For example <c>27 Nov 2026 00:00 GMT</c>.</summary>
    public static string Format(DateTimeOffset instant)
        => $"{ToLondon(instant).ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture)} {Abbreviation(instant)}";

    /// <summary>As <see cref="Format(DateTimeOffset)"/>, or a dash when there is no instant.</summary>
    public static string Format(DateTimeOffset? instant)
        => instant is { } value ? Format(value) : "-";

    /// <summary>The UTC instant of a London wall-clock time, or null when that time does not exist (the hour skipped when clocks go forward).</summary>
    public static DateTimeOffset? WallTimeUtc(DateOnly day, int hour, int minute)
    {
        var local = new DateTime(day.Year, day.Month, day.Day, hour, minute, 0, DateTimeKind.Unspecified);
        if (Zone.IsInvalidTime(local)) return null;
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, Zone), TimeSpan.Zero);
    }

    /// <summary>The UTC instants bounding one London calendar day: [start, end).</summary>
    public static (DateTimeOffset StartUtc, DateTimeOffset EndUtc) DayBoundsUtc(DateOnly day)
    {
        static DateTimeOffset ToUtc(DateOnly d) => new(
            TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(d.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified), Zone),
            TimeSpan.Zero);
        return (ToUtc(day), ToUtc(day.AddDays(1)));
    }
}

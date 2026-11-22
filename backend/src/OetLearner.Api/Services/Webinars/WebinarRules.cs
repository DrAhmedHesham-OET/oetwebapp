using System.Globalization;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Webinars;

/// <summary>Pure rules of the webinar module: phases, registration state, times and time-zone labels, validation helpers.</summary>
public static partial class WebinarRules
{
    /// <summary>
    /// Registration source of a guest who joined through the public join link (no form). Such a row exists only so Zoom
    /// attendance can be matched; it never gets an email and does not use a website seat.
    /// </summary>
    public const string PublicJoinSource = "public_join";

    public static class Phases
    {
        public const string Draft = "draft";
        public const string Upcoming = "upcoming";
        public const string Live = "live";
        public const string Completed = "completed";
        public const string Cancelled = "cancelled";
        public const string Archived = "archived";
    }

    /// <summary>What the public form/CTA shows.</summary>
    public static class RegistrationStates
    {
        public const string Open = "open";
        public const string NotOpenYet = "not_open_yet";
        public const string Closed = "closed";
        public const string SoldOut = "sold_out";
        public const string Live = "live";
        public const string Completed = "completed";
        public const string Cancelled = "cancelled";
        public const string Unavailable = "unavailable";
    }

    public static DateTimeOffset EndsAt(Webinar w) => w.StartsAt.AddMinutes(w.DurationMinutes);

    public static string Phase(Webinar w, DateTimeOffset now)
    {
        if (w.Status == WebinarStatuses.Draft) return Phases.Draft;
        if (w.Status == WebinarStatuses.Cancelled) return Phases.Cancelled;
        if (w.Status == WebinarStatuses.Archived) return Phases.Archived;
        if (now < w.StartsAt) return Phases.Upcoming;
        return now < EndsAt(w) ? Phases.Live : Phases.Completed;
    }

    /// <summary>When registration closes when the admin set no closing time: the scheduled end (late joiners can still register).</summary>
    public static DateTimeOffset EffectiveClose(Webinar w) => w.RegistrationClosesAt ?? EndsAt(w);

    public static string RegistrationState(Webinar w, int activeRegistrations, DateTimeOffset now)
    {
        if (w.Status == WebinarStatuses.Cancelled) return RegistrationStates.Cancelled;
        if (w.Status != WebinarStatuses.Published) return RegistrationStates.Unavailable;
        if (now >= EndsAt(w)) return RegistrationStates.Completed;
        if (w.RegistrationDisabled || w.ZoomMode == WebinarZoomModes.None) return now >= w.StartsAt ? RegistrationStates.Live : RegistrationStates.Closed;
        if (w.RegistrationOpensAt is { } opens && now < opens) return RegistrationStates.NotOpenYet;
        if (now >= EffectiveClose(w)) return now >= w.StartsAt ? RegistrationStates.Live : RegistrationStates.Closed;
        if (w.Capacity is { } capacity && activeRegistrations >= capacity) return RegistrationStates.SoldOut;
        return RegistrationStates.Open;
    }

    // ── Time zones ──────────────────────────────────────────────────────────

    private static readonly Dictionary<string, string> FriendlyZoneNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Europe/London"] = "UK time",
        ["Africa/Cairo"] = "Egypt time",
        ["Asia/Riyadh"] = "Saudi time",
        ["Asia/Dubai"] = "UAE time",
        ["Asia/Kuwait"] = "Kuwait time",
        ["Asia/Qatar"] = "Qatar time",
        ["Asia/Bahrain"] = "Bahrain time",
        ["Asia/Muscat"] = "Oman time",
        ["Asia/Amman"] = "Jordan time",
        ["Asia/Karachi"] = "Pakistan time",
        ["Asia/Kolkata"] = "India time",
        ["Asia/Manila"] = "Philippines time",
        ["Africa/Lagos"] = "Nigeria time",
        ["Africa/Khartoum"] = "Sudan time",
        ["Europe/Dublin"] = "Ireland time",
        ["Australia/Sydney"] = "Sydney time",
        ["America/New_York"] = "US Eastern time",
        ["America/Chicago"] = "US Central time",
        ["Etc/UTC"] = "UTC",
        ["UTC"] = "UTC",
    };

    public static bool TryZone(string? id, out TimeZoneInfo zone)
    {
        zone = TimeZoneInfo.Utc;
        if (string.IsNullOrWhiteSpace(id)) return false;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(id.Trim());
            return true;
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return false;
        }
    }

    public static TimeZoneInfo Zone(string? id) => TryZone(id, out var zone) ? zone : TimeZoneInfo.Utc;

    private static string Offset(TimeSpan offset)
        => offset == TimeSpan.Zero ? "UTC" : $"UTC{(offset < TimeSpan.Zero ? "-" : "+")}{offset.Duration():hh\\:mm}";

    /// <summary>"UK time (GMT)", "UK time (BST)", "Egypt time (EET)", "Saudi time (UTC+03:00)": never a bare "6 PM".</summary>
    public static string ZoneLabel(string zoneId, DateTimeOffset instant)
    {
        var zone = Zone(zoneId);
        var offset = zone.GetUtcOffset(instant);
        var dst = zone.IsDaylightSavingTime(instant);
        var friendly = FriendlyZoneNames.TryGetValue(zoneId, out var name)
            ? name
            : zoneId.Contains('/') ? zoneId[(zoneId.LastIndexOf('/') + 1)..].Replace('_', ' ') + " time" : zoneId;
        var abbreviation = zoneId switch
        {
            "Europe/London" => dst ? "BST" : "GMT",
            "Europe/Dublin" => dst ? "IST" : "GMT",
            "Africa/Cairo" => dst ? "EEST" : "EET",
            "America/Chicago" => dst ? "CDT" : "CST",
            _ => Offset(offset),
        };
        return friendly == "UTC" ? "UTC" : $"{friendly} ({abbreviation})";
    }

    public static DateTimeOffset ToZone(DateTimeOffset instant, string zoneId) => TimeZoneInfo.ConvertTime(instant, Zone(zoneId));

    /// <summary>"Saturday 6 December 2026".</summary>
    public static string FormatDate(DateTimeOffset instant, string zoneId)
        => ToZone(instant, zoneId).ToString("dddd d MMMM yyyy", CultureInfo.GetCultureInfo("en-GB"));

    /// <summary>"18:00".</summary>
    public static string FormatTime(DateTimeOffset instant, string zoneId)
        => ToZone(instant, zoneId).ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>"Saturday 6 December 2026, 18:00 UK time (GMT)".</summary>
    public static string FormatFull(DateTimeOffset instant, string zoneId)
        => $"{FormatDate(instant, zoneId)}, {FormatTime(instant, zoneId)} {ZoneLabel(zoneId, instant)}";

    public static string FormatDuration(int minutes)
    {
        if (minutes < 60) return $"{minutes} minutes";
        var hours = minutes / 60;
        var rest = minutes % 60;
        var hourText = hours == 1 ? "1 hour" : $"{hours} hours";
        return rest == 0 ? hourText : $"{hourText} {rest} minutes";
    }

    public static string FormatLead(TimeSpan lead)
    {
        if (lead.TotalMinutes < 90) return $"{Math.Max(1, (int)Math.Round(lead.TotalMinutes))} minutes";
        var hours = (int)Math.Round(lead.TotalHours);
        return hours == 1 ? "1 hour" : hours % 24 == 0 && hours >= 48 ? $"{hours / 24} days" : $"{hours} hours";
    }

    /// <summary>Converts the start to each configured extra zone (other than the event's own).</summary>
    public static IReadOnlyList<string> Conversions(DateTimeOffset instant, string eventZoneId, IEnumerable<string> extraZones)
    {
        var list = new List<string>();
        var eventLocal = FormatFull(instant, eventZoneId);
        foreach (var zone in extraZones)
        {
            if (string.Equals(zone, eventZoneId, StringComparison.OrdinalIgnoreCase) || !TryZone(zone, out _)) continue;
            var text = FormatFull(instant, zone);
            if (!list.Contains(text) && text != eventLocal) list.Add(text);
        }

        return list;
    }

    // ── Validation helpers ─────────────────────────────────────────────────

    [GeneratedRegex("^[a-z0-9]+(?:-[a-z0-9]+)*\\z", RegexOptions.CultureInvariant)]
    private static partial Regex SlugPattern();

    [GeneratedRegex("[^a-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex NonSlugChars();

    [GeneratedRegex("^\\+?[0-9][0-9 ()\\-]{5,23}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex PhonePattern();

    public static bool IsSlug(string? value) => value is { Length: >= 3 and <= 120 } && SlugPattern().IsMatch(value);

    public static string Slugify(string title)
    {
        var slug = NonSlugChars().Replace(title.Trim().ToLowerInvariant(), "-").Trim('-');
        if (slug.Length > 100) slug = slug[..100].Trim('-');
        return slug.Length >= 3 ? slug : $"webinar-{slug}".Trim('-');
    }

    public static bool IsPhone(string value) => PhonePattern().IsMatch(value);

    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    public static bool IsEmail(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 256) return false;
        var trimmed = value.Trim();
        if (trimmed.Contains(' ') || !trimmed.Contains('@')) return false;
        try
        {
            var address = new MailAddress(trimmed);
            var at = address.Address.LastIndexOf('@');
            return address.Address == trimmed && at > 0 && address.Address.IndexOf('.', at) > at + 1 && !address.Address.EndsWith('.');
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>
    /// A participant join link: https on a Zoom host, a /j/ (meeting) or /w/ (webinar) path. A host start link (/s/) is refused:
    /// it would hand registrants the host's controls.
    /// </summary>
    public static string? ZoomJoinUrlProblem(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "Enter the Zoom joining link.";
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return "The Zoom link must be a full https:// address.";
        var host = uri.Host.ToLowerInvariant();
        if (!(host == "zoom.us" || host.EndsWith(".zoom.us", StringComparison.Ordinal) || host == "zoom.com" || host.EndsWith(".zoom.com", StringComparison.Ordinal)
              || host == "zoomgov.com" || host.EndsWith(".zoomgov.com", StringComparison.Ordinal)))
        {
            return "The link must be a Zoom address (zoom.us).";
        }

        var path = uri.AbsolutePath.ToLowerInvariant();
        if (path.StartsWith("/s/", StringComparison.Ordinal)) return "That is the HOST start link. Use the participant joining link (it contains /j/ or /w/).";
        if (!(path.StartsWith("/j/", StringComparison.Ordinal) || path.StartsWith("/w/", StringComparison.Ordinal) || path.StartsWith("/meeting/register/", StringComparison.Ordinal)
              || path.StartsWith("/webinar/register/", StringComparison.Ordinal)))
        {
            return "The Zoom link must be a joining link (it contains /j/ or /w/).";
        }

        return null;
    }

    public static IReadOnlyList<int> ParseReminderHours(string? csv)
    {
        var list = new List<int>();
        foreach (var part in (csv ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours) && hours is >= 1 and <= 336 && !list.Contains(hours))
            {
                list.Add(hours);
            }
        }

        list.Sort((a, b) => b.CompareTo(a));
        return list;
    }

    public static string NewId(string prefix) => $"{prefix}_{Guid.NewGuid():N}";

    public static string NewToken() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(24));

    public static string HashIp(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip)) return string.Empty;
        // Salted with the day so the hash cannot be joined across days or reversed by a lookup table.
        var material = $"webinar-ip:{DateTime.UtcNow:yyyyMMdd}:{ip}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material)))[..32].ToLowerInvariant();
    }

    /// <summary>Removes characters that the email markup would read as formatting from a value a registrant typed.</summary>
    public static string PlainValue(string? value)
    {
        var text = (value ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ');
        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (ch is '*' or '[' or ']' or '(' or ')' or '<' or '>' or '#' || char.IsControl(ch)) continue;
            builder.Append(ch);
        }

        return builder.ToString().Trim();
    }

    /// <summary>Plain-text summary of owner markup for cards (no formatting characters).</summary>
    public static string Summary(string? markup, int max)
    {
        var text = Regex.Replace(markup ?? string.Empty, @"\[([^\]]*)\]\([^)]*\)", "$1");
        text = text.Replace("**", string.Empty).Replace("## ", string.Empty).Replace("\r", " ").Replace("\n", " ").Replace("- ", " ");
        text = Regex.Replace(text, @"\s+", " ").Trim();
        return text.Length <= max ? text : text[..max].TrimEnd() + "…";
    }

    public static string CsvText(string? value)
    {
        var raw = value ?? string.Empty;
        var text = raw.Length > 0 && "=+-@\t\r".Contains(raw[0]) ? "'" + raw : raw;
        return text.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
    }
}

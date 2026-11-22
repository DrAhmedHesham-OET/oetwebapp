using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Webinars;

/// <summary>The one-click link a visitor gets: where to go, and the guest key the browser keeps so a refresh reuses the same Zoom link.</summary>
public sealed record WebinarPublicJoinResult(string Url, string GuestKey);

public sealed record WebinarPublicJoinRequest(string? GuestKey);

/// <summary>
/// The public join link (owner brief 22 Nov 2026). Zoom cannot give one meeting both a plain link that admits strangers and per-person
/// registration links: with registration on, every stranger is sent to Zoom's registration form. So the website registers each person
/// who clicks the public link in Zoom behind the scenes (no form, no passcode, no waiting room) and sends them straight to their own
/// link. Website registrants' personal links and their attendance matching are not touched. A guest row exists only so Zoom attendance
/// can be matched: it never gets an email and does not use a website seat.
/// </summary>
public sealed partial class WebinarService
{
    private static readonly Regex GuestKeyPattern = new("^[a-f0-9]{16,32}$", RegexOptions.Compiled);

    public async Task<WebinarPublicJoinResult> PublicJoinAsync(string slug, string? guestKey, string? ip, CancellationToken ct)
    {
        if (!Tunables.WebinarPublicJoinEnabled.Value)
        {
            throw ApiException.Conflict("public_join_off", "The public join link is switched off. Please use the personal link from your registration email, or register on the webinar page.");
        }

        var webinar = await db.Webinars.AsNoTracking().FirstOrDefaultAsync(w => w.Slug == slug && w.Status == WebinarStatuses.Published, ct)
                      ?? throw NotFound();
        var now = clock.GetUtcNow();
        var hours = Tunables.WebinarPublicJoinHoursBefore.Value;
        if (now < webinar.StartsAt.AddHours(-hours))
        {
            throw ApiException.Conflict("public_join_too_early",
                $"This link opens {hours} hours before the webinar starts. The webinar is on {WebinarRules.FormatFull(webinar.StartsAt, webinar.TimeZoneId)}. Please come back then.");
        }

        if (now > WebinarRules.EndsAt(webinar).AddMinutes(Tunables.WebinarJoinMinutesAfterEnd.Value))
        {
            throw ApiException.Conflict("public_join_ended", "This webinar has finished.");
        }

        // Manual-link webinars already have one shared link for everybody.
        if (webinar.ZoomMode == WebinarZoomModes.Manual && !string.IsNullOrWhiteSpace(webinar.ZoomJoinUrl))
        {
            return new WebinarPublicJoinResult(webinar.ZoomJoinUrl!, guestKey ?? string.Empty);
        }

        if (webinar.ZoomMode != WebinarZoomModes.Api || string.IsNullOrWhiteSpace(webinar.ZoomEventId))
        {
            throw ApiException.ServiceUnavailable("public_join_unavailable", "The Zoom meeting for this webinar is not ready yet. Please try again shortly.");
        }

        var key = !string.IsNullOrWhiteSpace(guestKey) && GuestKeyPattern.IsMatch(guestKey) ? guestKey : Guid.NewGuid().ToString("N");
        var domain = Tunables.WebinarPublicJoinEmailDomain.Value.Trim().TrimStart('@').ToLowerInvariant();
        var email = $"{key[..12]}@{domain}";
        if (!WebinarRules.IsEmail(email)) email = $"{key[..12]}@public-join.oetwithdrhesham.co.uk";
        var normalized = WebinarRules.NormalizeEmail(email);

        var registration = await db.WebinarRegistrations.FirstOrDefaultAsync(r => r.WebinarId == webinar.Id && r.EmailNormalized == normalized, ct);
        if (registration is null)
        {
            var ipHash = WebinarRules.HashIp(ip);
            if (ipHash.Length > 0)
            {
                var since = now.AddHours(-1);
                var recent = await db.WebinarRegistrations.CountAsync(r => r.IpHash == ipHash && r.Source == WebinarRules.PublicJoinSource && r.CreatedAt >= since, ct);
                if (recent >= Tunables.WebinarPublicJoinPerIpPerHour.Value)
                {
                    throw ApiException.TooManyRequests("public_join_rate_limited", "Too many people joined from this network in the last hour. Please try again in a few minutes.");
                }
            }

            registration = new WebinarRegistration
            {
                Id = WebinarRules.NewId("wbr"),
                WebinarId = webinar.Id,
                FirstName = "Guest",
                LastName = key[..6].ToUpperInvariant(),
                Email = email,
                EmailNormalized = normalized,
                PrivacyPolicyVersion = Truncate(Tunables.WebinarPrivacyPolicyVersion.Value, 32),
                Source = WebinarRules.PublicJoinSource,
                IpHash = ipHash.Length > 0 ? ipHash : null,
                JoinToken = WebinarRules.NewToken(),
                Status = WebinarRegistrationStatuses.Provisioning,
                EmailStatus = "not_applicable",
                AttendanceStatus = WebinarAttendanceStatuses.Registered,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.WebinarRegistrations.Add(registration);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex)
            {
                // The same browser double-clicked: the other request created the row first.
                db.Entry(registration).State = EntityState.Detached;
                registration = await db.WebinarRegistrations.FirstOrDefaultAsync(r => r.WebinarId == webinar.Id && r.EmailNormalized == normalized, ct)
                               ?? throw new InvalidOperationException("The public join registration could not be saved.", ex);
            }
        }
        else if (registration.Status is WebinarRegistrationStatuses.Failed or WebinarRegistrationStatuses.Cancelled
                 || (registration.ZoomEventIdProvisioned is not null && registration.ZoomEventIdProvisioned != webinar.ZoomEventId))
        {
            registration.Status = WebinarRegistrationStatuses.Provisioning;
            registration.ZoomAttempts = 0;
            registration.ZoomError = null;
            registration.ZoomNextAttemptAt = null;
            registration.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
        }

        if (registration.Status == WebinarRegistrationStatuses.Provisioning)
        {
            await ProvisionRegistrationAsync(registration.Id, ct);
            registration = await db.WebinarRegistrations.AsNoTracking().FirstAsync(r => r.Id == registration.Id, ct);
        }

        if (registration.Status == WebinarRegistrationStatuses.Confirmed && !string.IsNullOrWhiteSpace(registration.ZoomJoinUrl))
        {
            return new WebinarPublicJoinResult(registration.ZoomJoinUrl!, key);
        }

        throw ApiException.ServiceUnavailable("public_join_unavailable", "Zoom did not answer just now. Please press the link again in a minute.");
    }
}

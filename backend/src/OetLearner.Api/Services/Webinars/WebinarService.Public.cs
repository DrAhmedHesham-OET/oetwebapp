using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Webinars;

/// <summary>The signed-in visitor, as far as webinars care: only a VERIFIED email links a registration to an account.</summary>
public sealed record WebinarViewer(string? UserId, string? Email, bool EmailVerified)
{
    public static WebinarViewer From(ClaimsPrincipal user)
    {
        if (user.Identity?.IsAuthenticated != true) return new WebinarViewer(null, null, false);
        var id = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub");
        var email = user.FindFirstValue(ClaimTypes.Email) ?? user.FindFirstValue("email");
        var verified = string.Equals(user.FindFirstValue(AuthTokenService.IsEmailVerifiedClaimType), "true", StringComparison.OrdinalIgnoreCase);
        return new WebinarViewer(id, email, verified);
    }

    public string? VerifiedEmailNormalized => EmailVerified && !string.IsNullOrWhiteSpace(Email) ? WebinarRules.NormalizeEmail(Email) : null;
}

/// <summary>Public directory, registration, resend, the personal join address, and the candidate's own webinars.</summary>
public sealed partial class WebinarService
{
    private ITimeLimitedDataProtector FormProtector => dataProtection.CreateProtector("webinars.registration-form.v1").ToTimeLimitedDataProtector();

    private string NewFormToken() => FormProtector.Protect(clock.GetUtcNow().UtcTicks.ToString(CultureInfo.InvariantCulture), TimeSpan.FromDays(2));

    /// <summary>Bot protection without a third-party widget: a hidden field people never fill, and a signed page-load time.</summary>
    private void CheckHuman(string? formToken, string? honeypot)
    {
        var refusal = ApiException.Validation("form_rejected", "We could not accept this form. Please reload the page and try again.");
        if (!string.IsNullOrEmpty(honeypot)) throw refusal;
        if (string.IsNullOrWhiteSpace(formToken)) throw refusal;
        try
        {
            var issued = long.Parse(FormProtector.Unprotect(formToken, out _), NumberStyles.Integer, CultureInfo.InvariantCulture);
            var elapsed = clock.GetUtcNow() - new DateTimeOffset(issued, TimeSpan.Zero);
            if (elapsed < TimeSpan.FromSeconds(Tunables.WebinarMinFormSeconds.Value))
            {
                throw ApiException.Validation("form_too_fast", "That was very quick. Please check your details and submit again.");
            }
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or OverflowException)
        {
            throw ApiException.Validation("form_expired", "This page has been open too long. Please reload it and submit again.");
        }
    }

    // ── Directory ────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<WebinarPublicCard>> PublicListAsync(string? view, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var past = string.Equals(view, "past", StringComparison.OrdinalIgnoreCase);
        var query = db.Webinars.AsNoTracking()
            .Where(w => w.Visibility == WebinarVisibilities.Public && (w.Status == WebinarStatuses.Published || w.Status == WebinarStatuses.Cancelled));
        var webinars = await query.ToListAsync(ct);
        var selected = webinars
            .Where(w => past ? WebinarRules.EndsAt(w) <= now : WebinarRules.EndsAt(w) > now)
            // A cancelled event stays visible (with its state) until its date passes, then it leaves the directory.
            .Where(w => !past || w.Status == WebinarStatuses.Published)
            .ToList();
        var active = await ActiveCountsAsync(selected.Select(w => w.Id).ToList(), ct);
        var cards = selected.Select(w => ToCard(w, active.GetValueOrDefault(w.Id), now));
        return past
            ? cards.OrderByDescending(c => c.StartsAt).Take(60).ToList()
            : cards.OrderByDescending(c => c.IsFeatured).ThenBy(c => c.StartsAt).ToList();
    }

    public async Task<WebinarPublicDetail> PublicDetailAsync(string slug, CancellationToken ct)
    {
        var webinar = await db.Webinars.AsNoTracking()
            .FirstOrDefaultAsync(w => w.Slug == slug && (w.Status == WebinarStatuses.Published || w.Status == WebinarStatuses.Cancelled), ct)
            ?? throw NotFound();
        return await ToDetailAsync(webinar, preview: false, ct);
    }

    /// <summary>Admin preview of the public page, whatever the state (drafts included). No working form.</summary>
    public async Task<WebinarPublicDetail> PreviewPublicAsync(string id, CancellationToken ct)
    {
        var webinar = await db.Webinars.AsNoTracking().FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw NotFound();
        return await ToDetailAsync(webinar, preview: true, ct);
    }

    public async Task<(byte[] Content, string FileName)> CalendarAsync(string slug, CancellationToken ct)
    {
        var webinar = await db.Webinars.AsNoTracking()
            .FirstOrDefaultAsync(w => w.Slug == slug && (w.Status == WebinarStatuses.Published || w.Status == WebinarStatuses.Cancelled), ct)
            ?? throw NotFound();
        return (WebinarEmail.BuildIcs(webinar, null, links.BuildWebUrl($"/webinars/{webinar.Slug}"), clock.GetUtcNow(), webinar.Status == WebinarStatuses.Cancelled),
            $"{webinar.Slug}.ics");
    }

    private async Task<WebinarPublicDetail> ToDetailAsync(Webinar w, bool preview, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var active = (await ActiveCountsAsync([w.Id], ct)).GetValueOrDefault(w.Id);
        var card = ToCard(w, active, now);
        var showReplay = w.ReplayPublished && card.Phase == WebinarRules.Phases.Completed;
        var form = !preview && card.RegistrationState == WebinarRules.RegistrationStates.Open
            ? new WebinarFormConfig(w.PhoneField, w.ProfessionField, w.CountryField, Tunables.WebinarProfessions.Value, Tunables.WebinarPrivacyNotice.Value,
                Tunables.WebinarPrivacyPolicyUrl.Value, Tunables.WebinarMarketingConsentLabel.Value, NewFormToken())
            : preview
                ? new WebinarFormConfig(w.PhoneField, w.ProfessionField, w.CountryField, Tunables.WebinarProfessions.Value, Tunables.WebinarPrivacyNotice.Value,
                    Tunables.WebinarPrivacyPolicyUrl.Value, Tunables.WebinarMarketingConsentLabel.Value, string.Empty)
                : null;
        return new WebinarPublicDetail(
            card, w.DescriptionMarkup, w.AgendaMarkup, w.Audience, SplitCsv(w.ProfessionsCsv), w.Language, w.PresenterBio, ImagePath(w.SpeakerPhotoKey),
            WebinarRules.Conversions(w.StartsAt, w.TimeZoneId, Tunables.WebinarEmailExtraTimeZones.Value),
            showReplay ? w.RecordingUrl : null, showReplay && !string.IsNullOrWhiteSpace(w.ResourcesMarkup) ? w.ResourcesMarkup : null,
            Tunables.WebinarSupportEmail.Value, CalendarUrl(w), form, preview);
    }

    private WebinarPublicCard ToCard(Webinar w, int activeRegistrations, DateTimeOffset now)
    {
        var phase = WebinarRules.Phase(w, now);
        return new WebinarPublicCard(
            w.Slug, w.Title, w.Subtitle, w.PresenterName, w.PresenterTitle, w.StartsAt, WebinarRules.EndsAt(w), w.DurationMinutes, w.TimeZoneId,
            WebinarRules.ZoneLabel(w.TimeZoneId, w.StartsAt), WebinarRules.FormatFull(w.StartsAt, w.TimeZoneId), WebinarRules.Summary(w.DescriptionMarkup, 220),
            ImagePath(w.PosterKey), w.PosterAltText, w.IsFeatured, phase, WebinarRules.RegistrationState(w, activeRegistrations, now), w.RegistrationOpensAt,
            w.ReplayPublished && phase == WebinarRules.Phases.Completed && (!string.IsNullOrWhiteSpace(w.RecordingUrl) || !string.IsNullOrWhiteSpace(w.ResourcesMarkup)));
    }

    private async Task<Dictionary<string, int>> ActiveCountsAsync(IReadOnlyCollection<string> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return new Dictionary<string, int>();
        var idList = ids.ToList();
        return await db.WebinarRegistrations.AsNoTracking()
            .Where(r => idList.Contains(r.WebinarId) && r.Status != WebinarRegistrationStatuses.Cancelled
                        && (r.Source == null || r.Source != WebinarRules.PublicJoinSource))
            .GroupBy(r => r.WebinarId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
    }

    // ── Registration ─────────────────────────────────────────────────────

    public async Task<WebinarRegisterResult> RegisterAsync(string slug, WebinarRegisterRequest request, WebinarViewer viewer, string? ip, CancellationToken ct)
    {
        CheckHuman(request.FormToken, request.Website);
        var webinar = await db.Webinars.AsNoTracking().FirstOrDefaultAsync(w => w.Slug == slug && w.Status == WebinarStatuses.Published, ct)
                      ?? throw ApiException.NotFound("webinar_not_found", "This webinar is not open for registration.");

        var errors = new List<ApiFieldError>();
        string? Text(string? value, int max, string field, string label, bool required)
        {
            var text = value?.Trim();
            if (string.IsNullOrEmpty(text))
            {
                if (required) errors.Add(new ApiFieldError(field, "required", $"Enter your {label}."));
                return null;
            }

            if (text.Length > max) errors.Add(new ApiFieldError(field, "too_long", $"Your {label} is too long (at most {max} characters)."));
            return text.Length > max ? text[..max] : text;
        }

        var firstName = Text(request.FirstName, 100, "firstName", "first name", true);
        var lastName = Text(request.LastName, 100, "lastName", "last name", true);
        var email = request.Email?.Trim();
        if (!WebinarRules.IsEmail(email)) errors.Add(new ApiFieldError("email", "email_invalid", "Enter a valid email address, for example name@example.com."));
        var phone = webinar.PhoneField == WebinarFieldModes.Hidden ? null : Text(request.Phone, 40, "phone", "WhatsApp / mobile number", webinar.PhoneField == WebinarFieldModes.Required);
        if (phone is not null && !WebinarRules.IsPhone(phone)) errors.Add(new ApiFieldError("phone", "phone_invalid", "Enter the number with its country code, for example +44 7700 900123."));
        var profession = webinar.ProfessionField == WebinarFieldModes.Hidden ? null : Text(request.Profession, 64, "profession", "profession", webinar.ProfessionField == WebinarFieldModes.Required);
        if (profession is not null)
        {
            var match = Tunables.WebinarProfessions.Value.FirstOrDefault(p => string.Equals(p, profession, StringComparison.OrdinalIgnoreCase));
            if (match is null) errors.Add(new ApiFieldError("profession", "profession_invalid", "Choose your profession from the list."));
            else profession = match;
        }

        var country = webinar.CountryField == WebinarFieldModes.Hidden ? null : Text(request.Country, 80, "country", "country", webinar.CountryField == WebinarFieldModes.Required);
        if (!request.PrivacyAccepted) errors.Add(new ApiFieldError("privacyAccepted", "required", "Please confirm you have read the privacy notice."));
        if (errors.Count > 0) throw ApiException.Validation("registration_invalid", errors[0].Message, errors);

        var now = clock.GetUtcNow();
        var ipHash = WebinarRules.HashIp(ip);
        if (ipHash.Length > 0)
        {
            var since = now.AddHours(-1);
            var recent = await db.WebinarRegistrations.CountAsync(r => r.IpHash == ipHash && r.CreatedAt >= since
                                                                       && (r.Source == null || r.Source != WebinarRules.PublicJoinSource), ct);
            if (recent >= Tunables.WebinarRegistrationsPerIpPerHour.Value)
            {
                throw ApiException.TooManyRequests("registration_rate_limited", "Too many registrations from this network. Please try again in an hour.");
            }
        }

        var normalized = WebinarRules.NormalizeEmail(email!);
        var linkUserId = viewer.VerifiedEmailNormalized == normalized ? viewer.UserId : null;
        string outcome;
        string registrationId;

        // One registration per email per webinar, capacity and closing time are decided under a per-webinar lock: two people
        // pressing Register for the last seat, or one person double-clicking, can never both get in or create two rows.
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            if (db.Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true)
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({"webinar:" + webinar.Id}))", ct);
            }
            var current = await db.Webinars.FirstAsync(w => w.Id == webinar.Id, ct);
            var existing = await db.WebinarRegistrations.FirstOrDefaultAsync(r => r.WebinarId == webinar.Id && r.EmailNormalized == normalized, ct);
            if (existing is not null && existing.Status != WebinarRegistrationStatuses.Cancelled && existing.AnonymisedAt is null)
            {
                if (linkUserId is not null && existing.UserId is null)
                {
                    existing.UserId = linkUserId;
                    existing.UpdatedAt = now;
                    await db.SaveChangesAsync(ct);
                }

                await transaction.CommitAsync(ct);
                return Result("already_registered", existing, current,
                    "You are already registered for this webinar with this email address. Your invitation was sent to that address; you can ask for it to be sent again below.");
            }

            var activeCount = await db.WebinarRegistrations.CountAsync(r => r.WebinarId == webinar.Id && r.Status != WebinarRegistrationStatuses.Cancelled
                                                                            && (r.Source == null || r.Source != WebinarRules.PublicJoinSource), ct);
            var state = WebinarRules.RegistrationState(current, activeCount, now);
            if (state != WebinarRules.RegistrationStates.Open) throw ClosedFor(state, current);

            var registration = existing ?? new WebinarRegistration
            {
                Id = WebinarRules.NewId("wbr"),
                WebinarId = current.Id,
                CreatedAt = now,
            };
            registration.UserId = linkUserId ?? (existing?.UserId);
            registration.FirstName = firstName!;
            registration.LastName = lastName!;
            registration.Email = email!;
            registration.EmailNormalized = normalized;
            registration.Phone = phone;
            registration.Profession = profession;
            registration.Country = country;
            registration.MarketingConsent = request.MarketingConsent;
            registration.MarketingConsentAt = request.MarketingConsent ? now : null;
            registration.PrivacyPolicyVersion = Truncate(Tunables.WebinarPrivacyPolicyVersion.Value, 32);
            registration.Source = Clip(request.Source, 120);
            registration.SourceCampaign = Clip(request.SourceCampaign, 200);
            registration.IpHash = ipHash.Length > 0 ? ipHash : null;
            registration.JoinToken = WebinarRules.NewToken();
            registration.ZoomRegistrantId = null;
            registration.ZoomJoinUrl = null;
            registration.ZoomEventIdProvisioned = null;
            registration.ZoomStatus = null;
            registration.ZoomError = null;
            registration.ZoomAttempts = 0;
            registration.ZoomNextAttemptAt = null;
            registration.EmailStatus = "pending";
            registration.ConfirmationSentAt = null;
            registration.LastEmailError = null;
            registration.ResendCount = 0;
            registration.ResendWindowStartedAt = null;
            registration.LastResendAt = null;
            registration.AttendanceStatus = WebinarAttendanceStatuses.Registered;
            registration.AttendanceSource = null;
            registration.CancelledAt = null;
            registration.CancelledReason = null;
            registration.UpdatedAt = now;
            registration.Status = current.ZoomMode == WebinarZoomModes.Manual ? WebinarRegistrationStatuses.Confirmed : WebinarRegistrationStatuses.Provisioning;
            if (existing is null) db.WebinarRegistrations.Add(registration);
            if (registration.Status == WebinarRegistrationStatuses.Confirmed)
            {
                Enqueue(current, registration, WebinarMessageKinds.Confirmation, ConfirmationKey(registration), null, "system");
            }

            AuditAs("public", "Website registration", existing is null ? "webinar.registration_created" : "webinar.registration_reactivated", current.Id,
                new { registrationId = registration.Id, registration.Source, marketingConsent = registration.MarketingConsent, privacyVersion = registration.PrivacyPolicyVersion });
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            outcome = existing is null ? "registered" : "registered_again";
            registrationId = registration.Id;
        }

        // Outside the lock: create the Zoom registrant (API mode) and send the invitation now. Any failure here is recoverable:
        // the registration is already stored and the worker retries both.
        try
        {
            await ProvisionRegistrationAsync(registrationId, ct);
            await SendQueuedForRegistrationAsync(registrationId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Immediate provisioning/sending for webinar registration {RegistrationId} failed; the worker will retry", registrationId);
        }

        var saved = await db.WebinarRegistrations.AsNoTracking().FirstAsync(r => r.Id == registrationId, ct);
        var webinarNow = await db.Webinars.AsNoTracking().FirstAsync(w => w.Id == saved.WebinarId, ct);
        return Result(outcome, saved, webinarNow, OutcomeMessage(saved));
    }

    private WebinarRegisterResult Result(string outcome, WebinarRegistration registration, Webinar webinar, string message)
        => new(outcome, registration.Status, webinar.Title, message, webinar.StartsAt, webinar.TimeZoneId, WebinarRules.FormatFull(webinar.StartsAt, webinar.TimeZoneId),
            registration.Status is WebinarRegistrationStatuses.Confirmed or WebinarRegistrationStatuses.PendingApproval);

    private static string OutcomeMessage(WebinarRegistration r) => r.Status switch
    {
        WebinarRegistrationStatuses.Confirmed when r.EmailStatus == "sent"
            => $"You are registered. We have emailed your personal Zoom joining link to {r.Email}. Please check your inbox (and spam or promotions folder).",
        WebinarRegistrationStatuses.Confirmed when r.EmailStatus == "failed"
            => $"You are registered, but we could not send the invitation email to {r.Email} just now. We will keep trying, and you can ask for it again below.",
        WebinarRegistrationStatuses.Confirmed
            => $"You are registered. Your invitation with your personal Zoom joining link is on its way to {r.Email}.",
        WebinarRegistrationStatuses.PendingApproval
            => $"Thank you. Your registration is pending approval. We will email your personal joining link to {r.Email} as soon as it is approved.",
        WebinarRegistrationStatuses.Failed
            => "Your registration is saved, but we could not create your Zoom joining link. Our team has been alerted and will contact you by email.",
        _ => $"Your registration is saved. We are preparing your personal Zoom joining link and will email it to {r.Email} shortly.",
    };

    private static ApiException ClosedFor(string state, Webinar w) => state switch
    {
        WebinarRules.RegistrationStates.SoldOut => ApiException.Conflict("webinar_sold_out", "Sorry, this webinar is fully booked."),
        WebinarRules.RegistrationStates.NotOpenYet => ApiException.Conflict("registration_not_open",
            $"Registration opens on {WebinarRules.FormatFull(w.RegistrationOpensAt!.Value, w.TimeZoneId)}."),
        WebinarRules.RegistrationStates.Cancelled => ApiException.Conflict("webinar_cancelled", "This webinar has been cancelled."),
        WebinarRules.RegistrationStates.Completed => ApiException.Conflict("webinar_completed", "This webinar has already taken place."),
        WebinarRules.RegistrationStates.Live => ApiException.Conflict("registration_closed", "Registration has closed: the webinar is under way."),
        _ => ApiException.Conflict("registration_closed", "Registration for this webinar is closed."),
    };

    private async Task SendQueuedForRegistrationAsync(string registrationId, CancellationToken ct)
    {
        var ids = await db.WebinarMessages.AsNoTracking()
            .Where(m => m.RegistrationId == registrationId && m.Status == WebinarMessageStatuses.Queued)
            .OrderBy(m => m.CreatedAt)
            .Select(m => m.Id)
            .ToListAsync(ct);
        foreach (var id in ids) await SendMessageAsync(id, ct);
    }

    /// <summary>
    /// Self-service resend. The answer is the same whether or not the address is registered, so nobody can test which addresses
    /// registered; the invitation only ever goes to the registered address itself.
    /// </summary>
    public async Task<string> ResendAsync(string slug, WebinarResendRequest request, CancellationToken ct)
    {
        CheckHuman(request.FormToken, request.Website);
        const string answer = "If that email address is registered for this webinar, we have sent the invitation to it again. It can take a few minutes to arrive; please check your spam folder too.";
        var email = request.Email?.Trim();
        if (!WebinarRules.IsEmail(email)) throw ApiException.Validation("email_invalid", "Enter a valid email address.", [new ApiFieldError("email", "email_invalid", "Enter a valid email address.")]);
        var normalized = WebinarRules.NormalizeEmail(email!);
        var webinar = await db.Webinars.FirstOrDefaultAsync(w => w.Slug == slug && w.Status == WebinarStatuses.Published, ct);
        if (webinar is null) return answer;
        var registration = await db.WebinarRegistrations.FirstOrDefaultAsync(r => r.WebinarId == webinar.Id && r.EmailNormalized == normalized, ct);
        if (registration is null || registration.AnonymisedAt is not null
            || registration.Status is not (WebinarRegistrationStatuses.Confirmed or WebinarRegistrationStatuses.PendingApproval)
            || WebinarRules.EndsAt(webinar) <= clock.GetUtcNow())
        {
            return answer;
        }

        var now = clock.GetUtcNow();
        if (registration.ResendWindowStartedAt is null || registration.ResendWindowStartedAt < now.AddHours(-24))
        {
            registration.ResendWindowStartedAt = now;
            registration.ResendCount = 0;
        }

        if (registration.ResendCount >= Tunables.WebinarResendMaxPerDay.Value) return answer;
        if (registration.LastResendAt is { } last && last > now.AddMinutes(-Tunables.WebinarResendMinIntervalMinutes.Value)) return answer;

        registration.ResendCount++;
        registration.LastResendAt = now;
        registration.UpdatedAt = now;
        var message = Enqueue(webinar, registration, WebinarMessageKinds.Resend, $"{registration.Id}:resend:{now.UtcTicks}", null, "registrant");
        await db.SaveChangesAsync(ct);
        await SendMessageAsync(message.Id, ct);
        return answer;
    }

    // ── The personal join address ────────────────────────────────────────

    /// <summary>Where the personal fallback address leads: the registrant's current Zoom link, or the event page with the reason.</summary>
    public async Task<string> JoinTargetAsync(string token, CancellationToken ct)
    {
        var fallback = links.BuildWebUrl("/webinars");
        if (string.IsNullOrWhiteSpace(token) || token.Length > 64) return fallback;
        var registration = await db.WebinarRegistrations.AsNoTracking().FirstOrDefaultAsync(r => r.JoinToken == token, ct);
        if (registration is null) return fallback + "?join=invalid";
        var webinar = await db.Webinars.AsNoTracking().FirstOrDefaultAsync(w => w.Id == registration.WebinarId, ct);
        if (webinar is null) return fallback + "?join=invalid";
        var page = links.BuildWebUrl($"/webinars/{webinar.Slug}");
        var (url, reason) = JoinUrlFor(webinar, registration, clock.GetUtcNow(), enforceWindow: false);
        return url ?? $"{page}?join={reason}";
    }

    /// <summary>The joining link for one registration, or why it is not available.</summary>
    private static (string? Url, string Reason) JoinUrlFor(Webinar w, WebinarRegistration r, DateTimeOffset now, bool enforceWindow)
    {
        if (r.Status == WebinarRegistrationStatuses.Cancelled || r.AnonymisedAt is not null) return (null, "registration_cancelled");
        if (w.Status == WebinarStatuses.Cancelled) return (null, "webinar_cancelled");
        if (w.Status != WebinarStatuses.Published) return (null, "unavailable");
        if (now > WebinarRules.EndsAt(w).AddMinutes(Tunables.WebinarJoinMinutesAfterEnd.Value)) return (null, "ended");
        if (r.Status == WebinarRegistrationStatuses.PendingApproval) return (null, "pending_approval");
        if (r.Status != WebinarRegistrationStatuses.Confirmed) return (null, "pending");
        if (enforceWindow && now < w.StartsAt.AddMinutes(-Tunables.WebinarJoinMinutesBefore.Value)) return (null, "too_early");
        var url = w.ZoomMode == WebinarZoomModes.Api ? r.ZoomJoinUrl : w.ZoomMode == WebinarZoomModes.Manual ? w.ZoomJoinUrl : null;
        return string.IsNullOrWhiteSpace(url) ? (null, "unavailable") : (url, "ok");
    }

    // ── Candidate account ────────────────────────────────────────────────

    private IQueryable<WebinarRegistration> MineQuery(WebinarViewer viewer)
    {
        var verifiedEmail = viewer.VerifiedEmailNormalized;
        var userId = viewer.UserId;
        return db.WebinarRegistrations.Where(r => r.AnonymisedAt == null
                                                  && ((userId != null && r.UserId == userId) || (verifiedEmail != null && r.EmailNormalized == verifiedEmail)));
    }

    public async Task<MyWebinars> MyWebinarsAsync(WebinarViewer viewer, CancellationToken ct)
    {
        if (viewer.UserId is null) throw ApiException.Unauthorized("not_signed_in", "Sign in to see your webinars.");
        var now = clock.GetUtcNow();
        var mine = await MineQuery(viewer).ToListAsync(ct);

        // Link registrations made before signing in, but only through the account's VERIFIED email address.
        var toLink = mine.Where(r => r.UserId is null).ToList();
        if (toLink.Count > 0)
        {
            foreach (var registration in toLink)
            {
                registration.UserId = viewer.UserId;
                registration.UpdatedAt = now;
            }

            await db.SaveChangesAsync(ct);
        }

        var mineIds = mine.Select(r => r.WebinarId).Distinct().ToList();
        var webinars = await db.Webinars.AsNoTracking()
            .Where(w => (w.Visibility == WebinarVisibilities.Public && (w.Status == WebinarStatuses.Published || w.Status == WebinarStatuses.Cancelled))
                        || mineIds.Contains(w.Id))
            .Where(w => w.Status != WebinarStatuses.Draft && w.Status != WebinarStatuses.Archived)
            .ToListAsync(ct);
        var active = await ActiveCountsAsync(webinars.Select(w => w.Id).ToList(), ct);
        // One registration per webinar for this person (an account could match by id AND email: keep the newest active one).
        var byWebinar = mine.GroupBy(r => r.WebinarId)
            .ToDictionary(g => g.Key, g => g.OrderBy(r => r.Status == WebinarRegistrationStatuses.Cancelled).ThenByDescending(r => r.CreatedAt).First());

        MyWebinarItem Item(Webinar w)
        {
            byWebinar.TryGetValue(w.Id, out var registration);
            return new MyWebinarItem(ToCard(w, active.GetValueOrDefault(w.Id), now), registration is null ? null : ToMine(w, registration, now));
        }

        var upcoming = webinars.Where(w => WebinarRules.EndsAt(w) > now && (w.Status == WebinarStatuses.Published || byWebinar.ContainsKey(w.Id)))
            .OrderBy(w => w.StartsAt).Select(Item).ToList();
        var past = webinars.Where(w => WebinarRules.EndsAt(w) <= now && (w.Status == WebinarStatuses.Published || byWebinar.ContainsKey(w.Id)))
            .OrderByDescending(w => w.StartsAt).Take(60).Select(Item).ToList();
        var registered = webinars.Where(w => byWebinar.ContainsKey(w.Id)).OrderByDescending(w => w.StartsAt).Select(Item).ToList();
        return new MyWebinars(upcoming, past, registered, viewer.EmailVerified);
    }

    private static MyWebinarRegistration ToMine(Webinar w, WebinarRegistration r, DateTimeOffset now)
    {
        var (url, _) = JoinUrlFor(w, r, now, enforceWindow: true);
        // Attendance is shown only once it is decided (attended / not attended / unverified), never a guess.
        var attendance = r.AttendanceStatus == WebinarAttendanceStatuses.Registered ? null : r.AttendanceStatus;
        return new MyWebinarRegistration(r.Id, r.Status, attendance, r.EmailStatus, url is not null,
            w.StartsAt.AddMinutes(-Tunables.WebinarJoinMinutesBefore.Value), WebinarRules.EndsAt(w).AddMinutes(Tunables.WebinarJoinMinutesAfterEnd.Value), r.CreatedAt);
    }

    /// <summary>The signed-in registrant's own link, only inside the join window. Nobody can ask for another person's link.</summary>
    public async Task<MyWebinarJoin> MyJoinAsync(WebinarViewer viewer, string registrationId, CancellationToken ct)
    {
        if (viewer.UserId is null) throw ApiException.Unauthorized("not_signed_in", "Sign in to join.");
        var registration = await MineQuery(viewer).AsNoTracking().FirstOrDefaultAsync(r => r.Id == registrationId, ct)
                           ?? throw ApiException.NotFound("registration_not_found", "We could not find that registration in your account.");
        var webinar = await db.Webinars.AsNoTracking().FirstAsync(w => w.Id == registration.WebinarId, ct);
        var (url, reason) = JoinUrlFor(webinar, registration, clock.GetUtcNow(), enforceWindow: true);
        if (url is null)
        {
            throw reason switch
            {
                "too_early" => ApiException.Conflict("join_too_early",
                    $"Joining opens {Tunables.WebinarJoinMinutesBefore.Value} minutes before the start ({WebinarRules.FormatFull(webinar.StartsAt, webinar.TimeZoneId)})."),
                "ended" => ApiException.Conflict("join_ended", "This webinar has ended."),
                "webinar_cancelled" => ApiException.Conflict("webinar_cancelled", "This webinar has been cancelled."),
                "pending_approval" => ApiException.Conflict("join_pending", "Your registration is still pending approval."),
                "pending" => ApiException.Conflict("join_pending", "Your joining link is still being prepared. Please try again in a few minutes."),
                _ => ApiException.Conflict("join_unavailable", "The joining link is not available. Please contact support."),
            };
        }

        return new MyWebinarJoin(url);
    }

    private static string? Clip(string? value, int max)
        => string.IsNullOrWhiteSpace(value) ? null : (value.Trim().Length <= max ? value.Trim() : value.Trim()[..max]);
}

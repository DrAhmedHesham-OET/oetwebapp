using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.EmailCampaigns;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Endpoints;

public sealed record EmailCampaignPreviewRequest(string? CampaignId, EmailCampaignInput? Input);

public sealed record EmailCampaignTestRequest(string? To);

/// <summary>
/// Admin &gt; Email Campaigns (owner handover V4.0). The admin API is for admins only; sending a round needs the system-admin permission.
/// The public half is the three links every campaign email carries (the button, the unsubscribe page and the poster image) and the one
/// authenticated lookup that hands a clicked campaign's coupon to checkout.
/// </summary>
public static class EmailCampaignEndpoints
{
    public static IEndpointRouteBuilder MapEmailCampaignEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/v1/admin/email-campaigns")
            .RequireAuthorization("AdminOnly")
            .RequireRateLimiting("PerUser");

        admin.MapGet("/", async (bool? templates, EmailCampaignService service, CancellationToken ct)
            => Results.Ok(await service.ListAsync(templates == true, ct))).WithAdminRead("AdminNotifications");
        admin.MapPost("/", async (HttpContext http, EmailCampaignInput input, EmailCampaignService service, CancellationToken ct)
            => Results.Ok(await service.CreateAsync(Admin(http), input, ct))).WithAdminWrite("AdminNotifications");
        admin.MapGet("/readiness", async (EmailCampaignService service, CancellationToken ct)
            => Results.Ok(await service.ReadinessAsync(ct))).WithAdminRead("AdminNotifications");
        admin.MapGet("/coupons", async (EmailCampaignService service, CancellationToken ct)
            => Results.Ok(await service.CouponOptionsAsync(ct))).WithAdminRead("AdminNotifications");
        admin.MapGet("/destinations", (EmailCampaignLinks links)
            => Results.Ok(new { packagesPath = EmailCampaignLinks.PackagesPath, pages = links.ApprovedPages() })).WithAdminRead("AdminNotifications");
        admin.MapPost("/preview", async (EmailCampaignPreviewRequest request, EmailCampaignService service, CancellationToken ct)
            => Results.Ok(await service.PreviewAsync(request.CampaignId, request.Input, ct))).WithAdminRead("AdminNotifications");
        admin.MapPost("/dns-check", async (EmailCampaignDnsCheck check, CancellationToken ct)
            => Results.Ok(await check.RunAsync(ct))).WithAdminWrite("AdminNotifications");

        admin.MapGet("/{id}", async (string id, EmailCampaignService service, CancellationToken ct)
            => Results.Ok(await service.DetailAsync(id, ct))).WithAdminRead("AdminNotifications");
        admin.MapPut("/{id}", async (string id, HttpContext http, EmailCampaignInput input, EmailCampaignService service, CancellationToken ct)
            => Results.Ok(await service.UpdateAsync(Admin(http), id, input, ct))).WithAdminWrite("AdminNotifications");
        admin.MapDelete("/{id}", async (string id, HttpContext http, EmailCampaignService service, CancellationToken ct) =>
        {
            await service.DeleteAsync(Admin(http), id, ct);
            return Results.NoContent();
        }).WithAdminWrite("AdminNotifications");
        admin.MapPost("/{id}/duplicate", async (string id, HttpContext http, EmailCampaignService service, CancellationToken ct)
            => Results.Ok(await service.DuplicateAsync(Admin(http), id, ct))).WithAdminWrite("AdminNotifications");

        admin.MapPost("/{id}/image", async (string id, HttpContext http, IFormFile file, EmailCampaignService service, CancellationToken ct) =>
        {
            await using var stream = file.OpenReadStream();
            return Results.Ok(await service.SetImageAsync(Admin(http), id, stream, ct));
        }).DisableAntiforgery().WithAdminWrite("AdminNotifications");
        admin.MapDelete("/{id}/image", async (string id, HttpContext http, EmailCampaignService service, CancellationToken ct)
            => Results.Ok(await service.RemoveImageAsync(Admin(http), id, ct))).WithAdminWrite("AdminNotifications");

        admin.MapPost("/{id}/test", async (string id, HttpContext http, EmailCampaignTestRequest request, EmailCampaignService service, CancellationToken ct) =>
        {
            var current = Admin(http);
            var to = string.IsNullOrWhiteSpace(request.To) ? current.Email : request.To;
            if (string.IsNullOrWhiteSpace(to)) throw ApiException.Validation("test_address_missing", "Enter the address to send the test to.");
            return Results.Ok(await service.SendTestAsync(current, id, to, ct));
        }).WithAdminWrite("AdminNotifications");

        admin.MapPost("/{id}/plan", async (string id, EmailCampaignPlanRequest request, EmailCampaignService service, CancellationToken ct)
            => Results.Ok(await service.PlanAsync(id, request, ct))).WithAdminRead("AdminNotifications");
        admin.MapGet("/{id}/recipients", async (string id, string? roundId, string? status, int? page, int? pageSize, EmailCampaignService service, CancellationToken ct)
            => Results.Ok(await service.RecipientsAsync(id, roundId, status, page ?? 1, pageSize ?? 50, ct))).WithAdminRead("AdminNotifications");

        // Sending is the one irreversible action in the tool: the system-admin permission, exact counts and an audit row are required.
        admin.MapPost("/{id}/rounds", async (string id, HttpContext http, EmailCampaignRoundRequest request, EmailCampaignService service, CancellationToken ct)
            => Results.Ok(await service.CreateRoundAsync(Admin(http), id, request, ct))).WithAdminWrite("AdminSystemAdmin");
        admin.MapPost("/{id}/rounds/{roundId}/pause", async (string id, string roundId, HttpContext http, EmailCampaignService service, CancellationToken ct)
            => Results.Ok(await service.PauseRoundAsync(Admin(http), id, roundId, ct))).WithAdminWrite("AdminSystemAdmin");
        admin.MapPost("/{id}/rounds/{roundId}/resume", async (string id, string roundId, HttpContext http, EmailCampaignService service, CancellationToken ct)
            => Results.Ok(await service.ResumeRoundAsync(Admin(http), id, roundId, ct))).WithAdminWrite("AdminSystemAdmin");
        admin.MapPost("/{id}/rounds/{roundId}/cancel", async (string id, string roundId, HttpContext http, EmailCampaignService service, CancellationToken ct)
            => Results.Ok(await service.CancelRoundAsync(Admin(http), id, roundId, ct))).WithAdminWrite("AdminSystemAdmin");

        // Public by design: these addresses are in every campaign email. Each is keyed by an opaque random token that names no address.
        var pub = app.MapGroup("/v1/public/email-campaigns").AllowAnonymous().RequireRateLimiting("PerUser");
        pub.MapGet("/c/{token}", Click);
        pub.MapGet("/u/{token}", UnsubscribePage);
        pub.MapPost("/u/{token}", Unsubscribe);
        pub.MapGet("/images/{file}", Image);

        app.MapGet("/v1/billing/campaign-coupon", CampaignCoupon).RequireAuthorization("LearnerOnly").RequireRateLimiting("PerUser");
        return app;
    }

    private static EmailCampaignAdmin Admin(HttpContext http) => new(
        http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown",
        http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin",
        http.User.FindFirstValue(ClaimTypes.Email));

    // ── Public: the button ───────────────────────────────────────────────────

    /// <summary>
    /// Records the click, remembers the campaign for checkout (an opaque token in a cookie, never an address in the URL), and sends the
    /// person to the destination frozen into the round they were sent. The destination comes only from our own stored snapshot.
    /// </summary>
    private static async Task<IResult> Click(
        string token, HttpContext http, LearnerDbContext db, EmailCampaignService service, EmailCampaignLinks links, TimeProvider clock, CancellationToken ct)
    {
        var home = Results.Redirect(links.WebHome);
        http.Response.Headers.CacheControl = "no-store";
        var content = await ResolveContentAsync(token, db, service, ct);
        if (content?.DestinationUrl is not { Length: > 0 } destination) return home;

        if (EmailCampaignLinks.IsClickToken(token))
        {
            var now = clock.GetUtcNow();
            await db.EmailCampaignRecipients
                .Where(r => r.ClickToken == token && r.ClickedAt == null)
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.ClickedAt, (DateTimeOffset?)now).SetProperty(r => r.UpdatedAt, now), ct);
        }

        if (!string.IsNullOrWhiteSpace(content.CouponId))
        {
            var domain = Tunables.EmailCampaignCookieDomain.Value.Trim();
            http.Response.Cookies.Append(EmailCampaignLinks.CookieName, token, new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Lax,
                Path = "/",
                MaxAge = TimeSpan.FromDays(Tunables.EmailCampaignCookieDays.Value),
                Domain = domain.Length == 0 ? null : domain,
                IsEssential = true,
            });
        }

        return Results.Redirect(links.WithAttribution(destination, content.CampaignName));
    }

    private static async Task<EmailCampaignContent?> ResolveContentAsync(string token, LearnerDbContext db, EmailCampaignService service, CancellationToken ct)
    {
        if (EmailCampaignLinks.IsTestToken(token))
        {
            var campaignId = token[EmailCampaignLinks.TestPrefix.Length..];
            var campaign = await db.EmailCampaigns.AsNoTracking().FirstOrDefaultAsync(item => item.Id == campaignId, ct);
            return campaign is null ? null : await service.BuildContentAsync(campaign, ct);
        }

        if (!EmailCampaignLinks.IsClickToken(token)) return null;
        var snapshot = await (from recipient in db.EmailCampaignRecipients.AsNoTracking()
                              join round in db.EmailCampaignRounds.AsNoTracking() on recipient.RoundId equals round.Id
                              where recipient.ClickToken == token
                              select round.ContentSnapshotJson).FirstOrDefaultAsync(ct);
        if (snapshot is null) return null;
        try
        {
            return JsonSerializer.Deserialize<EmailCampaignContent>(snapshot);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The coupon of the campaign this browser last clicked, for checkout to offer. The checkout still prices it server-side.
    /// Only a code that can start a new redemption RIGHT NOW is returned: an ended, scheduled, paused, archived or used-up code gets no
    /// content, so an old campaign code is never offered, named or shown again (owner, 2 Dec 2026, final payment fixes).
    /// </summary>
    private static async Task<IResult> CampaignCoupon(HttpContext http, LearnerDbContext db, EmailCampaignService service, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        var token = http.Request.Cookies[EmailCampaignLinks.CookieName];
        if (string.IsNullOrWhiteSpace(token)) return Results.NoContent();
        var content = await ResolveContentAsync(token, db, service, ct);
        if (content?.CouponId is not { Length: > 0 } couponId) return Results.NoContent();
        var coupon = await db.BillingCoupons.AsNoTracking().FirstOrDefaultAsync(item => item.Id == couponId, ct);
        if (coupon is null || OetLearner.Api.Services.Billing.CouponRules.CheckWindow(OetLearner.Api.Services.Billing.CouponTerms.From(coupon), DateTimeOffset.UtcNow) is not null)
        {
            return Results.NoContent();
        }
        return Results.Ok(new { code = coupon.Code, campaignName = content.CampaignName });
    }

    // ── Public: unsubscribe ──────────────────────────────────────────────────

    private static async Task<IResult> UnsubscribePage(string token, LearnerDbContext db, CancellationToken ct)
    {
        var known = EmailCampaignLinks.IsTestToken(token) || (EmailCampaignLinks.IsClickToken(token)
            && await db.EmailCampaignRecipients.AsNoTracking().AnyAsync(r => r.ClickToken == token, ct));
        if (!known) return Page("This link is not valid", "This unsubscribe link is not valid or has expired. You can turn marketing emails off any time in Settings > Notifications after you sign in.");
        // A scanner or a mail client that merely opens the link must not unsubscribe anyone: the change needs the button.
        var form = $"<form method=\"post\" style=\"margin:24px 0 0\"><button type=\"submit\" style=\"background:#7c3aed;color:#fff;border:0;border-radius:10px;padding:13px 26px;font-size:16px;font-weight:700;cursor:pointer\">Unsubscribe me</button></form>";
        return Page("Unsubscribe from marketing emails", "Press the button to stop receiving marketing emails from us. Emails about your account, sign-in codes and your courses will still reach you.", form);
    }

    private static async Task<IResult> Unsubscribe(string token, LearnerDbContext db, TimeProvider clock, ILoggerFactory logs, CancellationToken ct)
    {
        if (EmailCampaignLinks.IsTestToken(token))
            return Page("This was a test email", "Nothing was changed. In a real campaign email this button stops marketing emails.");
        if (!EmailCampaignLinks.IsClickToken(token))
            return Page("This link is not valid", "This unsubscribe link is not valid or has expired.");

        var line = await db.EmailCampaignRecipients.FirstOrDefaultAsync(r => r.ClickToken == token, ct);
        if (line is null) return Page("This link is not valid", "This unsubscribe link is not valid or has expired.");

        var now = clock.GetUtcNow();
        var active = await db.NotificationSuppressions.AnyAsync(s => s.AuthAccountId == line.AccountId
            && s.Channel == NotificationChannel.Email && s.IsActive && s.EventKey == EmailLanes.MarketingSuppressionEventKey, ct);
        if (!active)
        {
            db.NotificationSuppressions.Add(new NotificationSuppression
            {
                Id = Guid.NewGuid(),
                AuthAccountId = line.AccountId,
                Channel = NotificationChannel.Email,
                EventKey = EmailLanes.MarketingSuppressionEventKey,
                IsActive = true,
                ReasonCode = "email_campaign_unsubscribe",
                Reason = "The person used the unsubscribe link in a campaign email.",
                CreatedByAdminId = "system:email-campaign-unsubscribe",
                CreatedByAdminName = "Campaign unsubscribe link",
                StartsAt = now,
                ExpiresAt = null,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        var registration = await db.LearnerRegistrationProfiles.FirstOrDefaultAsync(p => p.ApplicationUserAccountId == line.AccountId, ct);
        if (registration is { MarketingOptIn: true }) registration.MarketingOptIn = false;
        line.UnsubscribedAt ??= now;
        line.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        logs.CreateLogger("EmailCampaigns").LogInformation("Campaign recipient {RecipientId} unsubscribed from marketing email", line.Id);

        return Page("You are unsubscribed", "You will not receive marketing emails from us any more. Emails about your account, sign-in codes and your courses will still reach you. You can turn marketing emails back on any time in Settings > Notifications.");
    }

    private static IResult Page(string title, string message, string? extraHtml = null)
    {
        var html = $"""
            <!doctype html><html lang="en"><head><meta charset="utf-8" /><meta name="viewport" content="width=device-width,initial-scale=1" />
            <meta name="robots" content="noindex" /><title>{WebUtility.HtmlEncode(title)}</title></head>
            <body style="margin:0;background:#eef1f7;font-family:Arial,Helvetica,sans-serif;color:#0f1b3d;">
            <div style="max-width:520px;margin:48px auto;padding:0 16px;"><div style="background:#fff;border:1px solid #dfe4ef;border-radius:16px;padding:28px;">
            <div style="font-weight:700;font-size:13px;letter-spacing:.12em;text-transform:uppercase;color:#7c3aed;margin-bottom:12px;">OET with Dr Ahmed Hesham</div>
            <h1 style="font-size:24px;margin:0 0 12px;">{WebUtility.HtmlEncode(title)}</h1>
            <p style="font-size:16px;line-height:1.6;margin:0;">{WebUtility.HtmlEncode(message)}</p>{extraHtml}</div></div></body></html>
            """;
        return Results.Content(html, "text/html; charset=utf-8");
    }

    // ── Public: the poster ───────────────────────────────────────────────────

    private static async Task<IResult> Image(string file, HttpContext http, IFileStorage storage, CancellationToken ct)
    {
        if (!EmailCampaignLinks.IsImageFile(file)) return Results.NotFound();
        try
        {
            var stream = await storage.OpenReadAsync(EmailCampaignService.ImageStorageKey(file), ct);
            http.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(stream, EmailCampaignService.ImageContentType(file));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Results.NotFound();
        }
    }
}

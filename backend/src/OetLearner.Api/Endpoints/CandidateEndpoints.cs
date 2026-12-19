using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Security;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Candidates;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Endpoints;

/// <summary>The candidate's first-time Welcome and contact details, the presence signal, and Admin > Users > Candidate database (owner brief 6 Nov 2026).</summary>
public static class CandidateEndpoints
{
    public sealed record AppleSettingsRequest(bool Enabled, string? ClientId, string? TeamId, string? KeyId, string? PrivateKey);

    private static string CurrentUserId(HttpContext http)
        => http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw new InvalidOperationException("Authenticated user id is required.");

    private static string CurrentUserName(HttpContext http) => http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";

    public static IEndpointRouteBuilder MapCandidateEndpoints(this IEndpointRouteBuilder app)
    {
        var me = app.MapGroup("/v1/me").RequireAuthorization("LearnerOnly").RequireRateLimiting("PerUser");

        me.MapPost("/welcome", async (WelcomeRequest request, HttpContext http, CandidateProfileService service, CancellationToken ct) =>
        {
            await service.CompleteWelcomeAsync(CurrentUserId(http), request, ct);
            return Results.NoContent();
        });

        me.MapPost("/welcome/dismiss", async (HttpContext http, CandidateProfileService service, CancellationToken ct) =>
        {
            await service.DismissWelcomeAsync(CurrentUserId(http), ct);
            return Results.NoContent();
        });

        me.MapGet("/contact-details", async (HttpContext http, CandidateProfileService service, CancellationToken ct)
            => Results.Ok(await service.GetContactDetailsAsync(CurrentUserId(http), ct)));

        me.MapPut("/contact-details", async (ContactDetailsRequest request, HttpContext http, CandidateProfileService service, CancellationToken ct) =>
        {
            await service.SaveContactDetailsAsync(CurrentUserId(http), request, ct);
            return Results.NoContent();
        });

        // Only learner tokens reach this group, so staff can never be counted. Signals from a browser tab, never page views.
        me.MapPost("/presence", async (PresenceBeatRequest request, HttpContext http, CandidatePresenceTracker presence, LearnerDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            var nextSeconds = Tunables.PresenceHeartbeatSeconds.Value;
            if (!Tunables.PresenceEnabled.Value || http.IsRecordingSession()) return Results.Ok(new { enabled = false, nextSeconds });

            var userId = CurrentUserId(http);
            var sessionId = string.IsNullOrWhiteSpace(request.SessionId) ? "default" : request.SessionId.Trim();
            if (sessionId.Length > 64) sessionId = sessionId[..64];

            if (presence.Beat(userId, sessionId, request.Interacted, request.Practising))
            {
                var now = clock.GetUtcNow();
                await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(set => set.SetProperty(u => u.LastActiveAt, now), ct);
            }

            return Results.Ok(new { enabled = true, nextSeconds });
        });

        var admin = app.MapGroup("/v1/admin/candidates").RequireAuthorization("AdminUsersRead").RequireRateLimiting("PerUser");

        admin.MapGet("/options", async (HttpContext http, CandidateDirectoryService directory, IAuthorizationService auth, CancellationToken ct) => Results.Ok(new
        {
            columns = CandidateDirectoryService.Columns.Select(c => new { key = c.Key, group = c.Group, label = c.Label, marketingSafe = c.MarketingSafe }),
            professions = CandidateProfileService.OetProfessionIds,
            values = await directory.GetFilterValuesAsync(ct),
            canExport = (await auth.AuthorizeAsync(http.User, "AdminCandidateExport")).Succeeded,
            canExportOperational = (await auth.AuthorizeAsync(http.User, "AdminCandidateExportOperational")).Succeeded,
        }));

        admin.MapPost("/search", async (CandidateSearchRequest request, CandidateDirectoryService directory, CancellationToken ct)
            => Results.Ok(await directory.SearchAsync(request, ct)));

        admin.MapGet("/live", async (CandidateDirectoryService directory, CancellationToken ct)
            => Results.Ok(await directory.GetLiveAsync(ct)));

        admin.MapGet("/overview", async (DateOnly? from, DateOnly? to, CandidateDirectoryService directory, CancellationToken ct)
            => Results.Ok(await directory.GetOverviewAsync(from, to, ct)));

        admin.MapGet("/views", async (CandidateDirectoryService directory, CancellationToken ct)
            => Results.Ok(await directory.ListViewsAsync(ct)));

        admin.MapPost("/views", async (CandidateViewRequest request, HttpContext http, CandidateDirectoryService directory, CancellationToken ct)
            => Results.Ok(await directory.SaveViewAsync(request, CurrentUserName(http), ct)))
            .WithAdminWrite("AdminCandidateExport");

        admin.MapDelete("/views/{id}", async (string id, CandidateDirectoryService directory, CancellationToken ct)
            => await directory.DeleteViewAsync(id, ct) ? Results.NoContent() : Results.NotFound())
            .WithAdminWrite("AdminCandidateExport");

        admin.MapPost("/export", async (CandidateExportRequest request, HttpContext http, CandidateDirectoryService directory, IAuthorizationService auth, CancellationToken ct) =>
        {
            var system = (await auth.AuthorizeAsync(http.User, "AdminSystemAdmin")).Succeeded;
            if (!system
                && Tunables.CandidateExportRequireMfa.Value
                && string.IsNullOrWhiteSpace(http.User.FindFirstValue(AuthTokenService.AuthenticatorEnabledAtClaimType)))
            {
                throw ApiException.Forbidden("candidate_export_mfa_required", "Turn on an authenticator app for your admin account before exporting candidates.");
            }

            var operational = (await auth.AuthorizeAsync(http.User, "AdminCandidateExportOperational")).Succeeded;
            var file = await directory.ExportAsync(request, operational, CurrentUserId(http), CurrentUserName(http), ct);
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers["X-Export-Rows"] = file.Rows.ToString();
            return Results.File(file.Bytes, file.ContentType, file.FileName);
        }).WithAdminWrite("AdminCandidateExport");

        admin.MapGet("/export-history", async (CandidateDirectoryService directory, CancellationToken ct)
            => Results.Ok(await directory.ExportHistoryAsync(ct)))
            .WithAdminRead("AdminCandidateExport");

        admin.MapGet("/sign-in-providers", async (ExternalAuthService external, AppleSignInStore apple, CancellationToken ct) =>
        {
            var settings = await apple.GetAsync(ct);
            var enabled = await external.GetEnabledProvidersAsync(ct);
            return Results.Ok(new
            {
                google = new { configured = enabled.Contains("google"), callbackUrl = external.BuildCallbackUrl("google") },
                apple = new
                {
                    configured = settings.Configured,
                    enabled = settings.Enabled,
                    clientId = settings.ClientId,
                    teamId = settings.TeamId,
                    keyId = settings.KeyId,
                    keyStored = !string.IsNullOrWhiteSpace(settings.PrivateKey),
                    callbackUrl = external.BuildCallbackUrl("apple"),
                },
            });
        });

        admin.MapPut("/sign-in-providers/apple", async (AppleSettingsRequest request, HttpContext http, AppleSignInStore apple, LearnerDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            var current = await apple.GetAsync(ct);
            var key = string.IsNullOrWhiteSpace(request.PrivateKey) ? current.PrivateKey : request.PrivateKey.Trim();
            if (key is not null)
            {
                try
                {
                    using var ecdsa = System.Security.Cryptography.ECDsa.Create();
                    ecdsa.ImportFromPem(key);
                }
                catch (Exception ex) when (ex is ArgumentException or System.Security.Cryptography.CryptographicException)
                {
                    throw ApiException.Validation("apple_key_invalid", "That is not a valid Apple private key. Paste the whole .p8 file, including the BEGIN and END lines.");
                }
            }

            await apple.SaveAsync(
                new AppleSignInSettings(request.Enabled, request.ClientId?.Trim(), request.TeamId?.Trim(), request.KeyId?.Trim(), key),
                CurrentUserName(http),
                ct);

            // The audit row names the setting only, never the key.
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid().ToString("N"),
                ActorId = CurrentUserId(http),
                ActorName = CurrentUserName(http),
                Action = "auth.apple_settings_saved",
                ResourceType = "SignInProvider",
                ResourceId = "apple",
                Details = System.Text.Json.JsonSerializer.Serialize(new { request.Enabled, request.ClientId, request.TeamId, request.KeyId, keyChanged = !string.IsNullOrWhiteSpace(request.PrivateKey) }),
                OccurredAt = clock.GetUtcNow(),
            });
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).WithAdminWrite("AdminSystemAdmin");

        admin.MapGet("/{id}", async (string id, CandidateDirectoryService directory, CancellationToken ct) =>
        {
            var candidate = await directory.GetCandidateAsync(id, ct);
            return candidate is null ? Results.NotFound() : Results.Ok(candidate);
        });

        return app;
    }
}

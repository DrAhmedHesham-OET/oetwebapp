using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using OetLearner.Api.Services;
using OetLearner.Api.Services.FreePractice;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// One-time 600-credit Free Practice Trial (owner specification of 8 Dec 2026, docs/FREE-TRIAL-600-CREDITS-2026-12-08.md).
/// Learner: the wallet, the claim, the curated Free Practice Centre and the upgrade click. Public: the offer banner for the website and the ads
/// landing page (no account data). Admin (Marketing > Free practice campaign > One-time trial): mode switch, review queue and its audited
/// actions, the curated catalogue, analytics, legacy reconciliation and the export. The server decides every credit; pages only carry choices.
/// </summary>
public static class FreeTrialEndpoints
{
    public sealed record ClaimRequest(string? Fingerprint);

    public sealed record UpgradeClickRequest(string? Source);

    public static IEndpointRouteBuilder MapFreeTrialEndpoints(this IEndpointRouteBuilder app)
    {
        var learner = app.MapGroup("/v1/free-trial")
            .RequireAuthorization("LearnerOnly");

        learner.MapGet("/", async (HttpContext http, IFreeTrialService service, CancellationToken ct)
                => Results.Ok(await service.GetStatusAsync(UserId(http), null, claim: false, ct)))
            .RequireRateLimiting("PerUser");

        // Claims the trial once (idempotent) and re-checks a transient refusal (email now verified, VPN turned off: "Check Connection Again").
        learner.MapPost("/claim", async (HttpContext http, ClaimRequest? request, IFreeTrialService service, CancellationToken ct) =>
            {
                var device = http.Request.Headers["X-OET-Device-Id"].ToString().Trim();
                var fingerprint = request?.Fingerprint?.Trim();
                var signals = new FreeTrialSignals(
                    http.Connection.RemoteIpAddress?.ToString(),
                    string.IsNullOrEmpty(device) ? null : device[..Math.Min(device.Length, 200)],
                    string.IsNullOrEmpty(fingerprint) ? null : fingerprint[..Math.Min(fingerprint.Length, 200)]);
                return Results.Ok(await service.GetStatusAsync(UserId(http), signals, claim: true, ct));
            })
            .RequireRateLimiting("PerUserWrite");

        learner.MapGet("/catalog", async (HttpContext http, IFreeTrialService service, CancellationToken ct)
                => Results.Ok(await service.GetCatalogAsync(UserId(http), ct)))
            .RequireRateLimiting("PerUser");

        learner.MapPost("/upgrade-click", async (HttpContext http, UpgradeClickRequest? request, IFreeTrialService service, CancellationToken ct) =>
            {
                await service.RecordUpgradeClickAsync(UserId(http), request?.Source, ct);
                return Results.Ok(new { url = Tunables.FreeTrialUpgradeUrl.Value });
            })
            .RequireRateLimiting("PerUserWrite");

        // Public offer for the website and the ads landing page: whether the trial is live and what it gives. No account data.
        app.MapGet("/v1/public/free-trial/offer", () =>
            {
                var live = FreeTrialMode.IsOneTimeNow && Tunables.FreeTrialPublicBanner.Value;
                return Results.Ok(new
                {
                    live,
                    credits = Tunables.FreeTrialAllocation.Value,
                    costs = FreeTrialMode.Skills.Select(s => new { skill = s, label = FreeTrialMode.Label(s), cost = FreeTrialMode.CostOf(s) }),
                    headline = $"Start with {Tunables.FreeTrialAllocation.Value} free practice credits",
                    text = "Create your free account, verify your email and try a full Listening or Reading test, a Writing assessment or a Live Virtual Patient Speaking card.",
                    signUpUrl = "https://app.oetwithdrhesham.co.uk/register",
                });
            })
            .AllowAnonymous()
            .RequireRateLimiting("PerUser");

        var admin = app.MapGroup("/v1/admin/free-practice/trial")
            .RequireAuthorization("AdminOnly")
            .RequireRateLimiting("PerUser");

        admin.MapGet("/", async (FreeTrialAdminService service, CancellationToken ct) => Results.Ok(await service.GetOverviewAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapGet("/analytics", async (int? days, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.GetAnalyticsAsync(days ?? 30, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapGet("/reconciliation", async (FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.GetLegacyReconciliationAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPost("/reconciliation/apply", async (HttpContext http, FreeTrialReviewAction request, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.ApplyReconciliationAsync(request, Actor(http), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapPut("/mode", async (HttpContext http, FreeTrialModeRequest request, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.SetModeAsync(request, Actor(http), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapGet("/accounts", async (string? status, string? reason, string? search, int? skip, int? take, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.ListAccountsAsync(status, reason, search, skip ?? 0, take ?? 50, ct)))
            .WithAdminRead("AdminBillingRead");

        // CSV or Excel (format=xlsx), returned as JSON (base64) so the admin page downloads it with its own session.
        admin.MapGet("/accounts/export", async (string? status, string? reason, string? search, string? format, FreeTrialAdminService service, CancellationToken ct) =>
            {
                var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmm", System.Globalization.CultureInfo.InvariantCulture);
                if (string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase))
                {
                    var workbook = await service.ExportXlsxAsync(status, reason, search, ct);
                    return Results.Ok(new
                    {
                        fileName = $"free-trial-accounts-{stamp}.xlsx",
                        mime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                        contentBase64 = Convert.ToBase64String(workbook),
                    });
                }
                var csv = await service.ExportCsvAsync(status, reason, search, ct);
                return Results.Ok(new
                {
                    fileName = $"free-trial-accounts-{stamp}.csv",
                    mime = "text/csv;charset=utf-8",
                    contentBase64 = Convert.ToBase64String(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray()),
                });
            })
            .WithAdminRead("AdminBillingRead");

        admin.MapGet("/accounts/detail", async ([FromQuery] string query, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.GetAccountAsync(query, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPost("/accounts/{userId}/approve", async (HttpContext http, string userId, FreeTrialReviewAction request, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.ApproveAsync(userId, request, Actor(http), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapPost("/accounts/{userId}/deny", async (HttpContext http, string userId, FreeTrialReviewAction request, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.DenyAsync(userId, request, Actor(http), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapPost("/accounts/{userId}/links", async (HttpContext http, string userId, FreeTrialLinkRequest request, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.LinkAsync(userId, request, Actor(http), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapDelete("/accounts/{userId}/links/{otherUserId}", async (HttpContext http, string userId, string otherUserId, string? reason,
                FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.UnlinkAsync(userId, otherUserId, reason, Actor(http), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapPost("/accounts/{userId}/adjust", async (HttpContext http, string userId, FreeTrialAdjustRequest request, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.AdjustAsync(userId, request, Actor(http), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapGet("/content", async (string? skill, string? professionId, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.ListContentAsync(skill, professionId, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapGet("/content/search", async (string skill, string? professionId, string? q, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.SearchContentAsync(skill, professionId, q, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPost("/content", async (HttpContext http, FreeTrialContentAdd request, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.AddContentAsync(request, Actor(http), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapPatch("/content/{id}", async (HttpContext http, string id, FreeTrialContentEdit request, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.UpdateContentAsync(id, request, Actor(http), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapDelete("/content/{id}", async (HttpContext http, string id, FreeTrialAdminService service, CancellationToken ct) =>
            {
                await service.DeleteContentAsync(id, Actor(http), ct);
                return Results.Ok(new { removed = id });
            })
            .WithAdminWrite("AdminSystemAdmin");

        return app;
    }

    private static string UserId(HttpContext http)
        => http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw new InvalidOperationException("Authenticated user id is required.");

    private static FreePracticeActor Actor(HttpContext http)
        => new(
            http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw new InvalidOperationException("Authenticated admin id is required."),
            http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin");
}

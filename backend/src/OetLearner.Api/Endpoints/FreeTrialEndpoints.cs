using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Security;
using OetLearner.Api.Services;
using OetLearner.Api.Services.FreePractice;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// One-time 600-credit Free Practice Trial (owner specification of 8 Dec 2026, docs/FREE-TRIAL-600-CREDITS-2026-12-08.md).
/// Learner: the wallet, the claim, the curated Free Practice Centre and the upgrade click. Public: the offer banner for the website and the ads
/// landing page (no account data). Admin (Marketing > Free practice campaign > One-time trial): the master switch and schedule, the eligibility
/// policy, overrides, accounts and their audited actions, bulk audience actions, the curated catalogue, analytics, the audit trail and the export. The server decides every credit; pages only carry choices.
/// </summary>
public static class FreeTrialEndpoints
{
    public sealed record ClaimRequest(string? Fingerprint);

    public sealed record UpgradeClickRequest(string? Source);

    public sealed record IpCheckRequest(string? Ip, string? Drill);

    /// <summary>
    /// Records one failed claim security check as a redacted <c>claim_check_{code}</c> event. <c>missing_token</c> is skipped: the page's first,
    /// tokenless request is the intended way of asking whether a check is needed, not a failure. Never blocks or changes the refusal.
    /// </summary>
    private static async Task RecordClaimCheckFailureAsync(LearnerDbContext db, string userId, TurnstileResult check, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(check.Code) || check.Code == "missing_token") return;
        try
        {
            FreeTrialService.AddEvent(db, userId, $"claim_check_{check.Code}", check.ProviderCodes, null, null, DateTimeOffset.UtcNow);
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Diagnostics only: a failed write must never change what the learner is told.
        }
    }

    public static IEndpointRouteBuilder MapFreeTrialEndpoints(this IEndpointRouteBuilder app)
    {
        var learner = app.MapGroup("/v1/free-trial")
            .RequireAuthorization("LearnerOnly");

        learner.MapGet("/", async (HttpContext http, IFreeTrialService service, CancellationToken ct)
                => Results.Ok(await service.GetStatusAsync(UserId(http), null, claim: false, ct)))
            .RequireRateLimiting("PerUser");

        // Claims the trial once (idempotent) and re-checks a transient refusal (email now verified, VPN turned off: "Check Connection Again").
        learner.MapPost("/claim", async (HttpContext http, ClaimRequest? request, IFreeTrialService service, ITurnstileVerifier turnstile, LearnerDbContext db, CancellationToken ct) =>
            {
                // Owner brief 10 Dec 2026: a NEW claim needs a verified Turnstile token (checked here on the server, never trusted from the page).
                // A wallet that is already granted is only re-read, so a returning learner is never challenged again; no credits are granted
                // when the check cannot be made.
                var claimant = UserId(http);
                if (!await db.FreeTrialAccounts.AsNoTracking().AnyAsync(a => a.UserId == claimant && a.Status == FreeTrialStatuses.Granted, ct))
                {
                    var check = await turnstile.VerifyAsync(TurnstileSurfaces.TrialClaim, http.Request.Headers[TurnstileEndpointFilter.HeaderName].ToString(),
                        "trial-claim", http.Connection.RemoteIpAddress?.ToString(), ct);
                    if (!check.Passed)
                    {
                        // Incident repair 11 Dec 2026: keep a redacted record of WHY a claim's security check failed (a code and the provider's own
                        // error codes; never the token, a key or an address), so the failed-claim reasons can be counted on the admin analytics.
                        await RecordClaimCheckFailureAsync(db, claimant, check, ct);
                        throw TurnstileEndpointFilter.Refusal(check.Code);
                    }
                }
                var device = http.Request.Headers["X-OET-Device-Id"].ToString().Trim();
                var fingerprint = request?.Fingerprint?.Trim();
                var signals = new FreeTrialSignals(
                    http.Connection.RemoteIpAddress?.ToString(),
                    string.IsNullOrEmpty(device) ? null : device[..Math.Min(device.Length, 200)],
                    string.IsNullOrEmpty(fingerprint) ? null : fingerprint[..Math.Min(fingerprint.Length, 200)],
                    FreeTrialService.ServerDeviceId(http),
                    ClaimVerified: true);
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
            .RequireRateLimiting("PerUser")
            // The marketing website (another origin) reads this from the visitor's browser: same public data for everyone, GET only, no credentials.
            .AllowPublicWebsiteRead(app);

        var admin = app.MapGroup("/v1/admin/free-practice/trial")
            .RequireAuthorization("AdminOnly")
            .RequireRateLimiting("PerUser");

        admin.MapGet("/", async (FreeTrialAdminService service, CancellationToken ct) => Results.Ok(await service.GetOverviewAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapGet("/analytics", async (int? days, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.GetAnalyticsAsync(days ?? 30, ct)))
            .WithAdminRead("AdminBillingRead");

        // Cost and spend-cap monitoring: counted spend by day and month, outstanding reservations, grants, per-skill consumption, refund rate and cap alerts.
        admin.MapGet("/costs", async (FreeTrialAdminService service, CancellationToken ct) => Results.Ok(await service.GetCostsAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapGet("/reconciliation", async (FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.GetLegacyReconciliationAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPost("/reconciliation/apply", async (HttpContext http, FreeTrialReviewAction request, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.ApplyReconciliationAsync(request, Actor(http), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // Master switch, mode (off / weekly / one-time), dates and allocation: one audited control. Starting the trial needs readiness and a typed confirmation.
        admin.MapPut("/control", async (HttpContext http, FreeTrialControlRequest request, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.SetControlAsync(request, Actor(http), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapGet("/readiness", async (FreeTrialAdminService service, CancellationToken ct) => Results.Ok(await service.GetReadinessAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        // On-demand proof (admin click only, never CI or a schedule): invented learners through the real rules, then read-only audits of the live tables.
        admin.MapPost("/self-check", async (FreeTrialAdminService service, CancellationToken ct) => Results.Ok(await service.RunSelfCheckAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        // Owner brief 10 Dec 2026 (ProxyCheck acceptance): an on-demand, admin-only lookup of ONE public address through the real provider adapter and
        // parser, or a failure drill (a deliberately wrong key, a 1 ms deadline). It spends at most one lookup of the free allowance per click, never
        // runs on a schedule or in CI, never touches the saved key, the cache or any learner, and answers only the verdict (the address is masked).
        admin.MapPost("/ip-check", async (IpCheckRequest request, ProxycheckIpIntelligenceService proxycheck, CancellationToken ct) =>
            {
                if (!IpinfoIpIntelligenceService.TryNormalizePublicIp(request.Ip, out var ip))
                    throw ApiException.Validation("ip_not_public", "Give one public IPv4 or IPv6 address.");
                var drill = request.Drill?.Trim().ToLowerInvariant();
                var outcome = string.IsNullOrEmpty(drill) ? await proxycheck.CheckAsync(ip, ct) : await proxycheck.DrillAsync(ip, drill, ct);
                var intel = outcome.Intel;
                var masked = ip.Contains(':') ? ip[..Math.Max(0, ip.LastIndexOf(':'))] + ":*" : ip[..ip.LastIndexOf('.')] + ".*";
                return Results.Ok(new
                {
                    address = masked,
                    drill,
                    verified = outcome.Verified,
                    failureCode = outcome.FailureCode,
                    anonymizer = intel?.IsAnonymizer,
                    tor = intel?.IsTor,
                    vpn = intel?.IsVpn,
                    proxy = intel?.IsProxy,
                    datacenter = intel?.IsDatacenter,
                    risk = intel?.Risk,
                    confidence = intel?.Confidence,
                    wouldRefuseTrial = outcome.Verified ? intel?.IsAnonymizer == true : Tunables.FreeTrialVpnFailClosed.Value,
                });
            })
            .WithAdminWrite("AdminSystemAdmin");

        // Closeout 11 Dec 2026 (Turnstile root cause): an on-demand, admin-only diagnostic. It sends Cloudflare one deliberately invalid token with the
        // saved secret and reports what Cloudflare answered (secret accepted / rejected / provider error / unreachable), plus the effective switches.
        // It grants nothing, writes nothing, never runs on a schedule or in CI, and never returns a key or a token.
        admin.MapPost("/turnstile-check", async (ITurnstileVerifier turnstile, CancellationToken ct) =>
            {
                var probe = await turnstile.ProbeAsync(ct);
                return Results.Ok(new
                {
                    probe,
                    effective = new
                    {
                        enforced = Tunables.TurnstileEnforced.Value,
                        signUp = Tunables.TurnstileOnSignUp.Value,
                        signIn = Tunables.TurnstileOnSignIn.Value,
                        trialClaim = Tunables.TurnstileOnTrialClaim.Value,
                        adsGuest = Tunables.TurnstileOnAdsGuest.Value,
                        signUpFailOpen = Tunables.TurnstileSignUpFailOpen.Value,
                        verifyAttempts = Tunables.TurnstileVerifyAttempts.Value,
                        allowedHostnames = Tunables.TurnstileAllowedHostnames.Value,
                    },
                });
            })
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapGet("/device-protection", async (FreeTrialAdminService service, CancellationToken ct) => Results.Ok(await service.GetDeviceProtectionAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        // Eligibility policy: read, preview the counts (writes nothing), save as a new version.
        admin.MapGet("/policy", async (FreeTrialAdminService service, CancellationToken ct) => Results.Ok(await service.GetPolicyAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPost("/policy/preview", async (FreeTrialPolicyPreviewRequest request, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.PreviewPolicyAsync(request.Policy, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPut("/policy", async (HttpContext http, FreeTrialPolicySaveRequest request, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.SavePolicyAsync(request, Actor(http), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // Individual email overrides (deny wins; an allow never bypasses the protections).
        admin.MapGet("/overrides", async (string? action, string? search, int? skip, int? take, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.ListOverridesAsync(action, search, skip ?? 0, take ?? 50, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPost("/overrides/preview", async (FreeTrialOverrideBulkRequest request, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.PreviewOverridesAsync(request.Emails, request.Action, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPost("/overrides/apply", async (HttpContext http, FreeTrialOverrideBulkRequest request, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.ApplyOverridesAsync(request, Actor(http), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapDelete("/overrides/{id}", async (HttpContext http, string id, string? reason, FreeTrialAdminService service, CancellationToken ct) =>
            {
                await service.RemoveOverrideAsync(id, reason, Actor(http), ct);
                return Results.Ok(new { removed = id });
            })
            .WithAdminWrite("AdminSystemAdmin");

        // Bulk audience actions: preview first (counts only), then apply the same audience.
        admin.MapPost("/bulk/preview", async (FreeTrialBulkRequest request, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.PreviewBulkAsync(request, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapPost("/bulk/apply", async (HttpContext http, FreeTrialBulkRequest request, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.ApplyBulkAsync(request, Actor(http), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // Who changed what and when (control, policy, overrides, grants, adjustments, bulk actions, tunables).
        admin.MapGet("/audit", async (string? search, string? action, int? skip, int? take, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.ListAuditAsync(search, action, skip ?? 0, take ?? 50, ct)))
            .WithAdminRead("AdminBillingRead");

        admin.MapGet("/audit/export", async (string? search, string? action, FreeTrialAdminService service, CancellationToken ct) =>
            {
                var csv = await service.ExportAuditCsvAsync(search, action, ct);
                var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmm", System.Globalization.CultureInfo.InvariantCulture);
                return Results.Ok(new
                {
                    fileName = $"free-trial-audit-{stamp}.csv",
                    mime = "text/csv;charset=utf-8",
                    contentBase64 = Convert.ToBase64String(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray()),
                });
            })
            .WithAdminRead("AdminBillingRead");

        admin.MapGet("/accounts", async (string? status, string? reason, string? search, string? grantSource, int? skip, int? take, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.ListAccountsAsync(status, reason, search, grantSource, skip ?? 0, take ?? 50, ct)))
            .WithAdminRead("AdminBillingRead");

        // CSV or Excel (format=xlsx), returned as JSON (base64) so the admin page downloads it with its own session.
        admin.MapGet("/accounts/export", async (string? status, string? reason, string? search, string? grantSource, string? format, FreeTrialAdminService service, CancellationToken ct) =>
            {
                var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmm", System.Globalization.CultureInfo.InvariantCulture);
                if (string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase))
                {
                    var workbook = await service.ExportXlsxAsync(status, reason, search, grantSource, ct);
                    return Results.Ok(new
                    {
                        fileName = $"free-trial-accounts-{stamp}.xlsx",
                        mime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                        contentBase64 = Convert.ToBase64String(workbook),
                    });
                }
                var csv = await service.ExportCsvAsync(status, reason, search, grantSource, ct);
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

        // Enable (allow), disable (deny) or clear one account's override; grant the first allocation now; clear a false device match.
        admin.MapPost("/accounts/{userId}/override", async (HttpContext http, string userId, FreeTrialAccountActionRequest request, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.SetAccountOverrideAsync(userId, request, Actor(http), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapPost("/accounts/{userId}/grant", async (HttpContext http, string userId, FreeTrialReviewAction request, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.GrantAccountAsync(userId, request, Actor(http), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapPost("/accounts/{userId}/clear-device", async (HttpContext http, string userId, FreeTrialReviewAction request, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.ClearDeviceMatchAsync(userId, request, Actor(http), ct)))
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

        // Sets or clears one granted wallet's expiry (audited, reason required); the balance and ledger are never touched.
        admin.MapPost("/accounts/{userId}/expiry", async (HttpContext http, string userId, FreeTrialExpiryRequest request, FreeTrialAdminService service, CancellationToken ct)
                => Results.Ok(await service.SetExpiryAsync(userId, request, Actor(http), ct)))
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

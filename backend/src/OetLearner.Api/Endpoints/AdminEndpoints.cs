using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Security;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.Conversation.Tts;

namespace OetLearner.Api.Endpoints;

public static class AdminEndpoints
{
    public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/v1/admin")
            .RequireAuthorization("AdminOnly")
            .RequireRateLimiting("PerUser");

        // ── Runtime infrastructure settings (Email/Stripe/Sentry/Backup/OAuth/Push) ──
        admin.MapAdminRuntimeSettings();

        // ── Every other backend tunable (Admin > Settings > All backend tunables) ──
        admin.MapAdminTunables();

        // ── AI Command Centre (spec v2.1, 12 Nov 2026): registry, bundles, jobs, ledger, assets, approvals, audit ──
        admin.MapAiCommandCentre();

        // ── Dashboard (any admin) ──────────────────────────────
        admin.MapGet("/dashboard", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetDashboardSummaryAsync(ct)));

        // Route groups by capability; each file owns its routes (docs/admin-redesign/ADMIN-STRUCTURE.md).
        admin.MapAdminPeopleAccess();
        admin.MapAdminBillingOps();
        admin.MapAdminContentCatalog();
        admin.MapAdminModuleAuthoring();
        admin.MapAdminConversation();
        admin.MapAdminPlatformOps();

        return app;
    }

    internal static bool IsLaunchApproved(string? value)
        => string.Equals(value?.Trim(), "approved", StringComparison.OrdinalIgnoreCase)
           || string.Equals(value?.Trim(), "complete", StringComparison.OrdinalIgnoreCase);

}

public record AdminCommunityPinRequest(bool IsPinned);
public record AdminCommunityLockRequest(bool IsLocked);
public record AdminRoleCreateRequest(string Name, string Description, string[] Permissions);
public record AdminRoleUpdateRequest(string Name, string Description, string[] Permissions);

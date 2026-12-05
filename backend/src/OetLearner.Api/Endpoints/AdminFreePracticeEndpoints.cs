using System.Security.Claims;
using OetLearner.Api.Services;
using OetLearner.Api.Services.FreePractice;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Admin > Marketing > Free practice campaign (briefs of 10 and 11 Nov 2026): the single control surface for every free-practice
/// campaign. Reads need billing-read; every write needs a system administrator, a stated confirmation and is audited. The server
/// decides everything (who is covered, the weighted cost, the timing); the page only carries the admin's choices.
/// No route here sends an email or a notification.
/// </summary>
public static class AdminFreePracticeEndpoints
{
    public sealed record PreviewActivationRequest(bool StartNow);

    public sealed record ConfirmRequest(bool Confirm);

    public sealed record PolicyPreviewRequest(int Allowance, string? Period, string? Cohort);

    public sealed record RollbackRequest(int ToVersion, string? Reason, bool Confirm);

    public static IEndpointRouteBuilder MapAdminFreePracticeEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/free-practice")
            .RequireAuthorization("AdminOnly")
            .RequireRateLimiting("PerUser");

        // Read-only: every campaign with its state, audience and policy, plus the canonical rate card and the allowed ranges.
        group.MapGet("/", async (IFreePracticeService service, CancellationToken ct)
            => Results.Ok(await service.GetOverviewAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        // Read-only: one campaign with its policy versions, waves, diagnostics, commercial figures and audit trail.
        group.MapGet("/campaigns/{campaignId}", async (string campaignId, IFreePracticeService service, CancellationToken ct)
            => Results.Ok(await service.GetCampaignAsync(campaignId, ct)))
            .WithAdminRead("AdminBillingRead");

        group.MapGet("/campaigns/{campaignId}/ledger", async (string campaignId, IFreePracticeService service, CancellationToken ct)
            => Results.Ok(await service.GetLedgerReportAsync(campaignId, ct)))
            .WithAdminRead("AdminBillingRead");

        // Sanitised campaign-level CSV (no account, no assessment content). Returned as JSON so the page can save it with its own session.
        group.MapGet("/campaigns/{campaignId}/export", async (string campaignId, IFreePracticeService service, CancellationToken ct) =>
        {
            var csv = await service.ExportCsvAsync(campaignId, ct);
            return Results.Ok(new { fileName = $"free-practice-{campaignId}-{DateTime.UtcNow:yyyyMMdd}.csv", csv });
        }).WithAdminRead("AdminBillingRead");

        // Read-only per-account support audit: the account's windows and ledger. A candidate never sees any of it.
        group.MapGet("/accounts", async (string query, IFreePracticeService service, CancellationToken ct)
            => Results.Ok(await service.GetAccountAuditAsync(query, ct)))
            .WithAdminRead("AdminBillingRead");

        // Read-only (5 Dec 2026): which packages count as paid training, and which learners the rule keeps out of the campaign now, with the reason.
        group.MapGet("/paid-training", async (string? search, int? skip, int? take, IFreePracticeService service, CancellationToken ct)
            => Results.Ok(await service.GetPaidTrainingAsync(search, skip ?? 0, take ?? 50, ct)))
            .WithAdminRead("AdminBillingRead");

        // On-demand proof (admin click only, never CI or a schedule): the briefs' examples through the real rules, plus read-only
        // audits of the live tables. Writes nothing.
        group.MapPost("/self-check", async (IFreePracticeService service, CancellationToken ct)
            => Results.Ok(await service.RunSelfCheckAsync(ct)))
            .WithAdminRead("AdminBillingRead");

        group.MapPost("/campaigns", async (HttpContext http, FreePracticeCampaignCreate request,
            IFreePracticeService service, CancellationToken ct)
            => Results.Ok(await service.CreateCampaignAsync(request, http.Actor(), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        group.MapPut("/campaigns/{campaignId}", async (HttpContext http, string campaignId, FreePracticeCampaignEdit request,
            IFreePracticeService service, CancellationToken ct)
            => Results.Ok(await service.UpdateCampaignAsync(campaignId, request, http.Actor(), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // Review before activation: who it covers, from when, and what changes at once. Writes nothing.
        group.MapPost("/campaigns/{campaignId}/preview", async (string campaignId, PreviewActivationRequest request,
            IFreePracticeService service, CancellationToken ct)
            => Results.Ok(await service.PreviewActivationAsync(campaignId, request.StartNow, ct)))
            .WithAdminRead("AdminBillingRead");

        group.MapPost("/campaigns/{campaignId}/activate", async (HttpContext http, string campaignId, FreePracticeActivateRequest request,
            IFreePracticeService service, CancellationToken ct)
            => Results.Ok(await service.ActivateAsync(campaignId, request, http.Actor(), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        group.MapPost("/campaigns/{campaignId}/pause", async (HttpContext http, string campaignId, ConfirmRequest request,
            IFreePracticeService service, CancellationToken ct)
            => Results.Ok(await service.PauseAsync(campaignId, request.Confirm, http.Actor(), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        group.MapPost("/campaigns/{campaignId}/resume", async (HttpContext http, string campaignId, ConfirmRequest request,
            IFreePracticeService service, CancellationToken ct)
            => Results.Ok(await service.ResumeAsync(campaignId, request.Confirm, http.Actor(), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        group.MapPost("/campaigns/{campaignId}/end", async (HttpContext http, string campaignId, ConfirmRequest request,
            IFreePracticeService service, CancellationToken ct)
            => Results.Ok(await service.EndAsync(campaignId, request.Confirm, http.Actor(), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // Allowance and window edits (a day, a week or a month; the default policy or one cohort's own): previewed (old/new, effective time,
        // what happens to open windows), then saved as a new immutable version. No OFF/ON is ever needed, and no open window is re-priced or revoked.
        group.MapPost("/campaigns/{campaignId}/policy/preview", async (string campaignId, PolicyPreviewRequest request,
            IFreePracticeService service, CancellationToken ct)
            => Results.Ok(await service.PreviewPolicyAsync(campaignId, request.Allowance, request.Period, request.Cohort, ct)))
            .WithAdminRead("AdminBillingRead");

        group.MapPut("/campaigns/{campaignId}/policy", async (HttpContext http, string campaignId, FreePracticePolicyEdit request,
            IFreePracticeService service, CancellationToken ct)
            => Results.Ok(await service.UpdatePolicyAsync(campaignId, request, http.Actor(), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        group.MapPost("/campaigns/{campaignId}/policy/rollback", async (HttpContext http, string campaignId, RollbackRequest request,
            IFreePracticeService service, CancellationToken ct)
            => Results.Ok(await service.RollbackPolicyAsync(campaignId, request.ToVersion, request.Reason, request.Confirm, http.Actor(), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // Removes New registrations' or Existing learners' own policy: that cohort uses the campaign default from its next window.
        group.MapPost("/campaigns/{campaignId}/policy/remove", async (HttpContext http, string campaignId, FreePracticePolicyRemove request,
            IFreePracticeService service, CancellationToken ct)
            => Results.Ok(await service.RemoveCohortPolicyAsync(campaignId, request, http.Actor(), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // Per-account exclusion: block one learner (by email or account id) from THIS campaign's free allowance only, and lift the block later.
        // Applies at once to new usage; paid access, past usage and the account itself are untouched. The list is part of the campaign detail.
        group.MapPost("/campaigns/{campaignId}/exclusions", async (HttpContext http, string campaignId, FreePracticeExclusionAdd request,
            IFreePracticeService service, CancellationToken ct)
            => Results.Ok(await service.AddExclusionAsync(campaignId, request, http.Actor(), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        group.MapDelete("/campaigns/{campaignId}/exclusions/{userId}", async (HttpContext http, string campaignId, string userId,
            IFreePracticeService service, CancellationToken ct)
            => Results.Ok(await service.RemoveExclusionAsync(campaignId, userId, http.Actor(), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        return app;
    }

    private static FreePracticeActor Actor(this HttpContext httpContext)
        => new(
            httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("Authenticated admin id is required."),
            httpContext.User.FindFirstValue(ClaimTypes.Name) ?? "Admin");
}

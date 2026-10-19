using System.Security.Claims;
using System.Text.Json;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Companion;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Operator surface for the canonical Sami brand profile (owner order D-016): the one admin-editable place every approved
/// fact about OET with Dr Ahmed Hesham lives. An edit is live on Sami's next answer (it reads through the
/// <c>companion_brand_profile</c> tool), with no prompt change, reindex or deploy. Authorisation matches the other
/// companion admin endpoints (<c>AdminAiConfig</c>); every save records an <see cref="AuditEvent"/>.
/// </summary>
public static class CompanionBrandProfileAdminEndpoints
{
    public static IEndpointRouteBuilder MapCompanionBrandProfileAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/companion/brand-profile")
            .RequireAuthorization("AdminAiConfig")
            .RequireRateLimiting("PerUser");

        group.MapGet("/", async (ICompanionBrandProfileService profiles, CancellationToken ct) =>
        {
            var snapshot = await profiles.GetAsync(ct);
            return Results.Ok(ToResponse(snapshot));
        });

        group.MapPut("/", async (
            BrandProfileSaveRequest request,
            HttpContext http,
            ICompanionBrandProfileService profiles,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            if (request?.Document is null)
            {
                return new ApiErrorResult(400, "profile_required", "A profile document is required.");
            }

            var unknown = request.Document.Sections.Keys.FirstOrDefault(k => !BrandProfileSections.IsKnown(k));
            if (unknown is not null)
            {
                return new ApiErrorResult(400, "unknown_section", $"Unknown section \"{unknown}\".");
            }

            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("Authenticated admin id is required.");

            var saved = await profiles.SaveAsync(request.Document, request.ExpectedRevision, adminId, ct);
            if (saved is null)
            {
                return new ApiErrorResult(
                    409, "revision_conflict",
                    "The brand profile changed since you opened it. Reload it and apply your edit again.");
            }

            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"AUD-{Guid.NewGuid():N}",
                OccurredAt = DateTimeOffset.UtcNow,
                ActorId = adminId,
                ActorAuthAccountId = adminId,
                ActorName = http.User.Identity?.Name ?? adminId,
                Action = "CompanionBrandProfileUpdated",
                ResourceType = "CompanionBrandProfile",
                ResourceId = CompanionBrandProfile.DefaultId,
                Details = JsonSerializer.Serialize(new
                {
                    revision = saved.Revision,
                    filledSections = saved.Document.Sections.Count(s => !string.IsNullOrWhiteSpace(s.Value.En) || !string.IsNullOrWhiteSpace(s.Value.Ar)),
                    neverClaim = saved.Document.NeverClaim.Count,
                }),
            });
            await db.SaveChangesAsync(ct);

            return Results.Ok(ToResponse(saved));
        });

        return app;
    }

    private static object ToResponse(BrandProfileSnapshot snapshot) => new
    {
        revision = snapshot.Revision,
        isDefault = snapshot.IsDefault,
        updatedAt = snapshot.UpdatedAt,
        updatedByAdminId = snapshot.UpdatedByAdminId,
        sections = BrandProfileSections.All.Select(s =>
        {
            snapshot.Document.Sections.TryGetValue(s.Key, out var field);
            return new { key = s.Key, label = s.Label, hint = s.Hint, en = field?.En ?? string.Empty, ar = field?.Ar ?? string.Empty };
        }).ToList(),
        neverClaim = snapshot.Document.NeverClaim,
        builtInNeverClaim = BrandProfileDefaults.BuiltInNeverClaim,
    };
}

/// <summary>Save request: the whole document plus the revision the editor read (0 when nothing was ever saved).</summary>
public sealed record BrandProfileSaveRequest(BrandProfileDocument Document, int ExpectedRevision);

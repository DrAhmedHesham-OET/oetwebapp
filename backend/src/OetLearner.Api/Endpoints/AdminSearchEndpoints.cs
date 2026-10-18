using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Security;
using OetLearner.Api.Services;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Backs the admin Ctrl/Cmd+K palette: one box that also finds people (learners, tutors) and content
/// papers, not only pages. Read-only. Each kind is returned only when the caller holds that kind's own
/// read permission (users:read for people, content:read for papers; system_admin satisfies both), so the
/// palette can never show a record the caller could not open from its own page.
/// </summary>
public static class AdminSearchEndpoints
{
    private const int MinQueryLength = 2;
    private const int MaxQueryLength = 80;
    private const int MaxPerKind = 8;

    public static IEndpointRouteBuilder MapAdminSearchEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/search")
            .RequireAuthorization("AdminOnly")
            .RequireRateLimiting("PerUser");

        group.MapGet("/", async (HttpContext http, LearnerDbContext db, string? q, CancellationToken ct) =>
        {
            var term = (q ?? string.Empty).Trim();
            if (term.Length < MinQueryLength)
            {
                return Results.Ok(new AdminSearchResponse(term, [], []));
            }

            if (term.Length > MaxQueryLength)
            {
                term = term[..MaxQueryLength];
            }

            var granted = http.User.FindFirstValue(AuthTokenService.AdminPermissionsClaimType);
            var canSeeUsers = AdminPermissionEvaluator.HasAny(granted, AdminPermissions.UsersRead, AdminPermissions.SystemAdmin);
            var canSeePapers = AdminPermissionEvaluator.HasAny(granted, AdminPermissions.ContentRead, AdminPermissions.SystemAdmin);

            // LIKE wildcards in the typed text are literal characters, not patterns.
            var pattern = "%" + term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

            var users = new List<AdminSearchUser>();
            if (canSeeUsers)
            {
                var learners = await db.Users.AsNoTracking()
                    .Where(u => EF.Functions.ILike(u.Email, pattern, "\\") || EF.Functions.ILike(u.DisplayName, pattern, "\\"))
                    .OrderBy(u => u.DisplayName)
                    .Take(MaxPerKind)
                    .Select(u => new AdminSearchUser(u.Id, u.DisplayName, u.Email, u.Role))
                    .ToListAsync(ct);
                var tutors = await db.ExpertUsers.AsNoTracking()
                    .Where(e => EF.Functions.ILike(e.Email, pattern, "\\") || EF.Functions.ILike(e.DisplayName, pattern, "\\"))
                    .OrderBy(e => e.DisplayName)
                    .Take(MaxPerKind)
                    .Select(e => new AdminSearchUser(e.Id, e.DisplayName, e.Email, e.Role))
                    .ToListAsync(ct);
                users.AddRange(learners.Concat(tutors).OrderBy(u => u.DisplayName, StringComparer.OrdinalIgnoreCase).Take(MaxPerKind));
            }

            var papers = new List<AdminSearchPaper>();
            if (canSeePapers)
            {
                papers = await db.ContentPapers.AsNoTracking()
                    .Where(p => EF.Functions.ILike(p.Title, pattern, "\\") || EF.Functions.ILike(p.Slug, pattern, "\\"))
                    .OrderBy(p => p.Title)
                    .Take(MaxPerKind)
                    .Select(p => new AdminSearchPaper(p.Id, p.Title, p.SubtestCode, p.Slug))
                    .ToListAsync(ct);
            }

            return Results.Ok(new AdminSearchResponse(term, users, papers));
        });

        return app;
    }
}

public sealed record AdminSearchUser(string Id, string DisplayName, string Email, string Role);

public sealed record AdminSearchPaper(string Id, string Title, string SubtestCode, string Slug);

public sealed record AdminSearchResponse(string Query, IReadOnlyList<AdminSearchUser> Users, IReadOnlyList<AdminSearchPaper> Papers);

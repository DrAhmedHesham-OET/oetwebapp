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

using static OetLearner.Api.Endpoints.AdminEndpoints;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Admin routes for people and access: users, per-user access allocation, bulk learner operations, sponsors and cohorts, permissions, permission templates and roles.
/// Moved verbatim out of AdminEndpoints.cs; routes, policies and handlers are unchanged.
/// </summary>
internal static class AdminPeopleAccessEndpoints
{
    internal static RouteGroupBuilder MapAdminPeopleAccess(this RouteGroupBuilder admin)
    {
        // ── User Ops ────────────────────────────────────────

        admin.MapGet("/users", async (AdminService service, CancellationToken ct,
            string? role, string? status, string? search, int? page, int? pageSize)
            => Results.Ok(await service.GetUserListAsync(role, status, search, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminUsersRead");

        admin.MapGet("/users/{userId}", async (string userId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetUserDetailAsync(userId, ct)))
            .WithAdminRead("AdminUsersRead");

        admin.MapPost("/users/invite", async (HttpContext http, AdminUserInviteRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.InviteUserAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminUsersWrite");

        // Manual "Add User": create a learner directly (password OR invite email).
        admin.MapPost("/users", async (HttpContext http, AdminUserCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateUserAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminUsersWrite");

        // ── Per-user access allocation (packages / add-ons / scope + master expiry) ──
        admin.MapGet("/users/{userId}/access", async (string userId,
            OetLearner.Api.Services.Billing.UserAccessAllocationService svc, CancellationToken ct)
            => Results.Ok(await svc.GetAccessAsync(userId, ct)))
            .WithAdminRead("AdminUsersRead");

        // ACC-01 (13 Nov 2026): everything the learner holds, one row per package / add-on / scholarship / Sami grant,
        // with state, end date and source, for the Access > Plan panel. Read-only; the editing model above is unchanged.
        admin.MapGet("/users/{userId}/access/overview", async (string userId, LearnerDbContext db,
            TimeProvider timeProvider, CancellationToken ct)
            => Results.Ok(await AdminUserAccessOverview.BuildAsync(db, timeProvider, userId, ct)))
            .WithAdminRead("AdminUsersRead");

        // Owner brief 28 Nov 2026: exactly what this candidate's Videos page lists right now, computed by the
        // learner service itself (package, profession and manual selection included). Read-only.
        admin.MapGet("/users/{userId}/access/videos", async (string userId,
            OetLearner.Api.Services.VideoLibrary.VideoLibraryLearnerService videos, CancellationToken ct)
            => Results.Ok(await videos.GetHomeAsync(userId, ct)))
            .WithAdminRead("AdminUsersRead");

        admin.MapGet("/users/{userId}/ai-credits", async (string userId,
            IAiPackageCreditService credits, CancellationToken ct, int? pageSize)
            => Results.Ok(await credits.GetSnapshotAsync(userId, pageSize ?? 100, ct)))
            .WithAdminRead("AdminUsersRead");

        admin.MapPost("/users/{userId}/access/packages", async (string userId, HttpContext http,
            AdminUserAccessPackageRequest request,
            OetLearner.Api.Services.Billing.UserAccessAllocationService svc, CancellationToken ct)
            => Results.Ok(await svc.GrantPackageAsync(http.AdminId(), http.AdminName(), userId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        // Admin control of exam format (5 Dec 2026): the learner's profession, current format and live packages (with what a change to
        // ?target= would do), and Change Exam Format on the existing access record. In place: no cancel, re-grant, charge or extension.
        admin.MapGet("/users/{userId}/access/exam-format", async (string userId, string? target,
            ExamFormatChangeService svc, CancellationToken ct)
            => Results.Ok(await svc.GetAsync(userId, target, ct)))
            .WithAdminRead("AdminUsersRead");

        // Management review 8 Dec 2026: read-only list of legacy Paper-Based accounts outside Medicine and Nursing, found on the server.
        admin.MapGet("/exam-format/legacy-paper-accounts", async (ExamFormatChangeService svc, CancellationToken ct)
            => Results.Ok(await svc.ListLegacyPaperAccountsAsync(ct)))
            .WithAdminRead("AdminUsersRead");

        admin.MapPost("/users/{userId}/access/exam-format", async (string userId, HttpContext http,
            AdminExamFormatChangeRequest request,
            ExamFormatChangeService svc, CancellationToken ct)
            => Results.Ok(await svc.ChangeAsync(http.AdminId(), http.AdminName(), userId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapDelete("/users/{userId}/access/packages/{subscriptionId}", async (string userId, string subscriptionId,
            HttpContext http,
            OetLearner.Api.Services.Billing.UserAccessAllocationService svc, CancellationToken ct)
            => Results.Ok(await svc.RemovePackageAsync(http.AdminId(), http.AdminName(), userId, subscriptionId, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/users/{userId}/access/packages/{subscriptionId}/primary", async (string userId, string subscriptionId,
            HttpContext http,
            OetLearner.Api.Services.Billing.UserAccessAllocationService svc, CancellationToken ct)
            => Results.Ok(await svc.SetPrimaryPackageAsync(http.AdminId(), http.AdminName(), userId, subscriptionId, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/users/{userId}/access/packages/{subscriptionId}/suspend", async (string userId, string subscriptionId,
            HttpContext http,
            OetLearner.Api.Services.Billing.UserAccessAllocationService svc, CancellationToken ct)
            => Results.Ok(await svc.SuspendPackageAsync(http.AdminId(), http.AdminName(), userId, subscriptionId, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/users/{userId}/access/packages/{subscriptionId}/restore", async (string userId, string subscriptionId,
            HttpContext http,
            OetLearner.Api.Services.Billing.UserAccessAllocationService svc, CancellationToken ct)
            => Results.Ok(await svc.RestorePackageAsync(http.AdminId(), http.AdminName(), userId, subscriptionId, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        // Absolute Start/End date override for an already-saved package (PDF date-override).
        admin.MapPut("/users/{userId}/access/packages/{subscriptionId}/dates", async (string userId, string subscriptionId,
            AdminUserAccessPackageDatesRequest request, HttpContext http,
            OetLearner.Api.Services.Billing.UserAccessAllocationService svc, CancellationToken ct)
            => Results.Ok(await svc.UpdatePackageDatesAsync(http.AdminId(), http.AdminName(), userId, subscriptionId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPost("/users/{userId}/access/addons", async (string userId, HttpContext http,
            AdminUserAccessAddonRequest request,
            OetLearner.Api.Services.Billing.UserAccessAllocationService svc, CancellationToken ct)
            => Results.Ok(await svc.GrantAddonAsync(http.AdminId(), http.AdminName(), userId, request, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapDelete("/users/{userId}/access/addons/{addonCode}", async (
            string userId,
            string addonCode,
            string? subscriptionId,
            HttpContext http,
            OetLearner.Api.Services.Billing.UserAccessAllocationService svc,
            CancellationToken ct)
            => Results.Ok(await svc.RemoveAddonAsync(
                http.AdminId(), http.AdminName(), userId, addonCode, subscriptionId, ct)))
            .WithAdminWrite("AdminBillingSubscriptionWrite");

        admin.MapPut("/users/{userId}/access/scope", async (string userId, HttpContext http,
            AdminUserAccessScopeRequest request,
            OetLearner.Api.Services.Billing.UserAccessAllocationService svc, CancellationToken ct)
            => Results.Ok(await svc.PutScopeAsync(http.AdminId(), http.AdminName(), userId, request, ct)))
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPost("/users/import", async (HttpContext http, IFormFile file, AdminService service, CancellationToken ct)
            => Results.Ok(await service.BulkImportUsersAsync(http.AdminId(), http.AdminName(), file, ct)))
            .RequireRateLimiting("PerUserWrite")
            .DisableAntiforgery().WithAdminRead("AdminUsersWrite");

        admin.MapPut("/users/{userId}/status", async (string userId, HttpContext http, AdminUserStatusRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateUserStatusAsync(http.AdminId(), http.AdminName(), userId, request, ct)))
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPut("/users/{userId}/profile", async (string userId, HttpContext http, AdminUserProfileUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateUserProfileAsync(http.AdminId(), http.AdminName(), userId, request, ct)))
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPost("/users/{userId}/delete", async (string userId, HttpContext http, AdminUserLifecycleRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.DeleteUserAsync(http.AdminId(), http.AdminName(), userId, request, ct)))
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPost("/users/{userId}/restore", async (string userId, HttpContext http, AdminUserLifecycleRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.RestoreUserAsync(http.AdminId(), http.AdminName(), userId, request, ct)))
            .WithAdminWrite("AdminUsersWrite");

        // Compatibility endpoint for system_admin callers. The normal admin Delete
        // endpoint uses the same permanent purge service; keeping this route avoids
        // breaking existing automation while preserving its stricter permission.
        admin.MapPost("/users/{userId}/hard-delete", async (
            string userId, HttpContext http, AdminUserLifecycleRequest request,
            AdminService service, CancellationToken ct)
            => Results.Ok(await service.PermanentlyDeleteUserAsync(http.AdminId(), http.AdminName(), userId, request, ct)))
        .WithAdminWrite("AdminSystemAdmin");

        admin.MapPost("/users/{userId}/credits", async (string userId, HttpContext http, AdminUserCreditsRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.AdjustUserCreditsAsync(http.AdminId(), http.AdminName(), userId, request, ct)))
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPost("/users/{userId}/password", async (string userId, HttpContext http, AdminUserSetPasswordRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.SetUserPasswordAsync(http.AdminId(), http.AdminName(), userId, request, ct)))
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPost("/users/{userId}/password-reset", async (string userId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.TriggerUserPasswordResetAsync(http.AdminId(), http.AdminName(), userId, ct)))
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPost("/users/{userId}/verify-email", async (string userId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.VerifyUserEmailAsync(http.AdminId(), http.AdminName(), userId, ct)))
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPost("/users/{userId}/sessions/revoke", async (string userId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.RevokeUserSessionsAsync(http.AdminId(), http.AdminName(), userId, ct)))
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPost("/users/{userId}/unlock", async (string userId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UnlockUserAsync(http.AdminId(), http.AdminName(), userId, ct)))
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPost("/users/{userId}/resend-invite", async (string userId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ResendUserInviteAsync(http.AdminId(), http.AdminName(), userId, ct)))
            .WithAdminWrite("AdminUsersWrite");

        // ── Admin Permissions (RBAC) ────────────────────────

        admin.MapGet("/permissions", (AdminService service)
            => Results.Ok(service.GetAllPermissions()))
            .WithAdminRead("AdminSystemAdmin");

        admin.MapGet("/permissions/{userId}", async (string userId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetAdminPermissionsAsync(userId, ct)))
            .WithAdminRead("AdminSystemAdmin");

        admin.MapPut("/permissions/{userId}", async (string userId, HttpContext http, AdminPermissionUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateAdminPermissionsAsync(http.AdminId(), http.AdminName(), userId, request, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // ── Permission Templates ────────────────────────────

        admin.MapGet("/permission-templates", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetPermissionTemplatesAsync(ct)))
            .WithAdminRead("AdminSystemAdmin");

        admin.MapPost("/permission-templates", async (HttpContext http, CreatePermissionTemplateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreatePermissionTemplateAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapDelete("/permission-templates/{templateId}", async (string templateId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.DeletePermissionTemplateAsync(http.AdminId(), http.AdminName(), templateId, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapPost("/users/{userId}/apply-template/{templateId}", async (string userId, string templateId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ApplyPermissionTemplateAsync(http.AdminId(), http.AdminName(), userId, templateId, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // ── A6: Bulk Learner Operations ─────────────────

        admin.MapPost("/bulk/credits", async (HttpContext http,
            AdminBulkCreditRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.BulkCreditAdjustmentAsync(http.AdminId(), http.AdminName(), request.UserIds, request.CreditAmount, request.Reason, ct)))
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPost("/bulk/notifications", async (HttpContext http,
            AdminBulkNotificationRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.BulkNotificationAsync(http.AdminId(), http.AdminName(), request.UserIds, request.Title, request.Message, request.Category, ct)))
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPost("/bulk/status", async (HttpContext http,
            AdminBulkStatusRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.BulkStatusChangeAsync(http.AdminId(), http.AdminName(), request.UserIds, request.NewStatus, request.Reason, ct)))
            .WithAdminWrite("AdminUsersWrite");

        // ── B3: Enterprise / Sponsor Channel ────────────

        admin.MapGet("/sponsors", async (IOptionsMonitor<FeatureFlagOptions> features, AdminService service, CancellationToken ct,
            string? status, int? page, int? pageSize) =>
        {
            if (!SponsorPortalEnabled(features)) return SponsorPortalDisabled();
            return Results.Ok(await service.GetSponsorsAsync(status, page ?? 1, pageSize ?? 20, ct));
        })
            .WithAdminRead("AdminUsersRead");

        admin.MapPost("/sponsors", async (IOptionsMonitor<FeatureFlagOptions> features, HttpContext http,
            SponsorCreateRequest request, AdminService service, CancellationToken ct) =>
        {
            if (!SponsorPortalEnabled(features)) return SponsorPortalDisabled();
            return Results.Ok(await service.CreateSponsorAsync(http.AdminId(), http.AdminName(), request, ct));
        })
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPatch("/sponsors/{sponsorId}", async (string sponsorId, IOptionsMonitor<FeatureFlagOptions> features, HttpContext http,
            SponsorUpdateRequest request, AdminService service, CancellationToken ct) =>
        {
            if (!SponsorPortalEnabled(features)) return SponsorPortalDisabled();
            return Results.Ok(await service.UpdateSponsorAsync(http.AdminId(), http.AdminName(), sponsorId, request, ct));
        })
            .WithAdminWrite("AdminUsersWrite");

        admin.MapGet("/sponsors/{sponsorId}/learners", async (string sponsorId, IOptionsMonitor<FeatureFlagOptions> features, AdminService service, CancellationToken ct,
            int? page, int? pageSize) =>
        {
            if (!SponsorPortalEnabled(features)) return SponsorPortalDisabled();
            return Results.Ok(await service.GetSponsorLearnersAsync(sponsorId, page ?? 1, pageSize ?? 20, ct));
        })
            .WithAdminRead("AdminUsersRead");

        admin.MapPost("/sponsors/{sponsorId}/learners", async (string sponsorId, IOptionsMonitor<FeatureFlagOptions> features, HttpContext http,
            CohortMemberAddRequest request, AdminService service, CancellationToken ct) =>
        {
            if (!SponsorPortalEnabled(features)) return SponsorPortalDisabled();
            return Results.Ok(await service.LinkSponsorLearnerAsync(http.AdminId(), http.AdminName(), sponsorId, request.LearnerId, ct));
        })
            .WithAdminWrite("AdminUsersWrite");

        admin.MapGet("/cohorts", async (IOptionsMonitor<FeatureFlagOptions> features, AdminService service, CancellationToken ct,
            string? sponsorId, string? status, int? page, int? pageSize) =>
        {
            if (!SponsorPortalEnabled(features)) return SponsorPortalDisabled();
            return Results.Ok(await service.GetCohortsAsync(sponsorId, status, page ?? 1, pageSize ?? 20, ct));
        })
            .WithAdminRead("AdminUsersRead");

        admin.MapPost("/cohorts", async (IOptionsMonitor<FeatureFlagOptions> features, HttpContext http,
            CohortCreateRequest request, AdminService service, CancellationToken ct) =>
        {
            if (!SponsorPortalEnabled(features)) return SponsorPortalDisabled();
            return Results.Ok(await service.CreateCohortAsync(http.AdminId(), http.AdminName(), request, ct));
        })
            .WithAdminWrite("AdminUsersWrite");

        admin.MapPatch("/cohorts/{cohortId}", async (string cohortId, IOptionsMonitor<FeatureFlagOptions> features, HttpContext http,
            CohortUpdateRequest request, AdminService service, CancellationToken ct) =>
        {
            if (!SponsorPortalEnabled(features)) return SponsorPortalDisabled();
            return Results.Ok(await service.UpdateCohortAsync(http.AdminId(), http.AdminName(), cohortId, request, ct));
        })
            .WithAdminWrite("AdminUsersWrite");

        admin.MapGet("/cohorts/{cohortId}/members", async (string cohortId, IOptionsMonitor<FeatureFlagOptions> features, AdminService service, CancellationToken ct,
            int? page, int? pageSize) =>
        {
            if (!SponsorPortalEnabled(features)) return SponsorPortalDisabled();
            return Results.Ok(await service.GetCohortMembersAsync(cohortId, page ?? 1, pageSize ?? 20, ct));
        })
            .WithAdminRead("AdminUsersRead");

        admin.MapPost("/cohorts/{cohortId}/members", async (string cohortId, IOptionsMonitor<FeatureFlagOptions> features, HttpContext http,
            CohortMemberAddRequest request, AdminService service, CancellationToken ct) =>
        {
            if (!SponsorPortalEnabled(features)) return SponsorPortalDisabled();
            return Results.Ok(await service.AddCohortMemberAsync(http.AdminId(), http.AdminName(), cohortId, request.LearnerId, ct));
        })
            .WithAdminWrite("AdminUsersWrite");

        // ── Role & Permission Management ────────────────────

        admin.MapGet("/roles", async (LearnerDbContext db, CancellationToken ct) =>
        {
            var builtInRoles = AdminRoleCatalog.BuiltInRoles.Select(role => new
            {
                id = role.Id,
                name = role.Name,
                description = role.Description,
                isBuiltIn = true,
                permissions = role.Permissions
            });
            return Results.Ok(new { roles = builtInRoles });
        }).WithAdminRead("AdminSystemAdmin");

        admin.MapPost("/roles", async (AdminRoleCreateRequest request, LearnerDbContext db, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Name))
                return new ApiErrorResult(400, "ROLE_NAME_REQUIRED", "Role name is required.");
            var invalidPerms = request.Permissions.Except(AdminPermissions.All).ToArray();
            if (invalidPerms.Length > 0)
                return InvalidPermissions(invalidPerms);
            var role = new
            {
                id = Guid.NewGuid().ToString(),
                name = request.Name,
                description = request.Description,
                isBuiltIn = false,
                permissions = request.Permissions,
                createdAt = DateTime.UtcNow
            };
            return Results.Ok(new { role });
        }).WithAdminWrite("AdminSystemAdmin");

        admin.MapPut("/roles/{roleId}", async (string roleId, AdminRoleUpdateRequest request, LearnerDbContext db, CancellationToken ct) =>
        {
            if (AdminRoleCatalog.BuiltInRoleIds.Contains(roleId))
                return new ApiErrorResult(400, "CANNOT_MODIFY_BUILTIN_ROLE", "Built-in roles cannot be modified.");
            if (string.IsNullOrWhiteSpace(request.Name))
                return new ApiErrorResult(400, "ROLE_NAME_REQUIRED", "Role name is required.");
            var invalidPerms = request.Permissions.Except(AdminPermissions.All).ToArray();
            if (invalidPerms.Length > 0)
                return InvalidPermissions(invalidPerms);
            return Results.Ok(new { id = roleId, name = request.Name, description = request.Description, permissions = request.Permissions, updatedAt = DateTime.UtcNow });
        }).WithAdminWrite("AdminSystemAdmin");

        admin.MapDelete("/roles/{roleId}", async (string roleId, LearnerDbContext db, CancellationToken ct) =>
        {
            if (AdminRoleCatalog.BuiltInRoleIds.Contains(roleId))
                return new ApiErrorResult(400, "CANNOT_DELETE_BUILTIN_ROLE", "Built-in roles cannot be deleted.");
            return Results.Ok(new { deleted = true, roleId });
        }).WithAdminWrite("AdminSystemAdmin");

        admin.MapGet("/roles/{roleId}/users", async (string roleId, LearnerDbContext db, CancellationToken ct) =>
        {
            var users = await db.AdminUsers
                .Where(u => u.Role == roleId)
                .Select(u => new { u.Id, u.DisplayName, u.Email, u.Role, u.IsActive })
                .ToListAsync(ct);
            return Results.Ok(new { roleId, users });
        }).WithAdminRead("AdminSystemAdmin");

        admin.MapPost("/roles/{roleId}/users/{userId}", async (string roleId, string userId, HttpContext http, LearnerDbContext db, IOptions<OwnerAgentOptions> ownerAgentOptions, CancellationToken ct) =>
        {
            // Owner-account hardening: only the owner may change the owner's admin role.
            OwnerAgentAccountProtection.EnsureMutationAllowed(
                ownerAgentOptions.Value, http.User.FindFirstValue(ClaimTypes.NameIdentifier), userId, "change the admin role");

            var role = AdminRoleCatalog.Find(roleId);
            if (role is null)
                return Results.BadRequest(new { code = "BUILTIN_ROLE_NOT_FOUND", message = $"Role '{roleId}' is not a built-in role.", roleId });

            var user = await db.AdminUsers.FindAsync([userId], ct);
            if (user == null) return new ApiErrorResult(404, "USER_NOT_FOUND", "User not found.");

            var account = await db.ApplicationUserAccounts
                .AsNoTracking()
                .SingleOrDefaultAsync(account => account.Id == userId, ct);
            if (account is null || !string.Equals(account.Role, ApplicationUserRoles.Admin, StringComparison.Ordinal))
                return Results.BadRequest(new { code = "ROLE_TARGET_MUST_BE_ADMIN", message = $"User '{userId}' is not an admin account, so it cannot hold an admin role.", userId });

            user.Role = role.Id;

            var existingGrants = await db.AdminPermissionGrants
                .Where(grant => grant.AdminUserId == userId)
                .ToListAsync(ct);
            db.AdminPermissionGrants.RemoveRange(existingGrants);

            var actorId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            var actorName = http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";
            var grantedAt = DateTimeOffset.UtcNow;
            var activeSessions = await db.RefreshTokenRecords
                .Where(token => token.ApplicationUserAccountId == userId && token.RevokedAt == null)
                .ToListAsync(ct);
            foreach (var session in activeSessions)
            {
                session.RevokedAt = grantedAt;
            }
            foreach (var permission in role.Permissions.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                db.AdminPermissionGrants.Add(new AdminPermissionGrant
                {
                    Id = Guid.NewGuid().ToString("N"),
                    AdminUserId = userId,
                    Permission = permission,
                    GrantedBy = actorId,
                    GrantedAt = grantedAt
                });
            }

            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"AUD-{Guid.NewGuid():N}",
                OccurredAt = grantedAt,
                ActorId = actorId,
                ActorAuthAccountId = actorId,
                ActorName = actorName,
                Action = "AssignAdminRole",
                ResourceType = "AdminRole",
                ResourceId = userId,
                Details = $"role={role.Id};permissions={string.Join(",", role.Permissions)};revokedSessions={activeSessions.Count}"
            });

            await db.SaveChangesAsync(ct);
            return Results.Ok(new { assigned = true, userId, roleId = role.Id, permissions = role.Permissions });
        }).WithAdminWrite("AdminSystemAdmin");

        admin.MapDelete("/roles/{roleId}/users/{userId}", async (string roleId, string userId, HttpContext http, LearnerDbContext db, IOptions<OwnerAgentOptions> ownerAgentOptions, CancellationToken ct) =>
        {
            OwnerAgentAccountProtection.EnsureMutationAllowed(
                ownerAgentOptions.Value, http.User.FindFirstValue(ClaimTypes.NameIdentifier), userId, "change the admin role");

            var user = await db.AdminUsers.FindAsync([userId], ct);
            if (user == null) return new ApiErrorResult(404, "USER_NOT_FOUND", "User not found.");
            if (!string.Equals(user.Role, roleId, StringComparison.OrdinalIgnoreCase))
                return new ApiErrorResult(400, "USER_NOT_IN_ROLE", "The user is not in this role.");
            user.Role = "unassigned";

            // Admin policies consume AdminPermissionGrant rows, not the legacy
            // AdminUser.Role metadata. Removing a role must revoke those rows
            // or the account would retain effective access after the UI says it
            // was removed from the role.
            var grants = await db.AdminPermissionGrants
                .Where(grant => grant.AdminUserId == userId)
                .ToListAsync(ct);
            db.AdminPermissionGrants.RemoveRange(grants);

            var actorId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            var actorName = http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";
            var removedAt = DateTimeOffset.UtcNow;
            var activeSessions = await db.RefreshTokenRecords
                .Where(token => token.ApplicationUserAccountId == userId && token.RevokedAt == null)
                .ToListAsync(ct);
            foreach (var session in activeSessions)
            {
                session.RevokedAt = removedAt;
            }
            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"AUD-{Guid.NewGuid():N}",
                OccurredAt = removedAt,
                ActorId = actorId,
                ActorAuthAccountId = actorId,
                ActorName = actorName,
                Action = "RemoveAdminRole",
                ResourceType = "AdminRole",
                ResourceId = userId,
                Details = $"role={roleId};revokedPermissions={string.Join(",", grants.Select(grant => grant.Permission))};revokedSessions={activeSessions.Count}"
            });

            await db.SaveChangesAsync(ct);
            return Results.Ok(new
            {
                removed = true,
                userId,
                roleId,
                revokedPermissions = grants.Select(grant => grant.Permission).ToArray(),
                revokedSessions = activeSessions.Count
            });
        }).WithAdminWrite("AdminSystemAdmin");

        admin.MapGet("/roles/permissions", (LearnerDbContext db, CancellationToken ct) =>
        {
            var permissions = AdminPermissions.All.Select(p => new
            {
                key = p,
                category = p.Contains(':') ? p.Split(':')[0] : "general",
                name = p.Replace(':', ' ').Replace('_', ' ')
            }).ToArray();
            return Results.Ok(new { permissions });
        }).WithAdminRead("AdminSystemAdmin");

        // Strategy Guide Management

        return admin;
    }

    private static string AdminId(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated admin id is required.");

    private static string AdminName(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";

    private static bool SponsorPortalEnabled(IOptionsMonitor<FeatureFlagOptions> features)
        => OetLearner.Api.Services.TunableConfig.Tunables.SecuritySponsorPortalEnabled.Value;

    private static IResult SponsorPortalDisabled()
        => new ApiErrorResult(404, "SPONSOR_PORTAL_DISABLED", "Sponsor and enterprise management are held for a later launch gate.");

    private static IResult InvalidPermissions(string[] invalid)
        => Results.BadRequest(new { code = "INVALID_PERMISSIONS", message = "One or more permissions are not recognised.", invalid });
}

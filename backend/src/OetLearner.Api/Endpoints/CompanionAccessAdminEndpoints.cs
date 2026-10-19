using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Companion;
using OetLearner.Api.Services.Entitlements;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Operator surface for AI Learning Companion access (owner directive
/// 2026-09-07: fully admin-configurable, no catalog-manifest edit needed).
///
/// <para>
/// Companion access resolves from three durable sources, most specific first:
/// per-USER <see cref="CompanionUserAccess"/> rows (this file's
/// <c>/users/{userId}</c> endpoints, with provenance and an optional expiry), the
/// plan's catalog module list (<see cref="BillingPlan.DashboardModulesJson"/>,
/// rewritten by the catalog seeder on every boot) and per-PLAN
/// <see cref="PlanModuleOverride"/> rows (written here; never touched by the
/// seeder). The learner gate in
/// <see cref="CompanionAccessResolver"/> consults all three and reports both the
/// coarse reason and the provenance source.
/// </para>
///
/// <para>
/// Authorisation matches <see cref="CompanionKnowledgeAdminEndpoints"/>
/// (<c>AdminAiConfig</c>). Every write records an <see cref="AuditEvent"/>.
/// </para>
/// </summary>
public static class CompanionAccessAdminEndpoints
{
    public static IEndpointRouteBuilder MapCompanionAccessAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/companion/access")
            .RequireAuthorization("AdminAiConfig")
            .RequireRateLimiting("PerUser");

        // ── Per-plan effective companion state ────────────────────────────
        group.MapGet("/", async (LearnerDbContext db, CancellationToken ct) =>
        {
            var plans = await db.BillingPlans
                .AsNoTracking()
                .Where(p => p.Status == BillingPlanStatus.Active)
                .OrderBy(p => p.DisplayOrder)
                .ThenBy(p => p.Code)
                .Select(p => new { p.Code, p.Name, p.DashboardModulesJson, p.ProductCategory })
                .ToListAsync(ct);

            var overrides = await db.PlanModuleOverrides
                .AsNoTracking()
                .Where(o => o.ModuleKey == ModuleKeys.AiCompanion)
                .Select(o => new { o.PlanCode, o.Enabled, o.UpdatedByAdminId, o.UpdatedAt })
                .ToListAsync(ct);

            var items = plans.Select(plan =>
            {
                var inManifest = EffectiveEntitlementResolver.ParseDashboardModules(plan.DashboardModulesJson)
                    .Any(m => string.Equals(m, ModuleKeys.AiCompanion, StringComparison.OrdinalIgnoreCase));
                var row = overrides.FirstOrDefault(o =>
                    string.Equals(o.PlanCode, plan.Code, StringComparison.OrdinalIgnoreCase));
                // A Full Course includes Sami by what it is, even with no module entry.
                var fullCourse = CompanionPackagePolicy.IsEligible(plan.ProductCategory, plan.Code);
                var effective = row?.Enabled ?? (inManifest || fullCourse);
                var source = row is not null ? "override" : inManifest ? "manifest" : fullCourse ? "full_course" : "none";
                return new CompanionPlanAccessItem(
                    plan.Code,
                    plan.Name,
                    effective,
                    source,
                    inManifest,
                    row?.Enabled,
                    row?.UpdatedByAdminId,
                    row?.UpdatedAt);
            }).ToList();

            return Results.Ok(new { items });
        });

        // ── Grant or revoke (upsert override) ─────────────────────────────
        group.MapPost("/", async (
            CompanionPlanAccessRequest request,
            HttpContext http,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.PlanCode))
            {
                return new ApiErrorResult(400, "plan_code_required", "Plan code is required.");
            }

            var planCode = request.PlanCode.Trim();
            var planExists = await db.BillingPlans
                .AsNoTracking()
                .AnyAsync(p => p.Code.ToLower() == planCode.ToLower(), ct);
            if (!planExists)
            {
                return Results.NotFound(new { code = "unknown_plan", message = $"Plan {planCode} does not exist.", planCode });
            }

            var adminId = AdminId(http);
            var now = DateTimeOffset.UtcNow;
            var existing = await db.PlanModuleOverrides
                .FirstOrDefaultAsync(o => o.PlanCode.ToLower() == planCode.ToLower()
                    && o.ModuleKey == ModuleKeys.AiCompanion, ct);
            if (existing is null)
            {
                db.PlanModuleOverrides.Add(new PlanModuleOverride
                {
                    Id = $"pmo-{Guid.NewGuid():N}"[..32],
                    PlanCode = planCode,
                    ModuleKey = ModuleKeys.AiCompanion,
                    Enabled = request.Enabled,
                    UpdatedByAdminId = adminId,
                    UpdatedAt = now,
                });
            }
            else
            {
                existing.Enabled = request.Enabled;
                existing.UpdatedByAdminId = adminId;
                existing.UpdatedAt = now;
            }

            // Package-level access is auditable from the admin side, like the per-user rows.
            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"AUD-{Guid.NewGuid():N}",
                OccurredAt = now,
                ActorId = adminId,
                ActorAuthAccountId = adminId,
                ActorName = http.User.Identity?.Name ?? adminId,
                Action = "CompanionPlanAccessUpdated",
                ResourceType = "PlanModuleOverride",
                ResourceId = planCode,
                Details = JsonSerializer.Serialize(new { planCode, enabled = request.Enabled }),
            });

            await db.SaveChangesAsync(ct);
            return Results.Ok(new { planCode, enabled = request.Enabled, updatedByAdminId = adminId });
        });

        // ── Free Sami Trial roster (D-016) ────────────────────────────────────
        // Every learner who has used the 10 free messages: state (active / exhausted / converted), X of 10, whether
        // they now have Full Sami and which package did it. Read-only; the counter is never edited from here.
        group.MapGet("/trial", async (
            LearnerDbContext db,
            string? state,
            int? take,
            CancellationToken ct) =>
        {
            var limit = Math.Clamp(take ?? 100, 1, 500);
            var rows = await db.CompanionFreeTrials
                .AsNoTracking()
                .OrderByDescending(t => t.UpdatedAt)
                .Take(5000)
                .Select(t => new
                {
                    t.UserId, t.MessagesUsed, t.MessageLimit, t.FirstMessageAt, t.ExhaustedAt, t.ConvertedAt,
                    t.ConvertedPlanCode, t.ConvertedPlanName, t.UpdatedAt,
                })
                .ToListAsync(ct);

            static string StateOf(int used, int cap, DateTimeOffset? converted) =>
                converted is not null ? CompanionFreeTrialStates.Converted
                : used >= cap ? CompanionFreeTrialStates.Exhausted
                : CompanionFreeTrialStates.Active;

            var shaped = rows
                .Select(r => new { Row = r, State = StateOf(r.MessagesUsed, r.MessageLimit, r.ConvertedAt) })
                .ToList();
            var summary = new
            {
                active = shaped.Count(s => s.State == CompanionFreeTrialStates.Active),
                exhausted = shaped.Count(s => s.State == CompanionFreeTrialStates.Exhausted),
                converted = shaped.Count(s => s.State == CompanionFreeTrialStates.Converted),
                messagesUsed = shaped.Sum(s => s.Row.MessagesUsed),
            };

            var filtered = string.IsNullOrWhiteSpace(state)
                ? shaped
                : shaped.Where(s => string.Equals(s.State, state.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            var page = filtered.Take(limit).ToList();

            var ids = page.Select(s => s.Row.UserId).ToList();
            var people = await db.Users.AsNoTracking()
                .Where(u => ids.Contains(u.Id))
                .Select(u => new { u.Id, u.DisplayName, u.Email })
                .ToListAsync(ct);

            var items = page.Select(s =>
            {
                var person = people.FirstOrDefault(p => p.Id == s.Row.UserId);
                return new
                {
                    userId = s.Row.UserId,
                    displayName = person?.DisplayName,
                    email = person?.Email,
                    state = s.State,
                    used = s.Row.MessagesUsed,
                    limit = s.Row.MessageLimit,
                    fullSami = s.State == CompanionFreeTrialStates.Converted,
                    fullAccessSource = s.State == CompanionFreeTrialStates.Converted ? s.Row.ConvertedPlanName : null,
                    firstMessageAt = s.Row.FirstMessageAt,
                    exhaustedAt = s.Row.ExhaustedAt,
                    convertedAt = s.Row.ConvertedAt,
                    updatedAt = s.Row.UpdatedAt,
                };
            }).ToList();

            return Results.Ok(new { summary, total = filtered.Count, items });
        });

        // ── Per-USER effective companion state (SAMI §9) ──────────────────────
        // Reads the SAME decision the learner sees, so an operator can answer
        // "why can/can't this person talk to Sami" without guessing at plan rows.
        group.MapGet("/users/{userId}", async (
            string userId,
            LearnerDbContext db,
            ICompanionAccessResolver access,
            IEffectiveEntitlementResolver entitlements,
            CancellationToken ct) =>
        {
            var exists = await db.Users.AsNoTracking().AnyAsync(u => u.Id == userId, ct);
            if (!exists)
            {
                return Results.NotFound(new { code = "unknown_user", message = $"User {userId} does not exist.", userId });
            }

            return Results.Ok(await BuildUserAccessItemAsync(db, access, entitlements, userId, ct));
        });

        // ── Per-user enable / disable (upsert, with provenance) ───────────────
        // enabled=true grants even when the package does not include the
        // companion; enabled=false denies even when the package does. Either way
        // the coarse checks underneath (account AI disable, kill switch, quota
        // plan feature allow-list) still apply — see CompanionAccessResolver.
        group.MapPost("/users/{userId}", async (
            string userId,
            CompanionUserAccessRequest request,
            HttpContext http,
            LearnerDbContext db,
            ICompanionAccessResolver access,
            IEffectiveEntitlementResolver entitlements,
            CancellationToken ct) =>
        {
            if (request is null)
            {
                return new ApiErrorResult(400, "request_required", "A request body is required.");
            }

            var exists = await db.Users.AsNoTracking().AnyAsync(u => u.Id == userId, ct);
            if (!exists)
            {
                return Results.NotFound(new { code = "unknown_user", message = $"User {userId} does not exist.", userId });
            }

            var now = DateTimeOffset.UtcNow;
            var source = CompanionAccessSources.ManuallyDisabled;
            DateTimeOffset? expiresAt = null;

            if (request.Enabled)
            {
                if (!string.IsNullOrWhiteSpace(request.Source)
                    && !CompanionAccessSources.IsGrantSource(request.Source.Trim()))
                {
                    return new ApiErrorResult(
                        400,
                        "unknown_source",
                        $"source must be {CompanionAccessSources.AdminEnabled} or {CompanionAccessSources.Promotional}.");
                }

                source = CompanionAccessSources.NormalizeGrantSource(request.Source?.Trim());
                expiresAt = request.ExpiresAt?.ToUniversalTime();

                // An already-lapsed grant would be written and read back as
                // "expired" a moment later, which reads like a silent failure.
                // Reject it instead, so the operator sees why.
                if (expiresAt is { } expiry && expiry <= now)
                {
                    return new ApiErrorResult(
                        400,
                        "expiry_in_past",
                        "expiresAt must be in the future; a past expiry would take effect as expired immediately.");
                }
            }

            var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
            if (note is { Length: > 512 })
            {
                return new ApiErrorResult(400, "note_too_long", "note must be 512 characters or fewer.");
            }

            var adminId = AdminId(http);
            var row = await db.CompanionUserAccesses
                .FirstOrDefaultAsync(o => o.UserId == userId && o.ModuleKey == ModuleKeys.AiCompanion, ct);
            if (row is null)
            {
                row = new CompanionUserAccess
                {
                    Id = $"cua-{Guid.NewGuid():N}",
                    UserId = userId,
                    ModuleKey = ModuleKeys.AiCompanion,
                    CreatedAt = now,
                };
                db.CompanionUserAccesses.Add(row);
            }

            row.Enabled = request.Enabled;
            row.Source = source;
            row.ExpiresAt = expiresAt;
            row.Note = note;
            row.UpdatedByAdminId = adminId;
            row.UpdatedAt = now;

            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"AUD-{Guid.NewGuid():N}",
                OccurredAt = now,
                ActorId = adminId,
                ActorAuthAccountId = adminId,
                ActorName = http.User.Identity?.Name ?? adminId,
                Action = "CompanionUserAccessUpdated",
                ResourceType = "CompanionUserAccess",
                ResourceId = row.Id,
                Details = JsonSerializer.Serialize(new
                {
                    userId,
                    enabled = request.Enabled,
                    source = row.Source,
                    expiresAt = row.ExpiresAt,
                    note = row.Note,
                }),
            });

            await db.SaveChangesAsync(ct);
            return Results.Ok(await BuildUserAccessItemAsync(db, access, entitlements, userId, ct));
        });

        // ── Clear the per-user override (back to package truth) ───────────────
        group.MapDelete("/users/{userId}", async (
            string userId,
            HttpContext http,
            LearnerDbContext db,
            ICompanionAccessResolver access,
            IEffectiveEntitlementResolver entitlements,
            CancellationToken ct) =>
        {
            var row = await db.CompanionUserAccesses
                .FirstOrDefaultAsync(o => o.UserId == userId && o.ModuleKey == ModuleKeys.AiCompanion, ct);
            if (row is null)
            {
                return Results.NotFound(new { code = "no_override", message = $"No per-user companion override exists for {userId}.", userId });
            }

            var adminId = AdminId(http);
            var snapshot = new { enabled = row.Enabled, source = row.Source, expiresAt = row.ExpiresAt };

            db.CompanionUserAccesses.Remove(row);
            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"AUD-{Guid.NewGuid():N}",
                OccurredAt = DateTimeOffset.UtcNow,
                ActorId = adminId,
                ActorAuthAccountId = adminId,
                ActorName = http.User.Identity?.Name ?? adminId,
                Action = "CompanionUserAccessCleared",
                ResourceType = "CompanionUserAccess",
                ResourceId = row.Id,
                Details = JsonSerializer.Serialize(new { userId, previous = snapshot }),
            });

            await db.SaveChangesAsync(ct);
            return Results.Ok(await BuildUserAccessItemAsync(db, access, entitlements, userId, ct));
        });

        // ── Tutor/support handoff queue (F-123) ────────────────────────────
        group.MapGet("/handoffs", async (
            OetLearner.Api.Services.Companion.ICompanionHandoffService handoffs,
            CancellationToken ct,
            string? route = null, int take = 50)
            => Results.Ok(new { rows = await handoffs.ListOpenAsync(route, Math.Clamp(take, 1, 200), ct) }));

        group.MapPost("/handoffs/{id}/status", async (
            string id,
            CompanionHandoffStatusRequest request,
            OetLearner.Api.Services.Companion.ICompanionHandoffService handoffs,
            HttpContext http,
            CancellationToken ct) =>
        {
            var updated = await handoffs.SetStatusAsync(id, request.Status, http.User.FindFirstValue(System.Security.Claims.ClaimTypes.NameIdentifier), ct);
            return updated is null ? Results.NotFound() : Results.Ok(updated);
        }).RequireRateLimiting("PerUserWrite");

        // ── Reset to manifest truth (delete override) ─────────────────────
        group.MapDelete("/{planCode}", async (
            string planCode,
            HttpContext http,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var existing = await db.PlanModuleOverrides
                .FirstOrDefaultAsync(o => o.PlanCode.ToLower() == planCode.ToLower()
                    && o.ModuleKey == ModuleKeys.AiCompanion, ct);
            if (existing is null)
            {
                return Results.NotFound(new { code = "no_override", message = $"No AI Companion override exists for plan {planCode}.", planCode });
            }

            var removedEnabled = existing.Enabled;
            db.PlanModuleOverrides.Remove(existing);

            var resetAdminId = AdminId(http);
            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"AUD-{Guid.NewGuid():N}",
                OccurredAt = DateTimeOffset.UtcNow,
                ActorId = resetAdminId,
                ActorAuthAccountId = resetAdminId,
                ActorName = http.User.Identity?.Name ?? resetAdminId,
                Action = "CompanionPlanAccessCleared",
                ResourceType = "PlanModuleOverride",
                ResourceId = planCode,
                Details = JsonSerializer.Serialize(new { planCode, previousEnabled = removedEnabled }),
            });

            await db.SaveChangesAsync(ct);
            return Results.Ok(new { planCode, reset = true });
        });

        return app;
    }

    private static string AdminId(HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated admin id is required.");

    /// <summary>
    /// The learner's effective decision plus the raw per-user row behind it. Both
    /// halves are returned on purpose: the decision is what the learner sees, the
    /// row is what the operator set (including a note and an expiry the learner
    /// must never see).
    /// </summary>
    private static async Task<CompanionUserAccessItem> BuildUserAccessItemAsync(
        LearnerDbContext db,
        ICompanionAccessResolver access,
        IEffectiveEntitlementResolver entitlements,
        string userId,
        CancellationToken ct)
    {
        var decision = await access.ResolveAsync(userId, ct);
        var row = await ReadUserOverrideAsync(db, userId, ct);

        // Whether the learner's PACKAGE includes Sami, independent of any per-user override, so the
        // operator can still see "this package includes it" while a manual disable is in force.
        var snapshot = await entitlements.ResolveAsync(userId, ct);
        var planOverrides = await db.PlanModuleOverrides
            .AsNoTracking()
            .Where(o => o.ModuleKey == ModuleKeys.AiCompanion)
            .Select(o => new { o.PlanCode, o.Enabled })
            .ToListAsync(ct);
        bool? planOverride = string.IsNullOrWhiteSpace(snapshot.PlanCode)
            ? null
            : planOverrides.FirstOrDefault(o => string.Equals(o.PlanCode, snapshot.PlanCode, StringComparison.OrdinalIgnoreCase))?.Enabled;
        var packageIncludes = planOverride is not false
            && (planOverride is true
                || snapshot.IsModuleEnabled(ModuleKeys.AiCompanion)
                || snapshot.HasCompanionEligiblePackage);

        return new CompanionUserAccessItem(
            userId,
            decision.CanChat,
            decision.Source,
            decision.Reason,
            decision.PlanCode,
            decision.PlanName,
            row?.Enabled,
            row?.Source,
            row?.ExpiresAt,
            row?.Note,
            row?.UpdatedByAdminId,
            row?.UpdatedAt,
            packageIncludes,
            BuildFreeTrialView(decision));
    }

    /// <summary>
    /// The Free Sami Trial as the operator sees it: Active / Exhausted / Converted, X of 10 messages, whether the
    /// learner has Full Sami, and which package or grant provides it. Null for a learner who never used the trial and
    /// is not eligible for it (a paid learner).
    /// </summary>
    private static CompanionAdminFreeTrial? BuildFreeTrialView(CompanionAccessDecision decision)
    {
        if (decision.FreeTrial is not { } trial) return null;

        var fullSami = decision.CanChat && !string.Equals(decision.Source, CompanionAccessSources.FreeTrial, StringComparison.Ordinal);
        string? fullSource = null;
        if (fullSami)
        {
            fullSource = !string.IsNullOrWhiteSpace(decision.PlanName)
                ? decision.PlanName
                : decision.Source;
        }

        return new CompanionAdminFreeTrial(trial.State, trial.Used, trial.Limit, trial.Remaining, fullSami, fullSource);
    }

    /// <summary>
    /// The raw override row, projected (never the whole entity) and anonymous-typed
    /// first so the query translates on every provider. A read failure is NOT
    /// swallowed here — this is an operator read: reporting an override that may not
    /// exist would be worse than an honest error. The learner gate has its own,
    /// deliberately different, fail-safe contract (see
    /// <see cref="CompanionAccessResolver"/>).
    /// </summary>
    private static async Task<CompanionUserAccessRow?> ReadUserOverrideAsync(
        LearnerDbContext db,
        string userId,
        CancellationToken ct)
    {
        var row = await db.CompanionUserAccesses
            .AsNoTracking()
            .Where(o => o.UserId == userId && o.ModuleKey == ModuleKeys.AiCompanion)
            .Select(o => new { o.Enabled, o.Source, o.ExpiresAt, o.Note, o.UpdatedByAdminId, o.UpdatedAt })
            .FirstOrDefaultAsync(ct);

        return row is null
            ? null
            : new CompanionUserAccessRow(
                row.Enabled,
                row.Source,
                row.ExpiresAt,
                row.Note,
                row.UpdatedByAdminId,
                row.UpdatedAt);
    }

    private sealed record CompanionUserAccessRow(
        bool Enabled,
        string Source,
        DateTimeOffset? ExpiresAt,
        string? Note,
        string? UpdatedByAdminId,
        DateTimeOffset UpdatedAt);
}

/// <summary>Grant (true) or revoke (false) companion access for one plan.</summary>
public sealed record CompanionPlanAccessRequest(string PlanCode, bool Enabled);

/// <summary>
/// Per-user companion override request. <paramref name="Source"/> is only read when
/// enabling and must be <c>admin_enabled</c> (default) or <c>promotional</c>;
/// <paramref name="ExpiresAt"/> is optional and must be in the future — a lapsed
/// grant stops granting but never revokes what the package grants, so it is accepted
/// as a state the gate reports, not as something an operator should be writing.
/// </summary>
public sealed record CompanionUserAccessRequest(
    bool Enabled,
    string? Source = null,
    DateTimeOffset? ExpiresAt = null,
    string? Note = null);

/// <summary>
/// One learner's effective companion state and the override behind it.
/// <see cref="Effective"/> is what the learner sees (canChat);
/// <see cref="Source"/> is the provenance (package_included, admin_enabled,
/// promotional, manually_disabled, expired, none); <see cref="Reason"/> is the
/// coarse block code, identical to <c>access.reason</c> on the learner session.
/// </summary>
public sealed record CompanionUserAccessItem(
    string UserId,
    bool Effective,
    string? Source,
    string Reason,
    string? PlanCode,
    string? PlanName,
    bool? OverrideEnabled,
    string? OverrideSource,
    DateTimeOffset? OverrideExpiresAt,
    string? OverrideNote,
    string? UpdatedByAdminId,
    DateTimeOffset? UpdatedAt,
    bool PackageIncludesCompanion,
    CompanionAdminFreeTrial? FreeTrial = null);

/// <summary>
/// One learner's Free Sami Trial for the operator (D-016): <see cref="State"/> is active / exhausted / converted,
/// <see cref="FullSami"/> says whether the learner now has Full Sami, and <see cref="FullAccessSource"/> names the
/// package (or grant) that provides it.
/// </summary>
public sealed record CompanionAdminFreeTrial(
    string State,
    int Used,
    int Limit,
    int Remaining,
    bool FullSami,
    string? FullAccessSource);

/// <summary>One plan's effective companion access and where it comes from.</summary>
public sealed record CompanionPlanAccessItem(
    string PlanCode,
    string PlanName,
    bool Effective,
    string Source,
    bool InManifest,
    bool? OverrideEnabled,
    string? UpdatedByAdminId,
    DateTimeOffset? UpdatedAt);

public sealed record CompanionHandoffStatusRequest(string Status);


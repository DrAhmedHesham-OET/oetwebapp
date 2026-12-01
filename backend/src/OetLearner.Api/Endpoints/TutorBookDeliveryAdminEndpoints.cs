using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// TutorBook delivery ledger (owner brief 30 Oct 2026): the owner sends the TutorBook to entitled buyers by hand until it is fully
/// integrated, so every subscription that holds a TutorBook is "owed" until an admin marks it delivered (and it can be put back).
/// Read: Admin > Billing > Orders > TutorBook deliveries. It records who and when; it never grants or removes access.
/// </summary>
public static class TutorBookDeliveryAdminEndpoints
{
    public static IEndpointRouteBuilder MapTutorBookDeliveryAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/billing/tutorbook-deliveries");
        group.MapGet("/", ListAsync).RequireAuthorization("AdminBillingRead");
        group.MapPost("/{subscriptionId}/delivered", SetDeliveredAsync).WithAdminWrite("AdminBillingMarkPaidWrite");
        return app;
    }

    // The standalone TutorBook plan (GBP 45) opens only website Listening Recalls on payment and keeps TutorBookUnlocked false,
    // yet its book is still owed by hand (ads funnel, owner spec 1 Dec 2026): it is listed here like every TutorBook holder.
    private const string StandaloneTutorBookPlanCode = OetLearner.Api.Services.Billing.ListeningRecallsPolicy.TutorBookPlanCode;

    private static readonly SubscriptionStatus[] HoldingStatuses =
    [
        SubscriptionStatus.Active,
        SubscriptionStatus.Trial,
        SubscriptionStatus.FreezeRequested,
        SubscriptionStatus.Frozen,
        SubscriptionStatus.Expired,
    ];

    private static async Task<IResult> ListAsync(string? status, LearnerDbContext db, CancellationToken ct)
    {
        var wanted = (status ?? "owed").Trim().ToLowerInvariant();
        var query = db.Subscriptions.AsNoTracking()
            .Where(s => (s.TutorBookUnlocked || s.PlanId == StandaloneTutorBookPlanCode) && HoldingStatuses.Contains(s.Status));
        query = wanted switch
        {
            "delivered" => query.Where(s => s.TutorBookDeliveredAt != null),
            "all" => query,
            _ => query.Where(s => s.TutorBookDeliveredAt == null),
        };

        var rows = await query
            .OrderByDescending(s => s.StartedAt)
            .Take(500)
            .ToListAsync(ct);
        var userIds = rows.Select(s => s.UserId).Distinct().ToList();
        var planCodes = rows.Select(s => s.PlanId).Distinct().ToList();
        var users = await db.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.DisplayName, u.Email })
            .ToDictionaryAsync(u => u.Id, StringComparer.Ordinal, ct);
        var plans = await db.BillingPlans.AsNoTracking()
            .Where(p => planCodes.Contains(p.Code))
            .Select(p => new { p.Code, p.Name })
            .ToDictionaryAsync(p => p.Code, p => p.Name, StringComparer.Ordinal, ct);

        return Results.Ok(rows.Select(s => ToDto(
            s,
            users.TryGetValue(s.UserId, out var user) ? user.DisplayName : string.Empty,
            users.TryGetValue(s.UserId, out var u2) ? u2.Email : string.Empty,
            plans.TryGetValue(s.PlanId, out var planName)
                ? planName
                : s.PlanId == Subscription.StandaloneAddonPlanId ? "TutorBook add-on" : s.PlanId)).ToList());
    }

    private static async Task<IResult> SetDeliveredAsync(
        string subscriptionId,
        TutorBookDeliveredRequest request,
        HttpContext http,
        LearnerDbContext db,
        TimeProvider clock,
        CancellationToken ct)
    {
        var subscription = await db.Subscriptions.FirstOrDefaultAsync(s => s.Id == subscriptionId, ct);
        if (subscription is null
            || (!subscription.TutorBookUnlocked && subscription.PlanId != StandaloneTutorBookPlanCode))
        {
            return Results.NotFound(new { code = "tutorbook_subscription_not_found", message = "No subscription with a TutorBook was found." });
        }

        var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "admin";
        var adminName = http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";
        var now = clock.GetUtcNow();
        subscription.TutorBookDeliveredAt = request.Delivered ? now : null;
        subscription.TutorBookDeliveredBy = request.Delivered ? Truncate(adminName, 128) : null;
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = now,
            ActorId = Truncate(adminId, 64),
            ActorName = Truncate(adminName, 128),
            Action = request.Delivered ? "TutorBookDelivered" : "TutorBookMarkedOwed",
            ResourceType = "Subscription",
            ResourceId = subscription.Id,
            Details = $"TutorBook for learner {subscription.UserId}, plan {subscription.PlanId}: {(request.Delivered ? "marked delivered" : "put back to owed")}.",
        });
        await db.SaveChangesAsync(ct);

        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == subscription.UserId)
            .Select(u => new { u.DisplayName, u.Email })
            .FirstOrDefaultAsync(ct);
        var planName = await db.BillingPlans.AsNoTracking()
            .Where(p => p.Code == subscription.PlanId)
            .Select(p => p.Name)
            .FirstOrDefaultAsync(ct);
        return Results.Ok(ToDto(subscription, user?.DisplayName ?? string.Empty, user?.Email ?? string.Empty, planName ?? subscription.PlanId));
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];

    private static TutorBookDeliveryDto ToDto(Subscription s, string displayName, string email, string planName) => new(
        s.Id,
        s.UserId,
        displayName,
        email,
        s.PlanId,
        planName,
        s.Status.ToString(),
        s.StartedAt,
        s.TutorBookDeliveredAt,
        s.TutorBookDeliveredBy,
        s.TutorBookDeliveredAt is null);
}

public sealed record TutorBookDeliveredRequest(bool Delivered);

public sealed record TutorBookDeliveryDto(
    string SubscriptionId,
    string UserId,
    string DisplayName,
    string Email,
    string PlanCode,
    string PlanName,
    string Status,
    DateTimeOffset StartedAt,
    DateTimeOffset? DeliveredAt,
    string? DeliveredBy,
    bool Owed);

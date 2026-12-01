using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Placement.Engine;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Admin actions of the placement operations card (owner specification C-03, 1 Dec 2026: an admin view of failed jobs and
/// safe reprocessing). Mapped on the same <c>/v1/admin/placement</c> group as the rest of the placement admin surface:
/// <c>adminPlacement.MapPlacementCostAdmin();</c>.
/// </summary>
public static class PlacementCostEndpoints
{
    public static RouteGroupBuilder MapPlacementCostAdmin(this RouteGroupBuilder group)
    {
        // "Retry now" for a rating that is held for the automatic retry after a temporary provider error. It only brings the next
        // attempt's time forward; the rating sweep then starts the attempt through the same claim every automatic attempt takes,
        // so a repeated click can never bill a rating twice in this process. Admin click only; audited; calls no provider itself.
        group.MapPost("/ops/retry-now", async Task<IResult> (
            HttpContext http, LearnerDbContext db, TimeProvider clock, PlacementOpsService ops,
            [FromBody] PlacementRetryNowRequest request, CancellationToken ct) =>
        {
            var sessionId = request.SessionId?.Trim();
            var taskId = request.TaskId?.Trim();
            if (string.IsNullOrEmpty(sessionId) || sessionId.Length > 64 || string.IsNullOrEmpty(taskId) || taskId.Length > 64)
            {
                throw ApiException.Validation("placement_retry_target_invalid", "Say which response to retry (a session id and a task id).");
            }

            var result = await ops.RetryHeldRatingNowAsync(sessionId, taskId, ct);
            if (result.Accepted)
            {
                // Ids only: never a recording, a transcript or candidate text.
                db.AuditEvents.Add(new AuditEvent
                {
                    Id = Guid.NewGuid().ToString("N"),
                    ActorId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                        ?? throw new InvalidOperationException("Authenticated user id is required."),
                    ActorName = http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin",
                    Action = "PlacementRatingRetryNow",
                    ResourceType = "PlacementSession",
                    ResourceId = sessionId,
                    Details = JsonSupport.Serialize(new { taskId }),
                    OccurredAt = clock.GetUtcNow(),
                });
                await db.SaveChangesAsync(ct);
            }
            return Results.Ok(result);
        }).WithAdminWrite("AdminReviewOps");

        return group;
    }
}

/// <summary>Admin request to bring the next automatic rating attempt of one held response forward.</summary>
public sealed record PlacementRetryNowRequest(string? SessionId, string? TaskId);

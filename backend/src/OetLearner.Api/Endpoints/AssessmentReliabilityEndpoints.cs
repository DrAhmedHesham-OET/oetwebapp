using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Security;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Assessment;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.FreePractice;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Learning-assessment reliability: bounded, audited technical holds during
/// Listening/Reading loading failures, and an explicit admin recovery that
/// refunds a confirmed failed attempt's funding without touching its result.
/// </summary>
public static class AssessmentReliabilityEndpoints
{
    public sealed record HoldStartRequest(string? Reason, string? Evidence);
    public sealed record HoldEndRequest(string? HoldId);
    public sealed record RecoveryRequest(string? Reason, bool? RestorePaidCredit = null);

    public static IEndpointRouteBuilder MapAssessmentReliabilityEndpoints(this IEndpointRouteBuilder app)
    {
        var learner = app.MapGroup("/v1/assessment-reliability")
            .RequireAuthorization("LearnerOnly")
            .RequireRateLimiting("PerUserWrite")
            .WithTags("Assessment reliability");

        learner.MapPost("/{kind}/attempts/{attemptId}/hold/start", async (
            string kind,
            string attemptId,
            HoldStartRequest? request,
            HttpContext http,
            AssessmentTechnicalHoldService holds,
            CancellationToken ct) =>
        {
            var state = await holds.StartAsync(kind, attemptId, LearnerId(http), request?.Reason, request?.Evidence, ct);
            return Results.Ok(state);
        })
        .WithName("StartAssessmentTechnicalHold")
        .WithSummary("Pause a timed Listening or Reading attempt for a confirmed technical loading failure");

        learner.MapPost("/{kind}/attempts/{attemptId}/hold/end", async (
            string kind,
            string attemptId,
            HoldEndRequest? request,
            HttpContext http,
            AssessmentTechnicalHoldService holds,
            CancellationToken ct) =>
        {
            var state = await holds.EndAsync(kind, attemptId, LearnerId(http), request?.HoldId, ct);
            return state is null ? Results.NotFound() : Results.Ok(state);
        })
        .WithName("EndAssessmentTechnicalHold")
        .WithSummary("End a technical hold and keep only the time actually lost");

        var admin = app.MapGroup("/v1/admin/assessment-reliability")
            .RequireAuthorization("AdminOnly")
            .RequireRateLimiting("PerUserWrite")
            .WithTags("Assessment reliability");

        admin.MapPost("/{kind}/attempts/{attemptId}/recover", async (
            string kind,
            string attemptId,
            RecoveryRequest? request,
            HttpContext http,
            LearnerDbContext db,
            AssessmentTechnicalHoldService holds,
            IFreePracticeService freePractice,
            IAiPackageCreditService credits,
            TimeProvider clock,
            CancellationToken ct) =>
        {
            if (!AssessmentTechnicalHoldService.TryNormalizeKind(kind, out var normalized))
                throw ApiException.Validation("technical_hold_kind_invalid", "The attempt type must be listening or reading.");

            string userId;
            string paperId;
            if (normalized == AssessmentTechnicalHoldService.Listening)
            {
                var attempt = await db.ListeningAttempts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == attemptId, ct)
                    ?? throw ApiException.NotFound("listening_attempt_not_found", "Listening attempt was not found.");
                userId = attempt.UserId;
                paperId = attempt.PaperId;
            }
            else
            {
                var attempt = await db.ReadingAttempts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == attemptId, ct)
                    ?? throw ApiException.NotFound("reading_attempt_not_found", "Reading attempt was not found.");
                userId = attempt.UserId;
                paperId = attempt.PaperId;
            }

            if (!await holds.HasRecordedFailureAsync(normalized, attemptId, ct))
                throw ApiException.Conflict("technical_failure_not_confirmed", "No server-recorded technical loading failure exists for this attempt, so recovery is not available.");

            var resourceType = normalized == AssessmentTechnicalHoldService.Listening ? "listening-attempt" : "reading-attempt";
            var alreadyRecovered = await db.AuditEvents.AsNoTracking().AnyAsync(
                e => e.ResourceType == resourceType && e.ResourceId == attemptId && e.Action == "assessment.technical_failure_recovered", ct);
            if (alreadyRecovered)
            {
                return Results.Ok(new
                {
                    recovered = true,
                    alreadyRecovered = true,
                    kind = normalized,
                    attemptId,
                    userId,
                    trialOrPromoReleased = false,
                    paidCreditRestored = false,
                });
            }

            var reason = string.IsNullOrWhiteSpace(request?.Reason)
                ? "Confirmed technical loading failure"
                : request!.Reason!.Trim();
            if (reason.Length > 240) reason = reason[..240];

            // A free-practice / trial reservation is keyed by the attempt id and
            // refunds once. A paid attempt's free-practice release is a no-op.
            await freePractice.ReleaseAsync(attemptId, "technical_failure_recovery", ct);

            var paidRestored = false;
            if (request?.RestorePaidCredit != false && credits is not null)
            {
                var originalReference = CreditGateExtensions.ObjectivePaperReference(normalized, userId, paperId);
                paidRestored = await credits.RefundAsync(
                    // Keyed by the debit, not the attempt: a paper is charged once, so it can only be refunded once.
                    userId, originalReference, originalReference,
                    $"Technical loading failure recovery for {normalized} attempt {attemptId}", ct);
            }

            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "admin";
            var adminName = http.User.FindFirstValue(ClaimTypes.Email) ?? http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";
            if (adminName.Length > 128) adminName = adminName[..128];
            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"athr-{Guid.NewGuid():N}",
                OccurredAt = clock.GetUtcNow(),
                ActorId = adminId,
                ActorName = adminName,
                Action = "assessment.technical_failure_recovered",
                ResourceType = resourceType,
                ResourceId = attemptId,
                Details = System.Text.Json.JsonSerializer.Serialize(new
                {
                    reason,
                    userId,
                    paperId,
                    restorePaidCreditRequested = request?.RestorePaidCredit != false,
                    paidCreditRestored = paidRestored,
                }),
            });
            await db.SaveChangesAsync(ct);

            return Results.Ok(new
            {
                recovered = true,
                alreadyRecovered = false,
                kind = normalized,
                attemptId,
                userId,
                trialOrPromoReleased = true,
                paidCreditRestored = paidRestored,
                // The original attempt, its answers and any result are untouched;
                // recovery grants back the funding so a fresh attempt can be taken.
                resultUnchanged = true,
            });
        })
        .WithAdminWrite("AdminBillingRefundWrite")
        .WithName("RecoverAssessmentAttemptAfterTechnicalFailure")
        .WithSummary("Restore funding for a Listening/Reading attempt with a server-recorded technical loading failure");

        return app;
    }

    private static string LearnerId(HttpContext http)
        => http.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated learner id is required.");
}

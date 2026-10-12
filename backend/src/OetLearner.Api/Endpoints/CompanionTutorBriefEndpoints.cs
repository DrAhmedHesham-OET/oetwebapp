using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Companion;

namespace OetLearner.Api.Endpoints;

public static class CompanionTutorBriefEndpoints
{
    public static IEndpointRouteBuilder MapCompanionTutorBriefEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/tutor/companion")
            .RequireAuthorization("TeachingStaffOnly")
            .RequireRateLimiting("PerUser");

        group.MapGet("/sessions/{sessionId}/brief", async (
            HttpContext http,
            string sessionId,
            LearnerDbContext db,
            ICompanionEvidenceProjection evidence,
            TimeProvider clock,
            CancellationToken ct) =>
        {
            var session = await db.TutoringSessions.AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == sessionId, ct);
            if (session is null)
                return new ApiErrorResult(404, "session_not_found", "Tutoring session not found.");

            // F-108 — the shared evidence projection: the brief and the handoff
            // summary read the SAME scores/weaknesses/focus source.
            var projection = await evidence.BuildAsync(session.LearnerUserId, ct);

            var viewerId = http.UserId();
            if (!http.User.IsInRole("admin") && viewerId != session.ExpertUserId)
                return Results.Forbid();

            var goal = await db.Goals.AsNoTracking()
                .Where(g => g.UserId == session.LearnerUserId)
                .OrderByDescending(g => g.UpdatedAt)
                .Select(g => new { g.ProfessionId, g.TargetExamDate, g.WeakSubtestsJson })
                .FirstOrDefaultAsync(ct);

            List<string> weakSubtests = new();
            DateOnly? examDate = null;
            string? professionId = null;
            if (goal is not null)
            {
                examDate = goal.TargetExamDate;
                professionId = goal.ProfessionId;
                try
                {
                    weakSubtests = JsonSerializer.Deserialize<List<string>>(goal.WeakSubtestsJson) ?? new List<string>();
                }
                catch (JsonException)
                {
                    weakSubtests = new List<string>();
                }
            }

            var recentScores = projection.Scores
                .Select(s => new { subtest = s.Subtest, kind = s.Kind, content = s.Content, recordedAt = s.RecordedAt })
                .ToList();

            var plan = await db.StudyPlans.AsNoTracking()
                .Where(p => p.UserId == session.LearnerUserId && p.State == AsyncState.Completed)
                .OrderByDescending(p => p.Version)
                .Select(p => new { p.Version, p.WeakSkillFocus, p.TotalWeeks })
                .FirstOrDefaultAsync(ct);

            var openHandoffs = await db.CompanionHandoffs.AsNoTracking()
                .CountAsync(h => h.UserId == session.LearnerUserId && h.Status != "resolved", ct);

            return Results.Ok(new
            {
                sessionId = session.Id,
                scheduledAt = session.ScheduledAt,
                subtestFocus = session.SubtestFocus,
                durationMinutes = session.DurationMinutes,
                learnerNotes = session.LearnerNotes,
                learner = new { userId = session.LearnerUserId, professionId, examDate },
                weakSubtests,
                topWeaknesses = projection.Weaknesses
                    .Select(w => new { w.Category, w.Subtest, w.Pattern, w.EvidenceCount, w.MasteryScore })
                    .ToList(),
                recommendedFocus = projection.RecommendedFocus,
                recentScores,
                activePlan = plan is null ? null : new { plan.Version, plan.WeakSkillFocus, plan.TotalWeeks },
                openHandoffs,
                generatedAt = clock.GetUtcNow()
            });
        })
        .WithName("GetTutorSessionBrief");

        return app;
    }
}

file static class CompanionTutorBriefHttpContextExtensions
{
    internal static string UserId(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated user id is required.");
}

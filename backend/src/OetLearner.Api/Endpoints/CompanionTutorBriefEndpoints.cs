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
            ICompanionMemoryService memory,
            IErrorDnaService errorDna,
            TimeProvider clock,
            CancellationToken ct) =>
        {
            var session = await db.TutoringSessions.AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == sessionId, ct);
            if (session is null)
                return new ApiErrorResult(404, "session_not_found", "Tutoring session not found.");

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

            var weaknesses = await errorDna.TopWeaknessesAsync(session.LearnerUserId, 5, ct);

            var memoryEntries = await memory.GetCurrentAsync(session.LearnerUserId, CompanionMemoryLayers.Learning, ct);
            var recentScores = memoryEntries
                .Where(m => m.ConfirmedAt != null)
                .OrderByDescending(m => m.RecordedAt)
                .Take(6)
                .Select(m => new { subtest = m.Subtest, kind = m.Kind, content = m.Content, recordedAt = m.RecordedAt })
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
                topWeaknesses = weaknesses
                    .Select(w => new { w.Category, w.Subtest, w.Pattern, w.EvidenceCount, w.MasteryScore })
                    .ToList(),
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

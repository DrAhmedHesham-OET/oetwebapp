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

            var viewerId = http.UserId();
            if (!http.User.IsInRole("admin") && viewerId != session.ExpertUserId)
                return Results.Forbid();

            // F-108 — the shared evidence projection: the brief and the handoff
            // summary read the SAME scores/weaknesses/focus source.
            var projection = await evidence.BuildAsync(session.LearnerUserId, ct);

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
                // F-108 — adherence and open questions, computed in the shared
                // projection so the brief, the handoff summary and the companion
                // all read the same numbers.
                adherence = projection.Adherence is null
                    ? null
                    : new
                    {
                        projection.Adherence.Value.WindowDays,
                        projection.Adherence.Value.ItemsDue,
                        projection.Adherence.Value.ItemsCompleted,
                        completionPercent = projection.Adherence.Value.ItemsDue == 0
                            ? (double?)null
                            : Math.Round(100.0 * projection.Adherence.Value.ItemsCompleted / projection.Adherence.Value.ItemsDue, 1),
                    },
                openQuestions = projection.OpenQuestions,
                openHandoffs,
                generatedAt = clock.GetUtcNow()
            });
        })
        .WithName("GetTutorSessionBrief");

        // F-124 — the assigned tutor's post-session note. Saved on the session AND
        // fed into the learner's companion memory with tutor_note provenance, so
        // Sami teaches from what the tutor actually wrote. Re-recording supersedes
        // the previous note (the correction path); the learner's scoped delete
        // (DELETE /v1/companion/memory/entries/{id}) still works on it. Admin or
        // the ASSIGNED expert only — another tutor's id reads as 404/403.
        group.MapPost("/sessions/{sessionId}/notes", async (
            HttpContext http,
            string sessionId,
            TutorNoteRequest request,
            LearnerDbContext db,
            ICompanionMemoryService memory,
            TimeProvider clock,
            CancellationToken ct) =>
        {
            var session = await db.TutoringSessions
                .FirstOrDefaultAsync(s => s.Id == sessionId, ct);
            if (session is null)
                return new ApiErrorResult(404, "session_not_found", "Tutoring session not found.");

            var viewerId = http.UserId();
            var isAdmin = http.User.IsInRole("admin");
            if (!isAdmin && viewerId != session.ExpertUserId)
                return Results.Forbid();

            var note = (request.Note ?? string.Empty).Trim();
            if (note.Length < 3)
                return new ApiErrorResult(400, "note_required", "Write the session note (at least 3 characters).");

            var now = clock.GetUtcNow();
            session.ExpertNotes = note.Length > 4000 ? note[..4000] : note;

            var subtest = string.IsNullOrWhiteSpace(session.SubtestFocus)
                ? "general"
                : session.SubtestFocus.Trim().ToLowerInvariant();
            await memory.RecordAsync(
                session.LearnerUserId,
                CompanionMemoryLayers.Learning,
                "tutor_note",
                subtest,
                note.Length > 1024 ? note[..1024] : note,
                System.Text.Json.JsonSerializer.Serialize(new
                {
                    sessionId = session.Id,
                    tutor = isAdmin ? viewerId : session.ExpertUserId,
                    scheduledAt = session.ScheduledAt,
                }),
                provenanceType: "tutor_note",
                provenanceId: session.Id,
                confirmedAt: now,
                ct);

            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"audit-{Guid.NewGuid():N}",
                OccurredAt = now,
                ActorId = viewerId,
                ActorName = http.User.Identity?.Name ?? viewerId,
                Action = "tutoring.session_note_recorded",
                ResourceType = "TutoringSession",
                ResourceId = session.Id,
                Details = $"learner={session.LearnerUserId}; subtest={subtest}; characters={note.Length}",
            });
            await db.SaveChangesAsync(ct);

            return Results.Ok(new
            {
                sessionId = session.Id,
                noteSaved = true,
                memoryScope = "learning/tutor_note — visible to the learner's companion, deletable by the learner",
            });
        }).RequireRateLimiting("PerUserWrite");

        return app;
    }
}

file static class CompanionTutorBriefHttpContextExtensions
{
    internal static string UserId(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated user id is required.");
}

/// <summary>F-124 — the assigned tutor's post-session note. Stored on the session
/// and fed into the learner's companion memory with tutor_note provenance.</summary>
public sealed record TutorNoteRequest(string? Note);

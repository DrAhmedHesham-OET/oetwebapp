using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Companion;

namespace OetLearner.Api.Endpoints;

public static class CompanionTutorBriefEndpoints
{
    // F-123 — session states, in the entity's own vocabulary (TutoringSession.State).
    private static readonly string[] TutorSessionLiveStates = { "booked", "confirmed", "in_progress" };
    private static readonly string[] TutorSessionPastStates = { "completed", "cancelled", "no_show" };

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
                adherence = projection.Adherence is { } ad
                    ? new
                    {
                        ad.WindowDays,
                        ad.ItemsDue,
                        ad.ItemsCompleted,
                        completionPercent = ad.ItemsDue == 0
                            ? (double?)null
                            : Math.Round(100.0 * ad.ItemsCompleted / ad.ItemsDue, 1),
                    }
                    : null,
                openQuestions = projection.OpenQuestions,
                openHandoffs,
                generatedAt = clock.GetUtcNow()
            });
        })
        .WithName("GetTutorSessionBrief");

        // F-123 — the tutor's companion sessions worklist. The brief above was
        // written staff-only, but nothing ever listed the sessions to open it
        // from: admin sees every session, a tutor sees only the sessions
        // assigned to them (the same assigned-expert check as the brief).
        // Live states come soonest-first because that is the order a tutor
        // works them; an explicit past-state filter flips to most-recent-first
        // so a finished-session history reads newest-first.
        group.MapGet("/sessions", async (
            HttpContext http,
            LearnerDbContext db,
            TimeProvider clock,
            string? state,
            int? take,
            CancellationToken ct) =>
        {
            var viewerId = http.UserId();
            var isAdmin = http.User.IsInRole("admin");
            var pageSize = Math.Clamp(take ?? 50, 1, 100);

            List<string> states;
            if (!string.IsNullOrWhiteSpace(state))
            {
                states = state
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(s => s.ToLowerInvariant())
                    .Distinct()
                    .ToList();
                if (states.Any(s => !TutorSessionLiveStates.Contains(s) && !TutorSessionPastStates.Contains(s)))
                {
                    return new ApiErrorResult(400, "invalid_state",
                        "Unknown session state. Live states: booked, confirmed, in_progress. Past states: completed, cancelled, no_show.");
                }
            }
            else
            {
                states = TutorSessionLiveStates.ToList();
            }

            var query = db.TutoringSessions.AsNoTracking().Where(s => states.Contains(s.State));
            if (!isAdmin)
                query = query.Where(s => s.ExpertUserId == viewerId);

            var ordered = states.All(TutorSessionPastStates.Contains)
                ? query.OrderByDescending(s => s.ScheduledAt)
                : query.OrderBy(s => s.ScheduledAt);

            var sessions = await ordered.Take(pageSize).ToListAsync(ct);

            // One round of lookups for both sides of the session: the learner
            // (name, latest goal) and the assigned expert (name), so an admin's
            // all-sessions view still shows whose session it is.
            var peopleIds = sessions
                .SelectMany(s => new[] { s.LearnerUserId, s.ExpertUserId })
                .Distinct()
                .ToList();
            var people = peopleIds.Count == 0
                ? new Dictionary<string, LearnerUser>()
                : await db.Users.AsNoTracking()
                    .Where(u => peopleIds.Contains(u.Id))
                    .ToDictionaryAsync(u => u.Id, ct);
            var goalRows = peopleIds.Count == 0
                ? new List<LearnerGoal>()
                : await db.Goals.AsNoTracking()
                    .Where(g => peopleIds.Contains(g.UserId))
                    .ToListAsync(ct);
            var latestGoals = goalRows
                .GroupBy(g => g.UserId)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.UpdatedAt).First());

            var items = sessions.Select(s =>
            {
                people.TryGetValue(s.LearnerUserId, out var learner);
                people.TryGetValue(s.ExpertUserId, out var expert);
                latestGoals.TryGetValue(s.LearnerUserId, out var goal);
                return new
                {
                    sessionId = s.Id,
                    scheduledAt = s.ScheduledAt,
                    state = s.State,
                    subtestFocus = s.SubtestFocus,
                    durationMinutes = s.DurationMinutes,
                    learnerUserId = s.LearnerUserId,
                    learnerName = learner?.DisplayName,
                    professionId = goal?.ProfessionId ?? learner?.ActiveProfessionId,
                    examDate = goal?.TargetExamDate,
                    expertUserId = s.ExpertUserId,
                    expertName = expert?.DisplayName,
                    hasLearnerNotes = !string.IsNullOrWhiteSpace(s.LearnerNotes),
                    hasTutorNote = !string.IsNullOrWhiteSpace(s.ExpertNotes),
                };
            }).ToList();

            return Results.Ok(new
            {
                generatedAt = clock.GetUtcNow(),
                scope = isAdmin ? "all" : "assigned",
                states,
                truncated = sessions.Count == pageSize,
                items,
            });
        })
        .WithName("ListTutorCompanionSessions");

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

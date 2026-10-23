using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Read-only audit of the Speaking secondary reviewer (owner directive 23 Oct 2026). For the newest graded cards and Full Mocks it
/// returns the grader's provenance and the <c>_review</c> block stored beside the criterion rationales: the first assessor's
/// scores, what the reviewer proposed and why, what was applied, the mode and which provider/model reviewed. Writes nothing; no
/// learner identity is returned.
/// </summary>
public static class SpeakingReviewAuditEndpoints
{
    public sealed record SpeakingReviewAuditRow(
        string AssessmentId,
        string Kind,
        string SessionId,
        DateTimeOffset GeneratedAt,
        string Provider,
        string ModelId,
        string? GraderVersion,
        int Scaled,
        JsonElement? Review);

    public static IEndpointRouteBuilder MapSpeakingReviewAuditEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGroup("/v1/admin/speaking/review-audit")
            .RequireAuthorization("AdminOnly")
            .RequireRateLimiting("PerUser")
            .WithTags("Speaking reviewer audit")
            .MapGet("/", async (int? take, LearnerDbContext db, CancellationToken ct) =>
            {
                var n = Math.Clamp(take ?? 50, 1, 200);
                var cards = await db.SpeakingAiAssessments.AsNoTracking()
                    .OrderByDescending(a => a.GeneratedAt)
                    .Take(n)
                    .ToListAsync(ct);
                var exams = await db.SpeakingExamSessions.AsNoTracking()
                    .Where(e => e.CombinedAssessmentJson != null)
                    .OrderByDescending(e => e.UpdatedAt)
                    .Take(n)
                    .Select(e => e.CombinedAssessmentJson!)
                    .ToListAsync(ct);
                var rows = cards.Select(a => Row(a, "card"))
                    .Concat(exams.Select(Deserialize).OfType<SpeakingAiAssessment>().Select(a => Row(a, "full_mock")))
                    .OrderByDescending(r => r.GeneratedAt)
                    .Take(n)
                    .ToList();
                return Results.Ok(rows);
            })
            .WithName("SpeakingReviewAudit")
            .WithSummary("Newest Speaking grades with the secondary reviewer's proposals, reasons, applied changes and route. Read-only.")
            .WithAdminRead("AdminContentRead");
        return app;
    }

    private static SpeakingReviewAuditRow Row(SpeakingAiAssessment a, string kind)
        => new(a.Id, kind, a.SpeakingSessionId, a.GeneratedAt, a.Provider, a.ModelId, a.GraderVersion, a.EstimatedScaledScore, ReviewOf(a.PerCriterionRationalesJson));

    private static SpeakingAiAssessment? Deserialize(string json)
    {
        try { return JsonSerializer.Deserialize<SpeakingAiAssessment>(json); }
        catch (JsonException) { return null; }
    }

    private static JsonElement? ReviewOf(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("_review", out var review)
                ? review.Clone()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

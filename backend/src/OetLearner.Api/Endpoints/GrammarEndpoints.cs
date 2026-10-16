using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using OetLearner.Api.Data;
using OetLearner.Api.Services.Grammar;
using OetLearner.Api.Services.Rulebook;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Learner-facing Grammar API. Surfaces the canonical rulebook content from
/// rulebooks/grammar/{profession}/rulebook.v1.json so the existing app/grammar/
/// UI is no longer reading static stub content.
///
/// The 2026-05-27 audit flagged that this endpoint was MISSING despite 6
/// profession rulebooks existing on disk. This file closes that gap.
/// </summary>
public static class GrammarEndpoints
{
    public static IEndpointRouteBuilder MapGrammarEndpoints(this IEndpointRouteBuilder app)
    {
        var v1 = app.MapGroup("/v1").RequireAuthorization("LearnerOnly");
        var grammar = v1.MapGroup("/grammar");

        grammar.MapGet("/topics", async (
            HttpContext http,
            [FromQuery] string? profession,
            IGrammarRulebookService svc,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var prof = await RulebookProfessionParser.ResolveForLearnerAsync(profession, UserIdOf(http), db, ct);
            return Results.Ok(svc.GetTopics(prof));
        });

        grammar.MapGet("/topics/{sectionId}/lessons", async (
            HttpContext http,
            string sectionId,
            [FromQuery] string? profession,
            IGrammarRulebookService svc,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var prof = await RulebookProfessionParser.ResolveForLearnerAsync(profession, UserIdOf(http), db, ct);
            try
            {
                return Results.Ok(svc.GetLessonsForTopic(prof, sectionId));
            }
            catch (KeyNotFoundException ex)
            {
                return new ApiErrorResult(404, "grammar_topic_not_found", ApiErrorResult.SafeMessage(ex, "Grammar topic not found.")) { Exception = ex };
            }
        });

        // GET /v1/grammar/lessons/{lessonId} belongs to LearningContentEndpoints
        // (the shape the learner UI parses). A second rulebook-backed route on the
        // same template made every lesson request throw AmbiguousMatchException.

        return app;
    }

    private static string UserIdOf(HttpContext http)
        => http.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated user id is required.");
}

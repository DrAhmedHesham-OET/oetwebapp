using OetLearner.Api.Services.AiCommandCentre;
using OetLearner.Api.Services.AiCommandCentre.Qa;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// QA Lab of the AI Command Centre (owner specification v2.1, sections 05 and 13, acceptance tests AT-W3, AT-G7, AT-X2, AT-X7, AT-X10, AT-X14). Permission
/// tiers follow the Command Centre's matrix: reading and recording a human sample review = <c>AdminAiccReview</c>; adding cases, starting evaluations, recording
/// incidents and committing a sample = <c>AdminAiccEdit</c>; archiving or deleting a case = <c>AdminSystemAdmin</c>. The services enforce the same rules again.
/// Nothing here touches candidate marking, and none of it calls a provider directly: an evaluation queues reviews through the review engine.
/// </summary>
public static class AiccQaEndpoints
{
    public sealed record ArchiveRequest(bool Archived);
    public sealed record FromIncidentRequest(string IncidentId, string? Name, string? CorrectedContentJson);
    public sealed record IncidentStatusRequest(string Status, string? Note);
    public sealed record SampleReviewRequest(string Outcome, string? Note);

    public static RouteGroupBuilder MapAiccQa(this RouteGroupBuilder g)
    {
        var qa = g.MapGroup("/qa");

        qa.MapGet("/overview", async (IAiccQaEvaluationService evaluations, CancellationToken ct)
                => Results.Ok(await evaluations.OverviewAsync(ct)))
            .WithAdminRead("AdminAiccReview");

        // ── Golden cases (F10) ──────────────────────────────────────────────
        qa.MapGet("/cases", async (string? skill, string? status, IAiccQaCaseService cases, CancellationToken ct)
                => Results.Ok(new { items = await cases.ListCasesAsync(skill, status, ct) }))
            .WithAdminRead("AdminAiccReview");

        qa.MapGet("/cases/{id}", async (string id, IAiccQaCaseService cases, CancellationToken ct)
                => Results.Ok(await cases.GetCaseAsync(id, ct)))
            .WithAdminRead("AdminAiccReview");

        qa.MapGet("/cases/{id}/history", async (string id, IAiccQaEvaluationService evaluations, CancellationToken ct)
                => Results.Ok(new { items = await evaluations.CaseHistoryAsync(id, ct) }))
            .WithAdminRead("AdminAiccReview");

        qa.MapPost("/cases", async (AiccQaCaseInput body, HttpContext http, IAiccQaCaseService cases, CancellationToken ct)
                => Results.Ok(await cases.CreateCaseAsync(body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        qa.MapPost("/cases/{id}/archive", async (string id, ArchiveRequest body, HttpContext http, IAiccQaCaseService cases, CancellationToken ct)
                => Results.Ok(await cases.SetCaseArchivedAsync(id, body.Archived, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        qa.MapDelete("/cases/{id}", async (string id, HttpContext http, IAiccQaCaseService cases, CancellationToken ct) =>
            {
                await cases.DeleteAsync(id, AiccActor.FromPrincipal(http.User), ct);
                return Results.Ok(new { deleted = true });
            })
            .WithAdminWrite("AdminSystemAdmin");

        // ── Regression cases (F13, AT-X10) ──────────────────────────────────
        qa.MapGet("/regressions", async (string? status, IAiccQaCaseService cases, CancellationToken ct)
                => Results.Ok(new { items = await cases.ListRegressionsAsync(status, ct) }))
            .WithAdminRead("AdminAiccReview");

        qa.MapGet("/regressions/{id}", async (string id, IAiccQaCaseService cases, CancellationToken ct)
                => Results.Ok(await cases.GetRegressionAsync(id, ct)))
            .WithAdminRead("AdminAiccReview");

        qa.MapGet("/regressions/{id}/history", async (string id, IAiccQaEvaluationService evaluations, CancellationToken ct)
                => Results.Ok(new { items = await evaluations.CaseHistoryAsync(id, ct) }))
            .WithAdminRead("AdminAiccReview");

        qa.MapPost("/regressions", async (AiccQaRegressionInput body, HttpContext http, IAiccQaCaseService cases, CancellationToken ct)
                => Results.Ok(await cases.CreateRegressionAsync(body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        qa.MapPost("/regressions/from-missed", async (AiccQaFromMissedRequest body, HttpContext http, IAiccQaEvaluationService evaluations, CancellationToken ct)
                => Results.Ok(await evaluations.RegressionFromMissedAsync(body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        qa.MapPost("/regressions/from-incident", async (FromIncidentRequest body, HttpContext http, IAiccQaIncidentService incidents, CancellationToken ct)
                => Results.Ok(await incidents.ToRegressionAsync(body.IncidentId, body.Name, body.CorrectedContentJson, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        qa.MapPost("/regressions/{id}/archive", async (string id, ArchiveRequest body, HttpContext http, IAiccQaCaseService cases, CancellationToken ct)
                => Results.Ok(await cases.SetRegressionArchivedAsync(id, body.Archived, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // ── Evaluation runs (AT-W3, AT-G7, AT-X7) ───────────────────────────
        // What a run would do and which switch blocks it. Writes nothing.
        qa.MapPost("/evaluations/preview", async (AiccQaEvaluationRequest body, IAiccQaEvaluationService evaluations, CancellationToken ct)
                => Results.Ok(await evaluations.PreviewAsync(body, ct)))
            .WithAdminRead("AdminAiccReview");

        qa.MapPost("/evaluations", async (AiccQaEvaluationRequest body, HttpContext http, IAiccQaEvaluationService evaluations, CancellationToken ct)
                => Results.Ok(await evaluations.StartAsync(body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        qa.MapGet("/evaluations", async (int? take, IAiccQaEvaluationService evaluations, CancellationToken ct)
                => Results.Ok(new { items = await evaluations.ListAsync(take ?? 50, ct) }))
            .WithAdminRead("AdminAiccReview");

        // Live metrics, computed read-only from the finished reviews.
        qa.MapGet("/evaluations/{id}", async (string id, IAiccQaEvaluationService evaluations, CancellationToken ct)
                => Results.Ok(await evaluations.GetAsync(id, ct)))
            .WithAdminRead("AdminAiccReview");

        qa.MapPost("/evaluations/{id}/archive-cases", async (string id, HttpContext http, IAiccQaEvaluationService evaluations, CancellationToken ct)
                => Results.Ok(await evaluations.ArchiveCasesAsync(id, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        // ── Post-release escapes (F13) ──────────────────────────────────────
        qa.MapGet("/incidents", async (string? status, IAiccQaIncidentService incidents, CancellationToken ct)
                => Results.Ok(new { items = await incidents.ListAsync(status, ct) }))
            .WithAdminRead("AdminAiccReview");

        qa.MapGet("/incidents/{id}", async (string id, IAiccQaIncidentService incidents, CancellationToken ct)
                => Results.Ok(await incidents.GetAsync(id, ct)))
            .WithAdminRead("AdminAiccReview");

        qa.MapPost("/incidents", async (AiccQaIncidentInput body, HttpContext http, IAiccQaIncidentService incidents, CancellationToken ct)
                => Results.Ok(await incidents.CreateAsync(body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        qa.MapPost("/incidents/{id}/status", async (string id, IncidentStatusRequest body, HttpContext http, IAiccQaIncidentService incidents, CancellationToken ct)
                => Results.Ok(await incidents.SetStatusAsync(id, body.Status, body.Note, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        qa.MapGet("/escapes", async (int? days, IAiccQaIncidentService incidents, CancellationToken ct)
                => Results.Ok(await incidents.EscapesAsync(days ?? 365, ct)))
            .WithAdminRead("AdminAiccReview");

        // ── Disagreement mining (F15): read only ────────────────────────────
        qa.MapGet("/disagreements", async (DateTimeOffset? since, DateTimeOffset? until, string? skill, bool? includeQa, IAiccQaDisagreementService disagreements, CancellationToken ct)
                => Results.Ok(await disagreements.ReportAsync(since, until, skill, includeQa ?? false, ct)))
            .WithAdminRead("AdminAiccReview");

        // ── Human sampling policy (F24, AT-X14) ─────────────────────────────
        qa.MapGet("/sampling/policy", async (IAiccQaSamplingService sampling, CancellationToken ct)
                => Results.Ok(await sampling.PolicyAsync(ct)))
            .WithAdminRead("AdminAiccReview");

        qa.MapGet("/sampling/preview", async (DateTimeOffset? start, DateTimeOffset? end, string? skill, string? seed, IAiccQaSamplingService sampling, CancellationToken ct) =>
            {
                var periodEnd = end ?? DateTimeOffset.UtcNow;
                var periodStart = start ?? periodEnd.AddDays(-30);
                return Results.Ok(await sampling.PreviewAsync(new AiccQaSamplingRequest(periodStart, periodEnd, skill, seed, null), ct));
            })
            .WithAdminRead("AdminAiccReview");

        qa.MapPost("/sampling/commit", async (AiccQaSamplingRequest body, HttpContext http, IAiccQaSamplingService sampling, CancellationToken ct)
                => Results.Ok(await sampling.CommitAsync(body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        qa.MapGet("/sampling/records", async (IAiccQaSamplingService sampling, CancellationToken ct)
                => Results.Ok(new { items = await sampling.ListRecordsAsync(ct) }))
            .WithAdminRead("AdminAiccReview");

        qa.MapGet("/sampling/records/{id}", async (string id, IAiccQaSamplingService sampling, CancellationToken ct)
                => Results.Ok(await sampling.GetRecordAsync(id, ct)))
            .WithAdminRead("AdminAiccReview");

        qa.MapGet("/sampling/records/{id}/verify", async (string id, IAiccQaSamplingService sampling, CancellationToken ct)
                => Results.Ok(await sampling.VerifyAsync(id, ct)))
            .WithAdminRead("AdminAiccReview");

        qa.MapGet("/sampling/pending", async (IAiccQaSamplingService sampling, CancellationToken ct)
                => Results.Ok(new { items = await sampling.PendingAsync(ct) }))
            .WithAdminRead("AdminAiccReview");

        qa.MapPost("/sampling/records/{id}/items/{versionId}/review",
                async (string id, string versionId, SampleReviewRequest body, HttpContext http, IAiccQaSamplingService sampling, CancellationToken ct)
                    => Results.Ok(await sampling.ReviewItemAsync(id, versionId, body.Outcome, body.Note, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccReview");

        // On-demand proof of the lab's own measurement rules through the real pure functions. Writes nothing, calls no provider, never runs in CI.
        qa.MapPost("/self-check", () => Results.Ok(AiccQaSelfCheck.Run()))
            .WithAdminWrite("AdminAiccReview");

        return g;
    }
}

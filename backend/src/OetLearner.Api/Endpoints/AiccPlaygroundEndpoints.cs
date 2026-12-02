using OetLearner.Api.Services.AiCommandCentre;
using OetLearner.Api.Services.AiCommandCentre.Playground;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// AI Command Centre: Playground, operations extras, governance records and candidate issue intake (owner specification v2.1, 12 Nov 2026). Mapped onto the existing
/// <c>/v1/admin/ai-command-centre</c> group. Permission tiers follow the spec matrix: reading = <c>AdminAiccReview</c>; running the Playground, saving drafts and opening or updating
/// QA cases = <c>AdminAiccEdit</c>; approving candidate-data use, provider statement figures and every governance record = <c>AdminSystemAdmin</c>. The services enforce the same
/// rules again. Every paid call goes through <c>IAiccModelCaller</c>. No endpoint returns a provider key, and nothing here touches candidate marking or a candidate-facing runtime.
/// </summary>
public static class AiccPlaygroundEndpoints
{
    public sealed record EstimateRequest(string Kind, int Count, string? Provider, string? Model);
    public sealed record ApprovalDecisionRequest(string Decision, string Reason);
    public sealed record ExplainRequest(string Explanation);

    public static RouteGroupBuilder MapAiccPlayground(this RouteGroupBuilder g)
    {
        // ── Playground: manual, compare and smart modes ─────────────────────
        g.MapGet("/playground/catalogue", async (IAiccPgPlaygroundService svc, CancellationToken ct)
                => Results.Ok(await svc.GetCatalogueAsync(ct)))
            .WithAdminRead("AdminAiccReview");

        // Pure scan: shows what the privacy gate found and decided before any provider is called.
        g.MapPost("/playground/privacy-scan", async (AiccPgPrivacyRequest body, IAiccPgPlaygroundService svc, CancellationToken ct)
                => Results.Ok(await svc.PreviewPrivacyAsync(body, ct)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapPost("/playground/run", async (AiccPgRunRequest body, HttpContext http, IAiccPgPlaygroundService svc, CancellationToken ct)
                => Results.Ok(await svc.RunAsync(body, "manual", AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        // Compare mode is stateless: the screen calls generate once per model, then review once per output, so every call is one provider call with its own ledger entry.
        g.MapPost("/playground/compare/generate", async (AiccPgRunRequest body, HttpContext http, IAiccPgPlaygroundService svc, CancellationToken ct)
                => Results.Ok(await svc.RunAsync(body, "compare", AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapPost("/playground/compare/review", async (AiccPgCompareReviewRequest body, HttpContext http, IAiccPgPlaygroundService svc, CancellationToken ct)
                => Results.Ok(await svc.ReviewAsync(body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapPost("/playground/smart/route", (AiccPgRunRequest body, IAiccPgPlaygroundService svc)
                => Results.Ok(svc.RouteSmart(body)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapPost("/playground/smart/run", async (AiccPgRunRequest body, HttpContext http, IAiccPgPlaygroundService svc, CancellationToken ct)
                => Results.Ok(await svc.RunSmartAsync(body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        // A chosen or combined output becomes a NEW draft asset that must pass validation, review and human approval like any other.
        g.MapPost("/playground/save-draft", async (AiccPgSaveDraftRequest body, HttpContext http, IAiccPgPlaygroundService svc, CancellationToken ct)
                => Results.Ok(await svc.SaveDraftAsync(body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        // ── Candidate-data approvals (AT-X1) ────────────────────────────────
        g.MapGet("/playground/data-approvals", async (string? status, int? take, IAiccPgDataApprovalService svc, CancellationToken ct)
                => Results.Ok(new { items = await svc.ListAsync(status, take ?? 50, ct) }))
            .WithAdminRead("AdminAiccReview");

        g.MapPost("/playground/data-approvals", async (AiccPgApprovalRequest body, HttpContext http, IAiccPgDataApprovalService svc, CancellationToken ct)
                => Results.Ok(await svc.RequestAsync(body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapPost("/playground/data-approvals/{id}/decide", async (string id, ApprovalDecisionRequest body, HttpContext http, IAiccPgDataApprovalService svc, CancellationToken ct)
                => Results.Ok(await svc.DecideAsync(id, body.Decision, body.Reason, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // ── Operations: provider status, model catalogue, spend alerts, estimates, errors ──
        g.MapGet("/ops/provider-board", async (IAiccPgOperationsService ops, CancellationToken ct)
                => Results.Ok(new { items = await ops.ProviderBoardAsync(ct) }))
            .WithAdminRead("AdminAiccReview");

        g.MapGet("/ops/model-catalogue", async (IAiccPgOperationsService ops, CancellationToken ct)
                => Results.Ok(new { items = await ops.ModelCatalogueAsync(ct) }))
            .WithAdminRead("AdminAiccReview");

        g.MapGet("/ops/spend-alerts", async (IAiccPgOperationsService ops, CancellationToken ct)
                => Results.Ok(await ops.SpendAlertsAsync(ct)))
            .WithAdminRead("AdminAiccReview");

        // A pre-run batch estimate: calls times the average cost of recent successful ledger calls. Reads the ledger only; calls no provider.
        g.MapPost("/ops/estimate", async (EstimateRequest body, IAiccPgOperationsService ops, CancellationToken ct)
                => Results.Ok(await ops.EstimateAsync(body.Kind, body.Count, body.Provider, body.Model, ct)))
            .WithAdminWrite("AdminAiccReview");

        g.MapGet("/ops/errors", async (int? take, IAiccPgOperationsService ops, CancellationToken ct)
                => Results.Ok(await ops.ErrorsAsync(take ?? 0, ct)))
            .WithAdminRead("AdminAiccReview");

        // The included credit left on the API-credit grants entered on AI Pipelines (read-only; never read from a provider).
        g.MapGet("/ops/credit-balance", async (IAiccPgOperationsService ops, CancellationToken ct)
                => Results.Ok(await ops.CreditBalanceAsync(ct)))
            .WithAdminRead("AdminAiccReview");

        // ── Cost benchmark (owner quality audit brief, 1 Dec 2026, section 09): Super Admin only, run by the ai-worker, never scheduled ──
        g.MapGet("/ops/benchmarks/operations", (IAiccPgBenchmarkService svc)
                => Results.Ok(svc.Catalogue()))
            .WithAdminRead("AdminAiccReview");

        // The estimate before the click. Reads the ledger and the stored inputs only; calls no provider.
        g.MapPost("/ops/benchmarks/estimate", async (AiccPgBenchRequest body, IAiccPgBenchmarkService svc, CancellationToken ct)
                => Results.Ok(await svc.EstimateAsync(body, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        g.MapPost("/ops/benchmarks", async (AiccPgBenchRequest body, HttpContext http, IAiccPgBenchmarkService svc, CancellationToken ct)
                => Results.Ok(await svc.StartAsync(body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        g.MapGet("/ops/benchmarks", async (int? take, IAiccPgBenchmarkService svc, CancellationToken ct)
                => Results.Ok(new { items = await svc.ListAsync(take ?? 20, ct) }))
            .WithAdminRead("AdminAiccReview");

        g.MapGet("/ops/benchmarks/{id}", async (string id, IAiccPgBenchmarkService svc, CancellationToken ct)
                => Results.Ok(await svc.GetAsync(id, ct)))
            .WithAdminRead("AdminAiccReview");

        // One line per run. Cells a spreadsheet would read as a formula are written as text.
        g.MapGet("/ops/benchmarks/{id}/export.csv", async (string id, HttpContext http, IAiccPgBenchmarkService svc, CancellationToken ct) =>
            {
                var file = await svc.CsvAsync(id, AiccActor.FromPrincipal(http.User), ct);
                return Results.File(file.Bytes, "text/csv; charset=utf-8", file.FileName);
            })
            .WithAdminRead("AdminSystemAdmin");

        // ── Provider billing reconciliation (AT-G3) ─────────────────────────
        g.MapGet("/ops/reconciliation", async (string? provider, int? days, int? take, IAiccPgReconciliationService svc, CancellationToken ct)
                => Results.Ok(await svc.ReportAsync(provider, days ?? 14, take ?? 50, ct)))
            .WithAdminRead("AdminAiccReview");

        // One chosen period (first and last UTC date): ledger totals, the typed statement figure, funding and account totals, calls with no job, and the efficiency figures.
        // Reads the ledger and the typed statements only; calls no provider.
        g.MapGet("/ops/reconciliation/period", async (string? provider, string? from, string? to, IAiccPgReconciliationService svc, CancellationToken ct)
                => Results.Ok(await svc.PeriodAsync(provider, from, to, ct)))
            .WithAdminRead("AdminAiccReview");

        g.MapPost("/ops/reconciliation/statements", async (AiccPgStatementInput body, HttpContext http, IAiccPgReconciliationService svc, CancellationToken ct)
                => Results.Ok(await svc.AddStatementAsync(body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        g.MapPost("/ops/reconciliation/statements/{id}/explain", async (string id, ExplainRequest body, HttpContext http, IAiccPgReconciliationService svc, CancellationToken ct)
                => Results.Ok(await svc.ExplainAsync(id, body.Explanation, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // ── Governance registers (retention, processors, backups, restores) ──
        g.MapGet("/governance/schema", (IAiccPgGovernanceService svc)
                => Results.Ok(new { registers = svc.Schema() }))
            .WithAdminRead("AdminAiccReview");

        // Features that are listed in the specification but deliberately NOT built (F11, F12).
        g.MapGet("/governance/deferred", ()
                => Results.Ok(new { items = AiccPgDeferred.Items }))
            .WithAdminRead("AdminAiccReview");

        g.MapGet("/governance/{register}", async (string register, int? take, IAiccPgGovernanceService svc, CancellationToken ct)
                => Results.Ok(new { items = await svc.ListAsync(register, take ?? 200, ct) }))
            .WithAdminRead("AdminAiccReview");

        g.MapPost("/governance/{register}", async (string register, AiccPgRecordInput body, HttpContext http, IAiccPgGovernanceService svc, CancellationToken ct)
                => Results.Ok(await svc.CreateAsync(register, body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        g.MapPut("/governance/{register}/{id}", async (string register, string id, AiccPgRecordInput body, HttpContext http, IAiccPgGovernanceService svc, CancellationToken ct)
                => Results.Ok(await svc.UpdateAsync(register, id, body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // ── Candidate issue intake (F14), backend only ──────────────────────
        // An administrator records a problem a candidate reported about an item. The learner-facing "report a problem" control is not built: the learner UI freeze applies.
        g.MapPost("/intake/reports", async (AiccPgReportInput body, HttpContext http, IAiccPgIntakeService svc, CancellationToken ct)
                => Results.Ok(await svc.CreateAsync(body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapGet("/intake/cases", async (string? status, int? take, IAiccPgIntakeService svc, CancellationToken ct)
                => Results.Ok(new { items = await svc.ListAsync(status, take ?? 100, ct) }))
            .WithAdminRead("AdminAiccReview");

        g.MapGet("/intake/cases/{id}", async (string id, IAiccPgIntakeService svc, CancellationToken ct)
                => Results.Ok(await svc.GetAsync(id, ct)))
            .WithAdminRead("AdminAiccReview");

        g.MapPatch("/intake/cases/{id}", async (string id, AiccPgCaseUpdate body, HttpContext http, IAiccPgIntakeService svc, CancellationToken ct)
                => Results.Ok(await svc.UpdateAsync(id, body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        return g;
    }
}

using Microsoft.AspNetCore.Mvc;
using OetLearner.Api.Services;
using OetLearner.Api.Services.AiCommandCentre;
using OetLearner.Api.Services.AiCommandCentre.Knowledge;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Knowledge centre of the AI Command Centre (owner specification v2.1, section 10): the source register with provenance, versions, injection-safe import,
/// approval and rollback, the future Reading and Listening slots, and the OFFICIAL_CRITERION / HOUSE_STYLE / UNVERIFIED rule classes. Permission tiers follow
/// the specification: reading = <c>AdminAiccReview</c>; drafting, importing and rule drafts = <c>AdminAiccEdit</c>; approving a version, rolling back,
/// retiring and activating a rule classification = <c>AdminSystemAdmin</c> (Super Admin). The services enforce the same rules again. Nothing here changes a
/// bundle, an asset or any candidate-facing runtime.
/// </summary>
public static class AiccKnowledgeEndpoints
{
    /// <summary>The hard ceiling for one import request: the largest value the 'Largest knowledge upload' tunable accepts (50 MB) plus room for the form
    /// fields. The live limit from the tunable is still checked before anything is read.</summary>
    private const long MaxImportRequestBytes = 51L * 1024 * 1024;

    public sealed record SourceBody(
        string? Title, string? Kind, string? Skill, string? Profession, string[]? Tags, string? VersionLabel,
        string? SuppliedBy, string? Origin, DateTimeOffset? SuppliedAt, string? Text);

    public sealed record ApproveVersionBody(string Reason, bool AcknowledgeSignals);
    public sealed record RollbackSourceBody(int TargetVersion, string Reason);
    public sealed record KbReasonBody(string Reason);
    public sealed record RuleBody(string? RuleId, string? Skill, string? Profession, string? Class, string? Title, string? Rationale, string? SourceReference);
    public sealed record ActivateRuleBody(string GoldenSetRunRef, string Reason);
    public sealed record ImportRulesBody(string? Skill, string? Profession, bool DryRun);

    private static AiccKbSourceInput ToInput(SourceBody b)
        => new(b.Title, b.Kind, b.Skill, b.Profession, b.Tags, b.VersionLabel, b.SuppliedBy, b.Origin, b.SuppliedAt, b.Text);

    private static AiccKbRuleInput ToInput(RuleBody b) => new(b.RuleId, b.Skill, b.Profession, b.Class, b.Title, b.Rationale, b.SourceReference);

    public static RouteGroupBuilder MapAiccKnowledge(this RouteGroupBuilder g)
    {
        var k = g.MapGroup("/knowledge");

        // What an import accepts, read from the live tunables (never a secret).
        k.MapGet("/settings", () => Results.Ok(new
            {
                maxUploadMegabytes = Tunables.AiccKbMaxUploadMegabytes.Value,
                allowedExtensions = Tunables.AiccKbAllowedExtensions.Value,
                maxTextChars = Tunables.AiccKbMaxTextChars.Value,
                paidOcrAllowed = Tunables.AiccKbAllowPaidOcr.Value,
                sourceKinds = AiccKbSourceKinds.All,
                skills = AiccKbSkills.All,
                ruleClasses = AiccKbRuleClasses.All,
                tunablesPage = "/admin/settings/tunables",
            }))
            .WithAdminRead("AdminAiccReview");

        // ── Source register ─────────────────────────────────────────────────
        k.MapGet("/sources", async (string? skill, string? profession, string? status, string? kind, string? tag, string? search, int? take, IAiccKnowledgeService svc, CancellationToken ct)
                => Results.Ok(new { items = await svc.ListAsync(new AiccKbSourceQuery(skill, profession, status, kind, tag, search, take ?? 50), ct) }))
            .WithAdminRead("AdminAiccReview");

        k.MapGet("/sources/{sourceId}", async (string sourceId, IAiccKnowledgeService svc, CancellationToken ct)
                => Results.Ok(await svc.GetAsync(sourceId, ct)))
            .WithAdminRead("AdminAiccReview");

        k.MapGet("/sources/{sourceId}/versions/{versionNumber:int}", async (string sourceId, int versionNumber, IAiccKnowledgeService svc, CancellationToken ct)
                => Results.Ok(await svc.GetVersionAsync(sourceId, versionNumber, ct)))
            .WithAdminRead("AdminAiccReview");

        k.MapGet("/sources/{sourceId}/diff", async (string sourceId, int fromVersion, int toVersion, IAiccKnowledgeService svc, CancellationToken ct)
                => Results.Ok(await svc.DiffAsync(sourceId, fromVersion, toVersion, ct)))
            .WithAdminRead("AdminAiccReview");

        k.MapPost("/sources", async (SourceBody body, HttpContext http, IAiccKnowledgeService svc, CancellationToken ct)
                => Results.Ok(await svc.CreateAsync(ToInput(body), AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        k.MapPost("/sources/{sourceId}/versions", async (string sourceId, SourceBody body, HttpContext http, IAiccKnowledgeService svc, CancellationToken ct)
                => Results.Ok(await svc.AddVersionAsync(sourceId, ToInput(body), AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        // PDF, Word or text. The result is always a DRAFT; the extracted text is untrusted data and its injection signals are returned with it.
        k.MapPost("/sources/import", async (HttpContext http, IFormFile file, IAiccKnowledgeService svc, CancellationToken ct) =>
            {
                var maxBytes = (long)Tunables.AiccKbMaxUploadMegabytes.Value * 1024 * 1024;
                if (file.Length > maxBytes)
                    throw ApiException.Validation("aicc_kb_file_too_large", $"The file is larger than the {Tunables.AiccKbMaxUploadMegabytes.Value} MB limit (Tunables: Largest knowledge upload).");

                var form = http.Request.Form;
                string? Field(string name) => form.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value.ToString()) ? value.ToString().Trim() : null;
                var tags = Field("tags")?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

                // One array of exactly the file's size (not a growing buffer plus a copy of it).
                var bytes = new byte[file.Length];
                await using (var stream = file.OpenReadStream()) await stream.ReadExactlyAsync(bytes, ct);
                var input = new AiccKbImportInput(Field("sourceId"), Field("title"), Field("kind"), Field("skill"), Field("profession"), tags, Field("versionLabel"),
                    Field("suppliedBy"), Field("origin"));
                return Results.Ok(await svc.ImportAsync(input, file.FileName, file.ContentType, bytes, AiccActor.FromPrincipal(http.User), ct));
            })
            .WithMetadata(new RequestSizeLimitAttribute(MaxImportRequestBytes), new RequestFormLimitsAttribute { MultipartBodyLengthLimit = MaxImportRequestBytes })
            .DisableAntiforgery().WithAdminWrite("AdminAiccEdit");

        k.MapPost("/sources/{sourceId}/versions/{versionNumber:int}/approve",
                async (string sourceId, int versionNumber, ApproveVersionBody body, HttpContext http, IAiccKnowledgeService svc, CancellationToken ct)
                    => Results.Ok(await svc.ApproveAsync(sourceId, versionNumber, body.Reason, body.AcknowledgeSignals, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        k.MapPost("/sources/{sourceId}/rollback", async (string sourceId, RollbackSourceBody body, HttpContext http, IAiccKnowledgeService svc, CancellationToken ct)
                => Results.Ok(await svc.RollbackAsync(sourceId, body.TargetVersion, body.Reason, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        k.MapPost("/sources/{sourceId}/retire", async (string sourceId, KbReasonBody body, HttpContext http, IAiccKnowledgeService svc, CancellationToken ct)
                => Results.Ok(await svc.RetireAsync(sourceId, body.Reason, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // Future Reading / Listening slots. Nothing pending is ever shown as uploaded or approved.
        k.MapGet("/slots", async (IAiccKnowledgeService svc, CancellationToken ct) => Results.Ok(await svc.SlotsAsync(ct)))
            .WithAdminRead("AdminAiccReview");

        // On-demand proof that imported text stays data (F09). Writes nothing, calls no provider, never runs in CI.
        k.MapPost("/self-check", () => Results.Ok(AiccKbSelfCheck.Run()))
            .WithAdminWrite("AdminAiccReview");

        // ── Rule classes ────────────────────────────────────────────────────
        k.MapGet("/rules", async (string? skill, string? profession, string? @class, string? status, string? search, int? take, IAiccKbRuleService svc, CancellationToken ct)
                => Results.Ok(new { items = await svc.ListAsync(new AiccKbRuleQuery(skill, profession, @class, status, search, take ?? 100), ct) }))
            .WithAdminRead("AdminAiccReview");

        // Registered before the {id} route on purpose: only active OFFICIAL_CRITERION and HOUSE_STYLE rules are listed.
        k.MapGet("/rules/production-governing", async (string? skill, string? profession, IAiccKbRuleService svc, CancellationToken ct)
                => Results.Ok(await svc.ProductionGoverningAsync(skill, profession, ct)))
            .WithAdminRead("AdminAiccReview");

        k.MapGet("/rules/{id}", async (string id, IAiccKbRuleService svc, CancellationToken ct) => Results.Ok(await svc.GetAsync(id, ct)))
            .WithAdminRead("AdminAiccReview");

        k.MapGet("/rules/{id}/diff", async (string id, IAiccKbRuleService svc, CancellationToken ct) => Results.Ok(await svc.DiffAsync(id, ct)))
            .WithAdminRead("AdminAiccReview");

        k.MapPost("/rules", async (RuleBody body, HttpContext http, IAiccKbRuleService svc, CancellationToken ct)
                => Results.Ok(await svc.CreateAsync(ToInput(body), AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        k.MapPut("/rules/{id}", async (string id, RuleBody body, HttpContext http, IAiccKbRuleService svc, CancellationToken ct)
                => Results.Ok(await svc.UpdateAsync(id, ToInput(body), AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        k.MapPost("/rules/{id}/discard", async (string id, KbReasonBody body, HttpContext http, IAiccKbRuleService svc, CancellationToken ct)
                => Results.Ok(await svc.DiscardAsync(id, body.Reason, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        k.MapPost("/rules/{id}/activate", async (string id, ActivateRuleBody body, HttpContext http, IAiccKbRuleService svc, CancellationToken ct)
                => Results.Ok(await svc.ActivateAsync(id, body.GoldenSetRunRef, body.Reason, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // Suggested classes from an existing rulebook, read-only. Every row is a draft; nothing is activated.
        k.MapPost("/rules/import-suggestions", async (ImportRulesBody body, HttpContext http, IAiccKbRuleService svc, CancellationToken ct)
                => Results.Ok(await svc.ImportSuggestionsAsync(body.Skill ?? "", body.Profession, body.DryRun, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        return g;
    }
}

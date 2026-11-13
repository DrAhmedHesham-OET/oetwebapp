using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

public sealed record AiccWrExampleView(
    string Id, string Status, string Profession, string LetterType, IReadOnlyList<string> RuleIds, string Before, string After, string? Note,
    string? PromotionNote, string? SourceVersionId, string CreatedBy, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed record AiccWrSaveExampleRequest(
    string Profession, string LetterType, IReadOnlyList<string>? RuleIds, string Before, string After, string? Note, string? SourceVersionId);

/// <summary>Approved before/after corrections, tagged with profession, letter type and rule ids (spec section 06, AT-W10). A Content Editor proposes
/// one; only a Super Admin approves it; only an approved example is retrieved for generation, and its id is recorded on every asset it guided.
/// An approved example is NOT a rule: asking for a rule is a note for the Knowledge area, and nothing here ever activates a rule or changes a
/// rulebook version.</summary>
public interface IAiccWrExampleService
{
    Task<IReadOnlyList<AiccWrExampleView>> ListAsync(string? profession, string? letterType, string? status, int take, CancellationToken ct);
    Task<IReadOnlyList<AiccWrExampleRef>> RetrieveAsync(string profession, string letterType, int take, CancellationToken ct);
    Task<AiccWrExampleView> SaveAsync(AiccWrSaveExampleRequest request, AiccActor actor, CancellationToken ct);
    Task<AiccWrExampleView> ApproveAsync(string id, AiccActor actor, CancellationToken ct);
    Task<AiccWrExampleView> RetireAsync(string id, string reason, AiccActor actor, CancellationToken ct);
    Task<AiccWrExampleView> AddPromotionNoteAsync(string id, string note, AiccActor actor, CancellationToken ct);
}

public sealed class AiccWrExampleService(LearnerDbContext db, IAiccTransaction tx, IAiccAuditService audit) : IAiccWrExampleService
{
    private static int MaxTextChars => Tunables.AiccWrExampleMaxChars.Value;

    private sealed class Body
    {
        public string Skill { get; set; } = AiccSkills.Writing;
        public string Profession { get; set; } = "";
        public string LetterType { get; set; } = "";
        public List<string> RuleIds { get; set; } = [];
        public string Before { get; set; } = "";
        public string After { get; set; } = "";
        public string? Note { get; set; }
        public string? PromotionNote { get; set; }
        public string? SourceVersionId { get; set; }
        public string? ApprovedBy { get; set; }
        public DateTimeOffset? ApprovedAt { get; set; }
        public string? RetiredReason { get; set; }
    }

    private static Body ReadBody(AiccDocument doc) => JsonSupport.Deserialize(doc.BodyJson, new Body());

    private static AiccWrExampleView ToView(AiccDocument doc)
    {
        var b = ReadBody(doc);
        return new AiccWrExampleView(doc.Id, doc.Status ?? AiccWrConstants.ExampleProposed, b.Profession, b.LetterType, b.RuleIds, b.Before, b.After, b.Note,
            b.PromotionNote, b.SourceVersionId, doc.CreatedBy, doc.CreatedAt, doc.UpdatedAt);
    }

    private async Task<List<AiccDocument>> LoadAsync(string? status, int cap, CancellationToken ct)
    {
        var query = db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccDocumentKinds.ExampleCorrection);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(d => d.Status == status);
        return await query.OrderByDescending(d => d.UpdatedAt).Take(cap).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<AiccWrExampleView>> ListAsync(string? profession, string? letterType, string? status, int take, CancellationToken ct)
    {
        var rows = await LoadAsync(status, 500, ct);
        var wantProfession = AiccWrContentReader.CanonicalProfession(profession);
        var wantType = string.IsNullOrWhiteSpace(letterType) ? null : WritingLetterTypeTaxonomy.NormalizeCatalogueLetterType(letterType);
        return rows.Select(ToView)
            .Where(v => string.IsNullOrWhiteSpace(profession) || string.Equals(v.Profession, wantProfession, StringComparison.OrdinalIgnoreCase))
            .Where(v => wantType is null || string.Equals(v.LetterType, wantType, StringComparison.OrdinalIgnoreCase))
            .Take(Math.Clamp(take, 1, 200)).ToList();
    }

    public async Task<IReadOnlyList<AiccWrExampleRef>> RetrieveAsync(string profession, string letterType, int take, CancellationToken ct)
    {
        if (take <= 0) return [];
        var canonical = AiccWrContentReader.CanonicalProfession(profession);
        if (canonical is null) return [];
        var type = WritingLetterTypeTaxonomy.NormalizeCatalogueLetterType(letterType);
        var rows = await LoadAsync(AiccWrConstants.ExampleApproved, 500, ct);
        return rows.Select(d => (Doc: d, Body: ReadBody(d)))
            .Where(x => x.Body.Skill == AiccSkills.Writing && string.Equals(x.Body.Profession, canonical, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => string.Equals(x.Body.LetterType, type, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ThenByDescending(x => x.Doc.UpdatedAt)
            .Take(Math.Clamp(take, 1, 10))
            .Select(x => new AiccWrExampleRef(x.Doc.Id, x.Body.Note, x.Body.Before, x.Body.After, x.Body.RuleIds))
            .ToList();
    }

    public async Task<AiccWrExampleView> SaveAsync(AiccWrSaveExampleRequest request, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Proposing an example needs the Content Editor role.");
        var canonical = AiccWrContentReader.CanonicalProfession(request.Profession)
                        ?? throw ApiException.Validation("aicc_profession_unknown", "That profession is not one the platform rulebooks know.");
        if (!WritingLetterTypeTaxonomy.IsValidCatalogueLetterType(request.LetterType))
            throw ApiException.Validation("aicc_letter_type_invalid", "The letter type must be a catalogue code (LT-RR, LT-UR, LT-DG, LT-TR, LT-NM or LT-OT).");
        var before = (request.Before ?? "").Trim();
        var after = (request.After ?? "").Trim();
        if (before.Length == 0 || after.Length == 0 || before.Length > MaxTextChars || after.Length > MaxTextChars)
            throw ApiException.Validation("aicc_example_text_invalid", $"Both the before and the after text are required, at most {MaxTextChars} characters each.");
        if (string.Equals(before, after, StringComparison.Ordinal))
            throw ApiException.Validation("aicc_example_text_same", "The before and after text are identical, so there is nothing to learn from.");
        var ruleIds = (request.RuleIds ?? Array.Empty<string>()).Select(r => r?.Trim() ?? "").Where(r => r.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (ruleIds.Count > 20 || ruleIds.Any(r => r.Length > 64))
            throw ApiException.Validation("aicc_example_rules_invalid", "At most 20 rule ids of at most 64 characters each.");
        if ((request.Note?.Length ?? 0) > 1000) throw ApiException.Validation("aicc_example_note_long", "The note may be at most 1000 characters.");
        if ((request.SourceVersionId?.Length ?? 0) > 64) throw ApiException.Validation("aicc_reference_too_long", "The source version reference is too long.");

        var body = new Body
        {
            Profession = canonical, LetterType = WritingLetterTypeTaxonomy.NormalizeCatalogueLetterType(request.LetterType), RuleIds = ruleIds,
            Before = before, After = after, Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
            SourceVersionId = string.IsNullOrWhiteSpace(request.SourceVersionId) ? null : request.SourceVersionId.Trim(),
        };
        var id = await tx.RunAsync(async () =>
        {
            var now = AiccHash.NowMicros();
            var doc = new AiccDocument
            {
                Id = Guid.NewGuid().ToString("N"), Kind = AiccDocumentKinds.ExampleCorrection, RefId = body.SourceVersionId,
                Status = AiccWrConstants.ExampleProposed, BodyJson = JsonSupport.Serialize(body), CreatedBy = actor.Id, CreatedAt = now, UpdatedAt = now,
            };
            db.AiccDocuments.Add(doc);
            await audit.AppendAsync(actor, "example.proposed", "example", doc.Id, null,
                new { body.Profession, body.LetterType, body.RuleIds, body.SourceVersionId }, null, ct);
            await db.SaveChangesAsync(ct);
            return doc.Id;
        }, ct);
        return await GetAsync(id, ct);
    }

    public async Task<AiccWrExampleView> ApproveAsync(string id, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin approves an example.");
        await tx.RunAsync(async () =>
        {
            var doc = await FindAsync(id, ct);
            if (doc.Status == AiccWrConstants.ExampleApproved) throw ApiException.Conflict("aicc_example_already_approved", "This example is already approved.");
            if (doc.Status == AiccWrConstants.ExampleRetired) throw ApiException.Conflict("aicc_example_retired", "A retired example cannot be approved again; propose a new one.");
            var body = ReadBody(doc);
            body.ApprovedBy = actor.Id;
            body.ApprovedAt = AiccHash.NowMicros();
            var before = new { doc.Status };
            doc.Status = AiccWrConstants.ExampleApproved;
            doc.BodyJson = JsonSupport.Serialize(body);
            doc.UpdatedAt = AiccHash.NowMicros();
            await audit.AppendAsync(actor, "example.approved", "example", doc.Id, before, new { doc.Status, body.Profession, body.LetterType }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return await GetAsync(id, ct);
    }

    public async Task<AiccWrExampleView> RetireAsync(string id, string reason, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin retires an example.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3) throw ApiException.Validation("aicc_reason_required", "A reason is required to retire an example.");
        await tx.RunAsync(async () =>
        {
            var doc = await FindAsync(id, ct);
            if (doc.Status == AiccWrConstants.ExampleRetired) throw ApiException.Conflict("aicc_example_retired", "This example is already retired.");
            var body = ReadBody(doc);
            body.RetiredReason = reason.Trim();
            var before = new { doc.Status };
            doc.Status = AiccWrConstants.ExampleRetired;
            doc.BodyJson = JsonSupport.Serialize(body);
            doc.UpdatedAt = AiccHash.NowMicros();
            await audit.AppendAsync(actor, "example.retired", "example", doc.Id, before, new { doc.Status }, reason, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return await GetAsync(id, ct);
    }

    public async Task<AiccWrExampleView> AddPromotionNoteAsync(string id, string note, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Adding a note needs the Content Editor role.");
        if (string.IsNullOrWhiteSpace(note) || note.Trim().Length < 5 || note.Length > 1000)
            throw ApiException.Validation("aicc_note_invalid", "Write a note of 5 to 1000 characters saying what rule this example might support.");
        await tx.RunAsync(async () =>
        {
            var doc = await FindAsync(id, ct);
            var body = ReadBody(doc);
            body.PromotionNote = note.Trim();
            doc.BodyJson = JsonSupport.Serialize(body);
            doc.UpdatedAt = AiccHash.NowMicros();
            // A note only. Promotion to a rule is decided in the Knowledge area (draft version, golden-set test, explicit activation); nothing is activated here.
            await audit.AppendAsync(actor, "example.promotion_noted", "example", doc.Id, null, new { note = body.PromotionNote }, "Note for the Knowledge area; no rule was created or activated.", ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return await GetAsync(id, ct);
    }

    private async Task<AiccWrExampleView> GetAsync(string id, CancellationToken ct)
    {
        var doc = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id && d.Kind == AiccDocumentKinds.ExampleCorrection, ct)
                  ?? throw ApiException.NotFound("aicc_example_not_found", "That example does not exist.");
        return ToView(doc);
    }

    private async Task<AiccDocument> FindAsync(string id, CancellationToken ct)
        => await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == id && d.Kind == AiccDocumentKinds.ExampleCorrection, ct)
           ?? throw ApiException.NotFound("aicc_example_not_found", "That example does not exist.");
}

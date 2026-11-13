using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre.Qa;

/// <summary>Small helpers shared by the QA Lab services for the document store.</summary>
internal static class AiccQaDocs
{
    public static AiccDocument New<T>(string kind, string? refId, string status, T body, AiccActor actor)
    {
        var now = DateTimeOffset.UtcNow;
        return new AiccDocument
        {
            Id = Guid.NewGuid().ToString("N"), Kind = kind, RefId = refId, Status = status, BodyJson = JsonSupport.Serialize(body),
            CreatedBy = actor.Id, CreatedAt = now, UpdatedAt = now,
        };
    }

    public static void Write<T>(AiccDocument doc, T body)
    {
        doc.BodyJson = JsonSupport.Serialize(body);
        doc.UpdatedAt = DateTimeOffset.UtcNow;
    }

    public static T Read<T>(AiccDocument doc) where T : new() => JsonSupport.Deserialize(doc.BodyJson, new T());

    public static string Clip(string? value, int max)
    {
        if (string.IsNullOrEmpty(value)) return "";
        return value.Length <= max ? value : value[..max];
    }

    public static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>Input checks for planted-defect cases. A case that could never be run (no grounding field, unknown profession) is refused when it is saved.</summary>
internal static class AiccQaValidation
{
    public const int MaxContentChars = 400_000;
    public const int MaxDefects = 50;

    public static List<AiccQaDefect> BuildDefects(IReadOnlyList<AiccQaDefectInput>? inputs, List<ApiFieldError> problems)
    {
        var list = new List<AiccQaDefect>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var source = inputs ?? Array.Empty<AiccQaDefectInput>();
        if (source.Count > MaxDefects) problems.Add(new ApiFieldError("expectedDefects", "too_many", $"At most {MaxDefects} planted defects per case."));
        var index = 0;
        foreach (var input in source.Take(MaxDefects))
        {
            var field = $"expectedDefects[{index}]";
            var category = (input.Category ?? "").Trim().ToLowerInvariant();
            var severity = (input.Severity ?? "").Trim().ToLowerInvariant();
            var description = (input.Description ?? "").Trim();
            var anchor = AiccQaDocs.Blank(input.Anchor);
            var id = AiccQaDocs.Blank(input.Id) ?? $"d{index + 1}";
            if (!AiccReviewerPrompts.Categories.Contains(category, StringComparer.Ordinal))
                problems.Add(new ApiFieldError($"{field}.category", "invalid", $"The category must be one of: {string.Join(", ", AiccReviewerPrompts.Categories)}."));
            if (!AiccSeverities.All.Contains(severity, StringComparer.Ordinal))
                problems.Add(new ApiFieldError($"{field}.severity", "invalid", "The severity must be critical, high, medium or low."));
            if (description.Length is 0 or > 500)
                problems.Add(new ApiFieldError($"{field}.description", "invalid", "Describe the planted defect in 1 to 500 characters."));
            if (anchor is { Length: > 256 })
                problems.Add(new ApiFieldError($"{field}.anchor", "too_long", "The anchor may be at most 256 characters."));
            if (id.Length > 32 || !seen.Add(id))
                problems.Add(new ApiFieldError($"{field}.id", "invalid", "Each defect id must be unique and at most 32 characters."));
            list.Add(new AiccQaDefect { Id = id, Category = category, Severity = severity, Anchor = anchor, Description = description, MachineCheckable = input.MachineCheckable });
            index++;
        }

        return list;
    }

    public static void ValidateContent(string? skill, string? contentJson, string field, List<ApiFieldError> problems)
    {
        if (!AiccJson.IsValid(contentJson, allowArray: true))
        {
            problems.Add(new ApiFieldError(field, "invalid_json", "The content must be valid JSON."));
            return;
        }

        if (contentJson!.Length > MaxContentChars)
        {
            problems.Add(new ApiFieldError(field, "too_long", $"The content may be at most {MaxContentChars} characters."));
            return;
        }

        var groundingField = skill == AiccSkills.Writing ? "letterType" : skill == AiccSkills.Speaking ? "cardType" : null;
        if (groundingField is not null && string.IsNullOrWhiteSpace(AiccJson.GetString(contentJson, groundingField)))
            problems.Add(new ApiFieldError(field, "grounding_field_missing",
                $"A {skill} case needs a '{groundingField}' at the top level of its content so the reviewers are grounded in the right rules."));
    }

    public static void ValidateIdentity(string? name, string? skill, string? profession, string? assetType, List<ApiFieldError> problems)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 200) problems.Add(new ApiFieldError("name", "invalid", "A name of 1 to 200 characters is required."));
        if (!AiccSkills.All.Contains(skill ?? "", StringComparer.Ordinal)) problems.Add(new ApiFieldError("skill", "invalid", "Skill must be writing, speaking, reading or listening."));
        if (string.IsNullOrWhiteSpace(assetType) || assetType.Trim().Length > 48) problems.Add(new ApiFieldError("assetType", "invalid", "An asset type of 1 to 48 characters is required."));
        if ((profession?.Trim().Length ?? 0) > 32) problems.Add(new ApiFieldError("profession", "too_long", "At most 32 characters."));
    }

    public static AiccQaCaseBody BuildCaseBody(AiccQaCaseInput input)
    {
        var problems = new List<ApiFieldError>();
        ValidateIdentity(input.Name, input.Skill, input.Profession, input.AssetType, problems);
        ValidateContent(input.Skill, input.ContentJson, "contentJson", problems);
        var defects = BuildDefects(input.ExpectedDefects, problems);
        if (input.IsClean && defects.Count > 0) problems.Add(new ApiFieldError("expectedDefects", "invalid", "A clean case has no planted defects."));
        if (!input.IsClean && defects.Count == 0) problems.Add(new ApiFieldError("expectedDefects", "required", "A planted case needs at least one expected defect."));
        if (input.IsCanary && input.IsClean) problems.Add(new ApiFieldError("isCanary", "invalid", "A canary case is a planted defect; it cannot be a clean case."));
        if ((input.Notes?.Length ?? 0) > 2000) problems.Add(new ApiFieldError("notes", "too_long", "Notes may be at most 2000 characters."));
        if (problems.Count > 0) throw ApiException.Validation("aicc_qa_case_invalid", "The QA case is not valid.", problems);

        var profession = AiccQaDocs.Blank(input.Profession);
        // Refused with a plain 409 when the rulebooks do not know the profession (a case the reviewers could never be grounded for).
        AiccGrounding.For(input.Skill, profession);
        return new AiccQaCaseBody
        {
            Name = input.Name.Trim(), Skill = input.Skill, Profession = profession, AssetType = input.AssetType.Trim(), ContentJson = input.ContentJson,
            ContentHash = AiccHash.Sha256Hex(input.ContentJson), IsClean = input.IsClean, IsCanary = input.IsCanary, Notes = AiccQaDocs.Blank(input.Notes),
            ExpectedDefects = defects,
        };
    }

    public static AiccQaRegressionBody BuildRegressionBody(AiccQaRegressionInput input)
    {
        var problems = new List<ApiFieldError>();
        ValidateIdentity(input.Name, input.Skill, input.Profession, input.AssetType, problems);
        ValidateContent(input.Skill, input.ContentJson, "contentJson", problems);
        if (!string.IsNullOrWhiteSpace(input.CorrectedContentJson)) ValidateContent(input.Skill, input.CorrectedContentJson, "correctedContentJson", problems);
        var defects = BuildDefects(input.ExpectedDefects, problems);
        if (defects.Count == 0) problems.Add(new ApiFieldError("expectedDefects", "required", "A regression case needs at least one expected defect."));
        var sourceKind = AiccQaDocs.Blank(input.SourceKind) ?? "manual";
        if (sourceKind is not ("manual" or "missed_defect" or "release_incident")) problems.Add(new ApiFieldError("sourceKind", "invalid", "The source must be manual, missed_defect or release_incident."));
        if ((input.SourceRef?.Length ?? 0) > 200 || (input.SourceVersionId?.Length ?? 0) > 64 || (input.BundleId?.Length ?? 0) > 64)
            problems.Add(new ApiFieldError("sourceRef", "too_long", "A source reference is too long."));
        if (!string.IsNullOrWhiteSpace(input.ReviewProfile) && !AiccReviewProfiles.All.Contains(input.ReviewProfile, StringComparer.Ordinal))
            problems.Add(new ApiFieldError("reviewProfile", "invalid", "The review profile must be light, standard or deep."));
        if ((input.Notes?.Length ?? 0) > 2000) problems.Add(new ApiFieldError("notes", "too_long", "Notes may be at most 2000 characters."));
        if (problems.Count > 0) throw ApiException.Validation("aicc_qa_regression_invalid", "The regression case is not valid.", problems);

        var profession = AiccQaDocs.Blank(input.Profession);
        AiccGrounding.For(input.Skill, profession);
        var corrected = AiccQaDocs.Blank(input.CorrectedContentJson);
        return new AiccQaRegressionBody
        {
            Name = input.Name.Trim(), Skill = input.Skill, Profession = profession, AssetType = input.AssetType.Trim(), ContentJson = input.ContentJson,
            ContentHash = AiccHash.Sha256Hex(input.ContentJson), CorrectedContentJson = corrected, ExpectedDefects = defects, SourceKind = sourceKind,
            SourceRef = AiccQaDocs.Blank(input.SourceRef), SourceVersionId = AiccQaDocs.Blank(input.SourceVersionId),
            MissedBy = (input.MissedBy ?? Array.Empty<AiccQaReviewerRef>())
                .Where(r => !string.IsNullOrWhiteSpace(r.Role))
                .Select(r => new AiccQaReviewerRef { Role = r.Role.Trim(), Provider = AiccQaDocs.Blank(r.Provider), Model = AiccQaDocs.Blank(r.Model) })
                .Take(20).ToList(),
            ReviewProfile = AiccQaDocs.Blank(input.ReviewProfile), BundleId = AiccQaDocs.Blank(input.BundleId), Notes = AiccQaDocs.Blank(input.Notes),
        };
    }
}

/// <summary>Golden cases (planted-defect and clean, owner supplied, never shown to builder agents) and persistent regression cases (spec F10, F13, AT-W3, AT-X10).
/// A case is immutable once saved: a correction is a new case, and the old one is archived, so every evaluation stays reproducible.</summary>
public interface IAiccQaCaseService
{
    Task<IReadOnlyList<AiccQaCaseSummary>> ListCasesAsync(string? skill, string? status, CancellationToken ct);
    Task<AiccQaCaseDetail> GetCaseAsync(string id, CancellationToken ct);
    Task<AiccQaCaseDetail> CreateCaseAsync(AiccQaCaseInput input, AiccActor actor, CancellationToken ct);
    Task<AiccQaCaseSummary> SetCaseArchivedAsync(string id, bool archived, AiccActor actor, CancellationToken ct);

    /// <summary>Deletes a golden or regression case that no evaluation run has used. Super Admin only; a used case can only be archived.</summary>
    Task DeleteAsync(string id, AiccActor actor, CancellationToken ct);

    Task<IReadOnlyList<AiccQaRegressionSummary>> ListRegressionsAsync(string? status, CancellationToken ct);
    Task<AiccQaRegressionDetail> GetRegressionAsync(string id, CancellationToken ct);
    Task<AiccQaRegressionDetail> CreateRegressionAsync(AiccQaRegressionInput input, AiccActor actor, CancellationToken ct);
    Task<AiccQaRegressionSummary> SetRegressionArchivedAsync(string id, bool archived, AiccActor actor, CancellationToken ct);
}

public sealed class AiccQaCaseService(LearnerDbContext db, IAiccTransaction tx, IAiccAuditService audit) : IAiccQaCaseService
{
    public async Task<IReadOnlyList<AiccQaCaseSummary>> ListCasesAsync(string? skill, string? status, CancellationToken ct)
    {
        var query = db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccQaKinds.GoldenCase);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(d => d.Status == status);
        if (!string.IsNullOrWhiteSpace(skill)) query = query.Where(d => d.RefId == skill);
        var docs = await query.OrderByDescending(d => d.CreatedAt).Take(500).ToListAsync(ct);
        return docs.Select(d => ToSummary(d, AiccQaDocs.Read<AiccQaCaseBody>(d))).ToList();
    }

    public async Task<AiccQaCaseDetail> GetCaseAsync(string id, CancellationToken ct)
    {
        var doc = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id && d.Kind == AiccQaKinds.GoldenCase, ct)
                  ?? throw ApiException.NotFound("aicc_qa_case_not_found", "That QA case does not exist.");
        var body = AiccQaDocs.Read<AiccQaCaseBody>(doc);
        return new AiccQaCaseDetail(ToSummary(doc, body), body.ContentJson, body.ContentHash, body.Notes, body.ExpectedDefects);
    }

    public async Task<AiccQaCaseDetail> CreateCaseAsync(AiccQaCaseInput input, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Adding a QA case needs the Content Editor role.");
        var body = AiccQaValidation.BuildCaseBody(input);
        var doc = AiccQaDocs.New(AiccQaKinds.GoldenCase, body.Skill, AiccQaStates.Active, body, actor);
        await tx.RunAsync(async () =>
        {
            db.AiccDocuments.Add(doc);
            await audit.AppendAsync(actor, "qa.case_created", "qa_case", doc.Id, null,
                new { body.Name, body.Skill, body.Profession, body.IsClean, body.IsCanary, defects = body.ExpectedDefects.Count, body.ContentHash }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return new AiccQaCaseDetail(ToSummary(doc, body), body.ContentJson, body.ContentHash, body.Notes, body.ExpectedDefects);
    }

    public async Task<AiccQaCaseSummary> SetCaseArchivedAsync(string id, bool archived, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can archive or restore a QA case.");
        return await tx.RunAsync(async () =>
        {
            var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == id && d.Kind == AiccQaKinds.GoldenCase, ct)
                      ?? throw ApiException.NotFound("aicc_qa_case_not_found", "That QA case does not exist.");
            var target = archived ? AiccQaStates.Archived : AiccQaStates.Active;
            if (doc.Status == target) throw ApiException.Conflict("aicc_qa_no_change", $"That case is already {target}.");
            var before = doc.Status;
            doc.Status = target;
            doc.UpdatedAt = DateTimeOffset.UtcNow;
            await audit.AppendAsync(actor, archived ? "qa.case_archived" : "qa.case_restored", "qa_case", doc.Id, new { status = before }, new { status = target }, null, ct);
            await db.SaveChangesAsync(ct);
            return ToSummary(doc, AiccQaDocs.Read<AiccQaCaseBody>(doc));
        }, ct);
    }

    public async Task DeleteAsync(string id, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can delete a QA case.");
        await tx.RunAsync(async () =>
        {
            var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == id && (d.Kind == AiccQaKinds.GoldenCase || d.Kind == AiccQaKinds.RegressionCase), ct)
                      ?? throw ApiException.NotFound("aicc_qa_case_not_found", "That QA case does not exist.");
            var used = await db.AiccDocuments.AsNoTracking().AnyAsync(d => d.Kind == AiccQaKinds.EvaluationRun && d.BodyJson.Contains(id), ct);
            if (used)
                throw ApiException.Conflict("aicc_qa_case_used",
                    "This case appears in an evaluation run, so it cannot be deleted: the run history has to stay reproducible. Archive it instead.");
            var kind = doc.Kind;
            db.AiccDocuments.Remove(doc);
            await audit.AppendAsync(actor, "qa.case_deleted", "qa_case", id, new { kind }, null, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
    }

    public async Task<IReadOnlyList<AiccQaRegressionSummary>> ListRegressionsAsync(string? status, CancellationToken ct)
    {
        var query = db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccQaKinds.RegressionCase);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(d => d.Status == status);
        var docs = await query.OrderByDescending(d => d.CreatedAt).Take(500).ToListAsync(ct);
        return docs.Select(d => ToRegressionSummary(d, AiccQaDocs.Read<AiccQaRegressionBody>(d))).ToList();
    }

    public async Task<AiccQaRegressionDetail> GetRegressionAsync(string id, CancellationToken ct)
    {
        var doc = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id && d.Kind == AiccQaKinds.RegressionCase, ct)
                  ?? throw ApiException.NotFound("aicc_qa_regression_not_found", "That regression case does not exist.");
        return ToRegressionDetail(doc, AiccQaDocs.Read<AiccQaRegressionBody>(doc));
    }

    public async Task<AiccQaRegressionDetail> CreateRegressionAsync(AiccQaRegressionInput input, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Adding a regression case needs the Content Editor role.");
        var body = AiccQaValidation.BuildRegressionBody(input);
        var doc = AiccQaDocs.New(AiccQaKinds.RegressionCase, body.Skill, AiccQaStates.Active, body, actor);
        await tx.RunAsync(async () =>
        {
            db.AiccDocuments.Add(doc);
            await audit.AppendAsync(actor, "qa.regression_created", "qa_regression", doc.Id, null,
                new { body.Name, body.Skill, body.SourceKind, body.SourceRef, defects = body.ExpectedDefects.Count, missedBy = body.MissedBy.Count, body.ContentHash }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return ToRegressionDetail(doc, body);
    }

    public async Task<AiccQaRegressionSummary> SetRegressionArchivedAsync(string id, bool archived, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can archive or restore a regression case.");
        return await tx.RunAsync(async () =>
        {
            var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == id && d.Kind == AiccQaKinds.RegressionCase, ct)
                      ?? throw ApiException.NotFound("aicc_qa_regression_not_found", "That regression case does not exist.");
            var target = archived ? AiccQaStates.Archived : AiccQaStates.Active;
            if (doc.Status == target) throw ApiException.Conflict("aicc_qa_no_change", $"That case is already {target}.");
            var before = doc.Status;
            doc.Status = target;
            doc.UpdatedAt = DateTimeOffset.UtcNow;
            await audit.AppendAsync(actor, archived ? "qa.regression_archived" : "qa.regression_restored", "qa_regression", doc.Id, new { status = before }, new { status = target }, null, ct);
            await db.SaveChangesAsync(ct);
            return ToRegressionSummary(doc, AiccQaDocs.Read<AiccQaRegressionBody>(doc));
        }, ct);
    }

    // ── mapping ─────────────────────────────────────────────────────────────

    private static AiccQaCaseSummary ToSummary(AiccDocument doc, AiccQaCaseBody body)
        => new(doc.Id, body.Name, body.Skill, body.Profession, body.AssetType, body.IsClean, body.IsCanary, body.ExpectedDefects.Count,
            body.ExpectedDefects.Count(d => AiccQaScoring.IsBlockingSeverity(d.Severity)), doc.Status ?? AiccQaStates.Active, doc.CreatedBy, doc.CreatedAt);

    private static AiccQaRegressionSummary ToRegressionSummary(AiccDocument doc, AiccQaRegressionBody body)
        => new(doc.Id, body.Name, body.Skill, body.Profession, body.SourceKind, body.SourceRef, body.ExpectedDefects.Count,
            !string.IsNullOrWhiteSpace(body.CorrectedContentJson), body.MissedBy, doc.Status ?? AiccQaStates.Active, doc.CreatedBy, doc.CreatedAt);

    private static AiccQaRegressionDetail ToRegressionDetail(AiccDocument doc, AiccQaRegressionBody body)
        => new(ToRegressionSummary(doc, body), body.AssetType, body.ContentJson, body.ContentHash, body.CorrectedContentJson, body.Notes, body.ExpectedDefects,
            body.ReviewProfile, body.BundleId, body.SourceVersionId);
}

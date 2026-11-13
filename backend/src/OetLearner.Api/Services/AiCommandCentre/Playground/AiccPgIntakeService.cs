using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre.Playground;

public static class AiccPgCaseStatuses
{
    public const string Open = "open";
    public const string Investigating = "investigating";
    public const string Resolved = "resolved";
    public const string WontFix = "wont_fix";

    public static readonly string[] All = [Open, Investigating, Resolved, WontFix];

    /// <summary>The moves a case may make. A closed case (resolved or wont_fix) can only be reopened.</summary>
    public static bool CanMove(string current, string next) => (current, next) switch
    {
        (Open, Investigating) or (Open, Resolved) or (Open, WontFix) => true,
        (Investigating, Open) or (Investigating, Resolved) or (Investigating, WontFix) => true,
        (Resolved, Open) or (WontFix, Open) => true,
        _ => false,
    };
}

public sealed class AiccPgCaseNote
{
    public DateTimeOffset At { get; set; }
    public string By { get; set; } = "";
    public string ByName { get; set; } = "";
    public string Text { get; set; } = "";
}

/// <summary>The stored body of a candidate issue (an <c>AiccDocument</c> of kind <c>candidate_issue</c>). It never holds a candidate's identity: the report is about an item, not a person.</summary>
public sealed class AiccPgCaseBody
{
    public string Source { get; set; } = "other";
    public string? Skill { get; set; }
    public string? AssetId { get; set; }
    public string? AssetVersionId { get; set; }
    public string? AssetTitle { get; set; }
    public int? VersionNumber { get; set; }
    public string? ItemRef { get; set; }
    public string Description { get; set; } = "";
    public string Severity { get; set; } = AiccSeverities.Medium;
    public string? ReportedVia { get; set; }
    public List<AiccPgCaseNote> Notes { get; set; } = new();
    public string? Resolution { get; set; }
    public bool ConvertToRegression { get; set; }
    public string? FixtureText { get; set; }
    public DateTimeOffset? RegressionHandoffAt { get; set; }
    public string? RegressionHandoffByName { get; set; }
    public string CreatedByName { get; set; } = "";
}

public sealed record AiccPgReportInput(string Source, string? Skill, string? AssetId, string? AssetVersionId, string? ItemRef, string Description, string? Severity, string? ReportedVia);

public sealed record AiccPgCaseUpdate(string? Status, string? Note, string? Resolution, bool? ConvertToRegression, string? FixtureText, string? Severity);

public sealed record AiccPgCaseView(
    string Id, string Status, string Source, string? Skill, string? AssetId, string? AssetVersionId, string? AssetTitle, int? VersionNumber, string? ItemRef,
    string Description, string Severity, string? ReportedVia, IReadOnlyList<AiccPgCaseNote> Notes, string? Resolution, bool ConvertToRegression, string? FixtureText,
    DateTimeOffset? RegressionHandoffAt, string? RegressionHandoffByName, string CreatedByName, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>Candidate issue intake (feature F14), backend only. An administrator records a problem a candidate reported about an exam item or a Speaking card; it opens a managed
/// candidate issue with notes, a status and a resolution. A confirmed bug can be flagged for a regression case with its fixture text: that is a handoff record only. The QA Lab does
/// not read these records yet, so a person copies the fixture into a QA Lab case; nothing is turned into a regression case automatically.
/// The learner-facing "report a problem" control is NOT built here: the learner UI redesign freeze applies until the owner lifts it.</summary>
public interface IAiccPgIntakeService
{
    Task<AiccPgCaseView> CreateAsync(AiccPgReportInput input, AiccActor actor, CancellationToken ct);
    Task<IReadOnlyList<AiccPgCaseView>> ListAsync(string? status, int take, CancellationToken ct);
    Task<AiccPgCaseView> GetAsync(string id, CancellationToken ct);
    Task<AiccPgCaseView> UpdateAsync(string id, AiccPgCaseUpdate update, AiccActor actor, CancellationToken ct);
}

public sealed class AiccPgIntakeService(LearnerDbContext db, IAiccTransaction tx, IAiccAuditService audit) : IAiccPgIntakeService
{
    private static readonly string[] Sources = ["exam_item", "speaking_card", "other"];
    private const int MaxNotes = 200;

    public async Task<AiccPgCaseView> CreateAsync(AiccPgReportInput input, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Recording a candidate issue needs the Content Editor role.");
        var problems = new List<ApiFieldError>();
        var source = (input.Source ?? "").Trim().ToLowerInvariant();
        if (!Sources.Contains(source, StringComparer.Ordinal)) problems.Add(new ApiFieldError("source", "invalid", "Choose exam_item, speaking_card or other."));
        var description = (input.Description ?? "").Trim();
        if (description.Length < 10 || description.Length > 4000) problems.Add(new ApiFieldError("description", "invalid", "Describe the problem in 10 to 4000 characters."));
        var severity = string.IsNullOrWhiteSpace(input.Severity) ? AiccSeverities.Medium : input.Severity.Trim().ToLowerInvariant();
        if (!AiccSeverities.All.Contains(severity, StringComparer.Ordinal)) problems.Add(new ApiFieldError("severity", "invalid", "Choose critical, high, medium or low."));
        var skill = AiccPgText.Blank(input.Skill)?.ToLowerInvariant();
        if (skill is not null && !AiccSkills.All.Contains(skill, StringComparer.Ordinal)) problems.Add(new ApiFieldError("skill", "invalid", "Choose writing, speaking, reading or listening."));
        var itemRef = AiccPgText.Blank(input.ItemRef);
        var reportedVia = AiccPgText.Blank(input.ReportedVia);
        if ((itemRef?.Length ?? 0) > 300) problems.Add(new ApiFieldError("itemRef", "too_long", "At most 300 characters."));
        if ((reportedVia?.Length ?? 0) > 200) problems.Add(new ApiFieldError("reportedVia", "too_long", "At most 200 characters."));
        var assetId = AiccPgText.Blank(input.AssetId);
        var versionId = AiccPgText.Blank(input.AssetVersionId);
        if (assetId is null && versionId is null && itemRef is null)
            problems.Add(new ApiFieldError("itemRef", "required", "Say which item the report is about: an asset or version, or a description of the item."));
        if ((assetId?.Length ?? 0) > 64 || (versionId?.Length ?? 0) > 64) problems.Add(new ApiFieldError("assetId", "too_long", "An id is at most 64 characters."));
        RefuseCandidateIdentity(problems, "description", description);
        RefuseCandidateIdentity(problems, "itemRef", itemRef);
        RefuseCandidateIdentity(problems, "reportedVia", reportedVia);
        if (problems.Count > 0) throw ApiException.Validation("aicc_case_invalid", "The report is not valid.", problems);

        return await tx.RunAsync(async () =>
        {
            AiccAssetVersion? version = null;
            AiccAsset? asset = null;
            if (versionId is not null)
            {
                version = await db.AiccAssetVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == versionId, ct)
                          ?? throw ApiException.NotFound("aicc_version_not_found", "That asset version does not exist.");
                asset = await db.AiccAssets.AsNoTracking().FirstOrDefaultAsync(a => a.Id == version.AssetId, ct);
                if (assetId is not null && asset is not null && asset.Id != assetId)
                    throw ApiException.Validation("aicc_case_mismatch", "The asset and the version you gave do not belong together.");
            }
            else if (assetId is not null)
            {
                asset = await db.AiccAssets.AsNoTracking().FirstOrDefaultAsync(a => a.Id == assetId, ct)
                        ?? throw ApiException.NotFound("aicc_asset_not_found", "That asset does not exist.");
                if (asset.CurrentVersionId is not null)
                    version = await db.AiccAssetVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == asset.CurrentVersionId, ct);
            }

            var now = DateTimeOffset.UtcNow;
            var body = new AiccPgCaseBody
            {
                Source = source, Skill = skill ?? asset?.Skill, AssetId = asset?.Id, AssetVersionId = version?.Id, AssetTitle = asset?.Title,
                VersionNumber = version?.VersionNumber, ItemRef = itemRef, Description = description, Severity = severity, ReportedVia = reportedVia,
                CreatedByName = actor.Name,
            };
            var doc = new AiccDocument
            {
                Id = Guid.NewGuid().ToString("N"), Kind = AiccPgDocKinds.CandidateIssue, RefId = version?.Id ?? asset?.Id, Status = AiccPgCaseStatuses.Open,
                BodyJson = JsonSupport.Serialize(body), CreatedBy = actor.Id, CreatedAt = now, UpdatedAt = now,
            };
            db.AiccDocuments.Add(doc);
            await audit.AppendAsync(actor, "candidate_issue.created", "candidate_issue", doc.Id, null,
                new { body.Source, body.Skill, body.AssetId, body.AssetVersionId, body.Severity }, null, ct);
            await db.SaveChangesAsync(ct);
            return ToView(doc);
        }, ct);
    }

    public async Task<IReadOnlyList<AiccPgCaseView>> ListAsync(string? status, int take, CancellationToken ct)
    {
        var query = db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccPgDocKinds.CandidateIssue);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(d => d.Status == status);
        var rows = await query.OrderByDescending(d => d.UpdatedAt).Take(Math.Clamp(take, 1, 200)).ToListAsync(ct);
        return rows.Select(ToView).ToList();
    }

    public async Task<AiccPgCaseView> GetAsync(string id, CancellationToken ct)
    {
        var doc = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id && d.Kind == AiccPgDocKinds.CandidateIssue, ct)
                  ?? throw ApiException.NotFound("aicc_case_not_found", "That candidate issue does not exist.");
        return ToView(doc);
    }

    public async Task<AiccPgCaseView> UpdateAsync(string id, AiccPgCaseUpdate update, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Updating a candidate issue needs the Content Editor role.");
        var problems = new List<ApiFieldError>();
        var note = AiccPgText.Blank(update.Note);
        if ((note?.Length ?? 0) > 2000) problems.Add(new ApiFieldError("note", "too_long", "At most 2000 characters."));
        var resolution = AiccPgText.Blank(update.Resolution);
        if ((resolution?.Length ?? 0) > 2000) problems.Add(new ApiFieldError("resolution", "too_long", "At most 2000 characters."));
        var fixture = AiccPgText.Blank(update.FixtureText);
        if ((fixture?.Length ?? 0) > 20000) problems.Add(new ApiFieldError("fixtureText", "too_long", "At most 20000 characters."));
        RefuseCandidateIdentity(problems, "fixtureText", fixture, includeIdentifiers: true);
        var newStatus = AiccPgText.Blank(update.Status)?.ToLowerInvariant();
        if (newStatus is not null && !AiccPgCaseStatuses.All.Contains(newStatus, StringComparer.Ordinal))
            problems.Add(new ApiFieldError("status", "invalid", "Choose open, investigating, resolved or wont_fix."));
        var severity = AiccPgText.Blank(update.Severity)?.ToLowerInvariant();
        if (severity is not null && !AiccSeverities.All.Contains(severity, StringComparer.Ordinal))
            problems.Add(new ApiFieldError("severity", "invalid", "Choose critical, high, medium or low."));
        RefuseCandidateIdentity(problems, "note", note);
        RefuseCandidateIdentity(problems, "resolution", resolution);
        if (problems.Count > 0) throw ApiException.Validation("aicc_case_invalid", "The update is not valid.", problems);

        return await tx.RunAsync(async () =>
        {
            var now = DateTimeOffset.UtcNow;
            var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == id && d.Kind == AiccPgDocKinds.CandidateIssue, ct)
                      ?? throw ApiException.NotFound("aicc_case_not_found", "That candidate issue does not exist.");
            var body = JsonSupport.Deserialize(doc.BodyJson, new AiccPgCaseBody());
            var before = new { status = doc.Status, body.ConvertToRegression, body.Severity };

            if (newStatus is not null && newStatus != doc.Status)
            {
                if (!AiccPgCaseStatuses.CanMove(doc.Status ?? AiccPgCaseStatuses.Open, newStatus))
                    throw ApiException.Conflict("aicc_case_transition", $"A case that is {doc.Status} cannot move to {newStatus}.");
                var finalResolution = resolution ?? body.Resolution;
                if ((newStatus is AiccPgCaseStatuses.Resolved or AiccPgCaseStatuses.WontFix) && (finalResolution?.Length ?? 0) < 5)
                    throw ApiException.Validation("aicc_resolution_required", "Write how the case was resolved (at least 5 characters) before closing it.");
                doc.Status = newStatus;
            }

            if (resolution is not null) body.Resolution = resolution;
            if (severity is not null) body.Severity = severity;
            if (note is not null)
            {
                if (body.Notes.Count >= MaxNotes) throw ApiException.Conflict("aicc_case_notes_full", $"A case holds at most {MaxNotes} notes.");
                body.Notes.Add(new AiccPgCaseNote { At = now, By = actor.Id, ByName = actor.Name, Text = note });
            }

            if (update.ConvertToRegression == true)
            {
                var text = fixture ?? body.FixtureText;
                if ((text?.Length ?? 0) < 20)
                    throw ApiException.Validation("aicc_fixture_required", "Provide the fixture text (at least 20 characters): the exact content that reproduces the problem, so a person can build the regression case in the QA Lab from it.");
                body.FixtureText = text;
                if (!body.ConvertToRegression)
                {
                    body.ConvertToRegression = true;
                    body.RegressionHandoffAt = now;
                    body.RegressionHandoffByName = actor.Name;
                }
            }
            else if (fixture is not null)
            {
                body.FixtureText = fixture;
            }

            doc.BodyJson = JsonSupport.Serialize(body);
            doc.UpdatedAt = now;
            await audit.AppendAsync(actor, "candidate_issue.updated", "candidate_issue", doc.Id, before,
                new { status = doc.Status, body.ConvertToRegression, body.Severity, noteAdded = note is not null }, null, ct);
            await db.SaveChangesAsync(ct);
            return ToView(doc);
        }, ct);
    }

    // ── internals ───────────────────────────────────────────────────────────

    /// <summary>A candidate issue is about an item, not a person. Personal-data patterns (email, phone, ID numbers) are refused so a candidate's identity is never stored here; asset and
    /// version ids are fine. The fixture text is stricter (<paramref name="includeIdentifiers"/>): it is pasted content, so candidate or attempt identifiers are refused there as well,
    /// and a scan that could not finish is refused rather than trusted.</summary>
    private static void RefuseCandidateIdentity(List<ApiFieldError> problems, string field, string? text, bool includeIdentifiers = false)
    {
        if (string.IsNullOrEmpty(text)) return;
        var scan = AiccPgPrivacyGate.Scan(text, flagIdentifiers: includeIdentifiers);
        if (scan.Incomplete)
            problems.Add(new ApiFieldError(field, "scan_incomplete", "The privacy scan could not finish on this text (it took too long). Shorten it and try again."));
        else if (scan.Hits.Count > 0)
            problems.Add(new ApiFieldError(field, "personal_data",
                "This text looks as if it contains personal or candidate data (for example an email address, phone or ID number" + (includeIdentifiers ? ", or a candidate or attempt identifier" : "") + "). A candidate issue describes the item, not the person who reported it: remove it."));
    }

    private static AiccPgCaseView ToView(AiccDocument doc)
    {
        var body = JsonSupport.Deserialize(doc.BodyJson, new AiccPgCaseBody());
        return new AiccPgCaseView(
            doc.Id, doc.Status ?? AiccPgCaseStatuses.Open, body.Source, body.Skill, body.AssetId, body.AssetVersionId, body.AssetTitle, body.VersionNumber, body.ItemRef,
            body.Description, body.Severity, body.ReportedVia, body.Notes, body.Resolution, body.ConvertToRegression, body.FixtureText,
            body.RegressionHandoffAt, body.RegressionHandoffByName, body.CreatedByName, doc.CreatedAt, doc.UpdatedAt);
    }
}

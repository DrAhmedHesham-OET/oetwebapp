using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre.Qa;

public sealed record AiccQaIncidentSummary(
    string Id, string AssetVersionId, string AssetTitle, string Skill, string Severity, string Category, string Description, string DiscoveredBy,
    DateTimeOffset DiscoveredAt, string Status, string? LinkedRegressionId, DateTimeOffset CreatedAt);

public sealed record AiccQaRunRef(string RunId, string Profile, int Round, string Status, string? Result, bool Degraded, DateTimeOffset StartedAt);

public sealed record AiccQaReviewerAttribution(
    string Role, string RoleLabel, string? Provider, string? Model, string RunId, string Profile, int Round, bool Flagged, IReadOnlyList<string> MatchingFindingIds);

public sealed record AiccQaFindingRow(string Id, string Role, string Severity, string Category, string Anchor, string Status, string Explanation, bool QuoteVerified);

public sealed record AiccQaIncidentAttribution(
    IReadOnlyList<AiccQaRunRef> Runs, IReadOnlyList<AiccQaReviewerAttribution> Reviewers, IReadOnlyList<AiccQaFindingRow> Findings,
    IReadOnlyList<string> RolesMissed, IReadOnlyList<string> RolesFlagged, string Note);

public sealed record AiccQaIncidentDetail(AiccQaIncidentSummary Summary, string? Note, string Description, string? Anchor, AiccQaIncidentAttribution Attribution);

public sealed record AiccQaEscapeRoleRow(string Role, string Label, int ReleasedVersionsReviewed, int EscapesMissed, int EscapesFlaggedButReleased, double? EscapeRate);

public sealed record AiccQaEscapeIncidentRow(
    string IncidentId, string AssetTitle, string Skill, string Severity, string Category, IReadOnlyList<string> RolesMissed, IReadOnlyList<string> RolesFlagged);

public sealed record AiccQaEscapeReport(
    int Days, int ConfirmedIncidents, int ReportedIncidents, int ReleasedVersions, double? OverallEscapeRate, IReadOnlyList<AiccQaEscapeRoleRow> ByRole,
    IReadOnlyList<AiccQaEscapeIncidentRow> Incidents, IReadOnlyList<string> Notes);

/// <summary>Post-release escape tracking (feature F13, spec section 05): a problem found after publication is linked back to the reviewer roles and models that
/// reviewed that exact version and did not flag it, so a miss is attributable and can become a regression case.</summary>
public interface IAiccQaIncidentService
{
    Task<IReadOnlyList<AiccQaIncidentSummary>> ListAsync(string? status, CancellationToken ct);
    Task<AiccQaIncidentDetail> GetAsync(string id, CancellationToken ct);
    Task<AiccQaIncidentDetail> CreateAsync(AiccQaIncidentInput input, AiccActor actor, CancellationToken ct);
    Task<AiccQaIncidentDetail> SetStatusAsync(string id, string status, string? note, AiccActor actor, CancellationToken ct);
    Task<AiccQaEscapeReport> EscapesAsync(int days, CancellationToken ct);

    /// <summary>"Convert to regression case" from a CONFIRMED incident: the version's exact content becomes the fixture, the defect is the incident's own description.</summary>
    Task<AiccQaRegressionDetail> ToRegressionAsync(string id, string? name, string? correctedContentJson, AiccActor actor, CancellationToken ct);
}

public sealed class AiccQaIncidentService(LearnerDbContext db, IAiccTransaction tx, IAiccAuditService audit, IAiccQaCaseService cases) : IAiccQaIncidentService
{
    public async Task<IReadOnlyList<AiccQaIncidentSummary>> ListAsync(string? status, CancellationToken ct)
    {
        var query = db.AiccDocuments.AsNoTracking().Where(row => row.Kind == AiccQaKinds.ReleaseIncident);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(row => row.Status == status);
        var docs = await query.OrderByDescending(row => row.CreatedAt).Take(500).ToListAsync(ct);
        return docs.Select(row => ToSummary(row, AiccQaDocs.Read<AiccQaIncidentBody>(row))).ToList();
    }

    public async Task<AiccQaIncidentDetail> GetAsync(string id, CancellationToken ct)
    {
        var doc = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id && row.Kind == AiccQaKinds.ReleaseIncident, ct)
                  ?? throw ApiException.NotFound("aicc_qa_incident_not_found", "That incident does not exist.");
        var body = AiccQaDocs.Read<AiccQaIncidentBody>(doc);
        var runs = await db.AiccReviewRuns.AsNoTracking().Where(r => r.AssetVersionId == body.AssetVersionId).ToListAsync(ct);
        var findings = await db.AiccFindings.AsNoTracking().Where(f => f.AssetVersionId == body.AssetVersionId).ToListAsync(ct);
        return new AiccQaIncidentDetail(ToSummary(doc, body), body.Note, body.Description, body.Anchor, BuildAttribution(body, runs, findings));
    }

    public async Task<AiccQaIncidentDetail> CreateAsync(AiccQaIncidentInput input, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Recording a release incident needs the Content Editor role.");
        var problems = new List<ApiFieldError>();
        var versionId = (input.AssetVersionId ?? "").Trim();
        var description = (input.Description ?? "").Trim();
        var severity = (input.Severity ?? "").Trim().ToLowerInvariant();
        var category = (input.Category ?? "").Trim().ToLowerInvariant();
        var anchor = AiccQaDocs.Blank(input.Anchor);
        var discoveredBy = (input.DiscoveredBy ?? "").Trim();
        if (versionId.Length is 0 or > 64) problems.Add(new ApiFieldError("assetVersionId", "invalid", "The asset version id is required."));
        if (description.Length is < 5 or > 2000) problems.Add(new ApiFieldError("description", "invalid", "Describe what was found in 5 to 2000 characters."));
        if (!AiccSeverities.All.Contains(severity, StringComparer.Ordinal)) problems.Add(new ApiFieldError("severity", "invalid", "The severity must be critical, high, medium or low."));
        if (!AiccReviewerPrompts.Categories.Contains(category, StringComparer.Ordinal))
            problems.Add(new ApiFieldError("category", "invalid", $"The category must be one of: {string.Join(", ", AiccReviewerPrompts.Categories)}."));
        if (anchor is { Length: > 256 }) problems.Add(new ApiFieldError("anchor", "too_long", "The anchor may be at most 256 characters."));
        if (discoveredBy.Length is 0 or > 128) problems.Add(new ApiFieldError("discoveredBy", "invalid", "Say who or what discovered it (1 to 128 characters)."));
        var discoveredAt = (input.DiscoveredAt ?? DateTimeOffset.UtcNow).ToUniversalTime();
        if (discoveredAt > DateTimeOffset.UtcNow.AddMinutes(5)) problems.Add(new ApiFieldError("discoveredAt", "invalid", "The discovery time cannot be in the future."));
        if (problems.Count > 0) throw ApiException.Validation("aicc_qa_incident_invalid", "The incident is not valid.", problems);

        var version = await db.AiccAssetVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == versionId, ct)
                      ?? throw ApiException.NotFound("aicc_version_not_found", "That asset version does not exist.");
        var asset = await db.AiccAssets.AsNoTracking().FirstAsync(a => a.Id == version.AssetId, ct);
        var body = new AiccQaIncidentBody
        {
            AssetVersionId = version.Id, AssetId = asset.Id, AssetTitle = AiccQaDocs.Clip(asset.Title, 256), Skill = asset.Skill, VersionNumber = version.VersionNumber,
            Description = description, Severity = severity, Category = category, Anchor = anchor, DiscoveredBy = discoveredBy, DiscoveredAt = discoveredAt,
        };
        var doc = AiccQaDocs.New(AiccQaKinds.ReleaseIncident, version.Id, AiccQaStates.Reported, body, actor);
        await tx.RunAsync(async () =>
        {
            db.AiccDocuments.Add(doc);
            await audit.AppendAsync(actor, "qa.incident_reported", "qa_incident", doc.Id, null,
                new { versionId = version.Id, assetId = asset.Id, body.Severity, body.Category, body.DiscoveredBy }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return await GetAsync(doc.Id, ct);
    }

    public async Task<AiccQaIncidentDetail> SetStatusAsync(string id, string status, string? note, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Deciding a release incident needs the Content Editor role.");
        var target = (status ?? "").Trim().ToLowerInvariant();
        if (target is not (AiccQaStates.Reported or AiccQaStates.Confirmed or AiccQaStates.Dismissed))
            throw ApiException.Validation("aicc_qa_status_invalid", "The status must be reported, confirmed or dismissed.");
        var text = AiccQaDocs.Blank(note);
        if ((text?.Length ?? 0) > 1000) throw ApiException.Validation("aicc_qa_note_long", "The note may be at most 1000 characters.");
        if (target == AiccQaStates.Dismissed && (text?.Length ?? 0) < 5)
            throw ApiException.Validation("aicc_qa_note_required", "Say why the incident is dismissed (at least 5 characters).");

        await tx.RunAsync(async () =>
        {
            var doc = await db.AiccDocuments.FirstOrDefaultAsync(row => row.Id == id && row.Kind == AiccQaKinds.ReleaseIncident, ct)
                      ?? throw ApiException.NotFound("aicc_qa_incident_not_found", "That incident does not exist.");
            if (doc.Status == target) throw ApiException.Conflict("aicc_qa_no_change", $"That incident is already {target}.");
            var body = AiccQaDocs.Read<AiccQaIncidentBody>(doc);
            var before = doc.Status;
            doc.Status = target;
            body.Note = text ?? body.Note;
            body.StatusChangedBy = actor.Id;
            body.StatusChangedAt = DateTimeOffset.UtcNow;
            AiccQaDocs.Write(doc, body);
            await audit.AppendAsync(actor, "qa.incident_status", "qa_incident", id, new { status = before }, new { status = target }, text, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return await GetAsync(id, ct);
    }

    public async Task<AiccQaRegressionDetail> ToRegressionAsync(string id, string? name, string? correctedContentJson, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Converting an incident needs the Content Editor role.");
        var doc = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id && row.Kind == AiccQaKinds.ReleaseIncident, ct)
                  ?? throw ApiException.NotFound("aicc_qa_incident_not_found", "That incident does not exist.");
        var body = AiccQaDocs.Read<AiccQaIncidentBody>(doc);
        if (doc.Status != AiccQaStates.Confirmed)
            throw ApiException.Conflict("aicc_qa_incident_unconfirmed", "Only a confirmed incident can become a regression case. Confirm it first.");
        if (!string.IsNullOrWhiteSpace(body.LinkedRegressionId))
            throw ApiException.Conflict("aicc_qa_already_linked", "This incident already has a regression case.");

        var version = await db.AiccAssetVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == body.AssetVersionId, ct)
                      ?? throw ApiException.NotFound("aicc_version_not_found", "The version of this incident no longer exists.");
        var asset = await db.AiccAssets.AsNoTracking().FirstAsync(a => a.Id == version.AssetId, ct);
        var runs = await db.AiccReviewRuns.AsNoTracking().Where(r => r.AssetVersionId == body.AssetVersionId).ToListAsync(ct);
        var findings = await db.AiccFindings.AsNoTracking().Where(f => f.AssetVersionId == body.AssetVersionId).ToListAsync(ct);
        var attribution = BuildAttribution(body, runs, findings);
        var latestReview = runs.Where(r => r.Profile != AiccQaConstants.ValidatorsProfile).OrderByDescending(r => r.StartedAt).FirstOrDefault();

        var input = new AiccQaRegressionInput(
            Name: AiccQaDocs.Clip(AiccQaDocs.Blank(name) ?? $"Escape: {body.AssetTitle} v{body.VersionNumber}", 200),
            Skill: asset.Skill,
            Profession: asset.Profession,
            AssetType: asset.AssetType,
            ContentJson: version.ContentJson,
            CorrectedContentJson: AiccQaDocs.Blank(correctedContentJson),
            ExpectedDefects: [new AiccQaDefectInput("d1", body.Category, body.Severity, body.Anchor, AiccQaDocs.Clip(body.Description, 500), false)],
            SourceKind: "release_incident",
            SourceRef: doc.Id,
            SourceVersionId: version.Id,
            MissedBy: attribution.Reviewers.Where(r => !r.Flagged)
                .Select(r => new AiccQaReviewerRef { Role = r.Role, Provider = r.Provider, Model = r.Model })
                .DistinctBy(x => (x.Role, x.Provider, x.Model)).ToList(),
            ReviewProfile: latestReview?.Profile,
            BundleId: latestReview is null ? null : AiccQaReports.BundleIdOf(latestReview.RequiredRolesJson),
            Notes: $"Created from a confirmed post-release incident discovered by {body.DiscoveredBy}.");
        var created = await cases.CreateRegressionAsync(input, actor, ct);

        await tx.RunAsync(async () =>
        {
            var tracked = await db.AiccDocuments.FirstAsync(row => row.Id == id, ct);
            var current = AiccQaDocs.Read<AiccQaIncidentBody>(tracked);
            current.LinkedRegressionId = created.Summary.Id;
            AiccQaDocs.Write(tracked, current);
            await audit.AppendAsync(actor, "qa.incident_linked", "qa_incident", id, null, new { regressionId = created.Summary.Id }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return created;
    }

    public async Task<AiccQaEscapeReport> EscapesAsync(int days, CancellationToken ct)
    {
        days = Math.Clamp(days, 1, 3650);
        var since = DateTimeOffset.UtcNow.AddDays(-days);
        var docs = await db.AiccDocuments.AsNoTracking()
            .Where(row => row.Kind == AiccQaKinds.ReleaseIncident && row.CreatedAt >= since && row.Status != AiccQaStates.Dismissed)
            .OrderByDescending(row => row.CreatedAt).Take(200).ToListAsync(ct);
        var parsed = docs.Select(row => (Doc: row, Body: AiccQaDocs.Read<AiccQaIncidentBody>(row))).ToList();
        var confirmed = parsed.Where(item => item.Doc.Status == AiccQaStates.Confirmed).ToList();
        var reported = parsed.Count(item => item.Doc.Status == AiccQaStates.Reported);

        var confirmedVersionIds = confirmed.Select(item => item.Body.AssetVersionId).Distinct(StringComparer.Ordinal).ToList();
        var incidentRuns = confirmedVersionIds.Count == 0
            ? new List<AiccReviewRun>()
            : await db.AiccReviewRuns.AsNoTracking()
                .Where(r => confirmedVersionIds.Contains(r.AssetVersionId) && r.Profile != AiccQaConstants.ValidatorsProfile).ToListAsync(ct);
        var incidentFindings = confirmedVersionIds.Count == 0
            ? new List<AiccFinding>()
            : await db.AiccFindings.AsNoTracking().Where(f => confirmedVersionIds.Contains(f.AssetVersionId)).ToListAsync(ct);

        var incidentRows = new List<AiccQaEscapeIncidentRow>();
        var missedByRole = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var flaggedByRole = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var (doc, body) in confirmed)
        {
            var attribution = BuildAttribution(body,
                incidentRuns.Where(r => r.AssetVersionId == body.AssetVersionId).ToList(),
                incidentFindings.Where(f => f.AssetVersionId == body.AssetVersionId).ToList());
            incidentRows.Add(new AiccQaEscapeIncidentRow(doc.Id, body.AssetTitle, body.Skill, body.Severity, body.Category, attribution.RolesMissed, attribution.RolesFlagged));
            foreach (var role in attribution.RolesMissed)
            {
                if (!missedByRole.TryGetValue(role, out var set)) missedByRole[role] = set = new HashSet<string>(StringComparer.Ordinal);
                set.Add(body.AssetVersionId);
            }

            foreach (var role in attribution.RolesFlagged)
            {
                if (!flaggedByRole.TryGetValue(role, out var set)) flaggedByRole[role] = set = new HashSet<string>(StringComparer.Ordinal);
                set.Add(body.AssetVersionId);
            }
        }

        // Denominator: versions that were actually released inside the window, and which roles reviewed each of them.
        var releasedIds = await db.AiccPublications.AsNoTracking().Where(p => p.CreatedAt >= since).Select(p => p.AssetVersionId).Distinct().Take(5000).ToListAsync(ct);
        var reviewedByRole = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        if (releasedIds.Count > 0)
        {
            var releasedRuns = await db.AiccReviewRuns.AsNoTracking()
                .Where(r => releasedIds.Contains(r.AssetVersionId) && r.Profile != AiccQaConstants.ValidatorsProfile && r.Status == "completed")
                .Select(r => new { r.AssetVersionId, r.ReportJson }).ToListAsync(ct);
            foreach (var releasedRun in releasedRuns)
            {
                foreach (var part in AiccQaReports.ParseRolesCompleted(releasedRun.ReportJson))
                {
                    if (!reviewedByRole.TryGetValue(part.Role, out var set)) reviewedByRole[part.Role] = set = new HashSet<string>(StringComparer.Ordinal);
                    set.Add(releasedRun.AssetVersionId);
                }
            }
        }

        var roles = reviewedByRole.Keys.Concat(missedByRole.Keys).Concat(flaggedByRole.Keys).Distinct(StringComparer.Ordinal)
            .OrderBy(role => AiccQaReports.RoleRank(role)).ThenBy(role => role, StringComparer.Ordinal).ToList();
        var byRole = new List<AiccQaEscapeRoleRow>();
        foreach (var role in roles)
        {
            var reviewed = reviewedByRole.TryGetValue(role, out var reviewedSet) ? reviewedSet.Count : 0;
            var missedCount = missedByRole.TryGetValue(role, out var missedSet) ? missedSet.Count : 0;
            var flaggedCount = flaggedByRole.TryGetValue(role, out var flaggedSet) ? flaggedSet.Count : 0;
            byRole.Add(new AiccQaEscapeRoleRow(role, AiccRoles.Label(role), reviewed, missedCount, flaggedCount, reviewed == 0 ? null : (double)missedCount / reviewed));
        }

        var released = releasedIds.Count;
        var escapedVersions = confirmedVersionIds.Count;
        var notes = new List<string>
        {
            "Only confirmed incidents count. A role is listed as MISSED when it reviewed that exact version and raised no finding with the incident's category or location at a sufficient severity; FLAGGED-BUT-RELEASED means it did flag it and a person set the finding aside or overrode it.",
            "The denominator is the versions published inside the period that a model reviewer completed. These are small-number estimates: a low rate is not proof of correctness, and the human sampling policy still applies.",
        };
        return new AiccQaEscapeReport(days, confirmed.Count, reported, released, released == 0 ? null : (double)escapedVersions / released, byRole, incidentRows, notes);
    }

    // ── Attribution (pure over loaded rows) ────────────────────────────────

    private static IReadOnlyList<AiccQaParticipant> ParticipantsOf(AiccReviewRun run)
        => run.Profile == AiccQaConstants.ValidatorsProfile
            ? new List<AiccQaParticipant> { new(AiccRoles.CodeValidator, null, null) }
            : AiccQaReports.ParseRolesCompleted(run.ReportJson);

    private static AiccQaIncidentAttribution BuildAttribution(AiccQaIncidentBody body, IReadOnlyList<AiccReviewRun> runs, IReadOnlyList<AiccFinding> findings)
    {
        var defect = new AiccQaDefect { Id = "incident", Category = body.Category, Severity = body.Severity, Anchor = body.Anchor, Description = body.Description };
        var facts = findings.Select(f => new AiccQaFindingFact(f.Id, f.ReviewerRole, f.Provider, f.Model, f.Severity, f.Category, f.LocationSpan, f.Status)).ToList();
        var reviewers = new List<AiccQaReviewerAttribution>();
        foreach (var run in runs.OrderBy(r => r.StartedAt))
        {
            foreach (var part in ParticipantsOf(run))
            {
                var support = AiccQaMatching.Supporting(facts.Where(f => f.Role == part.Role), defect);
                reviewers.Add(new AiccQaReviewerAttribution(
                    part.Role, AiccRoles.Label(part.Role), part.Provider, part.Model, run.Id, run.Profile, run.Round, support.Count > 0, support.Select(f => f.Id).ToList()));
            }
        }

        var flaggedRoles = reviewers.Where(r => r.Flagged).Select(r => r.Role).Distinct(StringComparer.Ordinal).ToList();
        var missedRoles = reviewers.Where(r => !r.Flagged).Select(r => r.Role).Distinct(StringComparer.Ordinal).Where(role => !flaggedRoles.Contains(role)).ToList();
        var runRefs = runs.OrderBy(r => r.StartedAt)
            .Select(r => new AiccQaRunRef(r.Id, r.Profile, r.Round, r.Status, r.Result, r.Degraded, r.StartedAt)).ToList();
        var rows = findings.OrderBy(f => f.CreatedAt)
            .Select(f => new AiccQaFindingRow(f.Id, f.ReviewerRole, f.Severity, f.Category, f.LocationSpan, f.Status, AiccQaDocs.Clip(f.Explanation, 300), f.QuoteVerified)).ToList();
        const string note =
            "Reviewers listed as missed took part in the review of this exact version and raised no finding with the incident's category or location at a sufficient severity. " +
            "A reviewer listed as flagged raised one: if the version was released anyway, the finding was set aside or overridden by a person (see each finding's status).";
        return new AiccQaIncidentAttribution(runRefs, reviewers, rows, missedRoles, flaggedRoles, note);
    }

    private static AiccQaIncidentSummary ToSummary(AiccDocument doc, AiccQaIncidentBody body)
        => new(doc.Id, body.AssetVersionId, body.AssetTitle, body.Skill, body.Severity, body.Category, AiccQaDocs.Clip(body.Description, 240), body.DiscoveredBy,
            body.DiscoveredAt, doc.Status ?? AiccQaStates.Reported, body.LinkedRegressionId, doc.CreatedAt);
}

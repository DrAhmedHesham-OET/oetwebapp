using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Knowledge;

/// <summary>
/// Knowledge source register (spec section 10): provenance, immutable versions, injection-safe import, a version diff, Super Admin approval and
/// rollback, search, and the future Reading and Listening slots that stay NOT SUPPLIED until a real, approved source exists. An imported or typed
/// text is ALWAYS a draft; only a Super Admin approves an exact version, bound to the SHA-256 of its text. Nothing here edits a bundle, an asset or any
/// candidate-facing runtime: a bundle pins an exact version through its <c>Reference</c>.
/// </summary>
public interface IAiccKnowledgeService
{
    Task<IReadOnlyList<AiccKbSourceSummary>> ListAsync(AiccKbSourceQuery query, CancellationToken ct);
    Task<AiccKbSourceDetail> GetAsync(string sourceId, CancellationToken ct);
    Task<AiccKbVersionView> GetVersionAsync(string sourceId, int versionNumber, CancellationToken ct);
    Task<AiccKbDiffReport> DiffAsync(string sourceId, int fromVersion, int toVersion, CancellationToken ct);
    Task<AiccKbVersionView> CreateAsync(AiccKbSourceInput input, AiccActor actor, CancellationToken ct);
    Task<AiccKbVersionView> AddVersionAsync(string sourceId, AiccKbSourceInput input, AiccActor actor, CancellationToken ct);
    Task<AiccKbImportResult> ImportAsync(AiccKbImportInput input, string fileName, string contentType, byte[] bytes, AiccActor actor, CancellationToken ct);
    Task<AiccKbVersionView> ApproveAsync(string sourceId, int versionNumber, string reason, bool acknowledgeSignals, AiccActor actor, CancellationToken ct);
    Task<AiccKbVersionView> RollbackAsync(string sourceId, int targetVersion, string reason, AiccActor actor, CancellationToken ct);
    Task<AiccKbSourceDetail> RetireAsync(string sourceId, string reason, AiccActor actor, CancellationToken ct);
    Task<AiccKbSlotReport> SlotsAsync(CancellationToken ct);
}

public sealed class AiccKnowledgeService(
    LearnerDbContext db,
    IAiccTransaction tx,
    IAiccAuditService audit,
    IAiccDocumentImporter importer,
    IAiccRegistryService registry) : IAiccKnowledgeService
{
    private const string EntityKind = "knowledge_source";
    private const int MaxTags = 20;
    private const int MaxSignalsKept = 50;

    /// <summary>A stored text row is {"text":"..."} with the web (camel case) names: 9 characters before the text value and 2 after it.</summary>
    private const int TextWrapperPrefixChars = 9;
    private const int TextWrapperChars = 11;

    /// <summary>The text rows use a relaxed encoder so an apostrophe or an accented letter is stored as itself and a plain text search can find it.</summary>
    private static readonly JsonSerializerOptions TextOptions = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private sealed record Clean(
        string Title, string Kind, string Skill, string? Profession, List<string> Tags, string? VersionLabel,
        string SuppliedBy, string? Origin, DateTimeOffset? SuppliedAt, string Text);

    private sealed record SourceRow(string RowId, string Status, AiccKbVersionBody Body, DateTimeOffset UpdatedAt);

    // ── Reading ─────────────────────────────────────────────────────────────

    private static AiccKbVersionBody? ReadBody(string json) => JsonSupport.Deserialize<AiccKbVersionBody?>(json, null);

    private static string Reference(AiccKbVersionBody b) => $"kb:{b.SourceId}@v{b.VersionNumber}#{b.Sha256[..12]}";

    private static AiccKbVersionView ToView(string rowId, string status, AiccKbVersionBody b, DateTimeOffset createdAt, string createdBy, string? text)
        => new(b.SourceId, b.VersionNumber, rowId, status, b.VersionLabel, b.Title, b.Kind, b.Skill, b.Profession, b.Tags, b.Provenance, b.Sha256, b.CharCount,
            b.ParentVersionNumber, b.Approval, Reference(b), createdAt, createdBy, b.RetiredReason, text);

    private async Task<List<(AiccDocument Row, AiccKbVersionBody Body)>> LoadVersionsAsync(string sourceId, bool track, CancellationToken ct)
    {
        var query = db.AiccDocuments.Where(d => d.Kind == AiccDocumentKinds.KnowledgeSource && d.RefId == sourceId);
        if (!track) query = query.AsNoTracking();
        var rows = await query.ToListAsync(ct);
        var list = new List<(AiccDocument Row, AiccKbVersionBody Body)>();
        foreach (var row in rows)
        {
            var body = ReadBody(row.BodyJson);
            if (body is not null) list.Add((row, body));
        }

        return list.OrderBy(x => x.Body.VersionNumber).ToList();
    }

    private async Task<string> LoadTextAsync(AiccKbVersionBody body, CancellationToken ct)
    {
        var row = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == body.TextDocumentId && d.Kind == AiccKbDocKinds.SourceText, ct)
                  ?? throw ApiException.Conflict("aicc_kb_text_missing", "The text of this version is missing from the store.");
        var text = JsonSupport.Deserialize<AiccKbTextBody?>(row.BodyJson, null)?.Text ?? "";
        if (AiccHash.Sha256Hex(text) != body.Sha256)
            throw ApiException.Conflict("aicc_kb_text_tampered", "The stored text no longer matches its recorded hash.");
        return text;
    }

    private static AiccKbSourceSummary Summarise(IReadOnlyList<SourceRow> versions)
    {
        var latest = versions.OrderByDescending(v => v.Body.VersionNumber).First();
        var approved = versions.Where(v => v.Status == AiccKbStatuses.Approved).OrderByDescending(v => v.Body.VersionNumber).FirstOrDefault();
        return new AiccKbSourceSummary(latest.Body.SourceId, latest.Body.Title, latest.Body.Kind, latest.Body.Skill, latest.Body.Profession, latest.Body.Tags,
            latest.Body.VersionLabel, versions.Count, latest.Body.VersionNumber, latest.Status, approved?.Body.VersionNumber,
            latest.Body.Provenance.InjectionSignals.Count, versions.Max(v => v.UpdatedAt));
    }

    private async Task<List<SourceRow>> LoadAllMetadataAsync(CancellationToken ct)
    {
        var rows = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccDocumentKinds.KnowledgeSource)
            .Select(d => new { d.Id, d.Status, d.BodyJson, d.UpdatedAt }).ToListAsync(ct);
        var result = new List<SourceRow>();
        foreach (var r in rows)
        {
            var body = ReadBody(r.BodyJson);
            if (body is not null) result.Add(new SourceRow(r.Id, r.Status ?? AiccKbStatuses.Draft, body, r.UpdatedAt));
        }

        return result;
    }

    public async Task<IReadOnlyList<AiccKbSourceSummary>> ListAsync(AiccKbSourceQuery query, CancellationToken ct)
    {
        var all = await LoadAllMetadataAsync(ct);
        var search = query.Search?.Trim();
        HashSet<string>? textHits = null;
        if (!string.IsNullOrEmpty(search))
        {
            // Text rows are searched in the database so no document text is loaded just to filter. The needle is JSON-encoded the way the text row was.
            // A text row is stored as {"text":"<the text>"}: only the text value is searched (the 9-character wrapper in front and the 2 characters
            // after it are cut off), so a word such as "text" does not match every row.
            var needle = JsonEncodedText.Encode(search.ToLowerInvariant(), JavaScriptEncoder.UnsafeRelaxedJsonEscaping).ToString();
            var hits = await db.AiccDocuments.AsNoTracking()
                .Where(d => d.Kind == AiccKbDocKinds.SourceText && d.BodyJson.Length > TextWrapperChars
                            && d.BodyJson.Substring(TextWrapperPrefixChars, d.BodyJson.Length - TextWrapperChars).ToLower().Contains(needle))
                .Select(d => d.RefId).ToListAsync(ct);
            textHits = hits.Where(h => h is not null).Select(h => h!).ToHashSet(StringComparer.Ordinal);
        }

        var summaries = new List<AiccKbSourceSummary>();
        foreach (var group in all.GroupBy(r => r.Body.SourceId))
        {
            var versions = group.ToList();
            var latest = versions.OrderByDescending(v => v.Body.VersionNumber).First().Body;
            if (!string.IsNullOrWhiteSpace(query.Skill) && !string.Equals(latest.Skill, query.Skill, StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.IsNullOrWhiteSpace(query.Profession) && !string.Equals(latest.Profession, query.Profession.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.IsNullOrWhiteSpace(query.Kind) && !string.Equals(latest.Kind, query.Kind, StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.IsNullOrWhiteSpace(query.Tag) && !latest.Tags.Any(t => string.Equals(t, query.Tag.Trim(), StringComparison.OrdinalIgnoreCase))) continue;

            var summary = Summarise(versions);
            if (!string.IsNullOrWhiteSpace(query.Status))
            {
                var wanted = query.Status.Trim().ToLowerInvariant();
                var matches = summary.LatestStatus == wanted || (wanted == AiccKbStatuses.Approved && summary.ApprovedVersion is not null);
                if (!matches) continue;
            }

            if (!string.IsNullOrEmpty(search))
            {
                var inMetadata = latest.Title.Contains(search, StringComparison.OrdinalIgnoreCase)
                                 || latest.Tags.Any(t => t.Contains(search, StringComparison.OrdinalIgnoreCase));
                var inText = textHits is not null && versions.Any(v => v.Body.TextDocumentId.Length > 0 && textHits.Contains(v.RowId));
                if (!inMetadata && !inText) continue;
            }

            summaries.Add(summary);
        }

        var take = Math.Clamp(query.Take <= 0 ? 50 : query.Take, 1, Tunables.AiccKbSearchMaxResults.Value);
        return summaries.OrderByDescending(s => s.UpdatedAt).Take(take).ToList();
    }

    public async Task<AiccKbSourceDetail> GetAsync(string sourceId, CancellationToken ct)
    {
        var versions = await LoadVersionsAsync(sourceId, track: false, ct);
        if (versions.Count == 0) throw ApiException.NotFound("aicc_kb_source_not_found", "That knowledge source does not exist.");
        var rows = versions.Select(v => new SourceRow(v.Row.Id, v.Row.Status ?? AiccKbStatuses.Draft, v.Body, v.Row.UpdatedAt)).ToList();
        var views = versions.OrderByDescending(v => v.Body.VersionNumber)
            .Select(v => ToView(v.Row.Id, v.Row.Status ?? AiccKbStatuses.Draft, v.Body, v.Row.CreatedAt, v.Row.CreatedBy, null)).ToList();
        return new AiccKbSourceDetail(Summarise(rows), views);
    }

    public async Task<AiccKbVersionView> GetVersionAsync(string sourceId, int versionNumber, CancellationToken ct)
    {
        var versions = await LoadVersionsAsync(sourceId, track: false, ct);
        var found = versions.FirstOrDefault(v => v.Body.VersionNumber == versionNumber);
        if (found.Row is null) throw ApiException.NotFound("aicc_kb_version_not_found", "That version does not exist.");
        var text = await LoadTextAsync(found.Body, ct);
        return ToView(found.Row.Id, found.Row.Status ?? AiccKbStatuses.Draft, found.Body, found.Row.CreatedAt, found.Row.CreatedBy, text);
    }

    public async Task<AiccKbDiffReport> DiffAsync(string sourceId, int fromVersion, int toVersion, CancellationToken ct)
    {
        var a = await GetVersionAsync(sourceId, fromVersion, ct);
        var b = await GetVersionAsync(sourceId, toVersion, ct);
        var diff = AiccKbDiff.Lines(a.Text, b.Text);
        return new AiccKbDiffReport(a with { Text = null }, b with { Text = null }, diff, a.Sha256 == b.Sha256);
    }

    // ── Writing: create, new version, import ────────────────────────────────

    private static void RequireEdit(AiccActor actor)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Changing the Knowledge centre needs the Content Editor role.");
    }

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static List<string> CleanTags(IReadOnlyList<string>? tags)
        => (tags ?? Array.Empty<string>()).Select(t => t.Trim().ToLowerInvariant()).Where(t => t.Length > 0).Distinct(StringComparer.Ordinal).Take(MaxTags).ToList();

    /// <summary>Validates a complete input (create) or fills the gaps from the latest version (new version), then checks every field.</summary>
    private static Clean Validate(AiccKbSourceInput input, AiccKbVersionBody? fallback, string fallbackText, AiccActor actor)
    {
        var title = Blank(input.Title) ?? fallback?.Title;
        var kind = Blank(input.Kind)?.ToLowerInvariant() ?? fallback?.Kind;
        var skill = Blank(input.Skill)?.ToLowerInvariant() ?? fallback?.Skill;
        var profession = input.Profession is null ? fallback?.Profession : Blank(input.Profession);
        var tags = input.Tags is null ? (fallback is null ? new List<string>() : new List<string>(fallback.Tags)) : CleanTags(input.Tags);
        var label = input.VersionLabel is null ? null : Blank(input.VersionLabel);
        var suppliedBy = Blank(input.SuppliedBy) ?? fallback?.Provenance.SuppliedBy ?? actor.Name;
        var origin = input.Origin is null ? fallback?.Provenance.Origin : Blank(input.Origin);
        var suppliedAt = input.SuppliedAt ?? fallback?.Provenance.SuppliedAt;
        var text = input.Text is null ? fallbackText : AiccKbDocumentImporter.NormaliseText(input.Text);

        var problems = new List<ApiFieldError>();
        if (string.IsNullOrWhiteSpace(title) || title.Length > 256) problems.Add(new ApiFieldError("title", "invalid", "A title of 1 to 256 characters is required."));
        if (kind is null || !AiccKbSourceKinds.All.Contains(kind, StringComparer.Ordinal))
            problems.Add(new ApiFieldError("kind", "invalid", $"The kind must be one of: {string.Join(", ", AiccKbSourceKinds.All)}."));
        if (skill is null || !AiccKbSkills.All.Contains(skill, StringComparer.Ordinal))
            problems.Add(new ApiFieldError("skill", "invalid", $"The skill must be one of: {string.Join(", ", AiccKbSkills.All)}."));
        if ((profession?.Length ?? 0) > 32) problems.Add(new ApiFieldError("profession", "too_long", "At most 32 characters."));
        if ((label?.Length ?? 0) > 64) problems.Add(new ApiFieldError("versionLabel", "too_long", "At most 64 characters."));
        if (tags.Any(t => t.Length > 40)) problems.Add(new ApiFieldError("tags", "too_long", "Each tag may be at most 40 characters."));
        if (suppliedBy.Length > 128) problems.Add(new ApiFieldError("suppliedBy", "too_long", "At most 128 characters."));
        if ((origin?.Length ?? 0) > 256) problems.Add(new ApiFieldError("origin", "too_long", "At most 256 characters."));
        var maxChars = Tunables.AiccKbMaxTextChars.Value;
        if (string.IsNullOrWhiteSpace(text)) problems.Add(new ApiFieldError("text", "required", "The text is required."));
        else if (text.Length > maxChars) problems.Add(new ApiFieldError("text", "too_long", $"The text is {text.Length} characters; the limit is {maxChars} (Tunables: Longest knowledge text)."));
        if (problems.Count > 0) throw ApiException.Validation("aicc_kb_invalid", "The knowledge source is not valid.", problems);

        return new Clean(title!.Trim(), kind!, skill!, profession, tags, label, suppliedBy, origin, suppliedAt, text);
    }

    private static AiccKbScanOptions ScanOptions() => new(Tunables.AiccKbInjectionBase64MinChars.Value);

    private static List<string> Cap(IEnumerable<string> items) => items.Take(MaxSignalsKept).ToList();

    public async Task<AiccKbVersionView> CreateAsync(AiccKbSourceInput input, AiccActor actor, CancellationToken ct)
    {
        RequireEdit(actor);
        var clean = Validate(input, null, "", actor);
        var scan = AiccKbInjectionScanner.Scan(clean.Text, ScanOptions());
        var provenance = new AiccKbProvenance(clean.SuppliedBy, clean.SuppliedAt, clean.Origin ?? "typed or pasted in the admin screen", null, "text", [], Cap(scan.Describe()));
        return await SaveDraftAsync(null, clean, provenance, actor, "knowledge.source_created", ct);
    }

    public async Task<AiccKbVersionView> AddVersionAsync(string sourceId, AiccKbSourceInput input, AiccActor actor, CancellationToken ct)
    {
        RequireEdit(actor);
        var versions = await LoadVersionsAsync(sourceId, track: false, ct);
        if (versions.Count == 0) throw ApiException.NotFound("aicc_kb_source_not_found", "That knowledge source does not exist.");
        var latest = versions[^1].Body;
        var latestText = await LoadTextAsync(latest, ct);
        var clean = Validate(input, latest, latestText, actor);
        var scan = AiccKbInjectionScanner.Scan(clean.Text, ScanOptions());
        // Provenance describes who supplied THIS version, and the injection scan is always run again on the exact text being stored.
        var provenance = new AiccKbProvenance(clean.SuppliedBy, clean.SuppliedAt ?? DateTimeOffset.UtcNow, clean.Origin ?? "typed or pasted in the admin screen", null, "text", [], Cap(scan.Describe()));
        return await SaveDraftAsync(sourceId, clean, provenance, actor, "knowledge.version_created", ct);
    }

    public async Task<AiccKbImportResult> ImportAsync(AiccKbImportInput input, string fileName, string contentType, byte[] bytes, AiccActor actor, CancellationToken ct)
    {
        RequireEdit(actor);
        if (string.IsNullOrWhiteSpace(fileName) || fileName.Length > 255)
            throw ApiException.Validation("aicc_kb_file_name", "The file needs a name of at most 255 characters.");

        // Everything below is read as UNTRUSTED DATA. The importer never executes or obeys anything it finds.
        var extracted = await importer.ExtractAsync(fileName, contentType, bytes, ct);
        if (string.IsNullOrWhiteSpace(extracted.Text))
            throw ApiException.Validation("aicc_kb_import_empty", "No text could be read from the file. " + string.Join(" ", extracted.Warnings));

        AiccKbVersionBody? fallback = null;
        var fallbackText = "";
        if (!string.IsNullOrWhiteSpace(input.SourceId))
        {
            var versions = await LoadVersionsAsync(input.SourceId, track: false, ct);
            if (versions.Count == 0) throw ApiException.NotFound("aicc_kb_source_not_found", "That knowledge source does not exist.");
            fallback = versions[^1].Body;
            fallbackText = await LoadTextAsync(fallback, ct);
        }

        var asInput = new AiccKbSourceInput(
            string.IsNullOrWhiteSpace(input.Title) ? (fallback is null ? Path.GetFileNameWithoutExtension(fileName) : null) : input.Title,
            input.Kind, input.Skill, input.Profession, input.Tags, input.VersionLabel, input.SuppliedBy, input.Origin, null, extracted.Text);
        var clean = Validate(asInput, fallback, fallbackText, actor);
        var provenance = new AiccKbProvenance(clean.SuppliedBy, DateTimeOffset.UtcNow, clean.Origin ?? $"imported file {Clip(fileName, 200)}", Clip(fileName, 255), extracted.Format,
            Cap(extracted.Warnings), Cap(extracted.InjectionSignals));
        var version = await SaveDraftAsync(input.SourceId, clean, provenance, actor, "knowledge.source_imported", ct);
        return new AiccKbImportResult(version, extracted.Format, extracted.Warnings, extracted.InjectionSignals, version.Status == AiccKbStatuses.Draft);
    }

    /// <summary>The one place a draft is written: a new source (version 1) or the next version of an existing one. Always a draft, never approved here.</summary>
    private async Task<AiccKbVersionView> SaveDraftAsync(string? sourceId, Clean clean, AiccKbProvenance provenance, AiccActor actor, string auditAction, CancellationToken ct)
    {
        return await tx.RunAsync(async () =>
        {
            var id = sourceId ?? Guid.NewGuid().ToString("N");
            var number = 1;
            int? parent = null;
            if (sourceId is not null)
            {
                var existing = await LoadVersionsAsync(sourceId, track: false, ct);
                if (existing.Count == 0) throw ApiException.NotFound("aicc_kb_source_not_found", "That knowledge source does not exist.");
                if (existing.All(v => v.Row.Status == AiccKbStatuses.Retired))
                    throw ApiException.Conflict("aicc_kb_source_retired", "This source is retired. Create a new source instead.");
                var latest = existing[^1].Body;
                var sameText = AiccHash.Sha256Hex(clean.Text) == latest.Sha256;
                var sameMeta = clean.Title == latest.Title && clean.Kind == latest.Kind && clean.Skill == latest.Skill && clean.Profession == latest.Profession
                               && clean.Tags.SequenceEqual(latest.Tags) && clean.VersionLabel == latest.VersionLabel;
                if (sameText && sameMeta) throw ApiException.Conflict("aicc_kb_no_change", "Nothing changed from the latest version.");
                number = latest.VersionNumber + 1;
                parent = latest.VersionNumber;
            }

            var view = AddVersionRows(id, number, AiccKbStatuses.Draft, clean, provenance, parent, null, actor);
            await audit.AppendAsync(actor, auditAction, EntityKind, id, null,
                new { versionNumber = number, view.Title, view.Kind, view.Skill, view.Profession, view.Sha256, view.CharCount, status = AiccKbStatuses.Draft, signals = provenance.InjectionSignals.Count, provenance.FileName }, null, ct);
            await db.SaveChangesAsync(ct);
            return view;
        }, ct);
    }

    private AiccKbVersionView AddVersionRows(string sourceId, int number, string status, Clean clean, AiccKbProvenance provenance, int? parent, AiccKbApprovalRecord? approval, AiccActor actor)
    {
        var now = AiccHash.NowMicros();
        var versionRowId = Guid.NewGuid().ToString("N");
        var textRowId = Guid.NewGuid().ToString("N");
        var body = new AiccKbVersionBody(sourceId, number, clean.VersionLabel, clean.Title, clean.Kind, clean.Skill, clean.Profession, clean.Tags, provenance,
            AiccHash.Sha256Hex(clean.Text), clean.Text.Length, textRowId, parent, approval, null, null);
        db.AiccDocuments.Add(new AiccDocument
        {
            Id = versionRowId, Kind = AiccDocumentKinds.KnowledgeSource, RefId = sourceId, Status = status,
            BodyJson = JsonSupport.Serialize(body), CreatedBy = actor.Id, CreatedAt = now, UpdatedAt = now,
        });
        db.AiccDocuments.Add(new AiccDocument
        {
            Id = textRowId, Kind = AiccKbDocKinds.SourceText, RefId = versionRowId, Status = "stored",
            BodyJson = JsonSerializer.Serialize(new AiccKbTextBody(clean.Text), TextOptions), CreatedBy = actor.Id, CreatedAt = now, UpdatedAt = now,
        });
        return ToView(versionRowId, status, body, now, actor.Id, null);
    }

    // ── Approval, rollback, retirement (Super Admin) ────────────────────────

    private static string RequireReason(string? reason, string what)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3 || reason.Length > 1000)
            throw ApiException.Validation("aicc_reason_required", $"A reason of 3 to 1000 characters is required to {what}.");
        return reason.Trim();
    }

    public async Task<AiccKbVersionView> ApproveAsync(string sourceId, int versionNumber, string reason, bool acknowledgeSignals, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can approve a knowledge version.");
        var why = RequireReason(reason, "approve a knowledge version");

        return await tx.RunAsync(async () =>
        {
            var versions = await LoadVersionsAsync(sourceId, track: true, ct);
            var index = versions.FindIndex(v => v.Body.VersionNumber == versionNumber);
            if (index < 0) throw ApiException.NotFound("aicc_kb_version_not_found", "That version does not exist.");
            var (row, body) = versions[index];
            if (row.Status != AiccKbStatuses.Draft)
                throw ApiException.Conflict("aicc_kb_not_draft", $"Only a draft version can be approved; this one is {row.Status}.");
            var text = await LoadTextAsync(body, ct);
            if (body.Provenance.InjectionSignals.Count > 0 && !acknowledgeSignals)
                throw ApiException.Conflict("aicc_kb_signals_unacknowledged",
                    $"This text contains {body.Provenance.InjectionSignals.Count} instruction-like or hidden-character signal(s). Read them against the text, then approve with the acknowledgement ticked, or reject the version.");

            var now = AiccHash.NowMicros();
            var approval = new AiccKbApprovalRecord(actor.Id, actor.Name, now, why, acknowledgeSignals, false, null);
            row.Status = AiccKbStatuses.Approved;
            row.BodyJson = JsonSupport.Serialize(body with { Approval = approval });
            row.UpdatedAt = now;
            await audit.AppendAsync(actor, "knowledge.version_approved", EntityKind, sourceId, new { status = AiccKbStatuses.Draft },
                new { versionNumber, body.Sha256, acknowledgedSignals = acknowledgeSignals, signals = body.Provenance.InjectionSignals.Count, chars = text.Length }, why, ct);
            await db.SaveChangesAsync(ct);
            return ToView(row.Id, row.Status, body with { Approval = approval }, row.CreatedAt, row.CreatedBy, null);
        }, ct);
    }

    public async Task<AiccKbVersionView> RollbackAsync(string sourceId, int targetVersion, string reason, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can roll a knowledge source back.");
        var why = RequireReason(reason, "roll a knowledge source back");

        return await tx.RunAsync(async () =>
        {
            var versions = await LoadVersionsAsync(sourceId, track: true, ct);
            if (versions.Count == 0) throw ApiException.NotFound("aicc_kb_source_not_found", "That knowledge source does not exist.");
            var target = versions.FirstOrDefault(v => v.Body.VersionNumber == targetVersion);
            if (target.Row is null) throw ApiException.NotFound("aicc_kb_version_not_found", "That version does not exist.");
            if (target.Row.Status != AiccKbStatuses.Approved)
                throw ApiException.Conflict("aicc_kb_rollback_not_approved", "Only a version that was approved can be rolled back to.");
            var current = versions.Where(v => v.Row.Status == AiccKbStatuses.Approved).MaxBy(v => v.Body.VersionNumber);
            if (current.Row is not null && current.Body.VersionNumber == targetVersion)
                throw ApiException.Conflict("aicc_kb_rollback_current", "That version is already the current approved version.");

            var text = await LoadTextAsync(target.Body, ct);
            var latest = versions.Max(v => v.Body.VersionNumber);
            var now = AiccHash.NowMicros();
            var approval = new AiccKbApprovalRecord(actor.Id, actor.Name, now, why, target.Body.Provenance.InjectionSignals.Count > 0, true, targetVersion);
            var clean = new Clean(target.Body.Title, target.Body.Kind, target.Body.Skill, target.Body.Profession, [.. target.Body.Tags],
                $"rollback to v{targetVersion}", target.Body.Provenance.SuppliedBy, $"rollback to version {targetVersion}", target.Body.Provenance.SuppliedAt, text);
            var provenance = new AiccKbProvenance(clean.SuppliedBy, clean.SuppliedAt, clean.Origin, target.Body.Provenance.FileName, target.Body.Provenance.Format,
                [.. target.Body.Provenance.ImportWarnings], [.. target.Body.Provenance.InjectionSignals]);
            var view = AddVersionRows(sourceId, latest + 1, AiccKbStatuses.Approved, clean, provenance, targetVersion, approval, actor);
            await audit.AppendAsync(actor, "knowledge.version_rolled_back", EntityKind, sourceId, new { currentApproved = current.Row is null ? (int?)null : current.Body.VersionNumber },
                new { restoredFromVersion = targetVersion, newVersion = latest + 1, view.Sha256 }, why, ct);
            await db.SaveChangesAsync(ct);
            return view;
        }, ct);
    }

    public async Task<AiccKbSourceDetail> RetireAsync(string sourceId, string reason, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can retire a knowledge source.");
        var why = RequireReason(reason, "retire a knowledge source");

        await tx.RunAsync(async () =>
        {
            var versions = await LoadVersionsAsync(sourceId, track: true, ct);
            if (versions.Count == 0) throw ApiException.NotFound("aicc_kb_source_not_found", "That knowledge source does not exist.");
            var live = versions.Where(v => v.Row.Status != AiccKbStatuses.Retired).ToList();
            if (live.Count == 0) throw ApiException.Conflict("aicc_kb_already_retired", "This source is already retired.");

            var now = AiccHash.NowMicros();
            foreach (var (row, body) in live)
            {
                row.Status = AiccKbStatuses.Retired;
                row.BodyJson = JsonSupport.Serialize(body with { RetiredReason = why, RetiredAt = now });
                row.UpdatedAt = now;
            }

            await audit.AppendAsync(actor, "knowledge.source_retired", EntityKind, sourceId, new { versions = live.Count },
                new { status = AiccKbStatuses.Retired }, why, ct);
            await db.SaveChangesAsync(ct);
        }, ct);

        return await GetAsync(sourceId, ct);
    }

    // ── Future source slots ─────────────────────────────────────────────────

    private static readonly IReadOnlyDictionary<string, string[]> SlotKeywords = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        [AiccKbSourceKinds.Rulebook] = ["rulebook"],
        [AiccKbSourceKinds.Blueprint] = ["blueprint"],
        [AiccKbSourceKinds.ExpertExample] = ["exemplar", "expert-authored", "representative", "scripts", "source materials"],
        [AiccKbSourceKinds.CorrectionHistory] = [],
        [AiccKbSourceKinds.PronunciationReference] = [],
        [AiccKbSourceKinds.QaFixture] = [],
    };

    public async Task<AiccKbSlotReport> SlotsAsync(CancellationToken ct)
    {
        var agents = await registry.ListAgentsAsync(ct);
        var rows = await LoadAllMetadataAsync(ct);
        var perSource = rows.GroupBy(r => r.Body.SourceId).Select(g => Summarise(g.ToList())).ToList();

        var factoryBySkill = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [AiccSkills.Writing] = AiccAgentTypes.WritingGenerator,
            [AiccSkills.Speaking] = AiccAgentTypes.SpeakingFactory,
            [AiccSkills.Reading] = AiccAgentTypes.ReadingFactory,
            [AiccSkills.Listening] = AiccAgentTypes.ListeningFactory,
        };

        var groups = new List<AiccKbSlotGroup>();
        foreach (var skill in AiccSkills.All)
        {
            var agent = agents.FirstOrDefault(a => a.Id == factoryBySkill[skill]);
            var missing = agent?.MissingDependencies ?? Array.Empty<string>();
            var slots = new List<AiccKbSlot>();
            foreach (var kind in AiccKbSourceKinds.SlotKinds)
            {
                var mine = perSource.Where(s => s.Skill == skill && s.Kind == kind && s.LatestStatus != AiccKbStatuses.Retired).ToList();
                var approved = mine.Count(s => s.ApprovedVersion is not null);
                var draftOnly = mine.Count(s => s.ApprovedVersion is null && s.LatestStatus == AiccKbStatuses.Draft);
                var keywords = SlotKeywords[kind];
                var depends = missing.Where(m => keywords.Any(k => m.Contains(k, StringComparison.OrdinalIgnoreCase))).ToList();
                slots.Add(new AiccKbSlot(skill, kind, AiccKbSourceKinds.Label(kind), AiccKbSlotStatus.For(approved, draftOnly), approved, draftOnly, depends));
            }

            // The wording follows the real state of the factory agent: "NOT BUILT" is only said while it is not active.
            var factoryState = agent?.Activation == AiccActivation.Active
                ? $"The {skill} factory agent is registered as ACTIVE (the owner's decision)."
                : $"The {skill} factory is NOT BUILT.";
            var notice = skill is AiccSkills.Reading or AiccSkills.Listening
                ? $"{factoryState} Nothing listed as NOT SUPPLIED has been uploaded or approved, and none of it can be assumed. Generation stays disabled until the owner supplies and approves the source package."
                : $"Existing {skill} rulebooks and templates live elsewhere in the platform and are subject to verification; this register shows only what has been added to the Knowledge centre.";
            groups.Add(new AiccKbSlotGroup(skill, agent?.Id, agent?.Activation, missing, slots, notice));
        }

        return new AiccKbSlotReport(groups);
    }
}

using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre.Playground;

/// <summary>One field of a governance register form. <c>Type</c> is text, longtext, datetime or choice.</summary>
public sealed record AiccPgFieldDef(string Name, string Label, string Type, bool Required, int MaxLength, IReadOnlyList<string> Choices, string Hint);

public sealed record AiccPgRegisterDef(
    string Key, string DocKind, string Title, string Description, bool Editable, IReadOnlyList<AiccPgFieldDef> Fields, IReadOnlyList<string> Statuses, string DefaultStatus);

/// <summary>The four governance registers (spec section 12 and AT-X8): retention policy, third-party processors, backup records and restore-test records. The form
/// fields are defined once, here, and the screen is drawn from them.</summary>
public static class AiccPgRegisters
{
    private static readonly string[] None = [];
    private static readonly string[] YesNo = ["yes", "no", "not_checked"];

    public static readonly IReadOnlyList<AiccPgRegisterDef> All =
    [
        new AiccPgRegisterDef("retention", AiccPgDocKinds.RetentionPolicy, "Retention policy register",
            "How long each class of data is kept, how it is deleted and who owns the decision. Edits are audited.", true,
            [
                new AiccPgFieldDef("dataClass", "Data class", "text", true, 120, None, "For example usage ledger, review snapshots, audit log, Playground inputs."),
                new AiccPgFieldDef("retentionPeriod", "Retention period", "text", true, 120, None, "For example 90 days, 7 years, until withdrawn."),
                new AiccPgFieldDef("deletionRule", "Deletion rule", "longtext", true, 1000, None, "How and when the data is deleted, and who confirms it."),
                new AiccPgFieldDef("owner", "Owner", "text", true, 120, None, "The person accountable for this data class."),
                new AiccPgFieldDef("notes", "Notes", "longtext", false, 2000, None, ""),
            ],
            ["active", "superseded"], "active"),
        new AiccPgRegisterDef("processors", AiccPgDocKinds.ProcessorRegister, "Third-party processor register",
            "Every third party that processes data for the Command Centre: purpose, what is shared, and the consent or licence position. Edits are audited.", true,
            [
                new AiccPgFieldDef("processor", "Processor", "text", true, 160, None, "For example Anthropic, OpenAI, ElevenLabs."),
                new AiccPgFieldDef("purpose", "Purpose", "longtext", true, 600, None, "What the processor does for the platform."),
                new AiccPgFieldDef("dataShared", "Data shared", "longtext", true, 600, None, "The categories of data sent. Candidate data is never sent without consent, anonymisation and approval."),
                new AiccPgFieldDef("region", "Processing region", "text", false, 120, None, ""),
                new AiccPgFieldDef("contractRef", "Contract or DPA reference", "text", false, 200, None, ""),
                new AiccPgFieldDef("consentLicenceNotes", "Consent and licence notes", "longtext", false, 2000, None, "For voices: the licence and consent position."),
            ],
            ["active", "under_review", "retired"], "active"),
        new AiccPgRegisterDef("backups", AiccPgDocKinds.BackupRecord, "Backup records",
            "Evidence that a backup was taken and verified (spec AT-X8). A record is never edited: a correction is a new record.", false,
            [
                new AiccPgFieldDef("performedAt", "When the backup ran", "datetime", true, 40, None, "UTC date and time, for example 2026-11-13 02:17."),
                new AiccPgFieldDef("what", "What was backed up", "text", true, 500, None, "For example database dump and learner media archive."),
                new AiccPgFieldDef("where", "Where it is stored", "text", true, 500, None, "For example the db-backup volume and the offsite bucket."),
                new AiccPgFieldDef("verifiedBy", "Verified by", "text", true, 120, None, "The person who confirmed the backup is readable."),
                new AiccPgFieldDef("verification", "How it was verified", "longtext", true, 1000, None, "For example pg_restore --list succeeded and the size matched."),
                new AiccPgFieldDef("result", "Result", "choice", true, 20, ["ok", "failed", "partial"], ""),
            ],
            ["recorded"], "recorded"),
        new AiccPgRegisterDef("restores", AiccPgDocKinds.RestoreRecord, "Restore-test records",
            "Evidence of a restore into a non-production environment (spec AT-X8): version history, assets, reviews and audit logs recovered, and the audit chain verified. A record is never edited.", false,
            [
                new AiccPgFieldDef("performedAt", "When the restore was tested", "datetime", true, 40, None, "UTC date and time."),
                new AiccPgFieldDef("environment", "Environment", "text", true, 200, None, "A non-production environment, never live."),
                new AiccPgFieldDef("restoredWhat", "What was restored", "longtext", true, 1000, None, "Which backup file and which parts."),
                new AiccPgFieldDef("result", "Result", "choice", true, 20, ["passed", "failed", "partial"], ""),
                new AiccPgFieldDef("versionHistoryRecovered", "Version history recovered", "choice", true, 20, YesNo, ""),
                new AiccPgFieldDef("assetsRecovered", "Assets recovered", "choice", true, 20, YesNo, ""),
                new AiccPgFieldDef("reviewsRecovered", "Reviews recovered", "choice", true, 20, YesNo, ""),
                new AiccPgFieldDef("auditLogRecovered", "Audit log recovered", "choice", true, 20, YesNo, ""),
                new AiccPgFieldDef("auditChainVerified", "Audit chain verified after restore", "choice", true, 20, YesNo, "Run 'Verify the chain' on the Audit tab of the restored copy."),
                new AiccPgFieldDef("performedBy", "Performed by", "text", true, 120, None, ""),
                new AiccPgFieldDef("evidenceNote", "Evidence", "longtext", true, 2000, None, "Where the evidence is (log, screenshot, ticket)."),
            ],
            ["recorded"], "recorded"),
    ];

    public static AiccPgRegisterDef? Find(string key)
        => All.FirstOrDefault(r => string.Equals(r.Key, key, StringComparison.OrdinalIgnoreCase));
}

public sealed class AiccPgRecordBody
{
    public Dictionary<string, string> Fields { get; set; } = new();
    public string? CreatedByName { get; set; }
    public string? UpdatedByName { get; set; }
}

public sealed record AiccPgRecordInput(Dictionary<string, string?>? Fields, string? Status);

public sealed record AiccPgRecordView(
    string Id, string Register, string Status, IReadOnlyDictionary<string, string> Fields, string? CreatedByName, string? UpdatedByName,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>Governance registers stored as <c>AiccDocument</c> rows. Everyone with Command Centre access can read them; only a Super Admin writes. Backup and restore records are
/// append-only evidence; the retention and processor registers can be edited and every edit is audited with the before and after values.</summary>
public interface IAiccPgGovernanceService
{
    IReadOnlyList<AiccPgRegisterDef> Schema();
    Task<IReadOnlyList<AiccPgRecordView>> ListAsync(string registerKey, int take, CancellationToken ct);
    Task<AiccPgRecordView> CreateAsync(string registerKey, AiccPgRecordInput input, AiccActor actor, CancellationToken ct);
    Task<AiccPgRecordView> UpdateAsync(string registerKey, string id, AiccPgRecordInput input, AiccActor actor, CancellationToken ct);
}

public sealed class AiccPgGovernanceService(LearnerDbContext db, IAiccTransaction tx, IAiccAuditService audit) : IAiccPgGovernanceService
{
    public IReadOnlyList<AiccPgRegisterDef> Schema() => AiccPgRegisters.All;

    public async Task<IReadOnlyList<AiccPgRecordView>> ListAsync(string registerKey, int take, CancellationToken ct)
    {
        var def = Require(registerKey);
        var kind = def.DocKind;
        var rows = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == kind)
            .OrderByDescending(d => d.CreatedAt).Take(Math.Clamp(take, 1, 500)).ToListAsync(ct);
        return rows.Select(d => ToView(def, d)).ToList();
    }

    public async Task<AiccPgRecordView> CreateAsync(string registerKey, AiccPgRecordInput input, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can add a governance record.");
        var def = Require(registerKey);
        var fields = Validate(def, input.Fields);
        var status = ResolveStatus(def, input.Status, def.DefaultStatus);

        return await tx.RunAsync(async () =>
        {
            var now = DateTimeOffset.UtcNow;
            var doc = new AiccDocument
            {
                Id = Guid.NewGuid().ToString("N"), Kind = def.DocKind, RefId = null, Status = status,
                BodyJson = JsonSupport.Serialize(new AiccPgRecordBody { Fields = fields, CreatedByName = actor.Name }),
                CreatedBy = actor.Id, CreatedAt = now, UpdatedAt = now,
            };
            db.AiccDocuments.Add(doc);
            await audit.AppendAsync(actor, "governance.record_created", def.DocKind, doc.Id, null, new { register = def.Key, status, fields }, null, ct);
            await db.SaveChangesAsync(ct);
            return ToView(def, doc);
        }, ct);
    }

    public async Task<AiccPgRecordView> UpdateAsync(string registerKey, string id, AiccPgRecordInput input, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can edit a governance record.");
        var def = Require(registerKey);
        if (!def.Editable)
            throw ApiException.Conflict("aicc_record_append_only", $"{def.Title} are evidence and are never edited. Add a new record that corrects the earlier one.");
        var fields = Validate(def, input.Fields);

        return await tx.RunAsync(async () =>
        {
            var now = DateTimeOffset.UtcNow;
            var kind = def.DocKind;
            var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == id && d.Kind == kind, ct)
                      ?? throw ApiException.NotFound("aicc_record_not_found", "That record does not exist.");
            var status = ResolveStatus(def, input.Status, doc.Status ?? def.DefaultStatus);
            var oldBody = JsonSupport.Deserialize(doc.BodyJson, new AiccPgRecordBody());
            var before = new { status = doc.Status, fields = oldBody.Fields };

            oldBody.Fields = fields;
            oldBody.UpdatedByName = actor.Name;
            doc.Status = status;
            doc.BodyJson = JsonSupport.Serialize(oldBody);
            doc.UpdatedAt = now;
            await audit.AppendAsync(actor, "governance.record_updated", def.DocKind, doc.Id, before, new { status, fields }, null, ct);
            await db.SaveChangesAsync(ct);
            return ToView(def, doc);
        }, ct);
    }

    // ── internals ───────────────────────────────────────────────────────────

    private static AiccPgRegisterDef Require(string key)
        => AiccPgRegisters.Find(key) ?? throw ApiException.NotFound("aicc_register_not_found", "That register does not exist (retention, processors, backups or restores).");

    private static string ResolveStatus(AiccPgRegisterDef def, string? requested, string fallback)
    {
        var status = string.IsNullOrWhiteSpace(requested) ? fallback : requested.Trim().ToLowerInvariant();
        if (!def.Statuses.Contains(status, StringComparer.Ordinal))
            throw ApiException.Validation("aicc_status_invalid", $"The status must be one of: {string.Join(", ", def.Statuses)}.");
        return status;
    }

    /// <summary>Checks every field of the register against its definition and returns the cleaned values (unknown fields are refused, dates are stored as UTC ISO text).</summary>
    private static Dictionary<string, string> Validate(AiccPgRegisterDef def, Dictionary<string, string?>? input)
    {
        var problems = new List<ApiFieldError>();
        var clean = new Dictionary<string, string>(StringComparer.Ordinal);
        var supplied = input ?? new Dictionary<string, string?>();

        foreach (var name in supplied.Keys)
        {
            if (!def.Fields.Any(f => f.Name == name))
                problems.Add(new ApiFieldError(name, "unknown", "This field is not part of the register."));
        }

        foreach (var field in def.Fields)
        {
            supplied.TryGetValue(field.Name, out var raw);
            var value = (raw ?? "").Trim();
            if (value.Length == 0)
            {
                if (field.Required) problems.Add(new ApiFieldError(field.Name, "required", $"{field.Label} is required."));
                continue;
            }

            if (value.Length > field.MaxLength)
            {
                problems.Add(new ApiFieldError(field.Name, "too_long", $"{field.Label} may be at most {field.MaxLength} characters."));
                continue;
            }

            if (field.Type == "choice" && !field.Choices.Contains(value, StringComparer.Ordinal))
            {
                problems.Add(new ApiFieldError(field.Name, "invalid", $"{field.Label} must be one of: {string.Join(", ", field.Choices)}."));
                continue;
            }

            if (field.Type == "datetime")
            {
                if (!DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
                {
                    problems.Add(new ApiFieldError(field.Name, "invalid", $"{field.Label} must be a date and time, for example 2026-11-13 02:17."));
                    continue;
                }

                value = parsed.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
            }

            clean[field.Name] = value;
        }

        if (problems.Count > 0) throw ApiException.Validation("aicc_record_invalid", "The record is not valid.", problems);
        return clean;
    }

    private static AiccPgRecordView ToView(AiccPgRegisterDef def, AiccDocument doc)
    {
        var body = JsonSupport.Deserialize(doc.BodyJson, new AiccPgRecordBody());
        return new AiccPgRecordView(doc.Id, def.Key, doc.Status ?? def.DefaultStatus, body.Fields, body.CreatedByName, body.UpdatedByName, doc.CreatedAt, doc.UpdatedAt);
    }
}

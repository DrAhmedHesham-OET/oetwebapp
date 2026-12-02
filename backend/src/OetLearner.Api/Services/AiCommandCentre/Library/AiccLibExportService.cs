using System.Text;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiCommandCentre.Speaking;

namespace OetLearner.Api.Services.AiCommandCentre.Library;

public sealed class AiccLibFidelityCheckRecord
{
    public string Format { get; set; } = "";
    public bool Match { get; set; }
    public string Detail { get; set; } = "";
}

/// <summary>The last export fidelity check of a version (one <c>export_fidelity</c> document per version, replaced on every check).</summary>
public sealed class AiccLibFidelityRecord
{
    public string VersionId { get; set; } = "";
    public string ContentHash { get; set; } = "";
    public string Fingerprint { get; set; } = "";
    public bool AllMatch { get; set; }
    public DateTimeOffset CheckedAt { get; set; }
    public string CheckedBy { get; set; } = "";
    public List<AiccLibFidelityCheckRecord> Checks { get; set; } = [];
}

/// <summary>The Command Centre export layer. The base contract has no actor (other modules call it as the system); the actor overloads record the
/// person in the audit entry.</summary>
public interface IAiccLibExporter : IAiccExportService
{
    Task<AiccExportResult> ExportAsync(string versionId, string format, AiccActor actor, CancellationToken ct);

    /// <param name="part">Speaking only: candidate, roleplayer or persona exports that one output as its own file; null or "all" = the combined file.</param>
    /// <param name="reviewCopy">Writing and Speaking only (owner brief 1 Dec 2026, section 05: "distinguish a draft watermark from an approved export"):
    /// also accept an unapproved version, marked DRAFT - NOT APPROVED in the content and the file name and audited as a review copy. An approved version
    /// always gives the clean file.</param>
    Task<AiccExportResult> ExportAsync(string versionId, string format, string? part, bool reviewCopy, AiccActor actor, CancellationToken ct);

    Task<AiccFidelityReport> VerifyFidelityAsync(string versionId, AiccActor actor, CancellationToken ct);

    /// <summary>The version with its asset, bundle and approvals, after the export rules are enforced: approved, staged or published only; content still
    /// matching its hash; every required human approval recorded.</summary>
    Task<AiccLibVersionContext> LoadApprovedContextAsync(string versionId, CancellationToken ct);

    /// <summary>The same context for ANY status, used only to print a watermarked REVIEW COPY of an unapproved draft for the owner's checking (owner brief
    /// 17 Nov 2026, tests 04 and 05). The content-hash check still applies; the approval rules are deliberately not enforced here, and the caller must mark the
    /// output as a draft on every page. A review copy is never an export of an approved version.</summary>
    Task<AiccLibVersionContext> LoadReviewContextAsync(string versionId, CancellationToken ct);

    Task<AiccLibFidelityRecord?> GetFidelityAsync(string versionId, CancellationToken ct);
}

/// <summary>Exports an approved version as PDF, editable document (.docx), metadata-rich JSON or Markdown, all rendered from one neutral print document,
/// and proves that what each file shows equals the approved text and provenance (F04, AT-W7, AT-X4). A mismatch is reported, never hidden.</summary>
public sealed class AiccLibExportService(
    LearnerDbContext db,
    IAiccTransaction tx,
    IAiccAuditService audit,
    IEnumerable<IAiccPrintMapper> mappers) : IAiccLibExporter
{
    public static readonly string[] Formats = ["pdf", "docx", "json", "markdown"];

    public static string NormalizeFormat(string? format)
    {
        var value = (format ?? "").Trim().ToLowerInvariant();
        if (value == "md") value = "markdown";
        if (!Formats.Contains(value, StringComparer.Ordinal))
            throw ApiException.Validation("aicc_export_format_invalid", "The format must be pdf, docx, json or markdown.");
        return value;
    }

    public static string ContentTypeOf(string format) => format switch
    {
        "pdf" => "application/pdf",
        "docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        "json" => "application/json",
        _ => "text/markdown; charset=utf-8",
    };

    public static string ExtensionOf(string format) => format switch
    {
        "pdf" => "pdf",
        "docx" => "docx",
        "json" => "json",
        _ => "md",
    };

    // ── IAiccExportService (no actor: the system) ───────────────────────────

    public Task<AiccExportResult> ExportAsync(string versionId, string format, CancellationToken ct)
        => ExportAsync(versionId, format, AiccActor.System("Export"), ct);

    public Task<AiccFidelityReport> VerifyFidelityAsync(string versionId, CancellationToken ct)
        => VerifyFidelityAsync(versionId, AiccActor.System("Export check"), ct);

    // ── Export ──────────────────────────────────────────────────────────────

    public Task<AiccExportResult> ExportAsync(string versionId, string format, AiccActor actor, CancellationToken ct)
        => ExportAsync(versionId, format, null, false, actor, ct);

    /// <summary>The line printed under the title of a draft export, and the file-name suffix (the same words as the review-copy PDFs).</summary>
    public const string DraftMark = "DRAFT - NOT APPROVED";
    private const string DraftNotice = DraftMark + ". Review copy of an unapproved version for checking only: not for teaching, candidates or publication.";

    public async Task<AiccExportResult> ExportAsync(string versionId, string format, string? part, bool reviewCopy, AiccActor actor, CancellationToken ct)
    {
        var chosen = NormalizeFormat(format);
        var chosenPart = string.IsNullOrWhiteSpace(part) || part.Trim().Equals("all", StringComparison.OrdinalIgnoreCase) ? null : part.Trim().ToLowerInvariant();
        if (chosenPart is not null && !AiccSpPrintMapper.Parts.Contains(chosenPart, StringComparer.Ordinal))
            throw ApiException.Validation("aicc_export_part_invalid", "The part must be all, candidate, roleplayer or persona.");
        // The JSON export carries the whole stored scenario (the internal persona and hidden facts included) and the approver names, so a card is never JSON.
        if (chosenPart is "candidate" or "roleplayer" && chosen == "json")
            throw ApiException.Validation("aicc_export_part_format",
                "A candidate or role-player card is exported as PDF, Word or Markdown. The JSON export carries the whole scenario, including the internal persona.");

        var ctx = reviewCopy ? await LoadReviewContextAsync(versionId, ct) : await LoadApprovedContextAsync(versionId, ct);
        var draft = !AiccLibStatuses.IsExportable(ctx.Version.Status);
        if (draft && ctx.Asset.Skill is not (AiccSkills.Writing or AiccSkills.Speaking))
            throw ApiException.Conflict("aicc_export_not_approved",
                $"Only a Writing or Speaking draft can be exported as a marked review copy; this {ctx.Asset.Skill} version is {ctx.Version.Status}.");
        // An approved, staged or published version loaded through the review path still needs its approvals: it is exported clean, so the normal rules apply.
        if (reviewCopy && !draft) ctx = await LoadApprovedContextAsync(versionId, ct);
        if (chosenPart is not null && (ctx.Asset.Skill != AiccSkills.Speaking || ctx.Asset.AssetType != AiccSp.AssetType))
            throw ApiException.Validation("aicc_export_part_invalid", "Only a Speaking scenario is exported in separate parts.");

        var print = chosenPart is null
            ? AiccLibPrintBuilder.Map(mappers, ctx.Asset, ctx.Version)
            : AiccSpPrintMapper.MapPart(ctx.Asset, ctx.Version, chosenPart);
        // A candidate card never prints the content hash, the approver names or the internal metadata (the exam-style PDF footer follows the same rule).
        var doc = AiccLibPrintBuilder.ForVersion(print, ctx, provenance: chosenPart != "candidate");
        if (draft)
        {
            // The mark is part of the content (every format and the canonical text carry it), right under the title.
            var blocks = doc.Blocks.ToList();
            blocks.Insert(1, new AiccLibBlock(AiccLibBlockKinds.Paragraph, DraftNotice));
            doc = doc with { Title = $"{DraftMark}: {doc.Title}", Blocks = blocks };
        }

        var canonical = AiccLibCanon.Text(doc.Blocks);
        var fingerprint = AiccLibCanon.Fingerprint(canonical);
        var bytes = RenderBytes(chosen, ctx, doc, fingerprint);
        var partName = chosenPart switch
        {
            "candidate" => "-candidate-card",
            "roleplayer" => "-role-player-card",
            "persona" => "-internal-persona-CONFIDENTIAL",
            _ => "",
        };
        var fileName = $"{AiccLibText.Slug(ctx.Asset.Title)}-v{ctx.Version.VersionNumber}{partName}{(draft ? "-DRAFT-NOT-APPROVED" : "")}.{ExtensionOf(chosen)}";

        await tx.RunAsync(async () =>
        {
            await audit.AppendAsync(actor, draft ? "export.review_copy" : "export.created", "asset_version", versionId, null,
                new { format = chosen, part = chosenPart ?? "all", draft, fileName, bytes = bytes.Length, fingerprint, contentHash = ctx.Version.ContentHash, status = ctx.Version.Status },
                null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);

        return new AiccExportResult(fileName, ContentTypeOf(chosen), bytes, chosen, fingerprint, canonical);
    }

    // ── Fidelity ────────────────────────────────────────────────────────────

    public async Task<AiccFidelityReport> VerifyFidelityAsync(string versionId, AiccActor actor, CancellationToken ct)
    {
        var ctx = await LoadApprovedContextAsync(versionId, ct);
        var print = AiccLibPrintBuilder.Map(mappers, ctx.Asset, ctx.Version);
        var doc = AiccLibPrintBuilder.ForVersion(print, ctx);
        var canonical = AiccLibCanon.Text(doc.Blocks);
        var fingerprint = AiccLibCanon.Fingerprint(canonical);

        var checks = new List<AiccFidelityCheck>();
        foreach (var format in Formats) checks.Add(await CheckFormatAsync(format, ctx, doc, canonical, fingerprint, ct));
        var allMatch = checks.All(c => c.Match);
        var report = new AiccFidelityReport(versionId, allMatch, checks);

        await tx.RunAsync(async () =>
        {
            var existing = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Kind == AiccLibDocumentKinds.ExportFidelity && d.RefId == versionId, ct);
            var record = new AiccLibFidelityRecord
            {
                VersionId = versionId,
                ContentHash = ctx.Version.ContentHash,
                Fingerprint = fingerprint,
                AllMatch = allMatch,
                CheckedAt = DateTimeOffset.UtcNow,
                CheckedBy = actor.Name,
                Checks = checks.Select(c => new AiccLibFidelityCheckRecord { Format = c.Format, Match = c.Match, Detail = c.Detail }).ToList(),
            };
            var status = allMatch ? "pass" : "fail";
            if (existing is null) AiccLibDocs.Add(db, AiccLibDocumentKinds.ExportFidelity, versionId, status, record, actor.Id);
            else AiccLibDocs.Update(existing, record, status);
            await audit.AppendAsync(actor, "export.fidelity_checked", "asset_version", versionId, null,
                new { allMatch, fingerprint, formats = checks.Select(c => new { c.Format, c.Match }).ToList() }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);

        return report;
    }

    public async Task<AiccLibFidelityRecord?> GetFidelityAsync(string versionId, CancellationToken ct)
    {
        var doc = await db.AiccDocuments.AsNoTracking()
            .FirstOrDefaultAsync(d => d.Kind == AiccLibDocumentKinds.ExportFidelity && d.RefId == versionId, ct);
        return doc is null ? null : AiccLibDocs.Read<AiccLibFidelityRecord>(doc);
    }

    private async Task<AiccFidelityCheck> CheckFormatAsync(
        string format, AiccLibVersionContext ctx, AiccLibRenderDoc doc, string canonical, string fingerprint, CancellationToken ct)
    {
        try
        {
            var bytes = RenderBytes(format, ctx, doc, fingerprint);
            switch (format)
            {
                case "pdf":
                    return AiccLibFidelity.Compare("pdf", canonical, await AiccLibPdfReader.TextAsync(bytes, ct));
                case "docx":
                    return AiccLibFidelity.Compare("docx", canonical, AiccLibDocxReader.Text(bytes));
                case "json":
                    return AiccLibJsonRenderer.Check(Encoding.UTF8.GetString(bytes), ctx, doc, fingerprint);
                default:
                    return AiccLibFidelity.Compare("markdown", canonical, AiccLibMarkdownRenderer.Text(Encoding.UTF8.GetString(bytes)));
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // A format that cannot be produced or read back is a failed check, shown as such.
            return new AiccFidelityCheck(format, false, $"The {format} export could not be produced or read back ({ex.GetType().Name}: {ex.Message}).");
        }
    }

    // ── Loading and rendering ───────────────────────────────────────────────

    public Task<AiccLibVersionContext> LoadApprovedContextAsync(string versionId, CancellationToken ct)
        => LoadContextAsync(versionId, enforceApproval: true, ct);

    public Task<AiccLibVersionContext> LoadReviewContextAsync(string versionId, CancellationToken ct)
        => LoadContextAsync(versionId, enforceApproval: false, ct);

    private async Task<AiccLibVersionContext> LoadContextAsync(string versionId, bool enforceApproval, CancellationToken ct)
    {
        var version = await db.AiccAssetVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == versionId, ct)
                      ?? throw ApiException.NotFound("aicc_version_not_found", "That version does not exist.");
        if (enforceApproval && !AiccLibStatuses.IsExportable(version.Status))
            throw ApiException.Conflict("aicc_export_not_approved",
                $"Only an approved, staged or published version can be exported; this one is {version.Status}. Draft and unreviewed content never leaves the Command Centre.");
        if (AiccHash.Sha256Hex(version.ContentJson) != version.ContentHash)
            throw ApiException.Conflict("aicc_content_tampered", "The version content no longer matches its recorded hash; it will not be exported.");

        var assetId = version.AssetId;
        var asset = await db.AiccAssets.AsNoTracking().FirstOrDefaultAsync(a => a.Id == assetId, ct)
                    ?? throw ApiException.NotFound("aicc_asset_not_found", "That asset does not exist.");
        var approvals = await db.AiccApprovals.AsNoTracking()
            .Where(p => p.AssetVersionId == versionId).OrderBy(p => p.Ordinal).ThenBy(p => p.CreatedAt).ToListAsync(ct);
        var required = asset.RequiresSecondApproval ? 2 : 1;
        var signers = approvals.Where(p => p.Decision != "rejected").Select(p => p.Approver).Distinct().Count();
        if (enforceApproval && signers < required)
            throw ApiException.Conflict("aicc_approvals_missing", $"This version has {signers} of the {required} required human approval(s), so it cannot be exported.");

        AiccLibBundleInfo? bundle = null;
        var bundleId = version.SourceBundleId;
        if (!string.IsNullOrEmpty(bundleId))
        {
            bundle = await db.AiccReleaseBundles.AsNoTracking().Where(b => b.Id == bundleId)
                .Select(b => new AiccLibBundleInfo(b.Id, b.AgentId, b.Number, b.Label, b.PromptVersion, b.RulebookVersion, b.ContentHash))
                .FirstOrDefaultAsync(ct);
        }

        return new AiccLibVersionContext(asset, version, bundle, approvals);
    }

    private static byte[] RenderBytes(string format, AiccLibVersionContext ctx, AiccLibRenderDoc doc, string fingerprint)
    {
        try
        {
            return format switch
            {
                "pdf" => AiccLibPdfRenderer.Render(doc),
                "docx" => AiccLibDocxRenderer.Render(doc),
                "json" => Encoding.UTF8.GetBytes(AiccLibJsonRenderer.Render(ctx, doc, fingerprint, DateTimeOffset.UtcNow)),
                _ => Encoding.UTF8.GetBytes(AiccLibMarkdownRenderer.Render(doc)),
            };
        }
        catch (ApiException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw ApiException.Conflict("aicc_export_render_failed", $"The {format} file could not be produced ({ex.GetType().Name}: {ex.Message}).");
        }
    }
}

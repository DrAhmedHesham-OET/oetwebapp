using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiCommandCentre.Speaking;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Library;

// Tutor Book builder (F23, AT-X11). Compiles selected approved assets into one consistent, print-ready book (PDF or editable document): a title
// page, contents, each asset's print document and, at the back, the verified answer keys and model answers the content carries (properties named
// answerKey or modelAnswer). It refuses to build, and lists why, when any included version is not approved, was changed after approval, lacks a
// required human approval, has an open critical or high finding, or has a blocked or degraded review. The build is recorded (document kind
// tutor_book_build) with the included version ids, content hashes and the book's fingerprint. The offline "Tutor Book_" folder is never read.

public sealed record AiccLibTutorBookItem(string VersionId, bool IncludeAnswerKey);

public sealed record AiccLibTutorBookRequest(string Title, string? Subtitle, IReadOnlyList<AiccLibTutorBookItem> Items, string Format);

public sealed record AiccLibTutorBookRefusal(string VersionId, string? AssetTitle, IReadOnlyList<string> Reasons);

public sealed record AiccLibTutorBookPreflight(bool Ok, int Items, IReadOnlyList<AiccLibTutorBookRefusal> Refused, IReadOnlyList<string> Warnings);

public sealed record AiccLibTutorBookResult(string FileName, string ContentType, byte[] Bytes, string Format, string Fingerprint, string BuildId, int Items);

public sealed class AiccLibTutorBookBuildItem
{
    public string VersionId { get; set; } = "";
    public string AssetId { get; set; } = "";
    public string Title { get; set; } = "";
    public int VersionNumber { get; set; }
    public string ContentHash { get; set; } = "";
    public bool IncludeAnswerKey { get; set; }
    public int AnswerKeySections { get; set; }
    public bool ApprovedByOverride { get; set; }
}

public sealed class AiccLibTutorBookBuildBody
{
    public string Title { get; set; } = "";
    public string? Subtitle { get; set; }
    public string Format { get; set; } = "pdf";
    public List<AiccLibTutorBookBuildItem> Items { get; set; } = [];
    public string BookFingerprint { get; set; } = "";
    public int Bytes { get; set; }
    public string BuiltBy { get; set; } = "";
    public DateTimeOffset BuiltAt { get; set; }
    public List<string> Warnings { get; set; } = [];
}

public sealed record AiccLibTutorBookBuildView(
    string Id, string Title, string? Subtitle, string Format, int Items, int AnswerKeySections, string BookFingerprint, string BuiltBy, DateTimeOffset BuiltAt,
    IReadOnlyList<string> Warnings);

public interface IAiccLibTutorBook
{
    Task<AiccLibTutorBookPreflight> PreflightAsync(IReadOnlyList<AiccLibTutorBookItem> items, CancellationToken ct);
    Task<AiccLibTutorBookResult> BuildAsync(AiccLibTutorBookRequest request, AiccActor actor, CancellationToken ct);
    Task<IReadOnlyList<AiccLibTutorBookBuildView>> ListBuildsAsync(int take, CancellationToken ct);
}

public sealed class AiccLibTutorBookService(
    LearnerDbContext db,
    IAiccTransaction tx,
    IAiccAuditService audit,
    IEnumerable<IAiccPrintMapper> mappers) : IAiccLibTutorBook
{
    private sealed record Prepared(AiccAsset Asset, AiccAssetVersion Version, AiccPrintDocument Print, bool IncludeAnswerKey, bool Overridden);

    private sealed record PreparedSet(List<Prepared> Ready, List<AiccLibTutorBookRefusal> Refused, List<string> Warnings);

    // ── Preflight ───────────────────────────────────────────────────────────

    public async Task<AiccLibTutorBookPreflight> PreflightAsync(IReadOnlyList<AiccLibTutorBookItem> items, CancellationToken ct)
    {
        var set = await PrepareAsync(items, ct);
        return new AiccLibTutorBookPreflight(set.Refused.Count == 0, set.Ready.Count + set.Refused.Count, set.Refused, set.Warnings);
    }

    private async Task<PreparedSet> PrepareAsync(IReadOnlyList<AiccLibTutorBookItem> items, CancellationToken ct)
    {
        var max = Tunables.AiccLibTutorBookMaxAssets.Value;
        var wanted = (items ?? [])
            .Where(i => !string.IsNullOrWhiteSpace(i.VersionId))
            .GroupBy(i => i.VersionId.Trim(), StringComparer.Ordinal)
            .Select(group => (VersionId: group.Key, IncludeKey: group.Any(i => i.IncludeAnswerKey)))
            .ToList();
        if (wanted.Count == 0) throw ApiException.Validation("aicc_versions_required", "Choose at least one approved asset version.");
        if (wanted.Count > max) throw ApiException.Validation("aicc_tutor_book_too_large", $"A Tutor Book holds at most {max} asset versions; you chose {wanted.Count}.");

        var ids = wanted.Select(w => w.VersionId).ToList();

        // Cap the total size before any content is loaded: only the lengths are read here.
        var sizes = await db.AiccAssetVersions.AsNoTracking().Where(v => ids.Contains(v.Id)).Select(v => v.ContentJson.Length).ToListAsync(ct);
        var totalChars = sizes.Sum(length => (long)length);
        var maxChars = Tunables.AiccLibTutorBookMaxContentChars.Value;
        if (totalChars > maxChars)
            throw ApiException.Validation("aicc_tutor_book_content_too_large",
                $"The chosen versions hold {totalChars.ToString("N0", CultureInfo.InvariantCulture)} characters of content; a Tutor Book holds at most {maxChars.ToString("N0", CultureInfo.InvariantCulture)}. Remove some items.");

        var versions = await db.AiccAssetVersions.AsNoTracking().Where(v => ids.Contains(v.Id)).ToListAsync(ct);
        var assetIds = versions.Select(v => v.AssetId).Distinct(StringComparer.Ordinal).ToList();
        var assets = await db.AiccAssets.AsNoTracking().Where(a => assetIds.Contains(a.Id)).ToListAsync(ct);
        var approvals = await db.AiccApprovals.AsNoTracking().Where(p => ids.Contains(p.AssetVersionId)).ToListAsync(ct);
        var openFindings = await db.AiccFindings.AsNoTracking()
            .Where(f => ids.Contains(f.AssetVersionId) && f.Status == AiccFindingStatuses.Open
                        && (f.Severity == AiccSeverities.Critical || f.Severity == AiccSeverities.High))
            .Select(f => new { f.AssetVersionId, f.Severity, f.Category }).ToListAsync(ct);
        var runs = await db.AiccReviewRuns.AsNoTracking().Where(r => ids.Contains(r.AssetVersionId) && r.Round > 0)
            .Select(r => new { r.AssetVersionId, r.StartedAt, r.Degraded, r.Result }).ToListAsync(ct);
        var allowOverridden = Tunables.AiccLibTutorBookAllowOverridden.Value;

        var ready = new List<Prepared>();
        var refused = new List<AiccLibTutorBookRefusal>();
        var warnings = new List<string>();
        foreach (var (versionId, includeKey) in wanted)
        {
            var version = versions.FirstOrDefault(v => v.Id == versionId);
            var asset = version is null ? null : assets.FirstOrDefault(a => a.Id == version.AssetId);
            if (version is null || asset is null)
            {
                refused.Add(new AiccLibTutorBookRefusal(versionId, null, ["The version does not exist."]));
                continue;
            }

            var reasons = new List<string>();
            if (asset.IsArchived) reasons.Add("The asset is archived.");
            if (!AiccLibStatuses.IsExportable(version.Status))
                reasons.Add($"The version is '{version.Status}'. Only an approved, staged or published version can go into a Tutor Book.");
            if (AiccHash.Sha256Hex(version.ContentJson) != version.ContentHash)
                reasons.Add("The content no longer matches its recorded hash.");

            var signed = approvals.Where(p => p.AssetVersionId == versionId && p.Decision != "rejected").ToList();
            var required = asset.RequiresSecondApproval ? 2 : 1;
            if (signed.Select(p => p.Approver).Distinct(StringComparer.Ordinal).Count() < required)
                reasons.Add($"It has fewer than the {required} required human approval(s).");

            var overridden = signed.Any(p => p.Decision == "override");
            if (overridden && !allowOverridden)
                reasons.Add("It was approved through a Super Admin override of a review problem, so its answer key is not verified.");

            var open = openFindings.Where(f => f.AssetVersionId == versionId).ToList();
            if (open.Count > 0) reasons.Add($"{open.Count} critical or high finding(s) are still open.");

            if (!overridden)
            {
                var latest = runs.Where(r => r.AssetVersionId == versionId).OrderByDescending(r => r.StartedAt).FirstOrDefault();
                if (latest is not null && latest.Degraded) reasons.Add("Its latest review was degraded.");
                else if (latest is not null && string.Equals(latest.Result, AiccAssetStatuses.Blocked, StringComparison.Ordinal)) reasons.Add("Its latest review was blocked.");
            }

            // Content that cannot be printed is refused now, with the mapper's own message, instead of failing the whole build later.
            AiccPrintDocument? print = null;
            if (reasons.Count == 0)
            {
                try
                {
                    // A Speaking scenario goes in as its two hand-out cards only: never the confidential persona or the clinical review notes (S-01).
                    print = asset.Skill == AiccSkills.Speaking && asset.AssetType == AiccSp.AssetType
                        ? AiccSpPrintMapper.MapCards(asset, version)
                        : AiccLibPrintBuilder.Map(mappers, asset, version);
                }
                catch (ApiException ex)
                {
                    reasons.Add($"It cannot be printed: {ex.Message}");
                }
            }

            if (reasons.Count > 0 || print is null)
            {
                refused.Add(new AiccLibTutorBookRefusal(versionId, asset.Title, reasons));
                continue;
            }

            if (includeKey
                && AiccLibPrintBuilder.AnswerBlocks(print, AiccLibBlockKinds.Heading2).Count == 0
                && AiccLibAnswers.Extract(version.ContentJson).Count == 0)
                warnings.Add($"'{asset.Title}' has no answer key or model answer, so none is printed for it.");
            ready.Add(new Prepared(asset, version, print, includeKey, overridden));
        }

        return new PreparedSet(ready, refused, warnings);
    }

    // ── Build ───────────────────────────────────────────────────────────────

    public async Task<AiccLibTutorBookResult> BuildAsync(AiccLibTutorBookRequest request, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Building a Tutor Book needs the Content Editor role.");
        var title = AiccLibText.Collapse(request.Title);
        var subtitle = AiccLibText.Blank(request.Subtitle);
        var format = (request.Format ?? "").Trim().ToLowerInvariant();
        var problems = new List<ApiFieldError>();
        if (title.Length < 1 || title.Length > 200) problems.Add(new ApiFieldError("title", "invalid", "A title of 1 to 200 characters is required."));
        if ((subtitle?.Length ?? 0) > 300) problems.Add(new ApiFieldError("subtitle", "too_long", "At most 300 characters."));
        if (format is not ("pdf" or "docx")) problems.Add(new ApiFieldError("format", "invalid", "The format must be pdf or docx."));
        if (problems.Count > 0) throw ApiException.Validation("aicc_tutor_book_invalid", "The Tutor Book request is not valid.", problems);

        var set = await PrepareAsync(request.Items, ct);
        if (set.Refused.Count > 0)
        {
            var listed = string.Join(" | ", set.Refused.Take(6).Select(r => $"{r.AssetTitle ?? r.VersionId}: {string.Join(" ", r.Reasons)}"));
            var more = set.Refused.Count > 6 ? $" (and {set.Refused.Count - 6} more)" : "";
            throw ApiException.Conflict("aicc_tutor_book_refused",
                $"{set.Refused.Count} item(s) cannot go into a Tutor Book: {listed}{more}. Remove them or finish their review and approval.",
                set.Refused.Select(r => new ApiFieldError(r.VersionId, "refused", string.Join(" ", r.Reasons))));
        }

        var buildItems = new List<AiccLibTutorBookBuildItem>();
        var blocks = ComposeBlocks(title, subtitle, set.Ready, buildItems);
        var doc = new AiccLibRenderDoc(title, "Tutor Book", $"{set.Ready.Count} approved asset versions", blocks);
        var canonical = AiccLibCanon.Text(doc.Blocks);
        var fingerprint = AiccLibCanon.Fingerprint(canonical);
        var bytes = RenderBytes(format, doc);

        var buildId = Guid.NewGuid().ToString("N");
        var body = new AiccLibTutorBookBuildBody
        {
            Title = title, Subtitle = subtitle, Format = format, Items = buildItems, BookFingerprint = fingerprint, Bytes = bytes.Length,
            BuiltBy = actor.Name, BuiltAt = DateTimeOffset.UtcNow, Warnings = set.Warnings,
        };

        await tx.RunAsync(async () =>
        {
            var record = AiccLibDocs.Add(db, AiccLibDocumentKinds.TutorBookBuild, buildId, "built", body, actor.Id);
            await audit.AppendAsync(actor, "tutorbook.built", "tutor_book", buildId, null,
                new { recordId = record.Id, title, format, items = buildItems.Count, fingerprint, versions = buildItems.Select(i => new { i.VersionId, i.ContentHash }).ToList() }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);

        var fileName = $"{AiccLibText.Slug(title)}-tutor-book.{format}";
        var contentType = AiccLibExportService.ContentTypeOf(format);
        return new AiccLibTutorBookResult(fileName, contentType, bytes, format, fingerprint, buildId, buildItems.Count);
    }

    public async Task<IReadOnlyList<AiccLibTutorBookBuildView>> ListBuildsAsync(int take, CancellationToken ct)
    {
        var docs = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccLibDocumentKinds.TutorBookBuild)
            .OrderByDescending(d => d.CreatedAt).Take(Math.Clamp(take, 1, 100)).ToListAsync(ct);
        return docs.Select(d =>
        {
            var body = AiccLibDocs.Read<AiccLibTutorBookBuildBody>(d);
            return new AiccLibTutorBookBuildView(d.RefId ?? d.Id, body.Title, body.Subtitle, body.Format, body.Items.Count,
                body.Items.Sum(i => i.AnswerKeySections), body.BookFingerprint, body.BuiltBy, body.BuiltAt, body.Warnings);
        }).ToList();
    }

    // ── Composition ─────────────────────────────────────────────────────────

    private List<AiccLibBlock> ComposeBlocks(string title, string? subtitle, IReadOnlyList<Prepared> ready, List<AiccLibTutorBookBuildItem> buildItems)
    {
        var blocks = new List<AiccLibBlock> { new(AiccLibBlockKinds.Title, title) };
        if (subtitle is not null) blocks.Add(new AiccLibBlock(AiccLibBlockKinds.Subtitle, subtitle));
        blocks.Add(new AiccLibBlock(AiccLibBlockKinds.Paragraph,
            $"Compiled from {ready.Count.ToString(CultureInfo.InvariantCulture)} human-approved asset version(s). Each item is an exact approved version; the build record at the end names every one."));
        blocks.Add(new AiccLibBlock(AiccLibBlockKinds.PageBreak, ""));

        // The answer parts come from the skill's own print mapper when it prints a "Model answer" or "Answer key" section; otherwise from the
        // answerKey / modelAnswer properties of the content. Either way they are printed once, at the back, and never in the body.
        var printed = new List<(Prepared Item, AiccPrintDocument Print, string Heading, IReadOnlyList<AiccLibBlock> MapperKey, IReadOnlyList<AiccLibAnswerSection> Keys)>();
        foreach (var item in ready)
        {
            var print = item.Print;
            var heading = string.IsNullOrWhiteSpace(print.Title) ? item.Asset.Title : print.Title.Trim();
            IReadOnlyList<AiccLibBlock> mapperKey = Array.Empty<AiccLibBlock>();
            IReadOnlyList<AiccLibAnswerSection> keys = Array.Empty<AiccLibAnswerSection>();
            if (item.IncludeAnswerKey)
            {
                var fromMapper = AiccLibPrintBuilder.AnswerBlocks(print, AiccLibBlockKinds.Heading2);
                if (fromMapper.Count > 0) mapperKey = fromMapper;
                else keys = AiccLibAnswers.Extract(item.Version.ContentJson);
            }

            printed.Add((item, print, heading, mapperKey, keys));
            buildItems.Add(new AiccLibTutorBookBuildItem
            {
                VersionId = item.Version.Id, AssetId = item.Asset.Id, Title = heading, VersionNumber = item.Version.VersionNumber, ContentHash = item.Version.ContentHash,
                IncludeAnswerKey = item.IncludeAnswerKey, AnswerKeySections = mapperKey.Count > 0 ? 1 : keys.Count, ApprovedByOverride = item.Overridden,
            });
        }

        blocks.Add(new AiccLibBlock(AiccLibBlockKinds.Heading1, "Contents"));
        for (var index = 0; index < printed.Count; index++)
        {
            var entry = printed[index];
            blocks.Add(new AiccLibBlock(AiccLibBlockKinds.Bullet,
                $"{(index + 1).ToString(CultureInfo.InvariantCulture)}. {entry.Heading} ({entry.Item.Asset.Skill} / {entry.Item.Asset.AssetType}, version {entry.Item.Version.VersionNumber.ToString(CultureInfo.InvariantCulture)})"));
        }

        var anyKeys = printed.Any(p => p.MapperKey.Count > 0 || p.Keys.Count > 0);

        // "Verified" is only claimed when it is true of every key printed: a version approved through a Super Admin override (allowed only when
        // aicc.library.tutor_book_allow_overridden is on) can carry an open finding or a blocked review, so its key is named as not verified.
        var anyUnverifiedKeys = printed.Any(p => p.Item.Overridden && (p.MapperKey.Count > 0 || p.Keys.Count > 0));
        var keysHeading = anyUnverifiedKeys ? "Answer keys" : "Answer keys (verified)";
        if (anyKeys) blocks.Add(new AiccLibBlock(AiccLibBlockKinds.Bullet, keysHeading));
        blocks.Add(new AiccLibBlock(AiccLibBlockKinds.Bullet, "Build record"));
        blocks.Add(new AiccLibBlock(AiccLibBlockKinds.PageBreak, ""));

        for (var index = 0; index < printed.Count; index++)
        {
            var entry = printed[index];
            blocks.Add(new AiccLibBlock(AiccLibBlockKinds.Heading1, $"{(index + 1).ToString(CultureInfo.InvariantCulture)}. {entry.Heading}"));
            if (!string.IsNullOrWhiteSpace(entry.Print.Subtitle)) blocks.Add(new AiccLibBlock(AiccLibBlockKinds.Paragraph, entry.Print.Subtitle.Trim()));
            blocks.AddRange(AiccLibPrintBuilder.BodyBlocks(entry.Print, excludeAnswerBlocks: true, AiccLibBlockKinds.Heading2));
            blocks.Add(new AiccLibBlock(AiccLibBlockKinds.PageBreak, ""));
        }

        if (anyKeys)
        {
            blocks.Add(new AiccLibBlock(AiccLibBlockKinds.Heading1, keysHeading));
            blocks.Add(new AiccLibBlock(AiccLibBlockKinds.Paragraph, anyUnverifiedKeys
                ? "A key marked NOT VERIFIED comes from a version approved through a Super Admin override of a review problem. Every other key comes from "
                  + "an approved version with no open critical or high finding and no blocked or degraded review."
                : "Each key below comes from an approved version with no open critical or high finding and no blocked or degraded review."));
            for (var index = 0; index < printed.Count; index++)
            {
                var entry = printed[index];
                if (entry.MapperKey.Count == 0 && entry.Keys.Count == 0) continue;
                var keyTitle = $"{(index + 1).ToString(CultureInfo.InvariantCulture)}. {entry.Heading}";
                if (entry.Item.Overridden) keyTitle += " - NOT VERIFIED (approved through a Super Admin override)";
                blocks.Add(new AiccLibBlock(AiccLibBlockKinds.Heading2, keyTitle));
                blocks.AddRange(entry.MapperKey);
                foreach (var section in entry.Keys)
                {
                    if (entry.Keys.Count > 1) blocks.Add(new AiccLibBlock(AiccLibBlockKinds.Paragraph, $"Answer key at {section.Path}"));
                    foreach (var line in section.Lines)
                    {
                        if (!string.IsNullOrWhiteSpace(line)) blocks.Add(new AiccLibBlock(AiccLibBlockKinds.Bullet, line.Trim()));
                    }
                }
            }

            blocks.Add(new AiccLibBlock(AiccLibBlockKinds.PageBreak, ""));
        }

        blocks.Add(new AiccLibBlock(AiccLibBlockKinds.Heading1, "Build record"));
        for (var index = 0; index < printed.Count; index++)
        {
            var entry = printed[index];
            blocks.Add(new AiccLibBlock(AiccLibBlockKinds.Heading2, $"{(index + 1).ToString(CultureInfo.InvariantCulture)}. {entry.Heading}"));
            AddKv(blocks, "Asset ID", entry.Item.Asset.Id);
            AddKv(blocks, "Version ID", entry.Item.Version.Id);
            AddKv(blocks, "Version number", entry.Item.Version.VersionNumber.ToString(CultureInfo.InvariantCulture));
            AddKv(blocks, "Content hash (SHA-256)", entry.Item.Version.ContentHash);
            if (entry.Item.Overridden) AddKv(blocks, "Approval", "Approved through a Super Admin override");
        }

        return blocks;
    }

    private static void AddKv(List<AiccLibBlock> blocks, string label, string value)
        => blocks.Add(new AiccLibBlock(AiccLibBlockKinds.KeyValue, $"{label}: {value}", label.Length + 2));

    private static byte[] RenderBytes(string format, AiccLibRenderDoc doc)
    {
        try
        {
            return format == "pdf" ? AiccLibPdfRenderer.Render(doc) : AiccLibDocxRenderer.Render(doc);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw ApiException.Conflict("aicc_export_render_failed", $"The Tutor Book {format} could not be produced ({ex.GetType().Name}: {ex.Message}).");
        }
    }
}

using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Listening;

// ═════════════════════════════════════════════════════════════════════════════
// Listening script text repair (owner spec LIS-01 / LIS-02, 21 Oct 2026).
//
// A paper's script is read from the text cached for its own Audio Script PDF. That
// cache is written once and never revisited, so a paper uploaded while the PDF engine
// was still weak kept squashed words ("Occupational English Test" fused into one
// token), long unbroken lines, or a scan's footer instead of its pages. This service
// finds every Listening Audio Script whose cached text is not usable and re-reads that
// one PDF page by page: the embedded text layer first, OCR (the canonical Mistral OCR
// tier) for scanned pages. The new text replaces the old only when it is better, so a
// good extraction is never discarded.
//
// Nothing here writes script text of its own: it only re-reads the paper's own PDF.
// Every attempt is an audit event, and an asset is retried at most three times
// automatically, so a PDF the OCR tier cannot read never re-bills it forever.
// ═════════════════════════════════════════════════════════════════════════════

public sealed record ListeningScriptRepairItem(
    string PaperId,
    string Title,
    string AssetId,
    string Outcome,
    string StateBefore,
    int CharactersBefore,
    string? StateAfter,
    int? CharactersAfter,
    string? Provider,
    string? OcrStatus,
    string ParseStatus,
    int EngineRevision);

public sealed record ListeningScriptRepairReport(
    int PapersChecked,
    int AlreadyUsable,
    int Attempted,
    int Replaced,
    int Skipped,
    IReadOnlyList<ListeningScriptRepairItem> Items);

public interface IListeningScriptRepairService
{
    /// <param name="force">Ignore the attempt limit and the wait between attempts (an admin asked for it).</param>
    /// <param name="limit">Stop after this many PDFs have been re-read (an admin click must finish inside a request).</param>
    Task<ListeningScriptRepairReport> RepairAsync(bool force, int? limit, CancellationToken ct);
}

public sealed class ListeningScriptRepairService(
    LearnerDbContext db,
    IFileStorage storage,
    IPdfTextExtractor extractor,
    IContentTextExtractionService extraction,
    ILogger<ListeningScriptRepairService> logger) : IListeningScriptRepairService
{
    internal const string AttemptAction = "listening.script.repair_attempt";
    internal static int MaxAutomaticAttempts => Tunables.ListeningRepairMaxAttempts.Value;

    /// <summary>
    /// Behaviour of the PDF reader this service drives. The attempt limit counts attempts made with the current
    /// revision only: when the reader improves, a PDF it could not read before is given its attempts again.
    /// 1 = text layer, OCR for pages with no text; 2 = a page whose text is only a scanning-app watermark is read too.
    /// </summary>
    internal const int EngineRevision = 2;

    private const string ActorId = "system:listening-script-repair";
    private static TimeSpan MinimumGap => TimeSpan.FromHours(Tunables.ListeningRepairMinGapHours.Value);

    /// <summary>Some collections ship a stand-in page ("Sorry, this part is missing") where a script should be.</summary>
    private static readonly Regex MissingSourcePlaceholder = new(
        @"this\s+part\s+is\s+missing",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    /// <summary>True when the text is the PDF's own notice that the script was never supplied; there is nothing to read.</summary>
    internal static bool ReportsMissingSource(string? text)
        => !string.IsNullOrWhiteSpace(text)
            && text.Length < ListeningScriptTextQuality.MinimumCharacters
            && MissingSourcePlaceholder.IsMatch(text);

    public async Task<ListeningScriptRepairReport> RepairAsync(bool force, int? limit, CancellationToken ct)
    {
        var assets = await db.ContentPaperAssets.AsNoTracking()
            .Include(a => a.MediaAsset)
            .Where(a => a.Role == PaperAssetRole.AudioScript
                && a.IsPrimary
                && a.Paper != null
                && a.Paper.SubtestCode == "listening"
                && a.Paper.Status != ContentStatus.Archived)
            .ToListAsync(ct);

        var paperIds = assets.Select(a => a.PaperId).Distinct().ToList();
        var papers = await db.ContentPapers.AsNoTracking()
            .Where(p => paperIds.Contains(p.Id))
            .Select(p => new { p.Id, p.Title, p.ExtractedTextJson })
            .ToDictionaryAsync(p => p.Id, StringComparer.Ordinal, ct);

        // Read only when something needs repair, and through the indexed actor column: a cycle in which every script
        // is already usable costs the two small queries above and nothing more.
        Dictionary<string, (int Count, DateTimeOffset Last)>? priorAttempts = null;
        async Task<Dictionary<string, (int Count, DateTimeOffset Last)>> LoadPriorAttemptsAsync()
            => (await db.AuditEvents.AsNoTracking()
                    .Where(e => e.ActorId == ActorId && e.Action == AttemptAction)
                    .Select(e => new { e.ResourceId, e.OccurredAt, e.Details })
                    .ToListAsync(ct))
                .Where(e => e.ResourceId != null && ReadRevision(e.Details) >= EngineRevision)
                .GroupBy(e => e.ResourceId!)
                .ToDictionary(
                    group => group.Key,
                    group => (Count: group.Count(), Last: group.Max(e => e.OccurredAt)),
                    StringComparer.Ordinal);

        var items = new List<ListeningScriptRepairItem>();
        var usable = 0;
        var attempted = 0;
        var replaced = 0;
        var skipped = 0;

        foreach (var asset in assets.OrderBy(a => a.PaperId, StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            if (!papers.TryGetValue(asset.PaperId, out var paper)) continue;
            if (limit is int max && max > 0 && attempted >= max) break;

            var before = ReadAssetText(paper.ExtractedTextJson, asset.Id) ?? string.Empty;
            var stateBefore = ListeningScriptTextQuality.Assess(before);
            if (stateBefore == ListeningScriptTextState.Ok && !force)
            {
                usable++;
                continue;
            }

            if (!force && ReportsMissingSource(before))
            {
                // The PDF itself says the script was never supplied: reading it again cannot help, and a new PDF
                // is a new asset that is read in its own right.
                skipped++;
                items.Add(Item(paper.Id, paper.Title, asset.Id, "skipped_source_reports_missing", stateBefore, before.Length));
                continue;
            }

            var media = asset.MediaAsset;
            if (media is null
                || !string.Equals(media.Format, "pdf", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(media.StoragePath))
            {
                skipped++;
                items.Add(Item(paper.Id, paper.Title, asset.Id, "skipped_not_a_pdf", stateBefore, before.Length));
                continue;
            }

            if (!force)
            {
                priorAttempts ??= await LoadPriorAttemptsAsync();
                if (priorAttempts.TryGetValue(asset.Id, out var prior)
                    && (prior.Count >= MaxAutomaticAttempts || DateTimeOffset.UtcNow - prior.Last < MinimumGap))
                {
                    skipped++;
                    items.Add(Item(paper.Id, paper.Title, asset.Id, "skipped_attempt_limit", stateBefore, before.Length));
                    continue;
                }
            }

            attempted++;
            var item = await TryRepairAsync(paper.Id, paper.Title, asset.Id, media.StoragePath, before, stateBefore, ct);
            if (item.Outcome == "replaced") replaced++;
            items.Add(item);
        }

        return new ListeningScriptRepairReport(assets.Count, usable, attempted, replaced, skipped, items);
    }

    private async Task<ListeningScriptRepairItem> TryRepairAsync(
        string paperId,
        string title,
        string assetId,
        string storagePath,
        string before,
        ListeningScriptTextState stateBefore,
        CancellationToken ct)
    {
        string? after = null;
        string? provider = null;
        string? ocrStatus = null;
        string outcome;
        try
        {
            await using var stream = await storage.OpenReadAsync(storagePath, ct);
            if (extractor is IPdfPageExtractor pageExtractor)
            {
                // A non-null user id makes the OCR call a distinct operation: the same scanned bytes may already have
                // been recorded by an earlier attempt, and an identical operation would be refused as a duplicate.
                // The bypass is the point of a repair attempt: the earlier read may be the garbled one, so it is never
                // answered from the OCR cache; a non-empty new reading replaces the stored one.
                var result = await pageExtractor.ExtractPagesDetailedAsync(
                    stream, null, ActorId, ct, allowResultCache: true, bypassResultCache: true);
                after = string.Join(
                    "\n\n",
                    result.Pages.Select(page => page.Text).Where(text => !string.IsNullOrWhiteSpace(text)));
                provider = result.OcrProvider ?? "embedded";
                ocrStatus = result.OcrStatus;
            }
            else
            {
                after = await extractor.ExtractAsync(stream, ct);
                provider = "text";
                ocrStatus = "not_applicable";
            }

            var stateAfter = ListeningScriptTextQuality.Assess(after);
            var better = ListeningScriptTextQuality.Rank(stateAfter) > ListeningScriptTextQuality.Rank(stateBefore)
                || (ListeningScriptTextQuality.Rank(stateAfter) == ListeningScriptTextQuality.Rank(stateBefore)
                    && after.Length > before.Length * 1.1);

            if (ReportsMissingSource(after))
            {
                // Keep what the PDF says, so the next cycle knows there is nothing to read and does not re-bill OCR.
                await extraction.ReplaceAssetTextAsync(paperId, assetId, after, ct);
                outcome = "source_reports_missing";
            }
            else if (better)
            {
                await extraction.ReplaceAssetTextAsync(paperId, assetId, after, ct);
                outcome = "replaced";
            }
            else
            {
                outcome = "no_improvement";
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Listening script repair failed for asset {AssetId} of paper {PaperId}.", assetId, paperId);
            outcome = $"failed_{ex.GetType().Name}";
            // A paper the failed write left tracked would make the audit save below throw the same error and end the
            // whole run; detach it so the attempt is still recorded and the next paper is still read.
            db.ChangeTracker.Clear();
        }

        var item = new ListeningScriptRepairItem(
            paperId,
            title,
            assetId,
            outcome,
            stateBefore.ToString(),
            before.Length,
            after is null ? null : ListeningScriptTextQuality.Assess(after).ToString(),
            after?.Length,
            provider,
            ocrStatus,
            ListeningScriptParser.Parse(outcome is "replaced" or "source_reports_missing" ? after : before).Status,
            EngineRevision);

        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = DateTimeOffset.UtcNow,
            ActorId = ActorId,
            ActorName = "ListeningScriptRepairService",
            Action = AttemptAction,
            ResourceType = "ContentPaperAsset",
            ResourceId = assetId,
            Details = JsonSerializer.Serialize(item),
        });
        await db.SaveChangesAsync(ct);
        return item;
    }

    private static ListeningScriptRepairItem Item(
        string paperId,
        string title,
        string assetId,
        string outcome,
        ListeningScriptTextState stateBefore,
        int charactersBefore)
        => new(paperId, title, assetId, outcome, stateBefore.ToString(), charactersBefore, null, null, null, null,
            ListeningScriptStatus.NoText, EngineRevision);

    /// <summary>The reader revision recorded in an attempt's audit details; 0 for an attempt made before it was recorded.</summary>
    private static int ReadRevision(string? details)
    {
        if (string.IsNullOrWhiteSpace(details)) return 0;
        try
        {
            using var document = JsonDocument.Parse(details);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("EngineRevision", out var value)
                && value.ValueKind == JsonValueKind.Number
                && value.TryGetInt32(out var revision)
                    ? revision
                    : 0;
        }
        catch (JsonException)
        {
            return 0;
        }
    }

    /// <summary>The cached text of one asset: <c>ExtractedTextJson[assetId]</c> when it is a string.</summary>
    internal static string? ReadAssetText(string? extractedTextJson, string assetId)
    {
        if (string.IsNullOrWhiteSpace(extractedTextJson)) return null;
        try
        {
            using var document = JsonDocument.Parse(extractedTextJson);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty(assetId, out var value)
                && value.ValueKind == JsonValueKind.String
                    ? value.GetString()
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// Periodically runs <see cref="IListeningScriptRepairService"/>. Registered through
/// <see cref="Ai.AiCostBearingHostedServiceRegistration"/> because the OCR tier is paid: in production only the
/// ai-worker runs it. A paper whose script is already usable costs one small query per cycle.
/// </summary>
public sealed class ListeningScriptRepairWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<ListeningScriptRepairWorker> logger) : BackgroundService
{
    private static TimeSpan Interval => TimeSpan.FromMinutes(Tunables.ListeningRepairCycleMinutes.Value);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(Random.Shared.Next(120, 240)), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Listening script repair tick failed."); }

            try { await Task.Delay(Interval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IListeningScriptRepairService>();
        var report = await service.RepairAsync(force: false, limit: null, ct);
        if (report.Attempted > 0)
        {
            logger.LogInformation(
                "{Event} papers={Papers} usable={Usable} attempted={Attempted} replaced={Replaced} skipped={Skipped}",
                "listening.script.repair_tick",
                report.PapersChecked,
                report.AlreadyUsable,
                report.Attempted,
                report.Replaced,
                report.Skipped);
        }
    }
}

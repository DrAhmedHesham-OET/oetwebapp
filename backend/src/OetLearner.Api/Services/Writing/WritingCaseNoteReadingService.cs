using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Writing;

/// <summary>What happened when one case-note PDF was read.</summary>
public sealed record WritingCaseNoteReadResult(string Status, int PageCount, int PagesRead, string? Error);

public interface IWritingCaseNoteReadingService
{
    /// <summary>Reads the next batch of task PDFs that have no stored reading. Returns how many were processed.</summary>
    Task<int> ReadPendingAsync(CancellationToken ct);

    /// <summary>Reads one PDF. <paramref name="again"/> asks the provider afresh instead of using a stored reading.
    /// Null when the media asset does not exist.</summary>
    Task<WritingCaseNoteReadResult?> ReadAsync(string mediaAssetId, bool again, string? adminId, CancellationToken ct);
}

/// <summary>
/// Owner decision (5 Nov 2026), the scanned half of the P0 answer guard: the guard cannot classify a page that has no text, so a
/// scan could carry a sample answer unseen. Mistral OCR (the project's OCR provider) reads each case-note PDF that has image-only
/// pages ONCE, on the admin side, and the text is stored by file hash for <see cref="WritingCaseNotePdfService"/> to use. Paid
/// per page, accepted by the owner as an exception to the Writing $0 rule for this purpose only. Never reached from a candidate
/// request: candidates only read the stored row. Runs in the ai-worker (<see cref="WritingCaseNoteReadingWorker"/>) and on an
/// admin click. One <c>AiUsageRecord</c> per provider call through <see cref="IOcrService"/>; a reading of identical bytes is
/// reused from the OCR cache for free.
/// </summary>
public sealed class WritingCaseNoteReadingService(
    LearnerDbContext db,
    IFileStorage storage,
    PdfPigPdfTextExtractor pdfPig,
    IOcrService ocr,
    IAiProviderRegistry providers,
    TimeProvider clock,
    ILogger<WritingCaseNoteReadingService> logger) : IWritingCaseNoteReadingService
{
    public async Task<int> ReadPendingAsync(CancellationToken ct)
    {
        if (!Tunables.WritingCaseNoteOcrEnabled.Value) return 0;
        if (!await OcrConfiguredAsync(ct)) return 0;

        var maxAttempts = Tunables.WritingCaseNoteOcrMaxAttempts.Value;
        var finished = db.WritingCaseNoteReadings.AsNoTracking()
            .Where(r => r.Status != WritingCaseNoteReadingStatus.Failed || r.Attempts >= maxAttempts)
            .Select(r => r.MediaAssetId);
        var next = await db.WritingScenarios.AsNoTracking()
            .Where(s => s.Status != "archived" && s.StimulusPdfMediaAssetId != null && s.StimulusPdfMediaAssetId != "")
            .Select(s => s.StimulusPdfMediaAssetId!)
            .Distinct()
            .Where(id => !finished.Contains(id))
            .OrderBy(id => id)
            .Take(Tunables.WritingCaseNoteOcrBatchSize.Value)
            .ToListAsync(ct);

        foreach (var id in next)
        {
            ct.ThrowIfCancellationRequested();
            await ReadAsync(id, again: false, adminId: null, ct);
        }

        return next.Count;
    }

    public async Task<WritingCaseNoteReadResult?> ReadAsync(string mediaAssetId, bool again, string? adminId, CancellationToken ct)
    {
        var asset = await db.MediaAssets.AsNoTracking().FirstOrDefaultAsync(a => a.Id == mediaAssetId, ct);
        if (asset is null) return null;

        byte[] bytes;
        try
        {
            await using var stream = await storage.OpenReadAsync(asset.StoragePath, ct);
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, ct);
            bytes = buffer.ToArray();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return await SaveAsync(mediaAssetId, string.Empty, 0, WritingCaseNoteReadingStatus.Failed, null, null, "file_not_readable", ct);
        }

        var sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        IReadOnlyList<string> embedded;
        await using (var stream = new MemoryStream(bytes, writable: false))
        {
            embedded = await pdfPig.ExtractPagesAsync(stream, ct);
        }

        var pageCount = embedded.Count > 0 ? embedded.Count : WritingCaseNotePdfService.CountPages(bytes);
        if (pageCount == 0)
        {
            return await SaveAsync(mediaAssetId, sha, 0, WritingCaseNoteReadingStatus.Failed, null, null, "not_a_readable_pdf", ct);
        }

        var unread = Enumerable.Range(0, pageCount)
            .Where(i => WritingCaseNotePdfService.NeedsReading(i < embedded.Count ? embedded[i] : null))
            .ToList();
        if (unread.Count == 0)
        {
            return await SaveAsync(mediaAssetId, sha, pageCount, WritingCaseNoteReadingStatus.NotNeeded, null, null, null, ct);
        }

        if (!await OcrConfiguredAsync(ct))
        {
            return new WritingCaseNoteReadResult("not_configured", pageCount, 0, "The OCR provider has no key.");
        }

        OcrPagesResult read;
        try
        {
            read = await ocr.OcrToPagesAsync(
                bytes, "application/pdf", AiFeatureCodes.OcrContentPdfFallback, adminId,
                uniqueOperation: true, ct, allowResultCache: true, bypassResultCache: again);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("no extractable text", StringComparison.OrdinalIgnoreCase))
        {
            // The provider answered and found nothing: blank pages, which is a finished reading.
            read = new OcrPagesResult(string.Empty, Enumerable.Repeat(string.Empty, pageCount).ToList(), pageCount, string.Empty);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "{Event} asset={Asset}", "writing.case_note_ocr.failed", mediaAssetId);
            return await SaveAsync(mediaAssetId, sha, pageCount, WritingCaseNoteReadingStatus.Failed, null, null, ex.Message, ct);
        }

        if (read.Pages.Count != pageCount)
        {
            return await SaveAsync(
                mediaAssetId, sha, pageCount, WritingCaseNoteReadingStatus.Failed, null, read.Model,
                $"page_count_mismatch ocr={read.Pages.Count} pdf={pageCount}", ct);
        }

        var pages = new string[pageCount];
        foreach (var i in unread) pages[i] = WritingCaseNoteAnswerGuard.PlainTextFromOcr(read.Pages[i]);
        for (var i = 0; i < pageCount; i++) pages[i] ??= string.Empty;

        return await SaveAsync(
            mediaAssetId, sha, pageCount, WritingCaseNoteReadingStatus.Read, JsonSerializer.Serialize(pages), read.Model, null, ct);
    }

    private async Task<bool> OcrConfiguredAsync(CancellationToken ct)
        => !string.IsNullOrWhiteSpace(await providers.GetPlatformKeyAsync(MistralOcrClient.ProviderCode, ct));

    private async Task<WritingCaseNoteReadResult> SaveAsync(
        string mediaAssetId, string sha, int pageCount, string status, string? pagesJson, string? model, string? error, CancellationToken ct)
    {
        var row = await db.WritingCaseNoteReadings.FirstOrDefaultAsync(r => r.MediaAssetId == mediaAssetId, ct);
        if (row is null)
        {
            row = new WritingCaseNoteReading { MediaAssetId = mediaAssetId };
            db.WritingCaseNoteReadings.Add(row);
        }

        var failed = status == WritingCaseNoteReadingStatus.Failed;
        row.Attempts = failed ? row.Attempts + 1 : 0;
        row.LastError = error is { Length: > 300 } ? error[..300] : error;
        row.UpdatedAt = clock.GetUtcNow();
        row.Status = status;
        row.Sha256 = sha;
        row.PageCount = pageCount;
        row.PagesJson = pagesJson;
        row.Model = model is { Length: > 64 } ? model[..64] : model;
        await db.SaveChangesAsync(ct);

        var pagesRead = 0;
        if (pagesJson is not null)
        {
            pagesRead = JsonSerializer.Deserialize<string[]>(pagesJson)?.Count(p => !string.IsNullOrWhiteSpace(p)) ?? 0;
        }

        logger.LogInformation(
            "{Event} asset={Asset} status={Status} pages={Pages} pagesRead={PagesRead}",
            "writing.case_note_ocr.saved", mediaAssetId, status, pageCount, pagesRead);
        return new WritingCaseNoteReadResult(status, pageCount, pagesRead, row.LastError);
    }
}

/// <summary>Reads task PDFs that have no stored reading, a small batch at a time. Paid per page, so ai-worker only.</summary>
public sealed class WritingCaseNoteReadingWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<WritingCaseNoteReadingWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(Random.Shared.Next(60, 180)), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IWritingCaseNoteReadingService>().ReadPendingAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Case-note reading worker tick failed."); }

            try { await Task.Delay(TimeSpan.FromMinutes(Tunables.WritingCaseNoteOcrIntervalMinutes.Value), stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}

using OetLearner.Api.Services.TunableConfig;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Content;
using UglyToad.PdfPig.Writer;

namespace OetLearner.Api.Services.Writing;

/// <summary>What the answer guard found in one case-note PDF, and the candidate copy built from it.</summary>
/// <param name="CandidatePdf">The PDF without the withheld pages; null when nothing was withheld, or when it could not be
/// built safely (then <paramref name="Error"/> says why and the candidate must not receive the original).</param>
/// <param name="Fingerprint">First 16 hex chars of the original file's SHA-256: the "PDF version" in audit evidence.</param>
public sealed record WritingCaseNotePdfScan(
    int PageCount,
    bool HasTextLayer,
    IReadOnlyList<WritingCaseNotePageVerdict> Pages,
    byte[]? CandidatePdf,
    string? Error,
    string Fingerprint)
{
    public IReadOnlyList<int> FlaggedPages => Pages.Where(p => p.Flagged).Select(p => p.PageNumber).ToList();

    public IReadOnlyList<int> ReviewPages => Pages.Where(p => p.NeedsReview).Select(p => p.PageNumber).ToList();

    /// <summary>True when a candidate must NOT be given the stored original bytes.</summary>
    public bool WithholdsOriginal => Pages.Any(p => p.Flagged);

    /// <summary>Pages with no usable text and no stored reading: the guard has not checked them.</summary>
    public IReadOnlyList<int> UnreadPages { get; init; } = [];

    /// <summary>Pages the guard judged from a stored OCR reading (see <see cref="WritingCaseNoteReadingService"/>).</summary>
    public IReadOnlyList<int> OcrPages { get; init; } = [];
}

public interface IWritingCaseNotePdfService
{
    /// <summary>Classifies the pages of one PDF and, when a page is withheld, builds and re-verifies the candidate copy.</summary>
    Task<WritingCaseNotePdfScan> ScanAsync(byte[] pdf, CancellationToken ct);

    /// <summary>The cached scan of a stored media asset (a few minutes; a failed scan is cached only briefly).</summary>
    Task<WritingCaseNotePdfScan> GetScanAsync(string mediaAssetId, string storagePath, IFileStorage storage, CancellationToken ct);
}

/// <summary>
/// Server-side half of the P0 answer-key guard (see <see cref="WritingCaseNoteAnswerGuard"/>). The page is removed from
/// the bytes a candidate downloads, not hidden in the viewer: a model answer reachable in the network tab is still a leak.
/// The candidate copy is rebuilt with PdfPig's merger (page content, fonts and the text layer are copied, so text stays
/// sharp and selectable layers match the pages kept) and re-read before it is ever served; if that check fails the
/// original is never served in its place.
/// </summary>
public sealed class WritingCaseNotePdfService(
    PdfPigPdfTextExtractor extractor,
    IMemoryCache cache,
    IServiceScopeFactory scopeFactory,
    ILogger<WritingCaseNotePdfService> logger) : IWritingCaseNotePdfService
{
    private static TimeSpan CacheFor => TimeSpan.FromMinutes(Tunables.WritingLeftCaseNotePdfCacheMinutes.Value);
    private static TimeSpan CacheFailureFor => TimeSpan.FromSeconds(Tunables.WritingLeftCaseNotePdfFailureCacheSeconds.Value);

    public async Task<WritingCaseNotePdfScan> GetScanAsync(
        string mediaAssetId, string storagePath, IFileStorage storage, CancellationToken ct)
    {
        // The stamp makes a new reading take effect at once instead of waiting out the cache.
        var scan = await cache.GetOrCreateAsync(
            $"wcn-pdf:{WritingCaseNoteAnswerGuard.DetectorVersion}:{mediaAssetId}:{await ReadingStampAsync(mediaAssetId, ct)}",
            async entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = CacheFor;
                byte[] bytes;
                await using (var stream = await storage.OpenReadAsync(storagePath, ct))
                using (var buffer = new MemoryStream())
                {
                    await stream.CopyToAsync(buffer, ct);
                    bytes = buffer.ToArray();
                }

                var result = await ScanAsync(bytes, ct);
                if (result.Error is not null) entry.AbsoluteExpirationRelativeToNow = CacheFailureFor;
                return result;
            });
        return scan!;
    }

    public async Task<WritingCaseNotePdfScan> ScanAsync(byte[] pdf, CancellationToken ct)
    {
        var sha = Convert.ToHexString(SHA256.HashData(pdf)).ToLowerInvariant();
        var fingerprint = sha[..16];
        try
        {
            IReadOnlyList<string> embedded;
            await using (var original = new MemoryStream(pdf, writable: false))
            {
                embedded = await extractor.ExtractPagesAsync(original, ct);
            }

            var hasText = embedded.Count > 0;
            var pageCount = hasText ? embedded.Count : CountPages(pdf);

            // An image-only page takes its text from the stored OCR reading. Only ever a stored row: no OCR call happens here.
            var stored = await StoredReadingAsync(sha, pageCount, ct);
            var texts = new string[pageCount];
            var unreadPages = new List<int>();
            var ocrPages = new List<int>();
            for (var i = 0; i < pageCount; i++)
            {
                texts[i] = i < embedded.Count ? embedded[i] ?? string.Empty : string.Empty;
                if (!NeedsReading(texts[i])) continue;
                if (stored is null) unreadPages.Add(i + 1);
                else if (!string.IsNullOrWhiteSpace(stored[i]))
                {
                    texts[i] = stored[i];
                    ocrPages.Add(i + 1);
                }
            }

            var readable = hasText || ocrPages.Count > 0;
            IReadOnlyList<WritingCaseNotePageVerdict> verdicts = readable
                ? WritingCaseNoteAnswerGuard.ClassifyPages(texts)
                : Array.Empty<WritingCaseNotePageVerdict>();
            WritingCaseNotePdfScan Done(WritingCaseNotePdfScan scan) => scan with { UnreadPages = unreadPages, OcrPages = ocrPages };

            var flagged = verdicts.Where(v => v.Flagged).Select(v => v.PageNumber).ToList();
            if (flagged.Count == 0)
            {
                return Done(new WritingCaseNotePdfScan(pageCount, hasText, verdicts, null, null, fingerprint));
            }

            var keep = Enumerable.Range(1, pageCount).Except(flagged).ToList();
            if (keep.Count == 0)
            {
                return Done(Failed(pageCount, hasText, verdicts, "all_pages_flagged", fingerprint));
            }

            byte[] cleaned;
            IReadOnlyList<string> cleanedTexts;
            try
            {
                cleaned = PdfMerger.Merge(new[] { pdf }, new List<IReadOnlyList<int>> { keep });

                // Re-read the cleaned file: right number of pages and nothing answer-like left in its text layer.
                await using var cleanedStream = new MemoryStream(cleaned, writable: false);
                cleanedTexts = await extractor.ExtractPagesAsync(cleanedStream, ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                // Pages ARE flagged: keep the verdicts so the original is never served in place of the cleaned copy.
                logger.LogError(ex, "Case-note answer guard could not build the candidate copy (fingerprint {Fingerprint}).", fingerprint);
                return Done(Failed(pageCount, hasText, verdicts, "clean_copy_failed", fingerprint));
            }

            // A copy of image pages can have no text layer at all, and then only its page count can be read back.
            if ((cleanedTexts.Count > 0 ? cleanedTexts.Count : CountPages(cleaned)) != keep.Count)
            {
                return Done(Failed(pageCount, hasText, verdicts, "clean_copy_page_count_mismatch", fingerprint));
            }

            var keptTexts = keep.Select(number => texts[number - 1]).ToList();
            if (WritingCaseNoteAnswerGuard.ClassifyPages(cleanedTexts).Any(v => v.Flagged)
                || WritingCaseNoteAnswerGuard.ClassifyPages(keptTexts).Any(v => v.Flagged))
            {
                return Done(Failed(pageCount, hasText, verdicts, "clean_copy_still_flagged", fingerprint));
            }

            logger.LogWarning(
                "Case-note answer guard: withheld pages {Pages} of {Total} from a candidate copy (fingerprint {Fingerprint}, detector {Detector}).",
                string.Join(",", flagged), pageCount, fingerprint, WritingCaseNoteAnswerGuard.DetectorVersion);
            return Done(new WritingCaseNotePdfScan(pageCount, hasText, verdicts, cleaned, null, fingerprint));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Case-note answer guard could not scan a PDF (fingerprint {Fingerprint}).", fingerprint);
            return Failed(0, false, Array.Empty<WritingCaseNotePageVerdict>(), "scan_failed", fingerprint);
        }
    }

    private static WritingCaseNotePdfScan Failed(
        int pageCount, bool hasText, IReadOnlyList<WritingCaseNotePageVerdict> verdicts, string error, string fingerprint)
        => new(pageCount, hasText, verdicts, null, error, fingerprint);

    /// <summary>True when a page has no usable text of its own (empty, a footer, a scanning-app watermark) and only OCR can read it.</summary>
    internal static bool NeedsReading(string? text)
    {
        var trimmed = (text ?? string.Empty).Trim();
        return AutoPdfTextExtractor.EffectiveTextLength(trimmed) < Tunables.ContentPdfMinPageChars.Value
            || AutoPdfTextExtractor.IsWatermarkOnlyPage(trimmed);
    }

    /// <summary>The stored reading of these exact bytes, or null. A database problem must never stop a candidate opening a task.</summary>
    private async Task<string[]?> StoredReadingAsync(string sha, int pageCount, CancellationToken ct)
    {
        if (pageCount == 0) return null;
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
            var json = await db.WritingCaseNoteReadings.AsNoTracking()
                .Where(r => r.Sha256 == sha && r.Status == WritingCaseNoteReadingStatus.Read && r.PageCount == pageCount)
                .OrderByDescending(r => r.UpdatedAt)
                .Select(r => r.PagesJson)
                .FirstOrDefaultAsync(ct);
            if (string.IsNullOrEmpty(json)) return null;
            var pages = JsonSerializer.Deserialize<string[]>(json);
            return pages?.Length == pageCount ? pages : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Case-note answer guard could not load a stored reading.");
            return null;
        }
    }

    private async Task<string> ReadingStampAsync(string mediaAssetId, CancellationToken ct)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
            var updated = await db.WritingCaseNoteReadings.AsNoTracking()
                .Where(r => r.MediaAssetId == mediaAssetId)
                .Select(r => (DateTimeOffset?)r.UpdatedAt)
                .FirstOrDefaultAsync(ct);
            return updated?.UtcTicks.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Case-note answer guard could not read the reading stamp.");
            return "none";
        }
    }

    internal static int CountPages(byte[] pdf)
    {
        try
        {
            using var document = UglyToad.PdfPig.PdfDocument.Open(pdf);
            return document.NumberOfPages;
        }
        catch (Exception)
        {
            return 0;
        }
    }
}

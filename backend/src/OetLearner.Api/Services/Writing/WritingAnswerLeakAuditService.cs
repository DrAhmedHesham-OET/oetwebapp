using OetLearner.Api.Services.TunableConfig;
using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Content;

namespace OetLearner.Api.Services.Writing;

/// <summary>One page of a case-note PDF in the audit: <c>withheld</c> (removed from candidate copies), <c>review</c>
/// (answer-like but not removable automatically), <c>ok</c> or <c>no_text</c>.</summary>
public sealed record WritingAnswerLeakPage(int Page, string Kind, IReadOnlyList<string> Reasons, string Preview);

/// <summary>One Writing task in the answer-exposure audit. <paramref name="Verdict"/>: <c>clean</c>,
/// <c>answer_pages_withheld</c> (the candidate copy omits the listed pages), <c>needs_review</c>, <c>cannot_clean</c>,
/// <c>no_text_layer</c> (a scan: check the pages by eye), <c>no_pdf</c> (notes-only task), <c>file_missing</c> or
/// <c>scan_failed</c>.</summary>
public sealed record WritingAnswerLeakAuditRow(
    Guid ScenarioId,
    string? InternalCode,
    string Title,
    string Profession,
    string Status,
    string? StimulusAssetId,
    long? StimulusSizeBytes,
    string? PdfFingerprint,
    int PageCount,
    bool HasTextLayer,
    IReadOnlyList<int> WithheldPages,
    IReadOnlyList<int> ReviewPages,
    IReadOnlyList<WritingAnswerLeakPage> Pages,
    int LeakedNoteLines,
    string Verdict,
    string? Error,
    IReadOnlyList<int> UnreadPages,
    IReadOnlyList<int> OcrPages,
    string? OcrStatus,
    string? OcrError);

public sealed record WritingAnswerLeakAuditReport(
    DateTimeOffset GeneratedAt,
    string Scope,
    string DetectorVersion,
    int Scanned,
    int Clean,
    int Withheld,
    int NeedsReview,
    int Unscannable,
    int Failed,
    int LeakedNoteTasks,
    IReadOnlyList<WritingAnswerLeakAuditRow> Rows);

public interface IWritingAnswerLeakAuditService
{
    /// <summary>Scans the case-note PDF and stored notes of every task in <paramref name="status"/>
    /// (published, draft, archived or all; default published).</summary>
    Task<WritingAnswerLeakAuditReport> RunAsync(string? status, CancellationToken ct);

    /// <summary>Deletes a leaked letter block from a task's stored case-note rows. Null when the task does not exist;
    /// otherwise the number of rows removed (0 when nothing leaked).</summary>
    Task<int?> RemoveLeakedNotesAsync(Guid scenarioId, string actorId, CancellationToken ct);

    /// <summary>Reads one task's case-note PDF with OCR now (paid per page, an explicit admin click, audited). Null when the
    /// task or its PDF does not exist.</summary>
    Task<WritingCaseNoteReadResult?> ReadScanAsync(Guid scenarioId, string actorId, CancellationToken ct);
}

/// <summary>
/// Owner-requested release evidence for the P0 answer-key guard (Final Fix Pack, 17 Oct 2026): an on-demand, admin-only
/// inventory of every task's case-note PDF (asset id, size, version fingerprint, per-page verdict) and of any letter that
/// leaked into the stored notes. The scan calls no AI provider (image-only pages use their stored OCR reading), never runs on a
/// schedule and never in CI. Two explicit per-task admin clicks do more: <see cref="RemoveLeakedNotesAsync"/> writes, and
/// <see cref="ReadScanAsync"/> pays for an OCR reading.
/// </summary>
public sealed class WritingAnswerLeakAuditService(
    LearnerDbContext db,
    IFileStorage storage,
    IWritingCaseNotePdfService pdfs,
    IWritingContentAuditService audit,
    IWritingCaseNoteReadingService readings) : IWritingAnswerLeakAuditService
{
    private static int Parallelism => Tunables.WritingLeftAnswerAuditParallelism.Value;

    public async Task<WritingAnswerLeakAuditReport> RunAsync(string? status, CancellationToken ct)
    {
        var scope = string.IsNullOrWhiteSpace(status) ? "published" : status.Trim().ToLowerInvariant();
        var query = db.WritingScenarios.AsNoTracking().AsQueryable();
        if (scope != "all") query = query.Where(s => s.Status == scope);
        var scenarios = await query.OrderBy(s => s.Profession).ThenBy(s => s.Title).ToListAsync(ct);
        var ids = scenarios.Select(s => s.Id).ToList();

        var assetIds = scenarios
            .Where(s => !string.IsNullOrWhiteSpace(s.StimulusPdfMediaAssetId))
            .Select(s => s.StimulusPdfMediaAssetId!)
            .Distinct()
            .ToList();
        var assets = await db.MediaAssets.AsNoTracking()
            .Where(a => assetIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, ct);

        var stored = await db.WritingCaseNoteReadings.AsNoTracking()
            .Where(r => assetIds.Contains(r.MediaAssetId))
            .ToDictionaryAsync(r => r.MediaAssetId, ct);

        var notes = (await db.WritingScenarioStructuredSentences.AsNoTracking()
                .Where(x => ids.Contains(x.ScenarioId))
                .OrderBy(x => x.Ordinal)
                .ToListAsync(ct))
            .GroupBy(x => x.ScenarioId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.SentenceText ?? string.Empty).ToList());

        var rows = new ConcurrentDictionary<Guid, WritingAnswerLeakAuditRow>();
        await Parallel.ForEachAsync(
            scenarios,
            new ParallelOptions { MaxDegreeOfParallelism = Parallelism, CancellationToken = ct },
            async (scenario, token) =>
            {
                notes.TryGetValue(scenario.Id, out var texts);
                var leaked = texts is null ? 0 : WritingCaseNoteAnswerGuard.LeakedLineIndices(texts).Count;
                assets.TryGetValue(scenario.StimulusPdfMediaAssetId ?? string.Empty, out var asset);
                stored.TryGetValue(scenario.StimulusPdfMediaAssetId ?? string.Empty, out var reading);
                rows[scenario.Id] = await BuildRowAsync(scenario, asset, reading, leaked, token);
            });

        var ordered = scenarios.Select(s => rows[s.Id]).ToList();
        return new WritingAnswerLeakAuditReport(
            DateTimeOffset.UtcNow,
            scope,
            WritingCaseNoteAnswerGuard.DetectorVersion,
            ordered.Count,
            ordered.Count(r => r.Verdict is "clean" or "no_pdf"),
            ordered.Count(r => r.Verdict == "answer_pages_withheld"),
            ordered.Count(r => r.Verdict == "needs_review"),
            ordered.Count(r => r.Verdict is "no_text_layer" or "unread_pages"),
            ordered.Count(r => r.Verdict is "cannot_clean" or "file_missing" or "scan_failed"),
            ordered.Count(r => r.LeakedNoteLines > 0),
            ordered);
    }

    private async Task<WritingAnswerLeakAuditRow> BuildRowAsync(
        WritingScenario scenario, MediaAsset? asset, WritingCaseNoteReading? reading, int leakedNoteLines, CancellationToken ct)
    {
        WritingAnswerLeakAuditRow Row(string verdict, string? error = null, WritingCaseNotePdfScan? scan = null)
            => new(
                scenario.Id,
                scenario.InternalCode,
                scenario.Title,
                scenario.Profession,
                scenario.Status,
                scenario.StimulusPdfMediaAssetId,
                asset?.SizeBytes,
                scan?.Fingerprint,
                scan?.PageCount ?? 0,
                scan?.HasTextLayer ?? false,
                scan?.FlaggedPages ?? Array.Empty<int>(),
                scan?.ReviewPages ?? Array.Empty<int>(),
                scan is null ? new List<WritingAnswerLeakPage>() : scan.Pages.Select(ToPage).ToList(),
                leakedNoteLines,
                verdict,
                error,
                scan?.UnreadPages ?? Array.Empty<int>(),
                scan?.OcrPages ?? Array.Empty<int>(),
                string.IsNullOrWhiteSpace(scenario.StimulusPdfMediaAssetId) ? null : reading?.Status ?? "pending",
                reading?.LastError);

        if (string.IsNullOrWhiteSpace(scenario.StimulusPdfMediaAssetId)) return Row("no_pdf");
        if (asset is null || string.IsNullOrWhiteSpace(asset.StoragePath)) return Row("file_missing", "asset_row_missing");

        byte[] bytes;
        try
        {
            await using var stream = await storage.OpenReadAsync(asset.StoragePath, ct);
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, ct);
            bytes = buffer.ToArray();
        }
        catch (FileNotFoundException)
        {
            return Row("file_missing", "file_not_in_storage");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Row("scan_failed", "read_failed");
        }

        var scan = await pdfs.ScanAsync(bytes, ct);
        var verdict = scan.Error is "scan_failed" ? "scan_failed"
            : scan.WithholdsOriginal && scan.CandidatePdf is null ? "cannot_clean"
            : scan.WithholdsOriginal ? "answer_pages_withheld"
            : scan.ReviewPages.Count > 0 ? "needs_review"
            : !scan.HasTextLayer && scan.OcrPages.Count == 0 ? "no_text_layer"
            : scan.UnreadPages.Count > 0 ? "unread_pages"
            : "clean";
        return Row(verdict, scan.Error, scan);
    }

    private static WritingAnswerLeakPage ToPage(WritingCaseNotePageVerdict v)
    {
        var kind = v.Flagged ? "withheld" : v.NeedsReview ? "review" : v.WordCount == 0 ? "no_text" : "ok";
        return new WritingAnswerLeakPage(v.PageNumber, kind, v.Reasons, kind is "withheld" or "review" ? v.Preview : string.Empty);
    }

    public async Task<WritingCaseNoteReadResult?> ReadScanAsync(Guid scenarioId, string actorId, CancellationToken ct)
    {
        var assetId = await db.WritingScenarios.AsNoTracking()
            .Where(s => s.Id == scenarioId)
            .Select(s => s.StimulusPdfMediaAssetId)
            .FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(assetId)) return null;

        var result = await readings.ReadAsync(assetId, again: true, actorId, ct);
        if (result is null) return null;

        await audit.LogAsync(
            actorId,
            "WritingScenario",
            scenarioId.ToString("D"),
            "writing.case_notes.scan_read",
            $"asset={assetId} status={result.Status} pages={result.PageCount} pagesRead={result.PagesRead}",
            ct);
        return result;
    }

    public async Task<int?> RemoveLeakedNotesAsync(Guid scenarioId, string actorId, CancellationToken ct)
    {
        if (!await db.WritingScenarios.AsNoTracking().AnyAsync(s => s.Id == scenarioId, ct)) return null;

        var rows = await db.WritingScenarioStructuredSentences
            .Where(x => x.ScenarioId == scenarioId)
            .OrderBy(x => x.Ordinal)
            .ToListAsync(ct);
        var leaked = WritingCaseNoteAnswerGuard.LeakedLineIndices(rows.Select(r => r.SentenceText ?? string.Empty).ToList());
        if (leaked.Count == 0) return 0;

        db.WritingScenarioStructuredSentences.RemoveRange(leaked.Select(index => rows[index]).ToList());
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(
            actorId,
            "WritingScenario",
            scenarioId.ToString("D"),
            "writing.case_notes.leaked_letter_removed",
            $"removed={leaked.Count} detector={WritingCaseNoteAnswerGuard.DetectorVersion}",
            ct);
        return leaked.Count;
    }
}

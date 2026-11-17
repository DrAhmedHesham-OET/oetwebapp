using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai;
using OetLearner.Api.Services.AiCommandCentre.Knowledge;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.TunableConfig;
using OetLearner.Api.Services.Writing.Paper;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

public sealed record AiccWrReadPage(int Page, string Text, string Source, string? Legibility, IReadOnlyList<string> Warnings);

public sealed record AiccWrSplitView(string TaskText, IReadOnlyList<string> NoteLines);

/// <summary>One uploaded file, read. A photo is one page and a PDF one entry per page; <c>Text</c> is the pages joined in order after printed answer-booklet
/// lines were removed. A case-notes file also comes back split into the writing task and the note lines.</summary>
public sealed record AiccWrReadFile(
    string FileName, string Format, string Kind, IReadOnlyList<AiccWrReadPage> Pages, string Text, IReadOnlyList<AiccWrImportRemoved> RemovedBookletLines,
    IReadOnlyList<string> Warnings, IReadOnlyList<string> InjectionSignals, AiccWrSplitView? Split);

/// <summary>Reads the files an owner uploads for a letter test: photos (JPG, PNG, WEBP, HEIC), PDF, Word and text. Validation is this workflow's own (by the
/// real bytes, never by the Knowledge centre's file-type list), and the file text is untrusted data: it is never obeyed. A handwriting photo is read once, page by page; printed
/// answer-booklet lines are removed by provenance before anything is assessed. Every paid read passes the Command Centre's spend guard (the model-review switch,
/// the Writing paid-calls switch and the daily dollar limit) and writes one ledger entry. Nothing is stored except an audit entry.</summary>
public interface IAiccWrLetterReader
{
    Task<AiccWrReadFile> ReadAsync(string fileName, string contentType, ReadOnlyMemory<byte> bytes, string kind, bool paperScan, AiccActor actor, CancellationToken ct);
}

public sealed class AiccWrLetterReader(
    IWritingPaperVisionReader vision,
    IOcrService ocr,
    PdfPigPdfTextExtractor pdf,
    IAiccSpendGuard guard,
    IAiccLedgerService ledger,
    LearnerDbContext db,
    IAiccTransaction tx,
    IAiccAuditService audit,
    ILogger<AiccWrLetterReader> logger) : IAiccWrLetterReader
{
    public const string KindLetter = "letter";
    public const string KindNotes = "notes";

    /// <summary>The file types the uploader accepts, as extensions without the dot.</summary>
    public static readonly IReadOnlyList<string> Formats = ["jpg", "jpeg", "png", "heic", "heif", "webp", "pdf", "docx", "txt"];

    private static readonly Regex MarkdownImage = new(@"^\s*!\[[^\]]*\]\([^)]*\)\s*$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private sealed record Sniffed(string Format, string Mime);

    public async Task<AiccWrReadFile> ReadAsync(string fileName, string contentType, ReadOnlyMemory<byte> bytes, string kind, bool paperScan, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Reading a letter needs the Content Editor role.");
        kind = string.Equals(kind, KindNotes, StringComparison.OrdinalIgnoreCase) ? KindNotes : KindLetter;
        var safeName = SafeFileName(fileName);
        if (bytes.Length == 0) throw ApiException.Validation("aicc_letter_empty", "The file is empty.");
        var maxMb = Tunables.AiccWrLetterMaxFileMb.Value;
        if (bytes.Length > (long)maxMb * 1024 * 1024)
            throw ApiException.Validation("aicc_letter_too_large", $"The file is {bytes.Length / (1024 * 1024.0):0.#} MB; the limit is {maxMb} MB (Tunables: Largest single letter or case-note file).");

        var extension = Path.GetExtension(safeName).TrimStart('.').ToLowerInvariant();
        var sniffed = Sniff(bytes.Span, extension);
        var warnings = new List<string>();
        var removed = new List<AiccWrImportRemoved>();
        var signals = new List<string>();
        List<AiccWrReadPage> pages;

        switch (sniffed.Format)
        {
            case "text":
            {
                var extracted = AiccKbDocumentImporter.ExtractPlainText(bytes.Span);
                warnings.AddRange(extracted.Warnings);
                signals.AddRange(extracted.InjectionSignals);
                pages = [new AiccWrReadPage(1, Clip(extracted.Text), "text", null, [])];
                break;
            }
            case "docx":
            {
                var extracted = AiccKbDocumentImporter.ExtractDocx(
                    bytes, Tunables.AiccKbDocxMaxXmlMegabytes.Value * 1024 * 1024, new AiccKbScanOptions(Tunables.AiccKbInjectionBase64MinChars.Value), Tunables.AiccKbMaxTextChars.Value);
                warnings.AddRange(extracted.Warnings);
                signals.AddRange(extracted.InjectionSignals);
                pages = [new AiccWrReadPage(1, Clip(extracted.Text), "docx", null, [])];
                break;
            }
            case "pdf":
                pages = await ReadPdfAsync(bytes.ToArray(), kind, safeName, actor, warnings, ct);
                break;
            default:
                pages = [await ReadImageAsync(bytes.ToArray(), sniffed.Mime, kind, safeName, actor, removed, warnings, ct)];
                break;
        }

        // Printed answer-booklet lines never count as the candidate's writing. A photo of a handwritten answer is always a booklet scan;
        // other letter files are filtered only when the owner says so (paperScan).
        var filterBooklet = kind == KindLetter && (paperScan || sniffed.Format == "image" || pages.Any(p => p.Source == "ocr"));
        var finished = new List<AiccWrReadPage>();
        foreach (var page in pages)
        {
            var text = page.Text;
            if (filterBooklet && page.Source != "vision")
            {
                var stripped = WritingPaperBookletFilter.Strip(text);
                text = stripped.Text;
                removed.AddRange(stripped.Removed.Select(r => new AiccWrImportRemoved(r.Line, r.Family, r.Reason)));
                foreach (var s in stripped.Suspicious) warnings.Add($"Kept a booklet-like line because it may be handwritten; check it: {Clip(s, 120)}");
            }

            finished.Add(page with { Text = TidyBlankLines(text) });
        }

        var joined = string.Join("\n\n", finished.Select(p => p.Text).Where(t => t.Length > 0));
        signals.AddRange(AiccWrInjectionSignals.Scan(joined));
        if (joined.Length == 0) warnings.Add("No readable text was found. Check the photo is sharp, upright and fully in the picture, then read it again.");
        if (signals.Count > 0) warnings.Add("Some wording looks like an instruction. It is treated as the document's text, never obeyed.");

        AiccWrSplitView? split = null;
        if (kind == KindNotes)
        {
            var s = AiccWrCaseNoteSplitter.Split(joined);
            warnings.AddRange(s.Warnings);
            split = new AiccWrSplitView(s.TaskText, s.NoteLines);
        }

        var result = new AiccWrReadFile(
            safeName, sniffed.Format, kind, finished, joined, removed, warnings.Distinct().ToList(), signals.Distinct().ToList(), split);

        await tx.RunAsync(async () =>
        {
            await audit.AppendAsync(actor, "writing.letter_file_read", "letter_read", Guid.NewGuid().ToString("N"), null,
                new
                {
                    fileName = safeName, format = sniffed.Format, kind, bytes = bytes.Length, sha256 = Convert.ToHexString(SHA256.HashData(bytes.Span)),
                    pages = finished.Count, characters = joined.Length, sources = finished.Select(p => p.Source).Distinct().ToArray(), removedBookletLines = removed.Count,
                    injectionSignals = result.InjectionSignals.Count,
                }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return result;
    }

    // ── Files ───────────────────────────────────────────────────────────────

    /// <summary>The real type of the file from its first bytes. An unreadable or unsupported type is refused with the list of types that are accepted.</summary>
    private static Sniffed Sniff(ReadOnlySpan<byte> b, string extension)
    {
        string Accepted() => "Accepted: " + string.Join(", ", Formats.Select(f => f.ToUpperInvariant())) + ".";
        if (b.Length >= 5 && b[0] == '%' && b[1] == 'P' && b[2] == 'D' && b[3] == 'F' && b[4] == '-') return new Sniffed("pdf", "application/pdf");
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return new Sniffed("image", "image/jpeg");
        if (b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 && b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A) return new Sniffed("image", "image/png");
        if (b.Length >= 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P') return new Sniffed("image", "image/webp");
        if (b.Length >= 12 && b[4] == 'f' && b[5] == 't' && b[6] == 'y' && b[7] == 'p')
        {
            var brand = Encoding.ASCII.GetString(b.Slice(8, 4)).ToLowerInvariant();
            if (brand is "heic" or "heix" or "hevc" or "hevx" or "heim" or "heis" or "mif1" or "msf1" or "heif") return new Sniffed("image", "image/heic");
        }

        if (b.Length >= 4 && b[0] == 'P' && b[1] == 'K' && b[2] == 3 && b[3] == 4)
        {
            if (extension != "docx") throw ApiException.Validation("aicc_letter_type_not_accepted", "That archive is not a Word (.docx) document. " + Accepted());
            return new Sniffed("docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document");
        }

        if (extension is "txt" or "text" or "md")
        {
            if (b.IndexOf((byte)0) >= 0 && !(b.Length >= 2 && ((b[0] == 0xFF && b[1] == 0xFE) || (b[0] == 0xFE && b[1] == 0xFF))))
                throw ApiException.Validation("aicc_letter_binary_text", "The file contains binary data, so it is not a text file.");
            return new Sniffed("text", "text/plain");
        }

        if (extension is "pdf" or "jpg" or "jpeg" or "png" or "webp" or "heic" or "heif" or "docx")
            throw ApiException.Validation("aicc_letter_type_mismatch", $"The file is named .{extension} but its contents are not a {extension.ToUpperInvariant()} file. Open it, save it again and retry.");
        throw ApiException.Validation("aicc_letter_type_not_accepted", $"Files of type '{(extension.Length == 0 ? "(none)" : extension)}' are not accepted here. " + Accepted());
    }

    private async Task<List<AiccWrReadPage>> ReadPdfAsync(byte[] bytes, string kind, string fileName, AiccActor actor, List<string> warnings, CancellationToken ct)
    {
        IReadOnlyList<string> textPages;
        using (var ms = new MemoryStream(bytes, writable: false)) textPages = await pdf.ExtractPagesAsync(ms, ct);
        var maxPages = Tunables.AiccWrLetterMaxPages.Value;
        // A real text layer means most pages carry real text. A scanner watermark or footer on every page, or one typed cover page in front of scans, is not a text layer:
        // those PDFs are read as scans (below) so the handwriting is not skipped.
        const int RealTextChars = 80;
        var pagesWithText = textPages.Count(p => (p ?? string.Empty).Trim().Length >= RealTextChars);
        if (textPages.Count > 0 && pagesWithText * 2 >= textPages.Count)
        {
            if (textPages.Count > maxPages) warnings.Add($"The PDF has {textPages.Count} pages; only the first {maxPages} were read (Tunables: Most pages in one uploaded letter).");
            var textRead = textPages.Take(maxPages).Select((t, i) => new AiccWrReadPage(i + 1, Clip((t ?? string.Empty).Trim()), "pdf_text", null, [])).ToList();
            foreach (var thin in textRead.Where(p => p.Text.Length < RealTextChars)) warnings.Add($"Page {thin.Page} has little or no text in the PDF. If it is a scan or a photo, upload that page as a photo so it is read.");
            return textRead;
        }

        // A scanned PDF: no text layer, so it is read as an image set. That is a paid call, so it passes the same guard as a photo.
        await EnsureCanSpendAsync(ct);
        var feature = kind == KindLetter ? AiFeatureCodes.OcrWritingHandwriting : AiFeatureCodes.OcrContentPdfFallback;
        var clock = Stopwatch.StartNew();
        OcrPagesResult read;
        using (var cts = TimeLimited(ct))
        {
            try
            {
                read = await ocr.OcrToPagesAsync(bytes, "application/pdf", feature, actor.Id, uniqueOperation: true, cts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                await RecordAsync("mistral-ocr", 0, "error", "timeout", clock, actor);
                throw TimedOut();
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not ApiException)
            {
                await RecordAsync("mistral-ocr", 0, "error", ex.GetType().Name, clock, actor);
                logger.LogWarning(ex, "Scanned letter PDF read failed.");
                throw ApiException.ServiceUnavailable("aicc_letter_read_failed", "The scanned PDF could not be read right now. Try again, or upload photos of the pages instead.", retryable: true);
            }
        }

        await RecordAsync("mistral-ocr", read.PagesProcessed, "ok", null, clock, actor);
        var list = read.Pages.Select(CleanMarkdown).ToList();
        if (list.Count == 0 && !string.IsNullOrWhiteSpace(read.Markdown)) list = [CleanMarkdown(read.Markdown)];
        if (list.Count > maxPages) warnings.Add($"The PDF has {list.Count} pages; only the first {maxPages} were kept (Tunables: Most pages in one uploaded letter).");
        warnings.Add("The PDF has no text layer, so it was read by OCR. OCR can misread handwriting: compare the text with the original.");
        return list.Take(maxPages).Select((t, i) => new AiccWrReadPage(i + 1, Clip(t), "ocr", null, [])).ToList();
    }

    private async Task<AiccWrReadPage> ReadImageAsync(
        byte[] bytes, string mime, string kind, string fileName, AiccActor actor, List<AiccWrImportRemoved> removed, List<string> warnings, CancellationToken ct)
    {
        await EnsureCanSpendAsync(ct);
        var visionReady = await vision.IsConfiguredAsync(ct);
        var heic = mime == "image/heic";
        // Handwriting is read first by the vision reader, which labels every line handwritten or printed. A printed case-notes photo is read by OCR first.
        var visionFirst = visionReady && (kind == KindLetter || heic);
        if (heic && !visionReady)
            throw ApiException.Validation("aicc_letter_heic_unreadable",
                "This HEIC photo can only be read by the handwriting reader, which is not set up (see the readiness checklist). Save the photo as JPG and upload it again.");

        string? text = null;
        string source = "vision";
        string? legibility = null;
        var pageWarnings = new List<string>();

        if (visionFirst)
        {
            var read = await VisionAsync(bytes, mime, kind, actor, pageWarnings, removed, ct);
            if (read is not null) (text, legibility) = (read.Value.Text, read.Value.Legibility);
        }

        if (text is null && !heic)
        {
            text = await OcrAsync(bytes, mime, kind, actor, ct);
            source = "ocr";
        }

        if (text is null && !visionFirst && visionReady)
        {
            var read = await VisionAsync(bytes, mime, kind, actor, pageWarnings, removed, ct);
            if (read is not null)
            {
                (text, legibility) = (read.Value.Text, read.Value.Legibility);
                source = "vision";
            }
        }

        if (text is null)
            throw ApiException.ServiceUnavailable("aicc_letter_read_failed",
                $"The page \"{fileName}\" could not be read right now: no reader answered. Check the readiness checklist, then try this page again.", retryable: true);

        if (source == "ocr") pageWarnings.Add("Read by OCR, which can misread handwriting. Compare the text with the photo before you assess it.");
        warnings.AddRange(pageWarnings);
        return new AiccWrReadPage(1, Clip(text), source, legibility, pageWarnings);
    }

    /// <summary>The vision read of one photo. For a handwritten letter only the handwritten lines are the text, and the printed ones are reported as removed.</summary>
    private async Task<(string Text, string? Legibility)?> VisionAsync(
        byte[] bytes, string mime, string kind, AiccActor actor, List<string> pageWarnings, List<AiccWrImportRemoved> removed, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        PaperSecondRead? read;
        using (var cts = TimeLimited(ct))
        {
            try
            {
                read = await vision.ReadPageAsync(actor.Id, Guid.NewGuid(), 1, bytes, mime, cts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                await RecordAsync(vision.ProviderCode, 0, "error", "timeout", clock, actor);
                throw TimedOut();
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not ApiException)
            {
                await RecordAsync(vision.ProviderCode, 0, "error", ex.GetType().Name, clock, actor);
                logger.LogWarning(ex, "Letter photo vision read failed.");
                return null;
            }
        }

        if (read is null)
        {
            await RecordAsync(vision.ProviderCode, 0, "error", "no_read", clock, actor);
            return null;
        }

        await RecordAsync(vision.ProviderCode, Math.Max(1, read.Calls), "ok", null, clock, actor);
        string text;
        if (kind == KindLetter)
        {
            text = read.Text;
            foreach (var line in (read.Lines ?? []).Where(l => l.Origin == "printed"))
                removed.Add(new AiccWrImportRemoved(line.Text, "printed", WritingPaperBookletFilter.ReasonPrintedByRead));
        }
        else
        {
            text = read.Lines is { Count: > 0 } ? string.Join('\n', read.Lines.Select(l => l.Text)) : read.Text;
        }

        if (!read.Complete) pageWarnings.Add("The reader stopped before the end of the page, so the last lines may be missing. Read this page again.");
        if (read.Page is { } info)
        {
            if (!info.Readable) pageWarnings.Add("The page is hard to read. Retake the photo in better light, flat and in focus.");
            foreach (var issue in info.Issues.Take(3)) pageWarnings.Add(issue);
        }

        var legibility = read.Page is null ? null : read.Page.Readable ? (read.Complete ? "good" : "fair") : "poor";
        return (text, legibility);
    }

    private async Task<string?> OcrAsync(byte[] bytes, string mime, string kind, AiccActor actor, CancellationToken ct)
    {
        var feature = kind == KindLetter ? AiFeatureCodes.OcrWritingHandwriting : AiFeatureCodes.OcrContentPdfFallback;
        var clock = Stopwatch.StartNew();
        using var cts = TimeLimited(ct);
        try
        {
            var markdown = await ocr.OcrToMarkdownAsync(bytes, mime, feature, actor.Id, cts.Token);
            await RecordAsync("mistral-ocr", 1, "ok", null, clock, actor);
            return string.IsNullOrWhiteSpace(markdown) ? string.Empty : CleanMarkdown(markdown);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            await RecordAsync("mistral-ocr", 0, "error", "timeout", clock, actor);
            throw TimedOut();
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not ApiException)
        {
            await RecordAsync("mistral-ocr", 0, "error", ex.GetType().Name, clock, actor);
            logger.LogWarning(ex, "Letter photo OCR failed.");
            return null;
        }
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    /// <summary>A paid read is part of assessing a letter, so it follows the review rules: the model-review switch, the Writing paid-calls switch and room under the daily
    /// dollar limit. The refusal names the control to change.</summary>
    private Task EnsureCanSpendAsync(CancellationToken ct) => guard.EnsureCanSpendAsync(AiccSkills.Writing, AiccPurposes.Review, ct);

    private static CancellationTokenSource TimeLimited(CancellationToken ct)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(Tunables.AiccWrLetterReadTimeoutSeconds.Value));
        return cts;
    }

    private static ApiException TimedOut()
        => ApiException.ServiceUnavailable("aicc_letter_read_timeout",
            $"Reading this page took longer than {Tunables.AiccWrLetterReadTimeoutSeconds.Value} seconds. Try this page again.", retryable: true);

    private async Task RecordAsync(string provider, int pages, string status, string? errorCode, Stopwatch clock, AiccActor actor)
    {
        try
        {
            await ledger.RecordAsync(new AiccLedgerEntry
            {
                Id = Guid.NewGuid().ToString("N"),
                AgentId = AiccAgentTypes.WritingGenerator,
                Kind = "ocr",
                Provider = provider.Length <= 64 ? provider : provider[..64],
                InputUnits = pages,
                LatencyMs = (int)Math.Min(int.MaxValue, clock.ElapsedMilliseconds),
                Status = status,
                ErrorCode = errorCode is null ? null : (errorCode.Length <= 64 ? errorCode : errorCode[..64]),
                EstimatedCostUsd = status == "ok" ? pages * (decimal)Tunables.AiccWrLetterReadEstimatedUsdPerPage.Value : 0m,
                ActorId = actor.Id,
                CreatedAt = DateTimeOffset.UtcNow,
            }, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The letter page read could not be written to the Command Centre ledger.");
        }
    }

    private static string CleanMarkdown(string? markdown)
    {
        var lines = (markdown ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')
            .Where(l => !MarkdownImage.IsMatch(l))
            .Select(l => l.TrimEnd());
        return AiccKbDocumentImporter.NormaliseText(string.Join('\n', lines)).Trim();
    }

    private static string TidyBlankLines(string text)
        => Regex.Replace((text ?? string.Empty).Trim(), @"\n{3,}", "\n\n", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static string Clip(string text) => text.Length <= AiccWrCaseNoteParser.MaxTextChars ? text : text[..AiccWrCaseNoteParser.MaxTextChars];

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];

    private static string SafeFileName(string? fileName)
    {
        var name = Path.GetFileName((fileName ?? string.Empty).Trim());
        var sb = new StringBuilder();
        foreach (var ch in name) sb.Append(char.IsControl(ch) ? '_' : ch);
        var result = sb.ToString();
        return result.Length == 0 ? "upload" : result.Length <= 200 ? result : result[..200];
    }
}

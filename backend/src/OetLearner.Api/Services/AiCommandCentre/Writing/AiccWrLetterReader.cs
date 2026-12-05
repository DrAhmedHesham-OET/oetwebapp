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
using OetLearner.Api.Services.Writing;
using OetLearner.Api.Services.Writing.Paper;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

/// <summary>Why a page read ended the way it did. A read that kept no words is never reported as a successful read: it carries one of these reasons.</summary>
public static class AiccWrReadReasons
{
    public const string Ok = "ok";
    public const string TypedPage = "typed_page";
    public const string Blank = "blank";
    public const string AllPrinted = "all_text_excluded_as_printed";
    public const string Unreadable = "unreadable";
    public const string RotatedOrCropped = "rotated_or_cropped";
    public const string ProviderError = "provider_error";

    public static string Text(string reason) => reason switch
    {
        Ok => "The page was read.",
        TypedPage => "This is a typed or printed page, so its text was kept as the letter.",
        Blank => "No writing was found on this page: it looks blank.",
        AllPrinted => "Only printed answer-booklet text was found on this page, so nothing was kept. If the page holds the candidate's writing, retake the photo or type the page.",
        RotatedOrCropped => "The page looks rotated or cut off, so no text could be read. Turn it upright or retake the photo with the whole page in the picture, then read it again.",
        ProviderError => "The reader did not answer for this page. Try again, or type the page.",
        _ => "No text could be read on this page. Retake the photo in good light, flat and in focus, or type the page.",
    };
}

/// <summary>A place in a page's text where the reader could not read a word ([?]) or the writer struck text through ([crossed out: ...]).</summary>
public sealed record AiccWrUncertainSpan(int Line, int Start, int Length, string Text);

/// <summary>One page of one uploaded file. <c>Reason</c> is one of <see cref="AiccWrReadReasons"/>; <c>Kind</c> is typed | handwritten when the reader could tell;
/// <c>Sha256</c> and <c>Bytes</c> describe the uploaded file (the bytes themselves are never stored).</summary>
public sealed record AiccWrReadPage(
    int Page, string Text, string Source, string? Legibility, IReadOnlyList<string> Warnings,
    string Reason = AiccWrReadReasons.Ok, string ReasonText = "", int Words = 0, string? Kind = null,
    IReadOnlyList<AiccWrUncertainSpan>? Uncertain = null, string? Sha256 = null, long Bytes = 0,
    decimal EstimatedCostUsd = 0m, int ReaderCalls = 0, bool FallbackRan = false,
    bool FallbackAvailable = false, decimal FallbackEstimateUsd = 0m,
    // Free page checks of a handwritten page (AiccWrPageCompleteness) and the page number printed on the booklet page, when the reader saw one (5 Dec 2026, W-05).
    IReadOnlyList<string>? Completeness = null, int? PrintedPage = null);

public sealed record AiccWrSplitView(string TaskText, IReadOnlyList<string> NoteLines);

/// <summary>One uploaded file, read. A photo is one page and a PDF one entry per page; <c>Text</c> is the pages joined in order after printed answer-booklet
/// lines were removed. A case-notes file also comes back split into the writing task and the note lines. <c>Reason</c> is the file's outcome: a file whose pages kept
/// no words carries the first page's reason, never "ok".</summary>
public sealed record AiccWrReadFile(
    string FileName, string Format, string Kind, IReadOnlyList<AiccWrReadPage> Pages, string Text, IReadOnlyList<AiccWrImportRemoved> RemovedBookletLines,
    IReadOnlyList<string> Warnings, IReadOnlyList<string> InjectionSignals, AiccWrSplitView? Split,
    string Reason = AiccWrReadReasons.Ok, string ReasonText = "", int Words = 0, string? Sha256 = null, long Bytes = 0,
    decimal EstimatedCostUsd = 0m, bool FallbackAvailable = false, decimal FallbackEstimateUsd = 0m, string? DraftId = null);

/// <summary>Reads the files an owner uploads for a letter test: photos (JPG, PNG, WEBP, HEIC), PDF, Word and text. Validation is this workflow's own (by the
/// real bytes, never by the Knowledge centre's file-type list), and the file text is untrusted data: it is never obeyed. A handwriting photo is read once, page by page; printed
/// answer-booklet lines are removed by provenance before anything is assessed, and a typed page is kept as typed text. Every paid read passes the Command Centre's spend guard
/// (the model-review switch, the Writing paid-calls switch and the dollar limits) and writes one ledger entry. Nothing is stored except an audit entry (file hash and size,
/// never the bytes).</summary>
public interface IAiccWrLetterReader
{
    /// <param name="allowFallback">The administrator chose "Try the second reader": the page goes straight to the second reader (one more paid read).</param>
    /// <param name="draftId">The assessment draft this page belongs to (made in the browser), written to the ledger as the correlation id.</param>
    Task<AiccWrReadFile> ReadAsync(
        string fileName, string contentType, ReadOnlyMemory<byte> bytes, string kind, bool paperScan, AiccActor actor, CancellationToken ct,
        bool allowFallback = false, string? draftId = null);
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

    /// <summary>The operation name of a page read in the Command Centre ledger detail.</summary>
    public const string LedgerOperation = "page_read";

    /// <summary>The file types the uploader accepts, as extensions without the dot.</summary>
    public static readonly IReadOnlyList<string> Formats = ["jpg", "jpeg", "png", "heic", "heif", "webp", "pdf", "docx", "txt"];

    private static readonly Regex MarkdownImage = new(@"^\s*!\[[^\]]*\]\([^)]*\)\s*$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex DraftIdShape = new(@"^[A-Za-z0-9_-]{8,64}$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private sealed record Sniffed(string Format, string Mime);

    /// <summary>What one reader made of one photo. A null read (not this record) means the reader did not answer at all.</summary>
    private sealed record PageRead(
        string Text, string Source, string? Legibility, string Reason, string? PageKind, int Calls, List<string> Warnings, List<AiccWrImportRemoved> Removed,
        IReadOnlyList<string>? Completeness = null, int? PrintedPage = null);

    // One file is read per request (the service is scoped), so the correlation id of that request is kept here for the ledger rows.
    private string? _draftId;

    /// <summary>A draft id is made in the browser, so only a plain token is accepted; anything else is ignored.</summary>
    public static string? CleanDraftId(string? draftId)
    {
        var value = (draftId ?? string.Empty).Trim();
        try
        {
            return value.Length > 0 && DraftIdShape.IsMatch(value) ? value : null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    public async Task<AiccWrReadFile> ReadAsync(
        string fileName, string contentType, ReadOnlyMemory<byte> bytes, string kind, bool paperScan, AiccActor actor, CancellationToken ct,
        bool allowFallback = false, string? draftId = null)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Reading a letter needs the Content Editor role.");
        kind = string.Equals(kind, KindNotes, StringComparison.OrdinalIgnoreCase) ? KindNotes : KindLetter;
        _draftId = CleanDraftId(draftId);
        var safeName = SafeFileName(fileName);
        if (bytes.Length == 0) throw ApiException.Validation("aicc_letter_empty", "The file is empty.");
        var maxMb = Tunables.AiccWrLetterMaxFileMb.Value;
        if (bytes.Length > (long)maxMb * 1024 * 1024)
            throw ApiException.Validation("aicc_letter_too_large", $"The file is {bytes.Length / (1024 * 1024.0):0.#} MB; the limit is {maxMb} MB (Tunables: Largest single letter or case-note file).");

        var extension = Path.GetExtension(safeName).TrimStart('.').ToLowerInvariant();
        var sniffed = Sniff(bytes.Span, extension);
        var sha256 = Convert.ToHexString(SHA256.HashData(bytes.Span));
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
                pages = [await ReadImageAsync(bytes.ToArray(), sniffed.Mime, kind, actor, removed, warnings, allowFallback, ct)];
                break;
        }

        // Printed answer-booklet lines never count as the candidate's writing. A photo of a handwritten answer is always a booklet scan;
        // other letter files are filtered only when the owner says so (paperScan).
        var filterBooklet = kind == KindLetter && (paperScan || sniffed.Format == "image" || pages.Any(p => p.Source == "ocr"));
        var finished = new List<AiccWrReadPage>();
        foreach (var page in pages)
        {
            var text = page.Text;
            var hadWords = CountWords(text) > 0;
            if (filterBooklet && page.Source != "vision")
            {
                var stripped = WritingPaperBookletFilter.Strip(text);
                text = stripped.Text;
                removed.AddRange(stripped.Removed.Select(r => new AiccWrImportRemoved(r.Line, r.Family, r.Reason)));
                foreach (var s in stripped.Suspicious) warnings.Add($"Kept a booklet-like line because it may be handwritten; check it: {Clip(s, 120)}");
            }

            text = TidyBlankLines(text);
            var words = CountWords(text);
            // A page that kept no words is a failed read with a reason, never a successful read of nothing.
            var reason = page.Reason;
            if (words == 0 && (reason == AiccWrReadReasons.Ok || reason == AiccWrReadReasons.TypedPage))
            {
                reason = hadWords ? AiccWrReadReasons.AllPrinted
                    : page.Source is "text" or "docx" or "pdf_text" ? AiccWrReadReasons.Blank
                    : AiccWrReadReasons.Unreadable;
            }

            finished.Add(page with
            {
                Text = text, Words = words, Reason = reason, ReasonText = AiccWrReadReasons.Text(reason),
                Uncertain = UncertainSpans(text), Sha256 = sha256, Bytes = bytes.Length,
            });
        }

        var joined = string.Join("\n\n", finished.Select(p => p.Text).Where(t => t.Length > 0));
        var totalWords = finished.Sum(p => p.Words);
        var failedPage = finished.FirstOrDefault(p => p.Words == 0);
        var fileReason = totalWords > 0
            ? (finished.All(p => p.Reason == AiccWrReadReasons.TypedPage) ? AiccWrReadReasons.TypedPage : AiccWrReadReasons.Ok)
            : failedPage?.Reason ?? AiccWrReadReasons.Unreadable;
        signals.AddRange(AiccWrInjectionSignals.Scan(joined));
        if (totalWords == 0) warnings.Add(AiccWrReadReasons.Text(fileReason));
        if (signals.Count > 0) warnings.Add("Some wording looks like an instruction. It is treated as the document's text, never obeyed.");

        AiccWrSplitView? split = null;
        if (kind == KindNotes)
        {
            var s = AiccWrCaseNoteSplitter.Split(joined);
            warnings.AddRange(s.Warnings);
            split = new AiccWrSplitView(s.TaskText, s.NoteLines);
        }

        var offer = finished.FirstOrDefault(p => p.FallbackAvailable);
        var result = new AiccWrReadFile(
            safeName, sniffed.Format, kind, finished, joined, removed, warnings.Distinct().ToList(), signals.Distinct().ToList(), split,
            Reason: fileReason, ReasonText: AiccWrReadReasons.Text(fileReason), Words: totalWords, Sha256: sha256, Bytes: bytes.Length,
            EstimatedCostUsd: finished.Sum(p => p.EstimatedCostUsd), FallbackAvailable: totalWords == 0 && offer is not null,
            FallbackEstimateUsd: totalWords == 0 && offer is not null ? offer.FallbackEstimateUsd : 0m, DraftId: _draftId);

        await tx.RunAsync(async () =>
        {
            await audit.AppendAsync(actor, "writing.letter_file_read", "letter_read", Guid.NewGuid().ToString("N"), null,
                new
                {
                    fileName = safeName, format = sniffed.Format, kind, bytes = bytes.Length, sha256,
                    pages = finished.Count, characters = joined.Length, words = totalWords, reason = fileReason,
                    sources = finished.Select(p => p.Source).Distinct().ToArray(), removedBookletLines = removed.Count,
                    injectionSignals = result.InjectionSignals.Count, secondReader = allowFallback, draftId = _draftId,
                }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return result;
    }

    /// <summary>Where a page's text holds a mark of doubt: an unread word ([?]) or struck-through text ([crossed out: ...]).</summary>
    internal static IReadOnlyList<AiccWrUncertainSpan> UncertainSpans(string text)
    {
        var spans = new List<AiccWrUncertainSpan>();
        var line = 1;
        var counted = 0;
        foreach (var (start, length) in WritingTranscriptMarks.Find(text))
        {
            for (; counted < start; counted++)
            {
                if (text[counted] == '\n') line++;
            }

            spans.Add(new AiccWrUncertainSpan(line, start, length, text.Substring(start, length)));
        }

        return spans;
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
        await EnsureCanSpendAsync(ct, Math.Clamp(textPages.Count, 1, maxPages));
        // A-01 (owner brief 5 Dec 2026): the page reader is paid only from verified API credit or with the owner's authorisation.
        await ledger.EnsureFundedAsync("mistral-ocr", ct);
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
                await RecordAsync("mistral-ocr", 0, 0, "error", "timeout", clock, actor, "ocr", false, "The reader did not answer within the time limit.");
                throw TimedOut();
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not ApiException)
            {
                await RecordAsync("mistral-ocr", 0, 0, "error", ex.GetType().Name, clock, actor, "ocr", false, "The read failed (" + ex.GetType().Name + ").");
                logger.LogWarning(ex, "Scanned letter PDF read failed.");
                throw ApiException.ServiceUnavailable("aicc_letter_read_failed", "The scanned PDF could not be read right now. Try again, or upload photos of the pages instead.", retryable: true);
            }
        }

        var list = read.Pages.Select(CleanMarkdown).ToList();
        if (list.Count == 0 && !string.IsNullOrWhiteSpace(read.Markdown)) list = [CleanMarkdown(read.Markdown)];
        // A read that found no words anywhere is recorded as failed with its reason; the provider still answered, so it is still costed.
        var anyWords = list.Any(t => CountWords(t) > 0);
        await RecordAsync("mistral-ocr", read.PagesProcessed, 0, anyWords ? "ok" : "failed", anyWords ? null : AiccWrReadReasons.Unreadable, clock, actor, "ocr", false,
            anyWords ? null : AiccWrReadReasons.Text(AiccWrReadReasons.Unreadable));
        if (list.Count > maxPages) warnings.Add($"The PDF has {list.Count} pages; only the first {maxPages} were kept (Tunables: Most pages in one uploaded letter).");
        warnings.Add("The PDF has no text layer, so it was read by OCR. OCR can misread handwriting: compare the text with the original.");
        var rate = (decimal)Tunables.AiccWrLetterReadEstimatedUsdPerPage.Value;
        return list.Take(maxPages).Select((t, i) => new AiccWrReadPage(i + 1, Clip(t), "ocr", null, [], EstimatedCostUsd: rate, ReaderCalls: 1)).ToList();
    }

    private async Task<AiccWrReadPage> ReadImageAsync(
        byte[] bytes, string mime, string kind, AiccActor actor, List<AiccWrImportRemoved> removed, List<string> warnings, bool allowFallback, CancellationToken ct)
    {
        await EnsureCanSpendAsync(ct);
        var visionReady = await vision.IsConfiguredAsync(ct);
        var heic = mime == "image/heic";
        // Handwriting is read first by the vision reader, which labels every line handwritten or printed. A printed case-notes photo is read by OCR first.
        var visionFirst = visionReady && (kind == KindLetter || heic);
        if (heic && !visionReady)
            throw ApiException.Validation("aicc_letter_heic_unreadable",
                "This HEIC photo can only be read by the handwriting reader, which is not set up (see the readiness checklist). Save the photo as JPG and upload it again.");

        // The second reader of this page: OCR after the handwriting reader (OCR cannot open HEIC), the handwriting reader after OCR.
        var secondExists = visionFirst ? !heic : visionReady;
        // No silent second paid read (owner cost brief, 2 Dec 2026): unless the tunable says otherwise, the second reader runs only when the administrator asks for it.
        var askFirst = Tunables.AiccWrReadFallbackRequiresConfirm.Value;
        // "Try the second reader" goes straight to that reader, so the first one is not paid for again.
        var secondOnly = allowFallback && secondExists;

        PageRead? first = null;
        if (!secondOnly) first = visionFirst ? await VisionAsync(bytes, mime, kind, actor, false, ct) : await OcrAsync(bytes, mime, kind, actor, false, ct);
        var firstEmpty = first is null || CountWords(first.Text) == 0;
        var ranSecond = secondOnly || (firstEmpty && secondExists && !askFirst);
        PageRead? second = null;
        if (ranSecond) second = visionFirst ? await OcrAsync(bytes, mime, kind, actor, true, ct) : await VisionAsync(bytes, mime, kind, actor, true, ct);

        var chosen = second is not null && CountWords(second.Text) > 0 ? second : first ?? second;
        var calls = (first?.Calls ?? 0) + (second?.Calls ?? 0);
        var cost = calls * (decimal)Tunables.AiccWrLetterReadEstimatedUsdPerPage.Value;
        var secondEstimate = (decimal)Tunables.AiccWrReadPageEstimateUsd.Value;
        if (chosen is null)
        {
            // No reader answered. The page comes back as failed with its reason (never as a read of nothing), so it can be retried, read by the second reader or typed.
            var triedVision = visionFirst != ranSecond;
            var canOffer = !ranSecond && secondExists;
            return new AiccWrReadPage(1, string.Empty, triedVision ? "vision" : "ocr", null, [],
                Reason: AiccWrReadReasons.ProviderError, ReaderCalls: calls, EstimatedCostUsd: cost, FallbackRan: ranSecond,
                FallbackAvailable: canOffer, FallbackEstimateUsd: canOffer ? secondEstimate : 0m);
        }

        warnings.AddRange(chosen.Warnings);
        removed.AddRange(chosen.Removed);
        var offer = CountWords(chosen.Text) == 0 && !ranSecond && secondExists;
        return new AiccWrReadPage(1, Clip(chosen.Text), chosen.Source, chosen.Legibility, chosen.Warnings,
            Reason: chosen.Reason, Kind: chosen.PageKind, ReaderCalls: calls, EstimatedCostUsd: cost, FallbackRan: ranSecond,
            FallbackAvailable: offer, FallbackEstimateUsd: offer ? secondEstimate : 0m,
            Completeness: chosen.Completeness is { Count: > 0 } ? chosen.Completeness : null, PrintedPage: chosen.PrintedPage);
    }

    /// <summary>The vision read of one photo. For a handwritten letter only the handwritten lines are the text, and the printed ones are reported as removed. A page with
    /// no handwriting at all is a typed page: its lines are kept.</summary>
    private async Task<PageRead?> VisionAsync(byte[] bytes, string mime, string kind, AiccActor actor, bool secondReader, CancellationToken ct)
    {
        // A-01: refused before anything is sent (and never swapped for the other reader) when this provider's funding is not verified.
        await ledger.EnsureFundedAsync(vision.ProviderCode, ct);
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
                await RecordAsync(vision.ProviderCode, 0, 0, "error", "timeout", clock, actor, "vision", secondReader, "The reader did not answer within the time limit.");
                throw TimedOut();
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not ApiException)
            {
                await RecordAsync(vision.ProviderCode, 0, 0, "error", ex.GetType().Name, clock, actor, "vision", secondReader, "The read failed (" + ex.GetType().Name + ").");
                logger.LogWarning(ex, "Letter photo vision read failed.");
                return null;
            }
        }

        if (read is null)
        {
            await RecordAsync(vision.ProviderCode, 0, 0, "error", "no_read", clock, actor, "vision", secondReader, "The reader returned nothing for this page.");
            return null;
        }

        var pageWarnings = new List<string>();
        var pageRemoved = new List<AiccWrImportRemoved>();
        var lines = read.Lines ?? [];
        var reason = AiccWrReadReasons.Ok;
        string? pageKind = null;
        string text;
        if (kind == KindLetter)
        {
            var printed = lines.Where(l => l.Origin == "printed").ToList();
            var handwritten = lines.Count(l => l.Origin == "handwritten");
            if (printed.Count > 0 && handwritten == 0)
            {
                // The typed-letter fix (owner audit, 2 Dec 2026). The reader labels every typed line "printed" and builds its text from the other lines only, so a typed
                // letter came back as an empty text and was shown as "Read: 0 words". A page with no handwriting at all is a typed page: every line is kept, and only
                // known answer-booklet lines are taken out. A page the reader itself calls blank stays empty.
                if (read.Page is { Kind: "blank" })
                {
                    text = string.Empty;
                    reason = AiccWrReadReasons.Blank;
                    foreach (var line in printed) pageRemoved.Add(new AiccWrImportRemoved(line.Text, "printed", WritingPaperBookletFilter.ReasonPrintedByRead));
                }
                else
                {
                    var stripped = WritingPaperBookletFilter.Strip(JoinTypedLines(lines));
                    text = stripped.Text;
                    pageRemoved.AddRange(stripped.Removed.Select(r => new AiccWrImportRemoved(r.Line, r.Family, r.Reason)));
                    if (CountWords(text) > 0)
                    {
                        reason = AiccWrReadReasons.TypedPage;
                        pageKind = "typed";
                        pageWarnings.Add(read.Page is { Kind: "case_notes" }
                            ? "This page is typed or printed and looks like case notes, not a letter. Its text was kept: check it is the candidate's letter."
                            : "This page is typed or printed, so its text was kept as the letter. Check it against the page.");
                    }
                    else
                    {
                        reason = EmptyReason(read.Page, printedOnly: true);
                    }
                }
            }
            else
            {
                text = read.Text;
                pageKind = "handwritten";
                foreach (var line in printed) pageRemoved.Add(new AiccWrImportRemoved(line.Text, "printed", WritingPaperBookletFilter.ReasonPrintedByRead));
                var leftOut = printed.Sum(l => CountWords(l.Text));
                if (leftOut > CountWords(text))
                    pageWarnings.Add($"{printed.Count} printed line(s) ({leftOut} words) were left out as printed text and are listed below. If part of the letter is typed, type or paste that part.");
            }
        }
        else
        {
            text = lines.Count > 0 ? string.Join('\n', lines.Select(l => l.Text)) : read.Text;
        }

        var words = CountWords(text);
        if (words == 0 && reason == AiccWrReadReasons.Ok) reason = EmptyReason(read.Page, printedOnly: false);
        // Extra reader calls for the same page are retries, not extra pages. A read that kept no words is recorded as failed with its reason.
        await RecordAsync(vision.ProviderCode, 1, Math.Max(0, read.Calls - 1), words > 0 ? "ok" : "failed", words > 0 ? null : reason, clock, actor, "vision", secondReader,
            words > 0 ? null : AiccWrReadReasons.Text(reason));

        if (!read.Complete) pageWarnings.Add("The reader stopped before the end of the page, so the last lines may be missing. Read this page again.");
        if (read.Page is { } info)
        {
            if (!info.Readable) pageWarnings.Add("The page is hard to read. Retake the photo in better light, flat and in focus.");
            foreach (var issue in info.Issues.Take(3)) pageWarnings.Add(issue);
        }

        var legibility = read.Page is null ? null : read.Page.Readable ? (read.Complete ? "good" : "fair") : "poor";
        // Free checks of a handwritten letter page from the line positions the reader returned: a large gap or a wide line read as a word or two.
        var completeness = kind == KindLetter && pageKind == "handwritten" ? AiccWrPageCompleteness.ForLines(lines) : null;
        return new PageRead(text, "vision", legibility, reason, pageKind, Math.Max(1, read.Calls), pageWarnings, pageRemoved,
            completeness, WritingPaperSourceCheck.PrintedPageIndex(read.Page?.PrintedPageNumber));
    }

    /// <summary>Why a page the reader answered for kept no words, from what the reader said about the page.</summary>
    private static string EmptyReason(PaperPageInfo? info, bool printedOnly)
    {
        if (info is not null)
        {
            if (info.Kind == "blank") return AiccWrReadReasons.Blank;
            if (info.Issues.Any(i => i.Contains("rotat", StringComparison.Ordinal) || i.Contains("cut", StringComparison.Ordinal) || i.Contains("partial", StringComparison.Ordinal)))
                return AiccWrReadReasons.RotatedOrCropped;
            if (!info.Readable) return AiccWrReadReasons.Unreadable;
        }

        return printedOnly ? AiccWrReadReasons.AllPrinted : AiccWrReadReasons.Unreadable;
    }

    /// <summary>Every line of a typed page in reading order. The reader marks paragraph breaks for handwriting only, so on a typed page a gap clearly larger than the
    /// page's usual gap between two lines is read as a blank line.</summary>
    private static string JoinTypedLines(IReadOnlyList<PaperReadLine> lines)
    {
        // shortcut: paragraph breaks come from the line boxes (a gap above 1.8 times the page's median gap and above half a line's height); a page whose lines carry no
        // boxes keeps single line breaks. Upgrade to a layout-aware reader if typed letters lose their paragraphs.
        var gaps = new List<int>();
        for (var i = 1; i < lines.Count; i++)
        {
            if (lines[i - 1].Box is { Length: 4 } above && lines[i].Box is { Length: 4 } below) gaps.Add(below[0] - above[2]);
        }

        gaps.Sort();
        var median = gaps.Count == 0 ? 0 : gaps[gaps.Count / 2];
        var sb = new StringBuilder();
        for (var i = 0; i < lines.Count; i++)
        {
            if (i > 0)
            {
                var paragraph = lines[i].NewParagraph;
                if (!paragraph && lines[i - 1].Box is { Length: 4 } above && lines[i].Box is { Length: 4 } below)
                {
                    var gap = below[0] - above[2];
                    var height = Math.Max(1, above[2] - above[0]);
                    paragraph = gap * 2 > height && gap * 10 > Math.Max(1, median) * 18;
                }

                sb.Append(paragraph ? "\n\n" : "\n");
            }

            sb.Append(lines[i].Text);
        }

        return sb.ToString();
    }

    private async Task<PageRead?> OcrAsync(byte[] bytes, string mime, string kind, AiccActor actor, bool secondReader, CancellationToken ct)
    {
        await ledger.EnsureFundedAsync("mistral-ocr", ct);
        var feature = kind == KindLetter ? AiFeatureCodes.OcrWritingHandwriting : AiFeatureCodes.OcrContentPdfFallback;
        var clock = Stopwatch.StartNew();
        using var cts = TimeLimited(ct);
        try
        {
            var markdown = await ocr.OcrToMarkdownAsync(bytes, mime, feature, actor.Id, cts.Token);
            var text = string.IsNullOrWhiteSpace(markdown) ? string.Empty : CleanMarkdown(markdown);
            // A letter photo's booklet lines are taken out afterwards (ReadAsync); the outcome written to the ledger already allows for that.
            var words = CountWords(kind == KindLetter ? WritingPaperBookletFilter.Strip(text).Text : text);
            await RecordAsync("mistral-ocr", 1, 0, words > 0 ? "ok" : "failed", words > 0 ? null : AiccWrReadReasons.Unreadable, clock, actor, "ocr", secondReader,
                words > 0 ? null : AiccWrReadReasons.Text(AiccWrReadReasons.Unreadable));
            var pageWarnings = new List<string> { "Read by OCR, which can misread handwriting. Compare the text with the photo before you assess it." };
            return new PageRead(text, "ocr", null, AiccWrReadReasons.Ok, null, 1, pageWarnings, new List<AiccWrImportRemoved>());
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            await RecordAsync("mistral-ocr", 0, 0, "error", "timeout", clock, actor, "ocr", secondReader, "The reader did not answer within the time limit.");
            throw TimedOut();
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not ApiException)
        {
            await RecordAsync("mistral-ocr", 0, 0, "error", ex.GetType().Name, clock, actor, "ocr", secondReader, "The read failed (" + ex.GetType().Name + ").");
            logger.LogWarning(ex, "Letter photo OCR failed.");
            return null;
        }
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    /// <summary>A paid read is part of assessing a letter, so it follows the review rules: the model-review switch, the Writing paid-calls switch and room under the
    /// dollar limits for one more page read. The refusal names the control to change.</summary>
    private Task EnsureCanSpendAsync(CancellationToken ct, int pages = 1)
        => guard.EnsureCanSpendAsync(AiccSkills.Writing, AiccPurposes.Review, (decimal)Tunables.AiccWrReadPageEstimateUsd.Value * pages, ct);

    private static CancellationTokenSource TimeLimited(CancellationToken ct)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(Tunables.AiccWrLetterReadTimeoutSeconds.Value));
        return cts;
    }

    private static ApiException TimedOut()
        => ApiException.ServiceUnavailable("aicc_letter_read_timeout",
            $"Reading this page took longer than {Tunables.AiccWrLetterReadTimeoutSeconds.Value} seconds. Try this page again.", retryable: true);

    /// <summary>One ledger row per reader call group for one page. <paramref name="tier"/> is the reader that ran (vision | ocr), <paramref name="secondReader"/> says it ran
    /// as the second reader of the page, <paramref name="retries"/> counts extra calls for the same page, and the correlation id is the assessment draft the page belongs to.</summary>
    private async Task RecordAsync(
        string provider, int pages, int retries, string status, string? errorCode, Stopwatch clock, AiccActor actor, string tier, bool secondReader, string? failureReason)
    {
        try
        {
            var finished = DateTimeOffset.UtcNow;
            var latency = (int)Math.Min(int.MaxValue, clock.ElapsedMilliseconds);
            var extra = Math.Max(0, retries);
            await ledger.RecordAsync(new AiccLedgerEntry
            {
                Id = Guid.NewGuid().ToString("N"),
                AgentId = AiccAgentTypes.WritingGenerator,
                Kind = "ocr",
                Provider = provider.Length <= 64 ? provider : provider[..64],
                InputUnits = pages,
                Retries = extra,
                LatencyMs = latency,
                Status = status,
                ErrorCode = errorCode is null ? null : (errorCode.Length <= 64 ? errorCode : errorCode[..64]),
                // A read the provider answered is paid even when it kept no words; only a call that never answered is recorded at zero.
                EstimatedCostUsd = status == "error" ? 0m : (pages + extra) * (decimal)Tunables.AiccWrLetterReadEstimatedUsdPerPage.Value,
                ActorId = actor.Id,
                CreatedAt = finished,
                DetailJson = new AiccLedgerDetail(
                    Operation: LedgerOperation, Role: tier, OcrPages: pages, StartedAt: finished.AddMilliseconds(-latency), FinishedAt: finished,
                    Outcome: status, FailureReason: failureReason, FallbackServed: secondReader, CorrelationId: _draftId).ToJson(),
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

    private static int CountWords(string? text) => (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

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

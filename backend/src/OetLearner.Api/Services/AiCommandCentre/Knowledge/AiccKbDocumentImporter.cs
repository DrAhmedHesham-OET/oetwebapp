using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Knowledge;

/// <summary>
/// Turns an uploaded PDF, Word (.docx) or plain-text file into UNTRUSTED TEXT for the Knowledge centre (spec section 10, F09). The result is data:
/// it is never obeyed, never placed in a system prompt, and any instruction-like content is reported as signals. Word files are read with the
/// framework's zip and XML readers (no new packages, DTDs prohibited). PDFs use the existing PdfPig text layer; a scanned PDF is reported as unread
/// and no paid OCR is called unless the 'Allow paid OCR for scanned knowledge PDFs' tunable is on, the Command Centre's spend guard allows it (paid
/// generation switch and the daily dollar limit) and the call is written to the Command Centre ledger.
/// </summary>
public sealed class AiccKbDocumentImporter(
    PdfPigPdfTextExtractor pdf, IPdfTextExtractor textExtractor, IAiccSpendGuard spendGuard, IAiccLedgerService ledger, ILogger<AiccKbDocumentImporter> logger) : IAiccDocumentImporter
{
    /// <summary>The guard only treats the Writing skill specially (the $0 Writing rule). A knowledge import is not Writing content, so it uses its own name.</summary>
    private const string SpendSkill = "knowledge";


    public async Task<AiccExtractedText> ExtractAsync(string fileName, string contentType, ReadOnlyMemory<byte> bytes, CancellationToken ct)
    {
        var maxBytes = (long)Tunables.AiccKbMaxUploadMegabytes.Value * 1024 * 1024;
        if (bytes.Length == 0) throw ApiException.Validation("aicc_kb_file_empty", "The file is empty.");
        if (bytes.Length > maxBytes)
            throw ApiException.Validation("aicc_kb_file_too_large", $"The file is {bytes.Length / (1024 * 1024.0):0.#} MB; the limit is {Tunables.AiccKbMaxUploadMegabytes.Value} MB (Tunables: Largest knowledge upload).");

        var extension = Path.GetExtension(fileName ?? "").TrimStart('.').ToLowerInvariant();
        var allowed = Tunables.AiccKbAllowedExtensions.Value.Select(x => x.Trim().TrimStart('.').ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        if (extension.Length == 0 || !allowed.Contains(extension))
            throw ApiException.Validation("aicc_kb_type_not_allowed",
                $"Files of type '{(extension.Length == 0 ? "(none)" : extension)}' are not accepted. Allowed: {string.Join(", ", allowed.Order())} (Tunables: File types the Knowledge centre accepts).");

        var format = DetectFormat(extension, bytes.Span);
        var options = new AiccKbScanOptions(Tunables.AiccKbInjectionBase64MinChars.Value);

        switch (format)
        {
            case "text":
                return ExtractPlainText(bytes.Span, options);
            case "docx":
                return ExtractDocx(bytes, Tunables.AiccKbDocxMaxXmlMegabytes.Value * 1024 * 1024, options, Tunables.AiccKbMaxTextChars.Value);
            default:
                return await ExtractPdfAsync(bytes, options, ct);
        }
    }

    /// <summary>The real type of the file from its first bytes. An extension that disagrees with the bytes is refused: a renamed file is not trusted.</summary>
    public static string DetectFormat(string extension, ReadOnlySpan<byte> head)
    {
        var isPdf = head.Length >= 5 && head[0] == (byte)'%' && head[1] == (byte)'P' && head[2] == (byte)'D' && head[3] == (byte)'F' && head[4] == (byte)'-';
        var isZip = head.Length >= 4 && head[0] == (byte)'P' && head[1] == (byte)'K' && head[2] == 3 && head[3] == 4;
        switch (extension)
        {
            case "pdf":
                if (!isPdf) throw ApiException.Validation("aicc_kb_type_mismatch", "The file is named .pdf but is not a PDF.");
                return "pdf";
            case "docx":
                if (!isZip) throw ApiException.Validation("aicc_kb_type_mismatch", "The file is named .docx but is not a Word document.");
                return "docx";
            case "txt":
            case "md":
            case "text":
                if (isPdf || isZip) throw ApiException.Validation("aicc_kb_type_mismatch", "The file is named as text but is a PDF or an archive.");
                return "text";
            default:
                throw ApiException.Validation("aicc_kb_type_not_supported", $"'.{extension}' files cannot be read. Supported types: pdf, docx, txt, md.");
        }
    }

    // ── Plain text ──────────────────────────────────────────────────────────

    public static AiccExtractedText ExtractPlainText(ReadOnlySpan<byte> bytes, AiccKbScanOptions? options = null)
    {
        var warnings = new List<string>();
        var decoded = DecodeText(bytes, warnings);
        var text = NormaliseText(decoded);
        var scan = AiccKbInjectionScanner.Scan(text, options);
        return new AiccExtractedText(text, "text", warnings, scan.Describe());
    }

    /// <summary>UTF-8, UTF-16 with a byte-order mark, or UTF-8 with replacement for bad bytes (which is reported). A file with NUL bytes is binary, not text.</summary>
    private static string DecodeText(ReadOnlySpan<byte> bytes, List<string> warnings)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes[2..]);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(bytes[2..]);
        if (bytes.IndexOf((byte)0) >= 0)
            throw ApiException.Validation("aicc_kb_binary_text", "The file contains binary data, so it is not a text file.");
        var text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false).GetString(bytes);
        if (text.Contains('\uFFFD')) warnings.Add("Some bytes were not valid UTF-8 and were replaced. Check the text against the original.");
        return text;
    }

    /// <summary>Strips a leading byte-order mark and control characters (everything except tab and line breaks) and makes line endings uniform. A
    /// surrogate half with no partner (it cannot be written as valid JSON, so it would make saving the text fail) is replaced with the Unicode
    /// replacement character. It does not touch zero-width or bidirectional characters: those are signals for the reviewer, never silently removed.</summary>
    public static string NormaliseText(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (i == 0 && c == '\uFEFF') continue;
            if (c == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n') continue;
                sb.Append('\n');
                continue;
            }

            if (char.IsHighSurrogate(c))
            {
                if (i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    sb.Append(c).Append(text[i + 1]);
                    i++;
                }
                else
                {
                    sb.Append('\uFFFD');
                }

                continue;
            }

            if (char.IsLowSurrogate(c))
            {
                sb.Append('\uFFFD');
                continue;
            }

            if (char.IsControl(c) && c is not ('\t' or '\n')) continue;
            sb.Append(c);
        }

        return sb.ToString().TrimEnd();
    }

    // ── Word (.docx) ────────────────────────────────────────────────────────

    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    /// <summary>Content nested deeper than this (table in a table in a content control ...) is not read and is reported. Real documents stay far below it.</summary>
    private const int MaxBlockDepth = 24;

    private sealed class DocxState(long maxChars)
    {
        public int HiddenRuns;
        public int Images;
        public bool TooDeep;
        private long _chars;

        /// <summary>Counts the text of one paragraph (and one for its line break) the moment it is read, once. Stopping here ends the walk before a
        /// huge or hostile document has been turned into text, instead of after.</summary>
        public void Charge(int characters)
        {
            _chars += characters + 1L;
            if (_chars > maxChars)
                throw ApiException.Validation("aicc_kb_text_too_long",
                    $"The text of the Word document is longer than {maxChars:N0} characters (Tunables: Longest knowledge text). Split the document.");
        }
    }

    public static AiccExtractedText ExtractDocx(byte[] bytes, int maxXmlBytes, AiccKbScanOptions? options = null, int maxChars = int.MaxValue)
        => ExtractDocx((ReadOnlyMemory<byte>)bytes, maxXmlBytes, options, maxChars);

    public static AiccExtractedText ExtractDocx(ReadOnlyMemory<byte> bytes, int maxXmlBytes, AiccKbScanOptions? options = null, int maxChars = int.MaxValue)
    {
        XDocument doc;
        try
        {
            using var zip = new ZipArchive(AsStream(bytes), ZipArchiveMode.Read);
            var entry = zip.GetEntry("word/document.xml")
                        ?? throw ApiException.Validation("aicc_kb_docx_invalid", "The file is not a Word document (it has no word/document.xml).");
            if (entry.Length > maxXmlBytes)
                throw ApiException.Validation("aicc_kb_docx_too_large", "The text part of the Word document is larger than the allowed size (Tunables: Largest Word document body).");
            using var stream = entry.Open();
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = maxXmlBytes };
            using var reader = XmlReader.Create(stream, settings);
            doc = XDocument.Load(reader);
        }
        catch (InvalidDataException)
        {
            throw ApiException.Validation("aicc_kb_docx_invalid", "The file is not a readable Word document.");
        }
        catch (XmlException)
        {
            throw ApiException.Validation("aicc_kb_docx_invalid", "The Word document's text part could not be read.");
        }

        var body = doc.Root?.Element(W + "body")
                   ?? throw ApiException.Validation("aicc_kb_docx_invalid", "The Word document has no body.");
        var state = new DocxState(maxChars);
        var lines = new List<string>();
        CollectBlocks(body.Elements(), lines, state, 0);

        var warnings = new List<string>();
        var text = NormaliseText(string.Join("\n", lines));
        var signals = AiccKbInjectionScanner.Scan(text, options).Describe().ToList();
        if (state.HiddenRuns > 0)
        {
            signals.Add($"hidden_text (high): {state.HiddenRuns} run(s) of text are formatted as hidden in the Word document. They are included below so you can read them.");
            warnings.Add($"{state.HiddenRuns} hidden-text run(s) were found in the Word document.");
        }

        if (state.Images > 0) warnings.Add($"{state.Images} embedded picture(s) were not read (no OCR was run on them).");
        if (state.TooDeep) warnings.Add($"Content nested more than {MaxBlockDepth} levels deep was not read.");
        return new AiccExtractedText(text, "docx", warnings, signals);
    }

    /// <summary>One pass over a block level: every paragraph, table row and content control is visited exactly once and every paragraph's text is read
    /// once (text boxes are read as their own lines after the paragraph that holds them), so the work is linear in the size of the document and the
    /// nesting is bounded.</summary>
    private static void CollectBlocks(IEnumerable<XElement> blocks, List<string> sink, DocxState state, int depth)
    {
        if (depth > MaxBlockDepth)
        {
            state.TooDeep = true;
            return;
        }

        foreach (var el in blocks)
        {
            if (el.Name == W + "p")
            {
                var textBoxes = new List<XElement>();
                sink.Add(ParagraphText(el, state, textBoxes));
                foreach (var textBox in textBoxes) CollectBlocks(textBox.Elements(), sink, state, depth + 1);
            }
            else if (el.Name == W + "tbl")
            {
                foreach (var row in el.Elements(W + "tr"))
                {
                    var cells = new List<string>();
                    foreach (var tc in row.Elements(W + "tc"))
                    {
                        var cellLines = new List<string>();
                        CollectBlocks(tc.Elements(), cellLines, state, depth + 1);
                        cells.Add(string.Join(" ", cellLines.Where(t => t.Length > 0)));
                    }

                    state.Charge(0);
                    sink.Add(string.Join("\t", cells));
                }
            }
            else if (el.Name == W + "sdt")
            {
                var content = el.Element(W + "sdtContent");
                if (content is not null) CollectBlocks(content.Elements(), sink, state, depth + 1);
            }
        }
    }

    /// <summary>The text of one paragraph. A nested paragraph or text box is NOT read here (it is returned in <paramref name="textBoxes"/> and read once by
    /// the caller), and the legacy fallback copy of a drawing is skipped because it repeats the same text.</summary>
    private static string ParagraphText(XElement paragraph, DocxState state, List<XElement> textBoxes)
    {
        var sb = new StringBuilder();
        var stack = new Stack<XElement>();
        foreach (var child in paragraph.Elements().Reverse()) stack.Push(child);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            var name = node.Name;
            if (name == W + "txbxContent")
            {
                textBoxes.Add(node);
                continue;
            }

            if (name == W + "p" || name == Mc + "Fallback") continue;

            if (name == W + "t")
            {
                sb.Append(node.Value);
                var run = node.Parent;
                if (run is not null && run.Name == W + "r")
                {
                    var props = run.Element(W + "rPr");
                    if (props is not null && props.Element(W + "vanish") is not null) state.HiddenRuns++;
                }

                continue;
            }

            if (name == W + "tab")
            {
                sb.Append('\t');
                continue;
            }

            if (name == W + "br" || name == W + "cr")
            {
                sb.Append('\n');
                continue;
            }

            if (name == W + "drawing" || name == W + "pict") state.Images++;
            foreach (var child in node.Elements().Reverse()) stack.Push(child);
        }

        state.Charge(sb.Length);
        return sb.ToString();
    }

    // ── PDF ─────────────────────────────────────────────────────────────────

    /// <summary>A read-only stream over the uploaded bytes without copying them (a copy is made only when the memory is not array-backed).</summary>
    private static MemoryStream AsStream(ReadOnlyMemory<byte> bytes)
        => MemoryMarshal.TryGetArray(bytes, out var segment) && segment.Array is not null
            ? new MemoryStream(segment.Array, segment.Offset, segment.Count, writable: false)
            : new MemoryStream(bytes.ToArray(), writable: false);

    private async Task<AiccExtractedText> ExtractPdfAsync(ReadOnlyMemory<byte> bytes, AiccKbScanOptions options, CancellationToken ct)
    {
        var warnings = new List<string>();
        IReadOnlyList<string> pages;
        using (var ms = AsStream(bytes)) pages = await pdf.ExtractPagesAsync(ms, ct);

        string text;
        if (pages.Count > 0)
        {
            text = string.Join("\n\n", pages.Select(p => (p ?? "").Trim()));
        }
        else if (Tunables.AiccKbAllowPaidOcr.Value && textExtractor is IPdfPageExtractor pageExtractor)
        {
            // A paid call goes through the same guard as every other Command Centre spend: the paid-generation switch and the daily dollar limit.
            var refusal = await OcrRefusalAsync(ct);
            if (refusal is not null)
            {
                text = "";
                warnings.Add($"The PDF has no text layer and paid OCR was not run: {refusal}");
            }
            else
            {
                var clock = Stopwatch.StartNew();
                PdfPagesExtraction detailed;
                try
                {
                    using var ocrStream = AsStream(bytes);
                    detailed = await pageExtractor.ExtractPagesDetailedAsync(ocrStream, null, null, ct);
                }
                catch (Exception ex) when (ex is not ApiException)
                {
                    await RecordOcrAsync("ocr", 0, "error", ex is OperationCanceledException ? "canceled" : ex.GetType().Name, (int)clock.ElapsedMilliseconds);
                    throw;
                }

                if (detailed.OcrStatus is not ("not_configured" or "disabled"))
                {
                    var failed = detailed.OcrStatus == "unavailable";
                    await RecordOcrAsync(detailed.OcrProvider ?? "ocr", failed ? 0 : detailed.Pages.Count, failed ? "error" : "ok", failed ? "ocr_unavailable" : null, (int)clock.ElapsedMilliseconds);
                }

                var readable = detailed.Pages.Where(p => !string.IsNullOrWhiteSpace(p.Text)).ToList();
                if (readable.Count == 0)
                {
                    text = "";
                    warnings.Add($"The PDF has no text layer. OCR ran (status {detailed.OcrStatus}) and read nothing.");
                }
                else
                {
                    text = string.Join("\n\n", readable.Select(p => p.Text.Trim()));
                    warnings.Add($"The PDF has no text layer. {readable.Count} page(s) were read by OCR ({detailed.OcrProvider ?? "provider not named"}, status {detailed.OcrStatus}). OCR can misread words: compare the text with the original before approving.");
                }
            }
        }
        else
        {
            text = "";
            warnings.Add("The PDF has no text layer (a scan or an image-only file). No text was read and no OCR was run, so no paid OCR call was made. Switch on 'Allow paid OCR for scanned knowledge PDFs' on the Tunables page, or supply a text version.");
        }

        logger.LogInformation("AI Command Centre knowledge PDF import: {Pages} text page(s), {Chars} characters.", pages.Count, text.Length);
        var normalised = NormaliseText(text);
        return new AiccExtractedText(normalised, "pdf", warnings, AiccKbInjectionScanner.Scan(normalised, options).Describe());
    }

    /// <summary>The reason paid OCR may not run now, or null when it may. The guard's message names the control to change.</summary>
    private async Task<string?> OcrRefusalAsync(CancellationToken ct)
    {
        try
        {
            await spendGuard.EnsureCanSpendAsync(SpendSkill, AiccPurposes.Generation, ct);
            return null;
        }
        catch (ApiException ex)
        {
            return ex.Message;
        }
    }

    /// <summary>One ledger entry per OCR call, so the daily limit sees it. The cost is an estimate (pages times the editable per-page figure); the
    /// provider's own bill and the platform's OCR usage row stay the truth.</summary>
    private async Task RecordOcrAsync(string provider, int pages, string status, string? errorCode, int latencyMs)
    {
        try
        {
            await ledger.RecordAsync(new AiccLedgerEntry
            {
                Id = Guid.NewGuid().ToString("N"),
                Kind = "ocr",
                Provider = provider.Length <= 64 ? provider : provider[..64],
                InputUnits = pages,
                LatencyMs = latencyMs,
                Status = status,
                ErrorCode = errorCode is null ? null : (errorCode.Length <= 64 ? errorCode : errorCode[..64]),
                EstimatedCostUsd = status == "ok" ? pages * (decimal)Tunables.AiccKbOcrEstimatedUsdPerPage.Value : 0m,
                CreatedAt = DateTimeOffset.UtcNow,
            }, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The knowledge PDF OCR call could not be written to the Command Centre ledger.");
        }
    }
}

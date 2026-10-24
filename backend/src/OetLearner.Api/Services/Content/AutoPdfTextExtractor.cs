using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Settings;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Content;

/// <summary>One page of a document, with where its text came from.</summary>
/// <param name="Number">1-based page number.</param>
/// <param name="Text">The page's text; empty when nothing could be read.</param>
/// <param name="Source"><c>embedded</c> (the PDF's own text layer), <c>ocr</c>
/// (recognised from the page image) or <c>unread</c> (no usable text from either).</param>
public sealed record PdfPageContent(int Number, string Text, string Source);

/// <summary>
/// A page-aware, provenance-aware extraction.
/// <see cref="OcrStatus"/> is the honest account of the fallback:
/// <c>not_needed</c> (every page had a text layer), <c>ok</c> (every page that
/// needed recognition was read), <c>partial</c> (some were), <c>no_text</c>
/// (recognition ran and read nothing), <c>not_configured</c> (a page needed
/// recognition and no OCR provider is set up), <c>unavailable</c> (it was
/// attempted and the provider failed) or <c>disabled</c> (extraction is
/// configured as text-layer only). <see cref="IsBlob"/> is true when the
/// provider could only return one undivided transcript.
/// </summary>
public sealed record PdfPagesExtraction(
    IReadOnlyList<PdfPageContent> Pages,
    string OcrStatus,
    string? OcrProvider,
    bool IsBlob = false)
{
    public static PdfPagesExtraction Empty(string status) => new(Array.Empty<PdfPageContent>(), status, null);

    public int ReadablePages => Pages.Count(p => p.Source != "unread" && !string.IsNullOrWhiteSpace(p.Text));
}

/// <summary>
/// Extraction that keeps per-page provenance. Implemented by
/// <see cref="AutoPdfTextExtractor"/>; callers that only need text keep using
/// <see cref="IPdfTextExtractor"/>.
/// </summary>
public interface IPdfPageExtractor
{
    /// <param name="pageCountHint">The page count when the caller already opened the file.
    /// A fully scanned PDF reports no text pages, so without it the count is unknown.</param>
    /// <param name="userId">Attribution for the OCR usage row; also makes the OCR a distinct
    /// operation, so the same file uploaded twice is read twice rather than refused.</param>
    /// <param name="allowResultCache">Only a caller reading PLATFORM content (an admin-managed paper PDF) sets this: a
    /// stored OCR reading of identical bytes is reused and a new one is stored. Default false: a learner's or staff
    /// member's document is never read from or written to the OCR cache.</param>
    /// <param name="bypassResultCache">A deliberate re-read: the stored OCR reading is not used (see
    /// <see cref="IOcrService"/>).</param>
    Task<PdfPagesExtraction> ExtractPagesDetailedAsync(
        Stream pdfStream, int? pageCountHint, string? userId, CancellationToken ct,
        bool allowResultCache = false, bool bypassResultCache = false);
}

/// <summary>
/// Composite <see cref="IPdfTextExtractor"/> that runs PdfPig first and falls
/// back to OCR when the embedded text is below
/// <see cref="PdfExtractionOptions.MinTextLengthForSuccess"/>: Azure Document
/// Intelligence (when explicitly configured) then Mistral OCR (the canonical
/// OCR provider — covers scanned PDFs wherever a <c>mistral-ocr</c> key is set).
/// OCR is not an LLM, so per PRD §5 it intentionally does NOT route through
/// <c>IAiGatewayService</c>; the Mistral tier still records an
/// <c>AiUsageRecord</c> via <see cref="IOcrService"/> for traceability.
/// </summary>
public sealed class AutoPdfTextExtractor : IPdfTextExtractor, IPdfPageExtractor
{
    /// <summary>
    /// A page with fewer characters than this has no usable text layer — a page
    /// number, a "Scanned by ..." footer, a stray mark. The old rule judged the
    /// whole document, so one text page (or a footer on every scan) hid every
    /// scanned page from recognition.
    /// </summary>
    private static int MinPageChars => Tunables.ContentPdfMinPageChars.Value;

    /// <summary>
    /// The text layer a scanning app stamps on every page ("Scanned by CamScanner") is not the page's text: the page
    /// is an image. Without this a 21-character watermark passed the per-page minimum above, so a scanned script
    /// was kept as a column of watermarks and never recognised.
    /// </summary>
    private static readonly Regex ScannerWatermark = new(
        @"scanned\s+(?:by|with|using)\s+(?:cam\s?scanner|adobe\s+scan|microsoft\s+lens|genius\s+scan|tiny\s?scanner)|cam\s?scanner",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    /// <summary>Length of <paramref name="text"/> without scanning-app watermarks; the text itself when it has none.</summary>
    internal static int EffectiveTextLength(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        if (text.IndexOf("scan", StringComparison.OrdinalIgnoreCase) < 0) return text.Length;
        try
        {
            return ScannerWatermark.Replace(text, string.Empty).Length;
        }
        catch (RegexMatchTimeoutException)
        {
            return text.Length;
        }
    }

    /// <summary>True when what is left of a page's text, once scanning-app watermarks are removed, is too short to be a text layer.</summary>
    internal static bool IsWatermarkOnlyPage(string text)
    {
        if (text.IndexOf("scan", StringComparison.OrdinalIgnoreCase) < 0) return false;
        try
        {
            if (!ScannerWatermark.IsMatch(text)) return false;
            return ScannerWatermark.Replace(text, string.Empty).Count(char.IsLetter) < MinPageChars;
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private const string AzureClientName = "AzureDocIntel";

    private readonly ILogger<AutoPdfTextExtractor> _logger;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IRuntimeSettingsProvider _runtimeSettings;
    private readonly PdfPigPdfTextExtractor _pdfPig;
    private readonly IServiceScopeFactory _scopeFactory;

    public AutoPdfTextExtractor(
        ILogger<AutoPdfTextExtractor> logger,
        IHttpClientFactory httpClientFactory,
        IRuntimeSettingsProvider runtimeSettings,
        PdfPigPdfTextExtractor pdfPig,
        IServiceScopeFactory scopeFactory)
    {
        _logger = logger;
        _httpClientFactory = httpClientFactory;
        _runtimeSettings = runtimeSettings;
        _pdfPig = pdfPig;
        _scopeFactory = scopeFactory;
    }

    /// <summary>
    /// Page-aware extraction, preferring the embedded text layer because it is
    /// the only tier that knows where the pages are.
    ///
    /// <para>
    /// When PdfPig finds enough text — the same threshold
    /// <see cref="ExtractAsync"/> uses to decide the document is not a scan —
    /// its per-page result is returned intact. Below that the document is a
    /// scan, OCR runs, and the result comes back as a single page: an OCR
    /// transcript genuinely has no page boundaries to report, and inventing them
    /// would put a confident wrong page number on a citation.
    /// </para>
    /// </summary>
    public async Task<IReadOnlyList<string>> ExtractPagesAsync(Stream pdfStream, CancellationToken ct)
    {
        var options = (await _runtimeSettings.GetAsync(ct)).PdfExtraction;
        if (string.Equals(options.Provider, "noop", StringComparison.OrdinalIgnoreCase)) return [];

        // Buffer once: the OCR fallback needs the bytes again after PdfPig.
        using var ms = new MemoryStream();
        await pdfStream.CopyToAsync(ms, ct);

        ms.Position = 0;
        var pages = await _pdfPig.ExtractPagesAsync(ms, ct);
        var embeddedLength = pages.Sum(page => EffectiveTextLength(page));
        if (embeddedLength >= options.MinTextLengthForSuccess) return pages;

        ms.Position = 0;
        var text = await ExtractAsync(ms, ct);
        return string.IsNullOrWhiteSpace(text) ? [] : [text];
    }

    /// <summary>
    /// Per-page extraction with provenance (SAMI query bank 179-184).
    ///
    /// <para>
    /// 1. Read the text layer page by page. 2. Every page with no usable text
    /// layer (<see cref="MinPageChars"/>) is a candidate for recognition — judged
    /// per page, so a mixed PDF's scanned pages are read and its text pages are
    /// left alone. 3. One recognition pass over the document returns per-page text,
    /// which is spliced into just those pages. 4. Pages still empty are marked
    /// <c>unread</c>, never silently dropped, and the outcome says exactly why:
    /// not configured, unavailable, or nothing readable.
    /// </para>
    /// </summary>
    public async Task<PdfPagesExtraction> ExtractPagesDetailedAsync(
        Stream pdfStream, int? pageCountHint, string? userId, CancellationToken ct,
        bool allowResultCache = false, bool bypassResultCache = false)
    {
        var options = (await _runtimeSettings.GetAsync(ct)).PdfExtraction;
        if (string.Equals(options.Provider, "noop", StringComparison.OrdinalIgnoreCase))
        {
            return PdfPagesExtraction.Empty("disabled");
        }

        using var ms = new MemoryStream();
        await pdfStream.CopyToAsync(ms, ct);
        var bytes = ms.ToArray();

        ms.Position = 0;
        var embedded = await _pdfPig.ExtractPagesAsync(ms, markLostGlyphs: true, ct);

        // PdfPig returns no pages at all for a PDF with no text layer anywhere, so the
        // caller's own page count is what tells us how many pages exist.
        var total = embedded.Count > 0 ? embedded.Count : Math.Max(0, pageCountHint ?? 0);
        var texts = new string[total];
        for (var i = 0; i < total; i++)
        {
            texts[i] = i < embedded.Count ? (embedded[i] ?? string.Empty).Trim() : string.Empty;
        }

        // A page whose text layer is corrupt (replacement or private-use glyphs from an unmapped
        // ligature font) is read by OCR like an empty one, and the OCR text replaces it.
        var weak = new List<int>();
        var damaged = new HashSet<int>();
        for (var i = 0; i < total; i++)
        {
            if (texts[i].Length < MinPageChars || IsWatermarkOnlyPage(texts[i])) weak.Add(i);
            else if (PdfPigPdfTextExtractor.LooksDamaged(texts[i])) { weak.Add(i); damaged.Add(i); }
        }

        if (total > 0 && weak.Count == 0)
        {
            return new PdfPagesExtraction(Build(texts, Array.Empty<int>(), damaged), "not_needed", null);
        }

        if (string.Equals(options.Provider, "pdfpig", StringComparison.OrdinalIgnoreCase))
        {
            return new PdfPagesExtraction(Build(texts, weak, damaged), "disabled", null);
        }

        var azureConfigured =
            !string.IsNullOrWhiteSpace(options.AzureEndpoint) &&
            !string.IsNullOrWhiteSpace(options.AzureApiKey);

        string? mistralKey = null;
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var registry = scope.ServiceProvider.GetRequiredService<IAiProviderRegistry>();
            mistralKey = await registry.GetPlatformKeyAsync(MistralOcrClient.ProviderCode, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Mistral OCR key lookup failed; treating the tier as not configured.");
        }

        var mistralConfigured = !string.IsNullOrWhiteSpace(mistralKey);
        if (!azureConfigured && !mistralConfigured)
        {
            return new PdfPagesExtraction(Build(texts, weak, damaged), "not_configured", null);
        }

        IReadOnlyList<string>? recognised = null;
        string? provider = null;
        var attempted = false;

        if (azureConfigured)
        {
            attempted = true;
            _logger.LogInformation(
                "{Event} provider={Provider} sizeBytes={SizeBytes} weakPages={Weak}/{Total}",
                "pdf.ocr.pages", "azure-docintel", bytes.LongLength, weak.Count, total);
            var azurePages = await TryAzurePagesAsync(options, bytes, ct);
            if (azurePages is { Count: > 0 } && azurePages.Any(p => p.Length >= MinPageChars))
            {
                recognised = azurePages;
                provider = "azure-docintel";
            }
        }

        if (recognised is null && mistralConfigured)
        {
            attempted = true;
            _logger.LogInformation(
                "{Event} provider={Provider} sizeBytes={SizeBytes} weakPages={Weak}/{Total}",
                "pdf.ocr.pages", "mistral-ocr", bytes.LongLength, weak.Count, total);
            var mistralPages = await TryMistralPagesAsync(bytes, userId, allowResultCache, bypassResultCache, ct);
            if (mistralPages is { Count: > 0 } && mistralPages.Any(p => p.Length >= 1))
            {
                recognised = mistralPages;
                provider = "mistral-ocr";
            }
            else if (mistralPages is null)
            {
                // The call itself failed (rate limit, outage). Read the page images locally before
                // giving up, so a provider outage is not a refusal for every scan.
                var local = PdfScanOcr.Read(bytes, weak, _logger, ct);
                if (local is null)
                {
                    // Distinguish a failed call from "it ran and read nothing".
                    return new PdfPagesExtraction(Build(texts, weak, damaged), "unavailable", "mistral-ocr");
                }

                recognised = local;
                provider = "tesseract";
            }
        }

        if (recognised is null)
        {
            // Azure answered with nothing usable and Mistral is not configured, or both ran.
            var status = attempted ? "no_text" : "not_configured";
            return new PdfPagesExtraction(Build(texts, weak, damaged), status, provider);
        }

        // A provider that returned fewer entries than the document has pages cannot be
        // aligned to them. One undivided transcript is kept whole as page 1 and flagged.
        var blob = false;
        if (total == 0)
        {
            total = recognised.Count;
            texts = new string[total];
            for (var i = 0; i < total; i++) texts[i] = string.Empty;
            weak = Enumerable.Range(0, total).ToList();
        }
        else if (recognised.Count == 1 && total > 1)
        {
            blob = true;
        }

        var sources = new string[total];
        for (var i = 0; i < total; i++) sources[i] = texts[i].Length >= MinPageChars && !damaged.Contains(i) ? "embedded" : "unread";

        if (blob)
        {
            texts = new[] { recognised[0].Trim() };
            sources = new[] { texts[0].Length > 0 ? "ocr" : "unread" };
            var onePage = new List<PdfPageContent> { new(1, texts[0], sources[0]) };
            return new PdfPagesExtraction(onePage, texts[0].Length > 0 ? "ok" : "no_text", provider, IsBlob: true);
        }

        var filled = 0;
        foreach (var index in weak)
        {
            if (index >= recognised.Count) continue;
            var candidate = (recognised[index] ?? string.Empty).Trim();
            if (candidate.Length > 0 && (damaged.Contains(index) || candidate.Length > texts[index].Length))
            {
                texts[index] = candidate;
                sources[index] = "ocr";
                filled++;
            }
        }

        // A damaged page the recognition could not improve keeps its own text, minus the marks.
        foreach (var index in damaged)
        {
            if (index < total && sources[index] != "ocr")
            {
                texts[index] = texts[index].Replace("�", string.Empty).Trim();
                sources[index] = "embedded";
            }
        }

        var pages = new List<PdfPageContent>(total);
        for (var i = 0; i < total; i++)
        {
            var hasText = !string.IsNullOrWhiteSpace(texts[i]);
            pages.Add(new PdfPageContent(i + 1, texts[i], hasText ? sources[i] : "unread"));
        }

        var stillUnread = weak.Count(i => string.IsNullOrWhiteSpace(texts[i]));
        var outcome = filled == 0 ? "no_text" : stillUnread == 0 ? "ok" : "partial";
        return new PdfPagesExtraction(pages, outcome, provider);
    }

    private static List<PdfPageContent> Build(string[] texts, IReadOnlyCollection<int> weakIndexes, IReadOnlySet<int> damaged)
    {
        // A damaged page that nothing could re-read keeps its text (the best available), minus the marks.
        for (var i = 0; i < texts.Length; i++)
        {
            if (damaged.Contains(i)) texts[i] = texts[i].Replace("�", string.Empty).Trim();
        }

        var weakSet = new HashSet<int>(weakIndexes.Where(i => !damaged.Contains(i) || texts[i].Length < MinPageChars));
        var weak = weakSet;
        var pages = new List<PdfPageContent>(texts.Length);
        for (var i = 0; i < texts.Length; i++)
        {
            var hasText = !string.IsNullOrWhiteSpace(texts[i]);
            // A weak page that still has a few characters keeps them, but is flagged
            // unread so nobody cites a footer as the page's content.
            var source = !hasText ? "unread" : weak.Contains(i) ? "unread" : "embedded";
            pages.Add(new PdfPageContent(i + 1, texts[i], source));
        }

        return pages;
    }

    private async Task<IReadOnlyList<string>?> TryMistralPagesAsync(
        byte[] bytes, string? userId, bool allowResultCache, bool bypassResultCache, CancellationToken ct)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var ocr = scope.ServiceProvider.GetRequiredService<IOcrService>();
            var result = await ocr.OcrToPagesAsync(
                bytes, "application/pdf", AiFeatureCodes.OcrContentPdfFallback, userId,
                uniqueOperation: userId is not null, ct, allowResultCache, bypassResultCache);

            if (result.Pages.Count > 0) return result.Pages;
            return string.IsNullOrWhiteSpace(result.Markdown)
                ? Array.Empty<string>()
                : new[] { result.Markdown };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("no extractable text", StringComparison.OrdinalIgnoreCase))
        {
            // The provider answered and read nothing: that is "no_text", not "unavailable".
            return Array.Empty<string>();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Mistral OCR page extraction failed.");
            return null;
        }
    }

    private async Task<IReadOnlyList<string>?> TryAzurePagesAsync(
        PdfExtractionSettings options, byte[] bytes, CancellationToken ct)
    {
        var json = await TryAzureRawAsync(options, bytes, ct);
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return ExtractPagesFromAnalyzeResult(doc.RootElement);
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Azure DocIntel result could not be parsed into pages.");
            return null;
        }
    }

    public Task<string> ExtractAsync(Stream pdfStream, CancellationToken ct)
        => ExtractCoreAsync(pdfStream, allowResultCache: false, bypassResultCache: false, ct);

    /// <summary><see cref="ExtractAsync"/> for platform content (an admin-managed paper PDF): the only flat-text entry that
    /// may reuse a stored OCR reading of identical bytes. <paramref name="bypassResultCache"/> reads a scan again.</summary>
    public Task<string> ExtractPlatformContentAsync(Stream pdfStream, bool bypassResultCache, CancellationToken ct)
        => ExtractCoreAsync(pdfStream, allowResultCache: true, bypassResultCache, ct);

    private async Task<string> ExtractCoreAsync(
        Stream pdfStream, bool allowResultCache, bool bypassResultCache, CancellationToken ct)
    {
        // Wave 4: PDF extraction provider/endpoint/key/min-length are DB-overridable
        // (null DB → env default). The Azure key is decrypted by the provider.
        var options = (await _runtimeSettings.GetAsync(ct)).PdfExtraction;

        if (string.Equals(options.Provider, "noop", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        // Buffer once — both PdfPig and Azure may need to consume the bytes.
        using var ms = new MemoryStream();
        await pdfStream.CopyToAsync(ms, ct);
        var bytes = ms.ToArray();

        var azureConfigured =
            !string.IsNullOrWhiteSpace(options.AzureEndpoint) &&
            !string.IsNullOrWhiteSpace(options.AzureApiKey);
        var looksLikePdf = bytes.Length >= 5
            && bytes[0] == 0x25
            && bytes[1] == 0x50
            && bytes[2] == 0x44
            && bytes[3] == 0x46
            && bytes[4] == 0x2D;

        if (string.Equals(options.Provider, "azure", StringComparison.OrdinalIgnoreCase))
        {
            if (!azureConfigured)
            {
                _logger.LogWarning("PdfExtraction Provider=azure but Azure DocIntel not configured; returning empty.");
                return string.Empty;
            }
            return await TryAzureAsync(options, bytes, ct) ?? string.Empty;
        }

        if (!looksLikePdf)
        {
            if (!azureConfigured) return string.Empty;
            return await TryAzureAsync(options, bytes, ct) ?? string.Empty;
        }

        // PdfPig path (covers "pdfpig" and "auto").
        using var pdfPigStream = new MemoryStream(bytes, writable: false);
        var pdfPigText = await _pdfPig.ExtractAsync(pdfPigStream, ct);

        if (string.Equals(options.Provider, "pdfpig", StringComparison.OrdinalIgnoreCase))
        {
            return pdfPigText;
        }

        // auto: only fall back when PdfPig produced too little text (scanned PDF).
        if (EffectiveTextLength(pdfPigText) >= options.MinTextLengthForSuccess) return pdfPigText ?? string.Empty;

        var best = pdfPigText ?? string.Empty;

        // Tier 2 — Azure Document Intelligence (only when explicitly configured).
        if (azureConfigured)
        {
            _logger.LogInformation(
                "{Event} provider={Provider} sizeBytes={SizeBytes} pdfPigChars={PdfPigChars}",
                "pdf.ocr.fallback", "azure-docintel", bytes.LongLength, pdfPigText?.Length ?? 0);
            var azureText = await TryAzureAsync(options, bytes, ct);
            if (!string.IsNullOrWhiteSpace(azureText) && azureText!.Length > best.Length) best = azureText;
            if (best.Length >= options.MinTextLengthForSuccess) return best;
        }

        // Tier 3 — Mistral OCR (canonical OCR provider). Covers scanned PDFs
        // wherever the mistral-ocr row is keyed. Fail-soft: returns the best
        // text gathered so far on any error, never throws from the fallback.
        var mistralText = await TryMistralOcrAsync(bytes, allowResultCache, bypassResultCache, ct);
        if (!string.IsNullOrWhiteSpace(mistralText) && mistralText!.Length > best.Length) best = mistralText;
        return best;
    }

    private async Task<string?> TryMistralOcrAsync(byte[] bytes, bool allowResultCache, bool bypassResultCache, CancellationToken ct)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var registry = scope.ServiceProvider.GetRequiredService<IAiProviderRegistry>();
            // Silent skip when the canonical OCR row has no key — this fallback
            // must be free when OCR is not configured.
            var key = await registry.GetPlatformKeyAsync(MistralOcrClient.ProviderCode, ct);
            if (string.IsNullOrEmpty(key)) return null;

            _logger.LogInformation(
                "{Event} provider={Provider} sizeBytes={SizeBytes}",
                "pdf.ocr.fallback", "mistral-ocr", bytes.LongLength);

            var ocr = scope.ServiceProvider.GetRequiredService<IOcrService>();
            return await ocr.OcrToMarkdownAsync(
                bytes, "application/pdf", AiFeatureCodes.OcrContentPdfFallback, userId: null, ct,
                allowResultCache, bypassResultCache);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Mistral OCR fallback failed; returning best prior text.");
            return null;
        }
    }

    private async Task<string?> TryAzureAsync(PdfExtractionSettings options, byte[] bytes, CancellationToken ct)
    {
        var json = await TryAzureRawAsync(options, bytes, ct);
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return ExtractTextFromAnalyzeResult(doc.RootElement);
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Azure DocIntel result could not be parsed; falling back to PdfPig result.");
            return null;
        }
    }

    /// <summary>The succeeded analyze-result JSON, or null on any failure.</summary>
    private async Task<string?> TryAzureRawAsync(PdfExtractionSettings options, byte[] bytes, CancellationToken ct)
    {
        try
        {
            var client = _httpClientFactory.CreateClient(AzureClientName);
            var endpoint = options.AzureEndpoint.TrimEnd('/');
            var analyzeUri = $"{endpoint}/formrecognizer/documentModels/prebuilt-read:analyze?api-version=2023-07-31";

            using var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

            using var req = new HttpRequestMessage(HttpMethod.Post, analyzeUri) { Content = content };
            req.Headers.Add("Ocp-Apim-Subscription-Key", options.AzureApiKey);

            using var resp = await client.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                _logger.LogWarning("Azure DocIntel analyze failed: {Status}", (int)resp.StatusCode);
                return null;
            }

            if (!resp.Headers.TryGetValues("Operation-Location", out var locValues))
            {
                _logger.LogWarning("Azure DocIntel response missing Operation-Location header.");
                return null;
            }
            var opLocation = locValues.FirstOrDefault();
            if (string.IsNullOrWhiteSpace(opLocation)) return null;

            // Poll: cap at ~60s by default (30 x 2 s; both admin tunables) to avoid hanging an admin extraction.
            for (int i = 0, maxPolls = Tunables.ContentAzurePollMaxAttempts.Value; i < maxPolls; i++)
            {
                await Task.Delay(TimeSpan.FromSeconds(Tunables.ContentAzurePollIntervalSeconds.Value), ct);
                using var pollReq = new HttpRequestMessage(HttpMethod.Get, opLocation);
                pollReq.Headers.Add("Ocp-Apim-Subscription-Key", options.AzureApiKey);
                using var pollResp = await client.SendAsync(pollReq, ct);
                if (!pollResp.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Azure DocIntel poll failed: {Status}", (int)pollResp.StatusCode);
                    return null;
                }

                var json = await pollResp.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(json);
                var status = doc.RootElement.TryGetProperty("status", out var s) ? s.GetString() : null;
                if (string.Equals(status, "succeeded", StringComparison.OrdinalIgnoreCase))
                {
                    return json;
                }
                if (string.Equals(status, "failed", StringComparison.OrdinalIgnoreCase))
                {
                    _logger.LogWarning("Azure DocIntel analyze status=failed.");
                    return null;
                }
            }

            _logger.LogWarning("Azure DocIntel analyze timed out after polling.");
            return null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Azure DocIntel call failed; falling back to PdfPig result.");
            return null;
        }
    }

    /// <summary>One entry per page of the analyze result, in page order.</summary>
    private static List<string> ExtractPagesFromAnalyzeResult(JsonElement root)
    {
        var result = new List<string>();
        if (!root.TryGetProperty("analyzeResult", out var analyze)) return result;
        if (!analyze.TryGetProperty("pages", out var pages) || pages.ValueKind != JsonValueKind.Array) return result;

        foreach (var page in pages.EnumerateArray())
        {
            var sb = new System.Text.StringBuilder();
            if (page.TryGetProperty("lines", out var lines) && lines.ValueKind == JsonValueKind.Array)
            {
                foreach (var line in lines.EnumerateArray())
                {
                    if (line.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String)
                    {
                        if (sb.Length > 0) sb.Append('\n');
                        sb.Append(c.GetString());
                    }
                }
            }

            result.Add(sb.ToString().Trim());
        }

        return result;
    }

    private static string ExtractTextFromAnalyzeResult(JsonElement root)
    {
        if (!root.TryGetProperty("analyzeResult", out var analyze)) return string.Empty;
        if (!analyze.TryGetProperty("pages", out var pages) || pages.ValueKind != JsonValueKind.Array)
            return string.Empty;

        var sb = new System.Text.StringBuilder();
        bool firstPage = true;
        foreach (var page in pages.EnumerateArray())
        {
            if (!firstPage) sb.Append("\n\n");
            firstPage = false;
            if (!page.TryGetProperty("lines", out var lines) || lines.ValueKind != JsonValueKind.Array) continue;
            bool firstLine = true;
            foreach (var line in lines.EnumerateArray())
            {
                if (!firstLine) sb.Append('\n');
                firstLine = false;
                if (line.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String)
                {
                    sb.Append(c.GetString());
                }
            }
        }
        return sb.ToString().Trim();
    }
}

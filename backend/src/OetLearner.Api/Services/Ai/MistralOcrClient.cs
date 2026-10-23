using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using OetLearner.Api.Services.Rulebook;

namespace OetLearner.Api.Services.Ai;

/// <summary>The provider answered, but read nothing from the document. Not a provider outage:
/// callers that retry transient failures (Paper-Based Writing) must not retry this.</summary>
public sealed class OcrNoTextException(string message) : InvalidOperationException(message);

/// <summary>Result of an OCR pass — the concatenated per-page Markdown plus the
/// page count and model the provider reported (for usage analytics).
/// <see cref="Pages"/> keeps the provider's own page boundaries (index = page
/// number − 1, an empty string for a page it returned nothing for), so a caller
/// can cite pages and tell which pages were actually read.</summary>
public sealed record MistralOcrResult(
    string Markdown,
    int PagesProcessed,
    string Model,
    IReadOnlyList<string>? Pages = null);

/// <summary>
/// Thin client over Mistral's document OCR endpoint (<c>POST /v1/ocr</c>,
/// model <c>mistral-ocr-latest</c>). Converts a PDF / image into high-fidelity
/// per-page Markdown that preserves headings, bullets, and layout.
///
/// Credentials resolve from the registered <c>mistral-ocr</c> AI provider row
/// (<see cref="IAiProviderRegistry"/>), so admins rotate the key in
/// /admin/ai-providers without a redeploy. SSRF-guarded via
/// <see cref="AiProviderConnectionTester.GetUnsafeBaseUrlReason"/>, exactly like
/// the chat providers. Callers should go through <see cref="IOcrService"/> so
/// every OCR pass is recorded as an <c>AiUsageRecord</c> for full traceability.
/// </summary>
public interface IMistralOcrClient
{
    /// <summary>OCR a document and return the per-page Markdown + page count.</summary>
    Task<MistralOcrResult> OcrToMarkdownAsync(byte[] documentBytes, string mimeType, CancellationToken ct);
}

public sealed class MistralOcrClient(
    IHttpClientFactory httpClientFactory,
    IAiProviderRegistry registry) : IMistralOcrClient
{
    /// <summary>Registry <c>Code</c> admins must use for the Mistral OCR row.</summary>
    public const string ProviderCode = "mistral-ocr";
    private const string DefaultBaseUrl = "https://api.mistral.ai";

    /// <summary>
    /// Project rule (owner directive): OCR always runs on Mistral's latest OCR model.
    /// Pinned here so every OCR pass — regardless of what an admin types into the
    /// row's <c>DefaultModel</c> — uses <c>mistral-ocr-latest</c> (= Mistral OCR 4.1).
    /// The row's <c>DefaultModel</c> is display/audit only.
    /// </summary>
    public const string DefaultModel = "mistral-ocr-latest";

    public async Task<MistralOcrResult> OcrToMarkdownAsync(byte[] documentBytes, string mimeType, CancellationToken ct)
    {
        if (documentBytes is null || documentBytes.Length == 0)
            throw new InvalidOperationException("OCR document is empty.");

        var row = await registry.FindByCodeAsync(ProviderCode, ct)
            ?? throw new InvalidOperationException(
                $"Mistral OCR provider '{ProviderCode}' is not registered. Add a row in /admin/ai-providers with Code={ProviderCode}.");

        var baseUrl = NormalizeBaseUrl(string.IsNullOrWhiteSpace(row.BaseUrl) ? DefaultBaseUrl : row.BaseUrl);
        // Project rule: OCR always uses the latest Mistral OCR model, regardless of
        // the row's DefaultModel (display/audit only). See DefaultModel.
        var model = DefaultModel;
        var apiKey = await registry.GetPlatformKeyAsync(ProviderCode, ct)
            ?? throw new InvalidOperationException($"Platform API key missing for provider {ProviderCode}. Paste a key into the '{ProviderCode}' row in /admin/ai-providers.");

        var unsafeReason = AiProviderConnectionTester.GetUnsafeBaseUrlReason(baseUrl);
        if (unsafeReason is not null) throw new InvalidOperationException(unsafeReason);

        var resolvedMime = string.IsNullOrWhiteSpace(mimeType) ? "application/pdf" : mimeType;
        var dataUrl = $"data:{resolvedMime};base64,{Convert.ToBase64String(documentBytes)}";
        var isImage = resolvedMime.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
        var document = isImage
            ? new Dictionary<string, object?> { ["type"] = "image_url", ["image_url"] = dataUrl }
            : new Dictionary<string, object?> { ["type"] = "document_url", ["document_url"] = dataUrl };

        var payload = new Dictionary<string, object?>
        {
            ["model"] = model,
            ["document"] = document,
            ["include_image_base64"] = false,
        };

        var client = httpClientFactory.CreateClient("MistralOcrClient");
        client.BaseAddress = new Uri(baseUrl + "/");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        // A busy provider answers 429/502/503/504 for a moment; a scan was refused as "unavailable"
        // on the first such answer. Two short retries (honouring Retry-After, capped) before giving up.
        var json = JsonSerializer.Serialize(payload);
        HttpResponseMessage response;
        string body;
        for (var attempt = 0; ; attempt++)
        {
            response = await client.PostAsync(
                "v1/ocr", new StringContent(json, Encoding.UTF8, "application/json"), ct);
            body = await response.Content.ReadAsStringAsync(ct);
            var code = (int)response.StatusCode;
            if (response.IsSuccessStatusCode || attempt >= OetLearner.Api.Services.TunableConfig.Tunables.AiLeftOcrMaxRetries.Value || code is not (429 or 502 or 503 or 504)) break;
            var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.AiLeftOcrRetryBackoffSeconds.Value * (attempt + 1));
            response.Dispose();
            var waitCap = TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.AiLeftOcrRetryCapSeconds.Value);
            await Task.Delay(wait > waitCap ? waitCap : wait, ct);
        }

        using var finalResponse = response;
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"Mistral OCR failed: HTTP {(int)response.StatusCode} {response.ReasonPhrase}. {Truncate(body, 500)}");

        using var doc = JsonDocument.Parse(body);
        var sb = new StringBuilder();
        var pageCount = 0;
        var pageTexts = new List<string>();
        if (doc.RootElement.TryGetProperty("pages", out var pages) && pages.ValueKind == JsonValueKind.Array)
        {
            foreach (var page in pages.EnumerateArray())
            {
                pageCount++;
                var text = string.Empty;
                if (page.TryGetProperty("markdown", out var md) && md.ValueKind == JsonValueKind.String)
                {
                    text = md.GetString() ?? string.Empty;
                    sb.AppendLine(text);
                    sb.AppendLine();
                }

                // The provider numbers pages from 0. Honour it so a skipped page keeps
                // its place; fall back to arrival order when it is absent or implausible.
                var index = pageTexts.Count;
                if (page.TryGetProperty("index", out var idx) && idx.ValueKind == JsonValueKind.Number
                    && idx.TryGetInt32(out var parsedIndex) && parsedIndex >= 0 && parsedIndex < 2000)
                {
                    index = parsedIndex;
                }

                while (pageTexts.Count <= index) pageTexts.Add(string.Empty);
                pageTexts[index] = text;
            }
        }

        // Prefer the provider-reported page count when present (usage_info).
        if (doc.RootElement.TryGetProperty("usage_info", out var usageInfo)
            && usageInfo.ValueKind == JsonValueKind.Object
            && usageInfo.TryGetProperty("pages_processed", out var pp)
            && pp.ValueKind == JsonValueKind.Number)
        {
            pageCount = pp.GetInt32();
        }

        var markdown = sb.ToString().Trim();
        if (markdown.Length == 0)
            throw new OcrNoTextException("Mistral OCR returned no extractable text for this document.");
        return new MistralOcrResult(markdown, pageCount, model, pageTexts);
    }

    /// <summary>Strip a trailing <c>/v1</c> (and trailing slash) so the caller can
    /// register the base URL either with or without the version segment.</summary>
    private static string NormalizeBaseUrl(string baseUrl)
    {
        var trimmed = baseUrl.TrimEnd('/');
        if (trimmed.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[..^3].TrimEnd('/');
        return trimmed;
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}

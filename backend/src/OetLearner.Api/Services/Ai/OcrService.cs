using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Ai;

/// <summary>
/// An OCR pass with the provider's page boundaries kept: <see cref="Pages"/>[i]
/// is the text of page i + 1 (empty when the provider read nothing from it).
/// </summary>
public sealed record OcrPagesResult(
    string Markdown,
    IReadOnlyList<string> Pages,
    int PagesProcessed,
    string Model);

/// <summary>
/// Central OCR entry point — the single place every OCR pass flows through so
/// each one is recorded as an <see cref="AiUsageRecord"/> (full traceability in
/// /admin/ai-usage and ai-analytics). Wraps <see cref="IMistralOcrClient"/>
/// (Mistral document OCR, the canonical OCR provider) and stamps the call with
/// the supplied feature code (e.g. <c>ocr.listening.parta</c>,
/// <c>ocr.content.pdf_fallback</c>, <c>ocr.writing.handwriting</c>).
/// </summary>
public interface IOcrService
{
    /// <summary>OCR a document to Markdown, recording one usage row.</summary>
    /// <param name="featureCode">An <c>ocr.*</c> feature code identifying the call site.</param>
    /// <param name="userId">Learner/admin id for attribution, or null for platform jobs.</param>
    /// <param name="allowResultCache">Only a caller reading PLATFORM content (a Listening paper, an admin content PDF) sets
    /// this: the stored reading of identical bytes is returned without a provider call, and a new non-empty reading is
    /// stored. Default false: learner and staff documents and handwriting are never read from or written to the cache, so
    /// one person's document can never be served to another.</param>
    /// <param name="bypassResultCache">A deliberate re-read (the stored reading may be garbled): never served from the
    /// cache; with <paramref name="allowResultCache"/> a non-empty new reading replaces the stored one.</param>
    Task<string> OcrToMarkdownAsync(
        byte[] documentBytes,
        string mimeType,
        string featureCode,
        string? userId,
        CancellationToken ct,
        bool allowResultCache = false,
        bool bypassResultCache = false);

    /// <summary>
    /// OCR a document keeping its page boundaries. <paramref name="uniqueOperation"/>
    /// makes this call a distinct operation even for identical bytes, which an
    /// interactive caller needs: a learner who uploads the same scan twice (or two
    /// learners who upload the same circulated file) must each get a reading, not a
    /// "duplicate operation" refusal. The two cache flags mean what they do on
    /// <see cref="OcrToMarkdownAsync"/>.
    /// </summary>
    Task<OcrPagesResult> OcrToPagesAsync(
        byte[] documentBytes,
        string mimeType,
        string featureCode,
        string? userId,
        bool uniqueOperation,
        CancellationToken ct,
        bool allowResultCache = false,
        bool bypassResultCache = false);
}

public sealed class OcrService(
    IMistralOcrClient client,
    IDirectAiCallRecorder recorder,
    TimeProvider clock,
    IAiResultCacheService resultCache,
    IServiceScopeFactory scopeFactory,
    ILogger<OcrService> logger) : IOcrService
{
    /// <summary><c>AiOperation.ResourceId</c> is varchar(64).</summary>
    private const int ResourceIdMaxLength = 64;

    /// <summary>Bump when the stored reading or the way the provider's answer becomes an <see cref="OcrPagesResult"/> changes.</summary>
    private const string CacheParamsVersion = "pages.v1";

    public async Task<string> OcrToMarkdownAsync(
        byte[] documentBytes,
        string mimeType,
        string featureCode,
        string? userId,
        CancellationToken ct,
        bool allowResultCache = false,
        bool bypassResultCache = false)
        => (await RunAsync(documentBytes, mimeType, featureCode, userId, uniqueOperation: false, allowResultCache, bypassResultCache, ct)).Markdown;

    public Task<OcrPagesResult> OcrToPagesAsync(
        byte[] documentBytes,
        string mimeType,
        string featureCode,
        string? userId,
        bool uniqueOperation,
        CancellationToken ct,
        bool allowResultCache = false,
        bool bypassResultCache = false)
        => RunAsync(documentBytes, mimeType, featureCode, userId, uniqueOperation, allowResultCache, bypassResultCache, ct);

    /// <summary>
    /// The operation's resource id, kept inside the column it is stored in.
    ///
    /// <para>
    /// This used to be <c>{featureCode}:{sha256-hex}</c> — 80 to 89 characters into a
    /// 64-character column. The operation insert therefore failed on its length (a
    /// failure the store rightly does not mistake for a duplicate), the recorder
    /// reported "operation store unavailable", and every OCR call was refused before
    /// a provider was ever reached — which is how a scanned PDF could be reported as
    /// "cannot be read" on a platform with a configured OCR provider. The full hash
    /// still travels in <c>RequestHash</c>; the resource id only needs to be stable.
    /// </para>
    /// </summary>
    internal static string BuildResourceId(string featureCode, string requestHashHex, bool uniqueOperation)
    {
        var id = $"{featureCode}:{requestHashHex[..24]}";
        if (uniqueOperation) id += ":" + Guid.NewGuid().ToString("N")[..12];
        return id.Length <= ResourceIdMaxLength ? id : id[..ResourceIdMaxLength];
    }

    private async Task<OcrPagesResult> RunAsync(
        byte[] documentBytes,
        string mimeType,
        string featureCode,
        string? userId,
        bool uniqueOperation,
        bool allowResultCache,
        bool bypassResultCache,
        CancellationToken ct)
    {
        var requestHash = Convert.ToHexString(SHA256.HashData(documentBytes));

        // A stored reading of identical platform bytes is answered before any lease or provider call: it is not a physical
        // provider call, so it writes no usage row, and it cannot be refused as a "duplicate operation" of the first read.
        var cacheKey = allowResultCache && Tunables.AiOcrCacheEnabled.Value && Tunables.AiResultCacheEnabled.Value
            ? BuildCacheKey(mimeType, requestHash)
            : null;
        if (cacheKey is not null && !bypassResultCache
            && await TryReadCacheAsync(cacheKey, featureCode, ct) is { } cached)
        {
            return cached;
        }

        var lease = await recorder.BeginOperationAsync(new DirectAiOperationRequest
        {
            FeatureCode = featureCode,
            Module = "ocr",
            UserId = userId,
            ResourceId = BuildResourceId(featureCode, requestHash, uniqueOperation),
            ResourceType = "ocr_document",
            RequestHash = requestHash,
            // Admin content-authoring OCR (content-PDF fallback) is
            // budget-exempt AdminBatch; learner-facing OCR (handwriting
            // submissions) stays InteractiveLearning.
            OperationClass = AiBudgetClasses.ClassForFeature(featureCode),
            AllowRetryAfterFailure = true,
        }, ct);

        if (!lease.CanProceed)
            throw new InvalidOperationException($"OCR is unavailable ({lease.Reason}).");

        var read = await DirectAiOperationReconciler.RunAsync(
            recorder,
            lease,
            MistralOcrClient.ProviderCode,
            async () =>
            {
                var startedAt = clock.GetUtcNow();
                var sw = Stopwatch.StartNew();
                var context = new AiUsageContext(
                    UserId: userId,
                    AuthAccountId: null,
                    TenantId: null,
                    FeatureCode: featureCode,
                    RulebookVersion: null,
                    PromptTemplateId: null,
                    SystemPrompt: null,
                    UserPrompt: null,
                    StartedAt: startedAt);

                try
                {
                    var result = await client.OcrToMarkdownAsync(documentBytes, mimeType, ct);
                    sw.Stop();
                    // Mistral OCR is priced per page. $0.001/page is the
                    // conservative estimate used to meter the W3 budget until
                    // AiModelPrices carries an OCR row.
                    var ocrPageUsd = (decimal)OetLearner.Api.Services.TunableConfig.Tunables.AiLeftOcrCostPerPageUsd.Value;
                    var costUsd = Math.Max(ocrPageUsd, result.PagesProcessed * ocrPageUsd);
                    var usageId = await recorder.RecordSuccessAsync(
                        context,
                        providerId: MistralOcrClient.ProviderCode,
                        model: result.Model,
                        usage: null,
                        latencyMs: (int)sw.ElapsedMilliseconds,
                        policyTrace: $"ocr.pages={result.PagesProcessed}",
                        costEstimateUsd: costUsd,
                        ct: ct,
                        operationId: lease.OperationId,
                        attemptNumber: lease.AttemptNumber);
                    await recorder.CompleteOperationAsync(
                        lease.OperationId!,
                        AiOperationState.Completed,
                        usageId,
                        MistralOcrClient.ProviderCode,
                        result.Model,
                        CancellationToken.None,
                        lease.BudgetReservation);
                    return new OcrPagesResult(
                        result.Markdown,
                        result.Pages ?? Array.Empty<string>(),
                        result.PagesProcessed,
                        result.Model);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    sw.Stop();
                    await recorder.RecordFailureAsync(
                        context,
                        providerId: MistralOcrClient.ProviderCode,
                        model: null,
                        outcome: AiCallOutcome.ProviderError,
                        errorCode: "ocr_failed",
                        errorMessage: ex.Message,
                        latencyMs: (int)sw.ElapsedMilliseconds,
                        policyTrace: "ocr.failed",
                        ct: ct,
                        operationId: lease.OperationId,
                        attemptNumber: lease.AttemptNumber);
                    throw;
                }
            },
            ct);

        if (cacheKey is not null) await StoreCacheAsync(cacheKey, featureCode, read, replaceStored: bypassResultCache);
        return read;
    }

    private string BuildCacheKey(string mimeType, string requestHashHex)
    {
        // The pinned model, never the one the provider reports afterwards, so the key is known before the call. The mime type is
        // part of the input (the same bytes read as an image or as a document are not the same request).
        var mime = string.IsNullOrWhiteSpace(mimeType) ? "application/pdf" : mimeType.Trim().ToLowerInvariant();
        return resultCache.BuildProviderKey(
            "ocr",
            MistralOcrClient.ProviderCode,
            MistralOcrClient.DefaultModel,
            CacheParamsVersion + ";mime=" + mime,
            requestHashHex,
            "platform",
            Tunables.AiOcrCacheEpoch.Value);
    }

    private async Task<OcrPagesResult?> TryReadCacheAsync(string cacheKey, string featureCode, CancellationToken ct)
    {
        // A feature the admin switched off is not answered from the cache either: the normal path below decides.
        if (!await FeaturePolicyAllowsAsync(featureCode, ct)) return null;

        var json = await resultCache.TryGetAsync(cacheKey, ct);
        if (json is null) return null;

        try
        {
            var stored = JsonSerializer.Deserialize<OcrPagesResult>(json);
            if (stored is null || string.IsNullOrWhiteSpace(stored.Markdown)) return null;
            logger.LogInformation(
                "{Event} feature={Feature} pages={Pages} chars={Chars}",
                "ocr.cache.hit", featureCode, stored.PagesProcessed, stored.Markdown.Length);
            return stored with { Pages = stored.Pages ?? Array.Empty<string>() };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<bool> FeaturePolicyAllowsAsync(string featureCode, CancellationToken ct)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var policy = scope.ServiceProvider.GetService<IAiFeaturePolicyRegistry>();
            return policy is null || (await policy.LookupAsync(featureCode, ct)).IsUsable;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "OCR cache skipped: feature policy for {Feature} could not be read.", featureCode);
            return false;
        }
    }

    /// <summary>Fail-soft: only a complete, non-empty reading is stored, and a failed store never fails the read already paid for.</summary>
    private async Task StoreCacheAsync(string cacheKey, string featureCode, OcrPagesResult read, bool replaceStored)
    {
        // Fewer pages returned than the provider says it processed is a truncated reading.
        if (string.IsNullOrWhiteSpace(read.Markdown) || read.Pages.Count < read.PagesProcessed) return;

        try
        {
            if (replaceStored)
            {
                // StoreAsync keeps a row that is still live, so a deliberate re-read removes the stored one first.
                await using var scope = scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
                await db.AiResultCaches.Where(e => e.CacheKey == cacheKey).ExecuteDeleteAsync(CancellationToken.None);
            }

            await resultCache.StoreAsync(
                cacheKey,
                featureCode,
                "ocr",
                JsonSerializer.Serialize(read),
                promptVersion: null,
                rulebookVersion: null,
                resourceVersion: CacheParamsVersion,
                ttl: TimeSpan.FromDays(Tunables.AiOcrCacheDays.Value),
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "OCR reading for {Feature} could not be stored in the result cache.", featureCode);
        }
    }
}

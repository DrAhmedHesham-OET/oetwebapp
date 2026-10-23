using System.Diagnostics;
using System.Security.Cryptography;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Rulebook;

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
    Task<string> OcrToMarkdownAsync(
        byte[] documentBytes,
        string mimeType,
        string featureCode,
        string? userId,
        CancellationToken ct);

    /// <summary>
    /// OCR a document keeping its page boundaries. <paramref name="uniqueOperation"/>
    /// makes this call a distinct operation even for identical bytes, which an
    /// interactive caller needs: a learner who uploads the same scan twice (or two
    /// learners who upload the same circulated file) must each get a reading, not a
    /// "duplicate operation" refusal.
    /// </summary>
    Task<OcrPagesResult> OcrToPagesAsync(
        byte[] documentBytes,
        string mimeType,
        string featureCode,
        string? userId,
        bool uniqueOperation,
        CancellationToken ct);
}

public sealed class OcrService(
    IMistralOcrClient client,
    IDirectAiCallRecorder recorder,
    TimeProvider clock) : IOcrService
{
    /// <summary><c>AiOperation.ResourceId</c> is varchar(64).</summary>
    private const int ResourceIdMaxLength = 64;

    public async Task<string> OcrToMarkdownAsync(
        byte[] documentBytes,
        string mimeType,
        string featureCode,
        string? userId,
        CancellationToken ct)
        => (await RunAsync(documentBytes, mimeType, featureCode, userId, uniqueOperation: false, ct)).Markdown;

    public Task<OcrPagesResult> OcrToPagesAsync(
        byte[] documentBytes,
        string mimeType,
        string featureCode,
        string? userId,
        bool uniqueOperation,
        CancellationToken ct)
        => RunAsync(documentBytes, mimeType, featureCode, userId, uniqueOperation, ct);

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
        CancellationToken ct)
    {
        var requestHash = Convert.ToHexString(SHA256.HashData(documentBytes));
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

        return await DirectAiOperationReconciler.RunAsync(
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
    }
}

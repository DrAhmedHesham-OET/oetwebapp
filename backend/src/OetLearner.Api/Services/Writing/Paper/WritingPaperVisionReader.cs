using System.Diagnostics;
using System.Security.Cryptography;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Writing.Paper;

/// <summary>
/// The independent SECOND READ of a handwritten Writing page, and the PHOTO CHECK of a whole transcript (Paper-Based
/// Writing, docs/WRITING-PAPER-BASED.md section 3; incident 10 Nov 2026). Direct vision calls on the Gemini text row
/// (<c>gemini-text</c>, OpenAI-compatible endpoint), each recorded as one <c>AiUsageRecord</c> under
/// <see cref="AiFeatureCodes.OcrWritingVerifyRead"/> (second read) or <see cref="AiFeatureCodes.OcrWritingSourceCheck"/>
/// (photo check). They are not pipeline stages and not feature-routable: they never touch the saved grading order.
///
/// <para>
/// The second read only transcribes, and since 10 Nov 2026 it labels every line it sees as handwritten or PRINTED (the
/// booklet's instructions, headers, page numbers, QR codes and watermark), with the line's position on the page, so printed
/// text is excluded by provenance before anything is compared or graded. The prompt forbids correcting, completing or
/// improving the candidate's words; illegible text is marked <c>[?]</c> and struck-through text <c>[crossed out: ...]</c>.
/// A null result means "no second read" (row inactive, keyless, refused or failed) and is never an error for the caller.
/// </para>
///
/// <para>
/// A reply that stops early is an INCOMPLETE read, never a disagreement. The model's thinking counts against the output
/// budget, so a stop other than <c>stop</c> (or a JSON reply cut off part-way) is replayed once on a larger budget and the
/// outcome is recorded: <see cref="PaperSecondRead"/> for the gate, and the finish reason, budget and thinking tokens in the
/// call's <c>AiUsageRecord.PolicyTrace</c>.
/// </para>
/// </summary>
public interface IWritingPaperVisionReader
{
    /// <summary>The provider row that serves the second read exists, is active and holds a key.</summary>
    Task<bool> IsConfiguredAsync(CancellationToken ct);

    /// <summary>The verbatim transcription of one page image, or null when no second read could be made.</summary>
    Task<PaperSecondRead?> ReadPageAsync(string userId, Guid attemptId, int pageNo, byte[] imageBytes, string mimeType, CancellationToken ct);

    /// <summary>The photo check of a transcript against the page photographs, or null when it could not be made (never a pass).</summary>
    Task<PaperSourceCheck?> CheckTranscriptAsync(string userId, Guid attemptId, IReadOnlyList<PaperCheckImage> pages, PaperSourceCheckRequest request, CancellationToken ct);

    /// <summary>
    /// The BLIND re-read of unclear words: what the handwriting shows in each region, with no sight of the transcript's wording
    /// (13 Nov 2026). Null when it could not be made (never a pass: the words go on to the owner).
    /// </summary>
    Task<IReadOnlyList<PaperRegionResult>?> ReadRegionsAsync(string userId, Guid attemptId, IReadOnlyList<PaperCheckImage> pages, IReadOnlyList<PaperRegionRequest> regions, CancellationToken ct);

    string ProviderCode { get; }
}

/// <summary>One page's second read.</summary>
/// <param name="Text">The handwritten lines as plain text (printed lines are never in it).</param>
/// <param name="FinishReason">The provider's finish reason for this text (<c>stop</c>, <c>length</c>, ...); null when it gave none.</param>
/// <param name="Complete">False when the provider says the reply stopped before the end of the page.</param>
/// <param name="BudgetTokens">The output budget of the call that produced this text.</param>
/// <param name="ReasoningTokens">Thinking tokens that call reported outside its visible output.</param>
/// <param name="Calls">Physical provider calls made for this page, each with its own usage row.</param>
/// <param name="Lines">Every line the read saw, with its origin and position (empty for a plain-text reply).</param>
/// <param name="Page">What the read says about the page (kind, legibility, the printed page number), or null.</param>
public sealed record PaperSecondRead(
    string Text,
    string? FinishReason,
    bool Complete,
    int BudgetTokens,
    int ReasoningTokens,
    int Calls,
    IReadOnlyList<PaperReadLine>? Lines = null,
    PaperPageInfo? Page = null);

public sealed class WritingPaperVisionReader(
    IAiProviderRegistry registry,
    IHttpClientFactory httpClientFactory,
    Microsoft.Extensions.Options.IOptions<OetLearner.Api.Configuration.AiProviderOptions> providerOptions,
    IDirectAiCallRecorder recorder,
    TimeProvider clock,
    ILogger<WritingPaperVisionReader> logger) : IWritingPaperVisionReader
{
    /// <summary>Registry row of the owner's Gemini text route (same row the grading fallback uses).</summary>
    public const string Provider = "gemini-text";

    // Fallback only (the provider row's own default model wins); an admin tunable, key writing.paper_read_model.
    private static string DefaultModel => Tunables.WritingPaperReadModelFallback.Value;

    public string ProviderCode => Provider;

    // The registry's "the provider returned no text" fault: a thinking model can spend the whole budget and answer nothing.
    private static bool IsEmptyOrTruncatedReply(InvalidOperationException ex)
        => ex.Message.Contains("returned no text", StringComparison.OrdinalIgnoreCase)
           || ex.Message.Contains("output limit", StringComparison.OrdinalIgnoreCase)
           || ex.Message.Contains("output tokens", StringComparison.OrdinalIgnoreCase);

    public async Task<bool> IsConfiguredAsync(CancellationToken ct)
    {
        var row = await registry.FindByCodeAsync(Provider, ct);
        if (row is null || !row.IsActive) return false;
        return !string.IsNullOrWhiteSpace(await registry.GetPlatformKeyAsync(Provider, ct));
    }

    private sealed record Route(string Model, string ApiKey, string? BaseUrl, decimal PromptPrice, decimal CompletionPrice);

    private async Task<Route?> ResolveRouteAsync(string? modelOverride, CancellationToken ct)
    {
        var row = await registry.FindByCodeAsync(Provider, ct);
        if (row is null || !row.IsActive) return null;
        var apiKey = await registry.GetPlatformKeyAsync(Provider, ct);
        if (string.IsNullOrWhiteSpace(apiKey)) return null;

        var baseUrl = string.IsNullOrWhiteSpace(row.BaseUrl) ? null : row.BaseUrl.Trim().TrimEnd('/');
        if (baseUrl is not null && AiProviderConnectionTester.GetUnsafeBaseUrlReason(baseUrl) is { } unsafeReason)
        {
            logger.LogWarning("Paper vision call skipped: provider base URL refused ({Reason}).", unsafeReason);
            return null;
        }

        var model = !string.IsNullOrWhiteSpace(modelOverride)
            ? modelOverride.Trim()
            : string.IsNullOrWhiteSpace(row.DefaultModel) ? DefaultModel : row.DefaultModel;
        return new Route(model, apiKey, baseUrl, row.PricePer1kPromptTokens, row.PricePer1kCompletionTokens);
    }

    /// <summary>The raw reply of one physical call, or null when the call failed or answered nothing.</summary>
    private sealed record CallResult(string Text, string? FinishReason, int ReasoningTokens);

    public async Task<PaperSecondRead?> ReadPageAsync(
        string userId, Guid attemptId, int pageNo, byte[] imageBytes, string mimeType, CancellationToken ct)
    {
        if (imageBytes.Length == 0 || !mimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) return null;
        var route = await ResolveRouteAsync(null, ct);
        if (route is null) return null;

        var images = new List<AiProviderImageAttachment> { new() { MimeType = mimeType, Data = imageBytes, FileName = $"page-{pageNo}" } };
        var requestHash = Convert.ToHexString(SHA256.HashData(imageBytes));

        var budget = Tunables.WritingPaperReadMaxTokens.Value;
        var (first, replay) = await ReadOnceAsync(budget);
        if (!replay) return first;

        // The reply stopped early, or the budget went on thinking and nothing came back: one replay with a larger budget.
        // Any other fault still fails the second read.
        var largerBudget = Tunables.WritingPaperReadRetryMaxTokens.Value;
        if (largerBudget <= budget) return first;
        var (second, _) = await ReadOnceAsync(largerBudget);
        if (second is null) return first is null ? null : first with { Calls = 2 };
        return first is null || second.Complete || second.Text.Length >= first.Text.Length
            ? second with { Calls = 2 }
            : first with { Calls = 2 };

        async Task<(PaperSecondRead? Read, bool Replay)> ReadOnceAsync(int maxTokens)
        {
            var (call, emptyReply) = await CallOnceAsync(
                userId, $"wpp:{attemptId:N}:{pageNo}:{Guid.NewGuid().ToString("N")[..12]}", "writing_paper_page",
                AiFeatureCodes.OcrWritingVerifyRead, WritingPaperSourceCheck.ReadPromptVersion, "paper.read2",
                WritingPaperSourceCheck.ReadSystemPrompt, WritingPaperSourceCheck.ReadUserPrompt, images, requestHash, route, maxTokens, attemptId, pageNo, ct);
            if (call is null) return (null, emptyReply);

            var parsed = WritingPaperSourceCheck.ParseRead(call.Text);
            var finishedNormally = call.FinishReason is null or "stop";
            // A JSON reply that was cut off kept only its finished lines: that is an incomplete read, replayed once.
            var complete = finishedNormally && !parsed.Truncated;
            if (parsed.Lines.Count == 0 && parsed.Text.Length == 0) return (null, !finishedNormally);
            var read = new PaperSecondRead(
                parsed.Text, call.FinishReason, complete, maxTokens, call.ReasoningTokens, Calls: 1,
                parsed.Structured ? parsed.Lines : null, parsed.Page);
            return (read, !complete);
        }
    }

    public async Task<PaperSourceCheck?> CheckTranscriptAsync(
        string userId, Guid attemptId, IReadOnlyList<PaperCheckImage> pages, PaperSourceCheckRequest request, CancellationToken ct)
    {
        var usable = pages.Where(p => p.Bytes.Length > 0 && p.MimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)).ToList();
        if (usable.Count == 0 || string.IsNullOrWhiteSpace(request.Transcript)) return null;
        var route = await ResolveRouteAsync(Tunables.WritingPaperSourceCheckModel.Value, ct);
        if (route is null) return null;

        var images = usable
            .Select(p => new AiProviderImageAttachment { MimeType = p.MimeType, Data = p.Bytes, FileName = $"page-{p.PageNo}" })
            .ToList();
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var p in usable) sha.AppendData(p.Bytes);
        sha.AppendData(System.Text.Encoding.UTF8.GetBytes(request.Mode + "\n" + request.Transcript));
        var requestHash = Convert.ToHexString(sha.GetHashAndReset());
        var userPrompt = WritingPaperSourceCheck.BuildCheckPrompt(request, usable.Select(p => p.PageNo).ToList());

        var budget = Tunables.WritingPaperSourceCheckMaxTokens.Value;
        var calls = 0;
        for (var round = 0; round < 2; round++)
        {
            calls++;
            var (call, _) = await CallOnceAsync(
                userId, $"wpc:{attemptId:N}:{request.Mode}:{Guid.NewGuid().ToString("N")[..10]}", "writing_paper_attempt",
                AiFeatureCodes.OcrWritingSourceCheck, WritingPaperSourceCheck.CheckPromptVersion, "paper.srccheck",
                WritingPaperSourceCheck.CheckSystemPrompt, userPrompt, images, requestHash, route, budget, attemptId, 0, ct);
            var parsed = call is null ? null : WritingPaperSourceCheck.ParseCheck(call.Text, route.Model, calls, request.Items);
            if (parsed is not null) return parsed;
            // No usable verdict (cut off, empty, not JSON): one replay on the larger budget, then report "no check".
            var larger = Tunables.WritingPaperReadRetryMaxTokens.Value;
            if (larger <= budget) break;
            budget = larger;
        }
        return null;
    }

    public async Task<IReadOnlyList<PaperRegionResult>?> ReadRegionsAsync(
        string userId, Guid attemptId, IReadOnlyList<PaperCheckImage> pages, IReadOnlyList<PaperRegionRequest> regions, CancellationToken ct)
    {
        var usable = pages.Where(p => p.Bytes.Length > 0 && p.MimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)).ToList();
        if (usable.Count == 0 || regions.Count == 0) return null;
        var model = Tunables.WritingPaperCropReadModel.Value;
        if (string.IsNullOrWhiteSpace(model)) model = Tunables.WritingPaperSourceCheckModel.Value;
        var route = await ResolveRouteAsync(model, ct);
        if (route is null) return null;

        var images = usable
            .Select(p => new AiProviderImageAttachment { MimeType = p.MimeType, Data = p.Bytes, FileName = $"page-{p.PageNo}" })
            .ToList();
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var p in usable) sha.AppendData(p.Bytes);
        sha.AppendData(System.Text.Encoding.UTF8.GetBytes("cropread\n" + string.Join("|", regions.Select(r => $"{r.Id}:{r.Page}:{r.Kind}:{r.Before}:{r.After}"))));
        var requestHash = Convert.ToHexString(sha.GetHashAndReset());
        var userPrompt = WritingPaperSourceCheck.BuildCropReadPrompt(regions, usable.Select(p => p.PageNo).ToList());

        var budget = Tunables.WritingPaperCropReadMaxTokens.Value;
        for (var round = 0; round < 2; round++)
        {
            var (call, _) = await CallOnceAsync(
                userId, $"wpr:{attemptId:N}:{Guid.NewGuid().ToString("N")[..10]}", "writing_paper_attempt",
                AiFeatureCodes.OcrWritingSourceCheck, WritingPaperSourceCheck.CropReadPromptVersion, "paper.cropread",
                WritingPaperSourceCheck.CropReadSystemPrompt, userPrompt, images, requestHash, route, budget, attemptId, 0, ct);
            var parsed = call is null ? null : WritingPaperSourceCheck.ParseCropRead(call.Text, regions);
            if (parsed is not null) return parsed;
            // No usable reply (cut off, empty, not JSON): one replay on the larger budget, then report "no re-read".
            var larger = Tunables.WritingPaperReadRetryMaxTokens.Value;
            if (larger <= budget) break;
            budget = larger;
        }
        return null;
    }

    /// <summary>
    /// One physical provider call under its own lease and usage row. Returns (null, true) when the provider answered nothing
    /// on this budget (worth one replay), (null, false) on any other failure.
    /// </summary>
    private async Task<(CallResult? Result, bool EmptyReply)> CallOnceAsync(
        string userId, string resourceId, string resourceType, string featureCode, string promptVersion, string tracePrefix,
        string systemPrompt, string userPrompt, IReadOnlyList<AiProviderImageAttachment> images, string requestHash,
        Route route, int maxTokens, Guid attemptId, int pageNo, CancellationToken ct)
    {
        var lease = await recorder.BeginOperationAsync(new DirectAiOperationRequest
        {
            FeatureCode = featureCode,
            Module = "writing",
            UserId = userId,
            ResourceId = resourceId,
            ResourceType = resourceType,
            RequestHash = requestHash,
            PromptVersion = promptVersion,
            ModelRoute = Provider,
            OperationClass = AiBudgetClasses.ClassForFeature(featureCode),
            AllowRetryAfterFailure = true,
        }, ct);

        if (!lease.CanProceed)
        {
            logger.LogInformation("Paper vision call {Feature} not leased for attempt {AttemptId} page {Page}: {Reason}.", featureCode, attemptId, pageNo, lease.Reason);
            return (null, false);
        }

        try
        {
            var result = await DirectAiOperationReconciler.RunAsync<CallResult?>(recorder, lease, Provider, async () =>
            {
                var startedAt = clock.GetUtcNow();
                var sw = Stopwatch.StartNew();
                var context = new AiUsageContext(
                    UserId: userId,
                    AuthAccountId: null,
                    TenantId: null,
                    FeatureCode: featureCode,
                    RulebookVersion: null,
                    PromptTemplateId: promptVersion,
                    SystemPrompt: systemPrompt,
                    UserPrompt: null,
                    StartedAt: startedAt);

                try
                {
                    var completion = await new RegistryBackedProvider(httpClientFactory, registry, providerOptions).CompleteAsync(
                        new AiProviderRequest
                        {
                            ProviderCode = Provider,
                            Model = route.Model,
                            SystemPrompt = systemPrompt,
                            UserPrompt = userPrompt,
                            Temperature = 0,
                            MaxTokens = maxTokens,
                            ApiKeyOverride = route.ApiKey,
                            BaseUrlOverride = route.BaseUrl,
                            Messages =
                            [
                                new AiChatMessage { Role = "system", Content = systemPrompt },
                                new AiChatMessage
                                {
                                    Role = "user",
                                    Content = userPrompt,
                                    ImageAttachments = images.ToList(),
                                },
                            ],
                        },
                        ct);
                    sw.Stop();

                    var text = (completion.Text ?? string.Empty).Trim();
                    var usage = completion.Usage;
                    var finish = string.IsNullOrWhiteSpace(completion.FinishReason) ? null : completion.FinishReason.Trim().ToLowerInvariant();
                    var reasoning = usage?.ReasoningTokens ?? 0;
                    var cost = usage is null
                        ? 0m
                        : route.PromptPrice * usage.PromptTokens / 1000m
                          + route.CompletionPrice * usage.CompletionTokens / 1000m;
                    var usageId = await recorder.RecordSuccessAsync(
                        context, Provider, route.Model, usage, (int)sw.ElapsedMilliseconds,
                        $"{tracePrefix} finish={finish ?? "unknown"} budget={maxTokens} thinking={reasoning}", cost, CancellationToken.None,
                        operationId: lease.OperationId, attemptNumber: lease.AttemptNumber);
                    await recorder.CompleteOperationAsync(
                        lease.OperationId!, AiOperationState.Completed, usageId,
                        Provider, route.Model, CancellationToken.None, lease.BudgetReservation);
                    return text.Length == 0 ? null : new CallResult(text, finish, reasoning);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    sw.Stop();
                    await recorder.RecordFailureAsync(
                        context, Provider, route.Model, AiCallOutcome.ProviderError,
                        // The real class (provider_429, provider_quota_exhausted, provider_auth, provider_5xx ...), so the
                        // daily report can tell a billing problem from an outage instead of one catch-all code.
                        OetLearner.Api.Services.Rulebook.AiGatewayService.ClassifyError(ex), $"Paper vision call failed ({ex.GetType().Name}).",
                        (int)sw.ElapsedMilliseconds, $"{tracePrefix}.failed budget={maxTokens}", CancellationToken.None,
                        operationId: lease.OperationId, attemptNumber: lease.AttemptNumber);
                    throw;
                }
            }, ct);
            return (result, result is null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (InvalidOperationException ex) when (IsEmptyOrTruncatedReply(ex))
        {
            logger.LogInformation("Paper vision call {Feature} for attempt {AttemptId} page {Page} answered nothing on {Budget} tokens.", featureCode, attemptId, pageNo, maxTokens);
            return (null, true);
        }
        catch (Exception ex)
        {
            // An extra safeguard: its failure holds the attempt (the gate or the photo check fails closed), it never fails the upload.
            logger.LogWarning(ex, "Paper vision call {Feature} failed for attempt {AttemptId} page {Page}.", featureCode, attemptId, pageNo);
            return (null, false);
        }
    }
}

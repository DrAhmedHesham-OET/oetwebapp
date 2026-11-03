using System.Diagnostics;
using System.Security.Cryptography;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Writing.Paper;

/// <summary>
/// The independent SECOND READ of a handwritten Writing page (Paper-Based Writing,
/// docs/WRITING-PAPER-BASED.md section 3). A direct vision call on the Gemini text row
/// (<c>gemini-text</c>, OpenAI-compatible endpoint), recorded as one <c>AiUsageRecord</c> under
/// <see cref="AiFeatureCodes.OcrWritingVerifyRead"/>. It is not a pipeline stage and not
/// feature-routable: it never touches the saved grading order.
///
/// <para>
/// It only transcribes. The prompt forbids correcting, completing or improving the candidate's
/// words; illegible text is marked <c>[?]</c> and struck-through text <c>[crossed out: ...]</c>.
/// A null result means "no second read" (row inactive, keyless, refused or failed) and is never
/// an error for the caller: the confidence gate then judges the page on read 1 alone.
/// </para>
///
/// <para>
/// A reply that stops early is an INCOMPLETE read, never a disagreement. The model's thinking counts against the output
/// budget (measured 2026-11-04: on a 4,000-token budget every 24-40 s call answered at most 160 visible tokens, about 45%
/// of a full page, and only 5-21 s calls answered more), so a stop other than <c>stop</c> is replayed once on a larger
/// budget and the outcome is recorded: <see cref="PaperSecondRead"/> for the gate, and the finish reason, budget and
/// thinking tokens in the call's <c>AiUsageRecord.PolicyTrace</c>.
/// </para>
/// </summary>
public interface IWritingPaperVisionReader
{
    /// <summary>The provider row that serves the second read exists, is active and holds a key.</summary>
    Task<bool> IsConfiguredAsync(CancellationToken ct);

    /// <summary>The verbatim transcription of one page image, or null when no second read could be made.</summary>
    Task<PaperSecondRead?> ReadPageAsync(string userId, Guid attemptId, int pageNo, byte[] imageBytes, string mimeType, CancellationToken ct);

    string ProviderCode { get; }
}

/// <summary>One page's second read.</summary>
/// <param name="FinishReason">The provider's finish reason for this text (<c>stop</c>, <c>length</c>, ...); null when it gave none.</param>
/// <param name="Complete">False when the provider says the reply stopped before the end of the page.</param>
/// <param name="BudgetTokens">The output budget of the call that produced this text.</param>
/// <param name="ReasoningTokens">Thinking tokens that call reported outside its visible output.</param>
/// <param name="Calls">Physical provider calls made for this page, each with its own usage row.</param>
public sealed record PaperSecondRead(string Text, string? FinishReason, bool Complete, int BudgetTokens, int ReasoningTokens, int Calls);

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

    private const string SystemPrompt =
        "You transcribe photographs of handwritten pages. Output ONLY the text exactly as written on the page.\n" +
        "Rules (non-negotiable):\n" +
        "1. Transcribe verbatim. Never correct spelling, grammar, tense, punctuation or abbreviations. Keep every error the writer made.\n" +
        "2. Never add, remove, reorder, summarise or improve anything. Never complete a word you cannot see.\n" +
        "3. Keep paragraph breaks and line order as written. Keep numbers, doses, units, dates and abbreviations (for example QD, QID, OD, OS, mg, mcg) exactly as written.\n" +
        "4. If a word, number or abbreviation is not clearly legible, write [?] in its place. Never guess a clinical value.\n" +
        "5. Text the writer struck through must be written as [crossed out: the struck text].\n" +
        "6. Do not describe the image. Do not add commentary, headings, labels or markdown.";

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

    public async Task<PaperSecondRead?> ReadPageAsync(
        string userId, Guid attemptId, int pageNo, byte[] imageBytes, string mimeType, CancellationToken ct)
    {
        if (imageBytes.Length == 0 || !mimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) return null;

        var row = await registry.FindByCodeAsync(Provider, ct);
        if (row is null || !row.IsActive) return null;
        var apiKey = await registry.GetPlatformKeyAsync(Provider, ct);
        if (string.IsNullOrWhiteSpace(apiKey)) return null;

        var baseUrl = string.IsNullOrWhiteSpace(row.BaseUrl) ? null : row.BaseUrl.Trim().TrimEnd('/');
        if (baseUrl is not null && AiProviderConnectionTester.GetUnsafeBaseUrlReason(baseUrl) is { } unsafeReason)
        {
            logger.LogWarning("Paper second read skipped: provider base URL refused ({Reason}).", unsafeReason);
            return null;
        }

        var model = string.IsNullOrWhiteSpace(row.DefaultModel) ? DefaultModel : row.DefaultModel;
        var requestHash = Convert.ToHexString(SHA256.HashData(imageBytes));
        var promptPrice = row.PricePer1kPromptTokens;
        var completionPrice = row.PricePer1kCompletionTokens;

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

        // One physical provider call under its own lease and usage row.
        async Task<(PaperSecondRead? Read, bool Replay)> ReadOnceAsync(int maxTokens)
        {
            var resourceId = $"wpp:{attemptId:N}:{pageNo}:{Guid.NewGuid().ToString("N")[..12]}";
            var lease = await recorder.BeginOperationAsync(new DirectAiOperationRequest
            {
                FeatureCode = AiFeatureCodes.OcrWritingVerifyRead,
                Module = "writing",
                UserId = userId,
                ResourceId = resourceId,
                ResourceType = "writing_paper_page",
                RequestHash = requestHash,
                PromptVersion = "paper-read2.v1",
                ModelRoute = Provider,
                OperationClass = AiBudgetClasses.ClassForFeature(AiFeatureCodes.OcrWritingVerifyRead),
                AllowRetryAfterFailure = true,
            }, ct);

            if (!lease.CanProceed)
            {
                logger.LogInformation("Paper second read not leased for attempt {AttemptId} page {Page}: {Reason}.", attemptId, pageNo, lease.Reason);
                return (null, false);
            }

            try
            {
                var read = await DirectAiOperationReconciler.RunAsync<PaperSecondRead?>(recorder, lease, Provider, async () =>
                {
                    var startedAt = clock.GetUtcNow();
                    var sw = Stopwatch.StartNew();
                    var context = new AiUsageContext(
                        UserId: userId,
                        AuthAccountId: null,
                        TenantId: null,
                        FeatureCode: AiFeatureCodes.OcrWritingVerifyRead,
                        RulebookVersion: null,
                        PromptTemplateId: "paper-read2.v1",
                        SystemPrompt: SystemPrompt,
                        UserPrompt: null,
                        StartedAt: startedAt);

                    try
                    {
                        var completion = await new RegistryBackedProvider(httpClientFactory, registry, providerOptions).CompleteAsync(
                            new AiProviderRequest
                            {
                                ProviderCode = Provider,
                                Model = model,
                                SystemPrompt = SystemPrompt,
                                UserPrompt = "Transcribe this handwritten page.",
                                Temperature = 0,
                                MaxTokens = maxTokens,
                                ApiKeyOverride = apiKey,
                                BaseUrlOverride = baseUrl,
                                Messages =
                                [
                                    new AiChatMessage { Role = "system", Content = SystemPrompt },
                                    new AiChatMessage
                                    {
                                        Role = "user",
                                        Content = "Transcribe this handwritten page.",
                                        ImageAttachments =
                                        [
                                            new AiProviderImageAttachment { MimeType = mimeType, Data = imageBytes, FileName = $"page-{pageNo}" },
                                        ],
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
                            : promptPrice * usage.PromptTokens / 1000m
                              + completionPrice * usage.CompletionTokens / 1000m;
                        var usageId = await recorder.RecordSuccessAsync(
                            context, Provider, model, usage, (int)sw.ElapsedMilliseconds,
                            $"paper.read2 finish={finish ?? "unknown"} budget={maxTokens} thinking={reasoning}", cost, CancellationToken.None,
                            operationId: lease.OperationId, attemptNumber: lease.AttemptNumber);
                        await recorder.CompleteOperationAsync(
                            lease.OperationId!, AiOperationState.Completed, usageId,
                            Provider, model, CancellationToken.None, lease.BudgetReservation);
                        return text.Length == 0
                            ? null
                            : new PaperSecondRead(text, finish, finish is null or "stop", maxTokens, reasoning, Calls: 1);
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        sw.Stop();
                        await recorder.RecordFailureAsync(
                            context, Provider, model, AiCallOutcome.ProviderError,
                            // The real class (provider_429, provider_quota_exhausted, provider_auth, provider_5xx ...), so the
                            // daily report can tell a billing problem from an outage instead of one catch-all code.
                            OetLearner.Api.Services.Rulebook.AiGatewayService.ClassifyError(ex), $"Second read failed ({ex.GetType().Name}).",
                            (int)sw.ElapsedMilliseconds, $"paper.read2.failed budget={maxTokens}", CancellationToken.None,
                            operationId: lease.OperationId, attemptNumber: lease.AttemptNumber);
                        throw;
                    }
                }, ct);
                return (read, read is { Complete: false });
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (InvalidOperationException ex) when (IsEmptyOrTruncatedReply(ex))
            {
                logger.LogInformation("Paper second read for attempt {AttemptId} page {Page} answered nothing on {Budget} tokens.", attemptId, pageNo, maxTokens);
                return (null, true);
            }
            catch (Exception ex)
            {
                // The second read is an extra safeguard: its failure holds the attempt through the gate, it never fails the upload.
                logger.LogWarning(ex, "Paper second read failed for attempt {AttemptId} page {Page}.", attemptId, pageNo);
                return (null, false);
            }
        }
    }
}

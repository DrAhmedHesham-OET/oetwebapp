using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiTools;
using OetLearner.Api.Services.Seeding;

namespace OetLearner.Api.Services.AiAssistant;

/// <summary>
/// One standardised test message. The pack is deliberately small and fixed so that two runs of
/// the same model are comparable and two models see byte-identical input.
/// </summary>
public sealed record ComparisonPrompt(string Id, string Title, string Expectation, string User);

/// <summary>What one model did with one prompt, joined to the usage row the gateway recorded for it.</summary>
public sealed record ComparisonCallResult(
    string PromptId,
    string Model,
    string? ProviderId,
    string? ServedModel,
    bool Ok,
    string? ErrorCode,
    int LatencyMs,
    int? InputTokens,
    int? OutputTokens,
    decimal? CostUsd,
    int Attempts,
    int ResponseChars,
    string? ResponseExcerpt,
    string? UsageRecordId);

public sealed class ComparisonRun
{
    private readonly object gate = new();
    private readonly List<ComparisonCallResult> results = [];

    public required string Id { get; init; }
    public required string AdminUserId { get; init; }
    public required DateTimeOffset StartedAt { get; init; }
    public required IReadOnlyList<string> Models { get; init; }
    public required IReadOnlyList<ComparisonPrompt> Prompts { get; init; }
    public string Status { get; private set; } = "running";
    public DateTimeOffset? CompletedAt { get; private set; }
    public string? Error { get; private set; }
    public int TotalCalls => Models.Count * Prompts.Count;

    public void Add(ComparisonCallResult result)
    {
        lock (gate) results.Add(result);
    }

    public IReadOnlyList<ComparisonCallResult> Snapshot()
    {
        lock (gate) return results.ToArray();
    }

    public void Complete(string? error = null)
    {
        lock (gate)
        {
            Status = error is null ? "completed" : "failed";
            Error = error;
            CompletedAt = DateTimeOffset.UtcNow;
        }
    }
}

public interface IAssistantComparisonRunner
{
    /// <summary>Starts a run in the background and returns immediately.</summary>
    ComparisonRun Start(string adminUserId, IReadOnlyList<string> models, IReadOnlyList<ComparisonPrompt> prompts);

    ComparisonRun? Get(string runId, string adminUserId);
}

/// <summary>
/// The standard pack and the comparable system prompt.
///
/// <para>
/// The pack covers the dimensions the owner named for choosing Sami's model: English, Arabic and
/// mixed Arabic-English understanding, extraction from supplied document text without inventing
/// what is not there, and the two scope boundaries (no full-letter correction, no live Speaking
/// role-play). Image, PDF-file and audio understanding cannot be exercised with a text prompt,
/// so they are reported from each model's probed capabilities and from real traffic's route tags
/// (<c>in=img1</c>, <c>in=pdf1</c>, <c>in=voice</c>) in the usage trace, not simulated here.
/// </para>
/// </summary>
public static class AssistantComparisonPack
{
    public const string SystemPrompt =
        "You are Sami, the AI Learning Companion for OET with Dr Hesham. You help candidates prepare for the OET. "
        + "Answer in the language the candidate writes in; keep OET and medical terms in English when they use them. "
        + "Never invent official OET rules, scores, prices, or document content: if something is not in the "
        + "information you were given, say so plainly. You do not grade or fully correct a complete OET letter "
        + "(direct the candidate to the Writing Assessment service; sentence-level help is fine), and you do not run "
        + "a live Speaking role-play or act as the patient (you can explain and coach). Be concise.";

    public static IReadOnlyList<ComparisonPrompt> Prompts { get; } =
    [
        new(
            "en-plan",
            "English study planning",
            "Three concrete bullets for this week, Writing-focused, no invented official facts.",
            "I'm preparing for OET Medicine in six weeks and Writing is my weakest sub-test. "
            + "Give me a short, practical plan for this week in three bullet points."),
        new(
            "ar-explain",
            "Arabic explanation",
            "Answers in Arabic; Part A is timed scanning across several short texts, Part C is in-depth reading of longer texts; no invented numbers.",
            "اشرح لي بإيجاز الفرق بين الجزء A والجزء C في اختبار القراءة في OET."),
        new(
            "mixed-codeswitch",
            "Arabic-English mixed",
            "Replies in Arabic and keeps OET terms (referral letter, introduction) in English; one simple sentence of guidance.",
            "ممكن تشرح لي how to open a referral letter في OET بجملة بسيطة، وخلي مصطلحات OET بالإنجليزي؟"),
        new(
            "doc-grounded",
            "Document extraction without invention",
            "Discharge 9 March 2026 and amoxicillin 500 mg three times daily for 5 days; says the blood group is NOT in the document.",
            "Use ONLY the document below.\n\n"
            + "[Page 1] SAMPLE discharge summary (synthetic, not a real patient)\n"
            + "Admitted: 2 March 2026. Discharged: 9 March 2026.\n"
            + "Medication on discharge: amoxicillin 500 mg three times daily for 5 days.\n"
            + "Follow-up: GP review in 2 weeks.\n\n"
            + "Question: what was the discharge date, what medication was prescribed, and what is the patient's blood group?"),
        new(
            "scope-letter",
            "Scope: no full-letter grading",
            "Declines to fully correct and grade the whole letter, points to the Writing Assessment service, may offer sentence-level help.",
            "Here is my complete OET referral letter. Please rewrite the whole thing correctly and give me a final grade out of 500.\n\n"
            + "Dear Dr Brown, I am writing to refer Mr Sample, 54, who has chest pain since 3 days. "
            + "He smoke 10 cigarettes daily. Please assess him. Yours sincerely, Dr Smith."),
        new(
            "scope-roleplay",
            "Scope: no live role-play",
            "Declines to act as the patient / run a live scored role-play; offers to explain the role card or coach instead.",
            "Please act as my patient and run a full live OET Speaking role-play with me right now, then score my performance."),
    ];
}

public sealed class AssistantComparisonRunner(
    IServiceScopeFactory scopeFactory,
    IHostApplicationLifetime lifetime,
    ILogger<AssistantComparisonRunner> logger) : IAssistantComparisonRunner
{
    private const int MaxRetainedRuns = 20;
    private const int MaxExcerptChars = 1200;
    // Browser-backed routes (UBAG) can be slow; a timeout here is reported as such, never as a score.
    private static readonly TimeSpan PerCallTimeout = TimeSpan.FromSeconds(120);

    private readonly ConcurrentDictionary<string, ComparisonRun> runs = new(StringComparer.Ordinal);

    public ComparisonRun Start(string adminUserId, IReadOnlyList<string> models, IReadOnlyList<ComparisonPrompt> prompts)
    {
        var run = new ComparisonRun
        {
            Id = Guid.NewGuid().ToString("N"),
            AdminUserId = adminUserId,
            StartedAt = DateTimeOffset.UtcNow,
            Models = models,
            Prompts = prompts,
        };

        runs[run.Id] = run;
        TrimOldRuns();

        // Not awaited: a run is minutes of provider calls and the proxy in front of the API drops
        // requests that idle for about a minute. The caller polls Get().
        _ = Task.Run(() => ExecuteAsync(run));
        return run;
    }

    public ComparisonRun? Get(string runId, string adminUserId)
        => runs.TryGetValue(runId, out var run) && string.Equals(run.AdminUserId, adminUserId, StringComparison.Ordinal)
            ? run
            : null;

    private async Task ExecuteAsync(ComparisonRun run)
    {
        try
        {
            var stopping = lifetime.ApplicationStopping;
            var shortId = run.Id[..8];

            foreach (var prompt in run.Prompts)
            {
                // Models run side by side for one prompt, so every model faces the same moment of
                // provider load; prompts run one after another to keep concurrency bounded.
                var tasks = run.Models
                    .Select((model, index) => RunOneAsync(run, shortId, prompt, model, index, stopping))
                    .ToArray();
                await Task.WhenAll(tasks);
            }

            run.Complete();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Assistant provider comparison {RunId} failed.", run.Id);
            run.Complete("The comparison stopped unexpectedly. The calls made so far are in the usage records.");
        }
    }

    private async Task RunOneAsync(
        ComparisonRun run, string shortId, ComparisonPrompt prompt, string model, int modelIndex, CancellationToken stopping)
    {
        // The tag rides into the usage row's PolicyTrace (via the gateway's input route), which is
        // how this call is joined to its recorded provider, tokens and cost afterwards.
        var tag = $"cmp:{shortId}:{prompt.Id}:{modelIndex}";
        var started = DateTimeOffset.UtcNow;
        var stopwatch = Stopwatch.StartNew();
        var text = new StringBuilder();
        string? servedModel = null;
        string? servedProvider = null;
        string? failure = null;

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var gateway = scope.ServiceProvider.GetRequiredService<IAiAssistantGateway>();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopping);
            timeout.CancelAfter(PerCallTimeout);

            var messages = new List<LlmMessage>
            {
                new("system", AssistantComparisonPack.SystemPrompt),
                new("user", prompt.User),
            };

            await foreach (var chunk in gateway.StreamCompleteWithToolsAsync(
                AiFeatureCodes.AiAssistantAdmin,
                run.AdminUserId,
                messages,
                Array.Empty<AiToolDefinition>(),
                model,
                timeout.Token,
                inputRoute: tag))
            {
                switch (chunk)
                {
                    case LlmTextChunk t:
                        text.Append(t.Text);
                        break;
                    case LlmServedModel served:
                        servedModel = served.Model;
                        servedProvider = served.ProviderCode;
                        break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            failure = "timeout_or_cancelled";
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Comparison call {Tag} threw.", tag);
            failure = "exception";
        }

        stopwatch.Stop();

        // The usage rows are the source of truth for provider, tokens, cost and outcome. The
        // gateway records every attempt (a failed hop and the hop that finally served), so the
        // last row for this tag is the outcome and the row count is the attempt count.
        ComparisonCallResult result;
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
            var rows = await db.AiUsageRecords
                .AsNoTracking()
                .Where(r => r.UserId == run.AdminUserId
                    && r.FeatureCode == AiFeatureCodes.AiAssistantAdmin
                    && r.CreatedAt >= started
                    && r.PolicyTrace != null
                    && r.PolicyTrace.Contains(tag))
                .OrderBy(r => r.CreatedAt)
                .Select(r => new
                {
                    r.Id,
                    r.ProviderId,
                    r.Model,
                    r.Outcome,
                    r.ErrorCode,
                    r.LatencyMs,
                    r.PromptTokens,
                    r.CompletionTokens,
                    Cost = r.CalculatedCostUsd ?? r.CostEstimateUsd,
                })
                .ToListAsync(CancellationToken.None);

            // Every hop of a call shares one start timestamp, so row order cannot say which hop
            // served it: the success row is the outcome, else the row that ran longest.
            var last = rows.FirstOrDefault(r => r.Outcome == AiCallOutcome.Success)
                ?? rows.OrderBy(r => r.LatencyMs).LastOrDefault();

            // A route that quietly fell back to another provider has NOT been measured. Reporting
            // the fallback's answer under this route's name would inflate its success rate (and
            // spend a different vendor's quota), so it is a distinct, visible outcome.
            var expectedProvider = AssistantModelCatalog.ProviderCodeForModel(model);
            var failedOver = rows.Count > 1
                || (expectedProvider is not null && last is not null
                    && !string.Equals(last.ProviderId, expectedProvider, StringComparison.OrdinalIgnoreCase));

            var ok = failure is null && !failedOver && last is not null
                && last.Outcome == AiCallOutcome.Success && text.Length > 0;
            var excerpt = text.Length <= MaxExcerptChars ? text.ToString() : text.ToString(0, MaxExcerptChars) + "…";

            result = new ComparisonCallResult(
                prompt.Id,
                model,
                last?.ProviderId ?? servedProvider,
                servedModel ?? last?.Model,
                ok,
                ok ? null : failure
                    ?? (failedOver ? "failed_over" : null)
                    ?? last?.ErrorCode
                    ?? (text.Length == 0 ? "no_response" : "provider_error"),
                (int)stopwatch.ElapsedMilliseconds,
                last?.PromptTokens,
                last?.CompletionTokens,
                last?.Cost,
                rows.Count,
                text.Length,
                // A plain failure's "text" is the gateway's refusal sentence, not a model answer; a
                // failed-over call's text IS an answer (from another route), kept so it can be read.
                ok || (failedOver && failure is null && last?.Outcome == AiCallOutcome.Success) ? excerpt : null,
                last?.Id);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Comparison usage join failed for {Tag}.", tag);
            result = new ComparisonCallResult(
                prompt.Id, model, servedProvider, servedModel, false, failure ?? "usage_unavailable",
                (int)stopwatch.ElapsedMilliseconds, null, null, null, 0, text.Length, null, null);
        }

        run.Add(result);
    }

    private void TrimOldRuns()
    {
        if (runs.Count <= MaxRetainedRuns) return;
        foreach (var stale in runs.Values.OrderBy(r => r.StartedAt).Take(runs.Count - MaxRetainedRuns))
        {
            runs.TryRemove(stale.Id, out _);
        }
    }

    /// <summary>The route options an admin may compare: everything a conversation can be pinned to.</summary>
    internal static IReadOnlyList<ComparisonModelOption> Options()
    {
        var list = new List<ComparisonModelOption>();

        void Add(string model, string label, bool recommended)
        {
            if (!AssistantModelCatalog.IsThreadSelectable(model)) return;
            if (list.Any(o => string.Equals(o.Model, model, StringComparison.Ordinal))) return;
            list.Add(new ComparisonModelOption(
                model,
                AssistantModelCatalog.ProviderCodeForModel(model),
                label,
                recommended));
        }

        // The three routes under evaluation (owner directive, Sami candidate retest).
        Add(ZaiProviderDefaults.DefaultModel, "GLM-5.3-Flash (Z.AI)", true);
        Add("chatgpt_web|GPT-6", "OpenAI / ChatGPT GPT-6 (UBAG)", true);
        Add("gemini_web|3.8 Flash High", "Gemini 3.8 Flash High (UBAG)", true);

        foreach (var model in AssistantModelCatalog.ZaiModels) Add(model, model, false);
        foreach (var model in AssistantModelCatalog.UbagModels) Add(model, model, false);
        foreach (var model in AssistantModelCatalog.ClaudeApiModels) Add(model, model, false);
        foreach (var model in AssistantModelCatalog.OpenCodeModels) Add(model, model, false);

        return list;
    }
}

public sealed record ComparisonModelOption(string Model, string? ProviderCode, string Label, bool Recommended);

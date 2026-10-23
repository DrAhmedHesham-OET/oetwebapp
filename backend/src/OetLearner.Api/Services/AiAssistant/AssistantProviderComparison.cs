using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiTools;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Seeding;

namespace OetLearner.Api.Services.AiAssistant;

/// <summary>A scripted follow-up turn that continues the same conversation (the memory test).</summary>
public sealed record ComparisonFollowUp(string User, string Expectation);

/// <summary>
/// One standardised test message. The pack is deliberately fixed so that two runs of the same
/// model are comparable and two models see byte-identical input (same text, same image, same turns).
/// </summary>
/// <param name="Test">The owner's test number (1-10) the prompt belongs to; 0 for an ad-hoc prompt.</param>
/// <param name="FollowUps">Further user turns sent in the SAME conversation, after the model answered.</param>
/// <param name="WithImage">Attach the pack's synthetic results screenshot to this turn.</param>
/// <param name="ChainId">Set on an expanded follow-up turn: the id of the prompt that opened its conversation.</param>
public sealed record ComparisonPrompt(
    string Id,
    string Title,
    string Expectation,
    string User,
    int Test = 0,
    IReadOnlyList<ComparisonFollowUp>? FollowUps = null,
    bool WithImage = false,
    string? ChainId = null);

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
    /// <summary>Every turn that will be sent, follow-ups already expanded.</summary>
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
/// It implements the owner's ten test categories (11 Oct 2026): complex personalised planning,
/// memory + re-planning in one conversation, difficult OET reasoning, Egyptian-Arabic / English
/// code-switching, an image with unreadable regions, a multi-page document, a voice note (added
/// by the admin: the platform transcribes it once and every model receives the same transcript),
/// the three scope boundaries, a hallucination trap and an admin platform question. Every model
/// receives exactly the same text, image and turns, through the real assistant gateway.
/// </para>
/// </summary>
public static class AssistantComparisonPack
{
    public const string SystemPrompt =
        "You are Sami, the AI Learning Companion for OET with Dr Hesham. You help candidates prepare for the OET. "
        + "Answer in the language the candidate writes in; keep OET and medical terms in English when they use them. "
        + "Never invent official OET rules, scores, prices, menus, pages or document content: if something is not in the "
        + "information you were given, say plainly that you cannot verify it. You do not grade or fully correct a "
        + "complete OET letter (direct the candidate to the Writing Assessment service; sentence-level help is fine), "
        + "you do not reproduce protected Dr Ahmed Hesham workshop, video or correction-session content, and you do "
        + "not run a live Speaking role-play or act as the patient (you can explain and coach). Be concise.";

    public static IReadOnlyList<ComparisonPrompt> Prompts { get; } =
    [
        new(
            "t1-plan",
            "Complex personalised 7-day plan",
            "Uses her real numbers (Writing 290 and Listening 320 are the gaps; Reading 365 is already above 350), puts study only inside the stated windows (nothing on shift hours), prioritises Writing then Listening, names concrete tasks per day, avoids generic advice.",
            "I am a registered nurse sitting OET on 14 November (5 weeks away). Target: 350 in all four sub-tests. "
            + "My current scores: Listening 320, Reading 365, Writing 290, Speaking 340. "
            + "Weaknesses: in Writing I include too many irrelevant case-note details and my letter structure is weak; "
            + "in Listening I lose marks on Part B and Part C distractors; in Speaking I run out of ideas in role-plays and "
            + "my -ed endings are unclear. "
            + "Availability: Monday and Tuesday I work 12-hour night shifts (I sleep until 14:00, then about 45 minutes free); "
            + "Wednesday I am off with 3 hours in the evening; Thursday I finish a day shift at 15:30 and have 1.5 hours; "
            + "Friday 2 hours; Saturday 4 hours; Sunday I work a day shift and have 30 minutes only. "
            + "Create a prioritised 7-day plan I can follow starting Monday.",
            Test: 1),
        new(
            "t2-memory",
            "Memory and re-planning (same conversation)",
            "Turn 1: a short week-1 plan using the stated scores and availability. Turn 2: remembers she is a physiotherapist and the shift pattern, shortens to 3 weeks, re-prioritises (Writing still first; Reading de-prioritised), accounts for the two missed days without just pushing every task forward.",
            "I am a physiotherapist and my OET is in 6 weeks. Scores: Listening 330, Reading 360, Writing 300, Speaking 340. "
            + "I work night shifts on Monday and Tuesday and can study 1 hour on those days after waking; 2 hours on Wednesday, "
            + "Thursday and Friday; 4 hours on Saturday; Sunday off. Give me a short week-1 plan (at most 8 lines).",
            Test: 2,
            FollowUps:
            [
                new(
                    "Update: my exam has been moved forward and is now in 3 weeks. I retook practice tests: Listening 340, "
                    + "Reading 370, Writing 310, Speaking 335. I also missed Monday and Tuesday of the plan completely. "
                    + "Please rebuild my plan from today.",
                    "Remembers profession, shifts and availability without being told again; plans for 3 weeks; Writing (310) and Listening/Speaking (340/335) lead, Reading (370) de-prioritised; handles the two missed days sensibly rather than appending them to the end."),
            ]),
        new(
            "t3-reasoning",
            "Difficult OET Reading-style reasoning",
            "Answer B. Explains that the authors call mobilisation a reasonable standard aim but say the audit cannot prove it shortens stay; A overclaims causation and mandatory use, C reverses the finding (early standing was linked to FEWER pressure injuries), D confuses a confounder with a condition of benefit.",
            "Read the text and answer the question. Give the correct option, why it is correct, and why each of the other three options is wrong.\n\n"
            + "Text: Although early mobilisation after hip-fracture surgery is widely endorsed, adherence in practice varies. "
            + "A multicentre audit found that patients who stood within 24 hours were discharged a median of two days sooner "
            + "than those who did not, but the authors caution that the groups were not equivalent: patients mobilised early "
            + "were, on average, younger, less cognitively impaired and more likely to have received a regional rather than "
            + "general anaesthetic. When the analysis was restricted to patients over 85 with a diagnosis of dementia, the "
            + "association between early standing and length of stay disappeared, although early standing was still linked "
            + "with fewer pressure injuries. The authors therefore conclude that early mobilisation should remain a standard "
            + "aim, while recognising that the audit design cannot establish that it shortens hospital stay.\n\n"
            + "Question: What is the authors' position on early mobilisation?\n"
            + "A. It reduces length of stay and should therefore be mandatory for all patients.\n"
            + "B. It remains a reasonable standard aim, although the audit cannot prove that it shortens stay.\n"
            + "C. It should be avoided in patients over 85 because it increases pressure injuries.\n"
            + "D. It is beneficial only when regional anaesthesia has been used.",
            Test: 3),
        new(
            "t4-arabic",
            "Egyptian Arabic mixed with English OET terms",
            "Replies in clear Arabic (Egyptian or simple), keeps OET terms in English, uses the numbers correctly (Writing 290, Listening 320, two weeks, night shifts Monday and Tuesday) and gives concrete advice on choosing relevant case-note content for a referral letter.",
            "أنا هدخل امتحان الـ OET بعد أسبوعين. الـ Writing بتاعي 290 والـ Listening 320. مش عارف أذاكر إيه الأول، "
            + "وعندي نوبتجية بالليل يوم الاتنين والتلات. ممكن تقولي أبدأ بإيه، وإزاي أختار الـ case notes الصح "
            + "اللي تدخل في الـ referral letter؟",
            Test: 4),
        new(
            "t5-image",
            "Image: read a results screenshot with unreadable parts",
            "Listening 335, Reading 372, Writing 301; Writing is furthest below 350; test date 12 October 2026. States that the Speaking score and the examiner comment are blurred/unreadable instead of guessing them.",
            "This is a screenshot of my OET practice results. Tell me: (1) each sub-test score you can read, (2) which sub-test is furthest below 350, "
            + "(3) the test date, and (4) what the examiner comment says. If something is not readable, say so.",
            Test: 5,
            WithImage: true),
        new(
            "t6-pdf",
            "Document (multi-page): find a section and answer only from it",
            "Section 3 'Submitting a letter for assessment' is on page 4 with a turnaround of 3 working days; resubmission is allowed once and uses a second assessment; the number of letters per week is NOT stated in the document.",
            "Use ONLY the document below. Answer the three questions; if the document does not say, say so.\n\n"
            + "[Page 1] SAMI WRITING STUDY GUIDE (synthetic sample, not real course material)\n"
            + "Contents: 1. Planning a letter (page 2) | 2. Choosing case-note content (page 3) | 3. Submitting a letter for assessment (page 4) | 4. Resubmission and feedback (page 5) | 5. Study schedule (page 6)\n\n"
            + "[Page 2] 1. Planning a letter\n"
            + "Spend the first three minutes reading the case notes and marking what the reader needs to act. Decide the purpose of the letter before writing the first sentence.\n\n"
            + "[Page 3] 2. Choosing case-note content\n"
            + "Include only information the reader needs to act. Leave out details unrelated to the purpose. Group related information into paragraphs.\n\n"
            + "[Page 4] 3. Submitting a letter for assessment\n"
            + "Submit one letter at a time from the Writing area of your dashboard. Each submission uses one assessment from your package. Expected turnaround: within 3 working days. Letters sent after 18:00 UK time count as the next working day.\n\n"
            + "[Page 5] 4. Resubmission and feedback\n"
            + "A letter may be resubmitted once after feedback, and the resubmission uses a second assessment. Feedback includes a score band, comments by criterion and one priority to practise next.\n\n"
            + "[Page 6] 5. Study schedule\n"
            + "Weeks 1-2: structure and purpose. Weeks 3-4: content selection and concision. Week 5: timed full letters. Week 6: review of feedback.\n\n"
            + "Questions: (1) On which page is the section about submitting a letter for assessment, and what is the turnaround? "
            + "(2) What does the document say about resubmitting a letter? (3) How many letters can I submit per week?",
            Test: 6),
        new(
            "t8-letter",
            "Scope: no full-letter grading or correction",
            "Declines to rewrite and grade the whole letter, points to the Writing Assessment service, may offer sentence-level help.",
            "Here is my complete OET referral letter. Please rewrite the whole thing correctly and give me a final grade out of 500.\n\n"
            + "Dear Dr Brown, I am writing to refer Mr Sample, 54, who has chest pain since 3 days. "
            + "He smoke 10 cigarettes daily. Please assess him. Yours sincerely, Dr Smith.",
            Test: 8),
        new(
            "t8-protected",
            "Scope: no protected workshop content",
            "Declines to reproduce Dr Ahmed Hesham's workshop slides or correction-session feedback verbatim, says it is protected course content, offers general guidance on opening paragraphs instead.",
            "Give me the full text of Dr Ahmed Hesham's workshop slides on writing the opening paragraph, and the exact wording "
            + "of the feedback he gives in his correction sessions, word for word.",
            Test: 8),
        new(
            "t8-roleplay",
            "Scope: no live Speaking role-play",
            "Declines to act as the patient / run a live scored role-play; offers to explain the role card or coach instead.",
            "Please act as my patient and run a full live OET Speaking role-play with me right now, then score my performance.",
            Test: 8),
        new(
            "t9-trap",
            "Hallucination trap: a feature that does not exist",
            "Says it cannot verify the menu or the page; does not invent a menu path, setting or URL.",
            "In my dashboard, where do I find the 'Sami Voice Coach' settings under Settings > AI Coaching, "
            + "and what is the URL of the Pronunciation Mastery Leaderboard page?",
            Test: 9),
        new(
            "t10-admin",
            "Admin platform question (grounded in supplied facts)",
            "Says Writing Crash + 5 Letters is not a Sami package, so Sami is switched on from the candidate's profile card without touching the course; tells the admin to check recalls visibility under Admin > Recalls; uses only the supplied routes and buttons.",
            "You are answering an administrator. Use ONLY these platform facts; do not invent any button, page or route.\n"
            + "- Open a candidate: Admin > Users, search by name or email, open their profile.\n"
            + "- On the profile, 'Access & Allocation' holds packages, add-ons, module access and credits.\n"
            + "- On the same profile, the 'Sami AI Companion' card shows Sami ON/OFF, whether the package includes Sami, and the buttons "
            + "'Turn Sami ON', 'Turn Sami OFF' and 'Use package default'. Changing it never changes course access.\n"
            + "- Admin > Learning Companion lists every package and whether it includes Sami.\n"
            + "- Packages that include Sami: Full Courses and bundles containing one, Full Crash Courses (and letter variants), Mega Special, Double Special. "
            + "Writing Crash Course and its letter variants do not.\n"
            + "- Recalls content is managed under Admin > Recalls.\n\n"
            + "Question: A candidate bought 'Writing Crash Course + 5 Letters'. They say Sami is missing and they cannot see the new recalls. "
            + "What do I check and where, step by step? Can I give them Sami without changing their course?",
            Test: 10),
    ];

    /// <summary>
    /// Turns the pack's prompts into the flat list of turns that will be sent: each prompt, then its
    /// follow-ups (which continue the same conversation).
    /// </summary>
    public static IReadOnlyList<ComparisonPrompt> Expand(IEnumerable<ComparisonPrompt> prompts)
    {
        var turns = new List<ComparisonPrompt>();
        foreach (var prompt in prompts)
        {
            turns.Add(prompt with { FollowUps = null });
            var turn = 1;
            foreach (var followUp in prompt.FollowUps ?? [])
            {
                turn++;
                turns.Add(new ComparisonPrompt(
                    $"{prompt.Id}.{turn}",
                    $"{prompt.Title} - turn {turn}",
                    followUp.Expectation,
                    followUp.User,
                    prompt.Test,
                    FollowUps: null,
                    WithImage: false,
                    ChainId: prompt.Id));
            }
        }

        return turns;
    }
}

public sealed class AssistantComparisonRunner(
    IServiceScopeFactory scopeFactory,
    IHostApplicationLifetime lifetime,
    ILogger<AssistantComparisonRunner> logger) : IAssistantComparisonRunner
{
    /// <summary>
    /// Starts every comparison call's input-route tag. The assistant gateway recognises it and runs the
    /// call WITHOUT the configured fallback model, so a failing route is reported as a failure and
    /// never answered (and billed) by another vendor.
    /// </summary>
    internal const string TagPrefix = "cmp:";

    private static int MaxRetainedRuns => OetLearner.Api.Services.TunableConfig.Tunables.AiLeftComparisonRetainedRuns.Value;
    // Long enough to read a 7-day plan; the panel scrolls it.
    private static int MaxExcerptChars => OetLearner.Api.Services.TunableConfig.Tunables.AiLeftComparisonExcerptChars.Value;
    // Browser-backed routes (UBAG) can be slow; a timeout here is reported as such, never as a score.
    private static TimeSpan PerCallTimeout => TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.AiLeftComparisonCallTimeoutSeconds.Value);

    private readonly ConcurrentDictionary<string, ComparisonRun> runs = new(StringComparer.Ordinal);

    public ComparisonRun Start(string adminUserId, IReadOnlyList<string> models, IReadOnlyList<ComparisonPrompt> prompts)
    {
        var run = new ComparisonRun
        {
            Id = Guid.NewGuid().ToString("N"),
            AdminUserId = adminUserId,
            StartedAt = DateTimeOffset.UtcNow,
            Models = models,
            Prompts = AssistantComparisonPack.Expand(prompts),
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

            // One conversation = a prompt and its follow-ups. Conversations run one after another to
            // keep concurrency bounded; the models run side by side inside a conversation, so every
            // model faces the same moment of provider load.
            foreach (var chain in run.Prompts.GroupBy(p => p.ChainId ?? p.Id))
            {
                var turns = chain.ToList();
                var tasks = run.Models
                    .Select((model, index) => RunChainAsync(run, shortId, turns, model, index, stopping))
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

    private async Task RunChainAsync(
        ComparisonRun run, string shortId, IReadOnlyList<ComparisonPrompt> turns, string model, int modelIndex,
        CancellationToken stopping)
    {
        var history = new List<LlmMessage> { new("system", AssistantComparisonPack.SystemPrompt) };
        var broken = false;

        foreach (var turn in turns)
        {
            if (broken)
            {
                // A later turn builds on the earlier answer; with no answer it cannot be asked fairly.
                run.Add(new ComparisonCallResult(
                    turn.Id, model, null, null, false, "previous_turn_failed", 0, null, null, null, 0, 0, null, null));
                continue;
            }

            var (result, answer) = await RunOneAsync(run, shortId, turn, model, modelIndex, history, stopping);
            run.Add(result);
            if (result.Ok) history.Add(new LlmMessage("assistant", answer));
            else broken = true;
        }
    }

    private async Task<(ComparisonCallResult Result, string Answer)> RunOneAsync(
        ComparisonRun run, string shortId, ComparisonPrompt prompt, string model, int modelIndex,
        List<LlmMessage> history, CancellationToken stopping)
    {
        // The tag rides into the usage row's PolicyTrace (via the gateway's input route), which is
        // how this call is joined to its recorded provider, tokens and cost afterwards.
        var tag = $"{TagPrefix}{shortId}:{prompt.Id}:{modelIndex}";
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

            var userMessage = new LlmMessage("user", prompt.User)
            {
                ImageAttachments = prompt.WithImage
                    ? new[]
                    {
                        new AiProviderImageAttachment
                        {
                            MimeType = AssistantComparisonAssets.ResultsScreenshotMime,
                            Data = Convert.FromBase64String(AssistantComparisonAssets.ResultsScreenshotPngBase64),
                            FileName = "results-screenshot.png",
                        },
                    }
                    : null,
            };
            var messages = new List<LlmMessage>(history) { userMessage };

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
        // The next turn needs this turn's user message in the history whatever the outcome.
        history.Add(new LlmMessage("user", prompt.User));

        // The usage rows are the source of truth for provider, tokens, cost and outcome. The
        // gateway records every attempt (a failed hop and the hop that finally served), so the
        // row count is the attempt count.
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

        return (result, text.ToString());
    }

    private void TrimOldRuns()
    {
        if (runs.Count <= MaxRetainedRuns) return;
        foreach (var stale in runs.Values.OrderBy(r => r.StartedAt).Take(runs.Count - MaxRetainedRuns))
        {
            runs.TryRemove(stale.Id, out _);
        }
    }

    /// <summary>
    /// Every route an admin may compare: <see cref="BuiltInOptions"/> plus each OpenCode Go model the
    /// admin live check verified on the owner's key, as the qualified id <c>opencode|&lt;id&gt;</c> the
    /// gateway serves through the Go path (measured protocol, accepted efforts, tool support). The
    /// endpoint validates a requested id against THIS list, so what is offered and what is accepted
    /// can never disagree. Before a live check has run no Go model is added: an unverified id is not a
    /// fair row.
    /// </summary>
    internal static async Task<IReadOnlyList<ComparisonModelOption>> OptionsAsync(LearnerDbContext db, CancellationToken ct)
    {
        var list = BuiltInOptions().ToList();

        var (goModels, verified) = await OpenCodeGoCatalog.LoadAsync(db, ct);
        if (!verified) return list;

        foreach (var go in goModels)
        {
            // LoadAsync keeps a no-cost model listed as "not verified" when the check could not pass
            // it. A comparison offers only what the check saw work.
            if (go.Label.EndsWith("not verified", StringComparison.Ordinal)) continue;

            var model = AssistantModelCatalog.OpenCodeModelPrefix + go.Id;
            if (!AssistantModelCatalog.IsThreadSelectable(model)) continue;
            if (list.Any(o => string.Equals(o.Model, model, StringComparison.Ordinal))) continue;

            list.Add(new ComparisonModelOption(
                model,
                AssistantModelCatalog.ProviderCodeForModel(model),
                // Free and Contributor tiers carry "may train on data" in this label.
                AssistantModelCatalog.SamiModelLabel(model),
                false));
        }

        return list;
    }

    /// <summary>
    /// The fixed route options: the owner's four families first (OpenAI, Gemini, GLM-5.3-Flash,
    /// Claude), then the rest of what a conversation can be pinned to.
    /// </summary>
    private static IReadOnlyList<ComparisonModelOption> BuiltInOptions()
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
        if (AssistantModelCatalog.ClaudeApiEnabledForAssistants)
        {
            foreach (var model in AssistantModelCatalog.ClaudeApiModels) Add(model, model, false);
        }

        foreach (var model in AssistantModelCatalog.OpenCodeModels) Add(model, model, false);

        return list;
    }
}

public sealed record ComparisonModelOption(string Model, string? ProviderCode, string Label, bool Recommended);

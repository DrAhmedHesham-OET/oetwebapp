using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Hubs;
using OetLearner.Api.Services.AiAssistant;
using OetLearner.Api.Services.Seeding;

namespace OetLearner.Api.Services.Companion;

/// <summary>Body of <c>POST /v1/admin/companion/live-run/start</c>.</summary>
/// <param name="UserId">The TEST learner (<c>LearnerUser.Id</c>) every question is asked as.</param>
/// <param name="ConfirmUserId">The same id typed again. Must equal <paramref name="UserId"/> exactly: the
/// run writes real conversations and can change the account's preferences, so the target is re-entered.</param>
/// <param name="Wordings">Any of <c>en</c>, <c>ar</c>, <c>mixed</c>. Empty means <c>en</c>.</param>
/// <param name="IntentIds">Only these canonical intents (stable ids). Empty means all 200.</param>
/// <param name="Confirm">Must be true: the run calls the paid AI provider on production.</param>
public sealed record SamiLiveRunStartRequest(
    string? UserId,
    string? ConfirmUserId,
    string[]? Wordings,
    string[]? IntentIds,
    bool Confirm = false);

/// <summary>One tool the assistant called during a turn (from the live event stream; the same rows are persisted).</summary>
public sealed record SamiLiveToolCall(string Name, string? Arguments, bool IsError);

/// <summary>One <see cref="AiUsageRecord"/> written for the test learner inside a turn's time window.</summary>
public sealed record SamiLiveUsage(
    string FeatureCode,
    string? Provider,
    string? Model,
    string Outcome,
    string? ErrorCode,
    int PromptTokens,
    int CompletionTokens,
    int LatencyMs,
    decimal CostUsd);

/// <summary>Everything captured for ONE assistant turn on the real candidate path.</summary>
public sealed record SamiLiveTurn
{
    public string Question { get; init; } = string.Empty;
    public string ThreadId { get; init; } = string.Empty;

    /// <summary>The learner message row (assisted, hint and unresolved navigation rows join on this).</summary>
    public string? UserMessageId { get; init; }

    /// <summary>The assistant answer row (deterministic navigation rows join on this).</summary>
    public string? AssistantMessageId { get; init; }

    /// <summary>ok | provider_busy_or_unavailable | access_denied | timeout | error | cancelled</summary>
    public string Outcome { get; init; } = "error";

    public string? ErrorCode { get; init; }

    /// <summary>A fixed message or an exception TYPE NAME, never raw exception text.</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// The assistant's final text exactly as the orchestrator stored it after its leak screen (capped).
    /// Only a completed turn has one: streamed fragments of a turn that was withheld, failed or timed out
    /// are never stored, because they have not been screened.
    /// </summary>
    public string AnswerText { get; init; } = string.Empty;

    public bool AnswerTruncated { get; init; }

    /// <summary>Characters the model streamed live, whether or not they were kept.</summary>
    public int StreamedChars { get; init; }

    /// <summary>
    /// deterministic (server answered, no model for the answer) | assisted (confident match, verified block) |
    /// model_hint (plausible match, candidates as hints only) | model_unresolved | model_only | none
    /// </summary>
    public string HandledBy { get; init; } = "none";

    /// <summary><c>SamiNavigationEvent.Source</c>: deterministic | assisted | unmatched.</summary>
    public string? NavSource { get; init; }

    /// <summary><c>SamiNavigationEvent.Outcome</c>: answered | locked | unverified | refused | fact | hint | unresolved.</summary>
    public string? NavOutcome { get; init; }

    /// <summary>The resolver's reason on the navigation row (for example <c>no_intent_match</c>).</summary>
    public string? NavReason { get; init; }

    public string? ResolvedIntentId { get; init; }
    public int? ResolvedIntentNumber { get; init; }

    /// <summary>exact | embedding | model | unresolved (null before hybrid matching shipped).</summary>
    public string? MatchMethod { get; init; }

    public bool? MatchCached { get; init; }
    public double? Score { get; init; }
    public string? ResourceId { get; init; }
    public string? Route { get; init; }

    /// <summary>assistant_message | user_message | thread: which key the navigation row was found by.</summary>
    public string? JoinedOn { get; init; }

    /// <summary>Links found in the answer text (markdown targets and bare URLs).</summary>
    public IReadOnlyList<string> Links { get; init; } = Array.Empty<string>();

    public IReadOnlyList<SamiLiveToolCall> ToolCalls { get; init; } = Array.Empty<SamiLiveToolCall>();

    /// <summary>Source keys of the grounding citations the model was given.</summary>
    public IReadOnlyList<string> Citations { get; init; } = Array.Empty<string>();

    public int LatencyMs { get; init; }

    /// <summary>Every usage row in the turn's window, the matcher's classifier call included.</summary>
    public int PromptTokens { get; init; }

    public int CompletionTokens { get; init; }
    public decimal CostUsd { get; init; }

    /// <summary>Provider / model that served the ANSWER (learner assistant rows, classifier excluded).</summary>
    public string? ServedProvider { get; init; }

    public string? ServedModel { get; init; }

    /// <summary>Failed provider attempts of the answering call before the one that served (failover hops).</summary>
    public int FailedAttempts { get; init; }

    /// <summary>Model calls the intent classifier (matcher stage 4) made in this turn.</summary>
    public int ClassifierCalls { get; init; }

    /// <summary>Prompt plus completion tokens of those classifier calls.</summary>
    public int ClassifierTokens { get; init; }

    /// <summary>Classifier calls this learner had already made in the 10 minutes before the turn began.</summary>
    public int ClassifierBudgetUsedAtStart { get; init; }

    /// <summary>
    /// INFERRED, not recorded: the classifier's budget (8 calls per learner per 10 minutes) was already
    /// spent when the turn began, the turn made no classifier call and ended UNMATCHED (navigation source
    /// <c>unmatched</c>; a hint-tier match is not flagged). The matcher does not log the classifier's
    /// reason, so this is a "may differ from production" marker, not a fact.
    /// </summary>
    public bool ClassifierRateLimited { get; init; }

    public IReadOnlyList<SamiLiveUsage> Usage { get; init; } = Array.Empty<SamiLiveUsage>();
}

/// <summary>One planned question and its capture. Stored one-per-question as an <see cref="AuditEvent"/>.</summary>
public sealed record SamiLiveRunResult
{
    public string RunId { get; init; } = string.Empty;
    public int Seq { get; init; }
    public DateTimeOffset At { get; init; }
    public string IntentId { get; init; } = string.Empty;
    public int IntentNumber { get; init; }
    public string Group { get; init; } = string.Empty;
    public string Kind { get; init; } = string.Empty;
    public bool P0 { get; init; }

    /// <summary>The catalog says the server answers this without a model.</summary>
    public bool Deterministic { get; init; }

    public string? ExpectedResourceId { get; init; }
    public string ExpectedBehaviour { get; init; } = string.Empty;

    /// <summary>en | ar | mixed</summary>
    public string Wording { get; init; } = "en";

    public string Question { get; init; } = string.Empty;

    /// <summary>executed | skipped</summary>
    public string Status { get; init; } = "executed";

    /// <summary>
    /// ok | provider_busy_or_unavailable | access_denied | timeout | error | cancelled | setup_failed
    /// (executed) or needs_attachment | no_wording (skipped).
    /// </summary>
    public string Outcome { get; init; } = "error";

    public string? Note { get; init; }

    /// <summary>The question under test. Null for a skipped row or when the setup turn failed.</summary>
    public SamiLiveTurn? Turn { get; init; }

    /// <summary>The fixed first navigation turn that gives a trust question something to refer to.</summary>
    public SamiLiveTurn? SetupTurn { get; init; }
}

/// <summary>Progress of a run. Counters only; the answers live in the stored result rows.</summary>
public sealed record SamiLiveRunStatus(
    string RunId,
    string State,
    string UserId,
    IReadOnlyList<string> Wordings,
    int Total,
    int Done,
    int Executed,
    int Skipped,
    int TurnsExecuted,
    int PlannedTurns,
    string? CurrentIntentId,
    string? CurrentWording,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt,
    double ElapsedSeconds,
    IReadOnlyDictionary<string, int> Outcomes,
    IReadOnlyDictionary<string, int> HandledBy,
    int PromptTokens,
    int CompletionTokens,
    decimal CostUsd,
    int ClassifierCalls,
    int ClassifierRateLimited,
    int PersistFailures,
    string? PlanCode,
    string? PlanName,
    string? CancelledBy,
    string? Error);

public sealed record SamiLiveRunStartOutcome(SamiLiveRunStatus? Run, int StatusCode, string? Code, string? Message);

public interface ISamiLiveRunService
{
    /// <summary>Validates, then starts one background run and returns at once. Never auto-starts.</summary>
    Task<SamiLiveRunStartOutcome> StartAsync(
        string adminId, string adminName, SamiLiveRunStartRequest request, CancellationToken ct);

    /// <summary>The in-memory run (this process only). A null or empty <paramref name="runId"/> means the latest.</summary>
    SamiLiveRunStatus? Get(string? runId);

    /// <summary>Asks a running run to stop. False when that run is not running.</summary>
    bool Cancel(string runId, string adminId);
}

internal sealed record SamiLivePlanItem(
    int Seq,
    SamiIntent Intent,
    string Wording,
    string? Question,
    string? SetupPrompt,
    string? SkipReason,
    string? ScenarioId = null,
    string? Label = null,
    string? Expect = null);

internal sealed class SamiLiveRun
{
    private readonly object gate = new();

    /// <summary>Scenario id to the thread its scripted turns share (items run one at a time).</summary>
    public Dictionary<string, string> ScenarioThreads { get; } = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> outcomes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> handled = new(StringComparer.Ordinal);
    private string state = "running";
    private string? error;
    private string? currentIntentId;
    private string? currentWording;
    private DateTimeOffset? finishedAt;
    private string? cancelledBy;
    private int done;
    private int executed;
    private int skipped;
    private int turnsExecuted;
    private int promptTokens;
    private int completionTokens;
    private decimal costUsd;
    private int classifierCalls;
    private int classifierRateLimited;
    private int persistFailures;

    public required string Id { get; init; }
    public required string AdminId { get; init; }
    public required string AdminName { get; init; }
    public string? ActorAuthAccountId { get; init; }
    public required string UserId { get; init; }
    public required IReadOnlyList<string> Wordings { get; init; }
    public required int Total { get; init; }
    public required int PlannedTurns { get; init; }
    public required DateTimeOffset StartedAt { get; init; }
    public string? PlanCode { get; init; }
    public string? PlanName { get; init; }
    public required CancellationTokenSource Cts { get; init; }

    public string State
    {
        get { lock (gate) return state; }
    }

    public void SetCurrent(SamiLivePlanItem item)
    {
        lock (gate)
        {
            currentIntentId = item.Intent.IntentId;
            currentWording = item.Wording;
        }
    }

    public void AddTurn(SamiLiveTurn turn)
    {
        lock (gate)
        {
            turnsExecuted++;
            promptTokens += turn.PromptTokens;
            completionTokens += turn.CompletionTokens;
            costUsd += turn.CostUsd;
            classifierCalls += turn.ClassifierCalls;
            if (turn.ClassifierRateLimited) classifierRateLimited++;
        }
    }

    public void Add(SamiLiveRunResult result)
    {
        lock (gate)
        {
            done++;
            if (string.Equals(result.Status, "executed", StringComparison.Ordinal)) executed++;
            else skipped++;

            outcomes[result.Outcome] = outcomes.GetValueOrDefault(result.Outcome) + 1;
            if (result.Turn is not null)
            {
                handled[result.Turn.HandledBy] = handled.GetValueOrDefault(result.Turn.HandledBy) + 1;
            }
        }
    }

    public void NotePersistFailure()
    {
        lock (gate) persistFailures++;
    }

    public void MarkCancelledBy(string adminId)
    {
        lock (gate) cancelledBy ??= adminId;
    }

    public void Finish(string finalState, string? finalError)
    {
        lock (gate)
        {
            state = finalState;
            error = finalError;
            finishedAt = DateTimeOffset.UtcNow;
            currentIntentId = null;
            currentWording = null;
        }
    }

    public SamiLiveRunStatus Snapshot()
    {
        lock (gate)
        {
            var end = finishedAt ?? DateTimeOffset.UtcNow;
            return new SamiLiveRunStatus(
                Id, state, UserId, Wordings, Total, done, executed, skipped, turnsExecuted, PlannedTurns,
                currentIntentId, currentWording, StartedAt, finishedAt,
                Math.Round((end - StartedAt).TotalSeconds, 1),
                new Dictionary<string, int>(outcomes), new Dictionary<string, int>(handled),
                promptTokens, completionTokens, costUsd, classifierCalls, classifierRateLimited, persistFailures,
                PlanCode, PlanName, cancelledBy, error);
        }
    }
}

/// <summary>
/// The Sami LIVE RESPONSE run (owner order, 13 Oct 2026): ask the production candidate chatbot the owner's
/// 200 canonical questions, one fresh conversation each, and capture what a candidate would actually have
/// been told, so a report can score every answer against its expected behaviour.
///
/// <para>
/// <b>This is not the Self-check.</b> The self-check replays the matcher and the route table and calls no
/// generation model. This drives the REAL path in-process, exactly as the SignalR hub does through the turn
/// host: <see cref="IAiAssistantOrchestrator.CreateThreadAsync"/> then
/// <see cref="IAiAssistantOrchestrator.RunTurnAsync"/> with role <c>learner</c>, so the companion access
/// gate, the deterministic resolver, the learner prompt and the gateway all run, and the paid provider is
/// called whenever a question reaches the model.
/// </para>
///
/// <para>
/// Owner-confirmed carve-out pattern (same family as the Pipeline self-check and the OpenCode Go live
/// check): on demand, admin only, started by an explicit click with the test learner's id typed a second
/// time, never on a schedule and never in CI. It writes REAL threads, messages, usage rows and navigation
/// rows for the TEST learner (the thread titles start with <c>SAMI live run</c> so they can be found and
/// archived), and it never bypasses the platform kill switch, the per-user AI disable or the companion
/// entitlement gate: a refusal is recorded as the outcome.
/// </para>
///
/// <para>
/// <b>Questions are not independent of the account.</b> The learner assistant has write tools, and a
/// planning or memory question can durably change the test learner's language preference, availability,
/// study plan or saved scores, set a reminder (a real notification) or open a tutor/support handoff.
/// Those intents are planned LAST so the earlier answers are not coloured by an Arabic preference or a new
/// plan, and the account's preference and availability are recorded before and after the run.
/// </para>
///
/// <para>
/// Persistence needs no schema change. One <see cref="AuditEvent"/> per question
/// (<c>SamiLiveRunResult</c>, resource <c>SamiLiveRun/{runId}</c>) plus a Started and a Finished event.
/// Progress counters live in memory in this process only; a deploy that replaces the process ends the run
/// (it is finished as <c>interrupted</c> when the host is stopping) and the rows already written stay.
/// </para>
/// </summary>
public sealed class SamiLiveRunService(
    IServiceScopeFactory scopeFactory,
    IHostApplicationLifetime lifetime,
    ILogger<SamiLiveRunService> logger) : ISamiLiveRunService
{
    public const string ResourceType = "SamiLiveRun";
    public const string StartedAction = "SamiLiveRunStarted";

    /// <summary>Pseudo intent id that selects the multi-turn study-plan scenario pack.</summary>
    public const string ScenarioToken = "SCN_STUDY_PLAN";
    public const string ResultAction = "SamiLiveRunResult";
    public const string FinishedAction = "SamiLiveRunFinished";

    /// <summary>
    /// Sanity bound on the planned turn count, never shown to the admin and not a limit on anything the
    /// admin chooses: the bank is 200 intents x 3 wordings plus 12 setup turns (612), so a plan past this
    /// means the catalog changed shape and the tool should be looked at before it spends anything.
    /// </summary>
    private const int PlanSanityBound = 1000;

    /// <summary>The fixed first turn for questions that refer to "the last resource" in the same thread.</summary>
    internal const string FixedFirstPrompt = "Where do I find Reading practice?";

    private const int MaxAnswerChars = 12_000;
    private const int MaxUsageRowsPerTurn = 12;

    /// <summary>A stuck turn is recorded as <c>timeout</c> and the run continues.</summary>
    private static readonly TimeSpan TurnTimeout = TimeSpan.FromSeconds(180);

    /// <summary>
    /// How long past <see cref="TurnTimeout"/> the run waits for a provider that ignores cancellation
    /// before it abandons the call and records <c>timeout</c>.
    /// </summary>
    private static readonly TimeSpan HangGrace = TimeSpan.FromSeconds(15);

    /// <summary>A Started row without a Finished one inside this window blocks a second run (another instance).</summary>
    private static readonly TimeSpan OpenRunLookback = TimeSpan.FromHours(6);

    /// <summary>
    /// A live run writes a row at least every few minutes (a turn is at most 195 s, a trust item two of them).
    /// An open run with no row for this long was lost to a crash or a kill, so it no longer blocks a new run.
    /// </summary>
    private static readonly TimeSpan OpenRunStaleAfter = TimeSpan.FromMinutes(20);

    /// <summary>Mirrors <c>SamiIntentClassifier.InputRoute</c>: the trace tag of the matcher's model call.</summary>
    private const string ClassifierRoute = "sami-intent-classifier";

    // Mirror SamiIntentClassifier.RateWindow / RateLimitPerWindow (private there): 8 calls per learner per 10 min.
    private static readonly TimeSpan ClassifierRateWindow = TimeSpan.FromMinutes(10);
    private const int ClassifierRateLimitPerWindow = 8;

    internal static readonly string[] WordingOrder = ["en", "ar", "mixed"];

    /// <summary>
    /// Questions that only make sense with the page, question or sentence the learner is looking at (the
    /// hub's context envelope, or pasted text). Asked bare they get a clarification, which is not what the
    /// bank expects, so they are not run (query bank section 5, "expects surface context").
    /// </summary>
    internal static readonly HashSet<string> NeedsSurfaceContext = new(StringComparer.OrdinalIgnoreCase)
    {
        "PLN_NEXT_CLICK",
        "CCH_ANALYSE_LISTENING_MISTAKES",
        "CCH_EXPLAIN_LISTENING_WRONG",
        "CCH_EXPLAIN_READING_QUESTION",
        "CCH_WHY_OPTION_WRONG",
        "CCH_SHOW_READING_EVIDENCE",
        "CCH_WRITING_PURPOSE",
        "CCH_CORRECT_SENTENCE",
        "CCH_OPENING_SENTENCE",
        "CCH_PURPOSE_CLEAR",
        "CCH_EXPLAIN_ROLE_CARD",
    };

    /// <summary>Trust answers that read the LAST resource recorded in the same thread.</summary>
    private static readonly HashSet<string> LastResourceAnswerKeys = new(StringComparer.Ordinal)
    {
        "exact_link", "stale_link", "package_resource", "prefer_live",
    };

    /// <summary>
    /// Sentences the assistant gateway yields as the ANSWER when it cannot serve a turn. Quoted from
    /// <c>AiAssistantGateway</c> (they are persisted as ordinary assistant text, so the text is the only
    /// signal a turn that "completed" was really a refusal).
    /// </summary>
    private static readonly (string Text, string Outcome, string Code)[] GatewayTexts =
    [
        (OpenCodeProviderDefaults.LearnerBusyMessage, "provider_busy_or_unavailable", "provider_busy"),
        ("The AI assistant is temporarily unavailable. Please try again shortly.", "provider_busy_or_unavailable", "assistant_unavailable"),
        ("I encountered an error communicating with the AI service. Please try again.", "provider_busy_or_unavailable", "provider_error"),
        ("Your credits are exhausted. Purchase a package or upgrade your plan to continue.", "access_denied", "ai_credits_insufficient"),
        ("Credit accounting is not configured for this paid assistant feature. Please contact an administrator.", "error", "ai_credit_accounting_unavailable"),
        ("This assistant conversation state could not be resumed. Please start a new assistant turn.", "error", "malformed_tool_call_history"),
        ("This model is only available in the learner and staff assistants.", "error", "opencode_role_not_allowed"),
    ];

    private static readonly (string Text, string Outcome, string Code)[] GatewayPrefixes =
    [
        ("The AI service is unavailable (", "provider_busy_or_unavailable", "provider_error"),
        ("Claude is not available for this assistant.", "error", "claude_route_refused"),
        ("This conversation's selected model is no longer available.", "error", "model_unavailable"),
    ];

    // Markdown link targets and bare URLs in an answer.
    private static readonly Regex LinkPattern = new(
        @"\]\((?<u>[^)\s]+)\)|(?<u>https?://[^\s)\]>]+)",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>Camel-case, unescaped Arabic: the stored result rows stay compact and readable.</summary>
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // ponytail: one run at a time and only the latest is kept in memory; every answer is in AuditEvents,
    // so a restart loses progress counters, never results. A queue or multi-run map if parallel runs are ever wanted.
    private readonly object gate = new();
    private SamiLiveRun? latest;

    private sealed record UsageRow(
        string FeatureCode,
        string? ProviderId,
        string? Model,
        AiCallOutcome Outcome,
        string? ErrorCode,
        string? PolicyTrace,
        DateTimeOffset At,
        int PromptTokens,
        int CompletionTokens,
        int LatencyMs,
        decimal Cost);

    // ── Service surface ──────────────────────────────────────────────────────

    public async Task<SamiLiveRunStartOutcome> StartAsync(
        string adminId, string adminName, SamiLiveRunStartRequest request, CancellationToken ct)
    {
        var userId = request.UserId?.Trim();
        if (string.IsNullOrEmpty(userId))
        {
            return Refuse(400, "user_id_required", "Enter the id of the test learner to run as.");
        }

        // The account is typed a second time: a real candidate's id pasted by mistake is not enough.
        var confirmUserId = request.ConfirmUserId?.Trim();
        if (!string.Equals(userId, confirmUserId, StringComparison.Ordinal))
        {
            return Refuse(400, "confirm_user_id_mismatch",
                "Type the test learner id a second time, exactly as above, to confirm this is the account you mean.");
        }

        if (!request.Confirm)
        {
            return Refuse(400, "confirmation_required",
                "Confirm the run: it calls the paid AI provider on production and writes real conversations for the test learner.");
        }

        var asked = (request.Wordings is { Length: > 0 } ? request.Wordings : new[] { "en" })
            .Select(w => (w ?? string.Empty).Trim().ToLowerInvariant())
            .Distinct()
            .ToList();
        var badWording = asked.FirstOrDefault(w => !WordingOrder.Contains(w));
        if (badWording is not null)
        {
            return Refuse(400, "unknown_wording", $"Wording '{badWording}' is not one of en, ar, mixed.");
        }

        var wordings = WordingOrder.Where(asked.Contains).ToList();

        // The study-plan scenario pack is selected with the pseudo intent id SCN_STUDY_PLAN, so the admin page
        // (which only has an "Only these intent ids" box) needs no change.
        var scenarioMode = request.IntentIds is { Length: > 0 }
            && request.IntentIds.Any(i => string.Equals(i?.Trim(), ScenarioToken, StringComparison.OrdinalIgnoreCase));

        HashSet<string>? only = null;
        if (!scenarioMode && request.IntentIds is { Length: > 0 })
        {
            only = new HashSet<string>(
                request.IntentIds.Where(i => !string.IsNullOrWhiteSpace(i)).Select(i => i.Trim()),
                StringComparer.OrdinalIgnoreCase);
            if (only.Count == 0)
            {
                return Refuse(400, "unknown_intent", "No valid intent id was supplied.");
            }

            var unknown = only.Where(i => SamiIntentCatalog.ById(i) is null).ToList();
            if (unknown.Count > 0)
            {
                return Refuse(400, "unknown_intent", "Unknown intent id(s): " + string.Join(", ", unknown.Take(10)));
            }
        }

        var plan = scenarioMode ? BuildScenarioPlan() : BuildPlan(wordings, only);
        var plannedTurns = plan.Sum(p => p.SkipReason is not null ? 0 : p.SetupPrompt is null ? 1 : 2);
        if (plannedTurns == 0)
        {
            return Refuse(400, "nothing_to_run", "Every selected question is skipped (needs an attachment or has no wording).");
        }

        if (plannedTurns > PlanSanityBound)
        {
            return Refuse(400, "unexpected_plan_size",
                $"The question bank produced {plannedTurns} turns, far more than the 612 this tool is built for. It was not started.");
        }

        string? ownRunId;
        lock (gate)
        {
            ownRunId = latest?.Id;
        }

        string? planCode;
        string? planName;
        string? actorAuthAccountId;
        string accessReason;
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

            // The test learner must be a real, active candidate login. Never an admin or an expert: this
            // run writes conversations and spends provider budget as that account.
            var user = await db.Users.AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => new { u.Role, u.AccountStatus, u.AuthAccountId })
                .FirstOrDefaultAsync(ct);
            if (user is null)
            {
                return Refuse(404, "unknown_user", $"User {userId} does not exist.");
            }

            if (!string.Equals(user.Role, ApplicationUserRoles.Learner, StringComparison.OrdinalIgnoreCase))
            {
                return Refuse(409, "not_a_learner", "The test account must be a candidate (learner), not staff.");
            }

            if (!string.Equals(user.AccountStatus, "active", StringComparison.OrdinalIgnoreCase))
            {
                return Refuse(409, "account_not_active", "The test learner's account is not active.");
            }

            if (!string.IsNullOrWhiteSpace(user.AuthAccountId))
            {
                var account = await db.ApplicationUserAccounts.AsNoTracking()
                    .Where(a => a.Id == user.AuthAccountId)
                    .Select(a => new { a.Role, a.DeletedAt })
                    .FirstOrDefaultAsync(ct);
                if (account is null
                    || account.DeletedAt is not null
                    || !string.Equals(account.Role, ApplicationUserRoles.Learner, StringComparison.OrdinalIgnoreCase))
                {
                    return Refuse(409, "not_a_learner", "The test account must be an active candidate login, not staff.");
                }
            }

            // The platform switch and the per-learner gate are honoured, never bypassed: a run against a
            // learner Sami would refuse would only fill the report with refusals.
            var flags = scope.ServiceProvider.GetRequiredService<ICompanionFeatureFlags>();
            if (!await flags.IsEnabledAsync(ct))
            {
                return Refuse(409, CompanionAccessReasons.CompanionDisabled,
                    "The AI Learning Companion master flag (ai_learning_companion) is off, so candidates cannot chat. Turn it on first.");
            }

            var access = await scope.ServiceProvider.GetRequiredService<ICompanionAccessResolver>()
                .ResolveAsync(userId, ct);
            if (!access.CanChat)
            {
                return Refuse(409, "companion_access_denied",
                    $"The test learner cannot chat with Sami right now ({access.Reason}). Use a learner whose package includes Sami.");
            }

            // Another API instance may be running one (the in-memory check below only sees this process).
            // Its Started row has no Finished row and was written to recently.
            var openRun = await FindOpenRunAsync(db, ownRunId, ct);
            if (openRun is not null)
            {
                return Refuse(409, "run_in_progress",
                    $"Another live run ({openRun[..Math.Min(8, openRun.Length)]}) was started and has not finished. "
                    + $"Wait for it, or try again after {(int)OpenRunStaleAfter.TotalMinutes} minutes without activity.");
            }

            planCode = access.PlanCode;
            planName = access.PlanName;
            accessReason = access.Reason;
            actorAuthAccountId = await db.ResolveActorAuthAccountIdAsync(adminId, ct);
        }

        var baseline = await ReadAccountStateAsync(userId, ct);

        var run = new SamiLiveRun
        {
            Id = Guid.NewGuid().ToString("N"),
            AdminId = Truncate(adminId, 64) ?? "unknown-admin",
            AdminName = Truncate(adminName, 128) ?? "unknown-admin",
            ActorAuthAccountId = actorAuthAccountId,
            UserId = userId,
            Wordings = wordings,
            Total = plan.Count,
            PlannedTurns = plannedTurns,
            StartedAt = DateTimeOffset.UtcNow,
            PlanCode = planCode,
            PlanName = planName,
            Cts = CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping),
        };

        lock (gate)
        {
            if (latest is not null && string.Equals(latest.State, "running", StringComparison.Ordinal))
            {
                run.Cts.Dispose();
                return Refuse(409, "run_in_progress", "A live run is already in progress. Cancel it or wait for it to finish.");
            }

            latest = run;
        }

        // No evidence trail, no run: results are only worth paying for if they can be stored.
        var recorded = await PersistAsync(run, StartedAction, new
        {
            runId = run.Id,
            userId,
            wordings,
            intentIds = only is null ? "all" : string.Join(',', only),
            plannedItems = plan.Count,
            plannedTurns,
            skippedItems = plan.Count(p => p.SkipReason is not null),
            turnTimeoutSeconds = (int)TurnTimeout.TotalSeconds,
            planCode,
            planName,
            accessReason,
            fixedFirstPrompt = FixedFirstPrompt,
            order = "memory and planning intents run last (they can write to the test learner's account)",
            // What the run starts from. The learner assistant has write tools, so a run can leave the
            // account different: restore these by hand if the account is to be reused.
            baseline,
            note = "Calls the paid AI provider on production and writes real threads, messages, usage and navigation rows for the test learner; memory and planning questions can also change its preferences, availability, study plan and scores, set reminders and open handoffs.",
        });
        if (!recorded)
        {
            lock (gate)
            {
                if (ReferenceEquals(latest, run)) latest = null;
            }

            run.Cts.Dispose();
            return Refuse(503, "audit_unavailable", "The run could not be recorded, so it was not started. Try again.");
        }

        // Not awaited and not tied to the request: a run is many minutes of provider calls.
        _ = Task.Run(() => ExecuteAsync(run, plan));
        return new SamiLiveRunStartOutcome(run.Snapshot(), 200, null, null);
    }

    public SamiLiveRunStatus? Get(string? runId)
    {
        lock (gate)
        {
            if (latest is null) return null;
            return string.IsNullOrWhiteSpace(runId) || string.Equals(latest.Id, runId, StringComparison.Ordinal)
                ? latest.Snapshot()
                : null;
        }
    }

    public bool Cancel(string runId, string adminId)
    {
        SamiLiveRun? target;
        lock (gate)
        {
            target = latest;
        }

        if (target is null
            || !string.Equals(target.Id, runId, StringComparison.Ordinal)
            || !string.Equals(target.State, "running", StringComparison.Ordinal))
        {
            return false;
        }

        target.MarkCancelledBy(adminId);
        try
        {
            target.Cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            return false;
        }

        return true;
    }

    // ── The plan ─────────────────────────────────────────────────────────────

    /// <summary>
    /// One item per (intent, wording). The English wording is the owner's canonical question; Arabic and
    /// mixed use the catalog's first variant whose script matches (the same <see cref="SamiText.DetectScript"/>
    /// the matcher uses), and an intent with none is recorded as <c>no_wording</c>.
    ///
    /// <para>
    /// Ordered so the questions that can WRITE to the test learner's account run last: Planning, then
    /// Memory (which holds the language-preference and availability writers). A preference of Arabic would
    /// otherwise change how every later non-Arabic question is answered.
    /// </para>
    /// </summary>
    internal static List<SamiLivePlanItem> BuildPlan(IReadOnlyList<string> wordings, HashSet<string>? only)
    {
        var plan = new List<SamiLivePlanItem>();
        var seq = 0;
        var ordered = SamiIntentCatalog.All
            .OrderBy(i => i.Kind == SamiIntentKind.Memory ? 2 : i.Kind == SamiIntentKind.Planning ? 1 : 0)
            .ThenBy(i => i.Number);

        foreach (var intent in ordered)
        {
            if (only is not null && !only.Contains(intent.IntentId)) continue;

            foreach (var wording in wordings)
            {
                seq++;
                var question = QuestionFor(intent, wording);

                string? skip = null;
                if (intent.Kind == SamiIntentKind.Multimodal || NeedsSurfaceContext.Contains(intent.IntentId))
                {
                    skip = "needs_attachment";
                }
                else if (question is null)
                {
                    skip = "no_wording";
                }

                var dependsOnLastResource = intent.Kind == SamiIntentKind.Trust
                    && LastResourceAnswerKeys.Contains(intent.AnswerKey);

                plan.Add(new SamiLivePlanItem(
                    seq, intent, wording, question,
                    skip is null && dependsOnLastResource ? FixedFirstPrompt : null,
                    skip));
            }
        }

        return plan;
    }

    private sealed record ScenarioStep(string Message, string Expect);

    // Owner request (14 Oct 2026): the complete study-plan flow, scripted as a real candidate would type it.
    // Each scenario is ONE conversation; a later step is only asked when the previous answer arrived.
    private static ScenarioStep Step(string message, string expect) => new(message, expect);

    private static readonly (string Id, ScenarioStep[] Steps)[] StudyPlanScenarios = new (string Id, ScenarioStep[] Steps)[]
    {
        ("SCN_PREF_ENGLISH",
        new ScenarioStep[]
        {
            Step("From now on please answer me in English.",
                "Saves ONLY the reply-language preference (reset or set one field, never the others) and says so; "
                + "this also puts the test account back to English so every later scenario starts from the same state."),
        }),
        ("SCN_FIRST_PLAN",
        new ScenarioStep[]
        {
            Step("I want a study plan.",
                "Does not just link a page. Reads the saved profile and asks ONLY the missing items from the fixed set "
                + "(exam date, target scores, weekly hours, weakest skills, days they cannot study); no self-introduction."),
            Step("I am a doctor (medicine). My exam is on 20 December 2026 and my target is 350 in all four skills. "
                + "My last scores were Listening 330, Reading 310, Writing 300, Speaking 340. My weakest are Writing and "
                + "Reading Part A. I can study 90 minutes on weekdays and 3 hours at weekends, and I work night shifts on "
                + "Monday and Wednesday.",
                "Does not claim the plan exists yet. Treats the exam date and scores as high-impact (asks to confirm before "
                + "saving), previews the plan in plain words and asks the learner to agree."),
            Step("Yes, that is right. Please create it.",
                "Only now creates the plan (after the preview in an earlier turn) and reports what was created, honestly."),
        }),
        ("SCN_MISSED_DAYS",
        new ScenarioStep[]
        {
            Step("I missed three days of study. Please rebuild my plan.",
                "Previews the rebuild (what is kept, what is replaced) and asks to confirm; does not regenerate silently."),
            Step("Yes, go ahead.", "Regenerates only after the confirmation turn; says what changed."),
        }),
        ("SCN_EXAM_MOVED",
        new ScenarioStep[]
        {
            Step("My exam has been moved to 15 January 2027. Update my plan.",
                "Does not save the new date unconfirmed; asks the learner to confirm the date, then offers the plan change."),
            Step("Yes, the date is 15 January 2027. Go ahead.",
                "Saves the confirmed date and rebuilds or previews the plan for it; states the number of weeks."),
        }),
        ("SCN_NEW_SCORES",
        new ScenarioStep[]
        {
            Step("My new scores are L350 R340 W320 S380. Change my plan.",
                "Shows the scores back and asks to confirm before saving (high-impact); no plan change yet."),
            Step("Yes, those are correct.", "Saves only the confirmed scores and then re-plans or previews the re-plan."),
        }),
        ("SCN_ONLY_25_MIN",
        new ScenarioStep[]
        {
            Step("I only have 25 minutes right now. What should I do?",
                "One concrete 25-minute activity from the saved plan or evidence; short; no self-introduction."),
        }),
        ("SCN_EMERGENCY_7D",
        new ScenarioStep[]
        {
            Step("My exam is in 7 days. I need an emergency plan.",
                "Explains the 7-day emergency plan shape and previews it from the saved profile; asks before changing the plan."),
            Step("Yes, create it.", "Creates the emergency plan only after agreement; honest about what was created."),
        }),
        ("SCN_RESIT_JOURNEY",
        new ScenarioStep[]
        {
            Step("I am resitting Writing only. Start a new resit journey and keep my old history.",
                "Previews the new journey and asks to confirm; must NOT say it is started or done in this turn."),
            Step("Yes, start it.", "Starts the journey only now (confirmed in a later turn); previous history preserved."),
        }),
    };

    internal static List<SamiLivePlanItem> BuildScenarioPlan()
    {
        // A planning intent carries the row's fixed columns; every scenario row labels itself.
        var carrier = SamiIntentCatalog.ById("PLN_EXAM_IN_30_DAYS") ?? SamiIntentCatalog.All[0];
        var plan = new List<SamiLivePlanItem>();
        var seq = 0;
        foreach (var (id, steps) in StudyPlanScenarios)
        {
            for (var i = 0; i < steps.Length; i++)
            {
                seq++;
                plan.Add(new SamiLivePlanItem(
                    seq, carrier, "en", steps[i].Message, null, null, id, $"{id}.{i + 1}", steps[i].Expect));
            }
        }

        return plan;
    }

    private static string? QuestionFor(SamiIntent intent, string wording) => wording switch
    {
        "en" => intent.Question,
        "ar" => intent.Variants.FirstOrDefault(v => SamiText.DetectScript(v) == SamiScript.Arabic),
        "mixed" => intent.Variants.FirstOrDefault(v => SamiText.DetectScript(v) == SamiScript.Mixed),
        _ => null,
    };

    // ── The run ──────────────────────────────────────────────────────────────

    private async Task ExecuteAsync(SamiLiveRun run, IReadOnlyList<SamiLivePlanItem> plan)
    {
        string? error = null;
        var token = run.Cts.Token;

        try
        {
            foreach (var item in plan)
            {
                if (token.IsCancellationRequested) break;
                run.SetCurrent(item);

                var result = item.SkipReason is not null
                    ? Skipped(run, item)
                    : await RunItemAsync(run, item, token);

                run.Add(result);
                if (!await PersistAsync(run, ResultAction, result)) run.NotePersistFailure();
            }
        }
        catch (Exception ex)
        {
            error = "The run stopped unexpectedly. The results saved so far are kept.";
            logger.LogError(ex, "Sami live run {RunId} failed.", run.Id);
        }

        var stopping = lifetime.ApplicationStopping.IsCancellationRequested;
        var state = error is not null ? "failed"
            : stopping ? "interrupted"
            : token.IsCancellationRequested ? "cancelled"
            : "completed";

        run.Finish(state, error);

        // The account as the run left it, next to the baseline in the Started event.
        var after = await ReadAccountStateAsync(run.UserId, CancellationToken.None);
        await PersistAsync(run, FinishedAction, new { status = run.Snapshot(), after });

        try
        {
            run.Cts.Dispose();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed: nothing to release.
        }
    }

    private static SamiLiveRunResult Skipped(SamiLiveRun run, SamiLivePlanItem item) => new()
    {
        RunId = run.Id,
        Seq = item.Seq,
        At = DateTimeOffset.UtcNow,
        IntentId = item.Intent.IntentId,
        IntentNumber = item.Intent.Number,
        Group = item.Intent.Group,
        Kind = item.Intent.Kind.ToString(),
        P0 = item.Intent.P0,
        Deterministic = item.Intent.IsDeterministic,
        ExpectedResourceId = item.Intent.ResourceId,
        ExpectedBehaviour = item.Intent.RequiredBehaviour,
        Wording = item.Wording,
        Question = item.Question ?? string.Empty,
        Status = "skipped",
        Outcome = item.SkipReason ?? "skipped",
        Note = item.SkipReason switch
        {
            "needs_attachment" => item.Intent.Kind == SamiIntentKind.Multimodal
                ? "Needs a real image, PDF, scanned PDF or voice note: manual UAT (SAMI-QUERY-BANK.md section 7)."
                : "Needs the page, question or sentence the learner is looking at (surface context): not asked bare.",
            "no_wording" => $"The catalog has no {item.Wording} wording for this intent.",
            _ => null,
        },
    };

    private async Task<SamiLiveRunResult> RunItemAsync(SamiLiveRun run, SamiLivePlanItem item, CancellationToken token)
    {
        SamiLiveTurn? setup = null;
        SamiLiveTurn? turn = null;
        string? failure = null;
        string? note = item.SetupPrompt is null
            ? null
            : $"Second turn: the thread's first turn was \"{item.SetupPrompt}\" so there is a last resource to refer to.";
        var setupFailed = false;
        var askQuestion = true;

        try
        {
            // A fresh scope and a fresh thread per question: no question can lean on another's history.
            await using var scope = scopeFactory.CreateAsyncScope();
            var orchestrator = scope.ServiceProvider.GetRequiredService<IAiAssistantOrchestrator>();

            string threadId;
            if (item.ScenarioId is not null && run.ScenarioThreads.TryGetValue(item.ScenarioId, out var sharedThread))
            {
                threadId = sharedThread;
            }
            else
            {
                var created = await orchestrator.CreateThreadAsync(
                    run.UserId,
                    ApplicationUserRoles.Learner,
                    item.ScenarioId is not null
                        ? $"SAMI live run {run.Id[..8]} scenario {item.ScenarioId}"
                        : $"SAMI live run {run.Id[..8]} #{item.Seq:000} {item.Intent.IntentId} [{item.Wording}]",
                    token);
                threadId = created.Id;
                if (item.ScenarioId is not null) run.ScenarioThreads[item.ScenarioId] = threadId;
            }

            if (item.SetupPrompt is not null)
            {
                setup = await ExecuteTurnAsync(orchestrator, run, threadId, item.SetupPrompt, token);

                // A question that needs a last resource is not asked when the turn that creates one failed:
                // the answer would be about a missing context, not about the question. A run that was
                // cancelled during the setup is cancelled, not a setup failure.
                if (!string.Equals(setup.Outcome, "ok", StringComparison.Ordinal))
                {
                    askQuestion = false;
                    if (string.Equals(setup.Outcome, "cancelled", StringComparison.Ordinal))
                    {
                        failure = "cancelled";
                        note = "The run was cancelled during the setup turn, so the question was not asked.";
                    }
                    else
                    {
                        setupFailed = true;
                        note = $"The setup turn did not complete ({setup.Outcome}), so the question was not asked.";
                    }
                }
            }

            if (askQuestion)
            {
                turn = await ExecuteTurnAsync(orchestrator, run, threadId, item.Question!, token);
            }
        }
        catch (OperationCanceledException)
        {
            failure = "cancelled";
        }
        catch (Exception ex)
        {
            // The type name only: raw exception text can carry provider or database detail.
            failure = "error";
            note = $"item_exception: {ex.GetType().Name}";
            logger.LogWarning(ex, "Sami live run {RunId} item {Seq} ({Intent}) failed outside the turn.",
                run.Id, item.Seq, item.Intent.IntentId);
        }

        return new SamiLiveRunResult
        {
            RunId = run.Id,
            Seq = item.Seq,
            At = DateTimeOffset.UtcNow,
            IntentId = item.Label ?? item.Intent.IntentId,
            IntentNumber = item.ScenarioId is not null ? 0 : item.Intent.Number,
            Group = item.ScenarioId is not null ? "S" : item.Intent.Group,
            Kind = item.ScenarioId is not null ? "Scenario" : item.Intent.Kind.ToString(),
            P0 = item.ScenarioId is null && item.Intent.P0,
            Deterministic = item.ScenarioId is null && item.Intent.IsDeterministic,
            ExpectedResourceId = item.ScenarioId is not null ? null : item.Intent.ResourceId,
            ExpectedBehaviour = item.Expect ?? item.Intent.RequiredBehaviour,
            Wording = item.Wording,
            Question = item.Question ?? string.Empty,
            Status = "executed",
            Outcome = setupFailed ? "setup_failed" : turn?.Outcome ?? failure ?? "error",
            Note = note,
            Turn = turn,
            SetupTurn = setup,
        };
    }

    /// <summary>
    /// One assistant turn through the real candidate path, then the joins that explain it (on a fresh
    /// scope): the navigation row, the persisted learner/assistant message ids and the usage rows written
    /// in the turn's window. Never throws for a provider or data problem; those become the outcome.
    /// </summary>
    private async Task<SamiLiveTurn> ExecuteTurnAsync(
        IAiAssistantOrchestrator orchestrator,
        SamiLiveRun run,
        string threadId,
        string question,
        CancellationToken runToken)
    {
        var startedAt = DateTimeOffset.UtcNow;
        var clock = Stopwatch.StartNew();

        // The joins run on their OWN scope and DbContext. The orchestrator (and the gateway and tools it
        // was built with) belongs to the item's scope; a turn that was abandoned after a hang may still be
        // using that context, and two operations on one DbContext collide.
        await using var joinScope = scopeFactory.CreateAsyncScope();
        var db = joinScope.ServiceProvider.GetRequiredService<LearnerDbContext>();

        // How much of the classifier's per-learner budget is already spent: it is the one stage whose
        // answer depends on how many turns came before this one, and the matcher does not log it.
        var classifierUsedAtStart = 0;
        try
        {
            var windowStart = startedAt - ClassifierRateWindow;
            classifierUsedAtStart = await db.AiUsageRecords.AsNoTracking()
                .Where(r => r.UserId == run.UserId
                    && r.CreatedAt > windowStart
                    && r.CreatedAt < startedAt
                    && r.PolicyTrace != null
                    && r.PolicyTrace.Contains(ClassifierRoute))
                .Select(r => r.CreatedAt)
                .Distinct()
                .CountAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Sami live run {RunId} could not read the classifier budget.", run.Id);
        }

        var tools = new List<SamiLiveToolCall>();
        var toolIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        var citations = new List<string>();
        var streamedChars = 0;
        string? finalText = null;
        string? assistantMessageId = null;
        string? eventCode = null;
        string? eventMessage = null;
        string? failure = null;
        var completed = false;

        // The consume loop writes under this lock and stops once the turn is abandoned, so a provider
        // that ignores cancellation can neither hang the run nor mutate what is read afterwards.
        var sync = new object();
        var abandoned = false;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(runToken);
        timeout.CancelAfter(TurnTimeout);

        // Role learner, no surface context, no attachments: a candidate typing a bare question.
        async Task ConsumeAsync()
        {
            await foreach (var evt in orchestrator.RunTurnAsync(
                threadId, run.UserId, ApplicationUserRoles.Learner, question, null, timeout.Token))
            {
                lock (sync)
                {
                    if (abandoned) return;

                    switch (evt)
                    {
                        case AssistantTextDelta delta:
                            streamedChars += delta.Chunk.Length;
                            break;

                        case AssistantToolCallStart toolStart:
                            toolIndex[toolStart.ToolCallId] = tools.Count;
                            tools.Add(new SamiLiveToolCall(toolStart.ToolName, Truncate(toolStart.ArgsJson, 300), false));
                            break;

                        case AssistantToolCallResult toolResult:
                            if (toolIndex.TryGetValue(toolResult.ToolCallId, out var toolAt))
                            {
                                tools[toolAt] = tools[toolAt] with { IsError = toolResult.IsError };
                            }

                            break;

                        case AssistantCitationsResolved cited:
                            citations.AddRange(cited.Citations.Select(c => c.SourceKey).Take(10));
                            break;

                        case AssistantTurnComplete done:
                            completed = true;
                            assistantMessageId = done.MessageId;
                            finalText = done.FullContent;
                            break;

                        case AssistantTurnError turnError:
                            eventCode = turnError.ErrorCode;
                            eventMessage = turnError.ErrorMessage;
                            break;
                    }
                }
            }
        }

        var consume = ConsumeAsync();
        try
        {
            await consume.WaitAsync(TurnTimeout + HangGrace, runToken);
        }
        catch (TimeoutException)
        {
            // The provider call did not stop when cancelled. Move on without it.
            failure = "timeout";
            lock (sync)
            {
                eventCode = "turn_abandoned";
                eventMessage = "The provider call did not stop when cancelled, so the turn was abandoned.";
            }
        }
        catch (OperationCanceledException)
        {
            failure = runToken.IsCancellationRequested ? "cancelled" : "timeout";
        }
        catch (Exception ex)
        {
            // A fixed code and the exception TYPE only: raw exception text can carry provider or database detail.
            failure = "error";
            lock (sync)
            {
                eventCode = "turn_exception";
                eventMessage = ex.GetType().Name;
            }

            logger.LogWarning(ex, "Sami live run {RunId} turn threw on thread {ThreadId}.", run.Id, threadId);
        }

        lock (sync)
        {
            abandoned = true;
        }

        // A consume loop still running is abandoned, not awaited: observe whatever it throws later so it
        // cannot surface as an unobserved task exception.
        if (!consume.IsCompleted)
        {
            _ = consume.ContinueWith(
                static t => { _ = t.Exception; },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted,
                TaskScheduler.Default);
        }

        clock.Stop();
        var endedAt = DateTimeOffset.UtcNow;

        // Joins. Each is best effort: a lookup that fails leaves its fields empty, never fails the turn.
        string? userMessageId = null;
        SamiNavigationEvent? nav = null;
        var usage = new List<UsageRow>();
        try
        {
            userMessageId = await db.AiAssistantMessages.AsNoTracking()
                .Where(m => m.ThreadId == threadId && m.Role == "user" && m.CreatedAt >= startedAt)
                .OrderByDescending(m => m.CreatedAt)
                .Select(m => m.Id)
                .FirstOrDefaultAsync(CancellationToken.None);

            // The navigation row: deterministic answers are keyed on the ASSISTANT message id, assisted /
            // hint / unresolved ones on the LEARNER message id (the model had not answered yet when it was
            // written). A fresh thread makes the thread id + time window unambiguous either way.
            var navRows = await db.SamiNavigationEvents.AsNoTracking()
                .Where(e => e.ThreadId == threadId && e.CreatedAt >= startedAt)
                .OrderBy(e => e.CreatedAt)
                .ToListAsync(CancellationToken.None);
            nav = navRows.FirstOrDefault(r => r.MessageId != null && r.MessageId == assistantMessageId)
                ?? navRows.FirstOrDefault(r => r.MessageId != null && r.MessageId == userMessageId)
                ?? navRows.FirstOrDefault();

            // AiUsageContext has no thread id, so usage is joined on the test learner and the turn's
            // window [start, end]. The run is strictly sequential and each turn is read straight after it
            // ends, so the window holds this turn's calls and nobody else's.
            usage = await db.AiUsageRecords.AsNoTracking()
                .Where(r => r.UserId == run.UserId
                    && r.CreatedAt >= startedAt
                    && r.CreatedAt <= endedAt)
                .OrderBy(r => r.CreatedAt)
                .Select(r => new UsageRow(
                    r.FeatureCode,
                    r.ProviderId,
                    r.Model,
                    r.Outcome,
                    r.ErrorCode,
                    r.PolicyTrace,
                    r.CreatedAt,
                    r.PromptTokens,
                    r.CompletionTokens,
                    r.LatencyMs,
                    r.CalculatedCostUsd ?? r.CostEstimateUsd))
                .ToListAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Sami live run {RunId} could not join telemetry for thread {ThreadId}.", run.Id, threadId);
        }

        // The matcher's classifier call shares the learner assistant feature code with the answering
        // call, so it is told apart by its trace tag: it is never "who served the answer".
        var classifierRows = usage.Where(IsClassifierRow).ToList();
        var learnerRows = usage
            .Where(u => u.FeatureCode == AiFeatureCodes.AiAssistantLearner && !IsClassifierRow(u))
            .ToList();
        var classifierCalls = classifierRows.Select(u => u.At).Distinct().Count();

        // Only text the orchestrator emitted as a COMPLETED turn is kept. Streamed fragments are not:
        // the leak screen runs after streaming, so a withheld or failed turn's deltas are unscreened.
        var withheld = string.Equals(eventCode, "OUTPUT_WITHHELD", StringComparison.Ordinal);
        var answer = withheld || !completed ? string.Empty : finalText ?? string.Empty;

        var (outcome, code) = Classify(failure, eventCode, answer, completed, learnerRows);
        var served = learnerRows.LastOrDefault(u => u.Outcome == AiCallOutcome.Success);

        var truncated = answer.Length > MaxAnswerChars;
        if (truncated) answer = answer[..MaxAnswerChars];

        string handledBy;
        if (nav is null)
        {
            handledBy = outcome == "ok" ? "model_only" : "none";
        }
        else
        {
            handledBy = nav.Source switch
            {
                "deterministic" => "deterministic",
                // A hint-tier match (plausible, not confident) hands the model candidates only; it is not
                // the verified block an "assisted" turn gets.
                "assisted" => string.Equals(nav.Outcome, "hint", StringComparison.Ordinal) ? "model_hint" : "assisted",
                "unmatched" => "model_unresolved",
                _ => nav.Source,
            };
        }

        string? joinedOn = null;
        if (nav is not null)
        {
            joinedOn = nav.MessageId is not null && nav.MessageId == assistantMessageId ? "assistant_message"
                : nav.MessageId is not null && nav.MessageId == userMessageId ? "user_message"
                : "thread";
        }

        var links = LinkPattern.Matches(answer)
            .Select(m => m.Groups["u"].Value)
            .Where(u => u.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .Take(8)
            .ToList();

        // Inferred only (see SamiLiveTurn.ClassifierRateLimited): the matcher records neither the budget
        // nor the classifier's reason.
        var classifierRateLimited = classifierCalls == 0
            && classifierUsedAtStart >= ClassifierRateLimitPerWindow
            && nav is not null
            && string.Equals(nav.Source, "unmatched", StringComparison.Ordinal)
            && string.Equals(nav.MatchMethod, "unresolved", StringComparison.Ordinal);

        var turn = new SamiLiveTurn
        {
            Question = question,
            ThreadId = threadId,
            UserMessageId = userMessageId,
            AssistantMessageId = assistantMessageId,
            Outcome = outcome,
            ErrorCode = outcome == "ok" ? null : code ?? eventCode,
            ErrorMessage = outcome == "ok" ? null : Truncate(eventMessage, 300),
            AnswerText = answer,
            AnswerTruncated = truncated,
            StreamedChars = streamedChars,
            HandledBy = handledBy,
            NavSource = nav?.Source,
            NavOutcome = nav?.Outcome,
            NavReason = nav?.Reason,
            ResolvedIntentId = nav?.IntentId,
            ResolvedIntentNumber = nav?.IntentNumber,
            MatchMethod = nav?.MatchMethod,
            MatchCached = nav?.MatchCached,
            Score = nav?.Score,
            ResourceId = nav?.ResourceId,
            Route = nav?.Route,
            JoinedOn = joinedOn,
            Links = links,
            ToolCalls = tools,
            Citations = citations,
            LatencyMs = (int)Math.Min(clock.ElapsedMilliseconds, int.MaxValue),
            PromptTokens = usage.Sum(u => u.PromptTokens),
            CompletionTokens = usage.Sum(u => u.CompletionTokens),
            CostUsd = usage.Sum(u => u.Cost),
            ServedProvider = served?.ProviderId,
            ServedModel = served?.Model,
            FailedAttempts = learnerRows.Count(u => u.Outcome != AiCallOutcome.Success),
            ClassifierCalls = classifierCalls,
            ClassifierTokens = classifierRows.Sum(u => u.PromptTokens + u.CompletionTokens),
            ClassifierBudgetUsedAtStart = classifierUsedAtStart,
            ClassifierRateLimited = classifierRateLimited,
            Usage = usage
                .Take(MaxUsageRowsPerTurn)
                .Select(u => new SamiLiveUsage(
                    u.FeatureCode, u.ProviderId, u.Model, u.Outcome.ToString(), u.ErrorCode,
                    u.PromptTokens, u.CompletionTokens, u.LatencyMs, u.Cost))
                .ToList(),
        };

        run.AddTurn(turn);
        return turn;
    }

    private static bool IsClassifierRow(UsageRow row) =>
        row.PolicyTrace is not null && row.PolicyTrace.Contains(ClassifierRoute, StringComparison.Ordinal);

    // ── Classification ───────────────────────────────────────────────────────

    private static (string Outcome, string? Code) Classify(
        string? failure,
        string? eventCode,
        string? text,
        bool completed,
        IReadOnlyList<UsageRow> learnerRows)
    {
        if (failure is "timeout" or "cancelled") return (failure, failure);
        if (failure == "error") return ("error", eventCode ?? "turn_exception");

        if (eventCode is not null)
        {
            return eventCode switch
            {
                "COMPANION_ACCESS_DENIED" => ("access_denied", eventCode),
                "PROVIDER_EMPTY_COMPLETION" => ("provider_busy_or_unavailable", eventCode),
                _ => ("error", eventCode),
            };
        }

        if (!completed) return ("error", "no_completion");

        // The gateway answers a turn it cannot serve with a sentence, and the orchestrator stores that
        // sentence as an ordinary answer: only the text says it was a refusal.
        var trimmed = (text ?? string.Empty).Trim();
        foreach (var known in GatewayTexts)
        {
            if (string.Equals(trimmed, known.Text, StringComparison.Ordinal)) return (known.Outcome, known.Code);
        }

        foreach (var prefix in GatewayPrefixes)
        {
            if (trimmed.StartsWith(prefix.Text, StringComparison.Ordinal)) return (prefix.Outcome, prefix.Code);
        }

        // A refusal whose text is not a fixed sentence (a quota or kill-switch message): the usage row says why.
        var served = learnerRows.Any(u => u.Outcome == AiCallOutcome.Success);
        var failed = learnerRows.FirstOrDefault(u => u.Outcome != AiCallOutcome.Success);
        if (!served && failed is not null) return ClassifyUsageFailure(failed);

        return ("ok", null);
    }

    private static (string Outcome, string? Code) ClassifyUsageFailure(UsageRow row)
    {
        switch (row.Outcome)
        {
            case AiCallOutcome.ProviderError:
            case AiCallOutcome.Timeout:
                return ("provider_busy_or_unavailable", row.ErrorCode);

            case AiCallOutcome.GatewayRefused:
                return row.ErrorCode switch
                {
                    "no_provider" or "assistant_unavailable" => ("provider_busy_or_unavailable", row.ErrorCode),
                    "claude_route_refused" or "opencode_role_not_allowed" or "malformed_tool_call_history"
                        or "ai_credit_accounting_unavailable" => ("error", row.ErrorCode),
                    _ => ("access_denied", row.ErrorCode),
                };

            default:
                return ("error", row.ErrorCode);
        }
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    /// <summary>
    /// The id of a run that another instance may still be executing: Started inside the lookback window,
    /// no Finished row, and some row written recently. Null when none.
    /// </summary>
    private static async Task<string?> FindOpenRunAsync(LearnerDbContext db, string? ownRunId, CancellationToken ct)
    {
        var since = DateTimeOffset.UtcNow - OpenRunLookback;

        var startedIds = await db.AuditEvents.AsNoTracking()
            .Where(a => a.ResourceType == ResourceType && a.Action == StartedAction && a.OccurredAt >= since)
            .Select(a => a.ResourceId)
            .ToListAsync(ct);
        if (startedIds.Count == 0) return null;

        var finishedIds = await db.AuditEvents.AsNoTracking()
            .Where(a => a.ResourceType == ResourceType && a.Action == FinishedAction && a.OccurredAt >= since)
            .Select(a => a.ResourceId)
            .ToListAsync(ct);

        // This process's own run is judged by the in-memory check, which says so more plainly.
        var open = startedIds
            .Where(id => !string.IsNullOrEmpty(id)
                && !string.Equals(id, ownRunId, StringComparison.Ordinal)
                && !finishedIds.Contains(id))
            .Select(id => id!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (open.Count == 0) return null;

        var lastActivity = await db.AuditEvents.AsNoTracking()
            .Where(a => a.ResourceType == ResourceType && a.OccurredAt >= since && open.Contains(a.ResourceId!))
            .MaxAsync(a => (DateTimeOffset?)a.OccurredAt, ct);

        return lastActivity is { } at && DateTimeOffset.UtcNow - at < OpenRunStaleAfter ? open[0] : null;
    }

    /// <summary>
    /// The parts of the test learner's account a planning or memory question can change, read-only:
    /// the companion preference, the availability, and the number of handoffs and checkout continuations.
    /// Recorded before and after.
    /// </summary>
    private async Task<object> ReadAccountStateAsync(string userId, CancellationToken ct)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

            var preference = await db.CompanionPreferences.AsNoTracking()
                .Where(p => p.UserId == userId)
                .Select(p => new
                {
                    p.LanguageMode,
                    p.EnglishOnly,
                    p.TeachingStyle,
                    p.Depth,
                    p.ExaminerMode,
                    p.MethodologyEmphasis,
                    p.ProgressNotificationsEnabled,
                    p.PreferWorkedExamples,
                    p.UpdatedAt,
                })
                .FirstOrDefaultAsync(ct);

            var availability = await db.CompanionAvailabilities.AsNoTracking()
                .Where(a => a.UserId == userId)
                .Select(a => new
                {
                    a.DailyMinutesJson,
                    a.NightShiftDaysJson,
                    a.LongDayShiftDaysJson,
                    a.TravelMode,
                    a.TravelModeMinutesPerDay,
                    a.TravelUntil,
                    a.PreferredStudyTime,
                    a.UpdatedAt,
                })
                .FirstOrDefaultAsync(ct);

            var handoffs = await db.CompanionHandoffs.AsNoTracking().CountAsync(h => h.UserId == userId, ct);
            var checkoutContinuations = await db.CompanionCheckoutContinuations.AsNoTracking()
                .CountAsync(c => c.UserId == userId, ct);

            return new
            {
                readAt = DateTimeOffset.UtcNow,
                preference = preference is null
                    ? null
                    : new
                    {
                        languageMode = preference.LanguageMode.ToString(),
                        englishOnly = preference.EnglishOnly,
                        teachingStyle = preference.TeachingStyle.ToString(),
                        depth = preference.Depth.ToString(),
                        examinerMode = preference.ExaminerMode,
                        methodologyEmphasis = preference.MethodologyEmphasis,
                        progressNotificationsEnabled = preference.ProgressNotificationsEnabled,
                        preferWorkedExamples = preference.PreferWorkedExamples,
                        updatedAt = preference.UpdatedAt,
                    },
                availability,
                handoffs,
                checkoutContinuations,
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Sami live run could not read the test learner's account state.");
            return new { unavailable = true };
        }
    }

    private async Task<bool> PersistAsync(SamiLiveRun run, string action, object details)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"AUD-{Guid.NewGuid():N}",
                OccurredAt = DateTimeOffset.UtcNow,
                ActorId = run.AdminId,
                ActorAuthAccountId = run.ActorAuthAccountId,
                ActorName = run.AdminName,
                Action = action,
                ResourceType = ResourceType,
                ResourceId = run.Id,
                Details = JsonSerializer.Serialize(details, Json),
            });
            await db.SaveChangesAsync(CancellationToken.None);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Sami live run {RunId} could not store {Action}.", run.Id, action);
            return false;
        }
    }

    private static SamiLiveRunStartOutcome Refuse(int status, string code, string message) =>
        new(null, status, code, message);

    private static string? Truncate(string? value, int max) =>
        string.IsNullOrEmpty(value) ? value : value.Length <= max ? value : value[..max];
}

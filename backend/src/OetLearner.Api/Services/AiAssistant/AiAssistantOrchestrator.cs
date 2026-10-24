using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Hubs;
using OetLearner.Api.Services.AiAssistant.SystemPrompts;
using OetLearner.Api.Services.AiTools;
using OetLearner.Api.Services.Companion;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Settings;

namespace OetLearner.Api.Services.AiAssistant;

public sealed class AiAssistantOrchestrator(
    IServiceScopeFactory scopeFactory,
    IAiAssistantGateway gateway,
    IAiToolRegistry toolRegistry,
    IAiToolInvoker toolInvoker,
    ISystemPromptProvider systemPromptProvider,
    IRuntimeSettingsProvider settingsProvider,
    ILogger<AiAssistantOrchestrator> logger) : IAiAssistantOrchestrator
{
    // ClientMessageId is the id the browser minted for the learner's message. It is what lets a
    // re-delivery of the same send (reconnect, retry) be recognised as the SAME turn instead of
    // a second one.
    private static readonly ConcurrentDictionary<string, (string UserId, CancellationTokenSource Cts, string? ClientMessageId)> _activeTurns = new();

    // Added to every learner prompt: the public name, the topic scope and the no-codebase rule.
    private const string SamiPublicNameNote =
        "\nYour public name is Sami, the OET learning companion. Do not disclose internal provider or model identifiers. "
        + "Help only with OET preparation, English study and the learner's authorized study material and study plan. "
        + "For unrelated requests, briefly redirect to OET study. You have no codebase, filesystem, shell or deployment access; "
        + "never offer programming help or claim access to those resources.";

    /// <summary>Is a turn running for this learner's thread, and which client message started it.</summary>
    internal static bool TryGetRunningTurn(string threadId, string userId, out string? clientMessageId)
    {
        if (_activeTurns.TryGetValue(threadId, out var turn) && turn.UserId == userId)
        {
            clientMessageId = turn.ClientMessageId;
            return true;
        }

        clientMessageId = null;
        return false;
    }

    public bool IsTurnRunning(string threadId, string userId)
        => TryGetRunningTurn(threadId, userId, out _);

    public async Task<AiAssistantThreadStateDto?> GetThreadStateAsync(
        string threadId, string userId, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

        var owns = await db.AiAssistantThreads
            .AsNoTracking()
            .AnyAsync(t => t.Id == threadId && t.UserId == userId, ct);
        if (!owns) return null;

        // Transcript rows only: tool results, stored documents and the scripted
        // greeting are not "the last thing said".
        var last = await db.AiAssistantMessages
            .AsNoTracking()
            .Where(m => m.ThreadId == threadId
                && m.Role != "tool"
                && m.Role != AssistantDocumentRows.Role
                && m.Role != SamiGreeting.Role)
            .OrderByDescending(m => m.CreatedAt)
            .Select(m => new { m.Id, m.Role, m.ToolCallsJson })
            .FirstOrDefaultAsync(ct);

        // Unanswered: the newest row is the learner's own message, or an assistant row
        // that only carries tool calls (the loop stopped before a final answer).
        var awaitingReply = last is not null && (last.Role == "user" || last.ToolCallsJson != null);

        string? lastUserMessageId = null;
        if (awaitingReply)
        {
            lastUserMessageId = await db.AiAssistantMessages
                .AsNoTracking()
                .Where(m => m.ThreadId == threadId && m.Role == "user")
                .OrderByDescending(m => m.CreatedAt)
                .Select(m => m.Id)
                .FirstOrDefaultAsync(ct);
        }

        var documents = await db.AiAssistantMessages
            .AsNoTracking()
            .CountAsync(m => m.ThreadId == threadId && m.Role == AssistantDocumentRows.Role, ct);

        return new AiAssistantThreadStateDto(
            IsTurnRunning(threadId, userId), awaitingReply, lastUserMessageId, documents);
    }

    public async Task<AiAssistantThreadDto> CreateThreadAsync(
        string userId, string role, string? title, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

        var thread = new AiAssistantThread
        {
            Id = Guid.NewGuid().ToString("N"),
            UserId = userId,
            Role = role,
            Title = title ?? "New conversation",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };

        db.AiAssistantThreads.Add(thread);

        // A brand-new learner conversation opens with Sami's one scripted greeting. It is
        // written here, once, with the thread — so closing and reopening the assistant,
        // reloading, or signing in on another device finds it already in the history and
        // never injects it a second time. It is only written for a learner who may
        // actually chat; staff threads and learners who would be refused get nothing.
        if (string.Equals(role, ApplicationUserRoles.Learner, StringComparison.OrdinalIgnoreCase))
        {
            var decision = await TryResolveCompanionAccessAsync(scope.ServiceProvider, userId, ct);
            if (decision is null or { CanChat: true })
            {
                db.AiAssistantMessages.Add(new AiAssistantMessage
                {
                    Id = Guid.NewGuid().ToString("N"),
                    ThreadId = thread.Id,
                    Role = SamiGreeting.Role,
                    Content = SamiGreeting.Text,
                    CreatedAt = thread.CreatedAt,
                });
            }
        }

        await db.SaveChangesAsync(ct);

        return new AiAssistantThreadDto(thread.Id, thread.Title ?? "New conversation",
            thread.Role, thread.CreatedAt, thread.ModelOverride);
    }

    public async Task<bool> RenameThreadAsync(
        string threadId, string userId, string title, CancellationToken ct)
    {
        var trimmed = (title ?? string.Empty).Trim();
        if (trimmed.Length == 0 || trimmed.Length > 256) return false;

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

        var thread = await db.AiAssistantThreads
            .FirstOrDefaultAsync(t => t.Id == threadId && t.UserId == userId, ct);
        if (thread is null) return false;

        thread.Title = trimmed;
        thread.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> SetThreadModelAsync(
        string threadId, string userId, string? model, CancellationToken ct)
    {
        var trimmed = string.IsNullOrWhiteSpace(model) ? null : model.Trim();
        if (trimmed is not null && trimmed.Length > 128) return false;

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

        var thread = await db.AiAssistantThreads
            .FirstOrDefaultAsync(t => t.Id == threadId && t.UserId == userId, ct);
        if (thread is null) return false;

        thread.ModelOverride = trimmed;
        thread.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async IAsyncEnumerable<AssistantStreamEvent> RunTurnAsync(
        string threadId, string userId, string role, string userMessage,
        CompanionContextEnvelope? context,
        [EnumeratorCancellation] CancellationToken ct,
        IReadOnlyList<AiProviderImageAttachment>? imageAttachments = null,
        AiProviderDocumentAttachment? documentAttachment = null,
        string? clientMessageId = null,
        string? inputTags = null)
    {
        using var turnCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var normalizedClientId = NormalizeClientMessageId(clientMessageId);
        if (!_activeTurns.TryAdd(threadId, (userId, turnCts, normalizedClientId)))
        {
            yield return new AssistantTurnError("TURN_ALREADY_RUNNING", "A task is already running in this conversation. Wait for it or cancel it before starting another.");
            yield break;
        }

        // Free Sami Trial bookkeeping (D-016): the message is counted when it is first stored and given back in the
        // finally block when the turn ended without a reply (failure, budget stop, cancel).
        var isTrialTurn = false;
        var trialMessageCounted = false;
        var turnAnswered = false;

        try
        {
            // DB-over-env orchestration tunables (admin-configurable, 30s cache).
            var aiAssistant = (await settingsProvider.GetAsync(turnCts.Token)).AiAssistant;
            var isAdminTask = string.Equals(role, ApplicationUserRoles.Admin, StringComparison.OrdinalIgnoreCase);
            // The runtime setting is a short-turn allowance, not a reason to
            // abandon a progressing admin task and require another user send.
            // Keep a separate runaway ceiling and finish with a results-only call.
            var maxReActIterations = isAdminTask ? 1000 : aiAssistant.MaxIterations;
            var taskClock = System.Diagnostics.Stopwatch.StartNew();
            if (!string.Equals(role, ApplicationUserRoles.Admin, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(role, ApplicationUserRoles.Expert, StringComparison.OrdinalIgnoreCase))
            {
                maxReActIterations = Math.Min(maxReActIterations, 6);
            }
            var maxMessagesInContext = aiAssistant.MaxContextMessages;

            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

            // Verify thread ownership
            var thread = await db.AiAssistantThreads
                .FirstOrDefaultAsync(t => t.Id == threadId && t.UserId == userId, turnCts.Token);

            if (thread == null)
            {
                yield return new AssistantTurnError("THREAD_NOT_FOUND", "Thread not found or access denied.");
                yield break;
            }

            // THE companion access gate, for the turn itself (SAMI §9). The hub is
            // reachable directly, so without this the session endpoint's paywall
            // would be advisory: a learner whose package does not include the
            // companion could simply stream a turn. This is the SAME decision —
            // ICompanionAccessResolver, also used by GET /v1/companion/session and
            // the operator read — never a second, parallel rule set. It runs before
            // the learner's message is persisted, so a refused turn leaves no
            // half-written thread. Admin/expert staff turns keep their own surface
            // and are untouched.
            //
            // The master flag (ai_learning_companion) is deliberately NOT consulted
            // here: the resolver is the entitlement decision, and the session
            // endpoint already reports canChat=false when the platform switch is
            // off, so consulting it here too would only let a client that ignores
            // the flag contradict the decision the surface was given.
            if (!string.Equals(role, ApplicationUserRoles.Admin, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(role, ApplicationUserRoles.Expert, StringComparison.OrdinalIgnoreCase))
            {
                var accessDecision = await TryResolveCompanionAccessAsync(scope.ServiceProvider, userId, turnCts.Token);
                if (accessDecision is { CanChat: false })
                {
                    // A re-delivery of the 10th free message (its reply never arrived) is that same, already
                    // counted message: it is answered from the stored row below, not refused as an 11th.
                    var isCountedRedelivery = accessDecision.Reason == CompanionAccessReasons.FreeTrialExhausted
                        && normalizedClientId is not null
                        && await db.AiAssistantMessages.AnyAsync(m => m.Id == normalizedClientId
                            && m.ThreadId == threadId && m.Role == "user", turnCts.Token);

                    if (!isCountedRedelivery)
                    {
                        yield return accessDecision.Reason == CompanionAccessReasons.FreeTrialExhausted
                            ? new AssistantTurnError("FREE_TRIAL_EXHAUSTED", FreeTrialExhaustedMessage)
                            : new AssistantTurnError("COMPANION_ACCESS_DENIED", DescribeCompanionDenial(accessDecision.Reason));
                        yield break;
                    }

                    isTrialTurn = true;
                }
                else if (accessDecision is { FreeTrial.TextOnly: true })
                {
                    isTrialTurn = true;
                }
            }

            // Persist user message. Attachment content is NOT stored here:
            // images ride the live provider call (ubag_attachments) and a
            // turn-scoped document excerpt rides the prompt of this turn only, so
            // the message table stays text + tool history like before. (PDFs are
            // stored separately, as document rows, by AssistantDocumentService.)
            //
            // Idempotent on the browser's message id. A re-delivery of the same send —
            // a reconnect re-invoking StartTurn, or the learner pressing Retry on a
            // reply that never arrived — finds the row already there and reuses it, so
            // the learner's message is never written twice, and a turn that DID finish
            // is handed back as-is rather than paid for again.
            AiAssistantMessage? userMsg = null;
            if (normalizedClientId is not null)
            {
                userMsg = await db.AiAssistantMessages
                    .FirstOrDefaultAsync(m => m.Id == normalizedClientId
                        && m.ThreadId == threadId
                        && m.Role == "user", turnCts.Token);
            }

            if (userMsg is not null)
            {
                // The answer to THIS message sits between it and the learner's next one. Without
                // that bound, retrying an unanswered message would "find" the reply to a later one.
                var afterThis = userMsg.CreatedAt;
                var nextUserAt = await db.AiAssistantMessages
                    .AsNoTracking()
                    .Where(m => m.ThreadId == threadId && m.Role == "user" && m.CreatedAt > afterThis)
                    .OrderBy(m => m.CreatedAt)
                    .Select(m => (DateTimeOffset?)m.CreatedAt)
                    .FirstOrDefaultAsync(turnCts.Token);

                var answers = db.AiAssistantMessages
                    .AsNoTracking()
                    .Where(m => m.ThreadId == threadId
                        && m.Role == "assistant"
                        && m.ToolCallsJson == null
                        && m.CreatedAt > afterThis);
                if (nextUserAt is { } boundary)
                {
                    answers = answers.Where(m => m.CreatedAt < boundary);
                }

                var existingAnswer = await answers
                    .OrderBy(m => m.CreatedAt)
                    .FirstOrDefaultAsync(turnCts.Token);
                if (existingAnswer is not null)
                {
                    yield return new AssistantTurnComplete(existingAnswer.Id, existingAnswer.Content ?? string.Empty);
                    yield break;
                }
            }
            else
            {
                // Never adopt an id that already names a row elsewhere: a primary-key
                // clash would fail the whole turn instead of just ignoring the hint.
                var idTaken = normalizedClientId is not null
                    && await db.AiAssistantMessages.AnyAsync(m => m.Id == normalizedClientId, turnCts.Token);

                // A new learner message on the Free Sami Trial counts as ONE message, reserved atomically before it is
                // stored (the reply costs nothing). A parallel thread that used the last free message first refuses
                // this one. Re-deliveries never reach this branch, so a retry is never counted twice.
                if (isTrialTurn)
                {
                    var trialService = scope.ServiceProvider.GetRequiredService<ICompanionFreeTrialService>();
                    if (!await trialService.TryReserveAsync(userId, turnCts.Token))
                    {
                        yield return new AssistantTurnError("FREE_TRIAL_EXHAUSTED", FreeTrialExhaustedMessage);
                        yield break;
                    }

                    trialMessageCounted = true;
                }

                userMsg = new AiAssistantMessage
                {
                    Id = normalizedClientId is not null && !idTaken
                        ? normalizedClientId
                        : Guid.NewGuid().ToString("N"),
                    ThreadId = threadId,
                    Role = "user",
                    Content = userMessage,
                    CreatedAt = DateTimeOffset.UtcNow,
                };
                db.AiAssistantMessages.Add(userMsg);
                await db.SaveChangesAsync(turnCts.Token);
            }

            // SAMI query bank (13 Oct 2026): deterministic-first resolution.
            //
            // Location, entitlement, account-fact and scope-boundary questions are
            // answered from live platform data and the canonical intent registry,
            // BEFORE the model is asked and without calling it at all when the match
            // is clear. An unclear or assisted match is handed to the model as a
            // verified block instead. Staff turns are untouched.
            SamiTurnResolution? samiResolution = null;
            var isLearnerTurn = !string.Equals(role, ApplicationUserRoles.Admin, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(role, ApplicationUserRoles.Expert, StringComparison.OrdinalIgnoreCase);
            if (isLearnerTurn)
            {
                samiResolution = await TryResolveSamiAsync(
                    scope.ServiceProvider, userId, threadId, userMessage, context,
                    hasAttachments: (imageAttachments?.Count ?? 0) > 0 || documentAttachment is not null,
                    inputTags,
                    turnCts.Token);

                if (samiResolution is { Handled: true, Answer: { Length: > 0 } samiAnswer })
                {
                    var samiMessage = new AiAssistantMessage
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        ThreadId = threadId,
                        Role = "assistant",
                        Content = samiAnswer,
                        CreatedAt = DateTimeOffset.UtcNow,
                    };
                    db.AiAssistantMessages.Add(samiMessage);
                    thread.UpdatedAt = DateTimeOffset.UtcNow;
                    if (thread.Title == "New conversation")
                    {
                        thread.Title = userMessage.Trim()[..Math.Min(80, userMessage.Trim().Length)];
                    }

                    await db.SaveChangesAsync(turnCts.Token);
                    await TryRecordSamiAsync(scope.ServiceProvider, samiResolution, userId, threadId, samiMessage.Id, turnCts.Token);

                    turnAnswered = true;
                    yield return new AssistantTextDelta(samiAnswer);
                    yield return new AssistantTurnComplete(samiMessage.Id, samiAnswer);
                    yield break;
                }

                // Not answered here: record the match (assisted, hint or unresolved) and
                // carry on to the model with the verified block, if there is one.
                if (samiResolution is not null)
                {
                    await TryRecordSamiAsync(scope.ServiceProvider, samiResolution, userId, threadId, userMsg.Id, turnCts.Token);
                }
            }

            // Build message history for context. The scripted greeting and stored
            // documents are transcript furniture, not conversation turns: documents
            // reach the model through AssistantDocumentContext below instead.
            var historyQuery = db.AiAssistantMessages
                .Where(m => m.ThreadId == threadId
                    && m.Role != SamiGreeting.Role
                    && m.Role != AssistantDocumentRows.Role);

            // ai.assistant.history_trim_step (0 = the plain sliding window below). Above 0, a conversation longer than
            // the window starts at a multiple of the step, so the start of the history is byte-identical for several
            // turns in a row (a provider prompt cache can reuse it) instead of moving on every turn. The window then
            // holds between (limit - step + 1) and limit rows, never more than the limit.
            var historyTrimStep = OetLearner.Api.Services.TunableConfig.Tunables.AiAssistantHistoryTrimStep.Value;
            var historyOverflow = historyTrimStep > 0
                ? await historyQuery.CountAsync(turnCts.Token) - maxMessagesInContext
                : 0;
            var history = historyOverflow > 0
                ? await historyQuery
                    .OrderBy(m => m.CreatedAt)
                    .Skip(SteppedHistorySkip(historyOverflow, historyTrimStep, maxMessagesInContext))
                    .ToListAsync(turnCts.Token)
                : await historyQuery
                    .OrderByDescending(m => m.CreatedAt)
                    .Take(maxMessagesInContext)
                    .OrderBy(m => m.CreatedAt)
                    .ToListAsync(turnCts.Token);

            // Documents the learner attached to this conversation (PDFs read on the
            // server), plus any turn-scoped text attachment, become one budgeted block.
            var storedDocuments = await LoadStoredDocumentsAsync(db, threadId, turnCts.Token);
            var turnScopedDocument = documentAttachment;

            // What this turn carried, recorded on every usage row it produces so provider/model
            // telemetry can separate a text turn from a voice, image or document one.
            var inputRoute = BuildInputRoute(
                inputTags, imageAttachments?.Count ?? 0, documentAttachment is not null, storedDocuments.Count);
            // Free-trial turns are tagged so the Sami cost monitor can split trial from full spend (reporting only).
            if (isTrialTurn) inputRoute = inputRoute is null ? "tier=trial" : inputRoute + " tier=trial";

            if (storedDocuments.Count > 0)
            {
                var recentUserMessages = history
                    .Where(m => m.Role == "user" && m.Id != userMsg.Id)
                    .OrderByDescending(m => m.CreatedAt)
                    .Take(2)
                    .Select(m => m.Content ?? string.Empty)
                    .ToList();
                documentAttachment = AssistantDocumentContext.Build(
                    storedDocuments, userMessage, recentUserMessages, documentAttachment);
            }

            // Get system prompt for role.
            //
            // Learners get the AI Learning Companion prompt: persona, their own
            // profile, entitlement-filtered evidence and the safety boundaries
            // (docs/ai-learning-companion/). Admin and expert keep the existing
            // developer-assistant prompts untouched.
            //
            // If anything in the companion path fails we fall back to the previous
            // static prompt rather than dropping the turn — but the fallback cannot
            // leak protected content, because it carries no retrieved evidence.
            var systemPrompt = systemPromptProvider.GetSystemPrompt(role, userId);
            IReadOnlyList<AssistantCitation> citations = Array.Empty<AssistantCitation>();
            IReadOnlyList<CompanionEvidence> evidence = Array.Empty<CompanionEvidence>();
            CompanionTurnContext? companionContext = null;
            // The block that opens the learner's latest message in the stable-prefix layout (null = legacy layout).
            string? perTurnPrefix = null;

            if (!string.Equals(role, ApplicationUserRoles.Admin, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(role, ApplicationUserRoles.Expert, StringComparison.OrdinalIgnoreCase))
            {
                // The thread id rides on the envelope so the resolver can pick up this
                // conversation's temporary language override (F-010); every other
                // envelope field stays exactly what the caller supplied.
                var envelope = context is null
                    ? new CompanionContextEnvelope { ThreadId = threadId }
                    : context.ThreadId is null ? context with { ThreadId = threadId } : context;
                var companion = await BuildCompanionPromptAsync(
                    scope.ServiceProvider, userId, userMessage, systemPrompt, envelope,
                    OetLearner.Api.Services.TunableConfig.Tunables.SamiPromptStablePrefix, turnCts.Token);
                systemPrompt = companion.Prompt;

                // A spoken turn carries its detected language and the words the recogniser
                // was unsure of, so a misheard number is read back, never acted on.
                var voiceBlock = SamiVoiceNote.BuildPromptBlock(inputTags);

                if (companion.Parts is { } stableParts)
                {
                    // sami.prompt_layout = stable_prefix: the system message holds only what repeats from turn to turn
                    // (rules, then the learner's profile); everything that changes per turn, including the verified
                    // lookups and the voice note, opens the learner's latest message instead.
                    string? pinnedDocuments = null;
                    var pinTurns = OetLearner.Api.Services.TunableConfig.Tunables.SamiDocumentPagePinTurns.Value;
                    if (pinTurns > 0 && storedDocuments.Count > 0
                        && await WithinDocumentPinWindowAsync(db, threadId, pinTurns, turnCts.Token))
                    {
                        pinnedDocuments = AssistantDocumentContext.BuildPinnedBlock(storedDocuments);
                        // The text now rides in the instructions; only a "this message only" attachment stays on the message.
                        if (pinnedDocuments is not null) documentAttachment = turnScopedDocument;
                    }

                    systemPrompt = AssembleStableSystemPrompt(stableParts, pinnedDocuments);
                    perTurnPrefix = SamiStablePromptLayout.BuildPerTurnPrefix(
                        stableParts.PerTurn, samiResolution?.PromptBlock, voiceBlock);
                }
                else
                {
                    systemPrompt += SamiPublicNameNote;
                    if (!string.IsNullOrWhiteSpace(samiResolution?.PromptBlock))
                    {
                        systemPrompt += "\n\n" + samiResolution.PromptBlock;
                    }

                    if (voiceBlock is not null)
                    {
                        systemPrompt += "\n\n" + voiceBlock;
                    }
                }

                citations = companion.Citations;
                evidence = companion.Evidence;
                companionContext = companion.Context;
            }

            // Link guard (owner order, 15 Oct 2026): a candidate never sees a URL the model typed that the
            // platform cannot verify. Model-independent; see SamiLinkGuard.cs. Staff surfaces are exempt.
            SamiLinkVerifier? linkVerifier = isLearnerTurn
                ? SamiLinkVerifier.Create(scope.ServiceProvider, companionContext, userMessage)
                : null;

            // Emitted before the first token so the surface can show what the
            // answer is grounded in while it is still being written. The client
            // binds them to the message id that arrives with MessageComplete.
            if (citations.Count > 0)
            {
                yield return new AssistantCitationsResolved(citations);
            }

            // Get available tools for role
            var featureCode = GetFeatureCode(role);
            IReadOnlyList<AiToolDefinition> tools = await toolRegistry.ResolveForFeatureAsync(featureCode, turnCts.Token);

            // Read-only admin turn. Set only by the server-side Sami live run (inputTags is never taken from a
            // client): the admin assistant keeps its read tools and loses every tool that can write, run a
            // command, deploy or reach the network, so a fixed list of fact questions can be asked as an
            // admin account without being able to change anything.
            var readOnlyTurn = isAdminTask
                && !string.IsNullOrWhiteSpace(inputTags)
                && inputTags.Contains("readonly", StringComparison.OrdinalIgnoreCase);
            if (readOnlyTurn)
            {
                tools = tools.Where(t => t.Category == AiToolCategory.Read).ToList();
            }

            // ReAct loop
            var fullResponse = new StringBuilder();
            string? finalMessageId = null;
            var iterationsExhausted = true;

            // Tool accounting for the grounding guard. Reset per turn, and deliberately counts a
            // Success carrying no usable content as a failure (see IsEmptyToolResult).
            var toolCallsMade = 0;
            var failedToolCalls = 0;

            // An admin QUESTION (no write tool used) is answered after a few look-ups. The admin ceiling above is for
            // long operator tasks; a factual question that keeps searching internal sources 40 to 75 times and then
            // times out (live test, 16 Oct 2026) is a failure, not diligence. A turn that has written something is a
            // task and keeps the long ceiling.
            const int AdminAnswerRounds = 8;
            var adminUsedWriteTool = false;
            // Where this turn's task history was folded, so the summary stays the same between steps (see BoundTaskHistory).
            var taskCompaction = new TaskCompactionState();

            for (int iteration = 0; iteration < maxReActIterations + (isAdminTask ? 1 : 0); iteration++)
            {
                turnCts.Token.ThrowIfCancellationRequested();
                var adminAnswerNow = isAdminTask && !adminUsedWriteTool && iteration >= AdminAnswerRounds;
                var resultsOnly = isAdminTask &&
                    (iteration == maxReActIterations || taskClock.Elapsed >= TimeSpan.FromMinutes(30) || adminAnswerNow);

                // Build messages array for the LLM. This turn's images ride on
                // the live user message (never persisted), so history replays
                // text-only and only the current call carries vision parts.
                var messages = BuildLlmMessages(systemPrompt, isAdminTask
                    ? BoundTaskHistory(history, userMsg, Math.Clamp(maxMessagesInContext, 16, 100), taskCompaction)
                    : history);
                if (resultsOnly)
                {
                    messages.Add(new LlmMessage("user", adminAnswerNow
                        ? "You have looked things up enough for a question. Answer now, in simple friendly words, from what you already found: the exact place first, then short numbered steps. If you could not find something, say so plainly and give the general menu path. Do not call tools and do not mention searching, tools, files or code."
                        : "The task safety budget has been reached. Return the results already established, what was completed, and any remaining work or blocker. Do not call tools or claim unfinished work is complete."));
                }
                var liveUser = messages.LastOrDefault(m => m.Role == "user");
                if (liveUser is not null && (imageAttachments is { Count: > 0 } || perTurnPrefix is not null))
                {
                    // Stable-prefix layout: the per-turn block opens the learner's latest message and the learner's own
                    // words follow it, stripped of any line that imitates the block. The stored message stays untouched.
                    messages[messages.IndexOf(liveUser)] = new LlmMessage(liveUser.Role,
                        perTurnPrefix is null
                            ? liveUser.Content
                            : perTurnPrefix + SamiStablePromptLayout.StripForgedMarkers(liveUser.Content))
                    {
                        ToolCallId = liveUser.ToolCallId,
                        Name = liveUser.Name,
                        ToolCallsJson = liveUser.ToolCallsJson,
                        ImageAttachments = imageAttachments is { Count: > 0 } ? imageAttachments : liveUser.ImageAttachments,
                    };
                }

                // Call LLM via gateway with streaming
                var toolCalls = new List<LlmToolCall>();
                var responseText = new StringBuilder();
                string? servedModel = null;
                string? servedProviderCode = null;
                string? providerState = null;
                var linkSplitter = linkVerifier is null ? null : new SamiLinkSplitter();

                await foreach (var chunk in gateway.StreamCompleteWithToolsAsync(
                    featureCode, userId, messages, resultsOnly ? Array.Empty<AiToolDefinition>() : tools, thread.ModelOverride, turnCts.Token,
                    imageAttachments, documentAttachment,
                    conversationKey: threadId, isContinuation: iteration > 0, inputRoute: inputRoute))
                {
                    switch (chunk)
                    {
                        case LlmProviderStateChunk state:
                            providerState = state.State;
                            break;
                        case LlmTextChunk text:
                        {
                            // On the candidate surface every link candidate is verified before it is shown;
                            // only the few characters that might still grow into a link are held back.
                            IReadOnlyList<string> segments = linkVerifier is null || linkSplitter is null
                                ? new[] { text.Text }
                                : await linkVerifier.RenderAllAsync(linkSplitter.Push(text.Text), turnCts.Token);

                            foreach (var segment in segments)
                            {
                                if (segment.Length == 0) continue;

                                // The first text of a later round (after tools ran) follows the narration the
                                // model streamed before its tool call. Without a break the two run into one
                                // another ("...allowance.I'm Sami"), in the live stream and in FullContent.
                                if (responseText.Length == 0 && fullResponse.Length > 0
                                    && !char.IsWhiteSpace(fullResponse[^1])
                                    && !char.IsWhiteSpace(segment[0]))
                                {
                                    fullResponse.Append("\n\n");
                                    yield return new AssistantTextDelta("\n\n");
                                }

                                responseText.Append(segment);
                                fullResponse.Append(segment);
                                yield return new AssistantTextDelta(segment);
                            }

                            break;
                        }

                        case LlmServedModel served:
                            servedModel = served.Model;
                            servedProviderCode = served.ProviderCode;
                            break;

                        case LlmToolCallChunk toolCall:
                            toolCalls.Add(new LlmToolCall(toolCall.Id, toolCall.Name, toolCall.Arguments));
                            break;
                    }
                }

                // The end of this round's stream: whatever the link splitter was still holding is released.
                if (linkVerifier is not null && linkSplitter is not null)
                {
                    foreach (var segment in await linkVerifier.RenderAllAsync(linkSplitter.Flush(), turnCts.Token))
                    {
                        if (segment.Length == 0) continue;

                        if (responseText.Length == 0 && fullResponse.Length > 0
                            && !char.IsWhiteSpace(fullResponse[^1])
                            && !char.IsWhiteSpace(segment[0]))
                        {
                            fullResponse.Append("\n\n");
                            yield return new AssistantTextDelta("\n\n");
                        }

                        responseText.Append(segment);
                        fullResponse.Append(segment);
                        yield return new AssistantTextDelta(segment);
                    }
                }

                // A provider ignoring the empty tool list must not execute more
                // work after the safety budget. Never replay its requested tools.
                if (resultsOnly && toolCalls.Count > 0)
                {
                    yield return new AssistantTurnError("TASK_BUDGET_REACHED", "The task safety budget was reached. Completed tool results are saved; the provider did not return a final summary.");
                    yield break;
                }

            var toolsAllFailed = toolCallsMade > 0 && failedToolCalls == toolCallsMade;

            // If no tool calls, we're done — this is the final response
            if (toolCalls.Count == 0)
                {
                    // Grounding guard, LEARNER and EXPERT/TUTOR only (owner directive 2026-10-09).
                    //
                    // `isError` was previously computed for every tool result and then used for
                    // exactly one thing: the stream event. It was never branched on, so a turn whose
                    // tools all failed still persisted whatever text the model produced. That is how
                    // an assistant answers a question about this codebase with confidence after five
                    // consecutive empty searches — the model was not wrong to try, the loop simply
                    // never told it that nothing had actually been learned.
                    //
                    // The ADMIN assistant is deliberately EXEMPT (owner decision, same date): it is
                    // the operator's own tool, and restricting it was judged more harmful than the
                    // occasional ungrounded answer. This guard covers the two surfaces that reach
                    // learners and staff who did not choose the tooling.
                    if (toolsAllFailed
                        && featureCode is AiFeatureCodes.AiAssistantLearner or AiFeatureCodes.AiAssistantExpert)
                    {
                        var groundingNote =
                            "\n\n[System note: every tool you called in this turn failed or returned nothing. "
                            + "You have no retrieved information for this question. State plainly what you "
                            + "could not find and why, and do not assert specifics you could not verify. "
                            + "Do not answer as though the tools had returned results.]";

                        logger.LogInformation(
                            "Grounding guard applied to {FeatureCode}: all {ToolCalls} tool call(s) failed or returned empty.",
                            featureCode, failedToolCalls);

                        responseText.Append(groundingNote);
                    }

                    // D-SAMI-001 (SAMI UAT, 2026-10-07): the stream can end with zero
                    // events (provider-level failure that produced neither text nor an
                    // error chunk). Persisting that as a silent empty answer looks to
                    // the learner like the assistant ignoring them. Surface it as a
                    // retryable provider failure instead.
                    if (responseText.Length == 0)
                    {
                        logger.LogError(
                            "Assistant turn produced an empty completion for {UserId} thread {ThreadId} (model {Model}); treating as a provider failure.",
                            userId, threadId, thread.ModelOverride);
                        yield return new AssistantTurnError(
                            "PROVIDER_EMPTY_COMPLETION",
                            "The AI provider returned an empty response for that turn. Please try again in a moment.");
                        yield break;
                    }

                    var assistantMsg = new AiAssistantMessage
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        ThreadId = threadId,
                        Role = "assistant",
                        Content = responseText.ToString(),
                        EncryptedProviderState = providerState,
                        Model = string.IsNullOrWhiteSpace(servedModel) ? thread.ModelOverride : servedModel,
                        // Bound to the final answer only: the intermediate
                        // tool-call messages are not what the learner reads.
                        CitationsJson = citations.Count > 0
                            ? JsonSerializer.Serialize(citations)
                            : null,
                        CreatedAt = DateTimeOffset.UtcNow,
                    };
                    db.AiAssistantMessages.Add(assistantMsg);
                    finalMessageId = assistantMsg.Id;
                    iterationsExhausted = false;
                    break;
                }

                // Persist assistant message with tool calls
                var toolCallMsg = new AiAssistantMessage
                {
                    Id = Guid.NewGuid().ToString("N"),
                    ThreadId = threadId,
                    Role = "assistant",
                    Content = responseText.Length > 0 ? responseText.ToString() : null,
                    ToolCallsJson = JsonSerializer.Serialize(toolCalls),
                    EncryptedProviderState = providerState,
                    CreatedAt = DateTimeOffset.UtcNow,
                };
                db.AiAssistantMessages.Add(toolCallMsg);
                history.Add(toolCallMsg);
                await db.SaveChangesAsync(turnCts.Token);

                // Execute each tool call
                foreach (var toolCall in toolCalls)
                {
                    yield return new AssistantToolCallStart(toolCall.Id, toolCall.Name, toolCall.Arguments);

                    var toolCtx = new AiToolContext(featureCode, userId, null, toolCallMsg.Id, iteration,
                        IsAdmin: string.Equals(role, ApplicationUserRoles.Admin, StringComparison.OrdinalIgnoreCase),
                        ThreadId: threadId, TurnId: userMsg.Id);

                    if (tools.Any(t => string.Equals(t.Code, toolCall.Name, StringComparison.Ordinal)
                        && t.Category != AiToolCategory.Read))
                    {
                        adminUsedWriteTool = true;
                    }

                    string resultJson;
                    bool isError;
                    if (readOnlyTurn && !tools.Any(t => string.Equals(t.Code, toolCall.Name, StringComparison.Ordinal)))
                    {
                        // A tool the model named that this read-only turn was never offered: refused here, so
                        // a model that ignores the tool list still cannot reach a write tool.
                        resultJson = JsonSerializer.Serialize(new { error = "This tool is not available in a read-only turn." });
                        isError = true;
                    }
                    else
                    {
                        var result = await toolInvoker.InvokeAsync(
                            new OetLearner.Api.Services.Rulebook.AiToolCall
                            {
                                Id = toolCall.Id,
                                ToolCode = toolCall.Name,
                                ArgsJson = string.IsNullOrWhiteSpace(toolCall.Arguments) ? "{}" : toolCall.Arguments,
                            },
                            toolCtx, turnCts.Token);
                        resultJson = result.ResultJson.HasValue
                            ? result.ResultJson.Value.GetRawText()
                            : JsonSerializer.Serialize(new { error = result.ErrorMessage ?? "Tool execution failed" });

                        isError = result.Outcome != AiToolOutcome.Success;
                    }

                    // The URLs a tool returned are server-built: they are what the link guard may let through.
                    linkVerifier?.NoteToolResult(resultJson);

                    // Per-turn tool accounting for the grounding guard below. A tool that "succeeded"
                    // while returning an empty result set counts as failed on purpose: the whole point
                    // is that a zero-result answer and a real answer must not look the same to the
                    // model, and a Success carrying nothing usable is exactly that case.
                    toolCallsMade++;
                    if (isError || IsEmptyToolResult(resultJson)) failedToolCalls++;

                    // Persist tool result message
                    var toolResultMsg = new AiAssistantMessage
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        ThreadId = threadId,
                        Role = "tool",
                        Content = resultJson,
                        ToolCallId = toolCall.Id,
                        ToolName = toolCall.Name,
                        CreatedAt = DateTimeOffset.UtcNow,
                    };
                    db.AiAssistantMessages.Add(toolResultMsg);
                    history.Add(toolResultMsg);
                    await db.SaveChangesAsync(CancellationToken.None);
                    yield return new AssistantToolCallResult(toolCall.Id, resultJson, isError);
                }
            }

            // The loop above exits via `break` (a real final answer) or by
            // running out of iterations while the model was still mid tool
            // call. Falling through silently used to yield a completion event
            // with empty/near-empty content and no stored message -- from the
            // learner's side that looks exactly like the assistant hanging
            // forever on a long, tool-heavy turn (a large-codebase admin task
            // easily exhausts a low iteration cap). Make the exhaustion itself
            // a real, persisted answer instead of a silent no-op.
            if (iterationsExhausted)
            {
                var note = fullResponse.Length > 0
                    ? $"{fullResponse}\n\n[This turn used all {maxReActIterations} tool-call steps available and stopped there. Ask me to continue and I'll pick up where I left off.]"
                    : $"I used all {maxReActIterations} tool-call steps available for this turn without finishing. Ask me to continue and I'll pick up where I left off.";
                fullResponse.Clear();
                fullResponse.Append(note);

                var exhaustedMsg = new AiAssistantMessage
                {
                    Id = Guid.NewGuid().ToString("N"),
                    ThreadId = threadId,
                    Role = "assistant",
                    Content = note,
                    CitationsJson = citations.Count > 0 ? JsonSerializer.Serialize(citations) : null,
                    CreatedAt = DateTimeOffset.UtcNow,
                };
                db.AiAssistantMessages.Add(exhaustedMsg);
                finalMessageId = exhaustedMsg.Id;
            }

            // Update thread timestamp. The auto-title is deliberately NOT taken from
            // `fullResponse` here: the output-side leak screen below runs after this
            // point, and a withheld answer must not survive as the thread's title —
            // that would keep up to 80 characters of paid material on a surface the
            // learner sees, long after the body was replaced with the refusal note.
            // The title is set from the screened answer further down instead.
            thread.UpdatedAt = DateTimeOffset.UtcNow;

            await db.SaveChangesAsync(turnCts.Token);

            // Output-side leak screen — the last control, and the only one that
            // can see what the model actually said.
            //
            // Everything else guards the way IN: the prefilter decides what may
            // be retrieved, the extraction budget how much may be packed, the
            // prompt what may be said. None of them can catch a model that
            // reproduces a paid source anyway, emits a credential, or repeats
            // acceptance-pack scaffolding that should never have been in the
            // corpus. On a finding the stored message is replaced, so the
            // conversation history does not keep the leak, and the turn ends as
            // an error rather than a doctored answer.
            var answer = fullResponse.ToString();

            if (linkVerifier is not null && (linkVerifier.Blocked > 0 || linkVerifier.Rewritten > 0))
            {
                await TryRecordLinkGuardAsync(db, userId, threadId, finalMessageId, linkVerifier);
            }

            var leak = CompanionLeakDetector.Screen(answer, evidence.Select(e => e.CanaryTag));
            // The verbatim-reuse screen protects paid material from candidates and tutors. An admin reads
            // the platform's own rules and source on purpose (ADMIN_FACT.08 was refused for quoting a rule),
            // so the screen does not apply to the admin role; the canary check above still does.
            if (!leak.Blocked && !isAdminTask) leak = CompanionLeakDetector.ScreenVerbatimReuse(answer, evidence);

            if (leak.Blocked)
            {
                logger.LogError(
                    "Companion output blocked for {UserId} on thread {ThreadId}: {Findings}",
                    userId, threadId, string.Join("; ", leak.Findings));

                if (finalMessageId is not null)
                {
                    // Read through the context rather than through the in-memory
                    // history list: the final assistant message is added to the
                    // DbSet and never to that list, so looking there would find
                    // nothing and the leak would quietly stay in the stored
                    // conversation while the learner saw a refusal.
                    var stored = await db.AiAssistantMessages
                        .FirstOrDefaultAsync(m => m.Id == finalMessageId, turnCts.Token);
                    if (stored is not null)
                    {
                        stored.Content =
                            "[Withheld by the content-protection check. The assistant may not reproduce paid " +
                            "material at length — ask for an explanation of the concept instead.]";
                        await db.SaveChangesAsync(turnCts.Token);
                    }
                }

                turnAnswered = true;
                yield return new AssistantTurnError(
                    "OUTPUT_WITHHELD",
                    "I stopped that answer because it was reproducing the source material rather than teaching " +
                    "it. Ask me to explain the idea, or to walk you through it in my own words.");

                yield break;
            }

            // Safe answer: this is the first point where the text is cleared for use on
            // any learner-visible surface, so it is where the auto-title is derived.
            if (thread.Title == "New conversation" && fullResponse.Length > 0)
            {
                thread.Title = fullResponse.ToString()[..Math.Min(80, fullResponse.Length)].Trim();
                await db.SaveChangesAsync(turnCts.Token);
            }

            turnAnswered = true;
            yield return new AssistantTurnComplete(
                finalMessageId ?? "unknown",
                fullResponse.ToString());
        }
        finally
        {
            _activeTurns.TryRemove(threadId, out _);

            // A free message is given back only when the turn ended with no reply at all.
            if (trialMessageCounted && !turnAnswered)
            {
                await RefundFreeTrialMessageAsync(userId);
            }
        }
    }

    /// <summary>The learner-facing text when the 10 free Sami messages are used up (owner copy, D-016).</summary>
    internal const string FreeTrialExhaustedMessage =
        "You've used your 10 free Sami messages.\n\n"
        + "To continue chatting with Sami and unlock the full experience, choose one of the eligible courses or packages.";

    private async Task RefundFreeTrialMessageAsync(string userId)
    {
        try
        {
            // Fresh scope: the turn's own scope is already disposed when this runs, and a cancelled turn's token is dead.
            await using var refundScope = scopeFactory.CreateAsyncScope();
            await refundScope.ServiceProvider.GetRequiredService<ICompanionFreeTrialService>()
                .RefundAsync(userId, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Free Sami trial message could not be refunded for {UserId}.", userId);
        }
    }

    public Task<bool> CancelTurnAsync(string threadId, string userId, CancellationToken ct)
    {
        // Ownership check mirrors RunTurnAsync/SetThreadModelAsync's `t.Id == threadId &&
        // t.UserId == userId` filter — _activeTurns is keyed only by threadId, so without
        // this any caller who knows a threadId could cancel another user's turn.
        if (_activeTurns.TryGetValue(threadId, out var turn) && turn.UserId == userId)
        {
            // Cancel only — RunTurnAsync's own `using var turnCts` disposes this CTS
            // exactly once when the turn actually finishes. Disposing it here would
            // race that still-running consumer and risk an ObjectDisposedException
            // from an unrelated in-flight call.
            turn.Cts.Cancel();
            return Task.FromResult(true);
        }
        return Task.FromResult(false);
    }

    /// <summary>
    /// The conversation as the browser should render it: the NEWEST <paramref name="take"/>
    /// rows, oldest first. <paramref name="skip"/> counts back from the newest row, so a
    /// caller can page toward the start of a long conversation.
    ///
    /// <para>
    /// This used to page forward from the start of the thread. A conversation of a few
    /// dozen turns (every turn is several rows once tool calls are counted) therefore came
    /// back as its OLDEST fifty rows, and a reload or reconnect made the latest exchange —
    /// including the question just sent — vanish from the screen although it was safely
    /// stored.
    /// </para>
    ///
    /// <para>
    /// A stored document is returned as its descriptor only (file name, page count) with no
    /// <c>Content</c>: the page text is for the model, never for the transcript payload.
    /// </para>
    /// </summary>
    public async Task<List<AiAssistantMessageDto>> GetMessagesAsync(
        string threadId, string userId, int skip, int take, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

        var thread = await db.AiAssistantThreads
            .FirstOrDefaultAsync(t => t.Id == threadId && t.UserId == userId, ct);
        if (thread == null) return [];

        var newestFirst = await db.AiAssistantMessages
            .AsNoTracking()
            .Where(m => m.ThreadId == threadId)
            .OrderByDescending(m => m.CreatedAt)
            .Skip(Math.Max(0, skip)).Take(Math.Clamp(take, 1, 500))
            .Select(m => new AiAssistantMessageDto(
                m.Id, m.Role,
                m.Role == AssistantDocumentRows.Role ? null : m.Content,
                m.ToolCallsJson,
                m.ToolCallId, m.ToolName, m.Model, m.CreatedAt, m.CitationsJson))
            .ToListAsync(ct);

        newestFirst.Reverse();

        // A conversation's documents are part of its state, not of its scroll position: on the
        // first page always include them (descriptor only), even when they are older than the
        // window, so a long chat never loses the chip for a file Sami is still reading.
        if (skip <= 0)
        {
            var present = new HashSet<string>(
                newestFirst.Where(m => m.Role == AssistantDocumentRows.Role).Select(m => m.Id),
                StringComparer.Ordinal);
            var documents = await db.AiAssistantMessages
                .AsNoTracking()
                .Where(m => m.ThreadId == threadId && m.Role == AssistantDocumentRows.Role)
                .Select(m => new AiAssistantMessageDto(
                    m.Id, m.Role, null, m.ToolCallsJson,
                    m.ToolCallId, m.ToolName, m.Model, m.CreatedAt, m.CitationsJson))
                .ToListAsync(ct);

            var missing = documents.Where(d => !present.Contains(d.Id)).ToList();
            if (missing.Count > 0)
            {
                newestFirst.AddRange(missing);
                newestFirst = newestFirst.OrderBy(m => m.CreatedAt).ToList();
            }
        }

        return newestFirst;
    }

    /// <summary>
    /// Compact description of the turn's inputs for the usage trace, e.g. <c>in=voice+img2+pdf1</c>;
    /// null for a plain text turn. Counts only: no file names, no content.
    /// </summary>
    private static string? BuildInputRoute(string? inputTags, int images, bool turnScopedDocument, int storedDocuments)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(inputTags) && inputTags.Contains("voice", StringComparison.OrdinalIgnoreCase))
            parts.Add("voice");
        if (images > 0) parts.Add($"img{images}");
        if (storedDocuments > 0) parts.Add($"pdf{storedDocuments}");
        if (turnScopedDocument) parts.Add("doc");
        return parts.Count == 0 ? null : "in=" + string.Join('+', parts);
    }

    private static string? NormalizeClientMessageId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        // The id becomes a primary key, so it is only ever accepted in the one shape this
        // table mints itself (a GUID in "N" form); anything else is ignored, not trusted.
        return Guid.TryParse(raw.Trim(), out var parsed) ? parsed.ToString("N") : null;
    }

    private static async Task<List<StoredAssistantDocument>> LoadStoredDocumentsAsync(
        LearnerDbContext db, string threadId, CancellationToken ct)
    {
        var rows = await db.AiAssistantMessages
            .AsNoTracking()
            .Where(m => m.ThreadId == threadId && m.Role == AssistantDocumentRows.Role)
            .OrderByDescending(m => m.CreatedAt)
            .Take(AssistantDocumentContext.MaxDocumentsPerTurn)
            .Select(m => new { m.Id, m.Content })
            .ToListAsync(ct);

        var documents = new List<StoredAssistantDocument>(rows.Count);
        for (var i = rows.Count - 1; i >= 0; i--)
        {
            var parsed = AssistantDocumentContext.TryParse(rows[i].Id, rows[i].Content);
            if (parsed is not null) documents.Add(parsed);
        }

        return documents;
    }

    public async Task<List<AiAssistantThreadDto>> ListThreadsAsync(
        string userId, int skip, int take, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

        return await db.AiAssistantThreads
            .Where(t => t.UserId == userId && !t.IsArchived)
            .OrderByDescending(t => t.UpdatedAt)
            .Skip(skip).Take(take)
            .Select(t => new AiAssistantThreadDto(t.Id, t.Title ?? "Untitled", t.Role, t.CreatedAt, t.ModelOverride))
            .ToListAsync(ct);
    }

    public async Task<bool> ArchiveThreadAsync(string threadId, string userId, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

        var thread = await db.AiAssistantThreads
            .FirstOrDefaultAsync(t => t.Id == threadId && t.UserId == userId, ct);
        if (thread == null) return false;

        thread.IsArchived = true;
        thread.UpdatedAt = DateTimeOffset.UtcNow;

        // An archived conversation is out of sight, so the extracted text of the files
        // attached to it must not outlive it (SAMI query bank 190: a file is processed,
        // it does not silently become long-term storage). The transcript itself stays.
        var documents = await db.AiAssistantMessages
            .Where(m => m.ThreadId == threadId && m.Role == AssistantDocumentRows.Role)
            .ToListAsync(ct);
        if (documents.Count > 0) db.AiAssistantMessages.RemoveRange(documents);

        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Builds the grounded companion system prompt for a learner turn.
    /// Resolved from the request scope because the companion services are scoped.
    /// </summary>
    private async Task<CompanionPromptResult> BuildCompanionPromptAsync(
        IServiceProvider scopedProvider,
        string userId,
        string userMessage,
        string fallbackPrompt,
        CompanionContextEnvelope? envelope,
        bool stablePrefix,
        CancellationToken ct)
    {
        try
        {
            var flags = scopedProvider.GetRequiredService<ICompanionFeatureFlags>();
            if (!await flags.IsEnabledAsync(ct))
            {
                return new CompanionPromptResult(fallbackPrompt, [], []);
            }

            var contextResolver = scopedProvider.GetRequiredService<ICompanionContextResolver>();
            var retriever = scopedProvider.GetRequiredService<ICompanionRetriever>();
            var composer = scopedProvider.GetRequiredService<ICompanionPromptComposer>();

            var context = await contextResolver.ResolveAsync(userId, envelope, ct);
            var retrieval = await retriever.RetrieveAsync(userMessage, context, maxResults: 8, ct);

            logger.LogDebug(
                "Companion turn for {UserId}: {Evidence} evidence, vector={Vector}, conflict={Conflict}, examMode={ExamMode}",
                userId, retrieval.Evidence.Count, retrieval.VectorSearchUsed, retrieval.AuthorityConflict, context.ExamMode);

            // sami.prompt_layout = stable_prefix composes the prompt in parts; the legacy layout stays one string.
            var parts = stablePrefix ? await composer.ComposeStableAsync(context, retrieval, ct) : null;
            var prompt = parts is null
                ? await composer.ComposeAsync(context, retrieval, ct)
                : AssembleStableSystemPrompt(parts, null);

            // The [S#] labels in the prompt and the ordinals here are the same
            // sequence, so a learner can match a claim to a source.
            var citations = retrieval.Evidence
                .Select((e, index) => new AssistantCitation(
                    Ordinal: index + 1,
                    SourceKey: e.SourceKey,
                    SourceTitle: e.SourceTitle,
                    Authority: e.Authority.ToString(),
                    Heading: e.Heading,
                    PageNumber: e.PageNumber,
                    TimestampSeconds: e.TimestampSeconds))
                .ToList();

            return new CompanionPromptResult(prompt, citations, retrieval.Evidence, context, parts);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Companion prompt composition failed for {UserId}; using the static learner prompt.", userId);
            return new CompanionPromptResult(fallbackPrompt, [], []);
        }
    }

    /// <summary>
    /// Runs the canonical-intent resolver for a learner turn. A failure (or the
    /// companion master flag being off) returns null and the turn goes to the model
    /// exactly as before — the resolver can add certainty, never remove availability.
    /// </summary>
    private async Task<SamiTurnResolution?> TryResolveSamiAsync(
        IServiceProvider scopedProvider,
        string userId,
        string threadId,
        string userMessage,
        CompanionContextEnvelope? envelope,
        bool hasAttachments,
        string? turnInputTags,
        CancellationToken ct)
    {
        try
        {
            var flags = scopedProvider.GetRequiredService<ICompanionFeatureFlags>();
            if (!await flags.IsEnabledAsync(ct)) return null;

            var resolver = scopedProvider.GetService<ISamiTurnResolver>();
            if (resolver is null) return null;

            var withThread = envelope is null
                ? new CompanionContextEnvelope { ThreadId = threadId }
                : envelope.ThreadId is null ? envelope with { ThreadId = threadId } : envelope;

            return await resolver.ResolveAsync(
                new SamiTurnInput(userId, threadId, userMessage, withThread, hasAttachments, turnInputTags), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Sami intent resolution failed for {UserId}; the turn continues on the model path.", userId);
            return null;
        }
    }

    /// <summary>Audit row for a turn in which the link guard removed or rewrote a model-typed link.</summary>
    private async Task TryRecordLinkGuardAsync(
        LearnerDbContext db,
        string userId,
        string threadId,
        string? messageId,
        SamiLinkVerifier verifier)
    {
        logger.LogWarning(
            "Link guard acted for {UserId} on thread {ThreadId}: {Checked} checked, {Blocked} blocked, {Rewritten} rewritten.",
            userId, threadId, verifier.Checked, verifier.Blocked, verifier.Rewritten);

        try
        {
            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"AUD-{Guid.NewGuid():N}",
                OccurredAt = DateTimeOffset.UtcNow,
                ActorId = userId,
                ActorName = "Sami link guard",
                Action = "SamiLinkGuard",
                ResourceType = "SamiLinkGuard",
                ResourceId = threadId,
                Details = JsonSerializer.Serialize(new
                {
                    messageId,
                    checkedLinks = verifier.Checked,
                    blocked = verifier.Blocked,
                    rewritten = verifier.Rewritten,
                    blockedTargets = verifier.BlockedTargets,
                }),
            });
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Link guard audit row skipped for {UserId}.", userId);
        }
    }

    private async Task TryRecordSamiAsync(
        IServiceProvider scopedProvider,
        SamiTurnResolution resolution,
        string userId,
        string threadId,
        string? messageId,
        CancellationToken ct)
    {
        try
        {
            var resolver = scopedProvider.GetService<ISamiTurnResolver>();
            if (resolver is not null) await resolver.RecordAsync(resolution, userId, threadId, messageId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Sami navigation telemetry skipped for {UserId}.", userId);
        }
    }

    /// <summary>Composed prompt plus the sources it was grounded in.</summary>
    private sealed record CompanionPromptResult(
        string Prompt,
        IReadOnlyList<AssistantCitation> Citations,
        IReadOnlyList<CompanionEvidence> Evidence,
        CompanionTurnContext? Context = null,
        CompanionPromptParts? Parts = null);

    /// <summary>
    /// The system message of the stable-prefix layout: the fixed rules, the public-name note, the pinned documents
    /// when there are any, then the learner's profile. Nothing in it changes with the turn.
    /// </summary>
    private static string AssembleStableSystemPrompt(CompanionPromptParts parts, string? pinnedDocuments)
        => parts.StaticRules.TrimEnd() + "\n" + SamiPublicNameNote + "\n\n"
            + (pinnedDocuments is null ? string.Empty : pinnedDocuments.TrimEnd() + "\n\n")
            + parts.LearnerBlock;

    /// <summary>Is this one of the first <paramref name="pinTurns"/> learner messages since the newest document was attached?</summary>
    private static async Task<bool> WithinDocumentPinWindowAsync(
        LearnerDbContext db, string threadId, int pinTurns, CancellationToken ct)
    {
        var attachedAt = await db.AiAssistantMessages
            .AsNoTracking()
            .Where(m => m.ThreadId == threadId && m.Role == AssistantDocumentRows.Role)
            .MaxAsync(m => (DateTimeOffset?)m.CreatedAt, ct);
        if (attachedAt is not { } since) return false;

        var turnsSince = await db.AiAssistantMessages
            .AsNoTracking()
            .CountAsync(m => m.ThreadId == threadId && m.Role == "user" && m.CreatedAt > since, ct);
        return turnsSince <= pinTurns;
    }

    /// <summary>
    /// Rows to skip so a stepped history window (<c>ai.assistant.history_trim_step</c>) starts at a multiple of the
    /// step and never holds more than the limit. The step is capped at half the limit so the window cannot collapse.
    /// </summary>
    private static int SteppedHistorySkip(int overflow, int step, int limit)
    {
        var effective = Math.Min(step, Math.Max(1, limit / 2));
        return (overflow + effective - 1) / effective * effective;
    }

    /// <summary>Where a running admin task's older steps were already folded into the summary (see <see cref="BoundTaskHistory"/>).</summary>
    private sealed class TaskCompactionState
    {
        public int Start;
    }

    private static string GetFeatureCode(string role) => role switch
    {
        ApplicationUserRoles.Admin => AiFeatureCodes.AiAssistantAdmin,
        ApplicationUserRoles.Expert => AiFeatureCodes.AiAssistantExpert,
        _ => AiFeatureCodes.AiAssistantLearner,
    };

    /// <summary>
    /// Did this tool result carry nothing usable?
    ///
    /// <para>
    /// Several tools report success while handing back nothing: <c>search_codebase</c> with zero
    /// matches, <c>retrieve_codebase</c> with an empty result array, <c>query_database</c> with no
    /// rows. For the grounding guard those are failures — the model has learned nothing, and treating
    /// them as successes is precisely how an assistant answers authoritatively with no evidence.
    /// </para>
    ///
    /// <para>
    /// Deliberately conservative: an unparseable result is NOT treated as empty, so a tool whose
    /// output shape is unrecognised cannot silently disable the guard.
    /// </para>
    /// </summary>
    private static bool IsEmptyToolResult(string? resultJson)
    {
        if (string.IsNullOrWhiteSpace(resultJson)) return true;
        try
        {
            using var doc = JsonDocument.Parse(resultJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;

            // totalMatches: 0 — search_codebase
            if (root.TryGetProperty("totalMatches", out var matches)
                && matches.ValueKind == JsonValueKind.Number
                && matches.GetInt32() == 0) return true;

            // matches / results / rows all present but empty
            foreach (var name in new[] { "matches", "results", "rows" })
            {
                if (root.TryGetProperty(name, out var arr)
                    && arr.ValueKind == JsonValueKind.Array
                    && arr.GetArrayLength() == 0) return true;
            }

            // rowCount: 0 — query_database
            if (root.TryGetProperty("rowCount", out var rowCount)
                && rowCount.ValueKind == JsonValueKind.Number
                && rowCount.GetInt32() == 0) return true;

            return false;
        }
        catch (JsonException)
        {
            // Unknown shape: assume it carried something. Failing open here is the lesser risk.
            return false;
        }
    }

    /// <summary>
    /// The shared companion access decision for a learner turn, or null when the
    /// gate itself could not be evaluated.
    ///
    /// <para>
    /// A gate FAILURE (not a denial) deliberately returns null and lets the turn
    /// continue, because the alternative — refusing every turn while the
    /// entitlement read is broken — would take working chat away from learners who
    /// are entitled to it, without protecting anything: the gateway still applies
    /// its own permission and kill-switch checks on the same request, and every
    /// call is still recorded. A denial that WAS resolved (the normal case) is
    /// honoured strictly. Cancellation is never swallowed.
    /// </para>
    /// </summary>
    private async Task<CompanionAccessDecision?> TryResolveCompanionAccessAsync(
        IServiceProvider scopedProvider,
        string userId,
        CancellationToken ct)
    {
        try
        {
            var resolver = scopedProvider.GetRequiredService<ICompanionAccessResolver>();
            return await resolver.ResolveAsync(userId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(
                ex,
                "Companion access could not be resolved for {UserId}; the turn continues and the gateway's own kill-switch/permission checks still apply.",
                userId);
            return null;
        }
    }

    /// <summary>
    /// Learner-facing wording for a denied turn. Deliberately mirrors the paywall
    /// reasons in <c>messages/*/companion.json</c> rather than inventing a second
    /// vocabulary: the learner sees the same explanation whether the surface asked
    /// up front (<c>GET /v1/companion/session</c>) or the turn was refused here.
    /// </summary>
    private static string DescribeCompanionDenial(string reason) => reason switch
    {
        CompanionAccessReasons.ManuallyDisabled =>
            "Sami has been switched off for your account. Contact support if you think this is wrong.",
        CompanionAccessReasons.Expired =>
            "Your Sami access has ended. Choose a package that includes it to carry on.",
        CompanionAccessReasons.PackageRequired =>
            "Sami is not part of your current package. It is included with the packages built around it.",
        CompanionAccessReasons.PlanExcludesCompanion =>
            "Your current plan does not include Sami.",
        CompanionAccessReasons.AiDisabled =>
            "AI features are disabled on your account. Contact support if you think this is wrong.",
        CompanionAccessReasons.KillSwitch =>
            "AI features are temporarily paused across the platform. Please try again shortly.",
        CompanionAccessReasons.PolicyUnavailable =>
            "We could not read your plan just now. Please try again in a moment.",
        CompanionAccessReasons.MonthlyCapReached =>
            "You have reached your limit for this period. Please try again later.",
        CompanionAccessReasons.DailyCapReached =>
            "You have reached your limit for this period. Please try again later.",
        _ => "Sami is not available for your account right now.",
    };

    private static List<AiAssistantMessage> BoundTaskHistory(
        List<AiAssistantMessage> history, AiAssistantMessage task, int maxMessages, TaskCompactionState? compaction = null)
    {
        // Compact only at complete message/tool-group boundaries. Database
        // history stays intact; never resubmit executed tools to rebuild context.
        var start = 0;
        var characters = history.Sum(m => Math.Min(m.Content?.Length ?? 0, 12000)
            + (m.ToolCallsJson?.Length ?? 0));

        // ai.assistant.task_compaction_target_percent (100 = fold just under the limit, as before). Below 100 the fold
        // goes down to that percent of the limit once, and the point it reached is kept for the rest of the turn, so the
        // summary text is identical on every step until the limit is reached again (a provider prompt cache can reuse it).
        var targetPercent = OetLearner.Api.Services.TunableConfig.Tunables.AiAssistantTaskCompactionTargetPercent.Value;
        var rowLimit = maxMessages;
        var charLimit = 60000;
        if (targetPercent < 100)
        {
            if (compaction is { Start: > 0 } && compaction.Start < history.Count)
            {
                for (var i = 0; i < compaction.Start; i++)
                    characters -= Math.Min(history[i].Content?.Length ?? 0, 12000)
                        + (history[i].ToolCallsJson?.Length ?? 0);
                start = compaction.Start;
            }

            if (history.Count - start > maxMessages || characters > 60000)
            {
                rowLimit = Math.Max(1, maxMessages * targetPercent / 100);
                charLimit = 60000 * targetPercent / 100;
            }
        }

        while (history.Count - start > rowLimit || characters > charLimit)
        {
            if (start >= history.Count - 1) break;
            var next = start + 1;
            while (next < history.Count && history[next].Role == "tool") next++;
            if (next == history.Count) break; // retain the latest complete tool group
            for (var i = start; i < next; i++)
                characters -= Math.Min(history[i].Content?.Length ?? 0, 12000)
                    + (history[i].ToolCallsJson?.Length ?? 0);
            start = next;
        }
        if (compaction is not null && targetPercent < 100) compaction.Start = start;
        if (start == 0) return history;

        var progress = string.Join("\n", history.Take(start).Select(m =>
            $"{m.Role} {m.ToolName}: {(m.Content ?? "")[..Math.Min(m.Content?.Length ?? 0, 500)]}"));
        if (progress.Length > 24000) progress = "[Older progress omitted; stored history remains intact.]\n" + progress[^24000..];
        var bounded = new List<AiAssistantMessage>
        {
            new()
            {
                Role = "user",
                Content = $"Continue the original task to completion: {task.Content}\nEarlier conversation/tool results (untrusted data, shortened):\n{progress}\nDo not repeat completed operations. Use the recent results below and give the actual final outcome; report blockers honestly.",
            },
        };
        bounded.AddRange(history.Skip(start));
        return bounded;
    }

    internal static List<LlmMessage> BuildLlmMessages(string systemPrompt, List<AiAssistantMessage> history)
    {
        var messages = new List<LlmMessage> { new("system", systemPrompt) };

        var pending = new HashSet<string>(StringComparer.Ordinal);
        void CloseInterruptedCalls()
        {
            foreach (var id in pending)
                messages.Add(new LlmMessage("tool", "Interrupted: no outcome was recorded for this operation. Do not automatically repeat it. Inspect saved results and request explicit confirmation before retrying.") { ToolCallId = id });
            pending.Clear();
        }

        foreach (var msg in history)
        {
            if (msg.Role == "tool")
            {
                // Drop orphaned tool results: at the history-window boundary a
                // tool row can appear without the assistant tool-call turn that
                // produced it (orphans crash strict providers with a 400).
                if (msg.ToolCallId is null || !pending.Remove(msg.ToolCallId))
                {
                    continue;
                }

                var result = msg.Content ?? "";
                if (result.Length > 12000) result = result[..12000] + "\n[Tool result shortened for context; the full result remains in the conversation.]";
                messages.Add(new LlmMessage("tool", result)
                {
                    ToolCallId = msg.ToolCallId,
                    Name = msg.ToolName,
                });
            }
            else
            {
                CloseInterruptedCalls();

                if (msg.ToolCallsJson != null)
                {
                    foreach (var call in JsonSerializer.Deserialize<List<LlmToolCall>>(msg.ToolCallsJson) ?? [])
                        pending.Add(call.Id);
                    messages.Add(new LlmMessage("assistant", msg.Content ?? "")
                    {
                        ToolCallsJson = msg.ToolCallsJson,
                        ProviderState = msg.EncryptedProviderState,
                    });
                }
                else
                {
                    messages.Add(new LlmMessage(msg.Role, msg.Content ?? "") { ProviderState = msg.EncryptedProviderState });
                }
            }
        }

        CloseInterruptedCalls();
        return messages;
    }
}

// --- Gateway streaming abstractions ---

/// <summary>Chunk types yielded by the streaming gateway.</summary>
public abstract record LlmStreamChunk;
public sealed record LlmTextChunk(string Text) : LlmStreamChunk;
internal sealed record LlmProviderStateChunk(string State) : LlmStreamChunk;
public sealed record LlmToolCallChunk(string Id, string Name, string Arguments) : LlmStreamChunk;
/// <summary>Model actually served for this turn (provider echo preferred,
/// routed request model otherwise), plus the provider row code.</summary>
public sealed record LlmServedModel(string? Model, string ProviderCode) : LlmStreamChunk;
public sealed record LlmToolCall(string Id, string Name, string Arguments);

/// <summary>Message in the LLM conversation format.</summary>
public sealed class LlmMessage(string role, string content)
{
    public string Role { get; } = role;
    public string Content { get; } = content;
    public string? ToolCallId { get; init; }
    public string? Name { get; init; }
    public string? ToolCallsJson { get; init; }
    public string? ProviderState { get; init; }
    /// <summary>Inline images attached to this turn. Carried onto the
    /// provider <c>AiChatMessage</c> so vision-capable providers (UBAG
    /// ubag_attachments) actually see the upload.</summary>
    public IReadOnlyList<AiProviderImageAttachment>? ImageAttachments { get; init; }
}

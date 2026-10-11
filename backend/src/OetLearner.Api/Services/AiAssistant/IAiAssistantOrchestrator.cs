using OetLearner.Api.Hubs;
using OetLearner.Api.Services.Rulebook;

using OetLearner.Api.Services.Companion;

namespace OetLearner.Api.Services.AiAssistant;

/// <summary>
/// Core orchestrator interface for the AI Assistant. Implements a ReAct
/// (Reasoning + Acting) loop that:
/// 1. Selects system prompt based on role
/// 2. Builds message history from thread
/// 3. Calls the LLM via IAiGatewayService with tool definitions
/// 4. Executes tool calls via the tool registry
/// 5. Loops until the model produces a final text response or max iterations
///
/// Streams events back to the caller via IAsyncEnumerable.
/// </summary>
public interface IAiAssistantOrchestrator
{
    /// <summary>Creates a new thread for the given user and role.</summary>
    Task<AiAssistantThreadDto> CreateThreadAsync(
        string userId, string role, string? title, CancellationToken ct);

    /// <summary>Renames a thread owned by the user. Returns false when the
    /// thread does not exist or belongs to someone else.</summary>
    Task<bool> RenameThreadAsync(
        string threadId, string userId, string title, CancellationToken ct);

    /// <summary>Pins a UBAG model override onto a thread owned by the user
    /// (null clears it back to the feature-route default). Returns false when
    /// the thread does not exist or belongs to someone else.</summary>
    Task<bool> SetThreadModelAsync(
        string threadId, string userId, string? model, CancellationToken ct);

    /// <summary>
    /// Runs a single turn of the assistant: processes the user message through
    /// the ReAct loop and yields streaming events.
    /// </summary>
    /// <param name="context">
    /// Optional bounded surface hint from the client (identifiers, never content):
    /// which page, resource, question or video position the learner is looking at.
    /// It biases retrieval and lets the companion answer "this question" — it can
    /// never widen entitlement, and exam mode is resolved from the database
    /// regardless of what it says.
    /// </param>
    /// <param name="imageAttachments">Inline images for this turn (vision).
    /// Forwarded to the provider as native parts / ubag_attachments.</param>
    /// <param name="documentAttachment">Extracted document text for this turn,
    /// folded into the prompt so text-only providers can answer about it.</param>
    /// <param name="clientMessageId">The id the browser minted for the learner's message.
    /// Makes the send idempotent: a re-delivery finds the stored message instead of
    /// writing a second copy, and a turn that already finished is returned, not re-run.</param>
    IAsyncEnumerable<AssistantStreamEvent> RunTurnAsync(
        string threadId, string userId, string role, string userMessage,
        CompanionContextEnvelope? context,
        CancellationToken ct,
        IReadOnlyList<AiProviderImageAttachment>? imageAttachments = null,
        AiProviderDocumentAttachment? documentAttachment = null,
        string? clientMessageId = null,
        string? inputTags = null);

    /// <summary>Is a turn currently running for this learner's thread? (server-owned, so it
    /// is true across a dropped socket).</summary>
    bool IsTurnRunning(string threadId, string userId);

    /// <summary>What a reconnecting client needs to recover a conversation: whether a turn is
    /// still running, whether the last learner message is unanswered, and how many documents
    /// are attached. Null when the thread is not this user's.</summary>
    Task<AiAssistantThreadStateDto?> GetThreadStateAsync(string threadId, string userId, CancellationToken ct);

    /// <summary>Cancels a running turn for the given thread. Returns false
    /// when there was no active turn for that thread, or it belongs to
    /// someone else -- callers must not report success in either case.</summary>
    Task<bool> CancelTurnAsync(string threadId, string userId, CancellationToken ct);

    /// <summary>Gets message history for a thread.</summary>
    Task<List<AiAssistantMessageDto>> GetMessagesAsync(
        string threadId, string userId, int skip, int take, CancellationToken ct);

    /// <summary>Lists threads for a user.</summary>
    Task<List<AiAssistantThreadDto>> ListThreadsAsync(
        string userId, int skip, int take, CancellationToken ct);

    /// <summary>Deletes (archives) a thread.</summary>
    Task<bool> ArchiveThreadAsync(string threadId, string userId, CancellationToken ct);
}

/// <summary>Recovery state for one conversation. See <see cref="IAiAssistantOrchestrator.GetThreadStateAsync"/>.</summary>
public sealed record AiAssistantThreadStateDto(
    bool TurnRunning,
    bool AwaitingReply,
    string? LastUserMessageId,
    int DocumentCount);

public sealed record AiAssistantMessageDto(
    string Id,
    string Role,
    string? Content,
    string? ToolCallsJson,
    string? ToolCallId,
    string? ToolName,
    string? Model,
    DateTimeOffset CreatedAt,
    /// <summary>
    /// AI Learning Companion citations, as stored. Null for every message with no
    /// retrieval behind it, which is every admin/expert assistant message.
    /// </summary>
    string? CitationsJson = null);

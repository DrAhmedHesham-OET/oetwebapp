using Microsoft.AspNetCore.SignalR;
using OetLearner.Api.Hubs;
using OetLearner.Api.Services.Companion;
using OetLearner.Api.Services.Rulebook;

namespace OetLearner.Api.Services.AiAssistant;

/// <summary>One assistant turn to run on the server, already validated by the hub.</summary>
public sealed record AssistantTurnRequest(
    string ThreadId,
    string UserId,
    string Role,
    string UserMessage,
    CompanionContextEnvelope? Context,
    IReadOnlyList<AiProviderImageAttachment>? Images,
    AiProviderDocumentAttachment? Document,
    string? ClientMessageId,
    // Free-form route hints from the hub (currently "voice"); used only for usage telemetry.
    string? InputTags = null);

public enum AssistantTurnStart
{
    /// <summary>The turn was accepted and is running.</summary>
    Started,

    /// <summary>The same learner message is already being answered — a re-delivery, so nothing to do.</summary>
    AlreadyRunningSameMessage,

    /// <summary>A different message is being answered in this conversation.</summary>
    AlreadyRunningOtherMessage,
}

/// <summary>
/// Runs assistant turns on the server, independent of any socket.
///
/// <para>
/// A turn used to be a loop inside the hub invocation, bound to
/// <c>Context.ConnectionAborted</c> and writing to <c>Clients.Caller</c>. Backgrounding
/// the browser, a phone changing network or a proxy recycling the long-poll all end that
/// connection, and with it the turn: the provider call was abandoned, the answer was
/// never stored, and the learner came back to a conversation that looked as though it had
/// swallowed their message. Reconnect timeouts cannot fix that, because nothing was left
/// running to reconnect to.
/// </para>
///
/// <para>
/// Now the learner's message is stored first, the turn runs here until it finishes (or
/// the host is stopping, or the learner cancels it), the answer is stored, and the live
/// events are sent to the learner's user group so whichever connection they have by then
/// — the original one, its automatic reconnect, or another device — receives them. A
/// client that was away simply reads the stored answer.
/// </para>
/// </summary>
public interface IAssistantTurnHost
{
    AssistantTurnStart Start(AssistantTurnRequest request);
}

public sealed class AssistantTurnHost(
    IServiceScopeFactory scopeFactory,
    IHubContext<AiAssistantHub> hub,
    IHostApplicationLifetime lifetime,
    ILogger<AssistantTurnHost> logger) : IAssistantTurnHost
{
    public AssistantTurnStart Start(AssistantTurnRequest request)
    {
        if (AiAssistantOrchestrator.TryGetRunningTurn(request.ThreadId, request.UserId, out var runningMessageId))
        {
            return !string.IsNullOrEmpty(request.ClientMessageId)
                && string.Equals(request.ClientMessageId, runningMessageId, StringComparison.OrdinalIgnoreCase)
                    ? AssistantTurnStart.AlreadyRunningSameMessage
                    : AssistantTurnStart.AlreadyRunningOtherMessage;
        }

        // Deliberately not awaited and not tied to the caller's token: see the type comment.
        _ = Task.Run(() => RunAsync(request));
        return AssistantTurnStart.Started;
    }

    private async Task RunAsync(AssistantTurnRequest request)
    {
        var clients = hub.Clients.Group($"user:{request.UserId}");
        var stopping = lifetime.ApplicationStopping;

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var orchestrator = scope.ServiceProvider.GetRequiredService<IAiAssistantOrchestrator>();

            await foreach (var evt in orchestrator.RunTurnAsync(
                request.ThreadId, request.UserId, request.Role, request.UserMessage, request.Context,
                stopping, request.Images, request.Document, request.ClientMessageId, request.InputTags))
            {
                await DispatchAsync(clients, request.ThreadId, evt);
            }
        }
        catch (OperationCanceledException)
        {
            // Host shutdown or an explicit cancel: the stored state is what the client recovers from.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "AI Assistant turn failed for user {UserId} thread {ThreadId}", request.UserId, request.ThreadId);
            await SendAsync(clients, "TurnError", request.ThreadId, "INTERNAL_ERROR",
                "An unexpected error occurred. Please try again.");
        }
    }

    private async Task DispatchAsync(IClientProxy clients, string threadId, AssistantStreamEvent evt)
    {
        switch (evt)
        {
            case AssistantTextDelta delta:
                await SendAsync(clients, "MessageDelta", threadId, delta.Chunk);
                break;

            case AssistantToolCallStart toolStart:
                await SendAsync(clients, "ToolCallStart", threadId,
                    toolStart.ToolCallId, toolStart.ToolName, toolStart.ArgsJson);
                break;

            case AssistantToolCallResult toolResult:
                await SendAsync(clients, "ToolCallResult", threadId,
                    toolResult.ToolCallId, toolResult.ResultJson, toolResult.IsError);
                break;

            case AssistantCitationsResolved citations:
                await SendAsync(clients, "Citations", threadId, citations.Citations);
                break;

            case AssistantTurnComplete complete:
                await SendAsync(clients, "MessageComplete", threadId, complete.MessageId, complete.FullContent);
                break;

            case AssistantTurnError error:
                await SendAsync(clients, "TurnError", threadId, error.ErrorCode, error.ErrorMessage);
                break;
        }
    }

    // A delivery failure must never end the turn: the answer is stored regardless, and the
    // client recovers it from the stored thread.
    private async Task SendAsync(IClientProxy clients, string method, params object?[] args)
    {
        try
        {
            // Bounded: a group send awaits every member connection, and a frozen background tab's
            // long-poll can otherwise hold the whole stream for as long as its client timeout.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.AiLeftAssistantSendTimeoutSeconds.Value));
            await clients.SendCoreAsync(method, args, timeout.Token);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "AI Assistant event {Method} could not be delivered; the stored thread is authoritative.", method);
        }
    }
}

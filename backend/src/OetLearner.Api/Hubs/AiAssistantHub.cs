using System.Runtime.CompilerServices;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiAssistant;
using OetLearner.Api.Services.Rulebook;

using OetLearner.Api.Services.Companion;

namespace OetLearner.Api.Hubs;

/// <summary>
/// SignalR hub for the AI Assistant. Supports multi-role access (admin, expert, learner)
/// with role-scoped tool availability and system prompts.
///
/// Client → Server methods:
///   StartTurn(threadId, userMessage, context?) — begins an assistant turn with streaming response
///   CancelTurn(threadId) — cancels a running turn
///   CreateThread(title?) — creates a new thread
///
/// Server → Client events:
///   MessageDelta(threadId, chunk) — streaming text chunk
///   MessageComplete(threadId, messageId, fullContent) — turn complete
///   ToolCallStart(threadId, toolCallId, toolName, args) — tool invocation starting
///   ToolCallResult(threadId, toolCallId, result) — tool result
///   TurnError(threadId, errorCode, errorMessage) — error during turn
///   ThreadCreated(threadId, title) — new thread created
/// </summary>
[Authorize]
public class AiAssistantHub(
    IAiAssistantOrchestrator orchestrator,
    IAssistantTurnHost turnHost,
    ICompanionVoiceService voice,
    ICompanionAccessResolver companionAccess,
    LearnerDbContext db,
    ILogger<AiAssistantHub> logger) : Hub
{
    /// <summary>The learner-facing text when a Free Sami Trial learner tries a voice note, image, PDF or file (D-016).</summary>
    internal const string FreeTrialTextOnlyMessage =
        "Voice notes, images, PDFs and files are available with Full Sami access. "
        + "On the free trial you can chat with Sami by text. Choose one of the eligible courses or packages to unlock everything.";

    private static string? GetUserId(HubCallerContext context)
        => context.User?.FindFirstValue(ClaimTypes.NameIdentifier);

    private static string GetUserRole(HubCallerContext context)
        => Endpoints.AiAssistantEndpoints.GetUserRole(context.User);

    public override async Task OnConnectedAsync()
    {
        var userId = GetUserId(Context);
        if (string.IsNullOrWhiteSpace(userId))
        {
            Context.Abort();
            return;
        }

        // Add to user-specific group for targeted notifications
        await Groups.AddToGroupAsync(Context.ConnectionId, $"user:{userId}");
        // Debug, not Information: fires on every reconnect (mobile background/
        // foreground, network blips) -- high-frequency, high-cardinality, and
        // not actionable at connect-time severity.
        logger.LogDebug("AI Assistant hub connected: {UserId} ({Role})",
            userId, GetUserRole(Context));
        await base.OnConnectedAsync();
    }

    /// <summary>
    /// Creates a new conversation thread for the current user.
    /// </summary>
    public async Task<AiAssistantThreadDto?> CreateThread(string? title)
    {
        var userId = GetUserId(Context);
        if (string.IsNullOrWhiteSpace(userId)) return null;

        var role = GetUserRole(Context);
        var thread = await orchestrator.CreateThreadAsync(userId, role, title, Context.ConnectionAborted);

        await Clients.Caller.SendAsync("ThreadCreated", thread.Id, thread.Title);
        return thread;
    }

    /// <summary>
    /// Starts an assistant turn: sends user message, triggers the ReAct loop,
    /// and streams response chunks back via MessageDelta events.
    /// </summary>
    /// <param name="context">
    /// Optional surface hint: identifiers only (route, resource, question, video
    /// position), never page content. The server resolves what they mean and
    /// whether the learner may see them; exam mode is decided from the database
    /// and ignores this entirely.
    /// </param>
    /// <param name="imageAttachments">Inline images for this turn. Each entry
    /// is <c>data:{mime};base64,{bytes}</c>; the orchestrator forwards them to
    /// the provider as native vision parts (UBAG: ubag_attachments). Cap and
    /// type checks are enforced server-side.</param>
    /// <param name="documentAttachment">Extracted document text for this turn
    /// (<c>fileName|mimeType|text</c>, pipe-escaped by the client). Folded
    /// into the prompt so text-only providers can answer about the file.</param>
    /// <param name="audioAttachment">One voice note for this turn, as
    /// <c>data:{mime};base64,{bytes}</c>. Transcribed server-side through the
    /// platform's existing ASR pipeline and folded into the message as the
    /// learner's own words; the transcript is echoed back so they can see what
    /// was heard.</param>
    /// <param name="clientMessageId">The id the browser minted for this message. It
    /// becomes the stored message's id, so re-sending the same message after a
    /// reconnect is recognised and never creates a second copy or a second answer.</param>
    /// <remarks>
    /// This method only validates and hands the turn to <see cref="IAssistantTurnHost"/>;
    /// it returns as soon as the turn is accepted. The turn itself runs on the server and
    /// streams to the user's group, so it neither depends on this connection staying open
    /// nor occupies this connection's invocation slot (which is what let CancelTurn queue
    /// behind it before).
    /// </remarks>
    public Task StartTurn(
        string threadId,
        string userMessage,
        CompanionContextEnvelope? context = null,
        IReadOnlyList<string>? imageAttachments = null,
        string? documentAttachment = null,
        string? audioAttachment = null)
        // Tabs opened before the idempotent-send release still call this 6-argument shape, and
        // SignalR rejects an invocation whose argument count differs from the target's. It keeps
        // working (without the retry-safety id) until those tabs reload.
        => StartTurnCoreAsync(threadId, userMessage, context, imageAttachments, documentAttachment, audioAttachment, null);

    /// <summary>
    /// Current client entry point: identical to <see cref="StartTurn"/> plus the browser-minted
    /// message id that makes a re-send idempotent.
    /// </summary>
    public Task StartTurnWithId(
        string threadId,
        string userMessage,
        CompanionContextEnvelope? context,
        IReadOnlyList<string>? imageAttachments,
        string? documentAttachment,
        string? audioAttachment,
        string? clientMessageId)
        => StartTurnCoreAsync(threadId, userMessage, context, imageAttachments, documentAttachment, audioAttachment, clientMessageId);

    private async Task StartTurnCoreAsync(
        string threadId,
        string userMessage,
        CompanionContextEnvelope? context,
        IReadOnlyList<string>? imageAttachments,
        string? documentAttachment,
        string? audioAttachment,
        string? clientMessageId)
    {
        var userId = GetUserId(Context);
        if (string.IsNullOrWhiteSpace(userId)) return;

        var role = GetUserRole(Context);

        // The Free Sami Trial is TEXT ONLY (D-016): refused before anything is parsed, stored or transcribed, so a
        // trial learner can never spend the paid speech service or the provider on an attachment.
        var carriesAttachment = (imageAttachments?.Count ?? 0) > 0
            || !string.IsNullOrWhiteSpace(documentAttachment)
            || !string.IsNullOrWhiteSpace(audioAttachment);
        if (carriesAttachment
            && !string.Equals(role, ApplicationUserRoles.Admin, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(role, ApplicationUserRoles.Expert, StringComparison.OrdinalIgnoreCase)
            && await IsOnFreeTrialAsync(userId))
        {
            await Clients.Caller.SendAsync("TurnError", threadId, "FREE_TRIAL_TEXT_ONLY", FreeTrialTextOnlyMessage,
                cancellationToken: Context.ConnectionAborted);
            return;
        }

        // Attachment guardrails (fail-closed): images are data-URLs capped at
        // 3 per turn / 5 MB each, images-only mime allowlist, and document
        // text capped at 60 KB. Anything over the line drops the attachment
        // with a TurnError instead of reaching the provider.
        var images = AiAssistantAttachmentGuard.ParseImages(imageAttachments, out var imageError);
        if (imageError is not null)
        {
            await Clients.Caller.SendAsync("TurnError", threadId, "ATTACHMENT_REJECTED", imageError,
                cancellationToken: Context.ConnectionAborted);
            return;
        }
        var document = AiAssistantAttachmentGuard.ParseDocument(documentAttachment, out var documentError);
        if (documentError is not null)
        {
            await Clients.Caller.SendAsync("TurnError", threadId, "ATTACHMENT_REJECTED", documentError,
                cancellationToken: Context.ConnectionAborted);
            return;
        }

        var audio = AiAssistantAttachmentGuard.ParseAudio(audioAttachment, out var audioError);
        if (audioError is not null)
        {
            await Clients.Caller.SendAsync("TurnError", threadId, "ATTACHMENT_REJECTED", audioError,
                cancellationToken: Context.ConnectionAborted);
            return;
        }

        // Voice in. The transcript replaces the (usually empty) typed message and
        // is echoed back to the client, because a learner who spoke needs to see
        // what was heard — a misheard drug name that silently becomes the
        // question produces an answer to something they never asked.
        string? voiceTags = null;
        if (audio is not null && await TryReuseRedeliveredMessageAsync(userId, threadId, clientMessageId) is { } storedMessage)
        {
            // A re-delivered send whose turn is already answered or running: the stored message stands in for the
            // recording, so the speech service is not paid a second time. The orchestrator hands back the stored answer.
            var voiceOnly = string.IsNullOrWhiteSpace(userMessage);
            userMessage = storedMessage;

            // This connection never heard the first echo and the client fills a voice-only bubble from it. With typed
            // text the client already holds that text and appends the echo to it, so it is not echoed twice.
            if (voiceOnly)
            {
                await Clients.Caller.SendAsync(
                    "VoiceTranscript", threadId, storedMessage, null, null, null,
                    cancellationToken: Context.ConnectionAborted);
            }
        }
        else if (audio is not null)
        {
            var transcript = await voice.TranscribeAsync(
                audio.Data, audio.MimeType, locale: CompanionVoiceService.AutoLanguage, Context.ConnectionAborted);

            if (!transcript.Ok)
            {
                var message = transcript.Error switch
                {
                    "no_speech_detected" => "I could not hear anything in that recording. Try again, or type it instead.",
                    "empty_audio" => "That recording was empty.",
                    "asr_auto_language_unavailable" =>
                        "Voice notes in Arabic or mixed Arabic-English need the multilingual speech service, which is not available right now. Please type your message instead.",
                    // Deliberately not "something went wrong": voice being
                    // unconfigured is a permanent state on this deployment, and
                    // telling the learner to retry would waste their time.
                    _ => "Voice messages are not available at the moment. Please type your message instead.",
                };

                await Clients.Caller.SendAsync("TurnError", threadId, "VOICE_UNAVAILABLE", message,
                    cancellationToken: Context.ConnectionAborted);
                return;
            }

            // Language, confidence and the words the recogniser was unsure of ride along as
            // extra arguments: clients that read only (threadId, text) are unaffected.
            await Clients.Caller.SendAsync(
                "VoiceTranscript", threadId, transcript.Text, transcript.Language, transcript.Confidence,
                transcript.UncertainWords,
                cancellationToken: Context.ConnectionAborted);

            userMessage = string.IsNullOrWhiteSpace(userMessage)
                ? transcript.Text
                : $"{userMessage}\n{transcript.Text}";
            voiceTags = SamiVoiceNote.BuildTags(transcript);
        }


        // Fail fast on a send that would give the assistant nothing at all to answer (no
        // text, no image, no document); an image-only send is still a real question.
        if (string.IsNullOrWhiteSpace(userMessage) && images is null && document is null)
        {
            await Clients.Caller.SendAsync("TurnError", threadId, "EMPTY_MESSAGE",
                "Write a message or attach something before sending.",
                cancellationToken: Context.ConnectionAborted);
            return;
        }

        var started = turnHost.Start(new AssistantTurnRequest(
            threadId, userId, role, userMessage, context, images, document, clientMessageId,
            voiceTags));

        if (started == AssistantTurnStart.AlreadyRunningOtherMessage)
        {
            await Clients.Caller.SendAsync("TurnError", threadId, "TURN_ALREADY_RUNNING",
                "A task is already running in this conversation. Wait for it or cancel it before starting another.",
                cancellationToken: Context.ConnectionAborted);
        }
        // AlreadyRunningSameMessage: a re-delivery of the send that is already being
        // answered. The live events (or the stored answer) reach the client either way.
    }

    /// <summary>
    /// The stored text of a voice send that is being delivered again (same browser message id, same conversation, same
    /// learner), or null when the recording must be transcribed as usual. Reused only while the earlier turn is running
    /// or already has its answer; a turn with no answer is transcribed again so the words the recogniser was unsure of
    /// are read back (the uncertainty flags are not stored with the message).
    /// </summary>
    private async Task<string?> TryReuseRedeliveredMessageAsync(string userId, string threadId, string? clientMessageId)
    {
        if (!OetLearner.Api.Services.TunableConfig.Tunables.SamiVoiceRedeliveryReuseEnabled.Value) return null;

        // The orchestrator only ever stores an id in the GUID "N" shape (it ignores anything else).
        if (string.IsNullOrWhiteSpace(clientMessageId) || !Guid.TryParse(clientMessageId.Trim(), out var parsed)) return null;
        var messageId = parsed.ToString("N");
        var ct = Context.ConnectionAborted;

        try
        {
            if (!await db.AiAssistantThreads.AsNoTracking().AnyAsync(t => t.Id == threadId && t.UserId == userId, ct)) return null;

            var stored = await db.AiAssistantMessages.AsNoTracking()
                .Where(m => m.Id == messageId && m.ThreadId == threadId && m.Role == "user")
                .Select(m => new { m.Content, m.CreatedAt })
                .FirstOrDefaultAsync(ct);
            if (stored is null || string.IsNullOrWhiteSpace(stored.Content)) return null;

            if (AiAssistantOrchestrator.TryGetRunningTurn(threadId, userId, out var runningMessageId)
                && string.Equals(runningMessageId, messageId, StringComparison.OrdinalIgnoreCase))
            {
                return stored.Content;
            }

            // The answer to this message sits between it and the learner's next one (the orchestrator's own bound).
            var sentAt = stored.CreatedAt;
            var nextUserAt = await db.AiAssistantMessages.AsNoTracking()
                .Where(m => m.ThreadId == threadId && m.Role == "user" && m.CreatedAt > sentAt)
                .OrderBy(m => m.CreatedAt)
                .Select(m => (DateTimeOffset?)m.CreatedAt)
                .FirstOrDefaultAsync(ct);

            var answers = db.AiAssistantMessages.AsNoTracking()
                .Where(m => m.ThreadId == threadId && m.Role == "assistant" && m.ToolCallsJson == null && m.CreatedAt > sentAt);
            if (nextUserAt is { } boundary) answers = answers.Where(m => m.CreatedAt < boundary);

            return await answers.AnyAsync(ct) ? stored.Content : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // An unreadable store means "transcribe as usual", never a failed send.
            logger.LogDebug(ex, "Re-delivered voice send could not be checked for thread {ThreadId}.", threadId);
            return null;
        }
    }

    private async Task<bool> IsOnFreeTrialAsync(string userId)
    {
        try
        {
            var decision = await companionAccess.ResolveAsync(userId, Context.ConnectionAborted);
            return decision.FreeTrial is { TextOnly: true };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Unreadable access: the orchestrator's own gate still applies to the turn.
            logger.LogWarning(ex, "Free Sami trial state could not be read for {UserId}.", userId);
            return false;
        }
    }

    /// <summary>
    /// Cancels a running turn for the given thread.
    /// </summary>
    public async Task CancelTurn(string threadId)
    {
        var userId = GetUserId(Context);
        if (string.IsNullOrWhiteSpace(userId)) return;

        var cancelled = await orchestrator.CancelTurnAsync(threadId, userId, Context.ConnectionAborted);
        if (cancelled)
        {
            // The learner's other open tabs/devices are showing this turn too; tell all of them.
            await Clients.Group($"user:{userId}").SendAsync("TurnCancelled", threadId);
        }
    }
}

// --- DTOs for hub communication ---

public sealed record AiAssistantThreadDto(string Id, string Title, string Role, DateTimeOffset CreatedAt, string? ModelOverride = null);

/// <summary>A validated voice note, ready to transcribe.</summary>
internal sealed record CompanionAudioAttachment(string MimeType, byte[] Data);

/// <summary>Attachment guardrails shared by every assistant turn. Kept on the
/// hub (not the orchestrator) so rejection happens before any DB write, usage
/// record, or provider call.</summary>
internal static class AiAssistantAttachmentGuard
{
    // Admin-editable (Admin > Settings > All backend tunables); defaults are the original 3 / 5 MB / 60,000 / 20 MB.
    internal static int MaxImagesPerTurn => OetLearner.Api.Services.TunableConfig.Tunables.AiAssistantMaxImagesPerTurn.Value;
    internal static int MaxImageMb => OetLearner.Api.Services.TunableConfig.Tunables.AiAssistantMaxImageMb.Value;
    internal static int MaxImageBytes => MaxImageMb * 1024 * 1024;
    internal static int MaxDocumentChars => OetLearner.Api.Services.TunableConfig.Tunables.AiAssistantMaxDocumentChars.Value;

    private static readonly HashSet<string> AllowedImageMimes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg", "image/png", "image/gif", "image/webp",
    };

    internal static int MaxAudioMb => OetLearner.Api.Services.TunableConfig.Tunables.AiAssistantMaxAudioMb.Value;
    internal static int MaxAudioBytes => MaxAudioMb * 1024 * 1024;

    private static readonly HashSet<string> AllowedAudioMimes = new(StringComparer.OrdinalIgnoreCase)
    {
        "audio/webm", "audio/ogg", "audio/mpeg", "audio/mp3", "audio/mp4",
        "audio/m4a", "audio/x-m4a", "audio/wav", "audio/x-wav", "audio/flac",
    };

    /// <summary>
    /// One voice note per turn, as a data URL.
    ///
    /// <para>
    /// The cap is larger than the image cap because speech is bulky — twenty
    /// megabytes is roughly twenty minutes of compressed audio, past which the
    /// learner is recording a lecture rather than asking a question. Rejection
    /// happens here, before the DB write and before a paid transcription call,
    /// exactly as it does for images.
    /// </para>
    /// </summary>
    internal static CompanionAudioAttachment? ParseAudio(string? dataUrl, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(dataUrl)) return null;

        if (!dataUrl.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            error = "Audio must be a data URL (data:audio/...;base64,...).";
            return null;
        }

        var comma = dataUrl.IndexOf(',');
        if (comma < 0)
        {
            error = "Malformed audio data URL.";
            return null;
        }

        var meta = dataUrl[5..comma];
        var mime = meta.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(part => part.Contains('/')) ?? string.Empty;

        if (!AllowedAudioMimes.Contains(mime))
        {
            error = "Unsupported audio format. Use WEBM, OGG, MP3, M4A, WAV or FLAC.";
            return null;
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(dataUrl[(comma + 1)..]);
        }
        catch (FormatException)
        {
            error = "Audio data is not valid base64.";
            return null;
        }

        if (bytes.Length == 0 || bytes.Length > MaxAudioBytes)
        {
            error = $"The recording must be non-empty and at most {MaxAudioMb} MB.";
            return null;
        }

        return new CompanionAudioAttachment(mime, bytes);
    }

    internal static IReadOnlyList<AiProviderImageAttachment>? ParseImages(
        IReadOnlyList<string>? dataUrls, out string? error)
        => ParseImageAttachments(dataUrls, out error);

    internal static AiProviderDocumentAttachment? ParseDocument(
        string? packed, out string? error)
        => ParseDocumentAttachment(packed, out error);

    private static IReadOnlyList<AiProviderImageAttachment>? ParseImageAttachments(
        IReadOnlyList<string>? dataUrls, out string? error)
    {
        error = null;
        if (dataUrls is null || dataUrls.Count == 0) return null;
        if (dataUrls.Count > MaxImagesPerTurn)
        {
            error = $"Too many images: max {MaxImagesPerTurn} per message.";
            return null;
        }
        var output = new List<AiProviderImageAttachment>(dataUrls.Count);
        foreach (var dataUrl in dataUrls)
        {
            if (string.IsNullOrWhiteSpace(dataUrl) || !dataUrl.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                error = "Images must be data URLs (data:image/...;base64,...).";
                return null;
            }
            var comma = dataUrl.IndexOf(',');
            if (comma < 0)
            {
                error = "Malformed image data URL.";
                return null;
            }
            var meta = dataUrl[5..comma];
            var mime = meta.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .FirstOrDefault(part => part.Contains('/')) ?? string.Empty;
            if (!AllowedImageMimes.Contains(mime))
            {
                error = "Only JPG, PNG, GIF and WEBP images are supported.";
                return null;
            }
            byte[] bytes;
            try
            {
                bytes = Convert.FromBase64String(dataUrl[(comma + 1)..]);
            }
            catch (FormatException)
            {
                error = "Image data is not valid base64.";
                return null;
            }
            if (bytes.Length == 0 || bytes.Length > MaxImageBytes)
            {
                error = $"Each image must be non-empty and at most {MaxImageMb} MB.";
                return null;
            }
            output.Add(new AiProviderImageAttachment { MimeType = mime, Data = bytes });
        }
        return output;
    }

    private static AiProviderDocumentAttachment? ParseDocumentAttachment(
        string? packed, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(packed)) return null;
        // Client packs fileName|mimeType|text with \| and \\ escaping.
        var parts = SplitPacked(packed);
        if (parts.Count != 3 || string.IsNullOrWhiteSpace(parts[2]))
        {
            error = "Malformed document attachment.";
            return null;
        }
        if (parts[2].Length > MaxDocumentChars)
        {
            error = $"Document text is too large (max ~{MaxDocumentChars / 1000} KB of text).";
            return null;
        }
        return new AiProviderDocumentAttachment
        {
            FileName = parts[0].Length == 0 ? "document" : parts[0],
            MimeType = parts[1].Length == 0 ? "text/plain" : parts[1],
            Text = parts[2],
        };
    }

    private static List<string> SplitPacked(string packed)
    {
        var parts = new List<string> { string.Empty, string.Empty, string.Empty };
        var current = new System.Text.StringBuilder();
        var index = 0;
        for (var i = 0; i < packed.Length; i++)
        {
            var ch = packed[i];
            if (ch == '\\' && i + 1 < packed.Length && (packed[i + 1] is '|' or '\\'))
            {
                current.Append(packed[i + 1]);
                i++;
            }
            else if (ch == '|' && index < 2)
            {
                parts[index++] = current.ToString();
                current.Clear();
            }
            else
            {
                current.Append(ch);
            }
        }
        parts[index] = current.ToString();
        return parts;
    }
}

// --- Streaming event types ---

public abstract record AssistantStreamEvent;
public sealed record AssistantTextDelta(string Chunk) : AssistantStreamEvent;
public sealed record AssistantToolCallStart(string ToolCallId, string ToolName, string ArgsJson) : AssistantStreamEvent;
public sealed record AssistantToolCallResult(string ToolCallId, string ResultJson, bool IsError) : AssistantStreamEvent;
public sealed record AssistantTurnComplete(string MessageId, string FullContent) : AssistantStreamEvent;
public sealed record AssistantTurnError(string ErrorCode, string ErrorMessage) : AssistantStreamEvent;

/// <summary>
/// The approved sources an AI Learning Companion answer is grounded in, emitted
/// before the first token. Only the companion path produces these; the admin and
/// expert assistants have no retrieval step, so their turns never send this
/// event and clients that ignore it are unaffected.
/// </summary>
public sealed record AssistantCitationsResolved(IReadOnlyList<AssistantCitation> Citations) : AssistantStreamEvent;

/// <summary>
/// One cited source. <paramref name="Ordinal"/> matches the <c>[S#]</c> label the
/// prompt gave the model, so a claim in the answer can be traced to a source.
/// Carries no source text — a citation names where an answer came from; it is not
/// a second channel for delivering paid content.
/// </summary>
public sealed record AssistantCitation(
    int Ordinal,
    string SourceKey,
    string SourceTitle,
    string Authority,
    string? Heading,
    int? PageNumber,
    int? TimestampSeconds);

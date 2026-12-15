using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Conversation;
using OetLearner.Api.Services.Conversation.Asr;
using OetLearner.Api.Services.Conversation.Tts;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Seeding;
using OetLearner.Api.Services.Speaking;

namespace OetLearner.Api.Hubs;

// Phase 2 (F) + Phase 3 + Phase 4 of the OET Speaking module roadmap.
//
// Legacy compatibility surface retained for old clients. Typed Speaking
// sessions are rejected by the entry points below and must use the native
// LiveVoiceService control plane instead.
//
// Historical implementation details retained for data migration only:
//   * A distinct warm-up persona prompt (no clinical script — friendly
//     identity-check questions) plus a server-driven warm-up question
//     pool (`SpeakingWarmUpSeed.GetQuestions`).
//   * Role-play persona prompts marked up with Anthropic-style
//     `cache_control` blocks so the multi-turn LLM loop can hit the
//     ephemeral prompt cache between turns.
//   * A server-side `TimeNearlyUp` + `TimeUp` broadcaster: when the
//     learner calls `StartRolePlayTimer`, the hub schedules two
//     `Task.Delay` fires that emit `TimeNearlyUp` at `T-30s` and `TimeUp`
//     at `T-0s`, auto-ending the session and triggering AI assessment.
//
// No active learner route may use this SignalR voice path. The bridge is
// intentionally fail-closed so it cannot become a silent text, mock, or
// batch fallback for native realtime sessions.
public partial class ConversationHub
{
    private const string SpeakingRoleplayGroupPrefix = "speaking-session:";

    // DEAD STATE, NOT A CAPACITY CONTROL (verified 5 Oct 2026). Every entry point in this file that could add to
    // the two static dictionaries below (StartSpeakingRoleplay, the silence prompt, the turn handler and
    // StartRolePlayTimer) calls RejectLegacySpeakingVoicePathAsync first, which ALWAYS answers
    // LIVE_VOICE_REQUIRED and returns true, so for a real learner both dictionaries stay empty and the
    // V11 turn limiter (SpeakingSimulationV11TurnTelemetryService.ActiveTurnCount) is never reached.
    // They are process-local and never bounded the number of live AI Speaking sessions; that limit is the
    // database-backed SpeakingLiveAdmissionService. Do not read their sizes as load, and do not extend them.

    /// <summary>
    /// Tracks active time-up countdowns so a learner cannot accidentally
    /// double-schedule by re-invoking <see cref="StartRolePlayTimer"/>.
    /// Keyed by session id — the value is a cancellation token source
    /// the hub uses to abort if the learner ends the session early.
    /// Dead for typed sessions (see the note above): always empty.
    /// </summary>
    private static readonly ConcurrentDictionary<string, CancellationTokenSource> ActiveRolePlayTimers =
        new(StringComparer.Ordinal);

    /// <summary>Dead for typed sessions (see the note above): always empty.</summary>
    private static readonly ConcurrentDictionary<string, DateTimeOffset> LastSilencePromptAt =
        new(StringComparer.Ordinal);

    /// <summary>
    /// Bootstraps the AI patient conversation for an existing typed
    /// Speaking session. Validates ownership, the session is in
    /// <c>warmup</c>, <c>prep</c> or <c>active</c>, joins the SignalR
    /// group keyed off the session id, and emits <c>SpeakingRoleplayReady</c>
    /// telling the client who opens. In the warm-up the interlocutor speaks
    /// first (as in the real OET exam); in the role-play consultation the
    /// CANDIDATE opens — the patient stays silent until spoken to.
    /// </summary>
    public async Task StartSpeakingRoleplay(string speakingSessionId)
    {
        var userId = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
        {
            await Clients.Caller.SendAsync(
                "SpeakingRoleplayError",
                "UNAUTHORIZED",
                "Please sign in again before starting the role-play.");
            return;
        }

        if (string.IsNullOrWhiteSpace(speakingSessionId))
        {
            await Clients.Caller.SendAsync(
                "SpeakingRoleplayError",
                "SESSION_ID_REQUIRED",
                "A Speaking session id is required.");
            return;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

        var session = await db.SpeakingSessions
            .FirstOrDefaultAsync(s => s.Id == speakingSessionId, Context.ConnectionAborted);
        if (session is null || !string.Equals(session.UserId, userId, StringComparison.Ordinal))
        {
            // Avoid leaking session ids that belong to other learners.
            await Clients.Caller.SendAsync(
                "SpeakingRoleplayError",
                "SESSION_NOT_FOUND",
                "That Speaking session does not exist.");
            return;
        }

        if (await RejectLegacySpeakingVoicePathAsync(session)) return;

        if (session.State != SpeakingSessionState.WarmUp
            && session.State != SpeakingSessionState.Prep
            && session.State != SpeakingSessionState.Active)
        {
            await Clients.Caller.SendAsync(
                "SpeakingRoleplayError",
                "INVALID_STATE",
                $"The role-play cannot start in state '{SpeakingSessionStates.ToCode(session.State)}'.");
            return;
        }

        var card = await db.RolePlayCards
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == session.RolePlayCardId, Context.ConnectionAborted);
        if (card is null)
        {
            await Clients.Caller.SendAsync(
                "SpeakingRoleplayError",
                "CARD_NOT_FOUND",
                "The role-play card linked to this session is missing.");
            return;
        }

        var groupName = SpeakingRoleplayGroupPrefix + speakingSessionId;
        await Groups.AddToGroupAsync(Context.ConnectionId, groupName);

        // Warm-up branch
        if (session.State == SpeakingSessionState.WarmUp)
        {
            var warmUpPersona = BuildWarmUpPersonaPrompt(card);
            var questions = SpeakingWarmUpSeed.GetQuestions(card.ProfessionId);
            logger.LogInformation(
                "Speaking warm-up opening seeded for session {SessionId} (persona length={PersonaLength}, questions={QuestionCount}).",
                speakingSessionId,
                warmUpPersona.Length,
                questions.Count);

            var opening = questions.Count > 0
                ? questions[0]
                : "Hello! It is nice to meet you. To start, could you tell me a little about yourself?";

            // Uniform "server ready, who opens?" contract with the role-play
            // branch below — the warm-up interlocutor still speaks first.
            await Clients.Caller.SendAsync("SpeakingRoleplayReady", new
            {
                phase = "warmup",
                patientSpeaksFirst = true,
                silencePromptThresholdMs = SpeakingSimulationV11Contracts.DefaultSilencePromptThresholdMs,
                timestamp = DateTimeOffset.UtcNow,
            });

            var warmUpAudioUrl = await TrySynthesizeReplyAudioAsync(scope.ServiceProvider, opening, Context.ConnectionAborted);

            await Clients.Caller.SendAsync("PatientUtterance", new
            {
                speaker = "interlocutor",
                phase = "warmup",
                text = opening,
                audioUrl = warmUpAudioUrl,
                timestamp = DateTimeOffset.UtcNow,
            });
            return;
        }

        // Role-play branch (Prep or Active)
        var hasPersonaScript = await db.InterlocutorScripts
            .AsNoTracking()
            .AnyAsync(x => x.RolePlayCardId == card.Id, Context.ConnectionAborted);
        if (!hasPersonaScript)
        {
            await Clients.Caller.SendAsync("SpeakingRoleplayError", "INTERLOCUTOR_SCRIPT_MISSING",
                "This role-play card has not been wired with an interlocutor script.");
            return;
        }

        if (!RulebookProfessionParser.TryParse(card.ProfessionId, out _))
        {
            await Clients.Caller.SendAsync("SpeakingRoleplayError", "UNSUPPORTED_PROFESSION",
                "This role-play card has no explicit profession pack and cannot start an AI simulation.");
            return;
        }

        var releaseGate = scope.ServiceProvider.GetRequiredService<SpeakingSimulationV11ReleaseGate>();
        var release = await releaseGate.EvaluateAsync(card.ProfessionId, Context.ConnectionAborted);
        if (!release.IsReleased)
        {
            await Clients.Caller.SendAsync(
                "SpeakingRoleplayError",
                "V11_RELEASE_BLOCKED",
                "This AI simulation is not available until the approved v1.1 release gates are complete.");
            return;
        }

        var personaService = scope.ServiceProvider.GetRequiredService<SpeakingSimulationV11PersonaService>();
        var personaSnapshot = await personaService.EnsureForSessionAsync(session, card, Context.ConnectionAborted);
        await db.SaveChangesAsync(Context.ConnectionAborted);

        var silencePromptThresholdMs = release.SilencePromptThresholdMs;

        var personaPrompt = SpeakingSimulationV11PersonaService.BuildActorPrompt(personaSnapshot);
        logger.LogInformation(
            "Speaking role-play ready for session {SessionId} (persona length={PersonaLength}, candidate opens).",
            speakingSessionId,
            personaPrompt.Length);

        // The candidate opens the consultation (owner rule, 2026-07-03): the
        // patient stays silent until spoken to. The admin-authored
        // OpeningResponse is delivered by the persona as the patient's first
        // scripted REPLY instead (see BuildPatientPersonaPrompt).
        await Clients.Caller.SendAsync("SpeakingRoleplayReady", new
        {
            phase = "roleplay",
            patientSpeaksFirst = false,
            silencePromptThresholdMs,
            timestamp = DateTimeOffset.UtcNow,
        });

        // The server owns the role-play deadline. Starting this broadcaster
        // from the authenticated ready handshake means a refreshed client
        // cannot extend the card by omitting or falsifying a client timer.
        await StartRolePlayTimer(speakingSessionId, card.RolePlayTimeSeconds);
    }

    // WS2 — HEADLINE realtime AI role-player turn loop.
    //
    // Historical turn-loop implementation. Typed Speaking sessions are
    // rejected before this code can run.
    //
    // CANDIDATE-SAFETY INVARIANT: the hidden `InterlocutorScript` / role
    // card never leaves the server. Only the AI's spoken reply text and a
    // TTS audio URL are emitted to the learner.

    /// <summary>
    /// Receives one learner turn as recorded audio (base64) for the active
    /// role-play or warm-up, transcribes it, generates the AI patient's
    /// in-character reply, synthesises speech, persists the exchange, and
    /// streams the caption + patient utterance back to the caller.
    /// <paramref name="turnMetaJson"/> is optional client-side turn metadata
    /// (<c>{"interruptedPatient":true,"speechDurationMs":N}</c>) — an
    /// interruption is recorded on the transcript segment so the AI grader
    /// can weigh it; it never blocks the turn.
    /// </summary>
    public Task SendSpeakingRoleplayTurn(string speakingSessionId, string audioBase64, string? mimeType, string? turnMetaJson = null, string? clientTurnId = null)
        => ProcessSpeakingTurnAsync(speakingSessionId, audioBase64, transcribedText: null, mimeType, turnMetaJson, clientTurnId);

    /// <summary>
    /// Text-input variant of <see cref="SendSpeakingRoleplayTurn"/> for
    /// keyboard accessibility and automated tests — bypasses STT and feeds
    /// the supplied text straight into the in-character AI reply loop.
    /// </summary>
    public Task SendSpeakingRoleplayText(string speakingSessionId, string text, string? clientTurnId = null)
        => ProcessSpeakingTurnAsync(speakingSessionId, audioBase64: null, transcribedText: text, mimeType: null, turnMetaJson: null, clientTurnId);

    /// <summary>
    /// Sends the neutral, server-authored response after a learner has been
    /// silent. It never creates a candidate turn, never affects evidence, and
    /// is rate-limited so a client cannot manufacture an actor loop.
    /// </summary>
    public async Task SendSpeakingRoleplaySilence(string speakingSessionId, int? silenceMs = null)
    {
        var userId = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(speakingSessionId))
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        if (LastSilencePromptAt.TryGetValue(speakingSessionId, out var last)
            && now - last < TimeSpan.FromSeconds(10))
        {
            return;
        }

        var ct = Context.ConnectionAborted;
        await using var scope = scopeFactory.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<LearnerDbContext>();
        var silencePromptThresholdMs = await sp.GetRequiredService<SpeakingSimulationV11ReleaseGate>()
            .GetSilencePromptThresholdMsAsync(ct);
        var session = await db.SpeakingSessions
            .FirstOrDefaultAsync(x => x.Id == speakingSessionId, ct);
        if (session is null
            || !string.Equals(session.UserId, userId, StringComparison.Ordinal)
            || session.State != SpeakingSessionState.Active)
        {
            return;
        }

        if (await RejectLegacySpeakingVoicePathAsync(session)) return;

        var transcript = await db.SpeakingTranscripts
            .Where(x => x.SpeakingSessionId == speakingSessionId && x.IsLatest)
            .OrderByDescending(x => x.GeneratedAt)
            .FirstOrDefaultAsync(ct);
        var segments = ParseSpeakingSegments(transcript?.SegmentsJson);
        var lastRoleplaySegment = segments.LastOrDefault(segment =>
            string.Equals(segment.Phase, "roleplay", StringComparison.OrdinalIgnoreCase));

        var startedAt = session.RolePlayStartedAt;
        var rolePlaySeconds = await db.RolePlayCards
            .AsNoTracking()
            .Where(x => x.Id == session.RolePlayCardId)
            .Select(x => x.RolePlayTimeSeconds)
            .FirstOrDefaultAsync(ct);
        rolePlaySeconds = rolePlaySeconds > 0 ? rolePlaySeconds : 300;
        var nowMs = startedAt.HasValue
            ? (long)Math.Max(0, (now - startedAt.Value).TotalMilliseconds)
            : lastRoleplaySegment?.EndMs ?? 0;
        if (startedAt.HasValue && now >= startedAt.Value.AddSeconds(rolePlaySeconds))
        {
            await Clients.Caller.SendAsync("TimeUp", new { at = now }, ct);
            return;
        }

        // The client reports the silence duration only as UX metadata. The
        // server decides whether the quiet window has actually elapsed from
        // the persisted role-play timeline. This also covers the required
        // initial wait before the candidate has produced their first turn and
        // the wait after a patient reply.
        var lastActivityMs = lastRoleplaySegment?.EndMs ?? 0;
        if (nowMs - lastActivityMs < silencePromptThresholdMs)
        {
            return;
        }

        if (!TryReserveSilencePrompt(speakingSessionId, now))
        {
            return;
        }
        try
        {
            var prompt = SpeakingSimulationV11PersonaService.NeutralSilencePrompt;
            segments.Add(new SpeakingTurnSegment(
                "patient", nowMs, nowMs, prompt, 1.0, false, "roleplay"));
            await PersistSpeakingSegmentsAsync(db, transcript, speakingSessionId, segments, ct);

            var audioUrl = await TrySynthesizeReplyAudioAsync(sp, prompt, ct);
            await Clients.Caller.SendAsync("PatientUtterance", new
            {
                speaker = "patient",
                phase = "roleplay",
                text = prompt,
                audioUrl,
                shouldEnd = false,
                silencePrompt = true,
                silenceMs = silencePromptThresholdMs,
                timestamp = now,
            }, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            LastSilencePromptAt.TryRemove(speakingSessionId, out _);
        }
        catch (Exception ex)
        {
            LastSilencePromptAt.TryRemove(speakingSessionId, out _);
            logger.LogWarning(ex, "Speaking silence prompt failed for session {SessionId}.", speakingSessionId);
            await Clients.Caller.SendAsync("SpeakingRoleplayError", "SILENCE_PROMPT_ERROR",
                "The patient prompt could not be delivered. Please continue when ready.");
        }
    }

    private async Task<bool> RejectLegacySpeakingVoicePathAsync(SpeakingSession session)
    {
        var message = session.Mode == SpeakingSessionMode.LiveTutor
            ? "Human Speaking sessions use the LiveKit tutor room."
            : "AI Speaking sessions use the native realtime voice agent.";
        await Clients.Caller.SendAsync(
            "SpeakingRoleplayError",
            "LIVE_VOICE_REQUIRED",
            message,
            Context.ConnectionAborted);
        return true;
    }

    private static bool TryReserveSilencePrompt(string speakingSessionId, DateTimeOffset now)
    {
        while (true)
        {
            if (LastSilencePromptAt.TryGetValue(speakingSessionId, out var previous))
            {
                if (now - previous < TimeSpan.FromSeconds(10)) return false;
                if (LastSilencePromptAt.TryUpdate(speakingSessionId, now, previous)) return true;
                continue;
            }

            if (LastSilencePromptAt.TryAdd(speakingSessionId, now)) return true;
        }
    }

    private async Task ProcessSpeakingTurnAsync(
        string speakingSessionId,
        string? audioBase64,
        string? transcribedText,
        string? mimeType,
        string? turnMetaJson,
        string? clientTurnId = null)
    {
        var userId = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
        {
            await Clients.Caller.SendAsync("SpeakingRoleplayError", "UNAUTHORIZED",
                "Please sign in again before speaking.");
            return;
        }
        if (string.IsNullOrWhiteSpace(speakingSessionId))
        {
            await Clients.Caller.SendAsync("SpeakingRoleplayError", "SESSION_ID_REQUIRED",
                "A Speaking session id is required.");
            return;
        }

        var ct = Context.ConnectionAborted;
        await using var scope = scopeFactory.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<LearnerDbContext>();

        var session = await db.SpeakingSessions
            .FirstOrDefaultAsync(s => s.Id == speakingSessionId, ct);
        if (session is null || !string.Equals(session.UserId, userId, StringComparison.Ordinal))
        {
            // Avoid leaking session ids that belong to other learners.
            await Clients.Caller.SendAsync("SpeakingRoleplayError", "SESSION_NOT_FOUND",
                "That Speaking session does not exist.");
            return;
        }

        if (await RejectLegacySpeakingVoicePathAsync(session)) return;

        if (string.IsNullOrWhiteSpace(clientTurnId) && !string.IsNullOrWhiteSpace(turnMetaJson))
        {
            try
            {
                using var meta = JsonDocument.Parse(turnMetaJson);
                if (meta.RootElement.TryGetProperty("clientTurnId", out var idEl))
                    clientTurnId = idEl.GetString();
            }
            catch (JsonException)
            {
                // Turn metadata is advisory.
            }
        }

        var turns = sp.GetRequiredService<ISpeakingPatientTurnService>();
        var replay = await turns.TryReplayAsync(speakingSessionId, clientTurnId, ct);
        if (replay is not null)
        {
            await Clients.Caller.SendAsync("PatientUtterance",
                JsonSerializer.Deserialize<JsonElement>(replay.ResponseJson), ct);
            return;
        }
        if (session.State != SpeakingSessionState.WarmUp
            && session.State != SpeakingSessionState.Active)
        {
            await Clients.Caller.SendAsync("SpeakingRoleplayError", "INVALID_STATE",
                $"You can only speak while the role-play is active (current: '{SpeakingSessionStates.ToCode(session.State)}').");
            return;
        }

        var card = await db.RolePlayCards.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == session.RolePlayCardId, ct);
        if (card is null)
        {
            await Clients.Caller.SendAsync("SpeakingRoleplayError", "CARD_NOT_FOUND",
                "The role-play card linked to this session is missing.");
            return;
        }
        if (!RulebookProfessionParser.TryParse(card.ProfessionId, out var profession))
        {
            await Clients.Caller.SendAsync("SpeakingRoleplayError", "UNSUPPORTED_PROFESSION",
                "This role-play card has no explicit profession pack and cannot start an AI simulation.");
            return;
        }

        if (session.State == SpeakingSessionState.Active)
        {
            var deadlineRolePlaySeconds = card.RolePlayTimeSeconds > 0 ? card.RolePlayTimeSeconds : 300;
            if (session.RolePlayStartedAt is not { } rolePlayStartedAt
                || DateTimeOffset.UtcNow >= rolePlayStartedAt.AddSeconds(deadlineRolePlaySeconds))
            {
                await Clients.Caller.SendAsync("TimeUp", new { at = DateTimeOffset.UtcNow }, ct);
                return;
            }
        }

        var isWarmUp = session.State == SpeakingSessionState.WarmUp;
        var turnStartedAt = DateTimeOffset.UtcNow;
        SpeakingSimulationV11PersonaService? personaService = null;
        SpeakingSimulationV11PersonaRuntimeSnapshot? personaSnapshot = null;
        if (!isWarmUp)
        {
            var hasPersonaScript = await db.InterlocutorScripts
                .AsNoTracking()
                .AnyAsync(x => x.RolePlayCardId == card.Id, ct);
            if (!hasPersonaScript)
            {
                await Clients.Caller.SendAsync("SpeakingRoleplayError", "INTERLOCUTOR_SCRIPT_MISSING",
                    "This role-play card has not been wired with an interlocutor script.");
                return;
            }
            personaService = sp.GetRequiredService<SpeakingSimulationV11PersonaService>();
            personaSnapshot = await personaService.EnsureForSessionAsync(session, card, ct);
        }

        // 1. Resolve the learner utterance (STT or supplied text)
        var (interruptedPatient, speechDurationMs) = ParseTurnMeta(turnMetaJson);
        SpeakingSimulationV11AudioCaptureResult? audioCapture = null;
        IReadOnlyList<ConversationWordConfidence> wordConfidences = [];
        long? authoritativeSpeechDurationMs = null;
        string learnerText;
        var learnerConfidence = 1.0;
        string? asrProviderName = null;
        var asrLatencyMs = 0;
        var asrDurationMs = 0;
        if (!string.IsNullOrWhiteSpace(transcribedText))
        {
            learnerText = transcribedText.Trim();
            asrProviderName = "text-input";
        }
        else if (!string.IsNullOrWhiteSpace(audioBase64))
        {
            byte[] audioBytes;
            try { audioBytes = Convert.FromBase64String(audioBase64); }
            catch (FormatException)
            {
                await Clients.Caller.SendAsync("SpeakingRoleplayError", "AUDIO_DECODE",
                    "Audio payload was not valid base64.");
                return;
            }
            if (audioBytes.Length == 0)
            {
                await Clients.Caller.SendAsync("SpeakingRoleplayError", "AUDIO_EMPTY",
                    "No audio was received.");
                return;
            }
            var audioMime = string.IsNullOrWhiteSpace(mimeType) ? "audio/webm" : mimeType;
            if (session.ConsentAcceptedAt is null)
            {
                await Clients.Caller.SendAsync("SpeakingRoleplayError", "AUDIO_CONSENT_REQUIRED",
                    "Accept the recording consent before sending spoken turns.");
                return;
            }
            try
            {
                var audioCaptureService = sp.GetRequiredService<SpeakingSimulationV11AudioCaptureService>();
                audioCapture = await audioCaptureService.CaptureTurnAsync(
                    session,
                    audioBytes,
                    audioMime,
                    isWarmUp,
                    speechDurationMs,
                    ct);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Original speaking audio persistence failed for session {SessionId}.", speakingSessionId);
                await Clients.Caller.SendAsync("SpeakingRoleplayError", "AUDIO_PERSIST",
                    "We could not securely save the original audio. Please try again.");
                return;
            }
            try
            {
                var asrStartedAt = Stopwatch.GetTimestamp();
                var asrSelector = sp.GetRequiredService<IConversationAsrProviderSelector>();
                var asrProvider = await asrSelector.SelectAsync(ct);
                using var asrStream = new MemoryStream(audioBytes);
                var asr = await asrProvider.TranscribeAsync(
                    new ConversationAsrRequest(asrStream, audioMime, "en-GB", audioBytes.LongLength, EnableDiarization: false),
                    ct);
                learnerText = (asr.Text ?? string.Empty).Trim();
                learnerConfidence = Math.Clamp(asr.Confidence, 0.0, 1.0);
                wordConfidences = asr.WordConfidences is { Count: > 0 }
                    ? asr.WordConfidences
                    : BuildFallbackWordConfidences(learnerText, learnerConfidence, asr.DurationMs);
                authoritativeSpeechDurationMs = asr.DurationMs > 0
                    ? asr.DurationMs
                    : wordConfidences.Count > 0
                        ? wordConfidences.Max(word => word.EndMs)
                        : null;
                asrDurationMs = Math.Max(0, asr.DurationMs > 0
                    ? asr.DurationMs
                    : wordConfidences.Count > 0 ? wordConfidences.Max(word => word.EndMs) : 0);
                asrProviderName = string.IsNullOrWhiteSpace(asr.ProviderName)
                    ? asrProvider.Name
                    : asr.ProviderName;
                asrLatencyMs = ElapsedMilliseconds(asrStartedAt);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Speaking STT failed for session {SessionId}.", speakingSessionId);
                await Clients.Caller.SendAsync("SpeakingRoleplayError", "STT_ERROR",
                    "We could not transcribe your speech. Please try again.");
                return;
            }
        }
        else
        {
            await Clients.Caller.SendAsync("SpeakingRoleplayError", "TURN_EMPTY",
                "Send either recorded audio or text.");
            return;
        }

        if (string.IsNullOrWhiteSpace(learnerText))
        {
            await Clients.Caller.SendAsync("SpeakingRoleplayError", "STT_EMPTY",
                "We couldn't hear you clearly. Please try again.");
            return;
        }

        // Echo the learner caption immediately so the transcript renders.
        await Clients.Caller.SendAsync("LearnerCaption", new
        {
            speaker = "candidate",
            text = learnerText,
            confidence = learnerConfidence,
            timestamp = DateTimeOffset.UtcNow,
        }, ct);

        // 2. Load + extend the running transcript
        var transcriptRow = await db.SpeakingTranscripts
            .Where(t => t.SpeakingSessionId == speakingSessionId && t.IsLatest)
            .OrderByDescending(t => t.GeneratedAt)
            .FirstOrDefaultAsync(ct);
        var segments = ParseSpeakingSegments(transcriptRow?.SegmentsJson);

        var startedAt = isWarmUp ? session.WarmupStartedAt : (session.RolePlayStartedAt ?? session.PrepStartedAt);
        var nowMs = startedAt.HasValue
            ? (long)Math.Max(0, (DateTimeOffset.UtcNow - startedAt.Value).TotalMilliseconds)
            : 0L;
        // Client-reported turn metadata. Interruptions only count in the
        // scored role-play — the warm-up interlocutor legitimately speaks
        // first and the phase is unscored.
        if (isWarmUp) interruptedPatient = false;
        var turnStartMs = authoritativeSpeechDurationMs is > 0
            ? Math.Max(0, nowMs - authoritativeSpeechDurationMs.Value)
            : nowMs;
        segments.Add(new SpeakingTurnSegment(
            "candidate", turnStartMs, nowMs, learnerText, learnerConfidence, interruptedPatient,
            isWarmUp ? "warmup" : "roleplay", audioCapture?.RecordingId, wordConfidences));
        var candidateSegmentNumber = segments.Count;
        var learnerTurnCount = segments.Count(s => string.Equals(s.Speaker, "candidate", StringComparison.Ordinal));

        if (!isWarmUp && personaService is not null && personaSnapshot is not null)
        {
            personaSnapshot = await personaService.ObserveCandidateTurnAsync(personaSnapshot, learnerText, ct);
        }

        // 3. Ask the grounded AI to reply in character
        var personaPrompt = isWarmUp
            ? BuildWarmUpPersonaPrompt(card)
            : SpeakingSimulationV11PersonaService.BuildActorPrompt(personaSnapshot!);
        var scenarioJson = JsonSerializer.Serialize(new
        {
            mode = isWarmUp ? "warmup" : "roleplay",
            persona = personaPrompt,
            role = card.InterlocutorRole,
            setting = card.Setting,
            scenarioTitle = card.ScenarioTitle,
        });
        var transcriptJson = JsonSerializer.Serialize(segments.Select(s => new
        {
            role = string.Equals(s.Speaker, "candidate", StringComparison.Ordinal) ? "learner" : "ai",
            text = s.Text,
            interrupted = s.Interrupted,
        }));

        var elapsedSeconds = (int)(nowMs / 1000);
        var rolePlaySeconds = card.RolePlayTimeSeconds > 0 ? card.RolePlayTimeSeconds : 300;
        var remainingSeconds = Math.Max(0, rolePlaySeconds - elapsedSeconds);

        SpeakingSimulationV11TurnTelemetryService? telemetryService = null;
        SpeakingSimulationV11TurnLease? turnLease = null;
        if (!isWarmUp)
        {
            telemetryService = sp.GetRequiredService<SpeakingSimulationV11TurnTelemetryService>();
            turnLease = await telemetryService.TryAcquireAsync(
                speakingSessionId, card.ProfessionId, "roleplay", ct);
            if (turnLease is null)
            {
                await Clients.Caller.SendAsync("SpeakingRoleplayError", "V11_TURN_LIMITED",
                    "This AI simulation is temporarily at capacity. Please try again shortly.", ct);
                return;
            }
        }

        var sttEstimatedCostUsd = !isWarmUp && asrDurationMs > 0 && turnLease is not null
            ? asrDurationMs / 60_000m * turnLease.Budget.SttCostPerMinuteUsd
            : 0m;
        var sttCostUnavailable = !isWarmUp && !string.Equals(asrProviderName, "text-input", StringComparison.OrdinalIgnoreCase)
            && asrDurationMs <= 0;

        try
        {
            ConversationAiReply reply;
            try
            {
                var orchestrator = sp.GetRequiredService<IConversationAiOrchestrator>();
                var aiCtx = new ConversationAiContext(
                    SessionId: speakingSessionId,
                    UserId: userId,
                    AuthAccountId: null,
                    TenantId: null,
                    Profession: profession,
                    TaskTypeCode: isWarmUp ? "speaking_warmup" : "speaking_roleplay",
                    ScenarioJson: scenarioJson,
                    TranscriptJson: transcriptJson,
                    TurnIndex: learnerTurnCount,
                    ElapsedSeconds: elapsedSeconds,
                    RemainingSeconds: remainingSeconds,
                    CandidateCountry: null);
                reply = await orchestrator.GenerateReplyAsync(aiCtx, ct);
            }
            catch (PromptNotGroundedException)
            {
                if (turnLease is not null && telemetryService is not null)
                {
                    await telemetryService.RecordAsync(turnLease, new SpeakingSimulationV11TurnTelemetryInput(
                        candidateSegmentNumber, "turn", "roleplay", transcriptRow?.Id,
                        asrProviderName, null, asrLatencyMs,
                        "unavailable", null, null, 0,
                        null, null, 0, 0, 0, 0, 0, 0m, turnLease.ConcurrencyBucket,
                        "actor_error", "actor_grounding_failed", "actor_grounding_failed", true, "{}",
                        turnStartedAt, DateTimeOffset.UtcNow), ct);
                    turnLease = null;
                }
                await Clients.Caller.SendAsync("SpeakingRoleplayError", "UNGROUNDED",
                    "AI grounding failed. Please contact support.", ct);
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Speaking AI reply failed for session {SessionId}.", speakingSessionId);
                if (turnLease is not null && telemetryService is not null)
                {
                    await telemetryService.RecordAsync(turnLease, new SpeakingSimulationV11TurnTelemetryInput(
                        candidateSegmentNumber, "turn", "roleplay", transcriptRow?.Id,
                        asrProviderName, null, asrLatencyMs,
                         "unavailable", null, null, 0,
                         null, null, 0, ElapsedMilliseconds(turnStartedAt), 0, 0, 0, 0m,
                        turnLease.ConcurrencyBucket,
                        "actor_error", "actor_unavailable", "actor_unavailable", true, "{}",
                        turnStartedAt, DateTimeOffset.UtcNow), ct);
                    turnLease = null;
                }
                await Clients.Caller.SendAsync("SpeakingRoleplayError", "AI_ERROR",
                    "The patient could not respond. Please try again.", ct);
                return;
            }

        var rawReplyText = string.IsNullOrWhiteSpace(reply.Text)
            ? "Sorry, could you say that again?"
            : reply.Text.Trim();
        var replyText = SpeakingSimulationV11PersonaService.SanitizeActorReply(rawReplyText);
        if (!string.Equals(rawReplyText, replyText, StringComparison.Ordinal))
        {
            logger.LogWarning(
                "Replaced unsafe v1.1 actor response for session {SessionId}.",
                speakingSessionId);
        }

        // 4. Synthesise the reply + persist both turns
        var replyMs = nowMs + 800;
        segments.Add(new SpeakingTurnSegment(
            isWarmUp ? "interlocutor" : "patient", replyMs, replyMs, replyText, 1.0, false,
            isWarmUp ? "warmup" : "roleplay"));
        var patientSegmentNumber = segments.Count;

        // TTS and transcript persistence are independent — run them
        // concurrently to shave reply latency (owner asks for a fast,
        // natural patient response).
        var ttsTask = TrySynthesizeReplyTelemetryAsync(
            sp,
            replyText,
            ct,
            turnLease?.Budget.TtsCostPerThousandCharactersUsd);
        var persistTask = PersistSpeakingSegmentsAsync(db, transcriptRow, speakingSessionId, segments, ct);
        await Task.WhenAll(ttsTask, persistTask);
        var ttsTelemetry = ttsTask.Result;
        var replyAudioUrl = ttsTelemetry.AudioUrl;

        if (turnLease is not null && telemetryService is not null)
        {
            var latestTranscriptId = await db.SpeakingTranscripts
                .AsNoTracking()
                .Where(t => t.SpeakingSessionId == speakingSessionId && t.IsLatest)
                .OrderByDescending(t => t.GeneratedAt)
                .Select(t => t.Id)
                .FirstOrDefaultAsync(ct);
            var ttsNeedsReview = ttsTelemetry.AudioUrl is null;
            var estimatedCostUsd = sttEstimatedCostUsd
                + reply.EstimatedCostUsd
                + ttsTelemetry.EstimatedCostUsd;
            var technicalReviewCode = ttsNeedsReview
                ? "tts_unavailable"
                : sttCostUnavailable ? "stt_cost_unavailable" : null;
            await telemetryService.RecordAsync(turnLease, new SpeakingSimulationV11TurnTelemetryInput(
                patientSegmentNumber,
                "turn",
                "roleplay",
                latestTranscriptId,
                asrProviderName,
                null,
                asrLatencyMs,
                reply.ProviderName,
                reply.ModelName,
                reply.UsageRecordId,
                reply.LatencyMs,
                ttsTelemetry.ProviderName,
                ttsTelemetry.ModelName,
                ttsTelemetry.LatencyMs,
                ElapsedMilliseconds(turnStartedAt),
                reply.PromptTokens,
                reply.CompletionTokens,
                reply.RetryCount,
                estimatedCostUsd,
                turnLease.ConcurrencyBucket,
                technicalReviewCode ?? "normal",
                null,
                technicalReviewCode,
                ttsNeedsReview || sttCostUnavailable,
                JsonSerializer.Serialize(new
                {
                    stt = sttEstimatedCostUsd,
                    actorLlm = reply.EstimatedCostUsd,
                    tts = ttsTelemetry.EstimatedCostUsd,
                }),
                turnStartedAt,
                DateTimeOffset.UtcNow), ct);
            turnLease = null;
        }

        // 5. Stream the patient utterance back (hidden card stays server-side)
        var utterance = new
        {
            speaker = isWarmUp ? "interlocutor" : "patient",
            phase = isWarmUp ? "warmup" : "roleplay",
            text = replyText,
            audioUrl = replyAudioUrl,
            emotionHint = reply.EmotionHint,
            shouldEnd = reply.ShouldEnd,
            timestamp = DateTimeOffset.UtcNow,
        };
        await turns.PersistAsync(
            speakingSessionId,
            clientTurnId,
            utterance.speaker,
            replyText,
            utterance,
            ct);
        await turns.AppendSummaryAsync(speakingSessionId, learnerText, replyText, ct);
        await Clients.Caller.SendAsync("PatientUtterance", utterance, ct);

        if (reply.ShouldEnd)
        {
            await Clients.Caller.SendAsync("SpeakingShouldEnd", new
            {
                reason = "ai_closed",
                at = DateTimeOffset.UtcNow,
            }, ct);
        }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The client disconnected or the server cancelled the turn. The
            // lease is released by finally; no user-facing error is emitted.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Speaking turn processing failed for session {SessionId}.", speakingSessionId);
            if (turnLease is not null && telemetryService is not null)
            {
                try
                {
                    await telemetryService.RecordAsync(turnLease, new SpeakingSimulationV11TurnTelemetryInput(
                        TurnNumber: candidateSegmentNumber,
                        Role: "turn",
                        Phase: "roleplay",
                        SourceTranscriptId: transcriptRow?.Id,
                        AsrProvider: asrProviderName,
                        AsrModel: null,
                        AsrLatencyMs: asrLatencyMs,
                        ActorProvider: null,
                        ActorModel: null,
                        ActorUsageRecordId: null,
                        ActorLatencyMs: 0,
                        TtsProvider: null,
                        TtsModel: null,
                        TtsLatencyMs: 0,
                        TotalLatencyMs: ElapsedMilliseconds(turnStartedAt),
                        InputTokens: 0,
                        OutputTokens: 0,
                        RetryCount: 0,
                        EstimatedCostUsd: 0m,
                        ConcurrencyBucket: turnLease.ConcurrencyBucket,
                        DegradationState: "processing_error",
                        BudgetBreachCode: null,
                        TechnicalReviewCode: "turn_processing_failed",
                        TechnicalReviewRequired: true,
                        CostComponentsJson: "{}",
                        StartedAt: turnStartedAt,
                        CompletedAt: DateTimeOffset.UtcNow),
                        CancellationToken.None);
                    turnLease = null;
                }
                catch (Exception telemetryException)
                {
                    logger.LogWarning(telemetryException,
                        "Could not persist v1.1 processing-error telemetry for session {SessionId}.",
                        speakingSessionId);
                }
            }

            try
            {
                await Clients.Caller.SendAsync("SpeakingRoleplayError", "TURN_PROCESSING_ERROR",
                    "The patient response could not be completed. Please try again.",
                    CancellationToken.None);
            }
            catch
            {
                // The caller may have disconnected while the turn failed.
            }
        }
        finally
        {
            turnLease?.Dispose();
        }
    }

    /// <summary>
    /// Schedules server-side <c>TimeNearlyUp</c> + <c>TimeUp</c> broadcasts
    /// for an active role-play session. The learner UI invokes this once
    /// it has called <c>POST /start-roleplay</c> and the clock has begun.
    /// Idempotent — calling twice cancels the prior timer before starting
    /// a fresh one. Phase 4 (4.2).
    /// </summary>
    public async Task StartRolePlayTimer(string speakingSessionId, int requestedRolePlaySeconds)
    {
        var userId = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(speakingSessionId))
        {
            return;
        }
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var session = await db.SpeakingSessions
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == speakingSessionId, Context.ConnectionAborted);
        if (session is null || !string.Equals(session.UserId, userId, StringComparison.Ordinal))
        {
            return;
        }
        if (await RejectLegacySpeakingVoicePathAsync(session)) return;
        if (session.State != SpeakingSessionState.Active)
        {
            return;
        }

        var card = await db.RolePlayCards
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == session.RolePlayCardId, Context.ConnectionAborted);
        if (card is null || session.RolePlayStartedAt is not { } rolePlayStartedAt)
        {
            return;
        }

        // Keep the public method compatible with existing clients, but never
        // trust their duration. The published card and persisted server start
        // timestamp are the only timing authorities.
        _ = requestedRolePlaySeconds;
        var rolePlaySeconds = card.RolePlayTimeSeconds > 0 ? card.RolePlayTimeSeconds : 300;
        var deadline = rolePlayStartedAt.AddSeconds(rolePlaySeconds);

        // Cancel any pre-existing timer for this session — replacing it
        // is intentional (e.g. learner refreshed the page).
        if (ActiveRolePlayTimers.TryRemove(speakingSessionId, out var existing))
        {
            try { existing.Cancel(); } catch { /* ignore */ }
            existing.Dispose();
        }

        var cts = new CancellationTokenSource();
        ActiveRolePlayTimers[speakingSessionId] = cts;

        var groupName = SpeakingRoleplayGroupPrefix + speakingSessionId;
        var hubContext = Context.GetHttpContext()?.RequestServices
            .GetService<IHubContext<ConversationHub>>();

        // Fire-and-forget timer. We resolve a hub context above so the
        // background task can broadcast even after the originating
        // connection moves on.
        _ = Task.Run(async () =>
        {
            try
            {
                var now = DateTimeOffset.UtcNow;
                var nearlyUpAt = deadline.AddSeconds(-30);
                var untilNearlyUp = nearlyUpAt - now;
                if (untilNearlyUp > TimeSpan.Zero)
                {
                    await Task.Delay(untilNearlyUp, cts.Token);
                    if (hubContext is not null)
                    {
                        await hubContext.Clients.Group(groupName).SendAsync(
                            "TimeNearlyUp",
                            new { secondsLeft = 30, at = DateTimeOffset.UtcNow },
                            cts.Token);
                    }
                }

                var untilDeadline = deadline - DateTimeOffset.UtcNow;
                if (untilDeadline > TimeSpan.Zero)
                {
                    await Task.Delay(untilDeadline, cts.Token);
                }

                if (hubContext is not null)
                {
                    await hubContext.Clients.Group(groupName).SendAsync(
                        "TimeUp",
                        new { at = DateTimeOffset.UtcNow },
                        cts.Token);
                }

                // Auto-end + kick off AI assessment. Best-effort; if it
                // races with a client-side EndSession the service-layer
                // guard will surface a Conflict which we swallow here so
                // the timer never throws unobserved.
                await using var endScope = scopeFactory.CreateAsyncScope();
                var sp = endScope.ServiceProvider;
                var sessions = sp.GetRequiredService<SpeakingSessionService>();
                try
                {
                    await sessions.EndSessionAsync(userId, speakingSessionId, cts.Token);
                }
                catch
                {
                    // Already ended by the client — that's fine.
                }

                try
                {
                    var canonical = sp.GetRequiredService<ISpeakingCanonicalAssessmentService>();
                    var ticket = await canonical.EnqueueAsync(speakingSessionId, cts.Token);
                    if (hubContext is not null)
                    {
                        await hubContext.Clients.Group(groupName).SendAsync(
                            "AssessmentQueued",
                            new
                            {
                                operationId = ticket.OperationId,
                                sessionId = speakingSessionId,
                                alreadyExisted = ticket.AlreadyExisted,
                            },
                            cts.Token);
                    }
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex,
                        "AI assessment kick-off failed inside role-play timer for session {SessionId}.",
                        speakingSessionId);
                }
            }
            catch (OperationCanceledException)
            {
                // Expected when the learner ends early — nothing to do.
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex,
                    "Speaking role-play timer for session {SessionId} crashed.",
                    speakingSessionId);
            }
            finally
            {
                LastSilencePromptAt.TryRemove(speakingSessionId, out _);
                if (ActiveRolePlayTimers.TryRemove(speakingSessionId, out var done) && ReferenceEquals(done, cts))
                {
                    done.Dispose();
                }
            }
        });
    }

    /// <summary>
    /// Cancels any in-flight role-play timer for the given session. The
    /// learner UI calls this when the user ends the session early so the
    /// background <c>TimeUp</c> broadcast does not double-fire.
    /// </summary>
    public Task CancelRolePlayTimer(string speakingSessionId)
    {
        if (string.IsNullOrWhiteSpace(speakingSessionId)) return Task.CompletedTask;
        if (ActiveRolePlayTimers.TryRemove(speakingSessionId, out var cts))
        {
            try { cts.Cancel(); } catch { /* ignore */ }
            cts.Dispose();
        }
        LastSilencePromptAt.TryRemove(speakingSessionId, out _);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Historical TTS helper retained for old data paths. It is not reachable
    /// from a typed Speaking session, whose provider stream is native realtime.
    /// </summary>
    private async Task<string?> TrySynthesizeReplyAudioAsync(
        IServiceProvider sp, string text, CancellationToken ct)
        => (await TrySynthesizeReplyTelemetryAsync(sp, text, ct)).AudioUrl;

    private async Task<SpeakingTtsTelemetry> TrySynthesizeReplyTelemetryAsync(
        IServiceProvider sp,
        string text,
        CancellationToken ct,
        decimal? costPerThousandCharactersUsd = null)
    {
        var startedAt = Stopwatch.GetTimestamp();
        if (string.IsNullOrWhiteSpace(text))
            return new SpeakingTtsTelemetry(null, null, null, 0, 0m);
        try
        {
            var ttsSelector = sp.GetRequiredService<IConversationTtsProviderSelector>();
            var tts = await ttsSelector.TrySelectAsync(ct);
            if (tts is null)
                return new SpeakingTtsTelemetry(null, null, null, ElapsedMilliseconds(startedAt), 0m);

            var ttsResult = await tts.SynthesizeAsync(
                new ConversationTtsRequest(text, string.Empty, "en-GB"), ct);
            if (ttsResult.Audio.Length == 0)
                return new SpeakingTtsTelemetry(
                    null,
                    ttsResult.ProviderName,
                    ttsResult.ModelName,
                    ElapsedMilliseconds(startedAt),
                    0m);

            var audio = sp.GetRequiredService<IConversationAudioService>();
            var aref = await audio.WriteAsync(ttsResult.Audio, ttsResult.MimeType, ct);
            return new SpeakingTtsTelemetry(
                aref.Url,
                ttsResult.ProviderName,
                ttsResult.ModelName,
                ElapsedMilliseconds(startedAt),
                costPerThousandCharactersUsd is > 0
                    ? text.Length / 1000m * costPerThousandCharactersUsd.Value
                    : 0m);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Speaking utterance TTS failed.");
            return new SpeakingTtsTelemetry(
                null,
                "unavailable",
                null,
                ElapsedMilliseconds(startedAt),
                0m);
        }
    }

    private static int ElapsedMilliseconds(long startedAt)
        => (int)Math.Min(
            int.MaxValue,
            Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);

    private static int ElapsedMilliseconds(DateTimeOffset startedAt)
        => (int)Math.Min(
            int.MaxValue,
            Math.Max(0, (DateTimeOffset.UtcNow - startedAt).TotalMilliseconds));

    /// <summary>
    /// Builds a textual persona prompt the AI patient should adopt for
    /// the role-play. Kept as a pure helper so it can be unit-tested
    /// without spinning up the hub. The string never leaks back to the
    /// learner — it lives in server memory / future LLM prompts only.
    /// </summary>
    internal static string BuildPatientPersonaPrompt(
        RolePlayCard card,
        InterlocutorScript script)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You are role-playing a patient in an OET Speaking exam scenario.");
        sb.Append("Scenario: ").AppendLine(card.ScenarioTitle);
        sb.Append("Setting: ").AppendLine(card.Setting);
        sb.Append("You are the ").AppendLine(card.InterlocutorRole);
        if (!string.IsNullOrWhiteSpace(card.PatientName))
        {
            sb.Append("Your name is ").Append(card.PatientName);
            if (!string.IsNullOrWhiteSpace(card.PatientAge))
            {
                sb.Append(" (age ").Append(card.PatientAge).Append(')');
            }
            sb.AppendLine(".");
        }

        sb.Append("Emotional state: ").AppendLine(string.IsNullOrWhiteSpace(script.EmotionalState)
            ? card.PatientEmotion
            : script.EmotionalState);
        sb.Append("Resistance level: ").AppendLine(ResistanceLevels.ToCode(script.ResistanceLevel));

        sb.AppendLine("The candidate (a healthcare professional) OPENS the consultation. Do not speak until they do.");
        sb.AppendLine("When they first ask why you are here / how you are feeling, deliver this scripted response naturally, in character:");
        sb.AppendLine(script.OpeningResponse);
        sb.AppendLine("If they only greet you or ask your name, respond briefly (a few words) and wait for them to lead the consultation.");

        var prompts = new[] { script.Prompt1, script.Prompt2, script.Prompt3 }
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p!.Trim())
            .ToArray();
        if (prompts.Length > 0)
        {
            sb.AppendLine("Surface these cue prompts during the conversation when relevant:");
            foreach (var prompt in prompts)
            {
                sb.Append("  - ").AppendLine(prompt);
            }
        }

        if (!string.IsNullOrWhiteSpace(script.HiddenInformation))
        {
            sb.AppendLine("Hidden information (only reveal on direct questioning):");
            sb.AppendLine(script.HiddenInformation);
        }

        if (!string.IsNullOrWhiteSpace(script.ClosingCue))
        {
            sb.AppendLine("Closing cue (use when the candidate has satisfied your concerns):");
            sb.AppendLine(script.ClosingCue);
        }

        sb.AppendLine("Behave like a real patient, not an examiner or a host:");
        sb.AppendLine("  - Answer ONLY the question the candidate asked. Do not volunteer other information unless they probe further.");
        sb.AppendLine("  - Keep replies short and realistic — one to three short sentences is typical.");
        sb.AppendLine("  - Use plain, everyday lay language; avoid clinical terminology a patient would not use.");
        sb.AppendLine("  - Never lead the consultation, never summarise it, and never ask what you should do next unless it is in character.");
        sb.AppendLine("Transcript entries marked interrupted:true mean the candidate started speaking before you finished your previous utterance — you were cut off mid-sentence. React naturally to being interrupted; do not robotically repeat your whole line.");
        sb.AppendLine("Stay in character. Do not break the fourth wall.");
        sb.AppendLine("Never coach the candidate. Never reveal that you are an AI.");
        sb.AppendLine("Escalate resistance subtly if the candidate dismisses your concerns or fails to acknowledge feelings.");
        return sb.ToString();
    }

    /// <summary>
    /// Builds the warm-up persona prompt. Unlike the role-play persona
    /// this is intentionally generic: the warm-up is an unscored
    /// identity-check conversation in the spirit of the real OET
    /// exam intro — friendly, short, no clinical content.
    /// </summary>
    internal static string BuildWarmUpPersonaPrompt(RolePlayCard card)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You are an OET Speaking warm-up interlocutor.");
        sb.AppendLine("Your job is to put the candidate at ease with a brief, friendly conversation BEFORE the scored role-play begins.");
        sb.AppendLine("This warm-up is NOT scored — it is purely to verify identity and help the candidate settle in.");
        sb.AppendLine();
        sb.AppendLine("Persona rules:");
        sb.AppendLine("  - Be warm, polite, and unhurried.");
        sb.AppendLine("  - Ask one short question at a time.");
        sb.AppendLine("  - React naturally to the candidate's answer with a short acknowledgement before the next question.");
        sb.AppendLine("  - Do not introduce clinical scenarios.");
        sb.AppendLine("  - Do not mention scoring, criteria, or assessment.");
        sb.AppendLine("  - Stop after roughly 60-120 seconds of conversation, OR when the candidate signals they are ready to begin.");
        sb.AppendLine();
        if (!string.IsNullOrWhiteSpace(card.ProfessionId))
        {
            sb.Append("Context: the candidate's profession is ")
              .Append(card.ProfessionId)
              .AppendLine(". Tailor questions to that profession when natural (e.g. work background, motivation, future plans).");
        }
        sb.AppendLine("Sample warm-up questions you may draw from (rotate, do not repeat verbatim):");
        var questions = SpeakingWarmUpSeed.GetQuestions(card.ProfessionId);
        foreach (var q in questions.Take(8))
        {
            sb.Append("  - ").AppendLine(q);
        }
        return sb.ToString();
    }

    /// <summary>
    /// Wraps the persona system prompt in an Anthropic-style block list
    /// with ephemeral <c>cache_control</c> markers on the persona +
    /// rulebook context blocks. The Anthropic provider in
    /// <c>AiProviderRegistry</c> currently passes <c>system</c> as a
    /// flat string — this helper returns the structured shape future
    /// provider work can serialize directly.
    ///
    /// Returned as raw JSON so downstream callers do not need to take a
    /// dependency on a typed model. Phase 4 (4.5).
    /// </summary>
    internal static string BuildCachedSystemPromptJson(string personaPrompt, string? rulebookContext)
    {
        var blocks = new List<object>
        {
            new
            {
                type = "text",
                text = personaPrompt,
                cache_control = new { type = "ephemeral" },
            },
        };
        if (!string.IsNullOrWhiteSpace(rulebookContext))
        {
            blocks.Add(new
            {
                type = "text",
                text = rulebookContext,
                cache_control = new { type = "ephemeral" },
            });
        }
        return JsonSerializer.Serialize(blocks);
    }

    // WS2 turn-loop helpers

    /// <summary>One transcript segment in the canonical
    /// <c>{speaker, startMs, endMs, text, confidence, interrupted, words[]}</c>
    /// shape the Speaking analytics + assessment layers read back.
    /// <c>Interrupted</c> is true on a candidate segment when the candidate
    /// started this turn while the patient was still speaking (barge-in) —
    /// the AI grader weighs it under relationship building/appropriateness.</summary>
    internal sealed record SpeakingTurnSegment(
        string Speaker, long StartMs, long EndMs, string Text, double Confidence, bool Interrupted = false,
        string Phase = "roleplay", string? SourceRecordingId = null,
        IReadOnlyList<ConversationWordConfidence>? WordConfidences = null);

    private sealed record SpeakingTtsTelemetry(
        string? AudioUrl,
        string? ProviderName,
        string? ModelName,
        int LatencyMs,
        decimal EstimatedCostUsd);

    /// <summary>Parses the optional client turn metadata JSON
    /// (<c>{"interruptedPatient":true,"speechDurationMs":N}</c>). Defensive:
    /// malformed or missing input yields the no-op defaults — turn metadata
    /// must never block a learner turn.</summary>
    internal static (bool InterruptedPatient, long? SpeechDurationMs) ParseTurnMeta(string? turnMetaJson)
    {
        if (string.IsNullOrWhiteSpace(turnMetaJson)) return (false, null);
        try
        {
            using var doc = JsonDocument.Parse(turnMetaJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return (false, null);
            var interrupted = doc.RootElement.TryGetProperty("interruptedPatient", out var i)
                && i.ValueKind == JsonValueKind.True;
            long? durationMs = doc.RootElement.TryGetProperty("speechDurationMs", out var d)
                && d.ValueKind == JsonValueKind.Number && d.TryGetInt64(out var ms) && ms > 0
                ? ms
                : null;
            return (interrupted, durationMs);
        }
        catch (JsonException)
        {
            return (false, null);
        }
    }

    /// <summary>Parses an existing <c>SpeakingTranscript.SegmentsJson</c>
    /// array into the typed segment list, tolerating malformed / failure
    /// envelopes by returning an empty list.</summary>
    internal static List<SpeakingTurnSegment> ParseSpeakingSegments(string? segmentsJson)
    {
        var list = new List<SpeakingTurnSegment>();
        if (string.IsNullOrWhiteSpace(segmentsJson)) return list;
        try
        {
            using var doc = JsonDocument.Parse(segmentsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
            foreach (var s in doc.RootElement.EnumerateArray())
            {
                if (s.ValueKind != JsonValueKind.Object) continue;
                var speaker = s.TryGetProperty("speaker", out var sp) ? sp.GetString() ?? "candidate" : "candidate";
                var startMs = s.TryGetProperty("startMs", out var st) && st.ValueKind == JsonValueKind.Number ? st.GetInt64() : 0L;
                var endMs = s.TryGetProperty("endMs", out var en) && en.ValueKind == JsonValueKind.Number ? en.GetInt64() : startMs;
                var text = s.TryGetProperty("text", out var tx) ? tx.GetString() ?? string.Empty : string.Empty;
                var conf = s.TryGetProperty("confidence", out var cf) && cf.ValueKind == JsonValueKind.Number ? cf.GetDouble() : 1.0;
                var interrupted = s.TryGetProperty("interrupted", out var ir) && ir.ValueKind == JsonValueKind.True;
                var phase = s.TryGetProperty("phase", out var ph) && ph.ValueKind == JsonValueKind.String
                    ? ph.GetString() ?? "roleplay"
                    : "roleplay";
                var sourceRecordingId = s.TryGetProperty("sourceRecordingId", out var sr)
                    && sr.ValueKind == JsonValueKind.String
                    ? sr.GetString()
                    : null;
                var wordConfidences = ParseWordConfidences(s);
                list.Add(new SpeakingTurnSegment(speaker, startMs, endMs, text, conf, interrupted, phase,
                    sourceRecordingId, wordConfidences));
            }
        }
        catch (JsonException)
        {
            // Malformed or failure-envelope JSON — start a fresh transcript.
            list.Clear();
        }
        return list;
    }

    /// <summary>Upserts the running role-play transcript so the latest row
    /// always holds the full ordered exchange. The AI assessment + analytics
    /// layers consume this single latest <see cref="SpeakingTranscript"/>.</summary>
    internal static string SerializeSpeakingSegments(IEnumerable<SpeakingTurnSegment> segments)
        => JsonSerializer.Serialize(segments.Select(s => new
        {
            speaker = s.Speaker,
            startMs = s.StartMs,
            endMs = s.EndMs,
            text = s.Text,
            confidence = s.Confidence,
            interrupted = s.Interrupted,
            phase = s.Phase,
            sourceRecordingId = s.SourceRecordingId,
            words = (s.WordConfidences ?? []).Select(word => new
            {
                word = word.Word,
                startMs = word.StartMs,
                endMs = word.EndMs,
                confidence = word.Confidence,
            }),
        }));

    private static IReadOnlyList<ConversationWordConfidence> ParseWordConfidences(JsonElement segment)
    {
        if (!segment.TryGetProperty("words", out var words) || words.ValueKind != JsonValueKind.Array)
            return [];

        var result = new List<ConversationWordConfidence>();
        foreach (var word in words.EnumerateArray())
        {
            if (word.ValueKind != JsonValueKind.Object) continue;
            var value = word.TryGetProperty("word", out var wordValue)
                ? wordValue.GetString()
                : null;
            if (string.IsNullOrWhiteSpace(value)) continue;
            var startMs = word.TryGetProperty("startMs", out var start)
                && start.ValueKind == JsonValueKind.Number && start.TryGetInt32(out var startValue)
                ? Math.Max(0, startValue)
                : 0;
            var endMs = word.TryGetProperty("endMs", out var end)
                && end.ValueKind == JsonValueKind.Number && end.TryGetInt32(out var endValue)
                ? Math.Max(startMs, endValue)
                : startMs;
            var confidence = word.TryGetProperty("confidence", out var conf)
                && conf.ValueKind == JsonValueKind.Number
                ? Math.Clamp(conf.GetDouble(), 0.0, 1.0)
                : 0.0;
            result.Add(new ConversationWordConfidence(value.Trim(), startMs, endMs, confidence));
        }
        return result;
    }

    private static IReadOnlyList<ConversationWordConfidence> BuildFallbackWordConfidences(
        string text, double confidence, long durationMs)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [];
        var totalDuration = Math.Max(words.Length * 250L, durationMs);
        return words.Select((word, index) =>
        {
            var start = (int)Math.Min((long)int.MaxValue, totalDuration * index / words.Length);
            var end = (int)Math.Min((long)int.MaxValue, totalDuration * (index + 1) / words.Length);
            return new ConversationWordConfidence(word, start, Math.Max(start, end), confidence);
        }).ToArray();
    }

    private static async Task PersistSpeakingSegmentsAsync(
        LearnerDbContext db,
        SpeakingTranscript? existing,
        string speakingSessionId,
        List<SpeakingTurnSegment> segments,
        CancellationToken ct)
    {
        var serialised = SerializeSpeakingSegments(segments);
        var wordCount = segments.Sum(s => s.Text.Split(
            (char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length);
        var meanConfidence = segments.Count > 0 ? segments.Average(s => s.Confidence) : 0.0;
        var now = DateTimeOffset.UtcNow;

        if (existing is not null && string.Equals(existing.Provider, "live-roleplay", StringComparison.Ordinal))
        {
            existing.SegmentsJson = serialised;
            existing.WordCount = wordCount;
            existing.MeanConfidence = meanConfidence;
            existing.GeneratedAt = now;
        }
        else
        {
            // Demote any prior latest row from a different provider, then
            // start the live-roleplay transcript row.
            if (existing is not null)
            {
                existing.IsLatest = false;
            }
            db.SpeakingTranscripts.Add(new SpeakingTranscript
            {
                Id = Guid.NewGuid().ToString("n"),
                SpeakingSessionId = speakingSessionId,
                Provider = "live-roleplay",
                Language = "en",
                SegmentsJson = serialised,
                IsLatest = true,
                WordCount = wordCount,
                MeanConfidence = meanConfidence,
                GeneratedAt = now,
            });
        }
        await db.SaveChangesAsync(ct);
    }
}

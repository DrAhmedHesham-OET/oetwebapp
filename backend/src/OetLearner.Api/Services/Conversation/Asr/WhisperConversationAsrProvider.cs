using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging;

using OetLearner.Api.Configuration;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Settings;

namespace OetLearner.Api.Services.Conversation.Asr;

public sealed class WhisperConversationAsrProvider(
    IHttpClientFactory httpClientFactory,
    IConversationOptionsProvider optionsProvider,
    IRuntimeSettingsProvider runtimeSettings,
    IDirectAiCallRecorder usageRecorder,
    TimeProvider clock,
    ILogger<WhisperConversationAsrProvider> logger) : IConversationAsrProvider
{
    private const string WhisperProviderCode = "whisper-asr";

    public string Name => "whisper";
    public bool IsConfigured =>
        IsConversationConfigured(optionsProvider.Current)
        || (runtimeSettings.CurrentSnapshot?.Effective.SpeakingWhisper.IsConfigured ?? false);

    public async Task<bool> IsConfiguredAsync(CancellationToken ct = default)
    {
        var options = await optionsProvider.GetAsync(ct);
        if (IsConversationConfigured(options)) return true;
        return (await runtimeSettings.GetAsync(ct)).SpeakingWhisper.IsConfigured;
    }

    public async Task<ConversationAsrResult> TranscribeAsync(ConversationAsrRequest request, CancellationToken ct)
    {
        // Resolve credentials: own ConversationOptions → admin-panel SpeakingWhisper (shared key).
        var opts = await optionsProvider.GetAsync(ct);
        var apiKey = string.IsNullOrWhiteSpace(opts.WhisperApiKey) ? null : opts.WhisperApiKey;
        var whisperUrl = string.IsNullOrWhiteSpace(opts.WhisperBaseUrl) ? null : opts.WhisperBaseUrl;
        var whisperModel = string.IsNullOrWhiteSpace(opts.WhisperModel) ? null : opts.WhisperModel;

        if (apiKey is null || whisperUrl is null)
        {
            var adminWhisper = (await runtimeSettings.GetAsync(ct)).SpeakingWhisper;
            apiKey ??= adminWhisper.ApiKey;
            whisperUrl ??= adminWhisper.BaseUrl;
            whisperModel ??= adminWhisper.Model;
        }

        if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(whisperUrl))
            throw new InvalidOperationException("Whisper provider is not configured.");

        var resolvedModel = whisperModel ?? "whisper-1";
        var client = httpClientFactory.CreateClient("ConversationWhisperClient");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        var url = $"{whisperUrl.TrimEnd('/')}/audio/transcriptions";

        var sttStartedAt = clock.GetUtcNow();
        var sttContext = new AiUsageContext(
            UserId: null, AuthAccountId: null, TenantId: null,
            FeatureCode: AiFeatureCodes.SttConversationTranscribe,
            RulebookVersion: null, PromptTemplateId: null, SystemPrompt: null, UserPrompt: null,
            StartedAt: sttStartedAt);
        int SttLatencyMs() => (int)(clock.GetUtcNow() - sttStartedAt).TotalMilliseconds;

        using var form = new MultipartFormDataContent();
        var audioContent = new StreamContent(request.Audio);
        // MediaRecorder sends parametered mime types (e.g. "audio/webm;codecs=opus").
        // The MediaTypeHeaderValue(string) ctor rejects parameters and throws a
        // FormatException, so parse it (which accepts parameters) and fall back to
        // the base type if that fails — otherwise the whole turn fails before the
        // request is even sent to Whisper.
        audioContent.Headers.ContentType =
            MediaTypeHeaderValue.TryParse(request.AudioMimeType, out var parsedMime)
                ? parsedMime
                : new MediaTypeHeaderValue(request.AudioMimeType.Split(';')[0].Trim() is { Length: > 0 } baseMime
                    ? baseMime
                    : "audio/webm");
        form.Add(audioContent, "file", GuessFileName(request.AudioMimeType));
        form.Add(new StringContent(resolvedModel), "model");
        var locale = request.Locale ?? "en-GB";
        // "auto" (Sami voice notes: English, Arabic, Egyptian Arabic and Arabic-English code-switching)
        // sends NO language hint, so Whisper detects the spoken language itself. Forcing "en" on
        // Arabic speech is what produced unusable transcripts.
        var autoLanguage = string.Equals(locale.Trim(), "auto", StringComparison.OrdinalIgnoreCase);
        var lang = autoLanguage ? "auto" : (locale.Length >= 2 ? locale.Substring(0, 2) : "en");
        if (!autoLanguage) form.Add(new StringContent(lang), "language");
        // Owner decision (12 Oct 2026): keep OET terms in Latin letters inside Arabic speech. Without a
        // hint, "Writing" came back as "ريتينج" and a model read it as "Reading". The hint is
        // bilingual on purpose (an English-only hint can pull Arabic speech toward English) and is sent
        // only for auto-language voice notes, never for the Speaking module's fixed-language calls.
        if (autoLanguage)
        {
            form.Add(new StringContent(
                "OET, Occupational English Test, Sami, Writing, Reading, Listening, Speaking, referral letter, "
                + "discharge letter, case notes, sub-test. "
                + "Exam date 15 January 2027, February, March, April, May, June, July, August, September, "
                + "October, November, December, score 350. "
                + "الـ Writing والـ Reading والـ Listening والـ Speaking، الـ referral letter والـ case notes."), "prompt");
        }
        form.Add(new StringContent("verbose_json"), "response_format");

        var sttLease = await usageRecorder.BeginOperationAsync(new DirectAiOperationRequest
        {
            FeatureCode = AiFeatureCodes.SttConversationTranscribe,
            Module = "stt",
            ResourceId = $"conversation:{sttStartedAt.ToUnixTimeMilliseconds()}",
            ResourceType = "conversation_audio",
            RequestHash = $"{resolvedModel}:{lang}",
            OperationClass = AiOperationClass.InteractiveLearning,
            AllowRetryAfterFailure = true,
        }, ct);
        if (!sttLease.CanProceed)
            throw new ConversationAsrException("stt_unavailable", $"Conversation STT is unavailable ({sttLease.Reason}).");

        using var response = await DirectAiOperationReconciler.RunAsync(
            usageRecorder,
            sttLease,
            WhisperProviderCode,
            async () => await client.PostAsync(url, form, ct),
            ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("Whisper ASR returned status {Status}: {Body}", (int)response.StatusCode, body);
            await usageRecorder.RecordFailureAsync(
                sttContext, WhisperProviderCode, resolvedModel, AiCallOutcome.ProviderError,
                $"http_{(int)response.StatusCode}", body, SttLatencyMs(), "stt.conversation", ct,
                operationId: sttLease.OperationId, attemptNumber: sttLease.AttemptNumber);
            throw new ConversationAsrException("whisper_error", $"Whisper returned {(int)response.StatusCode}");
        }

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var text = root.TryGetProperty("text", out var t) ? (t.GetString() ?? "").Trim() : "";
        double? duration = root.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : null;
        double confidence = 0.85;
        var speakerSegments = new List<ConversationSpeakerSegment>();
        var wordConfidences = new List<ConversationWordConfidence>();
        if (root.TryGetProperty("segments", out var segs) && segs.ValueKind == JsonValueKind.Array)
        {
            var probs = new List<double>();
            foreach (var s in segs.EnumerateArray())
            {
                if (s.TryGetProperty("avg_logprob", out var lp) && lp.ValueKind == JsonValueKind.Number)
                    probs.Add(Math.Exp(lp.GetDouble()));
                if (s.TryGetProperty("words", out var words) && words.ValueKind == JsonValueKind.Array)
                {
                    foreach (var word in words.EnumerateArray())
                    {
                        var value = word.TryGetProperty("word", out var wordValue)
                            ? (wordValue.GetString() ?? string.Empty).Trim()
                            : string.Empty;
                        if (value.Length == 0) continue;
                        var startMs = word.TryGetProperty("start", out var wordStart)
                            && wordStart.ValueKind == JsonValueKind.Number
                            ? Math.Max(0, (int)(wordStart.GetDouble() * 1000))
                            : 0;
                        var endMs = word.TryGetProperty("end", out var wordEnd)
                            && wordEnd.ValueKind == JsonValueKind.Number
                            ? Math.Max(startMs, (int)(wordEnd.GetDouble() * 1000))
                            : startMs;
                        var wordConfidence = word.TryGetProperty("probability", out var probability)
                            && probability.ValueKind == JsonValueKind.Number
                            ? probability.GetDouble()
                            : (s.TryGetProperty("avg_logprob", out var segmentLogProbability)
                                && segmentLogProbability.ValueKind == JsonValueKind.Number
                                ? Math.Exp(segmentLogProbability.GetDouble())
                                : confidence);
                        wordConfidences.Add(new ConversationWordConfidence(
                            value, startMs, endMs, Math.Clamp(wordConfidence, 0.0, 1.0)));
                    }
                }
                // A segment with no per-word data still says how sure the model was of it
                // (avg_logprob). Its words inherit that figure, so a low-confidence stretch
                // of speech — a number, a date, a drug name — can be read back to the learner
                // instead of being acted on. Real per-word probabilities, when a compatible
                // server returns them, take precedence above.
                if (!(s.TryGetProperty("words", out var nestedWords) && nestedWords.ValueKind == JsonValueKind.Array)
                    && s.TryGetProperty("avg_logprob", out var fallbackLogProbability)
                    && fallbackLogProbability.ValueKind == JsonValueKind.Number
                    && s.TryGetProperty("text", out var fallbackText)
                    && fallbackText.ValueKind == JsonValueKind.String)
                {
                    var fallbackProbability = Math.Clamp(Math.Exp(fallbackLogProbability.GetDouble()), 0.0, 1.0);
                    var fallbackStart = s.TryGetProperty("start", out var fs) && fs.ValueKind == JsonValueKind.Number
                        ? Math.Max(0, (int)(fs.GetDouble() * 1000))
                        : 0;
                    var fallbackEnd = s.TryGetProperty("end", out var fe) && fe.ValueKind == JsonValueKind.Number
                        ? Math.Max(fallbackStart, (int)(fe.GetDouble() * 1000))
                        : fallbackStart;
                    foreach (var token in (fallbackText.GetString() ?? string.Empty)
                        .Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    {
                        wordConfidences.Add(new ConversationWordConfidence(
                            token, fallbackStart, fallbackEnd, fallbackProbability));
                    }
                }

                if (request.EnableDiarization)
                {
                    var segmentText = s.TryGetProperty("text", out var st) ? (st.GetString() ?? "").Trim() : "";
                    if (!string.IsNullOrWhiteSpace(segmentText))
                    {
                        var startMs = s.TryGetProperty("start", out var start) && start.ValueKind == JsonValueKind.Number
                            ? (int)(start.GetDouble() * 1000)
                            : 0;
                        var endMs = s.TryGetProperty("end", out var end) && end.ValueKind == JsonValueKind.Number
                            ? (int)(end.GetDouble() * 1000)
                            : startMs;
                        var speaker = s.TryGetProperty("speaker", out var sp) ? sp.GetRawText().Trim('"') : "learner";
                        speakerSegments.Add(new ConversationSpeakerSegment(speaker, segmentText, startMs, endMs, null));
                    }
                }
            }
            if (probs.Count > 0) confidence = Math.Clamp(probs.Average(), 0.0, 1.0);
        }

        var sttUsageId = await usageRecorder.RecordSuccessAsync(
            sttContext, WhisperProviderCode, resolvedModel, usage: null,
            SttLatencyMs(), $"stt.chars={text.Length}", costEstimateUsd: 0.006m, ct,
            operationId: sttLease.OperationId, attemptNumber: sttLease.AttemptNumber);
        if (sttLease.OperationId is not null)
        {
            await usageRecorder.CompleteOperationAsync(
                sttLease.OperationId,
                AiOperationState.Completed,
                sttUsageId,
                WhisperProviderCode,
                resolvedModel,
                CancellationToken.None,
                sttLease.BudgetReservation);
        }

        // With auto-detect the provider's own answer ("arabic", "english", ...) is the language.
        var detectedLanguage = autoLanguage && root.TryGetProperty("language", out var detected)
            && detected.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(detected.GetString())
            ? detected.GetString()!
            : lang;
        return new ConversationAsrResult(
            text, confidence, duration.HasValue ? (int)(duration.Value * 1000) : 0,
            detectedLanguage, Name, $"whisper {text.Length} chars",
            request.EnableDiarization ? speakerSegments : null,
            wordConfidences.Count > 0 ? wordConfidences : null);
    }

    private static string GuessFileName(string mime)
    {
        // Normalise the parametered mime ("audio/webm;codecs=opus") to its base
        // type before mapping — otherwise the switch misses and we upload
        // "audio.bin", which OpenAI Whisper rejects with HTTP 400 (it detects the
        // format from the file extension). Default to .webm (the MediaRecorder
        // default) rather than .bin so an unlabelled clip still transcodes.
        var baseMime = (mime ?? string.Empty).Split(';')[0].Trim().ToLowerInvariant();
        return baseMime switch
        {
            "audio/wav" or "audio/x-wav" => "audio.wav",
            "audio/webm" => "audio.webm",
            "audio/ogg" => "audio.ogg",
            "audio/mpeg" or "audio/mp3" => "audio.mp3",
            "audio/mp4" => "audio.m4a",
            _ => "audio.webm",
        };
    }

    private static bool IsConversationConfigured(ConversationOptions? options)
        => options is not null
           && !string.IsNullOrWhiteSpace(options.WhisperApiKey)
           && !string.IsNullOrWhiteSpace(options.WhisperBaseUrl);
}

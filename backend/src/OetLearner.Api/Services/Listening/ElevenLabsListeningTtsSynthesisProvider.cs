using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai;
using OetLearner.Api.Services.Conversation;
using OetLearner.Api.Services.Conversation.Tts;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Listening;

/// <summary>
/// ElevenLabs-backed <see cref="IListeningTtsSynthesisProvider"/>. Requests raw
/// 16 kHz mono PCM (<c>output_format=pcm_16000</c>) so the bytes drop straight
/// into <see cref="ListeningTtsService"/>, which prepends its own WAV header and
/// concatenates segments. The admin-configured default voice + model are used;
/// the pronunciation dictionary (when configured) is applied to every segment.
/// A segment already made with the same voice, model, settings, dictionary and text is served from
/// <see cref="ITtsContentCache"/> instead of calling ElevenLabs again.
/// Every real ElevenLabs call writes one <see cref="AiUsageRecord"/>; a cache hit is not a call and writes none.
/// </summary>
public sealed class ElevenLabsListeningTtsSynthesisProvider(
    IHttpClientFactory httpClientFactory,
    IConversationOptionsProvider optionsProvider,
    ITtsContentCache audioCache,
    IDirectAiCallRecorder usageRecorder,
    ILogger<ElevenLabsListeningTtsSynthesisProvider> logger) : IListeningTtsSynthesisProvider
{
    private const string OutputFormat = "pcm_16000";
    // The registry row the admin AI pages show for ElevenLabs text-to-speech (see AiVoiceProviderSeeder).
    private const string UsageProviderCode = "elevenlabs-tts";

    public int SampleRateHz => 16_000;

    public async Task<byte[]> SynthesizeAsync(string text, string? speakerHint, bool newTake, CancellationToken ct)
    {
        // Contract: emit silence (no audio) rather than throwing on empty input.
        if (string.IsNullOrWhiteSpace(text)) return Array.Empty<byte>();

        var options = await optionsProvider.GetAsync(ct);
        if (string.IsNullOrWhiteSpace(options.ElevenLabsApiKey))
            throw new InvalidOperationException("ElevenLabs is not configured for listening synthesis (missing API key).");

        var model = string.IsNullOrWhiteSpace(options.ElevenLabsModel) ? Tunables.ListeningElevenLabsFallbackModel.Value : options.ElevenLabsModel;
        var take = await SynthesizeVoiceAsync(text, options.ElevenLabsDefaultVoiceId, model, options.ElevenLabsStability, options.ElevenLabsSimilarityBoost,
            options.ElevenLabsStyle, options.ElevenLabsUseSpeakerBoost, newTake, ct);
        return take.Audio;
    }

    /// <summary>
    /// One conversation section: the turns are voiced together, so the gaps between speakers are the voices' own. 16 kHz mono PCM with where
    /// each turn starts and ends. Not cached here: the caller keeps the audio together with its timings.
    /// </summary>
    public async Task<(byte[] Audio, IReadOnlyList<(double Start, double End)> Turns)> SynthesizeDialogueAsync(
        IReadOnlyList<(string Voice, string Text)> turns, string model, double stability, Func<int, Task> billed, CancellationToken ct)
    {
        var options = await optionsProvider.GetAsync(ct);
        if (string.IsNullOrWhiteSpace(options.ElevenLabsApiKey))
            throw new InvalidOperationException("ElevenLabs is not configured for listening synthesis (missing API key).");
        var url = $"{ElevenLabsApiEndpoint.NormalizeBaseUrl(options.ElevenLabsTtsBaseUrl)}/text-to-dialogue/with-timestamps?output_format={OutputFormat}";
        var payloadMap = new Dictionary<string, object?>
        {
            ["inputs"] = turns.Select(t => new { text = t.Text, voice_id = t.Voice }).ToArray(),
            ["model_id"] = model,
            ["settings"] = new { stability },
        };
        var locator = ElevenLabsPronunciationLocator.Build(options.ElevenLabsPronunciationDictionaryId, options.ElevenLabsPronunciationDictionaryVersionId);
        if (locator is not null) payloadMap["pronunciation_dictionary_locators"] = new[] { locator };

        var characters = turns.Sum(t => t.Text.Length);
        var usageContext = new AiUsageContext(
            UserId: null, AuthAccountId: null, TenantId: null,
            FeatureCode: AiFeatureCodes.ListeningTtsSynthesize,
            RulebookVersion: null, PromptTemplateId: null, SystemPrompt: null, UserPrompt: null,
            StartedAt: DateTimeOffset.UtcNow);
        var usageTrace = $"tts.chars={characters}";
        var stopwatch = Stopwatch.StartNew();
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Add("xi-api-key", options.ElevenLabsApiKey);
        request.Content = new StringContent(JsonSerializer.Serialize(payloadMap), Encoding.UTF8, "application/json");

        string body;
        try
        {
            // A long conversation takes longer than the client's default, and a call abandoned after it starts is paid and lost.
            var client = httpClientFactory.CreateClient("ConversationElevenLabsClient");
            client.Timeout = TimeSpan.FromSeconds(Tunables.AiccListeningAudioRequestTimeoutSeconds.Value);
            using var response = await client.SendAsync(request, ct);
            body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                var error = body.Length <= 500 ? body : body[..500];
                logger.LogWarning("ElevenLabs listening dialogue {Status}: {Err}", (int)response.StatusCode, error);
                await usageRecorder.RecordFailureAsync(usageContext, UsageProviderCode, model, AiCallOutcome.ProviderError,
                    $"http_{(int)response.StatusCode}", error, (int)stopwatch.ElapsedMilliseconds, usageTrace, CancellationToken.None);
                throw new InvalidOperationException($"ElevenLabs listening dialogue failed ({(int)response.StatusCode}): {error}");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            await usageRecorder.RecordFailureAsync(usageContext, UsageProviderCode, model,
                ex is HttpRequestException ? AiCallOutcome.ProviderError : AiCallOutcome.Timeout,
                ex is HttpRequestException ? "transport_error" : "timeout", ex.Message,
                (int)stopwatch.ElapsedMilliseconds, usageTrace, CancellationToken.None);
            // Only these two prove nothing was sent; a connection error can also strike after a take was made and charged.
            if (ex is HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError or HttpRequestError.ProxyTunnelError })
                throw new InvalidOperationException("ElevenLabs could not be reached. Resume the job to try it again.", ex);
            // It may have worked and been charged, so it is counted as spent and never re-sent by itself.
            await billed(0);
            throw ApiException.Conflict("listening_dialogue_unanswered",
                "ElevenLabs did not finish answering and may still have charged for that section. Resume the job only if you accept paying for it again.");
        }

        // The call is paid as soon as it succeeds, so it is recorded before the answer is read.
        await usageRecorder.RecordSuccessAsync(usageContext, UsageProviderCode, model, usage: null, (int)stopwatch.ElapsedMilliseconds,
            usageTrace, (decimal)Math.Round(characters * Tunables.AiTtsCostPer1kCharsUsd.Value / 1000d, 6), CancellationToken.None);

        var bytes = 0;
        try
        {
            using var answer = JsonDocument.Parse(body);
            var audio = Convert.FromBase64String(answer.RootElement.GetProperty("audio_base64").GetString() ?? "");
            bytes = audio.Length;
            var times = Enumerable.Repeat((Start: -1d, End: -1d), turns.Count).ToArray();
            foreach (var segment in answer.RootElement.GetProperty("voice_segments").EnumerateArray())
            {
                var index = segment.GetProperty("dialogue_input_index").GetInt32();
                if (index < 0 || index >= times.Length) continue;
                var start = segment.GetProperty("start_time_seconds").GetDouble();
                var end = segment.GetProperty("end_time_seconds").GetDouble();
                times[index] = (times[index].Start < 0 ? start : Math.Min(times[index].Start, start), Math.Max(times[index].End, end));
            }

            if (audio.Length < 2 || times.All(t => t.Start < 0))
                throw new InvalidOperationException("ElevenLabs returned no audio, or did not say where any turn is.");
            // The audio is paid for, so a turn without a time takes the gap between its neighbours instead of losing the take.
            for (var i = 0; i < times.Length; i++)
            {
                if (times[i].Start >= 0) continue;
                var start = i > 0 ? times[i - 1].End : 0;
                var end = times.Skip(i + 1).Where(t => t.Start >= 0).Select(t => t.Start).DefaultIfEmpty(audio.Length / 2d / SampleRateHz).First();
                times[i] = (start, Math.Max(start, end));
                logger.LogWarning("ElevenLabs listening dialogue gave no time for turn {Turn} of {Turns}.", i + 1, times.Length);
            }

            return (audio, times);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or FormatException or InvalidOperationException)
        {
            // Charged and unusable: sending it again by itself would only charge again.
            throw ApiException.Conflict("listening_dialogue_unusable",
                "ElevenLabs charged for a section but its answer could not be used. Resume the job only if you accept paying for it again.");
        }
        finally
        {
            await billed(bytes);
        }
    }

    /// <summary>One take in a named voice with its own settings (16 kHz mono PCM). <c>ProviderCalled</c> is false when the cache served it.</summary>
    public async Task<(byte[] Audio, bool ProviderCalled)> SynthesizeVoiceAsync(
        string text, string voice, string model, double stability, double similarity, double style, bool speakerBoost, bool newTake, CancellationToken ct)
    {
        var options = await optionsProvider.GetAsync(ct);
        if (string.IsNullOrWhiteSpace(options.ElevenLabsApiKey))
            throw new InvalidOperationException("ElevenLabs is not configured for listening synthesis (missing API key).");
        var called = false;
        var baseUrl = ElevenLabsApiEndpoint.NormalizeBaseUrl(options.ElevenLabsTtsBaseUrl);
        var url = $"{baseUrl}/text-to-speech/{Uri.EscapeDataString(voice)}?output_format={OutputFormat}";

        var payloadMap = new Dictionary<string, object?>
        {
            ["text"] = text,
            ["model_id"] = model,
            ["voice_settings"] = new
            {
                stability,
                similarity_boost = similarity,
                style,
                use_speaker_boost = speakerBoost,
            },
        };

        var locator = ElevenLabsPronunciationLocator.Build(
            options.ElevenLabsPronunciationDictionaryId,
            options.ElevenLabsPronunciationDictionaryVersionId);
        if (locator is not null)
        {
            payloadMap["pronunciation_dictionary_locators"] = new[] { locator };
        }

        var payload = JsonSerializer.Serialize(payloadMap);

        // The key is built from exactly what is sent (SynthesizeAsync ignores speakerHint and always uses the default voice).
        var cacheRequest = new TtsCacheRequest(
            Provider: "elevenlabs",
            VoiceId: voice,
            ModelId: model,
            OutputFormat: OutputFormat,
            VoiceSettings: FormattableString.Invariant(
                $"stability={stability};similarity={similarity};style={style};boost={speakerBoost}"),
            DictionaryId: locator is null ? null : options.ElevenLabsPronunciationDictionaryId,
            DictionaryVersionId: locator is null ? null : options.ElevenLabsPronunciationDictionaryVersionId,
            Text: text,
            BytesPerSecond: SampleRateHz * 2);

        // Only a real provider call reaches this delegate: a cache hit never runs it, so a hit records no usage.
        var audioBytes = await audioCache.GetOrSynthesizeAsync(cacheRequest, newTake, async () =>
        {
            called = true;
            var usageContext = new AiUsageContext(
                UserId: null, AuthAccountId: null, TenantId: null,
                FeatureCode: AiFeatureCodes.ListeningTtsSynthesize,
                RulebookVersion: null, PromptTemplateId: null, SystemPrompt: null, UserPrompt: null,
                StartedAt: DateTimeOffset.UtcNow);
            var stopwatch = Stopwatch.StartNew();
            // ElevenLabs bills the characters of the text it is sent; the recorder has no unit field, so the count rides in the trace.
            var usageTrace = $"tts.chars={text.Length}";

            var client = httpClientFactory.CreateClient("ConversationElevenLabsClient");
            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Headers.Add("xi-api-key", options.ElevenLabsApiKey);
            req.Headers.Add("Accept", "audio/pcm");
            req.Content = new StringContent(payload, Encoding.UTF8, "application/json");

            try
            {
                using var response = await client.SendAsync(req, ct);
                if (!response.IsSuccessStatusCode)
                {
                    var err = await response.Content.ReadAsStringAsync(ct);
                    logger.LogWarning("ElevenLabs listening TTS {Status}: {Err}", (int)response.StatusCode, err);
                    await usageRecorder.RecordFailureAsync(
                        usageContext, UsageProviderCode, model, AiCallOutcome.ProviderError,
                        $"http_{(int)response.StatusCode}", err, (int)stopwatch.ElapsedMilliseconds, usageTrace, CancellationToken.None);
                    throw new InvalidOperationException($"ElevenLabs listening TTS failed ({(int)response.StatusCode}): {err}");
                }

                var audio = await response.Content.ReadAsByteArrayAsync(ct);
                // The call is paid whether or not the cache later accepts the audio, so it is recorded here.
                await usageRecorder.RecordSuccessAsync(
                    usageContext, UsageProviderCode, model, usage: null, (int)stopwatch.ElapsedMilliseconds,
                    usageTrace, (decimal)Math.Round(text.Length * Tunables.AiTtsCostPer1kCharsUsd.Value / 1000d, 6), CancellationToken.None);
                return audio;
            }
            catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
            {
                // No answer from the provider (connection error, or the client timed out): the call may still have been billed.
                await usageRecorder.RecordFailureAsync(
                    usageContext, UsageProviderCode, model,
                    ex is HttpRequestException ? AiCallOutcome.ProviderError : AiCallOutcome.Timeout,
                    ex is HttpRequestException ? "transport_error" : "timeout", ex.Message,
                    (int)stopwatch.ElapsedMilliseconds, usageTrace, CancellationToken.None);
                throw;
            }
        }, ct);
        return (audioBytes, called);
    }
}

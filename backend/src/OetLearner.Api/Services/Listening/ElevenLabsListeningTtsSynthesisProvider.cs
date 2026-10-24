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

        var voice = options.ElevenLabsDefaultVoiceId;
        var model = string.IsNullOrWhiteSpace(options.ElevenLabsModel) ? Tunables.ListeningElevenLabsFallbackModel.Value : options.ElevenLabsModel;
        var baseUrl = ElevenLabsApiEndpoint.NormalizeBaseUrl(options.ElevenLabsTtsBaseUrl);
        var url = $"{baseUrl}/text-to-speech/{Uri.EscapeDataString(voice)}?output_format={OutputFormat}";

        var payloadMap = new Dictionary<string, object?>
        {
            ["text"] = text,
            ["model_id"] = model,
            ["voice_settings"] = new
            {
                stability = options.ElevenLabsStability,
                similarity_boost = options.ElevenLabsSimilarityBoost,
                style = options.ElevenLabsStyle,
                use_speaker_boost = options.ElevenLabsUseSpeakerBoost,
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

        // The key is built from the options as resolved above (this provider ignores speakerHint and always uses the default voice).
        var cacheRequest = new TtsCacheRequest(
            Provider: "elevenlabs",
            VoiceId: voice,
            ModelId: model,
            OutputFormat: OutputFormat,
            VoiceSettings: FormattableString.Invariant(
                $"stability={options.ElevenLabsStability};similarity={options.ElevenLabsSimilarityBoost};style={options.ElevenLabsStyle};boost={options.ElevenLabsUseSpeakerBoost}"),
            DictionaryId: locator is null ? null : options.ElevenLabsPronunciationDictionaryId,
            DictionaryVersionId: locator is null ? null : options.ElevenLabsPronunciationDictionaryVersionId,
            Text: text,
            BytesPerSecond: SampleRateHz * 2);

        // Only a real provider call reaches this delegate: a cache hit never runs it, so a hit records no usage.
        return await audioCache.GetOrSynthesizeAsync(cacheRequest, newTake, async () =>
        {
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
    }
}

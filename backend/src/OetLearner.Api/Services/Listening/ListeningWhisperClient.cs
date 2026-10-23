using System.Net.Http.Headers;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Conversation;
using OetLearner.Api.Services.Settings;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Listening;

/// <summary>Where and how the platform's Whisper recogniser is called (endpoint, key, model).</summary>
public sealed record WhisperCredentials(string BaseUrl, string ApiKey, string Model);

/// <summary>
/// One plain-text read of a Listening audio section by the platform's Whisper recogniser, used as the independent second
/// opinion on a transcript (<see cref="ListeningScriptTranscriptionService"/>) and on a supplied script
/// (<see cref="ListeningScriptAudioAuditService"/>). The caller owns the operation lease and the usage record, so that
/// exactly one usage row exists per physical call.
/// </summary>
public interface IListeningWhisperClient
{
    /// <summary>The endpoint, key and model, or null when the platform has no Whisper credentials.</summary>
    Task<WhisperCredentials?> ResolveAsync(CancellationToken ct);

    /// <summary>
    /// One physical call: the recogniser's plain-text transcript of this audio. A refusal (rate limit, outage) throws
    /// <see cref="HttpRequestException"/> with the status. A long recording is read in pieces by
    /// <see cref="IListeningWhisperSectionReader"/>, one call (and one usage record) per piece.
    /// </summary>
    Task<string> ReadAsync(WhisperCredentials credentials, byte[] audio, MediaAsset media, CancellationToken ct);
}

public sealed class ListeningWhisperClient(
    IRuntimeSettingsProvider runtimeSettings,
    IConversationOptionsProvider conversationOptions,
    IHttpClientFactory httpClientFactory) : IListeningWhisperClient
{
    /// <summary>
    /// The credentials the platform's Whisper recogniser uses, with the same precedence as
    /// <c>WhisperConversationAsrProvider</c>: the conversation options (environment or admin) first, then the admin
    /// Speaking settings. Null when neither supplies both a key and an endpoint.
    /// </summary>
    public async Task<WhisperCredentials?> ResolveAsync(CancellationToken ct)
    {
        var options = await conversationOptions.GetAsync(ct);
        var apiKey = string.IsNullOrWhiteSpace(options.WhisperApiKey) ? null : options.WhisperApiKey.Trim();
        var baseUrl = string.IsNullOrWhiteSpace(options.WhisperBaseUrl) ? null : options.WhisperBaseUrl.Trim();
        var model = string.IsNullOrWhiteSpace(options.WhisperModel) ? null : options.WhisperModel.Trim();

        if (apiKey is null || baseUrl is null)
        {
            var admin = (await runtimeSettings.GetAsync(ct)).SpeakingWhisper;
            apiKey ??= string.IsNullOrWhiteSpace(admin.ApiKey) ? null : admin.ApiKey.Trim();
            baseUrl ??= string.IsNullOrWhiteSpace(admin.BaseUrl) ? null : admin.BaseUrl.Trim();
            model ??= string.IsNullOrWhiteSpace(admin.Model) ? null : admin.Model.Trim();
        }

        if (apiKey is null || baseUrl is null) return null;
        return new WhisperCredentials(baseUrl, apiKey, model ?? Tunables.ListeningWhisperDefaultModel.Value);
    }

    public async Task<string> ReadAsync(WhisperCredentials credentials, byte[] audio, MediaAsset media, CancellationToken ct)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(audio);
        file.Headers.ContentType = new MediaTypeHeaderValue("audio/mpeg");
        form.Add(file, "file", "audio." + SafeExtension(media.Format));
        form.Add(new StringContent(credentials.Model), "model");
        form.Add(new StringContent("en"), "language");
        form.Add(new StringContent("0"), "temperature");
        form.Add(new StringContent("text"), "response_format");

        var client = httpClientFactory.CreateClient("ConversationWhisperClient");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", credentials.ApiKey);
        using var response = await client.PostAsync($"{credentials.BaseUrl.TrimEnd('/')}/audio/transcriptions", form, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            // An HttpRequestException with the status, so a refusal (rate limit, outage) is classed as a transport error and
            // is not counted as a billed read: a second reading is mandatory, and must stay retryable.
            throw new HttpRequestException(
                $"Whisper returned {(int)response.StatusCode}: {(body.Length <= 200 ? body : body[..200])}", null, response.StatusCode);
        }

        return body.Trim();
    }

    private static string SafeExtension(string? format)
    {
        var cleaned = new string((format ?? string.Empty).Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        return cleaned.Length is > 0 and <= 5 ? cleaned : "mp3";
    }
}

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Ai;

/// <summary>
/// Everything that decides what a text-to-speech provider returns for a piece of text. Two requests with equal fields
/// get the same audio, so the audio of the first can serve the second.
/// </summary>
/// <param name="VoiceSettings">The provider's voice settings as one canonical, culture-neutral string.</param>
/// <param name="BytesPerSecond">Size of one second of the returned audio, used to tell cut-off audio from a real take.</param>
public sealed record TtsCacheRequest(
    string Provider,
    string VoiceId,
    string ModelId,
    string OutputFormat,
    string VoiceSettings,
    string? DictionaryId,
    string? DictionaryVersionId,
    string Text,
    int BytesPerSecond);

public interface ITtsContentCache
{
    /// <summary>
    /// Returns the stored audio for <paramref name="request"/>, or calls <paramref name="synthesize"/>, stores a plausible
    /// result and returns it. <paramref name="newTake"/> skips the lookup and replaces what is stored. A cache problem never
    /// fails the caller, and a failed or implausible provider answer is never stored. A hit is not a provider call.
    /// </summary>
    Task<byte[]> GetOrSynthesizeAsync(
        TtsCacheRequest request, bool newTake, Func<Task<byte[]>> synthesize, CancellationToken ct);
}

/// <summary>
/// Content-hash cache for paid text-to-speech. The lookup row lives in <c>AiResultCaches</c> (Wave A result cache); the audio
/// bytes live in <see cref="IFileStorage"/> under their own <c>tts-cache</c> root, never under conversation audio, whose
/// retention worker deletes blobs.
/// </summary>
public sealed class TtsContentCache(
    IAiResultCacheService results,
    IFileStorage storage,
    IServiceScopeFactory scopeFactory,
    ILogger<TtsContentCache> logger) : ITtsContentCache
{
    private const string BlobRoot = "tts-cache";
    private const string CacheFeature = "tts.audio"; // a label on the stored row only, not a feature policy code
    private const string CacheModule = "tts";
    private const string SchemaVersion = "tts-cache.v1";

    public async Task<byte[]> GetOrSynthesizeAsync(
        TtsCacheRequest request, bool newTake, Func<Task<byte[]>> synthesize, CancellationToken ct)
    {
        if (!IsCacheable(request)) return await synthesize();

        string key;
        try
        {
            key = BuildKey(request);
        }
        catch (ArgumentException)
        {
            // Text that is not valid Unicode cannot be normalised; the provider decides what to do with it, as before.
            return await synthesize();
        }

        string? stored = null;
        if (!newTake)
        {
            stored = await results.TryGetAsync(key, ct);
            if (stored is not null && await ReadAudioAsync(key, stored, ct) is { } cached) return cached;
        }

        var audio = await synthesize();
        // A row whose audio is gone or damaged is replaced, not left to block the new one.
        if (IsPlausible(request, audio)) await StoreAsync(key, audio, replaceStored: newTake || stored is not null);
        return audio;
    }

    private static bool IsCacheable(TtsCacheRequest request)
        => Tunables.AiTtsCacheEnabled.Value
            && Tunables.AiResultCacheEnabled.Value
            && request.Text.Length <= Tunables.AiTtsCacheMaxChars.Value
            // With a dictionary but no version the provider uses its newest version, so the same request can sound different
            // after a dictionary edit and the key could not tell.
            && !(!string.IsNullOrWhiteSpace(request.DictionaryId) && string.IsNullOrWhiteSpace(request.DictionaryVersionId));

    private string BuildKey(TtsCacheRequest request)
    {
        var fields = new[]
        {
            SchemaVersion,
            request.OutputFormat,
            request.VoiceId,
            request.VoiceSettings,
            request.DictionaryId?.Trim() ?? string.Empty,
            request.DictionaryVersionId?.Trim() ?? string.Empty,
        };
        var paramsVersion = string.Concat(fields.Select(f => f.Length.ToString(CultureInfo.InvariantCulture) + ":" + f + "|"));
        var textSha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(request.Text.Normalize(NormalizationForm.FormC))))
            .ToLowerInvariant();

        return results.BuildProviderKey(
            "tts", request.Provider, request.ModelId, paramsVersion, textSha, "platform", Tunables.AiTtsCacheEpoch.Value);
    }

    private static bool IsPlausible(TtsCacheRequest request, byte[] audio)
    {
        if (audio.Length == 0) return false;

        // Speech takes time for every letter; far less audio than that means the provider cut the take short.
        var letters = request.Text.Count(char.IsLetterOrDigit);
        if (letters == 0) return false;
        var minBytes = (long)letters * Tunables.AiTtsCacheMinMsPerLetter.Value * request.BytesPerSecond / 1000;
        return audio.Length >= minBytes;
    }

    private static string BlobKey(string cacheKey) => ContentAddressed.PublishedKey(BlobRoot, cacheKey, "pcm");

    private static string Sha(byte[] audio) => Convert.ToHexString(SHA256.HashData(audio)).ToLowerInvariant();

    private async Task<byte[]?> ReadAudioAsync(string key, string payload, CancellationToken ct)
    {
        try
        {
            var entry = JsonSerializer.Deserialize<StoredAudio>(payload);
            var blobKey = BlobKey(key);
            if (entry is null || entry.Version != SchemaVersion || !await storage.ExistsAsync(blobKey, ct)) return null;

            await using var stream = await storage.OpenReadAsync(blobKey, ct);
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, ct);
            var audio = buffer.ToArray();
            return audio.Length == entry.Bytes && Sha(audio) == entry.Sha256 ? audio : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Stored speech audio {CacheKey} could not be read; it is made again.", key);
            return null;
        }
    }

    private async Task StoreAsync(string key, byte[] audio, bool replaceStored)
    {
        try
        {
            if (replaceStored)
            {
                // The result cache keeps a row that is still live, so a new take removes the stored row first.
                await using var scope = scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
                await db.AiResultCaches.Where(e => e.CacheKey == key).ExecuteDeleteAsync(CancellationToken.None);
            }

            using var source = new MemoryStream(audio, writable: false);
            await storage.WriteAsync(BlobKey(key), source, CancellationToken.None);

            // No expiry: the retention sweep deletes expired rows but not the audio they point at, so an expiring row would
            // leave its file behind. The epoch tunable retires old audio instead.
            await results.StoreAsync(
                key,
                CacheFeature,
                CacheModule,
                JsonSerializer.Serialize(new StoredAudio(SchemaVersion, audio.Length, Sha(audio))),
                promptVersion: null,
                rulebookVersion: null,
                resourceVersion: SchemaVersion,
                ttl: null,
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Speech audio {CacheKey} could not be stored in the audio cache.", key);
        }
    }

    internal sealed record StoredAudio(string Version, long Bytes, string Sha256);
}

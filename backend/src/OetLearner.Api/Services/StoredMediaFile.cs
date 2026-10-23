using OetLearner.Api.Configuration;
using OetLearner.Api.Services.Content;

namespace OetLearner.Api.Services;

public sealed record StoredMediaFile(Stream Stream, string ContentType, long Length);

public static class MediaStoragePolicy
{
    // The three allow-lists are admin tunables (area "Storage"); their built-in defaults are today's lists, including the Video
    // Library caption tracks (WebVTT canonical; SRT accepted on upload).
    public static bool IsAllowedMediaContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType)) return false;
        var normalized = NormalizeContentType(contentType);
        return OetLearner.Api.Services.TunableConfig.Tunables.StorageAllowedMediaContentTypes.Value
            .Contains(normalized, StringComparer.OrdinalIgnoreCase);
    }

    public static bool IsAllowedMediaExtension(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return false;
        return OetLearner.Api.Services.TunableConfig.Tunables.StorageAllowedMediaExtensions.Value
            .Contains(Path.GetExtension(fileName), StringComparer.OrdinalIgnoreCase);
    }

    public static bool IsAllowedAudioContentType(string? contentType, StorageOptions options)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return true;
        }

        var normalized = NormalizeContentType(contentType);
        return OetLearner.Api.Services.TunableConfig.Tunables.StorageAllowedAudioContentTypes.Value
            .Any(x => string.Equals(x, normalized, StringComparison.OrdinalIgnoreCase));
    }

    public static string GuessContentTypeFromKey(string storageKey)
    {
        return Path.GetExtension(storageKey).ToLowerInvariant() switch
        {
            ".webm" => "audio/webm",
            ".ogg" => "audio/ogg",
            ".mp3" => "audio/mpeg",
            ".mp4" or ".m4a" => "audio/mp4",
            ".wav" => "audio/wav",
            _ => "application/octet-stream"
        };
    }

    public static string NormalizeContentType(string contentType)
        => contentType.Split(';', 2, StringSplitOptions.TrimEntries)[0].Trim();
}

public static class FileStorageMediaExtensions
{
    public static async Task<StoredMediaFile> OpenStoredMediaFileAsync(
        this IFileStorage storage,
        string storageKey,
        string? fallbackContentType,
        CancellationToken ct)
    {
        var contentType = string.IsNullOrWhiteSpace(fallbackContentType)
            ? MediaStoragePolicy.GuessContentTypeFromKey(storageKey)
            : MediaStoragePolicy.NormalizeContentType(fallbackContentType);

        try
        {
            var result = await storage.OpenReadWithMetadataAsync(storageKey, ct);
            return new StoredMediaFile(result.Stream, contentType, result.Length);
        }
        catch (FileNotFoundException)
        {
            throw ApiException.NotFound("audio_not_found", "The requested audio file was not found.");
        }
    }
}

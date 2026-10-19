using OetLearner.Api.Services.Content;

namespace OetLearner.Api.Services.Placement.Engine;

/// <summary>
/// Candidate recordings for the placement Speaking tasks, kept on the platform file storage
/// (<see cref="IFileStorage"/>: local volume or S3-compatible) under the key prefix
/// <c>placement/recordings/</c>. The file name is opaque (24 hex characters plus a validated
/// extension) and is the only thing the session state stores. IFileStorage is a singleton, so this
/// store is a singleton too and holds no per-request state.
/// </summary>
public sealed class PlacementRecordingStore : IPlacementRecordingStore
{
    private const string KeyPrefix = "placement/recordings/";
    private const int MaxFileNameLength = 128;

    private readonly IFileStorage _storage;

    public PlacementRecordingStore(IFileStorage storage)
    {
        _storage = storage;
    }

    public async Task<string> SaveAsync(byte[] bytes, string extension, CancellationToken ct)
    {
        var ext = NormalizeExtension(extension);
        if (ext == null)
        {
            throw PlacementEngineException.Invalid("Unsupported recording type");
        }
        if (bytes == null || bytes.Length == 0)
        {
            throw PlacementEngineException.Invalid("The recording is empty");
        }

        var fileName = Guid.NewGuid().ToString("N")[..24] + "." + ext;
        using var source = new MemoryStream(bytes, false);
        await _storage.WriteAsync(KeyPrefix + fileName, source, ct);
        return fileName;
    }

    public async Task<byte[]?> ReadAsync(string fileName, CancellationToken ct)
    {
        var key = KeyFor(fileName);
        if (key == null) return null;

        if (!await _storage.ExistsAsync(key, ct)) return null;

        try
        {
            await using var stream = await _storage.OpenReadAsync(key, ct);
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, ct);
            return buffer.ToArray();
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    public async Task<bool> DeleteAsync(string fileName, CancellationToken ct)
    {
        var key = KeyFor(fileName);
        if (key == null) return false;

        try
        {
            return await _storage.DeleteAsync(key, ct);
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }
    }

    /// <summary>Only webm, m4a and wav recordings are accepted; null for anything else.</summary>
    private static string? NormalizeExtension(string? extension)
    {
        if (string.IsNullOrWhiteSpace(extension)) return null;
        var ext = extension.Trim().TrimStart('.').ToLowerInvariant();
        return ext == "webm" || ext == "m4a" || ext == "wav" ? ext : null;
    }

    /// <summary>The storage key for an opaque file name, or null when the name could escape the
    /// recordings folder. Only letters, digits, dot, underscore and hyphen are allowed, so a
    /// slash, backslash, colon or a ".." sequence can never reach the storage provider.</summary>
    private static string? KeyFor(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        if (fileName.Length > MaxFileNameLength) return null;
        if (fileName[0] == '.') return null;
        if (fileName.Contains("..", StringComparison.Ordinal)) return null;

        foreach (var ch in fileName)
        {
            var allowed = (ch >= 'a' && ch <= 'z')
                || (ch >= 'A' && ch <= 'Z')
                || (ch >= '0' && ch <= '9')
                || ch == '.'
                || ch == '_'
                || ch == '-';
            if (!allowed) return null;
        }
        return KeyPrefix + fileName;
    }
}

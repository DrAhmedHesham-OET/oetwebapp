using System.Buffers;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Content;

// ═════════════════════════════════════════════════════════════════════════════
// Course Materials downloads (owner brief 23 Nov 2026).
//
// Root cause measured on production (read-only): every material file exists in storage with the
// exact recorded size and the server delivered the full byte count each time, including the
// failing Android WebView sessions. The failure was in the client's save step (whole file into
// memory, then base64 through the app bridge), plus a folder ZIP built in the browser's memory.
// Downloads are therefore now short-lived signed links the device can stream straight to disk,
// with HTTP Range / ETag for resume, and folder ZIPs prepared on the server (ZIP64 capable).
// ═════════════════════════════════════════════════════════════════════════════

public sealed record MaterialTicketPayload(string Kind, string Id, string UserId);

public enum MaterialTicketStatus { Valid, Expired, Invalid }

public sealed record MaterialTicketRead(MaterialTicketStatus Status, MaterialTicketPayload? Payload);

/// <summary>
/// Issues and reads the short-lived signed download link. The link is the credential for the byte
/// stream only; it is minted after the caller's entitlement was checked against the same visible
/// tree the learner sees, and it names exactly one file or one prepared archive.
/// </summary>
public sealed class MaterialDownloadTicketService(IDataProtectionProvider dataProtectionProvider)
{
    public const string FileKind = "f";
    public const string ArchiveKind = "a";

    private readonly ITimeLimitedDataProtector _protector =
        dataProtectionProvider.CreateProtector("Materials.Download.v1").ToTimeLimitedDataProtector();

    public (string Token, DateTimeOffset ExpiresAt) Issue(string kind, string id, string userId)
    {
        var lifetime = TimeSpan.FromMinutes(Tunables.MaterialsDownloadTicketMinutes.Value);
        var json = JsonSerializer.Serialize(new MaterialTicketPayload(kind, id, userId));
        return (_protector.Protect(json, lifetime), DateTimeOffset.UtcNow.Add(lifetime));
    }

    public MaterialTicketRead Read(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 4096)
        {
            return new MaterialTicketRead(MaterialTicketStatus.Invalid, null);
        }

        try
        {
            var json = _protector.Unprotect(token);
            var payload = JsonSerializer.Deserialize<MaterialTicketPayload>(json);
            return payload is null || string.IsNullOrWhiteSpace(payload.Id) || string.IsNullOrWhiteSpace(payload.UserId)
                ? new MaterialTicketRead(MaterialTicketStatus.Invalid, null)
                : new MaterialTicketRead(MaterialTicketStatus.Valid, payload);
        }
        catch (CryptographicException ex)
        {
            return new MaterialTicketRead(
                ex.Message.Contains("expired", StringComparison.OrdinalIgnoreCase) ? MaterialTicketStatus.Expired : MaterialTicketStatus.Invalid,
                null);
        }
        catch (JsonException)
        {
            return new MaterialTicketRead(MaterialTicketStatus.Invalid, null);
        }
    }
}

public static class MaterialArchiveStates
{
    public const string Queued = "queued";
    public const string Preparing = "preparing";
    public const string Ready = "ready";
    public const string Failed = "failed";
}

/// <summary>Where a folder ZIP is in its life. Persisted as JSON beside the ZIP, so no database change is needed.</summary>
public sealed record MaterialArchiveStatus(
    string Id,
    string OwnerUserId,
    string FolderId,
    string FolderName,
    string State,
    int TotalFiles,
    int DoneFiles,
    long TotalBytes,
    long DoneBytes,
    long ArchiveBytes,
    int SkippedFiles,
    string? ErrorCode,
    string? Error,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? ExpiresAt);

/// <summary>
/// Builds a learner's folder ZIP in the background (store-only, so media is not recompressed), writes it to
/// <see cref="IFileStorage"/> under <c>material-archives/</c>, and tracks its status. ZIP64 is written automatically
/// when the archive or an entry passes 4 GB. Finished and abandoned archives are deleted by <see cref="SweepAsync"/>.
/// </summary>
public sealed class MaterialArchiveService(
    IFileStorage storage,
    IHostApplicationLifetime lifetime,
    ILogger<MaterialArchiveService> logger)
{
    public const string Prefix = "material-archives";

    private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(3);
    private static readonly JsonSerializerOptions JsonOptions = new();

    private readonly ConcurrentDictionary<string, MaterialArchiveStatus> _live = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _orphans = new(StringComparer.Ordinal);
    private readonly object _slotGate = new();
    private int _running;

    private static string JsonKey(string id) => $"{Prefix}/{id}.json";
    private static string ZipKey(string id) => $"{Prefix}/{id}.zip";
    private static string PartKey(string id) => $"{Prefix}/{id}.zip.part";
    private static string TempJsonKey(string id) => $"{Prefix}/{id}.json.tmp";

    private sealed record ArchivePlan(
        string Id,
        string UserId,
        string FolderId,
        string FolderName,
        IReadOnlyList<MaterialAccessService.VisibleArchiveEntry> Entries,
        long TotalBytes);

    public static string ArchiveFileName(string folderName)
        => MaterialAccessService.SafeEntrySegment(folderName, "materials") + ".zip";

    /// <summary>Starts (or reuses) the ZIP for this learner and folder. Never throws for an expected refusal: it returns a failed status with a plain reason.</summary>
    public async Task<MaterialArchiveStatus> StartAsync(
        string userId,
        string folderId,
        string folderName,
        IReadOnlyList<MaterialAccessService.VisibleArchiveEntry> entries,
        CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var totalBytes = entries.Sum(e => Math.Max(0, e.File.SizeBytes));
        var id = Fingerprint(userId, folderId, entries);

        MaterialArchiveStatus Refuse(string code, string message) => new(
            id, userId, folderId, folderName, MaterialArchiveStates.Failed, entries.Count, 0, totalBytes, 0, 0, 0, code, message, now, now, null);

        if (!Tunables.MaterialsArchiveEnabled.Value)
        {
            return Refuse("archive_disabled", "Folder ZIP downloads are switched off right now. Open the folder and download its files one by one.");
        }

        if (entries.Count == 0)
        {
            return Refuse("folder_empty", "There are no files in this folder to download.");
        }

        var maxBytes = Tunables.MaterialsArchiveMaxGb.Value * 1024L * 1024L * 1024L;
        if (totalBytes > maxBytes)
        {
            return Refuse(
                "archive_too_large",
                $"This folder is {FormatBytes(totalBytes)}, which is too large to zip in one go. Open the folder and download its files one by one.");
        }

        var existing = await GetStatusAsync(id, userId, ct);
        if (existing is not null
            && (existing.State is MaterialArchiveStates.Queued or MaterialArchiveStates.Preparing
                || (existing.State == MaterialArchiveStates.Ready && await storage.ExistsAsync(ZipKey(id), ct))))
        {
            return existing;
        }

        var maxPerUser = Tunables.MaterialsArchiveMaxPerUser.Value;
        if (_live.Values.Count(s => string.Equals(s.OwnerUserId, userId, StringComparison.Ordinal)) >= maxPerUser)
        {
            return Refuse(
                "archive_busy",
                $"You already have {maxPerUser} folder ZIPs being prepared. Wait for one to finish, then start this one.");
        }

        var queued = new MaterialArchiveStatus(
            id, userId, folderId, folderName, MaterialArchiveStates.Queued,
            entries.Count, 0, totalBytes, 0, 0, 0, null, null, now, now, null);

        if (!_live.TryAdd(id, queued))
        {
            // Another request just started the same archive; join it instead of building twice.
            return _live.TryGetValue(id, out var joined) ? joined : queued;
        }

        var plan = new ArchivePlan(id, userId, folderId, folderName, entries, totalBytes);
        await PersistAsync(queued, CancellationToken.None);
        _ = Task.Run(() => BuildAsync(plan), CancellationToken.None);
        return queued;
    }

    /// <summary>The archive's status for its owner, or null when it does not exist or belongs to someone else. A ready archive past its expiry is gone.</summary>
    public async Task<MaterialArchiveStatus?> GetStatusAsync(string id, string userId, CancellationToken ct)
    {
        if (!IsSafeId(id)) return null;

        if (_live.TryGetValue(id, out var live))
        {
            return string.Equals(live.OwnerUserId, userId, StringComparison.Ordinal) ? live : null;
        }

        var stored = await ReadStoredAsync(id, ct);
        if (stored is null || !string.Equals(stored.OwnerUserId, userId, StringComparison.Ordinal)) return null;

        var now = DateTimeOffset.UtcNow;
        if (stored.State is MaterialArchiveStates.Queued or MaterialArchiveStates.Preparing && now - stored.UpdatedAt > StaleAfter)
        {
            // This process does not hold it, so it was interrupted (a restart or a deploy). Say so honestly; a new request starts it again.
            return stored with
            {
                State = MaterialArchiveStates.Failed,
                ErrorCode = "interrupted",
                Error = "Preparing this folder was interrupted. Please try again.",
            };
        }

        if (stored.State == MaterialArchiveStates.Ready && stored.ExpiresAt is { } expires && expires <= now)
        {
            return null;
        }

        return stored;
    }

    /// <summary>The ready archive's status (and so its storage key via <see cref="StorageKey"/>) when the owner may still download it.</summary>
    public async Task<MaterialArchiveStatus?> GetReadyAsync(string id, string userId, CancellationToken ct)
    {
        var status = await GetStatusAsync(id, userId, ct);
        if (status is not { State: MaterialArchiveStates.Ready }) return null;
        return await storage.ExistsAsync(ZipKey(id), ct) ? status : null;
    }

    public static string StorageKey(string id) => ZipKey(id);

    // ── Build ─────────────────────────────────────────────────────────────────

    private async Task BuildAsync(ArchivePlan plan)
    {
        var ct = lifetime.ApplicationStopping;
        var acquired = false;
        var lastPersist = DateTimeOffset.MinValue;
        var skipped = new List<string>();

        try
        {
            await AcquireSlotAsync(ct);
            acquired = true;

            var current = Update(plan.Id, s => s with { State = MaterialArchiveStates.Preparing, UpdatedAt = DateTimeOffset.UtcNow });
            await PersistAsync(current, CancellationToken.None);
            lastPersist = DateTimeOffset.UtcNow;

            if (LowOnSpace(plan.TotalBytes, out var freeBytes))
            {
                logger.LogError(
                    "Material archive {ArchiveId} refused: {Needed} needed but only {Free} free on the storage disk.",
                    plan.Id, plan.TotalBytes, freeBytes);
                await FailAsync(plan.Id, "storage_low",
                    "We cannot prepare this folder right now because the server is low on space. Please download the files one by one, or try again later.");
                return;
            }

            long doneBytes = 0;
            var doneFiles = 0;
            var buffer = ArrayPool<byte>.Shared.Rent(256 * 1024);
            try
            {
                await using (var output = await storage.OpenWriteAsync(PartKey(plan.Id), ct))
                {
                    using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
                    {
                        foreach (var entry in plan.Entries)
                        {
                            ct.ThrowIfCancellationRequested();

                            FileStorageReadResult source;
                            try
                            {
                                if (string.IsNullOrWhiteSpace(entry.File.StoragePath)) throw new FileNotFoundException(entry.RelativePath);
                                source = await storage.OpenReadWithMetadataAsync(entry.File.StoragePath, ct);
                            }
                            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                            {
                                logger.LogError("Material archive {ArchiveId}: file {FileId} ({Path}) is missing from storage.", plan.Id, entry.File.FileId, entry.RelativePath);
                                skipped.Add(entry.RelativePath);
                                continue;
                            }

                            await using (source.Stream)
                            {
                                var zipEntry = zip.CreateEntry(entry.RelativePath, CompressionLevel.NoCompression);
                                await using var zipStream = zipEntry.Open();
                                int read;
                                while ((read = await source.Stream.ReadAsync(buffer.AsMemory(), ct)) > 0)
                                {
                                    await zipStream.WriteAsync(buffer.AsMemory(0, read), ct);
                                    doneBytes += read;
                                    if (DateTimeOffset.UtcNow - lastPersist > TimeSpan.FromSeconds(2))
                                    {
                                        var progress = Update(plan.Id, s => s with { DoneBytes = doneBytes, UpdatedAt = DateTimeOffset.UtcNow });
                                        if (DateTimeOffset.UtcNow - lastPersist > TimeSpan.FromSeconds(10))
                                        {
                                            await PersistAsync(progress, CancellationToken.None);
                                            lastPersist = DateTimeOffset.UtcNow;
                                        }
                                    }
                                }
                            }

                            doneFiles++;
                            Update(plan.Id, s => s with { DoneFiles = doneFiles, DoneBytes = doneBytes, UpdatedAt = DateTimeOffset.UtcNow });
                        }

                        if (skipped.Count > 0)
                        {
                            var note = zip.CreateEntry("_FILES-NOT-INCLUDED.txt", CompressionLevel.NoCompression);
                            await using var noteStream = note.Open();
                            var text = "These files could not be read from the server when this ZIP was prepared and are not in it.\r\n"
                                       + "Please tell support so they can be restored.\r\n\r\n"
                                       + string.Join("\r\n", skipped.Select(path => "- " + path));
                            await noteStream.WriteAsync(Encoding.UTF8.GetBytes(text), ct);
                        }
                    }

                    await output.FlushAsync(ct);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            await storage.MoveAsync(PartKey(plan.Id), ZipKey(plan.Id), overwrite: true, CancellationToken.None);
            var length = await storage.LengthAsync(ZipKey(plan.Id), CancellationToken.None);
            var finishedAt = DateTimeOffset.UtcNow;
            var ready = Update(plan.Id, s => s with
            {
                State = MaterialArchiveStates.Ready,
                DoneFiles = doneFiles,
                DoneBytes = doneBytes,
                ArchiveBytes = length,
                SkippedFiles = skipped.Count,
                UpdatedAt = finishedAt,
                ExpiresAt = finishedAt.AddHours(Tunables.MaterialsArchiveRetentionHours.Value),
            });
            // Only drop the in-memory copy once the stored copy says "ready"; otherwise this process keeps answering for it.
            if (await PersistAsync(ready, CancellationToken.None))
            {
                _live.TryRemove(plan.Id, out _);
            }
        }
        catch (OperationCanceledException)
        {
            await FailAsync(plan.Id, "interrupted", "Preparing this folder was interrupted. Please try again.");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Material archive {ArchiveId} failed to build.", plan.Id);
            var diskFull = ex is IOException io
                           && ((io.HResult & 0xFFFF) == 112 || io.Message.Contains("No space left", StringComparison.OrdinalIgnoreCase));
            await FailAsync(
                plan.Id,
                diskFull ? "storage_low" : "build_failed",
                diskFull
                    ? "We cannot prepare this folder right now because the server is low on space. Please download the files one by one, or try again later."
                    : "We could not prepare this folder. Please try again, or download the files one by one.");
        }
        finally
        {
            if (acquired) ReleaseSlot();
        }
    }

    private MaterialArchiveStatus Update(string id, Func<MaterialArchiveStatus, MaterialArchiveStatus> change)
        => _live.AddOrUpdate(id, _ => throw new InvalidOperationException("Archive is not in progress."), (_, s) => change(s));

    private async Task FailAsync(string id, string code, string message)
    {
        try
        {
            var failed = _live.TryGetValue(id, out var current)
                ? current with { State = MaterialArchiveStates.Failed, ErrorCode = code, Error = message, UpdatedAt = DateTimeOffset.UtcNow }
                : null;
            if (failed is not null) await PersistAsync(failed, CancellationToken.None);
            await storage.DeleteAsync(PartKey(id), CancellationToken.None);
            await storage.DeleteAsync(ZipKey(id), CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Material archive {ArchiveId}: clean-up after a failure also failed.", id);
        }
        finally
        {
            _live.TryRemove(id, out _);
        }
    }

    private async Task AcquireSlotAsync(CancellationToken ct)
    {
        while (true)
        {
            lock (_slotGate)
            {
                if (_running < Tunables.MaterialsArchiveMaxParallel.Value)
                {
                    _running++;
                    return;
                }
            }

            await Task.Delay(TimeSpan.FromSeconds(1), ct);
        }
    }

    private void ReleaseSlot()
    {
        lock (_slotGate)
        {
            _running = Math.Max(0, _running - 1);
        }
    }

    private bool LowOnSpace(long needed, out long freeBytes)
    {
        freeBytes = long.MaxValue;
        var reserve = Tunables.MaterialsArchiveMinFreeGb.Value * 1024L * 1024L * 1024L;
        try
        {
            var path = storage.TryResolveLocalPath($"{Prefix}/probe");
            var directory = path is null ? null : Path.GetDirectoryName(path);
            if (directory is null) return false; // remote storage: not our disk to measure.
            freeBytes = new DriveInfo(directory).AvailableFreeSpace;
            return freeBytes < needed + reserve;
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Could not measure free storage space; skipping the check.");
            return false;
        }
    }

    // ── Persistence ───────────────────────────────────────────────────────────

    private async Task<bool> PersistAsync(MaterialArchiveStatus status, CancellationToken ct)
    {
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(status, JsonOptions);
            await using var buffer = new MemoryStream(bytes);
            await storage.WriteAsync(TempJsonKey(status.Id), buffer, ct);
            await storage.MoveAsync(TempJsonKey(status.Id), JsonKey(status.Id), overwrite: true, ct);
            return true;
        }
        catch (Exception ex)
        {
            // A missed progress write must never break a build; the live copy in memory stays authoritative.
            logger.LogWarning(ex, "Could not save status for material archive {ArchiveId}.", status.Id);
            return false;
        }
    }

    private async Task<MaterialArchiveStatus?> ReadStoredAsync(string id, CancellationToken ct)
    {
        try
        {
            if (!await storage.ExistsAsync(JsonKey(id), ct)) return null;
            await using var stream = await storage.OpenReadAsync(JsonKey(id), ct);
            return await JsonSerializer.DeserializeAsync<MaterialArchiveStatus>(stream, JsonOptions, ct);
        }
        catch (Exception ex) when (ex is JsonException or IOException or FileNotFoundException)
        {
            return null;
        }
    }

    // ── Clean-up ──────────────────────────────────────────────────────────────

    /// <summary>Deletes expired ZIPs, ZIPs whose build died, and orphaned parts. Safe to run in every process.</summary>
    public async Task SweepAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;

        // A terminal entry this process kept only because its status could not be saved: drop it once it is long past use.
        foreach (var pair in _live)
        {
            if (pair.Value.State is MaterialArchiveStates.Ready or MaterialArchiveStates.Failed && now - pair.Value.UpdatedAt > TimeSpan.FromHours(1))
            {
                _live.TryRemove(pair.Key, out _);
            }
        }

        var keys = new List<string>();
        await foreach (var key in storage.ListKeysAsync(Prefix, ct))
        {
            keys.Add(key);
        }

        var ids = keys
            .Select(key => Path.GetFileName(key))
            .Select(name => name.Split('.', 2)[0])
            .Where(IsSafeId)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var removed = 0;
        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            if (_live.ContainsKey(id)) continue;

            var status = await ReadStoredAsync(id, ct);
            if (status is null)
            {
                // No status file, or one that could not be read right now (another process may be writing it). Never delete on a
                // single bad read: only objects that stay status-less for an hour are orphans.
                var firstSeen = _orphans.GetOrAdd(id, now);
                if (now - firstSeen < TimeSpan.FromHours(1)) continue;
            }
            else
            {
                _orphans.TryRemove(id, out _);
            }

            var remove = status is null
                         || (status.State == MaterialArchiveStates.Ready && status.ExpiresAt is { } expires && expires <= now)
                         || (status.State is MaterialArchiveStates.Queued or MaterialArchiveStates.Preparing && now - status.UpdatedAt > TimeSpan.FromMinutes(10))
                         || (status.State == MaterialArchiveStates.Failed && now - status.UpdatedAt > TimeSpan.FromHours(1));
            if (!remove) continue;

            await storage.DeleteAsync(ZipKey(id), ct);
            await storage.DeleteAsync(PartKey(id), ct);
            await storage.DeleteAsync(TempJsonKey(id), ct);
            await storage.DeleteAsync(JsonKey(id), ct);
            _orphans.TryRemove(id, out _);
            removed++;
        }

        if (removed > 0)
        {
            logger.LogInformation("Material archive clean-up removed {Count} expired or abandoned archive(s).", removed);
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static bool IsSafeId(string id)
        => id.Length == 32 && id.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    /// <summary>The archive id: the same learner, folder and file list always give the same id, and any change gives a new one.</summary>
    public static string Fingerprint(string userId, string folderId, IReadOnlyList<MaterialAccessService.VisibleArchiveEntry> entries)
    {
        var sb = new StringBuilder();
        sb.Append(userId).Append('|').Append(folderId);
        foreach (var entry in entries)
        {
            sb.Append('\n').Append(entry.RelativePath).Append('|').Append(entry.File.MediaAssetId)
                .Append('|').Append(entry.File.SizeBytes).Append('|').Append(entry.File.Sha256);
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()))).ToLowerInvariant()[..32];
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024L * 1024) return $"{bytes / 1024.0:0} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024):0.0} MB";
        return $"{bytes / (1024.0 * 1024 * 1024):0.00} GB";
    }
}

/// <summary>Deletes expired folder ZIPs and abandoned parts every 20 minutes.</summary>
public sealed class MaterialArchiveCleanupWorker(MaterialArchiveService archives, ILogger<MaterialArchiveCleanupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await archives.SweepAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Material archive clean-up failed; it will retry on the next pass.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromMinutes(20), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}

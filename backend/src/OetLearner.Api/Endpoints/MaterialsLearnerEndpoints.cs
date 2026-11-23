using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Learner-facing endpoints for the Materials library: the candidate's pruned visible tree, plus downloads
/// (owner brief 23 Nov 2026). A download is a short-lived signed link minted after the entitlement check, streamed
/// with HTTP Range and an ETag so a device can save straight to disk and resume; a folder is prepared as a ZIP on the
/// server first, so "preparing" and "transferring" are separate, observable states.
/// </summary>
public static class MaterialsLearnerEndpoints
{
    public static IEndpointRouteBuilder MapMaterialsLearnerEndpoints(this IEndpointRouteBuilder app)
    {
        var learner = app.MapGroup("/v1/materials")
            .RequireAuthorization("LearnerOnly")
            .RequireRateLimiting("PerUser");

        learner.MapGet("", async (
            HttpContext http,
            MaterialAccessService access,
            CancellationToken ct) =>
        {
            var tree = await access.GetVisibleTreeAsync(http.User, ct);
            return Results.Ok(new { folders = tree });
        });

        learner.MapPost("/files/{fileId}/download-ticket", HandleFileTicketAsync);
        learner.MapPost("/folders/{folderId}/archive", HandleArchiveStartAsync);
        learner.MapGet("/archives/{archiveId}", HandleArchiveStatusAsync);

        // The signed ticket in the path is the credential, so a browser or the operating system's download manager can fetch
        // it without an Authorization header. It is rate limited per address like every other anonymous route.
        app.MapMethods("/v1/materials/downloads/{ticket}", new[] { "GET", "HEAD" }, HandleDownloadAsync)
            .AllowAnonymous()
            .RequireRateLimiting("PerUser");

        return app;
    }

    // ── Single file ───────────────────────────────────────────────────────────

    private static async Task<IResult> HandleFileTicketAsync(
        string fileId,
        HttpContext http,
        MaterialAccessService access,
        MaterialDownloadTicketService tickets,
        IFileStorage storage,
        PlatformLinkService links,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

        var file = await access.GetVisibleFileAsync(http.User, fileId, ct);
        if (file is null)
        {
            return Failure(StatusCodes.Status404NotFound, "material_not_available",
                "This file is not included in your plan, or it has been removed. Refresh the page and try again.");
        }

        long length;
        try
        {
            if (string.IsNullOrWhiteSpace(file.StoragePath) || !await storage.ExistsAsync(file.StoragePath, ct))
            {
                throw new FileNotFoundException(file.StoragePath);
            }

            length = await storage.LengthAsync(file.StoragePath, ct);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            loggerFactory.CreateLogger("MaterialsDownloads").LogError(
                "Materials file {FileId} ({Title}) has no readable stored object at '{Path}'.", file.FileId, file.Title, file.StoragePath);
            return Failure(StatusCodes.Status404NotFound, "file_unavailable",
                "This file is temporarily unavailable on our server. Please try again later or contact support.");
        }

        var (token, expires) = tickets.Issue(MaterialDownloadTicketService.FileKind, file.FileId, userId);
        return Results.Ok(TicketResponse(
            token,
            expires,
            MaterialAccessService.BuildDownloadFileName(file.Title, file.OriginalFilename, file.Format),
            string.IsNullOrWhiteSpace(file.MimeType) ? "application/octet-stream" : file.MimeType!,
            length,
            // Same inputs as the download response's ETag (recorded size), so If-Range on a resume always matches.
            FileEtag(file.Sha256, file.MediaAssetId, file.SizeBytes),
            links));
    }

    // ── Folder archive ────────────────────────────────────────────────────────

    private static async Task<IResult> HandleArchiveStartAsync(
        string folderId,
        HttpContext http,
        MaterialAccessService access,
        MaterialArchiveService archives,
        MaterialDownloadTicketService tickets,
        PlatformLinkService links,
        CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

        var folder = await access.GetVisibleFolderEntriesAsync(http.User, folderId, ct);
        if (folder is null)
        {
            return Failure(StatusCodes.Status404NotFound, "material_not_available",
                "This folder is not included in your plan, or it has been removed. Refresh the page and try again.");
        }

        var status = await archives.StartAsync(userId, folderId, folder.Value.FolderName, folder.Value.Entries, ct);
        return Results.Ok(ArchiveResponse(status, tickets, links, userId));
    }

    private static async Task<IResult> HandleArchiveStatusAsync(
        string archiveId,
        HttpContext http,
        MaterialAccessService access,
        MaterialArchiveService archives,
        MaterialDownloadTicketService tickets,
        PlatformLinkService links,
        CancellationToken ct)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

        var status = await archives.GetStatusAsync(archiveId, userId, ct);
        if (status is null)
        {
            return Failure(StatusCodes.Status404NotFound, "archive_not_found",
                "This folder download has expired. Start it again.");
        }

        if (status.State == MaterialArchiveStates.Ready)
        {
            // A ready ZIP is only handed out again while the learner still has exactly what it holds: a plan that ended, a
            // revoked folder or an unpublished file stops new links at once instead of at the end of the retention window.
            var folder = await access.GetVisibleFolderEntriesAsync(http.User, status.FolderId, ct);
            if (folder is null
                || !string.Equals(MaterialArchiveService.Fingerprint(userId, status.FolderId, folder.Value.Entries), status.Id, StringComparison.Ordinal))
            {
                return Failure(StatusCodes.Status404NotFound, "archive_not_found",
                    "This folder download is no longer available. Start it again.");
            }
        }

        return Results.Ok(ArchiveResponse(status, tickets, links, userId));
    }

    // ── The byte stream ───────────────────────────────────────────────────────

    private static async Task<IResult> HandleDownloadAsync(
        string ticket,
        HttpContext http,
        MaterialDownloadTicketService tickets,
        MaterialArchiveService archives,
        LearnerDbContext db,
        IFileStorage storage,
        PlatformLinkService links,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        var read = tickets.Read(ticket);
        if (read.Status != MaterialTicketStatus.Valid || read.Payload is null)
        {
            return DownloadFailure(http, links,
                read.Status == MaterialTicketStatus.Expired ? StatusCodes.Status410Gone : StatusCodes.Status403Forbidden,
                read.Status == MaterialTicketStatus.Expired ? "ticket_expired" : "ticket_invalid",
                read.Status == MaterialTicketStatus.Expired
                    ? "This download link has expired. Go back to Course Materials and start the download again."
                    : "This download link is not valid. Go back to Course Materials and start the download again.");
        }

        var payload = read.Payload;
        string storageKey;
        string contentType;
        string fileName;
        string etag;
        DateTimeOffset? lastModified;

        if (payload.Kind == MaterialDownloadTicketService.FileKind)
        {
            var file = await db.MaterialFiles.AsNoTracking()
                .Include(f => f.MediaAsset)
                .FirstOrDefaultAsync(f => f.Id == payload.Id && f.Status == ContentStatus.Published, ct);
            var media = file?.MediaAsset;
            if (file is null || media is null || media.Status != MediaAssetStatus.Ready || string.IsNullOrWhiteSpace(media.StoragePath))
            {
                return DownloadFailure(http, links, StatusCodes.Status404NotFound, "file_unavailable",
                    "This file is no longer available. Go back to Course Materials and refresh the page.");
            }

            storageKey = media.StoragePath;
            contentType = string.IsNullOrWhiteSpace(media.MimeType) ? "application/octet-stream" : media.MimeType;
            fileName = MaterialAccessService.BuildDownloadFileName(file.Title, media.OriginalFilename, media.Format);
            etag = FileEtag(media.Sha256, media.Id, media.SizeBytes);
            lastModified = media.UploadedAt;
        }
        else if (payload.Kind == MaterialDownloadTicketService.ArchiveKind)
        {
            var archive = await archives.GetReadyAsync(payload.Id, payload.UserId, ct);
            if (archive is null)
            {
                return DownloadFailure(http, links, StatusCodes.Status404NotFound, "archive_not_found",
                    "This folder download has expired. Go back to Course Materials and start it again.");
            }

            storageKey = MaterialArchiveService.StorageKey(archive.Id);
            contentType = "application/zip";
            fileName = MaterialArchiveService.ArchiveFileName(archive.FolderName);
            etag = ArchiveEtag(archive);
            lastModified = archive.UpdatedAt;
        }
        else
        {
            return DownloadFailure(http, links, StatusCodes.Status403Forbidden, "ticket_invalid",
                "This download link is not valid. Go back to Course Materials and start the download again.");
        }

        FileStorageReadResult source;
        try
        {
            source = await storage.OpenReadWithMetadataAsync(storageKey, ct);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            loggerFactory.CreateLogger("MaterialsDownloads").LogError("Materials download: stored object '{Key}' is missing.", storageKey);
            return DownloadFailure(http, links, StatusCodes.Status404NotFound, "file_unavailable",
                "This file is temporarily unavailable on our server. Please try again later or contact support.");
        }

        http.Response.Headers.CacheControl = "private, max-age=0, must-revalidate";
        http.Response.Headers["X-Content-Type-Options"] = "nosniff";
        if (!source.Stream.CanSeek)
        {
            // Remote storage streams cannot be repositioned: say so instead of promising a resume that would fail.
            http.Response.Headers["Accept-Ranges"] = "none";
            http.Response.ContentLength = source.Length;
        }

        return Results.Stream(
            source.Stream,
            contentType,
            fileName,
            lastModified,
            new EntityTagHeaderValue(etag),
            enableRangeProcessing: source.Stream.CanSeek);
    }

    // ── Shapes ────────────────────────────────────────────────────────────────

    // A rebuilt ZIP with the same id is different bytes, so the ETag carries the moment the (frozen) ready status was written.
    private static string ArchiveEtag(MaterialArchiveStatus s) => $"\"a-{s.Id}-{s.UpdatedAt.UtcTicks}\"";

    private static string FileEtag(string? sha256, string mediaAssetId, long length)
        => $"\"{(string.IsNullOrWhiteSpace(sha256) ? mediaAssetId : sha256)}-{length}\"";

    private static object TicketResponse(
        string token,
        DateTimeOffset expiresAt,
        string fileName,
        string contentType,
        long sizeBytes,
        string etag,
        PlatformLinkService links)
    {
        var path = $"/v1/materials/downloads/{token}";
        return new
        {
            ticket = token,
            expiresAt,
            fileName,
            contentType,
            sizeBytes,
            etag,
            // Relative path for the app's own (same-origin) request, absolute address for the browser's or phone's download manager.
            url = path,
            directUrl = links.BuildApiUrl(path),
            resumable = true,
            inPageMaxBytes = Tunables.MaterialsInPageMaxMb.Value * 1024L * 1024L,
        };
    }

    private static object ArchiveResponse(MaterialArchiveStatus s, MaterialDownloadTicketService tickets, PlatformLinkService links, string userId)
    {
        object? download = null;
        if (s.State == MaterialArchiveStates.Ready)
        {
            var (token, expires) = tickets.Issue(MaterialDownloadTicketService.ArchiveKind, s.Id, userId);
            download = TicketResponse(token, expires, MaterialArchiveService.ArchiveFileName(s.FolderName), "application/zip", s.ArchiveBytes, ArchiveEtag(s), links);
        }

        return new
        {
            archiveId = s.Id,
            state = s.State,
            folderName = s.FolderName,
            totalFiles = s.TotalFiles,
            doneFiles = s.DoneFiles,
            totalBytes = s.TotalBytes,
            doneBytes = s.DoneBytes,
            archiveBytes = s.ArchiveBytes,
            skippedFiles = s.SkippedFiles,
            errorCode = s.ErrorCode,
            error = s.Error,
            expiresAt = s.ExpiresAt,
            download,
        };
    }

    private static IResult Failure(int status, string code, string message)
        => Results.Json(new { code, message, retryable = false }, statusCode: status);

    /// <summary>
    /// A browser that was sent straight to the link (the browser's own download manager) gets the page it came from with a
    /// plain reason, instead of a raw JSON error replacing the app. The app's own requests and phone downloads get JSON.
    /// </summary>
    private static IResult DownloadFailure(HttpContext http, PlatformLinkService links, int status, string code, string message)
    {
        var mode = http.Request.Headers["Sec-Fetch-Mode"].ToString();
        if (string.Equals(mode, "navigate", StringComparison.OrdinalIgnoreCase))
        {
            return Results.Redirect(links.BuildWebUrl($"/materials?downloadError={Uri.EscapeDataString(code)}"));
        }

        return Failure(status, code, message);
    }
}

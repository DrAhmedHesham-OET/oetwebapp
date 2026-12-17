using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Security;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Endpoints;

public static class MediaEndpoints
{
    private static long MaxMediaUploadBytes => OetLearner.Api.Services.TunableConfig.Tunables.ContentLeftMediaUploadMaxMb.Value * 1024L * 1024L;

    public static IEndpointRouteBuilder MapMediaEndpoints(this IEndpointRouteBuilder app)
    {
        var media = app.MapGroup("/v1/media")
            .RequireAuthorization()
            .RequireRateLimiting("PerUser");

        media.MapPost("/upload", HandleUploadAsync)
            .DisableAntiforgery()
            .RequireRateLimiting("PerUserWrite");

        media.MapGet("/{id}", HandleGetByIdAsync);
        media.MapGet("/{id}/content", HandleDownloadAsync);
        media.MapDelete("/{id}", HandleDeleteAsync).RequireRateLimiting("PerUserWrite");
        media.MapGet("", HandleListAsync);

        return app;
    }

    private static async Task<IResult> HandleUploadAsync(
        HttpContext http,
        IFormFile file,
        LearnerDbContext db,
        IFileStorage storage,
        IUploadContentValidator validator,
        IUploadScanner scanner,
        CancellationToken ct)
    {
        var userId = http.MediaUserId();

        if (file is null || file.Length == 0)
            return Results.BadRequest(new { code = "file_required", message = "A file is required." });

        if (file.Length > MaxMediaUploadBytes)
            return Results.BadRequest(new { code = "file_too_large", message = "File must be 10 MB or smaller." });

        if (!MediaStoragePolicy.IsAllowedMediaContentType(file.ContentType))
            return Results.BadRequest(new { code = "invalid_file_type", message = "Allowed types: jpg, png, gif, webp, pdf, mp3, m4a, wav, ogg, webm." });

        var originalFileName = Path.GetFileName(file.FileName ?? "upload");
        if (!MediaStoragePolicy.IsAllowedMediaExtension(originalFileName))
            return Results.BadRequest(new { code = "invalid_file_extension", message = "Allowed extensions: .jpg, .jpeg, .png, .gif, .webp, .pdf, .mp3, .m4a, .wav, .ogg, .webm." });

        await using var buffer = new MemoryStream((int)Math.Min(file.Length, MaxMediaUploadBytes));
        await file.CopyToAsync(buffer, ct);
        buffer.Position = 0;

        var validation = await validator.ValidateAsync(buffer, Path.GetExtension(originalFileName), ct);
        if (!validation.Accepted
            || string.IsNullOrWhiteSpace(validation.DetectedMime)
            || string.IsNullOrWhiteSpace(validation.DetectedExtension)
            || !MediaStoragePolicy.IsAllowedMediaContentType(validation.DetectedMime))
        {
            return Results.BadRequest(new
            {
                code = "invalid_file_content",
                message = validation.Reason ?? "The uploaded file content does not match an allowed media type.",
            });
        }

        buffer.Position = 0;
        var scanResult = await scanner.ScanAsync(buffer, originalFileName, ct);
        if (!scanResult.clean)
        {
            return Results.BadRequest(new
            {
                code = "file_failed_security_scan",
                message = "The uploaded file failed security scanning.",
            });
        }

        var id = Guid.NewGuid().ToString("N");
        var extension = $".{validation.DetectedExtension!.TrimStart('.').ToLowerInvariant()}";
        var storageKey = $"media/{id}{extension}";
        var normalizedContentType = validation.DetectedMime!;

        buffer.Position = 0;
        var sizeBytes = await storage.WriteAsync(storageKey, buffer, ct);

        var format = extension.TrimStart('.').ToLowerInvariant();
        if (format == "jpeg") format = "jpg";

        var asset = new MediaAsset
        {
            Id = id,
            OriginalFilename = originalFileName,
            MimeType = normalizedContentType,
            Format = format,
            SizeBytes = sizeBytes,
            StoragePath = storageKey,
            Status = MediaAssetStatus.Ready,
            MediaKind = DeriveMediaKind(normalizedContentType),
            UploadedBy = userId,
            UploadedAt = DateTimeOffset.UtcNow,
        };

        db.MediaAssets.Add(asset);
        await db.SaveChangesAsync(ct);

        return Results.Ok(new
        {
            asset.Id,
            asset.OriginalFilename,
            asset.MimeType,
            asset.Format,
            asset.SizeBytes,
            asset.Status,
            asset.UploadedBy,
            asset.UploadedAt,
            Url = $"/v1/media/{asset.Id}/content",
        });
    }

    /// <summary>True for a Writing task's stimulus (case-note) PDF, or a Writing paper's case-notes / question-paper file.</summary>
    private static async Task<bool> IsWritingCaseNoteAssetAsync(LearnerDbContext db, string mediaAssetId, CancellationToken ct)
        => await db.WritingScenarios.AsNoTracking().AnyAsync(s => s.StimulusPdfMediaAssetId == mediaAssetId, ct)
           || await db.ContentPaperAssets.AsNoTracking().AnyAsync(a => a.MediaAssetId == mediaAssetId
                && a.Paper != null
                && a.Paper.SubtestCode == "writing"
                && (a.Role == PaperAssetRole.CaseNotes || a.Role == PaperAssetRole.QuestionPaper), ct);

    private static string DeriveMediaKind(string mimeType)
    {
        if (mimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) return "image";
        if (mimeType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase)) return "audio";
        if (string.Equals(mimeType, "application/pdf", StringComparison.OrdinalIgnoreCase)) return "document";
        return "file";
    }

    private static async Task<IResult> HandleGetByIdAsync(
        string id,
        HttpContext http,
        LearnerDbContext db,
        MediaAssetAccessService access,
        CancellationToken ct)
    {
        var asset = await db.MediaAssets.FindAsync([id], ct);
        if (asset is null)
            return Results.NotFound(new { code = "media_not_found", message = "Media asset not found." });
        if (!await access.CanAccessAsync(http.User, asset, ct))
            return Results.NotFound(new { code = "media_not_found", message = "Media asset not found." });

        return Results.Ok(new
        {
            asset.Id,
            asset.OriginalFilename,
            asset.MimeType,
            asset.Format,
            asset.SizeBytes,
            asset.Status,
            asset.UploadedBy,
            asset.UploadedAt,
            asset.ProcessedAt,
            Url = $"/v1/media/{asset.Id}/content",
        });
    }

    private static async Task<IResult> HandleDeleteAsync(
        string id,
        HttpContext http,
        LearnerDbContext db,
        IFileStorage storage,
        CancellationToken ct)
    {
        var userId = http.MediaUserId();
        var role = http.User.FindFirstValue(ClaimTypes.Role) ?? "";

        var asset = await db.MediaAssets.FindAsync([id], ct);
        if (asset is null)
            return Results.NotFound(new { code = "media_not_found", message = "Media asset not found." });

        var isContentAdmin = string.Equals(role, ApplicationUserRoles.Admin, StringComparison.OrdinalIgnoreCase)
            && AdminPermissionEvaluator.HasAny(
                http.User.FindFirstValue(AuthTokenService.AdminPermissionsClaimType),
                AdminPermissions.ContentWrite, AdminPermissions.SystemAdmin);
        var isOwner = string.Equals(asset.UploadedBy, userId, StringComparison.OrdinalIgnoreCase);
        if (!isContentAdmin && !isOwner)
            return Results.Json(new { code = "forbidden", message = "You can only delete your own media." }, statusCode: StatusCodes.Status403Forbidden);

        var isInUse = await db.ContentPaperAssets.AnyAsync(link => link.MediaAssetId == asset.Id, ct)
            || await db.WritingAttemptAssets.AnyAsync(link => link.MediaAssetId == asset.Id, ct)
            || await db.ReviewVoiceNotes.AnyAsync(note => note.MediaAssetId == asset.Id, ct)
            || await db.RulebookVersions.AnyAsync(rulebook => rulebook.ReferencePdfAssetId == asset.Id, ct)
            || await db.ResultTemplateAssets.AnyAsync(template => template.MediaAssetId == asset.Id, ct)
            || await db.SpeakingSharedResources.AnyAsync(resource => resource.MediaAssetId == asset.Id, ct)
            || await db.MaterialFiles.AnyAsync(f => f.MediaAssetId == asset.Id, ct)
            || await db.WritingScenarios.AnyAsync(s => s.StimulusPdfMediaAssetId == asset.Id, ct)
            || await db.WritingScenarios.AnyAsync(s => s.AnswerSheetPdfMediaAssetId == asset.Id, ct);
        if (isInUse)
        {
            return Results.Json(
                new { code = "media_in_use", message = "This media file is attached to learner content or review records and cannot be deleted." },
                statusCode: StatusCodes.Status409Conflict);
        }

        var storagePath = asset.StoragePath;
        db.MediaAssets.Remove(asset);
        await db.SaveChangesAsync(ct);
        await storage.DeleteAsync(storagePath, ct);

        return Results.Ok(new { deleted = true, id = asset.Id });
    }

    private static async Task<IResult> HandleListAsync(
        HttpContext http,
        LearnerDbContext db,
        CancellationToken ct,
        int? page,
        int? pageSize)
    {
        var userId = http.MediaUserId();
        var effectivePage = Math.Max(1, page ?? 1);
        var effectivePageSize = Math.Clamp(pageSize ?? 20, 1, 100);

        var query = db.MediaAssets
            .Where(m => m.UploadedBy == userId)
            .OrderByDescending(m => m.UploadedAt);

        var total = await query.CountAsync(ct);
        var items = await query
            .Skip((effectivePage - 1) * effectivePageSize)
            .Take(effectivePageSize)
            .Select(m => new
            {
                m.Id,
                m.OriginalFilename,
                m.MimeType,
                m.Format,
                m.SizeBytes,
                m.Status,
                m.UploadedAt,
                Url = $"/v1/media/{m.Id}/content",
            })
            .ToListAsync(ct);

        return Results.Ok(new { items, total, page = effectivePage, pageSize = effectivePageSize });
    }

    /// <summary>
    /// Stream a media asset to the client. Authenticated; authorised by the
    /// containing <see cref="ContentPaper"/>'s status (published) and the
    /// caller's profession scope. Uses <see cref="IFileStorage"/> so S3/R2
    /// swaps later are a DI-only change.
    /// </summary>
    private static async Task<IResult> HandleDownloadAsync(
        string id,
        HttpContext http,
        LearnerDbContext db,
        OetLearner.Api.Services.Content.IFileStorage storage,
        MediaAssetAccessService access,
        IWritingCaseNotePdfService caseNotePdfs,
        CancellationToken ct)
    {
        var media = await db.MediaAssets.AsNoTracking().FirstOrDefaultAsync(m => m.Id == id, ct);
        if (media is null) return Results.NotFound();
        if (media.Status != MediaAssetStatus.Ready) return Results.NotFound();
        if (string.IsNullOrWhiteSpace(media.StoragePath)) return Results.NotFound();
        if (!await access.CanAccessAsync(http.User, media, ct)) return Results.NotFound();

        // P0 (owner Final Fix Pack, 17 Oct 2026): a Writing case-note PDF never reaches a candidate (or tutor) with a model
        // answer / sample letter page in it. Admins keep the stored original so they can see and repair it.
        var isAdmin = string.Equals(http.User.FindFirstValue(ClaimTypes.Role), ApplicationUserRoles.Admin, StringComparison.OrdinalIgnoreCase);
        if (!isAdmin
            && string.Equals(media.MimeType, "application/pdf", StringComparison.OrdinalIgnoreCase)
            && await IsWritingCaseNoteAssetAsync(db, id, ct))
        {
            WritingCaseNotePdfScan scan;
            try
            {
                scan = await caseNotePdfs.GetScanAsync(media.Id, media.StoragePath, storage, ct);
            }
            catch (FileNotFoundException)
            {
                return Results.NotFound();
            }

            if (scan.WithholdsOriginal)
            {
                if (scan.CandidatePdf is null)
                {
                    return Results.Json(
                        new { code = "writing_task_incomplete", message = "This writing task is being updated and cannot be opened yet. You have not been charged. Please choose another task." },
                        statusCode: StatusCodes.Status409Conflict);
                }

                http.Response.Headers.CacheControl = "private, no-store";
                http.Response.Headers.Vary = "Authorization";
                http.Response.Headers["X-Content-Type-Options"] = "nosniff";
                return Results.File(scan.CandidatePdf, media.MimeType, media.OriginalFilename);
            }
        }

        // Scored Listening audio stays a server-controlled playback asset: the
        // learner transport fetches the protected bytes into an in-memory blob and
        // the strict player enforces one-way playback. Resumable byte ranges are
        // transport-level recovery for an interrupted download, not a seek grant;
        // the client never points an <audio> element at this authenticated URL.
        var isPublishedListeningAudio = await db.ContentPaperAssets
            .AsNoTracking()
            .Where(asset => asset.MediaAssetId == id
                && asset.Role == PaperAssetRole.Audio
                && asset.Paper != null)
            .AnyAsync(asset => asset.Paper!.Status == ContentStatus.Published
                && asset.Paper!.SubtestCode == "listening", ct);

        FileStorageReadResult read;
        try
        {
            read = await storage.OpenReadWithMetadataAsync(media.StoragePath, ct);
        }
        catch (FileNotFoundException)
        {
            return Results.NotFound();
        }

        http.Response.Headers.CacheControl = "private, no-store";
        http.Response.Headers.Vary = "Authorization";
        http.Response.Headers["X-Content-Type-Options"] = "nosniff";

        // A seekable stream is served with real HTTP Range support (206 +
        // Content-Range + ETag), so an interrupted Listening audio or Reading
        // paper download resumes instead of restarting from byte zero. Remote
        // stores that cannot seek say so honestly and are fetched whole, then
        // retried from the start by the client.
        var etag = new EntityTagHeaderValue(
            $"\"{(string.IsNullOrWhiteSpace(media.Sha256) ? media.Id : media.Sha256)}-{read.Length}\"");
        var canRange = read.Stream.CanSeek;
        if (!canRange)
        {
            http.Response.Headers["Accept-Ranges"] = "none";
            http.Response.ContentLength = read.Length;
        }

        if (isPublishedListeningAudio)
        {
            http.Response.Headers.ContentDisposition = "inline";
            return Results.Stream(read.Stream, media.MimeType, enableRangeProcessing: canRange, entityTag: etag);
        }

        return Results.Stream(
            read.Stream,
            media.MimeType,
            media.OriginalFilename,
            enableRangeProcessing: canRange,
            entityTag: etag);
    }

}

file static class MediaHttpContextExtensions
{
    internal static string MediaUserId(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated user id is required.");
}

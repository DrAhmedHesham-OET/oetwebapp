using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.FreePractice;
using OetLearner.Api.Services.FreeSamples;
using OetLearner.Api.Services.Settings;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Writing.Paper;

/// <summary>The server-derived clock of one paper attempt. Phase: reading | writing | upload | late_upload | closed.</summary>
public readonly record struct WritingPaperClock(
    string Phase,
    DateTimeOffset WritingStartsAt,
    DateTimeOffset? WritingEndsAt,
    DateTimeOffset? UploadEndsAt,
    int ReadingRemaining,
    int WritingRemaining,
    int UploadRemaining);

/// <summary>One uploaded file, already read into memory (bounded by the endpoint).</summary>
public sealed record WritingPaperUpload(
    byte[] Bytes,
    string FileName,
    string? ClientQuality,
    int? Width,
    int? Height,
    Guid? ReplacePageId);

public interface IWritingPaperService
{
    Task<WritingPaperAvailabilityResponse> GetAvailabilityAsync(string userId, CancellationToken ct);
    Task<WritingPaperAttemptResponse> StartAsync(string userId, Guid scenarioId, CancellationToken ct);
    Task<IReadOnlyList<WritingPaperAttemptResponse>> ListActiveAsync(string userId, CancellationToken ct);
    Task<WritingPaperAttemptResponse> GetAsync(string userId, Guid attemptId, CancellationToken ct);
    Task<WritingPaperAttemptResponse?> GetBySubmissionAsync(string userId, Guid submissionId, CancellationToken ct);
    Task<WritingPaperAttemptResponse> FinishWritingAsync(string userId, Guid attemptId, CancellationToken ct);
    Task<WritingPaperPageResponse> AddPageAsync(string userId, Guid attemptId, string source, WritingPaperUpload upload, CancellationToken ct);
    Task RemovePageAsync(string userId, Guid attemptId, Guid pageId, CancellationToken ct);
    Task<WritingPaperAttemptResponse> ReorderPagesAsync(string userId, Guid attemptId, IReadOnlyList<Guid> pageIds, CancellationToken ct);
    Task<WritingPaperAttemptResponse> SubmitAsync(string userId, Guid attemptId, CancellationToken ct);
    Task AbandonAsync(string userId, Guid attemptId, CancellationToken ct);
    Task<(Stream Content, string ContentType)> OpenPageAsync(string? ownerUserId, Guid attemptId, Guid pageId, CancellationToken ct);
    Task<WritingPaperTranscriptResponse?> GetTranscriptAsync(string userId, Guid attemptId, CancellationToken ct);
    Task ReportTranscriptionErrorAsync(string userId, Guid attemptId, WritingPaperTranscriptionErrorRequest request, CancellationToken ct);
    Task<WritingPaperHandoffResponse> CreateHandoffAsync(string userId, Guid attemptId, CancellationToken ct);
    Task<WritingPaperHandoffStateResponse> GetHandoffStateAsync(string token, CancellationToken ct);
    Task<WritingPaperPageResponse> AddHandoffPageAsync(string token, WritingPaperUpload upload, CancellationToken ct);
    Task RemoveHandoffPageAsync(string token, Guid pageId, CancellationToken ct);
    Task<(Stream Content, string ContentType)> OpenHandoffPageAsync(string token, Guid pageId, CancellationToken ct);
}

public sealed class WritingPaperService(
    LearnerDbContext db,
    IWritingScenarioService scenarios,
    IWritingEntitlementService writingEntitlement,
    IFreeTierContentResolver freeTierContent,
    IWritingPaperSettingsService settingsService,
    IFileStorage storage,
    IUploadScanner scanner,
    WritingPaperHandoffTokens handoffTokens,
    IRuntimeSettingsProvider runtimeSettings,
    IServiceScopeFactory scopeFactory,
    TimeProvider clock,
    ILogger<WritingPaperService> logger,
    OetLearner.Api.Services.Ai.IAiCreditReservationService? creditReservations = null,
    IFreePracticeService? freePractice = null) : IWritingPaperService
{
    private static readonly string[] OpenStatuses =
    [
        WritingPaperStatuses.InProgress,
        WritingPaperStatuses.Checking,
        WritingPaperStatuses.ReadingHandwriting,
        WritingPaperStatuses.Held,
        WritingPaperStatuses.NeedsReupload,
        WritingPaperStatuses.NeedsConfirmation,
        WritingPaperStatuses.AwaitingWordReview,
        WritingPaperStatuses.Delayed,
    ];

    /// <summary>
    /// The open attempts a Start resumes. A letter waiting on the owner's word review is not one: the candidate may start another letter
    /// (even for the same task) and it is processed on its own, with its own state. The waiting letter is still listed as active.
    /// </summary>
    private static readonly string[] ResumeStatuses = OpenStatuses.Where(s => s != WritingPaperStatuses.AwaitingWordReview).ToArray();

    public static int CreditsPerAssessment => AiGradingCreditCost.CreditsPerWritingOrSpeakingActivity;

    // Availability

    public async Task<WritingPaperAvailabilityResponse> GetAvailabilityAsync(string userId, CancellationToken ct)
    {
        var settings = await settingsService.GetAsync(ct);
        var profession = await LearnerProfessionGuard.GetLearnerProfessionAsync(db, userId, ct) ?? string.Empty;
        var access = await settingsService.ResolveAccessAsync(userId, profession, ct);
        var entitlement = await writingEntitlement.CheckAsync(userId, ct);
        var unlimited = entitlement.Remaining == int.MaxValue;
        // Free Practice Campaign: tells the page a start may go ahead without paid credits. A flag only, never a count.
        var coveredByCampaign = freePractice is not null && (await freePractice.GetAvailabilityAsync(userId, ct)).Eligible;
        return new WritingPaperAvailabilityResponse(
            Enabled: access.Enabled,
            DisabledReason: access.Reason,
            CreditsPerAssessment: CreditsPerAssessment,
            RemainingAssessments: entitlement.Allowed ? entitlement.Remaining : 0,
            Unlimited: unlimited,
            ReadingSeconds: Tunables.WritingLeftPaperDefaultReadingSeconds.Value,
            WritingSeconds: Tunables.WritingLeftPaperDefaultWritingSeconds.Value,
            UploadSeconds: settings.UploadSeconds,
            MaxPages: settings.MaxPages,
            MaxTotalBytes: settings.MaxTotalBytes,
            RetentionDays: settings.RetentionDays,
            FreePractice: coveredByCampaign);
    }

    // Start / resume

    public async Task<WritingPaperAttemptResponse> StartAsync(string userId, Guid scenarioId, CancellationToken ct)
    {
        var scenario = await db.WritingScenarios.AsNoTracking()
            .Where(s => s.Id == scenarioId)
            .Select(s => new { s.Profession, s.SimulationModes, s.ReadingTimeSeconds, s.WritingTimeSeconds })
            .FirstOrDefaultAsync(ct)
            ?? throw ApiException.NotFound("writing_scenario_not_found", "Scenario was not found.");

        // The same profession lock as every other Writing path: a probe never learns the task exists for another profession.
        await LearnerProfessionGuard.RequireAsync(db, userId, scenario.Profession,
            "writing_scenario_not_found", "Scenario was not found.", ct);

        var access = await settingsService.ResolveAccessAsync(userId, scenario.Profession, ct);
        if (!access.Enabled)
        {
            throw ApiException.Forbidden("writing_paper_disabled", access.Reason ?? "Paper-Based Writing is not available right now.");
        }

        if (string.Equals(scenario.SimulationModes, "computer", StringComparison.OrdinalIgnoreCase))
        {
            throw ApiException.Conflict("writing_paper_not_offered", "This task is not offered in the Paper-Based format. Please choose another task.");
        }

        // The task must exist, be published and be able to render BEFORE anything else (never open a task that cannot load).
        await scenarios.EnsureCandidateStartableAsync(scenarioId, ct, userId);

        var now = clock.GetUtcNow();
        var settings = await settingsService.GetAsync(ct);

        // Resume the open attempt for this task (refresh, second device, accidental tab close).
        var open = await db.WritingPaperAttempts
            .Where(a => a.UserId == userId && a.ScenarioId == scenarioId && ResumeStatuses.Contains(a.Status))
            .OrderByDescending(a => a.CreatedAt)
            .FirstOrDefaultAsync(ct);
        if (open is not null)
        {
            await RefreshAsync(open, settings, now, ct);
            if (ResumeStatuses.Contains(open.Status))
            {
                // An attempt that started before the funding rule existed holds no credit yet: take it now, while the pages can
                // still be written (a refusal keeps the attempt open so the learner can top up and resume).
                if (open.Status == WritingPaperStatuses.InProgress && open.SubmissionId is null)
                {
                    await EnsureFundedAsync(open, ct);
                }
                return await BuildResponseAsync(open, settings, now, ct);
            }
        }

        // A letter for this task whose assessment stopped still holds its own credit: starting a new attempt would reserve a second one.
        // The learner is taken back to that letter instead, where the status says what happened and Retry continues it for free.
        var stalled = await db.WritingPaperAttempts
            .Where(a => a.UserId == userId && a.ScenarioId == scenarioId && a.Status == WritingPaperStatuses.AssessmentFailed)
            .OrderByDescending(a => a.CreatedAt)
            .FirstOrDefaultAsync(ct);
        if (stalled is not null && await WritingPaperFunding.HasLiveHoldAsync(db, stalled.Id, ct))
        {
            return await BuildResponseAsync(stalled, settings, now, ct);
        }

        var funding = await EnsureEntitledAsync(userId, scenarioId, scenario.Profession, ct);

        var attempt = new WritingPaperAttempt
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            ScenarioId = scenarioId,
            Profession = scenario.Profession,
            ExamMode = "paper",
            Status = WritingPaperStatuses.InProgress,
            ReadingStartedAt = now,
            ReadingSeconds = scenario.ReadingTimeSeconds > 0 ? scenario.ReadingTimeSeconds : Tunables.WritingLeftPaperDefaultReadingSeconds.Value,
            WritingSeconds = scenario.WritingTimeSeconds > 0 ? scenario.WritingTimeSeconds : Tunables.WritingLeftPaperDefaultWritingSeconds.Value,
            UploadSeconds = settings.UploadSeconds,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.WritingPaperAttempts.Add(attempt);
        db.AnalyticsEvents.Add(new AnalyticsEventRecord
        {
            Id = $"evt-{Guid.NewGuid():N}",
            UserId = userId,
            EventName = "writing_paper_started",
            PayloadJson = JsonSerializer.Serialize(new { attemptId = attempt.Id, scenarioId, chargedAmount = 0 }),
            OccurredAt = now,
        });
        await db.SaveChangesAsync(ct);

        // Two simultaneous starts for one task: the oldest open attempt wins; the other closes itself (nothing was charged yet,
        // because only the winner reserves the assessment credit).
        var winner = await PickWinnerAsync(userId, scenarioId, ct);
        if (winner.Id != attempt.Id)
        {
            attempt.Status = WritingPaperStatuses.Abandoned;
            attempt.StatusReason = "Duplicate start.";
            await db.SaveChangesAsync(ct);
            return await BuildResponseAsync(winner, settings, now, ct);
        }

        // The assessment credit is reserved BEFORE the timer matters: a finite balance can no longer run out between the start and
        // the grade (15 Dec 2026 incident). A refusal closes this attempt, so an unfunded timer never keeps running.
        if (funding == WritingPaperFundingKind.FinitePaid)
        {
            try
            {
                await ReserveHoldAsync(attempt, ct);
            }
            catch
            {
                attempt.Status = WritingPaperStatuses.Abandoned;
                attempt.StatusReason = "This attempt did not start because the assessment credit could not be reserved. No credit was used.";
                attempt.UpdatedAt = clock.GetUtcNow();
                await db.SaveChangesAsync(CancellationToken.None);
                throw;
            }

            // A start that raced this one may have been older after all (it saved later than it read the clock): the older attempt
            // keeps its hold and this one hands its own debit back, so the learner is never charged twice.
            var again = await PickWinnerAsync(userId, scenarioId, ct);
            if (again.Id != attempt.Id)
            {
                attempt.Status = WritingPaperStatuses.Abandoned;
                attempt.StatusReason = "Duplicate start.";
                attempt.UpdatedAt = clock.GetUtcNow();
                await db.SaveChangesAsync(CancellationToken.None);
                await WritingPaperFunding.ReleaseUnusedAsync(db, creditReservations, attempt, logger, CancellationToken.None);
                return await BuildResponseAsync(again, settings, now, ct);
            }
        }
        return await BuildResponseAsync(attempt, settings, now, ct);
    }

    private Task<WritingPaperAttempt> PickWinnerAsync(string userId, Guid scenarioId, CancellationToken ct)
        => db.WritingPaperAttempts
            .Where(a => a.UserId == userId && a.ScenarioId == scenarioId && ResumeStatuses.Contains(a.Status))
            .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            .FirstAsync(ct);

    /// <summary>
    /// Reserves the finite assessment credit of an attempt under its own stable reference. Idempotent: a resume, a retry and a duplicate
    /// request find the same hold and never debit twice; an unlimited balance, or a reference the ledger already paid, takes a
    /// zero-unit hold. Throws the ledger's own 402 when the balance cannot fund the letter.
    /// </summary>
    private async Task ReserveHoldAsync(WritingPaperAttempt attempt, CancellationToken ct)
    {
        if (creditReservations is null) return;
        await creditReservations.ReserveWritingAsync(
            attempt.UserId, Guid.NewGuid().ToString("N"), WritingCreditReferences.Paper(attempt.Id), ct);
    }

    /// <summary>
    /// Makes sure an open attempt that is paid for by a finite credit balance holds its credit (a resume of an attempt that started
    /// before the rule existed, and the upload itself). Free, campaign, unlimited and free-tier attempts need nothing.
    /// </summary>
    private async Task EnsureFundedAsync(WritingPaperAttempt attempt, CancellationToken ct)
    {
        if (creditReservations is null || await WritingPaperFunding.HasLiveHoldAsync(db, attempt.Id, ct)) return;
        var funding = await ClassifyFundingAsync(attempt.UserId, attempt.ScenarioId, attempt.Profession, ct);
        if (funding.Kind == WritingPaperFundingKind.FinitePaid)
        {
            await ReserveHoldAsync(attempt, ct);
        }
        else if (funding.Kind == WritingPaperFundingKind.Unfunded && !funding.Promo.CoolingDown)
        {
            throw ApiException.PaymentRequired(
                funding.Entitlement?.Reason ?? "no_ai_package_credits",
                "You do not have enough credits to assess this letter. Your pages are saved: add credits, then submit again.");
        }
    }

    private readonly record struct FundingDecision(
        WritingPaperFundingKind Kind, WritingEntitlement? Entitlement, FreePracticeAvailability Promo);

    /// <summary>What pays for a start on this task, in the same order as every other Writing path. Never throws for a funding refusal.</summary>
    private async Task<FundingDecision> ClassifyFundingAsync(string userId, Guid scenarioId, string profession, CancellationToken ct)
    {
        if (await new FreeSampleService(db).IsOfferedAsync(userId, FreeSampleService.Writing, scenarioId.ToString("D"), ct))
        {
            return new(WritingPaperFundingKind.FreeSample, null, FreePracticeAvailability.None);
        }

        // Free Practice Campaign: a free attempt open to the account lets the paper start; the unit itself is taken when the
        // upload is accepted (SubmitAsync), so an attempt abandoned before that spends nothing.
        var promo = freePractice is null
            ? FreePracticeAvailability.None
            : await freePractice.GetAvailabilityAsync(userId, FreePracticeSkills.Writing, "paper", scenarioId.ToString("D"), ct);
        if (promo.UnitAvailable)
        {
            return new(WritingPaperFundingKind.Campaign, null, promo);
        }

        var entitlement = await writingEntitlement.CheckAsync(userId, ct);
        if (!entitlement.Allowed) return new(WritingPaperFundingKind.Unfunded, entitlement, promo);
        if (string.Equals(entitlement.Tier, "free", StringComparison.OrdinalIgnoreCase))
        {
            return new(WritingPaperFundingKind.FreeTier, entitlement, promo);
        }
        return new(
            entitlement.Remaining == int.MaxValue ? WritingPaperFundingKind.Unlimited : WritingPaperFundingKind.FinitePaid,
            entitlement, promo);
    }

    /// <summary>
    /// The start gate for a paper attempt: the SAME eligibility decision as Computer-Based
    /// (<see cref="IWritingEntitlementService.CheckAsync"/>, the free-sample pin and the free-tier featured-task
    /// rule). It returns what pays for the attempt; a finite paid balance is reserved by the caller as soon as the attempt exists, so
    /// the grade can never be refused for funding after the upload (docs/WRITING-PAPER-BASED.md section 2).
    /// </summary>
    private async Task<WritingPaperFundingKind> EnsureEntitledAsync(string userId, Guid scenarioId, string profession, CancellationToken ct)
    {
        var decision = await ClassifyFundingAsync(userId, scenarioId, profession, ct);
        var promo = decision.Promo;
        var entitlement = decision.Entitlement;

        if (decision.Kind == WritingPaperFundingKind.Unfunded && entitlement is not null)
        {
            // No free attempt left and no paid access: a covered account sees the free-limit answer, never the paywall.
            if (promo.CoolingDown)
            {
                throw FreePracticeLimit.Create(promo);
            }

            var message = entitlement.Reason switch
            {
                "premium_required" => "Writing practice requires an active subscription.",
                "quota_exceeded" => $"Free tier allows {entitlement.LimitPerWindow} writing attempts every {entitlement.WindowDays} days.",
                _ => entitlement.Reason,
            };
            throw ApiException.PaymentRequired(entitlement.Reason ?? "no_ai_package_credits", message ?? "You do not have enough credits to start this activity. Please purchase another package or upgrade your plan.");
        }

        if (decision.Kind == WritingPaperFundingKind.FreeTier)
        {
            var featured = await freeTierContent.ResolveWritingScenarioAsync(profession, ct);
            if (featured is null)
            {
                throw ApiException.Conflict("free_tier_content_unavailable", "No eligible free Writing task is published for your profession yet.");
            }
            if (featured.Id != scenarioId)
            {
                // A task of the one-time trial's catalogue the trial cannot pay for now answers with the trial's own message.
                if (promo.TrialRefusal is not null) throw promo.TrialRefusal;
                throw ApiException.PaymentRequired("free_tier_featured_item_only", "Free Writing access is limited to the featured case-note task for your profession.");
            }
        }

        return decision.Kind;
    }

    // Reads

    public async Task<IReadOnlyList<WritingPaperAttemptResponse>> ListActiveAsync(string userId, CancellationToken ct)
    {
        var settings = await settingsService.GetAsync(ct);
        var now = clock.GetUtcNow();
        var attempts = await db.WritingPaperAttempts
            .Where(a => a.UserId == userId && OpenStatuses.Contains(a.Status))
            .OrderByDescending(a => a.CreatedAt)
            .Take(5)
            .ToListAsync(ct);
        var result = new List<WritingPaperAttemptResponse>();
        foreach (var attempt in attempts)
        {
            await RefreshAsync(attempt, settings, now, ct);
            if (!OpenStatuses.Contains(attempt.Status)) continue;
            result.Add(await BuildResponseAsync(attempt, settings, now, ct));
        }
        return result;
    }

    public async Task<WritingPaperAttemptResponse> GetAsync(string userId, Guid attemptId, CancellationToken ct)
    {
        var attempt = await LoadOwnedAsync(userId, attemptId, ct);
        var settings = await settingsService.GetAsync(ct);
        var now = clock.GetUtcNow();
        await RefreshAsync(attempt, settings, now, ct);
        await WritingPaperAssessmentSync.SyncAsync(db, attempt, now, ct);
        return await BuildResponseAsync(attempt, settings, now, ct);
    }

    public async Task<WritingPaperAttemptResponse?> GetBySubmissionAsync(string userId, Guid submissionId, CancellationToken ct)
    {
        var attempt = await db.WritingPaperAttempts
            .FirstOrDefaultAsync(a => a.UserId == userId && a.SubmissionId == submissionId, ct);
        if (attempt is null) return null;
        var settings = await settingsService.GetAsync(ct);
        var now = clock.GetUtcNow();
        await WritingPaperAssessmentSync.SyncAsync(db, attempt, now, ct);
        return await BuildResponseAsync(attempt, settings, now, ct);
    }

    // Clock transitions

    public async Task<WritingPaperAttemptResponse> FinishWritingAsync(string userId, Guid attemptId, CancellationToken ct)
    {
        var attempt = await LoadOwnedAsync(userId, attemptId, ct);
        var settings = await settingsService.GetAsync(ct);
        var now = clock.GetUtcNow();
        await RefreshAsync(attempt, settings, now, ct);

        if (attempt.Status == WritingPaperStatuses.InProgress && attempt.WritingEndedAt is null)
        {
            var clockState = ComputeClock(attempt, now, settings.LateGraceMinutes);
            if (clockState.Phase == "reading")
            {
                throw ApiException.Conflict("writing_paper_reading_phase", "Writing time has not started yet. Please finish reading the case notes first.");
            }
            // Early finish: writing ends now. This only ever moves the clock forward; it can never extend writing time.
            attempt.WritingEndedAt = now;
            attempt.UploadDeadlineAt = now.AddSeconds(attempt.UploadSeconds);
            attempt.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
        }
        return await BuildResponseAsync(attempt, settings, now, ct);
    }

    // Pages

    public async Task<WritingPaperPageResponse> AddPageAsync(
        string userId, Guid attemptId, string source, WritingPaperUpload upload, CancellationToken ct)
    {
        var attempt = await LoadOwnedAsync(userId, attemptId, ct);
        return await AddPageCoreAsync(attempt, source, upload, ct);
    }

    private async Task<WritingPaperPageResponse> AddPageCoreAsync(
        WritingPaperAttempt attempt, string source, WritingPaperUpload upload, CancellationToken ct)
    {
        var settings = await settingsService.GetAsync(ct);
        var now = clock.GetUtcNow();
        await RefreshAsync(attempt, settings, now, ct);
        EnsurePagesMayChange(attempt, settings, now);

        if (upload.Bytes.Length < 512)
        {
            throw ApiException.Validation("writing_paper_file_empty", "That file is empty. Please take the photo again.");
        }
        if (upload.Bytes.Length > settings.MaxTotalBytes)
        {
            throw ApiException.Validation("writing_paper_file_too_large", $"A file may be at most {settings.MaxTotalBytes / (1024 * 1024)} MB. Please use a smaller photo.");
        }

        var sniff = SniffFile(upload.Bytes);
        if (sniff.Kind == "heic")
        {
            throw ApiException.Validation("writing_paper_heic_unsupported",
                "This photo format could not be processed. Please set your camera to JPEG, or choose a JPG or PNG file.");
        }
        if (sniff.Kind == "unknown")
        {
            throw ApiException.Validation("writing_paper_file_type", "Please upload a JPG, PNG or PDF file.");
        }

        using (var scanStream = new MemoryStream(upload.Bytes, writable: false))
        {
            var scan = await scanner.ScanAsync(scanStream, Path.GetFileName(upload.FileName) ?? "page", ct);
            if (!scan.clean)
            {
                throw ApiException.Validation("file_failed_security_scan", "The uploaded file failed security scanning.");
            }
        }

        var pdfPages = 1;
        if (sniff.Kind == "pdf")
        {
            try
            {
                using var doc = UglyToad.PdfPig.PdfDocument.Open(new MemoryStream(upload.Bytes, writable: false));
                pdfPages = Math.Max(1, doc.NumberOfPages);
            }
            catch (Exception ex)
            {
                logger.LogInformation(ex, "Paper upload PDF could not be opened for attempt {AttemptId}.", attempt.Id);
                throw ApiException.Validation("writing_paper_pdf_invalid", "That PDF could not be read. Please upload clear photos instead.");
            }
        }

        var livePages = await db.WritingPaperPages
            .Where(p => p.AttemptId == attempt.Id && !p.IsRemoved)
            .OrderBy(p => p.PageNo)
            .ToListAsync(ct);

        var sha = Convert.ToHexString(SHA256.HashData(upload.Bytes)).ToLowerInvariant();
        var duplicate = livePages.FirstOrDefault(p => p.Sha256 == sha && p.Id != upload.ReplacePageId);
        if (duplicate is not null)
        {
            // A double tap or a retried request: the same bytes are already a page of this attempt.
            return ToPageResponse(duplicate);
        }

        var replaced = upload.ReplacePageId is { } replaceId ? livePages.FirstOrDefault(p => p.Id == replaceId) : null;
        var pageCountAfter = livePages.Sum(p => p.PdfPageCount) - (replaced?.PdfPageCount ?? 0) + pdfPages;
        if (pageCountAfter > settings.MaxPages)
        {
            throw ApiException.Validation("writing_paper_page_limit", $"You can upload up to {settings.MaxPages} pages. Remove a page before adding another.");
        }
        var bytesAfter = livePages.Sum(p => p.Bytes) - (replaced?.Bytes ?? 0) + upload.Bytes.Length;
        if (bytesAfter > settings.MaxTotalBytes)
        {
            throw ApiException.Validation("writing_paper_total_too_large", $"The pages together may be at most {settings.MaxTotalBytes / (1024 * 1024)} MB. Please use smaller photos.");
        }

        var (width, height) = ImageSize(upload.Bytes, sniff.Kind) ?? (upload.Width, upload.Height);
        var (quality, qualityMessage) = AssessQuality(sniff.Kind, upload.Bytes.Length, width, height, upload.ClientQuality);

        var key = $"writing/paper/{attempt.UserId}/{attempt.Id:N}/{sha}.{sniff.Extension}";
        if (!await storage.ExistsAsync(key, ct))
        {
            await using var content = new MemoryStream(upload.Bytes, writable: false);
            await storage.WriteAsync(key, content, ct);
        }

        var page = new WritingPaperPage
        {
            Id = Guid.NewGuid(),
            AttemptId = attempt.Id,
            UserId = attempt.UserId,
            PageNo = replaced?.PageNo ?? (livePages.Count == 0 ? 1 : livePages.Max(p => p.PageNo) + 1),
            StorageKey = key,
            Sha256 = sha,
            ContentType = sniff.ContentType,
            Bytes = upload.Bytes.Length,
            Width = width,
            Height = height,
            PdfPageCount = pdfPages,
            Source = source == "phone" ? "phone" : "web",
            QualityState = quality,
            QualityMessage = qualityMessage,
            OcrState = "pending",
            UploadedAt = now,
        };
        db.WritingPaperPages.Add(page);
        if (replaced is not null)
        {
            replaced.IsRemoved = true;
            replaced.RemovedAt = now;
        }
        await db.SaveChangesAsync(ct);
        await RenumberAsync(attempt.Id, ct);
        return ToPageResponse(page);
    }

    public async Task RemovePageAsync(string userId, Guid attemptId, Guid pageId, CancellationToken ct)
    {
        var attempt = await LoadOwnedAsync(userId, attemptId, ct);
        await RemovePageCoreAsync(attempt, pageId, ct);
    }

    private async Task RemovePageCoreAsync(WritingPaperAttempt attempt, Guid pageId, CancellationToken ct)
    {
        var settings = await settingsService.GetAsync(ct);
        var now = clock.GetUtcNow();
        await RefreshAsync(attempt, settings, now, ct);
        EnsurePagesMayChange(attempt, settings, now);

        var page = await db.WritingPaperPages.FirstOrDefaultAsync(p => p.Id == pageId && p.AttemptId == attempt.Id && !p.IsRemoved, ct)
            ?? throw ApiException.NotFound("writing_paper_page_not_found", "That page was not found.");
        // Soft removal: the original file stays in storage as evidence until the retention window ends.
        page.IsRemoved = true;
        page.RemovedAt = now;
        await db.SaveChangesAsync(ct);
        await RenumberAsync(attempt.Id, ct);
    }

    public async Task<WritingPaperAttemptResponse> ReorderPagesAsync(
        string userId, Guid attemptId, IReadOnlyList<Guid> pageIds, CancellationToken ct)
    {
        var attempt = await LoadOwnedAsync(userId, attemptId, ct);
        var settings = await settingsService.GetAsync(ct);
        var now = clock.GetUtcNow();
        await RefreshAsync(attempt, settings, now, ct);
        EnsurePagesMayChange(attempt, settings, now);

        var live = await db.WritingPaperPages.Where(p => p.AttemptId == attempt.Id && !p.IsRemoved).ToListAsync(ct);
        if (pageIds.Count != live.Count || pageIds.Distinct().Count() != pageIds.Count || live.Any(p => !pageIds.Contains(p.Id)))
        {
            throw ApiException.Validation("writing_paper_order_invalid", "The page order must list every uploaded page exactly once.");
        }
        for (var i = 0; i < pageIds.Count; i++)
        {
            live.First(p => p.Id == pageIds[i]).PageNo = i + 1;
        }
        await db.SaveChangesAsync(ct);
        return await BuildResponseAsync(attempt, settings, now, ct);
    }

    private async Task RenumberAsync(Guid attemptId, CancellationToken ct)
    {
        var live = await db.WritingPaperPages
            .Where(p => p.AttemptId == attemptId && !p.IsRemoved)
            .OrderBy(p => p.PageNo).ThenBy(p => p.UploadedAt)
            .ToListAsync(ct);
        var changed = false;
        for (var i = 0; i < live.Count; i++)
        {
            if (live[i].PageNo == i + 1) continue;
            live[i].PageNo = i + 1;
            changed = true;
        }
        if (changed) await db.SaveChangesAsync(ct);
    }

    private void EnsurePagesMayChange(WritingPaperAttempt attempt, WritingPaperSettings settings, DateTimeOffset now)
    {
        if (attempt.Status == WritingPaperStatuses.NeedsReupload)
        {
            if (now < attempt.UpdatedAt.AddMinutes(Math.Max(settings.LateGraceMinutes, 60))) return;
            throw ApiException.Conflict("writing_paper_upload_closed", "The time to replace pages for this attempt has ended.");
        }
        if (attempt.Status != WritingPaperStatuses.InProgress)
        {
            throw ApiException.Conflict("writing_paper_already_submitted", "This letter has already been submitted.");
        }
        var phase = ComputeClock(attempt, now, settings.LateGraceMinutes).Phase;
        if (phase is "upload" or "late_upload") return;
        if (phase is "reading" or "writing")
        {
            throw ApiException.Conflict("writing_paper_writing_in_progress", "You can upload your pages after writing time ends.");
        }
        throw ApiException.Conflict("writing_paper_upload_closed", "The upload time for this attempt has ended.");
    }

    // Submit

    public async Task<WritingPaperAttemptResponse> SubmitAsync(string userId, Guid attemptId, CancellationToken ct)
    {
        var attempt = await LoadOwnedAsync(userId, attemptId, ct);
        var settings = await settingsService.GetAsync(ct);
        var now = clock.GetUtcNow();
        await RefreshAsync(attempt, settings, now, ct);

        // Idempotent: a double tap or a retried request after the first one landed returns the current state.
        if (attempt.Status is WritingPaperStatuses.Checking or WritingPaperStatuses.ReadingHandwriting
            or WritingPaperStatuses.Held or WritingPaperStatuses.Assessing or WritingPaperStatuses.Completed or WritingPaperStatuses.Delayed
            or WritingPaperStatuses.NeedsConfirmation or WritingPaperStatuses.AwaitingWordReview)
        {
            return await BuildResponseAsync(attempt, settings, now, ct);
        }

        var late = false;
        if (attempt.Status == WritingPaperStatuses.InProgress)
        {
            var phase = ComputeClock(attempt, now, settings.LateGraceMinutes).Phase;
            if (phase is "reading" or "writing")
            {
                throw ApiException.Conflict("writing_paper_writing_in_progress", "You can submit your pages after writing time ends.");
            }
            if (phase == "closed")
            {
                throw ApiException.Conflict("writing_paper_upload_closed", "The upload time for this attempt has ended.");
            }
            late = phase == "late_upload";
        }
        else if (attempt.Status != WritingPaperStatuses.NeedsReupload)
        {
            throw ApiException.Conflict("writing_paper_cannot_submit", "This attempt can no longer be submitted.");
        }

        var live = await db.WritingPaperPages.Where(p => p.AttemptId == attempt.Id && !p.IsRemoved).ToListAsync(ct);
        if (live.Count == 0)
        {
            throw ApiException.Validation("writing_paper_no_pages", "Add at least one page of your handwritten letter before submitting.");
        }
        if (live.Any(p => p.QualityState == "retake"))
        {
            throw ApiException.Validation("writing_paper_retake_required",
                "We could not read part of your page clearly. Please retake this photo before submitting.");
        }

        // Free Practice Campaign, priority 1: the upload is accepted, so this is where a paper attempt spends its one free unit
        // (never at start, and never again on a re-submit: the unit is keyed to the same start reference the grade adopts).
        string? promoKey = null;
        // An attempt that already holds its own paid assessment credit (reserved at start) is paid for: it never spends a campaign
        // unit as well, and the grade adopts that hold.
        var holdsPaidCredit = await WritingPaperFunding.HasLiveHoldAsync(db, attempt.Id, ct);
        if (freePractice is not null && holdsPaidCredit)
        {
            var paidReference = WritingCreditReferences.Start(
                userId, attempt.ScenarioId, await WritingCreditReferences.GradedCountAsync(db, userId, attempt.ScenarioId, ct));
            await freePractice.RecordFundingAsync(userId, FreePracticeSkills.Writing, "paper", paidReference, FreePracticeFunding.Paid, ct);
        }
        else if (freePractice is not null)
        {
            var reference = WritingCreditReferences.Start(
                userId, attempt.ScenarioId, await WritingCreditReferences.GradedCountAsync(db, userId, attempt.ScenarioId, ct));
            var promo = await freePractice.TryReserveAsync(userId, FreePracticeSkills.Writing, "paper", reference, attempt.ScenarioId.ToString("D"), ct);
            if (promo.Covered)
            {
                promoKey = reference;
                try
                {
                    // A zero-unit hold under that reference: the grade adopts it and never charges a paid balance for this letter.
                    if (creditReservations is not null)
                    {
                        await creditReservations.ReserveFreePracticeAsync(
                            userId, Guid.NewGuid().ToString("N"), reference, "writing", ct);
                    }
                }
                catch
                {
                    await freePractice.ReleaseAsync(reference, "attempt_create_failed", CancellationToken.None);
                    throw;
                }
            }
            else if (promo.CoolingDown && !(await writingEntitlement.CheckAsync(userId, ct)).Allowed)
            {
                // Spent in another skill since this attempt started, and nothing paid to fall back on: say so now, with the
                // pages kept, rather than failing the assessment after the upload.
                throw FreePracticeLimit.Create(promo);
            }

            if (!promo.Covered)
            {
                // Paid (or the permanently free sample): recorded so a resume continues on that source. No-op while the campaign is OFF.
                var permanentFree = await new FreeSampleService(db).IsOfferedAsync(
                    userId, FreeSampleService.Writing, attempt.ScenarioId.ToString("D"), ct);
                await freePractice.RecordFundingAsync(
                    userId, FreePracticeSkills.Writing, "paper", reference,
                    permanentFree ? FreePracticeFunding.PermanentFree : FreePracticeFunding.Paid, ct);
            }
        }

        // Paid by a finite balance and no credit held yet (an attempt that started before the funding rule): reserve it now, BEFORE the
        // upload is accepted, so the letter cannot fail for funding after submit. A refusal keeps the pages and the attempt as they are.
        // Only the first upload: a retake after a quality failure follows an upload that already passed this gate (a campaign unit or a
        // free sample may be spent on it since), and it must never be refused for funding.
        if (promoKey is null && attempt.Status == WritingPaperStatuses.InProgress)
        {
            await EnsureFundedAsync(attempt, ct);
        }

        // A fresh upload on the same attempt (a retake after a page failed the quality check, or a re-upload) starts the review state clean:
        // nothing the earlier photos raised is carried onto the new ones, and an open word-review task for the old photos is closed. The
        // attempt, its credit reference and its audit trail are kept, so the same letter is never charged twice.
        if (attempt.Status == WritingPaperStatuses.NeedsReupload)
        {
            var carried = ReadFlags(attempt.OcrFlagsJson);
            ResetReviewState(carried, now);
            attempt.OcrFlagsJson = JsonSerializer.Serialize(carried);
            attempt.TranscriptText = null;
            attempt.VerificationState = WritingPaperVerification.None;
            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"aud-{Guid.NewGuid():N}",
                OccurredAt = now,
                ActorId = userId,
                ActorName = "candidate",
                Action = "writing.paper.review_state_reset",
                ResourceType = "WritingPaperAttempt",
                ResourceId = attempt.Id.ToString("N"),
                Details = JsonSerializer.Serialize(new { reason = "new pages uploaded", pages = live.Count }),
            });
        }

        // Pages re-enter the checks (a replaced page is new; unchanged pages keep their finished reads).
        attempt.UploadCompletedAt = now;
        attempt.SubmittedLate = attempt.SubmittedLate || late;
        attempt.Status = WritingPaperStatuses.Checking;
        attempt.StatusReason = null;
        attempt.ProcessAttempts = 0;
        attempt.NextProcessAt = now;
        attempt.ProcessingClaimedAt = null;
        attempt.ProcessingStartedAt ??= now;
        attempt.UpdatedAt = now;
        db.AnalyticsEvents.Add(new AnalyticsEventRecord
        {
            Id = $"evt-{Guid.NewGuid():N}",
            UserId = attempt.UserId,
            EventName = "writing_paper_uploaded",
            PayloadJson = JsonSerializer.Serialize(new { attemptId = attempt.Id, pages = live.Count, late = attempt.SubmittedLate }),
            OccurredAt = now,
        });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch when (promoKey is not null && freePractice is not null)
        {
            // The submission was not accepted: give the free attempt back.
            await freePractice.ReleaseAsync(promoKey, "attempt_create_failed", CancellationToken.None);
            throw;
        }

        TriggerProcessing(attempt.Id);
        return await BuildResponseAsync(attempt, settings, now, ct);
    }

    public async Task AbandonAsync(string userId, Guid attemptId, CancellationToken ct)
    {
        var attempt = await LoadOwnedAsync(userId, attemptId, ct);
        if (attempt.Status != WritingPaperStatuses.InProgress && attempt.Status != WritingPaperStatuses.NeedsReupload) return;
        attempt.Status = WritingPaperStatuses.Abandoned;
        attempt.StatusReason = "This attempt was not submitted. No assessment credit was used.";
        attempt.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        // An attempt that never reached a grade gives the learner's own reserved credit back (nothing else is granted).
        await WritingPaperFunding.ReleaseUnusedAsync(db, creditReservations, attempt, logger, ct);
    }

    /// <summary>Starts processing off the request path; the recovery cron picks the attempt up if this process dies.</summary>
    private void TriggerProcessing(Guid attemptId)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var processing = scope.ServiceProvider.GetRequiredService<IWritingPaperProcessingService>();
                await processing.ProcessAsync(attemptId, CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Detached paper processing crashed for attempt {AttemptId}.", attemptId);
            }
        });
    }

    // Files

    public async Task<(Stream Content, string ContentType)> OpenPageAsync(
        string? ownerUserId, Guid attemptId, Guid pageId, CancellationToken ct)
    {
        var page = await db.WritingPaperPages.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == pageId && p.AttemptId == attemptId && (ownerUserId == null || p.UserId == ownerUserId), ct)
            ?? throw ApiException.NotFound("writing_paper_page_not_found", "That page was not found.");
        if (page.FileDeleted || !await storage.ExistsAsync(page.StorageKey, ct))
        {
            throw ApiException.NotFound("writing_paper_page_deleted", "This page is no longer stored.");
        }
        return (await storage.OpenReadAsync(page.StorageKey, ct), page.ContentType);
    }

    // Transcript / report

    public async Task<WritingPaperTranscriptResponse?> GetTranscriptAsync(string userId, Guid attemptId, CancellationToken ct)
    {
        var attempt = await LoadOwnedAsync(userId, attemptId, ct);
        if (string.IsNullOrWhiteSpace(attempt.TranscriptText)
            || attempt.VerificationState is WritingPaperVerification.None or WritingPaperVerification.Held)
        {
            return null;
        }

        var pages = await db.WritingPaperPages.AsNoTracking()
            .Where(p => p.AttemptId == attempt.Id && !p.IsRemoved)
            .OrderBy(p => p.PageNo)
            .Select(p => new { p.PageNo })
            .ToListAsync(ct);
        // The assessed text is one body; it is shown page-less unless it can be split on the page separator.
        var parts = attempt.TranscriptText.Split("\n\n", StringSplitOptions.RemoveEmptyEntries);
        var split = pages.Count > 1 && parts.Length == pages.Count
            ? pages.Select((p, i) => new WritingPaperTranscriptPage(p.PageNo, parts[i])).ToList()
            : [new WritingPaperTranscriptPage(1, attempt.TranscriptText)];
        var flags = ReadFlags(attempt.OcrFlagsJson);
        return new WritingPaperTranscriptResponse(
            attempt.Id,
            split,
            attempt.TranscriptText,
            attempt.VerificationState,
            // An automatic approval was assessed, but nothing confirmed it.
            Verified: attempt.VerificationState is WritingPaperVerification.Passed or WritingPaperVerification.Corrected
                    or WritingPaperVerification.PhotoChecked or WritingPaperVerification.CandidateConfirmed
                    or WritingPaperVerification.OwnerConfirmed
                || flags.AdminConfirmed,
            // A candidate never corrects a transcript (13 Nov 2026). These fields stay so an older app build still reads the response.
            CorrectionStatus: "none",
            CorrectionsLeft: 0,
            CorrectionMessage: null,
            ExcludedPrintedLines: flags.Excluded.Count(e => e.Kind is WritingPaperConfidenceGate.KindBookletText or WritingPaperConfidenceGate.KindPrintedText),
            MaxChangePercent: 0);
    }

    public async Task ReportTranscriptionErrorAsync(
        string userId, Guid attemptId, WritingPaperTranscriptionErrorRequest request, CancellationToken ct)
    {
        var attempt = await LoadOwnedAsync(userId, attemptId, ct);
        var now = clock.GetUtcNow();
        var span = Truncate(request.Span, 400);
        var note = Truncate(request.Note, 600);

        // The candidate cannot edit what was assessed. The report is evidence for the admin: it joins the flags and
        // an audit row, and the attempt shows up in the admin review list.
        var flags = ReadFlags(attempt.OcrFlagsJson);
        if (flags.Reports.Count >= 20) return;
        flags.Reports.Add(new ReportedError(request.PageNo, span, note, now));
        attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
        attempt.UpdatedAt = now;
        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"aud-{Guid.NewGuid():N}",
            OccurredAt = now,
            ActorId = userId,
            ActorName = "candidate",
            Action = "writing.paper.transcription_reported",
            ResourceType = "WritingPaperAttempt",
            ResourceId = attempt.Id.ToString("N"),
            Details = JsonSerializer.Serialize(new { request.PageNo, span, note }),
        });
        await db.SaveChangesAsync(ct);
    }

    // Phone handoff

    public async Task<WritingPaperHandoffResponse> CreateHandoffAsync(string userId, Guid attemptId, CancellationToken ct)
    {
        var attempt = await LoadOwnedAsync(userId, attemptId, ct);
        var settings = await settingsService.GetAsync(ct);
        var now = clock.GetUtcNow();
        await RefreshAsync(attempt, settings, now, ct);
        EnsurePagesMayChange(attempt, settings, now);

        var expires = now.AddMinutes(settings.HandoffTokenMinutes);
        var token = handoffTokens.Issue(attempt.Id, attempt.UserId, expires);
        var baseUrl = (await runtimeSettings.GetAsync(ct)).Platform.PublicWebBaseUrl?.Trim().TrimEnd('/');
        var path = $"/paper-upload/{token}";
        return new WritingPaperHandoffResponse(token, string.IsNullOrEmpty(baseUrl) ? path : baseUrl + path, expires);
    }

    public async Task<WritingPaperHandoffStateResponse> GetHandoffStateAsync(string token, CancellationToken ct)
    {
        var (attempt, expiresAt) = await ResolveHandoffAsync(token, ct);
        var settings = await settingsService.GetAsync(ct);
        var now = clock.GetUtcNow();
        await RefreshAsync(attempt, settings, now, ct);

        var canUpload = CanChangePages(attempt, settings, now);
        var clockState = ComputeClock(attempt, now, settings.LateGraceMinutes);
        var pages = await db.WritingPaperPages.AsNoTracking()
            .Where(p => p.AttemptId == attempt.Id && !p.IsRemoved)
            .OrderBy(p => p.PageNo)
            .ToListAsync(ct);
        return new WritingPaperHandoffStateResponse(
            attempt.Id,
            canUpload ? clockState.Phase : "closed",
            canUpload ? clockState.UploadRemaining : 0,
            settings.MaxPages,
            settings.MaxTotalBytes,
            canUpload,
            pages.Select(ToPageResponse).ToList(),
            expiresAt);
    }

    public async Task<WritingPaperPageResponse> AddHandoffPageAsync(string token, WritingPaperUpload upload, CancellationToken ct)
    {
        var (attempt, _) = await ResolveHandoffAsync(token, ct);
        // A phone may add pages; replacing or removing a page that the desktop owns goes through the desktop session.
        return await AddPageCoreAsync(attempt, "phone", upload with { ReplacePageId = null }, ct);
    }

    public async Task RemoveHandoffPageAsync(string token, Guid pageId, CancellationToken ct)
    {
        var (attempt, _) = await ResolveHandoffAsync(token, ct);
        await RemovePageCoreAsync(attempt, pageId, ct);
    }

    public async Task<(Stream Content, string ContentType)> OpenHandoffPageAsync(string token, Guid pageId, CancellationToken ct)
    {
        var (attempt, _) = await ResolveHandoffAsync(token, ct);
        return await OpenPageAsync(attempt.UserId, attempt.Id, pageId, ct);
    }

    private async Task<(WritingPaperAttempt Attempt, DateTimeOffset ExpiresAt)> ResolveHandoffAsync(string token, CancellationToken ct)
    {
        if (!handoffTokens.TryValidate(token, clock.GetUtcNow(), out var attemptId, out var userId, out var expiresAt))
        {
            throw ApiException.Forbidden("writing_paper_handoff_invalid", "This upload link has expired. Please show a new QR code on your computer.");
        }
        var attempt = await db.WritingPaperAttempts.FirstOrDefaultAsync(a => a.Id == attemptId && a.UserId == userId, ct)
            ?? throw ApiException.Forbidden("writing_paper_handoff_invalid", "This upload link is no longer valid.");
        return (attempt, expiresAt);
    }

    // Internals

    private async Task<WritingPaperAttempt> LoadOwnedAsync(string userId, Guid attemptId, CancellationToken ct)
        => await db.WritingPaperAttempts.FirstOrDefaultAsync(a => a.Id == attemptId && a.UserId == userId, ct)
           ?? throw ApiException.NotFound("writing_paper_attempt_not_found", "That attempt was not found.");

    public static WritingPaperClock ComputeClock(WritingPaperAttempt attempt, DateTimeOffset now, int lateGraceMinutes)
    {
        static int Ceil(TimeSpan span) => (int)Math.Max(0, Math.Ceiling(span.TotalSeconds));

        var writingStarts = attempt.ReadingStartedAt.AddSeconds(attempt.ReadingSeconds);
        var scheduledEnd = writingStarts.AddSeconds(attempt.WritingSeconds);
        var writingEnd = attempt.WritingEndedAt ?? (now >= scheduledEnd ? scheduledEnd : (DateTimeOffset?)null);

        if (writingEnd is null)
        {
            return now < writingStarts
                ? new WritingPaperClock("reading", writingStarts, scheduledEnd, null, Ceil(writingStarts - now), attempt.WritingSeconds, attempt.UploadSeconds)
                : new WritingPaperClock("writing", writingStarts, scheduledEnd, null, 0, Ceil(scheduledEnd - now), attempt.UploadSeconds);
        }

        var uploadEnd = attempt.UploadDeadlineAt ?? writingEnd.Value.AddSeconds(attempt.UploadSeconds);
        var lateEnd = uploadEnd.AddMinutes(Math.Max(0, lateGraceMinutes));
        var phase = attempt.UploadCompletedAt is not null
            ? "closed"
            : now < uploadEnd ? "upload" : now < lateEnd ? "late_upload" : "closed";
        return new WritingPaperClock(
            phase, writingStarts, writingEnd, uploadEnd, 0, 0,
            phase == "upload" ? Ceil(uploadEnd - now) : 0);
    }

    private bool CanChangePages(WritingPaperAttempt attempt, WritingPaperSettings settings, DateTimeOffset now)
    {
        if (attempt.Status == WritingPaperStatuses.NeedsReupload)
        {
            return now < attempt.UpdatedAt.AddMinutes(Math.Max(settings.LateGraceMinutes, 60));
        }
        return attempt.Status == WritingPaperStatuses.InProgress
            && ComputeClock(attempt, now, settings.LateGraceMinutes).Phase is "upload" or "late_upload";
    }

    /// <summary>
    /// Writes the facts the clock has already made true: the instant writing ended (so the upload window is recorded)
    /// and the expiry of an attempt that never reached an upload. Idempotent; never moves a clock.
    /// </summary>
    private async Task RefreshAsync(WritingPaperAttempt attempt, WritingPaperSettings settings, DateTimeOffset now, CancellationToken ct)
    {
        if (attempt.Status != WritingPaperStatuses.InProgress) return;

        var dirty = false;
        var scheduledEnd = attempt.ReadingStartedAt.AddSeconds(attempt.ReadingSeconds + attempt.WritingSeconds);
        if (attempt.WritingEndedAt is null && now >= scheduledEnd)
        {
            attempt.WritingEndedAt = scheduledEnd;
            attempt.UploadDeadlineAt = scheduledEnd.AddSeconds(attempt.UploadSeconds);
            dirty = true;
        }

        var expired = false;
        if (ComputeClock(attempt, now, settings.LateGraceMinutes).Phase == "closed" && attempt.UploadCompletedAt is null)
        {
            attempt.Status = WritingPaperStatuses.Abandoned;
            attempt.StatusReason = "The upload time for this attempt ended before it was submitted. No assessment credit was used.";
            dirty = true;
            expired = true;
        }

        if (dirty)
        {
            attempt.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
        }

        // Nothing was uploaded, so the credit reserved at start goes back to the learner it was taken from.
        if (expired)
        {
            await WritingPaperFunding.ReleaseUnusedAsync(db, creditReservations, attempt, logger, ct);
        }
    }

    private async Task<WritingPaperAttemptResponse> BuildResponseAsync(
        WritingPaperAttempt attempt, WritingPaperSettings settings, DateTimeOffset now, CancellationToken ct)
    {
        var pages = await db.WritingPaperPages.AsNoTracking()
            .Where(p => p.AttemptId == attempt.Id && !p.IsRemoved)
            .OrderBy(p => p.PageNo)
            .ToListAsync(ct);
        var clockState = ComputeClock(attempt, now, settings.LateGraceMinutes);
        var (state, message, nextAction) = Describe(attempt, clockState, settings, now);
        var phase = clockState.Phase;
        if (attempt.Status == WritingPaperStatuses.NeedsReupload) phase = "upload";
        else if (attempt.Status != WritingPaperStatuses.InProgress) phase = "closed";

        return new WritingPaperAttemptResponse(
            Id: attempt.Id,
            ScenarioId: attempt.ScenarioId,
            Profession: attempt.Profession,
            State: state,
            Phase: phase,
            ServerNow: now,
            ReadingStartedAt: attempt.ReadingStartedAt,
            WritingStartsAt: clockState.WritingStartsAt,
            WritingEndsAt: attempt.WritingEndedAt ?? clockState.WritingStartsAt.AddSeconds(attempt.WritingSeconds),
            UploadEndsAt: clockState.UploadEndsAt,
            ReadingSeconds: attempt.ReadingSeconds,
            WritingSeconds: attempt.WritingSeconds,
            UploadSeconds: attempt.UploadSeconds,
            ReadingSecondsRemaining: clockState.ReadingRemaining,
            WritingSecondsRemaining: clockState.WritingRemaining,
            UploadSecondsRemaining: clockState.UploadRemaining,
            Pages: pages.Select(ToPageResponse).ToList(),
            MaxPages: settings.MaxPages,
            MaxTotalBytes: settings.MaxTotalBytes,
            SubmissionId: attempt.SubmissionId,
            Message: message,
            NextAction: nextAction,
            SubmittedLate: attempt.SubmittedLate,
            UploadCompletedAt: attempt.UploadCompletedAt,
            TranscriptAvailable: !string.IsNullOrWhiteSpace(attempt.TranscriptText)
                && attempt.VerificationState is WritingPaperVerification.Passed or WritingPaperVerification.Approved or WritingPaperVerification.Corrected
                    or WritingPaperVerification.PhotoChecked or WritingPaperVerification.CandidateConfirmed or WritingPaperVerification.OwnerConfirmed);
    }

    private static (string State, string? Message, string? NextAction) Describe(
        WritingPaperAttempt attempt, WritingPaperClock clockState, WritingPaperSettings settings, DateTimeOffset now)
    {
        switch (attempt.Status)
        {
            case WritingPaperStatuses.InProgress:
                return clockState.Phase switch
                {
                    "reading" => ("reading",
                        "Read the case notes and the task. Highlighting becomes available when Writing time starts.",
                        null),
                    "writing" => ("writing",
                        "Write your letter on your own paper. Keep the case notes open while you write.",
                        "Finish Writing & Upload when your letter is complete."),
                    "upload" => ("upload",
                        "Writing time has ended. Photograph each handwritten page in order. This upload time does not extend the Writing test.",
                        "Add your pages, then Preview & Submit."),
                    "late_upload" => ("late_upload",
                        "Your upload window has ended, but your letter is safe. You can still upload your completed pages. They will be marked as a late upload, and your result is not affected.",
                        "Add your pages, then Preview & Submit."),
                    _ => ("abandoned", "This attempt was not submitted. No assessment credit was used.", null),
                };
            case WritingPaperStatuses.Checking:
                return ("checking_image", "Your submission is being prepared for Writing assessment.", "No action is needed.");
            case WritingPaperStatuses.ReadingHandwriting:
                return ("reading_handwriting", "We are reading your handwriting.", "No action is needed.");
            case WritingPaperStatuses.Held:
            case WritingPaperStatuses.NeedsConfirmation:
            case WritingPaperStatuses.AwaitingWordReview:
                // One neutral status for every internal review (owner directive 13 Nov 2026): no guessed words, no edit control, no
                // candidate step. The attempt really is being worked on: a held or legacy letter is picked up by the sweep, and a letter
                // waiting on the owner has an open task on the Admin Home with an alert.
                return ("handwriting_review",
                    "We are reviewing your handwriting to ensure an accurate assessment.",
                    "No action is needed. Your pages are safe, and your assessment will open here as soon as it is ready.");
            case WritingPaperStatuses.NeedsReupload:
                return ("needs_reupload",
                    attempt.StatusReason ?? "We could not read part of your page clearly. Please retake this photo before submitting.",
                    "Replace the affected page and submit again. You will not be charged again.");
            // A completed letter keeps the learner state the apps already know: with a submission they open its result page.
            case WritingPaperStatuses.Assessing:
            case WritingPaperStatuses.Completed:
                return ("assessing",
                    "Your handwritten letter has been submitted successfully. You can check its assessment status here.",
                    "You may leave this screen. Check My Writing Submissions for the result.");
            case WritingPaperStatuses.Delayed:
                return ("temporary_delay",
                    "This is taking longer than usual. Your pages are safe and we will keep trying automatically.",
                    "No action is needed.");
            case WritingPaperStatuses.AssessmentFailed:
            {
                // The letter was submitted and saved, but its assessment stopped: say so, truthfully, with the supported next step.
                var (failedMessage, failedNext) = WritingPaperAssessmentSync.Describe(attempt.LastErrorCode);
                return ("unable_to_assess", failedMessage, failedNext);
            }
            case WritingPaperStatuses.Unable:
                return ("unable_to_assess",
                    attempt.StatusReason ?? "We could not assess this submission. No credit has been used and your pages are saved.",
                    "Please contact support, or start a new attempt.");
            default:
                return ("abandoned", attempt.StatusReason ?? "This attempt was not submitted. No assessment credit was used.", null);
        }
    }

    private static WritingPaperPageResponse ToPageResponse(WritingPaperPage page)
        => new(page.Id, page.PageNo, page.ContentType, page.Bytes, page.Width, page.Height,
            page.Source, page.QualityState, page.QualityMessage, page.UploadedAt);

    // File sniffing and quality

    internal sealed record FileSniff(string Kind, string ContentType, string Extension);

    internal static FileSniff SniffFile(byte[] b)
    {
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return new("jpeg", "image/jpeg", "jpg");
        if (b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 && b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A)
            return new("png", "image/png", "png");
        if (b.Length >= 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P')
            return new("webp", "image/webp", "webp");
        if (b.Length >= 5 && b[0] == '%' && b[1] == 'P' && b[2] == 'D' && b[3] == 'F' && b[4] == '-') return new("pdf", "application/pdf", "pdf");
        if (b.Length >= 12 && b[4] == 'f' && b[5] == 't' && b[6] == 'y' && b[7] == 'p')
        {
            var brand = System.Text.Encoding.ASCII.GetString(b, 8, 4).ToLowerInvariant();
            if (brand is "heic" or "heix" or "hevc" or "hevx" or "heim" or "heis" or "mif1" or "msf1" or "heif") return new("heic", "image/heic", "heic");
        }
        return new("unknown", "application/octet-stream", "bin");
    }

    /// <summary>Header-only image size (no imaging library): JPEG SOF, PNG IHDR, WebP VP8/VP8L/VP8X. Null when unknown.</summary>
    internal static (int? Width, int? Height)? ImageSize(byte[] b, string kind)
    {
        try
        {
            if (kind == "png" && b.Length >= 24)
            {
                var w = (b[16] << 24) | (b[17] << 16) | (b[18] << 8) | b[19];
                var h = (b[20] << 24) | (b[21] << 16) | (b[22] << 8) | b[23];
                return w > 0 && h > 0 ? (w, h) : null;
            }
            if (kind == "jpeg")
            {
                var i = 2;
                while (i + 9 < b.Length)
                {
                    if (b[i] != 0xFF) { i++; continue; }
                    var marker = b[i + 1];
                    if (marker == 0xFF) { i++; continue; }
                    if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                    {
                        var h = (b[i + 5] << 8) | b[i + 6];
                        var w = (b[i + 7] << 8) | b[i + 8];
                        return w > 0 && h > 0 ? (w, h) : null;
                    }
                    if (marker is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7)) { i += 2; continue; }
                    var len = (b[i + 2] << 8) | b[i + 3];
                    if (len < 2) return null;
                    i += 2 + len;
                }
                return null;
            }
            if (kind == "webp" && b.Length >= 30)
            {
                var fourCc = System.Text.Encoding.ASCII.GetString(b, 12, 4);
                if (fourCc == "VP8X") return (1 + (b[24] | (b[25] << 8) | (b[26] << 16)), 1 + (b[27] | (b[28] << 8) | (b[29] << 16)));
                if (fourCc == "VP8 ") return ((b[26] | (b[27] << 8)) & 0x3FFF, (b[28] | (b[29] << 8)) & 0x3FFF);
                if (fourCc == "VP8L") { var bits = b[21] | (b[22] << 8) | (b[23] << 16) | (b[24] << 24); return (1 + (bits & 0x3FFF), 1 + ((bits >> 14) & 0x3FFF)); }
            }
        }
        catch (IndexOutOfRangeException)
        {
            return null;
        }
        return null;
    }

    private const string RetakeMessage = "We could not read part of your page clearly. Please retake this photo before submitting.";

    /// <summary>Server-side image preflight. Deliberately conservative: a false "retake" costs the candidate time, so only plainly unusable files are refused.</summary>
    internal static (string Quality, string? Message) AssessQuality(string kind, int bytes, int? width, int? height, string? clientQuality)
    {
        if (kind == "pdf") return ("ok", null);

        if (width is { } w && height is { } h)
        {
            var longEdge = Math.Max(w, h);
            var shortEdge = Math.Min(w, h);
            if (longEdge < Tunables.WritingLeftPaperPhotoRetakeLongEdge.Value || shortEdge < Tunables.WritingLeftPaperPhotoRetakeShortEdge.Value) return ("retake", RetakeMessage);
            if (longEdge < Tunables.WritingLeftPaperPhotoWarnLongEdge.Value) return ("warn", "This photo is small. Move closer so every handwritten line is clear.");
        }
        if (bytes < Tunables.WritingLeftPaperPhotoMinKb.Value * 1024) return ("retake", "This page looks empty or too small. Please photograph the full handwritten page.");
        if (string.Equals(clientQuality, "warn", StringComparison.OrdinalIgnoreCase))
        {
            return ("warn", "Use good lighting. Make sure the full page and every handwritten line are visible.");
        }
        return ("ok", null);
    }

    private static string? Truncate(string? value, int max)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim().Length <= max ? value.Trim() : value.Trim()[..max];

    // Flags JSON (shared with processing + admin)

    internal sealed record ReportedError(int? PageNo, string? Span, string? Note, DateTimeOffset At);

    internal sealed class FlagsDocument
    {
        public List<PaperSpan> Flags { get; set; } = [];
        public List<PaperSpan> CrossedOut { get; set; } = [];
        public List<ReportedError> Reports { get; set; } = [];
        public double DriftPercent { get; set; }
        public bool SecondReadAvailable { get; set; }
        /// <summary>How each page's second read ended (finish reason, budget, thinking), for the gate and the admin view.</summary>
        public List<SecondReadEvidence> SecondReads { get; set; } = [];
        /// <summary>The pages whose transcript came from the second read; on every other page it is read 1.</summary>
        public List<int> SecondReadPages { get; set; } = [];
        /// <summary>This letter's result was replaced after the fact: the candidate is told once, when the new grade lands.</summary>
        public bool NotifyLearnerOnGrade { get; set; }
        /// <summary>A person looked at this transcript against the pages (admin approve); an automatic approval leaves it false.</summary>
        public bool AdminConfirmed { get; set; }

        // Booklet-text incident controls (owner brief 10 Nov 2026)

        /// <summary>Every span left out of the transcript as not the candidate's writing (printed booklet text, printed lines, a page that is not part of the letter).</summary>
        public List<PaperSpan> Excluded { get; set; } = [];
        /// <summary>Per page: what the second read saw (each line's origin and position, the page kind and legibility).</summary>
        public List<PageProvenance> Provenance { get; set; } = [];
        /// <summary>Every photo check run on this letter, newest last.</summary>
        public List<SourceCheckRecord> SourceChecks { get; set; } = [];
        /// <summary>What the candidate is asked to check while the letter waits at "Check your transcript".</summary>
        public List<ConfirmationItem> ConfirmationItems { get; set; } = [];
        public int ConfirmRound { get; set; }
        /// <summary>The candidate's last submitted text (shown again when a round was not confirmed).</summary>
        public string? CandidateDraft { get; set; }
        public PendingText? PendingConfirmation { get; set; }
        public PendingText? PendingCorrection { get; set; }
        /// <summary>Every candidate check and correction, with its outcome.</summary>
        public List<CandidateRound> CandidateRounds { get; set; } = [];
        /// <summary>Fresh grades the feedback check asked for (feedback that criticised text the candidate did not write).</summary>
        public int FeedbackGateBlocks { get; set; }
        /// <summary>When admins were told this letter's result is held (one alert per letter).</summary>
        public DateTimeOffset? HoldAlertedAt { get; set; }
        /// <summary>Set when the pages were assembled in the order printed on the booklet rather than the upload order.</summary>
        public string? PageOrderNote { get; set; }

        // Owner word review (owner directive 13 Nov 2026)

        /// <summary>The word-level task for the owner, or null when no word was ever left unresolved. Replaces the candidate check below.</summary>
        public WordReviewState? WordReview { get; set; }
        /// <summary>The blind re-read rounds already spent on this letter's unclear words (bounded by writing.paper_resolve_max_rounds).</summary>
        public int ResolveRounds { get; set; }
        /// <summary>The photo check could not run after the retries: one alert to the owner per letter.</summary>
        public DateTimeOffset? CheckOutageAlertedAt { get; set; }
        /// <summary>Words settled inside the pipeline (blind re-read or verified memory), kept as the audit of what was changed and why.</summary>
        public List<WordReviewItem> AutoResolved { get; set; } = [];
        /// <summary>Readings that could not be confirmed and were not put to the owner (beyond the cap, review off, or handwriting the photo check says may be missing): named to the grader.</summary>
        public List<string> UnconfirmedNotes { get; set; } = [];
    }

    /// <summary>
    /// Clears what a set of earlier photos raised, so a fresh upload on the same attempt starts clean (13 Nov 2026): the old candidate-check
    /// leftovers, any open word-review task (cancelled, kept as history) and the resolve rounds. Reads, provenance and photo-check history stay.
    /// </summary>
    internal static void ResetReviewState(FlagsDocument flags, DateTimeOffset now)
    {
        if (flags.WordReview is { Status: "open" } open)
        {
            open.Status = "cancelled";
            open.ResolvedAt = now;
        }
        flags.ConfirmationItems = [];
        flags.ConfirmRound = 0;
        flags.CandidateDraft = null;
        flags.PendingConfirmation = null;
        flags.PendingCorrection = null;
        flags.ResolveRounds = 0;
        flags.CheckOutageAlertedAt = null;
        flags.AutoResolved = [];
        flags.UnconfirmedNotes = [];
    }

    internal sealed record SecondReadEvidence(
        Guid PageId, int PageNo, string? FinishReason, bool Complete, int BudgetTokens, int ReasoningTokens, int Calls, DateTimeOffset At);

    internal sealed record PageProvenance(
        Guid PageId, int PageNo, string? Kind, bool? Readable, List<string> Issues, string? PrintedPageNumber, List<PaperReadLine> Lines);

    /// <param name="Mode">machine | candidate | correction.</param>
    /// <param name="Outcome">verified | needs_candidate | unavailable | confirmed | not_confirmed.</param>
    internal sealed record SourceCheckRecord(
        string Mode,
        string Verdict,
        string Outcome,
        List<PaperCheckItem> Asked,
        List<PaperSourceCheckFinding> NotHandwritten,
        List<PaperSourceCheckMissing> Missing,
        List<PaperSourceCheckItemResult> Items,
        List<string> RemovedAsPrinted,
        string? Notes,
        string? Model,
        DateTimeOffset At);

    internal sealed record ConfirmationItem(int Page, string Text, string Note);

    internal sealed record PendingText(string Text, string? Note, DateTimeOffset At);

    /// <param name="Kind">confirmation | correction.</param>
    /// <param name="Outcome">submitted | accepted | not_confirmed | applied | held.</param>
    internal sealed record CandidateRound(string Kind, DateTimeOffset At, int ChangedWords, int ChangedPercent, string Outcome, string? Message);

    internal static FlagsDocument ReadFlags(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new FlagsDocument();
        try
        {
            return JsonSerializer.Deserialize<FlagsDocument>(json) ?? new FlagsDocument();
        }
        catch (JsonException)
        {
            return new FlagsDocument();
        }
    }
}

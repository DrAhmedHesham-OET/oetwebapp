using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Entitlements;

namespace OetLearner.Api.Services.Billing;

/// <summary>
/// Admin control of the OET exam FORMAT (Computer-Based or Paper-Based), owner change request "Admin control of OET exam format"
/// (5 Dec 2026). The format is the learner's saved exam mode (<c>LearnerGoal.TargetExamMode</c>), separate from the exam TYPE
/// (OET, IELTS, PTE = <c>ExamTypeCode</c>). It decides which website practice the learner is offered: Computer-Based gets the website
/// Listening and Reading exams their packages include, Paper-Based does not.
///
/// <para>
/// Two entry points, one write path: <see cref="ChangeAsync"/> (Change Exam Format on an existing access record, with the old and new
/// format confirmed first) and <see cref="ApplyForGrantAsync"/> (the Exam Format picked while booking or granting a package). Both write
/// through <see cref="LearnerService.PatchGoalsAsync"/>, the one choke point that already creates the goal row under its lock,
/// refuses a NEW Paper-Based choice for a profession other than Medicine and Nursing (<see cref="ExamFormatPolicy"/>) and tops up the
/// website Listening and Reading exams for a Computer-Based learner exactly once.
/// </para>
///
/// <para>
/// In-place by construction: nothing here touches a subscription, an access start or end date, a status, a credit balance, a usage row or a
/// payment record, and nothing charges, extends or reactivates. The only ledger effect is the idempotent Listening/Reading top-up a move to
/// Computer-Based earns. Moving to Paper-Based removes nothing (balances stay, the Paper-Based surfaces apply). Every real change writes one
/// <see cref="AuditAction"/> audit event (operator, timestamp, old and new format) in the same save as the goal.
/// </para>
/// </summary>
public sealed class ExamFormatChangeService(
    LearnerDbContext db,
    LearnerService learnerService,
    TimeProvider timeProvider,
    ILogger<ExamFormatChangeService> logger,
    IAiPackageCreditService? aiPackageCreditService = null)
{
    public const string AuditAction = "Exam Format Changed";

    private static readonly SubscriptionStatus[] LiveStatuses =
    {
        SubscriptionStatus.Active,
        SubscriptionStatus.Trial,
        SubscriptionStatus.FreezeRequested,
        SubscriptionStatus.Frozen,
    };

    /// <summary>The saved mode as a format: <c>paper</c>, <c>computer</c> (also OET@Home), or null when the learner has not chosen one.</summary>
    public static string? FormatOf(string? mode)
        => ExamFormatPolicy.IsPaper(mode) ? ExamFormatPolicy.Paper
            : CourseBundlePolicy.IsComputerExamMode(mode) ? ExamFormatPolicy.Computer
            : null;

    private static string Label(string? format)
        => format switch
        {
            ExamFormatPolicy.Paper => "Paper-Based",
            ExamFormatPolicy.Computer => "Computer-Based",
            _ => "Not set",
        };

    private static string NormalizeTarget(string? target)
    {
        var format = (target ?? string.Empty).Trim().ToLowerInvariant();
        return format is ExamFormatPolicy.Computer or ExamFormatPolicy.Paper
            ? format
            : throw ApiException.Validation(
                "exam_format_invalid",
                "Exam format must be 'computer' or 'paper'.",
                [new ApiFieldError("targetFormat", "exam_format_invalid", "Choose Computer-Based or Paper-Based.")]);
    }

    /// <summary>The learner's current format, profession, eligibility and live packages; with <paramref name="target"/> also what the change would do.</summary>
    public async Task<AdminExamFormatDto> GetAsync(string userId, string? target, CancellationToken ct)
    {
        var learner = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw ApiException.NotFound("user_not_found", "User not found.");
        var goal = await db.Goals.AsNoTracking()
            .Where(g => g.UserId == userId)
            .Select(g => new { g.TargetExamMode, g.ProfessionId })
            .FirstOrDefaultAsync(ct);

        // The registered profession is the one checkout and fulfilment use; the goal's own is only the fallback for an account without one.
        var professionId = string.IsNullOrWhiteSpace(learner.ActiveProfessionId) ? goal?.ProfessionId : learner.ActiveProfessionId;
        var current = FormatOf(goal?.TargetExamMode);

        var now = timeProvider.GetUtcNow();
        var subscriptions = await db.Subscriptions.AsNoTracking()
            .Where(s => s.UserId == userId
                && s.PlanId != Subscription.StandaloneAddonPlanId
                && LiveStatuses.Contains(s.Status)
                && (s.ExpiresAt == null || s.ExpiresAt > now))
            .OrderByDescending(s => s.ChangedAt)
            .ToListAsync(ct);
        var planCodes = subscriptions.Select(s => s.PlanId).Distinct().ToList();
        var planNames = await db.BillingPlans.AsNoTracking()
            .Where(p => planCodes.Contains(p.Code))
            .Select(p => new { p.Code, p.Name })
            .ToListAsync(ct);
        var nameByCode = planNames
            .GroupBy(p => p.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase);
        var packages = subscriptions
            .Select(s => new AdminExamFormatPackageDto(
                s.Id,
                s.PlanId,
                nameByCode.TryGetValue(s.PlanId, out var name) ? name : s.PlanId,
                s.Status.ToString(),
                s.StartedAt,
                s.ExpiresAt))
            .ToList();

        var lastChange = await db.AuditEvents.AsNoTracking()
            .Where(a => a.Action == AuditAction && a.ResourceType == "UserAccess" && a.ResourceId == userId)
            .OrderByDescending(a => a.OccurredAt)
            .Select(a => new AdminExamFormatLastChangeDto(a.ActorName, a.OccurredAt, a.Details))
            .FirstOrDefaultAsync(ct);

        return new AdminExamFormatDto(
            userId,
            professionId,
            ProfessionLabel(professionId),
            current,
            Label(current),
            ExamFormatPolicy.FormatsFor(professionId),
            packages,
            lastChange,
            string.IsNullOrWhiteSpace(target) ? null : BuildPreview(current, NormalizeTarget(target), professionId, packages.Count));
    }

    private static string ProfessionLabel(string? professionId)
        => string.IsNullOrWhiteSpace(professionId)
            ? "Not set"
            : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(professionId.Trim().Replace('-', ' ').Replace('_', ' ').ToLowerInvariant());

    private static AdminExamFormatPreviewDto BuildPreview(string? current, string target, string? professionId, int livePackages)
    {
        string? blockedCode = null;
        string? blockedMessage = null;
        if (target == current)
        {
            blockedCode = "exam_format_unchanged";
            blockedMessage = $"This learner is already {Label(current)}.";
        }
        else if (target == ExamFormatPolicy.Paper && !ExamFormatPolicy.IsPaperEligible(professionId))
        {
            blockedCode = "paper_not_available_for_profession";
            blockedMessage = "Paper-Based is only available for Medicine and Nursing. This profession is Computer-Based only.";
        }

        var effects = new List<string>();
        if (target == ExamFormatPolicy.Computer)
        {
            effects.Add(livePackages > 0
                ? "The website Listening and Reading exams that the learner's active packages include are added once, for the same access window. Exams already granted are never added twice."
                : "The learner has no active package. The format is saved and applies to any access they hold later.");
        }
        else
        {
            effects.Add("Website Listening and Reading exams are no longer offered. Balances already held are kept; nothing is removed, refunded or recharged.");
        }

        effects.Add("The package, access start and end dates, status, balances, usage history and payment records are not changed. Nothing is charged, extended or reactivated.");
        return new AdminExamFormatPreviewDto(current, Label(current), target, Label(target), blockedCode is null, blockedCode, blockedMessage, effects);
    }

    /// <summary>
    /// Legacy Paper-Based accounts outside Medicine and Nursing (management review 8 Dec 2026: the owner chose that the agent finds them on the
    /// server instead of handling the appendix e-mail list). Read-only. <c>eligible</c> rows hold a live PAID package (a trial is not paid) and
    /// are the ones the audited Change Exam Format may move to Computer-Based; the rest are listed with the reason they are skipped. Nothing here
    /// changes an account: conversion stays the one audited write path, <see cref="ChangeAsync"/>.
    /// </summary>
    public async Task<object> ListLegacyPaperAccountsAsync(CancellationToken ct)
    {
        var goals = await db.Goals.AsNoTracking()
            .Where(g => g.TargetExamMode != null)
            .Select(g => new { g.UserId, g.TargetExamMode, g.ProfessionId })
            .ToListAsync(ct);
        var paperGoals = goals.Where(g => ExamFormatPolicy.IsPaper(g.TargetExamMode)).DistinctBy(g => g.UserId).ToList();
        var userIds = paperGoals.Select(g => g.UserId).Distinct().ToList();

        var professions = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var chunk in userIds.Chunk(500))
        {
            foreach (var u in await db.Users.AsNoTracking().Where(u => chunk.Contains(u.Id)).Select(u => new { u.Id, u.ActiveProfessionId }).ToListAsync(ct))
            {
                professions[u.Id] = u.ActiveProfessionId;
            }
        }

        var now = timeProvider.GetUtcNow();
        var subs = new List<(string UserId, SubscriptionStatus Status)>();
        foreach (var chunk in userIds.Chunk(500))
        {
            subs.AddRange((await db.Subscriptions.AsNoTracking()
                    .Where(s => chunk.Contains(s.UserId)
                        && s.PlanId != Subscription.StandaloneAddonPlanId
                        && LiveStatuses.Contains(s.Status)
                        && (s.ExpiresAt == null || s.ExpiresAt > now))
                    .Select(s => new { s.UserId, s.Status })
                    .ToListAsync(ct))
                .Select(s => (s.UserId, s.Status)));
        }

        var rows = paperGoals
            .Where(g => professions.ContainsKey(g.UserId))
            .Select(g =>
            {
                // The registered profession is the one checkout and fulfilment use, as in GetAsync.
                var professionId = string.IsNullOrWhiteSpace(professions[g.UserId]) ? g.ProfessionId : professions[g.UserId];
                var live = subs.Where(s => s.UserId == g.UserId).ToList();
                var paid = live.Count(s => s.Status != SubscriptionStatus.Trial);
                var reason = ExamFormatPolicy.IsPaperEligible(professionId) ? "paper_allowed_for_profession"
                    : paid > 0 ? null
                    : live.Count > 0 ? "trial_only"
                    : "no_live_package";
                return new
                {
                    userId = g.UserId,
                    professionId,
                    livePaidPackages = paid,
                    eligible = reason is null,
                    skipReason = reason,
                };
            })
            .Where(r => r.skipReason != "paper_allowed_for_profession")
            .OrderBy(r => r.professionId).ThenBy(r => r.userId)
            .ToList();

        return new
        {
            generatedAt = now,
            eligible = rows.Count(r => r.eligible),
            skipped = rows.Count(r => !r.eligible),
            byProfession = rows.Where(r => r.eligible)
                .GroupBy(r => r.professionId ?? "not_set")
                .Select(g => new { professionId = g.Key, count = g.Count() })
                .OrderBy(g => g.professionId)
                .ToList(),
            rows,
        };
    }

    /// <summary>
    /// Change Exam Format on the learner's existing access. Refuses when nothing would change or when Paper-Based is chosen for a profession
    /// other than Medicine and Nursing; moving a legacy Paper-Based learner to Computer-Based is always allowed.
    /// </summary>
    public async Task<AdminExamFormatChangeResult> ChangeAsync(
        string adminId, string adminName, string userId, AdminExamFormatChangeRequest request, CancellationToken ct)
    {
        var target = NormalizeTarget(request.TargetFormat);
        var before = await GetAsync(userId, target, ct);

        // The admin confirmed the OLD format on screen: if it moved since, nothing is applied on a stale confirmation.
        if (request.ExpectedCurrentFormat is not null && FormatOf(request.ExpectedCurrentFormat) != before.CurrentFormat)
        {
            throw ApiException.Conflict(
                "exam_format_changed",
                $"The exam format is now {before.CurrentFormatLabel}. Reload and review the change again.");
        }

        ThrowIfBlocked(before.Preview!);
        var topUpFailed = await CommitAsync(adminId, adminName, userId, target, before, "Change Exam Format", request.Reason, ct);

        var after = await GetAsync(userId, null, ct);
        var last = after.LastChange!;
        return new AdminExamFormatChangeResult(before.CurrentFormat, target, last.Operator, last.ChangedAt, topUpFailed, after);
    }

    /// <summary>
    /// The Exam Format picked while booking or granting a package: applied the moment the grant is saved, so the learner's profile needs no
    /// separate visit. Already in that format is a no-op; Paper-Based for another profession is refused with the same validation code.
    /// </summary>
    public async Task ApplyForGrantAsync(
        string adminId, string adminName, string userId, string format, string planCode, CancellationToken ct)
    {
        var target = NormalizeTarget(format);
        var before = await GetAsync(userId, target, ct);
        if (before.Preview!.BlockedCode == "exam_format_unchanged")
        {
            return;
        }

        ThrowIfBlocked(before.Preview);
        await CommitAsync(adminId, adminName, userId, target, before, $"package grant {planCode}", null, ct);
    }

    private static void ThrowIfBlocked(AdminExamFormatPreviewDto preview)
    {
        if (preview.BlockedCode is null)
        {
            return;
        }

        throw preview.BlockedCode == "paper_not_available_for_profession"
            ? ExamFormatPolicy.PaperNotAvailable()
            : ApiException.Validation(preview.BlockedCode, preview.BlockedMessage ?? "The exam format cannot be changed.");
    }

    /// <returns>True when the Listening/Reading top-up of a move to Computer-Based could not complete (the format itself IS saved).</returns>
    private async Task<bool> CommitAsync(
        string adminId, string adminName, string userId, string target, AdminExamFormatDto before, string source, string? reason, CancellationToken ct)
    {
        var reasonText = string.IsNullOrWhiteSpace(reason) ? string.Empty : $"; reason: {reason.Trim()}";
        var audit = new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = timeProvider.GetUtcNow(),
            ActorId = adminId,
            ActorName = adminName,
            Action = AuditAction,
            ResourceType = "UserAccess",
            ResourceId = userId,
            Details = $"Exam format {Label(before.CurrentFormat)} -> {Label(target)} for {userId} (profession {before.ProfessionLabel}; {source}). "
                + $"Packages, access dates, status, balances, usage and payments unchanged: {(before.Packages.Count == 0 ? "no active package" : string.Join(", ", before.Packages.Select(p => p.PlanCode)))}{reasonText}",
        };

        // Staged first so the goal change and its audit entry commit in the same SaveChanges inside PatchGoalsAsync.
        db.AuditEvents.Add(audit);
        try
        {
            await learnerService.PatchGoalsAsync(
                userId,
                new PatchGoalsRequest(null, null, null, null, null, null, null, null, null, null, null, null, null, null, TargetExamMode: target),
                ct);
        }
        catch
        {
            db.Entry(audit).State = EntityState.Detached;
            throw;
        }

        if (target != ExamFormatPolicy.Computer || aiPackageCreditService is null)
        {
            return false;
        }

        // PatchGoalsAsync already tried the top-up and swallows a ledger failure; this idempotent retry is what tells the admin if it still fails.
        try
        {
            await aiPackageCreditService.EnsureBundleListeningReadingAsync(userId, ct);
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Exam format of learner {UserId} was changed to Computer-Based but the Listening/Reading top-up did not complete.", userId);
            return true;
        }
    }
}

/// <summary>Change Exam Format. <paramref name="ExpectedCurrentFormat"/> is the format the admin saw ("none" when unset) and guards a stale confirmation.</summary>
public sealed record AdminExamFormatChangeRequest(string TargetFormat, string? Reason = null, string? ExpectedCurrentFormat = null);

public sealed record AdminExamFormatDto(
    string UserId,
    string? ProfessionId,
    string ProfessionLabel,
    string? CurrentFormat,
    string CurrentFormatLabel,
    IReadOnlyList<string> AllowedFormats,
    IReadOnlyList<AdminExamFormatPackageDto> Packages,
    AdminExamFormatLastChangeDto? LastChange,
    AdminExamFormatPreviewDto? Preview);

public sealed record AdminExamFormatPackageDto(
    string SubscriptionId,
    string PlanCode,
    string PlanName,
    string Status,
    DateTimeOffset StartedAt,
    DateTimeOffset? ExpiresAt);

public sealed record AdminExamFormatLastChangeDto(string Operator, DateTimeOffset ChangedAt, string? Details);

public sealed record AdminExamFormatPreviewDto(
    string? From,
    string FromLabel,
    string To,
    string ToLabel,
    bool Allowed,
    string? BlockedCode,
    string? BlockedMessage,
    IReadOnlyList<string> Effects);

public sealed record AdminExamFormatChangeResult(
    string? From,
    string To,
    string Operator,
    DateTimeOffset ChangedAt,
    bool ListeningReadingTopUpFailed,
    AdminExamFormatDto State);

using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Security;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Owner brief of 3 Nov 2026, section 03: audit accounts for premature submissions and for start charges with no letter behind
/// them, and correct a confirmed one. Reads on an admin click; the only write is restoring one charge on an explicit, audited click.
/// A premature letter is listed for a human decision (a short letter can be a choice), so it is never corrected automatically.
/// </summary>
public static class WritingAttemptAuditEndpoints
{
    private static readonly TimeSpan Window = TimeSpan.FromDays(180);
    private static readonly Regex SignOff = new(@"yours\s+(sincerely|faithfully)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public sealed record RestoreCreditRequest(string UserId, string ReferenceId);

    public static IEndpointRouteBuilder MapWritingAttemptAuditEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/writing/attempt-audit")
            .RequireAuthorization("AdminOnly")
            .RequireRateLimiting("PerUser")
            .WithTags("WritingAttemptAudit");
        group.MapGet("", ReadAsync).RequireAuthorization("AdminBillingRead");
        group.MapPost("/restore-credit", RestoreAsync).WithAdminWrite("AdminBillingRefundWrite");
        return app;
    }

    private static async Task<IResult> ReadAsync(LearnerDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var since = clock.GetUtcNow() - Window;

        var early = await db.WritingSubmissions.AsNoTracking()
            .Where(s => s.SubmittedAt >= since && s.InputSource == "editor" && s.Mode != "mock"
                && s.TimeSpentSeconds >= 300 && s.TimeSpentSeconds <= 2340)
            .OrderByDescending(s => s.SubmittedAt)
            .Select(s => new { s.Id, s.UserId, s.ScenarioId, s.SubmittedAt, s.TimeSpentSeconds, s.WordCount, s.Status, s.LetterContent })
            .ToListAsync(ct);
        var unfinished = early.Where(s => !SignOff.IsMatch(s.LetterContent)).ToList();

        var debits = await db.AiPackageCreditTransactions.AsNoTracking()
            .Where(t => t.Reason == AiPackageCreditReason.GradingDeduct && t.CreatedAt >= since && t.ReferenceId != null && t.ReferenceId.StartsWith("writing-v2:"))
            .OrderByDescending(t => t.CreatedAt)
            .Select(t => new { t.UserId, t.ReferenceId, t.CreatedAt, Credits = -(t.SharedCreditsDelta + t.FlexibleCreditsDelta + t.WritingOnlyCreditsDelta) })
            .ToListAsync(ct);
        var userIds = debits.Select(d => d.UserId).Concat(unfinished.Select(s => s.UserId)).Distinct().ToList();
        var emails = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Email, ct);
        var letters = await db.WritingSubmissions.AsNoTracking()
            .Where(s => userIds.Contains(s.UserId) && s.Mode != "mock")
            .Select(s => new { s.UserId, s.ScenarioId, s.CreatedAt, s.Status })
            .ToListAsync(ct);
        var drafts = await db.WritingDraftsV2.AsNoTracking()
            .Where(d => userIds.Contains(d.UserId) && d.Mode == "practice")
            .Select(d => new { d.UserId, d.ScenarioId, d.Status, d.WordCount })
            .ToListAsync(ct);
        var refunds = (await db.AiPackageCreditTransactions.AsNoTracking()
            .Where(t => t.ReferenceId != null && t.ReferenceId.StartsWith(RefundPrefix))
            .Select(t => t.ReferenceId!)
            .ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);

        var unused = new List<object>();
        foreach (var debit in debits)
        {
            if (!TryScenario(debit.ReferenceId!, out var scenarioId)) continue;
            if (letters.Any(l => l.UserId == debit.UserId && l.ScenarioId == scenarioId && l.CreatedAt >= debit.CreatedAt.AddMinutes(-1))) continue;
            var draft = drafts.FirstOrDefault(d => d.UserId == debit.UserId && d.ScenarioId == scenarioId);
            if ((draft?.WordCount ?? 0) > 0) continue;
            unused.Add(new
            {
                debit.UserId,
                email = emails.GetValueOrDefault(debit.UserId),
                debit.ReferenceId,
                scenarioId,
                chargedAt = debit.CreatedAt,
                debit.Credits,
                // The defect pattern: the task already had a graded letter, so this charge came from reopening it.
                reopenedGradedTask = letters.Any(l => l.UserId == debit.UserId && l.ScenarioId == scenarioId && l.CreatedAt < debit.CreatedAt && l.Status == WritingSubmissionStatuses.Graded),
                // A refund whose draft clean-up did not finish stays open so the Restore click can complete it.
                restored = refunds.Contains(RefundPrefix + debit.ReferenceId) && draft?.Status != WritingDraftStatuses.Active,
            });
        }

        return Results.Ok(new
        {
            generatedAt = clock.GetUtcNow(),
            unfinishedLetters = unfinished.Select(s => new
            {
                submissionId = s.Id,
                s.UserId,
                email = emails.GetValueOrDefault(s.UserId),
                s.SubmittedAt,
                s.TimeSpentSeconds,
                s.WordCount,
                s.Status,
            }),
            unusedCharges = unused,
        });
    }

    /// <summary>
    /// Restores one start charge that has no letter behind it and removes the empty draft it opened, so the task next opens at the
    /// Start New Attempt step with a full clock. The original charge row stays for the ledger, so a later start on that same task
    /// reads as paid: at most one free letter on that task, accepted as part of the correction.
    /// </summary>
    private static async Task<IResult> RestoreAsync(
        [FromBody] RestoreCreditRequest request,
        LearnerDbContext db,
        IAiPackageCreditService credits,
        TimeProvider clock,
        HttpContext http,
        CancellationToken ct)
    {
        if (!TryScenario(request.ReferenceId, out var scenarioId) || !request.ReferenceId.StartsWith($"writing-v2:{request.UserId}:", StringComparison.Ordinal))
        {
            throw ApiException.Validation("writing_attempt_audit_reference_invalid", "This is not a Writing start charge for that learner.");
        }
        var debit = await credits.FindGradingDebitAsync(request.UserId, request.ReferenceId, ct)
            ?? throw ApiException.NotFound("writing_attempt_audit_charge_not_found", "The charge was not found.");
        var hasLetter = await db.WritingSubmissions.AsNoTracking().AnyAsync(
            s => s.UserId == request.UserId && s.ScenarioId == scenarioId && s.Mode != "mock" && s.CreatedAt >= debit.CreatedAt.AddMinutes(-1), ct);
        var draft = await db.WritingDraftsV2.FirstOrDefaultAsync(
            d => d.UserId == request.UserId && d.ScenarioId == scenarioId && d.Mode == "practice", ct);
        if (hasLetter || draft?.WordCount > 0)
        {
            throw ApiException.Conflict("writing_attempt_audit_charge_used", "A letter was started under this charge, so it was not restored.");
        }

        var restored = await credits.RefundAsync(
            request.UserId, request.ReferenceId, RefundPrefix + request.ReferenceId, "Writing attempt charge restored after audit (no letter was written).", ct);

        // Also runs when the refund already happened, so an interrupted restore finishes on the next click. The refund itself is idempotent.
        if (draft is { Status: WritingDraftStatuses.Active }) db.WritingDraftsV2.Remove(draft);
        // ResourceId is varchar(64): the charge row's id fits, its 90-character reference goes in Details.
        if (!await db.AuditEvents.AsNoTracking().AnyAsync(a => a.Action == "writing.attempt_charge_restored" && a.ResourceId == debit.Id, ct))
        {
            WritingServiceHelpers.AddAuditEvent(
                db, clock, http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "admin",
                "WritingAttemptCharge", debit.Id, "writing.attempt_charge_restored", request.ReferenceId);
        }
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { restored });
    }

    private const string RefundPrefix = "writing-attempt-restore:";

    /// <summary>Reads the task out of a start reference (writing-v2:{user}:{scenario}:{graded count}).</summary>
    private static bool TryScenario(string? reference, out Guid scenarioId)
    {
        var parts = (reference ?? string.Empty).Split(':');
        scenarioId = default;
        return parts.Length >= 4 && parts[0] == "writing-v2" && Guid.TryParse(parts[^2], out scenarioId);
    }
}

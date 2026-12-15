using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai;

namespace OetLearner.Api.Services.Writing.Paper;

/// <summary>
/// What paid for one Paper-Based attempt (15 Dec 2026 incident: a finite assessment credit was only taken at grading, so a balance
/// spent between the start and the grade failed the letter after the upload). Everything except <see cref="FinitePaid"/> needs no hold.
/// </summary>
public enum WritingPaperFundingKind
{
    /// <summary>No entitlement of any kind: the start is refused.</summary>
    Unfunded,
    /// <summary>The learner's free Writing sample (a zero-unit hold is taken at submit, as before).</summary>
    FreeSample,
    /// <summary>A Free Practice Campaign unit (taken at submit, as before).</summary>
    Campaign,
    /// <summary>An unlimited Writing entitlement: no debit and no hold.</summary>
    Unlimited,
    /// <summary>The free tier's featured task: no debit and no hold.</summary>
    FreeTier,
    /// <summary>A finite paid credit balance: the assessment credit is reserved when the attempt starts.</summary>
    FinitePaid,
}

/// <summary>
/// The per-attempt assessment-credit hold of a Paper-Based letter. The hold is reserved under <see cref="WritingCreditReferences.Paper"/>
/// when the attempt starts, adopted by the grade (<c>ResolveCreditReferenceAsync</c>), and released (the learner's own debit refunded,
/// nothing granted) only when the attempt ends without ever reaching a grade.
/// </summary>
public static class WritingPaperFunding
{
    /// <summary>The idempotency key of the one submission an attempt can create.</summary>
    public static string SubmissionKey(Guid attemptId) => $"paper-attempt:{attemptId:N}";

    public static Task<bool> HasLiveHoldAsync(LearnerDbContext db, Guid attemptId, CancellationToken ct)
    {
        var reference = WritingCreditReferences.Paper(attemptId);
        return db.AiCreditReservations.AsNoTracking()
            .AnyAsync(r => r.BusinessReference == reference && r.State != AiCreditReservationState.Released, ct);
    }

    /// <summary>
    /// Gives the learner's own debit back for an attempt that ended without a letter. Does nothing when the attempt (or its key) has a
    /// submission, when the hold is already committed or released, or when no hold exists. Never throws: a refund that fails is logged
    /// and the sweep (<see cref="ReleaseOrphanedAsync"/>) tries again.
    /// </summary>
    public static async Task<bool> ReleaseUnusedAsync(
        LearnerDbContext db,
        IAiCreditReservationService? reservations,
        WritingPaperAttempt attempt,
        ILogger? logger,
        CancellationToken ct)
    {
        if (reservations is null || attempt.SubmissionId is not null) return false;
        var key = SubmissionKey(attempt.Id);
        if (await db.WritingSubmissions.AsNoTracking().AnyAsync(s => s.IdempotencyKey == key, ct)) return false;

        var reference = WritingCreditReferences.Paper(attempt.Id);
        var holdId = await db.AiCreditReservations.AsNoTracking()
            .Where(r => r.BusinessReference == reference && r.State == AiCreditReservationState.Reserved)
            .Select(r => r.Id)
            .FirstOrDefaultAsync(ct);
        if (holdId is null) return false;

        try
        {
            await reservations.ReleaseAsync(holdId, ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogError(ex, "Could not release the assessment-credit hold of paper attempt {AttemptId}; the sweep will retry.", attempt.Id);
            return false;
        }
    }

    /// <summary>
    /// Sweep: attempts that ended with no letter (abandoned, unable, closed by an admin) but still carry a Reserved hold get it released.
    /// Bounded and idempotent. Returns how many holds were released.
    /// </summary>
    public static async Task<int> ReleaseOrphanedAsync(
        LearnerDbContext db,
        IAiCreditReservationService? reservations,
        ILogger? logger,
        int batch,
        CancellationToken ct)
    {
        if (reservations is null) return 0;
        // A failed refund is retried every sweep, so a short look-back is enough and keeps the query cheap.
        var since = DateTimeOffset.UtcNow.AddDays(-3);
        var ended = await db.WritingPaperAttempts
            .Where(a => a.SubmissionId == null
                && a.UpdatedAt > since
                && (a.Status == WritingPaperStatuses.Abandoned || a.Status == WritingPaperStatuses.Unable))
            .OrderByDescending(a => a.UpdatedAt)
            .Take(Math.Clamp(batch, 1, 500))
            .ToListAsync(ct);
        if (ended.Count == 0) return 0;

        var references = ended.Select(a => WritingCreditReferences.Paper(a.Id)).ToList();
        var held = await db.AiCreditReservations.AsNoTracking()
            .Where(r => r.State == AiCreditReservationState.Reserved && references.Contains(r.BusinessReference))
            .Select(r => r.BusinessReference)
            .ToListAsync(ct);
        if (held.Count == 0) return 0;

        var heldSet = held.ToHashSet(StringComparer.Ordinal);
        var released = 0;
        foreach (var attempt in ended.Where(a => heldSet.Contains(WritingCreditReferences.Paper(a.Id))))
        {
            if (await ReleaseUnusedAsync(db, reservations, attempt, logger, ct)) released++;
        }
        return released;
    }
}

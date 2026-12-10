using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Reading;

/// <summary>
/// Where an attempt stands against its paper's published revision (owner decision R3, 10 Dec 2026). An attempt pins
/// <c>ContentPaper.PublishedRevisionId</c> when it starts. While that is still the paper's revision the live rows ARE the
/// attempt's paper. Once the paper has been republished (revision id changed, or null during the edit) the rows describe a
/// DIFFERENT paper, so the player, autosave, resume and review must read the stored copy of the revision the attempt started on
/// and must never fall back to the current rows. <see cref="Snapshot"/> null on a moved attempt means "nothing stored for that
/// revision": the caller refuses or holds, it never substitutes the current paper.
/// </summary>
public sealed record ReadingPin(bool Moved, string? CurrentRevisionId, ReadingRevisionSnapshot.Keys? Snapshot);

public static class ReadingRevisionPinning
{
    public static async Task<ReadingPin> ResolveAsync(LearnerDbContext db, ReadingAttempt attempt, CancellationToken ct)
    {
        // An attempt that never pinned a revision (an old attempt) has nothing to compare against: the live rows stand.
        if (string.IsNullOrWhiteSpace(attempt.PaperRevisionId)) return new ReadingPin(false, null, null);

        var current = await db.ContentPapers.AsNoTracking()
            .Where(p => p.Id == attempt.PaperId)
            .Select(p => p.PublishedRevisionId)
            .SingleOrDefaultAsync(ct);
        var moved = !string.Equals(attempt.PaperRevisionId, current, StringComparison.Ordinal);
        if (!moved) return new ReadingPin(false, current, null);

        var snapshot = await ReadingRevisionSnapshot.ReadAsync(db, attempt.PaperId, attempt.PaperRevisionId, ct);
        return new ReadingPin(true, current, snapshot);
    }
}

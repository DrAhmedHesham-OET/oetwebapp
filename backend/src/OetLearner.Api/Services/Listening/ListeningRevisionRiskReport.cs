using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Listening;

/// <summary>
/// Read-only evidence for owner decision R9 (10 Dec 2026): does the Reading revision-pinning risk also exist in Listening? It does by
/// construction: a Listening attempt pins <c>ContentPaper.PublishedRevisionId</c> at start, Unpublish clears it and Publish mints a new
/// one, and <c>ListeningGradingService</c> refuses to mark an attempt whose revision moved (<c>listening_paper_revision_changed</c>)
/// but no answer-key copy of the retired revision is stored, so such an attempt can neither be marked nor released. This report
/// counts how many attempts are in that position today. Counts only: no learner, answer, score or credit data. Writes nothing,
/// calls no provider, never runs on a schedule or in CI.
/// </summary>
public static class ListeningRevisionRiskReport
{
    public sealed record Report(
        DateTimeOffset CapturedAt,
        int PublishedListeningPapers,
        int InProgressAttempts,
        int InProgressOnMovedRevision,
        int PapersWithInProgressOnMovedRevision,
        int UnmarkedSubmittedOnMovedRevision,
        bool AnswerKeyCopyOfRetiredRevisionStored,
        string Protection,
        string Note);

    public static async Task<Report> BuildAsync(LearnerDbContext db, CancellationToken ct)
    {
        var published = await db.ContentPapers.AsNoTracking()
            .Where(p => p.SubtestCode == "listening" && p.PublishedRevisionId != null)
            .Select(p => new { p.Id, p.PublishedRevisionId })
            .ToListAsync(ct);
        var currentByPaper = published.ToDictionary(p => p.Id, p => p.PublishedRevisionId, StringComparer.Ordinal);

        var open = await db.ListeningAttempts.AsNoTracking()
            .Where(a => a.Status == ListeningAttemptStatus.InProgress)
            .Select(a => new { a.PaperId, a.PaperRevisionId })
            .ToListAsync(ct);
        bool Moved(string paperId, string? pinned)
            => pinned is not null
               && (!currentByPaper.TryGetValue(paperId, out var cur) || !string.Equals(cur, pinned, StringComparison.Ordinal));
        var movedOpen = open.Where(a => Moved(a.PaperId, a.PaperRevisionId)).ToList();

        var unmarked = await db.ListeningAttempts.AsNoTracking()
            .Where(a => a.Status == ListeningAttemptStatus.Submitted && a.RawScore == null)
            .Select(a => new { a.PaperId, a.PaperRevisionId })
            .ToListAsync(ct);
        var unmarkedMoved = unmarked.Count(a => Moved(a.PaperId, a.PaperRevisionId));

        return new Report(
            DateTimeOffset.UtcNow,
            published.Count,
            open.Count,
            movedOpen.Count,
            movedOpen.Select(a => a.PaperId).Distinct(StringComparer.Ordinal).Count(),
            unmarkedMoved,
            AnswerKeyCopyOfRetiredRevisionStored: false,
            "NOT BUILT: the Reading-style stored copy of a retired revision's answer keys and learner view does not exist for Listening.",
            "Counts only. Until the equivalent protection is built, an attempt whose Listening paper is republished mid-attempt is refused at submit "
            + "(listening_paper_revision_changed) with its answers kept, and has no release path: do not unpublish and republish a Listening paper while it has an in-progress attempt.");
    }
}

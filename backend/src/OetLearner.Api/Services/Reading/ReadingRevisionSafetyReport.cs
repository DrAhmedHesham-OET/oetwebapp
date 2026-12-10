using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Reading;

/// <summary>
/// Read-only evidence for the Reading "final verification" of 9 Dec 2026 (items 4 and 6): is automatic re-marking EFFECTIVELY off in
/// the running instance, does every published Reading paper hold an answer-key snapshot, and how many attempts are open or held.
/// Counts only: no learner, answer, score or credit data. Writes nothing, calls no provider, never runs on a schedule or in CI.
/// </summary>
public static class ReadingRevisionSafetyReport
{
    public sealed record RemarkState(
        string Key,
        bool? ConfiguredEnabled,
        bool EffectiveEnabled,
        string Source,
        bool BuiltInDefault,
        string Note);

    public sealed record Report(
        DateTimeOffset CapturedAt,
        RemarkState AutomaticRemarking,
        int PublishedReadingPapers,
        int PublishedWithCurrentSnapshot,
        int PublishedWithoutCurrentSnapshot,
        int PublishedWithPinnedView,
        int InProgressAttempts,
        int PapersWithInProgressAttempts,
        int InProgressOnMovedRevision,
        int HeldAttempts,
        string Note);

    /// <summary>The effective value this process resolved, next to the stored admin value and where the effective value comes from.</summary>
    public static RemarkState GetRemarkState()
    {
        var tunable = Tunables.ReadingAuthoredVariantRemarkEnabled;
        var stored = Tunables.Store?.TryGet(tunable.Key);
        bool? configured = null;
        var storedValid = stored is not null && tunable.Definition.Validate(stored) is null;
        if (storedValid) configured = bool.TryParse(stored!.Trim(), out var parsed) ? parsed : null;

        var effective = tunable.Value;
        var source = storedValid ? "admin_setting" : "built_in_default_or_deployment_value";
        return new RemarkState(
            tunable.Key,
            configured,
            effective,
            source,
            BuiltInDefault: false,
            "effective_enabled is the value this process resolves right now; the ai-worker reads the same stored row (refreshed from the database within about 20 seconds) after its start-up delay, and a missing or unreadable row now resolves to OFF.");
    }

    public static async Task<Report> BuildAsync(LearnerDbContext db, CancellationToken ct)
    {
        var published = await db.ContentPapers.AsNoTracking()
            .Where(p => p.SubtestCode == "reading" && p.PublishedRevisionId != null)
            .Select(p => new { p.Id, p.PublishedRevisionId })
            .ToListAsync(ct);

        var revisionIds = published.Select(p => p.PublishedRevisionId!).ToList();
        var withSnapshot = await db.ContentRevisions.AsNoTracking()
            .Where(r => r.State == ReadingRevisionSnapshot.State && revisionIds.Contains(r.Id))
            .Select(r => r.Id)
            .ToListAsync(ct);
        var snapshotSet = withSnapshot.ToHashSet(StringComparer.Ordinal);
        var covered = published.Count(p => snapshotSet.Contains(p.PublishedRevisionId!));
        // Snapshots that also hold the learner-facing view (owner decision R3, 10 Dec 2026): only those can pin the player and the review.
        var withView = await db.ContentRevisions.AsNoTracking()
            .CountAsync(r => r.State == ReadingRevisionSnapshot.State && revisionIds.Contains(r.Id)
                && r.SnapshotJson.Contains("\"viewJson\":\""), ct);

        var open = await db.ReadingAttempts.AsNoTracking()
            .Where(a => a.Status == ReadingAttemptStatus.InProgress)
            .Select(a => new { a.PaperId, a.PaperRevisionId })
            .ToListAsync(ct);
        var currentByPaper = published.ToDictionary(p => p.Id, p => p.PublishedRevisionId, StringComparer.Ordinal);
        var moved = open.Count(a => a.PaperRevisionId is not null
            && (!currentByPaper.TryGetValue(a.PaperId, out var cur)
                || !string.Equals(cur, a.PaperRevisionId, StringComparison.Ordinal)));

        var held = await db.ReadingAttempts.AsNoTracking()
            .CountAsync(a => a.RequiresAdminReview && a.AdminReviewReason != null
                && a.AdminReviewReason.StartsWith("paper_revision_changed"), ct);

        return new Report(
            DateTimeOffset.UtcNow,
            GetRemarkState(),
            published.Count,
            covered,
            published.Count - covered,
            withView,
            open.Count,
            open.Select(a => a.PaperId).Distinct(StringComparer.Ordinal).Count(),
            moved,
            held,
            "Counts only. A published paper without a current snapshot gets one the next time it is unpublished or republished through the normal gates; attempts started before the fix have none and stay held until released with a reviewed key per answered question.");
    }
}

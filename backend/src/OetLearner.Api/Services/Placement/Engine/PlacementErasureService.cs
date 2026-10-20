using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;

namespace OetLearner.Api.Services.Placement.Engine;

/// <summary>
/// Removes a learner's placement-test personal data when their account is deleted (owner closure
/// specification, section 18.2): the Speaking recordings on file storage, every attempt (answers, Writing
/// text, ratings), the review-queue entries about those attempts, the saved result history, the
/// extra-time grants and the audit entries about them. Used by the learner's own account deletion and by
/// the administrator's permanent delete, so neither can leave a recording or a result behind.
///
/// <para>
/// Files are removed first and every failure is logged and skipped, so one unreadable file never keeps
/// the rows; the rows are then deleted in bulk. Nothing here calls an AI provider.
/// </para>
/// </summary>
public sealed class PlacementErasureService(
    LearnerDbContext db,
    IPlacementRecordingStore recordings,
    ILogger<PlacementErasureService> logger)
{
    /// <summary>Erase everything placement-related for these user ids (the learner id; the auth-account
    /// id is harmless to include). Returns rows removed per table, plus the recordings deleted.</summary>
    public async Task<IReadOnlyDictionary<string, int>> EraseAsync(IReadOnlyCollection<string> userIds, CancellationToken ct)
    {
        var report = new Dictionary<string, int>(StringComparer.Ordinal);
        var ids = userIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (ids.Count == 0)
        {
            return report;
        }

        // 1. The attempts: read them to learn the recording file names and the session ids.
        var sessions = await db.PlacementEngineSessions
            .AsNoTracking()
            .Where(s => ids.Contains(s.CandidateUid))
            .Select(s => new { s.Id, s.DataJson })
            .ToListAsync(ct);
        var sessionIds = sessions.Select(s => s.Id).ToList();

        var files = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in sessions)
        {
            PlacementSessionState? state;
            try
            {
                state = PlacementJson.Deserialize<PlacementSessionState>(row.DataJson);
            }
            catch (JsonException)
            {
                state = null;
            }
            if (state == null) continue;

            foreach (var path in state.SpkState.AudioPaths.Values) files.Add(path);
            foreach (var attempts in state.SpkState.Uploads.Values)
            {
                foreach (var upload in attempts) files.Add(upload.StoragePath);
            }
        }

        // 2. The recordings (personal voice data) go first.
        var deletedFiles = 0;
        foreach (var file in files)
        {
            if (string.IsNullOrWhiteSpace(file)) continue;
            try
            {
                if (await recordings.DeleteAsync(file, ct)) deletedFiles++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Could not delete a placement recording while erasing an account.");
            }
        }
        if (deletedFiles > 0) report["PlacementRecording"] = deletedFiles;

        // 3. Rows. The grants are read first: their audit entries are keyed by grant id.
        var grantIds = await db.PlacementAccommodations
            .AsNoTracking()
            .Where(a => ids.Contains(a.LearnerUserId))
            .Select(a => a.Id)
            .ToListAsync(ct);

        if (sessionIds.Count > 0)
        {
            Add(report, "PlacementEngineReviewFlag",
                await DeleteAsync(db.PlacementEngineReviewFlags.Where(f => sessionIds.Contains(f.SessionId)), ct));
            Add(report, "AuditEvent.PlacementSession",
                await DeleteAsync(
                    db.AuditEvents.Where(e => e.ResourceType == "PlacementSession" && e.ResourceId != null && sessionIds.Contains(e.ResourceId)),
                    ct));
        }
        if (grantIds.Count > 0)
        {
            Add(report, "AuditEvent.PlacementAccommodation",
                await DeleteAsync(
                    db.AuditEvents.Where(e => e.ResourceType == "PlacementAccommodation" && e.ResourceId != null && grantIds.Contains(e.ResourceId)),
                    ct));
        }

        Add(report, "PlacementEngineSession",
            await DeleteAsync(db.PlacementEngineSessions.Where(s => ids.Contains(s.CandidateUid)), ct));
        Add(report, "PlacementResult",
            await DeleteAsync(db.PlacementResults.Where(r => ids.Contains(r.LearnerUserId)), ct));
        Add(report, "PlacementAccommodationUse",
            await DeleteAsync(db.PlacementAccommodationUses.Where(u => ids.Contains(u.LearnerUserId)), ct));
        Add(report, "PlacementAccommodation",
            await DeleteAsync(db.PlacementAccommodations.Where(a => ids.Contains(a.LearnerUserId)), ct));

        if (report.Count > 0)
        {
            logger.LogWarning(
                "Placement data erased for an account: {Sessions} attempt(s), {Files} recording(s).",
                sessionIds.Count, deletedFiles);
        }
        return report;
    }

    private static void Add(Dictionary<string, int> report, string table, int count)
    {
        if (count > 0) report[table] = count;
    }

    /// <summary>Bulk delete on a relational database; a tracked delete on the in-memory development
    /// provider, which has no bulk operations.</summary>
    private async Task<int> DeleteAsync<TEntity>(IQueryable<TEntity> query, CancellationToken ct)
        where TEntity : class
    {
        if (db.Database.IsRelational())
        {
            return await query.ExecuteDeleteAsync(ct);
        }

        var rows = await query.ToListAsync(ct);
        db.RemoveRange(rows);
        await db.SaveChangesAsync(ct);
        return rows.Count;
    }
}

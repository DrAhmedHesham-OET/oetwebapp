using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Reading;

/// <summary>
/// Gate G1 (owner decisions of 10 Dec 2026): safe coverage of the published Reading papers that hold no answer-key snapshot of their
/// CURRENT revision (88 in the earlier check), or hold a keys-only snapshot with no display copy / learner view. Nothing is invented:
/// a snapshot of the current revision is written only when the paper's question rows provably have not changed since the paper was
/// published (no question row updated after the publish time, and, where a snapshot exists, every stored key still equals the row).
/// Anything else is reported as unsafe and left alone for the owner, unless the request names that paper in
/// <c>capture_current_rows_paper_ids</c> and it holds no copy at all: then its CURRENT rows are stored, labelled
/// <see cref="ReadingRevisionSnapshot.BasisCapturedUnproven"/> (a paper with no revision id is given one first). It writes only
/// snapshot rows, that missing revision id and audit events; it never touches a question, an attempt, a grade or a credit.
/// The dry run (the default) writes nothing.
/// </summary>
public static class ReadingSnapshotBackfill
{
    public sealed record Row(string PaperId, string RevisionId, string Action, string Reason);

    public sealed record Result(
        bool DryRun,
        DateTimeOffset CapturedAt,
        int Papers,
        int ToCreate,
        int ToUpgrade,
        int ToCapture,
        int AlreadyComplete,
        int Unsafe,
        int Applied,
        IReadOnlyList<Row> Rows,
        string Note);

    /// <summary>
    /// True when no question row of the paper was updated after the paper's current publish time, so the rows still ARE the
    /// published revision and a snapshot taken now records exactly what was published. False when that cannot be proved.
    /// </summary>
    public static async Task<bool> RowsUnchangedSincePublishAsync(
        LearnerDbContext db, string paperId, DateTimeOffset? publishedAt, CancellationToken ct)
    {
        if (publishedAt is not { } published) return false;
        var lastQuestionChange = await (
                from q in db.ReadingQuestions.AsNoTracking()
                join part in db.ReadingParts.AsNoTracking() on q.ReadingPartId equals part.Id
                where part.PaperId == paperId
                select (DateTimeOffset?)q.UpdatedAt)
            .MaxAsync(ct);
        if (lastQuestionChange is not { } questionChangedAt || questionChangedAt > published) return false;

        // The stored view also carries the passages, sections, parts and question-paper PDFs, so none of them may have changed
        // (or been attached) after the publish either.
        var lastPartChange = await db.ReadingParts.AsNoTracking().Where(p => p.PaperId == paperId).MaxAsync(p => (DateTimeOffset?)p.UpdatedAt, ct);
        var lastSectionChange = await (
                from s in db.ReadingSections.AsNoTracking()
                join part in db.ReadingParts.AsNoTracking() on s.ReadingPartId equals part.Id
                where part.PaperId == paperId
                select (DateTimeOffset?)s.UpdatedAt)
            .MaxAsync(ct);
        var lastTextChange = await (
                from t in db.ReadingTexts.AsNoTracking()
                join part in db.ReadingParts.AsNoTracking() on t.ReadingPartId equals part.Id
                where part.PaperId == paperId
                select (DateTimeOffset?)t.UpdatedAt)
            .MaxAsync(ct);
        var lastAssetAttach = await db.ContentPaperAssets.AsNoTracking().Where(a => a.PaperId == paperId).MaxAsync(a => (DateTimeOffset?)a.CreatedAt, ct);
        return !(lastPartChange > published || lastSectionChange > published || lastTextChange > published || lastAssetAttach > published);
    }

    public static async Task<Result> RunAsync(
        LearnerDbContext db,
        IReadOnlyCollection<string>? paperIds,
        IReadOnlyCollection<string>? captureCurrentRowsPaperIds,
        bool dryRun,
        string actorId,
        CancellationToken ct)
    {
        var capture = (captureCurrentRowsPaperIds ?? []).ToHashSet(StringComparer.Ordinal);
        var query = db.ContentPapers.AsNoTracking()
            .Where(p => p.SubtestCode == "reading" && p.Status == ContentStatus.Published);
        if (paperIds is { Count: > 0 })
        {
            var scope = paperIds.Concat(capture).ToList();
            query = query.Where(p => scope.Contains(p.Id));
        }

        var papers = await query
            .OrderBy(p => p.Id)
            .Select(p => new { p.Id, p.PublishedRevisionId, p.PublishedAt })
            .ToListAsync(ct);

        var now = DateTimeOffset.UtcNow;
        var rows = new List<Row>(papers.Count);
        var applied = 0;
        foreach (var paper in papers)
        {
            var revisionId = paper.PublishedRevisionId ?? string.Empty;
            var hasRevision = !string.IsNullOrWhiteSpace(revisionId);
            var rawExists = hasRevision && await db.ContentRevisions.AsNoTracking()
                .AnyAsync(r => r.Id == revisionId && r.State == ReadingRevisionSnapshot.State, ct);
            var existing = rawExists ? await ReadingRevisionSnapshot.ReadAsync(db, paper.Id, revisionId, ct) : null;

            string action;
            string reason;
            if (existing is not null && ReadingRevisionSnapshot.IsComplete(existing))
            {
                action = "complete";
                reason = "snapshot with display copy and learner view already stored";
            }
            else if (rawExists && existing is null)
            {
                action = "unsafe";
                reason = "stored_snapshot_unreadable_or_for_another_revision";
            }
            else if (!hasRevision)
            {
                action = "unsafe";
                reason = "no_published_revision_id";
            }
            else if (!await RowsUnchangedSincePublishAsync(db, paper.Id, paper.PublishedAt, ct))
            {
                action = "unsafe";
                reason = "question_rows_changed_after_publish_or_no_publish_time_recorded";
            }
            else
            {
                action = existing is null ? "create" : "upgrade";
                reason = existing is null
                    ? "no snapshot; rows unchanged since publish"
                    : "keys-only snapshot; rows unchanged since publish";
            }

            // Named by the caller, unprovable and holding no copy at all (an existing one is never overwritten).
            if (action == "unsafe" && !rawExists && capture.Contains(paper.Id))
            {
                action = "capture";
                reason = $"{ReadingRevisionSnapshot.BasisCapturedUnproven}: {reason}";
            }

            if (!dryRun && action == "capture")
            {
                var (capturedRevisionId, refusal) = await CaptureCurrentRowsAsync(db, paper.Id, actorId, now, ct);
                revisionId = capturedRevisionId;
                if (refusal is null)
                {
                    applied++;
                    action = "captured";
                }
                else
                {
                    action = "unsafe";
                    reason = refusal;
                }
            }
            else if (!dryRun && action is "create" or "upgrade")
            {
                string? refusal;
                if (action == "create")
                {
                    refusal = await ReadingRevisionSnapshot.AddAsync(db, paper.Id, revisionId, actorId, now, ct)
                        ? null
                        : "snapshot_not_added";
                }
                else
                {
                    refusal = await ReadingRevisionSnapshot.UpgradeAsync(db, paper.Id, revisionId, now, ct);
                }

                if (refusal is null)
                {
                    await db.SaveChangesAsync(ct);
                    applied++;
                    action = action == "create" ? "created" : "upgraded";
                }
                else
                {
                    action = "unsafe";
                    reason = refusal;
                }
            }

            rows.Add(new Row(paper.Id, revisionId, action, reason));
        }

        // A named id that matched nothing is said, not silently skipped.
        foreach (var missing in capture.Except(papers.Select(p => p.Id)))
            rows.Add(new Row(missing, string.Empty, "unsafe", "not_a_published_reading_paper"));

        if (!dryRun)
        {
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid().ToString("N"),
                OccurredAt = now,
                ActorId = actorId,
                ActorName = actorId,
                Action = "reading.revision_snapshot_backfill",
                ResourceType = "ReadingPaper",
                ResourceId = "all",
                Details = $"papers={papers.Count}; applied={applied}; captured={rows.Count(r => r.Action == "captured")}; unsafe={rows.Count(r => r.Action == "unsafe")}",
            });
            await db.SaveChangesAsync(ct);
        }

        return new Result(
            dryRun,
            now,
            papers.Count,
            rows.Count(r => r.Action == "create"),
            rows.Count(r => r.Action == "upgrade"),
            rows.Count(r => r.Action == "capture"),
            rows.Count(r => r.Action == "complete"),
            rows.Count(r => r.Action == "unsafe"),
            applied,
            rows,
            "A snapshot is written only for a paper whose question rows were not updated after its publish time. A paper reported unsafe is left "
            + "untouched: its history cannot be proved from the rows, so no key is invented. The one exception is a paper named in "
            + "capture_current_rows_paper_ids that holds no copy: its current rows are stored and labelled as not proven as served. No question, "
            + "attempt, grade or credit is changed.");
    }

    /// <summary>
    /// Stores the CURRENT rows of one paper as the copy of its revision, labelled not proven as served, giving the paper a
    /// revision id first when it has none (its publish time is left alone, so nothing later counts the rows as proven). All or
    /// nothing: a copy that does not read back complete is rolled back together with the new id.
    /// </summary>
    private static async Task<(string RevisionId, string? Refusal)> CaptureCurrentRowsAsync(
        LearnerDbContext db, string paperId, string actorId, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var paper = await db.ContentPapers.FirstAsync(p => p.Id == paperId, ct);
        var previous = paper.PublishedRevisionId ?? string.Empty;
        var revisionId = previous;
        if (string.IsNullOrWhiteSpace(revisionId))
        {
            var prefix = paper.Id.Trim();
            if (prefix.Length > 24) prefix = prefix[..24];
            revisionId = $"{prefix}-{Guid.NewGuid():N}";
            paper.PublishedRevisionId = revisionId;
            paper.UpdatedAt = now;
        }

        if (await ReadingRevisionSnapshot.AddAsync(db, paperId, revisionId, actorId, now, ct, ReadingRevisionSnapshot.BasisCapturedUnproven))
        {
            await db.SaveChangesAsync(ct);
            var stored = await ReadingRevisionSnapshot.ReadAsync(db, paperId, revisionId, ct);
            if (stored is not null && ReadingRevisionSnapshot.IsComplete(stored))
            {
                db.AuditEvents.Add(new AuditEvent
                {
                    Id = Guid.NewGuid().ToString("N"),
                    OccurredAt = now,
                    ActorId = actorId,
                    ActorName = actorId,
                    Action = "reading.revision_snapshot_captured_current_rows",
                    ResourceType = "ReadingPaper",
                    ResourceId = paperId,
                    Details = $"revision={revisionId}; newRevisionId={revisionId != previous}; questions={stored.Questions.Count}; basis={stored.CaptureBasis}",
                });
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return (revisionId, null);
            }
        }

        // Leaving without a commit rolls back; the tracked edits are dropped so a later save cannot write them.
        db.ChangeTracker.Clear();
        return (previous, "captured_copy_not_complete");
    }
}

using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Reading;

/// <summary>
/// Gate G1 (owner decisions of 10 Dec 2026): safe coverage of the published Reading papers that hold no answer-key snapshot of their
/// CURRENT revision (88 in the earlier check), or hold a keys-only snapshot with no display copy / learner view. Nothing is invented:
/// a snapshot of the current revision is written only when the paper's question rows provably have not changed since the paper was
/// published (no question row updated after the publish time, and, where a snapshot exists, every stored key still equals the row).
/// Anything else is reported as unsafe and left alone for the owner. It writes only <c>ContentRevisions</c> snapshot rows and one
/// audit event; it never touches a question, an attempt, a grade or a credit. The dry run (the default) writes nothing.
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
        bool dryRun,
        string actorId,
        CancellationToken ct)
    {
        var query = db.ContentPapers.AsNoTracking()
            .Where(p => p.SubtestCode == "reading" && p.PublishedRevisionId != null && p.Status == ContentStatus.Published);
        if (paperIds is { Count: > 0 }) query = query.Where(p => paperIds.Contains(p.Id));
        var papers = await query
            .OrderBy(p => p.Id)
            .Select(p => new { p.Id, p.PublishedRevisionId, p.PublishedAt })
            .ToListAsync(ct);

        var now = DateTimeOffset.UtcNow;
        var rows = new List<Row>(papers.Count);
        var applied = 0;
        foreach (var paper in papers)
        {
            var revisionId = paper.PublishedRevisionId!;
            var rawExists = await db.ContentRevisions.AsNoTracking()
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

            if (!dryRun && action is "create" or "upgrade")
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
                Details = $"papers={papers.Count}; applied={applied}; unsafe={rows.Count(r => r.Action == "unsafe")}",
            });
            await db.SaveChangesAsync(ct);
        }

        return new Result(
            dryRun,
            now,
            papers.Count,
            rows.Count(r => r.Action == "create"),
            rows.Count(r => r.Action == "upgrade"),
            rows.Count(r => r.Action == "complete"),
            rows.Count(r => r.Action == "unsafe"),
            applied,
            rows,
            "A snapshot is written only for a paper whose question rows were not updated after its publish time. A paper reported unsafe is left "
            + "untouched: its history cannot be proved from the rows, so no key is invented. Writes snapshot rows and one audit event only; no question, "
            + "attempt, grade or credit is changed.");
    }
}

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Reading;

/// <summary>
/// The answer keys of ONE published Reading revision, stored so an attempt that started on that revision can still be marked
/// after the paper is republished (incident brief 8 Dec 2026, "Reading results not appearing").
///
/// A Reading attempt pins <c>ContentPaper.PublishedRevisionId</c> when it starts. An Unpublish -> edit -> Publish cycle mints a
/// new revision id and rewrites the question rows in place, so the keys the learner answered against were gone and the grader
/// refused to mark the attempt. The keys of every revision are now written to the existing <c>ContentRevisions</c> store
/// (no schema change, no migration) when the revision is minted (<see cref="Content.ContentPaperService"/> Publish) and, for a
/// revision that was published before this existed, at the moment it is retired (Unpublish), which is the last moment its
/// rows are still unchanged: a published Reading paper is immutable.
///
/// Row shape: <c>Id</c> = the published revision id (it embeds a GUID, so it is unique), <c>ContentItemId</c> = the paper id,
/// <c>State</c> = <see cref="State"/>. Nothing else reads these rows (every ContentRevisions reader filters by a content item
/// id, and a Reading paper is not a content item).
/// </summary>
public static class ReadingRevisionSnapshot
{
    /// <summary>The <c>ContentRevisions.State</c> value that marks an answer-key snapshot.</summary>
    public const string State = "reading_answer_keys";

    /// <summary>The label of a copy taken from the current rows of a paper that may have changed since it was published
    /// (<see cref="ReadingSnapshotBackfill"/>): it is not proven to be what learners were served.</summary>
    public const string BasisCapturedUnproven = "captured_current_rows_not_proven_as_served";

    private const string Kind = "reading_answer_keys";
    private const int SchemaVersion = 1;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>One question as it stood in the revision: everything that decides a mark.</summary>
    public sealed record Entry(
        string Id,
        string PartId,
        int DisplayOrder,
        string Type,
        int Points,
        string OptionsJson,
        string CorrectAnswerJson,
        string? AcceptedSynonymsJson,
        bool CaseSensitive,
        string? OptionDistractorsJson,
        // Added 10 Dec 2026 (owner decision R3, full revision pinning). Absent on a snapshot written before this existed, and then
        // null: nothing is invented for an older revision.
        string? PartCode = null,
        string? Stem = null,
        string? SkillTag = null,
        string? ReadingSectionId = null,
        string? ReadingTextId = null);

    /// <summary>The stored keys of one revision, plus (when it was captured with them) the learner-facing view of that revision.
    /// <see cref="CaptureBasis"/> is null for a copy that is the revision as published.</summary>
    public sealed record Keys(
        string PaperId,
        string RevisionId,
        DateTimeOffset CapturedAt,
        IReadOnlyList<Entry> Questions,
        string? ViewJson = null,
        string? CaptureBasis = null);

    private sealed record Document(
        int Schema,
        string Kind,
        string PaperId,
        string RevisionId,
        DateTimeOffset CapturedAt,
        List<Entry> Questions,
        string? ViewJson = null,
        string? CaptureBasis = null);

    /// <summary>
    /// Adds (does not save) the key snapshot of <paramref name="revisionId"/> from the paper's CURRENT question rows. Does
    /// nothing when one already exists, when the revision id is unusable or when the paper has no questions. The caller saves
    /// it in the same <c>SaveChanges</c> as the publish / unpublish, so the snapshot and the revision change commit together.
    /// </summary>
    public static async Task<bool> AddAsync(
        LearnerDbContext db,
        string paperId,
        string revisionId,
        string actorId,
        DateTimeOffset now,
        CancellationToken ct,
        string? captureBasis = null)
    {
        if (string.IsNullOrWhiteSpace(revisionId) || revisionId.Length > 64) return false;

        var pending = db.ChangeTracker.Entries<ContentRevision>()
            .Any(e => e.State == EntityState.Added && string.Equals(e.Entity.Id, revisionId, StringComparison.Ordinal));
        if (pending) return false;
        if (await db.ContentRevisions.AsNoTracking().AnyAsync(r => r.Id == revisionId, ct)) return false;

        var current = await LoadCurrentAsync(db, paperId, ct);
        if (current.Count == 0) return false;
        var entries = current.Select(x => ToEntry(x.Question, x.PartCode)).ToList();

        // The learner-facing content of this same revision, built by the same code as the live structure endpoint, so a learner
        // whose attempt started here is later shown exactly this (owner decision R3). Null only if it cannot be built; the keys
        // above are still stored and the attempt can still be marked.
        var viewJson = await TryBuildViewAsync(db, paperId, ct);

        var number = await db.ContentRevisions.AsNoTracking().CountAsync(r => r.ContentItemId == paperId, ct) + 1;
        db.ContentRevisions.Add(new ContentRevision
        {
            Id = revisionId,
            ContentItemId = paperId,
            RevisionNumber = number,
            State = State,
            ChangeNote = captureBasis is null
                ? $"Answer keys of published Reading revision ({entries.Count} questions)."
                : $"Current rows captured on {now:yyyy-MM-dd}; not proven as served ({entries.Count} questions).",
            SnapshotJson = JsonSerializer.Serialize(
                new Document(SchemaVersion, Kind, paperId, revisionId, now, entries, viewJson, captureBasis),
                Json),
            CreatedBy = actorId.Length > 128 ? actorId[..128] : actorId,
            CreatedAt = now,
        });
        return true;
    }

    private static async Task<List<(ReadingQuestion Question, ReadingPartCode PartCode)>> LoadCurrentAsync(
        LearnerDbContext db, string paperId, CancellationToken ct)
    {
        var rows = await (
                from q in db.ReadingQuestions.AsNoTracking()
                join p in db.ReadingParts.AsNoTracking() on q.ReadingPartId equals p.Id
                where p.PaperId == paperId
                orderby p.PartCode, q.DisplayOrder
                select new { Question = q, p.PartCode })
            .ToListAsync(ct);
        return rows.Select(x => (x.Question, x.PartCode)).ToList();
    }

    private static Entry ToEntry(ReadingQuestion q, ReadingPartCode partCode) => new(
        q.Id,
        q.ReadingPartId,
        q.DisplayOrder,
        q.QuestionType.ToString(),
        q.Points,
        q.OptionsJson ?? "[]",
        q.CorrectAnswerJson ?? "\"\"",
        q.AcceptedSynonymsJson,
        q.CaseSensitive,
        q.OptionDistractorsJson,
        partCode.ToString(),
        q.Stem,
        q.SkillTag,
        q.ReadingSectionId,
        q.ReadingTextId);

    private static async Task<string?> TryBuildViewAsync(LearnerDbContext db, string paperId, CancellationToken ct)
    {
        try
        {
            return ReadingLearnerView.Serialize(await ReadingLearnerView.BuildAsync(db, paperId, ct));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>True when the stored keys and the current rows agree on every grading field and on the set of questions.</summary>
    private static bool SameKeys(IReadOnlyList<Entry> stored, IReadOnlyList<(ReadingQuestion Question, ReadingPartCode PartCode)> current)
    {
        if (stored.Count != current.Count) return false;
        var byId = stored.ToDictionary(e => e.Id, StringComparer.Ordinal);
        foreach (var (q, _) in current)
        {
            if (!byId.TryGetValue(q.Id, out var e)) return false;
            if (!string.Equals(e.PartId, q.ReadingPartId, StringComparison.Ordinal)
                || e.DisplayOrder != q.DisplayOrder
                || !string.Equals(e.Type, q.QuestionType.ToString(), StringComparison.Ordinal)
                || e.Points != q.Points
                || !string.Equals(e.OptionsJson ?? "[]", q.OptionsJson ?? "[]", StringComparison.Ordinal)
                || !string.Equals(e.CorrectAnswerJson, q.CorrectAnswerJson ?? "\"\"", StringComparison.Ordinal)
                || !string.Equals(e.AcceptedSynonymsJson, q.AcceptedSynonymsJson, StringComparison.Ordinal)
                || e.CaseSensitive != q.CaseSensitive
                || !string.Equals(e.OptionDistractorsJson, q.OptionDistractorsJson, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Rewrites an existing snapshot of <paramref name="revisionId"/> with the display copy and the learner view that snapshots
    /// written before 10 Dec 2026 lack, but ONLY when the current rows still equal the stored keys. Returns null on success
    /// (the caller saves), otherwise the reason it was refused. It never changes a stored key.
    /// </summary>
    public static async Task<string?> UpgradeAsync(LearnerDbContext db, string paperId, string revisionId, DateTimeOffset now, CancellationToken ct)
    {
        var row = await db.ContentRevisions
            .FirstOrDefaultAsync(r => r.Id == revisionId && r.ContentItemId == paperId && r.State == State, ct);
        if (row is null) return "no_snapshot";
        var keys = await ReadAsync(db, paperId, revisionId, ct);
        if (keys is null) return "snapshot_unreadable";
        // A labelled capture was complete when it was saved and must stay what was saved on that date: never rewritten.
        if (keys.CaptureBasis is not null) return null;
        var current = await LoadCurrentAsync(db, paperId, ct);
        if (!SameKeys(keys.Questions, current)) return "current_rows_differ_from_stored_keys";
        var viewJson = await TryBuildViewAsync(db, paperId, ct);
        if (viewJson is null) return "view_could_not_be_built";
        var entries = current.Select(x => ToEntry(x.Question, x.PartCode)).ToList();
        row.SnapshotJson = JsonSerializer.Serialize(
            new Document(SchemaVersion, Kind, paperId, revisionId, keys.CapturedAt, entries, viewJson), Json);
        return null;
    }

    /// <summary>True when the snapshot holds the display copy and the learner view (a snapshot written after 10 Dec 2026).</summary>
    public static bool IsComplete(Keys keys)
        => !string.IsNullOrWhiteSpace(keys.ViewJson)
           && keys.Questions.Count > 0
           && keys.Questions.All(e => e.Stem is not null && PartCodeOf(e) is not null);

    /// <summary>
    /// The stored keys of <paramref name="revisionId"/>, or null when none were stored or the stored row cannot be trusted
    /// (unreadable, a different paper or revision, an unknown question type, a repeated question). Null never means "use the
    /// current keys instead".
    /// </summary>
    public static async Task<Keys?> ReadAsync(
        LearnerDbContext db,
        string paperId,
        string revisionId,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(revisionId)) return null;
        var json = await db.ContentRevisions.AsNoTracking()
            .Where(r => r.Id == revisionId && r.ContentItemId == paperId && r.State == State)
            .Select(r => r.SnapshotJson)
            .FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(json)) return null;

        try
        {
            var document = JsonSerializer.Deserialize<Document>(json, Json);
            if (document is null
                || document.Schema != SchemaVersion
                || !string.Equals(document.Kind, Kind, StringComparison.Ordinal)
                || !string.Equals(document.PaperId, paperId, StringComparison.Ordinal)
                || !string.Equals(document.RevisionId, revisionId, StringComparison.Ordinal)
                || document.Questions is not { Count: > 0 })
            {
                return null;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in document.Questions)
            {
                if (entry is null
                    || string.IsNullOrWhiteSpace(entry.Id)
                    || string.IsNullOrWhiteSpace(entry.PartId)
                    || string.IsNullOrWhiteSpace(entry.CorrectAnswerJson)
                    || !seen.Add(entry.Id)
                    || !TryParseType(entry.Type, out _))
                {
                    return null;
                }
            }

            return new Keys(document.PaperId, document.RevisionId, document.CapturedAt, document.Questions, document.ViewJson,
                document.CaptureBasis);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// A detached copy of <paramref name="current"/> carrying the stored revision's grading fields (type, points, options, key,
    /// accepted answers, case rule, distractor map). Never attached to the context.
    /// </summary>
    public static ReadingQuestion ToGradingQuestion(ReadingQuestion current, Entry stored)
    {
        TryParseType(stored.Type, out var type);
        return new ReadingQuestion
        {
            Id = current.Id,
            ReadingPartId = current.ReadingPartId,
            ReadingSectionId = current.ReadingSectionId,
            ReadingTextId = current.ReadingTextId,
            DisplayOrder = current.DisplayOrder,
            Points = stored.Points,
            QuestionType = type,
            Stem = current.Stem,
            OptionsJson = stored.OptionsJson ?? "[]",
            ParagraphIndex = current.ParagraphIndex,
            CorrectAnswerJson = stored.CorrectAnswerJson,
            AcceptedSynonymsJson = stored.AcceptedSynonymsJson,
            CaseSensitive = stored.CaseSensitive,
            ExplanationMarkdown = current.ExplanationMarkdown,
            SkillTag = current.SkillTag,
            Difficulty = current.Difficulty,
            EvidenceSentence = current.EvidenceSentence,
            DistractorRationaleJson = current.DistractorRationaleJson,
            OptionDistractorsJson = stored.OptionDistractorsJson,
            BoxExplanationsJson = current.BoxExplanationsJson,
            ReviewState = current.ReviewState,
            LatestReviewNote = current.LatestReviewNote,
            CreatedAt = current.CreatedAt,
            UpdatedAt = current.UpdatedAt,
        };
    }

    /// <summary>
    /// A detached question carrying everything the post-submit review shows for the revision the attempt started on: the stored
    /// stem, options, points, type and key. Display fields a snapshot written before 10 Dec 2026 never stored (stem, skill tag)
    /// are null, never filled from the current paper. Never attached to the context.
    /// </summary>
    public static ReadingQuestion ToPinnedQuestion(Entry stored)
    {
        TryParseType(stored.Type, out var type);
        return new ReadingQuestion
        {
            Id = stored.Id,
            ReadingPartId = stored.PartId,
            ReadingSectionId = stored.ReadingSectionId,
            ReadingTextId = stored.ReadingTextId,
            DisplayOrder = stored.DisplayOrder,
            Points = stored.Points,
            QuestionType = type,
            Stem = stored.Stem ?? string.Empty,
            OptionsJson = stored.OptionsJson ?? "[]",
            CorrectAnswerJson = stored.CorrectAnswerJson,
            AcceptedSynonymsJson = stored.AcceptedSynonymsJson,
            CaseSensitive = stored.CaseSensitive,
            SkillTag = stored.SkillTag,
            OptionDistractorsJson = stored.OptionDistractorsJson,
        };
    }

    /// <summary>
    /// The parts of the stored revision as detached rows (each with its stored questions) for the post-submit review, or null when
    /// the snapshot was written before the display copy existed (a question without its stem or part): then nothing is invented
    /// and the caller says the review cannot be pinned.
    /// </summary>
    public static List<ReadingPart>? ToPinnedParts(Keys keys, string paperId)
    {
        if (keys.Questions.Count == 0 || keys.Questions.Any(e => e.Stem is null || PartCodeOf(e) is null)) return null;
        return keys.Questions
            .GroupBy(e => PartCodeOf(e)!.Value)
            .OrderBy(g => (int)g.Key)
            .Select(g => new ReadingPart
            {
                Id = g.First().PartId,
                PaperId = paperId,
                PartCode = g.Key,
                MaxRawScore = g.Sum(e => e.Points),
                Questions = g.OrderBy(e => e.DisplayOrder).Select(ToPinnedQuestion).ToList(),
            })
            .ToList();
    }

    /// <summary>The part of a stored question, or null for a snapshot that did not store it.</summary>
    public static ReadingPartCode? PartCodeOf(Entry stored)
        => !string.IsNullOrWhiteSpace(stored.PartCode) && Enum.TryParse<ReadingPartCode>(stored.PartCode, ignoreCase: false, out var code) && Enum.IsDefined(code)
            ? code
            : null;

    private static bool TryParseType(string? value, out ReadingQuestionType type)
    {
        type = default;
        return !string.IsNullOrWhiteSpace(value)
            && !char.IsDigit(value[0])
            && Enum.TryParse(value, ignoreCase: false, out type)
            && Enum.IsDefined(type);
    }
}

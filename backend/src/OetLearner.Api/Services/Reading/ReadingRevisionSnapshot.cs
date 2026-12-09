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
        string? OptionDistractorsJson);

    /// <summary>The stored keys of one revision.</summary>
    public sealed record Keys(
        string PaperId,
        string RevisionId,
        DateTimeOffset CapturedAt,
        IReadOnlyList<Entry> Questions);

    private sealed record Document(
        int Schema,
        string Kind,
        string PaperId,
        string RevisionId,
        DateTimeOffset CapturedAt,
        List<Entry> Questions);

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
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(revisionId) || revisionId.Length > 64) return false;

        var pending = db.ChangeTracker.Entries<ContentRevision>()
            .Any(e => e.State == EntityState.Added && string.Equals(e.Entity.Id, revisionId, StringComparison.Ordinal));
        if (pending) return false;
        if (await db.ContentRevisions.AsNoTracking().AnyAsync(r => r.Id == revisionId, ct)) return false;

        var questions = await (
                from q in db.ReadingQuestions.AsNoTracking()
                join p in db.ReadingParts.AsNoTracking() on q.ReadingPartId equals p.Id
                where p.PaperId == paperId
                orderby p.PartCode, q.DisplayOrder
                select q)
            .ToListAsync(ct);
        if (questions.Count == 0) return false;

        var entries = questions.Select(q => new Entry(
                q.Id,
                q.ReadingPartId,
                q.DisplayOrder,
                q.QuestionType.ToString(),
                q.Points,
                q.OptionsJson ?? "[]",
                q.CorrectAnswerJson ?? "\"\"",
                q.AcceptedSynonymsJson,
                q.CaseSensitive,
                q.OptionDistractorsJson))
            .ToList();

        var number = await db.ContentRevisions.AsNoTracking().CountAsync(r => r.ContentItemId == paperId, ct) + 1;
        db.ContentRevisions.Add(new ContentRevision
        {
            Id = revisionId,
            ContentItemId = paperId,
            RevisionNumber = number,
            State = State,
            ChangeNote = $"Answer keys of published Reading revision ({entries.Count} questions).",
            SnapshotJson = JsonSerializer.Serialize(
                new Document(SchemaVersion, Kind, paperId, revisionId, now, entries),
                Json),
            CreatedBy = actorId.Length > 128 ? actorId[..128] : actorId,
            CreatedAt = now,
        });
        return true;
    }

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

            return new Keys(document.PaperId, document.RevisionId, document.CapturedAt, document.Questions);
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

    private static bool TryParseType(string? value, out ReadingQuestionType type)
    {
        type = default;
        return !string.IsNullOrWhiteSpace(value)
            && !char.IsDigit(value[0])
            && Enum.TryParse(value, ignoreCase: false, out type)
            && Enum.IsDefined(type);
    }
}

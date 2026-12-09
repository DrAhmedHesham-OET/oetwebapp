using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Reading;

/// <summary>
/// Read-only, admin-only export of the exact question ids, the published revision ids and the stored answer data of Reading
/// papers (owner pre-release brief 9 Dec 2026, gate G3). It answers "what exactly is live, under which revision" without
/// reading any learner data: no attempt, answer, score or learner id appears in it, only per-revision attempt COUNTS.
///
/// The envelope is the one the offline comparator expects (<c>export_context</c>, <c>questions</c>, <c>paper_revisions</c>),
/// serialised in snake_case. Variants are the stored ordered JSON array, never split or normalised; the raw stored JSON of the
/// key and the variants is returned beside the decoded values so nothing is lost to a presentation choice.
///
/// It writes nothing except one <c>AuditEvent</c> (<c>reading.revision_export</c>), calls no provider, never runs on a schedule
/// and never in CI. It changes no attempt, answer, grade, credit, revision or visibility.
/// </summary>
public interface IReadingRevisionExportService
{
    /// <param name="paperIds">The papers to export; null or empty exports every Reading paper.</param>
    Task<ReadingRevisionExport> ExportAsync(IReadOnlyCollection<string>? paperIds, string actorId, CancellationToken ct);
}

public sealed record ReadingRevisionExport(
    ReadingRevisionExportContext ExportContext,
    IReadOnlyList<ReadingRevisionExportQuestion> Questions,
    IReadOnlyList<ReadingRevisionExportPaperRevision> PaperRevisions,
    IReadOnlyList<ReadingRevisionExportAttemptCount> AttemptCounts);

public sealed record ReadingRevisionExportContext(
    string Environment,
    string Source,
    DateTimeOffset CapturedAt,
    bool ReadOnly,
    string MultipleBlanksMode,
    string? MultipleBlanksModeProof,
    int PaperCount,
    int QuestionCount,
    string RowHashFormula,
    string QuestionsSha256,
    IReadOnlyList<string> PaperIdsNotFound);

public sealed record ReadingRevisionExportQuestion(
    string QuestionId,
    string PaperId,
    int QuestionNumber,
    string? PaperRevisionId,
    string PaperStatus,
    string Visibility,
    string Stem,
    string Type,
    string Key,
    IReadOnlyList<string>? Variants,
    int Points,
    string? Evidence,
    string QuestionStatus,
    string Part,
    string PartId,
    string? SectionId,
    string OptionsJson,
    string KeyRaw,
    string? VariantsRaw,
    bool CaseSensitive,
    string RowSha256);

public sealed record ReadingRevisionExportPaperRevision(
    string PaperId,
    string? PaperTitle,
    string? PaperRevisionId,
    bool IsCurrent,
    string? PaperStatus,
    string? Visibility,
    bool SnapshotPresent,
    string? SnapshotSha256,
    int? SnapshotQuestionCount,
    DateTimeOffset? SnapshotCapturedAt,
    bool? SnapshotMatchesCurrentRows,
    int? CurrentQuestionCount,
    string? CurrentRowsSha256);

/// <summary>How many attempts are pinned to a revision, by status. Counts only; no learner is identified.</summary>
public sealed record ReadingRevisionExportAttemptCount(
    string PaperId,
    string? PaperRevisionId,
    bool IsCurrentRevision,
    string Status,
    bool Held,
    int Count);

public sealed class ReadingRevisionExportService(
    LearnerDbContext db,
    IHostEnvironment environment) : IReadingRevisionExportService
{
    public const int MaxPapers = 300;

    private const string RowHashFormula =
        "SHA-256 (lower-case hex) of the compact JSON array [questionId, partId, displayOrder, type, points, "
        + "correctAnswerJson, acceptedSynonymsJson, caseSensitive, optionsJson, optionDistractorsJson] of the stored values, "
        + "serialised with System.Text.Json defaults (non-ASCII and HTML-sensitive characters are \\uXXXX-escaped; a missing "
        + "options value is \"[]\", a missing key is the JSON text \"\"); questions_sha256 hashes the row hashes in output "
        + "order joined by a line feed.";

    public async Task<ReadingRevisionExport> ExportAsync(
        IReadOnlyCollection<string>? paperIds,
        string actorId,
        CancellationToken ct)
    {
        var requested = (paperIds ?? [])
            .Select(id => id?.Trim())
            .Where(id => !string.IsNullOrEmpty(id))
            .Select(id => id!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (requested.Count > MaxPapers)
            throw new InvalidOperationException($"At most {MaxPapers} papers can be exported in one request.");

        var papersQuery = db.ContentPapers.AsNoTracking().Where(p => p.SubtestCode == "reading");
        if (requested.Count > 0)
            papersQuery = papersQuery.Where(p => requested.Contains(p.Id));
        var papers = await papersQuery
            .Select(p => new PaperRow(p.Id, p.Title, p.Status, p.CandidateVisible, p.PublishedRevisionId))
            .ToListAsync(ct);
        papers = papers
            .OrderBy(p => p.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Id, StringComparer.Ordinal)
            .ToList();
        var paperById = papers.ToDictionary(p => p.Id, StringComparer.Ordinal);
        var notFound = requested.Where(id => !paperById.ContainsKey(id)).OrderBy(id => id, StringComparer.Ordinal).ToList();
        var paperIdList = paperById.Keys.ToList();

        var parts = await db.ReadingParts.AsNoTracking()
            .Where(p => paperIdList.Contains(p.PaperId))
            .Select(p => new PartRow(p.Id, p.PaperId, p.PartCode))
            .ToListAsync(ct);
        var partById = parts.ToDictionary(p => p.Id, StringComparer.Ordinal);
        var partIds = partById.Keys.ToList();
        var questions = await db.ReadingQuestions.AsNoTracking()
            .Where(q => partIds.Contains(q.ReadingPartId))
            .ToListAsync(ct);

        var paperOrder = papers.Select((p, i) => (p.Id, i)).ToDictionary(x => x.Id, x => x.i, StringComparer.Ordinal);
        var ordered = questions
            .Select(q => (Question: q, Part: partById[q.ReadingPartId]))
            .OrderBy(x => paperOrder[x.Part.PaperId])
            .ThenBy(x => (int)x.Part.PartCode)
            .ThenBy(x => x.Question.DisplayOrder)
            .ThenBy(x => x.Question.Id, StringComparer.Ordinal)
            .ToList();

        var exported = new List<ReadingRevisionExportQuestion>(ordered.Count);
        var rowHashesByPaper = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var currentRowDigests = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (q, part) in ordered)
        {
            var paper = paperById[part.PaperId];
            var rowHash = RowHash(
                q.Id, q.ReadingPartId, q.DisplayOrder, q.QuestionType.ToString(), q.Points,
                q.CorrectAnswerJson ?? "\"\"", q.AcceptedSynonymsJson, q.CaseSensitive,
                q.OptionsJson ?? "[]", q.OptionDistractorsJson);
            exported.Add(new ReadingRevisionExportQuestion(
                q.Id,
                paper.Id,
                q.DisplayOrder,
                paper.PublishedRevisionId,
                paper.Status.ToString(),
                paper.CandidateVisible ? "visible" : "hidden",
                q.Stem,
                q.QuestionType.ToString(),
                DecodeKey(q.CorrectAnswerJson),
                ParseVariants(q.AcceptedSynonymsJson),
                q.Points,
                q.EvidenceSentence,
                q.ReviewState.ToString(),
                part.PartCode.ToString(),
                q.ReadingPartId,
                q.ReadingSectionId,
                q.OptionsJson ?? "[]",
                q.CorrectAnswerJson ?? "\"\"",
                q.AcceptedSynonymsJson,
                q.CaseSensitive,
                rowHash));
            if (!rowHashesByPaper.TryGetValue(paper.Id, out var list))
                rowHashesByPaper[paper.Id] = list = [];
            list.Add(rowHash);
        }
        foreach (var (paperId, hashes) in rowHashesByPaper)
            currentRowDigests[paperId] = Sha256(string.Join('\n', hashes));

        // Stored answer-key snapshots (ContentRevisions): the current revision's and every retired one.
        var snapshots = await db.ContentRevisions.AsNoTracking()
            .Where(r => r.State == ReadingRevisionSnapshot.State && paperIdList.Contains(r.ContentItemId))
            .Select(r => new SnapshotRow(r.Id, r.ContentItemId, r.SnapshotJson, r.CreatedAt))
            .ToListAsync(ct);
        var snapshotsByPaper = snapshots
            .GroupBy(s => s.PaperId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(s => s.CreatedAt).ToList(), StringComparer.Ordinal);

        var revisions = new List<ReadingRevisionExportPaperRevision>();
        foreach (var paper in papers)
        {
            snapshotsByPaper.TryGetValue(paper.Id, out var paperSnapshots);
            paperSnapshots ??= [];
            var currentCount = rowHashesByPaper.TryGetValue(paper.Id, out var currentHashes) ? currentHashes.Count : 0;
            var currentDigest = currentRowDigests.GetValueOrDefault(paper.Id);

            var currentSnapshot = string.IsNullOrWhiteSpace(paper.PublishedRevisionId)
                ? null
                : paperSnapshots.FirstOrDefault(s => string.Equals(s.RevisionId, paper.PublishedRevisionId, StringComparison.Ordinal));
            bool? matches = null;
            int? snapshotCount = null;
            if (currentSnapshot is not null)
            {
                var keys = await ReadingRevisionSnapshot.ReadAsync(db, paper.Id, currentSnapshot.RevisionId, ct);
                snapshotCount = keys?.Questions.Count ?? CountQuestions(currentSnapshot.Json);
                if (keys is not null)
                {
                    // Order-independent: the sorted row hashes of the stored keys against those of the current rows. A
                    // published revision's rows are immutable, so anything but true means the rows changed in place.
                    var storedHashes = keys.Questions
                        .Select(e => RowHash(
                            e.Id, e.PartId, e.DisplayOrder, e.Type, e.Points,
                            e.CorrectAnswerJson, e.AcceptedSynonymsJson, e.CaseSensitive,
                            e.OptionsJson, e.OptionDistractorsJson))
                        .OrderBy(h => h, StringComparer.Ordinal);
                    var liveHashes = (currentHashes ?? []).OrderBy(h => h, StringComparer.Ordinal);
                    matches = storedHashes.SequenceEqual(liveHashes, StringComparer.Ordinal);
                }
            }

            revisions.Add(new ReadingRevisionExportPaperRevision(
                paper.Id,
                paper.Title,
                paper.PublishedRevisionId,
                IsCurrent: true,
                paper.Status.ToString(),
                paper.CandidateVisible ? "visible" : "hidden",
                SnapshotPresent: currentSnapshot is not null,
                currentSnapshot is null ? null : Sha256(currentSnapshot.Json),
                snapshotCount,
                currentSnapshot?.CreatedAt,
                matches,
                currentCount,
                currentDigest));

            foreach (var retired in paperSnapshots.Where(s =>
                         !string.Equals(s.RevisionId, paper.PublishedRevisionId, StringComparison.Ordinal)))
            {
                revisions.Add(new ReadingRevisionExportPaperRevision(
                    paper.Id,
                    paper.Title,
                    retired.RevisionId,
                    IsCurrent: false,
                    PaperStatus: null,
                    Visibility: null,
                    SnapshotPresent: true,
                    Sha256(retired.Json),
                    CountQuestions(retired.Json),
                    retired.CreatedAt,
                    SnapshotMatchesCurrentRows: null,
                    CurrentQuestionCount: null,
                    CurrentRowsSha256: null));
            }
        }

        // Attempt counts per pinned revision and status (no learner identifier, no answer).
        var attemptGroups = await db.ReadingAttempts.AsNoTracking()
            .Where(a => paperIdList.Contains(a.PaperId))
            .GroupBy(a => new { a.PaperId, a.PaperRevisionId, a.Status, a.RequiresAdminReview })
            .Select(g => new { g.Key.PaperId, g.Key.PaperRevisionId, g.Key.Status, g.Key.RequiresAdminReview, Count = g.Count() })
            .ToListAsync(ct);
        var attemptCounts = attemptGroups
            .Select(g => new ReadingRevisionExportAttemptCount(
                g.PaperId,
                g.PaperRevisionId,
                paperById.TryGetValue(g.PaperId, out var owner)
                    && string.Equals(owner.PublishedRevisionId, g.PaperRevisionId, StringComparison.Ordinal),
                g.Status.ToString(),
                g.RequiresAdminReview,
                g.Count))
            .OrderBy(c => paperOrder.GetValueOrDefault(c.PaperId, int.MaxValue))
            .ThenBy(c => c.PaperRevisionId, StringComparer.Ordinal)
            .ThenBy(c => c.Status, StringComparer.Ordinal)
            .ToList();

        var now = DateTimeOffset.UtcNow;
        var context = new ReadingRevisionExportContext(
            Environment: environment.IsProduction() ? "production" : environment.IsStaging() ? "staging" : "synthetic",
            Source: "GET /v1/admin/reading/revision-export (ReadingRevisionExportService; ContentPapers, ReadingParts, "
                + "ReadingQuestions, ContentRevisions answer-key snapshots, ReadingAttempts counts)",
            CapturedAt: now,
            ReadOnly: true,
            MultipleBlanksMode: "unverified",
            MultipleBlanksModeProof: null,
            PaperCount: papers.Count,
            QuestionCount: exported.Count,
            RowHashFormula: RowHashFormula,
            QuestionsSha256: Sha256(string.Join('\n', exported.Select(e => e.RowSha256))),
            PaperIdsNotFound: notFound);

        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = now,
            ActorId = actorId,
            ActorName = actorId,
            Action = "reading.revision_export",
            ResourceType = "ReadingPaper",
            ResourceId = requested.Count == 1 ? requested[0] : "multiple",
            Details = JsonSerializer.Serialize(new
            {
                requestedPapers = requested.Count,
                exportedPapers = papers.Count,
                exportedQuestions = exported.Count,
                notFound = notFound.Count,
                questionsSha256 = context.QuestionsSha256,
            }),
        });
        await db.SaveChangesAsync(ct);

        return new ReadingRevisionExport(context, exported, revisions, attemptCounts);
    }

    private sealed record PaperRow(string Id, string Title, ContentStatus Status, bool CandidateVisible, string? PublishedRevisionId);

    private sealed record PartRow(string Id, string PaperId, ReadingPartCode PartCode);

    private sealed record SnapshotRow(string RevisionId, string PaperId, string Json, DateTimeOffset CreatedAt);

    private static string RowHash(
        string id, string partId, int displayOrder, string type, int points,
        string correct, string? accepted, bool caseSensitive, string options, string? distractors)
        => Sha256(JsonSerializer.Serialize(new object?[]
        {
            id, partId, displayOrder, type, points, correct, accepted, caseSensitive, options, distractors,
        }));

    private static string Sha256(string value)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    /// <summary>The stored key as text: a JSON string is decoded, anything else (an array of keys) stays its JSON text.</summary>
    private static string DecodeKey(string? correctAnswerJson)
    {
        if (string.IsNullOrEmpty(correctAnswerJson)) return string.Empty;
        try
        {
            using var doc = JsonDocument.Parse(correctAnswerJson);
            return doc.RootElement.ValueKind == JsonValueKind.String
                ? doc.RootElement.GetString() ?? string.Empty
                : correctAnswerJson;
        }
        catch (JsonException)
        {
            return correctAnswerJson;
        }
    }

    /// <summary>The stored ordered array of accepted strings, untouched; null when the stored value is absent or not an array of strings.</summary>
    private static IReadOnlyList<string>? ParseVariants(string? acceptedSynonymsJson)
    {
        if (string.IsNullOrWhiteSpace(acceptedSynonymsJson)) return [];
        try
        {
            using var doc = JsonDocument.Parse(acceptedSynonymsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
            var list = new List<string>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String) return null;
                list.Add(item.GetString() ?? string.Empty);
            }
            return list;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static int? CountQuestions(string snapshotJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(snapshotJson);
            return doc.RootElement.TryGetProperty("questions", out var q) && q.ValueKind == JsonValueKind.Array
                ? q.GetArrayLength()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

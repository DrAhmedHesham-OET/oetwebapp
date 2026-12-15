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
/// Two shapes, both serialised in snake_case:
/// <list type="bullet">
/// <item><c>comparator</c> (default): <c>export_context</c>, <c>questions</c>, <c>paper_revisions</c>, <c>attempt_counts</c> (the
/// envelope of the offline comparator of package RPA-2026-12-09-v1).</item>
/// <item><c>rpa_v2</c>: <c>context</c> (format <c>RPA_REVISION_AWARE_EXPORT_V2</c>), <c>papers</c>, <c>questions</c> (the input of
/// <c>stage_guarded_plan.py</c> of package RPA-2026-12-09-v2: exact <c>raw_key_json</c> / <c>raw_variants_json</c>, SQL NULL kept as
/// null, integer points, verbatim evidence).</item>
/// </list>
///
/// Variants are the stored ordered JSON array, never split or normalised; the raw stored JSON of the key and the variants is
/// returned beside the decoded values so nothing is lost to a presentation choice. The export states the environment it ran in
/// (<c>production</c> / <c>staging</c> / <c>synthetic</c>); it never claims to be an isolated staging export when it is not.
///
/// It writes nothing except one <c>AuditEvent</c> (<c>reading.revision_export</c>), calls no provider, never runs on a schedule
/// and never in CI. It changes no attempt, answer, grade, credit, revision or visibility.
/// </summary>
public interface IReadingRevisionExportService
{
    /// <param name="paperIds">Papers to export; null or empty exports every Reading paper (or, with <paramref name="questionIds"/>,
    /// every paper that holds one of those questions).</param>
    /// <param name="questionIds">When given, only these questions are exported (and only the papers that hold them).</param>
    /// <param name="format"><c>comparator</c> (default) or <c>rpa_v2</c>.</param>
    Task<object> ExportAsync(
        IReadOnlyCollection<string>? paperIds,
        IReadOnlyCollection<string>? questionIds,
        string? format,
        string actorId,
        CancellationToken ct);
}

public sealed record ReadingRevisionExportRequest(
    IReadOnlyList<string>? PaperIds,
    IReadOnlyList<string>? QuestionIds,
    string? Format);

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
    IReadOnlyList<string> PaperIdsNotFound,
    IReadOnlyList<string> QuestionIdsNotFound);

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
    string RowSha256,
    string? ExplanationMarkdown = null);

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
    string? CurrentRowsSha256,
    // Null for a copy of the revision as published; otherwise why it is not proof of what was served.
    string? SnapshotCaptureBasis);

/// <summary>How many attempts are pinned to a revision, by status. Counts only; no learner is identified.</summary>
public sealed record ReadingRevisionExportAttemptCount(
    string PaperId,
    string? PaperRevisionId,
    bool IsCurrentRevision,
    string Status,
    bool Held,
    int Count);

// RPA_REVISION_AWARE_EXPORT_V2 (input of stage_guarded_plan.py, package RPA-2026-12-09-v2)

public sealed record RpaExportV2(
    RpaExportV2Context Context,
    IReadOnlyList<RpaExportV2Paper> Papers,
    IReadOnlyList<RpaExportV2Question> Questions);

public sealed record RpaExportV2Context(
    string Format,
    string Environment,
    bool ReadOnly,
    bool Isolated,
    bool ContainsLearnerRecords,
    string Operator,
    DateTimeOffset CapturedAt,
    string EvidenceRef,
    int PaperCount,
    int QuestionCount,
    IReadOnlyList<string> QuestionIdsNotFound);

public sealed record RpaExportV2Paper(
    string PaperId,
    string? RevisionId,
    string Status,
    string Visibility);

public sealed record RpaExportV2Question(
    string QuestionId,
    string PaperId,
    int QuestionNumber,
    string? RevisionId,
    string PaperStatus,
    string Visibility,
    string QuestionStatus,
    string Stem,
    string Type,
    string Key,
    string RawKeyJson,
    IReadOnlyList<string>? Variants,
    string? RawVariantsJson,
    int Points,
    string? Evidence,
    string? RawOptionsJson = null,
    string? Explanation = null);

public sealed class ReadingRevisionExportService(
    LearnerDbContext db,
    IHostEnvironment environment) : IReadingRevisionExportService
{
    public const int MaxPapers = 300;
    public const int MaxQuestions = 3000;
    public const string FormatComparator = "comparator";
    public const string FormatRpaV2 = "rpa_v2";

    private const string RowHashFormula =
        "SHA-256 (lower-case hex) of the compact JSON array [questionId, partId, displayOrder, type, points, "
        + "correctAnswerJson, acceptedSynonymsJson, caseSensitive, optionsJson, optionDistractorsJson] of the stored values, "
        + "serialised with System.Text.Json defaults (non-ASCII and HTML-sensitive characters are \\uXXXX-escaped; a missing "
        + "options value is \"[]\", a missing key is the JSON text \"\"); questions_sha256 hashes the row hashes in output "
        + "order joined by a line feed.";

    public async Task<object> ExportAsync(
        IReadOnlyCollection<string>? paperIds,
        IReadOnlyCollection<string>? questionIds,
        string? format,
        string actorId,
        CancellationToken ct)
    {
        var shape = string.IsNullOrWhiteSpace(format) ? FormatComparator : format.Trim().ToLowerInvariant();
        if (shape is not (FormatComparator or FormatRpaV2))
            throw new InvalidOperationException($"format must be '{FormatComparator}' or '{FormatRpaV2}'.");

        var requested = Clean(paperIds);
        if (requested.Count > MaxPapers)
            throw new InvalidOperationException($"At most {MaxPapers} papers can be exported in one request.");
        var requestedQuestions = Clean(questionIds);
        if (requestedQuestions.Count > MaxQuestions)
            throw new InvalidOperationException($"At most {MaxQuestions} questions can be exported in one request.");

        // The papers in scope: the requested papers, narrowed (or, with none requested, derived) from the requested questions.
        List<string>? paperScope = requested.Count > 0 ? requested : null;
        if (requestedQuestions.Count > 0)
        {
            var questionPartIds = await db.ReadingQuestions.AsNoTracking()
                .Where(q => requestedQuestions.Contains(q.Id))
                .Select(q => q.ReadingPartId)
                .Distinct()
                .ToListAsync(ct);
            var questionPaperIds = await db.ReadingParts.AsNoTracking()
                .Where(p => questionPartIds.Contains(p.Id))
                .Select(p => p.PaperId)
                .Distinct()
                .ToListAsync(ct);
            paperScope = paperScope is null
                ? questionPaperIds
                : paperScope.Where(id => questionPaperIds.Contains(id)).ToList();
        }

        var papersQuery = db.ContentPapers.AsNoTracking().Where(p => p.SubtestCode == "reading");
        if (paperScope is not null)
            papersQuery = papersQuery.Where(p => paperScope.Contains(p.Id));
        var papers = await papersQuery
            .Select(p => new PaperRow(p.Id, p.Title, p.Status, p.CandidateVisible, p.PublishedRevisionId))
            .ToListAsync(ct);
        papers = papers
            .OrderBy(p => p.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Id, StringComparer.Ordinal)
            .ToList();
        var paperById = papers.ToDictionary(p => p.Id, StringComparer.Ordinal);
        var paperIdsNotFound = requested.Where(id => !paperById.ContainsKey(id)).OrderBy(id => id, StringComparer.Ordinal).ToList();
        var paperIdList = paperById.Keys.ToList();

        // Every question of every paper in scope is loaded, so the per-paper digests and the snapshot comparison always cover
        // the whole paper; only the questions asked for are listed.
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
        var wanted = requestedQuestions.Count > 0
            ? requestedQuestions.ToHashSet(StringComparer.Ordinal)
            : null;

        var exported = new List<ReadingRevisionExportQuestion>(ordered.Count);
        var rowHashesByPaper = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (q, part) in ordered)
        {
            var paper = paperById[part.PaperId];
            var rowHash = RowHash(
                q.Id, q.ReadingPartId, q.DisplayOrder, q.QuestionType.ToString(), q.Points,
                q.CorrectAnswerJson ?? "\"\"", q.AcceptedSynonymsJson, q.CaseSensitive,
                q.OptionsJson ?? "[]", q.OptionDistractorsJson);
            if (!rowHashesByPaper.TryGetValue(paper.Id, out var list))
                rowHashesByPaper[paper.Id] = list = [];
            list.Add(rowHash);

            if (wanted is not null && !wanted.Contains(q.Id)) continue;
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
                rowHash,
                q.ExplanationMarkdown));
        }
        var questionIdsNotFound = wanted is null
            ? new List<string>()
            : requestedQuestions
                .Where(id => !exported.Any(e => string.Equals(e.QuestionId, id, StringComparison.Ordinal)))
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToList();

        var now = DateTimeOffset.UtcNow;
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
        var envName = environment.IsProduction() ? "production" : environment.IsStaging() ? "staging" : "synthetic";
        var auditId = Guid.NewGuid().ToString("N");
        object payload;

        if (shape == FormatRpaV2)
        {
            payload = new RpaExportV2(
                new RpaExportV2Context(
                    Format: "RPA_REVISION_AWARE_EXPORT_V2",
                    Environment: envName,
                    ReadOnly: true,
                    // Derived from the environment name only: the operator still verifies the real isolation of the runtime.
                    Isolated: !environment.IsProduction(),
                    ContainsLearnerRecords: false,
                    Operator: actorId,
                    CapturedAt: now,
                    EvidenceRef: $"audit:reading.revision_export:{auditId}",
                    PaperCount: papers.Count(p => exported.Any(e => e.PaperId == p.Id)),
                    QuestionCount: exported.Count,
                    QuestionIdsNotFound: questionIdsNotFound),
                papers
                    .Where(p => exported.Any(e => string.Equals(e.PaperId, p.Id, StringComparison.Ordinal)))
                    .Select(p => new RpaExportV2Paper(
                        p.Id,
                        p.PublishedRevisionId,
                        p.Status.ToString(),
                        p.CandidateVisible ? "visible" : "hidden"))
                    .ToList(),
                exported
                    .Select(e => new RpaExportV2Question(
                        e.QuestionId,
                        e.PaperId,
                        e.QuestionNumber,
                        e.PaperRevisionId,
                        e.PaperStatus,
                        e.Visibility,
                        e.QuestionStatus,
                        e.Stem,
                        e.Type,
                        e.Key,
                        e.KeyRaw,
                        // SQL NULL stays null; an empty stored array stays [].
                        e.VariantsRaw is null ? null : e.Variants,
                        e.VariantsRaw,
                        e.Points,
                        e.Evidence,
                        e.OptionsJson,
                        e.ExplanationMarkdown))
                    .ToList());
        }
        else
        {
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
                rowHashesByPaper.TryGetValue(paper.Id, out var currentHashes);
                var currentCount = currentHashes?.Count ?? 0;
                var currentDigest = currentHashes is null ? null : Sha256(string.Join('\n', currentHashes));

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
                    currentDigest,
                    currentSnapshot is null ? null : CaptureBasisOf(currentSnapshot.Json)));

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
                        CurrentRowsSha256: null,
                        CaptureBasisOf(retired.Json)));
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

            var context = new ReadingRevisionExportContext(
                Environment: envName,
                Source: "GET|POST /v1/admin/reading/revision-export (ReadingRevisionExportService; ContentPapers, ReadingParts, "
                    + "ReadingQuestions, ContentRevisions answer-key snapshots, ReadingAttempts counts)",
                CapturedAt: now,
                ReadOnly: true,
                MultipleBlanksMode: "unverified",
                MultipleBlanksModeProof: null,
                PaperCount: papers.Count,
                QuestionCount: exported.Count,
                RowHashFormula: RowHashFormula,
                QuestionsSha256: Sha256(string.Join('\n', exported.Select(e => e.RowSha256))),
                PaperIdsNotFound: paperIdsNotFound,
                QuestionIdsNotFound: questionIdsNotFound);
            payload = new ReadingRevisionExport(context, exported, revisions, attemptCounts);
        }

        db.AuditEvents.Add(new AuditEvent
        {
            Id = auditId,
            OccurredAt = now,
            ActorId = actorId,
            ActorName = actorId,
            Action = "reading.revision_export",
            ResourceType = "ReadingPaper",
            ResourceId = requested.Count == 1 ? requested[0] : "multiple",
            Details = JsonSerializer.Serialize(new
            {
                format = shape,
                environment = envName,
                requestedPapers = requested.Count,
                requestedQuestions = requestedQuestions.Count,
                exportedPapers = papers.Count,
                exportedQuestions = exported.Count,
                papersNotFound = paperIdsNotFound.Count,
                questionsNotFound = questionIdsNotFound.Count,
                questionsSha256 = Sha256(string.Join('\n', exported.Select(e => e.RowSha256))),
            }),
        });
        await db.SaveChangesAsync(ct);

        return payload;
    }

    private static List<string> Clean(IReadOnlyCollection<string>? ids)
        => (ids ?? [])
            .Select(id => id?.Trim())
            .Where(id => !string.IsNullOrEmpty(id))
            .Select(id => id!)
            .Distinct(StringComparer.Ordinal)
            .ToList();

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

    private static string? CaptureBasisOf(string snapshotJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(snapshotJson);
            return doc.RootElement.TryGetProperty("captureBasis", out var basis) && basis.ValueKind == JsonValueKind.String
                ? basis.GetString()
                : null;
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

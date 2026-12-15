using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Reading;

/// <summary>
/// Guarded DRY RUN of the Reading Part A correction package RPA-2026-12-09-v2 (owner hold of 9 Dec 2026: nothing is applied,
/// re-marked or published until the technical fix is independently verified). An admin posts the package's proposal rows
/// (<c>APPROVED_BASE_PROPOSALS.jsonl</c> rows verbatim; extra properties are ignored) and gets, per question, what a guarded apply
/// WOULD do against the live stored data: the exact current revision, the old-value guard, the changed fields and the rollback
/// descriptor, or the exact reason it is blocked.
///
/// It mirrors the guards of the package's <c>stage_guarded_plan.py</c> (exact id and ordinal, current revision equals the guarded
/// revision, status and visibility, every old stored field, no silent rebase, Sample 1 hidden and unpublished, SQL NULL variants
/// equal to []), with one difference the package cannot know: this runs against the environment it is deployed in and says so
/// (<c>environment</c>), it never claims to be isolated staging, and every plan carries <c>apply_allowed = false</c> and
/// <c>applied_writes = 0</c>.
///
/// It has no apply path. It writes nothing except the one export audit row of the read it reuses and one
/// <c>reading.correction_dry_run</c> audit row; it changes no question, revision, attempt, grade, credit or visibility, calls no
/// provider, never runs on a schedule and never in CI. The 21 held precondition rows are reported as held, never evaluated.
/// </summary>
public interface IReadingCorrectionDryRunService
{
    Task<ReadingCorrectionDryRunResult> RunAsync(ReadingCorrectionDryRunRequest request, string actorId, CancellationToken ct);
}

public sealed record ReadingCorrectionDryRunRequest(
    [property: JsonPropertyName("rows")] IReadOnlyList<ReadingCorrectionProposalRow>? Rows,
    [property: JsonPropertyName("package_version")] string? PackageVersion);

public sealed record ReadingCorrectionProposalRow(
    [property: JsonPropertyName("question_id")] string QuestionId,
    [property: JsonPropertyName("paper_id")] string PaperId,
    [property: JsonPropertyName("question_number")] int QuestionNumber,
    [property: JsonPropertyName("bucket")] string Bucket,
    [property: JsonPropertyName("expected_revision_from_v1_not_verified")] string? ExpectedRevisionId,
    [property: JsonPropertyName("candidate_expected_paper_status")] string? ExpectedPaperStatus,
    [property: JsonPropertyName("candidate_expected_question_status")] string? ExpectedQuestionStatus,
    [property: JsonPropertyName("candidate_expected_candidate_visibility")] string? ExpectedVisibility,
    [property: JsonPropertyName("candidate_old_guard_not_authoritative")] ReadingCorrectionFields? OldGuard,
    [property: JsonPropertyName("target")] ReadingCorrectionFields? Target);

public sealed record ReadingCorrectionFields(
    [property: JsonPropertyName("stem")] string? Stem,
    [property: JsonPropertyName("type")] string? Type,
    [property: JsonPropertyName("key")] string? Key,
    [property: JsonPropertyName("variants")] IReadOnlyList<string>? Variants,
    [property: JsonPropertyName("points")] int Points,
    // 16 Dec 2026 (owner decision 1): the answer options and the explanation. Both are optional: a row that does not carry them
    // neither guards nor changes them, so every earlier package keeps working exactly as before.
    [property: JsonPropertyName("options")] IReadOnlyList<string>? Options = null,
    [property: JsonPropertyName("explanation")] string? Explanation = null);

public sealed record ReadingCorrectionDryRunResult(
    string Format,
    string Environment,
    string PackageVersion,
    DateTimeOffset CapturedAt,
    bool ApplyAllowed,
    int AppliedWrites,
    string Note,
    ReadingCorrectionDryRunSummary Summary,
    IReadOnlyList<ReadingCorrectionDryRunItem> Items,
    string ExportEvidenceRef,
    ReadingRevisionSafetyReport.RemarkState AutomaticRemarking);

public sealed record ReadingCorrectionDryRunSummary(
    int Rows,
    int WouldChange,
    int AlreadyAtTarget,
    int Blocked,
    int Held,
    int HiddenVerified,
    int HiddenNotVerified,
    int PapersBlocked,
    IReadOnlyDictionary<string, int> BlockedByReason,
    int PapersWithOpenAttempts);

public sealed record ReadingCorrectionDryRunItem(
    string QuestionId,
    string PaperId,
    int QuestionNumber,
    /// <summary>would_change | already_at_target | blocked | held | hidden_verified | hidden_not_verified</summary>
    string Status,
    string? CurrentRevisionId,
    IReadOnlyList<string> Reasons,
    IReadOnlyList<string> ChangedFields,
    ReadingCorrectionFields? Before,
    ReadingCorrectionFields? After,
    string? RawKeyJsonBefore,
    string? RawVariantsJsonBefore);

public sealed class ReadingCorrectionDryRunService(
    LearnerDbContext db,
    IReadingRevisionExportService exporter) : IReadingCorrectionDryRunService
{
    public const int MaxRows = 1000;
    public const string ExpectedPackageVersion = "RPA-2026-12-09-v2";

    public async Task<ReadingCorrectionDryRunResult> RunAsync(
        ReadingCorrectionDryRunRequest request, string actorId, CancellationToken ct)
    {
        var rows = request?.Rows ?? [];
        if (rows.Count == 0)
            throw new InvalidOperationException("rows is required: post the package proposal rows.");
        if (rows.Count > MaxRows)
            throw new InvalidOperationException($"At most {MaxRows} rows can be checked in one request.");
        var version = string.IsNullOrWhiteSpace(request!.PackageVersion) ? ExpectedPackageVersion : request.PackageVersion.Trim();

        var dup = rows.GroupBy(r => r.QuestionId, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null)
            throw new InvalidOperationException("Duplicate question_id in the proposal rows: " + dup.Key);
        if (rows.Any(r => string.IsNullOrWhiteSpace(r.QuestionId) || string.IsNullOrWhiteSpace(r.PaperId)
                          || string.IsNullOrWhiteSpace(r.Bucket)))
            throw new InvalidOperationException("Every row needs question_id, paper_id and bucket.");

        // The live read: the same exact-id, revision-aware export the owner's G3 brief asked for (one audit row of its own).
        var export = (RpaExportV2)await exporter.ExportAsync(
            null, rows.Select(r => r.QuestionId).ToList(), ReadingRevisionExportService.FormatRpaV2, actorId, ct);
        var live = export.Questions.ToDictionary(q => q.QuestionId, StringComparer.Ordinal);

        var items = new List<ReadingCorrectionDryRunItem>(rows.Count);
        foreach (var row in rows)
        {
            live.TryGetValue(row.QuestionId, out var q);
            items.Add(Evaluate(row, q));
        }

        // Active-learner protection: a paper that still has an in-progress attempt is not safe to unpublish and republish yet
        // (the learner player still reads the current rows). Such a row is reported blocked, never as a change to apply.
        var wouldChangePapers = items.Where(i => i.Status == "would_change").Select(i => i.PaperId)
            .Distinct(StringComparer.Ordinal).ToList();
        var openByPaper = wouldChangePapers.Count == 0
            ? new Dictionary<string, int>(StringComparer.Ordinal)
            : (await db.ReadingAttempts.AsNoTracking()
                .Where(a => a.Status == ReadingAttemptStatus.InProgress && wouldChangePapers.Contains(a.PaperId))
                .GroupBy(a => a.PaperId)
                .Select(g => new { PaperId = g.Key, Count = g.Count() })
                .ToListAsync(ct))
                .ToDictionary(x => x.PaperId, x => x.Count, StringComparer.Ordinal);
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].Status == "would_change" && openByPaper.TryGetValue(items[i].PaperId, out var open))
                items[i] = items[i] with { Status = "blocked", Reasons = ["open_attempts_present: " + open] };
        }

        // A paper-level conflict can ripple across a paper (the package's own rule): any blocked row marks its paper.
        var blockedPapers = items.Where(i => i.Status == "blocked").Select(i => i.PaperId).ToHashSet(StringComparer.Ordinal);
        var byReason = items.Where(i => i.Status == "blocked")
            .SelectMany(i => i.Reasons.Select(r => r.Split(':')[0]))
            .GroupBy(r => r, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        int Count(string s) => items.Count(i => i.Status == s);
        var summary = new ReadingCorrectionDryRunSummary(
            items.Count, Count("would_change"), Count("already_at_target"), Count("blocked"), Count("held"),
            Count("hidden_verified"), Count("hidden_not_verified"), blockedPapers.Count, byReason, openByPaper.Count);

        var now = DateTimeOffset.UtcNow;
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = now,
            ActorId = actorId,
            ActorName = actorId,
            Action = "reading.correction_dry_run",
            ResourceType = "ReadingPaper",
            ResourceId = "multiple",
            Details = JsonSerializer.Serialize(new
            {
                package = version,
                environment = export.Context.Environment,
                rows = summary.Rows,
                summary.WouldChange,
                summary.AlreadyAtTarget,
                summary.Blocked,
                summary.Held,
                summary.HiddenNotVerified,
                appliedWrites = 0,
            }),
        });
        await db.SaveChangesAsync(ct);

        return new ReadingCorrectionDryRunResult(
            "RPA_PRODUCTION_DRY_RUN_ONLY", export.Context.Environment, version, now,
            ApplyAllowed: false, AppliedWrites: 0,
            Note: "Dry run only. Nothing was changed, re-marked or published. A guarded apply does not exist; the owner hold of 9 Dec 2026 stands. A paper with an open attempt is reported blocked (open_attempts_present).",
            summary, items, export.Context.EvidenceRef, ReadingRevisionSafetyReport.GetRemarkState());
    }

    private static ReadingCorrectionDryRunItem Evaluate(ReadingCorrectionProposalRow r, RpaExportV2Question? q)
    {
        ReadingCorrectionDryRunItem Make(string status, params string[] reasons) => new(
            r.QuestionId, r.PaperId, r.QuestionNumber, status, q?.RevisionId, reasons, [], null, null, null, null);

        if (q is null) return Make("blocked", "question_not_found");
        if (!string.Equals(q.PaperId, r.PaperId, StringComparison.Ordinal) || q.QuestionNumber != r.QuestionNumber)
            return Make("blocked", "id_ordinal_mismatch");

        if (r.Bucket == "hidden")
        {
            var ok = q.Visibility == "hidden" && q.PaperStatus != nameof(ContentStatus.Published);
            return ok ? Make("hidden_verified") : Make("hidden_not_verified", $"sample1_not_hidden_and_unpublished: status={q.PaperStatus} visibility={q.Visibility}");
        }
        if (r.Bucket == "precondition") return Make("held", "held_precondition_not_evaluated");
        if (r.Bucket != "approved") return Make("blocked", "unknown_bucket");
        if (r.OldGuard is null || r.Target is null) return Make("blocked", "row_missing_guard_or_target");

        var reasons = new List<string>();
        if (string.IsNullOrWhiteSpace(r.ExpectedRevisionId))
            reasons.Add("no_guarded_revision");
        else if (!string.Equals(r.ExpectedRevisionId, q.RevisionId, StringComparison.Ordinal))
            reasons.Add("revision_moved: do not silently rebase");
        if (!string.Equals(r.ExpectedPaperStatus, q.PaperStatus, StringComparison.Ordinal)
            || !string.Equals(r.ExpectedVisibility, q.Visibility, StringComparison.Ordinal))
            reasons.Add("paper_status_or_visibility_mismatch");
        if (!string.Equals(r.ExpectedQuestionStatus, q.QuestionStatus, StringComparison.Ordinal))
            reasons.Add("question_status_mismatch");

        // SQL NULL variants equal []; every other field compares exactly (ordered, no split, no trim).
        var current = new ReadingCorrectionFields(
            q.Stem, q.Type, q.Key, q.Variants ?? [], q.Points, ParseOptions(q.RawOptionsJson), q.Explanation);
        foreach (var f in Diff(current, r.OldGuard))
            reasons.Add("old_value_differs: " + f);

        if (reasons.Count > 0)
            return new ReadingCorrectionDryRunItem(
                r.QuestionId, r.PaperId, r.QuestionNumber, "blocked", q.RevisionId, reasons, [],
                current, null, q.RawKeyJson, q.RawVariantsJson);

        // Points are guarded but never changed by the package (the python planner skips them as well).
        var changed = Diff(current, r.Target).Where(f => f != "points").ToList();
        return new ReadingCorrectionDryRunItem(
            r.QuestionId, r.PaperId, r.QuestionNumber,
            changed.Count == 0 ? "already_at_target" : "would_change",
            q.RevisionId, [], changed, current, r.Target, q.RawKeyJson, q.RawVariantsJson);
    }

    private static List<string> Diff(ReadingCorrectionFields a, ReadingCorrectionFields b)
    {
        var d = new List<string>();
        if (!string.Equals(a.Stem, b.Stem, StringComparison.Ordinal)) d.Add("stem");
        if (!string.Equals(a.Type, b.Type, StringComparison.Ordinal)) d.Add("type");
        if (!string.Equals(a.Key, b.Key, StringComparison.Ordinal)) d.Add("key");
        if (!(a.Variants ?? []).SequenceEqual(b.Variants ?? [], StringComparer.Ordinal)) d.Add("variants");
        if (a.Points != b.Points) d.Add("points");
        // Only when the row carries them. An options list that is not a plain list of texts (a stored object, say) never equals one.
        if (b.Options is not null && !OptionsEqual(a.Options, b.Options)) d.Add("options");
        if (b.Explanation is not null && !string.Equals(a.Explanation ?? string.Empty, b.Explanation, StringComparison.Ordinal)) d.Add("explanation");
        return d;
    }

    /// <summary>The stored options when they are a JSON array of texts; otherwise null (never guessed at).</summary>
    internal static IReadOnlyList<string>? ParseOptions(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return [];
        try
        {
            using var doc = JsonDocument.Parse(raw);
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

    internal static bool OptionsEqual(IReadOnlyList<string>? a, IReadOnlyList<string>? b)
        => a is not null && b is not null && a.SequenceEqual(b, StringComparer.Ordinal);
}

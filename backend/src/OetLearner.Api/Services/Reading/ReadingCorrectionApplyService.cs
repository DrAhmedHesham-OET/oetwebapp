using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Reading;

/// <summary>
/// The GUARDED APPLY of reviewed Reading Part A corrections, with an immutable backup, a one-step rollback and a rehearsal mode
/// (owner decisions of 10 Dec 2026, R1; gates G1-G4). It is built so that it can be inspected and rehearsed now and run in
/// production only after the owner's SEPARATE WRITTEN G4 approval:
/// <list type="bullet">
/// <item>It re-runs the dry run (<see cref="IReadingCorrectionDryRunService"/>) on the posted rows first and stops on ANY blocked row
/// of a selected paper or any Sample 1 row that is not hidden and unpublished (mismatch-stop). It never rebases a moved revision.</item>
/// <item>A preview (the default) writes nothing but the dry-run audit rows and returns a <c>plan_hash</c> over the exact questions,
/// revisions and target values. An apply must quote that hash, so only what was previewed can be applied.</item>
/// <item>An apply needs <c>reading.guarded_apply_enabled</c> ON, the same non-blank <c>reading.guarded_apply_approval_ref</c> as the
/// request, and the typed confirmation. Both are OFF by default.</item>
/// <item>Per paper, in ONE transaction: no in-progress attempt; the retiring revision holds a complete stored copy (display copy and
/// learner view; created from the unchanged rows if missing, otherwise the paper is refused); an immutable backup row of the
/// before-values; the changed fields only (never points); a NEW revision id and its stored copy. Any failure rolls the whole paper
/// back. Attempts that started on the old revision stay pinned to it (they are marked and shown from its stored copy).</item>
/// <item><see cref="RollbackAsync"/> restores the backup in one transaction into yet another new revision, and refuses when the paper
/// was republished or a corrected row was edited since the apply.</item>
/// <item>REHEARSAL: a paper titled "[RRH TEST] ..." (the synthetic copy of the republish rehearsal) may be applied and rolled back
/// without the switch and the approval reference, so the same code path is exercised on synthetic data. It cannot touch any other paper.</item>
/// </list>
/// It changes no attempt, grade, credit or visibility, never touches points, and never re-marks anything: automatic historical
/// re-marking stays OFF (owner decision R7). It calls no AI provider, never runs on a schedule and never in CI.
/// </summary>
public interface IReadingCorrectionApplyService
{
    Task<ReadingCorrectionApplyResult> RunAsync(ReadingCorrectionApplyRequest request, string actorId, CancellationToken ct);

    Task<ReadingCorrectionRollbackResult> RollbackAsync(ReadingCorrectionRollbackRequest request, string actorId, CancellationToken ct);
}

public sealed record ReadingCorrectionApplyRequest(
    [property: JsonPropertyName("rows")] IReadOnlyList<ReadingCorrectionProposalRow>? Rows,
    [property: JsonPropertyName("package_version")] string? PackageVersion,
    [property: JsonPropertyName("paper_ids")] IReadOnlyList<string>? PaperIds,
    [property: JsonPropertyName("preview")] bool? Preview,
    [property: JsonPropertyName("expected_plan_hash")] string? ExpectedPlanHash,
    [property: JsonPropertyName("approval_ref")] string? ApprovalRef,
    [property: JsonPropertyName("confirm")] string? Confirm);

public sealed record ReadingCorrectionRollbackRequest(
    [property: JsonPropertyName("paper_id")] string? PaperId,
    [property: JsonPropertyName("backup_id")] string? BackupId,
    [property: JsonPropertyName("preview")] bool? Preview,
    [property: JsonPropertyName("reason")] string? Reason,
    [property: JsonPropertyName("confirm")] string? Confirm);

public sealed record ReadingCorrectionPaperPlan(
    string PaperId,
    string? Title,
    string? RevisionBefore,
    IReadOnlyList<string> QuestionIds,
    int QuestionsToChange,
    string? Refusal = null);

public sealed record ReadingCorrectionPaperOutcome(
    string PaperId,
    string Status,
    string? Reason,
    string? RevisionBefore,
    string? RevisionAfter,
    string? BackupId,
    int QuestionsChanged);

public sealed record ReadingCorrectionApplyResult(
    string Mode,
    bool Applied,
    string PackageVersion,
    string PlanHash,
    int PapersPlanned,
    int QuestionsPlanned,
    int PapersApplied,
    int QuestionsApplied,
    IReadOnlyList<ReadingCorrectionPaperPlan> Plan,
    IReadOnlyList<ReadingCorrectionPaperOutcome> Outcomes,
    ReadingCorrectionDryRunSummary DryRun,
    string Note);

public sealed record ReadingCorrectionRollbackResult(
    string Mode,
    bool RolledBack,
    string PaperId,
    string BackupId,
    string? RevisionBefore,
    string? RevisionAfter,
    int QuestionsRestored,
    string Note);

public sealed class ReadingCorrectionApplyService(
    LearnerDbContext db,
    IReadingCorrectionDryRunService dryRun,
    ILogger<ReadingCorrectionApplyService> logger) : IReadingCorrectionApplyService
{
    public const string BackupState = "reading_correction_backup";
    public const string ApplyConfirmation = "APPLY READING CORRECTIONS";
    public const string RollbackConfirmation = "ROLL BACK READING CORRECTIONS";
    public const string RehearsalTitlePrefix = "[RRH TEST";
    public const string RehearsalSlugPrefix = "rrh-test-";
    private const int BackupSchemaVersion = 1;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal sealed record BackupQuestion(
        string Id,
        string Stem,
        string Type,
        string CorrectAnswerJson,
        string? AcceptedSynonymsJson,
        int Points,
        string AfterStem,
        string AfterType,
        string AfterCorrectAnswerJson,
        string? AfterAcceptedSynonymsJson,
        // 16 Dec 2026: options and explanation. Restored only when the apply changed them, so a backup written before this existed
        // (these stay at their defaults) rolls back exactly as it always did.
        bool OptionsChanged = false,
        string? OptionsJson = null,
        string? AfterOptionsJson = null,
        bool ExplanationChanged = false,
        string? Explanation = null,
        string? AfterExplanation = null);

    internal sealed record Backup(
        int SchemaVersion,
        string PaperId,
        string PackageVersion,
        string PlanHash,
        string ApprovalRef,
        string RevisionBefore,
        string RevisionAfter,
        DateTimeOffset CreatedAt,
        string CreatedBy,
        List<BackupQuestion> Questions);

    public async Task<ReadingCorrectionApplyResult> RunAsync(ReadingCorrectionApplyRequest request, string actorId, CancellationToken ct)
    {
        if (request is null) throw new InvalidOperationException("The request body is required.");
        var preview = request.Preview ?? true;
        if ((request.PackageVersion?.Length ?? 0) > 64)
            throw new InvalidOperationException("reading_apply_package_version_too_long: package_version is at most 64 characters.");

        // The same guards as the dry run, evaluated against the live data right now.
        var check = await dryRun.RunAsync(new ReadingCorrectionDryRunRequest(request.Rows, request.PackageVersion), actorId, ct);

        var selected = request.PaperIds is { Count: > 0 }
            ? request.PaperIds.Select(p => p.Trim()).Where(p => p.Length > 0).ToHashSet(StringComparer.Ordinal)
            : null;
        var inScope = check.Items.Where(i => selected is null || selected.Contains(i.PaperId)).ToList();
        if (selected is not null)
        {
            var unknown = selected.Where(p => check.Items.All(i => !string.Equals(i.PaperId, p, StringComparison.Ordinal))).ToList();
            if (unknown.Count > 0)
                throw new InvalidOperationException("paper_ids names papers that are not in the posted rows: " + string.Join(", ", unknown.Take(10)));
        }

        var stoppers = inScope.Where(i => i.Status is "blocked").ToList();
        var hiddenBad = check.Items.Where(i => i.Status == "hidden_not_verified").ToList();
        var toChange = inScope.Where(i => i.Status == "would_change").ToList();

        var plan = toChange
            .GroupBy(i => i.PaperId, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new ReadingCorrectionPaperPlan(
                g.Key, null, g.First().CurrentRevisionId,
                g.Select(i => i.QuestionId).OrderBy(id => id, StringComparer.Ordinal).ToList(), g.Count()))
            .ToList();
        var planHash = ComputePlanHash(check.PackageVersion, toChange);
        var planPaperIds = plan.Select(x => x.PaperId).ToList();
        var identities = planPaperIds.Count == 0
            ? new Dictionary<string, (string Title, string Slug)>(StringComparer.Ordinal)
            : (await db.ContentPapers.AsNoTracking()
                .Where(p => planPaperIds.Contains(p.Id))
                .Select(p => new { p.Id, p.Title, p.Slug })
                .ToListAsync(ct))
                .ToDictionary(p => p.Id, p => (p.Title, p.Slug), StringComparer.Ordinal);
        plan = plan.Select(p => p with { Title = identities.TryGetValue(p.PaperId, out var identity) ? identity.Title : null }).ToList();

        // Try every paper and roll it back, so a preview shows each refusal and an apply never stops half way.
        for (var i = 0; i < plan.Count; i++)
        {
            var items = toChange.Where(x => string.Equals(x.PaperId, plan[i].PaperId, StringComparison.Ordinal)).ToList();
            var trial = await ApplyPaperAsync(plan[i].PaperId, items, check.PackageVersion, planHash, string.Empty, actorId, commit: false, ct);
            plan[i] = plan[i] with { Refusal = trial.Reason };
        }

        var refused = plan.Where(p => p.Refusal is not null).ToList();

        if (preview)
        {
            return new ReadingCorrectionApplyResult(
                "preview", false, check.PackageVersion, planHash, plan.Count, toChange.Count, 0, 0, plan, [], check.Summary,
                BuildNote(stoppers.Count, hiddenBad.Count)
                + (refused.Count == 0 ? string.Empty : $" {refused.Count} paper(s) cannot be applied as they stand (see plan[].refusal): an apply that includes one changes nothing.")
                + " Preview only: nothing was changed. Quote plan_hash to apply, once the owner's separate written G4 approval is recorded.");
        }

        // apply: every gate, in order, before the first write
        if (stoppers.Count > 0)
            throw new InvalidOperationException($"reading_apply_blocked: {stoppers.Count} row(s) of the selected papers are blocked (mismatch-stop). Fix them or select other papers; nothing was changed.");
        if (hiddenBad.Count > 0)
            throw new InvalidOperationException("reading_apply_sample1_not_hidden: Sample 1 must stay hidden and unpublished; nothing was changed.");
        if (refused.Count > 0)
            throw new InvalidOperationException($"reading_apply_paper_not_ready: {refused.Count} paper(s) cannot be applied ({refused[0].PaperId}: {refused[0].Refusal}). Fix them or select other papers; nothing was changed.");
        if (toChange.Count == 0)
            throw new InvalidOperationException("reading_apply_nothing_to_change: no selected row would change; nothing was changed.");
        if (!string.Equals(request.ExpectedPlanHash?.Trim(), planHash, StringComparison.Ordinal))
            throw new InvalidOperationException("reading_apply_plan_hash_mismatch: the data changed since the preview (or the hash was not quoted). Preview again; nothing was changed.");
        if (!string.Equals(request.Confirm?.Trim(), ApplyConfirmation, StringComparison.Ordinal))
            throw new InvalidOperationException($"reading_apply_confirmation_required: type \"{ApplyConfirmation}\" to confirm; nothing was changed.");

        // The rehearsal exception needs BOTH the test title and the test slug the rehearsal workflow gives its synthetic copy.
        var rehearsal = plan.All(p => IsRehearsalTitle(p.Title)
            && identities.TryGetValue(p.PaperId, out var rehearsalIdentity)
            && rehearsalIdentity.Slug.StartsWith(RehearsalSlugPrefix, StringComparison.Ordinal));
        var approvalRef = (request.ApprovalRef ?? string.Empty).Trim();
        if (!rehearsal)
        {
            var recorded = Tunables.ReadingGuardedApplyApprovalRef.Value?.Trim() ?? string.Empty;
            if (!Tunables.ReadingGuardedApplyEnabled.Value)
                throw new InvalidOperationException("reading_apply_disabled: the guarded apply is switched off (reading.guarded_apply_enabled). It needs the owner's separate written G4 approval; nothing was changed.");
            if (recorded.Length == 0 || !string.Equals(recorded, approvalRef, StringComparison.Ordinal))
                throw new InvalidOperationException("reading_apply_approval_ref_mismatch: the request must quote the approval reference recorded in reading.guarded_apply_approval_ref; nothing was changed.");
        }
        else
        {
            approvalRef = "rehearsal";
        }

        var outcomes = new List<ReadingCorrectionPaperOutcome>(plan.Count);
        foreach (var paperPlan in plan)
        {
            var items = toChange.Where(i => string.Equals(i.PaperId, paperPlan.PaperId, StringComparison.Ordinal)).ToList();
            outcomes.Add(await ApplyPaperAsync(paperPlan.PaperId, items, check.PackageVersion, planHash, approvalRef, actorId, commit: true, ct));
            // Stop at the first refused paper: the rest stay untouched and can be re-previewed.
            if (outcomes[^1].Status != "applied") break;
        }

        var applied = outcomes.Where(o => o.Status == "applied").ToList();
        return new ReadingCorrectionApplyResult(
            "apply", applied.Count > 0, check.PackageVersion, planHash, plan.Count, toChange.Count,
            applied.Count, applied.Sum(o => o.QuestionsChanged), plan, outcomes, check.Summary,
            "Applied paper by paper, each in one transaction with an immutable backup. A paper that was refused is untouched and the run stopped there. No attempt, grade, credit or visibility was changed, and nothing was re-marked.");
    }

    private async Task<ReadingCorrectionPaperOutcome> ApplyPaperAsync(
        string paperId,
        IReadOnlyList<ReadingCorrectionDryRunItem> items,
        string packageVersion,
        string planHash,
        string approvalRef,
        string actorId,
        bool commit,
        CancellationToken ct)
    {
        ReadingCorrectionPaperOutcome Refused(string reason, string? before = null)
        {
            // Nothing of this paper is kept: the transaction rolls back when it is disposed, and the tracked edits are dropped.
            db.ChangeTracker.Clear();
            return new(paperId, "refused", reason, before, null, null, 0);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var paper = await db.ContentPapers.FirstOrDefaultAsync(p => p.Id == paperId && p.SubtestCode == "reading", ct);
            if (paper is null) return Refused("paper_not_found");
            var before = paper.PublishedRevisionId;
            if (paper.Status != ContentStatus.Published || string.IsNullOrWhiteSpace(before)) return Refused("paper_not_published", before);
            var expected = items[0].CurrentRevisionId;
            if (!string.Equals(expected, before, StringComparison.Ordinal)) return Refused("revision_moved_since_preview", before);
            if (await db.ReadingAttempts.AsNoTracking().AnyAsync(a => a.PaperId == paperId && a.Status == ReadingAttemptStatus.InProgress, ct))
                return Refused("open_attempts_present", before);

            // 1. The retiring revision must be recoverable and pinnable BEFORE any row changes.
            var oldKeys = await ReadingRevisionSnapshot.ReadAsync(db, paperId, before!, ct);
            if (oldKeys is null)
            {
                if (!await ReadingSnapshotBackfill.RowsUnchangedSincePublishAsync(db, paperId, paper.PublishedAt, ct)
                    || !await ReadingRevisionSnapshot.AddAsync(db, paperId, before!, actorId, DateTimeOffset.UtcNow, ct))
                {
                    return Refused("old_revision_snapshot_unavailable", before);
                }
            }
            else if (!ReadingRevisionSnapshot.IsComplete(oldKeys))
            {
                var upgraded = await ReadingRevisionSnapshot.UpgradeAsync(db, paperId, before!, DateTimeOffset.UtcNow, ct);
                if (upgraded is not null) return Refused("old_revision_snapshot_incomplete: " + upgraded, before);
            }
            await db.SaveChangesAsync(ct);

            // 2. The rows, with the old-value guard re-checked against the tracked rows inside the transaction.
            var ids = items.Select(i => i.QuestionId).ToList();
            var rows = await db.ReadingQuestions.Where(q => ids.Contains(q.Id)).ToListAsync(ct);
            if (rows.Count != ids.Count) return Refused("question_missing", before);
            var byId = rows.ToDictionary(q => q.Id, StringComparer.Ordinal);

            var now = DateTimeOffset.UtcNow;
            var revisionAfter = NewRevisionId(paperId);
            var backupId = "rcb-" + Guid.NewGuid().ToString("N");
            var backupQuestions = new List<BackupQuestion>(items.Count);
            foreach (var item in items)
            {
                var q = byId[item.QuestionId];
                var beforeFields = item.Before!;
                var afterFields = item.After!;
                if (!string.Equals(q.Stem, beforeFields.Stem, StringComparison.Ordinal)
                    || !string.Equals(q.QuestionType.ToString(), beforeFields.Type, StringComparison.Ordinal)
                    || !string.Equals(q.CorrectAnswerJson ?? "\"\"", item.RawKeyJsonBefore, StringComparison.Ordinal)
                    || !string.Equals(q.AcceptedSynonymsJson, item.RawVariantsJsonBefore, StringComparison.Ordinal)
                    || q.Points != beforeFields.Points
                    || (item.ChangedFields.Contains("options")
                        && !ReadingCorrectionDryRunService.OptionsEqual(ReadingCorrectionDryRunService.ParseOptions(q.OptionsJson), beforeFields.Options))
                    || (item.ChangedFields.Contains("explanation")
                        && !string.Equals(q.ExplanationMarkdown ?? string.Empty, beforeFields.Explanation ?? string.Empty, StringComparison.Ordinal)))
                {
                    return Refused("row_changed_since_preview: " + item.QuestionId, before);
                }

                var oldStem = q.Stem;
                var oldType = q.QuestionType.ToString();
                var oldKey = q.CorrectAnswerJson ?? "\"\"";
                var oldVariants = q.AcceptedSynonymsJson;
                var oldOptions = q.OptionsJson;
                var oldExplanation = q.ExplanationMarkdown;
                var optionsChanged = item.ChangedFields.Contains("options");
                var explanationChanged = item.ChangedFields.Contains("explanation");

                if (item.ChangedFields.Contains("stem")) q.Stem = afterFields.Stem ?? string.Empty;
                if (item.ChangedFields.Contains("type"))
                {
                    if (!Enum.TryParse<ReadingQuestionType>(afterFields.Type, ignoreCase: false, out var newType)
                        || !Enum.IsDefined(newType))
                    {
                        return Refused("target_type_unknown: " + item.QuestionId, before);
                    }
                    q.QuestionType = newType;
                }
                if (item.ChangedFields.Contains("key"))
                {
                    // Only a stored JSON string key is rewritten; anything else (an array of keys) is never guessed at.
                    if (!IsJsonString(oldKey)) return Refused("key_shape_not_string: " + item.QuestionId, before);
                    q.CorrectAnswerJson = JsonSerializer.Serialize(afterFields.Key ?? string.Empty);
                }
                if (item.ChangedFields.Contains("variants"))
                {
                    var target = afterFields.Variants ?? [];
                    q.AcceptedSynonymsJson = target.Count == 0 && oldVariants is null ? null : JsonSerializer.Serialize(target);
                }
                if (optionsChanged)
                {
                    // Only a stored list of texts is rewritten, to a list of the same length when per-option distractor notes exist.
                    if (ReadingCorrectionDryRunService.ParseOptions(oldOptions) is not { } oldList)
                        return Refused("options_shape_not_text_list: " + item.QuestionId, before);
                    var newList = afterFields.Options ?? [];
                    var newJson = JsonSerializer.Serialize(newList);
                    if (newJson.Length > 4096) return Refused("options_too_long: " + item.QuestionId, before);
                    if (newList.Count != oldList.Count && HasDistractorNotes(q.OptionDistractorsJson))
                        return Refused("options_count_would_desync_distractor_notes: " + item.QuestionId, before);
                    q.OptionsJson = newJson;
                }
                if (explanationChanged)
                {
                    var text = afterFields.Explanation ?? string.Empty;
                    if (text.Length > 4096) return Refused("explanation_too_long: " + item.QuestionId, before);
                    q.ExplanationMarkdown = text.Length == 0 ? null : text;
                }
                q.UpdatedAt = now;

                backupQuestions.Add(new BackupQuestion(
                    q.Id, oldStem, oldType, oldKey, oldVariants, q.Points,
                    q.Stem, q.QuestionType.ToString(), q.CorrectAnswerJson ?? "\"\"", q.AcceptedSynonymsJson,
                    optionsChanged, optionsChanged ? oldOptions : null, optionsChanged ? q.OptionsJson : null,
                    explanationChanged, explanationChanged ? oldExplanation : null, explanationChanged ? q.ExplanationMarkdown : null));
            }

            if (!commit)
            {
                // Save so the database's own limits refuse here too; leaving without a commit rolls it all back.
                await db.SaveChangesAsync(ct);
                db.ChangeTracker.Clear();
                return new(paperId, "ready", null, before, null, null, 0);
            }

            // 3. The immutable backup: written once, never updated by this code.
            var revisionNumber = await db.ContentRevisions.AsNoTracking().CountAsync(r => r.ContentItemId == paperId, ct) + 1;
            db.ContentRevisions.Add(new ContentRevision
            {
                Id = backupId,
                ContentItemId = paperId,
                RevisionNumber = revisionNumber,
                State = BackupState,
                ChangeNote = $"Before-values of {backupQuestions.Count} corrected question(s), package {packageVersion}.",
                SnapshotJson = JsonSerializer.Serialize(
                    new Backup(BackupSchemaVersion, paperId, packageVersion, planHash, approvalRef, before!, revisionAfter, now, actorId, backupQuestions),
                    Json),
                CreatedBy = actorId.Length > 128 ? actorId[..128] : actorId,
                CreatedAt = now,
            });

            // 4. The new revision: the corrected rows are saved first so its stored copy is built from them.
            paper.PublishedRevisionId = revisionAfter;
            paper.PublishedAt = now;
            paper.UpdatedAt = now;
            await db.SaveChangesAsync(ct);

            if (!await ReadingRevisionSnapshot.AddAsync(db, paperId, revisionAfter, actorId, now, ct))
                throw new InvalidOperationException("The stored copy of the new revision could not be written.");

            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid().ToString("N"),
                OccurredAt = now,
                ActorId = actorId,
                ActorName = actorId,
                Action = "reading.correction_applied",
                ResourceType = "ReadingPaper",
                ResourceId = paperId,
                Details = JsonSerializer.Serialize(new
                {
                    package = packageVersion,
                    planHash,
                    approvalRef,
                    backupId,
                    revisionBefore = before,
                    revisionAfter,
                    questions = backupQuestions.Count,
                    questionIds = backupQuestions.Select(b => b.Id).ToList(),
                }),
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return new ReadingCorrectionPaperOutcome(paperId, "applied", null, before, revisionAfter, backupId, backupQuestions.Count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Guarded apply of paper {PaperId} failed and was rolled back.", paperId);
            await tx.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            return new ReadingCorrectionPaperOutcome(paperId, "refused", "failed_and_rolled_back", null, null, null, 0);
        }
    }

    public async Task<ReadingCorrectionRollbackResult> RollbackAsync(ReadingCorrectionRollbackRequest request, string actorId, CancellationToken ct)
    {
        var paperId = request?.PaperId?.Trim();
        var backupId = request?.BackupId?.Trim();
        if (string.IsNullOrWhiteSpace(paperId) || string.IsNullOrWhiteSpace(backupId))
            throw new InvalidOperationException("paper_id and backup_id are required.");
        var preview = request!.Preview ?? true;

        var row = await db.ContentRevisions.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == backupId && r.ContentItemId == paperId && r.State == BackupState, ct)
            ?? throw new InvalidOperationException("reading_rollback_backup_not_found: no such backup for that paper.");
        var backup = JsonSerializer.Deserialize<Backup>(row.SnapshotJson, Json)
            ?? throw new InvalidOperationException("reading_rollback_backup_unreadable: the backup could not be read.");

        var paper = await db.ContentPapers.FirstOrDefaultAsync(p => p.Id == paperId && p.SubtestCode == "reading", ct)
            ?? throw new InvalidOperationException("reading_rollback_paper_not_found: the paper does not exist.");
        if (!string.Equals(paper.PublishedRevisionId, backup.RevisionAfter, StringComparison.Ordinal))
            throw new InvalidOperationException("reading_rollback_paper_republished: the paper was republished after this apply, so this backup no longer applies; nothing was changed.");
        if (await db.ReadingAttempts.AsNoTracking().AnyAsync(a => a.PaperId == paperId && a.Status == ReadingAttemptStatus.InProgress, ct))
            throw new InvalidOperationException("reading_rollback_open_attempts_present: a learner is mid-attempt on this paper; nothing was changed.");

        var ids = backup.Questions.Select(q => q.Id).ToList();
        var rows = await db.ReadingQuestions.Where(q => ids.Contains(q.Id)).ToListAsync(ct);
        if (rows.Count != ids.Count)
            throw new InvalidOperationException("reading_rollback_question_missing: a corrected question no longer exists; nothing was changed.");
        var byId = rows.ToDictionary(q => q.Id, StringComparer.Ordinal);
        foreach (var b in backup.Questions)
        {
            var q = byId[b.Id];
            if (!string.Equals(q.Stem, b.AfterStem, StringComparison.Ordinal)
                || !string.Equals(q.QuestionType.ToString(), b.AfterType, StringComparison.Ordinal)
                || !string.Equals(q.CorrectAnswerJson ?? "\"\"", b.AfterCorrectAnswerJson, StringComparison.Ordinal)
                || !string.Equals(q.AcceptedSynonymsJson, b.AfterAcceptedSynonymsJson, StringComparison.Ordinal)
                || (b.OptionsChanged && !string.Equals(q.OptionsJson, b.AfterOptionsJson, StringComparison.Ordinal))
                || (b.ExplanationChanged && !string.Equals(q.ExplanationMarkdown, b.AfterExplanation, StringComparison.Ordinal)))
            {
                throw new InvalidOperationException("reading_rollback_row_changed_since_apply: " + b.Id + " was edited after the apply; nothing was changed.");
            }
        }

        if (preview)
        {
            return new ReadingCorrectionRollbackResult(
                "preview", false, paperId!, backupId!, paper.PublishedRevisionId, null, backup.Questions.Count,
                "Preview only: the paper, the corrected rows and the open attempts all allow a rollback. Nothing was changed.");
        }

        if (string.IsNullOrWhiteSpace(request.Reason))
            throw new InvalidOperationException("reading_rollback_reason_required: a reason is required.");
        if (!string.Equals(request.Confirm?.Trim(), RollbackConfirmation, StringComparison.Ordinal))
            throw new InvalidOperationException($"reading_rollback_confirmation_required: type \"{RollbackConfirmation}\" to confirm; nothing was changed.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var now = DateTimeOffset.UtcNow;
            var revisionAfter = NewRevisionId(paperId!);
            foreach (var b in backup.Questions)
            {
                var q = byId[b.Id];
                q.Stem = b.Stem;
                q.QuestionType = Enum.Parse<ReadingQuestionType>(b.Type, ignoreCase: false);
                q.CorrectAnswerJson = b.CorrectAnswerJson;
                q.AcceptedSynonymsJson = b.AcceptedSynonymsJson;
                if (b.OptionsChanged) q.OptionsJson = b.OptionsJson ?? "[]";
                if (b.ExplanationChanged) q.ExplanationMarkdown = b.Explanation;
                q.UpdatedAt = now;
            }

            paper.PublishedRevisionId = revisionAfter;
            paper.PublishedAt = now;
            paper.UpdatedAt = now;
            await db.SaveChangesAsync(ct);

            if (!await ReadingRevisionSnapshot.AddAsync(db, paperId!, revisionAfter, actorId, now, ct))
                throw new InvalidOperationException("The stored copy of the restored revision could not be written.");

            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid().ToString("N"),
                OccurredAt = now,
                ActorId = actorId,
                ActorName = actorId,
                Action = "reading.correction_rolled_back",
                ResourceType = "ReadingPaper",
                ResourceId = paperId!,
                Details = JsonSerializer.Serialize(new
                {
                    backupId,
                    revisionBefore = backup.RevisionAfter,
                    revisionAfter,
                    questions = backup.Questions.Count,
                    reason = request.Reason!.Trim(),
                }),
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return new ReadingCorrectionRollbackResult(
                "rollback", true, paperId!, backupId!, backup.RevisionAfter, revisionAfter, backup.Questions.Count,
                "The before-values are restored in a new revision with its own stored copy. Attempts that started on the corrected revision stay pinned to it. No attempt, grade or credit was changed.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Rollback of paper {PaperId} failed and was rolled back.", paperId);
            await tx.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            throw new InvalidOperationException("reading_rollback_failed: the rollback failed and nothing was changed.");
        }
    }

    private static string BuildNote(int blocked, int hiddenBad)
        => blocked == 0 && hiddenBad == 0
            ? "No selected row is blocked."
            : $"{blocked} selected row(s) are blocked and {hiddenBad} Sample 1 row(s) are not hidden and unpublished: an apply would stop.";

    private static bool IsRehearsalTitle(string? title)
        => title is not null && title.StartsWith(RehearsalTitlePrefix, StringComparison.Ordinal);

    private static bool HasDistractorNotes(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return false;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            return doc.RootElement.ValueKind switch
            {
                JsonValueKind.Array => doc.RootElement.GetArrayLength() > 0,
                JsonValueKind.Object => doc.RootElement.EnumerateObject().Any(),
                JsonValueKind.Null => false,
                _ => true,
            };
        }
        catch (JsonException)
        {
            return true;
        }
    }

    private static bool IsJsonString(string raw)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            return doc.RootElement.ValueKind == JsonValueKind.String;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string NewRevisionId(string paperId)
    {
        var prefix = paperId.Trim();
        if (prefix.Length > 24) prefix = prefix[..24];
        return $"{prefix}-{Guid.NewGuid():N}";
    }

    private static string ComputePlanHash(string packageVersion, IReadOnlyList<ReadingCorrectionDryRunItem> items)
    {
        var canonical = items
            .OrderBy(i => i.QuestionId, StringComparer.Ordinal)
            .Select(i => new
            {
                i.QuestionId,
                i.PaperId,
                i.CurrentRevisionId,
                i.ChangedFields,
                after = i.After,
                keyBefore = i.RawKeyJsonBefore,
                variantsBefore = i.RawVariantsJsonBefore,
                optionsBefore = i.Before?.Options,
                explanationBefore = i.Before?.Explanation,
            })
            .ToList();
        var text = packageVersion + "\n" + JsonSerializer.Serialize(canonical, Json);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    }
}

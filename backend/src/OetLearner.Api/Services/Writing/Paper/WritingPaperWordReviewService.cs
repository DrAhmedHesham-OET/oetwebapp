using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Writing.Paper;

/// <summary>
/// The owner's word-level review of a handwritten letter (owner directive 13 Nov 2026, docs/WRITING-PAPER-WORD-REVIEW-2026-11-13.md). A task is the
/// attempt's own <see cref="WordReviewState"/>: one to a few words, each with its page, line, an enlarged crop (drawn by the page from the stored
/// photograph and a 0-1000 box) and one or two neighbouring words. A decision saves with one click, is audited and is reversible. When every word is
/// decided the same attempt continues to grading by itself, with no new charge and no extra click.
///
/// <para>The decision verifies the TRANSCRIPTION only: it never says a word is correctly spelled, grammatical or clinically right. The shared grader
/// judges the candidate's actual writing.</para>
/// </summary>
public interface IWritingPaperWordReviewService
{
    Task<WordReviewSummaryResponse> GetSummaryAsync(CancellationToken ct);
    Task<WordReviewTaskListResponse> ListAsync(string? status, int page, int pageSize, CancellationToken ct);
    Task<WordReviewTaskDetail> GetAsync(Guid attemptId, CancellationToken ct);
    Task<WordReviewTaskDetail> DecideAsync(Guid attemptId, string itemId, WordReviewDecisionRequest request, string adminId, CancellationToken ct);
    Task<WordReviewTaskDetail> ReopenAsync(Guid attemptId, string itemId, string? reason, string adminId, CancellationToken ct);
    Task<WordReviewMemoryListResponse> ListMemoryAsync(string? status, int page, int pageSize, CancellationToken ct);
    Task<WordReviewMemoryRow> DisableMemoryAsync(Guid id, string? reason, string adminId, CancellationToken ct);
    Task<WordReviewMetricsResponse> GetMetricsAsync(string? window, CancellationToken ct);

    /// <summary>One reminder per letter and round for a task that has waited past the admin's overdue limit. Called by the paper sweep.</summary>
    Task RemindOverdueAsync(CancellationToken ct);
}

public sealed class WritingPaperWordReviewService(
    LearnerDbContext db,
    WritingPaperVerifiedWordStore memory,
    WritingPaperWordReviewNotifier notifier,
    IServiceScopeFactory scopeFactory,
    TimeProvider clock,
    ILogger<WritingPaperWordReviewService> logger) : IWritingPaperWordReviewService
{
    // The five mutually exclusive word decisions (owner brief 13 Nov 2026, addendum): confirm the transcription, correct it, exclude genuinely
    // crossed-out text, mark it illegible, or remove printed / non-candidate text. "wider" only changes the crop.
    private static readonly string[] Decisions = ["confirm", "enter", "crossed_out", "illegible", "remove", "wider"];

    // ── reads ──────────────────────────────────────────────────────────────────

    private sealed record Loaded(WritingPaperAttempt Attempt, WritingPaperService.FlagsDocument Flags);

    /// <summary>Attempts that have (or had) a word-review task, newest activity first. The task lives in the attempt's flags, so the match is a text match.</summary>
    private async Task<List<Loaded>> LoadTasksAsync(DateTimeOffset since, bool track, CancellationToken ct)
    {
        // A task still waiting is always listed, however old; a finished one only inside the window.
        var query = db.WritingPaperAttempts.Where(a => a.OcrFlagsJson != null && a.OcrFlagsJson.Contains("\"WordReview\":{")
            && (a.UpdatedAt >= since || a.Status == WritingPaperStatuses.AwaitingWordReview));
        if (!track) query = query.AsNoTracking();
        var rows = await query.OrderByDescending(a => a.UpdatedAt).Take(1000).ToListAsync(ct);
        return rows
            .Select(a => new Loaded(a, WritingPaperService.ReadFlags(a.OcrFlagsJson)))
            .Where(x => x.Flags.WordReview is not null)
            .ToList();
    }

    private static int OpenWords(WordReviewState state) => state.Items.Count(i => i.Status == "open");

    public async Task<WordReviewSummaryResponse> GetSummaryAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var overdueHours = Tunables.WritingPaperWordReviewOverdueHours.Value;
        var tasks = await LoadTasksAsync(now.AddDays(-30), false, ct);

        var open = tasks.Where(t => t.Attempt.Status == WritingPaperStatuses.AwaitingWordReview && t.Flags.WordReview!.Status == "open").ToList();
        var oldest = open.OrderBy(t => t.Flags.WordReview!.CreatedAt).FirstOrDefault();
        var overdue = overdueHours <= 0
            ? 0
            : open.Count(t => now - t.Flags.WordReview!.CreatedAt >= TimeSpan.FromHours(overdueHours));
        var resolvedWeek = tasks.Count(t => t.Flags.WordReview!.Status == "resolved" && t.Flags.WordReview.ResolvedAt >= now.AddDays(-7));
        return new WordReviewSummaryResponse(
            open.Count,
            open.Sum(t => OpenWords(t.Flags.WordReview!)),
            oldest is null ? null : (int)Math.Max(0, (now - oldest.Flags.WordReview!.CreatedAt).TotalMinutes),
            open.Count == 0 ? "clear" : overdue > 0 ? "overdue" : "pending",
            overdue,
            overdueHours,
            resolvedWeek,
            oldest?.Attempt.Id);
    }

    public async Task<WordReviewTaskListResponse> ListAsync(string? status, int page, int pageSize, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var overdueHours = Tunables.WritingPaperWordReviewOverdueHours.Value;
        var tasks = await LoadTasksAsync(now.AddDays(-60), false, ct);
        var wantsOpen = string.Equals(status, "open", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(status);
        var wantsAll = string.Equals(status, "all", StringComparison.OrdinalIgnoreCase);

        var filtered = tasks.Where(t =>
        {
            var isOpen = t.Attempt.Status == WritingPaperStatuses.AwaitingWordReview && t.Flags.WordReview!.Status == "open";
            return wantsAll || (wantsOpen ? isOpen : !isOpen);
        });
        var ordered = wantsOpen
            ? filtered.OrderBy(t => t.Flags.WordReview!.CreatedAt)
            : filtered.OrderByDescending(t => t.Flags.WordReview!.ResolvedAt ?? t.Flags.WordReview!.CreatedAt);
        var all = ordered.ToList();
        var size = Math.Clamp(pageSize, 1, 100);
        var rows = all
            .Skip(Math.Max(0, page - 1) * size)
            .Take(size)
            .Select(t =>
            {
                var s = t.Flags.WordReview!;
                var age = (int)Math.Max(0, ((s.ResolvedAt ?? now) - s.CreatedAt).TotalMinutes);
                return new WordReviewTaskRow(
                    t.Attempt.Id, t.Attempt.Profession, s.Status, s.CreatedAt, age, OpenWords(s), s.Items.Count,
                    s.Status == "open" && overdueHours > 0 && now - s.CreatedAt >= TimeSpan.FromHours(overdueHours), s.ResolvedAt);
            })
            .ToList();
        return new WordReviewTaskListResponse(rows, all.Count);
    }

    public async Task<WordReviewTaskDetail> GetAsync(Guid attemptId, CancellationToken ct)
        => await BuildDetailAsync(await LoadAsync(attemptId, false, ct), [], null, ct);

    private async Task<Loaded> LoadAsync(Guid attemptId, bool track, CancellationToken ct)
    {
        var query = track ? db.WritingPaperAttempts : db.WritingPaperAttempts.AsNoTracking();
        var attempt = await query.FirstOrDefaultAsync(a => a.Id == attemptId, ct)
            ?? throw ApiException.NotFound("word_review_not_found", "That word review was not found.");
        var flags = WritingPaperService.ReadFlags(attempt.OcrFlagsJson);
        if (flags.WordReview is null) throw ApiException.NotFound("word_review_not_found", "That letter has no word review.");
        return new Loaded(attempt, flags);
    }

    private async Task<WordReviewTaskDetail> BuildDetailAsync(Loaded loaded, IReadOnlyList<WordReviewImpact> impacted, string? message, CancellationToken ct)
    {
        var state = loaded.Flags.WordReview!;
        var pages = await db.WritingPaperPages.AsNoTracking()
            .Where(p => p.AttemptId == loaded.Attempt.Id && !p.IsRemoved)
            .OrderBy(p => p.PageNo)
            .ToListAsync(ct);
        var step = Tunables.WritingPaperWordReviewWiderPercent.Value;
        var items = state.Items.Select(i => new WordReviewItemDto(
            i.Id,
            i.Page,
            pages.FirstOrDefault(p => p.PageNo == i.Page)?.Id,
            i.Line,
            i.Kind,
            KindLabel(i.Kind),
            i.HighRisk,
            i.Origin == "line",
            i.Text,
            i.Suggestion,
            i.Alternatives,
            i.Before,
            i.After,
            i.Box,
            i.WideSteps,
            i.WideSteps > 0 ? WritingPaperWordRules.Widen(i.Box, i.WideSteps, step) : i.Box,
            i.Status,
            i.ResolvedText,
            i.ResolvedBy,
            i.ResolvedAt,
            i.Source,
            i.Note,
            i.WordBox)).ToList();

        var usedPages = state.Items.Select(i => i.Page).ToHashSet();
        var refs = pages
            .Where(p => usedPages.Contains(p.PageNo) || usedPages.Contains(0))
            .Select(p => new WordReviewPageRef(p.Id, p.PageNo, p.Width, p.Height, p.ContentType))
            .ToList();

        var open = state.Items.Count(i => i.Status == "open");
        var text = message ?? (state.Status switch
        {
            "cancelled" => "The candidate uploaded new pages, so this task was closed.",
            "resolved" => loaded.Attempt.Status == WritingPaperStatuses.AwaitingWordReview
                ? "All words decided. Grading is continuing automatically."
                : "All words decided. Grading continued automatically; no extra credit was charged.",
            _ => open == 1 ? "1 word waits for your decision." : $"{open} words wait for your decision.",
        });
        return new WordReviewTaskDetail(
            loaded.Attempt.Id, loaded.Attempt.Profession, state.Status, loaded.Attempt.Status, state.CreatedAt, state.ResolvedAt, refs, items, impacted, text);
    }

    private static string KindLabel(string kind) => kind switch
    {
        "dose" => "Dose",
        "frequency" => "Frequency",
        "date" => "Date",
        "number" => "Number",
        "ratio" => "Ratio",
        "negation" => "Negation (no, not, without)",
        "illegible" => "Unreadable word",
        "crossed_out" => "Possibly crossed out",
        "source_unconfirmed" or "line_origin" => "Line that may be printed",
        _ => "Word",
    };

    // ── decisions ──────────────────────────────────────────────────────────────

    public async Task<WordReviewTaskDetail> DecideAsync(
        Guid attemptId, string itemId, WordReviewDecisionRequest request, string adminId, CancellationToken ct)
    {
        var loaded = await LoadAsync(attemptId, true, ct);
        var attempt = loaded.Attempt;
        var flags = loaded.Flags;
        var state = flags.WordReview!;
        if (state.Status != "open" || attempt.Status != WritingPaperStatuses.AwaitingWordReview)
        {
            throw ApiException.Conflict("word_review_closed", "This word review is already closed.");
        }
        var item = state.Items.FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.OrdinalIgnoreCase))
            ?? throw ApiException.NotFound("word_review_item_not_found", "That word was not found.");

        var decision = (request.Decision ?? string.Empty).Trim().ToLowerInvariant();
        if (!Decisions.Contains(decision))
        {
            throw ApiException.Validation("word_review_decision_invalid", "Choose confirm, enter, crossed_out, illegible, remove or wider.");
        }
        var now = clock.GetUtcNow();

        if (decision == "wider")
        {
            if (item.Status != "open") throw ApiException.Conflict("word_review_item_decided", "Change this word first to show a wider crop.");
            item.WideSteps = Math.Min(item.WideSteps + 1, 6);
            attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
            await db.SaveChangesAsync(ct);
            return await BuildDetailAsync(loaded, [], "Showing a wider crop.", ct);
        }

        string status;
        string? text = null;
        switch (decision)
        {
            case "confirm":
                status = "confirmed";
                // The transcription is right as it stands: the word stays exactly as read, whatever other readings were suggested. It says
                // nothing about spelling, and a handwritten misspelling is kept for the grader. A different reading is "enter".
                text = item.Text;
                break;
            case "enter":
                status = "entered";
                text = (request.Text ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
                if (text.Length == 0 && item.Origin != "line")
                {
                    throw ApiException.Validation("word_review_text_required", "Enter exactly what is written.");
                }
                if (text.Length > 300) throw ApiException.Validation("word_review_text_too_long", "That is too long for one word or line.");
                break;
            case "crossed_out":
                // Deliberately struck through on the paper: this exact span leaves the assessed text; the evidence stays in the audit trail.
                status = "struck";
                break;
            case "illegible":
                status = "illegible";
                break;
            default:
                // Printed booklet text, a page number, an instruction or another non-candidate source.
                status = "removed";
                break;
        }

        // Idempotent: the same decision again changes nothing. A different one needs the earlier one reopened first.
        if (item.Status != "open")
        {
            if (item.Status == status && string.Equals(item.ResolvedText, text, StringComparison.Ordinal))
            {
                return await BuildDetailAsync(loaded, [], "Already saved.", ct);
            }
            throw ApiException.Conflict("word_review_item_decided", "This word is already decided. Use Change to reopen it.");
        }

        var before = item.Text;
        item.Status = status;
        item.ResolvedText = text;
        item.ResolvedBy = adminId;
        item.ResolvedAt = now;
        item.Source = "owner";
        item.Note = string.IsNullOrWhiteSpace(request.Note) ? item.Note : request.Note.Trim()[..Math.Min(request.Note.Trim().Length, 300)];

        // Not saved on its own: the library entry, the decision and its audit row commit together below, so a failure leaves none of them.
        var saved = await memory.SaveDecisionAsync(attempt, item, decision, adminId, attempt.OcrVersion ?? WritingPaperConfidenceGate.OcrVersion, ct, save: false);
        item.MemoryId = saved?.Id ?? item.MemoryId;

        var allDecided = state.Items.All(i => i.Status != "open");
        attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
        attempt.UpdatedAt = now;
        if (allDecided) attempt.NextProcessAt = now;
        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"aud-{Guid.NewGuid():N}",
            OccurredAt = now,
            ActorId = adminId,
            ActorName = "owner",
            Action = "writing.paper.word_review_decided",
            ResourceType = "WritingPaperAttempt",
            ResourceId = attempt.Id.ToString("N"),
            // The evidence the owner saw and what they chose: the reading, the other readings offered, where the word was shown, the span's neighbours.
            Details = JsonSerializer.Serialize(new
            {
                item = item.Id, item.Kind, item.Page, item.Line, decision, readBefore = before, decidedAs = text,
                suggestion = item.Suggestion, alternatives = item.Alternatives, blindRead = item.BlindText,
                box = item.Box, wordBox = item.WordBox, contextBefore = item.Before, contextAfter = item.After,
                note = item.Note, allDecided,
            }),
        });
        await db.SaveChangesAsync(ct);

        if (allDecided) TriggerResume(attempt.Id);
        return await BuildDetailAsync(
            loaded, [],
            allDecided ? "All words decided. Grading continues automatically; no extra credit is charged." : "Saved.", ct);
    }

    /// <summary>Continues the letter off the request path; the paper sweep continues it if this process dies first.</summary>
    private void TriggerResume(Guid attemptId)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var processing = scope.ServiceProvider.GetRequiredService<IWritingPaperProcessingService>();
                await processing.ResumeAfterWordReviewAsync(attemptId, CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Continuing paper attempt {AttemptId} after the word review crashed.", attemptId);
            }
        });
    }

    public async Task<WordReviewTaskDetail> ReopenAsync(Guid attemptId, string itemId, string? reason, string adminId, CancellationToken ct)
    {
        var loaded = await LoadAsync(attemptId, true, ct);
        var attempt = loaded.Attempt;
        var flags = loaded.Flags;
        var state = flags.WordReview!;
        var item = state.Items.FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.OrdinalIgnoreCase))
            ?? throw ApiException.NotFound("word_review_item_not_found", "That word was not found.");
        if (item.Status == "open") return await BuildDetailAsync(loaded, [], "Already open.", ct);
        if (state.Status == "cancelled") throw ApiException.Conflict("word_review_closed", "This word review was closed because the candidate uploaded new pages.");

        var now = clock.GetUtcNow();
        var why = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim()[..Math.Min(reason.Trim().Length, 300)];
        // "Assessed" means the letter already went into grading. The owner's own illegible hold (Held, no submission) is not that.
        var graded = attempt.SubmissionId is not null;
        var impacted = new List<WordReviewImpact>();

        // The entry this decision created stops matching at once, and every other letter it settled is listed for a re-check.
        if (item.MemoryId is { } memoryId)
        {
            var (entry, ids) = await memory.DisableAsync(memoryId, adminId, why ?? "the owner changed or withdrew the decision", ct);
            if (entry is not null)
            {
                var others = ids.Where(id => id != attempt.Id).ToList();
                var rows = await db.WritingPaperAttempts.AsNoTracking().Where(a => others.Contains(a.Id)).Select(a => new { a.Id, a.Status }).ToListAsync(ct);
                impacted.AddRange(rows.Select(r => new WordReviewImpact(r.Id, r.Status, "Settled from the entry that was switched off. Re-check it with Correct and regrade.")));
            }
        }

        string message;
        if (graded)
        {
            // The letter has already been continued: its grade is never changed silently. The decision stays on record as retracted,
            // the memory entry is off, and the owner re-checks this letter with the existing Correct and regrade tool.
            item.Note = "Decision retracted" + (why is null ? "." : ": " + why);
            impacted.Insert(0, new WordReviewImpact(attempt.Id, attempt.Status, "This letter was already assessed. Re-check it with Correct and regrade."));
            message = "The decision was retracted and its verified example switched off. This letter was already assessed: use Correct and regrade to re-check it.";
        }
        else
        {
            item.Status = "open";
            item.ResolvedText = null;
            item.ResolvedBy = null;
            item.ResolvedAt = null;
            item.Source = null;
            item.MemoryId = null;
            if (state.Status == "resolved")
            {
                // Resolved but not yet graded (a retry was pending, or the owner's illegible hold): the task is open again, and the transcript goes
                // back to what it was before any decision was applied, so the continuation applies every decision once, to the original reading.
                if (state.BaseTranscript is not null)
                {
                    attempt.TranscriptText = state.BaseTranscript;
                    state.BaseTranscript = null;
                }
                state.Status = "open";
                state.ResolvedAt = null;
                if (attempt.Status == WritingPaperStatuses.Held && attempt.AdminHold)
                {
                    attempt.Status = WritingPaperStatuses.AwaitingWordReview;
                    attempt.AdminHold = false;
                    attempt.StatusReason = WritingPaperProcessingService.ReviewMessage;
                }
            }
            attempt.NextProcessAt = null;
            message = "Reopened. Decide this word again.";
        }

        attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
        attempt.UpdatedAt = now;
        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"aud-{Guid.NewGuid():N}",
            OccurredAt = now,
            ActorId = adminId,
            ActorName = "owner",
            Action = "writing.paper.word_review_reopened",
            ResourceType = "WritingPaperAttempt",
            ResourceId = attempt.Id.ToString("N"),
            Details = JsonSerializer.Serialize(new { item = item.Id, item.Kind, reason = why, alreadyAssessed = graded, impacted = impacted.Select(i => i.AttemptId.ToString("N")).ToArray() }),
        });
        await db.SaveChangesAsync(ct);
        return await BuildDetailAsync(loaded, impacted, message, ct);
    }

    // ── library and measures ───────────────────────────────────────────────────

    public async Task<WordReviewMemoryListResponse> ListMemoryAsync(string? status, int page, int pageSize, CancellationToken ct)
    {
        var query = db.WritingPaperVerifiedWords.AsNoTracking().AsQueryable();
        if (string.Equals(status, "active", StringComparison.OrdinalIgnoreCase)) query = query.Where(w => w.Status == "active");
        else if (string.Equals(status, "disabled", StringComparison.OrdinalIgnoreCase)) query = query.Where(w => w.Status == "disabled");
        var total = await query.CountAsync(ct);
        var size = Math.Clamp(pageSize, 1, 100);
        var rows = await query.OrderByDescending(w => w.ReviewedAt).Skip(Math.Max(0, page - 1) * size).Take(size).ToListAsync(ct);
        return new WordReviewMemoryListResponse(rows.Select(ToMemoryRow).ToList(), total);
    }

    private static WordReviewMemoryRow ToMemoryRow(WritingPaperVerifiedWord w)
        => new(w.Id, w.Kind, w.HighRisk, w.Decision, w.ConfirmedText, w.Context, w.ReviewedAt, w.Status,
            w.ExactHits, w.WriterHits, w.GlobalAutoHits, w.ShadowAgreements, w.ShadowDisagreements, w.RetentionStatus);

    public async Task<WordReviewMemoryRow> DisableMemoryAsync(Guid id, string? reason, string adminId, CancellationToken ct)
    {
        var (entry, ids) = await memory.DisableAsync(id, adminId, reason, ct);
        if (entry is null) throw ApiException.NotFound("word_review_memory_not_found", "That verified example was not found.");
        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"aud-{Guid.NewGuid():N}",
            OccurredAt = clock.GetUtcNow(),
            ActorId = adminId,
            ActorName = "owner",
            Action = "writing.paper.verified_word_disabled",
            ResourceType = "WritingPaperVerifiedWord",
            ResourceId = id.ToString("N"),
            Details = JsonSerializer.Serialize(new { reason, impactedLetters = ids.Select(g => g.ToString("N")).ToArray() }),
        });
        await db.SaveChangesAsync(ct);
        return ToMemoryRow(entry);
    }

    public async Task<WordReviewMetricsResponse> GetMetricsAsync(string? window, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var (label, start) = (window ?? "30d").ToLowerInvariant() switch
        {
            "7d" => ("7d", now.AddDays(-7)),
            "all" => ("all", DateTimeOffset.MinValue),
            _ => ("30d", now.AddDays(-30)),
        };

        var letters = await db.WritingPaperAttempts.AsNoTracking()
            .CountAsync(a => a.UploadCompletedAt != null && a.UploadCompletedAt >= start && a.Status != WritingPaperStatuses.InProgress && a.Status != WritingPaperStatuses.Abandoned, ct);
        var tasks = await LoadTasksAsync(start == DateTimeOffset.MinValue ? now.AddYears(-2) : start, false, ct);
        var inWindow = tasks.Where(t => t.Flags.WordReview!.CreatedAt >= start).ToList();

        var settledItems = (await db.WritingPaperAttempts.AsNoTracking()
                .Where(a => a.OcrFlagsJson != null && a.OcrFlagsJson.Contains("\"AutoResolved\":[{") && a.UpdatedAt >= start)
                .Take(1000)
                .ToListAsync(ct))
            .SelectMany(a => WritingPaperService.ReadFlags(a.OcrFlagsJson).AutoResolved)
            .ToList();
        var viaMemory = settledItems.Count(i => i.Source is "memory_exact" or "writer_memory" or "global_memory");

        var minutes = inWindow
            .Where(t => t.Flags.WordReview!.ResolvedAt is not null && t.Flags.WordReview.Status == "resolved")
            .Select(t => (t.Flags.WordReview!.ResolvedAt!.Value - t.Flags.WordReview.CreatedAt).TotalMinutes)
            .OrderBy(m => m)
            .ToList();

        var library = db.WritingPaperVerifiedWords.AsNoTracking();
        var entries = await library.CountAsync(ct);
        var active = await library.CountAsync(w => w.Status == "active", ct);
        var exact = await library.SumAsync(w => (int?)w.ExactHits, ct) ?? 0;
        var writer = await library.SumAsync(w => (int?)w.WriterHits, ct) ?? 0;
        var globalHits = await library.SumAsync(w => (int?)w.GlobalAutoHits, ct) ?? 0;
        var agree = await library.SumAsync(w => (int?)w.ShadowAgreements, ct) ?? 0;
        var disagree = await library.SumAsync(w => (int?)w.ShadowDisagreements, ct) ?? 0;

        var blindRows = await db.AiUsageRecords.AsNoTracking()
            .Where(r => r.FeatureCode == AiFeatureCodes.OcrWritingSourceCheck && r.PromptTemplateId == WritingPaperSourceCheck.CropReadPromptVersion && r.CreatedAt >= start)
            .Select(r => r.CostEstimateUsd)
            .ToListAsync(ct);
        var blindCost = blindRows.Sum();
        var perCall = blindRows.Count == 0 ? 0m : blindCost / blindRows.Count;
        var memoryHits = viaMemory;

        return new WordReviewMetricsResponse(
            label,
            letters,
            inWindow.Count,
            letters == 0 ? null : Math.Round(inWindow.Count * 100d / letters, 1),
            inWindow.Sum(t => t.Flags.WordReview!.Items.Count),
            settledItems.Count,
            memoryHits,
            exact,
            writer,
            globalHits,
            agree + disagree,
            agree,
            disagree,
            agree + disagree == 0 ? null : Math.Round(disagree * 100d / (agree + disagree), 1),
            entries,
            active,
            minutes.Count == 0 ? null : Math.Round(Percentile(minutes, 0.5), 1),
            minutes.Count == 0 ? null : Math.Round(Percentile(minutes, 0.95), 1),
            blindRows.Count,
            Math.Round(blindCost, 4),
            memoryHits,
            Math.Round(memoryHits * perCall, 4));
    }

    private static double Percentile(List<double> sorted, double p)
    {
        if (sorted.Count == 0) return 0;
        var rank = p * (sorted.Count - 1);
        var lo = (int)Math.Floor(rank);
        var hi = (int)Math.Ceiling(rank);
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (rank - lo);
    }

    // ── reminders ──────────────────────────────────────────────────────────────

    public async Task RemindOverdueAsync(CancellationToken ct)
    {
        var hours = Tunables.WritingPaperWordReviewOverdueHours.Value;
        if (hours <= 0) return;
        var now = clock.GetUtcNow();
        var tasks = await LoadTasksAsync(now.AddDays(-30), true, ct);
        foreach (var t in tasks.Where(t => t.Attempt.Status == WritingPaperStatuses.AwaitingWordReview
                     && t.Flags.WordReview!.Status == "open"
                     && t.Flags.WordReview.ReminderAt is null
                     && now - t.Flags.WordReview.CreatedAt >= TimeSpan.FromHours(hours)))
        {
            var state = t.Flags.WordReview!;
            if (await notifier.NotifyAsync(t.Attempt.Id, OpenWords(state), state.Round, reminder: true, ct))
            {
                // Re-read first: a decision saved while the alert was being sent must not be overwritten by this copy.
                await db.Entry(t.Attempt).ReloadAsync(ct);
                var fresh = WritingPaperService.ReadFlags(t.Attempt.OcrFlagsJson);
                if (fresh.WordReview is null) continue;
                fresh.WordReview.ReminderAt = now;
                t.Attempt.OcrFlagsJson = JsonSerializer.Serialize(fresh);
                await db.SaveChangesAsync(ct);
            }
        }
    }
}

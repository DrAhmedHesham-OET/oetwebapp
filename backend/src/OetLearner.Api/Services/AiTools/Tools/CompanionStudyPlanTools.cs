using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiTools;
using OetLearner.Api.Services.Companion;
using OetLearner.Api.Services.Planner;

namespace OetLearner.Api.Services.AiTools.Tools;

/// <summary>
/// Holds one study-plan proposal per user+thread, set by
/// <c>companion_preview_study_plan</c> and consumed by
/// <c>companion_create_study_plan</c>. Replaced by a new preview; expires 2 h.
///
/// <para>
/// Backed by <c>CompanionPendingProposals</c> under kind <c>study_plan</c>
/// (completion plan P03), so a reload, reconnect or restart does not silently
/// lose the pending confirmation — the same durability rule the score-import
/// preview follows.
/// </para>
/// </summary>
public sealed class CompanionStudyPlanProposalStore(LearnerDbContext db, TimeProvider clock)
{
    private static readonly TimeSpan ProposalLifetime = TimeSpan.FromHours(2);
    private const string ProposalKind = "study_plan";

    public async Task StoreAsync(string userId, string threadId, CompanionStudyPlanProposal proposal, CancellationToken ct)
    {
        var stale = await db.CompanionPendingProposals
            .Where(p => p.UserId == userId && p.ThreadId == threadId && p.Kind == ProposalKind)
            .ToListAsync(ct);
        db.CompanionPendingProposals.RemoveRange(stale);

        db.CompanionPendingProposals.Add(new CompanionPendingProposal
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            ThreadId = threadId,
            Kind = ProposalKind,
            PayloadJson = JsonSerializer.Serialize(proposal),
            PreviewTurnId = proposal.PreviewTurnId,
            CreatedAt = clock.GetUtcNow(),
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task<CompanionStudyPlanProposal?> GetAsync(string userId, string threadId, CancellationToken ct)
    {
        var row = await db.CompanionPendingProposals
            .Where(p => p.UserId == userId && p.ThreadId == threadId && p.Kind == ProposalKind)
            .OrderByDescending(p => p.CreatedAt)
            .FirstOrDefaultAsync(ct);
        if (row is null) return null;

        if (clock.GetUtcNow() - row.CreatedAt > ProposalLifetime)
        {
            db.CompanionPendingProposals.Remove(row);
            await db.SaveChangesAsync(ct);
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<CompanionStudyPlanProposal>(row.PayloadJson);
        }
        catch (JsonException)
        {
            db.CompanionPendingProposals.Remove(row);
            await db.SaveChangesAsync(ct);
            return null;
        }
    }

    public async Task ConsumeAsync(string userId, string threadId, CancellationToken ct)
    {
        await db.CompanionPendingProposals
            .Where(p => p.UserId == userId && p.ThreadId == threadId && p.Kind == ProposalKind)
            .ExecuteDeleteAsync(ct);
    }

    /// <summary>
    /// Saves what the learner confirmed in the preview (exam date, weekly hours, weak subtests) to their goal,
    /// exactly as the Goals page does, BEFORE the plan is generated. The generator reads only the saved goal, so
    /// without this a confirmed new exam date was previewed, then ignored, and the plan was rebuilt for the old
    /// date while the assistant said the new date was applied. Returns what the plan will now be built from.
    /// </summary>
    public async Task<(DateOnly? ExamDate, int? StudyHoursPerWeek, bool ExamDateChanged)> ApplyConfirmedGoalAsync(
        string userId, CompanionStudyPlanProposal proposal, CancellationToken ct)
    {
        var goal = await db.Goals.FirstOrDefaultAsync(g => g.UserId == userId, ct);
        if (goal is null) return (null, null, false);

        var changed = false;
        if (proposal.ExamDate is { } examDate && goal.TargetExamDate != examDate)
        {
            goal.TargetExamDate = examDate;
            goal.TargetExamDateSetByUser = true;
            changed = true;
        }

        var examDateChanged = changed;
        if (proposal.StudyHoursPerWeek is { } hours && goal.StudyHoursPerWeek != hours)
        {
            goal.StudyHoursPerWeek = hours;
            changed = true;
        }

        if (proposal.WeakSubtests is { Count: > 0 } weak)
        {
            var json = JsonSerializer.Serialize(weak);
            if (!string.Equals(goal.WeakSubtestsJson, json, StringComparison.Ordinal))
            {
                goal.WeakSubtestsJson = json;
                changed = true;
            }
        }

        if (changed)
        {
            goal.UpdatedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
        }

        return (goal.TargetExamDate, goal.StudyHoursPerWeek, examDateChanged);
    }
}

/// <summary>A server-held study-plan proposal created by a preview call.</summary>
public sealed record CompanionStudyPlanProposal(
    string ThreadId,
    string PreviewTurnId,
    DateOnly? ExamDate,
    int? StudyHoursPerWeek,
    IReadOnlyList<string>? WeakSubtests,
    int TotalWeeks,
    int MinutesPerDay,
    string Tier,
    DateTimeOffset CreatedAt);

/// <summary>Study-plan tools for the AI Learning Companion (WU10).</summary>
public sealed class CompanionGetStudyPlanTool(
    ICompanionContextResolver contexts,
    ICompanionDestinationRegistry destinations,
    Microsoft.EntityFrameworkCore.DbContextOptions<Data.LearnerDbContext> dbOptions) : IAiToolExecutor
{
    public string Code => "companion_get_study_plan";
    public string Description => "Get the learner's current study plan overview: dates, item counts, upcoming items, and goal values.";
    public AiToolCategory Category => AiToolCategory.Read;
    public string JsonSchemaArgs => "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}";

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(ctx.UserId)) return CompanionToolGuards.NoUser();
        var context = await contexts.ResolveAsync(ctx.UserId!, new CompanionContextEnvelope(), ct);
        if (!context.ActionsEnabled) return CompanionToolGuards.ActionsOff();

        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        await using var db = new LearnerDbContext(dbOptions);
        var plan = await db.StudyPlans
            .Where(p => p.UserId == ctx.UserId && p.IsActive)
            .OrderByDescending(p => p.Version)
            .FirstOrDefaultAsync(ct);

        if (plan is null)
        {
            return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
            {
                today = today.ToString("yyyy-MM-dd"),
                has_plan = false,
                placeholder = true,
            }));
        }

        var items = await db.StudyPlanItems
            .Where(i => i.StudyPlanId == plan.Id)
            .OrderBy(i => i.WeekIndex)
            .ThenBy(i => i.PriorityScore)
            .ToListAsync(ct);

        var upcoming = items
            .Where(i => i.DueDate >= today && i.Status == StudyPlanItemStatus.NotStarted)
            .Take(7)
            .Select(i => new
            {
                title = i.Title.Length > 80 ? i.Title[..80] : i.Title,
                subtest = i.SubtestCode,
                due = i.DueDate.ToString("yyyy-MM-dd"),
                minutes = i.DurationMinutes,
            })
            .ToList();

        var goal = await db.Goals.AsNoTracking().FirstOrDefaultAsync(g => g.UserId == ctx.UserId, ct);

        return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
        {
            today = today.ToString("yyyy-MM-dd"),
            has_plan = true,
            placeholder = false,
            plan_id = plan.Id,
            version = plan.Version,
            state = plan.State.ToString().ToLowerInvariant(),
            weeks = plan.TotalWeeks,
            minutes_per_day = plan.MinutesPerDayBudget,
            pending_count = items.Count(i => i.Status == StudyPlanItemStatus.NotStarted),
            completed_count = items.Count(i => i.Status == StudyPlanItemStatus.Completed),
            upcoming_items = upcoming,
            goal = new
            {
                exam_date = goal?.TargetExamDate?.ToString("yyyy-MM-dd"),
                study_hours_per_week = goal?.StudyHoursPerWeek,
                weak_subtests = goal?.WeakSubtestsJson,
            },
            url = (await destinations.ResolveAsync("study.plan", context, ct)).Url,
        }));
    }
}

/// <summary>Preview study-plan generation without persisting anything.</summary>
public sealed class CompanionPreviewStudyPlanTool(
    ICompanionContextResolver contexts,
    IStudyPlanGenerator generator,
    CompanionStudyPlanProposalStore store) : IAiToolExecutor
{
    public string Code => "companion_preview_study_plan";
    public string Description => "Preview what a study-plan regeneration would produce for the learner's current goals. Never mutates the plan.";
    public AiToolCategory Category => AiToolCategory.Read;
    public string JsonSchemaArgs => """
    {
      "type":"object",
      "properties":{
        "exam_date":{"type":"string","maxLength":10},
        "study_hours_per_week":{"type":"integer","minimum":1,"maximum":80},
        "weak_subtests":{"type":"array","items":{"type":"string","enum":["reading","writing","listening","speaking"]},"maxItems":4}
      },
      "additionalProperties":false
    }
    """;

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(ctx.UserId)) return CompanionToolGuards.NoUser();
        if (string.IsNullOrEmpty(ctx.ThreadId)) return new AiToolExecutionResult(AiToolOutcome.RbacDenied, null, "no_thread", "thread id required");

        var context = await contexts.ResolveAsync(ctx.UserId!, new CompanionContextEnvelope(), ct);
        if (!context.ActionsEnabled) return CompanionToolGuards.ActionsOff();

        DateOnly? examDate = null;
        if (args.TryGetProperty("exam_date", out var ed) && ed.ValueKind == JsonValueKind.String)
        {
            if (!DateOnly.TryParse(ed.GetString(), out var parsed))
                return new AiToolExecutionResult(AiToolOutcome.ArgsInvalid, null, "invalid_date", "exam_date must be yyyy-MM-dd");
            if (parsed <= DateOnly.FromDateTime(DateTime.UtcNow))
                return new AiToolExecutionResult(AiToolOutcome.ArgsInvalid, null, "past_date", "exam_date must be strictly in the future");
            examDate = parsed;
        }

        int? hoursPerWeek = null;
        if (args.TryGetProperty("study_hours_per_week", out var hw) && hw.ValueKind == JsonValueKind.Number)
            hoursPerWeek = hw.GetInt32();

        List<string>? weakSubtests = null;
        if (args.TryGetProperty("weak_subtests", out var ws) && ws.ValueKind == JsonValueKind.Array)
            weakSubtests = ws.EnumerateArray().Select(x => x.GetString()!).ToList();

        var overrides = new StudyPlanGoalOverrides(examDate, hoursPerWeek, weakSubtests);
        var preview = await generator.PreviewAsync(ctx.UserId!, overrides, ct);

        if (!preview.TemplateFound)
        {
            return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
            {
                can_create = false,
                reason = preview.NoTemplateReason,
                supported_weeks_range = "2-16",
                today = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd"),
            }));
        }

        var proposal = new CompanionStudyPlanProposal(
            ThreadId: ctx.ThreadId!,
            PreviewTurnId: ctx.TurnId ?? "",
            ExamDate: examDate,
            StudyHoursPerWeek: hoursPerWeek,
            WeakSubtests: weakSubtests,
            TotalWeeks: preview.TotalWeeks,
            MinutesPerDay: preview.MinutesPerDay,
            Tier: preview.Tier,
            CreatedAt: DateTimeOffset.UtcNow);
        await store.StoreAsync(ctx.UserId!, ctx.ThreadId!, proposal, ct);

        // Regeneration keeps only the items already completed or in progress (StudyPlanGenerator.GenerateAsync);
        // every other item is replaced, including ones the learner added. Stated here in words so the model
        // repeats exactly that and not "your own items stay".
        var planExists = preview.PendingItemCount + preview.CompletedItemCount + preview.LearnerAddedItemCount > 0;

        return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
        {
            can_create = true,
            today = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd"),
            total_weeks = preview.TotalWeeks,
            minutes_per_day = preview.MinutesPerDay,
            minutes_per_day_basis = "Taken from your saved study hours per week, not from a time mentioned only in chat.",
            plan_length_basis = "The length and shape of the plan follow the exam date, the saved weekly hours and the weak subjects. A plan of another length (for example 7 days) or for one skill only cannot be produced by this preview.",
            plan_level = preview.Tier,
            plan_shape = PlainPlanShape(preview.TemplateSlug),
            pending_items = preview.PendingItemCount,
            completed_items = preview.CompletedItemCount,
            approx_task_count = preview.ApproxTaskCount,
            regeneration_keeps = planExists
                ? "Only items already completed or in progress stay in the plan."
                : "There is no saved plan with items yet, so nothing existing is affected.",
            regeneration_replaces = planExists
                ? "Every other item is replaced, including items you added yourself."
                : "Nothing.",
            instruction = "Describe this in plain sentences, in the learner's own language and register (do not copy these English sentences into an Arabic or mixed answer): how many weeks, how many minutes a day, the shape of the plan, and what regeneration keeps and replaces. State the weeks once; do not also quote the plan shape as a different number of days. If the learner asked for a different length, a single skill, or a different daily time, say plainly that this preview follows plan_length_basis and minutes_per_day_basis, never present it as the plan they asked for, and offer to save their weekly hours or weak subjects first. Never print field names, codes or the plan level.",
        }));
    }

    /// <summary>A plain name for the plan template, so a slug like "sami-90day" is never read out to the learner.</summary>
    private static string PlainPlanShape(string? slug) => slug switch
    {
        "sami-exam-eve" => "an exam-eve plan for the final 24 hours",
        "sami-final-3d" => "a final 3-day revision plan",
        "sami-emergency-7d" => "a 7-day emergency plan",
        "sami-intensive-14d" => "a 14-day intensive plan",
        "sami-single-subtest" => "a plan focused on one skill",
        "sami-20min" => "a 20-minutes-a-day plan",
        "sami-30day" => "a 30-day plan",
        "sami-60day" => "a 60-day plan",
        "sami-90day" => "a 90-day plan",
        _ => "a general study plan",
    };
}

/// <summary>Apply a server-held study-plan proposal. Write tool: the model only confirms.</summary>
public sealed class CompanionCreateStudyPlanTool(
    OetLearner.Api.Services.Planner.IStudyPlanAvailabilityShaper shaper,
    ICompanionContextResolver contexts,
    CompanionStudyPlanProposalStore store,
    IStudyPlanGenerator generator) : IAiToolExecutor
{
    public string Code => "companion_create_study_plan";
    public string Description => "Create or regenerate the learner's study plan using the proposal previewed earlier, and save the exam date, weekly hours and weak subjects that were previewed. Call only after the learner agrees in a later message.";
    public AiToolCategory Category => AiToolCategory.Write;
    public string JsonSchemaArgs => "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}";

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> PerUserLocks = new();

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(ctx.UserId)) return CompanionToolGuards.NoUser();
        if (string.IsNullOrEmpty(ctx.ThreadId)) return new AiToolExecutionResult(AiToolOutcome.RbacDenied, null, "no_thread", "thread id required");

        var context = await contexts.ResolveAsync(ctx.UserId!, new CompanionContextEnvelope(), ct);
        if (!context.ActionsEnabled) return CompanionToolGuards.ActionsOff();

        var proposal = await store.GetAsync(ctx.UserId!, ctx.ThreadId!, ct);
        if (proposal is null)
            return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new { created = false, reason = "no_proposal" }));

        if (string.Equals(proposal.PreviewTurnId, ctx.TurnId, StringComparison.Ordinal))
            return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new { created = false, reason = "needs_later_turn" }));

        var userLock = PerUserLocks.GetOrAdd(ctx.UserId!, _ => new SemaphoreSlim(1, 1));
        await userLock.WaitAsync(CancellationToken.None);
        try
        {
            // The learner agreed in this later turn to exactly what was previewed (including a new exam date),
            // so save it to the goal first: the generator builds from the saved goal only.
            var applied = await store.ApplyConfirmedGoalAsync(ctx.UserId!, proposal, CancellationToken.None);
            var result = await generator.GenerateAsync(ctx.UserId!, StudyPlanGenerationTrigger.Companion, CancellationToken.None);
            // SAMI Wave 1: fit the fresh plan to the learner’s real week (night shifts,
            // long shifts, travel mode) before telling them it exists.
            AvailabilityShaperReport shaperReport;
            try
            {
                shaperReport = await shaper.ShapeAsync(ctx.UserId!, result.PlanId, CancellationToken.None);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                shaperReport = new AvailabilityShaperReport(0, 0, 0);
            }
            await store.ConsumeAsync(ctx.UserId!, ctx.ThreadId!, ct);

            return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
            {
                created = true,
                plan_id = result.PlanId,
                version = result.Version,
                items_created = result.ItemsCreated,
                items_preserved = result.ItemsPreservedFromPrior,
                template_id = result.TemplateId,
                rescheduled_for_shifts = shaperReport.MovedItems,
                dropped_for_travel = shaperReport.DroppedItems,
                exam_date_used = applied.ExamDate?.ToString("yyyy-MM-dd"),
                exam_date_changed_by_this_confirmation = applied.ExamDateChanged,
                study_hours_per_week_used = applied.StudyHoursPerWeek,
                instruction = "Say the exam date the plan was built for (exam_date_used) and whether it was just updated. rescheduled_for_shifts counts items moved off the learner's night-shift days; never say they were moved because of missed days.",
                url = "study.plan",
            }));
        }
        catch (InvalidOperationException ex)
        {
            return new AiToolExecutionResult(AiToolOutcome.ExecutionError, null, "generation_failed", ex.Message);
        }
        finally
        {
            userLock.Release();
        }
    }
}

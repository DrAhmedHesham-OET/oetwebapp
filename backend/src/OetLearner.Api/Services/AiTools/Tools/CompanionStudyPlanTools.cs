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
    public async Task<(DateOnly? ExamDate, int? StudyHoursPerWeek, bool ExamDateChanged, bool TargetsChanged)> ApplyConfirmedGoalAsync(
        string userId, CompanionStudyPlanProposal proposal, CancellationToken ct)
    {
        var goal = await db.Goals.FirstOrDefaultAsync(g => g.UserId == userId, ct);
        if (goal is null) return (null, null, false, false);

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

        // Target scores the learner confirmed are saved to the same goal the Goals page edits, so every consumer of the
        // goal (the dashboard, the Study Plan page, Sami) reads one value and the learner is never asked twice.
        var targetsChanged = false;
        if (proposal.TargetScores is { Count: > 0 } targets)
        {
            foreach (var (subtest, score) in targets)
            {
                switch (subtest)
                {
                    case "listening" when goal.TargetListeningScore != score:
                        goal.TargetListeningScore = score;
                        targetsChanged = true;
                        break;
                    case "reading" when goal.TargetReadingScore != score:
                        goal.TargetReadingScore = score;
                        targetsChanged = true;
                        break;
                    case "writing" when goal.TargetWritingScore != score:
                        goal.TargetWritingScore = score;
                        targetsChanged = true;
                        break;
                    case "speaking" when goal.TargetSpeakingScore != score:
                        goal.TargetSpeakingScore = score;
                        targetsChanged = true;
                        break;
                }
            }

            changed |= targetsChanged;
        }

        if (changed)
        {
            goal.UpdatedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
        }

        return (goal.TargetExamDate, goal.StudyHoursPerWeek, examDateChanged, targetsChanged);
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
    DateTimeOffset CreatedAt,
    IReadOnlyDictionary<string, int>? TargetScores = null);

/// <summary>Study-plan tools for the AI Learning Companion (WU10).</summary>
public sealed class CompanionGetStudyPlanTool(
    ICompanionContextResolver contexts,
    ICompanionDestinationRegistry destinations,
    Microsoft.EntityFrameworkCore.DbContextOptions<Data.LearnerDbContext> dbOptions,
    IStudyPlanSummaryService summaries) : IAiToolExecutor
{
    public string Code => "companion_get_study_plan";
    public string Description => "Get the learner's saved study goals (exam date, target scores, weekly hours, weak subjects), current study plan overview (dates, item counts, upcoming items) and the verified progress in each of the four OET subtests. Read these saved values instead of asking the learner again.";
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

        // The saved goal and the verified progress are read BEFORE the plan, so a learner without a plan yet still has
        // their saved exam date and targets available and is never asked to repeat them.
        var savedGoal = await db.Goals.AsNoTracking().FirstOrDefaultAsync(g => g.UserId == ctx.UserId, ct);
        var summary = await summaries.GetAsync(ctx.UserId!, ct);
        var progress = summary.Progress.Select(p => new
        {
            subtest = p.Subtest,
            attempted = p.Attempted,
            completed = p.Completed,
            graded = p.Graded,
            pending = p.Pending,
            failed = p.Failed,
            latest_result = p.LatestDisplay,
            previous_result = p.PreviousDisplay,
            best_result = p.BestDisplay,
            trend = p.Trend,
            target_score = p.TargetScore,
            status = p.StatusLabel,
            weak_areas = p.WeakAreas,
        }).ToList();
        var weeklyRecommendation = new
        {
            basis = summary.WeeklyRecommendation.BasisLabel,
            hours_per_week = summary.WeeklyRecommendation.HoursPerWeek,
            saved_availability_hours = summary.WeeklyRecommendation.AvailabilityHours,
            weeks_to_exam = summary.WeeklyRecommendation.WeeksToExam,
            allocation = summary.WeeklyRecommendation.Allocation.Select(a => new { subtest = a.Subtest, hours = a.Hours, reason = a.Reason }).ToList(),
            rationale = summary.WeeklyRecommendation.Rationale,
        };
        var dailyStreak = new
        {
            current_days = summary.Streak.Current,
            longest_days = summary.Streak.Longest,
            studied_today = summary.Streak.ActiveToday,
        };
        var savedTargets = new
        {
            listening = savedGoal?.TargetListeningScore,
            reading = savedGoal?.TargetReadingScore,
            writing = savedGoal?.TargetWritingScore,
            speaking = savedGoal?.TargetSpeakingScore,
        };
        const string progressBasis = "Counted from the learner's recorded attempts and released results only: attempted, completed, graded, pending and failed are different things. Listening and Reading count full 42-question papers only; Part A, B and C practice is separate and is never a 0-500 result. A result that is not listed does not exist yet; never estimate or invent one, and never infer progress from page visits or credits spent.";

        if (plan is null)
        {
            return new AiToolExecutionResult(AiToolOutcome.Success, CompanionToolGuards.Json(new
            {
                today = today.ToString("yyyy-MM-dd"),
                has_plan = false,
                placeholder = true,
                goal = new
                {
                    exam_date = summary.ExamDate?.ToString("yyyy-MM-dd"),
                    exam_date_confirmed_by_learner = summary.HasGoals,
                    study_hours_per_week = summary.StudyHoursPerWeek,
                    target_scores = savedTargets,
                },
                progress,
                progress_basis = progressBasis,
                weekly_recommendation = weeklyRecommendation,
                daily_learning_streak = dailyStreak,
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

        var goal = savedGoal;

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
                exam_date_confirmed_by_learner = summary.HasGoals,
                study_hours_per_week = goal?.StudyHoursPerWeek,
                weak_subtests = goal?.WeakSubtestsJson,
                target_scores = savedTargets,
            },
            progress,
            progress_basis = progressBasis,
            weekly_recommendation = weeklyRecommendation,
            daily_learning_streak = dailyStreak,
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
    public string Description => "Preview what a study-plan regeneration would produce for the learner's current goals, optionally with a new exam date, weekly hours, weak subjects or target scores (0-500 per subtest). Never mutates the plan or the goals.";
    public AiToolCategory Category => AiToolCategory.Read;
    public string JsonSchemaArgs => """
    {
      "type":"object",
      "properties":{
        "exam_date":{"type":"string","maxLength":10},
        "study_hours_per_week":{"type":"integer","minimum":1,"maximum":80},
        "weak_subtests":{"type":"array","items":{"type":"string","enum":["reading","writing","listening","speaking"]},"maxItems":4},
        "target_scores":{
          "type":"object",
          "properties":{
            "listening":{"type":"integer","minimum":0,"maximum":500},
            "reading":{"type":"integer","minimum":0,"maximum":500},
            "writing":{"type":"integer","minimum":0,"maximum":500},
            "speaking":{"type":"integer","minimum":0,"maximum":500}
          },
          "additionalProperties":false
        }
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

        // Target scores (0-500 per subtest) the learner wants to change. They are held in the proposal and saved only when
        // the learner confirms in a later message; the preview itself never writes anything.
        Dictionary<string, int>? targetScores = null;
        if (args.TryGetProperty("target_scores", out var ts) && ts.ValueKind == JsonValueKind.Object)
        {
            foreach (var subtest in new[] { "listening", "reading", "writing", "speaking" })
            {
                if (!ts.TryGetProperty(subtest, out var value) || value.ValueKind != JsonValueKind.Number) continue;
                if (!value.TryGetInt32(out var score) || score is < 0 or > 500)
                    return new AiToolExecutionResult(AiToolOutcome.ArgsInvalid, null, "invalid_target_score", $"{subtest} target score must be a whole number from 0 to 500");
                (targetScores ??= new Dictionary<string, int>())[subtest] = score;
            }
        }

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
            CreatedAt: DateTimeOffset.UtcNow,
            TargetScores: targetScores);
        await store.StoreAsync(ctx.UserId!, ctx.ThreadId!, proposal, ct);

        // Regeneration keeps completed and in-progress items plus the learner's own upcoming ones
        // (StudyPlanGenerator.GenerateAsync). Stated here in words so the model repeats exactly that.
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
            will_save = new
            {
                exam_date = examDate?.ToString("yyyy-MM-dd"),
                study_hours_per_week = hoursPerWeek,
                weak_subtests = weakSubtests,
                target_scores = targetScores,
            },
            saving_note = "Nothing is saved by this preview. When the learner agrees in a later message, the values in will_save are saved to their goals (the same goals the Goals page shows) and the plan is rebuilt from them.",
            regeneration_keeps = planExists
                ? "Items already completed or in progress stay, and so do upcoming tasks you moved, swapped in or added yourself (or asked me to add) that fall inside the new plan."
                : "There is no saved plan with items yet, so nothing existing is affected.",
            regeneration_replaces = planExists
                ? "Every other item is replaced."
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
    public string Description => "Create or regenerate the learner's study plan using the proposal previewed earlier, and save the exam date, target scores, weekly hours and weak subjects that were previewed to the learner's goals. Call only after the learner agrees in a later message; never claim anything was saved unless this tool returned created=true.";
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
                learner_tasks_not_kept = result.LearnerTasksNotKept,
                template_id = result.TemplateId,
                rescheduled_for_shifts = shaperReport.MovedItems,
                dropped_for_travel = shaperReport.DroppedItems,
                exam_date_used = applied.ExamDate?.ToString("yyyy-MM-dd"),
                exam_date_changed_by_this_confirmation = applied.ExamDateChanged,
                study_hours_per_week_used = applied.StudyHoursPerWeek,
                target_scores_saved = applied.TargetsChanged,
                instruction = "Say the exam date the plan was built for (exam_date_used) and whether it was just updated. If target_scores_saved is true, say the new target scores were saved to their goals. rescheduled_for_shifts counts items moved off the learner's night-shift days; never say they were moved because of missed days. If learner_tasks_not_kept is above zero, say that many tasks the learner moved or added fell outside the new plan dates and were not kept.",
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

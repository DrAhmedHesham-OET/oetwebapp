using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.Assessment;
using OetLearner.Api.Services.Reading;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services;

public partial class LearnerService
{

    public async Task<object> GetStudyPlanAsync(string userId, CancellationToken cancellationToken)
    {
        await EnsureLearnerProfileAsync(userId, cancellationToken);
        await EnsureUserAsync(userId, cancellationToken);
        var plan = await GetActiveStudyPlanEntityAsync(userId, cancellationToken);
        var items = await db.StudyPlanItems.AsNoTracking().Where(x => x.StudyPlanId == plan.Id).OrderBy(x => x.DueDate).ToListAsync(cancellationToken);
        var links = await StudyPlanLinksAsync(userId, items, cancellationToken);
        if (await RepairStudyPlanAsync(userId, plan, items, links, cancellationToken))
        {
            items = await db.StudyPlanItems.AsNoTracking().Where(x => x.StudyPlanId == plan.Id).OrderBy(x => x.DueDate).ToListAsync(cancellationToken);
            links = await StudyPlanLinksAsync(userId, items, cancellationToken);
        }
        var latestJob = await GetLatestStudyPlanRegenerationJobAsync(plan.Id, cancellationToken);
        // F-076 (G04) — the final-24-hours mode: countdown to the learner's CONFIRMED
        // exam date plus a last-minute pack drawn from their own evidenced errors. A
        // placeholder goal date yields no countdown, with the reason stated.
        var finalDay = finalDayService is null ? null : await finalDayService.GetAsync(userId, cancellationToken);

        return new
        {
            planId = plan.Id,
            version = plan.Version,
            generatedAt = plan.GeneratedAt,
            state = ToAsyncState(plan.State),
            checkpoint = plan.Checkpoint,
            weakSkillFocus = plan.WeakSkillFocus,
            items = items.Select(item => StudyPlanItemDto(item, links[item.Id].Route)).ToList(),
            statusReasonCode = latestJob?.StatusReasonCode,
            statusMessage = latestJob?.StatusMessage,
            retryAfterMs = latestJob?.RetryAfterMs,
            lastTransitionAt = latestJob?.LastTransitionAt,
            finalDay
        };
    }

    public async Task<object> RegenerateStudyPlanAsync(string userId, CancellationToken cancellationToken)
    {
        await EnsureUserAsync(userId, cancellationToken);
        await EnsureLearnerMutationAllowedAsync(userId, cancellationToken);
        var plan = await GetActiveStudyPlanEntityAsync(userId, cancellationToken);
        plan.State = AsyncState.Queued;
        var payloadJson = JsonSupport.Serialize(new { userId, trigger = "Manual" });
        await QueueJobAsync(JobType.StudyPlanRegeneration, resourceId: plan.Id, payloadJson: payloadJson, cancellationToken: cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return new { planId = plan.Id, state = "queued", nextPollAfterMs = 2000 };
    }

    public async Task<object> CompleteStudyPlanItemAsync(string userId, string itemId, CancellationToken cancellationToken)
    {
        return await CompleteStudyPlanItemInternalAsync(userId, itemId, feedbackRating: null, actualMinutesSpent: null, cancellationToken);
    }

    public async Task<object> CompleteStudyPlanItemAsync(string userId, string itemId, int? feedbackRating, int? actualMinutesSpent, CancellationToken cancellationToken)
    {
        return await CompleteStudyPlanItemInternalAsync(userId, itemId, feedbackRating, actualMinutesSpent, cancellationToken);
    }

    private async Task<object> CompleteStudyPlanItemInternalAsync(string userId, string itemId, int? feedbackRating, int? actualMinutesSpent, CancellationToken cancellationToken)
    {
        var item = await GetStudyPlanItemOwnedByUserAsync(userId, itemId, cancellationToken);
        var alreadyCompleted = item.Status == StudyPlanItemStatus.Completed;
        item.Status = StudyPlanItemStatus.Completed;
        item.CompletedAt ??= DateTimeOffset.UtcNow;
        if (feedbackRating is not null) item.FeedbackRating = feedbackRating;
        if (actualMinutesSpent is not null) item.ActualMinutesSpent = actualMinutesSpent;
        var plan = await db.StudyPlans.FirstAsync(x => x.Id == item.StudyPlanId, cancellationToken);
        await RecordEventAsync(plan.UserId, "study_plan_item_completed", new { itemId = item.Id, planId = item.StudyPlanId, subtest = item.SubtestCode, feedbackRating, actualMinutesSpent }, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        if (!alreadyCompleted)
        {
            await AwardCompletionRewardsAsync(plan.UserId, item, cancellationToken);
            await TryRefreshReadinessAsync(plan.UserId, cancellationToken);
        }

        return await StudyPlanItemDtoAsync(userId, item, cancellationToken);
    }

    private async Task TryRefreshReadinessAsync(string userId, CancellationToken cancellationToken)
    {
        if (readinessComputation is null) return;
        try
        {
            await readinessComputation.ComputeAsync(userId, cancellationToken);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "[readiness] Compute failed for user {UserId}", userId);
        }
    }

    private async Task AwardCompletionRewardsAsync(string userId, StudyPlanItem item, CancellationToken cancellationToken)
    {
        // XP: scale modestly with task duration so a 5-min flashcard ≠ a 45-min mock.
        if (gamification is not null)
        {
            var xp = Math.Clamp(10 + (item.DurationMinutes / 5), 10, 60);
            try
            {
                await gamification.AwardXpAsync(userId, xp, $"study_plan:{item.SubtestCode}", cancellationToken);
            }
            catch (Exception ex)
            {
                // XP award is non-critical — log only.
                logger?.LogWarning(ex, "[plan-complete] XP award failed for user {UserId} item {ItemId}", userId, item.Id);
            }
        }

        // Spaced-repetition progression when this plan item linked back to a ReviewItem.
        if (!string.IsNullOrWhiteSpace(item.LinkedReviewItemId) && spacedRepetition is not null)
        {
            var quality = MapFeedbackToSm2Quality(item.FeedbackRating);
            try
            {
                await spacedRepetition.SubmitReviewAsync(userId, item.LinkedReviewItemId!, quality, cancellationToken);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "[plan-complete] SM-2 update failed for user {UserId} review {ReviewItemId}", userId, item.LinkedReviewItemId);
            }
        }
    }

    private static int MapFeedbackToSm2Quality(int? feedbackRating) => feedbackRating switch
    {
        1 => 5,   // "Too easy" → perfect recall
        2 => 4,   // "Just right" → good
        3 => 2,   // "Too hard" → hard
        _ => 4    // No feedback → assume good
    };

    public async Task<object> SkipStudyPlanItemAsync(string userId, string itemId, CancellationToken cancellationToken)
    {
        var item = await GetStudyPlanItemOwnedByUserAsync(userId, itemId, cancellationToken);
        item.Status = StudyPlanItemStatus.Skipped;
        var plan = await db.StudyPlans.FirstAsync(x => x.Id == item.StudyPlanId, cancellationToken);
        await RecordEventAsync(plan.UserId, "study_plan_item_skipped", new { itemId = item.Id, planId = item.StudyPlanId, subtest = item.SubtestCode }, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return await StudyPlanItemDtoAsync(userId, item, cancellationToken);
    }

    public async Task<object> RescheduleStudyPlanItemAsync(string userId, string itemId, StudyPlanRescheduleRequest request, CancellationToken cancellationToken)
    {
        var item = await GetStudyPlanItemOwnedByUserAsync(userId, itemId, cancellationToken);
        item.Status = StudyPlanItemStatus.Rescheduled;
        item.DueDate = request.DueDate ?? item.DueDate.AddDays(1);
        item.MarkLearnerPlaced();
        var plan = await db.StudyPlans.FirstAsync(x => x.Id == item.StudyPlanId, cancellationToken);
        await RecordEventAsync(plan.UserId, "study_plan_item_rescheduled", new { itemId = item.Id, planId = item.StudyPlanId, dueDate = item.DueDate, subtest = item.SubtestCode }, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return await StudyPlanItemDtoAsync(userId, item, cancellationToken);
    }

    public async Task<object> ResetStudyPlanItemAsync(string userId, string itemId, CancellationToken cancellationToken)
    {
        var item = await GetStudyPlanItemOwnedByUserAsync(userId, itemId, cancellationToken);
        item.Status = StudyPlanItemStatus.NotStarted;
        await db.SaveChangesAsync(cancellationToken);
        return await StudyPlanItemDtoAsync(userId, item, cancellationToken);
    }

    public async Task<object> SwapStudyPlanItemAsync(string userId, string itemId, StudyPlanSwapRequest request, CancellationToken cancellationToken)
    {
        var item = await GetStudyPlanItemOwnedByUserAsync(userId, itemId, cancellationToken);
        var picker = studyPlanContentPicker ?? new Planner.ContentPicker(db);
        var profession = await LearnerProfessionGuard.GetLearnerProfessionAsync(db, userId, cancellationToken);

        // Mode 1: candidates-only — list 3 alternatives without mutating.
        if (string.IsNullOrWhiteSpace(request.ReplacementContentId))
        {
            var candidates = await picker.ResolveAlternativesAsync(item, profession, count: 3, cancellationToken);
            return new
            {
                itemId = item.Id,
                candidates = candidates.Select(c => new
                {
                    contentId = c.ContentId,
                    title = c.Title,
                    route = c.Route,
                    durationMinutes = c.DurationMinutes
                })
            };
        }

        // Mode 2: apply swap — mark original Replaced, insert new item.
        var replacement = await picker.ResolveReplacementAsync(request.ReplacementContentId, item.SubtestCode, profession, item.DurationMinutes, cancellationToken)
            ?? throw ApiException.Validation("study_plan_replacement_unavailable", "That replacement is not available. Choose another task.");

        var newItem = new StudyPlanItem
        {
            Id = $"plan-item-{Guid.NewGuid():N}",
            StudyPlanId = item.StudyPlanId,
            Title = replacement.Title.Length > 200 ? replacement.Title[..200] : replacement.Title,
            SubtestCode = item.SubtestCode,
            DurationMinutes = replacement.DurationMinutes,
            Rationale = $"Swapped from \"{item.Title}\" at your request. Comparable scope and duration.",
            DueDate = item.DueDate,
            Status = StudyPlanItemStatus.NotStarted,
            Section = item.Section,
            ContentId = replacement.ContentId,
            SourceContentId = replacement.ContentId,
            ContentRoute = string.Equals(item.ItemType, "mock", StringComparison.OrdinalIgnoreCase)
                ? Planner.StudyPlanRoutes.Mock(item.SubtestCode)
                : replacement.Route,
            ItemType = item.ItemType,
            PriorityScore = item.PriorityScore,
            WeekIndex = item.WeekIndex,
            SlotKind = item.SlotKind
        };
        newItem.MarkLearnerPlaced();
        db.StudyPlanItems.Add(newItem);

        // Swap state: keep enum stable, mark via ReplacedById link. UI filters
        // out items where ReplacedById is non-null so they no longer surface.
        item.Status = StudyPlanItemStatus.Skipped;
        item.ReplacedById = newItem.Id;

        var plan = await db.StudyPlans.FirstAsync(x => x.Id == item.StudyPlanId, cancellationToken);
        await RecordEventAsync(plan.UserId, "study_plan_item_swapped", new
        {
            originalItemId = item.Id,
            newItemId = newItem.Id,
            planId = item.StudyPlanId,
            subtest = item.SubtestCode,
            replacementContentId = request.ReplacementContentId
        }, cancellationToken);

        await db.SaveChangesAsync(cancellationToken);
        return await StudyPlanItemDtoAsync(userId, newItem, cancellationToken);
    }

    private async Task<BackgroundJobItem?> GetLatestStudyPlanRegenerationJobAsync(string planId, CancellationToken cancellationToken)
    {
        var query = db.BackgroundJobs
            .Where(x => x.Type == JobType.StudyPlanRegeneration && x.ResourceId == planId);

        if (!db.Database.IsSqlite())
        {
            return await query
                .OrderByDescending(x => x.LastTransitionAt)
                .FirstOrDefaultAsync(cancellationToken);
        }

        var jobs = await query.ToListAsync(cancellationToken);
        return jobs
            .OrderByDescending(x => x.LastTransitionAt)
            .FirstOrDefault();
    }

    /// <summary>The page each item opens now. A stored link is never trusted: see <see cref="Planner.StudyPlanRoutes"/>.</summary>
    private async Task<IReadOnlyDictionary<string, Planner.StudyPlanLink>> StudyPlanLinksAsync(
        string userId, IReadOnlyCollection<StudyPlanItem> items, CancellationToken cancellationToken)
        => await Planner.StudyPlanRoutes.ResolveAsync(
            db, items, await LearnerProfessionGuard.GetLearnerProfessionAsync(db, userId, cancellationToken), cancellationToken);

    private async Task<object> StudyPlanItemDtoAsync(string userId, StudyPlanItem item, CancellationToken cancellationToken)
    {
        var links = await StudyPlanLinksAsync(userId, [item], cancellationToken);
        return StudyPlanItemDto(item, links[item.Id].Route);
    }

    /// <summary>
    /// Opening the plan heals it. An open task whose paper or card cannot be opened is given another one in place
    /// (nothing else changes); a plan with no tasks, or whose planned weeks have passed, is rebuilt in the background.
    /// Returns true when stored tasks changed. A failed repair never fails the page.
    /// </summary>
    private async Task<bool> RepairStudyPlanAsync(
        string userId,
        StudyPlan plan,
        IReadOnlyCollection<StudyPlanItem> items,
        IReadOnlyDictionary<string, Planner.StudyPlanLink> links,
        CancellationToken cancellationToken)
    {
        if (!Tunables.StudyPlanAutoRepair.Value) return false;
        try
        {
            var dead = items
                .Where(i => i.Status is StudyPlanItemStatus.NotStarted or StudyPlanItemStatus.Rescheduled && links[i.Id].Dead)
                .Select(i => i.Id)
                .ToList();
            if (dead.Count > 0) await ReplaceDeadStudyPlanTasksAsync(userId, items, dead, cancellationToken);
            await QueueStudyPlanRebuildIfStaleAsync(userId, plan, items.Count, cancellationToken);
            return dead.Count > 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            db.ChangeTracker.Clear();
            logger?.LogWarning(ex, "Could not repair the study plan of learner {UserId}.", userId);
            return false;
        }
    }

    private async Task ReplaceDeadStudyPlanTasksAsync(
        string userId, IReadOnlyCollection<StudyPlanItem> items, List<string> deadIds, CancellationToken cancellationToken)
    {
        var picker = studyPlanContentPicker ?? new Planner.ContentPicker(db);
        var profession = await LearnerProfessionGuard.GetLearnerProfessionAsync(db, userId, cancellationToken);
        var taken = new HashSet<string>(items.Select(i => i.ContentId).OfType<string>(), StringComparer.OrdinalIgnoreCase);
        var tracked = await db.StudyPlanItems.Where(i => deadIds.Contains(i.Id)).ToListAsync(cancellationToken);
        foreach (var item in tracked.OrderBy(i => i.DueDate))
        {
            var slot = new Planner.StudyPlanTemplateSlot
            {
                Subtest = item.SubtestCode,
                Kind = Planner.StudyPlanSlotKinds.NextUnattemptedPaper,
                Minutes = item.DurationMinutes,
            };
            // With nothing left to give, this is the sub-test hub with no content id, so it is not repaired again.
            var content = await picker.ResolveAsync(slot, userId, profession, item.WeekIndex, taken, cancellationToken);
            var title = content.Title.Length > 200 ? content.Title[..200] : content.Title;
            var rationale = string.IsNullOrEmpty(item.Title) ? item.Rationale : item.Rationale.Replace(item.Title, title);
            item.Rationale = rationale.Length > 1024 ? rationale[..1024] : rationale;
            item.Title = title;
            item.ContentId = content.ContentId;
            item.SourceContentId = content.ContentId;
            item.ContentRoute = content.Route;
            item.DurationMinutes = content.DurationMinutes;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>At most once per cooldown, so a plan that cannot be filled never loops.</summary>
    private async Task QueueStudyPlanRebuildIfStaleAsync(string userId, StudyPlan plan, int itemCount, CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (itemCount > 0 && !(plan.PlanWindowEnd < today)) return;
        if (!await db.Goals.AsNoTracking().AnyAsync(
                g => g.UserId == userId && g.TargetExamDateSetByUser && g.TargetExamDate >= today, cancellationToken)) return;

        var jobs = await db.BackgroundJobs.AsNoTracking()
            .Where(x => x.Type == JobType.StudyPlanRegeneration && x.ResourceId == plan.Id)
            .Select(x => new { x.State, x.CreatedAt })
            .ToListAsync(cancellationToken);
        var since = DateTimeOffset.UtcNow.AddHours(-Tunables.StudyPlanRepairCooldownHours.Value);
        if (jobs.Any(j => j.State is AsyncState.Queued or AsyncState.Processing || j.CreatedAt >= since)) return;

        await LearnerWorkflowCoordinator.QueueStudyPlanRegenerationAsync(db, userId, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
    }

    private static object StudyPlanItemDto(StudyPlanItem item, string route) => new
    {
        itemId = item.Id,
        title = item.Title,
        subtest = item.SubtestCode,
        durationMinutes = item.DurationMinutes,
        rationale = item.Rationale,
        dueDate = item.DueDate,
        status = ToStudyPlanItemState(item.Status),
        section = item.Section,
        contentId = item.ContentId,
        itemType = item.ItemType,
        route,
        slotKind = item.SlotKind,
        weekIndex = item.WeekIndex,
        priorityScore = item.PriorityScore,
        linkedReviewItemId = item.LinkedReviewItemId,
        feedbackRating = item.FeedbackRating,
        completedAt = item.CompletedAt,
        actualMinutesSpent = item.ActualMinutesSpent,
        replacedById = item.ReplacedById
    };
}

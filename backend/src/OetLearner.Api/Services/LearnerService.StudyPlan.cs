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
        var locked = await LockedStudyPlanItemsAsync(userId, items, links, cancellationToken);
        if (await RepairStudyPlanAsync(userId, plan, items, links, locked, cancellationToken))
        {
            items = await db.StudyPlanItems.AsNoTracking().Where(x => x.StudyPlanId == plan.Id).OrderBy(x => x.DueDate).ToListAsync(cancellationToken);
            links = await StudyPlanLinksAsync(userId, items, cancellationToken);
            locked = await LockedStudyPlanItemsAsync(userId, items, links, cancellationToken);
        }
        // A swapped-away task is history: it was shown again with a Start button (management review 8 Dec 2026).
        // A task still locked after the repair (repair switched off, or nothing open to give) is never a mandatory task:
        // it is listed apart as an optional upgrade with the sub-test's own upgrade note.
        var visible = items.Where(i => i.ReplacedById == null && !locked.Contains(i.Id)).ToList();
        var optionalUpgrades = await StudyPlanOptionalUpgradesAsync(userId, items.Where(i => locked.Contains(i.Id)).ToList(), cancellationToken);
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
            items = visible.Select(item => StudyPlanItemDto(item, links[item.Id].Route)).ToList(),
            optionalUpgrades,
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
        var picker = StudyPlanPicker();
        var profession = await LearnerProfessionGuard.GetLearnerProfessionAsync(db, userId, cancellationToken);

        // Mode 1: candidates-only — list 3 alternatives without mutating.
        if (string.IsNullOrWhiteSpace(request.ReplacementContentId))
        {
            var candidates = await picker.ResolveAlternativesAsync(item, profession, count: 3, cancellationToken, userId);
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
        if (!await picker.MayAttemptAsync(userId, item.SubtestCode, replacement.ContentId!, cancellationToken))
        {
            throw ApiException.Validation("study_plan_replacement_unavailable", "That replacement is not available. Choose another task.");
        }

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
        IReadOnlySet<string> locked,
        CancellationToken cancellationToken)
    {
        if (!Tunables.StudyPlanAutoRepair.Value) return false;
        try
        {
            // A paper the learner's package no longer includes (or never did) is replaced like a paper that cannot open:
            // the plan's mandatory tasks are always ones the learner can do (management review 8 Dec 2026, decision 4).
            var dead = items
                .Where(i => i.Status is StudyPlanItemStatus.NotStarted or StudyPlanItemStatus.Rescheduled
                    && i.ReplacedById == null
                    && (links[i.Id].Dead || locked.Contains(i.Id)))
                .Select(i => i.Id)
                .ToList();
            if (dead.Count > 0) await ReplaceDeadStudyPlanTasksAsync(userId, plan, items, dead, cancellationToken);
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
        string userId, StudyPlan plan, IReadOnlyCollection<StudyPlanItem> items, List<string> deadIds, CancellationToken cancellationToken)
    {
        var picker = StudyPlanPicker();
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

        // A task the learner moved, swapped in or added with Sami had to change: say so (management review 8 Dec 2026,
        // Study Plan decision 3). Tasks the plan chose itself change silently, as before.
        var learnerTasks = tracked.Count(i => i.IsLearnerPlaced());
        if (learnerTasks > 0)
        {
            try
            {
                await notifications.CreateForLearnerAsync(
                    NotificationEventKey.LearnerStudyPlanRegenerated,
                    userId,
                    "study_plan",
                    plan.Id,
                    $"repair-{DateTimeOffset.UtcNow:yyyyMMddHHmm}",
                    new Dictionary<string, object?>
                    {
                        ["message"] = learnerTasks == 1
                            ? "One task you chose in your study plan can no longer be opened with your current access, so it was replaced with another task."
                            : $"{learnerTasks} tasks you chose in your study plan can no longer be opened with your current access, so they were replaced with other tasks.",
                        ["trigger"] = "repair",
                    },
                    cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogWarning(ex, "Could not tell learner {UserId} that {Count} chosen plan tasks were replaced.", userId, learnerTasks);
            }
        }
    }

    private Planner.ContentPicker StudyPlanPicker()
        => studyPlanContentPicker ?? new Planner.ContentPicker(db, serviceProvider?.GetService(typeof(IContentEntitlementService)) as IContentEntitlementService);

    /// <summary>
    /// Open Reading and Listening paper tasks the learner may not attempt now (same rule as the paper lists' lock badge).
    /// Computed on every read, never stored: a package bought or expired changes the answer at once.
    /// </summary>
    private async Task<IReadOnlySet<string>> LockedStudyPlanItemsAsync(
        string userId, IReadOnlyCollection<StudyPlanItem> items, IReadOnlyDictionary<string, Planner.StudyPlanLink> links,
        CancellationToken cancellationToken)
    {
        var lockedIds = new HashSet<string>(StringComparer.Ordinal);
        var picker = StudyPlanPicker();
        foreach (var item in items.Where(i => i.Status is StudyPlanItemStatus.NotStarted or StudyPlanItemStatus.Rescheduled && i.ReplacedById == null))
        {
            var match = StudyPlanPaperLink.Match(links[item.Id].Route.Split('?', '#')[0]);
            if (!match.Success) continue;
            var subtest = match.Groups[1].Value;
            var paperId = Uri.UnescapeDataString(match.Groups[2].Value);
            // Only a real refusal locks (and so replaces) a task: a frozen package or a failed check leaves it as it is.
            if (await picker.PaperAccessAsync(userId, subtest, paperId, cancellationToken) == Planner.PaperAccess.Denied) lockedIds.Add(item.Id);
        }

        return lockedIds;
    }

    private static readonly Regex StudyPlanPaperLink = new(@"^/(reading|listening)/paper/([^/]+)$", RegexOptions.Compiled);

    /// <summary>
    /// Optional upgrades, shown apart from the plan and never as a task: for Reading and Listening, a note when the learner's
    /// own profession has papers their current access does not include, plus any task still locked after the repair.
    /// The first paper that answers settles a sub-test: a tier or sub-test grant opens them all, a refusal means some are locked.
    /// </summary>
    private async Task<List<object>> StudyPlanOptionalUpgradesAsync(
        string userId, IReadOnlyCollection<StudyPlanItem> lockedItems, CancellationToken cancellationToken)
    {
        var upgrades = new List<object>();
        var entitlements = serviceProvider?.GetService(typeof(IContentEntitlementService)) as IContentEntitlementService;
        if (entitlements is null) return upgrades;
        try
        {
            var profession = await LearnerProfessionGuard.GetLearnerProfessionAsync(db, userId, cancellationToken);
            foreach (var subtest in new[] { "reading", "listening" })
            {
                var papers = await Planner.StudyPlanRoutes.OpenablePapers(db, profession)
                    .Where(p => p.SubtestCode == subtest)
                    .OrderByDescending(p => p.Priority).ThenBy(p => p.CreatedAt).ThenBy(p => p.Id)
                    .Select(p => new ContentPaper { Id = p.Id, SubtestCode = p.SubtestCode, TagsCsv = p.TagsCsv })
                    .ToListAsync(cancellationToken);
                var someLocked = false;
                foreach (var paper in papers)
                {
                    var access = await entitlements.AllowAccessAsync(userId, paper, cancellationToken);
                    if (!ContentEntitlementService.MayAttempt(access)) { someLocked = true; break; }
                    // Free papers and single-paper grants (a paper grant, a paid mock or a free practice attempt already in
                    // flight) say nothing about the rest; anything else opens the whole sub-test.
                    if (access.Reason is not ("free_paper" or "plan_grants_paper" or "mock_attempt_grants" or "free_practice_attempt")) break;
                }

                if (!someLocked) continue;
                var label = subtest == "reading" ? "Reading" : "Listening";
                upgrades.Add(new
                {
                    subtest,
                    kind = "subtest",
                    title = $"More {label} papers",
                    description = $"Your current access does not include every {label} paper. Adding a package is optional: your plan only uses papers you can open now.",
                    route = "/subscriptions",
                });
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Could not work out optional study plan upgrades for learner {UserId}.", userId);
        }

        foreach (var item in lockedItems.Where(i => i.ReplacedById == null))
        {
            upgrades.Add(new
            {
                subtest = item.SubtestCode,
                kind = "task",
                title = item.Title,
                description = "This paper comes with a package. It is optional and not part of your plan until you can open it.",
                route = "/subscriptions",
            });
        }

        return upgrades;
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

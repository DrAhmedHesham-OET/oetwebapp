using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Content;

namespace OetLearner.Api.Services.Planner;

public sealed record ResolvedSlotContent(
    string? ContentId,
    string Title,
    string Route,
    int DurationMinutes);

/// <summary>
/// Resolves a template slot into concrete content for a learner, picking unattempted material the learner's pages can
/// actually open: Reading and Listening from <c>ContentPapers</c>, Speaking from <c>RolePlayCards</c>, Writing from the
/// task library. Falls back gracefully when no candidate exists (returns a hub prompt rather than failing the plan).
/// A Reading or Listening paper is planned only when the learner may attempt it (<see cref="ContentEntitlementService.MayAttempt"/>,
/// the same rule as the paper lists): a locked paper is never a mandatory task (management review 8 Dec 2026, Study Plan
/// decision 4). Without the entitlement service (tests, tools that build it by hand) every openable paper counts.
/// </summary>
public class ContentPicker(LearnerDbContext db, IContentEntitlementService? entitlements = null)
{
    // A plan asks for the same lists in every slot, so they are read once per instance (one request or job).
    private readonly Dictionary<(string Subtest, string? Profession), List<Candidate>> candidateCache = new();
    private readonly Dictionary<(string UserId, string Subtest), HashSet<string>> attemptedCache = new();
    private readonly Dictionary<(string UserId, string PaperId), PaperAccess> accessCache = new();
    // A tier, sub-test or package grant opens every paper of the sub-test, so one answer settles the rest (fewer queries).
    private readonly HashSet<(string UserId, string Subtest)> openSubtests = new();

    /// <summary><paramref name="AltId"/> is the second id the same content is known by (a role card's ContentItem).</summary>
    private sealed record Candidate(string Id, string? AltId, string Title, string Route, int Minutes, IReadOnlyList<string> Tags)
    {
        public bool IsIn(ICollection<string> ids) => ids.Contains(Id) || (AltId is not null && ids.Contains(AltId));
    }

    public async Task<ResolvedSlotContent> ResolveAsync(
        StudyPlanTemplateSlot slot,
        string userId,
        string? professionId,
        int weekIndex,
        ISet<string> alreadyPicked,
        CancellationToken cancellationToken)
    {
        return slot.Kind switch
        {
            StudyPlanSlotKinds.CustomContent
                => await ResolveCustomContentAsync(slot, userId, professionId, alreadyPicked, cancellationToken),
            StudyPlanSlotKinds.NextUnattemptedPaper
                => await ResolveUnattemptedAsync(slot, $"Next {slot.Subtest} paper", userId, professionId, alreadyPicked, cancellationToken),
            StudyPlanSlotKinds.DrillByTag
                => await ResolveUnattemptedAsync(slot, $"{slot.Subtest} drill", userId, professionId, alreadyPicked, cancellationToken),
            StudyPlanSlotKinds.WeakSkillFocus
                => await ResolveUnattemptedAsync(slot, $"{slot.Subtest} focus practice", userId, professionId, alreadyPicked, cancellationToken),
            StudyPlanSlotKinds.FullMock or StudyPlanSlotKinds.MiniMock
                => Fallback(slot, $"{(slot.Kind == StudyPlanSlotKinds.FullMock ? "Full" : "Mini")} mock — {slot.Subtest}", StudyPlanRoutes.Mock(slot.Subtest)),
            StudyPlanSlotKinds.ExpertReviewSubmission
                => Fallback(slot,
                    slot.Subtest is StudyPlanSubtestCodes.Writing or StudyPlanSubtestCodes.Speaking
                        ? $"Submit a {slot.Subtest} attempt for expert review"
                        : $"Review your latest {slot.Subtest} answers",
                    StudyPlanRoutes.ExpertReview(slot.Subtest)),
            StudyPlanSlotKinds.SpacedRepReview
                => Fallback(slot, "Spaced-repetition review", StudyPlanRoutes.Recalls),
            StudyPlanSlotKinds.VocabularyFlashcards
                => Fallback(slot, "Vocabulary flashcards", StudyPlanRoutes.RecallWords),
            StudyPlanSlotKinds.PronunciationDrill
                => Fallback(slot, "Pronunciation drill", StudyPlanRoutes.Pronunciation),
            _ => Fallback(slot, $"{slot.Subtest} task", StudyPlanRoutes.Hub(slot.Subtest))
        };
    }

    public async Task<IReadOnlyList<ResolvedSlotContent>> ResolveAlternativesAsync(
        StudyPlanItem original,
        string? professionId,
        int count,
        CancellationToken cancellationToken,
        string? userId = null)
    {
        // Never offer what the plan already holds.
        var planned = await db.StudyPlanItems.AsNoTracking()
            .Where(i => i.StudyPlanId == original.StudyPlanId && i.ReplacedById == null)
            .Select(i => new { i.ContentId, i.SourceContentId })
            .ToListAsync(cancellationToken);
        var taken = planned
            .SelectMany(i => new[] { i.ContentId, i.SourceContentId })
            .Append(original.ContentId)
            .Append(original.SourceContentId)
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var open = new List<Candidate>();
        foreach (var c in (await CandidatesAsync(original.SubtestCode, professionId, cancellationToken)).Where(c => !c.IsIn(taken)))
        {
            // A swap offers only what the learner can open.
            if (userId is null || await MayAttemptAsync(userId, original.SubtestCode, c.Id, cancellationToken)) open.Add(c);
        }
        var similar = open
            .Where(c => c.Minutes >= Math.Max(5, original.DurationMinutes - 10) && c.Minutes <= original.DurationMinutes + 15)
            .ToList();

        // A full paper is rarely the length of a short slot: offer it rather than nothing.
        return (similar.Count > 0 ? similar : open)
            .Take(count)
            .Select(c => ToContent(c, original.DurationMinutes))
            .ToList();
    }

    /// <summary>Everything of one sub-test the learner's pages can open.</summary>
    public async Task<IReadOnlyList<ResolvedSlotContent>> OpenContentAsync(string subtest, string? professionId, CancellationToken cancellationToken)
        => (await CandidatesAsync(subtest, professionId, cancellationToken)).Select(c => ToContent(c, 0)).ToList();

    /// <summary>The learner's chosen swap, or null when their pages could not open it.</summary>
    public async Task<ResolvedSlotContent?> ResolveReplacementAsync(
        string contentId,
        string subtest,
        string? professionId,
        int fallbackMinutes,
        CancellationToken cancellationToken)
    {
        var match = (await CandidatesAsync(subtest, professionId, cancellationToken))
            .FirstOrDefault(c => c.Id == contentId || c.AltId == contentId);
        return match is null ? null : ToContent(match, fallbackMinutes);
    }

    private async Task<ResolvedSlotContent> ResolveCustomContentAsync(
        StudyPlanTemplateSlot slot,
        string userId,
        string? professionId,
        ISet<string> alreadyPicked,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(slot.ContentId))
        {
            // The slot's own sub-test first; an author may also have pinned content from another one.
            foreach (var subtest in new[]
                     {
                         slot.Subtest, StudyPlanSubtestCodes.Reading, StudyPlanSubtestCodes.Listening,
                         StudyPlanSubtestCodes.Speaking, StudyPlanSubtestCodes.Writing,
                     }.Distinct())
            {
                var match = await ResolveReplacementAsync(slot.ContentId, subtest, professionId, slot.Minutes, cancellationToken);
                if (match is null) continue;
                // A pinned paper this learner's package does not include is not a mandatory task: the hub prompt stands in.
                if (!await MayAttemptAsync(userId, subtest, match.ContentId!, cancellationToken)) break;
                alreadyPicked.Add(match.ContentId!);
                return match;
            }
        }

        return Fallback(slot, "Coach-recommended task", StudyPlanRoutes.Hub(slot.Subtest));
    }

    private async Task<ResolvedSlotContent> ResolveUnattemptedAsync(
        StudyPlanTemplateSlot slot,
        string fallbackTitle,
        string userId,
        string? professionId,
        ISet<string> alreadyPicked,
        CancellationToken cancellationToken)
    {
        var attempted = await AttemptedIdsAsync(userId, slot.Subtest, cancellationToken);
        var open = (await CandidatesAsync(slot.Subtest, professionId, cancellationToken))
            .Where(c => !c.IsIn(attempted) && !c.IsIn(alreadyPicked))
            .ToList();

        if (slot.Kind == StudyPlanSlotKinds.DrillByTag && slot.Tags is { Count: > 0 })
        {
            var tagged = open
                .Where(c => c.Tags.Any(tag => slot.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase)))
                .ToList();
            // Writing links to the library, so an untagged task title would promise the wrong drill. Elsewhere a real
            // paper or card beats an empty prompt.
            if (tagged.Count > 0 || slot.Subtest == StudyPlanSubtestCodes.Writing) open = tagged;
        }

        Candidate? pick = null;
        foreach (var c in open)
        {
            if (!await MayAttemptAsync(userId, slot.Subtest, c.Id, cancellationToken)) continue;
            pick = c;
            break;
        }
        if (pick is null)
        {
            return Fallback(slot, fallbackTitle, StudyPlanRoutes.Hub(slot.Subtest));
        }

        alreadyPicked.Add(pick.Id);
        return ToContent(pick, slot.Minutes);
    }

    /// <summary>
    /// True when the learner may try to start this Reading or Listening paper (paid access, a free sample, a free practice
    /// attempt or the campaign's own limit answer: the paper lists' lock-badge rule). Other sub-tests are not gated here.
    /// A failed check counts as locked, so a plan never promises a paper it could not verify.
    /// </summary>
    public async Task<bool> MayAttemptAsync(string userId, string subtest, string paperId, CancellationToken ct)
        => await PaperAccessAsync(userId, subtest, paperId, ct) == PaperAccess.Open;

    /// <summary>
    /// The plan's view of one paper. <see cref="PaperAccess.Denied"/> only for a real access refusal (no package, expired, the plan
    /// does not include it): such a task is hidden and replaced. A frozen subscription or a check that failed is
    /// <see cref="PaperAccess.Unknown"/>: never picked for a new task, but an existing task is left as it is, so it comes back
    /// unchanged when the freeze ends or the error clears. An id with no ContentPaper row (an old Listening ContentItem the route
    /// rules still open) is not gated here.
    /// </summary>
    public async Task<PaperAccess> PaperAccessAsync(string userId, string subtest, string paperId, CancellationToken ct)
    {
        if (entitlements is null) return PaperAccess.Open;
        if (subtest is not (StudyPlanSubtestCodes.Reading or StudyPlanSubtestCodes.Listening)) return PaperAccess.Open;
        if (accessCache.TryGetValue((userId, paperId), out var known)) return known;
        if (openSubtests.Contains((userId, subtest))) return PaperAccess.Open;

        PaperAccess state;
        try
        {
            var paper = await db.ContentPapers.AsNoTracking()
                .Where(p => p.Id == paperId)
                .Select(p => new ContentPaper { Id = p.Id, SubtestCode = p.SubtestCode, TagsCsv = p.TagsCsv })
                .FirstOrDefaultAsync(ct);
            if (paper is null)
            {
                state = PaperAccess.Open;
            }
            else
            {
                var access = await entitlements.AllowAccessAsync(userId, paper, ct);
                state = ContentEntitlementService.MayAttempt(access) ? PaperAccess.Open
                    : access.Reason is "subscription_frozen" ? PaperAccess.Unknown
                    : PaperAccess.Denied;
                if (access.Reason is "plan_grants_tier" or "plan_grants_subtest" or "ai_package_grants_subtest") openSubtests.Add((userId, subtest));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            state = PaperAccess.Unknown;
        }

        return accessCache[(userId, paperId)] = state;
    }

    private async Task<List<Candidate>> CandidatesAsync(string subtest, string? professionId, CancellationToken ct)
    {
        if (!candidateCache.TryGetValue((subtest, professionId), out var candidates))
        {
            candidateCache[(subtest, professionId)] = candidates = await LoadCandidatesAsync(subtest, professionId, ct);
        }

        return candidates;
    }

    private async Task<List<Candidate>> LoadCandidatesAsync(string subtest, string? professionId, CancellationToken ct)
    {
        switch (subtest)
        {
            case StudyPlanSubtestCodes.Reading or StudyPlanSubtestCodes.Listening:
                var papers = await StudyPlanRoutes.OpenablePapers(db, professionId)
                    .Where(p => p.SubtestCode == subtest)
                    .OrderByDescending(p => p.Priority)
                    .ThenBy(p => p.CreatedAt)
                    .ThenBy(p => p.Id)
                    .Select(p => new { p.Id, p.Title, p.EstimatedDurationMinutes, p.TagsCsv })
                    .ToListAsync(ct);
                return papers
                    .Select(p => new Candidate(p.Id, null, p.Title, StudyPlanRoutes.ContentPage(subtest, p.Id), p.EstimatedDurationMinutes,
                        (p.TagsCsv ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
                    .ToList();

            case StudyPlanSubtestCodes.Speaking:
                return (await StudyPlanRoutes.OpenableRoleCardsAsync(db, professionId, ct))
                    .Select(c => new Candidate(c.Id, c.ContentItemId, c.Title, StudyPlanRoutes.ContentPage(subtest, c.Id), c.Minutes,
                        [c.PrimaryCategory, .. StudyPlanTemplateSelector.ParseTags(c.SecondaryTagsJson)]))
                    .ToList();

            case StudyPlanSubtestCodes.Writing:
                var query = db.ContentItems.AsNoTracking()
                    .Where(c => c.SubtestCode == subtest && c.Status == ContentStatus.Published);
                if (!string.IsNullOrWhiteSpace(professionId))
                {
                    query = query.Where(c => c.ProfessionId == null || c.ProfessionId == professionId);
                }

                var tasks = await query
                    .OrderBy(c => c.DifficultyRating)
                    .ThenBy(c => c.CreatedAt)
                    .Select(c => new { c.Id, c.Title, c.EstimatedDurationMinutes, c.ScenarioType })
                    .ToListAsync(ct);
                return tasks
                    .Select(c => new Candidate(c.Id, null, c.Title, StudyPlanRoutes.Hub(subtest), c.EstimatedDurationMinutes,
                        c.ScenarioType is null ? Array.Empty<string>() : new[] { c.ScenarioType }))
                    .ToList();

            default:
                return [];
        }
    }

    private async Task<HashSet<string>> AttemptedIdsAsync(string userId, string subtest, CancellationToken ct)
    {
        if (attemptedCache.TryGetValue((userId, subtest), out var cached)) return cached;

        var ids = await db.Attempts.AsNoTracking()
            .Where(a => a.UserId == userId && a.SubtestCode == subtest)
            .Select(a => a.ContentId)
            .Distinct()
            .ToListAsync(ct);

        // Papers and role cards are attempted in their own tables.
        ids.AddRange(subtest switch
        {
            StudyPlanSubtestCodes.Reading => await db.ReadingAttempts.AsNoTracking()
                .Where(a => a.UserId == userId).Select(a => a.PaperId).Distinct().ToListAsync(ct),
            StudyPlanSubtestCodes.Listening => await db.ListeningAttempts.AsNoTracking()
                .Where(a => a.UserId == userId).Select(a => a.PaperId).Distinct().ToListAsync(ct),
            StudyPlanSubtestCodes.Speaking => await db.SpeakingSessions.AsNoTracking()
                .Where(a => a.UserId == userId).Select(a => a.RolePlayCardId).Distinct().ToListAsync(ct),
            _ => new List<string>(),
        });

        return attemptedCache[(userId, subtest)] = new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase);
    }

    private static ResolvedSlotContent ToContent(Candidate c, int fallbackMinutes)
        => new(c.Id, c.Title, c.Route, c.Minutes <= 0 ? fallbackMinutes : c.Minutes);

    private static ResolvedSlotContent Fallback(StudyPlanTemplateSlot slot, string title, string route)
        => new(null, title, route, slot.Minutes);
}

/// <summary>The study plan's view of one Reading or Listening paper (see <see cref="ContentPicker.PaperAccessAsync"/>).</summary>
public enum PaperAccess
{
    Open,
    Denied,
    Unknown,
}

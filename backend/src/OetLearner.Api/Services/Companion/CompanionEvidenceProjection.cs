using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Companion;

public sealed record CompanionEvidenceScore(
    string Kind,
    string Subtest,
    string Content,
    DateTimeOffset RecordedAt);

public sealed record CompanionEvidenceWeakness(
    string Category,
    string Subtest,
    string Pattern,
    int EvidenceCount,
    int MasteryScore);

/// <param name="RecommendedFocus">
/// The learner's own evidenced weaknesses' sub-tests, deduplicated — the focus a
/// tutor brief or handoff summary can state WITHOUT inventing anything (it is the
/// learner's measured error record, not an assessment of their ability).
/// </param>
/// <param name="Adherence">
/// F-108 — the last 7 days' plan adherence from the active plan's items. Null when
/// the learner has no active plan: "no plan" is missing data, not a zero.
/// </param>
/// <param name="OpenQuestions">
/// F-108 — the learner's unresolved asks (open or claimed handoffs), oldest
/// issue first, so a tutor brief opens with what is already waiting.
/// </param>
public sealed record CompanionEvidenceSummary(
    IReadOnlyList<CompanionEvidenceScore> Scores,
    IReadOnlyList<CompanionEvidenceWeakness> Weaknesses,
    IReadOnlyList<string> RecommendedFocus,
    CompanionAdherence? Adherence,
    IReadOnlyList<CompanionOpenQuestion> OpenQuestions);

public sealed record CompanionAdherence(
    int WindowDays,
    int ItemsDue,
    int ItemsCompleted,
    /// <summary>F-108 remainder — a longer view for trend, not just the week.</summary>
    int HistoryWindowDays,
    int HistoryItemsDue,
    int HistoryItemsCompleted);

public sealed record CompanionOpenQuestion(
    string HandoffId,
    string Route,
    string Status,
    string IssueSnippet,
    DateTimeOffset OpenedAt);

public interface ICompanionEvidenceProjection
{
    /// <summary>
    /// F-108 (completion plan P07): the ONE evidence projection behind both the
    /// tutor handoff summary and the tutor pre-session brief — score trend,
    /// evidenced errors, recommended focus, plan adherence and open questions —
    /// so the two surfaces can never disagree about what the learner's record says.
    /// </summary>
    Task<CompanionEvidenceSummary> BuildAsync(string userId, CancellationToken ct);
}

public sealed class CompanionEvidenceProjection(
    LearnerDbContext db,
    ICompanionMemoryService memory,
    IErrorDnaService errorDna,
    TimeProvider clock) : ICompanionEvidenceProjection
{
    public async Task<CompanionEvidenceSummary> BuildAsync(string userId, CancellationToken ct)
    {
        var entries = await memory.GetCurrentAsync(userId, CompanionMemoryLayers.Learning, ct);
        var scores = entries
            .Where(m => m.ConfirmedAt != null)
            .Where(m => m.Kind is "score" or "official_result" or "test_date" || m.Subtest != "general")
            .OrderByDescending(m => m.RecordedAt)
            .Take(8)
            .Select(m => new CompanionEvidenceScore(m.Kind, m.Subtest, m.Content, m.RecordedAt))
            .ToList();

        var weaknesses = await errorDna.TopWeaknessesAsync(userId, 5, ct);
        var weaknessRows = weaknesses
            .Select(w => new CompanionEvidenceWeakness(w.Category, w.Subtest, w.Pattern, w.EvidenceCount, w.MasteryScore))
            .ToList();

        // Recommended focus = the sub-tests the learner's own evidence keeps
        // surfacing, most-evidenced first. "general" is not a sub-test.
        var focus = weaknessRows
            .Where(w => !string.Equals(w.Subtest, "general", StringComparison.OrdinalIgnoreCase))
            .GroupBy(w => w.Subtest, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Sum(w => w.EvidenceCount))
            .Select(g => g.Key.ToLowerInvariant())
            .Distinct()
            .Take(3)
            .ToList();

        // F-108 — adherence: the ACTIVE plan's items due in the last 7 days and how
        // many completed. A learner with no active plan has null adherence — that
        // is missing data to state, never a zero to read as failure.
        var today = clock.GetUtcNow().Date;
        var windowStart = today.AddDays(-7);
        var activePlan = await db.StudyPlans.AsNoTracking()
            .Where(p => p.UserId == userId && p.IsActive)
            .OrderByDescending(p => p.GeneratedAt)
            .Select(p => p.Id)
            .FirstOrDefaultAsync(ct);
        CompanionAdherence? adherence = null;
        if (activePlan is not null)
        {
            var historyStart = today.AddDays(-27);
            var itemStates = await db.StudyPlanItems.AsNoTracking()
                .Where(i => i.StudyPlanId == activePlan
                            && i.DueDate >= DateOnly.FromDateTime(historyStart)
                            && i.DueDate <= DateOnly.FromDateTime(today))
                .Select(i => new { i.DueDate, i.Status })
                .ToListAsync(ct);
            // Week = the last 7 days; history = the last 28. One query, two windows.
            var weekItems = itemStates.Where(i => i.DueDate >= DateOnly.FromDateTime(windowStart)).ToList();
            adherence = new CompanionAdherence(
                7,
                weekItems.Count,
                weekItems.Count(i => i.Status == StudyPlanItemStatus.Completed),
                28,
                itemStates.Count,
                itemStates.Count(i => i.Status == StudyPlanItemStatus.Completed));
        }

        // F-108 — open questions: the learner's own unresolved handoffs. Real asks
        // with a reference, not a sentiment read from chat. (The snippet is
        // truncated in memory: a range indexer cannot sit inside a translated
        // expression tree.)
        var openHandoffRows = await db.CompanionHandoffs.AsNoTracking()
            .Where(h => h.UserId == userId && h.Status != "resolved")
            .OrderBy(h => h.CreatedAt)
            .Take(5)
            .Select(h => new { h.Id, h.Route, h.Status, h.Issue, h.CreatedAt })
            .ToListAsync(ct);
        var openQuestions = openHandoffRows
            .Select(h => new CompanionOpenQuestion(
                h.Id,
                h.Route,
                h.Status,
                h.Issue.Length > 160 ? h.Issue[..160] : h.Issue,
                h.CreatedAt))
            .ToList();

        return new CompanionEvidenceSummary(scores, weaknessRows, focus, adherence, openQuestions);
    }
}

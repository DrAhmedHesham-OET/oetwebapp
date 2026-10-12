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
public sealed record CompanionEvidenceSummary(
    IReadOnlyList<CompanionEvidenceScore> Scores,
    IReadOnlyList<CompanionEvidenceWeakness> Weaknesses,
    IReadOnlyList<string> RecommendedFocus);

public interface ICompanionEvidenceProjection
{
    /// <summary>
    /// F-108 (completion plan P07): the ONE evidence projection behind both the
    /// tutor handoff summary and the tutor pre-session brief — score trend,
    /// evidenced errors and recommended focus, so the two surfaces can never
    /// disagree about what the learner's record says.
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

        return new CompanionEvidenceSummary(scores, weaknessRows, focus);
    }
}

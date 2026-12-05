using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

public sealed record AiccWrRevalidationRow(
    string ModelAnswerId, string ScenarioId, string Title, string Profession, string LetterType, string Status, bool CandidateVisible,
    int? StoredBodyWordCount, int LegacyBodyWords, int ConventionBodyWords, int DifferenceFromLegacy, string Flag, DateTimeOffset? ValidatedAt, string? ValidatorVersion);

public sealed record AiccWrRevalidationReport(
    DateTimeOffset RanAt, string Convention, int Min, int Max, string Scope, int Total, int WithinBand, int BelowBand, int AboveBand, int NoText,
    int DifferentFromStored, bool Truncated, int Skip, int Take, IReadOnlyList<AiccWrRevalidationRow> Rows, string Note);

/// <summary>The read-only revalidation REPORT of the existing Model Answer tables (owner decision, 13 Nov 2026): every existing answer is re-counted
/// by the platform word-count convention (letter body only, whitespace tokens, the rule candidate grading uses) and flagged when it falls outside the
/// 180 to 200 band. It reads <c>WritingTaskModelAnswers</c> with no tracking and writes nothing: no stored count, validation flag, status, visibility
/// or sign-off is changed, and no answer is invalidated. Nothing in it calls the existing Model Answer service or validator.</summary>
public interface IAiccWrRevalidationService
{
    Task<AiccWrRevalidationReport> ReportAsync(string? scope, string? profession, string? flag, int skip, int take, CancellationToken ct);
}

public sealed class AiccWrRevalidationService(LearnerDbContext db) : IAiccWrRevalidationService
{
    public async Task<AiccWrRevalidationReport> ReportAsync(string? scope, string? profession, string? flag, int skip, int take, CancellationToken ct)
    {
        var approvedOnly = !string.Equals(scope, "all", StringComparison.OrdinalIgnoreCase);
        var cap = Tunables.AiccWrRevalidateMaxRows.Value;
        var query = db.WritingTaskModelAnswers.AsNoTracking().AsQueryable();
        if (approvedOnly) query = query.Where(a => a.IsCandidateVisible && a.Status == WritingAssessmentModelAnswerStatus.Ready);

        var found = await query.OrderBy(a => a.ScenarioId)
            .Select(a => new { a.Id, a.ScenarioId, a.Status, a.IsCandidateVisible, a.ModelAnswerText, a.BodyWordCount, a.ValidatedAt, a.ValidatorVersion })
            .Take(cap + 1).ToListAsync(ct);
        var truncated = found.Count > cap;
        if (truncated) found = found.Take(cap).ToList();

        var scenarioIds = found.Select(f => f.ScenarioId).Distinct().ToList();
        var scenarios = await db.WritingScenarios.AsNoTracking().Where(s => scenarioIds.Contains(s.Id))
            .Select(s => new { s.Id, s.Title, s.Profession, s.LetterType }).ToDictionaryAsync(s => s.Id, ct);

        var min = Tunables.AiccWrWordMin.Value;
        var max = Tunables.AiccWrWordMax.Value;
        var rows = new List<AiccWrRevalidationRow>();
        foreach (var f in found)
        {
            scenarios.TryGetValue(f.ScenarioId, out var s);
            var convention = AiccWrWordCount.BodyWordsOfLetterText(f.ModelAnswerText);
            var legacy = AiccWrWordCount.LegacyBodyWords(f.ModelAnswerText);
            var rowFlag = string.IsNullOrWhiteSpace(f.ModelAnswerText) ? "no_text" : convention < min ? "below_band" : convention > max ? "above_band" : "ok";
            rows.Add(new AiccWrRevalidationRow(
                f.Id.ToString(), f.ScenarioId.ToString(), s?.Title ?? "(task not found)", s?.Profession ?? "", s?.LetterType ?? "", f.Status.ToString(),
                f.IsCandidateVisible, f.BodyWordCount, legacy, convention, convention - legacy, rowFlag, f.ValidatedAt, f.ValidatorVersion));
        }

        IEnumerable<AiccWrRevalidationRow> filtered = rows;
        if (!string.IsNullOrWhiteSpace(profession))
            filtered = filtered.Where(r => string.Equals(r.Profession, profession.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(flag))
            filtered = filtered.Where(r => string.Equals(r.Flag, flag.Trim(), StringComparison.OrdinalIgnoreCase));
        var all = filtered.ToList();

        var take2 = Math.Clamp(take, 1, 200);
        var skip2 = Math.Max(0, skip);
        return new AiccWrRevalidationReport(
            DateTimeOffset.UtcNow, AiccWrWordCount.ConventionText, min, max, approvedOnly ? "approved" : "all", all.Count,
            all.Count(r => r.Flag == "ok"), all.Count(r => r.Flag == "below_band"), all.Count(r => r.Flag == "above_band"), all.Count(r => r.Flag == "no_text"),
            all.Count(r => r.StoredBodyWordCount is { } stored && stored != r.ConventionBodyWords), truncated, skip2, take2,
            all.Skip(skip2).Take(take2).ToList(),
            "Read-only. No answer was changed, re-validated or invalidated: stored counts, validation flags, statuses and sign-offs are exactly as they were. "
            + "The count shown is the canonical counter of the Model Answer publish gate (W-08, 5 Dec 2026); the whitespace count beside it splits only on spaces, "
            + "so a value such as 37.8 or mg/dL counts once there and twice here, and the two can differ by a word or two.");
    }
}

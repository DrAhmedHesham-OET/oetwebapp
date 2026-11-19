using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Speaking;

/// <summary>POST body of an admin re-grade: why it is being done (kept in the audit record).</summary>
public sealed record SpeakingReassessmentRequest(string? Reason);

/// <summary>One finished classic card grade an admin may re-grade, with how many of its stored weaknesses and drills claim one of the
/// reported false findings (a first-visit introduction after an examination, valid empathy called robotic, ...).</summary>
public sealed record SpeakingReassessmentCandidate(
    string SessionId,
    string AssessmentId,
    string GraderVersion,
    DateTimeOffset GeneratedAt,
    int ReportedScore,
    int UnsupportedClaims,
    bool Reassessed,
    bool Current);

public sealed record SpeakingReassessmentResult(
    string SessionId, bool Ok, string? NewAssessmentId, int? PreviousScore, int? NewScore, string? Message);

/// <summary>An admin re-grade in progress: who, why, which grade it follows and the audio verdict that grade stored.</summary>
internal sealed record SpeakingReassessment(
    string AdminId, string AdminName, string Reason, string PreviousAssessmentId, string? PreviousGraderVersion, SpeakingAudioEvidence? StoredAudio);

/// <summary>
/// Admin-controlled re-grade of old Speaking attempts (owner handover 19 Nov 2026, "Required developer evidence package"): opt-in per
/// session, never silent, never charged. It grades the SAME transcript and the SAME stored audio verdict with the current prompt and adds
/// a NEW assessment row stamped "reassessed"; the old row and its report stay untouched, and the learner then sees the new one as the
/// latest, with a clear "reassessed" label. Single-card classic grades only: a Full Mock combined grade and a Simulation v1.1 grade have
/// their own assessors and are not re-graded here.
/// </summary>
public sealed partial class SpeakingAiAssessmentService
{
    private const string ClassicTemplatePrefix = "speaking.score.";
    private const string CombinedTemplateSuffix = "-combined";

    /// <summary>The newest classic card grade of each recent session, the ones with the most unsupported claims first.</summary>
    public async Task<IReadOnlyList<SpeakingReassessmentCandidate>> ListReassessmentCandidatesAsync(int take, CancellationToken ct)
    {
        take = Math.Clamp(take, 1, 200);
        var recent = await db.SpeakingAiAssessments.AsNoTracking()
            .Where(a => a.PromptTemplateId.StartsWith(ClassicTemplatePrefix) && !a.PromptTemplateId.EndsWith(CombinedTemplateSuffix))
            .OrderByDescending(a => a.GeneratedAt)
            .Take(take * 3)
            .ToListAsync(ct);
        var latest = recent
            .GroupBy(a => a.SpeakingSessionId)
            .Select(g => g.OrderByDescending(a => a.GeneratedAt).First())
            .Take(take)
            .ToList();
        if (latest.Count == 0) return [];

        var sessionIds = latest.Select(a => a.SpeakingSessionId).ToList();
        var cardIdBySession = await db.SpeakingSessions.AsNoTracking()
            .Where(s => sessionIds.Contains(s.Id))
            .Select(s => new { s.Id, s.RolePlayCardId })
            .ToDictionaryAsync(s => s.Id, s => s.RolePlayCardId, ct);
        var cardIds = cardIdBySession.Values.Distinct().ToList();
        var cards = await db.RolePlayCards.AsNoTracking()
            .Where(c => cardIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, ct);

        var candidates = new List<SpeakingReassessmentCandidate>(latest.Count);
        foreach (var row in latest)
        {
            var claims = 0;
            if (cardIdBySession.TryGetValue(row.SpeakingSessionId, out var cardId)
                && cards.TryGetValue(cardId, out var card)
                && ReadStoredReport(row.PerCriterionRationalesJson) is { } report)
            {
                var scenarios = new[] { SpeakingScenarioContext.Derive(card) };
                claims = report.PriorityWeaknesses.Count(i => SpeakingFeedbackGuard.IsInvalidClaim($"{i.Text} {i.Action}", scenarios))
                    + report.Drills.Count(d => SpeakingFeedbackGuard.IsInvalidClaim($"{d.Title} {d.WeakPoint} {d.Practise}", scenarios));
            }

            candidates.Add(new SpeakingReassessmentCandidate(
                row.SpeakingSessionId,
                row.Id,
                row.GraderVersion ?? row.PromptTemplateId,
                row.GeneratedAt,
                OetScoring.OetReportedScaledScore(row.EstimatedScaledScore),
                claims,
                ReadReassessedAt(row.PerCriterionRationalesJson) is not null,
                string.Equals(row.PromptTemplateId, PromptTemplateId, StringComparison.Ordinal)));
        }

        return candidates
            .OrderByDescending(c => c.UnsupportedClaims)
            .ThenByDescending(c => c.GeneratedAt)
            .ToList();
    }

    /// <summary>
    /// Re-grades one session with the current prompt and adds the new assessment as the latest. Returns a failed result (never throws) when
    /// the session has nothing to reassess; nothing is changed in that case. The candidate is not charged and the old report is kept.
    /// </summary>
    public async Task<SpeakingReassessmentResult> ReassessAsync(
        string sessionId, string adminId, string adminName, string reason, CancellationToken ct)
    {
        SpeakingReassessmentResult Fail(string message) => new(sessionId, false, null, null, null, message);

        var previous = await db.SpeakingAiAssessments.AsNoTracking()
            .Where(a => a.SpeakingSessionId == sessionId)
            .OrderByDescending(a => a.GeneratedAt)
            .FirstOrDefaultAsync(ct);
        if (previous is null) return Fail("This session has no AI grade to reassess (it is human-marked or was never graded).");
        if (!previous.PromptTemplateId.StartsWith(ClassicTemplatePrefix, StringComparison.Ordinal)
            || previous.PromptTemplateId.EndsWith(CombinedTemplateSuffix, StringComparison.Ordinal))
        {
            return Fail("Only a single-card Speaking grade can be reassessed here.");
        }

        if (string.Equals(previous.PromptTemplateId, PromptTemplateId, StringComparison.Ordinal))
        {
            return Fail("This grade was already made with the current version.");
        }

        try
        {
            var projection = await RunAssessmentAsync(
                sessionId,
                new SpeakingReassessment(adminId, adminName, reason.Trim(), previous.Id, previous.GraderVersion, ReadStoredAudioEvidence(previous)),
                ct);
            return new SpeakingReassessmentResult(
                sessionId, true, projection.AssessmentId, OetScoring.OetReportedScaledScore(previous.EstimatedScaledScore), projection.EstimatedScaledScore, null);
        }
        catch (ApiException ex)
        {
            return Fail(ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Speaking reassessment of {SessionId} failed.", sessionId);
            return Fail("The re-grade could not be completed. Nothing was changed; try again shortly.");
        }
    }
}

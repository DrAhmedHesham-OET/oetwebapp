using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Reading;

public sealed record ReadingRemarkReport(int Candidates, int Remarked, int Unchanged, int Skipped, int Failed);

/// <summary>
/// Re-marks Reading attempts that lost a mark for an answer equal to one of the question's authored accepted answers, now that
/// authored alternatives always earn credit (owner decision 23 Oct 2026, as in Listening). Idempotent: once an attempt is
/// re-marked its answer is correct and it no longer matches. A score the learner's admin overrode by hand is never touched.
/// Every change is an audit event with the raw and scaled score before and after, so it can be traced and reversed.
/// </summary>
public static class ReadingAuthoredVariantRemark
{
    internal const string Action = "reading.marking.authored_variant_remark";

    public static async Task<ReadingRemarkReport> RunAsync(
        LearnerDbContext db,
        IReadingGradingService grader,
        string actorId,
        ILogger logger,
        CancellationToken ct)
    {
        var questions = await db.ReadingQuestions.AsNoTracking()
            .Where(q => q.AcceptedSynonymsJson != null && q.AcceptedSynonymsJson != "" && q.AcceptedSynonymsJson != "[]")
            .Select(q => new { q.Id, q.AcceptedSynonymsJson })
            .ToListAsync(ct);
        var alternatives = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var question in questions)
        {
            var set = ReadAlternatives(question.AcceptedSynonymsJson);
            if (set.Count > 0) alternatives[question.Id] = set;
        }

        if (alternatives.Count == 0) return new ReadingRemarkReport(0, 0, 0, 0, 0);

        var questionIds = alternatives.Keys.ToList();
        var wrong = await db.ReadingAnswers.AsNoTracking()
            .Where(a => questionIds.Contains(a.ReadingQuestionId) && a.IsCorrect == false)
            .Select(a => new { a.ReadingAttemptId, a.ReadingQuestionId, a.UserAnswerJson })
            .ToListAsync(ct);
        var attemptIds = wrong
            .Where(a => alternatives.TryGetValue(a.ReadingQuestionId, out var set) && set.Contains(Normalise(ReadUser(a.UserAnswerJson))))
            .Select(a => a.ReadingAttemptId)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (attemptIds.Count == 0) return new ReadingRemarkReport(0, 0, 0, 0, 0);

        var attempts = await db.ReadingAttempts.AsNoTracking()
            .Where(a => attemptIds.Contains(a.Id) && a.Status == ReadingAttemptStatus.Submitted)
            .Select(a => new { a.Id, a.RawScore, a.ScaledScore, a.ScoreOverrideRaw, a.ScoreOverrideScaled })
            .ToListAsync(ct);

        int remarked = 0, unchanged = 0, skipped = 0, failed = 0;
        foreach (var attempt in attempts)
        {
            ct.ThrowIfCancellationRequested();
            if (attempt.ScoreOverrideRaw.HasValue || attempt.ScoreOverrideScaled.HasValue)
            {
                skipped++;
                continue;
            }

            try
            {
                var result = await grader.RegradeSubmittedAsync(attempt.Id, ct);
                if (result is null)
                {
                    skipped++;
                    continue;
                }

                if (result.RawScore == attempt.RawScore && result.ScaledScore == attempt.ScaledScore)
                {
                    unchanged++;
                    continue;
                }

                db.AuditEvents.Add(new AuditEvent
                {
                    Id = Guid.NewGuid().ToString("N"),
                    OccurredAt = DateTimeOffset.UtcNow,
                    ActorId = actorId,
                    ActorName = "ReadingAuthoredVariantRemark",
                    Action = Action,
                    ResourceType = "ReadingAttempt",
                    ResourceId = attempt.Id,
                    Details = JsonSerializer.Serialize(new
                    {
                        reason = "Authored accepted answers now earn credit (owner decision 23 Oct 2026); score re-marked against the paper's own key.",
                        rawBefore = attempt.RawScore,
                        rawAfter = result.RawScore,
                        scaledBefore = attempt.ScaledScore,
                        scaledAfter = result.ScaledScore,
                    }),
                });
                await db.SaveChangesAsync(ct);
                remarked++;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                failed++;
                logger.LogWarning(ex, "{Event} attempt={AttemptId}", "reading.authored_variant_remark.failed", attempt.Id);
                db.ChangeTracker.Clear();
            }
        }

        return new ReadingRemarkReport(attempts.Count, remarked, unchanged, skipped, failed);
    }

    private static HashSet<string> ReadAlternatives(string? json)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(json) || json[0] != '[') return set;
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var element in doc.RootElement.EnumerateArray())
            {
                if (element.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(element.GetString()))
                    set.Add(Normalise(element.GetString()!));
            }
        }
        catch (JsonException)
        {
            // A malformed list contributes nothing, exactly as the grader treats it.
        }

        return set;
    }

    private static string ReadUser(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json[0] != '"') return string.Empty;
        try { return JsonSerializer.Deserialize<string>(json) ?? string.Empty; }
        catch (JsonException) { return string.Empty; }
    }

    private static string Normalise(string? value)
        => string.Join(' ', (value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
}

/// <summary>Runs <see cref="ReadingAuthoredVariantRemark"/> once after start (ai-worker only). Switch off with <c>Reading:AuthoredVariantRemark:Enabled=false</c>.</summary>
public sealed class ReadingAuthoredVariantRemarkWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<ReadingAuthoredVariantRemarkWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.WorkerLeftReadingRemarkStartDelaySeconds.Value), stoppingToken);
            // Read after the start-up delay so the admin value (loaded within seconds of start) is the one that applies.
            if (!Tunables.ReadingAuthoredVariantRemarkEnabled.Value) return;
            using var scope = scopeFactory.CreateScope();
            var report = await ReadingAuthoredVariantRemark.RunAsync(
                scope.ServiceProvider.GetRequiredService<LearnerDbContext>(),
                scope.ServiceProvider.GetRequiredService<IReadingGradingService>(),
                "system:reading-authored-variant-remark",
                logger,
                stoppingToken);
            if (report.Candidates > 0)
            {
                logger.LogInformation(
                    "{Event} candidates={Candidates} remarked={Remarked} unchanged={Unchanged} skipped={Skipped} failed={Failed}",
                    "reading.authored_variant_remark.run",
                    report.Candidates,
                    report.Remarked,
                    report.Unchanged,
                    report.Skipped,
                    report.Failed);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host is stopping; the next start finds the same attempts and continues.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Reading authored-variant re-mark failed.");
        }
    }
}

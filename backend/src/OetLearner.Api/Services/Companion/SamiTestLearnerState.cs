using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Planner;

namespace OetLearner.Api.Services.Companion;

// ── A clean, identical starting state for the Sami live response run (owner order, 15 Oct 2026) ───────
//
// Two models compared on one learner account are only comparable when each starts from the SAME account.
// The first comparison did not: scores, availability, plan version, journeys and preferences written by the
// first model were still there for the second. This service puts the dedicated TEST learner back to one of
// two fixed baselines, through the same stores and services the assistant's own tools use, and reports a
// fingerprint of the result so two runs can be shown to have started identically.
//
//   A0  onboarded, nothing else: profession, exam date, targets, weak skills and weekly hours are saved;
//       no availability, no scores, no plan, no journey, no learned memory, default preferences.
//   A1  A0 plus previous scores, a weekly availability with two night-shift days, and plan version 1
//       generated from those inputs by the real generator.
//
// What is NOT reset, and is therefore listed in every fingerprint: the account's package and credits (they
// are the entitlements under test), existing conversation threads (every run opens fresh ones), and
// staff-facing handoff records. It never touches any learner other than the one the admin typed twice.

/// <summary>What a baseline looks like, hashed so two runs can be compared at a glance.</summary>
public sealed record SamiStateFingerprint(
    string Baseline,
    string Hash,
    IReadOnlyDictionary<string, object?> Facts);

public sealed record SamiStateResetOutcome(
    bool Ok,
    SamiStateFingerprint? Fingerprint,
    string? Error,
    IReadOnlyDictionary<string, int> Deleted);

public interface ISamiTestLearnerState
{
    /// <summary>Puts <paramref name="userId"/> back to <paramref name="baseline"/> ("A0" or "A1").</summary>
    Task<SamiStateResetOutcome> ResetAsync(string userId, string baseline, CancellationToken ct);

    /// <summary>Reads the account as it is now (the baseline label is carried through, not verified).</summary>
    Task<SamiStateFingerprint> FingerprintAsync(string userId, string baseline, CancellationToken ct);
}

public sealed class SamiTestLearnerState(
    IServiceScopeFactory scopeFactory,
    TimeProvider clock,
    ILogger<SamiTestLearnerState> logger) : ISamiTestLearnerState
{
    public const string BaselineA0 = "A0";
    public const string BaselineA1 = "A1";

    /// <summary>Fixed so two runs on different days still start from the same saved date.</summary>
    internal static readonly DateOnly ExamDate = new(2026, 12, 31);

    internal const int StudyHoursPerWeek = 12;
    internal const int TargetScore = 350;

    // Monday-first, as CompanionAvailability stores it.
    internal static readonly int[] DailyMinutes = [90, 90, 90, 90, 90, 180, 180];
    internal static readonly int[] NightShiftDays = [0, 2];

    internal static readonly (string Subtest, int Score)[] PreviousScores =
    [
        ("listening", 330), ("reading", 310), ("writing", 300), ("speaking", 340),
    ];

    public static bool IsBaseline(string? value) =>
        string.Equals(value, BaselineA0, StringComparison.OrdinalIgnoreCase)
        || string.Equals(value, BaselineA1, StringComparison.OrdinalIgnoreCase);

    public async Task<SamiStateResetOutcome> ResetAsync(string userId, string baseline, CancellationToken ct)
    {
        var wanted = (baseline ?? string.Empty).Trim().ToUpperInvariant();
        if (wanted is not (BaselineA0 or BaselineA1))
        {
            return new SamiStateResetOutcome(false, null, "unknown_baseline", new Dictionary<string, int>());
        }

        var deleted = new Dictionary<string, int>(StringComparer.Ordinal);
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
            var now = clock.GetUtcNow();

            // 1. Everything the companion learned or was told. Same stores the learner's own reset clears.
            deleted["memory"] = await db.CompanionMemoryEntries.Where(m => m.UserId == userId).ExecuteDeleteAsync(ct);
            deleted["errorDna"] = await db.ErrorDnaEntries.Where(e => e.UserId == userId).ExecuteDeleteAsync(ct);
            deleted["errorDnaOccurrences"] = await db.ErrorDnaOccurrences.Where(o => o.UserId == userId).ExecuteDeleteAsync(ct);
            deleted["pendingProposals"] = await db.CompanionPendingProposals.Where(p => p.UserId == userId).ExecuteDeleteAsync(ct);
            deleted["journeys"] = await db.CompanionJourneys.Where(j => j.UserId == userId).ExecuteDeleteAsync(ct);
            deleted["availability"] = await db.CompanionAvailabilities.Where(a => a.UserId == userId).ExecuteDeleteAsync(ct);
            deleted["calendarConnections"] = await db.CompanionCalendarConnections.Where(c => c.UserId == userId).ExecuteDeleteAsync(ct);
            deleted["checkoutContinuations"] = await db.CompanionCheckoutContinuations.Where(c => c.UserId == userId).ExecuteDeleteAsync(ct);
            deleted["preferences"] = await db.CompanionPreferences.Where(p => p.UserId == userId).ExecuteDeleteAsync(ct);

            // 2. The study plan, every version: version 1 must be version 1 for both models.
            var planIds = await db.StudyPlans.Where(p => p.UserId == userId).Select(p => p.Id).ToListAsync(ct);
            deleted["planItems"] = planIds.Count == 0
                ? 0
                : await db.StudyPlanItems.Where(i => planIds.Contains(i.StudyPlanId)).ExecuteDeleteAsync(ct);
            deleted["plans"] = await db.StudyPlans.Where(p => p.UserId == userId).ExecuteDeleteAsync(ct);

            // 3. The onboarding goal (profession itself is the account's and is left alone).
            var goal = await db.Goals.FirstOrDefaultAsync(g => g.UserId == userId, ct);
            if (goal is null)
            {
                // A test learner who never completed onboarding has no goal row: create it from the account's own
                // profession (never a default), so the baseline below can be applied.
                var professionId = await db.Users.AsNoTracking().Where(u => u.Id == userId)
                    .Select(u => u.ActiveProfessionId).FirstOrDefaultAsync(ct);
                if (string.IsNullOrWhiteSpace(professionId))
                {
                    return new SamiStateResetOutcome(false, null, "no_profession", deleted);
                }

                goal = new LearnerGoal { Id = Guid.NewGuid(), UserId = userId, ProfessionId = professionId };
                db.Goals.Add(goal);
            }

            goal.TargetExamDate = ExamDate;
            goal.TargetExamDateSetByUser = true;
            goal.TargetListeningScore = TargetScore;
            goal.TargetReadingScore = TargetScore;
            goal.TargetWritingScore = TargetScore;
            goal.TargetSpeakingScore = TargetScore;
            goal.PreviousAttempts = 0;
            goal.WeakSubtestsJson = "[\"writing\",\"reading\"]";
            goal.StudyHoursPerWeek = StudyHoursPerWeek;
            goal.UpdatedAt = now;
            await db.SaveChangesAsync(ct);

            // 4. A1 only: previous scores, availability and plan version 1, through the real services.
            if (wanted == BaselineA1)
            {
                var memory = scope.ServiceProvider.GetRequiredService<ICompanionMemoryService>();
                foreach (var (subtest, score) in PreviousScores)
                {
                    await memory.RecordAsync(
                        userId, CompanionMemoryLayers.Learning, "score", subtest,
                        $"{subtest} score {score} (source: chat)",
                        JsonSerializer.Serialize(new { score, testDate = (DateOnly?)null, source = "chat", official = false, evidence = (string?)null }),
                        "chat", null, now, ct);
                }

                var availability = scope.ServiceProvider.GetRequiredService<ICompanionAvailabilityService>();
                await availability.UpsertAsync(
                    userId, DailyMinutes, NightShiftDays, [], false, null, null, null, ct);

                var generator = scope.ServiceProvider.GetRequiredService<IStudyPlanGenerator>();
                var result = await generator.GenerateAsync(userId, StudyPlanGenerationTrigger.Companion, ct);

                // Fit the plan to the saved week exactly as the create tool does.
                var shaper = scope.ServiceProvider.GetRequiredService<IStudyPlanAvailabilityShaper>();
                try
                {
                    await shaper.ShapeAsync(userId, result.PlanId, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Baseline plan shaping failed for {UserId}; the plan is left unshaped.", userId);
                }
            }

            var fingerprint = await FingerprintAsync(userId, wanted, ct);
            return new SamiStateResetOutcome(true, fingerprint, null, deleted);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Sami test learner {UserId} could not be reset to {Baseline}.", userId, wanted);
            return new SamiStateResetOutcome(false, null, "reset_failed:" + ex.GetType().Name, deleted);
        }
    }

    public async Task<SamiStateFingerprint> FingerprintAsync(string userId, string baseline, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

        var goal = await db.Goals.AsNoTracking()
            .Where(g => g.UserId == userId)
            .Select(g => new
            {
                g.TargetExamDate,
                g.TargetListeningScore,
                g.TargetReadingScore,
                g.TargetWritingScore,
                g.TargetSpeakingScore,
                g.PreviousAttempts,
                g.WeakSubtestsJson,
                g.StudyHoursPerWeek,
            })
            .FirstOrDefaultAsync(ct);

        var preference = await db.CompanionPreferences.AsNoTracking()
            .Where(p => p.UserId == userId)
            .Select(p => new { p.LanguageMode, p.EnglishOnly, p.TeachingStyle, p.Depth })
            .FirstOrDefaultAsync(ct);

        var availability = await db.CompanionAvailabilities.AsNoTracking()
            .Where(a => a.UserId == userId)
            .Select(a => new { a.DailyMinutesJson, a.NightShiftDaysJson, a.LongDayShiftDaysJson, a.TravelMode })
            .FirstOrDefaultAsync(ct);

        var memory = await db.CompanionMemoryEntries.AsNoTracking()
            .Where(m => m.UserId == userId && m.SupersededAt == null)
            .Select(m => m.Kind + ":" + m.Subtest + ":" + m.Content)
            .ToListAsync(ct);
        memory.Sort(StringComparer.Ordinal);

        var journeys = await db.CompanionJourneys.AsNoTracking().CountAsync(j => j.UserId == userId, ct);

        var plan = await db.StudyPlans.AsNoTracking()
            .Where(p => p.UserId == userId && p.IsActive)
            .OrderByDescending(p => p.Version)
            .Select(p => new { p.Id, p.Version, p.TotalWeeks, p.MinutesPerDayBudget, p.WeakSkillFocus, p.TemplateId })
            .FirstOrDefaultAsync(ct);

        var planVersions = await db.StudyPlans.AsNoTracking().CountAsync(p => p.UserId == userId, ct);
        var planItems = plan is null
            ? 0
            : await db.StudyPlanItems.AsNoTracking().CountAsync(i => i.StudyPlanId == plan.Id, ct);

        // Entitlements are the account's own and are reported, not reset.
        string? planCode = null;
        try
        {
            var access = await scope.ServiceProvider.GetRequiredService<ICompanionAccessResolver>().ResolveAsync(userId, ct);
            planCode = access.PlanCode;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Fingerprint could not read the access decision for {UserId}.", userId);
        }

        var handoffs = await db.CompanionHandoffs.AsNoTracking().CountAsync(h => h.UserId == userId, ct);

        // The hashed part: everything a baseline defines. Entitlements and handoffs are listed, not hashed.
        var hashed = new
        {
            examDate = goal?.TargetExamDate?.ToString("yyyy-MM-dd"),
            targets = new[] { goal?.TargetListeningScore, goal?.TargetReadingScore, goal?.TargetWritingScore, goal?.TargetSpeakingScore },
            goal?.PreviousAttempts,
            weak = goal?.WeakSubtestsJson,
            hours = goal?.StudyHoursPerWeek,
            preference = preference is null
                ? "default"
                : $"{preference.LanguageMode}/{preference.EnglishOnly}/{preference.TeachingStyle}/{preference.Depth}",
            availability = availability is null
                ? "none"
                : $"{availability.DailyMinutesJson}|{availability.NightShiftDaysJson}|{availability.LongDayShiftDaysJson}|{availability.TravelMode}",
            memory,
            journeys,
            plan = plan is null
                ? "none"
                : $"v{plan.Version}/{plan.TotalWeeks}w/{plan.MinutesPerDayBudget}m/{plan.WeakSkillFocus}/{plan.TemplateId}/{planItems}items",
            planVersions,
        };

        var canonical = JsonSerializer.Serialize(hashed);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))[..16].ToLowerInvariant();

        var facts = new Dictionary<string, object?>
        {
            ["examDate"] = hashed.examDate,
            ["targets"] = hashed.targets,
            ["previousAttempts"] = goal?.PreviousAttempts,
            ["weakSubtests"] = goal?.WeakSubtestsJson,
            ["studyHoursPerWeek"] = goal?.StudyHoursPerWeek,
            ["preference"] = hashed.preference,
            ["availability"] = hashed.availability,
            ["memoryEntries"] = memory,
            ["journeys"] = journeys,
            ["plan"] = hashed.plan,
            ["planVersions"] = planVersions,
            ["packageCode (not reset)"] = planCode,
            ["handoffs (not reset)"] = handoffs,
        };

        return new SamiStateFingerprint(baseline, hash, facts);
    }
}

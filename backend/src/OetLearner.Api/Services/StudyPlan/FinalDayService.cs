using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Companion;

namespace OetLearner.Api.Services.Planner;

/// <summary>
/// F-076 — the final-24-hours mode (owner decision G04, 14 Oct 2026: a DISTINCT
/// capability, reversing the earlier "exam-eve template only" disposition).
///
/// <para>
/// Two things the exam-eve template never had: a countdown to the learner's
/// real exam date, and a last-minute drill pack drawn from what they have
/// actually got wrong. It lives on the EXISTING planner — no second planner is
/// invented, and no plan is generated here: the drills are a short, evidenced
/// list the learner can act on inside the final day.
/// </para>
///
/// <para>
/// Honesty rules, because a countdown is a claim about a date:
/// <list type="bullet">
///   <item>The date must be a <b>confirmed</b> one. <c>LearnerGoal.TargetExamDate</c>
///         is often a lazy "+3 months" placeholder written at onboarding
///         (<c>TargetExamDateSetByUser == false</c>); a countdown to a date the
///         learner never chose would be a fabricated deadline. So a placeholder
///         date is rejected, and a booked sitting (<see cref="ExamBooking"/>)
///         is accepted as the stronger evidence.</item>
///   <item>No date, or a date in the past → no countdown at all, with the reason
///         stated. Never a zero, never an invented "exam is today".</item>
///   <item>Drills come from Error DNA (their own evidenced recurring errors) —
///         the same source the companion cites. A learner with no evidenced
///         errors gets an empty list and the reason, not generic advice dressed
///         as personalisation.</item>
/// </list>
/// </para>
/// </summary>
public interface IFinalDayService
{
    Task<FinalDaySnapshot> GetAsync(string userId, CancellationToken ct);
}

/// <summary>One last-minute drill, tied to an evidenced weakness.</summary>
public sealed record FinalDayDrill(
    string Pattern,
    string Category,
    string Subtest,
    int EvidenceCount,
    int MasteryScore,
    bool DueForReview,
    string Route);

public sealed record FinalDaySnapshot(
    DateOnly? ExamDate,
    int? DaysRemaining,
    bool ExamDateConfirmed,
    string ExamDateSource,
    bool IsFinalDay,
    bool IsFinalWeek,
    IReadOnlyList<FinalDayDrill> Drills,
    string Note);

public sealed class FinalDayService(LearnerDbContext db, IErrorDnaService errorDna) : IFinalDayService
{
    /// <summary>The mode's window: the last calendar day before the sitting.</summary>
    private const int FinalDayWindow = 1;

    /// <summary>Surfaced earlier than the mode itself, so the learner can see it coming.</summary>
    private const int FinalWeekWindow = 7;

    private const int MaxDrills = 5;

    public async Task<FinalDaySnapshot> GetAsync(string userId, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var (examDate, source, confirmed) = await ResolveExamDateAsync(userId, today, ct);

        int? daysRemaining = examDate is null ? null : examDate.Value.DayNumber - today.DayNumber;
        var isFinalDay = daysRemaining is >= 0 and <= FinalDayWindow;
        var isFinalWeek = daysRemaining is >= 0 and <= FinalWeekWindow;

        var drills = await BuildDrillsAsync(userId, today, ct);

        return new FinalDaySnapshot(
            examDate,
            daysRemaining,
            confirmed,
            source,
            isFinalDay,
            isFinalWeek,
            drills,
            BuildNote(examDate, daysRemaining, isFinalDay, drills.Count));
    }

    /// <summary>
    /// The learner's real sitting date, or nothing. A placeholder goal date is
    /// refused: it is written automatically at onboarding and the learner never
    /// chose it, so counting down to it would invent a deadline.
    /// </summary>
    private async Task<(DateOnly? Date, string Source, bool Confirmed)> ResolveExamDateAsync(
        string userId, DateOnly today, CancellationToken ct)
    {
        var goal = await db.Goals.AsNoTracking()
            .Where(g => g.UserId == userId)
            .Select(g => new { g.TargetExamDate, g.TargetExamDateSetByUser })
            .FirstOrDefaultAsync(ct);

        if (goal?.TargetExamDate is { } goalDate && goal.TargetExamDateSetByUser && goalDate >= today)
        {
            return (goalDate, "learner_goal", true);
        }

        // A booked sitting is stronger evidence than the goal field.
        var booked = await db.ExamBookings.AsNoTracking()
            .Where(b => b.UserId == userId
                        && b.ExamDate >= today
                        && b.Status != "cancelled")
            .OrderBy(b => b.ExamDate)
            .Select(b => (DateOnly?)b.ExamDate)
            .FirstOrDefaultAsync(ct);
        if (booked is not null)
        {
            return (booked, "exam_booking", true);
        }

        // The goal date exists but was never chosen by the learner (the
        // onboarding placeholder). Report the refusal rather than counting down.
        if (goal?.TargetExamDate is not null && !goal.TargetExamDateSetByUser)
        {
            return (null, "goal_date_unconfirmed_placeholder", false);
        }

        return (null, goal?.TargetExamDate is null ? "no_exam_date" : "exam_date_in_past", false);
    }

    private async Task<IReadOnlyList<FinalDayDrill>> BuildDrillsAsync(string userId, DateOnly today, CancellationToken ct)
    {
        var weaknesses = await errorDna.TopWeaknessesAsync(userId, MaxDrills, ct);
        if (weaknesses.Count == 0) return [];

        return weaknesses
            .Select(e => new FinalDayDrill(
                e.Pattern,
                e.Category,
                e.Subtest,
                e.EvidenceCount,
                e.MasteryScore,
                e.NextReviewAt is not null && DateOnly.FromDateTime(e.NextReviewAt.Value.UtcDateTime) <= today,
                RouteForSubtest(e.Subtest)))
            .ToList();
    }

    /// <summary>The learner surface that owns this sub-test. Real routes only.</summary>
    private static string RouteForSubtest(string subtest) => subtest?.Trim().ToLowerInvariant() switch
    {
        "reading" => "/reading",
        "listening" => "/listening",
        "writing" => "/writing",
        "speaking" => "/speaking",
        _ => "/study-plan",
    };

    private static string BuildNote(DateOnly? examDate, int? daysRemaining, bool isFinalDay, int drillCount)
    {
        if (examDate is null)
        {
            return "No confirmed exam date, so there is no countdown to show. Add your sitting date and the final-24-hours "
                 + "mode turns on by itself.";
        }

        if (daysRemaining is null or < 0)
        {
            return "Your exam date is in the past, so the countdown is hidden. Set your next sitting date to restart it.";
        }

        var when = daysRemaining switch
        {
            0 => "Your exam is today.",
            1 => "Your exam is tomorrow.",
            _ => $"Your exam is in {daysRemaining} days.",
        };

        if (isFinalDay)
        {
            return drillCount == 0
                ? $"{when} Final day: no new content. Nothing evidenced as a recurring error is on file, so there is no "
                  + "personal drill pack. Rehearse what you already know."
                : $"{when} Final day: no new content. These {drillCount} drills are your own evidenced recurring errors, "
                  + "weakest first. Rehearse them, and do not start anything new.";
        }

        return $"{when} The final-24-hours mode switches on the day before the sitting. Until then, keep to the plan.";
    }
}

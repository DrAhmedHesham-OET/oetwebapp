namespace OetLearner.Api.Services.Performance;

/// <summary>
/// Derives the Weekly Study Recommendation from facts only: the confirmed exam date, the weekly hours the learner saved,
/// their real scored results and their own Goals targets. It is a pure function, so the Progress page, the dashboard and
/// Sami always read the same plan, and a change to the date, the availability or the evidence moves the hours at once.
/// </summary>
public static class WeeklyStudyRecommendation
{
    public const string BasisEvidence = "evidence";
    public const string BasisProvisional = "provisional";
    public const string BasisNeedsAvailability = "needs_availability";

    /// <summary>
    /// Planning assumption carried over from the readiness engine (0.4 points per study hour on a 0-100 scale = 2 scaled
    /// points on the 0-500 scale). It only sizes the hours a gap needs; it is never shown as a forecast.
    /// </summary>
    public const double ScaledPointsPerStudyHour = 2.0;

    public const int MaxHoursPerWeek = 25;
    private const double MinMaintenanceHours = 2;

    // The share of the week spent on sub-tests that are below target; the rest keeps the others measured and fresh.
    private const double GapShare = 0.75;

    public static WeeklyRecommendation Build(
        int? availabilityHours,
        DateOnly today,
        DateOnly? examDate,
        bool examDateConfirmed,
        IReadOnlyList<SubtestPerformance> subtests)
    {
        int? weeks = null;
        if (examDateConfirmed && examDate is { } date && date >= today)
        {
            weeks = (int)Math.Ceiling((date.DayNumber - today.DayNumber) / 7.0);
        }

        var dateHint = examDateConfirmed ? string.Empty : " Set your exam date in Goals to tune this plan.";

        if (availabilityHours is not > 0)
        {
            return new WeeklyRecommendation(
                BasisNeedsAvailability,
                "Add your weekly availability",
                null,
                null,
                weeks,
                [],
                "Add the hours you can study each week in Goals and your weekly plan will appear here, shared with Sami." + dateHint);
        }

        var availability = availabilityHours.Value;
        var rows = subtests.Select(Classify).ToList();
        var below = rows.Where(r => r.Kind == Kind.Below).ToList();
        var measured = rows.Count(r => r.Kind is Kind.Below or Kind.Met);

        // No valid scored evidence at all: honest provisional plan, split evenly, built on the learner's availability only.
        if (measured == 0)
        {
            return new WeeklyRecommendation(
                BasisProvisional,
                "Provisional plan based on your availability",
                availability,
                availability,
                weeks,
                Distribute(availability, rows, row => 1d),
                "Provisional plan based on the hours you saved. Complete a full test in each sub-test and your weekly time will follow your real results." + dateHint);
        }

        // Everything measured and at target: a lighter maintenance routine, never a pressure number.
        if (below.Count == 0 && measured == rows.Count)
        {
            var maintenance = Math.Min(availability, Math.Max(MinMaintenanceHours, RoundHalf(availability * 0.5)));
            return new WeeklyRecommendation(
                BasisEvidence,
                "Based on your results",
                maintenance,
                availability,
                weeks,
                Distribute(maintenance, rows, row => 1d),
                "All four sub-tests are at your targets. Keep a lighter maintenance routine so the results stay fresh until your exam." + dateHint);
        }

        var totalGap = below.Sum(r => (double)r.Gap);
        var hours = (double)availability;
        var stretchNote = string.Empty;
        if (weeks is { } w && w >= 1 && totalGap > 0)
        {
            var needed = totalGap / ScaledPointsPerStudyHour / w;
            if (needed > availability)
            {
                hours = Math.Min(MaxHoursPerWeek, Math.Ceiling(needed));
                stretchNote = $" Closing your gaps in {w} {(w == 1 ? "week" : "weeks")} needs about {hours:0.#} hours a week; you saved {availability}.";
            }
        }

        // Below-target sub-tests share GapShare of the week in proportion to their gap; the others share the rest equally.
        var others = rows.Count - below.Count;
        var gapShare = others == 0 ? 1d : GapShare;
        var allocation = Distribute(hours, rows, row => below.Count == 0
            ? 1d
            : row.Kind == Kind.Below ? gapShare * row.Gap / totalGap : (1 - gapShare) / others);

        var weakest = below.OrderByDescending(r => r.Gap).FirstOrDefault();
        var soon = weeks is <= 2 ? " Your exam is close: spend the time on timed, full-length practice." : string.Empty;
        var lead = weakest is null
            ? "Sub-tests at target keep a share of your week and sub-tests not yet measured get time for a first full test."
            : $"{weakest.Label} has the largest gap to your target, so it gets the largest share of your week; sub-tests not yet measured keep time for a first full test.";
        return new WeeklyRecommendation(
            BasisEvidence,
            "Based on your results",
            hours,
            availability,
            weeks,
            allocation,
            lead + stretchNote + soon + dateHint);
    }

    private enum Kind { Below, Met, Unmeasured }

    private sealed record Row(string Subtest, string Label, Kind Kind, int Gap, string Reason);

    private static Row Classify(SubtestPerformance subtest)
    {
        var basis = subtest.Recent.FirstOrDefault(r => !r.LowConfidence);
        switch (subtest.Status)
        {
            case PerformanceStatus.BelowTarget when basis is not null && subtest.Target is { } target:
                var gap = Math.Max(1, target - basis.Score);
                return new Row(subtest.Subtest, subtest.Label, Kind.Below, gap,
                    $"Latest {basis.Score}/500 is {gap} points below your target of {target}.");
            case PerformanceStatus.TargetMet:
                return new Row(subtest.Subtest, subtest.Label, Kind.Met, 0, "At your target: keep it fresh.");
            case PerformanceStatus.NoTarget:
                return new Row(subtest.Subtest, subtest.Label, Kind.Unmeasured, 0, "Set a target score in Goals to measure this sub-test.");
            default:
                return new Row(subtest.Subtest, subtest.Label, Kind.Unmeasured, 0, $"Not measured yet: take a full {subtest.Label} test.");
        }
    }

    private static IReadOnlyList<WeeklyAllocation> Distribute(double hours, IReadOnlyList<Row> rows, Func<Row, double> weightOf)
    {
        var weights = rows.Select(weightOf).ToList();
        var sum = weights.Sum();
        if (sum <= 0)
        {
            weights = rows.Select(_ => 1d).ToList();
            sum = weights.Count;
        }

        var shares = weights.Select(w => RoundHalf(hours * w / sum)).ToList();
        // Rounding to half hours can drift from the total; the biggest share absorbs the difference.
        var drift = hours - shares.Sum();
        var biggest = weights.IndexOf(weights.Max());
        shares[biggest] = Math.Max(0, shares[biggest] + drift);

        return rows
            .Select((row, index) => new WeeklyAllocation(row.Subtest, row.Label, shares[index], row.Reason))
            .ToList();
    }

    private static double RoundHalf(double value) => Math.Round(value * 2, MidpointRounding.AwayFromZero) / 2;
}

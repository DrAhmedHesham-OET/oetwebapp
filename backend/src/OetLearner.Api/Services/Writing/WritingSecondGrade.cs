namespace OetLearner.Api.Services.Writing;

/// <summary>
/// The pure rules of the repeat grade (owner order 11 Dec 2026, closeout W1): the same letter text graded four times scored
/// 460, 460, 460 and 410, so one grade can sit a band low on its own. A first grade near an OET band boundary is graded again;
/// when the two disagree a third is run and the median is used. Pure, so the admin letter test and the live pipeline share it.
/// </summary>
public static class WritingSecondGrade
{
    /// <summary>The lower edge of each OET grade band (A 450, B 350, C+ 300, C 200, D 100) on the 0-500 scale.</summary>
    private static readonly int[] Boundaries = [450, 350, 300, 200, 100];

    /// <summary>
    /// True when a first grade of <paramref name="scaled"/> is at a band boundary, up to <paramref name="aboveMargin"/> marks
    /// above one, or up to <paramref name="belowMargin"/> marks below one. A grade far from every boundary is never repeated.
    /// </summary>
    public static bool NeedsSecondGrade(int scaled, int belowMargin, int aboveMargin)
    {
        var reported = OetScoring.OetReportedScaledScore(scaled);
        foreach (var boundary in Boundaries)
        {
            var distance = reported - boundary;
            if (distance >= 0 && distance <= aboveMargin) return true;
            if (distance < 0 && -distance <= belowMargin) return true;
        }

        return false;
    }

    /// <summary>True when two grades differ by <paramref name="threshold"/> marks or more.</summary>
    public static bool Disagree(int firstScaled, int secondScaled, int threshold)
        => Math.Abs(firstScaled - secondScaled) >= Math.Max(1, threshold);

    /// <summary>
    /// The grade to use. With fewer than three grades the first one stands (two grades that disagree and no third is
    /// unresolved, and the first grade is never replaced by a guess). With three, the median by score is used; among grades
    /// that share the median score the earliest one wins, so a grade that agrees with the first keeps the first.
    /// </summary>
    public static T Choose<T>(IReadOnlyList<T> grades, Func<T, int> scaled)
    {
        if (grades.Count < 3) return grades[0];
        var median = grades.Select(scaled).OrderBy(s => s).ElementAt(1);
        return grades.First(g => scaled(g) == median);
    }
}

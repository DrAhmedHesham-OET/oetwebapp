using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.MockExams;

/// <summary>
/// Progressive results (owner addendum v1.2, 08 Dec 2026, page 2; docs/MOCK-EXAM-CENTRE-2026-12-07.md section 11).
/// One rule decides which section score a candidate may see before the final result:
/// <list type="bullet">
/// <item>Nothing while the timed Listening / Reading / Writing run.</item>
/// <item>Nothing while the immediate Live Virtual Patient Speaking that follows the written exam is still to be taken or
/// running (scores must not interrupt it).</item>
/// <item>Otherwise each section appears as soon as it is scored: Listening and Reading straight after the written exam on
/// the Real Mentor route, Writing when its assessment is published (Standard about 15 minutes, Personal within 24 hours,
/// never waiting for Speaking), Speaking when its assessment is ready.</item>
/// </list>
/// The final result (dashboard, e-mail, Statement PDF) is issued only once all four are complete, and answer keys stay
/// locked until then (MockExamReviewLockFilter).
/// </summary>
public static class MockExamScoreRelease
{
    public static bool CandidateMaySee(MockExamSitting sitting, MockExamSection section, MockExamSection? speaking, bool fullyPublished)
    {
        if (sitting.State == MockExamSittingStates.Invalidated) return false;
        if (section.State != MockExamSectionStates.Scored || !HasValidScore(section)) return false;
        if (fullyPublished) return true;
        return InterimOpen(sitting, speaking);
    }

    /// <summary>The written exam is over and no immediate virtual Speaking is waiting or running.</summary>
    public static bool InterimOpen(MockExamSitting sitting, MockExamSection? speaking)
    {
        if (sitting.LrwCompletedAt is null) return false;
        return !(sitting.SpeakingRoute == MockExamRoutes.SpeakingVirtual
            && speaking is not null
            && speaking.State is MockExamSectionStates.Locked or MockExamSectionStates.Ready or MockExamSectionStates.InProgress);
    }

    /// <summary>
    /// A scored section carries a real score: 0-500 in steps of 10, the grade that score maps to, and for Listening and
    /// Reading a raw score inside its maximum. Anything else is never shown or published as a valid result.
    /// </summary>
    public static bool HasValidScore(MockExamSection s)
    {
        if (s.ScaledScore is not { } scaled || scaled < 0 || scaled > 500 || scaled % 10 != 0) return false;
        if (string.IsNullOrWhiteSpace(s.Grade) || s.Grade != OetScoring.OetGradeLetterFromScaled(scaled)) return false;
        if (s.Component is MockExamComponents.Listening or MockExamComponents.Reading)
        {
            var max = s.RawMax is > 0 ? s.RawMax.Value : 42;
            if (s.RawScore is not { } raw || raw < 0 || raw > max) return false;
        }
        return true;
    }

    // ── Scoring self-check (admin click, pure; owner addendum v1.2 "test all 0-500 score/grade mappings") ──────────

    public sealed record SelfCheckRow(string Check, bool Pass, string Detail);

    /// <summary>
    /// Re-derives the approved calibration of docs/SCORING.md independently (raw 0-42: 0 -> 0, 30 -> 350 exactly, 42 -> 500,
    /// linear between; reported in steps of 10; grade bands A 450-500, B 350-449, C+ 300-349, C 200-299, D 100-199,
    /// E 0-99) and compares every value with the platform's OetScoring.
    /// </summary>
    public static List<SelfCheckRow> MappingChecks()
    {
        var rows = new List<SelfCheckRow>();
        var rawFailures = new List<string>();
        var previous = -1;
        for (var raw = 0; raw <= 42; raw++)
        {
            var exact = raw <= 30 ? raw * 350.0 / 30 : 350 + (raw - 30) * 150.0 / 12;
            var expectedScaled = (int)Math.Round(exact, MidpointRounding.AwayFromZero);
            var expectedReported = (int)(Math.Round(expectedScaled / 10.0, MidpointRounding.AwayFromZero) * 10);
            var expectedGrade = Band(expectedReported);
            var scaled = OetScoring.OetRawToScaled(raw);
            var reported = OetScoring.OetReportedScaledScore(scaled);
            var grade = OetScoring.OetReportedGradeLetter(scaled);
            if (scaled != expectedScaled || reported != expectedReported || grade != expectedGrade)
                rawFailures.Add($"{raw}/42 -> {scaled} ({reported}, {grade}); approved {expectedScaled} ({expectedReported}, {expectedGrade})");
            if (reported < previous) rawFailures.Add($"{raw}/42 is lower than {raw - 1}/42");
            previous = reported;
            if ((raw >= 30) != (reported >= 350)) rawFailures.Add($"{raw}/42 pass/fail differs from 30/42 = 350");
        }
        rows.Add(new("Listening/Reading raw 0-42 to 0-500 and grade", rawFailures.Count == 0,
            rawFailures.Count == 0 ? "43 raw scores match the approved mapping (30/42 = 350, Grade B)." : string.Join("; ", rawFailures.Take(10))));

        var bandFailures = new List<string>();
        for (var scaled = 0; scaled <= 500; scaled++)
        {
            var grade = OetScoring.OetGradeLetterFromScaled(scaled);
            if (grade != Band(scaled)) bandFailures.Add($"{scaled} -> {grade}, approved {Band(scaled)}");
        }
        rows.Add(new("Every 0-500 score to its grade", bandFailures.Count == 0,
            bandFailures.Count == 0 ? "501 scores match the approved bands." : string.Join("; ", bandFailures.Take(10))));

        var roundFailures = new List<string>();
        for (var tenth = 0; tenth <= 5000; tenth++)
        {
            var value = tenth / 10.0;
            var reported = OetScoring.OetReportedScaledScore(value);
            var expected = (int)(Math.Round(value / 10.0, MidpointRounding.AwayFromZero) * 10);
            if (reported != expected || reported % 10 != 0) roundFailures.Add($"{value} -> {reported}, approved {expected}");
            if (OetScoring.OetReportedGradeLetter(value) != Band(expected)) roundFailures.Add($"{value} grade {OetScoring.OetReportedGradeLetter(value)}, approved {Band(expected)}");
        }
        rows.Add(new("Reported score rounding (steps of 10) and its grade", roundFailures.Count == 0,
            roundFailures.Count == 0 ? "5001 values from 0.0 to 500.0 round and grade as approved." : string.Join("; ", roundFailures.Take(10))));
        return rows;
    }

    private static string Band(int scaled) => scaled switch
    {
        >= 450 => "A",
        >= 350 => "B",
        >= 300 => "C+",
        >= 200 => "C",
        >= 100 => "D",
        _ => "E",
    };
}

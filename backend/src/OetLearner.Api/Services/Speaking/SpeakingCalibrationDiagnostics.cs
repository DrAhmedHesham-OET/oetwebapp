using System.Text.Json;

namespace OetLearner.Api.Services.Speaking;

/// <summary>One audio verdict, compact: whether Intelligibility was judged from the sound or from the transcript only, why not,
/// and how much audio there was against how much speech. Numbers and codes only, never audio or text.</summary>
public sealed record SpeakingCalibrationAudioCard(
    string Source,
    string? Reason,
    string? Model,
    int Clips,
    int DurationMs,
    int AudioMs,
    int SpeechMs,
    int Turns,
    int TurnsWithClip,
    double? Coverage,
    string Confidence,
    string AudioQuality,
    bool PatientVoiceBleed,
    int? IntelligibilityScore,
    // The audio judge's own fluency observations (its estimates, not measurements; the grader's Fluency score stays its own).
    int? SpeechRateWpm = null,
    int? LongPauses = null,
    int? Hesitations = null,
    int? Fillers = null,
    int? Restarts = null);

/// <summary>The nine-criterion raw total (0-39) at each stage of one grade, so a gap to the expert can be attributed to a layer:
/// Claude's own grade, the grade after the secondary review, and the final grade after the audio judge replaced Intelligibility.
/// <c>AfterReviewScores</c> are the nine scores after the review and before the audio override.</summary>
public sealed record SpeakingCalibrationStageTotals(
    int? PrimaryRaw,
    int? AfterReviewRaw,
    int FinalRaw,
    IReadOnlyDictionary<string, int>? AfterReviewScores);

/// <summary>The audio verdict of the performance (<c>Combined</c>, as the grader was given it) and of each card behind it.</summary>
public sealed record SpeakingCalibrationAudioDiagnostics(
    SpeakingCalibrationAudioCard? Combined,
    IReadOnlyList<SpeakingCalibrationAudioCard?> Cards);

/// <summary>
/// Everything needed to explain ONE calibration grade beyond its nine scores (owner request 7 Oct 2026): the raw-to-reported
/// mapping version, Claude's own scores before the secondary review, what the reviewer did, and the audio verdict per card.
/// Stored on the grade as JSON and carried into the report. Numbers and codes only.
/// </summary>
public sealed record SpeakingCalibrationGradeDiagnostics(
    string? MappingVersion,
    IReadOnlyDictionary<string, int>? PrimaryScores,
    SpeakingReviewTrace? Review,
    SpeakingCalibrationAudioDiagnostics? Audio,
    // Added 19 Oct 2026 (owner request): the raw total at each stage, and which criteria cite the same moment of the transcript
    // in Claude's own grade and in the merged one. Null on a grade made before they existed.
    SpeakingCalibrationStageTotals? Stages = null,
    IReadOnlyList<SpeakingCriterionOverlap>? PrimaryOverlap = null,
    IReadOnlyList<SpeakingCriterionOverlap>? FinalOverlap = null);

internal static class SpeakingCalibrationDiagnosticsJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    private static readonly string[] Codes =
    [
        "intelligibility", "fluency", "appropriateness", "grammarExpression",
        "relationshipBuilding", "patientPerspective", "structure",
        "informationGathering", "informationGiving",
    ];

    public static string Build(SpeakingAiAssessmentService.SpeakingGradeOutcome outcome, SpeakingAudioEvidence? audio)
    {
        var diagnostics = new SpeakingCalibrationGradeDiagnostics(
            OetScoring.SpeakingMappingVersion,
            outcome.Review?.PrimaryScores,
            // Numbers only: the reviewer's reasons quote the learner, and calibration reports become workflow artifacts.
            outcome.Review is null ? null : outcome.Review with
            {
                Proposals = outcome.Review.Proposals?.Select(p => p with { Rationale = null, EvidenceQuotes = [] }).ToList(),
            },
            new SpeakingCalibrationAudioDiagnostics(
                audio is null ? null : Card(audio),
                (outcome.CardAudio ?? []).Select(card => card is null ? null : Card(card)).ToList()),
            new SpeakingCalibrationStageTotals(
                RawOf(outcome.Review?.PrimaryScores),
                RawOf(outcome.Stages?.AfterReviewScores),
                OetScoring.SpeakingRawTotal(outcome.Scores),
                outcome.Stages?.AfterReviewScores),
            outcome.Stages?.PrimaryOverlap,
            outcome.Stages?.FinalOverlap);
        return JsonSerializer.Serialize(diagnostics, Options);
    }

    /// <summary>The 0-39 total of nine scores, each clamped to its scale; null when any of the nine is missing.</summary>
    private static int? RawOf(IReadOnlyDictionary<string, int>? scores)
    {
        if (scores is null) return null;
        var total = 0;
        foreach (var code in Codes)
        {
            if (!scores.TryGetValue(code, out var score)) return null;
            var max = (code is "intelligibility" or "fluency" or "appropriateness" or "grammarExpression") ? 6 : 3;
            total += Math.Clamp(score, 0, max);
        }

        return total;
    }

    /// <summary>The stored diagnostics of a grade; null when none were stored (a grade from before they existed) or unreadable.</summary>
    public static SpeakingCalibrationGradeDiagnostics? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<SpeakingCalibrationGradeDiagnostics>(json, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static SpeakingCalibrationAudioCard Card(SpeakingAudioEvidence evidence)
        => new(
            evidence.IsAudio ? "audio" : "transcript_only",
            evidence.Reason,
            evidence.Model,
            evidence.ClipCount,
            evidence.DurationMs,
            evidence.AudioMs,
            evidence.SpeechMs,
            evidence.Turns,
            evidence.TurnsWithClip,
            evidence.Coverage,
            evidence.Confidence,
            evidence.AudioQuality,
            evidence.PatientVoiceBleed,
            evidence.IntelligibilityScore,
            evidence.Fluency?.SpeechRateWpm,
            evidence.Fluency?.LongPauses,
            evidence.Fluency?.HesitationCount,
            evidence.Fluency?.FillerCount,
            evidence.Fluency?.RestartCount);
}

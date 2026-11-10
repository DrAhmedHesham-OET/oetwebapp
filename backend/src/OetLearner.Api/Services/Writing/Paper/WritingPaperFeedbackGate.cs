namespace OetLearner.Api.Services.Writing.Paper;

/// <summary>
/// The feedback check of a handwritten letter (incident 10 Nov 2026, RC-03 / T13): a correction may only criticise words the
/// candidate wrote. A finding that quotes printed booklet wording, or a span the pipeline left out of the transcript as not the
/// candidate's (printed text, a non-answer page), is unsupported whatever the grader or reviewer said about it. Pure.
/// </summary>
public static class WritingPaperFeedbackGate
{
    /// <summary>The failure code of a letter whose feedback kept citing non-candidate text after the fresh grades: held, never published.</summary>
    public const string ReleaseHeldCode = "writing_paper_release_held";

    /// <summary>The finding's quote cites text that is not the candidate's.</summary>
    /// <param name="excludedNorms">Normalised (<see cref="WritingPaperBookletFilter.Norm"/>) texts of the spans left out of the transcript.</param>
    /// <param name="transcript">The assessed text: a quote that IS in it is the candidate's own (for example booklet-like words the photo check confirmed as handwriting).</param>
    public static bool CitesNonCandidateText(string? quote, IReadOnlyList<string> excludedNorms, string? transcript)
    {
        if (string.IsNullOrWhiteSpace(quote)) return false;
        var norm = WritingPaperBookletFilter.Norm(quote);
        if (norm.Length < 8) return false;
        var inTranscript = WritingPaperBookletFilter.Norm(transcript).Contains(norm, StringComparison.Ordinal);
        if (inTranscript) return false;

        if (WritingPaperBookletFilter.ContainsBookletText(quote)) return true;
        foreach (var excluded in excludedNorms)
        {
            if (excluded.Length < 8) continue;
            if (excluded.Contains(norm, StringComparison.Ordinal)) return true;
            if (norm.Length >= 12 && norm.Contains(excluded, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    /// <summary>A message or fix that tells the candidate to remove examination or booklet instructions: only ever about text they did not write.</summary>
    public static bool TalksAboutBookletInstructions(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return false;
        var m = message.ToLowerInvariant();
        return (m.Contains("instruction", StringComparison.Ordinal) && (m.Contains("exam", StringComparison.Ordinal) || m.Contains("booklet", StringComparison.Ordinal) || m.Contains("marking", StringComparison.Ordinal)))
            || m.Contains("answer booklet", StringComparison.Ordinal)
            || m.Contains("record your answer", StringComparison.Ordinal);
    }
}

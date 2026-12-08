using System.Linq.Expressions;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Performance;

/// <summary>
/// A blank paper as a database predicate: a Reading or Listening attempt submitted with nothing answered and no score.
/// It is the same rule <see cref="LearnerPerformanceService"/> applies to results (an answer is any value other than
/// "", "\"\"", "null" or "[]"; a Reading tutor/admin score override is a real score), written once here for the queries
/// that must agree with it. Management review 8 Dec 2026 (Study Plan decision 5): a blank paper counts as started only,
/// so it also no longer uses up the per-paper exam attempt limit. The admin switch
/// <see cref="Tunables.PerformanceCountBlankPapers"/> turns both back on together.
/// </summary>
public static class BlankPapers
{
    /// <summary>True when blank papers are treated as started only (the default).</summary>
    public static bool ExcludedFromLimits => !Tunables.PerformanceCountBlankPapers.Value;

    public static readonly Expression<Func<ReadingAttempt, bool>> ReadingSubmittedBlank = a =>
        a.Status == ReadingAttemptStatus.Submitted
        && a.ScoreOverrideRaw == null
        && a.ScoreOverrideScaled == null
        && (a.RawScore == null || a.RawScore == 0)
        && !a.Answers.Any(x => x.UserAnswerJson != "" && x.UserAnswerJson != "\"\""
            && x.UserAnswerJson != "null" && x.UserAnswerJson != "[]");

    public static readonly Expression<Func<ReadingAttempt, bool>> ReadingNotSubmittedBlank = a =>
        !(a.Status == ReadingAttemptStatus.Submitted
          && a.ScoreOverrideRaw == null
          && a.ScoreOverrideScaled == null
          && (a.RawScore == null || a.RawScore == 0)
          && !a.Answers.Any(x => x.UserAnswerJson != "" && x.UserAnswerJson != "\"\""
              && x.UserAnswerJson != "null" && x.UserAnswerJson != "[]"));

    public static readonly Expression<Func<ListeningAttempt, bool>> ListeningSubmittedBlank = a =>
        a.Status == ListeningAttemptStatus.Submitted
        && (a.RawScore == null || a.RawScore == 0)
        && !a.Answers.Any(x => x.UserAnswerJson != "" && x.UserAnswerJson != "\"\""
            && x.UserAnswerJson != "null" && x.UserAnswerJson != "[]");

    public static readonly Expression<Func<ListeningAttempt, bool>> ListeningNotSubmittedBlank = a =>
        !(a.Status == ListeningAttemptStatus.Submitted
          && (a.RawScore == null || a.RawScore == 0)
          && !a.Answers.Any(x => x.UserAnswerJson != "" && x.UserAnswerJson != "\"\""
              && x.UserAnswerJson != "null" && x.UserAnswerJson != "[]"));
}

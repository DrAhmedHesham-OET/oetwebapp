using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.MockExams;

public sealed record MockExamWritingSaveRequest(string? Text, int BaseRevision);
public sealed record MockExamWritingSubmitRequest(string? Text, int BaseRevision, string? Trigger);

/// <summary>
/// The Writing component (brief sections 04-05): server timers (reading time, then writing time), authoritative
/// autosave, automatic submission when time ends, and the two assessment routes.
/// </summary>
public sealed partial class MockExamService
{
    public const int MaxLetterLength = 20000;

    private async Task<(MockExamSitting Sitting, MockExamSection Section)> WritingContextAsync(string userId, string sittingId, CancellationToken ct)
    {
        await SyncSittingAsync(sittingId, ct);
        var sitting = await OwnedSittingAsync(userId, sittingId, ct);
        var section = await db.MockExamSections.FirstAsync(s => s.SittingId == sitting.Id && s.Component == MockExamComponents.Writing, ct);
        return (sitting, section);
    }

    private async Task<object> WritingViewAsync(MockExamSitting sitting, MockExamSection section, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        object? task = null;
        if (section.StartedAt is not null && section.State == MockExamSectionStates.InProgress && sitting.WritingScenarioId is { } scenarioId)
        {
            var scenario = await db.WritingScenarios.AsNoTracking().FirstOrDefaultAsync(s => s.Id == scenarioId, ct);
            var notes = await db.WritingScenarioStructuredSentences.AsNoTracking()
                .Where(s => s.ScenarioId == scenarioId)
                .OrderBy(s => s.Ordinal)
                .ToListAsync(ct);
            var safeNotes = WritingCaseNoteAnswerGuard.WithoutLeakedLetter(notes, r => r.SentenceText);
            task = scenario is null ? null : new
            {
                title = scenario.Title,
                letterType = scenario.LetterType,
                writerRole = scenario.WriterRole,
                todayDate = scenario.TodayDate,
                recipient = scenario.RecipientRawText,
                taskPrompt = scenario.TaskPromptMarkdown,
                wordGuideMin = scenario.WordGuideMin,
                wordGuideMax = scenario.WordGuideMax,
                caseNotes = safeNotes.Select(n => n.SentenceText).ToList(),
            };
        }

        return new
        {
            sittingId = sitting.Id,
            reference = sitting.Reference,
            route = section.Route,
            state = section.State,
            startedAt = section.StartedAt,
            readingEndsAt = section.ReadingEndsAt,
            deadlineAt = section.DeadlineAt,
            serverNow = now,
            readingSeconds = Tunables.MockExamsWritingReadingSeconds.Value,
            writingSeconds = Tunables.MockExamsWritingWritingSeconds.Value,
            text = section.State == MockExamSectionStates.InProgress ? section.ResponseText ?? string.Empty : null,
            revision = section.ResponseRevision,
            savedAt = section.ResponseSavedAt,
            submittedAt = section.SubmittedAt,
            task,
        };
    }

    public async Task<object> GetWritingAsync(string userId, string sittingId, CancellationToken ct)
    {
        var (sitting, section) = await WritingContextAsync(userId, sittingId, ct);
        return await WritingViewAsync(sitting, section, ct);
    }

    public async Task<object> StartWritingAsync(string userId, string sittingId, CancellationToken ct)
    {
        var (sitting, section) = await WritingContextAsync(userId, sittingId, ct);
        if (sitting.State != MockExamSittingStates.InProgress)
        {
            throw ApiException.Conflict("mock_exam_not_in_progress", "This Mock is not in progress.");
        }
        if (section.State == MockExamSectionStates.Ready)
        {
            var now = DateTimeOffset.UtcNow;
            section.State = MockExamSectionStates.InProgress;
            section.StartedAt = now;
            section.ReadingEndsAt = now.AddSeconds(Tunables.MockExamsWritingReadingSeconds.Value);
            section.DeadlineAt = section.ReadingEndsAt.Value.AddSeconds(Tunables.MockExamsWritingWritingSeconds.Value);
            section.ResponseText = string.Empty;
            section.UpdatedAt = now;
            AddEvent(sitting.Id, "writing_started", "info", userId);
            await db.SaveChangesAsync(ct);
        }
        else if (section.State != MockExamSectionStates.InProgress)
        {
            throw ApiException.Conflict("mock_exam_section_not_open",
                section.State == MockExamSectionStates.Locked ? "Finish Reading first." : "Writing is already submitted.");
        }
        return await WritingViewAsync(sitting, section, ct);
    }

    public async Task<object> SaveWritingAsync(string userId, string sittingId, MockExamWritingSaveRequest request, CancellationToken ct)
    {
        var (sitting, section) = await WritingContextAsync(userId, sittingId, ct);
        var now = DateTimeOffset.UtcNow;
        RequireWritable(section, now);
        if (request.BaseRevision != section.ResponseRevision)
        {
            throw ApiException.Conflict("mock_exam_writing_stale", "Your letter was saved from another window. Reload to continue with the latest copy.");
        }

        section.ResponseText = Clip(request.Text);
        section.ResponseRevision++;
        section.ResponseSavedAt = now;
        section.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return new { revision = section.ResponseRevision, savedAt = now, serverNow = now, deadlineAt = section.DeadlineAt };
    }

    public async Task<object> SubmitWritingAsync(string userId, string sittingId, MockExamWritingSubmitRequest request, CancellationToken ct)
    {
        var (sitting, section) = await WritingContextAsync(userId, sittingId, ct);
        if (section.State != MockExamSectionStates.InProgress)
        {
            if (Submitted(section)) return await WritingViewAsync(sitting, section, ct);
            throw ApiException.Conflict("mock_exam_section_not_open", "Writing is not open.");
        }

        var now = DateTimeOffset.UtcNow;
        if (section.ReadingEndsAt is { } readingEnds && now < readingEnds)
        {
            throw ApiException.Conflict("mock_exam_writing_reading_time", "Reading time has not finished yet.");
        }

        var grace = TimeSpan.FromSeconds(Tunables.MockExamsSubmitGraceSeconds.Value);
        var trigger = string.Equals(request.Trigger, "timer_expired", StringComparison.Ordinal) ? "timer_expired" : "candidate";
        // Within the time (plus network grace) the candidate's copy is taken; later only the server's last saved copy counts,
        // so a late request can never add working time.
        var text = section.DeadlineAt is { } deadline && now <= deadline + grace && request.BaseRevision == section.ResponseRevision
            ? Clip(request.Text)
            : section.ResponseText ?? string.Empty;
        await SubmitWritingCoreAsync(sitting, section, text, trigger, now, ct);
        await db.SaveChangesAsync(ct);
        return await WritingViewAsync(sitting, section, ct);
    }

    private static void RequireWritable(MockExamSection section, DateTimeOffset now)
    {
        if (section.State != MockExamSectionStates.InProgress)
            throw ApiException.Conflict("mock_exam_section_not_open", "Writing is not open.");
        if (section.ReadingEndsAt is { } readingEnds && now < readingEnds)
            throw ApiException.Conflict("mock_exam_writing_reading_time", "Reading time has not finished yet.");
        if (section.DeadlineAt is { } deadline && now > deadline.AddSeconds(Tunables.MockExamsSubmitGraceSeconds.Value))
            throw ApiException.Conflict("mock_exam_writing_time_over", "Writing time is over. Your last saved letter is being submitted.");
    }

    private static string Clip(string? text)
    {
        var value = (text ?? string.Empty).Replace("\0", string.Empty);
        return value.Length <= MaxLetterLength ? value : value[..MaxLetterLength];
    }

    /// <summary>Closes Writing (and with it the written exam) and starts the chosen assessment route.</summary>
    private async Task SubmitWritingCoreAsync(MockExamSitting sitting, MockExamSection section, string text, string trigger, DateTimeOffset now, CancellationToken ct)
    {
        if (section.State != MockExamSectionStates.InProgress) return;
        section.ResponseText = text;
        section.SubmittedAt ??= now;
        section.SubmitTrigger = trigger;
        section.UpdatedAt = now;

        if (string.IsNullOrWhiteSpace(text))
        {
            section.State = MockExamSectionStates.NotCompleted;
            section.FailureReason = "No letter was written.";
            AddEvent(sitting.Id, "writing_blank", "warning", null, new { trigger });
        }
        else if (section.Route == MockExamRoutes.WritingPersonal)
        {
            var due = now.AddHours(Tunables.MockExamsPersonalWritingSlaHours.Value);
            if (!await db.MockExamAssessments.AnyAsync(a => a.SectionId == section.Id, ct))
            {
                db.MockExamAssessments.Add(new MockExamAssessment
                {
                    Id = NewId("mea_"),
                    SittingId = sitting.Id,
                    SectionId = section.Id,
                    CandidateUserId = sitting.UserId,
                    Component = MockExamComponents.Writing,
                    Route = MockExamRoutes.WritingPersonal,
                    State = MockExamAssessmentStates.Pending,
                    SubmittedAt = now,
                    DueAt = due,
                    CriterionScoresJson = "{}",
                    CreatedAt = now,
                    UpdatedAt = now,
                });
            }
            section.State = MockExamSectionStates.Assessing;
            section.AssessmentDueAt = due;
            AddEvent(sitting.Id, "writing_submitted_personal", "info", null, new { trigger, due });
        }
        else
        {
            if (sitting.WritingScenarioId is not { } scenarioId)
            {
                AddEvent(sitting.Id, "writing_task_missing", "error", null);
                return;
            }

            WritingSubmitOutcome outcome;
            try
            {
                var writingStarted = section.ReadingEndsAt ?? section.StartedAt ?? now;
                outcome = await writingPipeline.SubmitAsync(new WritingSubmitAttempt(
                    UserId: sitting.UserId,
                    ScenarioId: scenarioId,
                    Mode: "mock",
                    GradingTier: "express",
                    InputSource: "typed",
                    LetterContent: text,
                    TimeSpentSeconds: Math.Clamp((int)(now - writingStarted).TotalSeconds, 0, Tunables.MockExamsWritingWritingSeconds.Value),
                    StartedAt: writingStarted,
                    IsRevision: false,
                    OriginalSubmissionId: null,
                    IdempotencyKey: WritingSubmissionEvaluationPipeline.MockExamCentreKeyPrefix + section.Id,
                    CheckTerminalLock: false), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The letter is safe in the section; the worker submits it again on its next pass.
                logger.LogError(ex, "Mock Exam Centre could not submit the Writing letter of sitting {SittingId}.", sitting.Id);
                section.SubmittedAt = null;
                AddEvent(sitting.Id, "writing_submit_retry", "error", null, new { error = ex.GetType().Name });
                return;
            }

            section.WritingSubmissionId = outcome.SubmissionId;
            section.State = MockExamSectionStates.Assessing;
            section.AssessmentDueAt = now.AddMinutes(Tunables.MockExamsStandardWritingSlaMinutes.Value);
            AddEvent(sitting.Id, "writing_submitted_standard", "info", null, new { trigger, submissionId = outcome.SubmissionId });
            if (outcome.IsNew)
            {
                QueueWritingGrade(outcome.SubmissionId);
            }
        }

        sitting.LrwCompletedAt ??= now;
        sitting.State = MockExamSittingStates.AwaitingSpeaking;
        sitting.UpdatedAt = now;
    }

    private void QueueWritingGrade(Guid submissionId)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IWritingSubmissionEvaluationPipeline>()
                    .EvaluateAsync(submissionId, CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Mock Exam Centre Writing grading crashed for submission {SubmissionId}.", submissionId);
            }
        });
    }

    /// <summary>Standard route: the released Writing Assessment Score of the submission (the usual 15-minute release).</summary>
    private async Task SyncStandardWritingAsync(MockExamSitting sitting, MockExamSection section, DateTimeOffset now, CancellationToken ct)
    {
        if (section.WritingSubmissionId is not { } submissionId) return;
        var submission = await db.WritingSubmissions.AsNoTracking()
            .Where(s => s.Id == submissionId)
            .Select(s => new { s.Status, s.SubmittedAt })
            .FirstOrDefaultAsync(ct);
        if (submission is null) return;
        if (submission.Status == WritingSubmissionStatuses.Failed)
        {
            if (section.FailureReason is null)
            {
                section.FailureReason = "Assessment failed; an admin will rerun it.";
                AddEvent(sitting.Id, "writing_assessment_failed", "error", null, new { submissionId });
            }
            return;
        }

        var release = WritingResultRelease.Describe(submission.Status, submission.SubmittedAt, unrestricted: false, now);
        if (release.State != WritingResultRelease.Released) return;
        var score = await db.WritingAssessmentReportsV11.AsNoTracking()
            .Where(r => r.SubmissionId == submissionId
                && r.Status == WritingAssessmentV11Status.CandidateReady
                && r.CandidateReportVisible
                && r.CandidateNumericScoreEnabled
                && r.EstimatedPracticeScore != null)
            .OrderByDescending(r => r.CreatedAt)
            .Select(r => r.EstimatedPracticeScore)
            .FirstOrDefaultAsync(ct);
        if (score is null) return;

        section.ScaledScore = OetScoring.OetReportedScaledScore(score.Value);
        section.Grade = OetScoring.OetReportedGradeLetter(score.Value);
        section.ScoreSource = "standard_assessment";
        section.ScoringVersion = "writing-assessment-v11";
        section.ScoredAt = now;
        section.FailureReason = null;
        section.State = MockExamSectionStates.Scored;
        section.UpdatedAt = now;
        AddEvent(sitting.Id, "writing_scored", "info", null, new { section.ScaledScore });
    }

    /// <summary>Admin: run the Writing assessment again after a failure.</summary>
    public async Task<object> RetryStandardWritingAsync(string sittingId, string adminId, CancellationToken ct)
    {
        var section = await db.MockExamSections.FirstOrDefaultAsync(s => s.SittingId == sittingId && s.Component == MockExamComponents.Writing, ct)
            ?? throw ApiException.NotFound("mock_exam_sitting_not_found", "Mock not found.");
        if (section.Route != MockExamRoutes.WritingStandard || section.State != MockExamSectionStates.Assessing || section.WritingSubmissionId is not { } submissionId)
        {
            throw ApiException.Conflict("mock_exam_retry_not_applicable", "Only a Standard Writing assessment that is still pending can be rerun.");
        }
        section.FailureReason = null;
        AddEvent(sittingId, "writing_assessment_rerun", "warning", adminId, new { submissionId });
        await db.SaveChangesAsync(ct);
        QueueWritingGrade(submissionId);
        return new { queued = true };
    }
}

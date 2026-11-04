using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Writing.Events;

namespace OetLearner.Api.Services.Writing.Paper;

/// <summary>
/// Tells a candidate that the result of a finished paper letter was replaced (owner order 5 Nov 2026). Correct and regrade
/// and Read again and regrade ask for it; it goes once, when the new grade lands. A first grade never sends it.
/// </summary>
public sealed class WritingPaperRegradeNoticeHandler(LearnerDbContext db, NotificationService notifications)
    : IWritingEventHandler<WritingGradeReady>
{
    public async Task HandleAsync(WritingGradeReady @event, CancellationToken ct)
    {
        var attempt = await db.WritingPaperAttempts.FirstOrDefaultAsync(a => a.SubmissionId == @event.SubmissionId, ct);
        if (attempt is null) return;

        var flags = WritingPaperService.ReadFlags(attempt.OcrFlagsJson);
        if (!flags.NotifyLearnerOnGrade) return;

        flags.NotifyLearnerOnGrade = false;
        attempt.OcrFlagsJson = JsonSerializer.Serialize(flags);
        await db.SaveChangesAsync(ct);

        await notifications.CreateForLearnerAsync(
            NotificationEventKey.LearnerWritingResultUpdated,
            @event.UserId,
            "writing_submission",
            @event.SubmissionId.ToString("N"),
            @event.GradeId.ToString("N"),
            new Dictionary<string, object?> { ["submissionId"] = @event.SubmissionId.ToString() },
            ct);
    }
}

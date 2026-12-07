using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.MockExams;

/// <summary>
/// The one place that decides how a Mock Exam Centre paper is reached (brief sections 05, 10, 12).
/// Centre papers are Published but hidden from practice (Candidate visible = off), so the normal
/// <see cref="Content.ContentVisibility"/> gate refuses them. A candidate reaches one only through the
/// exam-mode player of their own Centre attempt (a <c>MockAttempt</c> of type exam_centre that is not
/// abandoned); never through practice, part practice or the library. Answer keys and reviews of a Centre
/// attempt stay closed until the sitting is complete or terminally closed.
/// </summary>
public static class MockExamPaperAccess
{
    /// <summary>
    /// The attempt gate for the exam-mode player: the normal visible set, plus this candidate's own Centre papers
    /// when <paramref name="allowOwnMockExam"/> is true (exam-mode attempts bound to the Centre attempt only).
    /// </summary>
    public static IQueryable<ContentPaper> WhereAttemptableOrOwnMockExam(
        this IQueryable<ContentPaper> papers, LearnerDbContext db, string? userId, bool allowArchived, bool allowOwnMockExam)
    {
        if (!allowOwnMockExam || string.IsNullOrWhiteSpace(userId))
        {
            return Content.ContentVisibility.WhereAttemptable(papers, allowArchived);
        }

        var type = MockExamContentService.BundleMockType;
        return papers.Where(p =>
            (p.CandidateVisible && (p.Status == ContentStatus.Published || (allowArchived && p.Status == ContentStatus.Archived)))
            || (p.Status == ContentStatus.Published
                && db.MockSectionAttempts.Any(s => s.ContentPaperId == p.Id
                    && db.MockAttempts.Any(a => a.Id == s.MockAttemptId && a.UserId == userId
                        && a.MockType == type && a.State != AttemptState.Abandoned))));
    }

    /// <summary>True when the paper belongs to this candidate's own live Centre attempt.</summary>
    public static Task<bool> IsOwnMockExamPaperAsync(LearnerDbContext db, string? userId, string? paperId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(paperId)) return Task.FromResult(false);
        var type = MockExamContentService.BundleMockType;
        return db.MockSectionAttempts.AsNoTracking().AnyAsync(s => s.ContentPaperId == paperId
            && db.MockAttempts.Any(a => a.Id == s.MockAttemptId && a.UserId == userId
                && a.MockType == type && a.State != AttemptState.Abandoned), ct);
    }

    /// <summary>True when the paper is in any Centre set (used to keep it out of practice, part practice and lists).</summary>
    public static Task<bool> IsMockExamPaperAsync(LearnerDbContext db, string? paperId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(paperId)) return Task.FromResult(false);
        return db.MockExamSets.AsNoTracking().AnyAsync(s => s.ListeningPaperId == paperId || s.ReadingPaperId == paperId, ct);
    }

    /// <summary>True when a Speaking mock set is exclusive to the Mock Exam Centre.</summary>
    public static async Task<bool> IsMockExamSpeakingSetAsync(LearnerDbContext db, string? speakingSetId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(speakingSetId)) return false;
        return await db.MockExamSittings.AsNoTracking().AnyAsync(s => s.SpeakingMockSetId == speakingSetId, ct)
            || await db.MockExamSets.AsNoTracking().AnyAsync(s => s.FormsJson.Contains(speakingSetId), ct);
    }

    /// <summary>True when the candidate's own live sitting (bound to this Centre attempt) uses the Speaking set.</summary>
    public static Task<bool> IsOwnLiveSpeakingSetAsync(LearnerDbContext db, string userId, string speakingSetId, string? mockAttemptId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(mockAttemptId)) return Task.FromResult(false);
        var active = MockExamSittingStates.Active.ToArray();
        return db.MockExamSittings.AsNoTracking().AnyAsync(s => s.UserId == userId && s.SpeakingMockSetId == speakingSetId
            && s.MockAttemptId == mockAttemptId && active.Contains(s.State), ct);
    }

    /// <summary>
    /// True while a content attempt (Listening/Reading attempt, Writing submission, Speaking exam) belongs to a Centre
    /// sitting that is not yet complete or terminally closed: its keys, model answers and reviews stay hidden.
    /// </summary>
    public static async Task<bool> IsReviewLockedAsync(LearnerDbContext db, string? contentAttemptId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(contentAttemptId)) return false;
        var type = MockExamContentService.BundleMockType;
        var mockAttemptIds = await db.MockSectionAttempts.AsNoTracking()
            .Where(s => s.ContentAttemptId == contentAttemptId
                && db.MockAttempts.Any(a => a.Id == s.MockAttemptId && a.MockType == type))
            .Select(s => s.MockAttemptId)
            .ToListAsync(ct);
        var writingSubmissionId = Guid.TryParse(contentAttemptId, out var guid) ? guid : (Guid?)null;
        var sittingIds = await db.MockExamSections.AsNoTracking()
            .Where(s => s.ContentAttemptId == contentAttemptId
                || (writingSubmissionId != null && s.WritingSubmissionId == writingSubmissionId))
            .Select(s => s.SittingId)
            .ToListAsync(ct);
        if (mockAttemptIds.Count == 0 && sittingIds.Count == 0) return false;
        var open = MockExamSittingStates.Active.ToArray();
        return await db.MockExamSittings.AsNoTracking().AnyAsync(s =>
            (mockAttemptIds.Contains(s.MockAttemptId!) || sittingIds.Contains(s.Id)) && open.Contains(s.State), ct);
    }

    /// <summary>The <c>contentAttemptId</c> as a review-lock error, when it is locked.</summary>
    public static async Task EnsureReviewOpenAsync(LearnerDbContext db, string? contentAttemptId, CancellationToken ct)
    {
        if (await IsReviewLockedAsync(db, contentAttemptId, ct))
        {
            throw ApiException.Forbidden("mock_exam_review_locked",
                "Answers and feedback for this Mock Exam open when your whole Mock is complete.");
        }
    }
}

/// <summary>
/// Endpoint filter for any route that reveals answers, keys, explanations or feedback of a content attempt (route value
/// <c>attemptId</c>, <c>submissionId</c>, <c>examId</c> or <c>id</c>): refused while that attempt belongs to an unfinished Mock Exam
/// sitting.
/// </summary>
public sealed class MockExamReviewLockFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var values = context.HttpContext.Request.RouteValues;
        var id = (values.TryGetValue("attemptId", out var a) ? a : null)
            ?? (values.TryGetValue("submissionId", out var s) ? s : null)
            ?? (values.TryGetValue("examId", out var e) ? e : null)
            ?? (values.TryGetValue("id", out var i) ? i : null);
        if (id?.ToString() is { Length: > 0 } contentId)
        {
            var db = context.HttpContext.RequestServices.GetRequiredService<LearnerDbContext>();
            await MockExamPaperAccess.EnsureReviewOpenAsync(db, contentId, context.HttpContext.RequestAborted);
        }
        return await next(context);
    }
}

public static class MockExamReviewLockExtensions
{
    /// <summary>Closes the route while its content attempt belongs to an unfinished Mock Exam sitting.</summary>
    public static TBuilder WithMockExamReviewLock<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder
        => builder.AddEndpointFilter(new MockExamReviewLockFilter());
}

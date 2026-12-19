using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Assessment;
using OetLearner.Api.Services.Reading;

namespace OetLearner.Api.Endpoints;

public static class ReadingPathwayEndpoints
{
    public static IEndpointRouteBuilder MapReadingPathwayEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/reading-pathway")
            .RequireAuthorization("LearnerOnly")
            .RequireRateLimiting("PerUser");

        // §23.1 Pathway
        group.MapGet("/profile", async (HttpContext http, LearnerDbContext db, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            var profile = await db.LearnerReadingProfiles.AsNoTracking()
                .FirstOrDefaultAsync(p => p.UserId == userId, ct);
            return Results.Ok(ToProfileResponse(userId, profile));
        });

        group.MapGet("/pathway", async (HttpContext http, LearnerDbContext db, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            var profile = await db.LearnerReadingProfiles.AsNoTracking()
                .FirstOrDefaultAsync(p => p.UserId == userId, ct);
            var pathway = await db.LearnerReadingPathways
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.UserId == userId, ct);
            return Results.Ok(ToPathwayResponse(profile, pathway));
        });

        group.MapGet("/stage", async (HttpContext http, IReadingLearnerPathwayService svc, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            return Results.Ok(await svc.GetCurrentStageAsync(userId, ct));
        });

        // §23.2 Daily plan
        group.MapGet("/plan/today", async (HttpContext http, IDailyPlanService svc, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            await svc.GenerateTodayAsync(userId, ct);
            return Results.Ok(await svc.GetTodayPlanAsync(userId, ct));
        });

        group.MapPost("/plan/items/{id}/start", async (
            Guid id, HttpContext http, LearnerDbContext db, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            var item = await db.ReadingDailyPlanItems.FirstOrDefaultAsync(i => i.Id == id && i.UserId == userId, ct);
            if (item is null) return Results.NotFound();
            item.Status = "in_progress";
            item.StartedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        group.MapPost("/plan/items/{id}/complete", async (
            Guid id, HttpContext http, IDailyPlanService svc, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            await svc.MarkItemCompletedAsync(id, userId, ct);
            return Results.NoContent();
        });

        group.MapPost("/plan/items/{id}/skip", async (
            Guid id, HttpContext http, IDailyPlanService svc, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            await svc.SkipItemAsync(id, userId, "user_skip", ct);
            return Results.NoContent();
        });

        // §23.3 Practice sessions
        group.MapPost("/practice/sessions", async (
            StartPracticeSessionRequest request,
            HttpContext http,
            IPracticeSelectionService selection,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");

            if (request.SessionType is not ("drill" or "wrong_review" or "mock"))
                return new ApiErrorResult(400, "invalid_session_type", "Unsupported Reading practice session type.");

            // Estimate question count from target minutes (~1.2 q/min, minimum 5).
            int targetCount = (int)Math.Clamp(Math.Round(request.TargetMinutes * 1.2), 5, 40);

            string questionIdsJson;
            int questionCount;

            if (request.SessionType == "mock" && request.MockTemplateId.HasValue)
            {
                var ids = await selection.SelectMockQuestionsAsync(userId, request.MockTemplateId.Value, ct);
                if (ids.Count == 0)
                    return new ApiErrorResult(400, "mock_template_unavailable", "Mock template is not available.");
                questionIdsJson = JsonSerializer.Serialize(ids);
                questionCount = ids.Count;
            }
            else if (request.SessionType == "mock")
            {
                return new ApiErrorResult(400, "mock_template_required", "mockTemplateId required");
            }
            else if (request.SessionType == "wrong_review")
            {
                var ids = await selection.SelectWrongAnswerReviewQueueAsync(userId, 10, ct);
                questionIdsJson = JsonSerializer.Serialize(ids);
                questionCount = ids.Count;
            }
            else
            {
                // Drill — returns string IDs from ReadingQuestion.Id
                var ids = await selection.SelectQuestionsForDrillAsync(
                    userId, request.FocusSkill ?? "S1", targetCount, ct);
                questionIdsJson = JsonSerializer.Serialize(ids);
                questionCount = ids.Count;
            }

            var session = new ReadingPracticeSession
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SessionType = request.SessionType,
                FocusSkill = request.FocusSkill,
                QuestionIdsJson = questionIdsJson,
                TotalQuestions = questionCount,
                StartedAt = DateTimeOffset.UtcNow,
            };
            db.ReadingPracticeSessions.Add(session);
            await db.SaveChangesAsync(ct);

            return Results.Ok(new { sessionId = session.Id, questionCount, sessionType = request.SessionType });
        });

        group.MapPost("/practice/sessions/{sessionId}/answers", async (
            Guid sessionId,
            SubmitAnswerRequest request,
            HttpContext http,
            IPracticeSelectionService selection,
            ISkillScoringService scoring,
            IXpService xp,
            IStreakService streak,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");

            var session = await db.ReadingPracticeSessions
                .FirstOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId, ct);
            if (session is null) return Results.NotFound();
            if (session.SessionType is "diagnostic" or "mock")
                return new ApiErrorResult(400, "session_answers_locked", "This session type does not reveal per-question correctness.");
            if (session.CompletedAt is not null)
                return new ApiErrorResult(400, "session_already_submitted", "Session already submitted.");

            var sessionQuestionIds = JsonSerializer.Deserialize<List<string>>(session.QuestionIdsJson) ?? [];
            if (!sessionQuestionIds.Contains(request.QuestionId, StringComparer.OrdinalIgnoreCase))
                return new ApiErrorResult(400, "question_not_in_session", "Question is not part of this session.");

            // ReadingQuestion.Id is a string PK in the canonical authoring schema.
            var questionStringId = request.QuestionId;
            if (!await selection.CanOpenQuestionsAsync(userId, [questionStringId], ct)) return Results.NotFound();
            var question = await db.ReadingQuestions.AsNoTracking()
                .Include(q => q.Part)
                .FirstOrDefaultAsync(q => q.Id == questionStringId, ct);
            if (question is null) return Results.NotFound();

            var attemptQuestionId = StableGuidFromQuestionId(question.Id);

            // Skip duplicate attempts within the same session
            var existing = await db.ReadingQuestionAttempts
                .FirstOrDefaultAsync(a => a.UserId == userId
                    && a.ReadingQuestionId == attemptQuestionId
                    && a.PracticeSessionId == sessionId, ct);

            if (existing is not null)
            {
                if (!string.Equals(existing.SelectedOption, request.SelectedOption, StringComparison.Ordinal))
                    return new ApiErrorResult(409, "answer_already_submitted", "Answer already submitted for this question.");

                return Results.Ok(new AnswerResultResponse(existing.IsCorrect, Explanation: null));
            }

            bool isCorrect = CheckAnswer(question, request.SelectedOption);

            var attempt = new ReadingQuestionAttempt
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ReadingQuestionId = attemptQuestionId,
                PracticeSessionId = sessionId,
                SelectedOption = request.SelectedOption,
                IsCorrect = isCorrect,
                TimeSpentSeconds = request.TimeSpentSeconds,
                AttemptedAt = DateTimeOffset.UtcNow,
                InReviewQueue = !isCorrect,
                NextReviewAt = isCorrect ? null : DateTimeOffset.UtcNow.AddDays(1),
            };
            db.ReadingQuestionAttempts.Add(attempt);
            MergeSkillTag(session, attempt.Id, question.SkillTag ?? "S1");
            await UpdatePracticeErrorBankAsync(userId, question, attempt, isCorrect, db, ct);
            await db.SaveChangesAsync(ct);

            await xp.AwardXpAsync(userId, isCorrect ? XpAmounts.PerCorrectAnswer : XpAmounts.PerQuestionAnswered, "question_answered", ct);
            await streak.RecordActivityAsync(userId, 1, ct);

            return Results.Ok(new AnswerResultResponse(isCorrect, Explanation: null));
        });

        group.MapPost("/practice/sessions/{sessionId}/submit", async (
            Guid sessionId,
            HttpContext http,
            ISkillScoringService scoring,
            IXpService xp,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            var session = await db.ReadingPracticeSessions
                .FirstOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId, ct);
            if (session is null) return Results.NotFound();

            if (session.CompletedAt is not null)
                return Results.Ok(await BuildPracticeSessionSubmitResponseAsync(session, userId, db, ct));

            session.CompletedAt = DateTimeOffset.UtcNow;
            session.DurationSeconds = (int)(DateTimeOffset.UtcNow - session.StartedAt).TotalSeconds;

            var attempts = await db.ReadingQuestionAttempts
                .Where(a => a.PracticeSessionId == sessionId && a.UserId == userId).CountAsync(ct);
            var correct = await db.ReadingQuestionAttempts
                .Where(a => a.PracticeSessionId == sessionId && a.UserId == userId && a.IsCorrect).CountAsync(ct);

            session.Score = correct;
            session.TotalQuestions = Math.Max(session.TotalQuestions ?? 0, attempts);
            await db.SaveChangesAsync(ct);

            await scoring.UpdateSkillScoresAsync(userId, sessionId, ct);
            if (session.SessionType == "mock")
                await xp.AwardXpAsync(userId, XpAmounts.PerMockCompleted, "session_complete", ct);

            return Results.Ok(await BuildPracticeSessionSubmitResponseAsync(session, userId, db, ct));
        });

        group.MapGet("/practice/sessions/{sessionId}/questions", async (
            Guid sessionId, HttpContext http, LearnerDbContext db, IPracticeSelectionService selection, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            var session = await db.ReadingPracticeSessions
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId, ct);
            if (session is null) return Results.NotFound();
            if (session.SessionType is "diagnostic" or "mock")
                return new ApiErrorResult(400, "session_projection_unavailable", "Use the dedicated player for this session type.");

            var questionIds = JsonSerializer.Deserialize<List<string>>(session.QuestionIdsJson) ?? [];
            if (questionIds.Count == 0)
            {
                return Results.Ok(new PracticeSessionQuestionsResponse(
                    SessionId: session.Id,
                    Mode: session.SessionType,
                    FocusSkill: session.FocusSkill,
                    TimeLimitSeconds: null,
                    Questions: [],
                    Passages: []));
            }

            if (!await selection.CanOpenQuestionsAsync(userId, questionIds, ct)) return Results.NotFound();
            var questionOrder = questionIds
                .Select((id, index) => new { id, index })
                .ToDictionary(x => x.id, x => x.index, StringComparer.OrdinalIgnoreCase);

            var questions = await db.ReadingQuestions.AsNoTracking()
                .Include(q => q.Part)
                .Include(q => q.Text)
                .Where(q => questionIds.Contains(q.Id))
                .ToListAsync(ct);

            // A Part A source link gives away the matching answer. Show the whole booklet for every item in the part.
            var bookletIds = questions.Where(q => q.Part?.PartCode == ReadingPartCode.A)
                .Select(q => q.ReadingPartId).Distinct().ToList();
            var texts = await db.ReadingTexts.AsNoTracking()
                .Where(t => bookletIds.Contains(t.ReadingPartId))
                .OrderBy(t => t.DisplayOrder).ToListAsync(ct);
            var booklets = texts.GroupBy(t => t.ReadingPartId)
                .Select(group => new PracticeSessionPassageResponse(
                    group.Key, "Part A",
                    string.Join("", group.Select(t => $"<p><strong>{System.Net.WebUtility.HtmlEncode(t.Title)}</strong></p>{t.BodyHtml}")),
                    (int)ReadingPartCode.A));
            var passages = questions
                .Where(q => q.Part?.PartCode != ReadingPartCode.A && q.Text?.ReadingPartId == q.ReadingPartId)
                .GroupBy(q => q.Text!.Id)
                .Select(group =>
                {
                    var question = group.First();
                    var text = question.Text!;
                    return new
                    {
                        Text = text,
                        PartCode = (int)(question.Part?.PartCode ?? ReadingPartCode.A)
                    };
                })
                .OrderBy(item => item.Text.DisplayOrder)
                .Select(item => new PracticeSessionPassageResponse(
                    Id: item.Text.Id,
                    Title: item.Text.Title,
                    BodyHtml: item.Text.BodyHtml,
                    PartCode: item.PartCode))
                .Concat(booklets)
                .OrderBy(p => p.PartCode)
                .ToList();

            var responseQuestions = questions
                .OrderBy(q => questionOrder.TryGetValue(q.Id, out var index) ? index : int.MaxValue)
                .Select(q => new PracticeSessionQuestionResponse(
                    Id: q.Id,
                    PassageId: q.Part?.PartCode == ReadingPartCode.A ? q.ReadingPartId : q.Text?.Id ?? q.ReadingTextId ?? string.Empty,
                    Stem: q.Stem,
                    Options: ReadingLearnerSafeProjection.ProjectOptionsElement(q.OptionsJson),
                    QuestionType: q.QuestionType.ToString(),
                    PartCode: (int)(q.Part?.PartCode ?? ReadingPartCode.A),
                    SkillCode: q.SkillTag))
                .ToList();

            return Results.Ok(new PracticeSessionQuestionsResponse(
                SessionId: session.Id,
                Mode: session.SessionType,
                FocusSkill: session.FocusSkill,
                TimeLimitSeconds: null,
                Questions: responseQuestions,
                Passages: passages));
        });

        group.MapGet("/practice/sessions/{sessionId}", async (
            Guid sessionId, HttpContext http, LearnerDbContext db, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            var session = await db.ReadingPracticeSessions
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId, ct);
            return session is null ? Results.NotFound() : Results.Ok(session);
        });

        group.MapGet("/questions/{questionId}/explanation", async (
            string questionId,
            string? wrongOption,
            string? language,
            HttpContext http,
            IReadingExplanationService explanationSvc,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            _ = (userId, questionId, wrongOption, language, explanationSvc, ct);
            return new ApiErrorResult(410, "explanation_route_disabled", "Explanations are available only through submitted attempt review.");
        });

        // §23.4 Mocks
        group.MapGet("/mocks", async (LearnerDbContext db, CancellationToken ct) =>
        {
            var mocks = await db.ReadingMockTemplates.AsNoTracking()
                .Where(m => m.IsPublished).ToListAsync(ct);
            return Results.Ok(mocks);
        });

        group.MapPost("/mocks/start", async (
            StartPracticeSessionRequest request,
            HttpContext http,
            IPracticeSelectionService selection,
            IAssessmentScoreConversionService scoreConversion,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            if (!request.MockTemplateId.HasValue)
                return new ApiErrorResult(400, "mock_template_required", "mockTemplateId required");

            // Returns List<Guid> (ReadingMockTemplate question IDs)
            var questionIds = await selection.SelectMockQuestionsAsync(userId, request.MockTemplateId.Value, ct);
            if (questionIds.Count == 0)
                return new ApiErrorResult(400, "mock_template_unavailable", "Mock template is not available.");
            var scoreConversionAtStart = await scoreConversion.ResolveAsync(
                "reading",
                rawScore: 0,
                scopeKey: "default",
                cancellationToken: ct);
            var scoreConversionSnapshot = AssessmentScoreConversionSnapshot
                .Capture(scoreConversionAtStart)
                .Serialize();
            var session = new ReadingPracticeSession
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SessionType = "mock",
                QuestionIdsJson = JsonSerializer.Serialize(questionIds),
                TotalQuestions = questionIds.Count,
                StartedAt = DateTimeOffset.UtcNow,
                MetadataJson = JsonSerializer.Serialize(new
                {
                    scoreConversionSnapshotJson = scoreConversionSnapshot,
                    scoreConversionTableVersionKey = scoreConversionAtStart.TableVersionKey,
                }),
            };
            db.ReadingPracticeSessions.Add(session);
            await db.SaveChangesAsync(ct);
            if (questionIds.Count == OetScoring.ListeningReadingRawMax
                && scoreConversionAtStart.TableId is not null
                && scoreConversionAtStart.IsAvailable)
                await scoreConversion.MarkUsedAsync(scoreConversionAtStart.TableId, ct);
            return Results.Ok(new { sessionId = session.Id, questionCount = questionIds.Count, timeLimitMinutes = 60 });
        });

        group.MapGet("/mocks/sessions/{sessionId}/results", async (
            Guid sessionId,
            HttpContext http,
            IAssessmentScoreConversionService scoreConversion,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            var session = await db.ReadingPracticeSessions.AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId, ct);
            if (session is null || session.SessionType != "mock" || session.CompletedAt is null) return Results.NotFound();

            var questionIds = JsonSerializer.Deserialize<List<Guid>>(session.QuestionIdsJson) ?? [];
            var questionOrderById = questionIds
                .Select((questionId, index) => new { questionId, index })
                .ToDictionary(item => item.questionId, item => item.index);
            var questionIdStrings = PracticeSelectionService.MockQuestionKeys(questionIds);
            var questionParts = await (
                from question in db.ReadingQuestions.AsNoTracking()
                join part in db.ReadingParts.AsNoTracking()
                    on question.ReadingPartId equals part.Id
                where questionIdStrings.Contains(question.Id)
                select new
                {
                    question.Id,
                    part.PartCode,
                    question.Points,
                    question.DisplayOrder,
                    question.QuestionType,
                    question.SkillTag,
                    question.Stem,
                    question.CorrectAnswerJson,
                    question.OptionDistractorsJson,
                }).ToListAsync(ct);
            if (questionParts.Select(q => Guid.Parse(q.Id)).Distinct().Count() != questionParts.Count)
                return Results.NotFound();
            // The stored, validated "Source Evidence & Reasoning" only. The legacy explanation / evidence strings on the question
            // are key-only placeholders and are never sent to a candidate (owner brief 21 Oct 2026).
            var reasoningQuestions = await db.ReadingQuestions.AsNoTracking()
                .Where(question => questionIdStrings.Contains(question.Id))
                .ToListAsync(ct);
            var partCodeByQuestionId = questionParts.ToDictionary(question => question.Id, question => question.PartCode.ToString());
            var reasoning = await ReadingReasoningReader.LoadCurrentAsync(
                db,
                reasoningQuestions.Select(question => (question, partCodeByQuestionId[question.Id])),
                ct);
            var questionAttempts = await db.ReadingQuestionAttempts.AsNoTracking()
                .Where(attempt => attempt.UserId == userId
                    && attempt.PracticeSessionId == sessionId
                    && questionIds.Contains(attempt.ReadingQuestionId))
                .ToListAsync(ct);
            var attemptsByQuestionId = questionAttempts
                .GroupBy(attempt => attempt.ReadingQuestionId)
                .ToDictionary(group => group.Key, group => group.OrderByDescending(attempt => attempt.AttemptedAt).First());
            var partBreakdown = questionParts
                .GroupBy(question => question.PartCode)
                .OrderBy(group => group.Key)
                .Select(group =>
                {
                    var scored = group.Select(question =>
                    {
                        var hasQuestionId = Guid.TryParse(question.Id, out var parsedId);
                        var answer = hasQuestionId && attemptsByQuestionId.TryGetValue(parsedId, out var saved)
                            ? saved
                            : null;
                        var answered = answer is not null
                            && !answer.IsUnknown
                            && !string.IsNullOrWhiteSpace(answer.SelectedOption);
                        var correct = answered && answer!.IsCorrect;
                        return new
                        {
                            question.Points,
                            correct,
                            answered,
                            timeSeconds = answer?.TimeSpentSeconds ?? 0,
                        };
                    }).ToList();
                    return new MockPartBreakdownResponse(
                        PartCode: group.Key.ToString(),
                        RawScore: scored.Where(item => item.correct).Sum(item => item.Points),
                        MaxRawScore: scored.Sum(item => item.Points),
                        CorrectCount: scored.Count(item => item.correct),
                        IncorrectCount: scored.Count(item => item.answered && !item.correct),
                        UnansweredCount: scored.Count(item => !item.answered),
                        AccuracyPercentage: scored.Count == 0
                            ? 0m
                            : Math.Round(scored.Count(item => item.correct) * 100m / scored.Count, 1));
                })
                .ToList();
            var itemReview = questionParts
                .OrderBy(question => Guid.TryParse(question.Id, out var parsedId)
                    && questionOrderById.TryGetValue(parsedId, out var index)
                    ? index
                    : int.MaxValue)
                .ThenBy(question => question.DisplayOrder)
                .Select(question =>
                {
                    var hasQuestionId = Guid.TryParse(question.Id, out var parsedId);
                    var answer = hasQuestionId && attemptsByQuestionId.TryGetValue(parsedId, out var saved)
                        ? saved
                        : null;
                    var isUnanswered = answer is null
                        || answer.IsUnknown
                        || string.IsNullOrWhiteSpace(answer.SelectedOption);
                    var isCorrect = !isUnanswered && answer!.IsCorrect;
                    return new MockReviewItemResponse(
                        QuestionId: question.Id,
                        PartCode: question.PartCode.ToString(),
                        Number: question.DisplayOrder,
                        QuestionType: question.QuestionType.ToString(),
                        Stem: question.Stem,
                        LearnerAnswer: isUnanswered ? null : answer!.SelectedOption,
                        CorrectAnswer: DecodeMockAnswer(question.CorrectAnswerJson),
                        IsCorrect: isCorrect,
                        IsUnanswered: isUnanswered,
                        PointsEarned: isCorrect ? question.Points : 0,
                        MaxPoints: question.Points,
                        ErrorCategory: isUnanswered
                            ? "unanswered"
                            : isCorrect
                                ? null
                                : ClassifyMockReadingError(
                                    question.QuestionType,
                                    answer!.SelectedOption,
                                    DecodeMockAnswer(question.CorrectAnswerJson),
                                    question.OptionDistractorsJson,
                                    question.SkillTag),
                        Explanation: reasoning.TryGetValue(question.Id, out var stored) ? $"{stored.Meaning} {stored.WhyCorrect}" : null,
                        Evidence: reasoning.TryGetValue(question.Id, out var storedEvidence) ? storedEvidence.SourceEvidence : null);
                })
                .ToList();
            itemReview = MockResultReviewOrdering.Prioritize(itemReview);
            var errorSummary = itemReview
                .Where(item => !string.IsNullOrWhiteSpace(item.ErrorCategory))
                .GroupBy(item => item.ErrorCategory!, StringComparer.Ordinal)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => new MockErrorSummaryResponse(
                    ErrorCategory: group.Key,
                    Count: group.Count(),
                    QuestionIds: group.Select(item => item.QuestionId).ToList()))
                .ToList();
            var nextStep = MockNextStepRouteResolver.BuildReading(itemReview);
            var routesByCategory = errorSummary.ToDictionary(
                summary => summary.ErrorCategory,
                summary => MockNextStepRouteResolver.Reading(
                    itemReview.FirstOrDefault(item => item.ErrorCategory == summary.ErrorCategory)?.PartCode),
                StringComparer.Ordinal);
            await MockStudyPlanService.SeedRemediationItemsAsync(
                db,
                userId,
                "reading",
                errorSummary,
                "/reading/practice",
                routesByCategory,
                sourceKey: sessionId.ToString("N"),
                ct);
            var rawScore = session.Score ?? 0;
            var scoreConversionSnapshot = ReadScoreConversionSnapshot(session.MetadataJson);
            var conversion = await AssessmentScoreConversionSnapshotResolver.ResolveAsync(
                scoreConversion,
                "reading",
                rawScore,
                scoreConversionSnapshot,
                legacyTableId: null,
                scopeKey: "default",
                cancellationToken: ct);
            var hasApprovedConversion = session.TotalQuestions == OetScoring.ListeningReadingRawMax
                && conversion.ConvertedScore.HasValue
                && !string.IsNullOrWhiteSpace(conversion.TableVersionKey)
                && conversion.Passed.HasValue;
            var timeSections = partBreakdown
                .Select(part =>
                {
                    var seconds = questionParts
                        .Where(question => question.PartCode.ToString() == part.PartCode)
                        .Select(question => Guid.TryParse(question.Id, out var parsedId)
                            && attemptsByQuestionId.TryGetValue(parsedId, out var saved)
                            ? (long)Math.Max(0, saved.TimeSpentSeconds)
                            : 0L)
                        .Sum();
                    return new MockTimeUsedSectionResponse(part.PartCode, ToMilliseconds(seconds));
                })
                .ToList();
            var summedSeconds = timeSections
                .Where(section => section.ElapsedMilliseconds is > 0)
                .Sum(section => (long)(section.ElapsedMilliseconds!.Value / 1000));
            var totalMilliseconds = session.DurationSeconds is > 0
                ? ToMilliseconds(session.DurationSeconds.Value)
                : ToMilliseconds(summedSeconds);

            return Results.Ok(new MockSessionResultResponse(
                Score: rawScore,
                TotalQuestions: session.TotalQuestions ?? 0,
                DurationSeconds: session.DurationSeconds,
                ScaledScore: hasApprovedConversion ? conversion.ConvertedScore : null,
                PartBreakdown: partBreakdown,
                TimeUsed: new MockTimeUsedResponse(totalMilliseconds, timeSections),
                ItemReview: itemReview,
                ErrorSummary: errorSummary,
                NextStep: nextStep,
                StudyPlanRoute: errorSummary.Count > 0 ? "/study-plan" : null,
                ScoreConversionTableVersionKey: hasApprovedConversion ? conversion.TableVersionKey : null,
                ScoreConversionPassed: hasApprovedConversion ? conversion.Passed : null,
                ScoreConversionGrade: hasApprovedConversion ? conversion.Grade : null));
        });

        // §23.5 Lessons + Strategies
        group.MapGet("/lessons", async (
            HttpContext http,
            ILessonService lessonSvc,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            var lessons = await lessonSvc.GetLessonsAsync(ct);
            var lessonIds = lessons.Select(l => l.Id).ToList();
            var progressByLessonId = await db.LearnerLessonProgresses.AsNoTracking()
                .Where(p => p.UserId == userId && lessonIds.Contains(p.LessonId))
                .ToDictionaryAsync(p => p.LessonId, ct);
            return Results.Ok(lessons.Select(lesson => new
            {
                lesson,
                progress = progressByLessonId.GetValueOrDefault(lesson.Id)
            }));
        });

        group.MapGet("/lessons/{slug}", async (
            string slug, HttpContext http, ILessonService lessonSvc,
            LearnerDbContext db, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            var lesson = await lessonSvc.GetLessonAsync(slug, ct);
            if (lesson is null) return Results.NotFound();
            var progress = await db.LearnerLessonProgresses
                .FirstOrDefaultAsync(p => p.UserId == userId && p.LessonId == lesson.Id, ct);
            return Results.Ok(new { lesson, progress });
        });

        group.MapPost("/lessons/{slug}/progress", async (
            string slug,
            LessonProgressRequest request,
            HttpContext http,
            ILessonService lessonSvc,
            LearnerDbContext db,
            IXpService xp,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            var lesson = await db.ReadingLessons.FirstOrDefaultAsync(l => l.Slug == slug, ct);
            if (lesson is null) return Results.NotFound();

            var progress = await lessonSvc.UpdateProgressAsync(userId, lesson.Id,
                new LessonProgressUpdate(
                    request.VideoWatched, request.BodyRead,
                    request.Drill1Completed, request.Drill2Completed, request.Drill3Completed,
                    request.QuizScore), ct);

            if (progress.CompletedAt.HasValue)
                await xp.AwardXpAsync(userId, XpAmounts.PerLessonCompleted, "lesson_completed", ct);

            return Results.Ok(progress);
        });

        group.MapGet("/strategies", async (
            string? category, string? stage, IStrategyService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetStrategiesAsync(category, stage, ct)));

        group.MapGet("/strategies/{slug}", async (
            string slug, HttpContext http, IStrategyService svc, LearnerDbContext db, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            var strategy = await svc.GetStrategyAsync(slug, ct);
            if (strategy is null) return Results.NotFound();
            var progress = await svc.GetProgressAsync(userId, strategy.Id, ct);
            return Results.Ok(new { strategy, progress });
        });

        group.MapPost("/strategies/{slug}/mark-read", async (
            string slug, HttpContext http, IStrategyService svc, LearnerDbContext db, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            var strategy = await db.ReadingStrategies.FirstOrDefaultAsync(s => s.Slug == slug, ct);
            if (strategy is null) return Results.NotFound();
            await svc.MarkReadAsync(userId, strategy.Id, ct);
            return Results.NoContent();
        });

        // §23.6 Vocabulary
        group.MapGet("/vocab", async (HttpContext http, LearnerDbContext db, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            var items = await db.LearnerVocabularyItems
                .AsNoTracking()
                .Where(v => v.UserId == userId)
                .ToListAsync(ct);
            return Results.Ok(items);
        });

        group.MapPost("/vocab", async (
            VocabAddRequest request, HttpContext http, IReadingVocabularyService svc, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            try
            {
                var item = await svc.AddWordAsync(userId, request.Word, request.Source, ct);
                return Results.Ok(item);
            }
            catch (VocabularyGenerationUnavailableException ex)
            {
                return new ApiErrorResult(503, "vocabulary_generation_unavailable", "A vocabulary definition is unavailable. No stub card was stored. Try again later.") { Exception = ex };
            }
        });

        group.MapGet("/vocab/due", async (HttpContext http, IReadingVocabularyService svc, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            var due = await svc.GetDueForReviewAsync(userId, ct);
            return Results.Ok(due);
        });

        group.MapPost("/vocab/{itemId}/review", async (
            Guid itemId, VocabReviewRequest request, HttpContext http, IReadingVocabularyService svc, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            var updated = await svc.SubmitReviewAsync(itemId, userId, request.Quality, ct);
            return Results.Ok(updated);
        });

        group.MapDelete("/vocab/{itemId}", async (
            Guid itemId, HttpContext http, LearnerDbContext db, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            var item = await db.LearnerVocabularyItems
                .FirstOrDefaultAsync(v => v.Id == itemId && v.UserId == userId, ct);
            if (item is null) return Results.NotFound();
            db.LearnerVocabularyItems.Remove(item);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        group.MapGet("/vocab/lists", async (LearnerDbContext db, CancellationToken ct) =>
            Results.Ok(await db.VocabularyLists.AsNoTracking().Where(l => l.IsPublished).ToListAsync(ct)));

        group.MapPost("/vocab/lists/{listIdOrSlug}/subscribe", async (
            string listIdOrSlug, HttpContext http, IReadingVocabularyService svc, LearnerDbContext db, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            Guid listId;
            if (!Guid.TryParse(listIdOrSlug, out listId))
            {
                var resolved = await db.VocabularyLists.AsNoTracking()
                    .Where(l => l.Slug == listIdOrSlug && l.IsPublished)
                    .Select(l => (Guid?)l.Id)
                    .FirstOrDefaultAsync(ct);
                if (resolved is null) return Results.NotFound();
                listId = resolved.Value;
            }
            await svc.SubscribeToListAsync(userId, listId, ct);
            return Results.NoContent();
        });

        group.MapGet("/vocab/stats", async (HttpContext http, IReadingVocabularyService svc, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            return Results.Ok(await svc.GetStatsAsync(userId, ct));
        });

        // §23.7 Analytics
        group.MapGet("/stats/dashboard", async (
            HttpContext http,
            ISkillScoringService scoring,
            IStreakService streak,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            var skillScores = await scoring.GetCurrentScoresAsync(userId, ct);
            var streakStatus = await streak.GetStreakStatusAsync(userId, ct);
            var profile = await db.LearnerReadingProfiles.AsNoTracking()
                .FirstOrDefaultAsync(p => p.UserId == userId, ct);
            return Results.Ok(new
            {
                skillScores,
                streakStatus,
                predictedScore = profile?.PredictedScore,
                readinessScore = profile?.CurrentReadinessScore,
            });
        });

        group.MapGet("/stats/skills", async (
            HttpContext http, ISkillScoringService scoring, LearnerDbContext db, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            var scores = await scoring.GetCurrentScoresAsync(userId, ct);
            var baselines = await db.LearnerSkillScores.AsNoTracking()
                .Where(s => s.UserId == userId)
                .ToDictionaryAsync(s => s.SkillCode, s => s.DiagnosticScore, ct);
            return Results.Ok(new { current = scores, baseline = baselines });
        });

        group.MapGet("/stats/history", async (HttpContext http, LearnerDbContext db, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            var mocks = await db.ReadingPracticeSessions.AsNoTracking()
                .Where(s => s.UserId == userId && s.SessionType == "mock" && s.CompletedAt != null)
                .OrderBy(s => s.CompletedAt)
                .Select(s => new { s.Id, s.Score, s.TotalQuestions, s.CompletedAt })
                .ToListAsync(ct);
            return Results.Ok(mocks);
        });

        group.MapGet("/stats/readiness", async (HttpContext http, LearnerDbContext db, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            var profile = await db.LearnerReadingProfiles.AsNoTracking()
                .FirstOrDefaultAsync(p => p.UserId == userId, ct);
            return Results.Ok(profile?.CurrentReadinessScore ?? 0);
        });

        group.MapGet("/stats/calendar", async (HttpContext http, LearnerDbContext db, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            var cutoff = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-90));
            var streaks = await db.StreakRecords.AsNoTracking()
                .Where(s => s.UserId == userId && s.Date >= cutoff)
                .ToListAsync(ct);
            return Results.Ok(streaks);
        });

        // §23.8 Community
        group.MapGet("/questions/{questionId}/comments", async (
            string questionId, LearnerDbContext db, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(questionId))
                return new ApiErrorResult(400, "invalid_question_id", "questionId is required.");

            var questionGuid = StableGuidFromQuestionId(questionId);

            var comments = await db.ReadingQuestionDiscussionComments.AsNoTracking()
                .Where(c => c.ReadingQuestionId == questionGuid && !c.IsHidden)
                .OrderByDescending(c => c.Upvotes)
                .ThenByDescending(c => c.CreatedAt)
                .Select(c => new
                {
                    c.Id,
                    c.UserId,
                    UserDisplayName = c.IsFromTutor ? "OET Tutor" : "Learner",
                    c.Body,
                    c.Upvotes,
                    IsExpert = c.IsFromTutor,
                    c.CreatedAt
                })
                .ToListAsync(ct);
            return Results.Ok(comments);
        });

        group.MapPost("/questions/{questionId}/comments", async (
            string questionId,
            PostCommentRequest request,
            HttpContext http,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            if (string.IsNullOrWhiteSpace(questionId))
                return new ApiErrorResult(400, "invalid_question_id", "questionId is required.");
            var body = request.Body?.Trim() ?? "";
            if (body.Length == 0)
                return new ApiErrorResult(400, "empty_comment", "Comment body is required.");
            if (body.Length > 2000)
                return new ApiErrorResult(400, "comment_too_long", "Comment body must be 2000 characters or fewer.");

            var questionGuid = StableGuidFromQuestionId(questionId);

            var comment = new ReadingQuestionDiscussionComment
            {
                Id = Guid.NewGuid(),
                ReadingQuestionId = questionGuid,
                UserId = userId,
                Body = body,
                CreatedAt = DateTimeOffset.UtcNow,
            };
            db.ReadingQuestionDiscussionComments.Add(comment);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/v1/reading-pathway/questions/{questionId}/comments/{comment.Id}", new
            {
                comment.Id,
                comment.UserId,
                UserDisplayName = "Learner",
                comment.Body,
                comment.Upvotes,
                IsExpert = false,
                comment.CreatedAt
            });
        });

        group.MapPost("/questions/{questionId}/comments/{commentId}/upvote", async (
            string questionId, Guid commentId, LearnerDbContext db, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(questionId))
                return new ApiErrorResult(400, "invalid_question_id", "questionId is required.");

            var questionGuid = StableGuidFromQuestionId(questionId);
            var comment = await db.ReadingQuestionDiscussionComments
                .FirstOrDefaultAsync(c => c.Id == commentId && c.ReadingQuestionId == questionGuid && !c.IsHidden, ct);
            if (comment is null) return Results.NotFound();
            comment.Upvotes++;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { upvotes = comment.Upvotes });
        });

        // §23.9 AI passage Q&A
        group.MapPost("/ai/passage-qna", async (
            PassageQnaRequest request,
            HttpContext http,
            IReadingPassageQnaService qnaService,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            try
            {
                return Results.Ok(await qnaService.AskAsync(userId, request, ct));
            }
            catch (ReadingPassageQnaUnavailableException)
            {
                return new ApiErrorResult(409, "grounded_passage_qna_unavailable", "A grounded passage answer is unavailable; the submitted result and marks are unchanged.");
            }
            catch (ReadingPassageQnaSessionLimitException)
            {
                return new ApiErrorResult(429, "passage_qna_session_limit", "This passage Q&A session has reached its turn limit.");
            }
            catch (ArgumentException ex)
            {
                return new ApiErrorResult(400, "invalid_passage_qna_request", ApiErrorResult.SafeMessage(ex, "The passage Q&A request is invalid.")) { Exception = ex };
            }
        })
        .RequireRateLimiting("AiInteractive");

        return app;
    }

    /// <summary>
    /// Grades a single answer against a ReadingQuestion.
    /// For MCQ types, compares the selected key against CorrectAnswerJson.
    /// For short-answer types, also consults AcceptedSynonymsJson.
    /// </summary>
    private static bool CheckAnswer(ReadingQuestion q, string selected)
    {
        if (string.IsNullOrWhiteSpace(selected)) return false;

        // MCQ types: CorrectAnswerJson is a quoted option key e.g. "\"A\""
        if (q.QuestionType is ReadingQuestionType.MultipleChoice3 or ReadingQuestionType.MultipleChoice4)
        {
            var correctRaw = q.CorrectAnswerJson.Trim();
            // Strip surrounding quotes if present (stored as JSON string)
            if (correctRaw.StartsWith("\"") && correctRaw.EndsWith("\"") && correctRaw.Length >= 2)
                correctRaw = correctRaw[1..^1];
            return string.Equals(correctRaw, selected, StringComparison.OrdinalIgnoreCase);
        }

        // Short-answer / sentence-completion: check canonical answer then synonyms
        var canonical = q.CorrectAnswerJson.Trim();
        if (canonical.StartsWith("\"") && canonical.EndsWith("\"") && canonical.Length >= 2)
            canonical = canonical[1..^1];

        if (string.Equals(canonical.Trim(), selected.Trim(), StringComparison.OrdinalIgnoreCase))
            return true;

        if (!string.IsNullOrEmpty(q.AcceptedSynonymsJson))
        {
            try
            {
                var synonyms = JsonSerializer.Deserialize<List<string>>(q.AcceptedSynonymsJson) ?? [];
                return synonyms.Any(s => string.Equals(s.Trim(), selected.Trim(), StringComparison.OrdinalIgnoreCase));
            }
            catch (JsonException) { /* ignore malformed JSON */ }
        }

        // MatchingTextReference: CorrectAnswerJson may be an array ["1","3"]
        if (q.QuestionType == ReadingQuestionType.MatchingTextReference
            && q.CorrectAnswerJson.TrimStart().StartsWith("["))
        {
            try
            {
                var arr = JsonSerializer.Deserialize<List<string>>(q.CorrectAnswerJson) ?? [];
                return arr.Any(s => string.Equals(s.Trim(), selected.Trim(), StringComparison.OrdinalIgnoreCase));
            }
            catch (JsonException) { /* ignore */ }
        }

        return false;
    }

    private static async Task<PracticeSessionSubmitResponse> BuildPracticeSessionSubmitResponseAsync(
        ReadingPracticeSession session,
        string userId,
        LearnerDbContext db,
        CancellationToken ct)
    {
        var attempts = await db.ReadingQuestionAttempts.AsNoTracking()
            .Where(a => a.PracticeSessionId == session.Id && a.UserId == userId)
            .CountAsync(ct);
        var correct = await db.ReadingQuestionAttempts.AsNoTracking()
            .Where(a => a.PracticeSessionId == session.Id && a.UserId == userId && a.IsCorrect)
            .CountAsync(ct);
        var totalQuestions = Math.Max(session.TotalQuestions ?? 0, attempts);

        return new PracticeSessionSubmitResponse(
            SessionId: session.Id,
            Score: session.Score ?? correct,
            TotalQuestions: totalQuestions,
            DurationSeconds: session.DurationSeconds,
            ScaledScore: null);
    }

    private static ReadingProfileResponse ToProfileResponse(string userId, LearnerReadingProfile? profile)
    {
        if (profile is null)
        {
            return new ReadingProfileResponse(
                UserId: userId,
                CurrentStage: "foundation",
                TargetBand: null,
                ExamDate: null,
                HoursPerWeek: null,
                Profession: null,
                HasTakenBefore: false,
                PreviousScore: null,
                SelfRatedSpeed: null,
                SelfRatedVocabulary: null,
                ReadinessScore: null,
                PredictedScore: null,
                OnboardingCompletedAt: null,
                PathwayGeneratedAt: null,
                WeeksRemaining: null,
                DiagnosticCompleted: true);
        }

        int? weeksRemaining = profile.ExamDate.HasValue
            ? Math.Max(0, (int)Math.Ceiling((profile.ExamDate.Value - DateTimeOffset.UtcNow).TotalDays / 7))
            : null;

        return new ReadingProfileResponse(
            UserId: profile.UserId,
            CurrentStage: profile.CurrentStage,
            TargetBand: profile.TargetBand,
            ExamDate: profile.ExamDate,
            HoursPerWeek: profile.HoursPerWeek,
            Profession: profile.Profession,
            HasTakenBefore: profile.HasTakenBefore,
            PreviousScore: profile.PreviousScore,
            SelfRatedSpeed: profile.SelfRatedSpeed,
            SelfRatedVocabulary: profile.SelfRatedVocabulary,
            ReadinessScore: profile.CurrentReadinessScore,
            PredictedScore: profile.PredictedScore,
            OnboardingCompletedAt: profile.OnboardingCompletedAt,
            PathwayGeneratedAt: profile.PathwayGeneratedAt,
            WeeksRemaining: weeksRemaining,
            DiagnosticCompleted: true);
    }

    private static ReadingPathwayResponse ToPathwayResponse(LearnerReadingProfile? profile, LearnerReadingPathway? pathway)
    {
        var weeks = new List<ReadingPathwayWeekResponse>();
        if (!string.IsNullOrWhiteSpace(pathway?.WeeksJson))
        {
            try
            {
                weeks = JsonSerializer.Deserialize<List<ReadingPathwayWeekResponse>>(pathway.WeeksJson) ?? [];
            }
            catch (JsonException)
            {
                weeks = [];
            }
        }

        var currentWeek = weeks.FirstOrDefault(w => !w.IsCompleted)?.WeekNumber
            ?? (weeks.Count > 0 ? weeks.Count : 0);
        var weeksRemaining = weeks.Count > 0
            ? Math.Max(0, weeks.Count(w => !w.IsCompleted))
            : profile?.ExamDate is null
                ? 0
                : Math.Max(0, (int)Math.Ceiling((profile.ExamDate.Value - DateTimeOffset.UtcNow).TotalDays / 7));

        return new ReadingPathwayResponse(
            CurrentStage: profile?.CurrentStage ?? "foundation",
            TotalWeeks: pathway?.TotalWeeks ?? weeks.Count,
            CurrentWeek: currentWeek,
            WeeksRemaining: weeksRemaining,
            ReadinessScore: profile?.CurrentReadinessScore ?? 0,
            PredictedScore: profile?.PredictedScore,
            GeneratedAt: pathway?.GeneratedAt,
            Weeks: weeks);
    }

    private static Guid StableGuidFromQuestionId(string questionId)
    {
        if (Guid.TryParse(questionId, out var parsed)) return parsed;
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(questionId));
        Span<byte> guidBytes = stackalloc byte[16];
        bytes.AsSpan(0, 16).CopyTo(guidBytes);
        return new Guid(guidBytes);
    }

    private static void MergeSkillTag(ReadingPracticeSession session, Guid attemptId, string skillTag)
    {
        var skillTagMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(session.MetadataJson) && session.MetadataJson != "{}")
        {
            try
            {
                using var doc = JsonDocument.Parse(session.MetadataJson);
                if (doc.RootElement.TryGetProperty("skillTagMap", out var mapEl)
                    && mapEl.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in mapEl.EnumerateObject())
                        skillTagMap[prop.Name] = prop.Value.GetString() ?? "S1";
                }
            }
            catch (JsonException)
            {
                skillTagMap.Clear();
            }
        }

        skillTagMap[attemptId.ToString()] = skillTag;
        session.MetadataJson = JsonSerializer.Serialize(new { skillTagMap });
    }

    private static async Task UpdatePracticeErrorBankAsync(
        string userId,
        ReadingQuestion question,
        ReadingQuestionAttempt attempt,
        bool isCorrect,
        LearnerDbContext db,
        CancellationToken ct)
    {
        var entry = await db.ReadingErrorBankEntries
            .FirstOrDefaultAsync(e => e.UserId == userId && e.ReadingQuestionId == question.Id, ct);
        var now = DateTimeOffset.UtcNow;

        if (isCorrect)
        {
            if (entry is { IsResolved: false })
            {
                entry.IsResolved = true;
                entry.ResolvedAt = now;
                entry.ResolvedReason = "answered_correctly";
            }

            return;
        }

        if (entry is null)
        {
            entry = new ReadingErrorBankEntry
            {
                Id = Guid.NewGuid().ToString("N"),
                UserId = userId,
                ReadingQuestionId = question.Id,
                PaperId = question.Part?.PaperId ?? question.ReadingPartId,
                PartCode = question.Part?.PartCode ?? ReadingPartCode.A,
                LastWrongAttemptId = attempt.Id.ToString(),
                FirstSeenWrongAt = now,
                LastSeenWrongAt = now,
                TimesWrong = 1,
                IsResolved = false
            };
            db.ReadingErrorBankEntries.Add(entry);
            return;
        }

        entry.LastWrongAttemptId = attempt.Id.ToString();
        entry.LastSeenWrongAt = now;
        entry.TimesWrong += 1;
        entry.PaperId = question.Part?.PaperId ?? question.ReadingPartId;
        entry.PartCode = question.Part?.PartCode ?? ReadingPartCode.A;
        entry.IsResolved = false;
        entry.ResolvedAt = null;
        entry.ResolvedReason = null;
    }

    private static async Task<int> GetRoadmapWeeksAsync(string userId, LearnerDbContext db, CancellationToken ct)
    {
        var pathway = await db.LearnerReadingPathways.AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == userId, ct);
        return pathway?.TotalWeeks ?? 0;
    }

    private static int? ToMilliseconds(long seconds)
    {
        if (seconds <= 0) return null;
        var milliseconds = seconds >= int.MaxValue / 1000L
            ? int.MaxValue
            : seconds * 1000L;
        return (int)milliseconds;
    }

    private static string? DecodeMockAnswer(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind switch
            {
                JsonValueKind.String => document.RootElement.GetString(),
                JsonValueKind.Array => string.Join(", ", document.RootElement.EnumerateArray()
                    .Select(value => value.ValueKind == JsonValueKind.String
                        ? value.GetString()
                        : value.GetRawText())),
                _ => document.RootElement.GetRawText(),
            };
        }
        catch (JsonException)
        {
            return json;
        }
    }

    private static string? ReadScoreConversionSnapshot(string? metadataJson)
    {
        if (string.IsNullOrWhiteSpace(metadataJson) || metadataJson == "{}")
            return null;

        try
        {
            using var document = JsonDocument.Parse(metadataJson);
            if (!document.RootElement.TryGetProperty("scoreConversionSnapshotJson", out var snapshot))
                return null;
            if (snapshot.ValueKind != JsonValueKind.String)
                throw new InvalidOperationException("reading_mock_score_conversion_snapshot_invalid");
            return snapshot.GetString();
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("reading_mock_metadata_invalid_json");
        }
    }

    private static string ClassifyMockReadingError(
        ReadingQuestionType questionType,
        string? learnerAnswer,
        string? correctAnswer,
        string? optionDistractorsJson,
        string? skillTag)
    {
        if (questionType is ReadingQuestionType.MultipleChoice3
            or ReadingQuestionType.MultipleChoice4
            or ReadingQuestionType.MultipleChoiceFlexible)
        {
            var authoredCategory = ReadMockDistractorCategory(optionDistractorsJson, learnerAnswer);
            return authoredCategory ?? "distractor";
        }

        if (questionType == ReadingQuestionType.MatchingTextReference)
            return "detail";
        return MockErrorCategoryClassifier.ClassifyTyped(learnerAnswer, correctAnswer, skillTag);
    }

    private static string? ReadMockDistractorCategory(string? json, string? learnerAnswer)
    {
        if (string.IsNullOrWhiteSpace(json) || string.IsNullOrWhiteSpace(learnerAnswer)) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty(learnerAnswer.Trim(), out var category)
                || category.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            var value = category.GetString();
            return string.IsNullOrWhiteSpace(value) ? null : value.Replace('_', ' ').ToLowerInvariant();
        }
        catch (JsonException)
        {
            return null;
        }
    }

}

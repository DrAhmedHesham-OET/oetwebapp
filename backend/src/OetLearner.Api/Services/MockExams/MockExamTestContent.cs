using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Reading;

namespace OetLearner.Api.Services.MockExams;

public sealed record MockExamTestCopyRequest(
    string? Profession,
    string? ListeningPaperId,
    string? ReadingPaperId,
    Guid? WritingScenarioId,
    string? RolePlay1ContentId,
    string? RolePlay2ContentId);

/// <summary>
/// Staff test content for the Mock Exam Centre (owner order 8 Dec 2026: "create a test content set and run the full exam").
/// Makes hidden, exclusive COPIES of already-published practice content (Listening paper with its parts, extracts, questions
/// and audio references; Reading paper through the existing Reading clone; a Writing task with its case notes and Ready model
/// answer; a Draft Speaking set over two published cards with a ready role-player) so a set can be imported without taking
/// anything away from practice. The sources are never changed. Refused while the Centre is public: test copies are for
/// coming_soon / staff_only only. Every copy is titled "[MEC TEST]" and tagged mec-test.
/// </summary>
public static class MockExamTestContent
{
    private const string Tag = "mec-test";

    private static T Copy<T>(LearnerDbContext db, T source) where T : class
        => (T)db.Entry(source).CurrentValues.ToObject();

    private static string NewId() => Guid.NewGuid().ToString("N");

    public static async Task<object> CreateAsync(
        LearnerDbContext db, IReadingStructureService reading, string adminId, MockExamTestCopyRequest request, CancellationToken ct)
    {
        if (MockExamRelease.Mode == MockExamRelease.Public)
        {
            throw ApiException.Conflict("mock_exam_test_copy_public", "Test content can only be created while the Centre is not public.");
        }

        var profession = string.IsNullOrWhiteSpace(request.Profession) ? "medicine" : request.Profession.Trim().ToLowerInvariant();
        var usedPapers = (await db.MockExamSets.AsNoTracking()
                .Select(s => new { s.ListeningPaperId, s.ReadingPaperId }).ToListAsync(ct))
            .SelectMany(s => new[] { s.ListeningPaperId, s.ReadingPaperId }).ToList();

        var listeningSourceId = request.ListeningPaperId ?? await PickPaperAsync(db, "listening", usedPapers, ct)
            ?? throw ApiException.Conflict("mock_exam_test_no_listening", "No published 42-question Listening paper with audio to copy.");
        var readingSourceId = request.ReadingPaperId ?? await PickPaperAsync(db, "reading", usedPapers, ct)
            ?? throw ApiException.Conflict("mock_exam_test_no_reading", "No published 42-question Reading paper to copy.");
        var writingSourceId = request.WritingScenarioId ?? await PickWritingAsync(db, profession, ct)
            ?? throw ApiException.Conflict("mock_exam_test_no_writing", $"No published {profession} Writing task with case notes and a Ready model answer.");
        var cards = new List<string>();
        if (!string.IsNullOrWhiteSpace(request.RolePlay1ContentId) && !string.IsNullOrWhiteSpace(request.RolePlay2ContentId))
        {
            cards.Add(request.RolePlay1ContentId!);
            cards.Add(request.RolePlay2ContentId!);
        }
        else
        {
            cards = await PickCardsAsync(db, profession, ct);
            if (cards.Count < 2)
                throw ApiException.Conflict("mock_exam_test_no_cards", $"Fewer than two published {profession} Speaking cards with a ready role-player.");
        }

        // Earlier failed attempts may have left an unused Draft Reading clone: remove those (never a paper a set uses).
        var orphans = await db.ContentPapers.Where(p => p.Slug.StartsWith("mec-test-reading-") && p.Status == ContentStatus.Draft
            && !db.MockExamSets.Any(s => s.ReadingPaperId == p.Id)).Select(p => p.Id).ToListAsync(ct);
        if (orphans.Count > 0) await TryDeleteAsync(db, orphans);

        var stamp = DateTimeOffset.UtcNow;
        var suffix = stamp.ToString("yyyyMMddHHmmss");

        // Reading: the existing clone (own transaction), then hidden and published as a copy of a published paper.
        var readingClone = await reading.ClonePaperAsync(readingSourceId,
            new ReadingPaperCloneRequest(null, $"mec-test-reading-{suffix}", ResetReviewState: false), adminId, ct);

        try
        {
            return await FinishAsync(db, adminId, readingClone.PaperId, readingSourceId, listeningSourceId, writingSourceId, cards, profession, suffix, stamp, ct);
        }
        catch
        {
            // The Reading clone commits on its own; never leave it behind when the rest fails.
            db.ChangeTracker.Clear();
            await TryDeleteAsync(db, [readingClone.PaperId]);
            throw;
        }
    }

    /// <summary>Best effort: a Draft clone that cannot be removed stays as an invisible Draft (never candidate-visible).</summary>
    private static async Task TryDeleteAsync(LearnerDbContext db, List<string> paperIds)
    {
        try
        {
            var parts = db.ReadingParts.Where(p => paperIds.Contains(p.PaperId)).Select(p => p.Id);
            await db.ReadingQuestions.Where(q => parts.Contains(q.ReadingPartId)).ExecuteDeleteAsync(CancellationToken.None);
            await db.ReadingParts.Where(p => paperIds.Contains(p.PaperId)).ExecuteDeleteAsync(CancellationToken.None);
            await db.ContentPapers.Where(p => paperIds.Contains(p.Id)).ExecuteDeleteAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Left as an unused Draft.
        }
    }

    private static async Task<object> FinishAsync(LearnerDbContext db, string adminId, string readingCloneId, string readingSourceId,
        string listeningSourceId, Guid writingSourceId, List<string> cards, string profession, string suffix, DateTimeOffset stamp, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var readingPaper = await db.ContentPapers.FirstAsync(p => p.Id == readingCloneId, ct);
        var readingSource = await db.ContentPapers.AsNoTracking().FirstAsync(p => p.Id == readingSourceId, ct);
        MarkCopy(readingPaper, readingSource.Title, stamp);

        var listeningPaperId = await CopyListeningAsync(db, listeningSourceId, suffix, stamp, ct);
        var writingId = await CopyWritingAsync(db, writingSourceId, stamp, ct);

        var speakingSet = new SpeakingMockSet
        {
            Id = "sms-" + NewId(),
            ProfessionId = profession,
            Title = $"[MEC TEST] Speaking {suffix}",
            Description = "Mock Exam Centre staff test set (Draft, exclusive).",
            RolePlay1ContentId = cards[0],
            RolePlay2ContentId = cards[1],
            Status = SpeakingMockSetStatus.Draft,
            Tags = Tag,
            CreatedAt = stamp,
            UpdatedAt = stamp,
        };
        db.SpeakingMockSets.Add(speakingSet);

        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"aud_{Guid.NewGuid():N}", OccurredAt = stamp, ActorId = adminId, ActorName = "admin",
            Action = "Mock Exam Test Content Copied", ResourceType = "MockExamSet", ResourceId = suffix,
            Details = MockExamLedger.Fit(
                $"listening {listeningSourceId}->{listeningPaperId}; reading {readingSourceId}->{readingPaper.Id}; writing {writingSourceId}->{writingId}; speaking {speakingSet.Id}", 2000),
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new
        {
            profession,
            listeningPaperId,
            readingPaperId = readingPaper.Id,
            writingScenarioId = writingId,
            speakingMockSetId = speakingSet.Id,
            sources = new { listening = listeningSourceId, reading = readingSourceId, writing = writingSourceId, cards },
        };
    }

    private static void MarkCopy(ContentPaper paper, string sourceTitle, DateTimeOffset now)
    {
        paper.Title = MockExamLedger.Fit($"[MEC TEST] {sourceTitle}", 200);
        paper.CandidateVisible = false;
        paper.Status = ContentStatus.Published;
        paper.PublishedRevisionId = "mectest-" + NewId()[..24];
        paper.PublishedAt = now;
        paper.UpdatedAt = now;
        paper.TagsCsv = string.IsNullOrWhiteSpace(paper.TagsCsv) ? Tag : paper.TagsCsv + "," + Tag;
    }

    private static async Task<string?> PickPaperAsync(LearnerDbContext db, string subtest, List<string> used, CancellationToken ct)
    {
        var candidates = await db.ContentPapers.AsNoTracking()
            .Where(p => p.SubtestCode == subtest && p.Status == ContentStatus.Published && p.CandidateVisible && !used.Contains(p.Id))
            .OrderByDescending(p => p.PublishedAt)
            .Select(p => p.Id)
            .Take(40)
            .ToListAsync(ct);
        foreach (var id in candidates)
        {
            if (subtest == "listening")
            {
                var audio = await db.ContentPaperAssets.AnyAsync(a => a.PaperId == id && a.Role == PaperAssetRole.Audio, ct);
                var keys = await db.ListeningQuestions.Where(q => q.PaperId == id).Select(q => q.CorrectAnswerJson).ToListAsync(ct);
                if (audio && keys.Count == 42 && keys.All(k => !string.IsNullOrWhiteSpace(k) && k.Trim() is not ("\"\"" or "[]" or "null" or "{}"))) return id;
            }
            else
            {
                var qp = await db.ContentPaperAssets.AnyAsync(a => a.PaperId == id && a.Role == PaperAssetRole.QuestionPaper, ct);
                var keys = await db.ReadingQuestions
                    .Where(q => db.ReadingParts.Any(p => p.Id == q.ReadingPartId && p.PaperId == id))
                    .Select(q => q.CorrectAnswerJson).ToListAsync(ct);
                if (qp && keys.Count == 42 && keys.All(k => !string.IsNullOrWhiteSpace(k) && k.Trim() is not ("\"\"" or "[]" or "null" or "{}"))) return id;
            }
        }
        return null;
    }

    private static async Task<Guid?> PickWritingAsync(LearnerDbContext db, string profession, CancellationToken ct)
    {
        var ids = await db.WritingScenarios.AsNoTracking()
            .Where(s => s.Profession == profession && s.Status == "published" && s.TaskPromptMarkdown != null && s.TaskPromptMarkdown != "")
            .Where(s => db.WritingScenarioStructuredSentences.Any(x => x.ScenarioId == s.Id))
            .Where(s => db.WritingTaskModelAnswers.Any(a => a.ScenarioId == s.Id && a.Status == WritingAssessmentModelAnswerStatus.Ready
                && a.ModelAnswerText != null && a.ModelAnswerText != ""))
            .OrderBy(s => s.Title)
            .Select(s => s.Id)
            .Take(1)
            .ToListAsync(ct);
        return ids.Count == 0 ? null : ids[0];
    }

    private static async Task<List<string>> PickCardsAsync(LearnerDbContext db, string profession, CancellationToken ct)
        => await db.RolePlayCards.AsNoTracking()
            .Where(c => c.ProfessionId == profession && c.Status == ContentStatus.Published)
            .Where(c => db.ContentItems.Any(i => i.Id == c.ContentItemId && i.Status == ContentStatus.Published))
            .Where(c => db.InterlocutorScripts.Any(s => s.RolePlayCardId == c.Id && !s.NeedsOwnerInput))
            .OrderBy(c => c.ScenarioTitle)
            .Select(c => c.ContentItemId)
            .Distinct()
            .Take(2)
            .ToListAsync(ct);

    private static async Task<string> CopyListeningAsync(LearnerDbContext db, string sourceId, string suffix, DateTimeOffset now, CancellationToken ct)
    {
        var source = await db.ContentPapers.AsNoTracking().FirstOrDefaultAsync(p => p.Id == sourceId && p.SubtestCode == "listening", ct)
            ?? throw ApiException.NotFound("mock_exam_test_listening_not_found", "Listening source paper not found.");
        var paper = Copy(db, source);
        paper.Id = NewId();
        paper.Slug = $"mec-test-listening-{suffix}";
        paper.CreatedAt = now;
        MarkCopy(paper, source.Title, now);
        db.ContentPapers.Add(paper);

        foreach (var asset in await db.ContentPaperAssets.AsNoTracking().Where(a => a.PaperId == sourceId).ToListAsync(ct))
        {
            var copy = Copy(db, asset);
            copy.Id = NewId();
            copy.PaperId = paper.Id;
            db.ContentPaperAssets.Add(copy);
        }

        var partMap = new Dictionary<string, string>();
        foreach (var part in await db.ListeningParts.AsNoTracking().Where(p => p.PaperId == sourceId).ToListAsync(ct))
        {
            var copy = Copy(db, part);
            copy.Id = NewId();
            copy.PaperId = paper.Id;
            partMap[part.Id] = copy.Id;
            db.ListeningParts.Add(copy);
        }

        var extractMap = new Dictionary<string, string>();
        var sourcePartIds = partMap.Keys.ToList();
        foreach (var extract in await db.ListeningExtracts.AsNoTracking().Where(e => sourcePartIds.Contains(e.ListeningPartId)).ToListAsync(ct))
        {
            var copy = Copy(db, extract);
            copy.Id = NewId();
            copy.ListeningPartId = partMap[extract.ListeningPartId];
            extractMap[extract.Id] = copy.Id;
            db.ListeningExtracts.Add(copy);
        }

        var questionMap = new Dictionary<string, string>();
        foreach (var question in await db.ListeningQuestions.AsNoTracking().Where(q => q.PaperId == sourceId).ToListAsync(ct))
        {
            var copy = Copy(db, question);
            copy.Id = NewId();
            copy.PaperId = paper.Id;
            copy.ListeningPartId = partMap[question.ListeningPartId];
            copy.ListeningExtractId = question.ListeningExtractId is { } e && extractMap.TryGetValue(e, out var mapped) ? mapped : null;
            questionMap[question.Id] = copy.Id;
            db.ListeningQuestions.Add(copy);
        }

        var sourceQuestionIds = questionMap.Keys.ToList();
        foreach (var option in await db.ListeningQuestionOptions.AsNoTracking().Where(o => sourceQuestionIds.Contains(o.ListeningQuestionId)).ToListAsync(ct))
        {
            var copy = Copy(db, option);
            copy.Id = NewId();
            copy.ListeningQuestionId = questionMap[option.ListeningQuestionId];
            db.ListeningQuestionOptions.Add(copy);
        }
        return paper.Id;
    }

    private static async Task<Guid> CopyWritingAsync(LearnerDbContext db, Guid sourceId, DateTimeOffset now, CancellationToken ct)
    {
        var source = await db.WritingScenarios.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sourceId, ct)
            ?? throw ApiException.NotFound("mock_exam_test_writing_not_found", "Writing source task not found.");
        var scenario = Copy(db, source);
        scenario.Id = Guid.NewGuid();
        scenario.Title = MockExamLedger.Fit($"[MEC TEST] {source.Title}", 200);
        scenario.Status = "draft";
        scenario.InternalCode = null; // unique per task
        scenario.PublishedAt = null;
        scenario.CreatedAt = now;
        scenario.UpdatedAt = now;
        db.WritingScenarios.Add(scenario);

        foreach (var sentence in await db.WritingScenarioStructuredSentences.AsNoTracking().Where(s => s.ScenarioId == sourceId).ToListAsync(ct))
        {
            var copy = Copy(db, sentence);
            copy.Id = Guid.NewGuid();
            copy.ScenarioId = scenario.Id;
            db.WritingScenarioStructuredSentences.Add(copy);
        }

        var model = await db.WritingTaskModelAnswers.AsNoTracking()
            .Where(a => a.ScenarioId == sourceId && a.Status == WritingAssessmentModelAnswerStatus.Ready)
            .OrderByDescending(a => a.ApprovedAt)
            .FirstOrDefaultAsync(ct);
        if (model is not null)
        {
            var copy = Copy(db, model);
            copy.Id = Guid.NewGuid();
            copy.ScenarioId = scenario.Id;
            db.WritingTaskModelAnswers.Add(copy);
        }
        return scenario.Id;
    }
}

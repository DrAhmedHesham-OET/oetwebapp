using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.MockExams;

public sealed record MockExamAssessmentDraftRequest(Dictionary<string, int>? Criteria, int? ScaledScore, string? WrittenFeedback);

/// <summary>
/// Human assessment (brief sections 05 and 07): Dr Ahmed Hesham's personal Writing queue (24 h) and the Real Speaking
/// Mentor assessment (1 h after confirmed completion). Criteria, a valid scaled score and written feedback are saved as a
/// draft, then published once; Personal Writing also needs a voice recording. Files are stored privately and served only
/// through the Centre's own endpoints.
/// </summary>
public sealed partial class MockExamService
{
    public sealed record CriterionDef(string Key, string Label, int Max);

    public static readonly IReadOnlyList<CriterionDef> WritingCriteria =
    [
        new("purpose", "Purpose", 3),
        new("content", "Content", 7),
        new("conciseness_clarity", "Conciseness & Clarity", 7),
        new("genre_style", "Genre & Style", 7),
        new("organisation_layout", "Organisation & Layout", 7),
        new("language", "Language", 7),
    ];

    public static readonly IReadOnlyList<CriterionDef> SpeakingCriteria =
    [
        new("intelligibility", "Intelligibility", 6),
        new("fluency", "Fluency", 6),
        new("appropriateness", "Appropriateness of Language", 6),
        new("grammar_expression", "Resources of Grammar and Expression", 6),
        new("relationship_building", "Relationship-building", 3),
        new("patient_perspective", "Understanding and incorporating the patient's perspective", 3),
        new("structure", "Providing structure", 3),
        new("information_gathering", "Information-gathering", 3),
        new("information_giving", "Information-giving", 3),
    ];

    public const string WritingHumanScoringVersion = "writing-assessor-scaled.v1";
    public const string SpeakingHumanScoringVersion = "speaking-criteria-reported.v1";
    private const long MaxVoiceBytes = 40L * 1024 * 1024;
    private const long MaxDocumentBytes = 20L * 1024 * 1024;

    private static readonly Dictionary<string, string> VoiceTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["audio/webm"] = "webm", ["audio/ogg"] = "ogg", ["audio/mpeg"] = "mp3", ["audio/mp3"] = "mp3",
        ["audio/mp4"] = "m4a", ["audio/x-m4a"] = "m4a", ["audio/aac"] = "aac", ["audio/wav"] = "wav", ["audio/x-wav"] = "wav",
    };

    private static readonly Dictionary<string, string> DocumentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["application/pdf"] = "pdf",
        ["application/vnd.openxmlformats-officedocument.wordprocessingml.document"] = "docx",
    };

    private static readonly Dictionary<string, string> ExtensionTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["webm"] = "audio/webm", ["ogg"] = "audio/ogg", ["mp3"] = "audio/mpeg", ["m4a"] = "audio/mp4", ["aac"] = "audio/aac",
        ["wav"] = "audio/wav", ["pdf"] = "application/pdf",
        ["docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
    };

    private static IReadOnlyList<CriterionDef> CriteriaFor(string component)
        => component == MockExamComponents.Writing ? WritingCriteria : SpeakingCriteria;

    /// <summary>Who may work on an assessment: admins with the assess permission; a mentor only on their own Speaking.</summary>
    private static bool CanAssess(MockExamAssessment a, string viewerId, bool isAdmin)
        => isAdmin || (a.Component == MockExamComponents.Speaking && a.AssessorUserId == viewerId);

    private async Task<MockExamAssessment> AssessmentForAsync(string assessmentId, string viewerId, bool isAdmin, CancellationToken ct)
    {
        var a = await db.MockExamAssessments.FirstOrDefaultAsync(x => x.Id == assessmentId, ct)
            ?? throw ApiException.NotFound("mock_exam_assessment_not_found", "Assessment not found.");
        if (!CanAssess(a, viewerId, isAdmin)) throw ApiException.NotFound("mock_exam_assessment_not_found", "Assessment not found.");
        return a;
    }

    public async Task<object> AssessmentQueueAsync(string viewerId, bool isAdmin, string? component, bool includePublished, CancellationToken ct)
    {
        var query = db.MockExamAssessments.AsNoTracking().Where(a => a.State != MockExamAssessmentStates.Cancelled);
        if (!isAdmin) query = query.Where(a => a.Component == MockExamComponents.Speaking && a.AssessorUserId == viewerId);
        if (!string.IsNullOrWhiteSpace(component)) query = query.Where(a => a.Component == component);
        if (!includePublished) query = query.Where(a => a.State != MockExamAssessmentStates.Published);
        var rows = await query.OrderBy(a => a.DueAt).Take(500).ToListAsync(ct);
        var sittingIds = rows.Select(r => r.SittingId).Distinct().ToList();
        var sittings = await db.MockExamSittings.AsNoTracking().Where(s => sittingIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var userIds = rows.Select(r => r.CandidateUserId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        var now = DateTimeOffset.UtcNow;
        return new
        {
            serverNow = now,
            items = rows.Select(a => new
            {
                id = a.Id,
                component = a.Component,
                route = a.Route,
                state = a.State,
                reference = sittings.TryGetValue(a.SittingId, out var s) ? s.Reference : null,
                profession = s?.Profession,
                sittingState = s?.State,
                candidate = names.TryGetValue(a.CandidateUserId, out var n) ? n : "Candidate",
                submittedAt = a.SubmittedAt,
                dueAt = a.DueAt,
                overdue = a.State != MockExamAssessmentStates.Published && now > a.DueAt,
                minutesLeft = (int)Math.Round((a.DueAt - now).TotalMinutes),
                publishedAt = a.PublishedAt,
                draftSavedAt = a.DraftSavedAt,
            }),
        };
    }

    public async Task<object> AssessmentDetailAsync(string assessmentId, string viewerId, bool isAdmin, CancellationToken ct)
    {
        var a = await AssessmentForAsync(assessmentId, viewerId, isAdmin, ct);
        var sitting = await db.MockExamSittings.AsNoTracking().FirstAsync(s => s.Id == a.SittingId, ct);
        var section = await db.MockExamSections.AsNoTracking().FirstAsync(s => s.Id == a.SectionId, ct);
        var candidate = await db.Users.AsNoTracking().Where(u => u.Id == a.CandidateUserId)
            .Select(u => new { u.DisplayName, u.Timezone }).FirstOrDefaultAsync(ct);

        object? writing = null;
        if (a.Component == MockExamComponents.Writing && sitting.WritingScenarioId is { } scenarioId)
        {
            var scenario = await db.WritingScenarios.AsNoTracking().FirstOrDefaultAsync(s => s.Id == scenarioId, ct);
            var notes = await db.WritingScenarioStructuredSentences.AsNoTracking()
                .Where(s => s.ScenarioId == scenarioId).OrderBy(s => s.Ordinal).ToListAsync(ct);
            var safeNotes = WritingCaseNoteAnswerGuard.WithoutLeakedLetter(notes, r => r.SentenceText);
            var model = await db.WritingTaskModelAnswers.AsNoTracking()
                .Where(m => m.ScenarioId == scenarioId && m.Status == WritingAssessmentModelAnswerStatus.Ready)
                .Select(m => m.ModelAnswerText)
                .FirstOrDefaultAsync(ct);
            var letter = section.ResponseText ?? string.Empty;
            writing = new
            {
                title = scenario?.Title,
                letterType = scenario?.LetterType,
                writerRole = scenario?.WriterRole,
                todayDate = scenario?.TodayDate,
                recipient = scenario?.RecipientRawText,
                taskPrompt = scenario?.TaskPromptMarkdown,
                wordGuideMin = scenario?.WordGuideMin,
                wordGuideMax = scenario?.WordGuideMax,
                caseNotes = safeNotes.Select(n => n.SentenceText).ToList(),
                letter,
                wordCount = letter.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length,
                modelAnswer = model,
                submitTrigger = section.SubmitTrigger,
            };
        }

        object? speaking = null;
        if (a.Component == MockExamComponents.Speaking)
        {
            var booking = await db.MockExamBookings.AsNoTracking()
                .Where(b => b.SittingId == sitting.Id && b.Status == MockExamBookingStatuses.Completed)
                .OrderByDescending(b => b.CompletionConfirmedAt).FirstOrDefaultAsync(ct);
            speaking = new
            {
                cards = await SpeakingCardsAsync(sitting, includeRolePlayer: true, ct),
                bookingStartUtc = booking?.StartUtc,
                completionConfirmedAt = booking?.CompletionConfirmedAt,
            };
        }

        var publishedScaled = a.ScaledScore;
        return new
        {
            id = a.Id,
            component = a.Component,
            route = a.Route,
            state = a.State,
            reference = sitting.Reference,
            profession = sitting.Profession,
            targetCountry = sitting.TargetCountry,
            candidate = candidate?.DisplayName,
            candidateTimezone = sitting.CandidateTimezone ?? candidate?.Timezone,
            submittedAt = a.SubmittedAt,
            dueAt = a.DueAt,
            overdue = a.State != MockExamAssessmentStates.Published && DateTimeOffset.UtcNow > a.DueAt,
            criteriaDefinitions = CriteriaFor(a.Component).Select(c => new { key = c.Key, label = c.Label, max = c.Max }),
            criteria = JsonSupport.Deserialize<Dictionary<string, int>>(a.CriterionScoresJson, new()),
            scaledScore = publishedScaled,
            grade = a.Grade,
            scaledIsDerived = a.Component == MockExamComponents.Speaking,
            writtenFeedback = a.WrittenFeedback,
            hasVoice = !string.IsNullOrWhiteSpace(a.VoiceMediaAssetId),
            voiceDurationSeconds = a.VoiceDurationSeconds,
            hasDocument = !string.IsNullOrWhiteSpace(a.DocumentMediaAssetId),
            voiceRequired = a.Component == MockExamComponents.Writing,
            draftSavedAt = a.DraftSavedAt,
            publishedAt = a.PublishedAt,
            writing,
            speaking,
        };
    }

    private static Dictionary<string, int> ValidateCriteria(string component, Dictionary<string, int>? criteria, bool requireAll)
    {
        var defs = CriteriaFor(component);
        var clean = new Dictionary<string, int>();
        foreach (var (key, value) in criteria ?? new Dictionary<string, int>())
        {
            var def = defs.FirstOrDefault(d => d.Key == key)
                ?? throw ApiException.Validation("mock_exam_criterion_unknown", $"Unknown criterion '{key}'.");
            if (value < 0 || value > def.Max)
                throw ApiException.Validation("mock_exam_criterion_range", $"{def.Label} must be between 0 and {def.Max}.");
            clean[key] = value;
        }
        if (requireAll)
        {
            var missing = defs.Where(d => !clean.ContainsKey(d.Key)).Select(d => d.Label).ToList();
            if (missing.Count > 0)
                throw ApiException.Validation("mock_exam_criteria_incomplete", "Score every criterion: " + string.Join(", ", missing) + ".");
        }
        return clean;
    }

    private static (int Scaled, string Grade)? ScoreFor(string component, Dictionary<string, int> criteria, int? enteredScaled)
    {
        if (component == MockExamComponents.Speaking)
        {
            if (SpeakingCriteria.Any(d => !criteria.ContainsKey(d.Key))) return null;
            var scores = new OetScoring.SpeakingCriterionScores(
                criteria["intelligibility"], criteria["fluency"], criteria["appropriateness"], criteria["grammar_expression"],
                criteria["relationship_building"], criteria["patient_perspective"], criteria["structure"],
                criteria["information_gathering"], criteria["information_giving"]);
            var scaled = OetScoring.SpeakingReportedScaled(scores);
            return (scaled, OetScoring.OetGradeLetterFromScaled(scaled));
        }

        if (enteredScaled is not { } value) return null;
        if (value < 0 || value > 500 || value % 10 != 0)
            throw ApiException.Validation("mock_exam_scaled_invalid", "The scaled score must be between 0 and 500 in steps of 10.");
        return (value, OetScoring.OetGradeLetterFromScaled(value));
    }

    public async Task<object> SaveAssessmentDraftAsync(string assessmentId, string viewerId, bool isAdmin, MockExamAssessmentDraftRequest request, CancellationToken ct)
    {
        var a = await AssessmentForAsync(assessmentId, viewerId, isAdmin, ct);
        if (a.State is MockExamAssessmentStates.Published or MockExamAssessmentStates.Cancelled)
            throw ApiException.Conflict("mock_exam_assessment_locked", "This assessment is already published.");
        var criteria = ValidateCriteria(a.Component, request.Criteria, requireAll: false);
        var score = ScoreFor(a.Component, criteria, request.ScaledScore);
        var now = DateTimeOffset.UtcNow;
        a.CriterionScoresJson = System.Text.Json.JsonSerializer.Serialize(criteria);
        a.ScaledScore = score?.Scaled;
        a.Grade = score?.Grade;
        a.WrittenFeedback = string.IsNullOrWhiteSpace(request.WrittenFeedback) ? null : request.WrittenFeedback.Trim()[..Math.Min(request.WrittenFeedback.Trim().Length, 20000)];
        a.State = MockExamAssessmentStates.Draft;
        a.DraftSavedAt = now;
        a.DraftSavedBy = viewerId;
        a.AssessorUserId ??= viewerId;
        a.UpdatedAt = now;
        AddEvent(a.SittingId, a.Component + "_assessment_draft_saved", "info", viewerId);
        await db.SaveChangesAsync(ct);
        return await AssessmentDetailAsync(a.Id, viewerId, isAdmin, ct);
    }

    public async Task<object> UploadAssessmentFileAsync(string assessmentId, string viewerId, bool isAdmin, string kind, Stream content, string? contentType, long length, int? durationSeconds, CancellationToken ct)
    {
        var a = await AssessmentForAsync(assessmentId, viewerId, isAdmin, ct);
        if (a.State is MockExamAssessmentStates.Published or MockExamAssessmentStates.Cancelled)
            throw ApiException.Conflict("mock_exam_assessment_locked", "This assessment is already published.");
        var baseType = (contentType ?? string.Empty).Split(';')[0].Trim();
        string ext;
        if (kind == "voice")
        {
            if (!VoiceTypes.TryGetValue(baseType, out ext!))
                throw ApiException.Validation("mock_exam_voice_type", "Upload an audio file (WebM, OGG, MP3, M4A, AAC or WAV).");
            if (length <= 0 || length > MaxVoiceBytes)
                throw ApiException.Validation("mock_exam_voice_size", "The recording must be smaller than 40 MB.");
        }
        else if (kind == "document")
        {
            if (!DocumentTypes.TryGetValue(baseType, out ext!))
                throw ApiException.Validation("mock_exam_document_type", "Upload a PDF or Word (.docx) document.");
            if (length <= 0 || length > MaxDocumentBytes)
                throw ApiException.Validation("mock_exam_document_size", "The document must be smaller than 20 MB.");
        }
        else
        {
            throw ApiException.Validation("mock_exam_file_kind", "Unknown file kind.");
        }

        var key = $"mec/{Guid.NewGuid():N}.{ext}";
        var written = await storage.WriteAsync(key, content, ct);
        if (written <= 0)
        {
            await storage.DeleteAsync(key, ct);
            throw ApiException.Validation("mock_exam_file_empty", "The file was empty.");
        }

        var previous = kind == "voice" ? a.VoiceMediaAssetId : a.DocumentMediaAssetId;
        var now = DateTimeOffset.UtcNow;
        if (kind == "voice")
        {
            a.VoiceMediaAssetId = key;
            a.VoiceDurationSeconds = durationSeconds is > 0 and < 7200 ? durationSeconds : null;
        }
        else
        {
            a.DocumentMediaAssetId = key;
        }
        if (a.State == MockExamAssessmentStates.Pending) a.State = MockExamAssessmentStates.Draft;
        a.AssessorUserId ??= viewerId;
        a.DraftSavedAt = now;
        a.DraftSavedBy = viewerId;
        a.UpdatedAt = now;
        AddEvent(a.SittingId, $"{a.Component}_assessment_{kind}_uploaded", "info", viewerId, new { bytes = written, replaced = previous is not null });
        await db.SaveChangesAsync(ct);
        if (!string.IsNullOrWhiteSpace(previous))
        {
            try { await storage.DeleteAsync(previous, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Mock Exam Centre could not delete replaced file {Key}.", previous);
            }
        }
        return await AssessmentDetailAsync(a.Id, viewerId, isAdmin, ct);
    }

    public async Task<object> RemoveAssessmentFileAsync(string assessmentId, string viewerId, bool isAdmin, string kind, CancellationToken ct)
    {
        var a = await AssessmentForAsync(assessmentId, viewerId, isAdmin, ct);
        if (a.State is MockExamAssessmentStates.Published or MockExamAssessmentStates.Cancelled)
            throw ApiException.Conflict("mock_exam_assessment_locked", "This assessment is already published.");
        var key = kind == "voice" ? a.VoiceMediaAssetId : kind == "document" ? a.DocumentMediaAssetId : null;
        if (kind == "voice") { a.VoiceMediaAssetId = null; a.VoiceDurationSeconds = null; }
        else if (kind == "document") a.DocumentMediaAssetId = null;
        else throw ApiException.Validation("mock_exam_file_kind", "Unknown file kind.");
        a.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        if (!string.IsNullOrWhiteSpace(key)) await storage.DeleteAsync(key, ct);
        return await AssessmentDetailAsync(a.Id, viewerId, isAdmin, ct);
    }

    /// <summary>
    /// Publishes once: every criterion, a valid score, written feedback, and (Personal Writing) a voice recording.
    /// The section is then scored; the candidate sees it under the publication rules of section 10.
    /// </summary>
    public async Task<object> PublishAssessmentAsync(string assessmentId, string viewerId, bool isAdmin, CancellationToken ct)
    {
        var a = await AssessmentForAsync(assessmentId, viewerId, isAdmin, ct);
        if (a.State == MockExamAssessmentStates.Published) return await AssessmentDetailAsync(a.Id, viewerId, isAdmin, ct);
        if (a.State == MockExamAssessmentStates.Cancelled)
            throw ApiException.Conflict("mock_exam_assessment_cancelled", "This assessment was cancelled.");
        var sitting = await db.MockExamSittings.FirstAsync(s => s.Id == a.SittingId, ct);
        if (sitting.State == MockExamSittingStates.Invalidated)
            throw ApiException.Conflict("mock_exam_sitting_invalidated", "This Mock was invalidated.");

        var criteria = ValidateCriteria(a.Component, JsonSupport.Deserialize<Dictionary<string, int>>(a.CriterionScoresJson, new()), requireAll: true);
        var score = ScoreFor(a.Component, criteria, a.ScaledScore)
            ?? throw ApiException.Validation("mock_exam_scaled_required", "Enter the scaled score (0-500, in steps of 10).");
        if (string.IsNullOrWhiteSpace(a.WrittenFeedback) || a.WrittenFeedback.Trim().Length < 20)
            throw ApiException.Validation("mock_exam_feedback_required", "Write the feedback for the candidate (at least a few sentences).");
        if (a.Component == MockExamComponents.Writing && string.IsNullOrWhiteSpace(a.VoiceMediaAssetId))
            throw ApiException.Validation("mock_exam_voice_required", "Record or upload the voice feedback before publishing.");
        if (!string.IsNullOrWhiteSpace(a.VoiceMediaAssetId) && !await storage.ExistsAsync(a.VoiceMediaAssetId, ct))
            throw ApiException.Validation("mock_exam_voice_missing", "The voice recording could not be found. Upload it again.");

        var now = DateTimeOffset.UtcNow;
        a.ScaledScore = score.Scaled;
        a.Grade = score.Grade;
        a.State = MockExamAssessmentStates.Published;
        a.PublishedAt = now;
        a.PublishedBy = viewerId;
        a.AssessorUserId ??= viewerId;
        a.UpdatedAt = now;

        var section = await db.MockExamSections.FirstAsync(s => s.Id == a.SectionId, ct);
        section.ScaledScore = score.Scaled;
        section.Grade = score.Grade;
        section.ScoreSource = a.Component == MockExamComponents.Writing ? "personal_assessor" : "speaking_mentor";
        section.ScoringVersion = a.Component == MockExamComponents.Writing ? WritingHumanScoringVersion : SpeakingHumanScoringVersion;
        section.ScoredAt = now;
        section.State = MockExamSectionStates.Scored;
        section.FailureReason = null;
        section.UpdatedAt = now;
        AddEvent(a.SittingId, a.Component + "_assessment_published", "info", viewerId, new { score.Scaled, onTime = now <= a.DueAt });
        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"aud_{Guid.NewGuid():N}", OccurredAt = now, ActorId = viewerId, ActorName = isAdmin ? "admin" : "mentor",
            Action = "Mock Exam Assessment Published", ResourceType = "MockExamAssessment", ResourceId = a.Id,
            Details = $"{sitting.Reference} {a.Component} {score.Scaled} ({(now <= a.DueAt ? "on time" : "late")})",
        });
        await db.SaveChangesAsync(ct);
        await SyncSittingAsync(sitting.Id, ct);
        await QueueInterimAssessmentNoticeAsync(a.Id, ct);
        return await AssessmentDetailAsync(a.Id, viewerId, isAdmin, ct);
    }

    /// <summary>
    /// Progressive results: a human assessment published before the whole Mock is final (Personal Writing within 24 hours,
    /// a mentor's Speaking) tells the candidate it is on the dashboard. No score is written in the e-mail; the final result
    /// e-mail still follows when all four parts are complete. Sent only when the candidate can already see that score.
    /// </summary>
    private async Task QueueInterimAssessmentNoticeAsync(string assessmentId, CancellationToken ct)
    {
        if (!Tunables.MockExamsInterimEmails.Value) return;
        var a = await db.MockExamAssessments.AsNoTracking().FirstAsync(x => x.Id == assessmentId, ct);
        var sitting = await db.MockExamSittings.AsNoTracking().FirstAsync(s => s.Id == a.SittingId, ct);
        if (MockExamSittingStates.IsTerminal(sitting.State)) return;
        var sections = await db.MockExamSections.AsNoTracking().Where(s => s.SittingId == sitting.Id).ToListAsync(ct);
        var own = sections.FirstOrDefault(s => s.Id == a.SectionId);
        if (own is null || !MockExamScoreRelease.CandidateMaySee(sitting, own,
                sections.FirstOrDefault(s => s.Component == MockExamComponents.Speaking), fullyPublished: false))
            return;
        var email = await db.Users.AsNoTracking().Where(u => u.Id == sitting.UserId).Select(u => u.Email).FirstOrDefaultAsync(ct);
        var writing = a.Component == MockExamComponents.Writing;
        var link = AppLink($"/mock-exams/sittings/{sitting.Id}");
        var queued = await QueueMessageAsync(sitting.Id, null, "assessment_ready", $"assessment_ready:{a.Id}", sitting.UserId, email,
            writing ? "Your Mock Writing assessment is ready" : "Your Mock Speaking assessment is ready",
            (writing
                ? $"Your Writing Assessment Score for Full Mock {sitting.Reference} is ready, with Dr Ahmed Hesham's written and voice feedback."
                : $"Your Speaking Assessment Score for Full Mock {sitting.Reference} is ready, with your mentor's feedback.")
            + $"\n\nView it on your Mock dashboard: {link}\n\nYour full Mock Statement of Results follows when all four parts are complete. "
            + "This is a practice Mock result, not an official OET result.",
            null, ct);
        if (queued) await db.SaveChangesAsync(ct);
    }

    public sealed record AssessmentFile(Stream Stream, long Length, string ContentType, string FileName);

    /// <summary>
    /// A feedback file: the assessor/admin at any time; the candidate as soon as that section's score is visible to them
    /// (progressive results, MockExamScoreRelease), so Personal Writing feedback arrives with its score, not with Speaking.
    /// </summary>
    public async Task<AssessmentFile> OpenAssessmentFileAsync(string assessmentId, string kind, string viewerId, bool isAdmin, bool asCandidate, CancellationToken ct)
    {
        var a = await db.MockExamAssessments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == assessmentId, ct)
            ?? throw ApiException.NotFound("mock_exam_assessment_not_found", "Feedback file not found.");
        if (asCandidate)
        {
            if (a.CandidateUserId != viewerId || a.State != MockExamAssessmentStates.Published)
                throw ApiException.NotFound("mock_exam_assessment_not_found", "Feedback file not found.");
            var sitting = await db.MockExamSittings.AsNoTracking().FirstAsync(s => s.Id == a.SittingId, ct);
            var sections = await db.MockExamSections.AsNoTracking().Where(s => s.SittingId == a.SittingId).ToListAsync(ct);
            var own = sections.FirstOrDefault(s => s.Id == a.SectionId);
            var published = await db.MockExamResults.AsNoTracking().AnyAsync(r => r.SittingId == a.SittingId && r.PublishedAt != null, ct);
            if (own is null || !MockExamScoreRelease.CandidateMaySee(sitting, own,
                    sections.FirstOrDefault(s => s.Component == MockExamComponents.Speaking), published))
                throw ApiException.NotFound("mock_exam_assessment_not_found", "This feedback opens when the section's score is released.");
        }
        else if (!CanAssess(a, viewerId, isAdmin))
        {
            throw ApiException.NotFound("mock_exam_assessment_not_found", "Feedback file not found.");
        }

        var key = kind == "voice" ? a.VoiceMediaAssetId : kind == "document" ? a.DocumentMediaAssetId : null;
        if (string.IsNullOrWhiteSpace(key) || !key.StartsWith("mec/", StringComparison.Ordinal))
            throw ApiException.NotFound("mock_exam_file_not_found", "Feedback file not found.");
        var ext = key[(key.LastIndexOf('.') + 1)..];
        var read = await storage.OpenReadWithMetadataAsync(key, ct);
        var label = kind == "voice" ? "voice-feedback" : "feedback";
        return new AssessmentFile(read.Stream, read.Length, ExtensionTypes.TryGetValue(ext, out var type) ? type : "application/octet-stream", $"{label}.{ext}");
    }
}

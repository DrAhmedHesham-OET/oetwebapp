using System.Text.Json;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;
using OetLearner.Api.Services.Writing.Review;

namespace OetLearner.Api.Services.Writing;

/// <summary>
/// The admin letter test (AI Command Centre, Writing Factory). It runs the production stages in their production order on an admin's own
/// task, case notes and letter: the released rule pack (preflight), the grounded rubric call on the owner-saved grading order, the rulebook
/// rule engine, the secondary reviewer and the assessment report builder. Nothing is added to the database context: no submission, grade,
/// report, canon violation, credit reservation, notification, readiness mirror or streak row exists afterwards, and the candidate credit
/// path is never entered (<c>creditReservations</c> is not touched). The only rows a run leaves are the AI usage rows every provider call
/// writes, under the admin's own user id. Never reuses a stored grade: every run is a fresh grade.
/// </summary>
public sealed partial class WritingSubmissionEvaluationPipeline
{
    private static readonly (string Code, string Label, int Max)[] AssessCriteria =
    [
        ("purpose", "Purpose", 3),
        ("content", "Content", 7),
        ("conciseness_clarity", "Conciseness and clarity", 7),
        ("genre_style", "Genre and style", 7),
        ("organisation_layout", "Organisation and layout", 7),
        ("language", "Language", 7),
    ];

    public async Task<WritingLetterAssessmentResult> AssessLetterAsync(WritingLetterAssessmentRequest request, string adminUserId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(adminUserId))
            throw ApiException.Validation("writing_assess_admin_required", "An administrator is required to assess a letter.");
        var letter = request.LetterText?.Trim() ?? string.Empty;
        var task = request.TaskText?.Trim() ?? string.Empty;
        var notes = string.Join('\n', (request.CaseNotes ?? string.Empty).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
        if (letter.Length == 0) throw ApiException.Validation("writing_assess_letter_required", "Paste or upload the candidate's letter.");
        if (task.Length == 0) throw ApiException.Validation("writing_assess_task_required", "Enter the writing task the candidate was given.");
        if (notes.Length == 0) throw ApiException.Validation("writing_assess_notes_required", "Enter the case notes. The assessment is made against them only.");

        var totalWords = CountWords(letter);
        if (totalWords > 400)
            throw ApiException.Validation("writing_submission_too_long", "The letter exceeds the 400-word ceiling for OET Writing.");
        if (assessmentPreflight is null || assessmentRuleEngine is null)
            throw ApiException.ServiceUnavailable("writing_assessment_preflight_unavailable", "The Writing assessment is not configured on this server.", retryable: false);

        var now = clock.GetUtcNow();
        var submissionId = Guid.NewGuid();
        var preflight = await assessmentPreflight.ValidateInputsAsync(
            submissionId, Guid.Empty, request.Profession, request.LetterType, task, notes, request.TodayDate, hasStimulusPdf: false, ct);
        if (!preflight.CanScore)
        {
            var why = preflight.MissingInputCodes.Concat(preflight.ReleaseBlockCodes).ToList();
            throw ApiException.Conflict(
                "writing_assess_not_gradable",
                "This task cannot be assessed: " + (why.Count == 0 ? preflight.Status.ToString() : string.Join(", ", why)) + ".");
        }

        // Transient objects only: they are never added to the context, so nothing below can save them.
        var scenario = new WritingScenario
        {
            Id = Guid.Empty,
            Title = "Admin letter test",
            Profession = preflight.Profession,
            LetterType = (request.LetterType ?? string.Empty).Trim(),
            TaskPromptMarkdown = task,
        };
        var submission = new WritingSubmission
        {
            Id = submissionId,
            UserId = adminUserId,
            ScenarioId = Guid.Empty,
            Mode = "practice",
            LetterContent = letter,
            LetterContentHash = ComputeHash(letter),
            WordCount = totalWords,
            InputSource = "typed",
            GradeEpoch = 1,
            Status = "grading",
            StartedAt = now,
            SubmittedAt = now,
            ClaimedAt = now,
            CreatedAt = now,
        };

        // No credit reservation: an admin test never touches a candidate's credits. freeSampleGrant only lifts the plan feature list
        // for this admin's own call, exactly as the admin re-review does; the kill switch, kill list and platform budget still apply.
        var rubric = await CallRubricAsync(submission, scenario, preflight.CaseNotesSnapshot, creditReservationId: null, resourceVersion: null, ct, freeSampleGrant: true, adminLetterTest: true);

        var candidateFindings = MergeCandidateFindings(submission, preflight, assessmentRuleEngine, rubric.AiFindings);

        var reviewMode = gradeReviewer is null ? WritingReviewMode.Off : await gradeReviewer.GetModeAsync(ct);
        WritingReviewOutcome? review = null;
        var reviewStatus = "not_run";
        var reviewNote = reviewMode == WritingReviewMode.Off
            ? "The secondary review is switched off on this platform, so the scores are the primary grade."
            : $"The secondary review is in {reviewMode} mode on this platform (it does not change a result there), so the scores are the primary grade.";
        if (gradeReviewer is not null && reviewMode == WritingReviewMode.Enforce)
        {
            var reviewRequest = BuildReviewRequest(submission, preflight, WritingReviewMode.Enforce, rubric, candidateFindings) with { Unhurried = true };
            try
            {
                review = await gradeReviewer.ReviewAsync(reviewRequest, ct);
                reviewStatus = review.Status == WritingReviewStatus.Reviewed ? "reviewed" : "skipped";
                reviewNote = review.Status == WritingReviewStatus.Reviewed
                    ? "The primary grade was checked by the independent secondary reviewer; the scores and findings below are the reviewed result."
                    : "The secondary reviewer did not change the result; the scores are the primary grade.";
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                reviewStatus = "unavailable";
                reviewNote = "The secondary reviewer could not complete, so the scores are the primary grade only. Run the assessment again to repeat the review.";
                logger.LogWarning(ex, "Admin letter assessment: secondary review unavailable ({Type}).", ex.GetType().Name);
            }
        }

        var grade = new WritingGrade
        {
            Id = Guid.NewGuid(),
            SubmissionId = submissionId,
            C1Purpose = (short)rubric.C1,
            C2Content = (short)rubric.C2,
            C3Conciseness = (short)rubric.C3,
            C4Genre = (short)rubric.C4,
            C5Organisation = (short)rubric.C5,
            C6Language = (short)rubric.C6,
            RawTotal = (short)(rubric.C1 + rubric.C2 + rubric.C3 + rubric.C4 + rubric.C5 + rubric.C6),
            EstimatedBand = rubric.EstimatedBand,
            ModelUsed = rubric.ModelUsed,
            GradedAt = now,
            CreatedAt = now,
        };
        var scaled = rubric.EstimatedScaledScore;
        if (review is { Status: WritingReviewStatus.Reviewed })
        {
            ApplyReviewToGrade(grade, review.Scores);
            scaled = review.Scores.ScaledScore;
            candidateFindings = review.Findings.Select(f => f.Finding).ToList();
        }
        else
        {
            // The same source-grounding rule candidate grading applies to a grade the reviewer did not decide.
            candidateFindings = candidateFindings
                .Where(f => !WritingCandidateSeverityPolicy.IsGraderRuleId(f.RuleId)
                    || !WritingSourcePresence.IsFalseAbsenceClaim(f.Quote, f.Message, letter, preflight.CaseNotesSnapshot, preflight.TaskSnapshot, out _))
                .ToList();
        }

        grade.BandLabel = OetScoring.OetReportedGradeLetter(scaled);
        var built = BuildAssessmentReport(submission, preflight, grade, candidateFindings, scaled);
        if (review is not null) AttachReviewToReport(built.Report, review, candidateFindings);
        var report = built.Report;

        var criteria = AssessCriteria.Select(c =>
        {
            var evidence = report.Criteria.FirstOrDefault(e => e.CriterionCode == c.Code);
            var score = c.Code switch
            {
                "purpose" => grade.C1Purpose,
                "content" => grade.C2Content,
                "conciseness_clarity" => grade.C3Conciseness,
                "genre_style" => grade.C4Genre,
                "organisation_layout" => grade.C5Organisation,
                _ => grade.C6Language,
            };
            return new WritingLetterAssessmentCriterion(
                c.Code, c.Label, score, c.Max,
                evidence?.StrengthObservation ?? string.Empty, evidence?.LimitationObservation ?? string.Empty, evidence?.ImprovementAction ?? string.Empty);
        }).ToList();

        var findings = report.Errors
            .OrderBy(e => e.IsGroupedDuplicate)
            .ThenBy(e => e.StartOffset ?? int.MaxValue)
            .Select(e => new WritingLetterAssessmentFinding(
                e.PrimaryCriterionCode, e.Severity, e.Category, e.CandidateWording,
                string.IsNullOrWhiteSpace(e.WhyItMatters) ? e.Category : e.WhyItMatters!,
                e.Correction, e.RuleSource,
                WritingCandidateSeverityPolicy.IsGraderRuleId(e.RuleSource) ? "grader" : "rulebook",
                e.StartOffset, e.EndOffset, e.IsGroupedDuplicate))
            .ToList();
        var facts = report.Facts
            .Select(f => new WritingLetterAssessmentFact(f.Classification, f.FactText, f.SourceReference, f.CandidateStatus, f.CandidateExcerpt, f.Explanation))
            .ToList();

        var body = CountWords(WritingModelAnswerWordCounter.ExtractBody(letter));
        var min = Tunables.AiccWrWordMin.Value;
        var max = Tunables.AiccWrWordMax.Value;
        var words = new WritingLetterAssessmentWords(
            totalWords, body, min, max, body >= min && body <= max,
            "Total = every whitespace-separated word, as candidate grading counts it. Body = the letter between the Re: line and the sign-off.");

        var metadata = aiGateway.BuildGroundedPrompt(GradingGroundingContext(scenario)).Metadata;
        var versions = new WritingLetterAssessmentVersions(
            rubric.ModelUsed,
            review?.Notes.Provider, review?.Notes.Model, review?.Notes.Version,
            metadata.RulebookVersion, metadata.AppliedRulesCount,
            preflight.RulePackVersion,
            await ResolveCanonVersionAsync(ct),
            "Same grader, rulebook, rule engine, secondary reviewer and report builder as candidate Writing grading.");

        var notes2 = new List<string>
        {
            "Nothing was saved to any candidate record, and no candidate credit, notification, streak or readiness figure was touched.",
            "The result is a fresh assessment: no earlier grade was reused.",
            "Optional tutor-review checks that are switched off on the platform (the Jev hooks) are not part of this run.",
        };
        if (!body.Equals(totalWords)) notes2.Add($"The letter has {totalWords} words in total and {body} in the body.");

        return new WritingLetterAssessmentResult(
            now, preflight.Profession, preflight.LetterType, criteria,
            grade.RawTotal, AssessCriteria.Sum(c => c.Max), scaled, grade.BandLabel, scaled >= OetScoring.ScaledPassGradeB,
            reviewStatus, reviewNote, findings, facts,
            JsonStrings(report.TopPrioritiesJson), JsonStrings(report.StrengthsJson),
            words, versions, notes2);
    }

    /// <summary>The text of every element of a JSON array (a string, or the string properties of an object joined), or empty when it is not an array.</summary>
    private static IReadOnlyList<string> JsonStrings(string? json)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(json)) return list;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    if (!string.IsNullOrWhiteSpace(item.GetString())) list.Add(item.GetString()!);
                }
                else if (item.ValueKind == JsonValueKind.Object)
                {
                    var parts = item.EnumerateObject()
                        .Where(p => p.Value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(p.Value.GetString()))
                        .Select(p => p.Value.GetString()!)
                        .ToList();
                    if (parts.Count > 0) list.Add(string.Join(" - ", parts));
                }
            }
        }
        catch (JsonException)
        {
            // An unreadable list simply shows nothing.
        }

        return list;
    }
}

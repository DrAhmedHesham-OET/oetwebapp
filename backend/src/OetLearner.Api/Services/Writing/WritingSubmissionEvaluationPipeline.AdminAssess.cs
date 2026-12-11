using System.Text.Json;
using Microsoft.EntityFrameworkCore;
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

        // A linked platform task records who the writer is; the grader is told, exactly as it is for a candidate's submission.
        var writerRole = string.IsNullOrWhiteSpace(request.WriterRole) ? null : request.WriterRole.Trim();
        if (writerRole is not null) preflight = preflight with { WriterRole = writerRole };

        // Transient objects only: they are never added to the context, so nothing below can save them.
        var scenario = new WritingScenario
        {
            Id = Guid.Empty,
            Title = "Admin letter test",
            Profession = preflight.Profession,
            LetterType = (request.LetterType ?? string.Empty).Trim(),
            TaskPromptMarkdown = task,
            WriterRole = writerRole,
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
            // A letter read from a page is assessed as the Paper-Based path assesses one: the grader and the reviewer are told they read a
            // transcript of handwriting (the existing note), and what was done to check it.
            InputSource = request.Transcribed ? "paper-ocr" : "typed",
            GradeEpoch = 1,
            Status = "grading",
            StartedAt = now,
            SubmittedAt = now,
            ClaimedAt = now,
            CreatedAt = now,
        };
        _paperNote = request.Transcribed
            ? OetLearner.Api.Services.Writing.Paper.WritingPaperGraderNote.Build(request.TranscriptConfirmed ? WritingPaperVerification.Corrected : null, null)
            : null;

        // No credit reservation: an admin test never touches a candidate's credits. freeSampleGrant only lifts the plan feature list
        // for this admin's own call, exactly as the admin re-review does; the kill switch, kill list and platform budget still apply.
        var rubric = await CallRubricAsync(submission, scenario, preflight.CaseNotesSnapshot, creditReservationId: null, resourceVersion: null, ct,
            freeSampleGrant: true, adminLetterTest: true, allowedProviders: request.AllowedProviders);
        rubric = await ResolveRepeatGradesAsync(submission, scenario, preflight.CaseNotesSnapshot, null, rubric,
            freeSampleGrant: true, adminLetterTest: true, allowedProviders: request.AllowedProviders, ct);

        var candidateFindings = MergeCandidateFindings(submission, preflight, assessmentRuleEngine, rubric.AiFindings);
        // Kept as they stood before the secondary reviewer, so a stored run shows what the review changed.
        var primaryFindings = candidateFindings;

        // A reviewer order the funding gate did not clear is left out of the run (A-01), and the note says so.
        var reviewMode = gradeReviewer is null || request.SkipSecondaryReview ? WritingReviewMode.Off : await gradeReviewer.GetModeAsync(ct);
        WritingReviewOutcome? review = null;
        var reviewStatus = "not_run";
        var reviewNote = request.SkipSecondaryReview && !string.IsNullOrWhiteSpace(request.SecondaryReviewSkipNote)
            ? request.SecondaryReviewSkipNote!
            : reviewMode == WritingReviewMode.Off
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

        IReadOnlyList<(int Start, int Length)> marks = request.Transcribed ? WritingTranscriptMarks.Find(letter) : Array.Empty<(int Start, int Length)>();
        var reviewerGuardKinds = ReviewerGuardKinds(review);
        var findings = report.Errors
            .OrderBy(e => e.IsGroupedDuplicate)
            .ThenBy(e => e.StartOffset ?? int.MaxValue)
            .Select(e => AdminFinding(
                e.PrimaryCriterionCode, e.Severity, e.Category, e.CandidateWording, e.WhyItMatters, e.Correction, e.RuleSource,
                e.StartOffset, e.EndOffset, e.IsGroupedDuplicate, letter, request.Transcribed, marks, reviewerGuardKinds))
            .ToList();
        // The grade and the findings as they stood before the secondary reviewer (the same classification, no reviewer flags).
        var noReviewerKinds = new Dictionary<string, string>(StringComparer.Ordinal);
        var primary = new WritingLetterAssessmentPrimary(
            new[] { rubric.C1, rubric.C2, rubric.C3, rubric.C4, rubric.C5, rubric.C6 },
            rubric.C1 + rubric.C2 + rubric.C3 + rubric.C4 + rubric.C5 + rubric.C6,
            rubric.EstimatedScaledScore,
            primaryFindings
                .Select(f => AdminFinding(
                    f.PrimaryCriterionCode, f.Severity, f.Category, f.Quote, f.Message, f.FixSuggestion, f.RuleId,
                    f.StartOffset, f.EndOffset, false, letter, request.Transcribed, marks, noReviewerKinds))
                .ToList());
        var facts = report.Facts
            .Select(f => new WritingLetterAssessmentFact(f.Classification, f.FactText, f.SourceReference, f.CandidateStatus, f.CandidateExcerpt, f.Explanation))
            .ToList();
        // Admin path only (owner brief 5 Dec 2026, W-06): a line the letter includes but a correction changes, or only partly includes, is labelled so; the
        // grade, the scores and the findings' text are unchanged. Candidate grading never calls this.
        var (reconciledFacts, reconciledFindings) = WritingFactMapService.Reconcile(facts, letter, findings);

        // A "DOB:" line under the Re: line belongs to the reference block, so it is not counted as body text.
        var body = CountWords(WritingLetterBody.Extract(letter));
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
            "Same grader, rulebook, rule engine, secondary reviewer and report builder as candidate Writing grading.",
            HouseStyleVersion: OetLearner.Api.Services.Rulebook.WritingRev8HouseStyle.Version,
            RuleProvenanceVersion: OetLearner.Api.Services.Rulebook.WritingRuleProvenance.Version,
            RuleIds: metadata.AppliedRuleIds.ToList(),
            GradingProvider: rubric.ProviderUsed);

        var notes2 = new List<string>
        {
            "Nothing was saved to any candidate record, and no candidate credit, notification, streak or readiness figure was touched.",
            "The result is a fresh assessment: no earlier grade was reused.",
            "Optional tutor-review checks that are switched off on the platform (the Jev hooks) are not part of this run.",
            "The length of the letter is information only: length alone never changes a score.",
        };
        if (!body.Equals(totalWords)) notes2.Add($"The letter has {totalWords} words in total and {body} in the body.");
        if (request.Transcribed)
        {
            notes2.Add("The letter was read from a page. The grader was told it reads a transcript of handwriting, and a point that rests on a word the read could not settle is listed under \"Verify against the handwriting\", not as the candidate's error.");
        }

        var (actualCost, usageRows) = await AdminRunCostAsync(submissionId, adminUserId, now, review, ct);

        return new WritingLetterAssessmentResult(
            now, preflight.Profession, preflight.LetterType, criteria,
            grade.RawTotal, AssessCriteria.Sum(c => c.Max), scaled, grade.BandLabel, scaled >= OetScoring.ScaledPassGradeB,
            reviewStatus, reviewNote, reconciledFindings, reconciledFacts,
            JsonStrings(report.TopPrioritiesJson), JsonStrings(report.StrengthsJson),
            words, versions, notes2,
            Primary: primary, ActualCostUsd: actualCost, UsageRowsCounted: usageRows, Transcribed: request.Transcribed);
    }

    private static string GuardKey(string? quote, int? start)
        => (quote ?? string.Empty).Trim() + "|" + (start is { } s ? s.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty);

    /// <summary>The valid-wording kinds the secondary reviewer recorded ("&lt;finding id&gt;:valid_wording:&lt;kind&gt;"), by the finding they belong to.</summary>
    private static Dictionary<string, string> ReviewerGuardKinds(WritingReviewOutcome? review)
    {
        var kinds = new Dictionary<string, string>(StringComparer.Ordinal);
        if (review is null) return kinds;
        const string marker = ":valid_wording:";
        foreach (var flag in review.Notes.Flags)
        {
            var at = flag.IndexOf(marker, StringComparison.Ordinal);
            if (at <= 0) continue;
            var id = flag[..at];
            var finding = review.Findings.FirstOrDefault(f => f.Id == id)?.Finding;
            if (finding is not null) kinds[GuardKey(finding.Quote, finding.StartOffset)] = flag[(at + marker.Length)..];
        }

        return kinds;
    }

    /// <summary>
    /// One finding as the admin tool shows it, with the kind of point it is (owner rules, 2 Dec 2026). Only a score-bearing finding is an error
    /// of the letter: a house preference is house style, valid wording is an acceptable alternative, and on a letter read from a page a point
    /// that rests on a word the read could not settle is a question about the handwriting. Display only: no score is changed here.
    /// </summary>
    private static WritingLetterAssessmentFinding AdminFinding(
        string criterion, string severity, string category, string? quote, string? message, string? correction, string? ruleSource,
        int? start, int? end, bool groupedDuplicate, string letter, bool transcribed,
        IReadOnlyList<(int Start, int Length)> marks, IReadOnlyDictionary<string, string> reviewerGuardKinds)
    {
        var fromGrader = WritingCandidateSeverityPolicy.IsGraderRuleId(ruleSource);
        var info = string.Equals(severity, WritingCandidateSeverityPolicy.Info, StringComparison.OrdinalIgnoreCase);
        // What the valid-wording guard decided about the finding, in the guard's own terms (kind, owner rule, house preference).
        WritingValidWordingKindInfo? guard = null;
        if (fromGrader)
        {
            if (reviewerGuardKinds.TryGetValue(GuardKey(quote, start), out var recorded))
            {
                guard = WritingValidWordingGuard.Describe(recorded, message);
            }
            else if (WritingValidWordingGuard.Check(quote, message, letter, correction) is { } verdict)
            {
                guard = WritingValidWordingGuard.Describe(verdict);
            }
            else if (info)
            {
                // shortcut: the rubric parse (WritingSubmissionEvaluationPipeline.DemoteValidWording) demotes a grader finding in place and keeps
                // only the guard's message, so the kind comes from the guard's own message catalogue. Carry the verdict kind on RubricAiFinding /
                // AiGradeFinding when that file is next changed.
                guard = WritingValidWordingGuard.KindOfOwnMessage(message);
            }
        }

        var (checkId, _) = WritingCandidateSeverityPolicy.Resolve(ruleSource);
        string classification;
        if (guard is not null)
        {
            classification = WritingFindingClassifications.For(guard);
        }
        else if (OetLearner.Api.Services.Rulebook.WritingRuleProvenance.TryGet(checkId, out var provenance)
                 && provenance.CandidateBehavior == OetLearner.Api.Services.Rulebook.WritingCandidateBehaviors.AcceptAlternative)
        {
            classification = WritingFindingClassifications.AcceptableAlternative;
        }
        else if (info)
        {
            classification = WritingFindingClassifications.HouseStyle;
        }
        else
        {
            classification = WritingCandidateSeverityPolicy.IsScoreBearing(WritingCandidateSeverityPolicy.InputFor(ruleSource, severity))
                ? WritingFindingClassifications.Error
                : WritingFindingClassifications.HouseStyle;
        }

        string? note = null;
        if (transcribed && WritingTranscriptMarks.Touches(marks, quote, start, end))
        {
            classification = WritingFindingClassifications.VerifyTranscription;
            severity = WritingCandidateSeverityPolicy.Info;
            note = WritingTranscriptMarks.VerifyNote;
        }

        return new WritingLetterAssessmentFinding(
            criterion, severity, category, quote,
            string.IsNullOrWhiteSpace(message) ? category : message!,
            correction, ruleSource, fromGrader ? "grader" : "rulebook", start, end, groupedDuplicate,
            Classification: classification,
            RuleId: guard?.RuleId, Note: note);
    }

    /// <summary>
    /// The provider cost of this run, from the AI usage rows its calls wrote. A row is counted only when it can be tied to the run: the
    /// reviewer reported it as its own, or its operation carries this run's transient submission id. Null when no row could be tied (for
    /// example while call coordination is switched off), so an unrelated call of the same administrator is never added to the run.
    /// </summary>
    private async Task<(decimal? Cost, int Rows)> AdminRunCostAsync(
        Guid submissionId, string adminUserId, DateTimeOffset startedAt, WritingReviewOutcome? review, CancellationToken ct)
    {
        try
        {
            var idN = submissionId.ToString("N");
            var idD = submissionId.ToString();
            var since = startedAt.AddMinutes(-1);
            var reviewerRows = review is null ? new List<string>() : review.Notes.UsageRecordIds.Distinct().ToList();
            var costs = await db.AiUsageRecords.AsNoTracking()
                .Where(u => reviewerRows.Contains(u.Id)
                    || (u.UserId == adminUserId && u.CreatedAt >= since && u.OperationId != null
                        && db.AiOperations.Any(o => o.Id == u.OperationId && (o.ResourceId == idN || o.ResourceId == idD))))
                .Select(u => u.CalculatedCostUsd ?? u.CostEstimateUsd)
                .ToListAsync(ct);
            if (costs.Count == 0) return (null, 0);
            return (costs.Sum(), costs.Count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A paid grade is never lost to a cost lookup: the cost stays in AI usage.
            logger.LogWarning(ex, "Admin letter assessment: the run's AI usage cost could not be read ({Type}).", ex.GetType().Name);
            return (null, 0);
        }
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

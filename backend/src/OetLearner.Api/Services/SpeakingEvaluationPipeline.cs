using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Speaking;

namespace OetLearner.Api.Services;

public interface ISpeakingEvaluationPipeline
{
    Task CompleteTranscriptionAsync(BackgroundJobItem job, CancellationToken cancellationToken);
    Task CompleteEvaluationAsync(BackgroundJobItem job, CancellationToken cancellationToken);
}

public sealed class SpeakingEvaluationPipeline(
    LearnerDbContext db,
    IAiGatewayService aiGateway,
    SpeakingRuleEngine ruleEngine,
    ILogger<SpeakingEvaluationPipeline> logger,
    IAiPackageCreditService? aiPackageCreditService = null,
    SpeakingAiAssessmentService? sessionAssessor = null,
    ISpeakingTranscriptionProvider? attemptTranscriptionProvider = null,
    OetLearner.Api.Services.Companion.IErrorDnaService? errorDna = null) : ISpeakingEvaluationPipeline
{
    public async Task CompleteTranscriptionAsync(BackgroundJobItem job, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(job.AttemptId)) return;

        var attempt = await db.Attempts.FirstAsync(x => x.Id == job.AttemptId, cancellationToken);
        var existingTranscript = JsonSupport.Deserialize<List<SpeakingTranscriptLine>>(attempt.TranscriptJson, []);
        if (existingTranscript.Count > 0 && !IsMockTranscript(attempt, existingTranscript))
        {
            MarkTranscriptionProvenance(attempt, provider: "existing", mock: false);
            return;
        }

        if (attemptTranscriptionProvider is null
            || string.Equals(attemptTranscriptionProvider.ProviderCode, "mock", StringComparison.OrdinalIgnoreCase)
            || string.Equals(attemptTranscriptionProvider.ProviderCode, "unavailable", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "A production Speaking transcription provider is required before recorded Speaking audio can be graded.");
        }
        if (string.IsNullOrWhiteSpace(attempt.AudioObjectKey))
        {
            throw new InvalidOperationException(
                "The Speaking recording has no stored audio object for transcription.");
        }

        var result = await attemptTranscriptionProvider.TranscribeAsync(
            attempt.AudioObjectKey,
            "en",
            cancellationToken);
        var transcript = ConvertProviderTranscript(result);
        if (transcript.Count == 0)
        {
            throw new InvalidOperationException(
                "The Speaking transcription provider returned no usable transcript segments.");
        }

        attempt.TranscriptJson = JsonSupport.Serialize(transcript);
        MarkTranscriptionProvenance(attempt, result.Provider, mock: false);
    }

    public async Task CompleteEvaluationAsync(BackgroundJobItem job, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(job.AttemptId)) return;

        var attempt = await db.Attempts.FirstAsync(x => x.Id == job.AttemptId, cancellationToken);
        var evaluation = await FindEvaluationForJobAsync(db, job, cancellationToken)
            ?? throw new InvalidOperationException($"Speaking evaluation for job {job.Id} does not exist.");
        var content = await db.ContentItems.FirstAsync(x => x.Id == attempt.ContentId, cancellationToken);

        // A pre-existing typed SpeakingSession (live-tutor or AI) carries its
        // own real transcript in SpeakingTranscripts, keyed by
        // SpeakingSessionId — see SpeakingAiAssessmentService.RunAssessmentAsync,
        // which reads it directly and never touches attempt.TranscriptJson.
        // Resolve it BEFORE the attempt-level transcript/ASR gate below so a
        // linked session's routing/grading never depends on
        // attemptTranscriptionProvider being configured, which it
        // legitimately isn't for that path (only the session-less
        // Attempt→Session bridge further down needs ASR).
        var linkedSession = await db.SpeakingSessions.AsNoTracking()
            .FirstOrDefaultAsync(s => s.AttemptId == attempt.Id, cancellationToken);

        var transcript = JsonSupport.Deserialize<List<SpeakingTranscriptLine>>(attempt.TranscriptJson, []);
        if (linkedSession is null && (transcript.Count == 0 || IsMockTranscript(attempt, transcript)))
        {
            try
            {
                await CompleteTranscriptionAsync(job, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex,
                    "Speaking transcription unavailable for attempt {AttemptId}; grading will remain retryable.",
                    attempt.Id);
                MarkTranscriptionUnavailable(attempt, evaluation);
                return;
            }
            transcript = JsonSupport.Deserialize<List<SpeakingTranscriptLine>>(attempt.TranscriptJson, []);
        }

        // ── No AI for LIVE-TUTOR Speaking (2026-06-11 rebuild) ─────────────
        // Speaking is AI-marked in AI mode (practice and exam). Only when the
        // candidate booked a human tutor as the patient (the linked
        // SpeakingSession is LiveTutor mode) does a human examiner mark it.
        // In that case park the evaluation as "awaiting human review"; the
        // finished session is in the tutor marking queue and the tutor's
        // SpeakingTutorAssessment becomes the released band.
        if (linkedSession is not null && linkedSession.Mode == SpeakingSessionMode.LiveTutor)
        {
            attempt.TranscriptJson = JsonSupport.Serialize(transcript);
            attempt.State = AttemptState.Submitted;
            evaluation.State = AsyncState.Queued;
            evaluation.StatusReasonCode = "awaiting_human_review";
            evaluation.StatusMessage = "Awaiting examiner marking.";
            evaluation.ScoreRange = "Pending review";
            evaluation.GradeRange = null;
            evaluation.Retryable = false;
            evaluation.RetryAfterMs = null;
            evaluation.LastTransitionAt = DateTimeOffset.UtcNow;
            evaluation.LearnerDisclaimer = "Your Speaking result is released after your tutor marks it.";
            logger.LogInformation(
                "Speaking attempt {AttemptId} is live-tutor — AI scoring skipped; routed to human examiner marking.",
                attempt.Id);
            return;
        }

        if (linkedSession is not null && sessionAssessor is not null)
        {
            var projection = await sessionAssessor.RunAssessmentAsync(linkedSession.Id, cancellationToken);
            ApplyCanonicalAssessment(attempt, evaluation, projection);
            await FeedErrorDnaAsync(attempt, projection, cancellationToken);
            return;
        }

        // ── Attempt→Session bridge (2026-09-09 acceptance-test fix) ────────
        // The learner-facing recorder at app/speaking/task/[id]/page.tsx (the
        // ONLY UI the Selection page links to) submits through the older
        // Attempt model and never creates a SpeakingSession, so every real
        // submission fell through to a hard-coded failure here since the W7
        // canonical-assessment cutover (commit ba5df294ad) — confirmed via a
        // full learner acceptance pass, see docs/speaking-attempt-session-
        // bridge-2026-09-09/README.md. Rather than resurrect the old
        // mock-transcript-based scorer (dishonest — it graded fabricated
        // text, not the candidate's actual speech), synthesize the typed
        // session this submission should have created, transcribe the
        // uploaded audio for real, and run it through the same canonical
        // assessor the typed-session flow already uses. Credits were
        // already charged when the Attempt was created (CreateAttemptAsync),
        // so this synthesized session must NOT go through
        // SpeakingSessionService.CreateSessionAsync (which reserves its own
        // warm-up credit) — it is inserted directly.
        if (sessionAssessor is not null
            && attemptTranscriptionProvider is not null
            && attemptTranscriptionProvider.ProviderCode != "mock"
            && !string.IsNullOrWhiteSpace(attempt.AudioObjectKey))
        {
            var card = await db.RolePlayCards.AsNoTracking()
                .FirstOrDefaultAsync(c => c.ContentItemId == attempt.ContentId, cancellationToken);
            if (card is not null)
            {
                SpeakingTranscriptionProviderResult? transcription = null;
                try
                {
                    transcription = await attemptTranscriptionProvider.TranscribeAsync(
                        attempt.AudioObjectKey!, "en", cancellationToken);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex,
                        "Attempt-bridge ASR transcription failed for attempt {AttemptId}; will surface a retryable failure.",
                        attempt.Id);
                }

                if (SpeakingTranscriptionPipeline.HasUsableSegments(transcription))
                {
                    var now = DateTimeOffset.UtcNow;
                    var bridgeSessionId = $"sps_{Guid.NewGuid():N}";
                    db.SpeakingSessions.Add(new SpeakingSession
                    {
                        Id = bridgeSessionId,
                        UserId = attempt.UserId,
                        RolePlayCardId = card.Id,
                        Mode = string.Equals(attempt.Mode, "exam", StringComparison.OrdinalIgnoreCase)
                            ? SpeakingSessionMode.AiExam
                            : SpeakingSessionMode.AiSelfPractice,
                        State = SpeakingSessionState.Finished,
                        AttemptId = attempt.Id,
                        PrepStartedAt = attempt.StartedAt,
                        RolePlayStartedAt = attempt.StartedAt,
                        EndedAt = now,
                        SubmittedAt = now,
                        ElapsedSeconds = attempt.ElapsedSeconds,
                        CreatedAt = attempt.StartedAt,
                        UpdatedAt = now,
                    });
                    var bridgeTranscript = new SpeakingTranscript
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        SpeakingSessionId = bridgeSessionId,
                    };
                    db.SpeakingTranscripts.Add(bridgeTranscript);
                    await SpeakingTranscriptionPipeline.PromoteLatestAsync(
                        db, bridgeTranscript, transcription, attemptTranscriptionProvider.ProviderCode, cancellationToken);
                    await db.SaveChangesAsync(cancellationToken);

                    var bridgeProjection = await sessionAssessor.RunAssessmentAsync(bridgeSessionId, cancellationToken);
                    ApplyCanonicalAssessment(attempt, evaluation, bridgeProjection);
                    await FeedErrorDnaAsync(attempt, bridgeProjection, cancellationToken);
                    return;
                }
            }
        }

        attempt.State = AttemptState.Submitted;
        evaluation.State = AsyncState.Failed;
        evaluation.StatusReasonCode = "speaking_transcription_unavailable";
        evaluation.StatusMessage = "We couldn't process your recording right now. Please try submitting again shortly.";
        evaluation.Retryable = true;
        evaluation.RetryAfterMs = 60_000;
        evaluation.LastTransitionAt = DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// The Evaluation a SpeakingEvaluation job was queued for. The job's
    /// ResourceId is that Evaluation's id (LearnerService.QueueSpeakingEvaluationAsync);
    /// a retry adds a NEW Evaluation for the same attempt, so an unordered
    /// AttemptId lookup could update a stale row. Jobs without a ResourceId
    /// fall back to the attempt's newest Evaluation.
    /// </summary>
    public static async Task<Evaluation?> FindEvaluationForJobAsync(
        LearnerDbContext db,
        BackgroundJobItem job,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(job.ResourceId))
        {
            var byId = await db.Evaluations.FirstOrDefaultAsync(x => x.Id == job.ResourceId, cancellationToken);
            if (byId is not null) return byId;
        }

        if (string.IsNullOrWhiteSpace(job.AttemptId)) return null;
        // Ordered in memory: SQLite cannot ORDER BY a DateTimeOffset, and an
        // attempt only ever has a handful of evaluations.
        var evaluations = await db.Evaluations
            .Where(x => x.AttemptId == job.AttemptId)
            .ToListAsync(cancellationToken);
        return evaluations.OrderByDescending(x => x.LastTransitionAt).FirstOrDefault();
    }

    private static void MarkTranscriptionUnavailable(Attempt attempt, Evaluation evaluation)
    {
        attempt.State = AttemptState.Submitted;
        evaluation.State = AsyncState.Failed;
        evaluation.StatusReasonCode = "speaking_transcription_unavailable";
        evaluation.StatusMessage = "We couldn't process your recording right now. Please try submitting again shortly.";
        evaluation.Retryable = true;
        evaluation.RetryAfterMs = 60_000;
        evaluation.LastTransitionAt = DateTimeOffset.UtcNow;
    }

    /// <summary>Maps a canonical <see cref="SpeakingAiAssessmentProjection"/>
    /// onto the legacy <see cref="Evaluation"/>/<see cref="Attempt"/> columns
    /// so <c>GetSpeakingEvaluationSummaryAsync</c> (the endpoint the
    /// learner's results page reads) renders real content.</summary>
    private static void ApplyCanonicalAssessment(Attempt attempt, Evaluation evaluation, SpeakingAiAssessmentProjection projection)
    {
        var criterionScores = new OetScoring.SpeakingCriterionScores(
            Intelligibility:      CriterionOf(projection, "intelligibility"),
            Fluency:              CriterionOf(projection, "fluency"),
            Appropriateness:      CriterionOf(projection, "appropriateness"),
            GrammarExpression:    CriterionOf(projection, "grammarExpression"),
            RelationshipBuilding: CriterionOf(projection, "relationshipBuilding"),
            PatientPerspective:   CriterionOf(projection, "patientPerspective"),
            Structure:            CriterionOf(projection, "structure"),
            InformationGathering: CriterionOf(projection, "informationGathering"),
            InformationGiving:    CriterionOf(projection, "informationGiving"));

        attempt.State = AttemptState.Completed;
        attempt.AnalysisJson = JsonSupport.Serialize(MergeAnalysis(attempt.AnalysisJson, new Dictionary<string, object?>
        {
            ["speakingBand"] = new
            {
                scaledEstimate = projection.EstimatedScaledScore,
                readinessBand = projection.ReadinessBand,
                criteriaSource = "ai_grounded",
            }
        }));

        evaluation.State = AsyncState.Completed;
        evaluation.StatusReasonCode = "canonical_speaking_assessment";
        evaluation.StatusMessage = "Scored by the canonical Speaking assessment pipeline.";
        // One reported score in 10-point steps (the projection already carries it); the former
        // "332-362"-style band was invented precision and not an OET reporting format.
        evaluation.ScoreRange = projection.EstimatedScaledScore.ToString(System.Globalization.CultureInfo.InvariantCulture);
        evaluation.ConfidenceBand = projection.ConfidenceBand switch
        {
            "high" => ConfidenceBand.High,
            "low" => ConfidenceBand.Low,
            _ => ConfidenceBand.Medium,
        };
        evaluation.CriterionScoresJson = JsonSupport.Serialize(
            BuildCriterionScores([], projection.EstimatedScaledScore, criterionScores));
        evaluation.ModelExplanationSafe = projection.OverallSummary;
        evaluation.Retryable = false;
        evaluation.RetryAfterMs = null;
        evaluation.GeneratedAt = projection.GeneratedAt;
        evaluation.LastTransitionAt = DateTimeOffset.UtcNow;
    }

    private static int CriterionOf(SpeakingAiAssessmentProjection projection, string code)
        => projection.CriterionScores.TryGetValue(code, out var score) ? score.Score : 0;

    /// <summary>
    /// F-044 (completion plan P04): a low criterion feeds the learner's Error DNA
    /// so recurring speaking weaknesses surface in training and planning. The gate
    /// is evidence, not invention: at or below HALF of the criterion's own
    /// MaxScore, from a non-low-confidence assessment. The pattern is the stable
    /// criterion code so recurrence aggregates across attempts, and the
    /// occurrence row (source = this attempt) makes a replayed evaluation free.
    /// Best-effort by contract: a feeder failure never fails grading.
    /// </summary>
    private async Task FeedErrorDnaAsync(Attempt attempt, SpeakingAiAssessmentProjection projection, CancellationToken cancellationToken)
    {
        if (errorDna is null) return;
        if (string.Equals(projection.ConfidenceBand, "low", StringComparison.OrdinalIgnoreCase)) return;

        foreach (var (code, criterion) in projection.CriterionScores)
        {
            if (criterion.MaxScore <= 0 || criterion.Score > criterion.MaxScore / 2) continue;
            try
            {
                await errorDna.RecordEvidenceAsync(
                    attempt.UserId, "speaking", code, "speaking", "speaking_assessment", attempt.Id, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Error-DNA feeder: failed to record speaking criterion {Criterion} for attempt {AttemptId}", code, attempt.Id);
            }
        }
    }

    private async Task RefundAiPackageCreditAsync(Attempt attempt, Evaluation evaluation, string reasonCode, CancellationToken cancellationToken)
    {
        if (aiPackageCreditService is null) return;

        await aiPackageCreditService.RefundAsync(
            attempt.UserId,
            evaluation.Id,
            $"refund:{evaluation.Id}:{reasonCode}",
            "Speaking grading failed before completion. Your AI package credit was refunded.",
            cancellationToken);
    }

    private static List<SpeakingTranscriptLine> ConvertProviderTranscript(
        SpeakingTranscriptionProviderResult result)
    {
        using var document = JsonDocument.Parse(result.SegmentsJson);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("The Speaking transcription provider returned an invalid segment list.");
        }

        var transcript = new List<SpeakingTranscriptLine>();
        var index = 0;
        foreach (var segment in document.RootElement.EnumerateArray())
        {
            if (segment.ValueKind != JsonValueKind.Object) continue;
            var text = ReadJsonString(segment, "text")?.Trim();
            if (string.IsNullOrWhiteSpace(text)) continue;

            var startMs = ReadJsonInt(segment, "startMs") ?? 0;
            var endMs = ReadJsonInt(segment, "endMs") ?? startMs;
            transcript.Add(new SpeakingTranscriptLine
            {
                Id = $"t{++index}",
                Speaker = ReadJsonString(segment, "speaker") ?? "candidate",
                Text = text,
                StartTime = Math.Max(0, startMs) / 1000d,
                EndTime = Math.Max(Math.Max(0, endMs), Math.Max(0, startMs)) / 1000d,
                Markers = []
            });
        }

        return transcript;
    }

    private static bool IsMockTranscript(
        Attempt attempt,
        IReadOnlyList<SpeakingTranscriptLine> transcript)
        => string.Equals(ReadTranscriptionProvider(attempt.AnalysisJson), "mock-dev", StringComparison.OrdinalIgnoreCase)
            || transcript.Any(line => line.Text.Contains("Mock development ASR transcript", StringComparison.OrdinalIgnoreCase));

    private void MarkTranscriptionProvenance(Attempt attempt, string provider, bool mock)
    {
        attempt.AnalysisJson = JsonSupport.Serialize(MergeAnalysis(attempt.AnalysisJson, new Dictionary<string, object?>
        {
            ["transcription"] = new
            {
                provider,
                provenance = mock ? "mock/dev" : "configured",
                mock,
                capturedAt = DateTimeOffset.UtcNow,
                warning = mock
                    ? "No production ASR provider was configured for this job; transcript text is explicit mock development evidence."
                    : null
            }
        }));
    }

    private static List<UnifiedFinding> MergeFindings(
        IReadOnlyList<LintFinding> ruleFindings,
        IReadOnlyList<GatewayFinding> gatewayFindings)
    {
        var merged = new List<UnifiedFinding>();
        merged.AddRange(ruleFindings.Select(f => new UnifiedFinding(
            f.RuleId,
            f.Severity.ToString().ToLowerInvariant(),
            f.Message,
            f.Quote,
            f.FixSuggestion)));
        merged.AddRange(gatewayFindings.Select(f => new UnifiedFinding(
            f.RuleId,
            f.Severity,
            f.Message,
            f.Quote,
            f.FixSuggestion)));

        return merged
            .GroupBy(f => $"{f.RuleId}|{f.Message}", StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(f => SeverityRank(f.Severity))
            .ThenBy(f => f.RuleId, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<SpeakingTranscriptLine> AttachMarkers(
        IReadOnlyList<SpeakingTranscriptLine> transcript,
        IReadOnlyList<UnifiedFinding> findings)
    {
        var cloned = transcript.Select(line => new SpeakingTranscriptLine
        {
            Id = line.Id,
            Speaker = line.Speaker,
            Text = line.Text,
            StartTime = line.StartTime,
            EndTime = line.EndTime,
            Markers = line.Markers?.ToList() ?? []
        }).ToList();

        var candidateLine = cloned.FirstOrDefault(line => string.Equals(line.Speaker, "candidate", StringComparison.OrdinalIgnoreCase))
                            ?? cloned.FirstOrDefault();
        if (candidateLine is null) return cloned;

        foreach (var (finding, index) in findings.Take(8).Select((finding, index) => (finding, index)))
        {
            candidateLine.Markers ??= [];
            candidateLine.Markers.Add(new Dictionary<string, object?>
            {
                ["id"] = $"tm-{index + 1}",
                ["type"] = CriterionFromFinding(finding),
                ["ruleId"] = finding.RuleId,
                ["severity"] = finding.Severity,
                ["startTime"] = candidateLine.StartTime,
                ["endTime"] = Math.Min(candidateLine.EndTime, candidateLine.StartTime + 6),
                ["text"] = finding.Quote ?? finding.RuleId,
                ["suggestion"] = finding.FixSuggestion ?? finding.Message
            });
        }

        return cloned;
    }

    private static ConfidenceBand ResolveConfidence(
        Attempt attempt,
        IReadOnlyList<UnifiedFinding> findings,
        AiGatewayResult? aiResult)
    {
        if (ReadTranscriptionProvider(attempt.AnalysisJson) == "mock-dev") return ConfidenceBand.Low;
        if (aiResult is null) return ConfidenceBand.Low;
        if (findings.Any(f => SeverityRank(f.Severity) <= 1)) return ConfidenceBand.Medium;
        return ConfidenceBand.High;
    }

    private static List<string> BuildStrengths(
        IReadOnlyList<UnifiedFinding> findings,
        IReadOnlyList<SpeakingTranscriptLine> transcript)
    {
        var strengths = new List<string>
        {
            "The attempt has recorded audio, transcript evidence, and a rulebook-grounded review trail.",
            "The feedback is organised around OET Speaking criteria so follow-up practice can stay focused."
        };

        if (findings.Count == 0)
        {
            strengths.Add("No critical Speaking rulebook violations were detected in the transcript evidence.");
        }

        if (transcript.Any(line => string.Equals(line.Speaker, "candidate", StringComparison.OrdinalIgnoreCase)))
        {
            strengths.Add("Candidate speech was available for transcript-linked feedback.");
        }

        return strengths.Take(3).ToList();
    }

    private static List<string> BuildIssues(IReadOnlyList<UnifiedFinding> findings, string analysisJson)
    {
        var issues = findings
            .Take(4)
            .Select(f => $"{f.RuleId}: {f.Message}")
            .ToList();

        if (ReadTranscriptionProvider(analysisJson) == "mock-dev")
        {
            issues.Insert(0, "Transcript confidence is limited because this environment used the mock development ASR provider.");
        }

        if (issues.Count == 0)
        {
            issues.Add("No major rulebook issue was detected; use transcript replay or tutor review for finer speaking nuance.");
        }

        return issues.Take(4).ToList();
    }

    private static List<object> BuildCriterionScores(
        IReadOnlyList<UnifiedFinding> findings,
        int scaledEstimate,
        OetScoring.SpeakingCriterionScores? aiCriterionScores)
    {
        // Stable 9-key Speaking criterion contract (Wave 1 of
        // docs/SPEAKING-MODULE-PLAN.md). Linguistic family is 0-6, clinical
        // family is 0-3. Per-criterion `score` is numeric (not a range)
        // so the contract is machine-readable. When the AI gateway
        // provided per-criterion scores via `criterionScores`, those are
        // authoritative. Otherwise we derive a deterministic baseline from
        // the rulebook findings so the shape stays stable for retries.
        var baselineLinguistic = scaledEstimate >= OetScoring.ScaledPassGradeB ? 4 : 3;
        var baselineClinical = scaledEstimate >= OetScoring.ScaledPassGradeB ? 2 : 1;

        int LinguisticScore(string code, Func<OetScoring.SpeakingCriterionScores, int>? aiPicker)
        {
            if (aiCriterionScores is { } cs && aiPicker is not null)
            {
                return Math.Clamp(aiPicker(cs), 0, 6);
            }
            var related = findings.Count(f => CriterionFromFinding(f) == code);
            return Math.Clamp(baselineLinguistic - related, 2, 5);
        }

        int ClinicalScore(string code, Func<OetScoring.SpeakingCriterionScores, int>? aiPicker)
        {
            if (aiCriterionScores is { } cs && aiPicker is not null)
            {
                return Math.Clamp(aiPicker(cs), 0, 3);
            }
            var related = findings.Count(f => CriterionFromFinding(f) == code);
            return Math.Clamp(baselineClinical - (related > 1 ? 1 : 0), 0, 3);
        }

        object Build(string code, string family, int max, int score, IEnumerable<string> linkedRuleIds)
            => new
            {
                criterionCode = code,
                family,
                score,
                max,
                scoreRange = $"{score}/{max}",
                confidenceBand = aiCriterionScores is null
                    ? (linkedRuleIds.Any() ? "medium" : "low")
                    : "high",
                source = aiCriterionScores is null ? "rulebook_fallback" : "ai_grounded",
                linkedRuleIds = linkedRuleIds.ToArray(),
                explanation = linkedRuleIds.Any()
                    ? "Rulebook findings are linked to this criterion in the transcript markers."
                    : aiCriterionScores is null
                        ? "No direct rulebook marker was linked to this criterion in the current transcript evidence."
                        : "Score derived from the grounded AI evaluation."
            };

        IEnumerable<string> Linked(string code) =>
            findings.Where(f => CriterionFromFinding(f) == code).Select(f => f.RuleId).Distinct();

        return
        [
            Build("intelligibility",      "linguistic", 6, LinguisticScore("intelligibility",      cs => cs.Intelligibility),      Linked("intelligibility")),
            Build("fluency",              "linguistic", 6, LinguisticScore("fluency",              cs => cs.Fluency),              Linked("fluency")),
            Build("appropriateness",      "linguistic", 6, LinguisticScore("appropriateness",      cs => cs.Appropriateness),      Linked("appropriateness")),
            Build("grammarExpression",    "linguistic", 6, LinguisticScore("grammarExpression",    cs => cs.GrammarExpression),    Linked("grammar")),
            Build("relationshipBuilding", "clinical",   3, ClinicalScore("relationshipBuilding",   cs => cs.RelationshipBuilding), Linked("relationshipBuilding")),
            Build("patientPerspective",   "clinical",   3, ClinicalScore("patientPerspective",     cs => cs.PatientPerspective),   Linked("patientPerspective")),
            Build("structure",            "clinical",   3, ClinicalScore("structure",              cs => cs.Structure),            Linked("providingStructure")),
            Build("informationGathering", "clinical",   3, ClinicalScore("informationGathering",   cs => cs.InformationGathering), Linked("informationGathering")),
            Build("informationGiving",    "clinical",   3, ClinicalScore("informationGiving",      cs => cs.InformationGiving),    Linked("informationGiving"))
        ];
    }

    private static List<object> BuildFeedbackItems(
        string evaluationId,
        IReadOnlyList<SpeakingTranscriptLine> transcript,
        IReadOnlyList<UnifiedFinding> findings)
    {
        var anchorLine = transcript.FirstOrDefault(line => string.Equals(line.Speaker, "candidate", StringComparison.OrdinalIgnoreCase))
                         ?? transcript.FirstOrDefault();
        return findings.Take(8).Select((finding, index) => (object)new
        {
            feedbackItemId = $"{evaluationId}-{index + 1}",
            criterionCode = CriterionFromFinding(finding),
            type = "rulebook_finding",
            ruleId = finding.RuleId,
            anchor = anchorLine is null
                ? null
                : new { lineId = anchorLine.Id, startTime = anchorLine.StartTime, endTime = anchorLine.EndTime },
            message = finding.Message,
            severity = finding.Severity,
            suggestedFix = finding.FixSuggestion ?? "Repeat the segment using a clearer, patient-safe clinical phrase."
        }).ToList();
    }

    private static List<object> BuildPhrasingSegments(IReadOnlyList<UnifiedFinding> findings)
    {
        var segments = findings
            .Where(f => !string.IsNullOrWhiteSpace(f.FixSuggestion) || !string.IsNullOrWhiteSpace(f.Quote))
            .Take(5)
            .Select((finding, index) => (object)new
            {
                id = $"phr-{index + 1}",
                ruleId = finding.RuleId,
                originalPhrase = finding.Quote ?? finding.RuleId,
                issueExplanation = finding.Message,
                strongerAlternative = finding.FixSuggestion ?? "Use a clearer patient-centred phrase.",
                drillPrompt = "Repeat this part once, keeping the meaning but improving clarity and tone."
            })
            .ToList();

        if (segments.Count == 0)
        {
            segments.Add(new
            {
                id = "phr-1",
                ruleId = "speaking-general",
                originalPhrase = "Transition between role-card tasks",
                issueExplanation = "Use phrasing drills to keep the role play structured without sounding scripted.",
                strongerAlternative = "Let me first check what matters most to you, then I will explain the next step.",
                drillPrompt = "Say this transition twice, then adapt it to the role card."
            });
        }

        return segments;
    }

    private static Dictionary<string, object?> MergeAnalysis(string? currentJson, Dictionary<string, object?> updates)
    {
        var current = JsonSupport.Deserialize<Dictionary<string, object?>>(currentJson, new Dictionary<string, object?>());
        foreach (var update in updates)
        {
            current[update.Key] = update.Value;
        }

        return current;
    }

    private static int[] BuildWaveformPeaks(string audioMetadataJson)
    {
        var duration = ReadDurationSeconds(audioMetadataJson) ?? 120;
        var seed = Math.Clamp(duration, 30, 300);
        return Enumerable.Range(0, 12)
            .Select(i => 8 + (int)Math.Round(Math.Abs(Math.Sin((i + 1) * seed / 37.0)) * 18))
            .ToArray();
    }

    private static string CriterionFromFinding(UnifiedFinding finding)
    {
        var text = $"{finding.RuleId} {finding.Message}".ToLowerInvariant();
        // Clinical Communication (5 criteria, 0–3) — route first so clinical cues win over generic linguistic keywords.
        if (text.Contains("empathy") || text.Contains("rapport") || text.Contains("greeting") || text.Contains("introduc") || text.Contains("judgemental") || text.Contains("respectful") || text.Contains("attitude"))
            return "relationshipBuilding";
        if (text.Contains("patient's perspective") || text.Contains("patient perspective") || text.Contains("concerns") || text.Contains("expectations") || text.Contains("cue") || text.Contains("ideas"))
            return "patientPerspective";
        if (text.Contains("signpost") || text.Contains("structure") || text.Contains("sequence") || text.Contains("organising") || text.Contains("organizing") || text.Contains("recap") || text.Contains("summariz") || text.Contains("summaris"))
            return "providingStructure";
        if (text.Contains("open question") || text.Contains("closed question") || text.Contains("compound question") || text.Contains("leading question") || text.Contains("clarifying") || text.Contains("information gather"))
            return "informationGathering";
        if (text.Contains("check") && text.Contains("understanding") || text.Contains("information giving") || text.Contains("pause") || text.Contains("silence") || text.Contains("warning shot") || text.Contains("feedback") || text.Contains("explain"))
            return "informationGiving";
        // Linguistic (4 criteria, 0–6)
        if (text.Contains("jargon") || text.Contains("plain") || text.Contains("grammar") || text.Contains("expression"))
            return "grammar";
        if (text.Contains("sensitive") || text.Contains("tone") || text.Contains("register") || text.Contains("appropriate"))
            return "appropriateness";
        if (text.Contains("monologue") || text.Contains("hesitation") || text.Contains("fluency") || text.Contains("filler"))
            return "fluency";
        return "intelligibility";
    }

    private static int SeverityRank(string severity) => severity.Trim().ToLowerInvariant() switch
    {
        "critical" => 0,
        "major" => 1,
        "minor" => 2,
        _ => 3
    };

    private static int SecondsToMilliseconds(double seconds) => (int)Math.Round(seconds * 1000);

    private static int? ReadDurationSeconds(string audioMetadataJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(audioMetadataJson) ? "{}" : audioMetadataJson);
            if (doc.RootElement.TryGetProperty("durationSeconds", out var duration) && duration.TryGetInt32(out var value))
            {
                return value;
            }
        }
        catch
        {
            return null;
        }

        return null;
    }

    private static string? ReadString(string? json, string property)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        }
        catch
        {
            return null;
        }
    }

    private static string NormalizeCardType(string? scenarioType, string detailJson)
    {
        var raw = scenarioType ?? ReadString(detailJson, "cardType") ?? ReadString(detailJson, "scenarioType") ?? "general_roleplay";
        var normalized = raw.Trim().ToLowerInvariant().Replace("-", "_").Replace(" ", "_");
        return normalized.Contains("breaking") || normalized.Contains("bad_news")
            ? "breaking_bad_news"
            : normalized;
    }

    private static ExamProfession ParseProfession(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return ExamProfession.Medicine;
        var normalized = raw.Replace("-", "", StringComparison.Ordinal)
            .Replace("_", "", StringComparison.Ordinal)
            .Replace(" ", "", StringComparison.Ordinal);
        return Enum.TryParse<ExamProfession>(normalized, ignoreCase: true, out var parsed)
            ? parsed
            : ExamProfession.Medicine;
    }

    private static string? ReadJsonString(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int? ReadJsonInt(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt32(out var i) => i,
            JsonValueKind.Number => (int)Math.Round(value.GetDouble()),
            JsonValueKind.String when int.TryParse(value.GetString(), out var s) => s,
            _ => null,
        };
    }

    private static string? ReadTranscriptionProvider(string analysisJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(analysisJson) ? "{}" : analysisJson);
            if (doc.RootElement.TryGetProperty("transcription", out var transcription)
                && transcription.TryGetProperty("provider", out var provider)
                && provider.ValueKind == JsonValueKind.String)
            {
                return provider.GetString();
            }
        }
        catch
        {
            return null;
        }

        return null;
    }

    private sealed class SpeakingTranscriptLine
    {
        public string Id { get; set; } = "";
        public string Speaker { get; set; } = "candidate";
        public string Text { get; set; } = "";
        public double StartTime { get; set; }
        public double EndTime { get; set; }
        public List<Dictionary<string, object?>>? Markers { get; set; }
    }

    private sealed record GatewayFinding(
        string RuleId,
        string Severity,
        string Message,
        string? Quote,
        string? FixSuggestion);

    private sealed record UnifiedFinding(
        string RuleId,
        string Severity,
        string Message,
        string? Quote,
        string? FixSuggestion);
}

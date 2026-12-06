using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Rulebook;

namespace OetLearner.Api.Services.Writing;

public sealed record WritingSignOffDefect(string Rule, string Detail, string? Severity, string? SourceLine);

public sealed record WritingModelAnswerSignOffRequest(
    string Decision,
    string ExpectedAnswerSha256,
    string RecipientRelationship,
    string RecipientEvidence,
    string? RecipientHumanDecision,
    string FunctionalType,
    string FunctionEvidence,
    string SourceEvidence,
    string SourceComparison,
    IReadOnlyList<WritingSignOffDefect>? Defects,
    string? FixSummary,
    IReadOnlyDictionary<string, string>? FlagDispositions,
    string ReviewerA,
    string ReviewerB,
    string? SemanticReview,
    string? ExceptionRef,
    string? Note);

public sealed record WritingModelAnswerOwnerSignOffRequest(IReadOnlyList<Guid> ScenarioIds, string? Note);

public sealed record WritingModelAnswerEditorialView(
    Guid ScenarioId,
    string? AnswerSha256,
    string State,
    string ReaderRelationship,
    string ReaderEvidence,
    string EditorialVersion,
    IReadOnlyList<WritingEditorialFlag> Flags);

public sealed record WritingModelAnswerRegisterRow(
    Guid ScenarioId,
    string? Code,
    string Title,
    string Profession,
    string LetterType,
    string AnswerStatus,
    bool IsCandidateVisible,
    bool ServedToCandidates,
    string? ValidatorVersion,
    int? BodyWordCount,
    string? AnswerSha256,
    string? ServedSha256,
    string? SourcePdfSha256,
    bool HasAnswerSheetPdf,
    string State,
    string ReaderRelationship,
    int OpenFlags,
    string? Decision,
    string? RecipientRelationship,
    string? RecipientEvidence,
    string? FunctionalType,
    string? FunctionEvidence,
    string? SourceEvidence,
    string? SourceComparison,
    string? DefectsJson,
    string? FixSummary,
    string? ReviewerA,
    string? ReviewerB,
    string? SemanticReview,
    string? ExceptionRef,
    DateTimeOffset? RecordedAt,
    string? OwnerSignedByUserId,
    DateTimeOffset? OwnerSignedAt);

public sealed record WritingModelAnswerRegister(
    DateTimeOffset GeneratedAt,
    string ValidatorVersion,
    string HouseStyleVersion,
    string EditorialVersion,
    int Total,
    IReadOnlyDictionary<string, int> ByState,
    IReadOnlyList<WritingModelAnswerRegisterRow> Rows);

public interface IWritingModelAnswerSignOffService
{
    Task<WritingModelAnswerEditorialView?> GetEditorialAsync(Guid scenarioId, CancellationToken ct);
    Task<IReadOnlyList<WritingEditorialFlag>> ReviewDraftAsync(Guid scenarioId, string letterText, CancellationToken ct);
    Task<WritingModelAnswerEditorialView> RecordAsync(Guid scenarioId, WritingModelAnswerSignOffRequest request, string adminUserId, CancellationToken ct);
    Task<int> OwnerSignAsync(WritingModelAnswerOwnerSignOffRequest request, string adminUserId, CancellationToken ct);
    Task<WritingModelAnswerRegister> RegisterAsync(CancellationToken ct);
}

/// <summary>
/// The source-grounded editorial sign-off of a Model Answer (owner P0 handover, 6 Nov 2026). A Ready flag or a validator pass does not
/// establish the quality of the opening, the clinical relevance or the reasoning, so this decision is recorded on its own: who read the
/// original source, what they found, who reviewed it independently, and the exact hashes it covers. It governs publishing only.
/// A live answer stays live whatever its state, and candidate grading never reads any of this.
/// </summary>
public static class WritingModelAnswerSignOffs
{
    public const string StateAwaitingReview = "awaiting_review";
    public const string StateNeedsSourceReview = "needs_source_review";
    public const string StateNeedsClinicalReview = "needs_clinical_review";
    public const string StateRejected = "rejected";
    public const string StateStale = "stale";
    public const string StateIndependentlyReviewed = "independently_reviewed";
    // The reviewers approve this text as better than what was live, but a clinical or source question stays open with the owner. It may
    // be published, because it fixes real defects and leaves the questioned value exactly as the source prints it, but it is never "fully
    // approved": the owner's sign-off refuses it until a new sign-off records the question as closed.
    public const string StateOpenException = "reviewed_exception_open";
    public const string StateOwnerSigned = "owner_signed";

    public static readonly IReadOnlySet<string> Recipients = new HashSet<string>(StringComparer.Ordinal)
    {
        "known_treating_doctor", "new_doctor", "care_home_or_known_non_gp", "other", "unclear",
    };

    public static readonly IReadOnlySet<string> Functions = new HashSet<string>(StringComparer.Ordinal)
    {
        "discharge_present", "discharge_completed", "update", "referral", "urgent_referral", "transfer", "other",
    };

    public static readonly IReadOnlySet<string> SourceEvidenceKinds = new HashSet<string>(StringComparer.Ordinal)
    {
        "pdf_text", "ocr_reading", "page_image",
        // A task made in the AI Command Centre Writing Factory has no original page: its case notes are the source (and are re-checked at publication).
        "factory_case_notes",
    };

    private static readonly IReadOnlySet<string> Decisions = new HashSet<string>(StringComparer.Ordinal)
    {
        WritingModelAnswerSignOffDecision.Approved, WritingModelAnswerSignOffDecision.NeedsSourceReview,
        WritingModelAnswerSignOffDecision.NeedsClinicalReview, WritingModelAnswerSignOffDecision.Rejected,
    };

    public static string Sha256(string? text)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text ?? string.Empty))).ToLowerInvariant();

    public static bool AllowsPublishing(string state) => state is StateIndependentlyReviewed or StateOpenException or StateOwnerSigned;

    /// <summary>The state of the newest sign-off against the live text and source. Pure: the self-check calls it directly.</summary>
    public static string Describe(WritingModelAnswerSignOff? signOff, string? answerText, string currentSourceHash, string? currentPdfSha256)
    {
        if (signOff is null) return StateAwaitingReview;
        if (!string.Equals(signOff.AnswerSha256, Sha256(answerText), StringComparison.OrdinalIgnoreCase)
            || !string.Equals(signOff.SourceContentHash, currentSourceHash, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(signOff.SourcePdfSha256 ?? string.Empty, currentPdfSha256 ?? string.Empty, StringComparison.OrdinalIgnoreCase))
        {
            return StateStale;
        }
        return signOff.Decision switch
        {
            WritingModelAnswerSignOffDecision.Approved when !string.IsNullOrWhiteSpace(signOff.ExceptionRef) => StateOpenException,
            WritingModelAnswerSignOffDecision.Approved => signOff.OwnerSignedAt is null ? StateIndependentlyReviewed : StateOwnerSigned,
            WritingModelAnswerSignOffDecision.NeedsSourceReview => StateNeedsSourceReview,
            WritingModelAnswerSignOffDecision.NeedsClinicalReview => StateNeedsClinicalReview,
            _ => StateRejected,
        };
    }

    /// <summary>Why a sign-off request cannot be recorded. Pure: an empty list means it can. Unclear never passes silently.</summary>
    public static IReadOnlyList<string> Refusals(WritingModelAnswerSignOffRequest request, IReadOnlyList<WritingEditorialFlag> flags, bool classifierUnclear)
    {
        var refusals = new List<string>();
        if (!Decisions.Contains(request.Decision ?? string.Empty)) refusals.Add("Unknown decision.");
        if (!Recipients.Contains(request.RecipientRelationship ?? string.Empty)) refusals.Add("Unknown recipient relationship.");
        if (!Functions.Contains(request.FunctionalType ?? string.Empty)) refusals.Add("Unknown functional type.");
        if (!SourceEvidenceKinds.Contains(request.SourceEvidence ?? string.Empty)) refusals.Add("Say how the original page was read (pdf_text, ocr_reading, page_image or factory_case_notes).");
        if (string.IsNullOrWhiteSpace(request.RecipientEvidence)) refusals.Add("Give the evidence for the recipient relationship.");
        if (string.IsNullOrWhiteSpace(request.FunctionEvidence)) refusals.Add("Give the evidence for the letter's function.");
        if (string.IsNullOrWhiteSpace(request.SourceComparison)) refusals.Add("Record the comparison of the source PDF, the task, the notes and the letter.");
        if (string.IsNullOrWhiteSpace(request.ReviewerA)) refusals.Add("Name the first reviewer.");
        if (request.Decision != WritingModelAnswerSignOffDecision.Approved) return refusals;

        if (string.IsNullOrWhiteSpace(request.ReviewerB)) refusals.Add("An approval needs an independent second reviewer.");
        else if (string.Equals(request.ReviewerA?.Trim(), request.ReviewerB.Trim(), StringComparison.OrdinalIgnoreCase))
            refusals.Add("The second reviewer must be independent of the first.");
        if (request.RecipientRelationship == "unclear")
            refusals.Add("An unclear recipient cannot be approved: settle it first.");
        if (classifierUnclear && string.IsNullOrWhiteSpace(request.RecipientHumanDecision))
            refusals.Add("The task leaves the GP relationship unclear, so an approval must record the human decision that settled it.");
        var dispositions = request.FlagDispositions ?? new Dictionary<string, string>();
        foreach (var flag in flags)
        {
            if (!dispositions.TryGetValue(flag.Key, out var text) || string.IsNullOrWhiteSpace(text))
                refusals.Add("Editorial flag " + flag.Key + " has no written disposition.");
        }
        return refusals;
    }

    internal static async Task<(string SourceHash, string? PdfSha, IReadOnlyList<string> Lines, WritingScenario? Scenario)> SourceAsync(
        LearnerDbContext db, Guid scenarioId, CancellationToken ct)
    {
        var scenario = await db.WritingScenarios.AsNoTracking().FirstOrDefaultAsync(s => s.Id == scenarioId, ct);
        var sentences = await db.WritingScenarioStructuredSentences.AsNoTracking()
            .Where(s => s.ScenarioId == scenarioId)
            .OrderBy(s => s.Ordinal)
            .Select(s => new { s.SentenceText, s.RelevanceLabel })
            .ToListAsync(ct);
        string? pdfSha = null;
        if (!string.IsNullOrWhiteSpace(scenario?.StimulusPdfMediaAssetId))
        {
            pdfSha = await db.MediaAssets.AsNoTracking()
                .Where(m => m.Id == scenario.StimulusPdfMediaAssetId)
                .Select(m => m.Sha256)
                .FirstOrDefaultAsync(ct);
        }
        var hash = WritingTaskModelAnswerService.ComputeSourceContentHash(
            scenario?.TaskPromptMarkdown ?? string.Empty,
            sentences.Select(s => (s.SentenceText, s.RelevanceLabel)));
        return (hash, pdfSha, sentences.Select(s => s.SentenceText).ToList(), scenario);
    }

    internal static async Task<string> StateAsync(LearnerDbContext db, WritingTaskModelAnswer row, CancellationToken ct)
    {
        var (sourceHash, pdfSha, _, _) = await SourceAsync(db, row.ScenarioId, ct);
        var signOff = await db.WritingModelAnswerSignOffs.AsNoTracking()
            .Where(s => s.ScenarioId == row.ScenarioId)
            .OrderByDescending(s => s.RecordedAt)
            .FirstOrDefaultAsync(ct);
        return Describe(signOff, row.ModelAnswerText, sourceHash, pdfSha);
    }
}

public sealed class WritingModelAnswerSignOffService(LearnerDbContext db, TimeProvider clock) : IWritingModelAnswerSignOffService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<WritingModelAnswerEditorialView?> GetEditorialAsync(Guid scenarioId, CancellationToken ct)
    {
        var row = await db.WritingTaskModelAnswers.AsNoTracking().FirstOrDefaultAsync(a => a.ScenarioId == scenarioId, ct);
        if (row is null) return null;
        var (sourceHash, pdfSha, lines, scenario) = await WritingModelAnswerSignOffs.SourceAsync(db, scenarioId, ct);
        if (scenario is null) return null;
        var signOff = await Latest(scenarioId, ct);
        var reader = WritingReaderKnowledge.Classify(scenario.TaskPromptMarkdown, string.Join("\n", lines), scenario.LetterType);
        return new WritingModelAnswerEditorialView(
            scenarioId,
            WritingModelAnswerSignOffs.Sha256(row.ModelAnswerText),
            WritingModelAnswerSignOffs.Describe(signOff, row.ModelAnswerText, sourceHash, pdfSha),
            reader.Code,
            reader.Evidence,
            WritingModelAnswerEditorialCheck.Version,
            WritingModelAnswerEditorialCheck.Review(scenario.TaskPromptMarkdown, lines, row.ModelAnswerText, scenario.LetterType));
    }

    public async Task<IReadOnlyList<WritingEditorialFlag>> ReviewDraftAsync(Guid scenarioId, string letterText, CancellationToken ct)
    {
        var (_, _, lines, scenario) = await WritingModelAnswerSignOffs.SourceAsync(db, scenarioId, ct);
        if (scenario is null) throw ApiException.NotFound("writing_scenario_not_found", "Writing task was not found.");
        return WritingModelAnswerEditorialCheck.Review(scenario.TaskPromptMarkdown, lines, letterText, scenario.LetterType);
    }

    public async Task<WritingModelAnswerEditorialView> RecordAsync(Guid scenarioId, WritingModelAnswerSignOffRequest request, string adminUserId, CancellationToken ct)
    {
        var row = await db.WritingTaskModelAnswers.AsNoTracking().FirstOrDefaultAsync(a => a.ScenarioId == scenarioId, ct)
            ?? throw ApiException.NotFound("writing_model_answer_not_found", "No model answer has been generated for this task yet.");
        var (sourceHash, pdfSha, lines, scenario) = await WritingModelAnswerSignOffs.SourceAsync(db, scenarioId, ct);
        if (scenario is null) throw ApiException.NotFound("writing_scenario_not_found", "Writing task was not found.");

        var answerHash = WritingModelAnswerSignOffs.Sha256(row.ModelAnswerText);
        if (!string.Equals(answerHash, request.ExpectedAnswerSha256?.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw ApiException.Validation("model_answer_signoff_text_changed",
                "The stored answer is not the text this sign-off reviewed (stored " + answerHash + "). Review the current text.");
        }

        var flags = WritingModelAnswerEditorialCheck.Review(scenario.TaskPromptMarkdown, lines, row.ModelAnswerText, scenario.LetterType);
        var unclear = WritingReaderKnowledge.Classify(scenario.TaskPromptMarkdown, string.Join("\n", lines), scenario.LetterType).NeedsHumanReview;
        var refusals = WritingModelAnswerSignOffs.Refusals(request, flags, unclear);
        if (refusals.Count > 0)
            throw ApiException.Validation("model_answer_signoff_refused", string.Join(" ", refusals));

        var now = clock.GetUtcNow();
        var dispositions = request.FlagDispositions ?? new Dictionary<string, string>();
        var signOff = new WritingModelAnswerSignOff
        {
            Id = Guid.NewGuid(),
            ScenarioId = scenarioId,
            AnswerSha256 = answerHash,
            AnswerText = row.ModelAnswerText ?? string.Empty,
            SourceContentHash = sourceHash,
            SourcePdfSha256 = pdfSha,
            ValidatorVersion = row.ValidatorVersion,
            HouseStyleVersion = WritingRev8HouseStyle.Version,
            Decision = request.Decision,
            RecipientRelationship = request.RecipientRelationship,
            RecipientEvidence = request.RecipientEvidence,
            RecipientHumanDecision = request.RecipientHumanDecision,
            FunctionalType = request.FunctionalType,
            FunctionEvidence = request.FunctionEvidence,
            SourceEvidence = request.SourceEvidence,
            SourceComparison = request.SourceComparison,
            DefectsJson = JsonSerializer.Serialize(request.Defects ?? [], Json),
            FixSummary = request.FixSummary,
            FlagsJson = JsonSerializer.Serialize(flags.Select(f => new { f.Key, f.Code, f.Quote, disposition = dispositions.GetValueOrDefault(f.Key) }), Json),
            ReviewerA = request.ReviewerA,
            ReviewerB = request.ReviewerB ?? string.Empty,
            SemanticReview = request.SemanticReview,
            ExceptionRef = request.ExceptionRef,
            Note = request.Note,
            RecordedByUserId = adminUserId,
            RecordedAt = now,
        };
        db.WritingModelAnswerSignOffs.Add(signOff);
        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"aud-{Guid.NewGuid():N}",
            OccurredAt = now,
            ActorId = adminUserId,
            ActorName = adminUserId,
            Action = "writing.model_answer.signoff_recorded",
            ResourceType = "WritingTaskModelAnswer",
            ResourceId = scenarioId.ToString("D"),
            Details = JsonSerializer.Serialize(new { signOff.Id, request.Decision, answerSha256 = answerHash, sourceContentHash = sourceHash, sourcePdfSha256 = pdfSha, request.ReviewerA, request.ReviewerB }, Json),
        });
        await db.SaveChangesAsync(ct);

        return (await GetEditorialAsync(scenarioId, ct))!;
    }

    public async Task<int> OwnerSignAsync(WritingModelAnswerOwnerSignOffRequest request, string adminUserId, CancellationToken ct)
    {
        var ids = (request.ScenarioIds ?? []).Distinct().ToList();
        var now = clock.GetUtcNow();
        var signed = 0;
        foreach (var scenarioId in ids)
        {
            var signOff = await db.WritingModelAnswerSignOffs
                .Where(s => s.ScenarioId == scenarioId)
                .OrderByDescending(s => s.RecordedAt)
                .FirstOrDefaultAsync(ct);
            var row = await db.WritingTaskModelAnswers.AsNoTracking().FirstOrDefaultAsync(a => a.ScenarioId == scenarioId, ct);
            if (signOff is null || row is null) continue;
            var (sourceHash, pdfSha, _, _) = await WritingModelAnswerSignOffs.SourceAsync(db, scenarioId, ct);
            // A person signs what the reviewers approved and what is still live. Anything else stays open.
            if (WritingModelAnswerSignOffs.Describe(signOff, row.ModelAnswerText, sourceHash, pdfSha) != WritingModelAnswerSignOffs.StateIndependentlyReviewed) continue;
            signOff.OwnerSignedByUserId = adminUserId;
            signOff.OwnerSignedAt = now;
            signOff.OwnerNote = request.Note;
            db.AuditEvents.Add(new AuditEvent
            {
                Id = $"aud-{Guid.NewGuid():N}",
                OccurredAt = now,
                ActorId = adminUserId,
                ActorName = adminUserId,
                Action = "writing.model_answer.owner_signed",
                ResourceType = "WritingTaskModelAnswer",
                ResourceId = scenarioId.ToString("D"),
                Details = JsonSerializer.Serialize(new { signOff.Id, answerSha256 = signOff.AnswerSha256, request.Note }, Json),
            });
            signed++;
        }
        await db.SaveChangesAsync(ct);
        return signed;
    }

    public async Task<WritingModelAnswerRegister> RegisterAsync(CancellationToken ct)
    {
        var scenarios = await db.WritingScenarios.AsNoTracking().Where(s => s.Status == "published").ToListAsync(ct);
        var ids = scenarios.Select(s => s.Id).ToList();
        var answers = await db.WritingTaskModelAnswers.AsNoTracking().Where(a => ids.Contains(a.ScenarioId)).ToDictionaryAsync(a => a.ScenarioId, ct);
        var sentences = (await db.WritingScenarioStructuredSentences.AsNoTracking()
                .Where(s => ids.Contains(s.ScenarioId))
                .OrderBy(s => s.Ordinal)
                .Select(s => new { s.ScenarioId, s.SentenceText, s.RelevanceLabel })
                .ToListAsync(ct))
            .ToLookup(s => s.ScenarioId);
        var assetIds = scenarios.Select(s => s.StimulusPdfMediaAssetId).Where(a => a is not null).Distinct().ToList();
        var pdfHashes = await db.MediaAssets.AsNoTracking().Where(m => assetIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.Sha256, ct);
        var signOffs = (await db.WritingModelAnswerSignOffs.AsNoTracking().Where(s => ids.Contains(s.ScenarioId)).ToListAsync(ct))
            .GroupBy(s => s.ScenarioId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(s => s.RecordedAt).First());

        var rows = new List<WritingModelAnswerRegisterRow>(scenarios.Count);
        foreach (var scenario in scenarios.OrderBy(s => s.Profession, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Title, StringComparer.OrdinalIgnoreCase))
        {
            answers.TryGetValue(scenario.Id, out var answer);
            signOffs.TryGetValue(scenario.Id, out var signOff);
            var lines = sentences[scenario.Id].Select(s => s.SentenceText).ToList();
            var sourceHash = WritingTaskModelAnswerService.ComputeSourceContentHash(
                scenario.TaskPromptMarkdown ?? string.Empty,
                sentences[scenario.Id].Select(s => (s.SentenceText, s.RelevanceLabel)));
            var pdfSha = scenario.StimulusPdfMediaAssetId is { } asset ? pdfHashes.GetValueOrDefault(asset) : null;
            var state = WritingModelAnswerSignOffs.Describe(signOff, answer?.ModelAnswerText, sourceHash, pdfSha);
            var served = WritingTaskModelAnswerService.IsVerifiedForCandidates(answer);
            var reader = WritingReaderKnowledge.Classify(scenario.TaskPromptMarkdown, string.Join("\n", lines), scenario.LetterType);
            var flags = WritingModelAnswerEditorialCheck.Review(scenario.TaskPromptMarkdown, lines, answer?.ModelAnswerText, scenario.LetterType);
            var answerHash = answer is null ? null : WritingModelAnswerSignOffs.Sha256(answer.ModelAnswerText);
            rows.Add(new WritingModelAnswerRegisterRow(
                scenario.Id, scenario.InternalCode, scenario.Title, scenario.Profession, scenario.LetterType,
                answer?.Status.ToString() ?? "None", answer?.IsCandidateVisible ?? false, served, answer?.ValidatorVersion, answer?.BodyWordCount,
                answerHash, served ? answerHash : null, pdfSha, !string.IsNullOrWhiteSpace(scenario.AnswerSheetPdfMediaAssetId),
                state, reader.Code, OpenFlagCount(flags, signOff),
                signOff?.Decision, signOff?.RecipientRelationship, signOff?.RecipientEvidence, signOff?.FunctionalType, signOff?.FunctionEvidence,
                signOff?.SourceEvidence, signOff?.SourceComparison, signOff?.DefectsJson, signOff?.FixSummary, signOff?.ReviewerA, signOff?.ReviewerB,
                signOff?.SemanticReview, signOff?.ExceptionRef, signOff?.RecordedAt, signOff?.OwnerSignedByUserId, signOff?.OwnerSignedAt));
        }

        return new WritingModelAnswerRegister(
            clock.GetUtcNow(), WritingRuleEngine.ValidatorVersion, WritingRev8HouseStyle.Version, WritingModelAnswerEditorialCheck.Version,
            rows.Count,
            rows.GroupBy(r => r.State).ToDictionary(g => g.Key, g => g.Count()),
            rows);
    }

    private static int OpenFlagCount(IReadOnlyList<WritingEditorialFlag> flags, WritingModelAnswerSignOff? signOff)
    {
        if (flags.Count == 0 || signOff is null) return flags.Count;
        try
        {
            using var doc = JsonDocument.Parse(signOff.FlagsJson);
            var done = doc.RootElement.EnumerateArray()
                .Where(e => e.TryGetProperty("disposition", out var d) && d.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(d.GetString()))
                .Select(e => e.GetProperty("key").GetString())
                .ToHashSet(StringComparer.Ordinal);
            return flags.Count(f => !done.Contains(f.Key));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return flags.Count;
        }
    }

    private Task<WritingModelAnswerSignOff?> Latest(Guid scenarioId, CancellationToken ct)
        => db.WritingModelAnswerSignOffs.AsNoTracking()
            .Where(s => s.ScenarioId == scenarioId)
            .OrderByDescending(s => s.RecordedAt)
            .FirstOrDefaultAsync(ct);
}

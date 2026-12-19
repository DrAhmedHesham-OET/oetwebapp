using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiCommandCentre.Library;
using OetLearner.Api.Services.Entitlements;
using OetLearner.Api.Services.TunableConfig;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

// Self-service publication of an approved Writing Factory version as a learner Writing task (owner request, 6 Dec 2026, item 3). The Command Centre's own
// publish endpoint stays the one place that publishes (Super Admin, audited, rollback). This file adds what was missing between "approved" and "visible to
// learners": (1) a draft website task made from the exact approved version through the website's EXISTING services (task, structured case notes, Model Answer
// import), (2) a recorded, explicitly confirmed editorial sign-off made from the Factory's own evidence, and (3) a publication target that runs the website's
// own approve and publish gates. Nothing here edits a learner screen, a grading rule, the exam-format policy or any package; no AI provider is called.

/// <summary>The link between one Factory version and the website task made from it (RefId = the version id). Kept beside the version, never inside its content or hash.</summary>
public sealed record AiccWrTaskLink(
    string VersionId, string AssetId, string ContentHash, string ScenarioId, string InternalCode, string ModelAnswerSha256,
    string PreparedBy, DateTimeOffset PreparedAt, string? SignedOffBy, DateTimeOffset? SignedOffAt);

internal static class AiccWrLinks
{
    public const string Prepared = "prepared";
    public const string Published = "published";
    public const string Archived = "archived";

    public static Task<AiccDocument?> FindAsync(LearnerDbContext db, string versionId, CancellationToken ct)
        => db.AiccDocuments.FirstOrDefaultAsync(d => d.Kind == AiccWrConstants.DocTaskLink && d.RefId == versionId, ct);

    public static AiccWrTaskLink Read(AiccDocument doc)
        => JsonSerializer.Deserialize<AiccWrTaskLink>(doc.BodyJson, JsonSupport.Options)
           ?? throw ApiException.Conflict("aicc_wr_link_unreadable", "The record linking this version to its learner task cannot be read.");

    public static void Write(AiccDocument doc, AiccWrTaskLink link, string status)
    {
        doc.BodyJson = JsonSupport.Serialize(link);
        doc.Status = status;
        doc.UpdatedAt = AiccHash.NowMicros();
    }

    public static AiccDocument New(string versionId, AiccWrTaskLink link, string status, string createdBy)
    {
        var now = AiccHash.NowMicros();
        return new AiccDocument
        {
            Id = Guid.NewGuid().ToString("N"), Kind = AiccWrConstants.DocTaskLink, RefId = versionId, Status = status, BodyJson = JsonSupport.Serialize(link),
            CreatedBy = createdBy, CreatedAt = now, UpdatedAt = now,
        };
    }
}

public sealed record AiccWrFlagView(string Key, string Code, string Message, string? Quote);

/// <summary>What the person confirms on the publish card. Nothing is recorded unless <see cref="Confirmed"/> is true; the flag dispositions are the person's own words.</summary>
public sealed record AiccWrSignOffBody(string RecipientRelationship, string FunctionalType, IReadOnlyDictionary<string, string>? FlagDispositions, string? Note, bool Confirmed);

public sealed record AiccWrSignOffView(
    bool Required, bool FromFactoryEnabled, string State, bool AllowsPublishing, string ReaderRelationship, string ReaderEvidence,
    string SuggestedRelationship, string SuggestedFunction, string? Approver, string? Reviewer, bool CanRecord, string? Refusal, IReadOnlyList<AiccWrFlagView> Flags);

public sealed record AiccWrPublishTargetView(string Kind, string Ref, string Label, string WhereUsed);

public sealed record AiccWrPublishPlan(
    string VersionId, string VersionStatus, IReadOnlyList<string> PrepareProblems,
    string? ScenarioId, string? InternalCode, string? TaskStatus, string Title, string Profession, string LetterType, string LetterTypeLabel,
    int FactoryNoteLines, int TaskNoteLines, string SimulationModes, bool PaperPractice, bool ComputerPractice,
    string? ModelAnswerStatus, bool ModelAnswerVisible, string? ModelAnswerHold, int? ModelAnswerWords, bool InstructionCarried,
    AiccWrSignOffView? SignOff, IReadOnlyList<string> PublishBlockers, IReadOnlyList<string> Warnings,
    IReadOnlyList<AiccWrPublishTargetView> Targets, string Note,
    // Owner handoff, 19 Dec 2026: preview the exact version's intended Computer/Paper availability (new tasks: Paper only where the profession is
    // entitled to Paper) and the candidate stimulus sheet (one task, at most two A4 pages, never the model answer).
    string IntendedModes = "both", bool ComputerAvailable = true, bool PaperAvailable = false, bool PaperEligibleProfession = false,
    int StimulusPdfPages = 0, bool StimulusPdfReady = false, string? StimulusPdfProblem = null, bool StimulusPdfAttached = false,
    string ModesNote = "");

/// <summary>The intended practice modes a new Factory task is created with: Medicine and Nursing (the Paper-eligible professions) are offered
/// Computer and Paper practice; every other profession is Computer practice only, so a new task can never be started in Paper where Paper is not
/// offered. Existing tasks keep the modes stored on them.</summary>
public static class AiccWrModePolicy
{
    public static string ForProfession(string? profession) => ExamFormatPolicy.IsPaperEligible(profession) ? "both" : "computer";

    public static string Explain(string? profession) => ExamFormatPolicy.IsPaperEligible(profession)
        ? "This profession is eligible for Paper-Based practice: the new task is created for Computer and Paper practice, and a learner can use Paper only when their own Paper access is already enabled."
        : "This profession is Computer-Based only: the new task is created for Computer practice only and is not offered in Paper practice (no new Paper entitlement is created).";
}

public interface IAiccWrPublishService
{
    Task<AiccWrPublishPlan> PlanAsync(string versionId, CancellationToken ct);
    Task<AiccWrPublishPlan> PrepareTaskAsync(string versionId, ClaimsPrincipal user, AiccActor actor, CancellationToken ct);
    Task<AiccWrPublishPlan> RecordSignOffAsync(string versionId, AiccWrSignOffBody body, AiccActor actor, CancellationToken ct);
}

public sealed class AiccWrPublishService(LearnerDbContext db, IServiceProvider services, IAiccTransaction tx, IAiccAuditService audit) : IAiccWrPublishService
{
    // Resolved on use: the website's Writing services are a large graph that a review in the ai-worker never needs.
    private IWritingTaskAuthoringService authoring => services.GetRequiredService<IWritingTaskAuthoringService>();
    private IWritingTaskCaseNotesService caseNotes => services.GetRequiredService<IWritingTaskCaseNotesService>();
    private IWritingTaskModelAnswerService modelAnswers => services.GetRequiredService<IWritingTaskModelAnswerService>();
    private IWritingModelAnswerSignOffService signOffs => services.GetRequiredService<IWritingModelAnswerSignOffService>();

    /// <summary>The website's internal code (32 characters at most) for the task made from one version: stable, so the same version can never make two tasks.</summary>
    internal static string InternalCodeOf(string versionId) => "AICC-" + (versionId.Length <= 27 ? versionId : versionId[..27]);

    private static string Trunc(string? s, int max) => string.IsNullOrEmpty(s) ? "" : s.Length <= max ? s : s[..max];

    /// <summary>The Factory's relevance labels, in the website's three: essential and supporting lines are expected content, background and unlabelled lines are
    /// optional ("maybe", never penalised either way), irrelevant lines stay irrelevant. The labels can be changed afterwards in the website's case-note editor.</summary>
    internal static string WebsiteRelevance(AiccWrNote n) => n.IsHeading ? "maybe" : n.Relevance switch
    {
        AiccWrConstants.RelevanceEssential or AiccWrConstants.RelevanceSupporting => "relevant",
        AiccWrConstants.RelevanceIrrelevant => "irrelevant",
        _ => "maybe",
    };

    internal static IReadOnlyList<WritingScenarioStructuredSentenceDto> Sentences(AiccWrContent c)
        => c.Notes.Where(n => !string.IsNullOrWhiteSpace(n.Text)).OrderBy(n => n.N)
            .Select((n, i) => new WritingScenarioStructuredSentenceDto(i + 1, n.Text.Trim(), WebsiteRelevance(n), null)).ToList();

    private static List<string> CarryProblems(AiccWrContent c, string? profession)
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(c.Task.Instruction)) problems.Add("The task has no instruction text.");
        if (!c.Notes.Any(n => !n.IsHeading && !string.IsNullOrWhiteSpace(n.Text))) problems.Add("The task has no case-note lines.");
        if (string.IsNullOrWhiteSpace(profession) || AiccWrContentReader.CanonicalProfession(profession) is null) problems.Add("The profession is not one the platform's Writing rulebooks know.");
        if (string.IsNullOrWhiteSpace(AiccWrContentReader.LetterText(c.ModelAnswer))) problems.Add("The version has no model answer.");
        if (string.IsNullOrWhiteSpace(c.LetterType)) problems.Add("The letter type is missing.");
        return problems;
    }

    private async Task<(AiccAsset Asset, AiccAssetVersion Version, AiccWrContent Content)> LoadAsync(string versionId, CancellationToken ct)
    {
        var version = await db.AiccAssetVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == versionId, ct)
                      ?? throw ApiException.NotFound("aicc_version_not_found", "That version does not exist.");
        var asset = await db.AiccAssets.AsNoTracking().FirstAsync(a => a.Id == version.AssetId, ct);
        if (asset.Skill != AiccSkills.Writing || asset.AssetType != AiccWrConstants.AssetType)
            throw ApiException.Validation("aicc_asset_type_invalid", "That version is not a Writing task.");
        return (asset, version, AiccWrContentReader.Read(version.ContentJson));
    }

    internal static void EnsureApprovedAndIntact(AiccAssetVersion version, string what)
    {
        if (version.Status is not (AiccAssetStatuses.Approved or AiccAssetStatuses.Staged or AiccAssetStatuses.Published))
            throw ApiException.Conflict("aicc_wr_prepare_state", $"{what} needs an approved or staged version; this one is {version.Status}.");
        if (AiccHash.Sha256Hex(version.ContentJson) != version.ContentHash)
            throw ApiException.Conflict("aicc_content_tampered", "The version content no longer matches its recorded hash.");
    }

    /// <summary>Creates the DRAFT learner task for an approved version: the task and its instructions, the structured case notes and the Model Answer, all through the
    /// website's own services (so the website's validator decides). Nothing is visible to a learner until the version is published. Idempotent: a version that
    /// already has a task returns it. If the website's Model Answer rules hold the letter, nothing is created and the reason is returned.</summary>
    public async Task<AiccWrPublishPlan> PrepareTaskAsync(string versionId, ClaimsPrincipal user, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can create the learner task.");
        var (asset, version, content) = await LoadAsync(versionId, ct);
        EnsureApprovedAndIntact(version, "The learner task is made from");
        var professionRaw = content.Profession ?? asset.Profession;
        var problems = CarryProblems(content, professionRaw);
        if (problems.Count > 0)
            throw ApiException.Conflict("aicc_wr_prepare_incomplete", "This version cannot become a learner task yet: " + string.Join(" ", problems));

        await tx.RunAsync(async () =>
        {
            if (await AiccWrLinks.FindAsync(db, version.Id, ct) is not null) return true;

            var created = await authoring.CreateAsync(new WritingTaskUpsertDto
            {
                InternalCode = InternalCodeOf(version.Id),
                Title = Trunc(asset.Title, 200),
                // Learner accounts hold hyphenated ids (occupational-therapy, speech-pathology): the rulebook's enum name would match no learner.
                Profession = System.Text.RegularExpressions.Regex.Replace(AiccWrContentReader.CanonicalProfession(professionRaw)!, "(?<=[a-z])([A-Z])", "-$1").ToLowerInvariant(),
                LetterType = WritingLetterTypeTaxonomy.NormalizeCatalogueLetterType(content.LetterType),
                WriterRole = Trunc(content.Task.WriterRole, 256),
                TodayDate = Trunc(content.Task.TodayDate, 64),
                TaskPromptMarkdown = content.Task.Instruction,
                ExpectedPurpose = content.Task.Purpose,
                ExpectedAction = content.Task.ExpectedAction,
                WordGuideMin = Tunables.AiccWrWordMin.Value,
                WordGuideMax = Tunables.AiccWrWordMax.Value,
                ReadingTimeSeconds = AiccWrWebsiteJson.ReadingTimeSeconds,
                WritingTimeSeconds = AiccWrWebsiteJson.WritingTimeSeconds,
                // Intended practice modes (owner handoff, 19 Dec 2026): Paper practice only for a Paper-eligible profession. An existing Paper
                // access rule is still checked by the website when a learner starts a Paper attempt.
                SimulationModes = AiccWrModePolicy.ForProfession(professionRaw),
                SourceProvenance = Trunc($"AI Command Centre Writing Factory, asset {asset.Id}, version {version.VersionNumber}, content hash {version.ContentHash[..12]}", 512),
            }, user, ct);

            await caseNotes.ReplaceAsync(created.Id, Sentences(content), ct);

            var letter = AiccWrContentReader.LetterText(content.ModelAnswer);
            // The $0 Writing rule: the deterministic Model Answer validator only. No semantic (paid) layer is requested.
            var answer = await modelAnswers.ImportAsync(created.Id, letter, actor.Id, includeSemantic: false, ct);
            if (!string.Equals(answer.Status, "Ready", StringComparison.OrdinalIgnoreCase))
                throw ApiException.Conflict("aicc_wr_prepare_held",
                    $"The website's Model Answer rules held this letter ({answer.HoldReason ?? "held"}){FindingsText(answer)}. Nothing was created. Fix it in a new version of the task.");

            // The learner's Stimulus PDF (final engineer handoff 10 Dec 2026, W2): the candidate case-notes sheet of this exact version, attached before any sign-off is
            // recorded so the sign-off is bound to it from the start. Same transaction: a sheet that does not lay out stops the whole creation and nothing is made.
            await services.GetRequiredService<AiccWrStimulusPdfService>().AttachCoreAsync(version, created.Id, actor, ct);

            var link = new AiccWrTaskLink(version.Id, asset.Id, version.ContentHash, created.Id.ToString("D"), InternalCodeOf(version.Id),
                WritingModelAnswerSignOffs.Sha256(answer.ModelAnswerText), actor.Id, DateTimeOffset.UtcNow, null, null);
            db.AiccDocuments.Add(AiccWrLinks.New(version.Id, link, AiccWrLinks.Prepared, actor.Id));
            await audit.AppendAsync(actor, "writing.task_prepared", "asset_version", version.Id, null,
                new { scenarioId = created.Id, link.InternalCode, noteLines = Sentences(content).Count, link.ModelAnswerSha256, version.ContentHash },
                "A draft learner Writing task was created from the approved version.", ct);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
        return await PlanAsync(versionId, ct);
    }

    private static string FindingsText(WritingTaskModelAnswerDto answer)
    {
        if (answer.ValidationReport is not { ValueKind: JsonValueKind.Object } report) return "";
        foreach (var name in new[] { "deterministicFindings", "DeterministicFindings" })
        {
            if (!report.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array) continue;
            var messages = list.EnumerateArray()
                .Select(f => f.ValueKind == JsonValueKind.Object && (f.TryGetProperty("message", out var m) || f.TryGetProperty("Message", out m)) ? m.GetString() : null)
                .Where(m => !string.IsNullOrWhiteSpace(m)).Take(3).ToList();
            if (messages.Count > 0) return ": " + string.Join(" | ", messages);
        }

        return "";
    }

    private sealed record SignOffEvidence(string? Approver, string? ReviewerB, string? Summary, string? Refusal);

    /// <summary>The Factory's own evidence for the website sign-off: the human approval of this exact version and a completed, non-degraded independent review run that
    /// passed. Without both, the sign-off cannot be recorded here.</summary>
    private async Task<SignOffEvidence> EvidenceAsync(AiccAssetVersion version, CancellationToken ct)
    {
        var approval = await db.AiccApprovals.AsNoTracking()
            .Where(a => a.AssetVersionId == version.Id && (a.Decision == "approved" || a.Decision == "override"))
            .OrderBy(a => a.Ordinal).FirstOrDefaultAsync(ct);
        if (approval is null) return new SignOffEvidence(null, null, null, "This version has no recorded human approval.");
        var run = await db.AiccReviewRuns.AsNoTracking()
            .Where(r => r.AssetVersionId == version.Id && r.Status == "completed")
            .OrderByDescending(r => r.StartedAt).FirstOrDefaultAsync(ct);
        if (run is null) return new SignOffEvidence(approval.ApproverName, null, null, "This version has no completed independent review. Run the independent review first.");
        var cleanReview = run.Result is AiccAssetStatuses.Pass or AiccAssetStatuses.PassWithMinorFindings;
        var wordingOnlyReview = false;
        if (!run.Degraded && !cleanReview && run.Result is AiccAssetStatuses.NeedsRevision or AiccAssetStatuses.Blocked)
        {
            var open = await db.AiccFindings.AsNoTracking()
                .Where(f => f.AssetVersionId == version.Id && f.Status == AiccFindingStatuses.Open)
                .Select(f => new { f.Severity, f.Category, f.Explanation }).ToListAsync(ct);
            wordingOnlyReview = open.Count > 0 && !AiccWrWordingPolicy.HasMaterialBlocker(open.Select(f => (f.Severity, f.Category, f.Explanation ?? "")));
        }
        if (run.Degraded || (!cleanReview && !wordingOnlyReview))
            return new SignOffEvidence(approval.ApproverName, null, null,
                $"The latest independent review of this version did not pass cleanly (result {run.Result ?? "none"}{(run.Degraded ? ", degraded" : "")}). The website sign-off needs a passed, non-degraded independent review; only wording suggestions remaining count as a clean review.");
        var reviewers = (await db.AiccReviewerInputSnapshots.AsNoTracking()
                .Where(s => s.ReviewRunId == run.Id && s.OutputText != null).Select(s => new { s.Provider, s.Model }).ToListAsync(ct))
            .Select(s => $"{s.Provider} {s.Model}").Distinct().ToList();
        var who = reviewers.Count == 0 ? "independent reviewers" : string.Join(", ", reviewers);
        var reviewerB = Trunc($"Independent review {run.Id[..Math.Min(8, run.Id.Length)]}: {who}", 128);
        return new SignOffEvidence(approval.ApproverName, reviewerB,
            $"human approval by {approval.ApproverName}; independent review run {run.Id} ({run.Profile}, round {run.Round}, result {run.Result}) by {who}", null);
    }

    internal static string SuggestedFunction(string letterType) => WritingLetterTypeTaxonomy.NormalizeCatalogueLetterType(letterType) switch
    {
        WritingLetterTypeTaxonomy.RoutineReferral => "referral",
        WritingLetterTypeTaxonomy.UrgentReferral => "urgent_referral",
        WritingLetterTypeTaxonomy.Transfer => "transfer",
        // A discharge is "present" or "completed" and a person must say which; other letters are "other" unless a person says otherwise.
        WritingLetterTypeTaxonomy.Discharge => "",
        _ => "other",
    };

    private static string Describe(AiccWrRecipient r)
        => string.Join(", ", new[] { r.Name, r.Role }.Where(s => !string.IsNullOrWhiteSpace(s))) is { Length: > 0 } text
            ? text + (r.KnowsPatient is { } k ? (k ? "; knows the patient" : "; does not know the patient") : "")
            : "not recorded";

    public async Task<AiccWrPublishPlan> PlanAsync(string versionId, CancellationToken ct)
    {
        var (asset, version, content) = await LoadAsync(versionId, ct);
        var professionRaw = content.Profession ?? asset.Profession;
        var profession = AiccWrContentReader.CanonicalProfession(professionRaw) ?? professionRaw ?? "";
        var letterType = WritingLetterTypeTaxonomy.NormalizeCatalogueLetterType(content.LetterType);
        var prepareProblems = CarryProblems(content, professionRaw);
        var factoryLines = content.Notes.Count(n => !string.IsNullOrWhiteSpace(n.Text));
        var warnings = new List<string>();
        var blockers = new List<string>();
        // Owner acceptance brief 7 Dec 2026: flagged for editing when the candidate case-notes sheet does not fit two readable A4 pages without a nearly
        // empty final page (the same rule AiccWrLayoutPublishGate enforces at publication).
        if (AiccWrLayoutPublishGate.Check(asset, version, content) is { } layoutProblem) blockers.Add(layoutProblem);

        var linkDoc = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Kind == AiccWrConstants.DocTaskLink && d.RefId == versionId, ct);
        AiccWrTaskLink? link = linkDoc is null ? null : AiccWrLinks.Read(linkDoc);

        string? scenarioId = null, internalCode = null, taskStatus = null, modes = AiccWrModePolicy.ForProfession(professionRaw), answerStatus = null, hold = null;
        var taskLines = 0;
        var answerVisible = false;
        int? answerWords = null;
        AiccWrSignOffView? signOffView = null;
        var targets = new List<AiccWrPublishTargetView>();
        var paperEligible = ExamFormatPolicy.IsPaperEligible(professionRaw);
        var stimulusAttached = false;

        if (link is not null && Guid.TryParse(link.ScenarioId, out var sid))
        {
            var scenario = await db.WritingScenarios.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sid, ct);
            scenarioId = link.ScenarioId;
            internalCode = link.InternalCode;
            if (scenario is null)
            {
                taskStatus = "missing";
                blockers.Add("The learner task made from this version no longer exists. Create it again from a new version.");
            }
            else
            {
                taskStatus = scenario.Status;
                modes = scenario.SimulationModes;
                stimulusAttached = !string.IsNullOrWhiteSpace(scenario.StimulusPdfMediaAssetId);
                taskLines = await db.WritingScenarioStructuredSentences.AsNoTracking().CountAsync(s => s.ScenarioId == sid, ct);
                var answer = await modelAnswers.GetAsync(sid, ct);
                if (answer is not null)
                {
                    answerStatus = answer.Status;
                    answerVisible = answer.IsCandidateVisible;
                    hold = answer.HoldReason;
                    answerWords = answer.BodyWordCount;
                }

                var editorial = await signOffs.GetEditorialAsync(sid, ct);
                var required = Tunables.WritingModelAnswerSignOffRequired.Value;
                var state = editorial?.State ?? WritingModelAnswerSignOffs.StateAwaitingReview;
                var allows = WritingModelAnswerSignOffs.AllowsPublishing(state);
                var evidence = await EvidenceAsync(version, ct);
                var enabled = Tunables.AiccWrSignOffFromFactory.Value;
                string? refusal = null;
                if (!enabled) refusal = "Recording the sign-off from the Writing Factory is switched off in Admin > Settings. Use the Model Answer register.";
                else if (editorial is null) refusal = "The website has no Model Answer for this task.";
                else if (!string.Equals(editorial.AnswerSha256, link.ModelAnswerSha256, StringComparison.OrdinalIgnoreCase))
                    refusal = "The website's Model Answer was changed after the task was created, so this version's evidence no longer covers it.";
                else if (evidence.Refusal is not null) refusal = evidence.Refusal;
                else if (allows) refusal = "A current sign-off is already recorded for this exact text.";
                var reader = editorial?.ReaderRelationship ?? "unclear";
                signOffView = new AiccWrSignOffView(
                    required, enabled, state, allows, reader, editorial?.ReaderEvidence ?? "", reader == "unclear" ? "" : reader, SuggestedFunction(letterType),
                    evidence.Approver, evidence.ReviewerB, refusal is null, refusal,
                    (editorial?.Flags ?? []).Select(f => new AiccWrFlagView(f.Key, f.Code, f.Message, f.Quote)).ToList());

                var validation = await authoring.ValidateAsync(sid, ct);
                var approvable = string.Equals(answerStatus, "Ready", StringComparison.OrdinalIgnoreCase) && (!required || allows);
                foreach (var issue in validation?.Issues ?? [])
                {
                    if (issue.Severity == "warning") warnings.Add(issue.Message);
                    // The website approves the Model Answer inside the publication, so "not approved yet" is expected until then.
                    else if (!(issue.Code == "model_answer_not_approved" && approvable)) blockers.Add(issue.Message);
                }

                if (answerStatus is not null && !string.Equals(answerStatus, "Ready", StringComparison.OrdinalIgnoreCase))
                    blockers.Add($"The website's Model Answer rules hold the letter ({hold ?? answerStatus}).");
                else if (required && !allows && answer is not null)
                    blockers.Add($"The website needs the editorial sign-off of the Model Answer first (state: {state}). Record it below.");
                if (taskLines != factoryLines) warnings.Add($"The Factory version has {factoryLines} case-note lines and the website task has {taskLines}.");

                targets.Add(new AiccWrPublishTargetView(AiccWrConstants.TargetWebsiteTask, link.ScenarioId, "Learner Writing task",
                    "The task appears in the Writing practice library for learners: in Computer practice and in Paper practice for those who have access to that mode."));
            }
        }

        var note = "Create the task, record the sign-off, approve and stage the version, then publish. Publishing runs the website's own Model Answer approval and task publication gates: "
                   + "if either refuses, nothing is published. Paper packages are not changed: a profession that is sold Computer-only stays Computer-only.";
        var stimulusLayout = AiccOetPdf.WritingCaseNotesLayout(content, new AiccLibVersionContext(asset, version, null, []));
        var modesText = AiccWrModePolicy.Explain(professionRaw);
        return new AiccWrPublishPlan(
            version.Id, version.Status, prepareProblems, scenarioId, internalCode, taskStatus, asset.Title, profession, letterType, AiccWrPrompts.LetterTypeLabel(letterType),
            factoryLines, taskLines, modes ?? AiccWrModePolicy.ForProfession(professionRaw), modes is "both" or "paper", modes is "both" or "computer",
            answerStatus, answerVisible, hold, answerWords, !string.IsNullOrWhiteSpace(content.Task.Instruction), signOffView, blockers, warnings, targets, note,
            modes ?? AiccWrModePolicy.ForProfession(professionRaw), modes is "both" or "computer", modes is "both" or "paper", paperEligible,
            stimulusLayout.Pages, stimulusLayout.Ready, stimulusLayout.Ready ? null : stimulusLayout.Problem, stimulusAttached, modesText);
    }

    /// <summary>Records the website's editorial sign-off of the prepared task's Model Answer from this version's own evidence, on the person's explicit confirmation.
    /// It never weakens the sign-off rules: the website still requires the independent second reviewer, a written disposition for every editorial flag, the recipient
    /// and function and the exact text hash. The one new fact is the source: a Factory task has no original page, so the approved Factory case notes are the source.</summary>
    public async Task<AiccWrPublishPlan> RecordSignOffAsync(string versionId, AiccWrSignOffBody body, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can record the website sign-off.");
        if (!Tunables.AiccWrSignOffFromFactory.Value)
            throw ApiException.Conflict("aicc_wr_signoff_disabled", "Recording the sign-off from the Writing Factory is switched off in Admin > Settings. Use the Model Answer register.");
        if (body is null || !body.Confirmed)
            throw ApiException.Validation("aicc_wr_signoff_unconfirmed", "Tick the confirmation first: nothing is recorded without it.");
        var (asset, version, content) = await LoadAsync(versionId, ct);
        EnsureApprovedAndIntact(version, "The website sign-off");
        var doc = await AiccWrLinks.FindAsync(db, version.Id, ct)
                  ?? throw ApiException.Conflict("aicc_wr_not_prepared", "Create the learner task from this version first.");
        var link = AiccWrLinks.Read(doc);
        if (!string.Equals(link.ContentHash, version.ContentHash, StringComparison.Ordinal))
            throw ApiException.Conflict("aicc_wr_link_stale", "The learner task was made from different content than this version.");
        if (!Guid.TryParse(link.ScenarioId, out var scenarioId))
            throw ApiException.Conflict("aicc_wr_link_unreadable", "The record linking this version to its learner task cannot be read.");

        var evidence = await EvidenceAsync(version, ct);
        if (evidence.Refusal is not null) throw ApiException.Conflict("aicc_wr_signoff_evidence", evidence.Refusal);
        var editorial = await signOffs.GetEditorialAsync(scenarioId, ct)
                        ?? throw ApiException.NotFound("writing_model_answer_not_found", "The website has no Model Answer for this task.");
        if (!string.Equals(editorial.AnswerSha256, link.ModelAnswerSha256, StringComparison.OrdinalIgnoreCase))
            throw ApiException.Conflict("aicc_wr_answer_changed", "The website's Model Answer was changed after the task was created, so this version's evidence no longer covers it.");

        var relationship = (body.RecipientRelationship ?? "").Trim();
        var function = (body.FunctionalType ?? "").Trim();
        var recipient = Describe(content.Recipient);
        var request = new WritingModelAnswerSignOffRequest(
            Decision: WritingModelAnswerSignOffDecision.Approved,
            ExpectedAnswerSha256: editorial.AnswerSha256 ?? "",
            RecipientRelationship: relationship,
            RecipientEvidence: $"The website's reader classification is '{editorial.ReaderRelationship}' ({editorial.ReaderEvidence}). The Factory recipient is: {recipient}.",
            RecipientHumanDecision: $"{actor.Name} chose '{relationship}' on the Writing Factory publish card after reading the task, the case notes and the Factory recipient ({recipient}).",
            FunctionalType: function,
            FunctionEvidence: $"Factory letter type {link.InternalCode} is catalogued {WritingLetterTypeTaxonomy.NormalizeCatalogueLetterType(content.LetterType)} ({AiccWrPrompts.LetterTypeLabel(content.LetterType)}). "
                              + $"Task: {Trunc(content.Task.Instruction, 300)} {actor.Name} chose '{function}'.",
            SourceEvidence: "factory_case_notes",
            SourceComparison: $"The website task, its {Sentences(content).Count} case-note lines and its Model Answer were created from Writing Factory version {version.VersionNumber} "
                              + $"(content hash {version.ContentHash}) of asset {asset.Id}, with {evidence.Summary}. The Model Answer text hash is {link.ModelAnswerSha256}. "
                              + "A Factory task has no original source page: the approved Factory case notes are the source, and the Model Answer was imported from that exact version.",
            Defects: [],
            FixSummary: null,
            FlagDispositions: body.FlagDispositions,
            ReviewerA: Trunc($"{evidence.Approver} (Factory approval)", 128),
            ReviewerB: evidence.ReviewerB ?? "",
            SemanticReview: null,
            ExceptionRef: null,
            Note: string.IsNullOrWhiteSpace(body.Note) ? null : body.Note.Trim());

        await tx.RunAsync(async () =>
        {
            // The website's own service applies every sign-off rule again and refuses with its own message.
            await signOffs.RecordAsync(scenarioId, request, actor.Id, ct);
            AiccWrLinks.Write(doc, link with { SignedOffBy = actor.Id, SignedOffAt = DateTimeOffset.UtcNow }, doc.Status ?? AiccWrLinks.Prepared);
            await audit.AppendAsync(actor, "writing.signoff_recorded", "asset_version", version.Id, null,
                new { scenarioId, link.ModelAnswerSha256, relationship, function, reviewerA = request.ReviewerA, reviewerB = request.ReviewerB }, "The website editorial sign-off was recorded from the Factory evidence.", ct);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
        return await PlanAsync(versionId, ct);
    }
}

/// <summary>Publication target "website_task": publishes (and unpublishes) the learner Writing task made from the version. The reference is the task id returned by
/// the create step. The website's own gates decide: the Model Answer approval (ready, current validator, no source conflict, sign-off) and the task publication
/// gate (case notes, instructions, rulebook, assessment pack, recipient, approved Model Answer). A refusal stops the whole publication and nothing is recorded.</summary>
/// <summary>Owner acceptance brief 7 Dec 2026: a Writing task whose candidate case-notes sheet needs a third A4 page at the smallest readable size, or leaves a
/// nearly empty final page, is flagged for editing and cannot be published (aicc.wr.case_notes_layout_gate, aicc.wr.case_notes_min_last_page_fill).</summary>
public sealed class AiccWrLayoutPublishGate : IAiccPublishGate
{
    public Task<string?> CheckAsync(AiccAsset asset, AiccAssetVersion version, CancellationToken ct)
    {
        if (asset.Skill != AiccSkills.Writing || asset.AssetType != AiccWrConstants.AssetType) return Task.FromResult<string?>(null);
        return Task.FromResult(Check(asset, version, AiccWrContentReader.Read(version.ContentJson)));
    }

    /// <summary>The problem to show, or null when the sheet lays out (or the check is switched off, or there are no notes to print).</summary>
    public static string? Check(AiccAsset asset, AiccAssetVersion version, AiccWrContent content)
    {
        if (!Tunables.AiccWrCaseNotesLayoutGate.Value || content.Notes.Count == 0) return null;
        var layout = AiccOetPdf.WritingCaseNotesLayout(content, new AiccLibVersionContext(asset, version, null, []));
        return layout.Ready ? null : layout.Problem;
    }
}

public sealed class AiccWrTaskPublishTarget(LearnerDbContext db, IServiceProvider services) : IAiccPublishTarget
{
    public string Kind => AiccWrConstants.TargetWebsiteTask;

    public async Task PublishAsync(AiccAsset asset, AiccAssetVersion version, string targetRef, AiccActor actor, CancellationToken ct)
    {
        var doc = await AiccWrLinks.FindAsync(db, version.Id, ct)
                  ?? throw ApiException.Conflict("aicc_wr_not_prepared", "Create the learner task from this version first. Its task id is the target reference.");
        var link = AiccWrLinks.Read(doc);
        if (!string.Equals(link.ScenarioId, targetRef, StringComparison.OrdinalIgnoreCase))
            throw ApiException.Conflict("aicc_wr_ref_mismatch", "The target reference is not the task created for this version.");
        if (!string.Equals(link.ContentHash, version.ContentHash, StringComparison.Ordinal))
            throw ApiException.Conflict("aicc_wr_link_stale", "The learner task was made from different content than this version.");
        if (!Guid.TryParse(link.ScenarioId, out var scenarioId))
            throw ApiException.Conflict("aicc_wr_link_unreadable", "The record linking this version to its learner task cannot be read.");

        var modelAnswers = services.GetRequiredService<IWritingTaskModelAnswerService>();
        var authoring = services.GetRequiredService<IWritingTaskAuthoringService>();
        var answer = await modelAnswers.GetAsync(scenarioId, ct)
                     ?? throw ApiException.Conflict("aicc_wr_no_model_answer", "The website has no Model Answer for this task.");
        // The website's own approval gate decides; it refuses with its own message (not ready, validator version, source conflict, no sign-off).
        if (!answer.IsCandidateVisible) await modelAnswers.ApproveAsync(scenarioId, actor.Id, ct);

        var (task, validation) = await authoring.PublishAsync(scenarioId, ct);
        if (task is null)
        {
            var reasons = (validation?.Issues ?? []).Where(i => i.Severity == "error").Select(i => i.Message).ToList();
            throw ApiException.Conflict("aicc_wr_task_not_ready",
                reasons.Count == 0 ? "The learner task no longer exists." : "The website refused to publish the task: " + string.Join(" ", reasons));
        }

        AiccWrLinks.Write(doc, link, AiccWrLinks.Published);
        await db.SaveChangesAsync(ct);
    }

    public async Task UnpublishAsync(AiccAsset asset, AiccAssetVersion version, string targetRef, AiccActor actor, CancellationToken ct)
    {
        // A record made before this adapter existed, or one that is not a task id, is left alone.
        if (!Guid.TryParse(targetRef, out var scenarioId)) return;
        var doc = await AiccWrLinks.FindAsync(db, version.Id, ct);
        if (doc is null) return;
        var link = AiccWrLinks.Read(doc);
        if (!string.Equals(link.ScenarioId, targetRef, StringComparison.OrdinalIgnoreCase)) return;
        await services.GetRequiredService<IWritingTaskAuthoringService>().ArchiveAsync(scenarioId, ct);
        AiccWrLinks.Write(doc, link, AiccWrLinks.Archived);
        await db.SaveChangesAsync(ct);
    }
}

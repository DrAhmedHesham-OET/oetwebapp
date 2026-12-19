using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Entitlements;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

// Writing Factory release path (owner handoff, 19 Dec 2026): ONE release list and ONE publish flow over every Writing Factory task, reconciled
// by stable asset id and exact version id. It reuses the content, the recorded independent review and the successful checks of that version (no
// regeneration, no extra paid test). Material clinical or factual findings stay blockers; wording suggestions are surfaced separately and never
// force a Super Admin override. A clean task is approved, given the website editorial sign-off from the Factory's own evidence when the site
// requires it (no editorial flag outstanding), staged and published to Writing Practice under its own profession and letter type. The candidate
// case-notes sheet is the candidate stimulus PDF (one task, at most two A4 pages, never the Model Answer).

public sealed record AiccWrReleaseSelection(string AssetId, string? VersionId = null);

public sealed record AiccWrReleaseBlocker(string Code, string Message, string NextAction);

public sealed record AiccWrReleaseFinding(
    string Severity, string Category, string Anchor, string Explanation, string? SuggestedFix, bool WordingSuggestion, bool MaterialBlocker);

public sealed record AiccWrFindingsSummary(int Open, int Critical, int High, int Medium, int Low, int MaterialBlockers, int WordingSuggestions);

public sealed record AiccWrReleaseItem(
    string AssetId, string Title, string Profession, string LetterType, string LetterTypeLabel,
    string VersionId, int VersionNumber, string VersionStatus, string ContentHash, bool HashVerified, bool IsCurrentVersion,
    bool IsPublished, string? PublishedVersionId, string Stage, bool Eligible,
    IReadOnlyList<AiccWrReleaseBlocker> Blockers, string? NextAction, IReadOnlyList<string> Warnings,
    AiccWrFindingsSummary Findings, IReadOnlyList<AiccWrReleaseFinding> MaterialBlockers, IReadOnlyList<AiccWrReleaseFinding> WordingSuggestions,
    bool ReviewCompleted, bool ReviewDegraded, string? ReviewResult, string? ReviewRunStatus,
    string SignOffState, bool SignOffRequired, bool SignOffAllowed, int EditorialFlagCount, string ReaderRelationship, string SuggestedRelationship,
    string SuggestedFunction, bool SignOffAutoAllowed, string? SignOffRefusal,
    string IntendedModes, bool ComputerAvailable, bool PaperAvailable, bool PaperEligibleProfession, string ModesNote,
    int StimulusPdfPages, bool StimulusPdfReady, string? StimulusPdfProblem, bool StimulusPdfAttached,
    string? ScenarioId, string? InternalCode, string? TaskStatus, int FactoryNoteLines, int TaskNoteLines,
    string? ModelAnswerStatus, bool ModelAnswerVisible, int? ModelAnswerWords, decimal SpentUsd, DateTimeOffset UpdatedAt);

public sealed record AiccWrReleaseCount(string Profession, string LetterType, int Total, int Eligible, int Held, int Published);

public sealed record AiccWrReleasePreview(
    DateTimeOffset GeneratedAt, IReadOnlyList<AiccWrReleaseItem> Items, IReadOnlyList<AiccWrReleaseCount> Counts,
    int Total, int Eligible, int Held, int Published, string Note);

public sealed record AiccWrReleasePublishItem(
    string AssetId, string VersionId, string Title, string Profession, string LetterType, bool Ok, bool AlreadyPublished,
    string Status, string? ScenarioId, string Message, IReadOnlyList<AiccWrReleaseBlocker> Blockers);

public sealed record AiccWrReleasePublishResult(
    IReadOnlyList<AiccWrReleasePublishItem> Results, int Published, int AlreadyPublished, int Held, int Failed,
    AiccWrReleasePreview Inventory, string? Message);

public interface IAiccWrReleaseService
{
    /// <summary>Every Writing Factory task reconciled by asset id and current version: exact titles, versions, profession, letter type
    /// (the catalogue category), intended Computer/Paper availability, eligibility, exact blockers and next action. Read only.</summary>
    Task<AiccWrReleasePreview> InventoryAsync(CancellationToken ct);

    /// <summary>Exact preview of the chosen tasks before a person confirms: nothing is created, approved or published.</summary>
    Task<AiccWrReleasePreview> PreviewAsync(IReadOnlyList<AiccWrReleaseSelection> items, CancellationToken ct);

    /// <summary>Publishes eligible chosen tasks to Writing Practice; holds any item with its exact reason. A repeat attempt is a no-op, never a duplicate.</summary>
    Task<AiccWrReleasePublishResult> PublishAsync(IReadOnlyList<AiccWrReleaseSelection> items, bool confirmed, ClaimsPrincipal user, AiccActor actor, CancellationToken ct);
}

public sealed class AiccWrReleaseService(
    LearnerDbContext db,
    IAiccAssetService assets,
    IAiccWrPublishService publish,
    IAiccTransaction tx,
    IAiccAuditService audit) : IAiccWrReleaseService
{
    private const string ValidatorsProfile = "validators";

    public async Task<AiccWrReleasePreview> InventoryAsync(CancellationToken ct)
    {
        var rows = await LoadInventoryRowsAsync(ct);
        return await BuildPreviewAsync(rows, ct);
    }

    public async Task<AiccWrReleasePreview> PreviewAsync(IReadOnlyList<AiccWrReleaseSelection> items, CancellationToken ct)
    {
        var rows = await ResolveSelectionsAsync(items ?? Array.Empty<AiccWrReleaseSelection>(), ct);
        return await BuildPreviewAsync(rows, ct);
    }

    private async Task<List<(AiccAsset Asset, AiccAssetVersion Version)>> LoadInventoryRowsAsync(CancellationToken ct)
    {
        var assetsList = await db.AiccAssets.AsNoTracking()
            .Where(a => a.Skill == AiccSkills.Writing && a.AssetType == AiccWrConstants.AssetType)
            .OrderBy(a => a.Title).ToListAsync(ct);
        var ids = assetsList.Select(a => a.Id).ToList();
        var versions = await db.AiccAssetVersions.AsNoTracking()
            .Where(v => ids.Contains(v.AssetId)).OrderByDescending(v => v.VersionNumber).ToListAsync(ct);
        var byAsset = versions.GroupBy(v => v.AssetId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var rows = new List<(AiccAsset, AiccAssetVersion)>();
        foreach (var asset in assetsList)
        {
            if (!byAsset.TryGetValue(asset.Id, out var own) || own.Count == 0) continue;
            rows.Add((asset, own.FirstOrDefault(v => v.Id == asset.CurrentVersionId) ?? own[0]));
        }
        return rows;
    }

    private async Task<List<(AiccAsset Asset, AiccAssetVersion Version)>> ResolveSelectionsAsync(IReadOnlyList<AiccWrReleaseSelection> items, CancellationToken ct)
    {
        var clean = items.Where(i => i is not null && !string.IsNullOrWhiteSpace(i.AssetId))
            .Select(i => (AssetId: i.AssetId.Trim(), VersionId: string.IsNullOrWhiteSpace(i.VersionId) ? null : i.VersionId!.Trim()))
            .Distinct().ToList();
        if (clean.Count == 0) return [];
        var assetIds = clean.Select(i => i.AssetId).Distinct().ToList();
        var assetsById = await db.AiccAssets.AsNoTracking().Where(a => assetIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, StringComparer.Ordinal, ct);
        var versionIds = clean.Where(i => i.VersionId is not null).Select(i => i.VersionId!).Distinct().ToList();
        var versions = await db.AiccAssetVersions.AsNoTracking()
            .Where(v => versionIds.Contains(v.Id) || assetIds.Contains(v.AssetId)).OrderByDescending(v => v.VersionNumber).ToListAsync(ct);
        var rows = new List<(AiccAsset, AiccAssetVersion)>();
        foreach (var (assetId, versionId) in clean)
        {
            if (!assetsById.TryGetValue(assetId, out var asset))
            {
                rows.Add((MissingAsset(assetId), MissingVersion(assetId, versionId)));
                continue;
            }
            if (asset.Skill != AiccSkills.Writing || asset.AssetType != AiccWrConstants.AssetType)
            {
                rows.Add((asset, MissingVersion(asset.Id, versionId, "not_writing_task")));
                continue;
            }
            var own = versions.Where(v => v.AssetId == assetId).ToList();
            var version = versionId is not null ? own.FirstOrDefault(v => v.Id == versionId) : (own.FirstOrDefault(v => v.Id == asset.CurrentVersionId) ?? own.FirstOrDefault());
            rows.Add((asset, version ?? MissingVersion(asset.Id, versionId, "missing")));
        }
        return rows;
    }

    private static AiccAsset MissingAsset(string id) => new()
    {
        Id = id, Skill = AiccSkills.Writing, AssetType = AiccWrConstants.AssetType, Title = $"(missing task {id})", IsArchived = false,
        CreatedBy = "system", CreatedAt = DateTimeOffset.MinValue, UpdatedAt = DateTimeOffset.MinValue,
    };

    private static AiccAssetVersion MissingVersion(string assetId, string? versionId, string code = "missing") => new()
    {
        Id = versionId ?? "missing", AssetId = assetId, VersionNumber = 0, Status = code, ContentJson = "{}", ContentHash = AiccHash.Sha256Hex(""),
        Author = "system", CreatedAt = DateTimeOffset.MinValue, UpdatedAt = DateTimeOffset.MinValue,
    };

    private sealed record EvalContext(
        Dictionary<string, List<AiccFinding>> Findings,
        Dictionary<string, AiccReviewRun> LatestReviews,
        Dictionary<string, AiccReviewRun> LatestChecks,
        Dictionary<string, List<AiccApproval>> Approvals,
        Dictionary<string, decimal> Spent);

    private async Task<AiccWrReleasePreview> BuildPreviewAsync(List<(AiccAsset Asset, AiccAssetVersion Version)> rows, CancellationToken ct)
    {
        var versionIds = rows.Select(r => r.Version.Id).Distinct().ToList();
        var findings = (await db.AiccFindings.AsNoTracking()
                .Where(f => versionIds.Contains(f.AssetVersionId) && f.Status == AiccFindingStatuses.Open)
                .Select(f => new { f.Id, f.ReviewRunId, f.AssetVersionId, f.Severity, f.Category, f.LocationSpan, f.Explanation, f.SuggestedFix })
                .ToListAsync(ct))
            .GroupBy(f => f.AssetVersionId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(f => new AiccFinding
            {
                Id = f.Id, ReviewRunId = f.ReviewRunId, AssetVersionId = f.AssetVersionId, Severity = f.Severity, Category = f.Category,
                LocationSpan = f.LocationSpan, Explanation = f.Explanation, SuggestedFix = f.SuggestedFix, Status = AiccFindingStatuses.Open,
            }).ToList(), StringComparer.Ordinal);
        var runs = await db.AiccReviewRuns.AsNoTracking().Where(r => versionIds.Contains(r.AssetVersionId)).OrderByDescending(r => r.StartedAt).ToListAsync(ct);
        var latestReviews = runs.Where(r => r.Profile != ValidatorsProfile).GroupBy(r => r.AssetVersionId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var latestChecks = runs.Where(r => r.Profile == ValidatorsProfile).GroupBy(r => r.AssetVersionId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var approvals = (await db.AiccApprovals.AsNoTracking().Where(p => versionIds.Contains(p.AssetVersionId)).OrderBy(p => p.CreatedAt).ToListAsync(ct))
            .GroupBy(p => p.AssetVersionId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var runIds = runs.Select(r => r.Id).ToList();
        var ledger = await db.AiccLedgerEntries.AsNoTracking()
            .Where(l => (l.AssetVersionId != null && versionIds.Contains(l.AssetVersionId)) || (l.ReviewRunId != null && runIds.Contains(l.ReviewRunId)))
            .Select(l => new { l.AssetVersionId, l.ReviewRunId, l.ActualChargeUsd, l.EstimatedCostUsd }).ToListAsync(ct);
        var spent = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var r in rows)
        {
            var ownRuns = runs.Where(x => x.AssetVersionId == r.Version.Id).Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
            spent[r.Version.Id] = ledger.Where(l => l.AssetVersionId == r.Version.Id || (l.ReviewRunId != null && ownRuns.Contains(l.ReviewRunId)))
                .Sum(l => l.ActualChargeUsd ?? l.EstimatedCostUsd);
        }

        var ctx = new EvalContext(findings, latestReviews, latestChecks, approvals, spent);
        var items = new List<AiccWrReleaseItem>();
        foreach (var (asset, version) in rows) items.Add(await EvaluateAsync(asset, version, ctx, ct));
        var counts = items.GroupBy(i => (i.Profession, i.LetterType))
            .Select(g => new AiccWrReleaseCount(g.Key.Profession, g.Key.LetterType, g.Count(), g.Count(x => x.Eligible),
                g.Count(x => !x.Eligible && x.Stage != "published"), g.Count(x => x.Stage == "published")))
            .OrderBy(c => c.Profession, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.LetterType, StringComparer.OrdinalIgnoreCase).ToList();
        return new AiccWrReleasePreview(DateTimeOffset.UtcNow, items, counts, items.Count, items.Count(i => i.Eligible),
            items.Count(i => !i.Eligible && i.Stage != "published"), items.Count(i => i.Stage == "published"),
            "Preview and exact blockers from the recorded checks of each exact version. No content is regenerated and no paid check is run. Publishing approves a clean version "
            + "(wording suggestions alone never block; material clinical or factual findings do), creates the learner task and candidate stimulus PDF once, records the website "
            + "editorial sign-off from the Factory evidence when the site requires it (held if an editorial flag needs a written disposition), stages and publishes under the task's "
            + "own profession and letter type.");
    }

    private async Task<AiccWrReleaseItem> EvaluateAsync(AiccAsset asset, AiccAssetVersion version, EvalContext ctx, CancellationToken ct)
    {
        var blockers = new List<AiccWrReleaseBlocker>();
        var warnings = new List<string>();
        void Block(string code, string message, string next) => blockers.Add(new AiccWrReleaseBlocker(code, message, next));

        var hashOk = AiccHash.Sha256Hex(version.ContentJson) == version.ContentHash;
        var isCurrent = asset.CurrentVersionId == version.Id;
        var published = version.Status == AiccAssetStatuses.Published && asset.PublishedVersionId == version.Id;
        var isPublishedVersion = asset.PublishedVersionId == version.Id;
        AiccWrPublishPlan? plan = null;
        AiccWrContent? content = null;
        var planError = (string?)null;
        if (version.VersionNumber > 0)
        {
            try
            {
                content = AiccWrContentReader.Read(version.ContentJson);
                plan = await publish.PlanAsync(version.Id, ct);
            }
            catch (ApiException ex)
            {
                planError = ex.Message;
            }
            catch (System.Text.Json.JsonException ex)
            {
                planError = "The task content is not valid JSON: " + Clip(ex.Message, 160);
            }
        }

        var profession = plan?.Profession ?? asset.Profession ?? content?.Profession ?? "";
        var letterType = plan?.LetterType ?? (content is null ? "" : WritingLetterTypeTaxonomy.NormalizeCatalogueLetterType(content.LetterType));
        var letterTypeLabel = plan?.LetterTypeLabel ?? AiccWrPrompts.LetterTypeLabel(letterType ?? "");
        var material = new List<AiccWrReleaseFinding>();
        var suggestions = new List<AiccWrReleaseFinding>();
        var open = ctx.Findings.GetValueOrDefault(version.Id) ?? new List<AiccFinding>();
        foreach (var f in open)
        {
            var wording = AiccWrWordingPolicy.IsWordingSuggestion(f.Severity, f.Category, f.Explanation);
            var materialBlock = AiccWrWordingPolicy.IsMaterialBlocker(f.Severity, f.Category, f.Explanation);
            var view = new AiccWrReleaseFinding(f.Severity, f.Category, f.LocationSpan, f.Explanation,
                string.IsNullOrWhiteSpace(f.SuggestedFix) ? null : f.SuggestedFix, wording, materialBlock);
            if (materialBlock) material.Add(view);
            else suggestions.Add(view);
        }
        var summary = new AiccWrFindingsSummary(open.Count,
            open.Count(f => f.Severity == AiccSeverities.Critical), open.Count(f => f.Severity == AiccSeverities.High),
            open.Count(f => f.Severity == AiccSeverities.Medium), open.Count(f => f.Severity == AiccSeverities.Low),
            material.Count, suggestions.Count);

        var approvals = ctx.Approvals.GetValueOrDefault(version.Id) ?? new List<AiccApproval>();
        var overrideApproval = approvals.Any(a => a.Decision == "override");
        var modelRun = ctx.LatestReviews.GetValueOrDefault(version.Id);
        var reviewCompleted = modelRun?.Status == "completed";
        var reviewDegraded = modelRun?.Degraded ?? false;
        var reviewResult = modelRun?.Result;
        var approvalState = approvals.Count(a => a.Decision != "rejected");

        if (asset.IsArchived) Block("asset_archived", "The task is archived.", "Restore the asset before releasing it.");
        if (version.VersionNumber == 0) Block("selection_missing", "The selected task or version does not exist in the Writing Factory.", "Refresh the release list and choose an existing task.");
        if (!isCurrent && version.VersionNumber > 0) Block("not_newest_version", $"Version {version.VersionNumber} is not the current version of this task.", "Preview and release the current version; older published versions stay unchanged until then.");
        if (!hashOk) Block("content_hash_mismatch", "The version content no longer matches its recorded hash.", "Do not release this version; create a new version from a trusted copy and validate it again.");
        if (isPublishedVersion && version.Status == AiccAssetStatuses.Unpublished)
            Block("version_withdrawn", "This version was published before and withdrawn.", "Restore it through the asset rollback, or create and validate a new version.");
        if (planError is not null) Block("plan_unreadable", planError!, "Fix the task content in a new version, validate and review it.");
        if (asset.PublishedVersionId is not null && asset.PublishedVersionId != version.Id && version.VersionNumber > 0)
            warnings.Add("A previously published version stays live and unchanged until this exact version is approved and published.");

        // Automatic deterministic checks (same record the validation stage wrote)
        var check = ctx.LatestChecks.GetValueOrDefault(version.Id);
        var checkState = check is null ? "missing" : check.Status != "completed" ? "pending" : check.StartedAt < version.CreatedAt ? "stale" : check.Result == AiccAssetStatuses.Blocked ? "failed" : "ok";
        if (version.VersionNumber > 0 && checkState is "missing" or "stale")
            Block("checks_not_run", checkState == "missing" ? "The free automatic checks have not been run on this version." : "The recorded automatic checks are older than this version.",
                "Run the automatic checks on this exact version (no paid call); nothing is regenerated.");
        else if (checkState == "pending") Block("checks_pending", "The automatic checks are still running.", "Wait for the automatic checks to finish, then refresh the release list.");
        else if (checkState == "failed") Block("checks_blocked", "The automatic checks stopped this version: a blocking check failed.", "Fix the blocking checks in a new version, validate it and review it again.");

        // Review state and clean-approval rule (PASS / PASS WITH MINOR FINDINGS, or needs-revision/blocked with wording suggestions only)
        var approvedOrLater = AiccStateMachine.IsApprovedOrLater(version.Status);
        var passOutcome = version.Status is AiccAssetStatuses.Pass or AiccAssetStatuses.PassWithMinorFindings;
        var wordingOnlyClean = AiccWrWordingPolicy.WordingOnlyCleanApproval(version.Status, reviewCompleted, reviewDegraded,
            open.Select(f => (f.Severity, f.Category, f.Explanation ?? "")));
        if (overrideApproval && !published)
            Block("override_approval", "This version was approved through a Super Admin override, so it is not a clean release.", "Correct the findings in a new version and let it pass the independent review cleanly; the release path never uses an override.");
        else if (!approvedOrLater && version.VersionNumber > 0)
        {
            if (modelRun is null)
                Block("review_missing", "No independent content review has been run on this version.", "Start the standard independent review; existing successful checks are reused and the content is not regenerated.");
            else if (modelRun.Status is "queued" or "running")
                Block("review_pending", "The independent content review is queued or running.", "Wait for the review to finish, then refresh the release list.");
            else if (modelRun.Status == "failed")
                Block("review_failed", string.IsNullOrWhiteSpace(modelRun.DegradedReason) ? "The last review stopped for a technical reason." : $"The last review stopped: {Clip(modelRun.DegradedReason, 220)}",
                    "Retry the review from the version workflow; answered reviewers are reused.");
            else if (reviewDegraded)
                Block("review_degraded", "The latest review was degraded, so it cannot be a clean release.", "Start the review again with the required reviewers and providers available.");
            else if (!passOutcome && !wordingOnlyClean)
            {
                var why = material.Count > 0
                    ? $"{material.Count} material clinical/factual finding(s): {string.Join(" | ", material.Take(2).Select(f => Clip(f.Explanation, 180)))}"
                    : reviewResult is AiccAssetStatuses.NeedsRevision or AiccAssetStatuses.Blocked
                        ? "The latest review did not pass cleanly."
                        : "The version is not a review PASS.";
                Block("review_not_clean", why, "Fix the material findings in a new version, validate it and run the independent review again.");
            }
            else if (wordingOnlyClean)
                warnings.Add("Only wording suggestions remain; clean approval needs no override. " + (suggestions.Count > 0 ? $"{suggestions.Count} suggestion(s) are listed separately." : ""));
        }
        if (material.Count > 0 && (approvedOrLater || passOutcome || wordingOnlyClean) && !overrideApproval && !published)
            Block("material_findings", $"{material.Count} material clinical/factual finding(s) are still open: {string.Join(" | ", material.Take(2).Select(f => Clip(f.Explanation, 180)))}",
                "Fix the material findings in a new version and review it again; wording suggestions never block but material findings do.");

        // Second approval (if the asset requires two different Super Admin approvals) can never be satisfied by one batch release.
        if (asset.RequiresSecondApproval && !approvedOrLater && !published)
        {
            var signers = approvals.Where(a => a.Decision != "rejected").Select(a => a.Approver).Distinct().Count();
            if (signers < 2) Block("second_approval_required", $"This task needs two different Super Admin approvals; {signers} of 2 recorded.", "Have a second Super Admin approve this exact version, then release it.");
        }

        // Sign-off and website publish gates
        var signOffState = "not_required";
        var signOffRequired = false;
        var signOffAllowed = false;
        var flagCount = 0;
        var reader = "unclear";
        var suggestedRelationship = "";
        var suggestedFunction = "";
        var autoSignOff = false;
        string? signOffRefusal = null;
        if (plan is not null && content is not null)
        {
            if (plan.SignOff is not null)
            {
                var so = plan.SignOff;
                signOffRequired = so.Required;
                signOffAllowed = so.AllowsPublishing;
                flagCount = so.Flags.Count;
                reader = so.ReaderRelationship;
                suggestedRelationship = so.SuggestedRelationship;
                suggestedFunction = so.SuggestedFunction;
                signOffState = so.State;
                signOffRefusal = so.Refusal;
                if (!so.Required) signOffState = "not_required";
                else if (so.AllowsPublishing) signOffState = "recorded";
                else
                {
                    autoSignOff = so.CanRecord && Tunables.AiccWrSignOffFromFactory.Value && so.Flags.Count == 0
                                  && !string.IsNullOrWhiteSpace(so.SuggestedRelationship) && !string.IsNullOrWhiteSpace(so.SuggestedFunction);
                    signOffState = autoSignOff ? "will_record_from_factory_evidence" : "needs_editorial_signoff";
                }
            }
            else
            {
                // Not prepared yet: predict the website sign-off from the same pure checks the website will run once the draft task is created.
                signOffRequired = Tunables.WritingModelAnswerSignOffRequired.Value;
                var normalizedType = WritingLetterTypeTaxonomy.NormalizeCatalogueLetterType(content.LetterType);
                var noteLines = content.Notes.Where(n => !string.IsNullOrWhiteSpace(n.Text)).OrderBy(n => n.N).Select(n => n.Text.Trim()).ToList();
                var answerText = AiccWrContentReader.LetterText(content.ModelAnswer);
                var readerProfile = WritingReaderKnowledge.Classify(content.Task.Instruction, string.Join("\n", noteLines), normalizedType);
                reader = readerProfile.Code;
                var flags = WritingModelAnswerEditorialCheck.Review(content.Task.Instruction, noteLines, answerText, normalizedType);
                flagCount = flags.Count;
                suggestedRelationship = readerProfile.NeedsHumanReview ? "" : readerProfile.Code;
                suggestedFunction = AiccWrPublishService.SuggestedFunction(content.LetterType);
                var factorySignOffEnabled = Tunables.AiccWrSignOffFromFactory.Value;
                if (!signOffRequired)
                {
                    signOffState = "not_required";
                    signOffAllowed = true;
                }
                else
                {
                    autoSignOff = factorySignOffEnabled && flags.Count == 0 && !string.IsNullOrWhiteSpace(suggestedRelationship) && !string.IsNullOrWhiteSpace(suggestedFunction)
                                  && (passOutcome || wordingOnlyClean || approvedOrLater);
                    signOffState = autoSignOff ? "will_record_from_factory_evidence" : "needs_editorial_signoff";
                    if (!factorySignOffEnabled) signOffRefusal = "Recording the sign-off from the Writing Factory is switched off in Admin > Settings. Use the Model Answer register.";
                }
            }

            if (signOffRequired && !signOffAllowed && !autoSignOff)
            {
                var why = signOffRefusal ?? (flagCount > 0
                    ? $"The website raised {flagCount} editorial flag(s) that need a written disposition before its editorial sign-off can be recorded."
                    : string.IsNullOrWhiteSpace(suggestedRelationship) || string.IsNullOrWhiteSpace(suggestedFunction)
                        ? "The website reader relationship or functional type is not clear enough to record the sign-off automatically."
                        : "The website editorial sign-off is not recorded yet.");
                Block("editorial_signoff_needed", why, "Open this task's Publish tab, choose the reader relationship and function and answer every editorial flag (or record the sign-off in the Model Answer register), then release it.");
            }

            if (plan.PrepareProblems.Count > 0)
                Block("prepare_problems", "This version cannot become a learner task yet: " + string.Join(" ", plan.PrepareProblems), "Create a corrected version with the missing task details, validate and review it.");
            var answerReady = string.Equals(plan.ModelAnswerStatus, "Ready", StringComparison.OrdinalIgnoreCase);
            foreach (var b in plan.PublishBlockers)
            {
                // Sign-off-needed blockers (and the Model Answer "not approved yet" validation message that clears when the website approves the
                // answer inside publication) are cleared by the release sign-off step above; everything else (held answer, layout, website validation) stays.
                if ((signOffAllowed || autoSignOff) && answerReady
                    && (b.StartsWith("The website needs the editorial sign-off", StringComparison.OrdinalIgnoreCase)
                        || b.StartsWith("An approved pre-generated Model Answer", StringComparison.OrdinalIgnoreCase))) continue;
                if (plan.StimulusPdfProblem is not null && string.Equals(b, plan.StimulusPdfProblem, StringComparison.Ordinal) && blockers.Any(x => x.Code == "stimulus_pdf_layout")) continue;
                Block("website_publish_gate", b, "Fix this website publication blocker in a new version, then validate and review it.");
            }
            warnings.AddRange(plan.Warnings);
            if (plan.StimulusPdfProblem is not null && !plan.StimulusPdfReady)
                Block("stimulus_pdf_layout", "The candidate case-notes sheet does not lay out: " + plan.StimulusPdfProblem, "Shorten or complete the case notes so the sheet prints once, cleanly, on at most two A4 pages, then validate and review the new version.");
            if (plan.ModelAnswerStatus is not null && !string.Equals(plan.ModelAnswerStatus, "Ready", StringComparison.OrdinalIgnoreCase))
                Block("model_answer_held", $"The website's Model Answer rules hold the letter ({plan.ModelAnswerHold ?? plan.ModelAnswerStatus}).", "Fix the Model Answer in a new version so the website's deterministic Model Answer rules pass; nothing is published with a held answer.");
        }
        else if (version.VersionNumber > 0 && planError is null)
            Block("plan_missing", "The publication plan could not be built for this version.", "Open the task and check its version content.");

        var publishedEarlier = isPublishedVersion;
        var stage = "held";
        if (published)
        {
            stage = "published";
            blockers.Clear();
            if (overrideApproval) warnings.Add("Live version was approved through a Super Admin override; it is kept unchanged and is not a clean release example.");
        }
        else if (blockers.Count == 0) stage = "eligible";
        if (publishedEarlier && !published)
        {
            // Already handled by the withdrawn/unpublished blocker; keep held.
            stage = "held";
        }
        if (!isPublishedVersion && !published) { /* normal candidate */ }

        var next = blockers.Count > 0 ? blockers[0].NextAction : null;
        var intendedModes = plan?.IntendedModes ?? AiccWrModePolicy.ForProfession(profession);
        var modesNote = plan?.ModesNote ?? AiccWrModePolicy.Explain(profession);
        return new AiccWrReleaseItem(
            asset.Id, plan?.Title ?? asset.Title, profession, letterType ?? "", letterTypeLabel, version.Id, version.VersionNumber, version.Status,
            version.ContentHash, hashOk, isCurrent, isPublishedVersion, asset.PublishedVersionId, stage, stage == "eligible", blockers, next, warnings,
            summary, material, suggestions, reviewCompleted, reviewDegraded, reviewResult, modelRun?.Status,
            signOffState, signOffRequired, signOffAllowed, flagCount, reader, suggestedRelationship, suggestedFunction, autoSignOff, signOffRefusal,
            intendedModes, plan?.ComputerAvailable ?? (intendedModes is "both" or "computer"), plan?.PaperAvailable ?? (intendedModes is "both" or "paper"),
            plan?.PaperEligibleProfession ?? ExamFormatPolicy.IsPaperEligible(profession), modesNote,
            plan?.StimulusPdfPages ?? 0, plan?.StimulusPdfReady ?? false, plan?.StimulusPdfProblem, plan?.StimulusPdfAttached ?? false,
            plan?.ScenarioId, plan?.InternalCode, plan?.TaskStatus, plan?.FactoryNoteLines ?? 0, plan?.TaskNoteLines ?? 0,
            plan?.ModelAnswerStatus, plan?.ModelAnswerVisible ?? false, plan?.ModelAnswerWords, ctx.Spent.GetValueOrDefault(version.Id), version.UpdatedAt);
    }

    // Publication

    public async Task<AiccWrReleasePublishResult> PublishAsync(
        IReadOnlyList<AiccWrReleaseSelection> items, bool confirmed, ClaimsPrincipal user, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can release a Writing task to Writing Practice.");
        if (!confirmed) throw ApiException.Validation("aicc_wr_release_confirm_required", "Preview the tasks and tick the confirmation before publishing: nothing was changed.");
        var selections = (items ?? Array.Empty<AiccWrReleaseSelection>()).Where(i => i is not null && !string.IsNullOrWhiteSpace(i.AssetId))
            .Select(i => new AiccWrReleaseSelection(i.AssetId.Trim(), string.IsNullOrWhiteSpace(i.VersionId) ? null : i.VersionId!.Trim()))
            .Distinct().ToList();
        if (selections.Count == 0) throw ApiException.Validation("aicc_wr_release_select", "Choose at least one Writing task first.");

        var results = new List<AiccWrReleasePublishItem>();
        foreach (var selection in selections)
        {
            AiccWrReleasePublishItem row;
            try
            {
                row = await tx.RunAsync(() => PublishOneAsync(selection, user, actor, ct), ct);
            }
            catch (ApiException ex)
            {
                row = new AiccWrReleasePublishItem(selection.AssetId, selection.VersionId ?? "", "", "", "", false, false, "held", null,
                    ex.Message, [new AiccWrReleaseBlocker(ex.ErrorCode ?? "aicc_wr_release_failed", ex.Message, NextActionFor(ex.ErrorCode, ex.Message))]);
            }
            results.Add(row);
        }

        var inventory = await InventoryAsync(ct);
        var published = results.Count(r => r.Ok && !r.AlreadyPublished);
        var already = results.Count(r => r.Ok && r.AlreadyPublished);
        var held = results.Count(r => !r.Ok);
        var message = $"{published} published, {already} already published (no duplicate), {held} held.";
        return new AiccWrReleasePublishResult(results, published, already, held, 0, inventory, message);
    }

    private static string NextActionFor(string? code, string message) => code switch
    {
        "aicc_wr_prepare_held" or "model_answer_held" => "Fix the Model Answer in a new version so the website's deterministic Model Answer rules pass, validate and review it, then release it again.",
        "aicc_wr_signoff_needed" => "Open this task's Publish tab, choose the reader relationship and function and answer every editorial flag (or record the sign-off in the Model Answer register), then release it again.",
        "aicc_publish_gate_failed" => "Open the task's Publish tab, read the exact website refusal and fix it in a new version; nothing remained changed by this attempt.",
        _ => "Nothing remained changed for this task. Fix the stated blocker in a new version (or the version workflow), then release it again.",
    };

    private async Task<AiccWrReleasePublishItem> PublishOneAsync(AiccWrReleaseSelection selection, ClaimsPrincipal user, AiccActor actor, CancellationToken ct)
    {
        var preview = await PreviewAsync([selection], ct);
        var item = preview.Items.FirstOrDefault();
        if (item is null)
            return new AiccWrReleasePublishItem(selection.AssetId, selection.VersionId ?? "", "", "", "", false, false, "held", null,
                "The selected task was not found.", [new AiccWrReleaseBlocker("selection_missing", "The selected task does not exist.", "Refresh the release list and choose an existing task.")]);
        if (item.Stage == "published")
        {
            var hasAudit = await db.AiccAuditEntries.AsNoTracking().AnyAsync(a => a.Action == "writing.library_published"
                && a.EntityKind == "asset_version" && a.EntityId == item.VersionId, ct);
            if (!hasAudit)
            {
                await audit.AppendAsync(actor, "writing.library_published", "asset_version", item.VersionId, null,
                    new { assetId = item.AssetId, versionId = item.VersionId, versionNumber = item.VersionNumber, contentHash = item.ContentHash,
                        scenarioId = item.ScenarioId, profession = item.Profession, letterType = item.LetterType, intendedModes = item.IntendedModes,
                        recordedOnRepeat = true },
                    "Repeat release recorded the Writing Practice publication audit entry for this exact version; nothing new was created.", ct);
                await db.SaveChangesAsync(ct);
            }
            return new AiccWrReleasePublishItem(item.AssetId, item.VersionId, item.Title, item.Profession, item.LetterType, true, true, "published",
                item.ScenarioId, "Already published for this exact version: no duplicate task, credit or grade was created.", []);
        }
        if (!item.Eligible)
            return new AiccWrReleasePublishItem(item.AssetId, item.VersionId, item.Title, item.Profession, item.LetterType, false, false, "held",
                item.ScenarioId, item.Blockers.Count > 0 ? item.Blockers[0].Message : "This task is held.", item.Blockers);

        var asset = await db.AiccAssets.FirstOrDefaultAsync(a => a.Id == item.AssetId, ct)
                    ?? throw ApiException.NotFound("aicc_asset_not_found", "That task no longer exists.");
        var version = await db.AiccAssetVersions.FirstOrDefaultAsync(v => v.Id == item.VersionId && v.AssetId == asset.Id, ct)
                      ?? throw ApiException.NotFound("aicc_version_not_found", "That version no longer exists.");
        if (AiccHash.Sha256Hex(version.ContentJson) != version.ContentHash)
            throw ApiException.Conflict("aicc_content_tampered", "The version content no longer matches its recorded hash; it cannot be approved or published.");

        // Clean approval only (never an override). Pass / PassWithMinor findings plus the owner's wording-only clean rule are accepted by the state machine.
        if (version.Status is AiccAssetStatuses.Pass or AiccAssetStatuses.PassWithMinorFindings
            or AiccAssetStatuses.NeedsRevision or AiccAssetStatuses.Blocked)
        {
            await assets.ApproveAsync(version.Id, actor, null, ct);
            version = await db.AiccAssetVersions.FirstAsync(v => v.Id == version.Id, ct);
            if (version.Status != AiccAssetStatuses.Approved)
                throw ApiException.Conflict("aicc_not_approved", $"The version is {version.Status} after approval and cannot be staged yet. A second, different Super Admin may still be required.");
        }
        else if (version.Status == AiccAssetStatuses.Staged || version.Status == AiccAssetStatuses.Published)
        {
            // Already approved; continue. Published current versions were returned above; an older published version on a newer draft is not possible.
            if (version.Status == AiccAssetStatuses.Published)
                throw ApiException.Conflict("aicc_wr_already_published_version", "This version is already published; refresh the release list.");
        }
        else if (version.Status != AiccAssetStatuses.Approved)
            throw ApiException.Conflict("aicc_wr_release_state", $"This version is {version.Status}, not reviewed and approved for release.");

        // Create the draft learner task ONCE (idempotent per exact version), including the candidate case-notes Stimulus PDF.
        var plan = await publish.PrepareTaskAsync(version.Id, user, actor, ct);
        if (string.IsNullOrWhiteSpace(plan.ScenarioId))
            throw ApiException.Conflict("aicc_wr_prepare_failed", "The learner task could not be created for this version.");
        plan = await publish.PlanAsync(version.Id, ct);

        // Website editorial sign-off from the Factory's own evidence (human approval + independent review), on the admin's explicit release confirmation.
        // Never an invented sign-off: an outstanding editorial flag, unclear reader or refused evidence holds the whole transaction and leaves nothing created.
        var signOffRecorded = false;
        if (plan.SignOff is { Required: true, AllowsPublishing: false } so)
        {
            if (so.Flags.Count > 0)
                throw ApiException.Conflict("aicc_wr_signoff_needed", $"The website raised {so.Flags.Count} editorial flag(s) that need a written disposition before the sign-off can be recorded.");
            if (!so.CanRecord || string.IsNullOrWhiteSpace(so.SuggestedRelationship) || string.IsNullOrWhiteSpace(so.SuggestedFunction))
                throw ApiException.Conflict("aicc_wr_signoff_needed", so.Refusal ?? "The website editorial sign-off cannot be recorded automatically for this task; choose the reader relationship and function on its Publish tab.");
            if (!Tunables.AiccWrSignOffFromFactory.Value)
                throw ApiException.Conflict("aicc_wr_signoff_needed", "Recording the website sign-off from the Writing Factory is switched off. Use the Model Answer register or the task's Publish tab.");
            plan = await publish.RecordSignOffAsync(version.Id, new AiccWrSignOffBody(
                so.SuggestedRelationship, so.SuggestedFunction, new Dictionary<string, string>(), "Writing Factory release confirmed by the admin in the release preview.", true), actor, ct);
            signOffRecorded = true;
            plan = await publish.PlanAsync(version.Id, ct);
        }

        if (plan.SignOff is { Required: true, AllowsPublishing: false })
            throw ApiException.Conflict("aicc_wr_signoff_needed", plan.SignOff.Refusal ?? "The website editorial sign-off is still not recorded for this exact Model Answer.");
        if (plan.PublishBlockers.Count > 0)
            throw ApiException.Conflict("aicc_publish_gate_failed", string.Join(" ", plan.PublishBlockers.Take(2)));

        if (version.Status == AiccAssetStatuses.Approved)
        {
            await assets.StageAsync(version.Id, actor, ct);
            version = await db.AiccAssetVersions.FirstAsync(v => v.Id == version.Id, ct);
        }
        if (version.Status != AiccAssetStatuses.Staged)
            throw ApiException.Conflict("aicc_wr_release_state", $"This version is {version.Status}; it must be staged before publication.");

        await assets.PublishAsync(version.Id, [new AiccPublishTarget(AiccWrConstants.TargetWebsiteTask, plan.ScenarioId!)], actor, ct);
        await audit.AppendAsync(actor, "writing.library_published", "asset_version", version.Id, null,
            new { assetId = asset.Id, versionId = version.Id, versionNumber = version.VersionNumber, contentHash = version.ContentHash,
                scenarioId = plan.ScenarioId, profession = item.Profession, letterType = item.LetterType, intendedModes = plan.IntendedModes,
                stimulusPdfMediaAssetId = plan.StimulusPdfAttached ? plan.StimulusPdfAttached.ToString() : null, signOffRecorded },
            "Released to Writing Practice through the standard approval and publication gates (no override).", ct);
        await db.SaveChangesAsync(ct);
        return new AiccWrReleasePublishItem(item.AssetId, item.VersionId, item.Title, item.Profession, item.LetterType, true, false, "published",
            plan.ScenarioId, signOffRecorded || plan.SignOff is null
                ? "Published to Writing Practice; the learner task and its candidate stimulus PDF were created once and the website sign-off was recorded from the Factory evidence."
                : "Published to Writing Practice; the learner task and its candidate stimulus PDF were created once.",
            []);
    }

    private static string Clip(string? value, int max)
    {
        var text = (value ?? "").Trim();
        return text.Length <= max ? text : text[..max] + "...";
    }
}

using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre;

public sealed record AiccCreateAssetRequest(
    string Skill, string? Profession, string AssetType, string? Topic, string? Difficulty, string Title, string ContentJson,
    string? SourceBundleId, string? RulebookVersion, bool RequiresSecondApproval);

public sealed record AiccAssetView(
    string Id, string Skill, string? Profession, string AssetType, string? Topic, string? Difficulty, string Title,
    string? CurrentVersionId, string? PublishedVersionId, bool RequiresSecondApproval, bool IsArchived,
    string CreatedBy, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string? CurrentStatus, int? CurrentVersionNumber);

public sealed record AiccAssetVersionView(
    string Id, string AssetId, int VersionNumber, string Status, string ContentHash, string? SourceBundleId, string? RulebookVersion,
    string? ParentVersionId, string Author, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, IReadOnlyList<string> NextStates);

public sealed record AiccApprovalView(string Id, string AssetVersionId, int Ordinal, string Approver, string ApproverName, string Decision, string? OverrideReason, string Signature, DateTimeOffset CreatedAt);

public sealed record AiccPublicationView(string Id, string AssetVersionId, string TargetKind, string TargetRef, string Status, string Actor, DateTimeOffset CreatedAt, DateTimeOffset? UnpublishedAt);

public sealed record AiccAssetDetail(
    AiccAssetView Asset, IReadOnlyList<AiccAssetVersionView> Versions, IReadOnlyList<AiccApprovalView> Approvals, IReadOnlyList<AiccPublicationView> Publications);

public sealed record AiccVersionContent(AiccAssetVersionView Version, string ContentJson, bool HashVerified);

public sealed record AiccApprovalOutcome(AiccAssetVersionView Version, int ApprovalsRecorded, int ApprovalsRequired, bool IsOverride);

public sealed record AiccWhereUsedItem(string PublicationId, string AssetVersionId, int VersionNumber, string TargetKind, string TargetRef, string Status);

public sealed record AiccPublishTarget(string Kind, string Ref);

/// <summary>An extra pre-publication check (for example "the live Speaking test passed", "the export matches the approved text").
/// Returns a refusal reason, or null to allow. Registered gates all run; any refusal blocks publication.</summary>
public interface IAiccPublishGate
{
    Task<string?> CheckAsync(AiccAsset asset, AiccAssetVersion version, CancellationToken ct);
}

/// <summary>Versioned assets behind the server-side state machine, human approval, staging, publication and rollback (spec sections 03 and 10).</summary>
public interface IAiccAssetService
{
    Task<AiccAssetDetail> CreateAssetAsync(AiccCreateAssetRequest request, AiccActor actor, CancellationToken ct);
    Task<AiccAssetVersionView> AddVersionAsync(string assetId, string contentJson, string? parentVersionId, string? sourceBundleId, string? rulebookVersion, AiccActor actor, CancellationToken ct);
    Task<IReadOnlyList<AiccAssetView>> ListAsync(string? skill, string? status, string? search, int take, CancellationToken ct);
    Task<AiccAssetDetail> GetAsync(string assetId, CancellationToken ct);
    Task<AiccVersionContent> GetVersionAsync(string versionId, CancellationToken ct);

    /// <summary>System-driven or human-allowed move through the machine. Approved-or-later states have their own methods.</summary>
    Task<AiccAssetVersionView> TransitionAsync(string versionId, string to, AiccActor actor, string? reason, CancellationToken ct);

    Task<AiccApprovalOutcome> ApproveAsync(string versionId, AiccActor actor, string? overrideReason, CancellationToken ct);
    Task<AiccAssetVersionView> StageAsync(string versionId, AiccActor actor, CancellationToken ct);
    Task<AiccAssetVersionView> PublishAsync(string versionId, IReadOnlyList<AiccPublishTarget> targets, AiccActor actor, CancellationToken ct);
    Task<AiccAssetVersionView> UnpublishAsync(string versionId, bool confirmedWhereUsed, string reason, AiccActor actor, CancellationToken ct);
    Task<AiccAssetVersionView> RollbackAsync(string assetId, string targetVersionId, bool confirmedWhereUsed, string reason, AiccActor actor, CancellationToken ct);
    Task<IReadOnlyList<AiccWhereUsedItem>> WhereUsedAsync(string assetId, CancellationToken ct);
}

public sealed class AiccAssetService(
    LearnerDbContext db,
    IAiccTransaction tx,
    IAiccAuditService audit,
    IEnumerable<IAiccPublishGate> gates,
    IEnumerable<IAiccPublishTarget> targets) : IAiccAssetService
{
    private const int MaxContentChars = 2_000_000;
    private const int OverrideReasonMin = 20;

    public async Task<AiccAssetDetail> CreateAssetAsync(AiccCreateAssetRequest request, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Creating an asset needs the Content Editor role.");
        var problems = new List<ApiFieldError>();
        if (!AiccSkills.All.Contains(request.Skill, StringComparer.Ordinal)) problems.Add(new ApiFieldError("skill", "invalid", "Skill must be writing, speaking, reading or listening."));
        if (string.IsNullOrWhiteSpace(request.AssetType) || request.AssetType.Length > 48) problems.Add(new ApiFieldError("assetType", "invalid", "An asset type of 1 to 48 characters is required."));
        if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Length > 256) problems.Add(new ApiFieldError("title", "invalid", "A title of 1 to 256 characters is required."));
        if ((request.Profession?.Length ?? 0) > 32) problems.Add(new ApiFieldError("profession", "too_long", "At most 32 characters."));
        if ((request.Topic?.Length ?? 0) > 256) problems.Add(new ApiFieldError("topic", "too_long", "At most 256 characters."));
        if ((request.Difficulty?.Length ?? 0) > 24) problems.Add(new ApiFieldError("difficulty", "too_long", "At most 24 characters."));
        if ((request.SourceBundleId?.Length ?? 0) > 64) problems.Add(new ApiFieldError("sourceBundleId", "too_long", "At most 64 characters."));
        if ((request.RulebookVersion?.Length ?? 0) > 128) problems.Add(new ApiFieldError("rulebookVersion", "too_long", "At most 128 characters."));
        if (!AiccJson.IsValid(request.ContentJson, allowArray: true)) problems.Add(new ApiFieldError("contentJson", "invalid_json", "The content must be valid JSON."));
        else if (request.ContentJson.Length > MaxContentChars) problems.Add(new ApiFieldError("contentJson", "too_long", "The content is too large."));
        if (problems.Count > 0) throw ApiException.Validation("aicc_asset_invalid", "The asset is not valid.", problems);

        var assetId = await tx.RunAsync(async () =>
        {
            var now = DateTimeOffset.UtcNow;
            var asset = new AiccAsset
            {
                Id = Guid.NewGuid().ToString("N"), Skill = request.Skill, Profession = Blank(request.Profession),
                AssetType = request.AssetType.Trim(), Topic = Blank(request.Topic), Difficulty = Blank(request.Difficulty),
                Title = request.Title.Trim(), RequiresSecondApproval = request.RequiresSecondApproval,
                CreatedBy = actor.Id, CreatedAt = now, UpdatedAt = now,
            };
            var version = NewVersion(asset.Id, 1, request.ContentJson, null, request.SourceBundleId, request.RulebookVersion, actor, now);
            asset.CurrentVersionId = version.Id;
            db.AiccAssets.Add(asset);
            db.AiccAssetVersions.Add(version);
            await audit.AppendAsync(actor, "asset.created", "asset", asset.Id, null,
                new { asset.Skill, asset.Profession, asset.AssetType, asset.Title, versionId = version.Id, version.ContentHash }, null, ct);
            await db.SaveChangesAsync(ct);
            return asset.Id;
        }, ct);

        return await GetAsync(assetId, ct);
    }

    public async Task<AiccAssetVersionView> AddVersionAsync(
        string assetId, string contentJson, string? parentVersionId, string? sourceBundleId, string? rulebookVersion, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Editing an asset needs the Content Editor role.");
        if (!AiccJson.IsValid(contentJson, allowArray: true) || contentJson.Length > MaxContentChars)
            throw ApiException.Validation("aicc_content_invalid", "The content must be valid JSON of a reasonable size.");
        if ((parentVersionId?.Length ?? 0) > 64 || (sourceBundleId?.Length ?? 0) > 64 || (rulebookVersion?.Length ?? 0) > 128)
            throw ApiException.Validation("aicc_reference_too_long", "A parent, bundle or rulebook reference is too long.");

        return await tx.RunAsync(async () =>
        {
            var asset = await db.AiccAssets.FirstOrDefaultAsync(a => a.Id == assetId, ct)
                        ?? throw ApiException.NotFound("aicc_asset_not_found", "That asset does not exist.");
            if (asset.IsArchived) throw ApiException.Conflict("aicc_asset_archived", "An archived asset cannot be edited. Restore it first.");

            var latestNumber = await db.AiccAssetVersions.Where(v => v.AssetId == assetId).MaxAsync(v => (int?)v.VersionNumber, ct) ?? 0;
            var latest = await db.AiccAssetVersions.AsNoTracking().FirstOrDefaultAsync(v => v.AssetId == assetId && v.VersionNumber == latestNumber, ct);
            var parentId = string.IsNullOrWhiteSpace(parentVersionId) ? latest?.Id : parentVersionId;
            var newHash = AiccHash.Sha256Hex(contentJson);
            if (latest is not null && latest.ContentHash == newHash)
                throw ApiException.Conflict("aicc_no_change", "The content is identical to the latest version.");

            var now = DateTimeOffset.UtcNow;
            var version = NewVersion(assetId, latestNumber + 1, contentJson, parentId, sourceBundleId, rulebookVersion, actor, now);
            asset.CurrentVersionId = version.Id;
            asset.UpdatedAt = now;
            db.AiccAssetVersions.Add(version);
            await audit.AppendAsync(actor, "asset.version_created", "asset_version", version.Id, null,
                new { assetId, version.VersionNumber, version.ContentHash, parentId }, null, ct);
            await db.SaveChangesAsync(ct);
            return ToVersionView(version);
        }, ct);
    }

    public async Task<IReadOnlyList<AiccAssetView>> ListAsync(string? skill, string? status, string? search, int take, CancellationToken ct)
    {
        // QA Lab evaluation assets are test fixtures, not library content.
        var query = db.AiccAssets.AsNoTracking().Where(a => a.AssetType != "qa_case");
        if (!string.IsNullOrWhiteSpace(skill)) query = query.Where(a => a.Skill == skill);
        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(a => db.AiccAssetVersions.Any(v => v.Id == a.CurrentVersionId && v.Status == status));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(a => a.Title.ToLower().Contains(term) || (a.Topic != null && a.Topic.ToLower().Contains(term)));
        }

        var assets = await query.OrderByDescending(a => a.UpdatedAt).Take(Math.Clamp(take, 1, 200)).ToListAsync(ct);
        var versionIds = assets.Where(a => a.CurrentVersionId != null).Select(a => a.CurrentVersionId!).ToList();
        var versions = await db.AiccAssetVersions.AsNoTracking().Where(v => versionIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, ct);

        return assets.Select(a => ToAssetView(a, a.CurrentVersionId is not null && versions.TryGetValue(a.CurrentVersionId, out var v) ? v : null)).ToList();
    }

    public async Task<AiccAssetDetail> GetAsync(string assetId, CancellationToken ct)
    {
        var asset = await db.AiccAssets.AsNoTracking().FirstOrDefaultAsync(a => a.Id == assetId, ct)
                    ?? throw ApiException.NotFound("aicc_asset_not_found", "That asset does not exist.");
        var versions = await db.AiccAssetVersions.AsNoTracking().Where(v => v.AssetId == assetId).OrderByDescending(v => v.VersionNumber).ToListAsync(ct);
        var versionIds = versions.Select(v => v.Id).ToList();
        var approvals = await db.AiccApprovals.AsNoTracking().Where(p => versionIds.Contains(p.AssetVersionId)).OrderBy(p => p.CreatedAt).ToListAsync(ct);
        var publications = await db.AiccPublications.AsNoTracking().Where(p => versionIds.Contains(p.AssetVersionId)).OrderByDescending(p => p.CreatedAt).ToListAsync(ct);
        var current = versions.FirstOrDefault(v => v.Id == asset.CurrentVersionId);

        return new AiccAssetDetail(
            ToAssetView(asset, current),
            versions.Select(ToVersionView).ToList(),
            approvals.Select(p => new AiccApprovalView(p.Id, p.AssetVersionId, p.Ordinal, p.Approver, p.ApproverName, p.Decision, p.OverrideReason, p.Signature, p.CreatedAt)).ToList(),
            publications.Select(ToPublicationView).ToList());
    }

    public async Task<AiccVersionContent> GetVersionAsync(string versionId, CancellationToken ct)
    {
        var version = await db.AiccAssetVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == versionId, ct)
                      ?? throw ApiException.NotFound("aicc_version_not_found", "That version does not exist.");
        return new AiccVersionContent(ToVersionView(version), version.ContentJson, AiccHash.Sha256Hex(version.ContentJson) == version.ContentHash);
    }

    public async Task<AiccAssetVersionView> TransitionAsync(string versionId, string to, AiccActor actor, string? reason, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(to)) throw ApiException.Validation("aicc_status_required", "A target status is required.");
        if (to is AiccAssetStatuses.Approved or AiccAssetStatuses.Staged or AiccAssetStatuses.Published or AiccAssetStatuses.Unpublished)
            throw ApiException.Validation("aicc_use_dedicated_action", "Approval, staging, publishing and unpublishing have their own actions.");

        return await tx.RunAsync(async () =>
        {
            var version = await LoadVersionAsync(versionId, ct);
            var view = await MoveAsync(version, to, actor, reason, ct);
            await db.SaveChangesAsync(ct);
            return view;
        }, ct);
    }

    public async Task<AiccApprovalOutcome> ApproveAsync(string versionId, AiccActor actor, string? overrideReason, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can approve or override.");
        if ((overrideReason?.Length ?? 0) > 2000) throw ApiException.Validation("aicc_override_reason_long", "The override reason may be at most 2000 characters.");

        return await tx.RunAsync(async () =>
        {
            var version = await LoadVersionAsync(versionId, ct);
            var asset = await db.AiccAssets.FirstAsync(a => a.Id == version.AssetId, ct);
            if (AiccHash.Sha256Hex(version.ContentJson) != version.ContentHash)
                throw ApiException.Conflict("aicc_content_tampered", "The version content no longer matches its recorded hash; it cannot be approved.");

            var openFindings = await db.AiccFindings.AsNoTracking()
                .Where(f => f.AssetVersionId == versionId && f.Status == AiccFindingStatuses.Open)
                .Select(f => new { f.Id, f.Severity, f.Category }).ToListAsync(ct);
            var pairs = openFindings.Select(f => (f.Severity, f.Category)).ToList();
            var latestRun = await db.AiccReviewRuns.AsNoTracking().Where(r => r.AssetVersionId == versionId)
                .OrderByDescending(r => r.StartedAt).FirstOrDefaultAsync(ct);
            var degraded = latestRun?.Degraded ?? false;

            if (AiccStateMachine.IsApprovedOrLater(version.Status))
                throw ApiException.Conflict("aicc_already_approved", "This version already has all the approvals it needs.");
            if (version.Status is not (AiccAssetStatuses.Pass or AiccAssetStatuses.PassWithMinorFindings
                    or AiccAssetStatuses.NeedsRevision or AiccAssetStatuses.Blocked))
                throw ApiException.Conflict("aicc_not_reviewed", "Only a reviewed version can be approved. Run the review first.");

            var priorApprovals = await db.AiccApprovals.AsNoTracking().Where(p => p.AssetVersionId == versionId && p.Decision != "rejected").ToListAsync(ct);
            if (priorApprovals.Any(p => p.Approver == actor.Id))
                throw ApiException.Conflict("aicc_already_approved_by_you", "You have already signed off this version; a second, different Super Admin must sign it.");

            var blockers = AiccStateMachine.ApprovalBlockers(version.Status, pairs, degraded);
            var isOverride = blockers.Count > 0;

            if (isOverride)
            {
                if (AiccStateMachine.HasNeverOverridable(pairs))
                    throw ApiException.Conflict("aicc_override_forbidden",
                        "An unresolved clinical error, wrong answer key, leaked hidden fact or missing listening evidence can never be overridden. Fix the version and review it again.");
                if (string.IsNullOrWhiteSpace(overrideReason) || overrideReason.Trim().Length < OverrideReasonMin)
                    throw ApiException.Validation("aicc_override_reason_required",
                        $"This version is not a clean PASS ({string.Join(" ", blockers)}). A Super Admin override needs a written reason of at least {OverrideReasonMin} characters.");
            }

            var now = AiccHash.NowMicros();
            var ordinal = priorApprovals.Count + 1;
            var decision = isOverride ? "override" : "approved";
            var lowOpen = openFindings.Where(f => f.Severity is AiccSeverities.Low or AiccSeverities.Medium).Select(f => f.Id).ToList();

            if (isOverride)
            {
                // Open critical/high findings are marked Overridden with a labelled human adjudication each; they are never silently dropped.
                var toOverride = await db.AiccFindings.Where(f => f.AssetVersionId == versionId && f.Status == AiccFindingStatuses.Open
                                                                   && (f.Severity == AiccSeverities.Critical || f.Severity == AiccSeverities.High)).ToListAsync(ct);
                foreach (var finding in toOverride)
                {
                    finding.Status = AiccFindingStatuses.Overridden;
                    db.AiccAdjudications.Add(new AiccAdjudication
                    {
                        Id = Guid.NewGuid().ToString("N"), FindingId = finding.Id, Decision = "override",
                        Reason = overrideReason!.Trim(), ActorKind = "human", Actor = actor.Id, IsOverride = true, CreatedAt = now,
                    });
                }
            }

            var approval = new AiccApproval
            {
                Id = Guid.NewGuid().ToString("N"), AssetVersionId = versionId, Ordinal = ordinal, Approver = actor.Id,
                ApproverName = actor.Name, Decision = decision, OpenLowFindingsJson = JsonSupport.Serialize(lowOpen),
                OverrideReason = isOverride ? overrideReason!.Trim() : null, CreatedAt = now,
            };
            // The digest binds version, exact content hash, approver, decision and time to the audit chain's current head, so it cannot be
            // re-stamped onto other content or moved earlier in the log. It is a tamper-evident digest, not a key-based signature.
            var chainHead = (await db.AiccAuditEntries.AsNoTracking().OrderByDescending(a => a.Seq).Select(a => a.Hash).FirstOrDefaultAsync(ct))
                            ?? AiccAuditService.GenesisHash;
            approval.Signature = AiccHash.Sha256Hex(string.Join('|', versionId, version.ContentHash, actor.Id, decision, AiccHash.Stamp(now), chainHead));
            db.AiccApprovals.Add(approval);

            var required = asset.RequiresSecondApproval ? 2 : 1;
            var recorded = priorApprovals.Count + 1;
            var statusBefore = version.Status;
            if (recorded >= required)
                await MoveAsync(version, AiccAssetStatuses.Approved, actor, isOverride ? $"Override: {overrideReason!.Trim()}" : "Approved", ct);

            await audit.AppendAsync(actor, isOverride ? "version.override_approved" : "version.approved", "asset_version", versionId,
                new { status = statusBefore },
                new { approval.Ordinal, decision, approval.Signature, version.ContentHash, required, recorded, isOverride },
                isOverride ? overrideReason : null, ct);
            await db.SaveChangesAsync(ct);
            return new AiccApprovalOutcome(ToVersionView(version), recorded, required, isOverride);
        }, ct);
    }

    public async Task<AiccAssetVersionView> StageAsync(string versionId, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can stage content.");
        return await tx.RunAsync(async () =>
        {
            var version = await LoadVersionAsync(versionId, ct);
            await EnsureApprovedAsync(version, ct);
            var view = await MoveAsync(version, AiccAssetStatuses.Staged, actor, null, ct);
            await db.SaveChangesAsync(ct);
            return view;
        }, ct);
    }

    public async Task<AiccAssetVersionView> PublishAsync(string versionId, IReadOnlyList<AiccPublishTarget> targets, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can publish content.");
        var cleanTargets = targets
            .Where(t => t is not null && !string.IsNullOrWhiteSpace(t.Kind) && !string.IsNullOrWhiteSpace(t.Ref))
            .Select(t => new AiccPublishTarget(t.Kind.Trim(), t.Ref.Trim()))
            .DistinctBy(t => (t.Kind, t.Ref)).ToList();
        if (cleanTargets.Count == 0) throw ApiException.Validation("aicc_target_required", "Choose at least one publication target.");
        if (cleanTargets.Any(t => t.Kind.Length > 32 || t.Ref.Length > 128))
            throw ApiException.Validation("aicc_target_invalid", "A target kind is at most 32 characters and a target reference at most 128.");

        return await tx.RunAsync(async () =>
        {
            var version = await LoadVersionAsync(versionId, ct);
            var asset = await db.AiccAssets.FirstAsync(a => a.Id == version.AssetId, ct);
            if (version.Status != AiccAssetStatuses.Staged)
                throw ApiException.Conflict("aicc_not_staged", "Only a staged version can be published. Stage it first.");
            await EnsureApprovedAsync(version, ct);

            foreach (var gate in gates)
            {
                var refusal = await gate.CheckAsync(asset, version, ct);
                if (refusal is not null) throw ApiException.Conflict("aicc_publish_gate_failed", refusal);
            }

            // Publishing a new version supersedes the one live version of the same asset, exactly like a pointer move.
            if (asset.PublishedVersionId is not null && asset.PublishedVersionId != versionId)
            {
                var previous = await db.AiccAssetVersions.FirstOrDefaultAsync(v => v.Id == asset.PublishedVersionId, ct);
                if (previous is not null && previous.Status == AiccAssetStatuses.Published)
                {
                    await MoveAsync(previous, AiccAssetStatuses.Unpublished, actor, $"Superseded by version {version.VersionNumber}", ct);
                    var oldPubs = await db.AiccPublications.Where(p => p.AssetVersionId == previous.Id && p.Status == AiccPublicationStatuses.Published).ToListAsync(ct);
                    foreach (var pub in oldPubs)
                    {
                        await ApplyTargetAsync(false, asset, previous, pub.TargetKind, pub.TargetRef, actor, ct);
                        pub.Status = AiccPublicationStatuses.Unpublished;
                        pub.UnpublishedAt = DateTimeOffset.UtcNow;
                        pub.UpdatedAt = pub.UnpublishedAt.Value;
                    }
                }
            }

            var now = DateTimeOffset.UtcNow;
            var whereUsed = JsonSupport.Serialize(cleanTargets);
            foreach (var t in cleanTargets) await ApplyTargetAsync(true, asset, version, t.Kind, t.Ref, actor, ct);
            foreach (var target in cleanTargets)
            {
                db.AiccPublications.Add(new AiccPublication
                {
                    Id = Guid.NewGuid().ToString("N"), AssetVersionId = versionId, TargetKind = target.Kind, TargetRef = target.Ref,
                    Status = AiccPublicationStatuses.Published, Actor = actor.Id, RollbackTargetVersionId = asset.PublishedVersionId,
                    WhereUsedJson = whereUsed, CreatedAt = now, UpdatedAt = now,
                });
            }

            asset.PublishedVersionId = versionId;
            asset.UpdatedAt = now;
            var view = await MoveAsync(version, AiccAssetStatuses.Published, actor, null, ct);
            await audit.AppendAsync(actor, "version.published", "asset_version", versionId, null,
                new { assetId = asset.Id, version.VersionNumber, targets = cleanTargets, version.ContentHash }, null, ct);
            await db.SaveChangesAsync(ct);
            return view;
        }, ct);
    }

    public async Task<AiccAssetVersionView> UnpublishAsync(string versionId, bool confirmedWhereUsed, string reason, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can unpublish content.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3)
            throw ApiException.Validation("aicc_reason_required", "A reason is required to unpublish.");

        return await tx.RunAsync(async () =>
        {
            var version = await LoadVersionAsync(versionId, ct);
            var asset = await db.AiccAssets.FirstAsync(a => a.Id == version.AssetId, ct);
            var live = await db.AiccPublications.Where(p => p.AssetVersionId == versionId && p.Status == AiccPublicationStatuses.Published).ToListAsync(ct);
            if (live.Count > 0 && !confirmedWhereUsed)
                throw ApiException.Conflict("aicc_where_used_unconfirmed",
                    $"This version is live in {live.Count} place(s): {string.Join(", ", live.Select(p => $"{p.TargetKind}:{p.TargetRef}"))}. Confirm the where-used list to continue.");

            var view = await MoveAsync(version, AiccAssetStatuses.Unpublished, actor, reason, ct);
            var now = DateTimeOffset.UtcNow;
            foreach (var pub in live)
            {
                await ApplyTargetAsync(false, asset, version, pub.TargetKind, pub.TargetRef, actor, ct);
                pub.Status = AiccPublicationStatuses.Unpublished;
                pub.UnpublishedAt = now;
                pub.UpdatedAt = now;
            }

            if (asset.PublishedVersionId == versionId) asset.PublishedVersionId = null;
            asset.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            return view;
        }, ct);
    }

    public async Task<AiccAssetVersionView> RollbackAsync(string assetId, string targetVersionId, bool confirmedWhereUsed, string reason, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can roll content back.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3)
            throw ApiException.Validation("aicc_reason_required", "A reason is required to roll back.");

        return await tx.RunAsync(async () =>
        {
            var asset = await db.AiccAssets.FirstOrDefaultAsync(a => a.Id == assetId, ct)
                        ?? throw ApiException.NotFound("aicc_asset_not_found", "That asset does not exist.");
            var target = await LoadVersionAsync(targetVersionId, ct);
            if (target.AssetId != assetId) throw ApiException.Validation("aicc_version_mismatch", "That version belongs to a different asset.");

            // Only an exact version that was once published (and so approved) can be restored; it is re-published with the targets it had.
            var past = await db.AiccPublications.Where(p => p.AssetVersionId == targetVersionId).OrderByDescending(p => p.CreatedAt).ToListAsync(ct);
            if (past.Count == 0) throw ApiException.Conflict("aicc_never_published", "That version was never published, so it is not a rollback target.");
            if (target.Status != AiccAssetStatuses.Unpublished)
                throw ApiException.Conflict("aicc_rollback_state", $"A {target.Status} version cannot be rolled back to; only an unpublished one can.");
            await EnsureApprovedAsync(target, ct);
            foreach (var gate in gates)
            {
                var refusal = await gate.CheckAsync(asset, target, ct);
                if (refusal is not null) throw ApiException.Conflict("aicc_publish_gate_failed", refusal);
            }

            if (asset.PublishedVersionId is not null)
            {
                var current = await db.AiccAssetVersions.FirstAsync(v => v.Id == asset.PublishedVersionId, ct);
                var live = await db.AiccPublications.Where(p => p.AssetVersionId == current.Id && p.Status == AiccPublicationStatuses.Published).ToListAsync(ct);
                if (live.Count > 0 && !confirmedWhereUsed)
                    throw ApiException.Conflict("aicc_where_used_unconfirmed",
                        $"The current version is live in {live.Count} place(s): {string.Join(", ", live.Select(p => $"{p.TargetKind}:{p.TargetRef}"))}. Confirm the where-used list to continue.");
                await MoveAsync(current, AiccAssetStatuses.Unpublished, actor, $"Rolled back to version {target.VersionNumber}", ct);
                foreach (var pub in live)
                {
                    await ApplyTargetAsync(false, asset, current, pub.TargetKind, pub.TargetRef, actor, ct);
                    pub.Status = AiccPublicationStatuses.RolledBack;
                    pub.UnpublishedAt = DateTimeOffset.UtcNow;
                    pub.UpdatedAt = pub.UnpublishedAt.Value;
                }
            }

            var lastTargets = past.Where(p => p.CreatedAt == past[0].CreatedAt).ToList();
            var now = DateTimeOffset.UtcNow;
            await MoveAsync(target, AiccAssetStatuses.Staged, actor, "Rollback restage", ct);
            var view = await MoveAsync(target, AiccAssetStatuses.Published, actor, reason, ct);
            foreach (var t in lastTargets)
            {
                await ApplyTargetAsync(true, asset, target, t.TargetKind, t.TargetRef, actor, ct);
                db.AiccPublications.Add(new AiccPublication
                {
                    Id = Guid.NewGuid().ToString("N"), AssetVersionId = target.Id, TargetKind = t.TargetKind, TargetRef = t.TargetRef,
                    Status = AiccPublicationStatuses.Published, Actor = actor.Id, RollbackTargetVersionId = asset.PublishedVersionId,
                    WhereUsedJson = t.WhereUsedJson, CreatedAt = now, UpdatedAt = now,
                });
            }

            asset.PublishedVersionId = target.Id;
            asset.UpdatedAt = now;
            await audit.AppendAsync(actor, "asset.rolled_back", "asset", assetId, null, new { restoredVersionId = target.Id, target.VersionNumber }, reason, ct);
            await db.SaveChangesAsync(ct);
            return view;
        }, ct);
    }

    public async Task<IReadOnlyList<AiccWhereUsedItem>> WhereUsedAsync(string assetId, CancellationToken ct)
    {
        var versions = await db.AiccAssetVersions.AsNoTracking().Where(v => v.AssetId == assetId).ToDictionaryAsync(v => v.Id, v => v.VersionNumber, ct);
        var ids = versions.Keys.ToList();
        var pubs = await db.AiccPublications.AsNoTracking()
            .Where(p => ids.Contains(p.AssetVersionId) && p.Status == AiccPublicationStatuses.Published)
            .OrderBy(p => p.TargetKind).ThenBy(p => p.TargetRef).ToListAsync(ct);
        return pubs.Select(p => new AiccWhereUsedItem(p.Id, p.AssetVersionId, versions[p.AssetVersionId], p.TargetKind, p.TargetRef, p.Status)).ToList();
    }

    // ── internals ───────────────────────────────────────────────────────────

    /// <summary>Runs the registered destination adapter for a target kind (none registered = the publication is only recorded).</summary>
    private async Task ApplyTargetAsync(bool publish, AiccAsset asset, AiccAssetVersion version, string kind, string reference, AiccActor actor, CancellationToken ct)
    {
        var adapter = targets.FirstOrDefault(a => string.Equals(a.Kind, kind, StringComparison.Ordinal));
        if (adapter is null) return;
        if (publish) await adapter.PublishAsync(asset, version, reference, actor, ct);
        else await adapter.UnpublishAsync(asset, version, reference, actor, ct);
    }

    /// <summary>The one place a status changes. Validates the machine, the authority and (for Approved) leaves the gates to the caller.</summary>
    private async Task<AiccAssetVersionView> MoveAsync(AiccAssetVersion version, string to, AiccActor actor, string? reason, CancellationToken ct)
    {
        if (!AiccStateMachine.IsKnown(to)) throw ApiException.Validation("aicc_status_unknown", $"'{to}' is not a version status.");
        if (!AiccStateMachine.CanTransition(version.Status, to))
            throw ApiException.Conflict("aicc_transition_refused", $"A {version.Status} version cannot move to {to}. Allowed next: {string.Join(", ", AiccStateMachine.NextStates(version.Status))}.");
        var required = AiccStateMachine.RequiredAuthority(version.Status, to);
        if (!AiccStateMachine.AuthorityAllows(required, actor))
            throw ApiException.Forbidden("aicc_forbidden", required == AiccAuthority.System
                ? $"Only the platform's own validators and reviewers can move a version to {to}."
                : $"Moving a version to {to} needs {(required == AiccAuthority.SuperAdmin ? "a Super Admin" : "the Content Editor role")}.");

        var before = version.Status;
        version.Status = to;
        version.UpdatedAt = DateTimeOffset.UtcNow;
        version.Version++;
        await audit.AppendAsync(actor, "version.status_changed", "asset_version", version.Id, new { status = before }, new { status = to }, reason, ct);
        return ToVersionView(version);
    }

    /// <summary>Approved content must still match its hash and carry every approval the asset requires, at the moment of staging, publishing or rollback.</summary>
    private async Task EnsureApprovedAsync(AiccAssetVersion version, CancellationToken ct)
    {
        if (AiccHash.Sha256Hex(version.ContentJson) != version.ContentHash)
            throw ApiException.Conflict("aicc_content_tampered", "The version content no longer matches its recorded hash.");
        var asset = await db.AiccAssets.AsNoTracking().FirstAsync(a => a.Id == version.AssetId, ct);
        var required = asset.RequiresSecondApproval ? 2 : 1;
        var signers = await db.AiccApprovals.AsNoTracking()
            .Where(p => p.AssetVersionId == version.Id && p.Decision != "rejected").Select(p => p.Approver).Distinct().CountAsync(ct);
        if (signers < required)
            throw ApiException.Conflict("aicc_approvals_missing", $"This version has {signers} of the {required} required human approval(s).");
    }

    private async Task<AiccAssetVersion> LoadVersionAsync(string versionId, CancellationToken ct)
        => await db.AiccAssetVersions.FirstOrDefaultAsync(v => v.Id == versionId, ct)
           ?? throw ApiException.NotFound("aicc_version_not_found", "That version does not exist.");

    private static AiccAssetVersion NewVersion(string assetId, int number, string contentJson, string? parentId, string? bundleId, string? rulebookVersion, AiccActor actor, DateTimeOffset now)
        => new()
        {
            Id = Guid.NewGuid().ToString("N"), AssetId = assetId, VersionNumber = number, Status = AiccAssetStatuses.Draft,
            ContentJson = contentJson, ContentHash = AiccHash.Sha256Hex(contentJson), SourceBundleId = Blank(bundleId),
            RulebookVersion = Blank(rulebookVersion), ParentVersionId = parentId, Author = actor.Id, CreatedAt = now, UpdatedAt = now,
        };

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static AiccAssetVersionView ToVersionView(AiccAssetVersion v)
        => new(v.Id, v.AssetId, v.VersionNumber, v.Status, v.ContentHash, v.SourceBundleId, v.RulebookVersion, v.ParentVersionId,
            v.Author, v.CreatedAt, v.UpdatedAt, AiccStateMachine.NextStates(v.Status));

    private static AiccAssetView ToAssetView(AiccAsset a, AiccAssetVersion? current)
        => new(a.Id, a.Skill, a.Profession, a.AssetType, a.Topic, a.Difficulty, a.Title, a.CurrentVersionId, a.PublishedVersionId,
            a.RequiresSecondApproval, a.IsArchived, a.CreatedBy, a.CreatedAt, a.UpdatedAt, current?.Status, current?.VersionNumber);

    private static AiccPublicationView ToPublicationView(AiccPublication p)
        => new(p.Id, p.AssetVersionId, p.TargetKind, p.TargetRef, p.Status, p.Actor, p.CreatedAt, p.UnpublishedAt);
}

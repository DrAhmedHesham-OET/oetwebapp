using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Companion;

public sealed record CompanionApprovalResult(bool Ok, string Reason, int SourcesAffected);

public sealed record CompanionReleaseSummary(
    Guid Id,
    string ReleaseVersion,
    string Status,
    int SourceCount,
    int ChunkCount,
    string? ApprovedByUserId,
    DateTimeOffset? PublishedAt,
    Guid? RollbackTargetReleaseId,
    string? Changelog);

public interface ICompanionKnowledgeGovernance
{
    Task<CompanionApprovalResult> ApproveAsync(
        string sourceKey, string? version, string approverUserId, string? reason, CancellationToken ct);

    Task<CompanionApprovalResult> RetireAsync(
        string sourceKey, string? version, string actorUserId, string? reason, CancellationToken ct);

    Task<CompanionReleaseSummary> PublishReleaseAsync(
        string releaseVersion, string approverUserId, string? changelog, string? evaluationReportRef, CancellationToken ct);

    Task<CompanionReleaseSummary?> RollbackAsync(string actorUserId, CancellationToken ct);

    Task<IReadOnlyList<CompanionReleaseSummary>> ListReleasesAsync(int limit, CancellationToken ct);

    Task<CompanionAssetRegister> BuildAssetRegisterAsync(CancellationToken ct);

    /// <summary>
    /// F-028 — the effective-dated override audit view for one source key:
    /// every version row with its effective window and recorded reasons, plus
    /// the complete governance act trail from the audit events. Null when the
    /// source key does not exist.
    /// </summary>
    Task<CompanionSourceHistory?> GetSourceHistoryAsync(string sourceKey, int limit, CancellationToken ct);
}

/// <summary>
/// Approval, release and rollback for the knowledge corpus (Manifest 1.F).
///
/// <para>
/// Until now the indexers hardcoded <c>State = Approved</c>, nothing recorded an
/// approver, and <see cref="CompanionKnowledgeRelease"/> was dead schema. That is
/// tolerable while the corpus is one class of already-approved rulebooks and
/// stops being tolerable the moment official exam facts exist: an official fact
/// nobody has checked is worse than no official fact, because the companion
/// states it with the highest authority in the system.
/// </para>
///
/// <para>
/// <b>Rollback is deliberately not a delete.</b> Publishing stamps every chunk
/// with a release id; rolling back re-points the corpus at the previous release
/// and marks the bad one rolled back, so the evidence of what went wrong
/// survives. The source specification treats knowledge rollback and application
/// rollback as independent recovery controls, and a rollback that destroyed its
/// own audit trail would not be one.
/// </para>
/// </summary>
public sealed class CompanionKnowledgeGovernance(
    LearnerDbContext db,
    ILogger<CompanionKnowledgeGovernance> logger) : ICompanionKnowledgeGovernance
{
    public async Task<CompanionApprovalResult> ApproveAsync(
        string sourceKey,
        string? version,
        string approverUserId,
        string? reason,
        CancellationToken ct)
    {
        var sources = await FindAsync(sourceKey, version, ct);
        if (sources.Count == 0) return new CompanionApprovalResult(false, "not_found", 0);

        var now = DateTimeOffset.UtcNow;
        var affected = 0;

        foreach (var source in sources)
        {
            // A superseded version stays superseded. Approving it would put two
            // versions of the same source back in front of learners, which is
            // the exact failure the supersede logic exists to prevent.
            if (source.SupersededBySourceId is not null) continue;

            source.State = CompanionSourceState.Approved;
            source.ApprovedByUserId = approverUserId;
            source.ApprovedAt = now;
            // F-028: the approval records its reason and clears the opposite
            // act's, so each reason column always describes the state the row
            // is in. The full who/what/when history stays on the audit event.
            source.ApprovalReason = reason;
            source.RetirementReason = null;

            // For an official fact, approval IS the verification act: somebody
            // has checked it against SourceUrl on this date and put their name
            // to it. Recording that separately is what lets a later reviewer ask
            // "when was this last checked?" and get an answer.
            if (source.AuthorityClass == CompanionAuthorityClass.OfficialCurrentFact)
            {
                source.VerifiedByUserId = approverUserId;
                source.VerifiedAt = now;
            }

            source.UpdatedAt = now;
            affected++;
        }

        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "Companion knowledge: {Count} source version(s) of {SourceKey} approved by {Approver}.",
            affected, sourceKey, approverUserId);

        return new CompanionApprovalResult(affected > 0, affected > 0 ? "approved" : "all_superseded", affected);
    }

    public async Task<CompanionApprovalResult> RetireAsync(
        string sourceKey,
        string? version,
        string actorUserId,
        string? reason,
        CancellationToken ct)
    {
        var sources = await FindAsync(sourceKey, version, ct);
        if (sources.Count == 0) return new CompanionApprovalResult(false, "not_found", 0);

        var now = DateTimeOffset.UtcNow;
        foreach (var source in sources)
        {
            source.State = CompanionSourceState.Retired;
            // F-028: a retirement without a recorded reason is unauditable —
            // who/when live on the audit event, the why lives here. The reason
            // mirrors the approval act's convention and clears its opposite.
            source.RetirementReason = reason;
            source.ApprovalReason = null;
            source.UpdatedAt = now;
        }

        await db.SaveChangesAsync(ct);

        logger.LogWarning(
            "Companion knowledge: {Count} source version(s) of {SourceKey} retired by {Actor}; " +
            "they are no longer retrievable.",
            sources.Count, sourceKey, actorUserId);

        return new CompanionApprovalResult(true, "retired", sources.Count);
    }

    public async Task<CompanionReleaseSummary> PublishReleaseAsync(
        string releaseVersion,
        string approverUserId,
        string? changelog,
        string? evaluationReportRef,
        CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;

        var liveSources = await db.CompanionSources
            .Where(s => s.State == CompanionSourceState.Approved && s.SupersededBySourceId == null)
            .Select(s => s.Id)
            .ToListAsync(ct);

        var previous = await db.CompanionKnowledgeReleases
            .Where(r => r.Status == "published")
            .OrderByDescending(r => r.PublishedAt)
            .FirstOrDefaultAsync(ct);

        var release = await db.CompanionKnowledgeReleases
            .FirstOrDefaultAsync(r => r.ReleaseVersion == releaseVersion, ct);

        if (release is not null && release.Status != "draft")
        {
            // Membership is written once at publish and never rewritten, so a used
            // version cannot be published again: that would have to either mutate
            // the immutable membership record or fork a second snapshot under the
            // same label. Publishing content that changed means publishing a new
            // version.
            throw ApiException.Conflict(
                "release_version_already_published",
                $"Release version {releaseVersion} already exists with status '{release.Status}'. Publish a new version instead.");
        }

        if (release is null)
        {
            release = new CompanionKnowledgeRelease
            {
                Id = Guid.NewGuid(),
                ReleaseVersion = releaseVersion,
                CreatedAt = now,
            };
            db.CompanionKnowledgeReleases.Add(release);
        }

        // Stamp only chunks that have never been stamped. The chunk stamp records
        // which release FIRST produced a chunk; overwriting it on republish is what
        // destroyed the previous release's membership and made rollback treat
        // shared sources as newly introduced. A release's membership lives in
        // MemberSourceIdsJson, written once below.
        var stamped = await db.CompanionChunks
            .Where(c => liveSources.Contains(c.SourceId) && c.ReleaseId == null)
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.ReleaseId, release.Id), ct);

        var totalChunks = await db.CompanionChunks
            .CountAsync(c => liveSources.Contains(c.SourceId), ct);

        var checksum = await BuildChecksumAsync(ct);

        release.Status = "published";
        release.SourceCount = liveSources.Count;
        release.ChunkCount = totalChunks;
        release.IndexChecksum = checksum;
        release.MemberSourceIdsJson = JsonSerializer.Serialize(liveSources.OrderBy(x => x).ToList());
        release.ApprovedByUserId = approverUserId;
        release.PublishedAt = now;
        release.RollbackTargetReleaseId = previous?.Id;
        release.Changelog = changelog;
        // F-027: the evaluation run that gated this release is bound atomically
        // with the rest of the publication facts, so "which evidence approved
        // this corpus" is answerable from the release row itself.
        release.EvaluationReportRef = evaluationReportRef;
        release.UpdatedAt = now;

        if (previous is not null && previous.Id != release.Id)
        {
            previous.Status = "superseded";
            previous.UpdatedAt = now;
        }

        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "Companion knowledge release {Version} published by {Approver}: {Sources} sources, {Chunks} chunks.",
            releaseVersion, approverUserId, liveSources.Count, stamped);

        return ToSummary(release);
    }

    public async Task<CompanionReleaseSummary?> RollbackAsync(string actorUserId, CancellationToken ct)
    {
        var current = await db.CompanionKnowledgeReleases
            .Where(r => r.Status == "published")
            .OrderByDescending(r => r.PublishedAt)
            .FirstOrDefaultAsync(ct);

        if (current?.RollbackTargetReleaseId is not { } targetId) return null;

        var target = await db.CompanionKnowledgeReleases.FirstOrDefaultAsync(r => r.Id == targetId, ct);
        if (target is null) return null;

        var now = DateTimeOffset.UtcNow;

        // Membership comes from the immutable per-release record. For releases
        // published before that record existed (null MemberSourceIdsJson) the
        // chunk stamps are the only surviving evidence and are known-corruptible,
        // so they are used best-effort under one hard rule: an empty derived
        // membership means UNKNOWN, not "the release contained nothing" — reading
        // it as empty is exactly the failure that demoted every shared source to
        // PendingApproval when one release was rolled back over another that
        // shared its sources.
        var introduced = await ResolveMembershipAsync(current.Id, current.MemberSourceIdsJson, ct);
        var previouslyKnown = await ResolveMembershipAsync(target.Id, target.MemberSourceIdsJson, ct);

        var newOnly = introduced.Except(previouslyKnown).ToList();
        var introducedKnown = current.MemberSourceIdsJson is not null || introduced.Count > 0;
        var targetKnown = target.MemberSourceIdsJson is not null || previouslyKnown.Count > 0;

        if (newOnly.Count > 0 && introducedKnown && targetKnown)
        {
            // Sources introduced by the release being rolled back go back to
            // PendingApproval rather than being deleted: whatever was wrong with
            // them still needs looking at, and a rollback that shreds the evidence
            // makes the incident harder to close, not easier.
            await db.CompanionSources
                .Where(s => newOnly.Contains(s.Id))
                .ExecuteUpdateAsync(set => set
                    .SetProperty(s => s.State, CompanionSourceState.PendingApproval)
                    .SetProperty(s => s.UpdatedAt, now), ct);
        }
        else if (newOnly.Count > 0)
        {
            // Legacy releases with unrecoverable membership: keep the sources
            // Approved rather than guessing. Restoring the previous release's
            // selection is still safe because retrieval re-applies state,
            // effectivity, entitlement and content-protection filters on top of
            // whatever membership it pins to.
            logger.LogWarning(
                "Companion knowledge rollback {From} -> {To}: membership of at least one side predates the immutable record; {Count} candidate source(s) left Approved rather than demoted on unknown evidence.",
                current.ReleaseVersion, target.ReleaseVersion, newOnly.Count);
        }

        current.Status = "rolled_back";
        current.UpdatedAt = now;
        target.Status = "published";
        target.UpdatedAt = now;

        await db.SaveChangesAsync(ct);

        logger.LogWarning(
            "Companion knowledge rolled back from {From} to {To} by {Actor}; {Count} source(s) returned to PendingApproval.",
            current.ReleaseVersion, target.ReleaseVersion, actorUserId,
            newOnly.Count > 0 && introducedKnown && targetKnown ? newOnly.Count : 0);

        return ToSummary(target);
    }

    public async Task<IReadOnlyList<CompanionReleaseSummary>> ListReleasesAsync(int limit, CancellationToken ct) =>
        (await db.CompanionKnowledgeReleases
            .AsNoTracking()
            .OrderByDescending(r => r.CreatedAt)
            .Take(Math.Clamp(limit, 1, 100))
            .ToListAsync(ct))
        .Select(ToSummary)
        .ToList();

    /// <summary>
    /// The asset register the Manifest §7 requires, plus its more useful half:
    /// the explicit list of what is <b>not</b> ingested and why.
    ///
    /// <para>
    /// A register that lists only what is present cannot be checked against the
    /// Manifest, because the interesting question is always "what is missing?".
    /// Every exclusion here is a deliberate decision with a reason attached, so
    /// the owner can disagree with a specific one instead of re-auditing the
    /// corpus.
    /// </para>
    /// </summary>
    public async Task<CompanionAssetRegister> BuildAssetRegisterAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;

        var sources = await db.CompanionSources
            .AsNoTracking()
            .OrderBy(s => s.SourceType).ThenBy(s => s.SourceKey)
            .Select(s => new CompanionAssetEntry(
                s.SourceKey,
                s.SourceType,
                s.Title,
                s.AuthorityClass.ToString(),
                s.State.ToString(),
                s.Version,
                s.ProfessionId,
                s.SubtestCode,
                s.RequiredEntitlementScope,
                s.PackageScope,
                s.IsProprietary,
                s.ApprovedByUserId,
                s.ApprovedAt,
                s.ApprovalReason,
                s.RetirementReason,
                s.VerifiedByUserId,
                s.VerifiedAt,
                s.SourceUrl,
                s.StorageLocator,
                s.SupersededBySourceId != null,
                // F-028: the effective window travels with the entry, so the
                // register shows WHEN each version is authoritative rather than
                // only that it currently is.
                s.EffectiveFrom,
                s.EffectiveTo,
                s.State == CompanionSourceState.Approved
                    && s.SupersededBySourceId == null
                    && (s.EffectiveFrom == null || s.EffectiveFrom <= now)
                    && (s.EffectiveTo == null || s.EffectiveTo >= now)))
            .ToListAsync(ct);

        return new CompanionAssetRegister(sources, NotIngested);
    }

    /// <summary>
    /// F-028 — "Teacher override" is only auditable if the whole timeline is
    /// visible: which version was live in which effective window, why each act
    /// was taken, and who took it.
    ///
    /// <para>
    /// The source row remembers only the <b>last</b> act: a re-approval
    /// overwrites the approver and the reason, and each act clears the opposite
    /// reason column. The row therefore cannot answer "when was this overridden,
    /// and why" on its own — so this reads the rows for the current projection
    /// and joins the audit events for the complete who/what/when trail. A view
    /// built from the row alone would show exactly one reason and imply it was
    /// the only one, which is the failure this closes.
    /// </para>
    /// </summary>
    public async Task<CompanionSourceHistory?> GetSourceHistoryAsync(
        string sourceKey, int limit, CancellationToken ct)
    {
        var rows = await db.CompanionSources
            .AsNoTracking()
            .Where(s => s.SourceKey == sourceKey)
            .ToListAsync(ct);

        if (rows.Count == 0) return null;

        var now = DateTimeOffset.UtcNow;

        // Resolve supersede links so the view reads "superseded by
        // rulebook:writing:medicine:v2" rather than a GUID nobody can trace.
        var supersedeIds = rows
            .Where(r => r.SupersededBySourceId is not null)
            .Select(r => r.SupersededBySourceId!.Value)
            .Distinct()
            .ToList();

        var supersedeTargets = supersedeIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.CompanionSources
                .AsNoTracking()
                .Where(s => supersedeIds.Contains(s.Id))
                .ToDictionaryAsync(s => s.Id, s => s.SourceKey + "@" + s.Version, ct);

        // Oldest first: this list is a timeline, and the supersede chain only
        // reads correctly in the order the versions were created.
        var versions = rows
            .OrderBy(r => r.CreatedAt)
            .Select(r => new CompanionSourceVersionEntry(
                r.Id,
                r.Version,
                r.State.ToString(),
                r.AuthorityClass.ToString(),
                r.EffectiveFrom,
                r.EffectiveTo,
                EffectiveNow(r, now),
                r.ApprovedByUserId,
                r.ApprovedAt,
                r.ApprovalReason,
                r.RetirementReason,
                r.VerifiedByUserId,
                r.VerifiedAt,
                r.SupersededBySourceId,
                r.SupersededBySourceId is { } sid ? supersedeTargets.GetValueOrDefault(sid) : null,
                r.CreatedAt,
                r.UpdatedAt))
            .ToList();

        // Every governance act ever recorded against this source key, newest
        // first. Approve and retire write these with ResourceType
        // "CompanionSource"; the reason text travels in Details verbatim.
        var take = Math.Clamp(limit, 1, 200);
        var events = await db.AuditEvents
            .AsNoTracking()
            .Where(e => e.ResourceType == "CompanionSource" && e.ResourceId == sourceKey)
            .OrderByDescending(e => e.OccurredAt)
            .Take(take)
            .Select(e => new CompanionSourceAuditEvent(
                e.OccurredAt,
                e.Action,
                e.ActorId,
                e.ActorName,
                e.Details ?? string.Empty))
            .ToListAsync(ct);

        return new CompanionSourceHistory(sourceKey, versions, events, HistoryNote);
    }

    /// <summary>
    /// The same rule the corpus status endpoint applies: a version answers a
    /// learner only when it is approved, not superseded, and inside its
    /// effective window right now.
    /// </summary>
    private static bool EffectiveNow(CompanionSource s, DateTimeOffset now) =>
        s.State == CompanionSourceState.Approved
        && s.SupersededBySourceId == null
        && (s.EffectiveFrom == null || s.EffectiveFrom <= now)
        && (s.EffectiveTo == null || s.EffectiveTo >= now);

    private const string HistoryNote =
        "Effective windows and reasons are the current projection of each version row — a later act " +
        "overwrites the earlier one, so this list alone is not the full trail. The audit events are the " +
        "complete who/what/when record of every act taken against this source key. An open-ended window " +
        "(no end date) means the version stays effective until it is superseded or retired.";

    /// <summary>
    /// Deliberate exclusions. Each is a decision, not an omission.
    /// </summary>
    private static readonly IReadOnlyList<CompanionNotIngestedEntry> NotIngested =
    [
        new("Course video library",
            "Owner decision: video, its transcripts and timestamp deep links are out of scope for this phase. " +
            "Live-class transcripts are already chunked and embedded in their own table, but into no CompanionSource — " +
            "so they carry no authority class and no entitlement prefilter, and are deliberately left alone rather " +
            "than wired in without one."),

        new("Watermarked Speaking role-play cards",
            "Copyright decision outstanding with the owner. Only the unwatermarked remainder is eligible for ingestion."),

        new("The Tutor Book",
            "External, manually delivered product. The companion says so rather than pretending to hold it."),

        new("The four Final Testing PDFs",
            "Manifest §5, top of the never-index list. Their prompts, PASS CHECKs, scorecards and expected results must " +
            "never be retrievable — if they are, every acceptance result is void rather than merely worse. " +
            "CompanionCorpusGuard enforces this at the corpus boundary for every indexer, and CompanionLeakDetector " +
            "re-checks it on the way out."),

        new("Reading and Listening authoring rulebooks",
            "rulebooks/{reading,listening}/{profession}/ are instructions to content authors (\"the publish gate rejects " +
            "any other shape\"), not learner methodology. The candidate-facing rules are indexed from the _exam-mode " +
            "books instead."),

        new("Remediation rulebooks",
            "Self-declared \"V0 stub for the AI-personalisation feature flag\" — placeholder content."),

        new("Audio materials in the materials library",
            "Would need speech recognition, which is out of scope with video. Counted at index time so the number is real."),

        new("Another learner's profile, memory or attempts",
            "Manifest §5. Candidate evidence is per-learner and is never placed in a shared corpus; it reaches a turn " +
            "only through that learner's own resolved context."),

        new("Raw identifiable patient information",
            "Manifest §5. Never ingested, never stored as a note, and not repeated back if a learner pastes it."),
    ];

    private async Task<List<CompanionSource>> FindAsync(string sourceKey, string? version, CancellationToken ct)
    {
        var query = db.CompanionSources.Where(s => s.SourceKey == sourceKey);
        if (!string.IsNullOrWhiteSpace(version)) query = query.Where(s => s.Version == version);
        return await query.ToListAsync(ct);
    }

    /// <summary>
    /// The set of source ids a release contains. The authoritative source is the
    /// immutable <see cref="CompanionKnowledgeRelease.MemberSourceIdsJson"/>
    /// snapshot; chunk stamps are a best-effort fallback for releases published
    /// before that column existed (see migration 20270123090000 for why they
    /// cannot be backfilled). An empty result from the fallback — and only from
    /// the fallback — means UNKNOWN, which callers must treat conservatively
    /// rather than as "the release contained nothing".
    /// </summary>
    private async Task<List<Guid>> ResolveMembershipAsync(
        Guid releaseId, string? memberSourceIdsJson, CancellationToken ct)
    {
        if (memberSourceIdsJson is not null)
        {
            try
            {
                return JsonSerializer.Deserialize<List<Guid>>(memberSourceIdsJson) ?? [];
            }
            catch (JsonException)
            {
                // Unreachable unless the row was hand-edited outside governance;
                // fall through to the stamp fallback rather than failing the
                // rollback on a data-repair case.
            }
        }

        return await db.CompanionChunks
            .Where(c => c.ReleaseId == releaseId)
            .Select(c => c.SourceId)
            .Distinct()
            .ToListAsync(ct);
    }

    /// <summary>
    /// Checksum over the live source versions, so two environments can be
    /// compared, and a release can be shown to contain what it claims.
    /// </summary>
    private async Task<string> BuildChecksumAsync(CancellationToken ct)
    {
        var parts = await db.CompanionSources
            .AsNoTracking()
            .Where(s => s.State == CompanionSourceState.Approved && s.SupersededBySourceId == null)
            .OrderBy(s => s.SourceKey)
            .Select(s => s.SourceKey + "@" + s.Version)
            .ToListAsync(ct);

        return CompanionIndexWriter.Sha256(string.Join("|", parts))[..32].ToLowerInvariant();
    }

    private static CompanionReleaseSummary ToSummary(CompanionKnowledgeRelease r) =>
        new(r.Id, r.ReleaseVersion, r.Status, r.SourceCount, r.ChunkCount,
            r.ApprovedByUserId, r.PublishedAt, r.RollbackTargetReleaseId, r.Changelog);
}

public sealed record CompanionAssetEntry(
    string SourceKey,
    string SourceType,
    string Title,
    string Authority,
    string State,
    string Version,
    string? ProfessionId,
    string? SubtestCode,
    string? RequiredEntitlementScope,
    string? PackageScope,
    bool IsProprietary,
    string? ApprovedByUserId,
    DateTimeOffset? ApprovedAt,
    string? ApprovalReason,
    string? RetirementReason,
    string? VerifiedByUserId,
    DateTimeOffset? VerifiedAt,
    string? SourceUrl,
    string? StorageLocator,
    bool Superseded,
    DateTimeOffset? EffectiveFrom = null,
    DateTimeOffset? EffectiveTo = null,
    bool EffectiveNow = false);

/// <summary>
/// F-028 — one version row of a source, projected for the effective-dated
/// override audit view. The two reason fields describe the state the row is in
/// <b>now</b>; earlier acts survive only on the audit events.
/// </summary>
public sealed record CompanionSourceVersionEntry(
    Guid Id,
    string Version,
    string State,
    string Authority,
    DateTimeOffset? EffectiveFrom,
    DateTimeOffset? EffectiveTo,
    bool EffectiveNow,
    string? ApprovedByUserId,
    DateTimeOffset? ApprovedAt,
    string? ApprovalReason,
    string? RetirementReason,
    string? VerifiedByUserId,
    DateTimeOffset? VerifiedAt,
    Guid? SupersededBySourceId,
    string? SupersededBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>One governance act recorded against a source key (approve, retire).</summary>
public sealed record CompanionSourceAuditEvent(
    DateTimeOffset OccurredAt,
    string Action,
    string ActorId,
    string ActorName,
    string Details);

/// <summary>
/// F-028 — the effective-dated override audit view: the current projection of
/// every version plus the complete act trail, so "who overrode this, when, and
/// why" is answerable for any window.
/// </summary>
public sealed record CompanionSourceHistory(
    string SourceKey,
    IReadOnlyList<CompanionSourceVersionEntry> Versions,
    IReadOnlyList<CompanionSourceAuditEvent> Events,
    string Note);

public sealed record CompanionNotIngestedEntry(string Asset, string Reason);

public sealed record CompanionAssetRegister(
    IReadOnlyList<CompanionAssetEntry> Ingested,
    IReadOnlyList<CompanionNotIngestedEntry> NotIngested);

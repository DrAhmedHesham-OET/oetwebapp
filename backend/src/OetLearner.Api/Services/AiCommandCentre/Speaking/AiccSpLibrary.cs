using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Speaking;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Speaking;

// Speaking Library release (engineering handoff, 19 Dec 2026). ONE release list and ONE publish flow over every reviewed Speaking scenario in
// the Factory, reconciled by stable asset id and exact version id instead of the rows a bulk upload batch happens to show. It reuses the
// existing approval, staging, card preparation and publication gates: nothing here regenerates content or re-runs a paid check that is
// already recorded. A card is released to the candidate Speaking practice library only (the "speaking_card" target), never into a mock set.

/// <summary>One card the admin chooses for a preview or a release: a stable asset id and (when given) the exact version id.</summary>
public sealed record AiccSpLibrarySelection(string AssetId, string? VersionId = null);

/// <summary>Why a card cannot be released now, in plain words, and the one next action that clears it.</summary>
public sealed record AiccSpLibraryBlocker(string Code, string Message, string NextAction);

public sealed record AiccSpFindingsSummary(int Critical, int High, int Medium, int Low);

/// <summary>One Library card as the release list, preview and publish result show it. It carries identifiers, statuses, counts and the exact
/// blocker/next action; never hidden facts, a persona or a role-player script.</summary>
public sealed record AiccSpLibraryItem(
    string AssetId, string Title, string Profession, string ProfessionSlug, string CardType, string Difficulty, string Category,
    string VersionId, int VersionNumber, string VersionStatus, string ContentHash, bool HashVerified, bool IsCurrentVersion,
    bool IsPublished, string? PublishedVersionId, string Channel, IReadOnlyList<string> MockSignals,
    string Stage, bool Eligible, IReadOnlyList<AiccSpLibraryBlocker> Blockers, string? NextAction, IReadOnlyList<string> Warnings,
    string? LinkedCardId, string? LinkedCardStatus, string? LinkedCardCategory, string? LinkedCardProfessionId,
    string? CardTestStatus, bool TextTestPassed, bool DialogueTestRequired, IReadOnlyList<string> DialogueTestReasons,
    bool ReviewCurrent, string? ReviewStatus, string? ReviewResult, bool ReviewDegraded, AiccSpFindingsSummary OpenFindings,
    string ValidationState, bool AudioCovered, int AudioHave, int AudioNeeded, string AudioRoute, string? AudioBlocker,
    bool ExposureOk, bool LicenceOk, string? LicenceReason, decimal SpentUsd, DateTimeOffset UpdatedAt, DateTimeOffset AssetCreatedAt = default);

public sealed record AiccSpLibraryCount(string Profession, string Category, int Total, int Eligible, int Held, int Published);

public sealed record AiccSpLibraryPreview(
    DateTimeOffset GeneratedAt, string Route, bool AudioRequired, int NeededPerProfession,
    IReadOnlyList<AiccSpLibraryItem> Items, IReadOnlyList<AiccSpLibraryCount> Counts,
    int Total, int Eligible, int Held, int Published, int ExcludedMock, int ExcludedLegacy, string Note);

public sealed record AiccSpLibraryPublishItem(
    string AssetId, string VersionId, string Title, string Profession, string Category, bool Ok, bool AlreadyPublished,
    string Status, string? CardId, string Message, IReadOnlyList<AiccSpLibraryBlocker> Blockers);

public sealed record AiccSpLibraryPublishResult(
    IReadOnlyList<AiccSpLibraryPublishItem> Results, int Published, int AlreadyPublished, int Held, int Failed,
    AiccSpLibraryPreview Inventory, string? Message);

public interface IAiccSpLibraryService
{
    /// <summary>Every Speaking scenario in the Factory reconciled by asset id and current version: the Library list with exact blockers,
    /// next actions, profession/category counts and recorded audio coverage. Read only. Mock cards are listed as excluded and never released.</summary>
    Task<AiccSpLibraryPreview> InventoryAsync(bool includeExcluded, CancellationToken ct);

    /// <summary>Exact preview of the chosen cards before a person confirms: titles, versions, profession, existing card category, eligibility,
    /// blockers, next action and warnings. Read only.</summary>
    Task<AiccSpLibraryPreview> PreviewAsync(IReadOnlyList<AiccSpLibrarySelection> items, CancellationToken ct);

    /// <summary>Publishes the eligible chosen cards to the candidate practice library only. Clean approvals, staging and publication reuse the
    /// existing gates and are recorded per card. Held cards and failures never stop the others; a repeat attempt is a no-op, never a duplicate.</summary>
    Task<AiccSpLibraryPublishResult> PublishAsync(IReadOnlyList<AiccSpLibrarySelection> items, bool confirmed, AiccActor actor, CancellationToken ct);

    /// <summary>The per-card audit trail (newest first) of one version: action, actor name, time and reason. Never a hidden fact or a secret.</summary>
    Task<IReadOnlyList<AiccSpLibraryAuditRow>> HistoryAsync(string versionId, CancellationToken ct);
}

public sealed record AiccSpLibraryAuditRow(long Seq, string Action, string? ActorName, DateTimeOffset OccurredAt, string? Reason, string? Summary);

/// <summary>The ONE rule for the optional dialogue ("Test this card" text) test: a routine reviewed card never needs it; a review or validator
/// finding that flags a disclosure or behaviour risk on this exact version does. Pure so the self-check and the publish gate share it.</summary>
public static class AiccSpTestingPolicy
{
    public sealed record FindingFlag(string Severity, string Category, string Anchor, string Explanation);

    /// <summary>A finding demands the dialogue ("Test this card" text) test only when it reports a real disclosure or behaviour risk:
    /// a hidden-fact leak of any severity (category <c>hidden_fact_leak</c>), a behaviour rule violation on Exam Mode, or a critical/high
    /// inconsistency about a hidden fact's disclosure rule or the opening line. Wording, length, ambiguity, low prompt-note or style
    /// comments are routine and never require it (owner handoff, 19 Dec 2026).</summary>
    private static bool IsDisclosureOrBehaviourRisk(string severity, string category, string anchor)
    {
        var sev = severity.Trim().ToLowerInvariant();
        var cat = category.Trim().ToLowerInvariant();
        var where = anchor.Trim().Trim('[', ']').ToLowerInvariant();
        if (cat == AiccFindingCategories.HiddenFactLeak) return true;
        if (cat == "rule_violation" && (where.Contains("behaviour.exammode", StringComparison.Ordinal) || where.Contains("behavior.exammode", StringComparison.Ordinal)))
            return true;
        if ((sev is AiccSeverities.Critical or AiccSeverities.High) && cat == "inconsistency"
            && (where.Contains("hiddenfacts", StringComparison.Ordinal) && where.Contains(".disclosure", StringComparison.Ordinal)
                || where.Contains("persona.openingline", StringComparison.Ordinal)
                || where.Contains("behaviour.exammode", StringComparison.Ordinal)
                || where.Contains("behavior.exammode", StringComparison.Ordinal)))
            return true;
        return false;
    }

    public static IReadOnlyList<string> DialogueTestRequired(IEnumerable<FindingFlag> flags)
    {
        var reasons = new List<string>();
        foreach (var f in flags)
        {
            if (string.IsNullOrWhiteSpace(f.Category) && string.IsNullOrWhiteSpace(f.Anchor)) continue;
            if (!IsDisclosureOrBehaviourRisk(f.Severity, f.Category, f.Anchor)) continue;
            var where = string.IsNullOrWhiteSpace(f.Anchor) ? "" : $" at {f.Anchor}";
            var line = $"{f.Severity} {f.Category}{where}: {Clip(f.Explanation, 200)}".Trim();
            if (!reasons.Contains(line, StringComparer.Ordinal)) reasons.Add(line);
        }

        return reasons;
    }

    /// <summary>True when any stored open finding is a blocking finding: critical or high, or a hidden-fact leak of any severity.</summary>
    public static bool IsBlockingFinding(string severity, string category)
        => severity is AiccSeverities.Critical or AiccSeverities.High
           || string.Equals(category, AiccFindingCategories.HiddenFactLeak, StringComparison.Ordinal);

    private static string Clip(string? value, int max)
    {
        var text = (value ?? "").Trim();
        return text.Length <= max ? text : text[..max] + "...";
    }
}

public sealed class AiccSpLibraryService(
    LearnerDbContext db,
    IAiccAssetService assets,
    IAiccSpPublishService speakingPublish,
    IOptions<LiveVoiceOptions> liveVoice,
    IAiccTransaction tx,
    IAiccAuditService audit) : IAiccSpLibraryService
{
    private const string ValidatorsProfile = "validators";

    public async Task<AiccSpLibraryPreview> InventoryAsync(bool includeExcluded, CancellationToken ct)
    {
        var rows = await LoadInventoryRowsAsync(ct);
        return await BuildPreviewAsync(rows, includeExcluded, ct);
    }

    public async Task<AiccSpLibraryPreview> PreviewAsync(IReadOnlyList<AiccSpLibrarySelection> items, CancellationToken ct)
    {
        var rows = await ResolveSelectionsAsync(items ?? Array.Empty<AiccSpLibrarySelection>(), ct);
        return await BuildPreviewAsync(rows, includeExcluded: true, ct);
    }

    public async Task<IReadOnlyList<AiccSpLibraryAuditRow>> HistoryAsync(string versionId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(versionId)) throw ApiException.Validation("aicc_sp_version_required", "A version id is required.");
        var version = await db.AiccAssetVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == versionId, ct)
                      ?? throw ApiException.NotFound("aicc_version_not_found", "That version does not exist.");
        var rows = await db.AiccAuditEntries.AsNoTracking()
            .Where(a => (a.EntityKind == "asset_version" && a.EntityId == versionId)
                        || (a.EntityKind == "asset" && a.EntityId == version.AssetId))
            .OrderByDescending(a => a.Seq).Take(50).ToListAsync(ct);
        return rows.Select(a => new AiccSpLibraryAuditRow(a.Seq, a.Action, a.ActorName, a.OccurredAt, a.Reason,
            a.Action is "version.status_changed" or "speaking.library_published" or "version.approved" or "version.override_approved"
                ? Clip(a.AfterJson, 300) : null)).ToList();
    }

    // Inventory and evaluation

    private async Task<List<(AiccAsset Asset, AiccAssetVersion Version)>> LoadInventoryRowsAsync(CancellationToken ct)
    {
        var assets = await db.AiccAssets.AsNoTracking()
            .Where(a => a.Skill == AiccSkills.Speaking && a.AssetType == AiccSp.AssetType)
            .OrderBy(a => a.Title).ToListAsync(ct);
        var ids = assets.Select(a => a.Id).ToList();
        var versions = await db.AiccAssetVersions.AsNoTracking()
            .Where(v => ids.Contains(v.AssetId)).OrderByDescending(v => v.VersionNumber).ToListAsync(ct);
        var byAsset = versions.GroupBy(v => v.AssetId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var rows = new List<(AiccAsset, AiccAssetVersion)>();
        foreach (var asset in assets)
        {
            if (!byAsset.TryGetValue(asset.Id, out var own) || own.Count == 0) continue;
            var version = own.FirstOrDefault(v => v.Id == asset.CurrentVersionId) ?? own[0];
            rows.Add((asset, version));
        }

        return rows;
    }

    private async Task<List<(AiccAsset Asset, AiccAssetVersion Version)>> ResolveSelectionsAsync(IReadOnlyList<AiccSpLibrarySelection> items, CancellationToken ct)
    {
        var clean = items.Where(i => i is not null && !string.IsNullOrWhiteSpace(i.AssetId))
            .Select(i => (AssetId: i.AssetId.Trim(), VersionId: string.IsNullOrWhiteSpace(i.VersionId) ? null : i.VersionId!.Trim()))
            .Distinct().ToList();
        if (clean.Count == 0) return [];
        var assetIds = clean.Select(i => i.AssetId).Distinct().ToList();
        var assetRows = await db.AiccAssets.AsNoTracking().Where(a => assetIds.Contains(a.Id)).ToListAsync(ct);
        var assetsById = assetRows.ToDictionary(a => a.Id, StringComparer.Ordinal);
        var versionIds = clean.Where(i => i.VersionId is not null).Select(i => i.VersionId!).Distinct().ToList();
        var versions = await db.AiccAssetVersions.AsNoTracking()
            .Where(v => versionIds.Contains(v.Id) || assetIds.Contains(v.AssetId)).OrderByDescending(v => v.VersionNumber).ToListAsync(ct);
        var result = new List<(AiccAsset, AiccAssetVersion)>();
        foreach (var (assetId, versionId) in clean)
        {
            if (!assetsById.TryGetValue(assetId, out var asset)) { result.Add((MissingAsset(assetId), MissingVersion(assetId, versionId))); continue; }
            if (asset.Skill != AiccSkills.Speaking || asset.AssetType != AiccSp.AssetType)
            {
                result.Add((asset, MissingVersion(asset.Id, versionId, "not_speaking_scenario")));
                continue;
            }

            var own = versions.Where(v => v.AssetId == assetId).ToList();
            var version = versionId is not null ? own.FirstOrDefault(v => v.Id == versionId) : (own.FirstOrDefault(v => v.Id == asset.CurrentVersionId) ?? own.FirstOrDefault());
            result.Add((asset, version ?? MissingVersion(asset.Id, versionId, versionId ?? asset.CurrentVersionId ?? "none")));
        }

        return result;
    }

    private static AiccAsset MissingAsset(string id) => new()
    {
        Id = id, Skill = AiccSkills.Speaking, AssetType = AiccSp.AssetType, Title = $"(missing asset {id})", IsArchived = false,
        CreatedBy = "system", CreatedAt = DateTimeOffset.MinValue, UpdatedAt = DateTimeOffset.MinValue,
    };

    private static AiccAssetVersion MissingVersion(string assetId, string? versionId, string? code = null) => new()
    {
        Id = versionId ?? "missing", AssetId = assetId, VersionNumber = 0, Status = code ?? "missing", ContentJson = "{}",
        ContentHash = AiccHash.Sha256Hex(""), Author = "system", CreatedAt = DateTimeOffset.MinValue, UpdatedAt = DateTimeOffset.MinValue,
    };

    private sealed record EvalContext(
        Dictionary<string, List<AiccFinding>> Findings,
        Dictionary<string, AiccReviewRun> LatestReviews,
        Dictionary<string, AiccReviewRun> LatestChecks,
        Dictionary<string, List<AiccApproval>> Approvals,
        Dictionary<string, AiccSpCardLink> Links,
        Dictionary<string, RolePlayCard> Cards,
        Dictionary<string, string> TextTestStatus,
        HashSet<string> TextTestPassed,
        Dictionary<string, DateTimeOffset> LatestLiveStatusAt,
        Dictionary<string, bool> LatestLivePassed,
        HashSet<string> MockContentIds,
        Dictionary<string, int> CoverageByProfession,
        Dictionary<string, decimal> Spent,
        string Route, bool AudioRequired, int Needed, bool ExposureOk, string ExposureProblem,
        DateTimeOffset LibrarySinceUtc, IReadOnlySet<string> ExcludedLibraryProfessions);

    private async Task<AiccSpLibraryPreview> BuildPreviewAsync(List<(AiccAsset Asset, AiccAssetVersion Version)> rows, bool includeExcluded, CancellationToken ct)
    {
        var versionIds = rows.Select(r => r.Version.Id).Distinct().ToList();
        var assetIds = rows.Select(r => r.Asset.Id).Distinct().ToList();

        var findings = (await db.AiccFindings.AsNoTracking()
                .Where(f => versionIds.Contains(f.AssetVersionId) && f.Status == AiccFindingStatuses.Open)
                .Select(f => new { f.Id, f.ReviewRunId, f.AssetVersionId, f.Severity, f.Category, f.LocationSpan, f.Explanation })
                .ToListAsync(ct))
            .GroupBy(f => f.AssetVersionId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(f => new AiccFinding
            {
                Id = f.Id, ReviewRunId = f.ReviewRunId, AssetVersionId = f.AssetVersionId, Severity = f.Severity,
                Category = f.Category, LocationSpan = f.LocationSpan, Explanation = f.Explanation, Status = AiccFindingStatuses.Open,
            }).ToList(), StringComparer.Ordinal);

        var runs = await db.AiccReviewRuns.AsNoTracking()
            .Where(r => versionIds.Contains(r.AssetVersionId))
            .OrderByDescending(r => r.StartedAt).ToListAsync(ct);
        var latestReviews = runs.Where(r => r.Profile != ValidatorsProfile).GroupBy(r => r.AssetVersionId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var latestChecks = runs.Where(r => r.Profile == ValidatorsProfile).GroupBy(r => r.AssetVersionId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        var approvals = (await db.AiccApprovals.AsNoTracking().Where(p => versionIds.Contains(p.AssetVersionId)).OrderBy(p => p.CreatedAt).ToListAsync(ct))
            .GroupBy(p => p.AssetVersionId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        var linkDocs = await db.AiccDocuments.AsNoTracking()
            .Where(d => d.Kind == AiccSp.DocCardLink && d.RefId != null && versionIds.Contains(d.RefId)).ToListAsync(ct);
        var links = new Dictionary<string, AiccSpCardLink>(StringComparer.Ordinal);
        foreach (var doc in linkDocs)
        {
            try { links[doc.RefId!] = AiccSpLinks.Read(doc); }
            catch (Exception ex) when (ex is ApiException or JsonException) { /* an unreadable link never makes a card publishable */ }
        }

        var cardIds = links.Values.Select(l => l.CardId).Distinct().ToList();
        var cards = await db.RolePlayCards.AsNoTracking().Where(c => cardIds.Contains(c.Id)).ToListAsync(ct);
        var cardsById = cards.ToDictionary(c => c.Id, StringComparer.Ordinal);

        var testDocs = await db.AiccDocuments.AsNoTracking()
            .Where(d => d.Kind == AiccSp.DocCardTest && d.RefId != null && versionIds.Contains(d.RefId)).OrderByDescending(d => d.CreatedAt).ToListAsync(ct);
        var textStatus = new Dictionary<string, string>(StringComparer.Ordinal);
        var textPassed = new HashSet<string>(StringComparer.Ordinal);
        var versionHash = rows.GroupBy(r => r.Version.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Version.ContentHash, StringComparer.Ordinal);
        foreach (var group in testDocs.GroupBy(d => d.RefId!, StringComparer.Ordinal))
        {
            var first = group.First();
            textStatus[group.Key] = first.Status ?? "unknown";
            foreach (var d in group.Where(d => d.Status == AiccSp.StatusPassed))
            {
                try
                {
                    var body = JsonSerializer.Deserialize<AiccSpCardTestBody>(d.BodyJson, JsonSupport.Options);
                    if (body is not null && body.Passed && string.Equals(body.ContentHash, versionHash.GetValueOrDefault(group.Key), StringComparison.Ordinal))
                    {
                        textPassed.Add(group.Key);
                        break;
                    }
                }
                catch (JsonException) { /* an unreadable test never counts as a pass */ }
            }
        }

        var liveDocs = await db.AiccDocuments.AsNoTracking()
            .Where(d => d.Kind == AiccSpLive.DocKind && (d.Status == AiccSp.StatusPassed || d.Status == AiccSp.StatusFailed))
            .OrderByDescending(d => d.CreatedAt).Take(5000).ToListAsync(ct);
        var liveBodies = new List<AiccSpLiveTestBody?>();
        var latestLiveStatusAt = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        var latestLivePassed = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var doc in liveDocs)
        {
            try
            {
                var body = JsonSerializer.Deserialize<AiccSpLiveTestBody>(doc.BodyJson, JsonSupport.Options);
                if (body is null) { liveBodies.Add(null); continue; }
                liveBodies.Add(body);
                if (doc.RefId is null) continue;
                var at = body.FinishedAt ?? doc.CreatedAt;
                if (!latestLiveStatusAt.TryGetValue(doc.RefId, out var seen) || at > seen)
                {
                    latestLiveStatusAt[doc.RefId] = at;
                    latestLivePassed[doc.RefId] = doc.Status == AiccSp.StatusPassed;
                }
            }
            catch (JsonException) { liveBodies.Add(null); }
        }

        var route = AiccSpLive.RouteSignature(liveVoice.Value);
        var needed = Tunables.AiccSpLiveCardsPerProfession.Value;
        var coverageCache = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var profession in rows.Select(r => r.Asset.Profession ?? "").Concat(rows.Select(r => AiccSpParser.Parse(r.Version.ContentJson).Scenario?.Profession ?? ""))
                     .Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            coverageCache[profession] = AiccSpLive.PassingCards(liveBodies, profession, route).Count;
        }

        var mockContentIds = new HashSet<string>(StringComparer.Ordinal);
        var mockSets = await db.SpeakingMockSets.AsNoTracking().Select(m => new { m.RolePlay1ContentId, m.RolePlay2ContentId }).ToListAsync(ct);
        foreach (var m in mockSets)
        {
            if (!string.IsNullOrWhiteSpace(m.RolePlay1ContentId)) mockContentIds.Add(m.RolePlay1ContentId);
            if (!string.IsNullOrWhiteSpace(m.RolePlay2ContentId)) mockContentIds.Add(m.RolePlay2ContentId);
        }

        var runIds = runs.Select(r => r.Id).ToList();
        var spentRows = await db.AiccLedgerEntries.AsNoTracking()
            .Where(l => (l.AssetVersionId != null && versionIds.Contains(l.AssetVersionId)) || (l.ReviewRunId != null && runIds.Contains(l.ReviewRunId)))
            .Select(l => new { l.AssetVersionId, l.ReviewRunId, l.ActualChargeUsd, l.EstimatedCostUsd }).ToListAsync(ct);
        var spent = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var r in rows)
        {
            var ownRunIds = runs.Where(x => x.AssetVersionId == r.Version.Id).Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
            var sum = spentRows.Where(l => l.AssetVersionId == r.Version.Id || (l.ReviewRunId != null && ownRunIds.Contains(l.ReviewRunId)))
                .Sum(l => l.ActualChargeUsd ?? l.EstimatedCostUsd);
            spent[r.Version.Id] = sum;
        }

        var exposure = AiccSpExposureCheck.Run();
        var exposureProblem = exposure.AllPass ? "" : string.Join(" | ", exposure.Rows.Where(x => !x.Pass).Select(x => x.Surface + ": " + x.Note).Take(3));

        var sinceUtc = AiccSpLibraryPolicy.LibraryScopeSince();
        var excludedProfessions = AiccSpLibraryPolicy.ExcludedProfessions();
        var context = new EvalContext(findings, latestReviews, latestChecks, approvals, links, cardsById, textStatus, textPassed,
            latestLiveStatusAt, latestLivePassed, mockContentIds, coverageCache, spent, route, Tunables.AiccSpLiveTestRequired.Value, needed,
            exposure.AllPass, exposureProblem, sinceUtc, excludedProfessions);

        var evaluated = new List<AiccSpLibraryItem>();
        foreach (var (asset, version) in rows)
            evaluated.Add(await EvaluateAsync(asset, version, context, ct));

        var mockCount = evaluated.Count(x => x.Channel == AiccSpLibraryPolicy.Mock);
        var legacyCount = evaluated.Count(x => x.Channel == AiccSpLibraryPolicy.Legacy);
        var shown = includeExcluded ? evaluated : evaluated.Where(x => x.Channel == AiccSpLibraryPolicy.Library).ToList();
        var counts = shown
            .Where(x => x.Channel == AiccSpLibraryPolicy.Library)
            .GroupBy(x => (x.Profession, x.Category))
            .Select(g => new AiccSpLibraryCount(g.Key.Profession, g.Key.Category, g.Count(), g.Count(x => x.Eligible),
                g.Count(x => !x.Eligible && x.Stage != "published"), g.Count(x => x.Stage == "published")))
            .OrderBy(c => c.Profession, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.Category, StringComparer.OrdinalIgnoreCase).ToList();
        var library = shown.Where(x => x.Channel == AiccSpLibraryPolicy.Library).ToList();
        return new AiccSpLibraryPreview(
            DateTimeOffset.UtcNow, route, context.AudioRequired, needed, shown, counts, library.Count,
            library.Count(x => x.Eligible), library.Count(x => !x.Eligible && x.Stage != "published"),
            library.Count(x => x.Stage == "published"), mockCount, legacyCount,
            "Preview and exact blockers from the Factory's own records: no content is regenerated, no paid check is re-run and only eligible cards are released. "
            + "A released card goes to the candidate Speaking practice library only (the speaking_card target); it is never placed in a mock set.");
    }

    private async Task<AiccSpLibraryItem> EvaluateAsync(AiccAsset asset, AiccAssetVersion version, EvalContext ctx, CancellationToken ct)
    {
        var blockers = new List<AiccSpLibraryBlocker>();
        var warnings = new List<string>();
        void Block(string code, string message, string next) => blockers.Add(new AiccSpLibraryBlocker(code, message, next));

        var parsed = AiccSpParser.Parse(version.ContentJson);
        var scenario = parsed.Scenario;
        var profession = string.IsNullOrWhiteSpace(asset.Profession) ? scenario?.Profession ?? "" : asset.Profession!;
        var professionSlug = AiccSpPlatformMapper.ProfessionSlug(profession);
        var hashOk = AiccHash.Sha256Hex(version.ContentJson) == version.ContentHash;
        var isCurrent = asset.CurrentVersionId == version.Id;
        var link = ctx.Links.GetValueOrDefault(version.Id);
        var card = link is null ? null : ctx.Cards.GetValueOrDefault(link.CardId);
        var cardTitle = asset.Title;
        var cardCategory = string.IsNullOrWhiteSpace(card?.PrimaryCategory) ? null : card!.PrimaryCategory;
        var cardType = scenario?.CardType ?? "";
        var difficulty = scenario?.Difficulty ?? "";
        var contentItemId = card?.ContentItemId ?? link?.ContentItemId ?? "";

        // The existing platform card category when a card was already prepared; otherwise the category the platform mapper and classifier will set.
        string category;
        if (!string.IsNullOrWhiteSpace(cardCategory)) category = cardCategory!;
        else if (scenario is not null)
        {
            try
            {
                var mapped = AiccSpPlatformMapper.Map(scenario, asset.Profession);
                category = !string.IsNullOrWhiteSpace(mapped.Card.PrimaryCategory)
                    ? AdminService.NormalisePrimaryCategory(mapped.Card.PrimaryCategory)
                    : SpeakingCardClassifier.Classify(new SpeakingCardClassifiable(
                        mapped.Card.ScenarioTitle, mapped.Card.Setting, mapped.Card.Background, mapped.Card.Tasks, mapped.Card.ClinicalTopic,
                        mapped.Card.PatientEmotion, mapped.Card.PatientName, mapped.Card.CandidateRole, mapped.Card.InterlocutorRole,
                        mapped.Card.CommunicationGoal)).Primary;
            }
            catch (ApiException ex)
            {
                category = "Other Cards";
                warnings.Add("The card category could not be derived: " + Clip(ex.Message, 160));
            }
        }
        else category = "Other Cards";

        // Mock / Library classification (the release is for candidate practice Library cards only). The 100-card Library import set
        // is the Library channel; older pre-import Factory assets and Medicine/Nursing are kept out as legacy; mock cards are never released.
        var signals = new List<string>();
        if (MockTitle(asset.Title)) signals.Add("title_mentions_mock");
        if (MockTitle(asset.Topic ?? "")) signals.Add("topic_mentions_mock");
        if (MockTitle(cardType)) signals.Add("card_type_mentions_mock");
        if (contentItemId.Length > 0 && ctx.MockContentIds.Contains(contentItemId)) signals.Add("linked_to_speaking_mock_set");
        var channel = signals.Count > 0
            ? AiccSpLibraryPolicy.Mock
            : AiccSpLibraryPolicy.InLibrarySource(profession, asset.CreatedAt, ctx.LibrarySinceUtc, ctx.ExcludedLibraryProfessions)
              && !asset.IsArchived && version.Status != AiccAssetStatuses.Archived
                ? AiccSpLibraryPolicy.Library
                : AiccSpLibraryPolicy.Legacy;

        var published = version.Status == AiccAssetStatuses.Published && asset.PublishedVersionId == version.Id;
        var isPublishedVersion = asset.PublishedVersionId == version.Id;
        if (version.Status == AiccAssetStatuses.Unpublished || (isPublishedVersion && version.Status != AiccAssetStatuses.Published))
            warnings.Add("This version was previously published and withdrawn; the asset rollback restores it.");

        if (asset.IsArchived) Block("asset_archived", "The asset is archived.", "Restore the asset before releasing it.");
        if (version.VersionNumber == 0) Block("selection_missing", "The selected asset or version does not exist in the Speaking Factory.", "Refresh the Library list and choose an existing card.");
        if (!isCurrent && version.VersionNumber > 0) Block("not_newest_version", $"Version {version.VersionNumber} is not the current version of this card.", "Preview and release the current version, or restore an older published version through the asset's rollback.");
        if (!hashOk) Block("content_hash_mismatch", "The version content no longer matches its recorded hash.", "Do not release this version; create a new version from a trusted copy and check it again.");
        if (channel == AiccSpLibraryPolicy.Mock)
            Block("mock_card_excluded", "This card is a Mock-bank card or is linked to a Speaking mock set, so it is kept out of the Library release.", "Release it through the mock bank / existing content pages, never through the Library release.");
        else if (channel == AiccSpLibraryPolicy.Legacy)
            Block("legacy_card_excluded", "This is an older Speaking Factory asset outside the Library source (created before the Library import set or in an excluded profession), so it is not part of the Library release.", "Keep it in the Speaking Factory; the Library release publishes the Library import set only.");

        // Deterministic automatic checks and content review evidence
        var validationState = ValidationState(version, ctx.LatestChecks.GetValueOrDefault(version.Id));
        if (validationState == "missing") Block("checks_not_run", "The free automatic checks have not been run on this version.", "Run the automatic checks on this version (no paid call).");
        else if (validationState == "stale") Block("checks_stale", "The recorded automatic checks are older than this version.", "Run the automatic checks again on this version.");
        else if (validationState == "pending") Block("checks_pending", "The automatic checks are still running.", "Wait for the automatic checks to finish, then refresh.");
        else if (validationState == "failed") Block("checks_blocked", "The automatic checks stopped this version: a blocking check failed.", "Correct the blocking checks in a new version and run the automatic checks again.");

        var deterministic = AiccSpChecks.Run(asset.Profession, version.ContentJson);
        var hardChecks = deterministic.Where(i => i.Severity is AiccSeverities.Critical or AiccSeverities.High).ToList();
        if (hardChecks.Count > 0 && blockers.All(b => b.Code != "checks_blocked"))
            Block("blocking_checks", $"Blocking check(s): {string.Join(" | ", hardChecks.Take(2).Select(i => Clip(i.Explanation, 180)))}", "Correct the blocking checks in a new version, validate and review it again.");

        var openFindings = ctx.Findings.GetValueOrDefault(version.Id) ?? new List<AiccFinding>();
        var summary = new AiccSpFindingsSummary(
            openFindings.Count(f => f.Severity == AiccSeverities.Critical), openFindings.Count(f => f.Severity == AiccSeverities.High),
            openFindings.Count(f => f.Severity == AiccSeverities.Medium), openFindings.Count(f => f.Severity == AiccSeverities.Low));
        var blockingFindings = openFindings.Where(f => AiccSpTestingPolicy.IsBlockingFinding(f.Severity, f.Category)).ToList();
        if (blockingFindings.Count > 0)
            Block("blocking_findings", $"{blockingFindings.Count} unresolved blocking finding(s): {string.Join(" | ", blockingFindings.Take(2).Select(f => Clip(f.Explanation, 180)))}",
                "Resolve the blocking findings in a new version, then validate and review it again.");

        var review = ctx.LatestReviews.GetValueOrDefault(version.Id);
        var reviewState = ReviewState(version, review);
        var approvals = ctx.Approvals.GetValueOrDefault(version.Id) ?? new List<AiccApproval>();
        var overridden = approvals.Any(a => a.Decision == "override");
        var approvedOrLater = AiccStateMachine.IsApprovedOrLater(version.Status);
        if (overridden && !published)
            Block("override_approval", "This version was approved through a Super Admin override, so it is not a clean review release.", "Correct the findings in a new version and let it pass the independent review cleanly; the Library release never uses an override.");
        else if (!approvedOrLater && version.VersionNumber > 0)
        {
            switch (reviewState)
            {
                case "missing":
                    Block("review_missing", "No independent content review has been run on this version.", "Start the standard independent review; existing successful checks are reused and nothing is regenerated.");
                    break;
                case "pending":
                    Block("review_pending", "The independent content review is queued or running.", "Wait for the review to finish, then refresh the Library list.");
                    break;
                case "failed":
                    Block("review_failed", string.IsNullOrWhiteSpace(review?.DegradedReason) ? "The last review stopped for a technical reason." : $"The last review stopped: {Clip(review!.DegradedReason, 220)}",
                        "Retry the review from the version workflow; answered reviewers are reused.");
                    break;
                case "degraded":
                    Block("review_degraded", "The latest review was degraded, so it cannot be a clean pass.", "Start the review again with the required reviewers/providers available.");
                    break;
                case "changes_needed":
                    var reasons = openFindings.Where(f => f.Severity != AiccSeverities.Low || f.Category == AiccFindingCategories.HiddenFactLeak)
                        .OrderByDescending(f => AiccAdjudicator.Rank(f.Severity)).Take(2).Select(f => Clip(f.Explanation, 180)).ToList();
                    Block("review_needs_changes", reasons.Count > 0 ? $"The review found problems: {string.Join(" | ", reasons)}" : "The review found problems that need changes.",
                        "Correct the findings in a new version, validate it and run the independent review again.");
                    break;
            }
        }

        if (asset.RequiresSecondApproval && !approvedOrLater && !published)
        {
            var signers = approvals.Where(a => a.Decision != "rejected").Select(a => a.Approver).Distinct().Count();
            if (signers < 2) Block("second_approval_required", $"This card needs two different Super Admin approvals; {signers} of 2 recorded.", "Have a second Super Admin approve this exact version, then release it.");
        }

        // Dialogue ("Test this card" text) test: optional for routine reviewed cards, required when a finding flags a disclosure or behaviour risk.
        var flags = openFindings.Select(f => new AiccSpTestingPolicy.FindingFlag(f.Severity, f.Category, f.LocationSpan, f.Explanation)).ToList();
        var flagged = AiccSpTestingPolicy.DialogueTestRequired(flags);
        var textPassed = ctx.TextTestPassed.Contains(version.Id);
        var dialogueRequired = flagged.Count > 0;
        if (dialogueRequired && !textPassed)
            Block("dialogue_test_required", $"The review/checks flagged a disclosure or behaviour risk on this version: {string.Join(" | ", flagged.Take(2).Select(Clip280))}",
                "Open Test this card and pass the dialogue test for this exact version, or correct the flagged wording in a new version; the test is optional for routine cards.");

        // Profession-level recorded audio coverage on the current live route (never a per-card microphone requirement).
        var coverageProfession = !string.IsNullOrWhiteSpace(asset.Profession) ? asset.Profession! : scenario?.Profession ?? "";
        var have = ctx.CoverageByProfession.TryGetValue(coverageProfession, out var exactHave)
            ? exactHave
            : ctx.CoverageByProfession.Where(kv => string.Equals(kv.Key, coverageProfession, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Value).FirstOrDefault();
        var audioRequired = ctx.AudioRequired;
        var audioBlocker = (string?)null;
        var audioCovered = true;
        if (audioRequired && version.VersionNumber > 0)
        {
            if (have < ctx.Needed)
            {
                audioCovered = false;
                audioBlocker = $"A Speaking scenario cannot be published until {ctx.Needed} different cards of the profession '{coverageProfession}' have each passed a live-route audio check on the current live voice route ({ctx.Route}); {have} so far (the setting 'Require real-audio evidence per profession' is on). Run 'Test this card live' on {ctx.Needed - have} more card(s) of this profession. Once {ctx.Needed} have passed, a live-route audio check is optional for every other card of the profession. This is route evidence recorded from the saved check, never a per-card human microphone test.";
                Block("audio_coverage", audioBlocker, $"Record a passing live-route audio check on {ctx.Needed - have} more card(s) of the {coverageProfession} profession on the current route ({ctx.Route}).");
            }
            if (ctx.LatestLivePassed.TryGetValue(version.Id, out var lastPassed) && !lastPassed)
            {
                audioCovered = false;
                var failedAt = ctx.LatestLiveStatusAt.GetValueOrDefault(version.Id);
                audioBlocker ??= "This card failed its latest live-route audio check.";
                Block("latest_audio_failed", $"This card failed its latest live-route audio check ({failedAt:yyyy-MM-dd HH:mm} UTC).", "Run 'Test this card live' again and pass, or release a corrected version.");
            }
        }

        // Candidate exposure (confidentiality) check and voice licence
        var exposureOk = ctx.ExposureOk;
        if (!exposureOk && version.VersionNumber > 0)
            Block("exposure_check_failed", "The candidate exposure check does not pass: " + Clip(ctx.ExposureProblem, 220), "Fix the learner exposure issue, then check again (Test this card tab).");

        var licenceOk = true;
        string? licenceReason = null;
        if (scenario is not null && scenario.VoicePresetId.Length > 0)
        {
            var permission = await AiccSpVoicePermissions.CheckAsync(db, scenario.VoicePresetId, ct);
            licenceOk = permission.Permitted;
            licenceReason = permission.Permitted ? null : permission.Reason;
            if (!permission.Permitted)
                Block("voice_licence", "The scenario's voice cannot be published: " + permission.Reason, "Assign a permitted voice preset or restore its approved licence/consent record.");
        }

        var mappingWarnings = new List<string>();
        if (scenario is not null)
        {
            try
            {
                var mapping = AiccSpPlatformMapper.Map(scenario, asset.Profession);
                mappingWarnings.AddRange(mapping.Warnings);
                if (mapping.Warnings.Count > 0)
                    Block("platform_mapping", "The scenario does not fit the platform card: " + string.Join(" ", mapping.Warnings), "Shorten or repair the overlong fields in a new version, then review it.");
            }
            catch (ApiException ex)
            {
                mappingWarnings.Add(ex.Message);
                Block("platform_mapping", "The scenario cannot be mapped to a platform card: " + ex.Message, "Fix the profession/card fields in a new version, then review it.");
            }
        }

        // Cross-profession guard: a platform card prepared earlier must belong to the asset's own profession.
        if (card is not null && !string.IsNullOrWhiteSpace(card.ProfessionId) && !string.Equals(card.ProfessionId, professionSlug, StringComparison.OrdinalIgnoreCase))
            Block("cross_profession_card", $"The linked platform card is for {card.ProfessionId}, but this asset is {professionSlug} ({profession}).",
                "Do not release this card; correct its profession or prepare a card from a version whose profession matches.");

        // Release already published versions as a safe no-op with no blockers shown (repeat attempts never duplicate anything).
        if (isPublishedVersion && !published)
            Block("version_withdrawn", "This version was published before and withdrawn.", "Restore it through the asset rollback, or create and review a new version.");
        var stage = "held";
        if (published)
        {
            stage = "published";
            blockers.Clear();
        }
        else if (blockers.Count == 0) stage = "eligible";

        var eligible = stage == "eligible";
        var next = blockers.Count > 0 ? blockers[0].NextAction : null;
        var linkedStatus = card?.Status.ToString().ToLowerInvariant();
        return new AiccSpLibraryItem(
            asset.Id, cardTitle, profession, professionSlug, cardType, difficulty, category, version.Id, version.VersionNumber, version.Status,
            version.ContentHash, hashOk, isCurrent, isPublishedVersion, asset.PublishedVersionId, channel, signals, stage, eligible, blockers, next, warnings,
            link?.CardId, linkedStatus, cardCategory, card?.ProfessionId, ctx.TextTestStatus.GetValueOrDefault(version.Id), textPassed, dialogueRequired, flagged,
            reviewState == "passed" && !overridden, reviewState, review?.Result, review?.Degraded ?? false, summary, validationState,
            audioCovered, have, ctx.Needed, ctx.Route, audioBlocker, exposureOk, licenceOk, licenceReason, ctx.Spent.GetValueOrDefault(version.Id), version.UpdatedAt, asset.CreatedAt);
    }

    private static string Clip280(string value) => Clip(value, 280);

    private static string ValidationState(AiccAssetVersion version, AiccReviewRun? check)
    {
        if (check is null) return "missing";
        if (check.Status != "completed") return "pending";
        if (check.StartedAt < version.CreatedAt) return "stale";
        if (check.Result == AiccAssetStatuses.Blocked) return "failed";
        return "ok";
    }

    private static string ReviewState(AiccAssetVersion version, AiccReviewRun? review)
    {
        if (review is null) return "missing";
        if (review.Status is "queued" or "running") return "pending";
        if (review.Status == "failed") return "failed";
        if (review.Degraded) return "degraded";
        if (review.StartedAt < version.CreatedAt) return "stale";
        return review.Result is AiccAssetStatuses.Pass or AiccAssetStatuses.PassWithMinorFindings ? "passed" : "changes_needed";
    }

    // Publication

    public async Task<AiccSpLibraryPublishResult> PublishAsync(IReadOnlyList<AiccSpLibrarySelection> items, bool confirmed, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can release a card to the Speaking Library.");
        if (!confirmed) throw ApiException.Validation("aicc_sp_library_confirm_required", "Preview the cards and tick the confirmation before publishing: nothing was changed.");
        var selections = (items ?? Array.Empty<AiccSpLibrarySelection>()).Where(i => i is not null && !string.IsNullOrWhiteSpace(i.AssetId))
            .Select(i => new AiccSpLibrarySelection(i.AssetId.Trim(), string.IsNullOrWhiteSpace(i.VersionId) ? null : i.VersionId!.Trim()))
            .Distinct().ToList();
        if (selections.Count == 0) throw ApiException.Validation("aicc_sp_library_select", "Choose at least one Library card first.");

        var results = new List<AiccSpLibraryPublishItem>();
        foreach (var selection in selections)
        {
            AiccSpLibraryPublishItem row;
            try
            {
                row = await tx.RunAsync(() => PublishOneAsync(selection, actor, ct), ct);
            }
            catch (ApiException ex)
            {
                row = new AiccSpLibraryPublishItem(selection.AssetId, selection.VersionId ?? "", "", "", "", false, false, "failed", null,
                    ex.Message, [new AiccSpLibraryBlocker(ex.ErrorCode ?? "aicc_sp_library_failed", ex.Message, "Nothing was changed for this card. Fix the blocker and try again.")]);
            }
            results.Add(row);
        }

        var inventory = await InventoryAsync(includeExcluded: false, ct);
        var published = results.Count(r => r.Ok && !r.AlreadyPublished);
        var already = results.Count(r => r.Ok && r.AlreadyPublished);
        var held = results.Count(r => !r.Ok && r.Blockers.Count > 0);
        var failed = results.Count(r => !r.Ok && r.Blockers.Count == 0);
        var message = $"{published} published, {already} already published (no duplicate), {held + failed} held.";
        return new AiccSpLibraryPublishResult(results, published, already, held, failed, inventory, message);
    }

    private async Task<AiccSpLibraryPublishItem> PublishOneAsync(AiccSpLibrarySelection selection, AiccActor actor, CancellationToken ct)
    {
        var preview = await PreviewAsync([selection], ct);
        var item = preview.Items.FirstOrDefault();
        if (item is null)
            return new AiccSpLibraryPublishItem(selection.AssetId, selection.VersionId ?? "", "", "", "", false, false, "failed", null,
                "The selected card was not found.", [new AiccSpLibraryBlocker("selection_missing", "The selected card does not exist.", "Refresh the Library list.")]);

        if (item.Stage == "published")
        {
            // Record any missing release audit entry for a version already published (for example one that was published before
            // the audit entry was saved); a repeat attempt never creates a duplicate card or a second publication row.
            var hasAudit = await db.AiccAuditEntries.AsNoTracking().AnyAsync(a => a.Action == "speaking.library_published"
                && a.EntityKind == "asset_version" && a.EntityId == item.VersionId, ct);
            if (!hasAudit)
            {
                await audit.AppendAsync(actor, "speaking.library_published", "asset_version", item.VersionId, null,
                    new { assetId = item.AssetId, versionId = item.VersionId, versionNumber = item.VersionNumber, contentHash = item.ContentHash,
                        cardId = item.LinkedCardId, profession = item.Profession, professionSlug = item.ProfessionSlug, category = item.Category,
                        target = AiccSp.TargetCard, recordedOnRepeat = true },
                    "Repeat release recorded the Library publication audit entry for this exact version; nothing new was created.", ct);
                await db.SaveChangesAsync(ct);
            }
            return new AiccSpLibraryPublishItem(item.AssetId, item.VersionId, item.Title, item.Profession, item.Category, true, true, "published",
                item.LinkedCardId, "Already published for this exact version: nothing new was created.", []);
        }
        if (!item.Eligible)
            return new AiccSpLibraryPublishItem(item.AssetId, item.VersionId, item.Title, item.Profession, item.Category, false, false,
                "held", item.LinkedCardId, item.Blockers.Count > 0 ? item.Blockers[0].Message : "This card is held.", item.Blockers);

        var asset = await db.AiccAssets.FirstOrDefaultAsync(a => a.Id == item.AssetId, ct)
                    ?? throw ApiException.NotFound("aicc_asset_not_found", "That card no longer exists.");
        var version = await db.AiccAssetVersions.FirstOrDefaultAsync(v => v.Id == item.VersionId && v.AssetId == asset.Id, ct)
                      ?? throw ApiException.NotFound("aicc_version_not_found", "That version no longer exists.");
        if (AiccHash.Sha256Hex(version.ContentJson) != version.ContentHash)
            throw ApiException.Conflict("aicc_content_tampered", "The version content no longer matches its recorded hash; it cannot be approved or published.");

        // Clean approval only: never an override. A recorded Pass / PassWithMinor findings version needs approval; an already approved or staged one continues.
        if (version.Status is AiccAssetStatuses.Pass or AiccAssetStatuses.PassWithMinorFindings)
        {
            await assets.ApproveAsync(version.Id, actor, null, ct);
            version = await db.AiccAssetVersions.FirstAsync(v => v.Id == version.Id, ct);
            if (version.Status != AiccAssetStatuses.Approved)
            {
                var approvals = await db.AiccApprovals.AsNoTracking().Where(p => p.AssetVersionId == version.Id && p.Decision != "rejected").Select(p => p.Approver).Distinct().CountAsync(ct);
                var reason = asset.RequiresSecondApproval
                    ? $"Approval 1 of 2 recorded ({approvals} of 2); a second, different Super Admin must approve this exact version."
                    : $"The version is {version.Status} after approval and cannot be staged yet.";
                return new AiccSpLibraryPublishItem(item.AssetId, item.VersionId, item.Title, item.Profession, item.Category, false, false, "held", item.LinkedCardId, reason,
                    [new AiccSpLibraryBlocker("approval_incomplete", reason, "Have the required second Super Admin approve this version, then release it again.")]);
            }
        }
        else if (version.Status == AiccAssetStatuses.Staged)
        {
            // Continues to card preparation and publication below.
        }
        else if (version.Status != AiccAssetStatuses.Approved)
        {
            throw ApiException.Conflict("aicc_sp_library_state", $"This version is {version.Status}, not reviewed and approved for release.");
        }

        if (version.Status == AiccAssetStatuses.Approved)
        {
            await assets.StageAsync(version.Id, actor, ct);
            version = await db.AiccAssetVersions.FirstAsync(v => v.Id == version.Id, ct);
        }

        var beforeCardId = (await AiccSpLinks.FindAsync(db, version.Id, ct) is { } existingDoc) ? AiccSpLinks.Read(existingDoc).CardId : null;
        var prepared = await speakingPublish.PrepareCardAsync(version.Id, actor, ct);
        var linkDoc = await AiccSpLinks.FindAsync(db, version.Id, ct) ?? throw ApiException.Conflict("aicc_sp_card_not_prepared", "The platform card could not be prepared for this version.");
        var link = AiccSpLinks.Read(linkDoc);
        var card = await db.RolePlayCards.FirstOrDefaultAsync(c => c.Id == link.CardId, ct)
                   ?? throw ApiException.Conflict("aicc_sp_card_missing", "The platform card prepared for this version is missing.");
        if (!string.Equals(link.ContentHash, version.ContentHash, StringComparison.Ordinal))
            throw ApiException.Conflict("aicc_sp_card_stale", "The prepared platform card was made from different content than this version.");
        if (!string.Equals(card.ProfessionId, item.ProfessionSlug, StringComparison.OrdinalIgnoreCase))
            throw ApiException.Conflict("aicc_sp_cross_profession", $"The platform card is for {card.ProfessionId}, not {item.ProfessionSlug}: nothing was published.");

        // Reuse the existing single-item gates by asking the plan (gates read live data; the eligibility above already verified every one of them).
        var plan = await speakingPublish.PlanAsync(version.Id, ct);
        if (!plan.GatesPass)
            throw ApiException.Conflict("aicc_publish_gate_failed", plan.GateRefusal ?? "The publication gates are not met.");

        await assets.PublishAsync(version.Id, [new AiccPublishTarget(AiccSp.TargetCard, link.CardId)], actor, ct);
        await audit.AppendAsync(actor, "speaking.library_published", "asset_version", version.Id, null,
            new { assetId = asset.Id, versionId = version.Id, versionNumber = version.VersionNumber, contentHash = version.ContentHash,
                cardId = link.CardId, profession = item.Profession, professionSlug = item.ProfessionSlug, category = item.Category,
                cardPreparedNow = beforeCardId is null, target = AiccSp.TargetCard },
            "Released to the candidate Speaking practice library only (never a mock set).", ct);
        await db.SaveChangesAsync(ct);
        return new AiccSpLibraryPublishItem(item.AssetId, item.VersionId, item.Title, item.Profession, item.Category, true, false, "published",
            link.CardId, beforeCardId is null ? "Published: the platform card was prepared and released to the Library." : "Published: the prepared platform card was released to the Library.",
            []);
    }

    // Classification signals

    private static bool MockTitle(string? text)
        => !string.IsNullOrWhiteSpace(text) && System.Text.RegularExpressions.Regex.IsMatch(text, @"\bmock\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static string Clip(string? value, int max)
    {
        var text = (value ?? "").Trim();
        return text.Length <= max ? text : text[..max] + "...";
    }
}

public static class AiccSpLibraryPolicy
{
    public const string Library = "library";
    public const string Mock = "mock";
    public const string Legacy = "legacy";

    /// <summary>Default start of the Library import set (the 100-card 19 Dec 2026 source): older Factory assets stay in the Factory only.</summary>
    public static readonly DateTimeOffset DefaultLibrarySinceUtc = new(2026, 12, 7, 0, 0, 0, TimeSpan.Zero);

    /// <summary>The admin-editable Library import start instant (UTC); an unreadable value falls back to the built-in default.</summary>
    public static DateTimeOffset LibraryScopeSince()
    {
        var raw = (Tunables.AiccSpLibrarySinceUtc.Value ?? "").Trim();
        return DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
            ? parsed.ToUniversalTime()
            : DefaultLibrarySinceUtc;
    }

    /// <summary>Admin-editable professions kept out of the Library release (the source has no Medicine or Nursing).</summary>
    public static IReadOnlySet<string> ExcludedProfessions()
        => (Tunables.AiccSpLibraryExcludedProfessions.Value ?? Array.Empty<string>())
            .Select(p => (p ?? "").Trim())
            .Where(p => p.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>True when a Speaking scenario belongs to the Library release list: created in the Library import set and not in an excluded profession.</summary>
    public static bool InLibrarySource(string? profession, DateTimeOffset createdAtUtc, DateTimeOffset sinceUtc, IReadOnlySet<string> excludedProfessions)
        => createdAtUtc >= sinceUtc && !excludedProfessions.Contains((profession ?? "").Trim());
}

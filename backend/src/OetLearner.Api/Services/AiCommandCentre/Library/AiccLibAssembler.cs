using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Library;

// Mock assembler with exposure control (F20). It assembles a balanced mock from PUBLISHED assets of one skill, by profession, difficulty, topic and
// tag, and puts items that were used recently, or often, behind items that were not. It produces an assembly PLAN (a list of asset ids) that a Super
// Admin approves; it never publishes, stages or changes anything. Exposure is counted per ASSET (document kind exposure_counter), when a plan is
// approved or another module records that it placed assets in a mock. Candidate-level exposure ("items this candidate has already seen") needs
// candidate data and is deliberately out of scope here: the Command Centre holds no candidate data and exports none.

public sealed class AiccLibExposureBody
{
    public string AssetId { get; set; } = "";
    public int Count { get; set; }
    public DateTimeOffset LastUsedAt { get; set; }
    public string? LastSource { get; set; }
}

public sealed record AiccLibAssembleRequest(
    string Skill,
    string? Profession,
    int Items,
    IReadOnlyList<string>? Difficulties,
    IReadOnlyDictionary<string, int>? DifficultyMix,
    IReadOnlyList<string>? Topics,
    IReadOnlyList<string>? Tags,
    IReadOnlyList<string>? AssetTypes,
    bool FillShortfall,
    bool Save);

public sealed record AiccLibAssembleItem(
    string AssetId, string VersionId, string Title, string? Difficulty, string? Topic, string AssetType, int ExposureCount, DateTimeOffset? LastUsedAt, bool RecentlyUsed);

public sealed class AiccLibPlanBody
{
    public string Skill { get; set; } = "";
    public string? Profession { get; set; }
    public int Requested { get; set; }
    public string? RequestJson { get; set; }
    public List<AiccLibAssembleItem> Items { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
    public string ProposedBy { get; set; } = "";
    public DateTimeOffset ProposedAt { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecisionReason { get; set; }
}

public sealed record AiccLibAssemblyPlan(
    string? PlanId, string Skill, string? Profession, int Requested, int Selected, string Status, IReadOnlyList<AiccLibAssembleItem> Items,
    IReadOnlyList<string> Warnings, string? ProposedBy, DateTimeOffset? ProposedAt, string? DecidedBy, DateTimeOffset? DecidedAt, string? DecisionReason);

public sealed record AiccLibExposureRow(string AssetId, string? Title, string? Skill, int Count, DateTimeOffset? LastUsedAt, string? LastSource);

public interface IAiccLibAssembler
{
    Task<AiccLibAssemblyPlan> AssembleAsync(AiccLibAssembleRequest request, AiccActor actor, CancellationToken ct);
    Task<IReadOnlyList<AiccLibAssemblyPlan>> ListPlansAsync(string? status, int take, CancellationToken ct);
    Task<AiccLibAssemblyPlan> DecideAsync(string planId, bool approve, string reason, AiccActor actor, CancellationToken ct);

    /// <summary>Other modules call this when they place assets in a mock, so exposure counts every use and not only assembler plans.</summary>
    Task RecordUseAsync(IReadOnlyList<string> assetIds, string source, AiccActor actor, CancellationToken ct);

    Task<IReadOnlyList<AiccLibExposureRow>> ListExposureAsync(string? skill, int take, CancellationToken ct);
}

public sealed class AiccLibAssemblerService(LearnerDbContext db, IAiccTransaction tx, IAiccAuditService audit) : IAiccLibAssembler
{
    private const string Proposed = "proposed";
    private const string Approved = "approved";
    private const string Rejected = "rejected";
    private const int MaxIdsPerRecord = 200;

    private sealed record Candidate(
        string AssetId, string VersionId, string Title, string? Difficulty, string? Topic, string AssetType, string? Profession, int Count, DateTimeOffset? LastUsedAt, bool Recent);

    // ── Assemble ────────────────────────────────────────────────────────────

    public async Task<AiccLibAssemblyPlan> AssembleAsync(AiccLibAssembleRequest request, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Assembling a mock needs the Content Editor role.");
        var skill = (request.Skill ?? "").Trim().ToLowerInvariant();
        if (!AiccSkills.All.Contains(skill, StringComparer.Ordinal))
            throw ApiException.Validation("aicc_skill_invalid", "Skill must be writing, speaking, reading or listening.");

        var maxItems = Tunables.AiccLibAssemblerMaxItems.Value;
        var mix = (request.DifficultyMix ?? new Dictionary<string, int>())
            .Where(pair => !string.IsNullOrWhiteSpace(pair.Key) && pair.Value > 0)
            .GroupBy(pair => AiccLibText.NormKey(pair.Key)).ToDictionary(group => group.Key, group => group.Sum(pair => pair.Value), StringComparer.Ordinal);
        var wanted = mix.Count > 0 ? mix.Values.Sum() : request.Items;
        if (wanted < 1 || wanted > maxItems)
            throw ApiException.Validation("aicc_items_invalid", $"A mock needs between 1 and {maxItems} items.");

        var warnings = new List<string>();
        var candidates = await LoadCandidatesAsync(skill, request, ct);
        if (candidates.Count == 0)
            warnings.Add("No published asset matches these filters. The assembler uses PUBLISHED assets only; approve and publish content first.");

        // Which difficulty buckets, and how many items each (equal split, or the explicit mix).
        var order = new List<string>();
        var quota = new Dictionary<string, int>(StringComparer.Ordinal);
        if (mix.Count > 0)
        {
            foreach (var pair in mix)
            {
                order.Add(pair.Key);
                quota[pair.Key] = pair.Value;
            }
        }
        else
        {
            var asked = (request.Difficulties ?? []).Select(AiccLibText.NormKey).Where(k => k.Length > 0).Distinct(StringComparer.Ordinal).ToList();
            order = asked.Count > 0
                ? asked
                : candidates.Select(c => AiccLibText.NormKey(c.Difficulty)).Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal).ToList();
            if (order.Count == 0) order.Add("");
            var share = wanted / order.Count;
            var extra = wanted % order.Count;
            for (var index = 0; index < order.Count; index++) quota[order[index]] = share + (index < extra ? 1 : 0);
        }

        var picked = new List<Candidate>();
        foreach (var bucket in order)
        {
            var pool = candidates.Where(c => AiccLibText.NormKey(c.Difficulty) == bucket).ToList();
            var take = quota[bucket];
            var chosen = PickBalanced(pool, take);
            picked.AddRange(chosen);
            if (chosen.Count < take)
                warnings.Add($"Difficulty '{(bucket.Length == 0 ? "unspecified" : bucket)}': wanted {take}, found {chosen.Count}. The bank needs more published content there.");
        }

        if (request.FillShortfall && picked.Count < wanted)
        {
            var left = candidates.Where(c => picked.All(p => p.AssetId != c.AssetId)).ToList();
            var filler = PickBalanced(left, wanted - picked.Count);
            if (filler.Count > 0) warnings.Add($"{filler.Count} item(s) were filled from other difficulties to reach {wanted}.");
            picked.AddRange(filler);
        }

        var items = picked
            .Select(c => new AiccLibAssembleItem(c.AssetId, c.VersionId, c.Title, c.Difficulty, c.Topic, c.AssetType, c.Count, c.LastUsedAt, c.Recent)).ToList();
        var body = new AiccLibPlanBody
        {
            Skill = skill, Profession = AiccLibText.Blank(request.Profession), Requested = wanted,
            RequestJson = JsonSupport.Serialize(new { request.Difficulties, request.DifficultyMix, request.Topics, request.Tags, request.AssetTypes, request.FillShortfall }),
            Items = items, Warnings = warnings, ProposedBy = actor.Name, ProposedAt = DateTimeOffset.UtcNow,
        };

        if (!request.Save) return ToPlan(null, body, "preview");

        return await tx.RunAsync(async () =>
        {
            var doc = AiccLibDocs.Add(db, AiccLibDocumentKinds.MockAssemblyPlan, skill, Proposed, body, actor.Id);
            await audit.AppendAsync(actor, "assembler.plan_proposed", "mock_plan", doc.Id, null,
                new { skill, requested = wanted, selected = items.Count, warnings = warnings.Count }, null, ct);
            await db.SaveChangesAsync(ct);
            return ToPlan(doc.Id, body, Proposed);
        }, ct);
    }

    private async Task<List<Candidate>> LoadCandidatesAsync(string skill, AiccLibAssembleRequest request, CancellationToken ct)
    {
        var loaded = await db.AiccAssets.AsNoTracking()
            .Where(a => a.Skill == skill && !a.IsArchived && a.AssetType != AiccLibStatuses.QaCaseAssetType && a.PublishedVersionId != null)
            .Select(a => new { a.Id, a.Title, a.Profession, a.Topic, a.Difficulty, a.AssetType, a.PublishedVersionId })
            .ToListAsync(ct);

        var professionKey = AiccLibText.NormKey(request.Profession);
        var typeKeys = new HashSet<string>((request.AssetTypes ?? []).Select(AiccLibText.NormKey).Where(k => k.Length > 0), StringComparer.Ordinal);
        var topicTerms = (request.Topics ?? []).Select(AiccLibText.NormKey).Where(k => k.Length > 0).ToList();
        var filtered = loaded.Where(a =>
            (professionKey.Length == 0 || AiccLibText.NormKey(a.Profession) == professionKey)
            && (typeKeys.Count == 0 || typeKeys.Contains(AiccLibText.NormKey(a.AssetType)))
            && (topicTerms.Count == 0 || topicTerms.Any(term => AiccLibText.NormKey(a.Topic).Contains(term, StringComparison.Ordinal)))).ToList();

        // The published version must really be published, not just pointed at.
        var versionIds = filtered.Select(a => a.PublishedVersionId!).ToList();
        var live = new HashSet<string>(StringComparer.Ordinal);
        for (var offset = 0; offset < versionIds.Count; offset += 500)
        {
            var chunk = versionIds.Skip(offset).Take(500).ToList();
            var ids = await db.AiccAssetVersions.AsNoTracking().Where(v => chunk.Contains(v.Id) && v.Status == AiccAssetStatuses.Published).Select(v => v.Id).ToListAsync(ct);
            foreach (var id in ids) live.Add(id);
        }

        filtered = filtered.Where(a => live.Contains(a.PublishedVersionId!)).ToList();

        // Tag filter: the published version must carry one of the requested currency tags.
        var tagKeys = (request.Tags ?? []).Select(AiccLibText.NormKey).Where(k => k.Length > 0).ToList();
        if (tagKeys.Count > 0)
        {
            var tagDocs = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccLibDocumentKinds.CurrencyTag && d.Status == "active").ToListAsync(ct);
            var tagged = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tagDoc in tagDocs)
            {
                var tagBody = AiccLibDocs.Read<AiccLibCurrencyTagBody>(tagDoc);
                if (tagKeys.Any(key => AiccLibText.NormKey(tagBody.Tag).Contains(key, StringComparison.Ordinal))) tagged.Add(tagBody.VersionId);
            }

            filtered = filtered.Where(a => tagged.Contains(a.PublishedVersionId!)).ToList();
        }

        var exposure = await LoadExposureAsync(filtered.Select(a => a.Id).ToList(), ct);
        var recentDays = Tunables.AiccLibAssemblerRecentDays.Value;
        var recentCutoff = DateTimeOffset.UtcNow.AddDays(-recentDays);
        return filtered.Select(a =>
        {
            exposure.TryGetValue(a.Id, out var used);
            var recent = recentDays > 0 && used is not null && used.LastUsedAt >= recentCutoff;
            return new Candidate(a.Id, a.PublishedVersionId!, a.Title, a.Difficulty, a.Topic, a.AssetType, a.Profession, used?.Count ?? 0, used?.LastUsedAt, recent);
        }).ToList();
    }

    private async Task<Dictionary<string, AiccLibExposureBody>> LoadExposureAsync(IReadOnlyList<string> assetIds, CancellationToken ct)
    {
        var result = new Dictionary<string, AiccLibExposureBody>(StringComparer.Ordinal);
        for (var offset = 0; offset < assetIds.Count; offset += 500)
        {
            var chunk = assetIds.Skip(offset).Take(500).ToList();
            var docs = await db.AiccDocuments.AsNoTracking()
                .Where(d => d.Kind == AiccLibDocumentKinds.ExposureCounter && d.RefId != null && chunk.Contains(d.RefId)).ToListAsync(ct);
            foreach (var doc in docs) result[doc.RefId!] = AiccLibDocs.Read<AiccLibExposureBody>(doc);
        }

        return result;
    }

    /// <summary>Picks <paramref name="count"/> items, rotating through the topics so one topic never dominates, and inside a topic taking the least
    /// exposed item first (not recently used, then lowest use count, then oldest last use, then a stable id order).</summary>
    private static List<Candidate> PickBalanced(IReadOnlyList<Candidate> pool, int count)
    {
        var groups = pool
            .GroupBy(c => AiccLibText.NormKey(c.Topic), StringComparer.Ordinal)
            .Select(group => group.OrderBy(c => c.Recent).ThenBy(c => c.Count).ThenBy(c => c.LastUsedAt ?? DateTimeOffset.MinValue).ThenBy(c => c.AssetId, StringComparer.Ordinal).ToList())
            .OrderBy(list => list[0].Recent).ThenBy(list => list[0].Count).ThenBy(list => list[0].AssetId, StringComparer.Ordinal)
            .ToList();

        var picked = new List<Candidate>();
        var round = 0;
        while (picked.Count < count)
        {
            var added = false;
            foreach (var list in groups)
            {
                if (picked.Count >= count) break;
                if (round >= list.Count) continue;
                picked.Add(list[round]);
                added = true;
            }

            if (!added) break;
            round++;
        }

        return picked;
    }

    // ── Plans ───────────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<AiccLibAssemblyPlan>> ListPlansAsync(string? status, int take, CancellationToken ct)
    {
        var query = db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccLibDocumentKinds.MockAssemblyPlan);
        var wanted = (status ?? "").Trim().ToLowerInvariant();
        if (wanted.Length > 0 && wanted != "all") query = query.Where(d => d.Status == wanted);
        var docs = await query.OrderByDescending(d => d.CreatedAt).Take(Math.Clamp(take, 1, 100)).ToListAsync(ct);
        return docs.Select(d => ToPlan(d.Id, AiccLibDocs.Read<AiccLibPlanBody>(d), d.Status ?? Proposed)).ToList();
    }

    public async Task<AiccLibAssemblyPlan> DecideAsync(string planId, bool approve, string reason, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can approve or reject an assembly plan.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3)
            throw ApiException.Validation("aicc_reason_required", "A reason is required.");

        return await tx.RunAsync(async () =>
        {
            var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == planId && d.Kind == AiccLibDocumentKinds.MockAssemblyPlan, ct)
                      ?? throw ApiException.NotFound("aicc_plan_not_found", "That assembly plan does not exist.");
            if (doc.Status != Proposed) throw ApiException.Conflict("aicc_plan_decided", $"That plan is already {doc.Status}.");
            var body = AiccLibDocs.Read<AiccLibPlanBody>(doc);

            if (approve)
            {
                // Every asset must still be published at approval time; a plan never reaches a mock with content that was unpublished since.
                var ids = body.Items.Select(i => i.AssetId).ToList();
                var stillLive = await db.AiccAssets.AsNoTracking().Where(a => ids.Contains(a.Id) && a.PublishedVersionId != null && !a.IsArchived).Select(a => a.Id).ToListAsync(ct);
                var gone = ids.Where(id => !stillLive.Contains(id)).ToList();
                if (gone.Count > 0)
                    throw ApiException.Conflict("aicc_plan_stale", $"{gone.Count} asset(s) in this plan are no longer published. Assemble the mock again.");
                await BumpExposureAsync(ids, $"plan {planId}", actor, ct);
            }

            body.DecidedBy = actor.Name;
            body.DecidedAt = DateTimeOffset.UtcNow;
            body.DecisionReason = reason.Trim();
            var status = approve ? Approved : Rejected;
            AiccLibDocs.Update(doc, body, status);
            await audit.AppendAsync(actor, approve ? "assembler.plan_approved" : "assembler.plan_rejected", "mock_plan", doc.Id, new { status = Proposed },
                new { status, items = body.Items.Count }, reason.Trim(), ct);
            await db.SaveChangesAsync(ct);
            return ToPlan(doc.Id, body, status);
        }, ct);
    }

    // ── Exposure counters ───────────────────────────────────────────────────

    public async Task RecordUseAsync(IReadOnlyList<string> assetIds, string source, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit && actor.IsHuman) throw ApiException.Forbidden("aicc_forbidden", "Recording mock use needs the Content Editor role.");
        var ids = assetIds.Where(i => !string.IsNullOrWhiteSpace(i)).Select(i => i.Trim()).Distinct(StringComparer.Ordinal).ToList();
        if (ids.Count == 0) throw ApiException.Validation("aicc_assets_required", "Provide at least one asset.");
        if (ids.Count > MaxIdsPerRecord) throw ApiException.Validation("aicc_too_many_assets", $"At most {MaxIdsPerRecord} assets per call.");
        if ((source?.Length ?? 0) > 120) throw ApiException.Validation("aicc_source_long", "The source may be at most 120 characters.");

        await tx.RunAsync(async () =>
        {
            var known = await db.AiccAssets.AsNoTracking().Where(a => ids.Contains(a.Id)).Select(a => a.Id).ToListAsync(ct);
            var unknown = ids.Where(id => !known.Contains(id)).ToList();
            if (unknown.Count > 0) throw ApiException.Validation("aicc_assets_unknown", $"{unknown.Count} asset id(s) do not exist: {string.Join(", ", unknown.Take(5))}.");
            await BumpExposureAsync(ids, string.IsNullOrWhiteSpace(source) ? "manual" : source.Trim(), actor, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
    }

    /// <summary>Adds one use to each asset's counter inside the caller's unit of work and audits it. The caller saves.</summary>
    private async Task BumpExposureAsync(IReadOnlyList<string> assetIds, string source, AiccActor actor, CancellationToken ct)
    {
        var existing = await db.AiccDocuments
            .Where(d => d.Kind == AiccLibDocumentKinds.ExposureCounter && d.RefId != null && assetIds.Contains(d.RefId)).ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;
        foreach (var assetId in assetIds)
        {
            var doc = existing.FirstOrDefault(d => d.RefId == assetId);
            if (doc is null)
            {
                AiccLibDocs.Add(db, AiccLibDocumentKinds.ExposureCounter, assetId, null,
                    new AiccLibExposureBody { AssetId = assetId, Count = 1, LastUsedAt = now, LastSource = AiccLibText.Clip(source, 120) }, actor.Id);
            }
            else
            {
                var body = AiccLibDocs.Read<AiccLibExposureBody>(doc);
                body.Count++;
                body.LastUsedAt = now;
                body.LastSource = AiccLibText.Clip(source, 120);
                AiccLibDocs.Update(doc, body, null);
            }
        }

        await audit.AppendAsync(actor, "assembler.exposure_recorded", "mock_plan", "exposure", null, new { assets = assetIds.Count, source }, null, ct);
    }

    public async Task<IReadOnlyList<AiccLibExposureRow>> ListExposureAsync(string? skill, int take, CancellationToken ct)
    {
        var docs = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccLibDocumentKinds.ExposureCounter).ToListAsync(ct);
        var rows = docs.Select(d => (Doc: d, Body: AiccLibDocs.Read<AiccLibExposureBody>(d))).ToList();
        var ids = rows.Select(r => r.Body.AssetId).Where(i => i.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        var assets = new Dictionary<string, (string Title, string Skill)>(StringComparer.Ordinal);
        for (var offset = 0; offset < ids.Count; offset += 500)
        {
            var chunk = ids.Skip(offset).Take(500).ToList();
            var found = await db.AiccAssets.AsNoTracking().Where(a => chunk.Contains(a.Id)).Select(a => new { a.Id, a.Title, a.Skill }).ToListAsync(ct);
            foreach (var asset in found) assets[asset.Id] = (asset.Title, asset.Skill);
        }

        var wantedSkill = (skill ?? "").Trim().ToLowerInvariant();
        return rows
            .Select(r => new AiccLibExposureRow(r.Body.AssetId, assets.TryGetValue(r.Body.AssetId, out var info) ? info.Title : null,
                assets.TryGetValue(r.Body.AssetId, out var skillInfo) ? skillInfo.Skill : null, r.Body.Count, r.Body.LastUsedAt, r.Body.LastSource))
            .Where(r => wantedSkill.Length == 0 || r.Skill == wantedSkill)
            .OrderByDescending(r => r.Count).ThenByDescending(r => r.LastUsedAt)
            .Take(Math.Clamp(take, 1, 200)).ToList();
    }

    private static AiccLibAssemblyPlan ToPlan(string? planId, AiccLibPlanBody body, string status)
        => new(planId, body.Skill, body.Profession, body.Requested, body.Items.Count, status, body.Items, body.Warnings, body.ProposedBy, body.ProposedAt,
            body.DecidedBy, body.DecidedAt, body.DecisionReason);
}

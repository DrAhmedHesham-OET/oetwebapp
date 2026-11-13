using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Qa;

public sealed record AiccQaSamplingPolicy(
    double BasePercent, double StepPercentPerMiss, double MaxPercent, int LookbackDays, int MinPasses, int SampledPassMisses, int ConfirmedIncidents,
    int ObservedMisses, double SharePercent, string Formula);

public sealed record AiccQaSamplingSelection(
    string PeriodKey, DateTimeOffset From, DateTimeOffset Until, string? Skill, string Seed, AiccQaSamplingPolicy Policy, int CandidatePasses,
    string CandidateDigest, IReadOnlyList<AiccQaSampleItem> Flagged, IReadOnlyList<AiccQaSampleItem> SampledPasses, int NotSampled);

public sealed record AiccQaSamplingRecordSummary(
    string Id, string PeriodKey, DateTimeOffset From, DateTimeOffset Until, string? Skill, double SharePercent, int Flagged, int Sampled, int Pending,
    int Reviewed, int IssuesFound, string Status, string CommittedBy, DateTimeOffset CreatedAt);

public sealed record AiccQaSamplingRecordDetail(AiccQaSamplingRecordSummary Summary, AiccQaSamplingBody Record);

public sealed record AiccQaPendingItem(string RecordId, string PeriodKey, AiccQaSampleItem Item);

public sealed record AiccQaSamplingVerification(
    string RecordId, bool Reproduced, bool CandidatesUnchanged, bool SampledMatches, bool ScoresMatch, IReadOnlyList<string> Differences, string Note);

/// <summary>The human sampling policy (feature F24, AT-X14): every flagged version is reviewed by a person, plus a reproducible share of the versions that passed,
/// raised when misses were observed. The selection is derived on the server from a hash, stored with its parameters, and can be re-derived and verified.</summary>
public interface IAiccQaSamplingService
{
    Task<AiccQaSamplingPolicy> PolicyAsync(CancellationToken ct);
    Task<AiccQaSamplingSelection> PreviewAsync(AiccQaSamplingRequest request, CancellationToken ct);
    Task<AiccQaSamplingRecordDetail> CommitAsync(AiccQaSamplingRequest request, AiccActor actor, CancellationToken ct);
    Task<IReadOnlyList<AiccQaSamplingRecordSummary>> ListRecordsAsync(CancellationToken ct);
    Task<AiccQaSamplingRecordDetail> GetRecordAsync(string id, CancellationToken ct);
    Task<AiccQaSamplingVerification> VerifyAsync(string id, CancellationToken ct);
    Task<IReadOnlyList<AiccQaPendingItem>> PendingAsync(CancellationToken ct);
    Task<AiccQaSamplingRecordDetail> ReviewItemAsync(string recordId, string versionId, string outcome, string? note, AiccActor actor, CancellationToken ct);
}

public sealed class AiccQaSamplingService(LearnerDbContext db, IAiccTransaction tx, IAiccAuditService audit) : IAiccQaSamplingService
{
    private const int MaxPeriodDays = 400;

    private sealed record VersionRow(string VersionId, string AssetId, string Title, string Skill, int VersionNumber);

    /// <summary>The selection plus the exact candidate version ids it was picked from (stored with a committed record so Verify can re-derive from them).</summary>
    private sealed record Computed(AiccQaSamplingSelection Selection, IReadOnlyList<string> CandidateVersionIds);

    public Task<AiccQaSamplingPolicy> PolicyAsync(CancellationToken ct) => BuildPolicyAsync(null, null, ct);

    public async Task<AiccQaSamplingSelection> PreviewAsync(AiccQaSamplingRequest request, CancellationToken ct)
        => (await ComputeAsync(request, null, null, null, ct)).Selection;

    public async Task<AiccQaSamplingRecordDetail> CommitAsync(AiccQaSamplingRequest request, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Committing a sample needs the Content Editor role.");
        // The server derives the selection itself; a client can never supply the picks.
        var computed = await ComputeAsync(request, null, null, null, ct);
        var selection = computed.Selection;
        if (selection.Flagged.Count + selection.SampledPasses.Count == 0)
            throw ApiException.Conflict("aicc_qa_nothing_to_sample", "There is no flagged or passed version in this period yet, so there is nothing to record.");

        var body = new AiccQaSamplingBody
        {
            PeriodKey = selection.PeriodKey, From = selection.From, Until = selection.Until, Skill = selection.Skill, Seed = selection.Seed,
            BasePercent = selection.Policy.BasePercent, StepPercentPerMiss = selection.Policy.StepPercentPerMiss, MaxPercent = selection.Policy.MaxPercent,
            LookbackDays = selection.Policy.LookbackDays, MinPasses = selection.Policy.MinPasses, ObservedMisses = selection.Policy.ObservedMisses,
            SharePercent = selection.Policy.SharePercent, CandidatePasses = selection.CandidatePasses, CandidateDigest = selection.CandidateDigest,
            CandidateVersionIds = computed.CandidateVersionIds.ToList(), CommittedBy = actor.Id, Note = AiccQaDocs.Blank(request.Note), Items = selection.Flagged.Concat(selection.SampledPasses).ToList(),
        };
        var doc = AiccQaDocs.New(AiccQaKinds.SamplingRecord, selection.PeriodKey, AiccQaStates.Pending, body, actor);
        await tx.RunAsync(async () =>
        {
            // Checked under the audit lock so two people committing the same period at once cannot both succeed.
            var exists = await db.AiccDocuments.AsNoTracking().AnyAsync(row => row.Kind == AiccQaKinds.SamplingRecord && row.RefId == selection.PeriodKey, ct);
            if (exists)
                throw ApiException.Conflict("aicc_qa_period_recorded", "A sample has already been committed for this exact period and skill. Open it from the list; re-derive it with Verify.");
            db.AiccDocuments.Add(doc);
            await audit.AppendAsync(actor, "qa.sampling_committed", "qa_sampling", doc.Id, null,
                new { selection.PeriodKey, selection.Seed, share = selection.Policy.SharePercent, observedMisses = selection.Policy.ObservedMisses, flagged = selection.Flagged.Count, sampled = selection.SampledPasses.Count, selection.CandidateDigest }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return ToDetail(doc, body);
    }

    public async Task<IReadOnlyList<AiccQaSamplingRecordSummary>> ListRecordsAsync(CancellationToken ct)
    {
        var docs = await db.AiccDocuments.AsNoTracking().Where(row => row.Kind == AiccQaKinds.SamplingRecord)
            .OrderByDescending(row => row.CreatedAt).Take(200).ToListAsync(ct);
        return docs.Select(row => ToSummary(row, AiccQaDocs.Read<AiccQaSamplingBody>(row))).ToList();
    }

    public async Task<AiccQaSamplingRecordDetail> GetRecordAsync(string id, CancellationToken ct)
    {
        var doc = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id && row.Kind == AiccQaKinds.SamplingRecord, ct)
                  ?? throw ApiException.NotFound("aicc_qa_sampling_not_found", "That sampling record does not exist.");
        return ToDetail(doc, AiccQaDocs.Read<AiccQaSamplingBody>(doc));
    }

    public async Task<AiccQaSamplingVerification> VerifyAsync(string id, CancellationToken ct)
    {
        var doc = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id && row.Kind == AiccQaKinds.SamplingRecord, ct)
                  ?? throw ApiException.NotFound("aicc_qa_sampling_not_found", "That sampling record does not exist.");
        var body = AiccQaDocs.Read<AiccQaSamplingBody>(doc);
        // Today's data, with the stored share, seed and minimum (never today's tunables), only to tell whether the period's passes have changed since.
        var current = (await ComputeAsync(new AiccQaSamplingRequest(body.From, body.Until, body.Skill, body.Seed, null), body.SharePercent, body.Seed, body.MinPasses, ct)).Selection;

        var differences = new List<string>();
        var storedSampled = body.Items.Where(item => item.Reason == "sample").ToList();
        var storedIds = storedSampled.Select(item => item.VersionId).ToHashSet(StringComparer.Ordinal);
        var digestSame = string.Equals(current.CandidateDigest, body.CandidateDigest, StringComparison.Ordinal);
        if (!digestSame) differences.Add("The set of passed versions in the period has changed since the sample was committed (reviews finished inside the period afterwards).");

        // The picks are re-derived from the candidate list stored with the record, so a later change to the period's passes cannot hide a difference.
        var exact = body.CandidateVersionIds.Count > 0 || body.CandidatePasses == 0;
        HashSet<string> recomputedIds;
        if (exact)
        {
            if (!string.Equals(AiccQaSampling.Digest(body.CandidateVersionIds), body.CandidateDigest, StringComparison.Ordinal))
                differences.Add("The stored candidate list does not match the stored candidate digest.");
            recomputedIds = AiccQaSampling.Pick(body.CandidateVersionIds, body.PeriodKey, body.Seed, body.SharePercent, body.MinPasses)
                .Select(pick => pick.VersionId).ToHashSet(StringComparer.Ordinal);
        }
        else
        {
            differences.Add("This record has no stored candidate list, so its picks can only be compared with today's passed versions.");
            recomputedIds = current.SampledPasses.Select(item => item.VersionId).ToHashSet(StringComparer.Ordinal);
        }

        foreach (var missing in storedIds.Except(recomputedIds, StringComparer.Ordinal)) differences.Add($"Stored pick {missing} is not picked on re-derivation.");
        foreach (var extra in recomputedIds.Except(storedIds, StringComparer.Ordinal)) differences.Add($"Re-derivation also picks {extra}, which was not stored.");
        var sampledMatch = storedIds.SetEquals(recomputedIds);

        var scoresMatch = true;
        foreach (var item in storedSampled)
        {
            var score = AiccQaSampling.Score(item.VersionId, body.PeriodKey, body.Seed);
            if (item.Score is not double stored || Math.Abs(stored - score) > 1e-12)
            {
                scoresMatch = false;
                differences.Add($"The stored score of {item.VersionId} does not match its re-computed score.");
            }
        }

        var reproduced = scoresMatch && sampledMatch && (exact || digestSame);
        var note = reproduced
            ? "The stored picks re-derive exactly from the stored version ids, the period key, the seed and the stored share."
            : "The stored picks do not fully re-derive; the differences are listed.";
        return new AiccQaSamplingVerification(id, reproduced, digestSame, sampledMatch, scoresMatch, differences, note);
    }

    public async Task<IReadOnlyList<AiccQaPendingItem>> PendingAsync(CancellationToken ct)
    {
        var docs = await db.AiccDocuments.AsNoTracking().Where(row => row.Kind == AiccQaKinds.SamplingRecord && row.Status == AiccQaStates.Pending)
            .OrderBy(row => row.CreatedAt).Take(200).ToListAsync(ct);
        var result = new List<AiccQaPendingItem>();
        foreach (var doc in docs)
        {
            var body = AiccQaDocs.Read<AiccQaSamplingBody>(doc);
            result.AddRange(body.Items.Where(item => item.HumanStatus == AiccQaStates.Pending)
                .OrderBy(item => item.Reason == "flag" ? 0 : 1).Select(item => new AiccQaPendingItem(doc.Id, body.PeriodKey, item)));
        }

        return result.Take(500).ToList();
    }

    public async Task<AiccQaSamplingRecordDetail> ReviewItemAsync(string recordId, string versionId, string outcome, string? note, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsHuman) throw ApiException.Forbidden("aicc_forbidden", "A sampled version is reviewed by a person.");
        var result = (outcome ?? "").Trim().ToLowerInvariant();
        if (result is not ("no_issue" or "issue_found")) throw ApiException.Validation("aicc_qa_outcome_invalid", "The outcome must be no_issue or issue_found.");
        var text = AiccQaDocs.Blank(note);
        if ((text?.Length ?? 0) > 1000) throw ApiException.Validation("aicc_qa_note_long", "The note may be at most 1000 characters.");
        if (result == "issue_found" && (text?.Length ?? 0) < 5)
            throw ApiException.Validation("aicc_qa_note_required", "Say what the person found (at least 5 characters).");

        return await tx.RunAsync(async () =>
        {
            var doc = await db.AiccDocuments.FirstOrDefaultAsync(row => row.Id == recordId && row.Kind == AiccQaKinds.SamplingRecord, ct)
                      ?? throw ApiException.NotFound("aicc_qa_sampling_not_found", "That sampling record does not exist.");
            var body = AiccQaDocs.Read<AiccQaSamplingBody>(doc);
            var item = body.Items.FirstOrDefault(candidate => candidate.VersionId == versionId)
                       ?? throw ApiException.NotFound("aicc_qa_item_not_found", "That version is not part of this sample.");
            if (item.HumanStatus == AiccQaStates.Reviewed)
                throw ApiException.Conflict("aicc_qa_item_reviewed", "A person has already reviewed that version.");
            item.HumanStatus = AiccQaStates.Reviewed;
            item.Outcome = result;
            item.ReviewedBy = actor.Id;
            item.ReviewedAt = DateTimeOffset.UtcNow;
            item.Note = text;
            doc.Status = body.Items.All(candidate => candidate.HumanStatus == AiccQaStates.Reviewed) ? AiccQaStates.Complete : AiccQaStates.Pending;
            AiccQaDocs.Write(doc, body);
            await audit.AppendAsync(actor, "qa.sampling_item_reviewed", "qa_sampling", recordId, null,
                new { versionId, outcome = result, item.Reason }, text, ct);
            await db.SaveChangesAsync(ct);
            return ToDetail(doc, body);
        }, ct);
    }

    // ── Derivation ──────────────────────────────────────────────────────────

    private async Task<AiccQaSamplingPolicy> BuildPolicyAsync(double? shareOverride, int? minPassesOverride, CancellationToken ct)
    {
        var basePercent = Tunables.AiccQaSampleBasePct.Value;
        var step = Tunables.AiccQaSampleStepPctPerMiss.Value;
        var max = Tunables.AiccQaSampleMaxPct.Value;
        var lookback = Tunables.AiccQaSampleLookbackDays.Value;
        var minPasses = minPassesOverride ?? Tunables.AiccQaSampleMinPasses.Value;
        var cutoff = DateTimeOffset.UtcNow.AddDays(-lookback);

        var recordBodies = await db.AiccDocuments.AsNoTracking()
            .Where(row => row.Kind == AiccQaKinds.SamplingRecord && row.UpdatedAt >= cutoff)
            .OrderByDescending(row => row.UpdatedAt).Take(500).Select(row => row.BodyJson).ToListAsync(ct);
        var sampledMisses = recordBodies
            .SelectMany(json => JsonSupport.Deserialize(json, new AiccQaSamplingBody()).Items)
            .Count(item => item.Reason == "sample" && item.Outcome == "issue_found" && item.ReviewedAt is not null && item.ReviewedAt >= cutoff);
        var incidents = await db.AiccDocuments.AsNoTracking()
            .Where(row => row.Kind == AiccQaKinds.ReleaseIncident && row.Status == AiccQaStates.Confirmed && row.UpdatedAt >= cutoff)
            .Select(row => row.RefId).Distinct().CountAsync(ct);

        var observed = sampledMisses + incidents;
        var share = shareOverride ?? AiccQaSampling.SharePercent(basePercent, step, max, observed);
        return new AiccQaSamplingPolicy(basePercent, step, max, lookback, minPasses, sampledMisses, incidents, observed, share, AiccQaSampling.FormulaText);
    }

    private async Task<Computed> ComputeAsync(AiccQaSamplingRequest request, double? shareOverride, string? seedOverride, int? minPassesOverride, CancellationToken ct)
    {
        var start = request.From.ToUniversalTime();
        var end = request.Until.ToUniversalTime();
        if (end <= start) throw ApiException.Validation("aicc_qa_range_invalid", "The end of the period must be after its start.");
        if (end - start > TimeSpan.FromDays(MaxPeriodDays))
            throw ApiException.Validation("aicc_qa_range_long", $"A sampling period may be at most {MaxPeriodDays} days.");
        var skill = AiccQaDocs.Blank(request.Skill);
        if (skill is not null && !AiccSkills.All.Contains(skill, StringComparer.Ordinal))
            throw ApiException.Validation("aicc_qa_skill_invalid", "Skill must be writing, speaking, reading or listening.");

        var periodKey = $"{start.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture)}-{end.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture)}-{skill ?? "all"}";
        var seed = seedOverride ?? AiccQaDocs.Blank(request.Seed) ?? periodKey;
        if (seed.Length > 128) throw ApiException.Validation("aicc_qa_seed_long", "The seed may be at most 128 characters.");
        var policy = await BuildPolicyAsync(shareOverride, minPassesOverride, ct);

        var passedVersionIds = await db.AiccReviewRuns.AsNoTracking()
            .Where(r => r.Status == "completed" && r.Profile != AiccQaConstants.ValidatorsProfile && r.CompletedAt != null && r.CompletedAt >= start && r.CompletedAt < end
                        && (r.Result == AiccAssetStatuses.Pass || r.Result == AiccAssetStatuses.PassWithMinorFindings))
            .Select(r => r.AssetVersionId).Distinct().ToListAsync(ct);
        var passRows = passedVersionIds.Count == 0
            ? new List<VersionRow>()
            : await (from v in db.AiccAssetVersions.AsNoTracking()
                     join a in db.AiccAssets.AsNoTracking() on v.AssetId equals a.Id
                     where passedVersionIds.Contains(v.Id) && a.AssetType != AiccQaConstants.QaAssetType && (skill == null || a.Skill == skill)
                     select new VersionRow(v.Id, a.Id, a.Title, a.Skill, v.VersionNumber)).ToListAsync(ct);

        var flaggedVersionIds = await db.AiccFindings.AsNoTracking()
            .Where(f => f.Status == AiccFindingStatuses.Open && (f.Severity == AiccSeverities.Critical || f.Severity == AiccSeverities.High)
                        && f.CreatedAt >= start && f.CreatedAt < end)
            .Select(f => f.AssetVersionId).Distinct().ToListAsync(ct);
        var flaggedRows = flaggedVersionIds.Count == 0
            ? new List<VersionRow>()
            : await (from v in db.AiccAssetVersions.AsNoTracking()
                     join a in db.AiccAssets.AsNoTracking() on v.AssetId equals a.Id
                     where flaggedVersionIds.Contains(v.Id) && v.Status != AiccAssetStatuses.Archived && a.AssetType != AiccQaConstants.QaAssetType
                           && (skill == null || a.Skill == skill)
                     select new VersionRow(v.Id, a.Id, a.Title, a.Skill, v.VersionNumber)).ToListAsync(ct);

        var flaggedSet = flaggedRows.Select(row => row.VersionId).ToHashSet(StringComparer.Ordinal);
        var candidates = passRows.Where(row => !flaggedSet.Contains(row.VersionId)).ToList();
        var candidateIds = candidates.Select(row => row.VersionId).ToList();
        var picks = AiccQaSampling.Pick(candidateIds, periodKey, seed, policy.SharePercent, policy.MinPasses);
        var scoreById = picks.ToDictionary(pick => pick.VersionId, pick => pick.Score, StringComparer.Ordinal);

        var flaggedItems = flaggedRows.OrderBy(row => row.Title, StringComparer.Ordinal).ThenBy(row => row.VersionId, StringComparer.Ordinal)
            .Select(row => NewItem(row, "flag", null)).ToList();
        var sampledItems = candidates.Where(row => scoreById.ContainsKey(row.VersionId))
            .OrderBy(row => scoreById[row.VersionId]).ThenBy(row => row.VersionId, StringComparer.Ordinal)
            .Select(row => NewItem(row, "sample", scoreById[row.VersionId])).ToList();
        var digest = AiccQaSampling.Digest(candidates.Select(row => row.VersionId));
        return new Computed(
            new AiccQaSamplingSelection(periodKey, start, end, skill, seed, policy, candidates.Count, digest, flaggedItems, sampledItems, candidates.Count - sampledItems.Count),
            candidateIds);
    }

    private static AiccQaSampleItem NewItem(VersionRow row, string reason, double? score)
        => new()
        {
            VersionId = row.VersionId, AssetId = row.AssetId, Title = AiccQaDocs.Clip(row.Title, 256), Skill = row.Skill, VersionNumber = row.VersionNumber,
            Reason = reason, Score = score, HumanStatus = AiccQaStates.Pending,
        };

    private static AiccQaSamplingRecordSummary ToSummary(AiccDocument doc, AiccQaSamplingBody body)
        => new(doc.Id, body.PeriodKey, body.From, body.Until, body.Skill, body.SharePercent, body.Items.Count(item => item.Reason == "flag"),
            body.Items.Count(item => item.Reason == "sample"), body.Items.Count(item => item.HumanStatus == AiccQaStates.Pending),
            body.Items.Count(item => item.HumanStatus == AiccQaStates.Reviewed), body.Items.Count(item => item.Outcome == "issue_found"),
            doc.Status ?? AiccQaStates.Pending, body.CommittedBy, doc.CreatedAt);

    private static AiccQaSamplingRecordDetail ToDetail(AiccDocument doc, AiccQaSamplingBody body) => new(ToSummary(doc, body), body);
}

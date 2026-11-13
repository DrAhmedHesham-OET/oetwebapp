using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Qa;

public sealed record AiccQaConflictExample(string VersionId, string Anchor, string Quote, IReadOnlyList<string> Detail);

/// <summary>Kind is "severity" (reviewers agree something is wrong but rate it differently) or "category" (reviewers flag the same place for different reasons).</summary>
public sealed record AiccQaConflictRow(
    string Kind, string Label, string? RuleId, int Count, IReadOnlyList<string> Roles, IReadOnlyList<string> Patterns, IReadOnlyList<AiccQaConflictExample> Examples);

public sealed record AiccQaRuleRow(string RuleId, int Raised, int Dismissed, int Resolved, int Open, int Overridden, double DismissedShare, IReadOnlyList<string> Categories);

public sealed record AiccQaCategoryRow(string Category, int Raised, int Dismissed, double DismissedShare, int QuoteUnverified, int Open);

public sealed record AiccQaRoleFailureRow(string Role, string Label, int Failures, IReadOnlyList<string> TopReasons);

public sealed record AiccQaDisagreementReport(
    DateTimeOffset From, DateTimeOffset To, string? Skill, bool IncludesQaCases, int RunsAnalysed, int FindingsRead, bool Truncated,
    int SeverityDisagreementsReported, int DuplicatesMerged, IReadOnlyList<AiccQaConflictRow> SeverityConflicts, IReadOnlyList<AiccQaConflictRow> CategoryConflicts,
    IReadOnlyList<AiccQaRuleRow> DismissedRules, IReadOnlyList<AiccQaCategoryRow> Categories, IReadOnlyList<AiccQaRoleFailureRow> RoleFailures, IReadOnlyList<string> Notes);

/// <summary>Disagreement mining (feature F15): aggregates recurring reviewer and rule conflicts across completed reviews so the owner can clarify a rule or improve a
/// rulebook. Read-only: it changes no finding, rule or review. Planted-defect QA cases are left out unless asked for, because their conflicts are deliberate.</summary>
public interface IAiccQaDisagreementService
{
    Task<AiccQaDisagreementReport> ReportAsync(DateTimeOffset? since, DateTimeOffset? until, string? skill, bool includeQaCases, CancellationToken ct);
}

public sealed class AiccQaDisagreementService(LearnerDbContext db) : IAiccQaDisagreementService
{
    private const int MaxRuns = 5000;

    private sealed record RunRow(string Id, string AssetVersionId, string? ReportJson);

    private sealed record FindingRow(
        string Id, string ReviewRunId, string AssetVersionId, string Role, string Severity, string Category, string Anchor, string Quote, string? RuleId, string Status,
        bool QuoteVerified);

    private sealed class ConflictAgg
    {
        public int Count;
        public HashSet<string> Roles = new(StringComparer.Ordinal);
        public Dictionary<string, int> Patterns = new(StringComparer.Ordinal);
        public List<AiccQaConflictExample> Examples = [];
    }

    public async Task<AiccQaDisagreementReport> ReportAsync(DateTimeOffset? since, DateTimeOffset? until, string? skill, bool includeQaCases, CancellationToken ct)
    {
        var end = (until ?? DateTimeOffset.UtcNow).ToUniversalTime();
        var start = (since ?? end.AddDays(-90)).ToUniversalTime();
        if (end < start) throw ApiException.Validation("aicc_qa_range_invalid", "The end of the period is before its start.");
        var skillFilter = AiccQaDocs.Blank(skill);
        if (skillFilter is not null && !AiccSkills.All.Contains(skillFilter, StringComparer.Ordinal))
            throw ApiException.Validation("aicc_qa_skill_invalid", "Skill must be writing, speaking, reading or listening.");

        var minCount = Tunables.AiccQaDisagreementMinCount.Value;
        var top = Tunables.AiccQaDisagreementTop.Value;
        var maxFindings = Tunables.AiccQaAnalysisMaxFindings.Value;

        var runs = await (from r in db.AiccReviewRuns.AsNoTracking()
                          join v in db.AiccAssetVersions.AsNoTracking() on r.AssetVersionId equals v.Id
                          join a in db.AiccAssets.AsNoTracking() on v.AssetId equals a.Id
                          where r.Status == "completed" && r.Profile != AiccQaConstants.ValidatorsProfile && r.CompletedAt != null
                                && r.CompletedAt >= start && r.CompletedAt <= end
                                && (includeQaCases || a.AssetType != AiccQaConstants.QaAssetType)
                                && (skillFilter == null || a.Skill == skillFilter)
                          orderby r.CompletedAt descending
                          select new RunRow(r.Id, r.AssetVersionId, r.ReportJson)).Take(MaxRuns).ToListAsync(ct);

        var severityReported = 0;
        var duplicatesMerged = 0;
        var failureCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var failureReasons = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
        foreach (var run in runs)
        {
            severityReported += AiccQaReports.ParseInt(run.ReportJson, "severityDisagreements");
            duplicatesMerged += AiccQaReports.ParseInt(run.ReportJson, "duplicatesMerged");
            foreach (var (role, error) in AiccQaReports.ParseRolesFailed(run.ReportJson))
            {
                failureCounts[role] = failureCounts.GetValueOrDefault(role) + 1;
                if (!failureReasons.TryGetValue(role, out var reasons)) failureReasons[role] = reasons = new Dictionary<string, int>(StringComparer.Ordinal);
                var key = AiccQaDocs.Clip(error, 140);
                reasons[key] = reasons.GetValueOrDefault(key) + 1;
            }
        }

        var runIds = runs.Select(run => run.Id).ToList();
        var rows = runIds.Count == 0
            ? new List<FindingRow>()
            : await db.AiccFindings.AsNoTracking()
                .Where(f => runIds.Contains(f.ReviewRunId) && f.ReviewerRole != AiccRoles.CodeValidator)
                .OrderByDescending(f => f.CreatedAt).Take(maxFindings + 1)
                .Select(f => new FindingRow(f.Id, f.ReviewRunId, f.AssetVersionId, f.ReviewerRole, f.Severity, f.Category, f.LocationSpan, f.EvidenceQuote, f.RuleId, f.Status, f.QuoteVerified))
                .ToListAsync(ct);
        var truncated = rows.Count > maxFindings;
        if (truncated) rows = rows.Take(maxFindings).ToList();

        var severityConflicts = AggregateSeverity(rows, minCount, top);
        var categoryConflicts = AggregateCategory(rows, minCount, top);

        var ruleRows = rows.Where(f => f.Status != AiccFindingStatuses.Duplicate && !string.IsNullOrWhiteSpace(f.RuleId))
            .GroupBy(f => f.RuleId!, StringComparer.Ordinal)
            .Select(g => new AiccQaRuleRow(
                g.Key, g.Count(), g.Count(x => x.Status == AiccFindingStatuses.Dismissed), g.Count(x => x.Status == AiccFindingStatuses.Resolved),
                g.Count(x => x.Status == AiccFindingStatuses.Open), g.Count(x => x.Status == AiccFindingStatuses.Overridden),
                (double)g.Count(x => x.Status == AiccFindingStatuses.Dismissed) / g.Count(),
                g.Select(x => x.Category).Distinct(StringComparer.Ordinal).Take(4).ToList()))
            .Where(rule => rule.Raised >= minCount && rule.Dismissed > 0)
            .OrderByDescending(rule => rule.Dismissed).ThenByDescending(rule => rule.DismissedShare).ThenBy(rule => rule.RuleId, StringComparer.Ordinal)
            .Take(top).ToList();

        var categoryRows = rows.Where(f => f.Status != AiccFindingStatuses.Duplicate)
            .GroupBy(f => f.Category, StringComparer.Ordinal)
            .Select(g => new AiccQaCategoryRow(
                g.Key, g.Count(), g.Count(x => x.Status == AiccFindingStatuses.Dismissed), (double)g.Count(x => x.Status == AiccFindingStatuses.Dismissed) / g.Count(),
                g.Count(x => !x.QuoteVerified), g.Count(x => x.Status == AiccFindingStatuses.Open)))
            .OrderByDescending(row => row.Raised).ThenBy(row => row.Category, StringComparer.Ordinal).ToList();

        var failureRows = failureCounts
            .Select(pair => new AiccQaRoleFailureRow(
                pair.Key, AiccRoles.Label(pair.Key), pair.Value,
                failureReasons[pair.Key].OrderByDescending(reason => reason.Value).ThenBy(reason => reason.Key, StringComparer.Ordinal).Take(3).Select(reason => $"{reason.Key} ({reason.Value}x)").ToList()))
            .OrderByDescending(row => row.Failures).ThenBy(row => AiccQaReports.RoleRank(row.Role)).ToList();

        var notes = new List<string>
        {
            "Read-only. Nothing here changes a finding, a rule or a review. A recurring conflict is a candidate for an owner clarification or a rulebook edit; a rule that people keep dismissing may be ambiguous or wrong.",
            "A severity conflict is the same place and category rated differently by different reviewers; a category conflict is the same place flagged for different reasons. Duplicates of one issue are merged by the engine and never counted as a conflict.",
        };
        if (!includeQaCases) notes.Add("Planted-defect QA cases are left out (their conflicts are deliberate).");
        if (truncated) notes.Add($"Only the newest {maxFindings} findings were read (Tunables: Findings a report may read), so older conflicts may be missing.");
        if (runs.Count == MaxRuns) notes.Add($"Only the first {MaxRuns} completed reviews of the period were read.");

        return new AiccQaDisagreementReport(
            start, end, skillFilter, includeQaCases, runs.Count, rows.Count, truncated, severityReported, duplicatesMerged, severityConflicts, categoryConflicts,
            ruleRows, categoryRows, failureRows, notes);
    }

    private static string Norm(string? value) => (value ?? "").Trim().ToLowerInvariant();

    private static List<AiccQaConflictRow> AggregateSeverity(IReadOnlyList<FindingRow> rows, int minCount, int top)
    {
        var aggregates = new Dictionary<(string Category, string RuleId), ConflictAgg>();
        var groups = rows.GroupBy(f => (f.AssetVersionId, Anchor: Norm(f.Anchor), f.Category, Quote: Norm(f.Quote)));
        foreach (var cluster in groups)
        {
            if (cluster.Select(item => item.Severity).Distinct(StringComparer.Ordinal).Count() < 2) continue;
            var ordered = cluster.OrderBy(item => AiccQaReports.RoleRank(item.Role)).ThenBy(item => item.Severity, StringComparer.Ordinal).ToList();
            var detail = ordered.Select(item => $"{item.Role}: {item.Severity}").Distinct(StringComparer.Ordinal).ToList();
            var ruleId = cluster.Where(item => !string.IsNullOrWhiteSpace(item.RuleId)).GroupBy(item => item.RuleId!, StringComparer.Ordinal)
                .OrderByDescending(byRule => byRule.Count()).Select(byRule => byRule.Key).FirstOrDefault() ?? "";
            Add(aggregates, (cluster.Key.Category, ruleId), ordered.Select(item => item.Role), string.Join(" vs ", detail),
                new AiccQaConflictExample(cluster.Key.AssetVersionId, ordered[0].Anchor, AiccQaDocs.Clip(ordered[0].Quote, 160), detail));
        }

        return ToRows("severity", aggregates, minCount, top);
    }

    private static List<AiccQaConflictRow> AggregateCategory(IReadOnlyList<FindingRow> rows, int minCount, int top)
    {
        var aggregates = new Dictionary<(string Category, string RuleId), ConflictAgg>();
        var groups = rows.GroupBy(f => (f.AssetVersionId, Anchor: Norm(f.Anchor)));
        foreach (var cluster in groups)
        {
            if (cluster.Key.Anchor.Length == 0) continue;
            if (cluster.Select(item => item.Role).Distinct(StringComparer.Ordinal).Count() < 2) continue;
            var categories = cluster.Select(item => item.Category).Distinct(StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal).ToList();
            if (categories.Count < 2) continue;
            var ordered = cluster.OrderBy(item => AiccQaReports.RoleRank(item.Role)).ThenBy(item => item.Category, StringComparer.Ordinal).ToList();
            var detail = ordered.Select(item => $"{item.Role}: {item.Category}").Distinct(StringComparer.Ordinal).ToList();
            Add(aggregates, (string.Join(" / ", categories), ""), ordered.Select(item => item.Role), string.Join(" | ", detail),
                new AiccQaConflictExample(cluster.Key.AssetVersionId, ordered[0].Anchor, AiccQaDocs.Clip(ordered[0].Quote, 160), detail));
        }

        return ToRows("category", aggregates, minCount, top);
    }

    private static void Add(
        Dictionary<(string Category, string RuleId), ConflictAgg> aggregates, (string Category, string RuleId) key, IEnumerable<string> roles, string pattern, AiccQaConflictExample example)
    {
        if (!aggregates.TryGetValue(key, out var agg)) aggregates[key] = agg = new ConflictAgg();
        agg.Count++;
        foreach (var role in roles) agg.Roles.Add(role);
        agg.Patterns[pattern] = agg.Patterns.GetValueOrDefault(pattern) + 1;
        if (agg.Examples.Count < 3) agg.Examples.Add(example);
    }

    private static List<AiccQaConflictRow> ToRows(string kind, Dictionary<(string Category, string RuleId), ConflictAgg> aggregates, int minCount, int top)
        => aggregates
            .Where(pair => pair.Value.Count >= minCount)
            .OrderByDescending(pair => pair.Value.Count).ThenBy(pair => pair.Key.Category, StringComparer.Ordinal)
            .Take(top)
            .Select(pair => new AiccQaConflictRow(
                kind, pair.Key.Category, string.IsNullOrEmpty(pair.Key.RuleId) ? null : pair.Key.RuleId, pair.Value.Count,
                pair.Value.Roles.OrderBy(role => AiccQaReports.RoleRank(role)).ThenBy(role => role, StringComparer.Ordinal).ToList(),
                pair.Value.Patterns.OrderByDescending(pattern => pattern.Value).ThenBy(pattern => pattern.Key, StringComparer.Ordinal).Take(3).Select(pattern => $"{pattern.Key} ({pattern.Value}x)").ToList(),
                pair.Value.Examples))
            .ToList();
}

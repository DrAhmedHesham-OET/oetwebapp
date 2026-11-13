using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Library;

// Coverage map (F16, AT-X13): a grid of profession x (optional specialty/topic) x skill x difficulty built from the Command Centre assets. Only
// assets that hold an approved, staged or published version count, so a draft, a rejected asset or an unreviewed generation never closes a gap.
// "Generate from gap" returns a prefilled request object and the list of missing cells; the Writing and Speaking factories own generation.

public sealed record AiccLibCoverageCell(
    string Skill, string Profession, string? Topic, string Difficulty, int Approved, int Published, int Total, bool Missing, int Short);

public sealed record AiccLibGapRequest(
    string AgentId, string Skill, string? Profession, string? Topic, string? Difficulty, int Needed, bool CanGenerate, string? Blocker, string Note);

public sealed record AiccLibCoverageOutside(string Skill, string? Profession, string? Topic, string? Difficulty, int Count);

public sealed record AiccLibCoverageReport(
    DateTimeOffset GeneratedAt,
    IReadOnlyList<string> Skills,
    IReadOnlyList<string> Professions,
    IReadOnlyList<string> Difficulties,
    IReadOnlyList<string> Topics,
    int MinPerCell,
    int CellCount,
    int MissingCount,
    int CountedAssets,
    IReadOnlyList<AiccLibCoverageCell> Cells,
    IReadOnlyList<AiccLibGapRequest> Gaps,
    bool GapsTruncated,
    IReadOnlyList<AiccLibCoverageOutside> OutsideGrid);

public interface IAiccLibCoverage
{
    Task<AiccLibCoverageReport> BuildAsync(string? skill, CancellationToken ct);

    /// <summary>The prefilled generation request for one gap. Nothing is created, queued or spent.</summary>
    Task<AiccLibGapRequest> GapRequestAsync(string skill, string? profession, string? topic, string? difficulty, CancellationToken ct);
}

public sealed class AiccLibCoverageService(LearnerDbContext db) : IAiccLibCoverage
{
    private static readonly string[] Counted = [AiccAssetStatuses.Approved, AiccAssetStatuses.Staged, AiccAssetStatuses.Published];

    internal sealed record Row(string Skill, string? Profession, string? Topic, string? Difficulty, bool Published);

    internal sealed record AgentRow(string Id, string Activation, string DisplayName);

    private static string? AgentFor(string skill) => skill switch
    {
        AiccSkills.Writing => AiccAgentTypes.WritingGenerator,
        AiccSkills.Speaking => AiccAgentTypes.SpeakingFactory,
        AiccSkills.Reading => AiccAgentTypes.ReadingFactory,
        AiccSkills.Listening => AiccAgentTypes.ListeningFactory,
        _ => null,
    };

    private static HashSet<string> KeysOf(IEnumerable<string> values)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in values) keys.Add(AiccLibText.NormKey(value));
        return keys;
    }

    public async Task<AiccLibCoverageReport> BuildAsync(string? skill, CancellationToken ct)
    {
        var skills = Tunables.AiccLibCoverageSkills.Value
            .Select(s => s.Trim().ToLowerInvariant()).Where(s => AiccSkills.All.Contains(s, StringComparer.Ordinal)).Distinct(StringComparer.Ordinal).ToList();
        if (!string.IsNullOrWhiteSpace(skill))
        {
            var only = skill.Trim().ToLowerInvariant();
            if (!AiccSkills.All.Contains(only, StringComparer.Ordinal))
                throw ApiException.Validation("aicc_skill_invalid", "Skill must be writing, speaking, reading or listening.");
            skills = [only];
        }

        var professions = Tunables.AiccLibCoverageProfessions.Value.Select(p => p.Trim()).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var difficulties = Tunables.AiccLibCoverageDifficulties.Value.Select(d => d.Trim()).Where(d => d.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var topics = Tunables.AiccLibCoverageTopics.Value.Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var minPerCell = Tunables.AiccLibCoverageMinPerCell.Value;

        var loaded = await db.AiccAssets.AsNoTracking()
            .Where(a => !a.IsArchived && a.AssetType != AiccLibStatuses.QaCaseAssetType && db.AiccAssetVersions.Any(v => v.AssetId == a.Id && Counted.Contains(v.Status)))
            .Select(a => new { a.Skill, a.Profession, a.Topic, a.Difficulty, Published = a.PublishedVersionId != null })
            .ToListAsync(ct);
        var rows = loaded
            .Select(item => new Row(item.Skill, item.Profession, item.Topic, item.Difficulty, item.Published))
            .Where(r => skills.Contains(r.Skill, StringComparer.Ordinal))
            .ToList();

        // Cell counts, keyed by normalised dimensions. An asset lands in exactly one cell, or in "outside the grid" (so it is still visible).
        var professionKeys = KeysOf(professions);
        var difficultyKeys = KeysOf(difficulties);
        var topicKeys = KeysOf(topics);
        var useTopics = topics.Count > 0;

        var counts = new Dictionary<string, (int Approved, int Published)>(StringComparer.Ordinal);
        var outside = new Dictionary<string, AiccLibCoverageOutside>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            var professionKey = AiccLibText.NormKey(row.Profession);
            var difficultyKey = AiccLibText.NormKey(row.Difficulty);
            var topicKey = AiccLibText.NormKey(row.Topic);
            var inGrid = professionKeys.Contains(professionKey) && difficultyKeys.Contains(difficultyKey) && (!useTopics || topicKeys.Contains(topicKey));
            if (inGrid)
            {
                var cellKey = CellKey(row.Skill, professionKey, useTopics ? topicKey : "", difficultyKey);
                counts.TryGetValue(cellKey, out var current);
                counts[cellKey] = row.Published ? (current.Approved, current.Published + 1) : (current.Approved + 1, current.Published);
            }
            else
            {
                var outsideKey = $"{row.Skill}|{professionKey}|{topicKey}|{difficultyKey}";
                outside[outsideKey] = outside.TryGetValue(outsideKey, out var existing)
                    ? existing with { Count = existing.Count + 1 }
                    : new AiccLibCoverageOutside(row.Skill, row.Profession, row.Topic, row.Difficulty, 1);
            }
        }

        var topicAxis = new List<string?>();
        if (useTopics) topicAxis.AddRange(topics.Select(t => (string?)t));
        else topicAxis.Add(null);

        var cells = new List<AiccLibCoverageCell>();
        foreach (var skillName in skills)
        {
            foreach (var profession in professions)
            {
                foreach (var topic in topicAxis)
                {
                    foreach (var difficulty in difficulties)
                    {
                        var lookup = CellKey(skillName, AiccLibText.NormKey(profession), useTopics ? AiccLibText.NormKey(topic) : "", AiccLibText.NormKey(difficulty));
                        counts.TryGetValue(lookup, out var found);
                        var total = found.Approved + found.Published;
                        cells.Add(new AiccLibCoverageCell(skillName, profession, topic, difficulty, found.Approved, found.Published, total,
                            total < minPerCell, Math.Max(0, minPerCell - total)));
                    }
                }
            }
        }

        var missingCells = cells.Where(c => c.Missing).ToList();
        var maxGaps = Tunables.AiccLibCoverageMaxGapsListed.Value;
        var agents = await db.AiccAgents.AsNoTracking().Select(a => new AgentRow(a.Id, a.Activation, a.DisplayName)).ToListAsync(ct);
        var gaps = missingCells.Take(maxGaps)
            .Select(c => BuildGap(agents.FirstOrDefault(g => g.Id == AgentFor(c.Skill)), c.Skill, c.Profession, c.Topic, c.Difficulty, c.Short))
            .ToList();

        return new AiccLibCoverageReport(
            DateTimeOffset.UtcNow, skills, professions, difficulties, topics, minPerCell, cells.Count, missingCells.Count, rows.Count,
            cells, gaps, missingCells.Count > maxGaps,
            outside.Values.OrderByDescending(o => o.Count).Take(100).ToList());
    }

    public async Task<AiccLibGapRequest> GapRequestAsync(string skill, string? profession, string? topic, string? difficulty, CancellationToken ct)
    {
        var chosen = (skill ?? "").Trim().ToLowerInvariant();
        if (!AiccSkills.All.Contains(chosen, StringComparer.Ordinal))
            throw ApiException.Validation("aicc_skill_invalid", "Skill must be writing, speaking, reading or listening.");
        var agentId = AgentFor(chosen) ?? "";
        var agent = await db.AiccAgents.AsNoTracking().Where(a => a.Id == agentId)
            .Select(a => new AgentRow(a.Id, a.Activation, a.DisplayName)).FirstOrDefaultAsync(ct);
        return BuildGap(agent, chosen, AiccLibText.Blank(profession), AiccLibText.Blank(topic), AiccLibText.Blank(difficulty), Tunables.AiccLibCoverageMinPerCell.Value);
    }

    private static string CellKey(string skill, string profession, string topic, string difficulty) => $"{skill}|{profession}|{topic}|{difficulty}";

    private static AiccLibGapRequest BuildGap(AgentRow? agent, string skill, string? profession, string? topic, string? difficulty, int needed)
    {
        var agentId = AgentFor(skill) ?? "";
        var name = agent?.DisplayName ?? agentId;
        string? blocker = null;
        if (agent is null || !string.Equals(agent.Activation, AiccActivation.Active, StringComparison.Ordinal))
        {
            var state = agent is null ? "NOT REGISTERED" : agent.Activation.ToUpperInvariant();
            blocker = $"{name} is {state}: it cannot generate yet. Add this content by hand or wait for the factory.";
        }
        else if (!Tunables.AiccGenerationEnabled.Value)
        {
            blocker = "Paid content generation is switched off ('Run paid content generation' on the Tunables page).";
        }

        var where = string.Join(" / ", new[] { skill, profession, topic, difficulty }.Where(part => !string.IsNullOrWhiteSpace(part)));
        return new AiccLibGapRequest(agentId, skill, profession, topic, difficulty, Math.Max(1, needed), blocker is null, blocker,
            $"Missing approved content for {where}. Generated content counts toward coverage only after review and human approval.");
    }
}

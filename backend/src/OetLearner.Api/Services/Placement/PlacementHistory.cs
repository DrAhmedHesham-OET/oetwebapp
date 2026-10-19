using System.Text.Json;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Placement;

/// <summary>One skill in a history row (Language Systems is never a skill).</summary>
public sealed record PlacementHistorySkill(string Skill, string Status, string? Band, string[]? Range);

/// <summary>How one skill moved since the previous attempt: up, down, same, new
/// (first time measured) or unknown (not measured in the current attempt).</summary>
public sealed record PlacementHistorySkillChange(string Skill, string? PreviousBand, string? Band, string Change);

public sealed record PlacementHistoryDelta(
    string PreviousResultId,
    DateTime PreviousCreatedAt,
    IReadOnlyList<PlacementHistorySkillChange> Skills,
    string? HeadlineChange);

public sealed record PlacementHistoryItem(
    string Id,
    string SessionId,
    string RulesetVersion,
    string Status,
    DateTime CreatedAt,
    string? WordingVersion,
    string? TargetGoal,
    string? Confidence,
    string? HeadlineKind,
    string? HeadlineBand,
    string[]? HeadlineRange,
    IReadOnlyList<PlacementHistorySkill> Skills,
    PlacementHistoryDelta? ChangeSincePrevious,
    string? RetestAdvice,
    bool Processing);

/// <summary>Builds the history list from the stored reports: version, skill
/// profile, confidence, goal and the change since the previous attempt. Rows
/// arrive newest first; each is compared with the next older one. Nothing here
/// converts a level into any exam score.</summary>
public static class PlacementHistoryBuilder
{
    private static readonly string[] SkillOrder = { "RD", "LSN", "SPK", "WRT" };

    private static readonly string[] BandOrder = { "Pre-A1", "A1", "A2", "B1", "B2", "C1", "C2" };

    public static List<PlacementHistoryItem> Build(IReadOnlyList<PlacementResult> rows)
    {
        var parsed = rows.Select(Parse).ToList();
        var items = new List<PlacementHistoryItem>();
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var current = parsed[i];
            PlacementHistoryDelta? delta = null;
            if (i + 1 < rows.Count)
            {
                delta = Compare(rows[i + 1], parsed[i + 1], current);
            }
            items.Add(new PlacementHistoryItem(
                row.Id,
                row.SessionId,
                row.RulesetVersion,
                row.Status,
                row.CreatedAt,
                current.WordingVersion,
                current.Goal,
                current.Confidence,
                current.HeadlineKind,
                current.HeadlineBand,
                current.HeadlineRange,
                current.Skills,
                delta,
                current.RetestAdvice,
                row.Status == "processing"));
        }
        return items;
    }

    private sealed class Summary
    {
        public string? WordingVersion { get; set; }
        public string? Goal { get; set; }
        public string? Confidence { get; set; }
        public string? HeadlineKind { get; set; }
        public string? HeadlineBand { get; set; }
        public string[]? HeadlineRange { get; set; }
        public string? RetestAdvice { get; set; }
        public List<PlacementHistorySkill> Skills { get; } = new();
    }

    private static string? Str(JsonElement el, string name)
        => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    private static string[]? Pair(JsonElement el, string name)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array)
        {
            return null;
        }
        var list = v.EnumerateArray()
            .Where(x => x.ValueKind == JsonValueKind.String)
            .Select(x => x.GetString() ?? string.Empty)
            .ToArray();
        return list.Length == 2 ? list : null;
    }

    private static Summary Parse(PlacementResult row)
    {
        var summary = new Summary();
        try
        {
            using var doc = JsonDocument.Parse(row.ResultJson);
            var root = doc.RootElement;
            summary.WordingVersion = Str(root, "wordingVersion") ?? Str(root, "wording_version");
            summary.Confidence = Str(root, "confidence");
            summary.RetestAdvice = Str(root, "retestAdvice") ?? Str(root, "retest_advice");
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("goal", out var goal))
            {
                summary.Goal = Str(goal, "goal");
            }
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("headline", out var headline))
            {
                summary.HeadlineKind = Str(headline, "kind");
                summary.HeadlineBand = Str(headline, "band");
                summary.HeadlineRange = Pair(headline, "range");
            }
            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("skills", out var skills) && skills.ValueKind == JsonValueKind.Array)
            {
                foreach (var skill in skills.EnumerateArray())
                {
                    var key = Str(skill, "skill");
                    if (key is null) continue;
                    summary.Skills.Add(new PlacementHistorySkill(
                        key, Str(skill, "status") ?? "not_measured", Str(skill, "band"), Pair(skill, "range")));
                }
            }
        }
        catch (JsonException)
        {
            // A stored report that cannot be read still lists (date, status); it just has no summary.
        }
        return summary;
    }

    private static int BandIndex(string? band)
    {
        if (band is null) return -1;
        for (var i = 0; i < BandOrder.Length; i++)
        {
            if (string.Equals(BandOrder[i], band, StringComparison.Ordinal)) return i;
        }
        return -1;
    }

    private static string ChangeOf(string? previous, string? current)
    {
        var p = BandIndex(previous);
        var c = BandIndex(current);
        if (c < 0) return "unknown";
        if (p < 0) return "new";
        if (c > p) return "up";
        return c < p ? "down" : "same";
    }

    private static PlacementHistoryDelta Compare(PlacementResult previousRow, Summary previous, Summary current)
    {
        var changes = new List<PlacementHistorySkillChange>();
        foreach (var key in SkillOrder)
        {
            var before = previous.Skills.FirstOrDefault(s => s.Skill == key && s.Status == "measured")?.Band;
            var after = current.Skills.FirstOrDefault(s => s.Skill == key && s.Status == "measured")?.Band;
            changes.Add(new PlacementHistorySkillChange(key, before, after, ChangeOf(before, after)));
        }

        string? headline = null;
        if (current.HeadlineKind == "indicative_overall")
        {
            var earlier = previous.HeadlineKind == "indicative_overall" ? previous.HeadlineBand : null;
            headline = ChangeOf(earlier, current.HeadlineBand);
        }
        return new PlacementHistoryDelta(previousRow.Id, previousRow.CreatedAt, changes, headline);
    }
}

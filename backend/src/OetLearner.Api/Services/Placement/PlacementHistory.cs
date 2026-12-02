using System.Text.Json;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Placement.Engine;

namespace OetLearner.Api.Services.Placement;

/// <summary>One skill in a history row (Language Systems is never a skill). <c>NotAssessed</c> is true when the
/// skill's stored report says it has no committed result (a response that could not be assessed, or a technical outcome the
/// candidate can retry): the history then says so, exactly like the result page, instead of calling the skill "not measured".</summary>
public sealed record PlacementHistorySkill(string Skill, string Status, string? Band, string[]? Range, bool NotAssessed = false);

/// <summary>How one skill moved since the previous attempt: up, down, same, new
/// (first time measured) or unknown (not measured in the current attempt).</summary>
public sealed record PlacementHistorySkillChange(string Skill, string? PreviousBand, string? Band, string Change);

/// <summary>The change since the previous attempt. <c>Comparable</c> is false when the two attempts cannot
/// honestly be compared (a different routing ruleset, or a result still being assessed); then no skill
/// moved and <c>ComparableNote</c> says why. When only Speaking / Writing were assessed under a different
/// method version, those skills read "unknown" and the note says so, while Reading and Listening
/// (routing unchanged) still compare.</summary>
public sealed record PlacementHistoryDelta(
    string PreviousResultId,
    DateTime PreviousCreatedAt,
    IReadOnlyList<PlacementHistorySkillChange> Skills,
    string? HeadlineChange,
    bool Comparable = true,
    string? ComparableNote = null);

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
    bool Processing,
    string? MethodVersion = null);

/// <summary>Builds the history list from the stored reports: version, skill
/// profile, confidence, goal and the change since the previous attempt. Rows
/// arrive newest first; each is compared with the next older one. Nothing here
/// converts a level into any exam score.</summary>
public static class PlacementHistoryBuilder
{
    private const string LegacyMethod = "2.0.0-beta";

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
                delta = Compare(rows[i + 1], parsed[i + 1], row, current);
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
                row.Status == "processing",
                current.MethodVersion));
        }
        return items;
    }

    private sealed class Summary
    {
        public string? WordingVersion { get; set; }
        /// <summary>The assessment method the result was produced under; a report stored before the
        /// field existed was produced under the five-trait method.</summary>
        public string MethodVersion { get; set; } = LegacyMethod;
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

    /// <summary>The string entries of an array property (a skill's notes), empty when absent.</summary>
    private static List<string> Strings(JsonElement el, string name)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array)
        {
            return new List<string>();
        }
        return v.EnumerateArray()
            .Where(x => x.ValueKind == JsonValueKind.String)
            .Select(x => x.GetString() ?? string.Empty)
            .ToList();
    }

    private static Summary Parse(PlacementResult row)
    {
        var summary = new Summary();
        try
        {
            using var doc = JsonDocument.Parse(row.ResultJson);
            var root = doc.RootElement;
            summary.WordingVersion = Str(root, "wordingVersion") ?? Str(root, "wording_version");
            summary.MethodVersion = Str(root, "methodVersion") ?? Str(root, "method_version") ?? LegacyMethod;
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
                    var notes = Strings(skill, "notes");
                    summary.Skills.Add(new PlacementHistorySkill(
                        key,
                        Str(skill, "status") ?? "not_measured",
                        Str(skill, "band"),
                        Pair(skill, "range"),
                        notes.Any(PlacementLimits.IsNoResultNote)));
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

    private static bool IsProductive(string skill) => skill is "SPK" or "WRT";

    /// <summary>Compare an attempt with the one before it, only where the evidence is comparable: the same
    /// routing ruleset for everything; the same assessment method for Speaking and Writing (Reading and
    /// Listening are scored by the same unchanged rules under every method); neither result still being
    /// assessed, and no skill without an assessed result. A comparison that cannot be made says so instead of
    /// showing an arrow.</summary>
    private static PlacementHistoryDelta Compare(
        PlacementResult previousRow, Summary previous, PlacementResult currentRow, Summary current)
    {
        string? note = null;
        var rulesetsMatch = string.Equals(previousRow.RulesetVersion, currentRow.RulesetVersion, StringComparison.Ordinal);
        var beingAssessed = previousRow.Status == "processing" || currentRow.Status == "processing";
        var awaitingReview = previous.Skills.Any(s => s.NotAssessed) || current.Skills.Any(s => s.NotAssessed);
        var settled = !beingAssessed && !awaitingReview;
        var methodsMatch = string.Equals(previous.MethodVersion, current.MethodVersion, StringComparison.Ordinal);

        if (beingAssessed)
        {
            note = "Not compared yet: a result is still being assessed.";
        }
        else if (awaitingReview)
        {
            note = "Not compared yet: a part of this attempt has no assessed result.";
        }
        else if (!rulesetsMatch)
        {
            note = "Not compared: the earlier attempt used a different placement ruleset.";
        }
        else if (!methodsMatch)
        {
            note = "Speaking and Writing are not compared with the earlier attempt because they were assessed under a different method version.";
        }

        var comparableAll = settled && rulesetsMatch;
        var changes = new List<PlacementHistorySkillChange>();
        foreach (var key in SkillOrder)
        {
            var before = previous.Skills.FirstOrDefault(s => s.Skill == key && s.Status == "measured")?.Band;
            var after = current.Skills.FirstOrDefault(s => s.Skill == key && s.Status == "measured")?.Band;
            var skillComparable = comparableAll && (!IsProductive(key) || methodsMatch);
            changes.Add(new PlacementHistorySkillChange(key, before, after, skillComparable ? ChangeOf(before, after) : "unknown"));
        }

        // The headline blends all four skills, so it is compared only when everything is comparable.
        string? headline = null;
        if (comparableAll && methodsMatch && current.HeadlineKind == "indicative_overall")
        {
            var earlier = previous.HeadlineKind == "indicative_overall" ? previous.HeadlineBand : null;
            headline = ChangeOf(earlier, current.HeadlineBand);
        }
        return new PlacementHistoryDelta(
            previousRow.Id, previousRow.CreatedAt, changes, headline, comparableAll, note);
    }

    /// <summary>Golden cases for the admin self-check: the comparability rule above.</summary>
    internal static (bool Ok, string Detail) SelfCheckComparability()
    {
        static PlacementResult Row(string id, string ruleset, string status, string json) => new()
        {
            Id = id,
            LearnerUserId = "u",
            SessionId = "s_" + id,
            RulesetVersion = ruleset,
            Status = status,
            ResultJson = json,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        };

        static string SkillsJson(string rd, string spk) =>
            "\"skills\":[{\"skill\":\"RD\",\"status\":\"measured\",\"band\":\"" + rd
            + "\"},{\"skill\":\"SPK\",\"status\":\"measured\",\"band\":\"" + spk + "\"}]";

        static string Report(string method, string rd, string spk) =>
            "{\"methodVersion\":\"" + method + "\"," + SkillsJson(rd, spk) + "}";

        static string LegacyReport(string rd, string spk) => "{" + SkillsJson(rd, spk) + "}";

        // Rows arrive newest first; each is compared with the next older one.
        var same = Build(new[]
        {
            Row("b", "2.0.0-beta", "completed", Report("2.1.0-beta", "B2", "B2")),
            Row("a", "2.0.0-beta", "completed", Report("2.1.0-beta", "B1", "B1")),
        })[0].ChangeSincePrevious!;
        var methodShift = Build(new[]
        {
            Row("b", "2.0.0-beta", "completed", Report("2.1.0-beta", "B2", "B2")),
            Row("a", "2.0.0-beta", "completed", LegacyReport("B1", "B1")),
        })[0].ChangeSincePrevious!;
        var rulesetShift = Build(new[]
        {
            Row("b", "2.1.0", "completed", Report("2.1.0-beta", "B2", "B2")),
            Row("a", "2.0.0-beta", "completed", Report("2.1.0-beta", "B1", "B1")),
        })[0].ChangeSincePrevious!;
        var processing = Build(new[]
        {
            Row("b", "2.0.0-beta", "processing", Report("2.1.0-beta", "B2", "B2")),
            Row("a", "2.0.0-beta", "completed", Report("2.1.0-beta", "B1", "B1")),
        })[0].ChangeSincePrevious!;
        var awaitingReview = Build(new[]
        {
            Row("b", "2.0.0-beta", "partial",
                "{\"methodVersion\":\"2.1.0-beta\",\"skills\":[{\"skill\":\"RD\",\"status\":\"measured\",\"band\":\"B2\"},"
                + "{\"skill\":\"SPK\",\"status\":\"insufficient_evidence\",\"notes\":[\"" + PlacementLimits.NotAssessableNote + "\"]}]}"),
            Row("a", "2.0.0-beta", "completed", Report("2.1.0-beta", "B1", "B1")),
        })[0];

        static string Of(PlacementHistoryDelta d, string skill) => d.Skills.First(s => s.Skill == skill).Change;
        var ok = same.Comparable && Of(same, "RD") == "up" && Of(same, "SPK") == "up"
            && methodShift.Comparable && Of(methodShift, "RD") == "up" && Of(methodShift, "SPK") == "unknown" && methodShift.ComparableNote != null
            && !rulesetShift.Comparable && Of(rulesetShift, "RD") == "unknown" && rulesetShift.ComparableNote != null
            && !processing.Comparable && Of(processing, "RD") == "unknown"
            && awaitingReview.ChangeSincePrevious is { Comparable: false } reviewDelta
            && Of(reviewDelta, "RD") == "unknown" && reviewDelta.ComparableNote != null
            && awaitingReview.Skills.First(s => s.Skill == "SPK").NotAssessed;
        return (ok,
            $"same={Of(same, "RD")}/{Of(same, "SPK")}, method shift RD={Of(methodShift, "RD")} SPK={Of(methodShift, "SPK")}, "
            + $"ruleset shift comparable={rulesetShift.Comparable}, processing comparable={processing.Comparable}, "
            + $"not assessed={awaitingReview.Skills.First(s => s.Skill == "SPK").NotAssessed}");
    }
}

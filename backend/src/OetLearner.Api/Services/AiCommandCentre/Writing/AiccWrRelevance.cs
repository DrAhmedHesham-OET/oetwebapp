using System.Text.Json;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

public sealed record AiccWrRelevanceLabel(int N, string Relevance, string? Reason);

/// <summary>A line where the blind reviewer and the author disagree. Level is major (two or more steps apart, for example essential against
/// irrelevant), minor (one step apart) or suggestion (the author gave no label yet).</summary>
public sealed record AiccWrRelevanceDisagreement(int N, string Authored, string Blind, string Level, string? Reason);

public sealed record AiccWrRelevanceReport(
    string Status, string? SkippedReason, string? Provider, string? Model, IReadOnlyList<AiccWrRelevanceLabel> Labels,
    IReadOnlyList<AiccWrRelevanceDisagreement> Disagreements, int Compared, int Agreed, IReadOnlyList<string> LedgerEntryIds);

/// <summary>A person's recorded decision on one disagreement line: keep the author's label (keep_author) or accept the blind reviewer's (accept_reviewer).
/// It is a record beside the version (an <c>AiccDocument</c>), never a change to the version's content or hash: accepting the reviewer still needs the
/// person to change the label in the case-note editor, which creates a new version.</summary>
public sealed record AiccWrRelevanceDecision(int Line, string Decision, string? Note, string DecidedBy, string DecidedByName, DateTimeOffset DecidedAt);

/// <summary>F02 / WRITE-CN-04: a blind reviewer labels each case-note line without seeing the author's labels; any disagreement is flagged for a
/// person to inspect. Pure comparison and reply checking; the model call itself is a job step.</summary>
public static class AiccWrRelevance
{
    public const string StatusCompleted = "completed";
    public const string StatusSkipped = "skipped";
    public const string StatusFailed = "failed";

    public const string LevelMajor = "major";
    public const string DecisionKeepAuthor = "keep_author";
    public const string DecisionAcceptReviewer = "accept_reviewer";

    private static int Rank(string label) => label switch
    {
        AiccWrConstants.RelevanceEssential => 3,
        AiccWrConstants.RelevanceSupporting => 2,
        AiccWrConstants.RelevanceBackground => 1,
        AiccWrConstants.RelevanceIrrelevant => 0,
        _ => -1,
    };

    /// <summary>Problems in a blind-reviewer reply: one valid label per line number it was sent (the fact lines; a section heading is never sent and
    /// needs no label), no invented line numbers.</summary>
    public static IReadOnlyList<string> CheckReply(JsonElement root, IReadOnlyCollection<int> lineNumbers)
    {
        var problems = new List<string>();
        var items = AiccWrJson.Items(root, "labels");
        if (items.Count == 0) return ["The reply has no 'labels' list."];
        var seen = new HashSet<int>();
        foreach (var item in items)
        {
            var n = AiccWrJson.Int(item, "n");
            var relevance = (AiccWrJson.Str(item, "relevance") ?? "").Trim().ToLowerInvariant();
            if (n is null || !lineNumbers.Contains(n.Value)) problems.Add($"A label names the line number '{AiccWrJson.Str(item, "n")}', which is not a case-note line.");
            else if (!seen.Add(n.Value)) problems.Add($"Line {n} is labelled twice.");
            if (!AiccWrConstants.Relevances.Contains(relevance)) problems.Add($"The label '{relevance}' is not essential, supporting, background or irrelevant.");
        }

        foreach (var n in lineNumbers)
            if (!seen.Contains(n)) problems.Add($"Line {n} has no label.");
        return problems.Take(12).ToList();
    }

    public static IReadOnlyList<AiccWrRelevanceLabel> ReadLabels(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return AiccWrJson.Items(doc.RootElement, "labels")
            .Select(i => new AiccWrRelevanceLabel(
                AiccWrJson.Int(i, "n") ?? 0, (AiccWrJson.Str(i, "relevance") ?? "").Trim().ToLowerInvariant(), AiccWrJson.Str(i, "reason")))
            .Where(l => l.N > 0)
            .ToList();
    }

    public static AiccWrRelevanceReport Compare(
        IReadOnlyList<AiccWrNote> authored, IReadOnlyList<AiccWrRelevanceLabel> blind, string? provider, string? model, IReadOnlyList<string> ledgerEntryIds)
    {
        var byN = blind.GroupBy(l => l.N).ToDictionary(g => g.Key, g => g.First());
        var disagreements = new List<AiccWrRelevanceDisagreement>();
        var compared = 0;
        var agreed = 0;
        foreach (var note in authored)
        {
            // A section heading is layout, not a patient fact: it has no relevance to compare.
            if (note.IsHeading) continue;
            if (!byN.TryGetValue(note.N, out var label)) continue;
            if (note.Relevance == AiccWrConstants.RelevanceUnlabelled)
            {
                disagreements.Add(new AiccWrRelevanceDisagreement(note.N, note.Relevance, label.Relevance, "suggestion", label.Reason));
                continue;
            }

            compared++;
            if (label.Relevance == note.Relevance)
            {
                agreed++;
                continue;
            }

            var gap = Math.Abs(Rank(label.Relevance) - Rank(note.Relevance));
            disagreements.Add(new AiccWrRelevanceDisagreement(note.N, note.Relevance, label.Relevance, gap >= 2 ? "major" : "minor", label.Reason));
        }

        return new AiccWrRelevanceReport(StatusCompleted, null, provider, model, blind, disagreements, compared, agreed, ledgerEntryIds);
    }

    public static AiccWrRelevanceReport Skipped(string reason)
        => new(StatusSkipped, reason, null, null, [], [], 0, 0, []);

    public static AiccWrRelevanceReport Failed(string reason, string? provider, string? model, IReadOnlyList<string> ledgerEntryIds)
        => new(StatusFailed, reason, provider, model, [], [], 0, 0, ledgerEntryIds);
}

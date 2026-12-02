using System.Text.Json.Nodes;
using OetLearner.Api.Services.Placement.Engine;

namespace OetLearner.Api.Services.Placement;

/// <summary>
/// The candidate-visible projection of a placement report. A Speaking or Writing skill that has no committed result
/// (still being assessed, a technical outcome, or a response that could not be assessed) has no usable rating: its trait
/// indicators are preliminary, not results. The owner directive of 2026-10-24 is that no unverified trait is presented
/// as a result, so the read paths a candidate (or their app) uses drop those indicators together with the strengths,
/// priorities and retake step they fed, while the skill itself keeps its own honest note. The stored report is
/// untouched: staff still see every rating and every indicator in the response viewer.
/// </summary>
public static class PlacementCandidateView
{
    /// <summary>Sanitised report JSON. Returns the input unchanged when it cannot be read (a stored report is
    /// never lost to a presentation rule).</summary>
    public static string Sanitise(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return json;
        }
        try
        {
            if (JsonNode.Parse(json) is not JsonObject root)
            {
                return json;
            }
            Sanitise(root);
            return root.ToJsonString();
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or ArgumentException or InvalidOperationException)
        {
            return json;
        }
    }

    private static string? Str(JsonObject? element, string name) =>
        element?[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>The productive skills of a report that carry no result, by skill code: still being assessed, a technical
    /// outcome, or a response that could not be assessed.</summary>
    internal static HashSet<string> UnassessedSkills(JsonObject root)
    {
        var queued = new HashSet<string>(StringComparer.Ordinal);
        if (root["skills"] is not JsonArray skills)
        {
            return queued;
        }
        foreach (var entry in skills)
        {
            if (entry is not JsonObject skill) continue;
            var key = Str(skill, "skill");
            if (key is null) continue;
            if (string.Equals(Str(skill, "status"), "measured", StringComparison.Ordinal)) continue;
            if (skill["notes"] is not JsonArray notes) continue;
            foreach (var note in notes)
            {
                if (note is JsonValue value
                    && value.TryGetValue<string>(out var text)
                    && PlacementLimits.IsNoResultNote(text))
                {
                    queued.Add(key);
                    break;
                }
            }
        }
        return queued;
    }

    /// <summary>A report stored before the review step was retired may carry its "queued for human review" note. It is shown as an
    /// honest "could not be assessed" instead: nobody is reviewing it.</summary>
    private static void RewriteLegacyNotes(JsonObject root)
    {
        if (root["skills"] is not JsonArray skills) return;
        foreach (var entry in skills)
        {
            if (entry is not JsonObject skill || skill["notes"] is not JsonArray notes) continue;
            for (var i = 0; i < notes.Count; i++)
            {
                if (notes[i] is JsonValue value && value.TryGetValue<string>(out var text)
                    && string.Equals(text, PlacementLimits.LegacyQueuedNote, StringComparison.Ordinal))
                {
                    notes[i] = PlacementLimits.NotAssessableNote;
                }
            }
        }
    }

    private static void Sanitise(JsonObject root)
    {
        RewriteLegacyNotes(root);
        var queued = UnassessedSkills(root);
        if (queued.Count == 0)
        {
            return;
        }

        // Skill details: no indicator for a skill that has no committed result.
        if (root["subskills"] is JsonArray subskills)
        {
            for (var i = subskills.Count - 1; i >= 0; i--)
            {
                var key = Str(subskills[i] as JsonObject, "skill");
                if (key != null && queued.Contains(key))
                {
                    subskills.RemoveAt(i);
                }
            }
        }

        var prefixes = queued
            .Select(PlacementReportEnricher.SkillName)
            .Select(name => name + ": ")
            .ToList();
        RemoveLinesStartingWith(root, "strengths", prefixes);
        RemoveLinesStartingWith(root, "priorities", prefixes);

        SanitiseMissingEvidenceStep(root, queued);
    }

    private static void RemoveLinesStartingWith(JsonObject root, string property, List<string> prefixes)
    {
        if (root[property] is not JsonArray list) return;
        for (var i = list.Count - 1; i >= 0; i--)
        {
            var text = (list[i] as JsonValue) is { } value && value.TryGetValue<string>(out var s) ? s : null;
            if (text != null && prefixes.Any(prefix => text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            {
                list.RemoveAt(i);
            }
        }
    }

    /// <summary>"Complete the missing evidence" must not ask for a retake of a response that is still being assessed. When
    /// something else is genuinely missing the step stays, naming only those skills.</summary>
    private static void SanitiseMissingEvidenceStep(JsonObject root, HashSet<string> queued)
    {
        if (root["actionPlan"] is not JsonArray plan || root["skills"] is not JsonArray skills) return;

        var missing = new List<string>();
        foreach (var entry in skills)
        {
            if (entry is not JsonObject skill) continue;
            var key = Str(skill, "skill");
            var status = Str(skill, "status");
            if (key is null || status is null) continue;
            if (status is not ("insufficient_evidence" or "not_measured")) continue;
            if (queued.Contains(key)) continue;
            missing.Add(PlacementReportEnricher.SkillName(key));
        }

        for (var i = plan.Count - 1; i >= 0; i--)
        {
            if (plan[i] is not JsonObject step) continue;
            var title = Str(step, "title");
            if (title is null || !string.Equals(title.Trim(), "Complete the missing evidence", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (missing.Count == 0)
            {
                plan.RemoveAt(i);
            }
            else
            {
                step["detail"] = $"Retake the parts that show no level yet ({string.Join(", ", missing)}) so your profile covers all four skills.";
            }
        }
    }
}

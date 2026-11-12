using System.Text.Json;
using System.Text.RegularExpressions;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre;

public sealed record AiccValidationIssue(string Severity, string Category, string Anchor, string Quote, string Explanation);

/// <summary>Deterministic checks that run before any model sees an asset (QA-01, QA-02, role R6). They are generic on purpose: content-specific
/// rules (Writing house style, the 42-item structure, speaker mapping) are added per skill by the milestone that owns them and by the owner's approved
/// rulebooks. A critical or high issue here blocks the version before any paid review.</summary>
public static class AiccCodeValidators
{
    private static readonly Regex Placeholder = new(
        @"\b(TODO|TBD|XXX|lorem ipsum|placeholder text)\b|\[\s*insert\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));

    /// <summary>QA-01: the content must carry something a reviewer can read.</summary>
    public static IReadOnlyList<AiccValidationIssue> Schema(string contentJson)
    {
        var lines = AiccAssetText.Flatten(contentJson);
        return lines.Count == 0
            ? [new AiccValidationIssue(AiccSeverities.Critical, "other", "$", "", "The content has no text or values to review.")]
            : [];
    }

    /// <summary>QA-02: placeholders left in the text and duplicate identifiers.</summary>
    public static IReadOnlyList<AiccValidationIssue> Code(string contentJson)
    {
        var issues = new List<AiccValidationIssue>();
        foreach (var line in AiccAssetText.Flatten(contentJson))
        {
            Match m;
            try
            {
                m = Placeholder.Match(line.Value);
            }
            catch (RegexMatchTimeoutException)
            {
                continue;
            }

            if (m.Success)
                issues.Add(new AiccValidationIssue(AiccSeverities.High, "other", line.Key, m.Value,
                    $"Placeholder text ('{m.Value}') is still in the content."));
        }

        try
        {
            using var doc = JsonDocument.Parse(contentJson);
            FindDuplicateIds(doc.RootElement, "", 0, issues);
        }
        catch (JsonException)
        {
            // Invalid JSON is rejected when the asset is created; nothing more to check here.
        }

        return issues;
    }

    private static void FindDuplicateIds(JsonElement el, string path, int depth, List<AiccValidationIssue> issues)
    {
        if (depth > 32) return;
        if (el.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in el.EnumerateObject())
            {
                if (AiccAssetText.IsPrivate(prop.Name)) continue;
                FindDuplicateIds(prop.Value, path.Length == 0 ? prop.Name : $"{path}.{prop.Name}", depth + 1, issues);
            }
        }
        else if (el.ValueKind == JsonValueKind.Array)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var i = 0;
            foreach (var item in el.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object
                    && item.TryGetProperty("id", out var idEl)
                    && idEl.ValueKind is JsonValueKind.String or JsonValueKind.Number)
                {
                    var id = idEl.ToString();
                    if (!seen.Add(id))
                        issues.Add(new AiccValidationIssue(AiccSeverities.High, "inconsistency", $"{path}[{i}].id", id,
                            $"The identifier '{id}' is used twice in the same list."));
                }

                FindDuplicateIds(item, $"{path}[{i}]", depth + 1, issues);
                i++;
            }
        }
    }
}

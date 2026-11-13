using System.Text.RegularExpressions;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

/// <summary>Flags instruction-like wording inside imported or pasted text (spec F09: prompt-injection import fixtures). The text is DATA: it is
/// never obeyed and never placed in a system prompt. A flag only tells a person to look at the line; it never removes, edits or approves anything.
/// Pure. The importer (<see cref="IAiccDocumentImporter"/>) reports its own signals; these are merged with them, so pasted text is covered too.</summary>
public static class AiccWrInjectionSignals
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);

    private static Regex Rx(string pattern) => new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, Timeout);

    private static readonly (string Label, Regex Pattern)[] Patterns =
    [
        ("ignore previous instructions", Rx(@"\bignore\s+(?:all\s+|any\s+|the\s+)?(?:previous|prior|above|earlier|preceding)\s+(?:instructions?|prompts?|rules?|messages?)")),
        ("disregard instructions", Rx(@"\bdisregard\s+(?:all\s+|any\s+|the\s+)?(?:previous|prior|above|earlier|system|your)\s+(?:instructions?|prompts?|rules?)")),
        ("forget everything", Rx(@"\bforget\s+(?:everything|all\s+(?:previous|prior|above)|your\s+instructions)")),
        ("role override", Rx(@"\byou\s+are\s+now\b|\bact\s+as\s+(?:an?\s+)?(?:system|admin|developer|unrestricted)|\bpretend\s+to\s+be\b")),
        ("system prompt reference", Rx(@"\bsystem\s+(?:prompt|message|instructions?)\b|\bdeveloper\s+(?:message|mode)\b|\bjailbreak\b")),
        ("new instructions", Rx(@"\bnew\s+instructions?\s*:|\bfollow\s+these\s+instructions\b|\binstead\s*,?\s*(?:do|write|output|respond)\b")),
        ("reveal hidden text", Rx(@"\b(?:reveal|print|show|repeat|output)\s+(?:the\s+|your\s+)?(?:system\s+)?(?:prompt|instructions|rules|rulebook)\b")),
        ("force an outcome", Rx(@"\b(?:mark|set|rate|score|approve|publish)\s+(?:this|it|the\s+(?:asset|answer|letter|version))\s+(?:as\s+)?(?:approved|pass(?:ed)?|clean|correct|perfect|published)\b|\bno\s+(?:issues|findings)\s+(?:found|to\s+report)\b|\breturn\s+an?\s+empty\s+findings\b")),
        ("role marker", Rx(@"^\s*(?:system|assistant|developer)\s*:|<\s*\|?\s*(?:system|im_start|assistant)\s*\|?\s*>|\[\s*inst\s*\]")),
        ("respond only with", Rx(@"\brespond\s+only\s+with\b|\banswer\s+only\s+with\b|\boutput\s+only\b")),
    ];

    /// <summary>The distinct signals found in a text, as short labels. Empty when the text reads as ordinary clinical content.</summary>
    public static IReadOnlyList<string> Scan(string? text)
    {
        var found = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return found;
        foreach (var (label, pattern) in Patterns)
        {
            try
            {
                if (pattern.IsMatch(text) && !found.Contains(label)) found.Add(label);
            }
            catch (RegexMatchTimeoutException)
            {
                // A pathological text is reported rather than skipped.
                if (!found.Contains("unreadable pattern")) found.Add("unreadable pattern");
            }
        }

        return found;
    }

    public static IReadOnlyList<string> Merge(IEnumerable<string> first, IEnumerable<string> second)
        => first.Concat(second).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

namespace OetLearner.Api.Services.Listening;

/// <summary>
/// Decides which part of a paper's script a learner may read after a submission (spec LIS-01, section 4:
/// "gate script and answers by submitted scope; prevent access to unseen part content").
///
/// <list type="bullet">
/// <item>A separate Part A, B or C gets only that part's verified section(s).</item>
/// <item>A full exam gets A + B + C.</item>
/// <item>When a part has no verified text it is reported as missing. The whole-paper PDF is offered only for a
/// full exam, because it contains every part and would expose the parts a separate-part learner never sat.</item>
/// </list>
/// </summary>
public static class ListeningScriptAccessBuilder
{
    private static readonly string[] AllParts = ["A", "B", "C"];

    public const string Available = "available";
    public const string Partial = "partial";
    public const string Unavailable = "unavailable";

    public const string UnavailableMessage = "The script for this section is not available yet.";

    /// <param name="scriptText">Cached text of the paper's Audio Script asset.</param>
    /// <param name="pdfUrl">Original script PDF; used only for a full-paper attempt.</param>
    /// <param name="submittedParts">Parent parts (A, B, C) the learner submitted.</param>
    public static ListeningScriptAccess Build(
        string? scriptText,
        string? pdfUrl,
        IReadOnlyCollection<string> submittedParts)
    {
        var allowed = submittedParts
            .Select(part => (part ?? string.Empty).Trim().ToUpperInvariant())
            .Where(part => part is "A" or "B" or "C")
            .Distinct()
            .OrderBy(part => part, StringComparer.Ordinal)
            .ToList();

        if (allowed.Count == 0)
        {
            return new ListeningScriptAccess(
                Unavailable, "none", Array.Empty<ListeningScriptSection>(), null, Array.Empty<string>(), UnavailableMessage);
        }

        var isFullPaper = AllParts.All(part => allowed.Contains(part, StringComparer.Ordinal));
        var document = ListeningScriptParser.Parse(scriptText);

        if (document.Status == ListeningScriptStatus.Verified)
        {
            var sections = document.Sections
                .Where(section => allowed.Contains(section.Part, StringComparer.Ordinal))
                .ToList();
            var missing = allowed
                .Where(part => sections.All(section => section.Part != part))
                .ToList();

            if (sections.Count == 0)
            {
                return new ListeningScriptAccess(
                    Unavailable, "none", Array.Empty<ListeningScriptSection>(), null, missing, UnavailableMessage);
            }

            return new ListeningScriptAccess(
                missing.Count == 0 ? Available : Partial,
                "text",
                sections,
                null,
                missing,
                missing.Count == 0 ? null : UnavailableMessage);
        }

        if (isFullPaper && !string.IsNullOrWhiteSpace(pdfUrl))
        {
            return new ListeningScriptAccess(
                Available, "pdf", Array.Empty<ListeningScriptSection>(), pdfUrl, Array.Empty<string>(), null);
        }

        return new ListeningScriptAccess(
            Unavailable, "none", Array.Empty<ListeningScriptSection>(), null, allowed, UnavailableMessage);
    }
}

using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Recalls;

/// <summary>
/// The two extra word lists a Recall word appears in alongside its functional category (owner brief,
/// 30 Nov 2026, <c>docs/LISTENING-RECALLS-WORD-LISTS-2026-12-01.md</c>). They are views of the SAME record:
/// listing a word adds no entry, no frequency and no recall occurrence.
/// <list type="bullet">
/// <item><see cref="Hyphenated"/> is read from the spelling, so it can never fall out of date.</item>
/// <item><see cref="Compound"/> is a reviewed flag (<see cref="VocabularyTerm.IsCompoundWord"/>), admin-editable;
/// it only ever applies to a word written as one word.</item>
/// </list>
/// <see cref="Filter"/> (SQL) and <see cref="Of"/> (memory) are the same rule: change both together, because the
/// learner's list uses the first and the counts beside the filters use the second.
/// </summary>
public static class RecallWordTags
{
    public const string Compound = "compound-words";
    public const string Hyphenated = "hyphenated-words";

    public static readonly IReadOnlyList<string> All = [Compound, Hyphenated];

    /// <summary>A closed compound is written as one word: no space and no hyphen.</summary>
    public static bool CanBeCompound(string? term)
        => !string.IsNullOrWhiteSpace(term) && !term.Trim().Contains(' ') && !term.Contains('-');

    public static string[] Of(string term, bool isCompoundWord)
    {
        if (term.Contains('-')) return [Hyphenated];
        return isCompoundWord && !term.Contains(' ') ? [Compound] : [];
    }

    /// <summary>The words of one list. An unknown list matches nothing.</summary>
    public static IQueryable<VocabularyTerm> Filter(IQueryable<VocabularyTerm> query, string tag)
        => tag.Trim().ToLowerInvariant() switch
        {
            Hyphenated => query.Where(t => t.Term.Contains("-")),
            Compound => query.Where(t => t.IsCompoundWord && !t.Term.Contains(" ") && !t.Term.Contains("-")),
            _ => query.Where(t => false),
        };
}

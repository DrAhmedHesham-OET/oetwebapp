using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Recalls;

/// <summary>
/// Spellings that were merged into another Recall word ("Headaches" into "Headache"), read from the
/// <c>merged-into:{id}</c> stamp the audit leaves on the archived entry. An import or an admin edit uses this so a
/// merged form is counted on the kept word instead of becoming a second word again.
/// </summary>
public static class RecallMergedForms
{
    private const string Marker = "merged-into:";

    private static string TargetOf(string provenance) => provenance[Marker.Length..].Split(';', 2)[0].Trim();

    /// <summary>
    /// The entry that holds a word's learner data now. A page or an offline queue from before a merge may still name
    /// the merged-away id: its study, bookmark or favourite belongs to the kept word.
    /// </summary>
    public static async Task<string> CurrentIdAsync(LearnerDbContext db, string termId, CancellationToken ct)
    {
        var id = termId;
        for (var hop = 0; hop < 10; hop++)
        {
            var row = await db.VocabularyTerms.AsNoTracking().Where(t => t.Id == id)
                .Select(t => new { t.Status, t.SourceProvenance }).FirstOrDefaultAsync(ct);
            if (row?.Status != "archived" || row.SourceProvenance?.StartsWith(Marker, StringComparison.Ordinal) != true) break;
            id = TargetOf(row.SourceProvenance);
        }

        return id;
    }

    /// <summary>(lower exam code, duplicate key of a merged-away spelling) to the live word it ended up in.</summary>
    public static async Task<Dictionary<(string Exam, string Key), VocabularyTerm>> LoadAsync(
        LearnerDbContext db, CancellationToken ct)
    {
        var archived = await db.VocabularyTerms.AsNoTracking()
            .Where(t => t.Status == "archived" && t.SourceProvenance != null && t.SourceProvenance.StartsWith(Marker))
            .Select(t => new { t.Id, t.Term, t.ExamTypeCode, t.SourceProvenance })
            .ToListAsync(ct);
        var result = new Dictionary<(string Exam, string Key), VocabularyTerm>();
        if (archived.Count == 0) return result;

        var next = archived.ToDictionary(a => a.Id, a => TargetOf(a.SourceProvenance!), StringComparer.Ordinal);
        // A kept word may itself have been merged later: follow the chain to the entry that is still live.
        string Last(string id)
        {
            for (var hop = 0; hop < 10 && next.TryGetValue(id, out var target); hop++) id = target;
            return id;
        }

        var targetIds = archived.Select(a => Last(a.Id)).Distinct().ToList();
        var live = await db.VocabularyTerms.AsNoTracking()
            .Where(t => targetIds.Contains(t.Id) && t.Status != "archived")
            .ToDictionaryAsync(t => t.Id, ct);
        foreach (var a in archived)
        {
            if (live.TryGetValue(Last(a.Id), out var kept))
                result[((a.ExamTypeCode ?? string.Empty).Trim().ToLowerInvariant(), RecallCanonicalSpelling.DuplicateKey(a.Term))] = kept;
        }

        return result;
    }
}

using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.VideoLibrary;

/// <summary>
/// Learner-side read of <see cref="LibraryMembership"/>: the ids of the items another library has added to the libraries a
/// learner holds (their package scopes that are <see cref="VideoVisibilityScopes.LibraryScopes"/>). Medicine learners hold no
/// library scope, so for them this is an empty set and no query runs.
/// </summary>
public static class LibraryMembershipLoader
{
    public static async Task<IReadOnlySet<string>> LoadItemIdsAsync(
        LearnerDbContext db, IReadOnlySet<string>? packageScopes, string itemKind, CancellationToken ct)
    {
        var libraries = HeldLibraries(packageScopes);
        if (libraries.Count == 0) return new HashSet<string>(StringComparer.Ordinal);

        var ids = await db.LibraryMemberships.AsNoTracking()
            .Where(m => m.ItemKind == itemKind && libraries.Contains(m.LibraryScope))
            .Select(m => m.ItemId)
            .ToListAsync(ct);
        return ids.ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The library scopes (FULL_PHYSIOTHERAPY ...) among a learner's package scopes, upper-cased as stored.</summary>
    public static List<string> HeldLibraries(IReadOnlySet<string>? packageScopes)
    {
        var held = new List<string>();
        if (packageScopes is null) return held;
        foreach (var scope in VideoVisibilityScopes.LibraryScopes)
        {
            if (packageScopes.Contains(scope)) held.Add(scope.ToUpperInvariant());
        }
        return held;
    }
}

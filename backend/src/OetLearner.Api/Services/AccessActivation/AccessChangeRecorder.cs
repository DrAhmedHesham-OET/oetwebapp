using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AccessActivation;

/// <summary>
/// One change an admin made to what a learner can reach. <paramref name="Op"/> is added | removed | updated;
/// <paramref name="Area"/> names the affected course, package or content ("Recalls", "Videos", a package name);
/// <paramref name="Text"/> is the candidate-facing sentence ("Added: Recalls - Listening 2024").
/// </summary>
public sealed record AccessChangeEntry(string Op, string Area, string Text);

/// <summary>
/// Records "Your Access Has Been Updated" activations for admin actions that genuinely change a learner's access
/// (owner decision, 20 Oct 2026): content or modules added or removed, a package removed or paused, dates changed.
///
/// <para>
/// Rows are STAGED on the caller's DbContext and persisted by the caller's own SaveChanges, so the notice is in the same
/// transaction as the change. One admin action produces ONE row listing every change in it. Nothing is staged when the
/// action changed nothing (an unchanged re-save, routine content maintenance, an automatically included new video), and an
/// identical change recorded twice within ten minutes is dropped.
/// </para>
/// </summary>
public static class AccessChangeRecorder
{
    /// <summary>The names shown before "and N more".</summary>
    private const int MaxNamesShown = 4;

    /// <summary>Short name for the whole change, used as the item name in the subject, the bell and the popup.</summary>
    public static string Summarise(IReadOnlyList<AccessChangeEntry> entries)
    {
        var areas = entries
            .Select(e => e.Area)
            .Where(area => !string.IsNullOrWhiteSpace(area))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return areas.Count switch
        {
            0 => "your access",
            1 => areas[0],
            2 => $"{areas[0]} and {areas[1]}",
            3 => $"{areas[0]}, {areas[1]} and {areas[2]}",
            _ => $"{entries.Count} changes",
        };
    }

    /// <summary>"A, B, C and 7 more" - never an unbounded list.</summary>
    public static string NameList(IReadOnlyList<string> names)
    {
        var ordered = names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (ordered.Count == 0)
        {
            return "selected items";
        }

        return ordered.Count <= MaxNamesShown
            ? string.Join(", ", ordered)
            : $"{string.Join(", ", ordered.Take(MaxNamesShown))} and {ordered.Count - MaxNamesShown} more";
    }

    /// <summary>
    /// Stages one change row for <paramref name="userId"/>. Returns false (and stages nothing) when there is no change or
    /// the same change was already recorded in the last ten minutes.
    /// </summary>
    public static async Task<bool> StageAsync(
        LearnerDbContext db,
        string userId,
        string trigger,
        IReadOnlyList<AccessChangeEntry> changes,
        TimeProvider clock,
        CancellationToken ct)
    {
        if (changes.Count == 0 || string.IsNullOrWhiteSpace(userId))
        {
            return false;
        }

        var now = clock.GetUtcNow();
        var details = JsonSupport.Serialize(changes);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{userId}|{trigger}|{details}")))[..16].ToLowerInvariant();
        var tenMinuteBucket = now.ToUnixTimeSeconds() / 600;
        var entityId = $"chg-{hash}-{tenMinuteBucket}";
        var dedupeKey = $"{userId}|{LearnerAccessActivationKinds.Change}|{entityId}|v1";

        if (db.LearnerAccessActivations.Local.Any(a => a.DedupeKey == dedupeKey)
            || await db.LearnerAccessActivations.AsNoTracking().AnyAsync(a => a.DedupeKey == dedupeKey, ct))
        {
            return false;
        }

        db.LearnerAccessActivations.Add(new LearnerAccessActivation
        {
            Id = $"laa-{Guid.NewGuid():N}",
            UserId = userId,
            Kind = LearnerAccessActivationKinds.Change,
            EntityId = entityId,
            ActivationVersion = 1,
            DedupeKey = dedupeKey,
            BatchId = $"lab-{Guid.NewGuid():N}",
            Label = LearnerAccessActivationLabels.Updated,
            Trigger = trigger,
            Status = LearnerAccessActivationStatuses.Pending,
            EffectiveAt = now,
            CreatedAt = now,
            DetailsJson = details,
        });
        return true;
    }
}

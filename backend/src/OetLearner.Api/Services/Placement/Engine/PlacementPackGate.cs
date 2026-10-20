using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;

namespace OetLearner.Api.Services.Placement.Engine;

/// <summary>Decides which loaded content packs a NEW attempt may use (the attempt keeps that list for its
/// whole life, so content never changes in the middle of an attempt).</summary>
public interface IPlacementPackGate
{
    /// <summary>Ids of the loaded packs that are switched on right now. A pack is on unless an admin has
    /// switched it off: a FeatureFlags row named by <see cref="PlacementPackLoader.FlagKeyFor"/> with
    /// Enabled = false. An unreadable flag table switches every pack off, so the pilot bank alone serves.</summary>
    Task<List<string>> ActivePackIdsAsync(PlacementSeedBank bank, CancellationToken ct);

    /// <summary>Ids of the loaded packs an admin has switched off (for the admin page).</summary>
    Task<HashSet<string>> SwitchedOffPackIdsAsync(PlacementSeedBank bank, CancellationToken ct);
}

public sealed class EfPlacementPackGate : IPlacementPackGate
{
    private readonly LearnerDbContext _db;
    private readonly ILogger<EfPlacementPackGate> _logger;

    public EfPlacementPackGate(LearnerDbContext db, ILogger<EfPlacementPackGate> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<List<string>> ActivePackIdsAsync(PlacementSeedBank bank, CancellationToken ct)
    {
        var loaded = bank.PackReports
            .Where(r => string.Equals(r.Status, "loaded", StringComparison.Ordinal))
            .Select(r => r.PackId)
            .ToList();
        if (loaded.Count == 0)
        {
            return loaded;
        }

        var off = await ReadSwitchedOffAsync(loaded, ct);
        if (off == null)
        {
            return new List<string>();
        }
        return loaded.Where(id => !off.Contains(id)).ToList();
    }

    public async Task<HashSet<string>> SwitchedOffPackIdsAsync(PlacementSeedBank bank, CancellationToken ct)
    {
        var loaded = bank.PackReports
            .Where(r => string.Equals(r.Status, "loaded", StringComparison.Ordinal))
            .Select(r => r.PackId)
            .ToList();
        if (loaded.Count == 0)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }
        // Unreadable flags read as "everything off" here too, so the page never claims a pack is serving.
        return await ReadSwitchedOffAsync(loaded, ct) ?? new HashSet<string>(loaded, StringComparer.Ordinal);
    }

    /// <summary>The loaded packs whose flag says off; null when the flag table could not be read.</summary>
    private async Task<HashSet<string>?> ReadSwitchedOffAsync(List<string> loaded, CancellationToken ct)
    {
        var keyToPack = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var packId in loaded)
        {
            keyToPack[PlacementPackLoader.FlagKeyFor(packId)] = packId;
        }
        var keys = keyToPack.Keys.ToList();

        try
        {
            // Oldest first, so when a key somehow has two rows the newest one is the one that is kept.
            var rows = await _db.FeatureFlags
                .AsNoTracking()
                .Where(f => keys.Contains(f.Key))
                .OrderBy(f => f.UpdatedAt)
                .Select(f => new { f.Key, f.Enabled })
                .ToListAsync(ct);

            var enabled = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                enabled[row.Key] = row.Enabled;
            }

            var off = new HashSet<string>(StringComparer.Ordinal);
            foreach (var pair in keyToPack)
            {
                if (enabled.TryGetValue(pair.Key, out var isOn) && !isOn)
                {
                    off.Add(pair.Value);
                }
            }
            return off;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Placement pack flags could not be read; the pilot bank alone will serve new attempts.");
            return null;
        }
    }
}

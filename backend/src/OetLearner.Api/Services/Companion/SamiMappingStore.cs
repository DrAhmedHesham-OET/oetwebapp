using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Companion;

/// <summary>
/// Admin corrections to the canonical registry, read on every turn.
///
/// <para>
/// Two kinds of correction, both without a deploy or a prompt edit: a corrected
/// route for a resource id, and an additional wording for an intent id. Both are
/// written only by the audited admin endpoints in
/// <c>SamiQueryBankAdminEndpoints</c>.
/// </para>
/// </summary>
public interface ISamiMappingOverrides
{
    /// <summary>The active admin route for a resource id, or null when there is none.</summary>
    Task<string?> GetRouteOverrideAsync(string resourceId, CancellationToken ct);

    /// <summary>Active admin-added wordings, keyed by intent id.</summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetIntentVariantsAsync(CancellationToken ct);

    /// <summary>A short signature of the active overrides; changes whenever any does.</summary>
    Task<string> GetSignatureAsync(CancellationToken ct);

    /// <summary>Drops the process cache so the next read sees a fresh write.</summary>
    void Invalidate();
}

/// <summary>
/// Reads <see cref="SamiMappingOverride"/> rows through a short process-level
/// cache (60 s). A read failure — including the table not existing yet during the
/// rolling deploy that introduces it — yields "no overrides", never an exception:
/// the static catalog is always a complete, working registry on its own.
/// </summary>
public sealed class SamiMappingStore(
    LearnerDbContext db,
    ILogger<SamiMappingStore> logger) : ISamiMappingOverrides
{
    private static TimeSpan Ttl => TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.SamiMappingCacheSeconds.Value);
    private static TimeSpan FailureTtl => TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.SamiMappingFailureCacheSeconds.Value);

    private sealed record Snapshot(
        IReadOnlyDictionary<string, string> Routes,
        IReadOnlyDictionary<string, IReadOnlyList<string>> Variants,
        string Signature,
        DateTimeOffset LoadedAt,
        TimeSpan Ttl);

    private static readonly Snapshot EmptySnapshot = new(
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase),
        "none",
        DateTimeOffset.MinValue,
        TimeSpan.Zero);

    private static Snapshot? _cached;

    public async Task<string?> GetRouteOverrideAsync(string resourceId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(resourceId)) return null;
        var snapshot = await LoadAsync(ct);
        return snapshot.Routes.TryGetValue(resourceId.Trim(), out var route) ? route : null;
    }

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetIntentVariantsAsync(CancellationToken ct)
        => (await LoadAsync(ct)).Variants;

    public async Task<string> GetSignatureAsync(CancellationToken ct)
        => (await LoadAsync(ct)).Signature;

    public void Invalidate() => _cached = null;

    /// <summary>
    /// A route an admin may map: relative, single leading slash, no scheme, no
    /// protocol-relative form, no whitespace or control characters.
    /// </summary>
    public static bool IsAcceptableRoute(string? route)
    {
        if (string.IsNullOrWhiteSpace(route)) return false;
        var value = route.Trim();
        if (value.Length > 280 || !value.StartsWith('/') || value.StartsWith("//", StringComparison.Ordinal)) return false;
        if (value.Contains("://", StringComparison.Ordinal) || value.Contains('\\')) return false;
        foreach (var c in value)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c)) return false;
        }

        return true;
    }

    private async Task<Snapshot> LoadAsync(CancellationToken ct)
    {
        var current = _cached;
        if (current is not null && DateTimeOffset.UtcNow - current.LoadedAt < current.Ttl) return current;

        try
        {
            var rows = await db.SamiMappingOverrides
                .AsNoTracking()
                .Where(m => m.Active)
                .Select(m => new { m.Kind, m.Key, m.Value, m.UpdatedAt })
                .ToListAsync(ct);

            var routes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var variants = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows.OrderBy(r => r.UpdatedAt))
            {
                if (string.Equals(row.Kind, SamiMappingOverride.KindResourceRoute, StringComparison.Ordinal))
                {
                    // Later rows win; an empty value is a verification stamp, not a route.
                    if (IsAcceptableRoute(row.Value)) routes[row.Key] = row.Value.Trim();
                }
                else if (string.Equals(row.Kind, SamiMappingOverride.KindIntentVariant, StringComparison.Ordinal)
                    && !string.IsNullOrWhiteSpace(row.Value))
                {
                    if (!variants.TryGetValue(row.Key, out var list))
                    {
                        list = new List<string>();
                        variants[row.Key] = list;
                    }

                    list.Add(row.Value.Trim());
                }
            }

            var signature = rows.Count == 0
                ? "none"
                : $"{rows.Count}:{rows.Max(r => r.UpdatedAt.UtcTicks)}";

            var snapshot = new Snapshot(
                routes,
                variants.ToDictionary(p => p.Key, p => (IReadOnlyList<string>)p.Value, StringComparer.OrdinalIgnoreCase),
                signature,
                DateTimeOffset.UtcNow,
                Ttl);
            _cached = snapshot;
            return snapshot;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Sami mapping overrides could not be read; using the static registry only.");
            var snapshot = EmptySnapshot with { LoadedAt = DateTimeOffset.UtcNow, Ttl = FailureTtl };
            _cached = snapshot;
            return snapshot;
        }
    }
}

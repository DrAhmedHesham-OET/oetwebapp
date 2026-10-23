using System.Text.Json;

namespace OetLearner.Api.Services.Companion;

/// <summary>The learner-facing routes the deployed web build actually contains.</summary>
public sealed record SamiRouteManifestSnapshot(
    IReadOnlyList<string> Routes,
    string? BuildId,
    DateTimeOffset FetchedAt,
    string Source);

/// <summary>
/// The live route manifest of the deployed web build.
///
/// <para>
/// A static registry can only be as correct as the day it was written; routes
/// move. The web app publishes the page routes it was built with
/// (<c>/api/sami/route-manifest</c>), and this reads them so a link is withheld —
/// "I cannot verify that page" — instead of sent to a 404, and so the admin
/// self-check can report drift.
/// </para>
///
/// <para>
/// <b>Fail-safe direction.</b> A manifest that cannot be fetched, or is too small
/// to be a real build, answers <c>null</c> ("unknown"), and unknown never blocks a
/// link. Only a manifest that loaded and positively lacks the page does.
/// </para>
/// </summary>
public interface ISamiRouteManifest
{
    /// <summary>True/false when the manifest is loaded and decides; null when unknown.</summary>
    Task<bool?> IsKnownRouteAsync(string path, CancellationToken ct);

    /// <summary>The manifest itself (for the admin self-check), or null when unavailable.</summary>
    Task<SamiRouteManifestSnapshot?> GetAsync(bool forceRefresh, CancellationToken ct);
}

public sealed class SamiRouteManifestClient(
    IHttpClientFactory httpClientFactory,
    PlatformLinkService links,
    ILogger<SamiRouteManifestClient> logger) : ISamiRouteManifest
{
    private static TimeSpan SuccessTtl => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.SamiRouteManifestCacheMinutes.Value);
    private static TimeSpan FailureTtl => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.SamiRouteManifestFailureCacheMinutes.Value);

    // A real build has well over this many learner pages; a smaller manifest is
    // treated as unusable rather than as "everything is missing".
    private const int MinimumPlausibleRoutes = 40;

    private sealed record Cached(SamiRouteManifestSnapshot? Snapshot, DateTimeOffset At, TimeSpan Ttl);

    private static Cached? _cache;

    public async Task<bool?> IsKnownRouteAsync(string path, CancellationToken ct)
    {
        var snapshot = await GetAsync(forceRefresh: false, ct);
        if (snapshot is null || snapshot.Routes.Count < MinimumPlausibleRoutes) return null;
        return Matches(snapshot.Routes, path);
    }

    private static int _refreshing;

    public async Task<SamiRouteManifestSnapshot?> GetAsync(bool forceRefresh, CancellationToken ct)
    {
        var cached = _cache;
        if (!forceRefresh && cached is not null)
        {
            // Never make a learner's chat turn wait on the web app: a stale answer is
            // returned at once and refreshed in the background.
            if (DateTimeOffset.UtcNow - cached.At >= cached.Ttl
                && Interlocked.CompareExchange(ref _refreshing, 1, 0) == 0)
            {
                _ = Task.Run(async () =>
                {
                    try { await FetchAsync(CancellationToken.None); }
                    finally { Interlocked.Exchange(ref _refreshing, 0); }
                });
            }

            return cached.Snapshot;
        }

        return await FetchAsync(ct);
    }

    private async Task<SamiRouteManifestSnapshot?> FetchAsync(CancellationToken ct)
    {
        SamiRouteManifestSnapshot? fetched = null;
        try
        {
            var url = links.BuildWebUrl("/api/sami/route-manifest");
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(4));

                var client = httpClientFactory.CreateClient("SamiRouteManifest");
                using var response = await client.GetAsync(uri, timeout.Token);
                if (response.IsSuccessStatusCode)
                {
                    var body = await response.Content.ReadAsStringAsync(timeout.Token);
                    fetched = Parse(body, uri.Host);
                }
                else
                {
                    logger.LogInformation("Sami route manifest returned HTTP {Status}.", (int)response.StatusCode);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogInformation(ex, "Sami route manifest could not be fetched; route verification is skipped.");
        }

        _cache = new Cached(fetched, DateTimeOffset.UtcNow, fetched is null ? FailureTtl : SuccessTtl);
        return fetched;
    }

    internal static SamiRouteManifestSnapshot? Parse(string json, string source)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("routes", out var routesElement)
                || routesElement.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var routes = new List<string>();
            foreach (var item in routesElement.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } route)
                {
                    routes.Add(route);
                }
            }

            var buildId = root.TryGetProperty("buildId", out var build) && build.ValueKind == JsonValueKind.String
                ? build.GetString()
                : null;

            return new SamiRouteManifestSnapshot(routes, buildId, DateTimeOffset.UtcNow, source);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Does <paramref name="path"/> (query and fragment ignored) match one of the
    /// manifest routes? Dynamic segments (<c>[id]</c>) match one segment,
    /// catch-alls (<c>[...slug]</c>, <c>[[...slug]]</c>) match the rest.
    /// </summary>
    public static bool Matches(IReadOnlyList<string> routes, string path)
    {
        var clean = path;
        var cut = clean.IndexOfAny(['?', '#']);
        if (cut >= 0) clean = clean[..cut];
        if (clean.Length > 1) clean = clean.TrimEnd('/');
        if (clean.Length == 0) clean = "/";

        var target = clean.Split('/', StringSplitOptions.RemoveEmptyEntries);

        foreach (var route in routes)
        {
            var pattern = route.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (SegmentsMatch(pattern, target)) return true;
        }

        return false;
    }

    private static bool SegmentsMatch(string[] pattern, string[] target)
    {
        for (var i = 0; i < pattern.Length; i++)
        {
            var segment = pattern[i];
            if (segment.StartsWith("[[...", StringComparison.Ordinal) || segment.StartsWith("[...", StringComparison.Ordinal))
            {
                return true;
            }

            if (i >= target.Length) return false;

            if (segment.StartsWith('[') && segment.EndsWith(']')) continue;

            if (!string.Equals(segment, target[i], StringComparison.OrdinalIgnoreCase)) return false;
        }

        return pattern.Length == target.Length;
    }
}

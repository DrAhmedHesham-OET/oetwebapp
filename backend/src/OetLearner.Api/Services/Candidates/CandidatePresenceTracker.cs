using System.Collections.Concurrent;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Candidates;

/// <summary>
/// Expiring last-seen state for signed-in learners' visible Web App tabs. One live API process serves the site, so process memory
/// is the cache: nothing here is durable, and after a release the count refills within one signal interval.
/// Counts distinct learner ids, so two tabs or two devices are one member.
/// </summary>
public sealed class CandidatePresenceTracker(TimeProvider clock)
{
    private sealed record Seen(DateTimeOffset LastSeen, DateTimeOffset? LastInteraction, bool Practising);

    public sealed record Snapshot(int Online, int ActiveRecently, int Practising, DateTimeOffset At, IReadOnlySet<string> OnlineIds);

    private static readonly TimeSpan StateLifetime = TimeSpan.FromMinutes(40);
    private static readonly TimeSpan PersistEvery = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan SampleEvery = TimeSpan.FromMinutes(5);
    private const int SamplesKept = 288; // 24 hours of 5-minute samples

    private readonly ConcurrentDictionary<(string User, string Session), Seen> _sessions = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _persistedAt = new();
    private readonly Queue<(DateTimeOffset At, int Online)> _history = new();
    private readonly object _historyLock = new();
    private DateTimeOffset _lastSample = DateTimeOffset.MinValue;
    private IReadOnlySet<string> _historyExclusions = new HashSet<string>();

    /// <summary>The test accounts the 24-hour history leaves out; refreshed each time Admin reads the live counters.</summary>
    public void ExcludeFromHistory(IReadOnlySet<string> ids) => _historyExclusions = ids;

    /// <summary>Records one signal. True when the caller should also write the learner's last-active time (at most every 5 minutes).</summary>
    public bool Beat(string userId, string sessionId, bool interacted, bool practising)
    {
        var now = clock.GetUtcNow();
        _sessions.AddOrUpdate(
            (userId, sessionId),
            _ => new Seen(now, interacted ? now : null, practising),
            (_, previous) => new Seen(now, interacted ? now : previous.LastInteraction, practising));

        var persist = !_persistedAt.TryGetValue(userId, out var at) || now - at >= PersistEvery;
        if (persist) _persistedAt[userId] = now;

        lock (_historyLock)
        {
            if (now - _lastSample >= SampleEvery)
            {
                _lastSample = now;
                _history.Enqueue((now, Read(_historyExclusions).Online));
                while (_history.Count > SamplesKept) _history.Dequeue();
            }
        }
        return persist;
    }

    public Snapshot Read(IReadOnlySet<string> excludedIds)
    {
        var now = clock.GetUtcNow();
        var onlineCutoff = now.AddSeconds(-Tunables.PresenceOnlineWindowSeconds.Value);
        var activeCutoff = now.AddMinutes(-Tunables.PresenceActiveWindowMinutes.Value);
        var staleCutoff = now - StateLifetime;

        var online = new HashSet<string>(StringComparer.Ordinal);
        var active = new HashSet<string>(StringComparer.Ordinal);
        var practising = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (key, seen) in _sessions)
        {
            if (seen.LastSeen < staleCutoff)
            {
                _sessions.TryRemove(key, out _);
                continue;
            }
            if (excludedIds.Contains(key.User)) continue;
            if (seen.LastSeen >= onlineCutoff)
            {
                online.Add(key.User);
                if (seen.Practising) practising.Add(key.User);
            }
            if (seen.LastInteraction is { } interaction && interaction >= activeCutoff) active.Add(key.User);
        }

        return new Snapshot(online.Count, active.Count, practising.Count, now, online);
    }

    public IReadOnlyList<(DateTimeOffset At, int Online)> History()
    {
        lock (_historyLock) return _history.ToList();
    }
}

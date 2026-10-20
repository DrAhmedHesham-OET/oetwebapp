using System.Collections.Concurrent;

namespace OetLearner.Api.Services.Placement.Engine;

/// <summary>
/// In-process, sliding-window event counters for the placement test's launch alerts (owner closure
/// specification, section 18.3): placement 5xx rate, technical-media rate, rejected-upload clusters and
/// the browser-reported failure counts. Counts only - no ids, no audio, no candidate text.
///
/// <para>
/// The counters live in this process, so they restart with a deploy and are per blue/green slot. They are
/// alert signals ("is something wrong right now"), not an audit trail: durable facts (submission and
/// rating times, technical exclusions, upload attempts) are stored on the session itself. Admin &gt;
/// Placement shows which window each figure covers.
/// </para>
/// </summary>
public static class PlacementOpsMetrics
{
    /// <summary>Every request that reached a placement endpoint (the 5xx-rate denominator).</summary>
    public const string Request = "request";

    /// <summary>A placement request that ended in a server error (HTTP 500 or above).</summary>
    public const string Request5xx = "request_5xx";

    /// <summary>A Speaking recording the server refused as an unsupported format. The native engine
    /// answers HTTP 400 for this (the former engine's 415); it should be zero.</summary>
    public const string UploadRejectedFormat = "upload_rejected_format";

    /// <summary>A Speaking recording the server stored.</summary>
    public const string UploadStored = "upload_stored";

    /// <summary>A Listening / Reading / Language Systems unit handed to a candidate (the
    /// technical-media denominator).</summary>
    public const string UnitDelivered = "unit_delivered";

    /// <summary>A unit the browser could not play and the engine excluded and replaced.</summary>
    public const string MediaTechnical = "media_technical";

    /// <summary>The engine refused a new session because its readiness gate was closed.</summary>
    public const string NotReady = "not_ready";

    private static readonly TimeSpan Retention = TimeSpan.FromHours(2);
    private const int HardCap = 200_000;

    private static readonly ConcurrentQueue<(long Ticks, string Kind)> Events = new();
    private static long _lastTrimTicks;

    public static void Record(string kind) => Record(kind, DateTimeOffset.UtcNow);

    public static void Record(string kind, DateTimeOffset at)
    {
        Events.Enqueue((at.UtcTicks, kind));
        TrimIfDue(at);
    }

    /// <summary>Events of one kind inside the trailing window.</summary>
    public static int Count(string kind, TimeSpan window, DateTimeOffset now)
    {
        var cutoff = (now - window).UtcTicks;
        var count = 0;
        foreach (var entry in Events)
        {
            if (entry.Ticks >= cutoff && string.Equals(entry.Kind, kind, StringComparison.Ordinal))
            {
                count++;
            }
        }
        return count;
    }

    /// <summary>Browser telemetry events are counted under "client:" + type.</summary>
    public static string ClientKind(string type) => "client:" + type;

    private static void TrimIfDue(DateTimeOffset now)
    {
        var last = Interlocked.Read(ref _lastTrimTicks);
        if (now.UtcTicks - last < TimeSpan.FromMinutes(1).Ticks)
        {
            return;
        }
        if (Interlocked.CompareExchange(ref _lastTrimTicks, now.UtcTicks, last) != last)
        {
            return;
        }

        var cutoff = (now - Retention).UtcTicks;
        while (Events.TryPeek(out var head) && head.Ticks < cutoff)
        {
            Events.TryDequeue(out _);
        }
        while (Events.Count > HardCap && Events.TryDequeue(out _))
        {
        }
    }
}

/// <summary>Counts every placement request and every server error on the placement endpoints, for the
/// launch alert "more than 2 percent of placement requests fail over 10 minutes". It sits inside the
/// enabled/beta filter, so a request refused as "not available yet" is not counted, and it rethrows so the
/// platform's error handling is unchanged.</summary>
public sealed class PlacementMetricsFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        PlacementOpsMetrics.Record(PlacementOpsMetrics.Request);
        try
        {
            return await next(context);
        }
        catch (ApiException ex) when (ex.StatusCode >= 500)
        {
            PlacementOpsMetrics.Record(PlacementOpsMetrics.Request5xx);
            if (string.Equals(ex.ErrorCode, "placement_not_ready", StringComparison.Ordinal))
            {
                PlacementOpsMetrics.Record(PlacementOpsMetrics.NotReady);
            }
            throw;
        }
        catch (ApiException)
        {
            // A 4xx is the caller's mistake (or an expected refusal), not a server failure.
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            PlacementOpsMetrics.Record(PlacementOpsMetrics.Request5xx);
            throw;
        }
    }
}

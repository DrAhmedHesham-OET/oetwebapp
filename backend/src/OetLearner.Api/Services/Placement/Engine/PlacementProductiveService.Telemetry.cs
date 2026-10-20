namespace OetLearner.Api.Services.Placement.Engine;

// Browser-reported telemetry (owner closure specification, section 13): the failures only the candidate's
// browser can see - a denied microphone, a failed upload, an autosave that did not reach the server, a
// timer auto-submit. Counters and codes only: never audio, never candidate text, never a free-form string.

public sealed partial class PlacementProductiveService
{
    private const int MaxClientEventKeys = 40;
    private const int MaxClientEventsPerCall = 20;
    private const int MaxClientEventCount = 100_000;
    private const int MaxClientCodeLength = 40;

    /// <summary>The event types the browser may report; anything else is ignored. Keep in step with
    /// <c>reportPlacementEvent</c> in lib/api/placement.ts.</summary>
    public static readonly string[] ClientEventTypes =
    {
        "readiness_result", "mic_denied", "mic_quiet", "mic_clipping", "recorder_unsupported",
        "upload_failed", "upload_retry", "prompt_audio_failed", "autosave_error", "auto_submit",
        "slow_request", "resume_server_wins", "leave_confirm",
    };

    /// <summary>A machine code made of lower-case letters, digits and "_.:-" only, at most 40 characters;
    /// null when there is nothing safe to keep.</summary>
    private static string? CleanClientCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var chars = new List<char>(MaxClientCodeLength);
        foreach (var ch in code.Trim().ToLowerInvariant())
        {
            if (chars.Count >= MaxClientCodeLength) break;
            if (char.IsAsciiLetterOrDigit(ch) || ch is '_' or '.' or ':' or '-')
            {
                chars.Add(ch);
            }
        }
        return chars.Count == 0 ? null : new string(chars.ToArray());
    }

    /// <summary>Count a batch of browser events: always into the process counters used by the launch
    /// alerts, and - when the session is known - into the session's own counters for the reviewer. The
    /// caller has already checked that the session belongs to the caller. Never throws for a counter
    /// problem: telemetry must not break the candidate's flow.</summary>
    public async Task RecordClientEventsAsync(
        string? sessionId,
        IReadOnlyList<PlacementClientEvent> events,
        CancellationToken ct)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var raw in events.Take(MaxClientEventsPerCall))
        {
            var type = (raw.Type ?? string.Empty).Trim();
            if (Array.IndexOf(ClientEventTypes, type) < 0) continue;

            PlacementOpsMetrics.Record(PlacementOpsMetrics.ClientKind(type));

            var code = CleanClientCode(raw.Code);
            var key = code == null ? type : type + ":" + code;
            counts[key] = counts.TryGetValue(key, out var seen) ? seen + 1 : 1;

            _logger.LogInformation(
                "Placement client event {Type} code {Code} module {Module} value {Value} session {SessionId}",
                type, code ?? "-", CleanClientCode(raw.Module) ?? "-", raw.Value ?? 0, sessionId ?? "-");
        }

        if (string.IsNullOrWhiteSpace(sessionId) || counts.Count == 0) return;

        try
        {
            await MutateIfAsync(
                sessionId,
                s =>
                {
                    var changed = false;
                    foreach (var pair in counts)
                    {
                        if (!s.ClientEvents.TryGetValue(pair.Key, out var existing))
                        {
                            if (s.ClientEvents.Count >= MaxClientEventKeys) continue;
                            existing = 0;
                        }
                        s.ClientEvents[pair.Key] = Math.Min(existing + pair.Value, MaxClientEventCount);
                        changed = true;
                    }
                    return changed;
                },
                ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Could not store the placement client events for session {SessionId}", sessionId);
        }
    }
}

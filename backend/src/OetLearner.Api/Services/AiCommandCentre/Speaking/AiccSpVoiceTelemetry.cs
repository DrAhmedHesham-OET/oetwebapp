using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Services.Speaking;

namespace OetLearner.Api.Services.AiCommandCentre.Speaking;

// Learner live-voice evidence (final engineer handoff 10 Dec 2026, S3): what the server and the provider themselves recorded about a LEARNER's real-audio Speaking
// session, read back for an administrator. Never the transcript or the audio; only the provider route, the provider's own echo of its model and voice, the
// endpoint host, the fallback legs and the provider-billed seconds. Read-only: nothing is written and no provider is called. The recording happens in
// LiveVoiceService (the mint row when a provider session is created, the usage report when the browser closes it).

/// <summary>One provider session the server created for this Speaking session (a second one means the first provider did not serve to the end).</summary>
public sealed record AiccSpVoiceLeg(string Provider, string Model, string? EndpointHost, string? RequestedVoice, DateTimeOffset MintedAt, string? FundingSource = null, string? MintEchoModel = null, string? MintEchoVoice = null);

/// <summary>The browser's usage report for one provider: the provider's own echo of its model and voice and the seconds it billed.</summary>
public sealed record AiccSpVoiceUsage(
    string Provider, string? RequestedModel, string? ProviderModel, string? ProviderVoice, string? ProviderEvent, string Basis, int Responses,
    long InputTokens, long OutputTokens, long CachedInputTokens, long InputAudioTokens, long OutputAudioTokens, double BilledSeconds, DateTimeOffset? ReportedAt,
    string? ProviderEventTypes = null);

public sealed record AiccSpVoiceSession(
    string SessionId, DateTimeOffset FirstAt, DateTimeOffset LastAt, double ConnectedSeconds, int Turns, IReadOnlyList<AiccSpVoiceLeg> Legs,
    IReadOnlyList<AiccSpVoiceUsage> Usage, bool FellBack, IReadOnlyList<string> Missing);

public sealed record AiccSpVoiceReport(DateTimeOffset Since, IReadOnlyList<AiccSpVoiceSession> Items, string Note);

public static class AiccSpVoiceTelemetry
{
    public const string Note =
        "Connected seconds run from the first provider session to the last saved turn (an estimate of what the app thinks was connected). Billed seconds are the provider's own "
        + "figure (session.closed usage.seconds) and exist only when the browser reported them. Price both on the Cost breakdown page. No transcript or audio is returned.";

    /// <summary>What a reader still cannot say about a session, in plain words. Pure.</summary>
    public static IReadOnlyList<string> MissingFor(IReadOnlyList<AiccSpVoiceLeg> legs, IReadOnlyList<AiccSpVoiceUsage> usage)
    {
        var missing = new List<string>();
        if (legs.Count == 0) missing.Add("No provider-session record (never minted by this server, or wiped by the retention sweep).");
        else if (legs.Any(l => string.IsNullOrEmpty(l.EndpointHost))) missing.Add("The endpoint host was not recorded (the session predates the 8 Dec 2026 evidence fields).");
        if (usage.Count == 0) missing.Add("No usage report from the browser (the page closed before it could send one).");
        else
        {
            // The provider's own echo counts whether the browser saw it on the realtime channel or the server read it in the provider's answer to the create call.
            if (usage.All(u => string.IsNullOrEmpty(u.ProviderModel)) && legs.All(l => string.IsNullOrEmpty(l.MintEchoModel))) missing.Add("The provider did not echo its own model name.");
            if (usage.All(u => string.IsNullOrEmpty(u.ProviderVoice)) && legs.All(l => string.IsNullOrEmpty(l.MintEchoVoice))) missing.Add("The provider did not echo its own voice name.");
            if (usage.All(u => u.BilledSeconds <= 0)) missing.Add("No provider-billed seconds were reported, so the provider-billed cost cannot be stated, only the app's connected-time estimate.");
        }

        return missing;
    }

    /// <summary>One session, or the most recent <paramref name="limit"/> sessions since <paramref name="since"/> when no session is named.</summary>
    public static async Task<AiccSpVoiceReport> LoadAsync(LearnerDbContext db, string? sessionId, DateTimeOffset since, int limit, CancellationToken ct)
    {
        limit = Math.Clamp(limit, 1, 100);
        var turns = db.SpeakingPatientTurns.AsNoTracking();
        List<string> ids;
        if (!string.IsNullOrWhiteSpace(sessionId))
            ids = [sessionId.Trim()];
        else
            ids = await turns.Where(t => t.Role == LiveVoiceService.LiveVoiceSessionRole && t.CreatedAt >= since)
                .GroupBy(t => t.SessionId).Select(g => new { Id = g.Key, Last = g.Max(t => t.CreatedAt) })
                .OrderByDescending(x => x.Last).Take(limit).Select(x => x.Id).ToListAsync(ct);

        var rows = await turns.Where(t => ids.Contains(t.SessionId) && (t.Role == LiveVoiceService.LiveVoiceSessionRole || t.Role == LiveVoiceService.LiveVoiceUsageRole))
            .OrderBy(t => t.CreatedAt).Select(t => new { t.SessionId, t.Role, t.Text, t.ResponseJson, t.CreatedAt }).ToListAsync(ct);
        // Counts and times only: the text of a turn is the conversation and is never selected.
        var turnStats = await turns.Where(t => ids.Contains(t.SessionId) && t.Role == LiveVoiceService.LiveVoiceTurnRole)
            .GroupBy(t => t.SessionId).Select(g => new { Id = g.Key, Count = g.Count(), Last = g.Max(t => t.CreatedAt) }).ToListAsync(ct);
        var statBySession = turnStats.ToDictionary(x => x.Id, StringComparer.Ordinal);

        var items = new List<AiccSpVoiceSession>();
        foreach (var id in ids)
        {
            var mine = rows.Where(r => r.SessionId == id).ToList();
            var legs = new List<AiccSpVoiceLeg>();
            var usage = new List<AiccSpVoiceUsage>();
            foreach (var row in mine)
            {
                var (provider, model) = SplitLabel(row.Text);
                JsonElement root;
                try
                {
                    using var doc = JsonDocument.Parse(row.ResponseJson);
                    root = doc.RootElement.Clone();
                }
                catch (JsonException)
                {
                    continue;
                }

                if (root.ValueKind != JsonValueKind.Object) continue;
                if (row.Role == LiveVoiceService.LiveVoiceSessionRole)
                    legs.Add(new AiccSpVoiceLeg(Str(root, "provider") ?? provider, Str(root, "model") ?? model, Str(root, "endpointHost"), Str(root, "requestedVoice"), row.CreatedAt, FundingText(root), Str(root, "mintEchoModel"), Str(root, "mintEchoVoice")));
                else
                    usage.Add(new AiccSpVoiceUsage(
                        Str(root, "provider") ?? provider, Str(root, "requestedModel"), Str(root, "providerModel"), Str(root, "providerVoice"), Str(root, "providerEvent"),
                        Str(root, "basis") ?? "sum", (int)Math.Min(int.MaxValue, Num(root, "responses")), (long)Num(root, "inputTokens"), (long)Num(root, "outputTokens"),
                        (long)Num(root, "cachedInputTokens"), (long)Num(root, "inputAudioTokens"), (long)Num(root, "outputAudioTokens"), Num(root, "billedSeconds"),
                        root.TryGetProperty("reportedAt", out var at) && at.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(at.GetString(), out var parsed) ? parsed : null,
                        Str(root, "providerEventTypes")));
            }

            if (legs.Count == 0 && usage.Count == 0 && !statBySession.ContainsKey(id)) continue;
            var first = mine.Count > 0 ? mine[0].CreatedAt : DateTimeOffset.MinValue;
            var last = mine.Count > 0 ? mine[^1].CreatedAt : first;
            statBySession.TryGetValue(id, out var stat);
            if (stat is not null && stat.Last > last) last = stat.Last;
            if (first == DateTimeOffset.MinValue) first = last;
            var fellBack = legs.Select(l => l.Provider).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1;
            items.Add(new AiccSpVoiceSession(id, first, last, Math.Max(0, Math.Round((last - first).TotalSeconds, 1)), stat?.Count ?? 0, legs, usage, fellBack, MissingFor(legs, usage)));
        }

        return new AiccSpVoiceReport(since, items, Note);
    }

    private static (string Provider, string Model) SplitLabel(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return ("unknown", "unknown");
        var sep = text.IndexOf(':');
        return sep > 0 ? (text[..sep].Trim().ToLowerInvariant(), text[(sep + 1)..].Trim()) : (text.Trim().ToLowerInvariant(), "unknown");
    }

    /// <summary>Masked funding account of one session ("label …1234 (priority|failover)"), or null when the funding pool was off.</summary>
    private static string? FundingText(JsonElement root)
    {
        var label = Str(root, "fundingLabel");
        if (string.IsNullOrWhiteSpace(label)) return null;
        var text = $"{label} {Str(root, "fundingKeyHint")}".Trim();
        var reason = Str(root, "fundingReason");
        return string.IsNullOrWhiteSpace(reason) ? text : $"{text} ({reason})";
    }

    private static string? Str(JsonElement root, string name)
        => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString()!.Trim() : null;

    private static double Num(JsonElement root, string name)
        => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var n) && n > 0 ? n : 0d;
}

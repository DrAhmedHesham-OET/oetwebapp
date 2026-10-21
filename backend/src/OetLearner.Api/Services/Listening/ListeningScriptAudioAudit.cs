using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.Rulebook;

namespace OetLearner.Api.Services.Listening;

// ═════════════════════════════════════════════════════════════════════════════
// Script-against-audio audit (owner brief, 21 Oct 2026: "a complete, honest, verifiable 37/37 Listening audit").
//
// A supplied script is only as good as its match with the audio it is shown beside. The structural audit (the integrity
// report) proves a script is readable and splits into parts; this one measures, section by section, how closely the
// script text matches what is actually spoken in the paper's own audio, using the platform's Whisper recogniser as an
// independent reader. It changes nothing: it stores the recogniser's text (so it is never paid for twice) and one audit
// event per paper with the figures, and flags a section whose script and audio disagree for a person to look at.
//
// It audits real scripts only. A transcript written from the audio is checked against the same recogniser before it is
// stored (ListeningScriptTranscriptionService), so auditing it again would measure nothing new.
// ═════════════════════════════════════════════════════════════════════════════

/// <summary>How one audio section compares with the script text shown for it.</summary>
public sealed record ListeningScriptAudioAuditSection(
    string AudioSection,
    string? ScriptSection,
    int AudioSeconds,
    int AudioWords,
    int ScriptWords,
    double? Agreement,
    double? LengthRatio,
    string Verdict,
    IReadOnlyList<string> Flags);

public sealed record ListeningScriptAudioAuditReport(
    string PaperId,
    string Title,
    string ScriptStatus,
    int AuditRevision,
    string Verdict,
    IReadOnlyList<ListeningScriptAudioAuditSection> Sections);

public interface IListeningScriptAudioAuditService
{
    /// <summary>Papers with a real script whose audio has not been audited at the current revision.</summary>
    Task<IReadOnlyList<string>> FindPapersAsync(CancellationToken ct);

    /// <summary>Audits one paper; null when the platform has no Whisper credentials or a section could not be read yet.</summary>
    Task<ListeningScriptAudioAuditReport?> AuditPaperAsync(string paperId, CancellationToken ct);
}

public sealed class ListeningScriptAudioAuditService(
    LearnerDbContext db,
    IFileStorage storage,
    IDirectAiCallRecorder recorder,
    IListeningWhisperClient whisper,
    TimeProvider clock,
    ILogger<ListeningScriptAudioAuditService> logger) : IListeningScriptAudioAuditService
{
    /// <summary>Bump to audit every paper again.</summary>
    internal const int AuditRevision = 1;

    internal const string ActorId = "system:listening-script-audit";
    internal const string TextAction = "listening.script.whisper_text";
    internal const string CallAction = "listening.script.audit_call";
    internal const string AuditAction = "listening.script.audio_audit";

    private const string PromptLabel = "lst-audit.v1";
    private const decimal WhisperUsdPerMinute = 0.006m;
    private const int MaxReadsPerSection = 3;
    private const int MaxInlineAudioBytes = 24 * 1024 * 1024;

    /// <summary>A section matches its audio at this agreement and length ratio or better; anything else is flagged for a person.</summary>
    internal const double MinAgreementToMatch = 0.80;

    internal const double MinLengthRatio = 0.75;
    internal const double MaxLengthRatio = 1.30;

    public async Task<IReadOnlyList<string>> FindPapersAsync(CancellationToken ct)
    {
        var assets = await db.ContentPaperAssets.AsNoTracking()
            .Where(a => a.Role == PaperAssetRole.AudioScript
                && a.IsPrimary
                && a.Paper != null
                && a.Paper.SubtestCode == "listening"
                && a.Paper.Status != ContentStatus.Archived)
            .Select(a => new { a.Id, a.PaperId, a.CreatedAt, Json = a.Paper!.ExtractedTextJson })
            .ToListAsync(ct);

        var now = clock.GetUtcNow();
        var real = new List<string>();
        foreach (var asset in assets.OrderBy(a => a.PaperId, StringComparer.Ordinal))
        {
            var text = ListeningScriptRepairService.ReadAssetText(asset.Json, asset.Id);
            if (ListeningScriptMarkers.IsMarked(text)) continue;
            if (ListeningScriptTextQuality.Assess(text) != ListeningScriptTextState.Ok) continue;

            // A paper whose script is missing, or is a practice-site printout, is being transcribed from its audio; what is
            // there now is about to be replaced, so measuring it would say nothing.
            if (ListeningScriptTranscriptionService.NeedsTranscript(text, asset.CreatedAt, now) is not null) continue;
            if (!real.Contains(asset.PaperId)) real.Add(asset.PaperId);
        }

        if (real.Count == 0) return real;

        var done = await db.AuditEvents.AsNoTracking()
            .Where(e => e.ActorId == ActorId && e.Action == AuditAction && e.ResourceId != null && real.Contains(e.ResourceId))
            .Select(e => new { e.ResourceId, e.Details })
            .ToListAsync(ct);
        var audited = done
            .Where(e => ReadRevision(e.Details) >= AuditRevision)
            .Select(e => e.ResourceId!)
            .ToHashSet(StringComparer.Ordinal);
        return real.Where(id => !audited.Contains(id)).ToList();
    }

    public async Task<ListeningScriptAudioAuditReport?> AuditPaperAsync(string paperId, CancellationToken ct)
    {
        var credentials = await whisper.ResolveAsync(ct);
        if (credentials is null) return null;

        var paper = await db.ContentPapers.AsNoTracking()
            .Where(p => p.Id == paperId)
            .Select(p => new { p.Id, p.Title, p.ExtractedTextJson })
            .FirstOrDefaultAsync(ct);
        if (paper is null) return null;

        var scriptAsset = await db.ContentPaperAssets.AsNoTracking()
            .Where(a => a.PaperId == paperId && a.Role == PaperAssetRole.AudioScript && a.IsPrimary)
            .OrderBy(a => a.DisplayOrder)
            .FirstOrDefaultAsync(ct);
        if (scriptAsset is null) return null;

        var document = ListeningScriptParser.Parse(ListeningScriptRepairService.ReadAssetText(paper.ExtractedTextJson, scriptAsset.Id));

        var audioAssets = await db.ContentPaperAssets.AsNoTracking()
            .Include(a => a.MediaAsset)
            .Where(a => a.PaperId == paperId && a.Role == PaperAssetRole.Audio && a.IsPrimary)
            .ToListAsync(ct);
        var sections = AudioSections(audioAssets);
        if (sections.Count == 0) return null;

        var rows = new List<ListeningScriptAudioAuditSection>();
        var incomplete = false;
        var heard = new List<string>();
        foreach (var (code, media) in sections)
        {
            ct.ThrowIfCancellationRequested();
            var spoken = await HeardAsync(paperId, code, media, credentials, ct);
            if (spoken is null)
            {
                incomplete = true;
                continue;
            }

            heard.Add(spoken);
            var scriptSection = ScriptSectionFor(document, code);
            rows.Add(Compare(code, media, spoken, scriptSection));
        }

        if (incomplete) return null;

        // A script whose parts could not be told apart cannot be compared section by section; its whole text is
        // compared with the whole audio instead, and said so.
        if (document.Status != ListeningScriptStatus.Verified)
        {
            var whole = ListeningScriptRepairService.ReadAssetText(paper.ExtractedTextJson, scriptAsset.Id) ?? string.Empty;
            rows.Clear();
            rows.Add(CompareWhole(sections, string.Join("\n", heard), whole));
        }

        var review = rows.Where(r => r.Verdict != "matches").Select(r => r.AudioSection).ToList();
        var report = new ListeningScriptAudioAuditReport(
            paperId,
            paper.Title,
            document.Status,
            AuditRevision,
            review.Count == 0 ? "script_matches_audio" : "review:" + string.Join(',', review),
            rows);
        await AuditAsync(AuditAction, paperId, report, ct);
        logger.LogInformation(
            "{Event} paper={Paper} verdict={Verdict} sections={Sections}",
            "listening.script.audio_audit", paper.Title, report.Verdict, rows.Count);
        return report;
    }

    // ── Comparison ──────────────────────────────────────────────────────────

    private static ListeningScriptAudioAuditSection Compare(
        string audioCode, MediaAsset media, string spoken, ListeningScriptSection? scriptSection)
    {
        var heardTokens = ListeningScriptTranscriptChecks.Tokens(spoken);
        var seconds = media.DurationSeconds ?? 0;
        if (scriptSection is null)
        {
            return new ListeningScriptAudioAuditSection(
                audioCode, null, seconds, heardTokens.Count, 0, null, null, "no_script_section",
                new[] { "script_has_no_section_for_this_audio" });
        }

        var scriptText = string.Join("\n", scriptSection.Lines.Where(l => l.Kind != "cue").Select(l => l.Text));
        return Measure(audioCode, scriptSection.Code, seconds, heardTokens, ListeningScriptTranscriptChecks.Tokens(scriptText));
    }

    private static ListeningScriptAudioAuditSection CompareWhole(
        IReadOnlyList<(string Code, MediaAsset Media)> sections, string spoken, string scriptText)
    {
        var seconds = sections.Sum(s => s.Media.DurationSeconds ?? 0);
        return Measure(
            "all",
            "whole",
            seconds,
            ListeningScriptTranscriptChecks.Tokens(spoken),
            ListeningScriptTranscriptChecks.Tokens(scriptText));
    }

    private static ListeningScriptAudioAuditSection Measure(
        string audioCode, string scriptCode, int seconds, List<string> heard, List<string> script)
    {
        var agreement = Math.Round(ListeningScriptTranscriptChecks.Agreement(heard, script), 4);
        var ratio = Math.Round(script.Count / (double)Math.Max(1, heard.Count), 3);
        var flags = new List<string>();
        if (agreement < MinAgreementToMatch) flags.Add($"low_agreement:{agreement:0.00}");
        if (ratio < MinLengthRatio) flags.Add($"script_shorter_than_audio:{ratio:0.00}");
        if (ratio > MaxLengthRatio) flags.Add($"script_longer_than_audio:{ratio:0.00}");
        return new ListeningScriptAudioAuditSection(
            audioCode, scriptCode, seconds, heard.Count, script.Count, agreement, ratio,
            flags.Count == 0 ? "matches" : "review", flags);
    }

    /// <summary>The script section shown for an audio section: the same code, or the single Part A / Part C section of a script that is not split into extracts.</summary>
    private static ListeningScriptSection? ScriptSectionFor(ListeningScriptDocument document, string audioCode)
    {
        if (document.Status != ListeningScriptStatus.Verified) return null;
        var exact = document.Sections.FirstOrDefault(s => string.Equals(s.Code, audioCode, StringComparison.Ordinal));
        if (exact is not null) return exact;
        var part = audioCode[..1];
        var inPart = document.Sections.Where(s => s.Part == part).ToList();
        return inPart.Count == 1 ? inPart[0] : null;
    }

    /// <summary>One audio file per section; Part B's six question rows (B1..B6) share the one file, which is section B.</summary>
    internal static List<(string Code, MediaAsset Media)> AudioSections(IEnumerable<ContentPaperAsset> audioAssets)
    {
        var byCode = new Dictionary<string, MediaAsset>(StringComparer.Ordinal);
        foreach (var asset in audioAssets.OrderBy(a => a.DisplayOrder))
        {
            if (asset.MediaAsset is null) continue;
            var part = (asset.Part ?? string.Empty).Trim().ToUpperInvariant();
            var code = part is "B1" or "B2" or "B3" or "B4" or "B5" or "B6" ? "B" : part;
            if (code is "A1" or "A2" or "B" or "C1" or "C2" && !byCode.ContainsKey(code)) byCode[code] = asset.MediaAsset;
        }

        // The whole-part files (A, C) are only used when the paper has no per-extract audio for that part.
        foreach (var asset in audioAssets.OrderBy(a => a.DisplayOrder))
        {
            if (asset.MediaAsset is null) continue;
            var part = (asset.Part ?? string.Empty).Trim().ToUpperInvariant();
            if (part == "A" && !byCode.ContainsKey("A1") && !byCode.ContainsKey("A2") && !byCode.ContainsKey("A")) byCode["A"] = asset.MediaAsset;
            if (part == "C" && !byCode.ContainsKey("C1") && !byCode.ContainsKey("C2") && !byCode.ContainsKey("C")) byCode["C"] = asset.MediaAsset;
        }

        var order = new[] { "A1", "A2", "A", "B", "C1", "C2", "C" };
        return order.Where(byCode.ContainsKey).Select(code => (code, byCode[code])).ToList();
    }

    // ── What the recogniser heard ───────────────────────────────────────────

    /// <summary>The recogniser's text for a section: kept from an earlier read of the same audio, or read now. Null when it cannot be read yet.</summary>
    private async Task<string?> HeardAsync(
        string paperId, string code, MediaAsset media, WhisperCredentials credentials, CancellationToken ct)
    {
        if (media.SizeBytes > MaxInlineAudioBytes) return null;

        byte[] bytes;
        try
        {
            bytes = await ReadAudioAsync(media.StoragePath, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Audio unreadable for the script audit of paper {PaperId} section {Section}.", paperId, code);
            return null;
        }

        var sha = Convert.ToHexString(SHA256.HashData(bytes));
        var resourceId = $"{paperId}:{code}";
        var kept = await db.AuditEvents.AsNoTracking()
            .Where(e => e.ActorId == ActorId && e.Action == TextAction && e.ResourceId == resourceId)
            .OrderByDescending(e => e.OccurredAt)
            .Select(e => e.Details)
            .Take(3)
            .ToListAsync(ct);
        foreach (var details in kept)
        {
            var text = ReadKeptText(details, sha);
            if (text is not null) return text;
        }

        var label = $"{code}a";
        var callResourceId = $"{paperId}:{label}";
        var calls = await db.AuditEvents.AsNoTracking()
            .CountAsync(e => e.ActorId == ActorId && e.Action == CallAction && e.ResourceId == callResourceId, ct);
        var billed = await db.AuditEvents.AsNoTracking()
            .CountAsync(
                e => e.ActorId == ActorId
                    && e.Action == CallAction
                    && e.ResourceId == callResourceId
                    && e.Details != null
                    && (e.Details.Contains("\"Outcome\":\"ok\"") || e.Details.Contains("\"Code\":\"timeout\"")),
                ct);
        if (billed >= MaxReadsPerSection) return null;
        var callNo = calls + 1;

        const string provider = "whisper-asr";
        var seconds = media.DurationSeconds ?? 0;
        var cost = Math.Round(seconds / 60m * WhisperUsdPerMinute, 4);
        var lease = await recorder.BeginOperationAsync(new DirectAiOperationRequest
        {
            FeatureCode = AiFeatureCodes.AdminListeningScriptTranscribe,
            Module = "listening",
            ResourceId = $"lst:{paperId}:{label}",
            ResourceType = "listening_script_audit",
            ResourceVersion = callNo,
            RequestHash = Hash($"{sha}|audit{AuditRevision}|{credentials.Model}|{label}"),
            PromptVersion = PromptLabel,
            ModelRoute = provider,
            OperationClass = AiBudgetClasses.ClassForFeature(AiFeatureCodes.AdminListeningScriptTranscribe),
            AllowRetryAfterFailure = false,
        }, ct);
        if (!lease.CanProceed)
        {
            await RecordCallAsync(callResourceId, callNo, "refused", $"lease_{lease.Disposition}", lease.Reason, ct);
            return null;
        }

        var context = new AiUsageContext(
            UserId: null,
            AuthAccountId: null,
            TenantId: null,
            FeatureCode: AiFeatureCodes.AdminListeningScriptTranscribe,
            RulebookVersion: null,
            PromptTemplateId: PromptLabel,
            SystemPrompt: null,
            UserPrompt: null,
            StartedAt: clock.GetUtcNow());
        var stopwatch = Stopwatch.StartNew();
        string heard;
        try
        {
            heard = await DirectAiOperationReconciler.RunAsync(recorder, lease, provider, async () =>
            {
                try
                {
                    var text = await whisper.ReadAsync(credentials, bytes, media, ct);
                    var usageId = await recorder.RecordSuccessAsync(
                        context, provider, credentials.Model, usage: null, (int)stopwatch.ElapsedMilliseconds,
                        "listening.script.audit", cost, CancellationToken.None,
                        operationId: lease.OperationId, attemptNumber: lease.AttemptNumber);
                    await recorder.CompleteOperationAsync(
                        lease.OperationId!, AiOperationState.Completed, usageId, provider, credentials.Model,
                        CancellationToken.None, lease.BudgetReservation);
                    return text;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    await recorder.RecordFailureAsync(
                        context, provider, credentials.Model, AiCallOutcome.ProviderError, ErrorCode(ex), Truncate(ex.Message, 500),
                        (int)stopwatch.ElapsedMilliseconds, "listening.script.audit.failed", CancellationToken.None,
                        operationId: lease.OperationId, attemptNumber: lease.AttemptNumber);
                    throw;
                }
            }, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Whisper read failed for the script audit of paper {PaperId} section {Section}.", paperId, code);
            await RecordCallAsync(callResourceId, callNo, "failed", ErrorCode(ex), Truncate(ex.Message, 500), ct);
            return null;
        }

        await RecordCallAsync(callResourceId, callNo, "ok", null, null, ct);
        await AuditAsync(TextAction, resourceId, new { AudioSha256 = sha, credentials.Model, Text = heard, CostUsd = cost }, ct);
        return heard;
    }

    private static string? ReadKeptText(string? details, string sha)
    {
        if (string.IsNullOrWhiteSpace(details)) return null;
        try
        {
            using var document = JsonDocument.Parse(details);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("AudioSha256", out var kept)
                && kept.ValueKind == JsonValueKind.String
                && string.Equals(kept.GetString(), sha, StringComparison.OrdinalIgnoreCase)
                && root.TryGetProperty("Text", out var text)
                && text.ValueKind == JsonValueKind.String
                    ? text.GetString()
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    private Task RecordCallAsync(string resourceId, int callNo, string outcome, string? code, string? message, CancellationToken ct)
        => AuditAsync(CallAction, resourceId, new { CallNo = callNo, Outcome = outcome, Code = code, Message = message, AuditRevision }, ct);

    private async Task AuditAsync(string action, string resourceId, object details, CancellationToken ct)
    {
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = DateTimeOffset.UtcNow,
            ActorId = ActorId,
            ActorName = nameof(ListeningScriptAudioAuditService),
            Action = action,
            ResourceType = "ContentPaper",
            ResourceId = resourceId,
            Details = JsonSerializer.Serialize(details, details.GetType()),
        });
        await db.SaveChangesAsync(ct);
    }

    private async Task<byte[]> ReadAudioAsync(string storagePath, CancellationToken ct)
    {
        await using var stream = await storage.OpenReadAsync(storagePath, ct);
        if (stream.CanSeek && stream.Length <= MaxInlineAudioBytes)
        {
            var exact = new byte[(int)stream.Length];
            await stream.ReadExactlyAsync(exact, ct);
            return exact;
        }

        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct);
        return buffer.ToArray();
    }

    private static int ReadRevision(string? details)
    {
        if (string.IsNullOrWhiteSpace(details)) return 0;
        try
        {
            using var document = JsonDocument.Parse(details);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("AuditRevision", out var value)
                && value.ValueKind == JsonValueKind.Number
                && value.TryGetInt32(out var revision)
                    ? revision
                    : 0;
        }
        catch (JsonException)
        {
            return 0;
        }
    }

    private static string ErrorCode(Exception ex) => ex switch
    {
        TaskCanceledException => "timeout",
        HttpRequestException => "transport_error",
        _ => "error_" + ex.GetType().Name,
    };

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}

/// <summary>
/// Audits real scripts against their audio: two papers at a time, ten minutes apart, only papers not yet audited at the
/// current revision. Registered through <see cref="Ai.AiCostBearingHostedServiceRegistration"/> (the reads are paid).
/// </summary>
public sealed class ListeningScriptAudioAuditWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<ListeningScriptAudioAuditWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(Random.Shared.Next(240, 360)), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Listening script audio audit tick failed."); }

            try { await Task.Delay(Interval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        if (!configuration.GetValue("Listening:ScriptAudit:Enabled", true)) return;

        IReadOnlyList<string> paperIds;
        using (var scope = scopeFactory.CreateScope())
        {
            paperIds = await scope.ServiceProvider.GetRequiredService<IListeningScriptAudioAuditService>().FindPapersAsync(ct);
        }

        if (paperIds.Count == 0) return;

        var parallel = Math.Clamp(configuration.GetValue("Listening:ScriptAudit:MaxParallelPapers", 2), 1, 4);
        logger.LogInformation("{Event} papers={Papers} parallel={Parallel}", "listening.script.audio_audit_tick", paperIds.Count, parallel);

        await Parallel.ForEachAsync(
            paperIds,
            new ParallelOptions { MaxDegreeOfParallelism = parallel, CancellationToken = ct },
            async (paperId, token) =>
            {
                try
                {
                    using var scope = scopeFactory.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<IListeningScriptAudioAuditService>().AuditPaperAsync(paperId, token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Listening script audio audit failed for paper {PaperId}.", paperId);
                }
            });
    }
}

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Listening;

// ═════════════════════════════════════════════════════════════════════════════
// Whisper reads a Listening audio section in pieces.
//
// Whisper loses its place after a long silence: the 90 seconds a Part C extract leaves for reading the questions make it
// write one word ("You You You ...") or a run of full stops for the rest of the file (production, 21 Oct 2026: four of
// the audited sections came back that way). A transcript written by Gemini is checked against Whisper's reading of the same
// audio, so a cut-short reading would hold a correct transcript, and an audit would blame a correct script.
//
// So a section is read as pieces of about thirty seconds (Whisper's own window) cut at MP3 frame boundaries, each piece a
// separate call, and whatever loop a piece still ends in is dropped. Every call is leased and recorded once (one usage
// row per physical call), every piece's text is kept as an audit event, so a section that stops half way resumes where it
// stopped and no audio is paid for twice, whichever service asked first. The same pieces serve the script audit and the
// transcript cross-check.
// ═════════════════════════════════════════════════════════════════════════════

/// <summary>One audio section to be read: the whole file, which the reader cuts into pieces.</summary>
public sealed record WhisperSectionRequest(
    string PaperId,
    string Code,
    MediaAsset Media,
    byte[] Audio,
    string AudioSha256,
    WhisperCredentials Credentials);

/// <summary>What the recogniser heard in a whole section, in order.</summary>
/// <param name="Text">The words of every piece, loops cut.</param>
/// <param name="Pieces">How many pieces the audio was read in.</param>
/// <param name="PiecesReused">How many of them had been read, and paid for, before.</param>
/// <param name="LoopsCut">How many pieces ended in the repeating loop the recogniser falls into after a silence.</param>
/// <param name="CostUsd">What the pieces read just now cost.</param>
public sealed record WhisperSectionText(string Text, int Pieces, int PiecesReused, int LoopsCut, decimal CostUsd);

public interface IListeningWhisperSectionReader
{
    /// <summary>The recogniser's text for the whole section, or null when a piece could not be read yet (the pieces already read are kept).</summary>
    Task<WhisperSectionText?> ReadAsync(WhisperSectionRequest request, CancellationToken ct);
}

/// <summary>A kept piece: the text and what it was made from.</summary>
internal sealed record WhisperPieceText(string PieceSha256, string Model, double Seconds, decimal CostUsd, bool LoopCut, string Text);

public sealed class ListeningWhisperSectionReader(
    LearnerDbContext db,
    IDirectAiCallRecorder recorder,
    IListeningWhisperClient whisper,
    TimeProvider clock,
    ILogger<ListeningWhisperSectionReader> logger) : IListeningWhisperSectionReader
{
    internal const string ActorId = "system:listening-whisper-reader";
    internal const string TextAction = "listening.whisper.piece_text";
    internal const string CallAction = "listening.whisper.piece_call";

    private const string Provider = "whisper-asr";
    private const string PromptLabel = "lst-whisper-piece.v1";
    private static decimal WhisperUsdPerMinute => (decimal)OetLearner.Api.Services.TunableConfig.Tunables.ContentLeftListeningWhisperUsdPerMinute.Value;

    /// <summary>About how much sound one call carries: Whisper's own window, so no piece is conditioned on an earlier one.</summary>
    internal const double PieceSeconds = 30;

    /// <summary>Reads of one piece that may have been billed (an answer or a timeout) before the reader leaves it alone.</summary>
    internal static int MaxBilledReadsPerPiece => Tunables.ListeningWhisperMaxBilledReadsPerPiece.Value;

    private static TimeSpan MinimumSpacing => TimeSpan.FromMilliseconds(Tunables.ListeningWhisperSpacingMs.Value);
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static DateTimeOffset lastCallAt = DateTimeOffset.MinValue;

    /// <summary>
    /// The ways a section is cut into pieces, in the order they are tried. One piece in 520 was refused by the recogniser
    /// ("The audio file could not be decoded", HTTP 400) although the frames around it were fine; that piece is never asked
    /// for again, the section is cut somewhere else, and as a last resort it is sent whole. The first plan's ids carry no tag,
    /// so the pieces already kept stay valid.
    /// </summary>
    private static readonly (double? Seconds, string Tag)[] Plans =
    {
        (PieceSeconds, string.Empty),
        (25, "b"),
        (45, "c"),
        (null, "w"),
    };

    private sealed record PlanResult(WhisperSectionText? Done, bool Undecodable);

    public async Task<WhisperSectionText?> ReadAsync(WhisperSectionRequest request, CancellationToken ct)
    {
        var prefix = $"{request.PaperId}:{request.Code}:";
        var kept = await LoadKeptAsync(prefix, ct);
        var ledger = await LoadLedgerAsync(prefix, ct);

        foreach (var (seconds, tag) in Plans)
        {
            IReadOnlyList<AudioPiece> pieces = seconds is { } length
                ? Mp3Chunker.Split(request.Audio, length, request.Media.DurationSeconds)
                : new[] { new AudioPiece(request.Audio, request.Media.DurationSeconds ?? 0) };
            var result = await ReadPlanAsync(request, pieces, tag, prefix, kept, ledger, ct);
            if (result.Done is not null) return result.Done;

            // A refusal or an outage is tried again with the same cut next time; a piece that cannot be decoded is not.
            if (!result.Undecodable) return null;
        }

        return null;
    }

    private async Task<PlanResult> ReadPlanAsync(
        WhisperSectionRequest request,
        IReadOnlyList<AudioPiece> pieces,
        string tag,
        string prefix,
        Dictionary<string, WhisperPieceText> kept,
        Dictionary<string, (int Calls, int Billed, bool Undecodable)> ledger,
        CancellationToken ct)
    {
        var model = request.Credentials.Model;
        var parts = new List<string>(pieces.Count);
        var reused = 0;
        var loops = 0;
        var cost = 0m;
        for (var index = 0; index < pieces.Count; index++)
        {
            ct.ThrowIfCancellationRequested();
            var piece = pieces[index];
            var pieceSha = Convert.ToHexString(SHA256.HashData(piece.Bytes));
            var eventId = $"{prefix}{tag}{index:00}:{pieceSha[..8]}";

            if (kept.TryGetValue(eventId, out var hit)
                && string.Equals(hit.PieceSha256, pieceSha, StringComparison.OrdinalIgnoreCase)
                && string.Equals(hit.Model, model, StringComparison.OrdinalIgnoreCase))
            {
                // Kept text is cleaned again with today's rule (idempotent): a loop of a long sentence went unseen before.
                var kept2 = WhisperLoopGuard.Clean(hit.Text, out var recleaned);
                if (kept2.Length > 0) parts.Add(kept2);
                reused++;
                if (hit.LoopCut || recleaned) loops++;
                continue;
            }

            ledger.TryGetValue(eventId, out var counts);
            if (counts.Undecodable) return new PlanResult(null, Undecodable: true);

            if (counts.Billed >= MaxBilledReadsPerPiece)
            {
                logger.LogWarning(
                    "{Event} paper={Paper} section={Section} piece={Piece} reason=read_limit_reached",
                    "listening.whisper.piece_skipped", request.PaperId, request.Code, index);
                return new PlanResult(null, Undecodable: false);
            }

            var read = await ReadPieceAsync(request, index, tag, piece, pieceSha, eventId, counts.Calls + 1, ct);
            if (read is null) return new PlanResult(null, Undecodable: false);
            if (read.Undecodable) return new PlanResult(null, Undecodable: true);

            if (read.Text.Length > 0) parts.Add(read.Text);
            if (read.LoopCut) loops++;
            cost += read.CostUsd;
        }

        logger.LogInformation(
            "{Event} paper={Paper} section={Section} plan={Plan} pieces={Pieces} reused={Reused} loops_cut={Loops} cost_usd={Cost}",
            "listening.whisper.section_read", request.PaperId, request.Code, tag.Length == 0 ? "a" : tag, pieces.Count, reused, loops, cost);
        return new PlanResult(new WhisperSectionText(string.Join(' ', parts), pieces.Count, reused, loops, cost), Undecodable: false);
    }

    private sealed record PieceRead(string Text, bool LoopCut, decimal CostUsd, bool Undecodable = false);

    private async Task<PieceRead?> ReadPieceAsync(
        WhisperSectionRequest request, int index, string tag, AudioPiece piece, string pieceSha, string eventId, int callNo, CancellationToken ct)
    {
        var credentials = request.Credentials;
        var model = credentials.Model;
        var seconds = piece.Seconds > 0 ? piece.Seconds : piece.Bytes.Length / 16000d;
        var cost = Math.Round((decimal)seconds / 60m * WhisperUsdPerMinute, 4);

        await WaitForTurnAsync(ct);
        var lease = await recorder.BeginOperationAsync(new DirectAiOperationRequest
        {
            FeatureCode = AiFeatureCodes.AdminListeningScriptTranscribe,
            Module = "listening",
            ResourceId = $"lst:{request.PaperId}:{request.Code}.{tag}{index:00}",
            ResourceType = "listening_whisper_piece",
            ResourceVersion = callNo,
            RequestHash = Hash($"{pieceSha}|{model}|{PromptLabel}"),
            PromptVersion = PromptLabel,
            ModelRoute = Provider,
            OperationClass = AiBudgetClasses.ClassForFeature(AiFeatureCodes.AdminListeningScriptTranscribe),
            AllowRetryAfterFailure = false,
        }, ct);
        if (!lease.CanProceed)
        {
            await RecordCallAsync(eventId, callNo, "refused", $"lease_{lease.Disposition}", lease.Reason, ct);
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
            heard = await DirectAiOperationReconciler.RunAsync(recorder, lease, Provider, async () =>
            {
                try
                {
                    var text = await whisper.ReadAsync(credentials, piece.Bytes, request.Media, ct);
                    var usageId = await recorder.RecordSuccessAsync(
                        context, Provider, model, usage: null, (int)stopwatch.ElapsedMilliseconds,
                        "listening.script.whisper_piece", cost, CancellationToken.None,
                        operationId: lease.OperationId, attemptNumber: lease.AttemptNumber);
                    await recorder.CompleteOperationAsync(
                        lease.OperationId!, AiOperationState.Completed, usageId, Provider, model,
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
                        context, Provider, model, AiCallOutcome.ProviderError, ErrorCode(ex), Truncate(ex.Message, 500),
                        (int)stopwatch.ElapsedMilliseconds, "listening.script.whisper_piece.failed", CancellationToken.None,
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
            logger.LogWarning(
                ex, "Whisper read failed for paper {PaperId} section {Section} piece {Piece}.", request.PaperId, request.Code, index);
            await RecordCallAsync(eventId, callNo, "failed", ErrorCode(ex), Truncate(ex.Message, 500), ct);

            // A 400 means these bytes cannot be used (not an outage, not a limit): asking again would give the same answer.
            return ex is HttpRequestException { StatusCode: System.Net.HttpStatusCode.BadRequest }
                ? new PieceRead(string.Empty, false, 0m, Undecodable: true)
                : null;
        }

        var clean = WhisperLoopGuard.Clean(heard, out var loopCut);

        // The call row and the text are saved together: a read that is paid for is always kept.
        db.AuditEvents.Add(Event(CallAction, eventId, new { CallNo = callNo, Outcome = "ok", Code = (string?)null, Message = (string?)null }));
        db.AuditEvents.Add(Event(TextAction, eventId, new WhisperPieceText(pieceSha, model, Math.Round(seconds, 2), cost, loopCut, clean)));
        await db.SaveChangesAsync(ct);
        return new PieceRead(clean, loopCut, cost);
    }

    // ── Kept pieces and the call ledger ─────────────────────────────────────

    private async Task<Dictionary<string, WhisperPieceText>> LoadKeptAsync(string prefix, CancellationToken ct)
    {
        var rows = await db.AuditEvents.AsNoTracking()
            .Where(e => e.ActorId == ActorId && e.Action == TextAction && e.ResourceId != null && e.ResourceId.StartsWith(prefix))
            .OrderByDescending(e => e.OccurredAt)
            .Select(e => new { e.ResourceId, e.Details })
            .ToListAsync(ct);

        var kept = new Dictionary<string, WhisperPieceText>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (row.ResourceId is null || kept.ContainsKey(row.ResourceId)) continue;
            var piece = TryReadPiece(row.Details);
            if (piece is not null) kept[row.ResourceId] = piece;
        }

        return kept;
    }

    private async Task<Dictionary<string, (int Calls, int Billed, bool Undecodable)>> LoadLedgerAsync(string prefix, CancellationToken ct)
    {
        var rows = await db.AuditEvents.AsNoTracking()
            .Where(e => e.ActorId == ActorId && e.Action == CallAction && e.ResourceId != null && e.ResourceId.StartsWith(prefix))
            .Select(e => new { e.ResourceId, e.Details })
            .ToListAsync(ct);

        var ledger = new Dictionary<string, (int Calls, int Billed, bool Undecodable)>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (row.ResourceId is null) continue;
            ledger.TryGetValue(row.ResourceId, out var counts);
            var undecodable = counts.Undecodable
                || (row.Details is not null && row.Details.Contains("\"Code\":\"http_400\"", StringComparison.Ordinal));
            ledger[row.ResourceId] = (counts.Calls + 1, counts.Billed + (IsBilled(row.Details) ? 1 : 0), undecodable);
        }

        return ledger;
    }

    /// <summary>A call the provider answered, or one that timed out or failed locally (and may have been billed). A refusal by status (rate limit, outage) was never processed.</summary>
    private static bool IsBilled(string? details)
        => details is not null
            && (details.Contains("\"Outcome\":\"ok\"", StringComparison.Ordinal)
                || details.Contains("\"Code\":\"timeout\"", StringComparison.Ordinal)
                || details.Contains("\"Code\":\"error_", StringComparison.Ordinal));

    private static WhisperPieceText? TryReadPiece(string? details)
    {
        if (string.IsNullOrWhiteSpace(details)) return null;
        try
        {
            return JsonSerializer.Deserialize<WhisperPieceText>(details);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    private Task RecordCallAsync(string eventId, int callNo, string outcome, string? code, string? message, CancellationToken ct)
    {
        db.AuditEvents.Add(Event(CallAction, eventId, new { CallNo = callNo, Outcome = outcome, Code = code, Message = message }));
        return db.SaveChangesAsync(ct);
    }

    private static AuditEvent Event(string action, string resourceId, object details) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        OccurredAt = DateTimeOffset.UtcNow,
        ActorId = ActorId,
        ActorName = nameof(ListeningWhisperSectionReader),
        Action = action,
        ResourceType = "ContentPaper",
        ResourceId = resourceId,
        Details = JsonSerializer.Serialize(details, details.GetType()),
    };

    /// <summary>Starts of calls are spaced out so a section of many pieces cannot trip the provider's rate limit.</summary>
    private static async Task WaitForTurnAsync(CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var wait = lastCallAt + MinimumSpacing - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            lastCallAt = DateTimeOffset.UtcNow;
        }
        finally
        {
            Gate.Release();
        }
    }

    private static string ErrorCode(Exception ex) => ex switch
    {
        TaskCanceledException => "timeout",
        HttpRequestException { StatusCode: { } status } => "http_" + (int)status,
        HttpRequestException => "transport_error",
        _ => "error_" + ex.GetType().Name,
    };

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}

/// <summary>
/// Cleans the loops Whisper falls into after a long silence: a run of full stops (". . . . ."), or one word or short phrase
/// written again and again ("You You You ...", "Thank you. Thank you. ...", "I've got a headache. I've got a headache. ...").
/// Real speech never repeats a word a dozen times in a row. A run of full stops is removed and a repeated phrase is kept
/// once; the words after a loop are real speech (the audio goes on) and are kept.
/// </summary>
public static class WhisperLoopGuard
{
    private static readonly Regex DotRun = new(@"(?:\.\s*){12,}", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    // Whisper also repeats whole sentences ("the best way to treat a patient's medication" eight times, a 17-word sentence
    // three times), so a phrase of up to this many words counts.
    private const int MaximumPhraseWords = 30;

    /// <summary>The text with every loop cleaned; <paramref name="loopCut"/> says whether there was one. A text without a loop is returned as it is (trimmed).</summary>
    public static string Clean(string text, out bool loopCut)
    {
        var trimmed = text.Trim();
        loopCut = false;

        var withoutDots = DotRun.Replace(trimmed, " ");
        if (withoutDots != trimmed) loopCut = true;

        var words = withoutDots.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var key = new string[words.Length];
        for (var i = 0; i < words.Length; i++)
        {
            key[i] = new string(words[i].Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        }

        var kept = new List<string>(words.Length);
        var position = 0;
        var collapsed = false;
        while (position < words.Length)
        {
            var (phraseWords, repeats) = key[position].Length == 0 ? (0, 0) : FindRun(key, position);
            if (phraseWords > 0)
            {
                kept.AddRange(words.Skip(position).Take(phraseWords));
                position += phraseWords * repeats;
                collapsed = true;
            }
            else
            {
                kept.Add(words[position]);
                position++;
            }
        }

        if (!collapsed && !loopCut) return trimmed;
        loopCut = true;
        return string.Join(' ', kept);
    }

    /// <summary>True when the text contains one of the loops (so it is shorter than the audio it was read from).</summary>
    public static bool HasLoop(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        Clean(text, out var loopCut);
        return loopCut;
    }

    /// <summary>
    /// Fewer words a minute than any recording in the library has ever had (the quietest real section was above eighty,
    /// the sections the recogniser lost its place in were between five and twenty-five): it stopped listening part way.
    /// </summary>
    private const double MinimumWordsPerMinute = 60;

    public static bool IsCutShort(string? text, int? audioSeconds)
    {
        if (audioSeconds is not > 60) return false;
        var words = string.IsNullOrWhiteSpace(text) ? 0 : text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        return words < audioSeconds.Value / 60d * MinimumWordsPerMinute;
    }

    /// <summary>How many times a phrase of this many words must repeat in a row to count as a loop (real speech never does this).</summary>
    private static int MinimumRepeats(int phraseWords) => phraseWords switch
    {
        1 => 12,
        2 => 8,
        3 => 6,
        <= 6 => 5,
        <= 12 => 4,
        _ => 3,
    };

    /// <summary>The length (in words) and the number of repeats of the loop that starts at this word, or (0, 0) when none does.</summary>
    private static (int PhraseWords, int Repeats) FindRun(string[] key, int start)
    {
        for (var n = 1; n <= MaximumPhraseWords; n++)
        {
            var needed = MinimumRepeats(n);
            if (start + n * needed > key.Length) continue;

            var repeats = 1;
            while (start + (repeats + 1) * n <= key.Length && SamePhrase(key, start, start + repeats * n, n)) repeats++;
            if (repeats >= needed) return (n, repeats);
        }

        return (0, 0);
    }

    private static bool SamePhrase(string[] key, int a, int b, int length)
    {
        for (var k = 0; k < length; k++)
        {
            if (!string.Equals(key[a + k], key[b + k], StringComparison.Ordinal)) return false;
        }

        return true;
    }
}

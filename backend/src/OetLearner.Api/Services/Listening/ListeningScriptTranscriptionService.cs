using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Settings;

namespace OetLearner.Api.Services.Listening;

// ═════════════════════════════════════════════════════════════════════════════
// Listening script recovery (owner brief, 21 Oct 2026).
//
// Some papers never had an Audio Script: the supplied PDF is a "this part is missing" page, a cover, or a web printout
// of the practice site. Candidates who submit such a paper find nothing to read. This service writes the script from the
// paper's OWN audio:
//
//   1. each audio section (A1, A2, B, C1, C2) is sent to Gemini and transcribed word for word, one call per section;
//   2. a second, independent recogniser (Whisper) reads the same audio and the two transcripts are compared;
//   3. Part A's authored answers are looked for in the transcript (they are spoken in the audio, so a miss is a signal);
//   4. only when every section passed its checks is the text stored, under section markers, as the paper's script.
//
// Nothing is guessed: a section that fails a hard check is not stored, the paper keeps what it had, and the reason is
// an audit event. Every provider call is leased and recorded once (feature admin.listening.script_transcribe), every
// finished section is kept as an audit draft so a re-run never pays for audio it already transcribed, and the number
// of calls per section is bounded. The original supplied PDF is untouched: only the text cached on the paper changes.
// ═════════════════════════════════════════════════════════════════════════════

/// <summary>The outcome of one audio section: figures and flags, never the transcript itself.</summary>
public sealed record ListeningScriptSectionOutcome(
    string Section,
    string Status,
    string? Failure,
    int Words,
    int UncertainMarks,
    double? WordsPerMinute,
    int PromptTokens,
    int CompletionTokens,
    decimal CostUsd,
    int Calls,
    string? FinishReason,
    double? WhisperAgreement,
    int? AnswerKeyHits,
    int? AnswerKeyTotal,
    IReadOnlyList<int> MissingAnswerNumbers,
    IReadOnlyList<string> Flags);

public sealed record ListeningScriptTranscriptionReport(
    string PaperId,
    string Title,
    string Outcome,
    string? Reason,
    int PromptRevision,
    string Model,
    bool Stored,
    int StoredCharacters,
    string? ParseStatus,
    int PreviousCharacters,
    string? PreviousSha256,
    IReadOnlyList<ListeningScriptSectionOutcome> Sections);

public interface IListeningScriptTranscriptionService
{
    /// <summary>Papers whose script is missing or is not a script and that still have transcription attempts left.</summary>
    Task<IReadOnlyList<string>> FindCandidatePaperIdsAsync(CancellationToken ct);

    /// <summary>Transcribe one paper's audio and, when every check passes, store the result as its script.</summary>
    Task<ListeningScriptTranscriptionReport> TranscribePaperAsync(string paperId, CancellationToken ct);
}

/// <summary>A finished, validated section transcript, kept as an audit event so it is never paid for twice.</summary>
internal sealed record SectionDraft(
    string Section,
    int Revision,
    string AudioSha256,
    string Model,
    string Text,
    int PromptTokens,
    int CompletionTokens,
    decimal CostUsd,
    int LatencyMs,
    string? FinishReason,
    int CallNo);

/// <summary>How closely the independent recogniser's reading of the same audio matches the transcript.</summary>
internal sealed record SectionCrossCheck(
    string Section,
    int Revision,
    string AudioSha256,
    string Model,
    double Agreement,
    int WhisperWords,
    int TranscriptWords,
    decimal CostUsd);

public sealed class ListeningScriptTranscriptionService(
    LearnerDbContext db,
    IFileStorage storage,
    IContentTextExtractionService extraction,
    IGeminiAudioTranscriber transcriber,
    IDirectAiCallRecorder recorder,
    IRuntimeSettingsProvider runtimeSettings,
    IHttpClientFactory httpClientFactory,
    TimeProvider clock,
    ILogger<ListeningScriptTranscriptionService> logger) : IListeningScriptTranscriptionService
{
    /// <summary>
    /// Bump when the instruction below changes. A completed section is reused only for the same revision, and the call
    /// counters restart, so a better prompt re-transcribes without touching the old drafts.
    /// </summary>
    internal const int PromptRevision = 1;

    internal const string PromptVersionLabel = "lst-transcribe.v1";
    internal const string CrossCheckPromptLabel = "lst-whisper.v1";

    internal const string ActorId = "system:listening-script-transcribe";
    internal const string DraftAction = "listening.script.transcribe_draft";
    internal const string CallAction = "listening.script.transcribe_call";
    internal const string CrossCheckAction = "listening.script.transcribe_crosscheck";
    internal const string RunAction = "listening.script.transcribe_run";

    /// <summary>Provider calls allowed per section and revision, counting refused and rejected ones.</summary>
    internal const int MaxCallsPerSection = 4;

    /// <summary>Whisper reads allowed per section and revision.</summary>
    internal const int MaxCrossChecksPerSection = 2;

    /// <summary>Runs per paper and revision before the worker leaves a paper alone (a person must look at it).</summary>
    internal const int MaxRunsPerRevision = 3;

    private static readonly TimeSpan MinimumGapBetweenRuns = TimeSpan.FromMinutes(10);

    /// <summary>A transcript is not stored when a section's two readings agree less than this.</summary>
    internal const double MinAgreementToStore = 0.55;

    /// <summary>... or when fewer than this share of Part A's authored answers are heard in it.</summary>
    internal const double MinAnswerCoverageToStore = 0.60;

    private const int MaxInlineAudioBytes = 14 * 1024 * 1024;
    private const decimal WhisperUsdPerMinute = 0.006m;

    // ── Candidates ──────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<string>> FindCandidatePaperIdsAsync(CancellationToken ct)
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
        var needing = new List<string>();
        foreach (var asset in assets.OrderBy(a => a.PaperId, StringComparer.Ordinal))
        {
            var text = ListeningScriptRepairService.ReadAssetText(asset.Json, asset.Id);
            if (NeedsTranscript(text, asset.CreatedAt, now) is not null) needing.Add(asset.PaperId);
        }

        if (needing.Count == 0) return needing;

        var runs = await db.AuditEvents.AsNoTracking()
            .Where(e => e.ActorId == ActorId && e.Action == RunAction && e.ResourceId != null && needing.Contains(e.ResourceId))
            .Select(e => new { e.ResourceId, e.OccurredAt, e.Details })
            .ToListAsync(ct);

        var candidates = new List<string>();
        foreach (var paperId in needing)
        {
            var mine = runs.Where(r => r.ResourceId == paperId && ReadPromptRevision(r.Details) == PromptRevision).ToList();
            if (mine.Count >= MaxRunsPerRevision) continue;
            if (mine.Count > 0 && now - mine.Max(r => r.OccurredAt) < MinimumGapBetweenRuns) continue;
            candidates.Add(paperId);
        }

        return candidates;
    }

    /// <summary>
    /// Why a paper's cached script text is not a usable script, or null when it is (or is already a transcript).
    /// Real scripts that merely read badly are the repair worker's concern and are never replaced here.
    /// </summary>
    internal static string? NeedsTranscript(string? text, DateTimeOffset assetCreatedAt, DateTimeOffset now)
    {
        if (ListeningScriptMarkers.IsMarked(text)) return null;

        // Give the PDF reader and the OCR repair a chance first: a fresh upload is read by the content worker within minutes.
        if (now - assetCreatedAt < TimeSpan.FromHours(6)) return null;

        if (LooksLikePracticeSitePrintout(text)) return "practice_site_printout_not_a_script";

        return ListeningScriptTextQuality.Assess(text) switch
        {
            ListeningScriptTextState.Missing => "no_script_text",
            ListeningScriptTextState.Weak => ListeningScriptRepairService.ReportsMissingSource(text)
                ? "source_reports_missing"
                : "script_text_too_short",
            _ => null,
        };
    }

    // A web page saved from the practice site: the notes with their answers, per-question "Show Transcript" buttons, the
    // site's furniture. It is not the audio script and must never be served to a candidate as one.
    private static bool LooksLikePracticeSitePrintout(string? text)
        => !string.IsNullOrEmpty(text)
            && text.Contains("E2Language.com", StringComparison.OrdinalIgnoreCase)
            && (text.Contains("Online Practice Test", StringComparison.OrdinalIgnoreCase)
                || text.Contains("Show Transcript", StringComparison.OrdinalIgnoreCase));

    // ── One paper ───────────────────────────────────────────────────────────

    public async Task<ListeningScriptTranscriptionReport> TranscribePaperAsync(string paperId, CancellationToken ct)
    {
        var paper = await db.ContentPapers.AsNoTracking()
            .Where(p => p.Id == paperId)
            .Select(p => new { p.Id, p.Title, p.ExtractedTextJson })
            .FirstOrDefaultAsync(ct);
        var title = paper?.Title ?? paperId;
        var model = await transcriber.ResolveModelAsync(ct);
        var sections = new List<ListeningScriptSectionOutcome>();
        var previousCharacters = 0;
        string? previousSha = null;

        async Task<ListeningScriptTranscriptionReport> EndAsync(
            string outcome, string? reason, bool stored = false, int storedCharacters = 0, string? parseStatus = null)
        {
            var report = new ListeningScriptTranscriptionReport(
                paperId, title, outcome, reason, PromptRevision, model, stored, storedCharacters, parseStatus,
                previousCharacters, previousSha, sections);
            await AuditAsync(RunAction, "ContentPaper", paperId, report, ct);
            logger.LogInformation(
                "{Event} paper={Paper} outcome={Outcome} reason={Reason} sections={Sections}",
                "listening.script.transcribe_run", title, outcome, reason ?? "-", sections.Count);
            return report;
        }

        if (paper is null) return await EndAsync("failed", "paper_not_found");

        if (!await transcriber.IsConfiguredAsync(ct))
        {
            // Nothing was attempted, so nothing counts against the paper.
            return new ListeningScriptTranscriptionReport(
                paperId, title, "not_configured", "gemini_provider_not_configured", PromptRevision, model,
                false, 0, null, 0, null, sections);
        }

        var scriptAsset = await db.ContentPaperAssets.AsNoTracking()
            .Where(a => a.PaperId == paperId && a.Role == PaperAssetRole.AudioScript && a.IsPrimary)
            .OrderBy(a => a.DisplayOrder)
            .FirstOrDefaultAsync(ct);
        if (scriptAsset is null) return await EndAsync("skipped", "no_script_asset");

        var previousText = ListeningScriptRepairService.ReadAssetText(paper.ExtractedTextJson, scriptAsset.Id) ?? string.Empty;
        previousCharacters = previousText.Length;
        previousSha = previousText.Length == 0 ? null : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(previousText)));
        if (NeedsTranscript(previousText, scriptAsset.CreatedAt, clock.GetUtcNow()) is null)
        {
            return await EndAsync("skipped", "script_already_usable");
        }

        var audioAssets = await db.ContentPaperAssets.AsNoTracking()
            .Include(a => a.MediaAsset)
            .Where(a => a.PaperId == paperId && a.Role == PaperAssetRole.Audio && a.IsPrimary)
            .ToListAsync(ct);
        var (plan, missingAudio) = PlanSections(audioAssets);
        if (missingAudio.Count > 0) return await EndAsync("skipped", "audio_incomplete:" + string.Join(',', missingAudio));

        var questions = await db.ListeningQuestions.AsNoTracking()
            .Where(q => q.PaperId == paperId && q.QuestionNumber >= 1 && q.QuestionNumber <= 24)
            .Select(q => new { q.QuestionNumber, q.CorrectAnswerJson, q.AcceptedSynonymsJson })
            .ToListAsync(ct);
        var answerKey = questions
            .Select(q => (q.QuestionNumber, Variants: ListeningScriptTranscriptChecks.ReadAnswerVariants(q.CorrectAnswerJson, q.AcceptedSynonymsJson)))
            .ToList();

        var texts = new List<(string Code, string Body)>();
        foreach (var item in plan)
        {
            ct.ThrowIfCancellationRequested();
            var result = await ProcessSectionAsync(paperId, item, answerKey, ct);
            sections.Add(result.Outcome);
            if (result.Text is not null) texts.Add((item.Code, result.Text));
            if (result.Fatal) break;
        }

        if (texts.Count != plan.Count)
        {
            var failed = sections.Where(s => s.Status != "ok").Select(s => s.Section + ":" + (s.Failure ?? "failed"));
            return await EndAsync("incomplete", "sections_failed:" + string.Join(';', failed));
        }

        var hold = new List<string>();
        foreach (var section in sections)
        {
            if (section.WhisperAgreement is double agreement && agreement < MinAgreementToStore)
            {
                hold.Add($"low_agreement:{section.Section}:{agreement:0.00}");
            }
        }

        var keyTotal = sections.Sum(s => s.AnswerKeyTotal ?? 0);
        var keyHits = sections.Sum(s => s.AnswerKeyHits ?? 0);
        if (keyTotal > 0 && (double)keyHits / keyTotal < MinAnswerCoverageToStore)
        {
            hold.Add($"low_answer_key_coverage:{keyHits}/{keyTotal}");
        }

        if (hold.Count > 0) return await EndAsync("held", string.Join(';', hold));

        var header = $"[[OET-LISTENING-SCRIPT v1 source=audio-transcript engine=gemini model={model} revision={PromptRevision} generated={clock.GetUtcNow():yyyy-MM-dd}]]";
        var combined = ListeningScriptMarkers.Build(header, texts);
        var parsed = ListeningScriptParser.Parse(combined);
        if (parsed.Status != ListeningScriptStatus.Verified)
        {
            return await EndAsync("held", $"parse_{parsed.Status}:{string.Join(',', parsed.Issues)}");
        }

        try
        {
            await extraction.ReplaceAssetTextAsync(paperId, scriptAsset.Id, combined, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Storing the transcribed script failed for paper {PaperId}.", paperId);
            db.ChangeTracker.Clear();
            return await EndAsync("failed", "store_failed:" + ex.GetType().Name);
        }

        return await EndAsync("stored", null, stored: true, storedCharacters: combined.Length, parseStatus: parsed.Status);
    }

    // ── Sections ────────────────────────────────────────────────────────────

    private sealed record SectionAudio(string Code, MediaAsset Media);

    private sealed record SectionResult(ListeningScriptSectionOutcome Outcome, string? Text, bool Fatal);

    private sealed record CallResult(SectionDraft? Draft, string? Failure, bool Fatal, bool Retryable);

    /// <summary>One audio file per section. Part B's six question rows (B1..B6) all point at the one file, which is section B.</summary>
    private static (List<SectionAudio> Plan, List<string> Missing) PlanSections(IEnumerable<ContentPaperAsset> audioAssets)
    {
        var byCode = new Dictionary<string, MediaAsset>(StringComparer.Ordinal);
        foreach (var asset in audioAssets.OrderBy(a => a.DisplayOrder))
        {
            if (asset.MediaAsset is null) continue;
            var part = (asset.Part ?? string.Empty).Trim().ToUpperInvariant();
            var code = part is "B1" or "B2" or "B3" or "B4" or "B5" or "B6" ? "B" : part;
            if (code is "A1" or "A2" or "A" or "B" or "C1" or "C2" or "C" && !byCode.ContainsKey(code))
            {
                byCode[code] = asset.MediaAsset;
            }
        }

        var codes = new List<string>();
        if (byCode.ContainsKey("A1") || byCode.ContainsKey("A2")) { codes.Add("A1"); codes.Add("A2"); } else { codes.Add("A"); }
        codes.Add("B");
        if (byCode.ContainsKey("C1") || byCode.ContainsKey("C2")) { codes.Add("C1"); codes.Add("C2"); } else { codes.Add("C"); }

        var missing = codes.Where(code => !byCode.ContainsKey(code)).ToList();
        var plan = codes.Where(byCode.ContainsKey).Select(code => new SectionAudio(code, byCode[code])).ToList();
        return (plan, missing);
    }

    private async Task<SectionResult> ProcessSectionAsync(
        string paperId,
        SectionAudio item,
        IReadOnlyList<(int Number, IReadOnlyList<string> Variants)> answerKey,
        CancellationToken ct)
    {
        var flags = new List<string>();
        byte[] bytes;
        try
        {
            bytes = await ReadAudioAsync(item.Media.StoragePath, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Failed(item.Code, $"audio_unreadable:{ex.GetType().Name}", fatal: false);
        }

        if (bytes.Length > MaxInlineAudioBytes) return Failed(item.Code, $"audio_too_large_for_inline:{bytes.Length}", fatal: false);

        var sha = Convert.ToHexString(SHA256.HashData(bytes));
        if (!string.IsNullOrWhiteSpace(item.Media.Sha256)
            && !string.Equals(item.Media.Sha256, sha, StringComparison.OrdinalIgnoreCase))
        {
            flags.Add("audio_hash_differs_from_record");
        }

        var geminiMime = GeminiMime(item.Media);

        var draft = await FindDraftAsync(paperId, item.Code, sha, ct);
        var calls = 0;
        string? failure = null;
        var fatal = false;
        if (draft is null)
        {
            calls = await CountCallsAsync(paperId, item.Code, ct);
            for (var attempt = 0; attempt < 2 && draft is null; attempt++)
            {
                if (calls >= MaxCallsPerSection)
                {
                    failure ??= "call_limit_reached";
                    break;
                }

                calls++;
                var call = await CallOnceAsync(paperId, item, bytes, geminiMime, sha, calls, ct);
                draft = call.Draft;
                failure = call.Failure;
                if (call.Fatal) fatal = true;
                if (draft is not null || fatal || !call.Retryable) break;
            }
        }

        if (draft is null) return Failed(item.Code, failure ?? "no_transcript", fatal);

        var crossCheck = await FindCrossCheckAsync(paperId, item.Code, sha, ct)
            ?? await CrossCheckAsync(paperId, item, bytes, sha, draft, ct);

        var words = ListeningScriptTranscriptChecks.CountWords(draft.Text);
        var uncertain = ListeningScriptTranscriptChecks.CountUncertain(draft.Text);
        double? wordsPerMinute = item.Media.DurationSeconds is int seconds and > 0 ? words / (seconds / 60d) : null;
        if (wordsPerMinute is double wpm && (wpm < 40 || wpm > 230)) flags.Add($"words_per_minute_out_of_range:{wpm:0}");
        if (uncertain > 0) flags.Add($"uncertain_marks:{uncertain}");
        if (crossCheck is null) flags.Add("no_whisper_crosscheck");
        else if (crossCheck.Agreement < 0.80) flags.Add($"low_agreement:{crossCheck.Agreement:0.00}");

        int? keyHits = null;
        int? keyTotal = null;
        IReadOnlyList<int> missingAnswers = Array.Empty<int>();
        if (AnswerRange(item.Code) is { } range)
        {
            var cover = ListeningScriptTranscriptChecks.CoverAnswers(
                draft.Text,
                answerKey.Where(a => a.Number >= range.First && a.Number <= range.Last));
            if (cover.Total > 0)
            {
                keyHits = cover.Hits;
                keyTotal = cover.Total;
                missingAnswers = cover.MissingQuestionNumbers;
                if (cover.Hits < cover.Total) flags.Add($"answer_key_gaps:{string.Join(',', cover.MissingQuestionNumbers)}");
            }
        }

        var outcome = new ListeningScriptSectionOutcome(
            item.Code, "ok", null, words, uncertain, wordsPerMinute, draft.PromptTokens, draft.CompletionTokens,
            draft.CostUsd + (crossCheck?.CostUsd ?? 0m), calls, draft.FinishReason, crossCheck?.Agreement,
            keyHits, keyTotal, missingAnswers, flags);
        return new SectionResult(outcome, draft.Text, Fatal: false);
    }

    private static SectionResult Failed(string code, string failure, bool fatal)
        => new(
            new ListeningScriptSectionOutcome(
                code, "failed", failure, 0, 0, null, 0, 0, 0m, 0, null, null, null, null,
                Array.Empty<int>(), Array.Empty<string>()),
            null,
            fatal);

    /// <summary>The question numbers whose answers are spoken in this section; Part B and C answers are options, not heard words.</summary>
    private static (int First, int Last)? AnswerRange(string code) => code switch
    {
        "A1" => (1, 12),
        "A2" => (13, 24),
        "A" => (1, 24),
        _ => null,
    };

    // ── Gemini ──────────────────────────────────────────────────────────────

    private async Task<CallResult> CallOnceAsync(
        string paperId, SectionAudio item, byte[] bytes, string mime, string sha, int callNo, CancellationToken ct)
    {
        var model = await transcriber.ResolveModelAsync(ct);
        var requestHash = Hash($"{sha}|{PromptRevision}|{model}|{item.Code}");
        var lease = await recorder.BeginOperationAsync(new DirectAiOperationRequest
        {
            FeatureCode = AiFeatureCodes.AdminListeningScriptTranscribe,
            Module = "listening",
            ResourceId = $"lst:{paperId}:{item.Code}",
            ResourceType = "listening_script_section",
            ResourceVersion = callNo,
            RequestHash = requestHash,
            PromptVersion = PromptVersionLabel,
            ModelRoute = GeminiAudioTranscriber.Provider,
            OperationClass = AiBudgetClasses.ClassForFeature(AiFeatureCodes.AdminListeningScriptTranscribe),
            AllowRetryAfterFailure = false,
        }, ct);

        if (!lease.CanProceed)
        {
            await RecordCallAsync(paperId, item.Code, callNo, "refused", $"lease_{lease.Disposition}", lease.Reason, ct);
            // The next call number is a new identity, so a refusal caused by an earlier, unrecorded call clears itself.
            return new CallResult(null, $"lease_refused:{lease.Disposition}:{lease.Reason}", Fatal: false, Retryable: true);
        }

        var context = new AiUsageContext(
            UserId: null,
            AuthAccountId: null,
            TenantId: null,
            FeatureCode: AiFeatureCodes.AdminListeningScriptTranscribe,
            RulebookVersion: null,
            PromptTemplateId: PromptVersionLabel,
            SystemPrompt: null,
            UserPrompt: null,
            StartedAt: clock.GetUtcNow());
        var stopwatch = Stopwatch.StartNew();
        GeminiAudioTranscript transcript;
        try
        {
            transcript = await DirectAiOperationReconciler.RunAsync(recorder, lease, GeminiAudioTranscriber.Provider, async () =>
            {
                try
                {
                    var result = await transcriber.TranscribeAsync(bytes, mime, Instruction(item.Code), ct);
                    var usage = new AiUsage { PromptTokens = result.PromptTokens, CompletionTokens = result.CompletionTokens };
                    var usageId = await recorder.RecordSuccessAsync(
                        context, GeminiAudioTranscriber.Provider, result.Model, usage, result.LatencyMs,
                        "listening.script.transcribe", result.CostUsd, CancellationToken.None,
                        operationId: lease.OperationId, attemptNumber: lease.AttemptNumber);
                    await recorder.CompleteOperationAsync(
                        lease.OperationId!, AiOperationState.Completed, usageId,
                        GeminiAudioTranscriber.Provider, result.Model, CancellationToken.None, lease.BudgetReservation);
                    return result;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    await recorder.RecordFailureAsync(
                        context, GeminiAudioTranscriber.Provider, model, AiCallOutcome.ProviderError,
                        ErrorCode(ex), Truncate(ex.Message, 500), (int)stopwatch.ElapsedMilliseconds,
                        "listening.script.transcribe.failed", CancellationToken.None,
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
            var code = ErrorCode(ex);
            await RecordCallAsync(paperId, item.Code, callNo, "failed", code, Truncate(ex.Message, 500), ct);
            var retryable = ex is GeminiAudioTranscriptionException { Retryable: true }
                || ex is TaskCanceledException
                || ex is HttpRequestException;
            return new CallResult(null, $"{code}: {Truncate(ex.Message, 200)}", IsFatal(code), retryable);
        }

        transcript = transcript with { Text = Sanitize(transcript.Text) };
        var rejection = Validate(item.Code, transcript);
        if (rejection is not null)
        {
            await RecordCallAsync(paperId, item.Code, callNo, "rejected", rejection, null, ct);
            return new CallResult(null, rejection, Fatal: false, Retryable: true);
        }

        var draft = new SectionDraft(
            item.Code, PromptRevision, sha, transcript.Model, transcript.Text, transcript.PromptTokens,
            transcript.CompletionTokens, transcript.CostUsd, transcript.LatencyMs, transcript.FinishReason, callNo);
        await AuditAsync(DraftAction, "ContentPaper", $"{paperId}:{item.Code}", draft, ct);
        await RecordCallAsync(paperId, item.Code, callNo, "ok", null, null, ct);
        return new CallResult(draft, null, Fatal: false, Retryable: false);
    }

    /// <summary>Why a finished provider answer cannot be a complete transcript of this section, or null when it can.</summary>
    internal static string? Validate(string code, GeminiAudioTranscript transcript)
    {
        if (!string.IsNullOrEmpty(transcript.FinishReason)
            && !string.Equals(transcript.FinishReason, "STOP", StringComparison.OrdinalIgnoreCase))
        {
            return "finish_" + transcript.FinishReason.ToLowerInvariant();
        }

        if (string.IsNullOrWhiteSpace(transcript.Text)) return "empty_transcript";

        var words = ListeningScriptTranscriptChecks.CountWords(transcript.Text);
        var minimum = code is "A1" or "A2" or "A" ? 200 : 400;
        if (words < minimum) return $"too_short:{words}";

        if (ListeningScriptTranscriptChecks.LabelledLineRatio(transcript.Text) < 0.5) return "no_speaker_labels";

        if (code == "B")
        {
            // The six extracts are told apart by the announcer's "Now look at question 25" ... "question 30".
            var missing = Enumerable.Range(25, 6)
                .Where(number => !Regex.IsMatch(
                    transcript.Text,
                    $@"question\s*{number}\b",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                    TimeSpan.FromSeconds(2)))
                .ToList();
            if (missing.Count > 0) return "part_b_announcements_missing:" + string.Join(',', missing);
        }

        return null;
    }

    private static readonly Regex Bullet = new(@"^[-*•]\s+", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>
    /// Removes the markdown a model sometimes adds despite the instruction (code fences, bold markers, bullets). The words
    /// themselves are never touched.
    /// </summary>
    internal static string Sanitize(string text)
    {
        var lines = new List<string>();
        foreach (var raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("```", StringComparison.Ordinal)) continue;

            line = Bullet.Replace(line.Replace("**", string.Empty).Replace("__", string.Empty), string.Empty).Trim();
            if (line.Length > 0) lines.Add(line);
        }

        return string.Join('\n', lines);
    }

    private static bool IsFatal(string code)
        => code is "provider_keyless" or "provider_inactive" or "http_401" or "http_403" or "http_404";

    private static string ErrorCode(Exception ex) => ex switch
    {
        GeminiAudioTranscriptionException g => g.Code,
        TaskCanceledException => "timeout",
        HttpRequestException => "transport_error",
        _ => "error_" + ex.GetType().Name,
    };

    /// <summary>The instruction sent with each section's audio. Changing it means bumping <see cref="PromptRevision"/>.</summary>
    internal static string Instruction(string code)
    {
        var scope = code switch
        {
            "A1" => "This audio is Part A, Extract 1: a consultation between a health professional and a patient. It may begin with the exam announcer.",
            "A2" => "This audio is Part A, Extract 2: a consultation between a health professional and a patient. It may begin with the exam announcer.",
            "A" => "This audio is Part A: consultations between health professionals and patients. It may include the exam announcer.",
            "B" => "This audio is Part B: six short workplace recordings. The announcer introduces each one (for example \"Now look at question 25\") before it plays.",
            "C1" => "This audio is Part C, Extract 1: a longer recording (an interview or a presentation) about a healthcare topic. It begins with the announcer.",
            "C2" => "This audio is Part C, Extract 2: a longer recording (an interview or a presentation) about a healthcare topic. It begins with the announcer.",
            _ => "This audio is Part C: longer recordings (interviews or presentations) about healthcare topics. It begins with the announcer.",
        };

        return string.Join(
            "\n",
            "You are a professional transcriber. The audio is part of an official Occupational English Test (OET) Listening sub-test practice paper.",
            string.Empty,
            scope,
            string.Empty,
            "Write a complete, word-for-word transcript of everything that is spoken, from the first word to the last word, in the order it is spoken.",
            string.Empty,
            "Rules (all are mandatory):",
            "1. Verbatim only. Transcribe exactly what is said. Never summarise, shorten, paraphrase, correct, improve or complete anything. Keep repeated words, false starts and audible fillers such as \"um\", \"er\" and \"mm\". Never skip a sentence because it seems unimportant.",
            "2. Include EVERY spoken word, including the announcer's instructions and question announcements (for example \"You now have thirty seconds to look at the notes\", \"Now look at question 25\", \"That is the end of Part B\").",
            "3. Write one speaker turn per line, in exactly this form: Speaker: what the speaker said",
            "   - Use \"Narrator\" for the announcer who gives the exam instructions.",
            "   - Name the other speakers by role: Doctor, Patient, Nurse, Pharmacist, Physiotherapist, Dietitian, Manager, Colleague, Tutor, Trainee, Interviewer, Presenter, Researcher. If the announcer or the speakers give a name, you may use the title and surname instead (for example \"Dr Ericson\"). If two speakers share a role add a letter (\"Nurse A\", \"Nurse B\"). If you cannot tell who is speaking use \"Speaker 1\", \"Speaker 2\". Never write a label in capital letters (write \"Doctor\", not \"GP\").",
            "   - Use the same label for the same person throughout. Never put a colon anywhere in a line except straight after the speaker label.",
            "4. Write numbers, doses, units, dates, times, ages, telephone numbers, drug names and every other medical term exactly as spoken. Use numerals for quantities, doses, ages, dates, times and measurements (for example \"30 milligrams\", \"4 or 5 cups\", \"12 July\") and words for \"one\" and \"two\" in ordinary phrases (for example \"one of the\", \"two weeks\"). Use standard medical spelling for drug names and conditions.",
            "5. When the announcer introduces a question, write the word \"question\" followed by the numeral, for example \"Now look at question 25.\"",
            "6. If you are not sure of a word, write your best reading followed by [?]. If a stretch cannot be understood at all write [inaudible]. Never invent words to fill a gap.",
            "7. For a silence of about five seconds or longer (for example while candidates read the questions) write one line [pause: N seconds], rounding N to the nearest five. Write [beep] on its own line for a tone.",
            "8. Do not translate. Do not add titles, notes, timestamps, commentary, markdown or code fences. Output only the transcript lines.");
    }

    // ── Whisper cross-read ──────────────────────────────────────────────────

    private async Task<SectionCrossCheck?> CrossCheckAsync(
        string paperId, SectionAudio item, byte[] bytes, string sha, SectionDraft draft, CancellationToken ct)
    {
        var whisper = (await runtimeSettings.GetAsync(ct)).SpeakingWhisper;
        if (!whisper.IsConfigured
            || string.IsNullOrWhiteSpace(whisper.ApiKey)
            || string.IsNullOrWhiteSpace(whisper.BaseUrl))
        {
            return null;
        }

        var label = item.Code + "w";
        var calls = await CountCallsAsync(paperId, label, ct);
        if (calls >= MaxCrossChecksPerSection) return null;
        var callNo = calls + 1;

        const string provider = "whisper-asr";
        var model = string.IsNullOrWhiteSpace(whisper.Model) ? "whisper-1" : whisper.Model.Trim();
        var seconds = item.Media.DurationSeconds ?? 0;
        var cost = Math.Round(seconds / 60m * WhisperUsdPerMinute, 4);

        var lease = await recorder.BeginOperationAsync(new DirectAiOperationRequest
        {
            FeatureCode = AiFeatureCodes.AdminListeningScriptTranscribe,
            Module = "listening",
            ResourceId = $"lst:{paperId}:{label}",
            ResourceType = "listening_script_crosscheck",
            ResourceVersion = callNo,
            RequestHash = Hash($"{sha}|{PromptRevision}|{model}|{label}"),
            PromptVersion = CrossCheckPromptLabel,
            ModelRoute = provider,
            OperationClass = AiBudgetClasses.ClassForFeature(AiFeatureCodes.AdminListeningScriptTranscribe),
            AllowRetryAfterFailure = false,
        }, ct);
        if (!lease.CanProceed)
        {
            await RecordCallAsync(paperId, label, callNo, "refused", $"lease_{lease.Disposition}", lease.Reason, ct);
            return null;
        }

        var context = new AiUsageContext(
            UserId: null,
            AuthAccountId: null,
            TenantId: null,
            FeatureCode: AiFeatureCodes.AdminListeningScriptTranscribe,
            RulebookVersion: null,
            PromptTemplateId: CrossCheckPromptLabel,
            SystemPrompt: null,
            UserPrompt: null,
            StartedAt: clock.GetUtcNow());
        var stopwatch = Stopwatch.StartNew();
        string whisperText;
        try
        {
            whisperText = await DirectAiOperationReconciler.RunAsync(recorder, lease, provider, async () =>
            {
                try
                {
                    var text = await WhisperReadAsync(whisper.BaseUrl, whisper.ApiKey!, model, bytes, item.Media, ct);
                    var usageId = await recorder.RecordSuccessAsync(
                        context, provider, model, usage: null, (int)stopwatch.ElapsedMilliseconds,
                        "listening.script.crosscheck", cost, CancellationToken.None,
                        operationId: lease.OperationId, attemptNumber: lease.AttemptNumber);
                    await recorder.CompleteOperationAsync(
                        lease.OperationId!, AiOperationState.Completed, usageId, provider, model,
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
                        context, provider, model, AiCallOutcome.ProviderError, ErrorCode(ex), Truncate(ex.Message, 500),
                        (int)stopwatch.ElapsedMilliseconds, "listening.script.crosscheck.failed", CancellationToken.None,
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
            logger.LogWarning(ex, "Whisper cross-read failed for paper {PaperId} section {Section}.", paperId, item.Code);
            await RecordCallAsync(paperId, label, callNo, "failed", ErrorCode(ex), Truncate(ex.Message, 500), ct);
            return null;
        }

        await RecordCallAsync(paperId, label, callNo, "ok", null, null, ct);

        var ours = ListeningScriptTranscriptChecks.Tokens(draft.Text);
        var theirs = ListeningScriptTranscriptChecks.Tokens(whisperText);
        var result = new SectionCrossCheck(
            item.Code, PromptRevision, sha, model,
            Math.Round(ListeningScriptTranscriptChecks.Agreement(ours, theirs), 4),
            theirs.Count, ours.Count, cost);
        await AuditAsync(CrossCheckAction, "ContentPaper", $"{paperId}:{item.Code}", result, ct);
        return result;
    }

    private async Task<string> WhisperReadAsync(
        string baseUrl, string apiKey, string model, byte[] bytes, MediaAsset media, CancellationToken ct)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("audio/mpeg");
        form.Add(file, "file", "audio." + SafeExtension(media.Format));
        form.Add(new StringContent(model), "model");
        form.Add(new StringContent("en"), "language");
        form.Add(new StringContent("0"), "temperature");
        form.Add(new StringContent("text"), "response_format");

        var client = httpClientFactory.CreateClient("ConversationWhisperClient");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        using var response = await client.PostAsync($"{baseUrl.TrimEnd('/')}/audio/transcriptions", form, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Whisper returned {(int)response.StatusCode}: {Truncate(body, 200)}");
        }

        return body.Trim();
    }

    private static string SafeExtension(string? format)
    {
        var cleaned = new string((format ?? string.Empty).Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        return cleaned.Length is > 0 and <= 5 ? cleaned : "mp3";
    }

    // ── Audit trail ─────────────────────────────────────────────────────────

    private async Task<SectionDraft?> FindDraftAsync(string paperId, string code, string sha, CancellationToken ct)
    {
        var resourceId = $"{paperId}:{code}";
        var rows = await db.AuditEvents.AsNoTracking()
            .Where(e => e.ActorId == ActorId && e.Action == DraftAction && e.ResourceId == resourceId)
            .OrderByDescending(e => e.OccurredAt)
            .Select(e => e.Details)
            .Take(5)
            .ToListAsync(ct);
        foreach (var details in rows)
        {
            var draft = TryRead<SectionDraft>(details);
            if (draft is not null
                && draft.Revision == PromptRevision
                && string.Equals(draft.AudioSha256, sha, StringComparison.OrdinalIgnoreCase))
            {
                return draft;
            }
        }

        return null;
    }

    private async Task<SectionCrossCheck?> FindCrossCheckAsync(string paperId, string code, string sha, CancellationToken ct)
    {
        var resourceId = $"{paperId}:{code}";
        var rows = await db.AuditEvents.AsNoTracking()
            .Where(e => e.ActorId == ActorId && e.Action == CrossCheckAction && e.ResourceId == resourceId)
            .OrderByDescending(e => e.OccurredAt)
            .Select(e => e.Details)
            .Take(5)
            .ToListAsync(ct);
        foreach (var details in rows)
        {
            var check = TryRead<SectionCrossCheck>(details);
            if (check is not null
                && check.Revision == PromptRevision
                && string.Equals(check.AudioSha256, sha, StringComparison.OrdinalIgnoreCase))
            {
                return check;
            }
        }

        return null;
    }

    private Task<int> CountCallsAsync(string paperId, string label, CancellationToken ct)
    {
        var resourceId = $"{paperId}:{label}:{PromptRevision}";
        return db.AuditEvents.AsNoTracking()
            .CountAsync(e => e.ActorId == ActorId && e.Action == CallAction && e.ResourceId == resourceId, ct);
    }

    private Task RecordCallAsync(
        string paperId, string label, int callNo, string outcome, string? code, string? message, CancellationToken ct)
        => AuditAsync(
            CallAction,
            "ContentPaper",
            $"{paperId}:{label}:{PromptRevision}",
            new { CallNo = callNo, Outcome = outcome, Code = code, Message = message, PromptRevision },
            ct);

    private async Task AuditAsync(string action, string resourceType, string resourceId, object details, CancellationToken ct)
    {
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = DateTimeOffset.UtcNow,
            ActorId = ActorId,
            ActorName = nameof(ListeningScriptTranscriptionService),
            Action = action,
            ResourceType = resourceType,
            ResourceId = resourceId,
            Details = JsonSerializer.Serialize(details, details.GetType()),
        });
        await db.SaveChangesAsync(ct);
    }

    private static T? TryRead<T>(string? json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<T>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static int ReadPromptRevision(string? details)
    {
        if (string.IsNullOrWhiteSpace(details)) return 0;
        try
        {
            using var document = JsonDocument.Parse(details);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("PromptRevision", out var value)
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

    // ── Helpers ─────────────────────────────────────────────────────────────

    private async Task<byte[]> ReadAudioAsync(string storagePath, CancellationToken ct)
    {
        await using var stream = await storage.OpenReadAsync(storagePath, ct);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct);
        return buffer.ToArray();
    }

    private static string GeminiMime(MediaAsset media)
    {
        var format = (media.Format ?? string.Empty).Trim().ToLowerInvariant();
        var mime = (media.MimeType ?? string.Empty).Trim().ToLowerInvariant();
        if (format == "mp3" || mime.Contains("mpeg") || mime.Contains("mp3")) return "audio/mp3";
        if (format == "wav" || mime.Contains("wav")) return "audio/wav";
        return string.IsNullOrWhiteSpace(mime) ? "audio/mp3" : mime;
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}

/// <summary>
/// Periodically transcribes the scripts that were never supplied. Registered through
/// <see cref="Ai.AiCostBearingHostedServiceRegistration"/> because the calls are paid: in production only the ai-worker
/// runs it. A cycle in which no paper needs a script costs one small query.
/// </summary>
public sealed class ListeningScriptTranscriptionWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<ListeningScriptTranscriptionWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(Random.Shared.Next(60, 120)), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Listening script transcription tick failed."); }

            try { await Task.Delay(Interval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        if (!configuration.GetValue("Listening:ScriptTranscription:Enabled", true)) return;

        IReadOnlyList<string> paperIds;
        using (var scope = scopeFactory.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IListeningScriptTranscriptionService>();
            paperIds = await service.FindCandidatePaperIdsAsync(ct);
        }

        if (paperIds.Count == 0) return;

        var parallel = Math.Clamp(configuration.GetValue("Listening:ScriptTranscription:MaxParallelPapers", 3), 1, 6);
        logger.LogInformation(
            "{Event} papers={Papers} parallel={Parallel}", "listening.script.transcribe_tick", paperIds.Count, parallel);

        await Parallel.ForEachAsync(
            paperIds,
            new ParallelOptions { MaxDegreeOfParallelism = parallel, CancellationToken = ct },
            async (paperId, token) =>
            {
                try
                {
                    using var scope = scopeFactory.CreateScope();
                    var service = scope.ServiceProvider.GetRequiredService<IListeningScriptTranscriptionService>();
                    await service.TranscribePaperAsync(paperId, token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Listening script transcription failed for paper {PaperId}.", paperId);
                }
            });
    }
}

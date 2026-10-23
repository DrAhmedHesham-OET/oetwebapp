using System.Diagnostics;
using System.Globalization;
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
using OetLearner.Api.Services.TunableConfig;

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
    int BilledCalls,
    string? FinishReason,
    string? Model,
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

/// <summary>
/// How closely the independent recogniser's reading of the same audio matches the transcript. <c>Reader</c> 3 = the audio was
/// read in pieces with the recogniser's loops cut, repeated sentences included (<see cref="IListeningWhisperSectionReader"/>);
/// 2 = the same without the long-sentence loops; 0 = one read of the whole file, which loses its place after a long silence.
/// Only the current reader's cross-check is trusted; an older one is made again (its pieces are kept, so that is free).
/// </summary>
internal sealed record SectionCrossCheck(
    string Section,
    int Revision,
    string AudioSha256,
    string Model,
    double Agreement,
    int WhisperWords,
    int TranscriptWords,
    decimal CostUsd,
    int Reader = 0);

public sealed class ListeningScriptTranscriptionService(
    LearnerDbContext db,
    IFileStorage storage,
    IContentTextExtractionService extraction,
    IGeminiAudioTranscriber transcriber,
    IDirectAiCallRecorder recorder,
    IListeningWhisperClient whisper,
    IListeningWhisperSectionReader sectionReader,
    TimeProvider clock,
    ILogger<ListeningScriptTranscriptionService> logger) : IListeningScriptTranscriptionService
{
    /// <summary>
    /// Bump when the instruction below changes. The call counters restart under a new revision; drafts of earlier revisions
    /// are reused (see <see cref="MinReusableRevision"/>), so a better prompt costs nothing for audio already transcribed.
    /// </summary>
    /// <remarks>
    /// 2 (22 Oct 2026) = the instruction asks for cues on their own line, paragraphs inside a long turn and every Part B
    /// announcement as its own line; the call counters start again (Atlas Sample Test 12 Part B had used all six calls of
    /// revision 1 without one acceptable answer).
    /// 3 (22 Oct 2026, evening) = the instruction is unchanged and the allowances start again. Revision 2 had spent them on
    /// passes the quota refused and on storing a lite transcript over itself, so five papers stood at "six runs" and two
    /// Part B sections at "six calls" while a full model could answer: no lite transcript was ever rewritten after 07:15 UTC.
    /// 4 (23 Oct 2026) = the instruction is unchanged; the owner's key is paid, so a transcript written by any model other than
    /// the provider row's own (3.8 Flash) is written again by it, and the allowances start again for that.
    /// </remarks>
    internal const int PromptRevision = 4;

    /// <summary>
    /// Drafts and cross-checks written under this revision or a later one are reused (each is checked again by today's
    /// rules), so a new prompt revision resets the counters without paying for audio that was already transcribed.
    /// </summary>
    internal const int MinReusableRevision = 1;

    /// <summary>
    /// Bump when the checks a transcript must pass before it is stored get stricter. A stored transcript below this
    /// revision is checked again (its drafts are reused, so no Gemini call is repeated) and re-stored.
    /// 1 = Gemini transcript, Part A answer coverage; 2 = adds the Whisper cross-read as a requirement, the word-count
    /// ratio, and the Part B headings check; 3 = adds the structure checks (a Part A consultation written as one narrator
    /// line was stored on 22 Oct 2026) and cues on their own line; 4 = long turns in paragraphs, spelled-out Part B
    /// question numbers as numerals, and a Part B announcement the audio does not contain is removed (four stored
    /// scripts carried announcements a model had invented to satisfy the old "all six announcements" check); 5 = pause cues
    /// shorter than four seconds are dropped.
    /// </summary>
    internal const int VerificationRevision = 5;

    // The label is part of an AI operation's identity, so it follows the revision: a new prompt is a new operation.
    internal static readonly string PromptVersionLabel = $"lst-transcribe.v{PromptRevision}";

    /// <summary>The cross-check reader this build writes (see <see cref="SectionCrossCheck"/>).</summary>
    internal const int CrossCheckReader = 3;

    internal const string ActorId = "system:listening-script-transcribe";
    internal const string DraftAction = "listening.script.transcribe_draft";
    internal const string CallAction = "listening.script.transcribe_call";
    internal const string CrossCheckAction = "listening.script.transcribe_crosscheck";
    internal const string RunAction = "listening.script.transcribe_run";
    internal const string RejectedAction = "listening.script.transcribe_rejected";

    /// <summary>Gemini calls the provider answered (a transcript, or one the checks rejected) allowed per section and revision.</summary>
    internal static int MaxCallsPerSection => Tunables.ListeningTranscribeMaxCallsPerSection.Value;

    /// <summary>Runs per paper and revision before the worker leaves a paper alone (a person must look at it).</summary>
    internal static int MaxRunsPerRevision => Tunables.ListeningTranscribeMaxRunsPerRevision.Value;

    private static TimeSpan MinimumGapBetweenRuns => TimeSpan.FromMinutes(Tunables.ListeningTranscribeMinGapMinutes.Value);

    /// <summary>Attempts at one section in one run; each waits longer than the last (or the provider's own retry delay).</summary>
    private static int MaxAttemptsPerRun => Tunables.ListeningTranscribeMaxAttemptsPerRun.Value;

    /// <summary>Pause before the second attempt (twice that before the third), so a rate limit or an overload can clear.</summary>
    private static TimeSpan RetryDelay => TimeSpan.FromSeconds(Tunables.ListeningTranscribeRetryDelaySeconds.Value);

    /// <summary>
    /// A transcript is not stored when a section's two readings agree less than this. A transcript that is accurate but
    /// cut short agrees at about 2r/(1+r) of the recogniser's length r, so 0.75 also catches one missing a third of the audio.
    /// </summary>
    internal static double MinAgreementToStore => Tunables.ListeningTranscribeMinAgreement.Value;

    /// <summary>... or when the transcript has fewer than this share, or more than the other share, of the other recogniser's words.</summary>
    internal static double MinWordRatioToStore => Tunables.ListeningTranscribeMinWordRatio.Value;

    internal static double MaxWordRatioToStore => Tunables.ListeningTranscribeMaxWordRatio.Value;

    /// <summary>... or when fewer than this share of Part A's authored answers are heard in it.</summary>
    internal static double MinAnswerCoverageToStore => Tunables.ListeningTranscribeMinAnswerCoverage.Value;

    /// <summary>A Part A consultation is a conversation: no turn averages more words than this (the real ones average 40 to 60).</summary>
    internal static int MaxWordsPerPartATurn => Tunables.ListeningTranscribeMaxWordsPerPartATurn.Value;

    /// <summary>Part B is six short exchanges with the announcer's lines between them: far more turns than this (the real ones have 40 or more).</summary>
    internal static int MinTurnsInPartB => Tunables.ListeningTranscribeMinTurnsInPartB.Value;

    private static int MaxInlineAudioBytes => Tunables.ListeningTranscribeMaxInlineAudioMb.Value * 1024 * 1024;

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

        // A transcript a "lite" model wrote (the only model with quota that day) is written again as soon as a full model
        // can answer; while none can, those papers are left alone.
        var fullModel = await transcriber.HasFullModelAsync(ct);
        var preferred = await transcriber.PreferredModelAsync(ct);
        var needing = new List<string>();
        foreach (var asset in assets.OrderBy(a => a.PaperId, StringComparer.Ordinal))
        {
            var text = ListeningScriptRepairService.ReadAssetText(asset.Json, asset.Id);
            if (StillNeedsTranscript(text, asset.CreatedAt, now, fullModel, preferred) && !needing.Contains(asset.PaperId))
            {
                needing.Add(asset.PaperId);
            }
        }

        if (needing.Count == 0) return needing;

        var runs = await db.AuditEvents.AsNoTracking()
            .Where(e => e.ActorId == ActorId && e.Action == RunAction && e.ResourceId != null && needing.Contains(e.ResourceId))
            .Select(e => new { e.ResourceId, e.OccurredAt, e.Details })
            .ToListAsync(ct);

        var candidates = new List<string>();
        foreach (var paperId in needing)
        {
            var mine = runs
                .Where(r => r.ResourceId == paperId)
                .Select(r => (r.OccurredAt, Summary: ReadRunSummary(r.Details)))
                .Where(r => r.Summary.Revision == PromptRevision && !r.Summary.Legacy)
                .OrderBy(r => r.OccurredAt)
                .ToList();

            // A run that billed a call, or concluded something (held, stored, failed), counts toward the cap. A run that
            // only met a refusal (quota, overload, audio not ready) cost nothing and does not; instead each such run in a
            // row triples the wait before the next (10 minutes, then 30 at most), so a lasting refusal is tried now and then,
            // not every ten minutes.
            if (mine.Count(r => r.Summary.Billed > 0 || r.Summary.Outcome is "held" or "stored" or "failed") >= MaxRunsPerRevision)
            {
                continue;
            }

            var trailingRefused = 0;
            for (var i = mine.Count - 1; i >= 0; i--)
            {
                if (mine[i].Summary.Billed > 0 || mine[i].Summary.Outcome is not ("incomplete" or "skipped")) break;
                trailingRefused++;
            }

            if (mine.Count > 0)
            {
                var wait = TimeSpan.FromMinutes(Math.Min(MaximumRefusedBackoff.TotalMinutes, MinimumGapBetweenRuns.TotalMinutes * Math.Pow(3, Math.Max(0, trailingRefused - 1))));
                if (now - mine[^1].OccurredAt < wait) continue;
            }

            candidates.Add(paperId);
        }

        return candidates;
    }

    // A refused call costs nothing, so the cap is short: once the account is funded the job resumes within half an hour.
    private static TimeSpan MaximumRefusedBackoff => TimeSpan.FromMinutes(Tunables.ListeningTranscribeMaxRefusedBackoffMinutes.Value);

    /// <summary>
    /// The prompt revision, outcome and number of billed calls recorded in a run event. <c>Legacy</c> marks a run written
    /// before billed calls were recorded (the first production run, which died of memory and a request burst rather than
    /// of anything about the papers): it neither counts toward the cap nor lengthens the wait.
    /// </summary>
    private static (int Revision, string? Outcome, int Billed, bool Legacy) ReadRunSummary(string? details)
    {
        if (string.IsNullOrWhiteSpace(details)) return (0, null, 0, true);
        try
        {
            using var document = JsonDocument.Parse(details);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return (0, null, 0, true);

            var revision = root.TryGetProperty("PromptRevision", out var r) && r.ValueKind == JsonValueKind.Number && r.TryGetInt32(out var number)
                ? number
                : 0;
            var outcome = root.TryGetProperty("Outcome", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString() : null;
            var billed = 0;
            var recordsBilledCalls = false;
            if (root.TryGetProperty("Sections", out var sections) && sections.ValueKind == JsonValueKind.Array)
            {
                foreach (var section in sections.EnumerateArray())
                {
                    if (section.TryGetProperty("BilledCalls", out var b) && b.ValueKind == JsonValueKind.Number && b.TryGetInt32(out var n))
                    {
                        recordsBilledCalls = true;
                        billed += n;
                    }
                }
            }

            // A run that stopped before any section started (paper missing, audio incomplete) has no sections at all and
            // is still a current-shape event when it carries the Outcome of a current run.
            var current = recordsBilledCalls || outcome is "skipped" or "failed" or "held" or "stored";
            return (revision, outcome, billed, !current);
        }
        catch (JsonException)
        {
            return (0, null, 0, true);
        }
    }

    /// <summary>The paper's text needs a transcript (<see cref="NeedsTranscript"/>), or is one a lite model wrote and a full model can now replace.</summary>
    private static bool StillNeedsTranscript(
        string? text, DateTimeOffset assetCreatedAt, DateTimeOffset now, bool fullModelAvailable, string? preferredModel)
        => NeedsTranscript(text, assetCreatedAt, now) is not null
            || (fullModelAvailable && WrittenByLiteModel(text))
            || (preferredModel is not null && WrittenByOtherModel(text, preferredModel));

    /// <summary>True for a stored transcript whose header names a model other than the preferred one among its writers.</summary>
    internal static bool WrittenByOtherModel(string? text, string preferredModel)
        => ListeningScriptMarkers.ReadHeaderValue(text, "model") is { } models
            && models.Split('+', StringSplitOptions.RemoveEmptyEntries)
                .Any(m => !string.Equals(GeminiAudioTranscriber.Canonical(m), preferredModel, StringComparison.OrdinalIgnoreCase));

    /// <summary>True for a stored transcript whose header names a "lite" model among its writers.</summary>
    internal static bool WrittenByLiteModel(string? text)
        => ListeningScriptMarkers.ReadHeaderValue(text, "model") is { } models
            && models.Split('+', StringSplitOptions.RemoveEmptyEntries).Any(GeminiAudioTranscriber.IsLite);

    private static readonly Regex GeneratedStamp = new(
        @"generated=\d{4}-\d{2}-\d{2}",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    /// <summary>True when the two scripts differ at most in the day their header says they were generated.</summary>
    private static bool SameScriptIgnoringDate(string stored, string written)
        => string.Equals(
            GeneratedStamp.Replace(stored.Trim(), "generated=-"),
            GeneratedStamp.Replace(written.Trim(), "generated=-"),
            StringComparison.Ordinal);

    /// <summary>
    /// Why a paper's cached script text is not a usable script, or null when it is (or is already a transcript that
    /// passed the current checks). Real scripts that merely read badly are the repair worker's concern and are never
    /// replaced here.
    /// </summary>
    internal static string? NeedsTranscript(string? text, DateTimeOffset assetCreatedAt, DateTimeOffset now)
    {
        if (ListeningScriptMarkers.IsMarked(text))
        {
            // A transcript stored under an older prompt or weaker checks is checked again; its drafts are reused.
            return ListeningScriptMarkers.ReadHeaderNumber(text, "revision") < PromptRevision
                || ListeningScriptMarkers.ReadHeaderNumber(text, "verification") < VerificationRevision
                    ? "transcript_needs_reverification"
                    : null;
        }

        // Give the PDF reader and the OCR repair a chance first: a fresh upload is read by the content worker within minutes.
        if (now - assetCreatedAt < TimeSpan.FromHours(Tunables.ListeningTranscribeFreshUploadGraceHours.Value)) return null;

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
        var fullModelAtStart = await transcriber.HasFullModelAsync(ct);
        var preferredAtStart = await transcriber.PreferredModelAsync(ct);
        if (!StillNeedsTranscript(previousText, scriptAsset.CreatedAt, clock.GetUtcNow(), fullModelAtStart, preferredAtStart))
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
            // Part B and C have no answer key to be heard in them, so the second recogniser is the only independent
            // evidence the transcript is the audio. A section it could not read is held, never stored on one reading.
            if (section.WhisperAgreement is not double agreement)
            {
                hold.Add($"no_crosscheck:{section.Section}");
            }
            else if (agreement < MinAgreementToStore)
            {
                hold.Add($"low_agreement:{section.Section}:{agreement:0.00}");
            }

            foreach (var flag in section.Flags)
            {
                if (flag.StartsWith("word_count_ratio_severe:", StringComparison.Ordinal))
                {
                    hold.Add($"{flag}:{section.Section}");
                }
            }
        }

        var keyTotal = sections.Sum(s => s.AnswerKeyTotal ?? 0);
        var keyHits = sections.Sum(s => s.AnswerKeyHits ?? 0);
        if (keyTotal > 0 && (double)keyHits / keyTotal < MinAnswerCoverageToStore)
        {
            hold.Add($"low_answer_key_coverage:{keyHits}/{keyTotal}");
        }

        if (hold.Count > 0)
        {
            // A missing second reading is a gap to fill, not a verdict on the transcript: that run does not count toward
            // the cap, so a Whisper outage cannot use up the paper's runs.
            var onlyMissingReadings = hold.All(h => h.StartsWith("no_crosscheck:", StringComparison.Ordinal));
            return await EndAsync(onlyMissingReadings ? "incomplete" : "held", string.Join(';', hold));
        }

        var generated = clock.GetUtcNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        // The models that actually wrote the sections (a spent or overloaded model is replaced by another mid-paper).
        var writers = sections.Select(s => s.Model).Where(m => !string.IsNullOrWhiteSpace(m)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var modelLabel = writers.Count == 0 ? model : string.Join('+', writers);
        var header = $"[[OET-LISTENING-SCRIPT v1 source=audio-transcript engine=gemini model={modelLabel} revision={PromptRevision} verification={VerificationRevision} generated={generated}]]";
        var combined = ListeningScriptMarkers.Build(header, texts);
        var parsed = ListeningScriptParser.Parse(combined);
        if (parsed.Status != ListeningScriptStatus.Verified)
        {
            return await EndAsync("held", $"parse_{parsed.Status}:{string.Join(',', parsed.Issues)}");
        }

        // Part B headings ("Question 25" ... "Question 30") appear in the review only when the recording announces all six
        // extracts; a recording that does not is shown as one continuous section, never half-labelled, so a heading count
        // is not a condition of storing (it used to be, and it made models invent the announcements).

        // The calls above took minutes. A real script written meanwhile (the repair worker, an admin upload) must not be
        // replaced by a transcript, so the paper's text is read again and the write goes ahead only if it still needs one.
        var currentJson = await db.ContentPapers.AsNoTracking()
            .Where(p => p.Id == paperId)
            .Select(p => p.ExtractedTextJson)
            .FirstOrDefaultAsync(ct);
        // (Our own earlier transcript, replaced by a better one, still "needs a transcript" here by the same test as at the start.)
        var currentText = ListeningScriptRepairService.ReadAssetText(currentJson, scriptAsset.Id);
        if (!StillNeedsTranscript(currentText, scriptAsset.CreatedAt, clock.GetUtcNow(), fullModelAtStart, preferredAtStart))
        {
            return await EndAsync("skipped", "script_changed_during_run");
        }

        // A pass that could only bring back the transcript the paper already has (the better model was refused or
        // overloaded, so every lite draft stood) does not write it over itself: that used up the paper's runs for nothing.
        if (currentText is not null && SameScriptIgnoringDate(currentText, combined))
        {
            return await EndAsync("skipped", "no_better_transcript");
        }

        try
        {
            if (await extraction.ReplaceAssetTextAsync(paperId, scriptAsset.Id, combined, ct) <= 0)
            {
                return await EndAsync("failed", "store_wrote_nothing");
            }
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

    private sealed record CallResult(
        SectionDraft? Draft, string? Failure, bool Fatal, bool Retryable, TimeSpan? RetryAfter = null, bool Billed = false);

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
        if (item.Media.SizeBytes > MaxInlineAudioBytes)
        {
            return Failed(item.Code, $"audio_too_large_for_inline:{item.Media.SizeBytes}", fatal: false);
        }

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

        // A draft a lite model wrote is set aside while a full model can answer: the section is transcribed again.
        var setAsideLite = await transcriber.HasFullModelAsync(ct);
        var preferredModel = await transcriber.PreferredModelAsync(ct);
        var draft = await FindDraftAsync(paperId, item.Code, sha, setAsideLite, preferredModel, ct);
        var callsMade = 0;
        var billedMade = 0;
        string? failure = null;
        var fatal = false;
        if (draft is null)
        {
            // Two counters on purpose. Every recorded call, whatever came of it, gives the next call its own identity;
            // only the calls the provider actually answered (and may have billed) count toward the spending bound, so a
            // quota or overload refusal costs nothing and never uses up the allowance.
            var callNo = await CountCallsAsync(paperId, item.Code, ct);
            var billed = await CountBilledCallsAsync(paperId, item.Code, ct);
            for (var attempt = 0; attempt < MaxAttemptsPerRun && draft is null; attempt++)
            {
                if (billed >= MaxCallsPerSection)
                {
                    failure ??= "call_limit_reached";
                    break;
                }

                callNo++;
                callsMade++;
                var call = await CallOnceAsync(paperId, item, bytes, geminiMime, sha, callNo, ct);
                if (call.Billed)
                {
                    billed++;
                    billedMade++;
                }

                draft = call.Draft;
                failure = call.Failure;
                if (call.Fatal) fatal = true;
                if (draft is not null || fatal || !call.Retryable) break;
                if (attempt < MaxAttemptsPerRun - 1)
                {
                    await Task.Delay(OetLearner.Api.Services.Ai.AiBackoff.WithJitter(call.RetryAfter ?? TimeSpan.FromSeconds(RetryDelay.TotalSeconds * Math.Min(attempt + 1, 3))), ct);
                }
            }
        }

        // The better model could not write the section (its quota is spent, it is overloaded, the call limit was reached on
        // an earlier day's attempts): the lite draft that passed every check stands rather than the section failing.
        if (draft is null && (setAsideLite || preferredModel is not null))
        {
            draft = await FindDraftAsync(paperId, item.Code, sha, setAsideLiteDrafts: false, preferredModel: null, ct);
            if (draft is not null) fatal = false;
        }

        if (draft is null) return Failed(item.Code, failure ?? "no_transcript", fatal, callsMade, billedMade);

        // A draft kept from an earlier run is cleaned again with today's rules (idempotent).
        var text = Sanitize(draft.Text);

        // The independent reading of the audio, taken once (its pieces are kept, so a repeat costs nothing): it is the
        // second opinion on the transcript and, for Part B, the evidence of which announcements the audio really contains.
        var credentials = await whisper.ResolveAsync(ct);
        WhisperSectionText? whisperRead = null;
        if (credentials is not null && item.Code == "B")
        {
            whisperRead = await sectionReader.ReadAsync(new WhisperSectionRequest(paperId, item.Code, item.Media, bytes, sha, credentials), ct);
            if (whisperRead is not null)
            {
                // A recording that is not announced ("You hear a doctor and a nurse ...", no "Now look at question 26") has
                // no announcement to transcribe. A model that was told to expect one invents it, so a "Now look at question
                // NN" the recogniser did not hear is removed (found on 22 Oct 2026 in four stored scripts).
                var cleaned = StripUnheardAnnouncements(text, AnnouncementsHeard(whisperRead.Text), out var removed);
                if (removed > 0)
                {
                    text = cleaned;
                    draft = draft with { Text = cleaned };
                    flags.Add($"part_b_unspoken_announcements_removed:{removed}");
                }
            }
        }

        // A kept cross-read describes the transcript it was made against; when the section was transcribed again (the old
        // draft failed a stricter check) its word counts no longer match and the new text is read again.
        var crossCheck = await FindCrossCheckAsync(paperId, item.Code, sha, ct);
        if (crossCheck is not null && crossCheck.TranscriptWords != ListeningScriptTranscriptChecks.Tokens(draft.Text).Count)
        {
            crossCheck = null;
        }

        if (crossCheck is null && credentials is not null)
        {
            whisperRead ??= await sectionReader.ReadAsync(new WhisperSectionRequest(paperId, item.Code, item.Media, bytes, sha, credentials), ct);
            if (whisperRead is not null) crossCheck = await RecordCrossCheckAsync(paperId, item, sha, draft, credentials.Model, whisperRead, ct);
        }

        var words = ListeningScriptTranscriptChecks.CountWords(text);
        var uncertain = ListeningScriptTranscriptChecks.CountUncertain(text);
        double? wordsPerMinute = item.Media.DurationSeconds is int seconds and > 0 ? words / (seconds / 60d) : null;
        if (wordsPerMinute is double wpm && (wpm < 40 || wpm > 230)) flags.Add($"words_per_minute_out_of_range:{wpm:0}");
        if (uncertain > 0) flags.Add($"uncertain_marks:{uncertain}");
        if (crossCheck is null)
        {
            flags.Add("no_whisper_crosscheck");
        }
        else
        {
            if (crossCheck.Agreement < 0.80) flags.Add($"low_agreement:{crossCheck.Agreement:0.00}");

            // Agreement alone cannot see a transcript that is accurate but cut short, so the two word counts are compared.
            var ratio = crossCheck.TranscriptWords / (double)Math.Max(1, crossCheck.WhisperWords);
            if (ratio < MinWordRatioToStore || ratio > MaxWordRatioToStore) flags.Add($"word_count_ratio_severe:{ratio:0.00}");
            else if (ratio < 0.80 || ratio > 1.25) flags.Add($"word_count_ratio:{ratio:0.00}");
        }

        int? keyHits = null;
        int? keyTotal = null;
        IReadOnlyList<int> missingAnswers = Array.Empty<int>();
        if (AnswerRange(item.Code) is { } range)
        {
            var cover = ListeningScriptTranscriptChecks.CoverAnswers(
                text,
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
            draft.CostUsd + (crossCheck?.CostUsd ?? 0m), callsMade, billedMade, draft.FinishReason, draft.Model,
            crossCheck?.Agreement, keyHits, keyTotal, missingAnswers, flags);
        return new SectionResult(outcome, text, Fatal: false);
    }

    private static SectionResult Failed(string code, string failure, bool fatal, int callsMade = 0, int billedMade = 0)
        => new(
            new ListeningScriptSectionOutcome(
                code, "failed", failure, 0, 0, null, 0, 0, 0m, callsMade, billedMade, null, null, null, null, null,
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
                    var result = await transcriber.TranscribeAsync(bytes, mime, Instruction(item.Code), model, ct);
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
            // The audit keeps the provider's own words (bounded, no key, no audio): "quota exceeded" alone does not say
            // which quota, and which one it is decides whether to wait a minute or to fund the account.
            var detail = ex is GeminiAudioTranscriptionException { ProviderBody: { } providerBody }
                ? $"{Truncate(ex.Message, 1500)} | {providerBody}"
                : ex.Message;
            await RecordCallAsync(paperId, item.Code, callNo, "failed", code, Truncate(detail, 4000), ct);
            var retryable = ex is GeminiAudioTranscriptionException { Retryable: true }
                || ex is TaskCanceledException
                || ex is HttpRequestException;
            var retryAfter = (ex as GeminiAudioTranscriptionException)?.RetryAfter;

            // A refusal by status (quota, overload, bad request) was never processed, so it was not billed; a timeout or an
            // unexpected local error may have been, so it counts toward the spending bound.
            var billed = code == "timeout" || code.StartsWith("error_", StringComparison.Ordinal);

            // Quota spent on this model for the day, or the model overloaded: when this key can see another Flash model, try
            // it at once. The transcriber remembers the model that failed, so ResolveModelAsync now names a different one.
            var alternative = false;
            if (code == "quota_unavailable" || code is "http_404" or "http_500" or "http_502" or "http_503" or "http_504")
            {
                var next = await transcriber.ResolveModelAsync(ct);
                alternative = !string.Equals(next, model, StringComparison.OrdinalIgnoreCase);
            }

            return new CallResult(
                null,
                $"{code}: {Truncate(ex.Message, 200)}",
                IsFatal(code) && !alternative,
                retryable || alternative,
                alternative ? TimeSpan.Zero : retryAfter,
                billed);
        }

        transcript = transcript with { Text = Sanitize(transcript.Text) };
        var rejection = Validate(item.Code, transcript);
        if (rejection is not null)
        {
            // Kept (bounded) so a section that keeps failing can be diagnosed from what the model actually wrote.
            await AuditAsync(
                RejectedAction,
                "ContentPaper",
                $"{paperId}:{item.Code}",
                new { Reason = rejection, transcript.Model, CallNo = callNo, Words = ListeningScriptTranscriptChecks.CountWords(transcript.Text), Text = Truncate(transcript.Text, 24_000) },
                ct);
            await RecordCallAsync(paperId, item.Code, callNo, "rejected", rejection, null, ct);
            return new CallResult(null, rejection, Fatal: false, Retryable: true, Billed: true);
        }

        var draft = new SectionDraft(
            item.Code, PromptRevision, sha, transcript.Model, transcript.Text, transcript.PromptTokens,
            transcript.CompletionTokens, transcript.CostUsd, transcript.LatencyMs, transcript.FinishReason, callNo);
        await AuditAsync(DraftAction, "ContentPaper", $"{paperId}:{item.Code}", draft, ct);
        await RecordCallAsync(paperId, item.Code, callNo, "ok", null, null, ct);
        return new CallResult(draft, null, Fatal: false, Retryable: false, Billed: true);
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

        // Structure. A lite model once wrote a whole Part A consultation (927 words, two speakers) as ONE narrator line,
        // which passed every other check and would have shown candidates a wall of text with no speakers.
        var turns = ListeningScriptTranscriptChecks.Turns(transcript.Text);
        var speakers = turns
            .Select(t => t.Speaker)
            .Where(s => !s.StartsWith("Narrator", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
        if (code is "A1" or "A2" or "A")
        {
            if (speakers < 2) return $"part_a_speakers_missing:{speakers}";
            if (words / Math.Max(1, turns.Count) > MaxWordsPerPartATurn) return $"part_a_turns_not_split:{turns.Count}";
        }
        else if (code == "B")
        {
            if (turns.Count < MinTurnsInPartB) return $"part_b_turns_not_split:{turns.Count}";
        }
        else if (speakers < 1)
        {
            // Part C is a presentation or an interview: one long turn is real, but somebody other than the announcer speaks.
            return "part_c_speaker_missing";
        }

        // Part B announcements are deliberately NOT required. Some recordings announce each extract ("Now look at question
        // 26") and some do not ("You hear a doctor and a nurse ..."); a check that demands them made models invent them
        // (Atlas Sample Tests 12 to 15 were stored with announcements the audio does not contain). What the audio says is
        // decided by the independent reading: an announcement it did not hear is removed (StripUnheardAnnouncements).
        return null;
    }

    private static readonly Regex Bullet = new(@"^[-*•]\s+", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    // "...end of extract one. Now look at question 26." on ONE narrator line: the announcement must start its own line.
    private static readonly Regex MidAnnouncement = new(
        @"(?<=[.!?])\s+((?:now\s+look\s+at\s+)?question\s*(?:2[5-9]|30)\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    // "Narrator: [pause: 30 seconds]" / "Narrator: [beep]": a cue is not something a speaker says, and the parser treats only
    // a line that is wholly a cue as one.
    private static readonly Regex LabelledCue = new(
        @"^[^\n:\[\]]{1,30}:\s*(\[(?:pause\b[^\]\n]{0,40}|beep)\])\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    // "Now look at question twenty-five" -> "question 25": the Part B check and the review's headings look for the numeral.
    private static readonly Regex SpelledQuestionNumber = new(
        @"\b(?<q>question\s+)(?:(?<thirty>thirty)|twenty[\s-]?(?<unit>five|six|seven|eight|nine))\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static string QuestionNumeral(Match match)
    {
        if (match.Groups["thirty"].Success) return match.Groups["q"].Value + "30";
        var unit = match.Groups["unit"].Value.ToLowerInvariant() switch
        {
            "five" => 5,
            "six" => 6,
            "seven" => 7,
            "eight" => 8,
            _ => 9,
        };
        return match.Groups["q"].Value + (20 + unit).ToString(CultureInfo.InvariantCulture);
    }

    private static readonly Regex ShortPauseLine = new(
        @"^\[pause:\s*[0-3]\s*seconds\]$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static readonly Regex PauseCue = new(
        @"\[pause:\s*(?<n>\d{1,4})\s*(?<unit>seconds?|secs?|minutes?|mins?)\s*\]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    /// <summary>
    /// "[pause: 2 minutes]" and "[pause: 120 minutes]" (a model once wrote the second for the two minutes the candidate is
    /// given to check the answers) become "[pause: 120 seconds]": a figure above 5 in minutes cannot be a pause in a
    /// recording of this length, so it is read as seconds.
    /// </summary>
    private static string NormalisePause(Match match)
    {
        var n = int.Parse(match.Groups["n"].Value, CultureInfo.InvariantCulture);
        var minutes = match.Groups["unit"].Value.StartsWith("min", StringComparison.OrdinalIgnoreCase);
        var seconds = minutes && n <= 5 ? n * 60 : n;
        return $"[pause: {seconds} seconds]";
    }

    /// <summary>
    /// Removes the markdown a model sometimes adds despite the instruction (code fences, bold markers, bullets) and puts a
    /// pause or beep cue on its own line. The words themselves are never touched.
    /// </summary>
    internal static string Sanitize(string text)
    {
        var lines = new List<string>();
        foreach (var raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("```", StringComparison.Ordinal)) continue;

            line = Bullet.Replace(line.Replace("**", string.Empty).Replace("__", string.Empty), string.Empty).Trim();
            var labelledCue = LabelledCue.Match(line);
            if (labelledCue.Success) line = labelledCue.Groups[1].Value;
            line = PauseCue.Replace(line, NormalisePause);

            // The instruction asks for a pause cue from about five seconds; a model that writes one for every breath ("[pause: 2
            // seconds]", six in one Part B) only clutters the script a candidate reads.
            if (ShortPauseLine.IsMatch(line)) continue;
            if (line.StartsWith("Narrator:", StringComparison.Ordinal))
            {
                line = SpelledQuestionNumber.Replace(line, QuestionNumeral);
            }

            if (line.StartsWith("Narrator:", StringComparison.Ordinal))
            {
                line = MidAnnouncement.Replace(line, "\nNarrator: $1");
            }

            foreach (var piece in line.Split('\n'))
            {
                if (piece.Length > 0) lines.AddRange(SplitLongTurn(piece));
            }
        }

        return string.Join('\n', lines);
    }

    private static readonly Regex TurnLine = new(
        @"^(?<label>[A-Z][A-Za-z0-9'’&./()-]*(?: [A-Za-z0-9'’&./()-]+){0,3}):\s+(?<text>\S.*)$",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static readonly Regex SentenceEnd = new(
        @"(?<=[.!?])\s+(?=[A-Z""“‘(\[])",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    /// <summary>A turn longer than this many words is broken into paragraphs (a presentation is one speaker for minutes).</summary>
    private const int LongTurnWords = 110;

    /// <summary>... of about this many words, each ending at a sentence end and keeping the same speaker label.</summary>
    private const int ParagraphWords = 70;

    private const int MinimumParagraphWords = 25;

    /// <summary>
    /// A long turn becomes several lines with the same label, broken only where a sentence ends, so a three-minute
    /// presentation is not one wall of text. Not one word is added, dropped or moved.
    /// </summary>
    internal static IReadOnlyList<string> SplitLongTurn(string line)
    {
        var match = TurnLine.Match(line);
        if (!match.Success) return new[] { line };

        var text = match.Groups["text"].Value;
        if (text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= LongTurnWords) return new[] { line };

        var label = match.Groups["label"].Value;
        var paragraphs = new List<string>();
        var current = new StringBuilder();
        var count = 0;
        foreach (var sentence in SentenceEnd.Split(text))
        {
            if (count >= ParagraphWords)
            {
                paragraphs.Add(current.ToString().Trim());
                current.Clear();
                count = 0;
            }

            current.Append(sentence).Append(' ');
            count += sentence.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        }

        var last = current.ToString().Trim();
        if (last.Length > 0)
        {
            if (count < MinimumParagraphWords && paragraphs.Count > 0) paragraphs[^1] = paragraphs[^1] + " " + last;
            else paragraphs.Add(last);
        }

        return paragraphs.Select(p => $"{label}: {p}").ToList();
    }

    private static bool IsFatal(string code)
        => code is "provider_keyless" or "provider_inactive" or "quota_unavailable" or "http_400" or "http_401" or "http_403" or "http_404";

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
            "B" => "This audio is Part B: six short workplace recordings. On some recordings the announcer introduces each one (for example \"Now look at question 25. You hear a doctor and a nurse ...\") and on others only says \"You hear ...\". Write an announcement of a question number ONLY when you actually hear it, as its own Narrator line. If the recording does not announce a question number, do NOT write one: never add a \"Now look at question\" line that is not spoken.",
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
            "   - A conversation is never one line: every change of speaker starts a new line. When one person speaks for a long time (a presentation, or a long answer in an interview), start a new line with the same label at each natural paragraph, about every three to five sentences.",
            "4. Write numbers, doses, units, dates, times, ages, telephone numbers, drug names and every other medical term exactly as spoken. Use numerals for quantities, doses, ages, dates, times and measurements (for example \"30 milligrams\", \"4 or 5 cups\", \"12 July\") and words for \"one\" and \"two\" in ordinary phrases (for example \"one of the\", \"two weeks\"). Use standard medical spelling for drug names and conditions.",
            "5. When the announcer introduces a question, write the word \"question\" followed by the numeral, for example \"Now look at question 25.\"",
            "6. If you are not sure of a word, write your best reading followed by [?]. If a stretch cannot be understood at all write [inaudible]. Never invent words to fill a gap.",
            "7. For a silence of about five seconds or longer (for example while candidates read the questions) write one line [pause: N seconds], rounding N to the nearest five; N is always a number of seconds (\"two minutes\" is [pause: 120 seconds]). Write [beep] on its own line for a tone. A cue is a line of its own with no speaker label in front of it: write [beep], never Narrator: [beep].",
            "8. Do not translate. Do not add titles, notes, timestamps, commentary, markdown or code fences. Output only the transcript lines.");
    }

    // ── Whisper cross-read ──────────────────────────────────────────────────

    // The audio is read in pieces by the shared reader (one call and one usage record per piece, the pieces kept so a section
    // that stops half way resumes, the recogniser's loop after a long silence cut). A null read is a piece that could not be
    // read yet: the section is held as "no_crosscheck" and tried again next run.
    private async Task<SectionCrossCheck> RecordCrossCheckAsync(
        string paperId, SectionAudio item, string sha, SectionDraft draft, string whisperModel, WhisperSectionText read, CancellationToken ct)
    {
        var ours = ListeningScriptTranscriptChecks.Tokens(draft.Text);
        var theirs = ListeningScriptTranscriptChecks.Tokens(read.Text);
        var result = new SectionCrossCheck(
            item.Code, PromptRevision, sha, whisperModel,
            Math.Round(ListeningScriptTranscriptChecks.Agreement(ours, theirs), 4),
            theirs.Count, ours.Count, read.CostUsd, CrossCheckReader);
        await AuditAsync(CrossCheckAction, "ContentPaper", $"{paperId}:{item.Code}", result, ct);
        return result;
    }

    // ── Part B announcements ────────────────────────────────────────────────

    private static readonly Regex AnnouncementNumber = new(
        @"\bquestion\s*(?:(?<n>2[5-9]|30)\b|(?:(?<thirty>thirty)|twenty[\s-]?(?<unit>five|six|seven|eight|nine))\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(2));

    private static readonly Regex LeadingAnnouncement = new(
        @"^(?<label>Narrator:\s*)(?:now\s+look\s+at\s+)?question\s*(?<n>2[5-9]|30)\b[.:,]?\s*",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    /// <summary>
    /// A recording that announces its extracts has at least this many of the six announcements in the recogniser's reading
    /// (a short "Question 28" is sometimes missed; four or five of six are heard). Fewer means the audio is not announced.
    /// </summary>
    internal static int MinAnnouncementsInAnnouncedAudio => Tunables.ListeningTranscribeMinAnnouncements.Value;

    /// <summary>The question numbers 25 to 30 that the recogniser heard announced ("Now look at question 26", "Question 27").</summary>
    internal static IReadOnlySet<int> AnnouncementsHeard(string? recogniserText)
    {
        var heard = new HashSet<int>();
        if (string.IsNullOrWhiteSpace(recogniserText)) return heard;

        foreach (Match match in AnnouncementNumber.Matches(recogniserText))
        {
            if (match.Groups["n"].Success) heard.Add(int.Parse(match.Groups["n"].Value, CultureInfo.InvariantCulture));
            else if (match.Groups["thirty"].Success) heard.Add(30);
            else
            {
                heard.Add(20 + match.Groups["unit"].Value.ToLowerInvariant() switch
                {
                    "five" => 5,
                    "six" => 6,
                    "seven" => 7,
                    "eight" => 8,
                    _ => 9,
                });
            }
        }

        return heard;
    }

    /// <summary>
    /// Removes the leading "Now look at question NN" / "Question NN" of a narrator line when the recogniser did not hear
    /// that announcement and heard too few others for the audio to be an announced one; the rest of the line stays.
    /// Nothing is removed from an audio that is announced (a transcript may know an announcement the recogniser missed).
    /// </summary>
    internal static string StripUnheardAnnouncements(string text, IReadOnlySet<int> heard, out int removed)
    {
        removed = 0;
        if (heard.Count >= MinAnnouncementsInAnnouncedAudio) return text;

        var lines = new List<string>();
        foreach (var line in text.Split('\n'))
        {
            var match = LeadingAnnouncement.Match(line);
            if (match.Success && !heard.Contains(int.Parse(match.Groups["n"].Value, CultureInfo.InvariantCulture)))
            {
                removed++;
                var rest = line[match.Length..].Trim();
                if (rest.Length > 0) lines.Add("Narrator: " + rest);
                continue;
            }

            lines.Add(line);
        }

        return string.Join('\n', lines);
    }

    // ── Audit trail ─────────────────────────────────────────────────────────

    private async Task<SectionDraft?> FindDraftAsync(
        string paperId, string code, string sha, bool setAsideLiteDrafts, string? preferredModel, CancellationToken ct)
    {
        var resourceId = $"{paperId}:{code}";
        var rows = await db.AuditEvents.AsNoTracking()
            .Where(e => e.ActorId == ActorId && e.Action == DraftAction && e.ResourceId == resourceId)
            .OrderByDescending(e => e.OccurredAt)
            .Select(e => e.Details)
            .Take(8)
            .ToListAsync(ct);
        foreach (var details in rows)
        {
            var draft = TryRead<SectionDraft>(details);
            if (draft is not null
                && draft.Revision >= MinReusableRevision
                && draft.Revision <= PromptRevision
                && !(setAsideLiteDrafts && GeminiAudioTranscriber.IsLite(draft.Model))
                && !(preferredModel is not null
                    && !string.Equals(GeminiAudioTranscriber.Canonical(draft.Model), preferredModel, StringComparison.OrdinalIgnoreCase))
                && string.Equals(draft.AudioSha256, sha, StringComparison.OrdinalIgnoreCase)
                && Validate(
                    code,
                    new GeminiAudioTranscript(
                        Sanitize(draft.Text), draft.FinishReason, draft.PromptTokens, draft.CompletionTokens,
                        draft.Model, draft.LatencyMs, draft.CostUsd)) is null)
            {
                // A draft that passed the checks of its day but fails today's (for example a Part B announcement that
                // does not start a turn) is not reused: that section is transcribed again.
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
                && check.Revision >= MinReusableRevision
                && check.Revision <= PromptRevision
                && string.Equals(check.AudioSha256, sha, StringComparison.OrdinalIgnoreCase)
                && check.Reader >= CrossCheckReader)
            {
                return check;
            }
        }

        return null;
    }

    /// <summary>Every call recorded for this section and revision, whatever came of it: the identity of the next call.</summary>
    private Task<int> CountCallsAsync(string paperId, string label, CancellationToken ct)
    {
        var resourceId = $"{paperId}:{label}:{PromptRevision}";
        return db.AuditEvents.AsNoTracking()
            .CountAsync(e => e.ActorId == ActorId && e.Action == CallAction && e.ResourceId == resourceId, ct);
    }

    /// <summary>
    /// The calls the provider answered or that may have been billed (a transcript, a rejected transcript, a timeout or an
    /// unexpected local error): the spending bound. A call refused by status (quota, overload) is not among them.
    /// </summary>
    private Task<int> CountBilledCallsAsync(string paperId, string label, CancellationToken ct)
    {
        var resourceId = $"{paperId}:{label}:{PromptRevision}";
        return db.AuditEvents.AsNoTracking()
            .CountAsync(
                e => e.ActorId == ActorId
                    && e.Action == CallAction
                    && e.ResourceId == resourceId
                    && e.Details != null
                    && (e.Details.Contains("\"Outcome\":\"ok\"")
                        || e.Details.Contains("\"Outcome\":\"rejected\"")
                        || e.Details.Contains("\"Code\":\"timeout\"")
                        || e.Details.Contains("\"Code\":\"error_")),
                ct);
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
        if (stream.CanSeek && stream.Length <= MaxInlineAudioBytes)
        {
            // Read straight into one exactly-sized array: a MemoryStream plus ToArray() would hold the file twice.
            var exact = new byte[(int)stream.Length];
            await stream.ReadExactlyAsync(exact, ct);
            return exact;
        }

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
/// runs it. A cycle in which no paper needs a script reads each Listening paper's cached script text once and calls nothing.
/// </summary>
public sealed class ListeningScriptTranscriptionWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<ListeningScriptTranscriptionWorker> logger) : BackgroundService
{
    private static TimeSpan Interval => TimeSpan.FromMinutes(Tunables.ListeningTranscribeCycleMinutes.Value);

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
        if (!Tunables.ListeningTranscribeEnabled.Value) return;

        IReadOnlyList<string> paperIds;
        using (var scope = scopeFactory.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IListeningScriptTranscriptionService>();
            paperIds = await service.FindCandidatePaperIdsAsync(ct);
        }

        if (paperIds.Count == 0) return;

        var parallel = Math.Clamp(Tunables.ListeningTranscribeMaxParallelPapers.Value, 1, 6);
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

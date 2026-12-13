using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiPipeline;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Reading;

// ═════════════════════════════════════════════════════════════════════════════
// Reading "Source Evidence & Reasoning" — authoring-time pipeline (owner brief 21 Oct 2026)
//
// For every question of every published Reading paper:
//   1. assemble verified inputs: the stored question, the approved key, and the exact text of the paper's own
//      QuestionPaper PDF for that part (ContentPaper.ExtractedTextJson[assetId]);
//   2. ask the grounded gateway for a structured rationale (source reference, verbatim evidence, meaning, why the
//      approved option follows, the tempting distractor);
//   3. validate it against the paper text (quotation found, type-specific link to the key, no key-only wording) and,
//      for multiple choice, with a second blind call that must pick the approved option from the evidence alone;
//   4. store a Validated row, or hold it NeedsReview with the reason so an administrator sees it;
//   5. serve the stored row to every candidate (a candidate view never calls a model);
//   6. supersede it when the question, the key or the paper text changes, and generate again.
//
// The approved answer key is never read back from the model and never changed: this pipeline cannot alter a mark.
// Every provider call goes through IAiGatewayService (feature reading.explanation.v1), so each is one AiUsageRecord.
// ═════════════════════════════════════════════════════════════════════════════

public sealed record ReadingReasoningRunOptions(
    string? PaperId,
    int MaxQuestions,
    TimeSpan Budget,
    int MaxParallel,
    bool RetryFlagged = false,
    IReadOnlyList<string>? Providers = null,
    string? Model = null,
    string? ThinkingEffort = null)
{
    /// <summary>
    /// Spreads the questions over the configured providers (the two Claude Max accounts) by a stable hash of the question id.
    /// With the admin pin set to part (and the paper and part given), every question of one part of a paper goes to the same
    /// account instead, the parts of a paper following each other round the list, so that account can reuse the part's exam
    /// text between questions. <see cref="Providers"/> is already reduced to the accounts the usage guard left usable, so a
    /// drained, parked or full account is never chosen in either mode.
    /// </summary>
    public string ProviderFor(string questionId, string? paperId = null, string? partCode = null)
    {
        if (Providers is not { Count: > 0 }) return string.Empty;
        var byPart = !string.IsNullOrEmpty(paperId) && !string.IsNullOrEmpty(partCode) && Tunables.ReadingReasoningAccountPinByPart;
        var sum = 0;
        foreach (var ch in byPart ? paperId! : questionId) sum = unchecked(sum * 31 + ch);
        if (byPart) sum = unchecked(sum + (partCode![0] - 'A'));
        return Providers[(int)((uint)sum % (uint)Providers.Count)];
    }

    public bool UsesThinking => !string.IsNullOrWhiteSpace(ThinkingEffort);
}

public sealed record ReadingReasoningRunReport(
    int PapersChecked,
    int QuestionsConsidered,
    int Generated,
    int Validated,
    int Flagged,
    int Failed,
    int Superseded,
    int SourceReextractions,
    bool BudgetExhausted,
    bool Paused = false,
    int Revalidated = 0);

public sealed record ReadingReasoningReasonCount(string Reason, int Count);

public sealed record ReadingReasoningPaperCoverage(
    string PaperId,
    string Title,
    int Questions,
    int Validated,
    int NeedsReview,
    int Pending);

public sealed record ReadingReasoningPartCoverage(string PartCode, int Questions, int Validated, int NeedsReview, int NotGenerated);

public sealed record ReadingReasoningFlaggedItem(
    string QuestionId,
    string PaperId,
    string PaperTitle,
    string PartCode,
    int QuestionNumber,
    string Reason,
    string? Detail,
    int Attempts,
    string Stem,
    string ApprovedAnswer,
    string SourceReference,
    string SourceEvidence,
    string Meaning,
    string WhyCorrect,
    string? WhyNotOthers,
    DateTimeOffset UpdatedAt,
    string Category,
    string OwnerAction);

public sealed record ReadingReasoningCoverage(
    DateTimeOffset GeneratedAt,
    int Papers,
    int Questions,
    int Validated,
    int NeedsReview,
    int Pending,
    int KeyOnlyLegacyExplanations,
    IReadOnlyList<ReadingReasoningReasonCount> FlagReasons,
    IReadOnlyList<ReadingReasoningPaperCoverage> ByPaper,
    IReadOnlyList<ReadingReasoningFlaggedItem> Flagged,
    IReadOnlyList<ReadingReasoningPartCoverage> ByPart,
    IReadOnlyList<ReadingReasoningReasonCount> ByCategory);

public sealed record ReadingReasoningEdit(
    string SourceReference,
    string SourceEvidence,
    string Meaning,
    string WhyCorrect,
    string? WhyNotOthers,
    bool OverrideChecks);

public sealed record ReadingReasoningEditResult(bool Saved, string? Reason, string? Detail);

public sealed record ReadingReasoningSupplementResult(bool Saved, string? Reason, string? Detail, int CharactersBefore, int CharactersAfter);

public sealed record ReadingReasoningPageText(int Page, string Text);

public sealed record ReadingReasoningPagesResult(
    bool Ok, string? Reason, string? Detail, string Model, int DocumentPages, IReadOnlyList<ReadingReasoningPageText> Pages);

public interface IReadingReasoningService
{
    Task<ReadingReasoningRunReport> RunAsync(ReadingReasoningRunOptions options, CancellationToken ct);

    Task<ReadingReasoningCoverage> BuildCoverageAsync(string? paperId, bool flaggedOnly, CancellationToken ct);

    /// <summary>Supersedes the current rows of a paper or one question so the next worker pass generates them again.</summary>
    Task<int> InvalidateAsync(string? paperId, string? questionId, string adminId, CancellationToken ct);

    /// <summary>An administrator writes or corrects the text; the same checks run unless <see cref="ReadingReasoningEdit.OverrideChecks"/>.</summary>
    Task<ReadingReasoningEditResult> SaveReviewedAsync(string questionId, ReadingReasoningEdit edit, string adminId, CancellationToken ct);

    /// <summary>
    /// Stores the text of pages the platform could not read (passages, tables and figures that are page images inside a PDF)
    /// after the text it already holds for that part's question paper. It never replaces what was read; a second call replaces
    /// only the earlier supplement. The quotation checks then run against the complete text instead of being overridden.
    /// </summary>
    Task<ReadingReasoningSupplementResult> SaveSourceSupplementAsync(
        string paperId, string partCode, string supplement, string method, string adminId, CancellationToken ct);

    /// <summary>
    /// Reads the named pages of a part's question-paper PDF with the platform's OCR (Mistral <c>mistral-ocr-latest</c>, through
    /// <see cref="Ai.IOcrService"/>, one usage record per provider call; a stored reading of identical bytes is reused) and returns
    /// each page's text. Nothing is stored: the caller compares the reading and stores it with
    /// <see cref="SaveSourceSupplementAsync"/>.
    /// </summary>
    Task<ReadingReasoningPagesResult> ReadPagesWithOcrAsync(
        string paperId, string partCode, IReadOnlyList<int> pages, string adminId, CancellationToken ct);
}

public sealed class ReadingReasoningService(
    LearnerDbContext db,
    IServiceScopeFactory scopeFactory,
    IContentTextExtractionService extraction,
    IFileStorage storage,
    IPdfTextExtractor extractor,
    ISubscriptionAccountStateProvider accountState,
    ILogger<ReadingReasoningService> logger) : IReadingReasoningService
{
    /// <summary>Generation attempts per question fingerprint before it stays flagged for an administrator.</summary>
    public static int MaxAttempts => Tunables.ReadingReasoningMaxAttempts.Value;

    /// <summary>A question held for a content reason is tried again no sooner than this.</summary>
    private static TimeSpan RetryAfter => TimeSpan.FromHours(Tunables.ReadingReasoningRetryHours.Value);

    /// <summary>An outage says nothing about the question, so it is tried again soon.</summary>
    private static TimeSpan TransientRetryAfter => TimeSpan.FromMinutes(Tunables.ReadingReasoningTransientRetryMinutes.Value);

    /// <summary>Provider failures in a row after which a pass stops instead of failing every remaining question.</summary>
    private static int MaxConsecutiveFailures => Tunables.ReadingReasoningMaxConsecutiveFailures.Value;

    /// <summary>Below this many words the extracted paper text cannot support quotations.</summary>
    private static int MinimumSourceTokens => Tunables.ReadingReasoningMinSourceWords.Value;

    private const string SystemActor = "system:reading-reasoning";

    private const string GenerateResourceType = "reading.reasoning";

    private const string SupportResourceType = "reading.reasoning-check";

    /// <summary>A new value for every call (seconds since 1970 fit an int until 2038), so a retry never resolves to a finished operation.</summary>
    private static int FreshOperationVersion() => (int)(DateTimeOffset.UtcNow.ToUnixTimeSeconds() % int.MaxValue);

    private sealed record PaperRef(string Id, string Title);

    private sealed record PartSource(string AssetId, string Text, string Normalised, string[] Tokens, string Version);

    private sealed record WorkItem(
        string PaperId,
        string QuestionId,
        string Fingerprint,
        string AnswerKeyVersion,
        ReadingReasoningBrief Brief,
        PartSource Source,
        string? RetryHint,
        int AttemptsBefore);

    private sealed class Counters
    {
        public int Papers;
        public int Considered;
        public int Started;
        public int Generated;
        public int Validated;
        public int Flagged;
        public int Failed;
        public int Superseded;
        public int Reextractions;
        public int Revalidated;
        public int ConsecutiveFailures;
    }

    // ── Run ────────────────────────────────────────────────────────────────

    public async Task<ReadingReasoningRunReport> RunAsync(ReadingReasoningRunOptions options, CancellationToken ct)
    {
        var started = DateTimeOffset.UtcNow;
        var counters = new Counters();
        var papersQuery = db.ContentPapers.AsNoTracking()
            .Where(p => p.SubtestCode == "reading" && p.Status == ContentStatus.Published && p.CandidateVisible);
        if (!string.IsNullOrWhiteSpace(options.PaperId)) papersQuery = papersQuery.Where(p => p.Id == options.PaperId);
        var papers = await papersQuery.OrderBy(p => p.Title).Select(p => new PaperRef(p.Id, p.Title)).ToListAsync(ct);

        // Held drafts that pass the checks as they are now need no provider, so this runs even when the pass cannot generate.
        await RecheckHeldDraftsAsync(papers, counters, ct);

        // Owner rule 23 Oct 2026: this batch runs on the Claude Max pool only. With no provider named the gateway would take the
        // feature's default route, the paid Anthropic API, so a pass never starts without one.
        if (options.Providers is not { Count: > 0 })
        {
            logger.LogWarning("{Event}: no provider is configured, so the pass does not run (it would fall through to the paid API).", "reading.reasoning.no_provider");
            return new ReadingReasoningRunReport(0, 0, 0, 0, 0, 0, 0, 0, false, Paused: true);
        }

        var budgetExhausted = false;
        var paused = false;
        var allProviders = options.Providers;
        var gateCheckedAt = DateTimeOffset.MinValue;
        foreach (var paper in papers)
        {
            if (Volatile.Read(ref counters.Started) >= options.MaxQuestions || DateTimeOffset.UtcNow - started > options.Budget)
            {
                budgetExhausted = true;
                break;
            }

            // Writing and Speaking grading share these accounts and come first: an account at its usage ceiling, drained by an
            // admin or parked by a real quota error is left alone, and the pass waits when none is left. Re-read every few
            // minutes so a long pass notices an account filling up.
            if (DateTimeOffset.UtcNow - gateCheckedAt > UsageGateInterval)
            {
                gateCheckedAt = DateTimeOffset.UtcNow;
                var usable = await UsableProvidersAsync(allProviders, ct);
                if (usable.Count == 0)
                {
                    paused = true;
                    break;
                }

                options = options with { Providers = usable };
            }

            counters.Papers++;
            List<WorkItem> work;
            try
            {
                work = await PreparePaperAsync(paper, options, counters, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "{Event} paper={PaperId}", "reading.reasoning.prepare_failed", paper.Id);
                continue;
            }

            if (work.Count == 0) continue;
            await Parallel.ForEachAsync(
                work,
                new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, options.MaxParallel), CancellationToken = ct },
                async (item, token) =>
                {
                    if (Volatile.Read(ref counters.ConsecutiveFailures) >= MaxConsecutiveFailures
                        || Interlocked.Increment(ref counters.Started) > options.MaxQuestions
                        || DateTimeOffset.UtcNow - started > options.Budget)
                    {
                        return;
                    }

                    await ProcessItemAsync(item, options, counters, token);
                });
        }

        if (!budgetExhausted && (Volatile.Read(ref counters.Started) >= options.MaxQuestions
            || DateTimeOffset.UtcNow - started > options.Budget))
        {
            budgetExhausted = true;
        }

        return new ReadingReasoningRunReport(
            counters.Papers,
            counters.Considered,
            counters.Generated,
            counters.Validated,
            counters.Flagged,
            counters.Failed,
            counters.Superseded,
            counters.Reextractions,
            budgetExhausted,
            paused,
            counters.Revalidated);
    }

    private static readonly TimeSpan UsageGateInterval = TimeSpan.FromMinutes(3);

    private static PartSource BuildSource(string assetId, string text)
    {
        var normalised = ReadingReasoningText.Normalise(text);
        return new PartSource(
            assetId,
            ReadingReasoningText.CollapseForPrompt(text),
            normalised,
            ReadingReasoningText.Tokenise(normalised),
            ReadingReasoningText.SourceVersion(text));
    }

    private static readonly IReadOnlyList<string> RecheckableReasons =
    [
        "answer_not_in_evidence", "quote_not_in_source", "evidence_garbled", "too_thin", "too_long",
        "forbidden_wording", "reference_missing", "reference_mismatch",
    ];

    /// <summary>A held non-multiple-choice draft with its text stored: only the deterministic checks stopped it, so they can be run again.</summary>
    private static bool IsRecheckable(ReadingQuestionReasoning held, ReadingReasoningBrief brief)
        => held.Status == ReadingReasoningStatus.NeedsReview
           && !brief.IsMultipleChoice
           && held.StatusReason is not null
           && RecheckableReasons.Contains(held.StatusReason)
           && !string.IsNullOrWhiteSpace(held.SourceEvidence)
           && !string.IsNullOrWhiteSpace(held.WhyCorrect);

    /// <summary>Runs the checks again on the stored draft; when it now passes the row becomes validated (no model call, no new attempt).</summary>
    private static bool TryRevalidate(
        ReadingQuestionReasoning held,
        ReadingReasoningBrief brief,
        ReadingQuestion question,
        PartSource source,
        IEnumerable<ReadingQuestionReasoning> sameQuestion,
        DateTimeOffset now)
    {
        var stored = new ReadingReasoningDraft(held.SourceReference, held.SourceEvidence, held.Meaning, held.WhyCorrect, held.WhyNotOthers);
        var recheck = ReadingReasoningPrompts.Validate(brief, stored, source.Normalised, source.Tokens);
        if (!recheck.Ok) return false;

        held.Status = ReadingReasoningStatus.Validated;
        held.StatusReason = null;
        held.StatusDetail = null;
        held.QuoteMatch = recheck.QuoteMode;
        held.SourceAssetId = source.AssetId;
        held.SourceVersion = source.Version;
        held.AnswerKeyVersion = ReadingReasoningText.AnswerKeyVersion(question);
        held.PromptVersion = ReadingReasoningPrompts.PromptVersion;
        held.ValidatedAt = now;
        held.UpdatedAt = now;
        foreach (var previous in sameQuestion.Where(r => r.Id != held.Id && r.Status == ReadingReasoningStatus.Validated))
            Supersede(previous, "newer_version", now);
        return true;
    }

    /// <summary>
    /// Re-checks every held draft of the library against the checks as they are now, before any generation: a pass spends its
    /// budget on the first papers, so a widened rule must not wait for the loop to reach the last paper. Costs no provider call.
    /// </summary>
    private async Task RecheckHeldDraftsAsync(IReadOnlyList<PaperRef> papers, Counters counters, CancellationToken ct)
    {
        foreach (var paper in papers)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var held = await db.ReadingQuestionReasonings
                    .Where(r => r.PaperId == paper.Id
                        && r.Status == ReadingReasoningStatus.NeedsReview
                        && r.StatusReason != null
                        && RecheckableReasons.Contains(r.StatusReason))
                    .ToListAsync(ct);
                if (held.Count == 0) continue;

                var questionIds = held.Select(r => r.ReadingQuestionId).ToList();
                var questions = await db.ReadingQuestions.AsNoTracking()
                    .Include(q => q.Part)
                    .Where(q => questionIds.Contains(q.Id))
                    .ToListAsync(ct);
                var assets = await db.ContentPaperAssets.AsNoTracking()
                    .Where(a => a.PaperId == paper.Id && a.Role == PaperAssetRole.QuestionPaper && a.IsPrimary)
                    .Select(a => new { a.Id, a.Part })
                    .ToListAsync(ct);
                var blob = await db.ContentPapers.AsNoTracking()
                    .Where(p => p.Id == paper.Id)
                    .Select(p => p.ExtractedTextJson)
                    .SingleOrDefaultAsync(ct) ?? "{}";

                var sources = new Dictionary<string, PartSource?>(StringComparer.Ordinal);
                var now = DateTimeOffset.UtcNow;
                var any = false;
                foreach (var row in held)
                {
                    var question = questions.FirstOrDefault(q => q.Id == row.ReadingQuestionId);
                    if (question?.Part is null) continue;
                    var code = question.Part.PartCode.ToString();
                    if (row.QuestionFingerprint != ReadingReasoningText.QuestionFingerprint(question, code)) continue;
                    var brief = ReadingReasoningBrief.From(question, code);
                    if (!IsRecheckable(row, brief)) continue;

                    if (!sources.TryGetValue(code, out var source))
                    {
                        var asset = assets.FirstOrDefault(a => a.Part == code);
                        source = asset is null ? null : BuildSource(asset.Id, ReadAssetText(blob, asset.Id));
                        sources[code] = source;
                    }

                    if (source is null || source.Tokens.Length < MinimumSourceTokens) continue;
                    var sameQuestion = await db.ReadingQuestionReasonings
                        .Where(r => r.ReadingQuestionId == row.ReadingQuestionId && r.Id != row.Id && r.Status == ReadingReasoningStatus.Validated)
                        .ToListAsync(ct);
                    if (!TryRevalidate(row, brief, question, source, sameQuestion, now)) continue;
                    counters.Revalidated++;
                    any = true;
                }

                if (any) await db.SaveChangesAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "{Event} paper={PaperId}", "reading.reasoning.recheck_failed", paper.Id);
                db.ChangeTracker.Clear();
            }
        }
    }

    /// <summary>
    /// The configured subscription accounts this backfill may use now. An account is skipped when an admin drained it, a real
    /// quota error parked it until a reset still ahead, or a usage window reached the ceiling (an estimate, as on AI Pipelines).
    /// An account whose usage cannot be read is kept: unknown is not full, and a real refusal stops the pass anyway.
    ///
    /// <para>
    /// The window cap comes from the account's own sidecar, which only reports one when it was started with a token cap.
    /// The account estimate here (Admin > Settings > All backend tunables, "Claude Max account: 5-hour / weekly token
    /// estimate") is the admin-owned fallback, so the guard works without touching a deployment. It measures the whole
    /// account, so Writing and Speaking keep the headroom the percentage leaves.
    /// </para>
    /// </summary>
    private async Task<IReadOnlyList<string>> UsableProvidersAsync(IReadOnlyList<string> providers, CancellationToken ct)
    {
        var ceiling = Tunables.ReadingReasoningAccountCeilingPercent.Value;
        if (ceiling >= 100) return providers;

        SubscriptionAccountSample sample;
        try { sample = await accountState.SampleAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "{Event}", "reading.reasoning.usage_unreadable");
            return providers;
        }

        var fiveHourEstimate = Tunables.ReadingReasoningFiveHourTokenEstimate.Value;
        var weeklyEstimate = Tunables.ReadingReasoningWeeklyTokenEstimate.Value;
        var now = DateTimeOffset.UtcNow;
        var usable = new List<string>(providers.Count);
        foreach (var code in providers)
        {
            var info = sample.Accounts.FirstOrDefault(a => string.Equals(a.ProviderCode, code, StringComparison.OrdinalIgnoreCase));
            var skip = info is not null
                && (info.Drained
                    || info.LastQuotaErrorResetsAt is { } reset && reset > now
                    || info.Windows.Any(w => ReachedCeiling(w, ceiling, fiveHourEstimate, weeklyEstimate)));
            if (skip)
                logger.LogInformation("{Event} account={Account} ceiling={Ceiling}", "reading.reasoning.account_skipped", code, ceiling);
            else
                usable.Add(code);
        }

        return usable;
    }

    /// <summary>
    /// True when a window is at or above the pause percentage: the sidecar's own percentage when it reports one, otherwise
    /// the share of the admin estimate that the account's real use has consumed. A window with neither is unknown, never full.
    /// </summary>
    private static bool ReachedCeiling(SubscriptionAccountWindow window, int ceiling, int fiveHourEstimate, int weeklyEstimate)
    {
        if (window.Cap is > 0 && window.UsedPct is { } reported) return reported * 100.0 >= ceiling;

        var label = window.Label;
        var estimate = label.StartsWith("week", StringComparison.OrdinalIgnoreCase) ? weeklyEstimate
            : label.StartsWith("5", StringComparison.Ordinal) ? fiveHourEstimate
            : 0;
        return estimate > 0 && window.UsedTokens * 100.0 / estimate >= ceiling;
    }

    /// <summary>
    /// Reads one paper: supersedes rows whose question, key or paper text changed, holds questions whose paper text is
    /// unusable, and returns the questions that still need a generation call.
    /// </summary>
    private async Task<List<WorkItem>> PreparePaperAsync(
        PaperRef paper,
        ReadingReasoningRunOptions options,
        Counters counters,
        CancellationToken ct)
    {
        var parts = await db.ReadingParts.AsNoTracking()
            .Where(p => p.PaperId == paper.Id)
            .Include(p => p.Questions)
            .OrderBy(p => p.PartCode)
            .ToListAsync(ct);
        if (parts.Count == 0) return [];

        var assets = await db.ContentPaperAssets.AsNoTracking()
            .Where(a => a.PaperId == paper.Id
                && a.Role == PaperAssetRole.QuestionPaper
                && a.IsPrimary
                && (a.Part == "A" || a.Part == "B" || a.Part == "C"))
            .Select(a => new { a.Id, a.Part })
            .ToListAsync(ct);
        var blob = await db.ContentPapers.AsNoTracking()
            .Where(p => p.Id == paper.Id)
            .Select(p => p.ExtractedTextJson)
            .SingleOrDefaultAsync(ct) ?? "{}";

        // Questions the model said the stored paper text cannot answer: a mixed PDF (typed question pages, scanned passages) was
        // stored from its typed pages only, so the passages were never read.
        var heldIncomplete = (await db.ReadingQuestionReasonings.AsNoTracking()
                .Where(r => r.PaperId == paper.Id
                    && r.Status == ReadingReasoningStatus.NeedsReview
                    && r.StatusReason == "source_text_incomplete")
                .Select(r => r.ReadingQuestionId)
                .Distinct()
                .ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);

        var sources = new Dictionary<string, PartSource?>(StringComparer.Ordinal);
        foreach (var part in parts)
        {
            var code = part.PartCode.ToString();
            var asset = assets.FirstOrDefault(a => a.Part == code);
            if (asset is null) { sources[code] = null; continue; }

            var text = ReadAssetText(blob, asset.Id);
            var existingTokens = Tokens(text);
            // A scan whose text layer held only a watermark was cached as "text" once and never read again, and so was a mixed
            // PDF. Read the PDF page by page (OCR for pages with no real text), once per PDF and reason; the better text
            // (longer than the cached one) replaces it.
            var rereadAction = existingTokens < MinimumSourceTokens
                ? SourceRereadAction
                : part.Questions.Any(q => heldIncomplete.Contains(q.Id)) ? PagesRereadAction : null;
            if (rereadAction is not null && await ShouldRereadAsync(asset.Id, rereadAction, ct))
            {
                counters.Reextractions++;
                var reread = await RereadSourcePdfAsync(paper.Id, asset.Id, rereadAction, existingTokens, ct);
                if (reread is not null && Tokens(reread) > existingTokens) text = reread;
            }

            sources[code] = BuildSource(asset.Id, text);
        }

        var rows = await db.ReadingQuestionReasonings.Where(r => r.PaperId == paper.Id).ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var work = new List<WorkItem>();
        var changed = false;

        foreach (var part in parts)
        {
            var code = part.PartCode.ToString();
            sources.TryGetValue(code, out var source);
            var sourceUsable = source is not null && source.Tokens.Length >= MinimumSourceTokens;

            foreach (var question in part.Questions.OrderBy(q => q.DisplayOrder))
            {
                var fingerprint = ReadingReasoningText.QuestionFingerprint(question, code);
                var mine = rows.Where(r => r.ReadingQuestionId == question.Id && r.Status != ReadingReasoningStatus.Superseded).ToList();

                // Rows written for another version of the question can never be served again: close them.
                foreach (var stale in mine.Where(r => r.QuestionFingerprint != fingerprint))
                {
                    Supersede(stale, "question_changed", now);
                    counters.Superseded++;
                    changed = true;
                }

                var current = mine.Where(r => r.QuestionFingerprint == fingerprint)
                    .OrderByDescending(r => r.ContentVersion)
                    .FirstOrDefault();

                if (current is { Status: ReadingReasoningStatus.Validated })
                {
                    // Text an administrator wrote or approved is never replaced automatically; only generated text follows the paper.
                    if (current.ReviewedByUserId is null && HasDefect(current))
                    {
                        // Generated text that shows a label, meta-commentary or letter-spaced quotation is withdrawn and written again.
                        Supersede(current, "defect_found", now);
                        counters.Superseded++;
                        changed = true;
                        current = null;
                    }
                    else if (current.ReviewedByUserId is null && !ReadingReasoningPrompts.SamePrompt(current.PromptVersion))
                    {
                        // Written by an earlier version of the prompt and checks: generate it again under the current ones.
                        Supersede(current, "prompt_changed", now);
                        counters.Superseded++;
                        changed = true;
                        current = null;
                    }
                    else if (sourceUsable && current.ReviewedByUserId is null && current.SourceVersion != source!.Version)
                    {
                        // The paper text changed. Text whose quotation is still in the paper (a read that only added passages) stays
                        // valid and just follows the new version: writing it again would spend the Max pool for the same answer.
                        if (ReadingReasoningText.CheckQuote(current.SourceEvidence, source.Normalised, source.Tokens).Ok)
                        {
                            current.SourceAssetId = source.AssetId;
                            current.SourceVersion = source.Version;
                            current.UpdatedAt = now;
                            changed = true;
                            continue;
                        }

                        Supersede(current, "source_changed", now);
                        counters.Superseded++;
                        changed = true;
                        current = null;
                    }
                    else
                    {
                        continue;
                    }
                }

                counters.Considered++;
                var brief = ReadingReasoningBrief.From(question, code);
                var attemptsBefore = current?.Attempts ?? 0;

                if (!sourceUsable)
                {
                    // Nothing to quote: hold the question instead of inventing evidence, once per source state.
                    if (current is { Status: ReadingReasoningStatus.NeedsReview, StatusReason: "source_text_unavailable" }) continue;
                    UpsertHeld(
                        rows, db, paper.Id, question, code, fingerprint, source, "source_text_unavailable",
                        "The extracted text of this part's question paper is missing or too short to quote from.", now);
                    counters.Flagged++;
                    changed = true;
                    continue;
                }

                // A draft held by a check can pass the checks as they are now (the paper text was read again): re-check the stored
                // text, with no model call, before spending a new generation on it.
                if (current is { Status: ReadingReasoningStatus.NeedsReview } held
                    && IsRecheckable(held, brief)
                    && TryRevalidate(held, brief, question, source!, mine, now))
                {
                    counters.Revalidated++;
                    changed = true;
                    continue;
                }

                if (current is { Status: ReadingReasoningStatus.NeedsReview })
                {
                    // New paper text, or new prompt / checks since it was held: it deserves a fresh try now, with its attempts back.
                    var inputsMoved = current.SourceVersion != source!.Version || current.PromptVersion != ReadingReasoningPrompts.PromptVersion;
                    var exhausted = current.Attempts >= MaxAttempts && !inputsMoved && !options.RetryFlagged;
                    var wait = current.StatusReason is "generation_failed" or "support_check_failed" ? TransientRetryAfter : RetryAfter;
                    var tooSoon = !options.RetryFlagged && !inputsMoved && now - current.UpdatedAt < wait;
                    if (exhausted || tooSoon) continue;
                    if (inputsMoved) attemptsBefore = 0;
                }

                // Only a content problem is worth telling the model about; an outage or an unreadable reply is not.
                var retryHint = current is
                    {
                        Status: ReadingReasoningStatus.NeedsReview,
                        StatusReason: not ("generation_failed" or "support_check_failed" or "source_text_unavailable" or "unreadable_reply"),
                    }
                    && !string.IsNullOrWhiteSpace(current.StatusDetail)
                    ? current.StatusDetail
                    : null;
                work.Add(new WorkItem(
                    paper.Id,
                    question.Id,
                    fingerprint,
                    ReadingReasoningText.AnswerKeyVersion(question),
                    brief,
                    source!,
                    retryHint,
                    attemptsBefore));
            }
        }

        if (changed) await db.SaveChangesAsync(ct);
        return work;
    }

    // ── One question ───────────────────────────────────────────────────────

    private async Task ProcessItemAsync(WorkItem item, ReadingReasoningRunOptions options, Counters counters, CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var sdb = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var gateway = scope.ServiceProvider.GetRequiredService<IAiGatewayService>();
        var brief = item.Brief;
        Interlocked.Increment(ref counters.Generated);

        ReadingReasoningDraft? draft = null;
        string? model = null;
        ReadingReasoningVerdict verdict;
        try
        {
            var prompt = gateway.BuildGroundedPrompt(new AiGroundingContext
            {
                Kind = RuleKind.Reading,
                Profession = ExamProfession.Medicine,
                Task = AiTaskMode.GenerateReadingReasoning,
            });

            // One account takes both the generation and the blind second reading of a question.
            var provider = options.ProviderFor(item.QuestionId, item.PaperId, brief.PartCode);
            var result = await gateway.CompleteAsync(new AiGatewayRequest
            {
                Prompt = prompt,
                UserInput = ReadingReasoningPrompts.BuildGenerationPrompt(brief, item.Source.Text, item.RetryHint),
                Provider = provider,
                Model = options.Model ?? string.Empty,
                Temperature = Tunables.ReadingReasoningTemperature.Value,
                // Thinking tokens count against max_tokens, so extended thinking gets ample room.
                MaxTokens = options.UsesThinking ? Tunables.ReadingReasoningThinkingMaxTokens.Value : Tunables.ReadingReasoningMaxTokens.Value,
                EnableExtendedThinking = options.UsesThinking,
                ThinkingEffort = options.ThinkingEffort,
                FeatureCode = AiFeatureCodes.ReadingExplanation,
                PromptTemplateId = ReadingReasoningPrompts.GenerateTemplateId,
                // Each try is its own operation. Without a resource slot, a retry of the same question with the same prompt hashed
                // to the operation that had already failed terminally, and the control plane refused to run it again for good.
                ResourceType = GenerateResourceType,
                ResourceId = item.QuestionId,
                ResourceVersion = FreshOperationVersion(),
            }, ct);
            model = string.IsNullOrWhiteSpace(result.ResolvedModel) ? null : result.ResolvedModel;
            var rawDraft = ReadingReasoningPrompts.ParseDraft(result.Completion);
            draft = rawDraft is null ? null : ReadingReasoningPrompts.Clean(rawDraft);

            if (draft is null && ReadingReasoningPrompts.ReportsInsufficientText(result.Completion))
            {
                verdict = new ReadingReasoningVerdict(
                    false,
                    "source_text_incomplete",
                    "The paper text read for this part does not contain the passage this question relies on.",
                    null);
            }
            else if (draft is null)
            {
                verdict = new ReadingReasoningVerdict(false, "unreadable_reply", "The reply was not the requested JSON object with all four fields.", null);
            }
            else
            {
                verdict = ReadingReasoningPrompts.Validate(brief, draft, item.Source.Normalised, item.Source.Tokens);
                if (!verdict.Ok && verdict.Reason is "too_thin" && rawDraft is not null)
                {
                    // Shows an administrator (and the next prompt) what the model wrote before the labels were stripped.
                    verdict = verdict with
                    {
                        Detail = $"{verdict.Detail} Before cleaning, the meaning read: \"{Truncate(rawDraft.Meaning, 160)}\" and the reasoning: \"{Truncate(rawDraft.WhyCorrect, 160)}\".",
                    };
                }

                if (verdict.Ok && brief.IsMultipleChoice)
                {
                    verdict = await CheckSupportAsync(gateway, options, provider, brief, draft, verdict.QuoteMode, ct);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref counters.Failed);
            logger.LogWarning(ex, "{Event} question={QuestionId}", "reading.reasoning.generation_failed", item.QuestionId);
            verdict = new ReadingReasoningVerdict(false, "generation_failed", Truncate(ex.Message, 300), null);
        }

        // A run of provider failures means the route is down (bad key, open circuit): stop the pass, do not fail every question.
        if (verdict.Reason is "generation_failed") Interlocked.Increment(ref counters.ConsecutiveFailures);
        else Interlocked.Exchange(ref counters.ConsecutiveFailures, 0);

        try
        {
            await PersistAsync(sdb, item, draft, verdict, model, ct);
        }
        catch (DbUpdateException ex)
        {
            logger.LogWarning(ex, "{Event} question={QuestionId}", "reading.reasoning.persist_conflict", item.QuestionId);
            return;
        }

        if (verdict.Ok) Interlocked.Increment(ref counters.Validated);
        else Interlocked.Increment(ref counters.Flagged);
    }

    /// <summary>The blind check: from the evidence and meaning alone, a second call must pick the approved option.</summary>
    private static async Task<ReadingReasoningVerdict> CheckSupportAsync(
        IAiGatewayService gateway,
        ReadingReasoningRunOptions options,
        string provider,
        ReadingReasoningBrief brief,
        ReadingReasoningDraft draft,
        string? quoteMode,
        CancellationToken ct)
    {
        var prompt = gateway.BuildGroundedPrompt(new AiGroundingContext
        {
            Kind = RuleKind.Reading,
            Profession = ExamProfession.Medicine,
            Task = AiTaskMode.GenerateReadingReasoning,
        });

        try
        {
            var result = await gateway.CompleteAsync(new AiGatewayRequest
            {
                Prompt = prompt,
                UserInput = ReadingReasoningPrompts.BuildSupportPrompt(brief, draft),
                Provider = provider,
                Model = options.Model ?? string.Empty,
                Temperature = 0,
                MaxTokens = options.UsesThinking ? Tunables.ReadingReasoningSupportThinkingMaxTokens.Value : Tunables.ReadingReasoningSupportMaxTokens.Value,
                EnableExtendedThinking = options.UsesThinking,
                // A one-line blind choice needs less depth than writing the reasoning.
                ThinkingEffort = options.UsesThinking ? "high" : null,
                FeatureCode = AiFeatureCodes.ReadingExplanation,
                PromptTemplateId = ReadingReasoningPrompts.SupportTemplateId,
                ResourceType = SupportResourceType,
                ResourceId = brief.QuestionId,
                ResourceVersion = FreshOperationVersion(),
            }, ct);
            var (option, lowConfidence) = ReadingReasoningPrompts.ParseSupportReply(result.Completion);
            if (option is null)
                return new ReadingReasoningVerdict(false, "support_check_failed", "The second reading returned no option.", null);
            if (!string.Equals(option, brief.PrimaryAnswer.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return new ReadingReasoningVerdict(
                    false,
                    "reasoning_not_supporting_key",
                    $"From the evidence alone a second reading chose {option}, not the approved {brief.PrimaryAnswer}. Check the key and the quotation.",
                    null);
            }

            return lowConfidence
                ? new ReadingReasoningVerdict(false, "reasoning_not_supporting_key", "A second reading found the evidence only weakly supports the approved option.", null)
                : new ReadingReasoningVerdict(true, null, null, quoteMode);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new ReadingReasoningVerdict(false, "support_check_failed", Truncate(ex.Message, 300), null);
        }
    }

    private async Task PersistAsync(
        LearnerDbContext sdb,
        WorkItem item,
        ReadingReasoningDraft? draft,
        ReadingReasoningVerdict verdict,
        string? model,
        CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var row = await sdb.ReadingQuestionReasonings.FirstOrDefaultAsync(
            r => r.ReadingQuestionId == item.QuestionId
                && r.QuestionFingerprint == item.Fingerprint
                && r.Status == ReadingReasoningStatus.NeedsReview,
            ct);
        if (row is null)
        {
            var lastVersion = await sdb.ReadingQuestionReasonings
                .Where(r => r.ReadingQuestionId == item.QuestionId)
                .MaxAsync(r => (int?)r.ContentVersion, ct) ?? 0;
            row = new ReadingQuestionReasoning
            {
                Id = $"rqr_{Guid.NewGuid():N}",
                ReadingQuestionId = item.QuestionId,
                PaperId = item.PaperId,
                PartCode = item.Brief.PartCode,
                QuestionNumber = item.Brief.QuestionNumber,
                QuestionFingerprint = item.Fingerprint,
                ContentVersion = lastVersion + 1,
                CreatedAt = now,
            };
            sdb.ReadingQuestionReasonings.Add(row);
        }

        row.AnswerKeyVersion = item.AnswerKeyVersion;
        row.SourceAssetId = item.Source.AssetId;
        row.SourceVersion = item.Source.Version;
        row.PromptVersion = ReadingReasoningPrompts.PromptVersion;
        row.Model = model is null ? row.Model : Truncate(model, 120);
        // An outage is not the question's fault: it does not use up the attempts that decide when an administrator is asked.
        var transientFailure = verdict.Reason is "generation_failed" or "support_check_failed";
        row.Attempts = item.AttemptsBefore + (transientFailure ? 0 : 1);
        row.GeneratedAt = now;
        row.UpdatedAt = now;
        if (draft is not null)
        {
            row.SourceReference = Truncate(draft.SourceReference, 200);
            row.SourceEvidence = draft.SourceEvidence;
            row.Meaning = draft.Meaning;
            row.WhyCorrect = draft.WhyCorrect;
            row.WhyNotOthers = draft.WhyNotOthers;
        }

        if (verdict.Ok)
        {
            row.Status = ReadingReasoningStatus.Validated;
            row.StatusReason = null;
            row.StatusDetail = null;
            row.QuoteMatch = verdict.QuoteMode;
            row.ValidatedAt = now;
            var older = await sdb.ReadingQuestionReasonings
                .Where(r => r.ReadingQuestionId == item.QuestionId && r.Id != row.Id && r.Status == ReadingReasoningStatus.Validated)
                .ToListAsync(ct);
            foreach (var previous in older) Supersede(previous, "newer_version", now);
        }
        else
        {
            row.Status = ReadingReasoningStatus.NeedsReview;
            row.StatusReason = verdict.Reason;
            row.StatusDetail = verdict.Detail;
            row.QuoteMatch = null;
            row.ValidatedAt = null;
        }

        await sdb.SaveChangesAsync(ct);
    }

    private static void UpsertHeld(
        List<ReadingQuestionReasoning> rows,
        LearnerDbContext db,
        string paperId,
        ReadingQuestion question,
        string partCode,
        string fingerprint,
        PartSource? source,
        string reason,
        string detail,
        DateTimeOffset now)
    {
        var row = rows.FirstOrDefault(r => r.ReadingQuestionId == question.Id
            && r.QuestionFingerprint == fingerprint
            && r.Status == ReadingReasoningStatus.NeedsReview);
        if (row is null)
        {
            var lastVersion = rows.Where(r => r.ReadingQuestionId == question.Id).Select(r => r.ContentVersion).DefaultIfEmpty(0).Max();
            row = new ReadingQuestionReasoning
            {
                Id = $"rqr_{Guid.NewGuid():N}",
                ReadingQuestionId = question.Id,
                PaperId = paperId,
                PartCode = partCode,
                QuestionNumber = ReadingQuestionOptions.PublicNumber(partCode, question.DisplayOrder),
                QuestionFingerprint = fingerprint,
                ContentVersion = lastVersion + 1,
                CreatedAt = now,
            };
            rows.Add(row);
            db.ReadingQuestionReasonings.Add(row);
        }

        row.Status = ReadingReasoningStatus.NeedsReview;
        row.StatusReason = reason;
        row.StatusDetail = detail;
        row.AnswerKeyVersion = ReadingReasoningText.AnswerKeyVersion(question);
        row.SourceAssetId = source?.AssetId;
        row.SourceVersion = source?.Version;
        row.PromptVersion = ReadingReasoningPrompts.PromptVersion;
        row.GeneratedAt = now;
        row.UpdatedAt = now;
    }

    private static bool HasDefect(ReadingQuestionReasoning row)
        => ReadingReasoningText.HasGeneratorMarks(row.SourceReference)
           || ReadingReasoningText.HasGeneratorMarks(row.Meaning)
           || ReadingReasoningText.HasGeneratorMarks(row.WhyCorrect)
           || ReadingReasoningText.HasGeneratorMarks(row.WhyNotOthers)
           || ReadingReasoningText.LooksLetterSpaced(row.SourceEvidence);

    private static void Supersede(ReadingQuestionReasoning row, string reason, DateTimeOffset now)
    {
        row.Status = ReadingReasoningStatus.Superseded;
        row.StatusReason = reason;
        row.UpdatedAt = now;
    }

    // ── Source text ────────────────────────────────────────────────────────

    private static string ReadAssetText(string blob, string assetId)
    {
        if (string.IsNullOrWhiteSpace(blob)) return string.Empty;
        try
        {
            using var doc = JsonDocument.Parse(blob);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty(assetId, out var value)
                && value.ValueKind == JsonValueKind.String
                    ? value.GetString() ?? string.Empty
                    : string.Empty;
        }
        catch (JsonException)
        {
            return string.Empty;
        }
    }

    private static int Tokens(string text)
        => string.IsNullOrWhiteSpace(text) ? 0 : ReadingReasoningText.Tokenise(ReadingReasoningText.Normalise(text)).Length;

    /// <summary>
    /// A PDF is read again once per state of the file: never when the last read succeeded or ran and could not make the text
    /// usable, and again (after a wait) when the last read failed because the OCR provider was unavailable, so an outage never
    /// leaves a scanned paper unread for good. Replacing the file creates a new asset, which has no audit row yet.
    /// </summary>
    private const string SourceRereadAction = "reading.reasoning.source_reread";

    /// <summary>The page-by-page read of a PDF whose stored text was long enough but did not hold the passages the questions rely on.</summary>
    private const string PagesRereadAction = "reading.reasoning.source_reread_pages";

    private async Task<bool> ShouldRereadAsync(string assetId, string action, CancellationToken ct)
    {
        var last = await db.AuditEvents.AsNoTracking()
            .Where(a => a.Action == action && a.ResourceId == assetId)
            .OrderByDescending(a => a.OccurredAt)
            .Select(a => new { a.OccurredAt, a.Details })
            .FirstOrDefaultAsync(ct);
        if (last is null) return true;
        var transient = last.Details.Contains("outcome=ocr_unavailable", StringComparison.Ordinal)
            || last.Details.Contains("outcome=failed", StringComparison.Ordinal);
        return transient && DateTimeOffset.UtcNow - last.OccurredAt >= TimeSpan.FromHours(Tunables.ReadingReasoningRereadRetryHours.Value);
    }

    /// <summary>
    /// Reads one question-paper PDF page by page with the embedded text layer first and OCR for pages without real text, and
    /// stores the result as the paper's text for that asset when it is usable. Every attempt is an audit event, so a PDF the
    /// OCR tier cannot read is never billed again.
    /// </summary>
    private async Task<string?> RereadSourcePdfAsync(string paperId, string assetId, string action, int existingTokens, CancellationToken ct)
    {
        string? text = null;
        string outcome;
        var providerDown = false;
        try
        {
            var storagePath = await db.ContentPaperAssets.AsNoTracking()
                .Where(a => a.Id == assetId && a.MediaAsset != null)
                .Select(a => a.MediaAsset!.StoragePath)
                .FirstOrDefaultAsync(ct);
            if (string.IsNullOrWhiteSpace(storagePath))
            {
                outcome = "no_file";
            }
            else
            {
                await using var stream = await storage.OpenReadAsync(storagePath, ct);
                if (extractor is IPdfPageExtractor pageExtractor)
                {
                    var result = await pageExtractor.ExtractPagesDetailedAsync(stream, null, SystemActor, ct);
                    text = string.Join(
                        Environment.NewLine + Environment.NewLine,
                        result.Pages.Select(page => page.Text).Where(t => !string.IsNullOrWhiteSpace(t)));
                    // The OCR provider being down or unkeyed says nothing about the PDF: it is read again later.
                    providerDown = result.OcrStatus is "unavailable" or "not_configured";
                }
                else
                {
                    text = await extractor.ExtractAsync(stream, ct);
                }

                // Replaced only when usable and longer than what is stored: the read must add passages, never lose them.
                if (Tokens(text) >= MinimumSourceTokens && Tokens(text) > existingTokens)
                {
                    await extraction.ReplaceAssetTextAsync(paperId, assetId, text, ct);
                    outcome = "replaced";
                }
                else
                {
                    outcome = providerDown ? "ocr_unavailable" : "still_unusable";
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "{Event} paper={PaperId} asset={AssetId}", "reading.reasoning.reread_failed", paperId, assetId);
            outcome = "failed";
            db.ChangeTracker.Clear();
        }

        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = DateTimeOffset.UtcNow,
            ActorId = SystemActor,
            ActorName = SystemActor,
            Action = action,
            ResourceType = "ContentPaperAsset",
            ResourceId = assetId,
            Details = $"paper={paperId}; outcome={outcome}; characters={text?.Length ?? 0}; stored words={existingTokens}; the stored text of this question paper was too short or lacked the passages the questions rely on.",
        });
        await db.SaveChangesAsync(ct);
        return text;
    }

    // ── Report ─────────────────────────────────────────────────────────────

    public async Task<ReadingReasoningCoverage> BuildCoverageAsync(string? paperId, bool flaggedOnly, CancellationToken ct)
    {
        var papersQuery = db.ContentPapers.AsNoTracking()
            .Where(p => p.SubtestCode == "reading" && p.Status == ContentStatus.Published && p.CandidateVisible);
        if (!string.IsNullOrWhiteSpace(paperId)) papersQuery = papersQuery.Where(p => p.Id == paperId);
        var papers = await papersQuery.OrderBy(p => p.Title).Select(p => new { p.Id, p.Title }).ToListAsync(ct);
        var paperIds = papers.Select(p => p.Id).ToList();

        var parts = await db.ReadingParts.AsNoTracking()
            .Where(p => paperIds.Contains(p.PaperId))
            .Include(p => p.Questions)
            .ToListAsync(ct);
        var rows = await db.ReadingQuestionReasonings.AsNoTracking()
            .Where(r => paperIds.Contains(r.PaperId) && r.Status != ReadingReasoningStatus.Superseded)
            .ToListAsync(ct);
        var rowsByQuestion = rows.ToLookup(r => r.ReadingQuestionId);

        var perPaper = new Dictionary<string, int[]>(StringComparer.Ordinal);
        var perPart = new Dictionary<string, int[]>(StringComparer.Ordinal);
        var categories = new Dictionary<string, int>(StringComparer.Ordinal);
        var flagged = new List<ReadingReasoningFlaggedItem>();
        var reasons = new Dictionary<string, int>(StringComparer.Ordinal);
        var legacy = 0;
        int validated = 0, held = 0, pending = 0, total = 0;
        var titles = papers.ToDictionary(p => p.Id, p => p.Title, StringComparer.Ordinal);

        foreach (var part in parts)
        {
            var code = part.PartCode.ToString();
            if (!perPaper.TryGetValue(part.PaperId, out var counts)) perPaper[part.PaperId] = counts = new int[4];
            if (!perPart.TryGetValue(code, out var partCounts)) perPart[code] = partCounts = new int[4];
            foreach (var question in part.Questions)
            {
                total++;
                counts[0]++;
                partCounts[0]++;
                if (ReadingReasoningText.IsKeyOnlyPlaceholder(question.ExplanationMarkdown)) legacy++;
                var fingerprint = ReadingReasoningText.QuestionFingerprint(question, code);
                var current = rowsByQuestion[question.Id]
                    .Where(r => r.QuestionFingerprint == fingerprint)
                    .OrderByDescending(r => r.ContentVersion)
                    .FirstOrDefault();
                if (current is null)
                {
                    pending++;
                    counts[3]++;
                    partCounts[3]++;
                }
                else if (current.Status == ReadingReasoningStatus.Validated)
                {
                    validated++;
                    counts[1]++;
                    partCounts[1]++;
                }
                else
                {
                    held++;
                    counts[2]++;
                    partCounts[2]++;
                    var reason = current.StatusReason ?? "needs_review";
                    reasons[reason] = reasons.GetValueOrDefault(reason) + 1;
                    var (category, ownerAction) = Classify(reason);
                    categories[category] = categories.GetValueOrDefault(category) + 1;
                    flagged.Add(new ReadingReasoningFlaggedItem(
                        question.Id,
                        part.PaperId,
                        titles.GetValueOrDefault(part.PaperId) ?? part.PaperId,
                        code,
                        current.QuestionNumber,
                        reason,
                        current.StatusDetail,
                        current.Attempts,
                        question.Stem ?? string.Empty,
                        string.Join(" / ", ReadingQuestionOptions.DecodeAnswers(question.CorrectAnswerJson)),
                        current.SourceReference,
                        current.SourceEvidence,
                        current.Meaning,
                        current.WhyCorrect,
                        current.WhyNotOthers,
                        current.UpdatedAt,
                        category,
                        ownerAction));
                }
            }
        }

        var byPaper = papers
            .Select(p =>
            {
                var c = perPaper.GetValueOrDefault(p.Id) ?? new int[4];
                return new ReadingReasoningPaperCoverage(p.Id, p.Title, c[0], c[1], c[2], c[3]);
            })
            .Where(p => !flaggedOnly || p.NeedsReview > 0 || p.Pending > 0)
            .ToList();

        return new ReadingReasoningCoverage(
            DateTimeOffset.UtcNow,
            papers.Count,
            total,
            validated,
            held,
            pending,
            legacy,
            reasons.OrderByDescending(kv => kv.Value).Select(kv => new ReadingReasoningReasonCount(kv.Key, kv.Value)).ToList(),
            byPaper,
            flagged
                .OrderBy(f => f.PaperTitle, StringComparer.Ordinal)
                .ThenBy(f => f.PartCode, StringComparer.Ordinal)
                .ThenBy(f => f.QuestionNumber)
                .ToList(),
            perPart
                .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => new ReadingReasoningPartCoverage(kv.Key, kv.Value[0], kv.Value[1], kv.Value[2], kv.Value[3]))
                .ToList(),
            categories.OrderByDescending(kv => kv.Value).Select(kv => new ReadingReasoningReasonCount(kv.Key, kv.Value)).ToList());
    }

    /// <summary>
    /// Groups a hold reason into what has to happen next, so the exceptions an owner must act on are separated from the ones the
    /// worker clears by itself. Nothing here ever marks a question complete.
    /// </summary>
    internal static (string Category, string OwnerAction) Classify(string reason) => reason switch
    {
        "source_text_incomplete" => ("source_missing", "The paper's PDF for this part lacks the passage this question relies on: upload the complete source for this part."),
        "source_text_unavailable" => ("source_unreadable", "The paper text for this part could not be read (scan or too short): upload a readable PDF for this part."),
        "reasoning_not_supporting_key" or "key_not_in_options" => ("key_conflict", "The evidence does not support the approved key (or the key is not an option): check the key against the paper, then correct it or approve the text."),
        "quote_not_in_source" or "answer_not_in_evidence" or "reference_missing" or "reference_mismatch" or "evidence_garbled"
            or "forbidden_wording" or "too_thin" or "too_long" or "unreadable_reply"
            => ("validation_failed", "A draft failed a check. It is retried automatically up to the attempt limit; after that write the text here or regenerate."),
        "generation_failed" or "support_check_failed" => ("retrying", "A provider error, retried automatically; nothing to do."),
        _ => ("other", "Held for review."),
    };

    // ── Admin ──────────────────────────────────────────────────────────────

    public async Task<int> InvalidateAsync(string? paperId, string? questionId, string adminId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(paperId) && string.IsNullOrWhiteSpace(questionId)) return 0;
        var query = db.ReadingQuestionReasonings.Where(r => r.Status != ReadingReasoningStatus.Superseded);
        query = !string.IsNullOrWhiteSpace(questionId)
            ? query.Where(r => r.ReadingQuestionId == questionId)
            : query.Where(r => r.PaperId == paperId);
        var rows = await query.ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;
        foreach (var row in rows) Supersede(row, "admin_regenerate", now);

        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = now,
            ActorId = adminId,
            ActorName = adminId,
            Action = "reading.reasoning.regenerate",
            ResourceType = string.IsNullOrWhiteSpace(questionId) ? "ContentPaper" : "ReadingQuestion",
            ResourceId = string.IsNullOrWhiteSpace(questionId) ? paperId : questionId,
            Details = $"rows={rows.Count}",
        });
        await db.SaveChangesAsync(ct);
        return rows.Count;
    }

    public async Task<ReadingReasoningEditResult> SaveReviewedAsync(
        string questionId,
        ReadingReasoningEdit edit,
        string adminId,
        CancellationToken ct)
    {
        var question = await db.ReadingQuestions.AsNoTracking()
            .Include(q => q.Part)
            .FirstOrDefaultAsync(q => q.Id == questionId, ct);
        if (question?.Part is null) return new ReadingReasoningEditResult(false, "question_not_found", "No such Reading question.");

        var code = question.Part.PartCode.ToString();
        var brief = ReadingReasoningBrief.From(question, code);
        var draft = new ReadingReasoningDraft(
            edit.SourceReference.Trim(),
            edit.SourceEvidence.Trim(),
            edit.Meaning.Trim(),
            edit.WhyCorrect.Trim(),
            string.IsNullOrWhiteSpace(edit.WhyNotOthers) ? null : edit.WhyNotOthers.Trim());

        var asset = await db.ContentPaperAssets.AsNoTracking()
            .Where(a => a.PaperId == question.Part.PaperId
                && a.Role == PaperAssetRole.QuestionPaper && a.IsPrimary && a.Part == code)
            .Select(a => a.Id)
            .FirstOrDefaultAsync(ct);
        var blob = await db.ContentPapers.AsNoTracking()
            .Where(p => p.Id == question.Part.PaperId)
            .Select(p => p.ExtractedTextJson)
            .SingleOrDefaultAsync(ct) ?? "{}";
        var text = asset is null ? string.Empty : ReadAssetText(blob, asset);
        var normalised = ReadingReasoningText.Normalise(text);
        var tokens = ReadingReasoningText.Tokenise(normalised);

        var verdict = ReadingReasoningPrompts.Validate(brief, draft, normalised, tokens);
        if (!verdict.Ok && !edit.OverrideChecks)
            return new ReadingReasoningEditResult(false, verdict.Reason, verdict.Detail);

        var now = DateTimeOffset.UtcNow;
        var fingerprint = ReadingReasoningText.QuestionFingerprint(question, code);
        var lastVersion = await db.ReadingQuestionReasonings
            .Where(r => r.ReadingQuestionId == questionId)
            .MaxAsync(r => (int?)r.ContentVersion, ct) ?? 0;
        var existing = await db.ReadingQuestionReasonings
            .Where(r => r.ReadingQuestionId == questionId && r.Status != ReadingReasoningStatus.Superseded)
            .ToListAsync(ct);
        foreach (var previous in existing) Supersede(previous, "admin_edit", now);

        db.ReadingQuestionReasonings.Add(new ReadingQuestionReasoning
        {
            Id = $"rqr_{Guid.NewGuid():N}",
            ReadingQuestionId = questionId,
            PaperId = question.Part.PaperId,
            PartCode = code,
            QuestionNumber = ReadingQuestionOptions.PublicNumber(code, question.DisplayOrder),
            Status = ReadingReasoningStatus.Validated,
            QuestionFingerprint = fingerprint,
            AnswerKeyVersion = ReadingReasoningText.AnswerKeyVersion(question),
            SourceAssetId = asset,
            SourceVersion = string.IsNullOrWhiteSpace(text) ? null : ReadingReasoningText.SourceVersion(text),
            ContentVersion = lastVersion + 1,
            SourceReference = Truncate(draft.SourceReference, 200),
            SourceEvidence = draft.SourceEvidence,
            Meaning = draft.Meaning,
            WhyCorrect = draft.WhyCorrect,
            WhyNotOthers = draft.WhyNotOthers,
            QuoteMatch = verdict.Ok ? verdict.QuoteMode : "admin",
            PromptVersion = "admin-reviewed",
            Attempts = 0,
            GeneratedAt = now,
            ValidatedAt = now,
            ReviewedByUserId = adminId,
            CreatedAt = now,
            UpdatedAt = now,
        });
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = now,
            ActorId = adminId,
            ActorName = adminId,
            Action = "reading.reasoning.admin_save",
            ResourceType = "ReadingQuestion",
            ResourceId = questionId,
            Details = $"checksPassed={verdict.Ok}; override={edit.OverrideChecks}",
        });
        await db.SaveChangesAsync(ct);
        return new ReadingReasoningEditResult(true, null, null);
    }

    /// <summary>Written between the text the platform read and the text read from page images; the supplement is everything after it.</summary>
    private const string SupplementMarker = "[[PAGES READ FROM IMAGES";

    public async Task<ReadingReasoningSupplementResult> SaveSourceSupplementAsync(
        string paperId, string partCode, string supplement, string method, string adminId, CancellationToken ct)
    {
        var code = (partCode ?? string.Empty).Trim().ToUpperInvariant();
        if (code is not ("A" or "B" or "C"))
            return new ReadingReasoningSupplementResult(false, "part_invalid", "The part must be A, B or C.", 0, 0);
        var added = (supplement ?? string.Empty).Trim();
        if (Tokens(added) < 20)
            return new ReadingReasoningSupplementResult(false, "supplement_too_short", "The recovered text is too short to be a passage.", 0, 0);
        if (added.Contains(SupplementMarker, StringComparison.Ordinal))
            return new ReadingReasoningSupplementResult(false, "supplement_invalid", "The recovered text carries the supplement marker.", 0, 0);

        var asset = await db.ContentPaperAssets.AsNoTracking()
            .Where(a => a.PaperId == paperId && a.Role == PaperAssetRole.QuestionPaper && a.IsPrimary && a.Part == code)
            .Select(a => a.Id)
            .FirstOrDefaultAsync(ct);
        if (asset is null)
            return new ReadingReasoningSupplementResult(false, "asset_not_found", "No question-paper PDF is attached to that part.", 0, 0);

        var blob = await db.ContentPapers.AsNoTracking()
            .Where(p => p.Id == paperId)
            .Select(p => p.ExtractedTextJson)
            .SingleOrDefaultAsync(ct) ?? "{}";
        var current = ReadAssetText(blob, asset);
        var cut = current.IndexOf(SupplementMarker, StringComparison.Ordinal);
        var read = (cut >= 0 ? current[..cut] : current).TrimEnd();
        if (Tokens(read) == 0)
            return new ReadingReasoningSupplementResult(false, "no_text_read", "The platform holds no text for this PDF; a supplement only follows text it read.", current.Length, current.Length);

        var label = Truncate(string.IsNullOrWhiteSpace(method) ? "reviewed" : method.Trim(), 80);
        var combined = $"{read}{Environment.NewLine}{Environment.NewLine}{SupplementMarker}: {label}]]{Environment.NewLine}{added}";
        if (await extraction.ReplaceAssetTextAsync(paperId, asset, combined, ct) <= 0)
            return new ReadingReasoningSupplementResult(false, "not_stored", "The paper text could not be written.", current.Length, current.Length);

        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = DateTimeOffset.UtcNow,
            ActorId = adminId,
            ActorName = adminId,
            Action = "reading.reasoning.source_supplement",
            ResourceType = "ContentPaperAsset",
            ResourceId = asset,
            Details = $"paper={paperId}; part={code}; method={label}; characters before={current.Length}; after={combined.Length}; supplement characters={added.Length}",
        });
        await db.SaveChangesAsync(ct);
        return new ReadingReasoningSupplementResult(true, null, null, current.Length, combined.Length);
    }

    public async Task<ReadingReasoningPagesResult> ReadPagesWithOcrAsync(
        string paperId, string partCode, IReadOnlyList<int> pages, string adminId, CancellationToken ct)
    {
        var none = Array.Empty<ReadingReasoningPageText>();
        var code = (partCode ?? string.Empty).Trim().ToUpperInvariant();
        if (code is not ("A" or "B" or "C"))
            return new ReadingReasoningPagesResult(false, "part_invalid", "The part must be A, B or C.", string.Empty, 0, none);
        var wanted = (pages ?? []).Where(p => p > 0).Distinct().OrderBy(p => p).ToList();
        if (wanted.Count is 0 or > 40)
            return new ReadingReasoningPagesResult(false, "pages_invalid", "Name between 1 and 40 pages.", string.Empty, 0, none);

        var storagePath = await db.ContentPaperAssets.AsNoTracking()
            .Where(a => a.PaperId == paperId && a.Role == PaperAssetRole.QuestionPaper && a.IsPrimary && a.Part == code && a.MediaAsset != null)
            .Select(a => a.MediaAsset!.StoragePath)
            .FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(storagePath))
            return new ReadingReasoningPagesResult(false, "asset_not_found", "No question-paper PDF is attached to that part.", string.Empty, 0, none);

        byte[] bytes;
        await using (var stream = await storage.OpenReadAsync(storagePath, ct))
        using (var ms = new MemoryStream())
        {
            await stream.CopyToAsync(ms, ct);
            bytes = ms.ToArray();
        }

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var ocr = scope.ServiceProvider.GetRequiredService<Ai.IOcrService>();
            // Platform content: a stored reading of the same bytes is reused, a new one is stored. The usage row names the admin.
            var read = await ocr.OcrToPagesAsync(
                bytes, "application/pdf", AiFeatureCodes.OcrContentPdfFallback, adminId,
                uniqueOperation: true, ct, allowResultCache: true, bypassResultCache: false);
            var result = wanted
                .Where(p => p <= read.Pages.Count)
                .Select(p => new ReadingReasoningPageText(p, (read.Pages[p - 1] ?? string.Empty).Trim()))
                .ToList();
            return new ReadingReasoningPagesResult(true, null, null, read.Model, read.Pages.Count, result);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "{Event} paper={PaperId} part={Part}", "reading.reasoning.ocr_pages_failed", paperId, code);
            return new ReadingReasoningPagesResult(false, "ocr_failed", ex.Message.Length > 300 ? ex.Message[..300] : ex.Message, string.Empty, 0, none);
        }
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}

// ═════════════════════════════════════════════════════════════════════════════
// Reading side of the candidate review: the stored, validated rows
// ═════════════════════════════════════════════════════════════════════════════

/// <summary>What a candidate sees under a question: only validated, current content.</summary>
public sealed record ReadingReasoningView(
    string SourceReference,
    string SourceEvidence,
    string Meaning,
    string WhyCorrect,
    string? WhyNotOthers,
    int Version);

public static class ReadingReasoningReader
{
    /// <summary>
    /// The validated row for each question as it is now. A row written for another version of the question (different
    /// type, stem, options or key) never matches, so a changed key can never show a stale rationale.
    /// With <paramref name="pinned"/> the questions are a stored older revision, whose rows the worker has since replaced:
    /// the latest row that was ever validated for exactly that version counts, unless an administrator withdrew or
    /// rewrote it (then nothing is shown, never an earlier one).
    /// </summary>
    public static async Task<Dictionary<string, ReadingReasoningView>> LoadCurrentAsync(
        LearnerDbContext db,
        IEnumerable<(ReadingQuestion Question, string PartCode)> questions,
        CancellationToken ct,
        bool pinned = false)
    {
        var list = questions.ToList();
        var result = new Dictionary<string, ReadingReasoningView>(StringComparer.Ordinal);
        if (list.Count == 0) return result;

        var ids = list.Select(q => q.Question.Id).ToList();
        var rows = await db.ReadingQuestionReasonings.AsNoTracking()
            .Where(r => ids.Contains(r.ReadingQuestionId)
                && (r.Status == ReadingReasoningStatus.Validated
                    || (pinned && r.Status == ReadingReasoningStatus.Superseded && r.ValidatedAt != null)))
            .ToListAsync(ct);
        if (rows.Count == 0) return result;

        var byQuestion = rows.ToLookup(r => r.ReadingQuestionId);
        foreach (var (question, partCode) in list)
        {
            var fingerprint = ReadingReasoningText.QuestionFingerprint(question, partCode);
            var match = byQuestion[question.Id]
                .Where(r => r.QuestionFingerprint == fingerprint)
                .OrderByDescending(r => r.ContentVersion)
                .FirstOrDefault();
            if (match is null) continue;
            // "admin_edit" and "admin_regenerate" are the only reasons a person gives.
            if (match.Status == ReadingReasoningStatus.Superseded
                && match.StatusReason?.StartsWith("admin_", StringComparison.Ordinal) == true)
            {
                continue;
            }

            // Defence in depth: a row that still carries a rule id or an advisory / AI-generated label (written before the
            // generator was told not to) or a letter-spaced quotation is never shown; the worker writes it again.
            if (ReadingReasoningText.HasGeneratorMarks(match.SourceReference)
                || ReadingReasoningText.HasGeneratorMarks(match.Meaning)
                || ReadingReasoningText.HasGeneratorMarks(match.WhyCorrect)
                || ReadingReasoningText.HasGeneratorMarks(match.WhyNotOthers)
                || ReadingReasoningText.LooksLetterSpaced(match.SourceEvidence))
            {
                continue;
            }

            result[question.Id] = new ReadingReasoningView(
                match.SourceReference,
                match.SourceEvidence,
                match.Meaning,
                match.WhyCorrect,
                match.WhyNotOthers,
                match.ContentVersion);
        }

        return result;
    }
}

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Listening;

// ═════════════════════════════════════════════════════════════════════════════
// Listening integrity — on-demand admin evidence (owner spec, 21 Oct 2026).
//
//   • BuildReportAsync       — per paper: is its script readable and split into A / B / C,
//                              are Part A prompts derivable, are the answer keys consistent.
//   • RunGradingSelfCheck    — feeds every authored alternative, every Part B/C option and a
//                              set of deliberately wrong answers through the REAL grader
//                              (ListeningGradingService.Evaluate) and reports pass / fail.
//   • PreviewRemark / Remark — finds attempts that lost credit for an authored alternative
//                              before accepted answers always counted, and re-marks them.
//
// Runs only when an admin asks (or, for the re-mark, once after deploy through
// ListeningAuthoredVariantRemarkWorker). It calls no AI provider, never runs in CI, and
// writes nothing except the re-mark of the attempts it reports.
// ═════════════════════════════════════════════════════════════════════════════

public sealed record ListeningScriptSectionSummary(string Code, int Characters, int Lines);

public sealed record ListeningPaperIntegrity(
    string PaperId,
    string Title,
    string Status,
    bool CandidateVisible,
    string? ScriptFile,
    int ScriptCharacters,
    string ScriptTextState,
    string ScriptStatus,
    IReadOnlyList<ListeningScriptSectionSummary> ScriptSections,
    IReadOnlyList<string> ScriptIssues,
    string QuestionSource,
    int QuestionCount,
    int ShortAnswerCount,
    int ChoiceCount,
    int AuthoredAlternatives,
    int PlaceholderPartAStems,
    bool PartANotesAligned,
    int ChoiceShapeErrors,
    IReadOnlyList<int> PrintedKeyMismatchQuestions,
    IReadOnlyList<string> AudioSections,
    string Verdict,
    IReadOnlyList<string> Blockers);

public sealed record ListeningIntegrityTotals(
    int Papers,
    int PublishedPapers,
    int ScriptVerified,
    int ScriptWholeOnly,
    int ScriptNoText,
    int ScriptUnreadable,
    int Questions,
    int ShortAnswerQuestions,
    int AuthoredAlternatives,
    int PrintedKeyMismatches,
    int PlaceholderPartAStems,
    int ChoiceShapeErrors,
    int PapersOk,
    int PapersBlocked);

public sealed record ListeningIntegrityReport(
    DateTimeOffset GeneratedAt,
    int ScriptParserVersion,
    ListeningIntegrityTotals Totals,
    IReadOnlyList<ListeningPaperIntegrity> Papers);

public sealed record ListeningSelfCheckFailure(
    string PaperId,
    int QuestionNumber,
    string Check,
    string Input,
    string Expected,
    string Actual);

public sealed record ListeningSelfCheckCategory(string Check, int Total, int Passed);

public sealed record ListeningGradingSelfCheckReport(
    DateTimeOffset GeneratedAt,
    string Profile,
    int Papers,
    int Questions,
    int Checks,
    int Passed,
    int Failed,
    IReadOnlyList<ListeningSelfCheckCategory> Categories,
    IReadOnlyList<ListeningSelfCheckFailure> Failures);

public sealed record ListeningRemarkCandidate(
    string AttemptId,
    string PaperId,
    string PaperTitle,
    IReadOnlyList<int> QuestionNumbers);

public sealed record ListeningRemarkPreview(
    int AffectedAnswers,
    int AffectedAttempts,
    int SkippedAdminHold,
    IReadOnlyList<ListeningRemarkCandidate> Attempts);

public sealed record ListeningRemarkRunReport(
    int Candidates,
    int Remarked,
    int Unchanged,
    int Skipped,
    int Failed,
    IReadOnlyList<ListeningRemarkResult> Results,
    IReadOnlyList<string> Errors);

public interface IListeningIntegrityService
{
    Task<ListeningIntegrityReport> BuildReportAsync(CancellationToken ct);
    Task<ListeningGradingSelfCheckReport> RunGradingSelfCheckAsync(CancellationToken ct);
    Task<ListeningRemarkPreview> PreviewRemarkAsync(CancellationToken ct);
    Task<ListeningRemarkRunReport> RemarkAffectedAttemptsAsync(string actorId, int? limit, CancellationToken ct);
}

public sealed class ListeningIntegrityService(
    LearnerDbContext db,
    ListeningGradingService grading,
    ILogger<ListeningIntegrityService> logger) : IListeningIntegrityService
{
    /// <summary>The short-answer profile every production attempt captured (owner-approved).</summary>
    internal const string Profile = "trim_collapse_case_insensitive";

    internal const string RemarkReason =
        "Authored accepted answers now earn credit (owner spec LIS-05, 21 Oct 2026); score re-marked against the paper's own key.";

    private const int MaxFailuresReported = 200;
    private const string GenericPartAStem = "what does the speaker identify as the main clinical priority?";

    // ── Report ─────────────────────────────────────────────────────────────
    public async Task<ListeningIntegrityReport> BuildReportAsync(CancellationToken ct)
    {
        var papers = await db.ContentPapers.AsNoTracking()
            .Where(p => p.SubtestCode == "listening" && p.Status != ContentStatus.Archived)
            .Select(p => new { p.Id, p.Title, p.Status, p.CandidateVisible, p.ExtractedTextJson })
            .OrderBy(p => p.Title)
            .ToListAsync(ct);
        var paperIds = papers.Select(p => p.Id).ToList();

        var assets = await db.ContentPaperAssets.AsNoTracking()
            .Include(a => a.MediaAsset)
            .Where(a => a.IsPrimary
                && paperIds.Contains(a.PaperId)
                && (a.Role == PaperAssetRole.AudioScript || a.Role == PaperAssetRole.Audio))
            .ToListAsync(ct);

        var questions = await db.ListeningQuestions.AsNoTracking()
            .Include(q => q.Options)
            .Include(q => q.Part)
            .Where(q => paperIds.Contains(q.PaperId))
            .ToListAsync(ct);

        var extracts = await db.ListeningExtracts.AsNoTracking()
            .Include(e => e.Part)
            .Where(e => e.Part != null && paperIds.Contains(e.Part.PaperId))
            .ToListAsync(ct);

        var rows = new List<ListeningPaperIntegrity>();
        foreach (var paper in papers)
        {
            var script = assets.FirstOrDefault(a => a.PaperId == paper.Id && a.Role == PaperAssetRole.AudioScript);
            var text = script is null
                ? null
                : ListeningScriptRepairService.ReadAssetText(paper.ExtractedTextJson, script.Id);
            var state = ListeningScriptTextQuality.Assess(text);
            var document = ListeningScriptParser.Parse(text);
            var sections = document.Sections
                .Select(section => new ListeningScriptSectionSummary(
                    section.Code,
                    section.Lines.Sum(line => line.Text.Length),
                    section.Lines.Count))
                .ToList();

            var paperQuestions = questions
                .Where(q => q.PaperId == paper.Id)
                .OrderBy(q => q.QuestionNumber)
                .ToList();
            var relational = paperQuestions.Count > 0;
            var shortQuestions = paperQuestions.Where(IsShortAnswer).ToList();
            var choiceQuestions = paperQuestions.Where(q => q.QuestionType == ListeningQuestionType.MultipleChoice3).ToList();

            var alternatives = 0;
            var printedMismatch = new List<int>();
            foreach (var question in shortQuestions)
            {
                var canonical = ReadString(question.CorrectAnswerJson);
                var stored = ReadStringArray(question.AcceptedSynonymsJson).ToList();
                alternatives += ListeningAnswerKey.Alternatives(canonical, stored).Count;

                var storedKeys = new HashSet<string>(StringComparer.Ordinal);
                storedKeys.Add(ListeningAnswerKey.Normalize(canonical));
                foreach (var alternative in stored) storedKeys.Add(ListeningAnswerKey.Normalize(alternative));
                var printed = ListeningAnswerKey.PrintedTokens(question.ExplanationMarkdown, canonical);

                // A canonical answer written as a slash list ("Yellow / Jaundiced") lists alternatives of its own. The rule that
                // adds them (ListeningPrintedKeyAlternatives) is the rule the audit applies, so what it would still add is reported.
                if (printed.Any(token => !storedKeys.Contains(ListeningAnswerKey.Normalize(token)))
                    || ListeningPrintedKeyAlternatives.MissingAlternatives(question.CorrectAnswerJson, question.AcceptedSynonymsJson, out _).Count > 0)
                {
                    printedMismatch.Add(question.QuestionNumber);
                }
            }

            var choiceErrors = 0;
            foreach (var question in choiceQuestions)
            {
                var correct = question.Options.Where(option => option.IsCorrect).ToList();
                if (question.Options.Count != 3 || correct.Count != 1) choiceErrors++;
            }

            int questionCount;
            int placeholderStems;
            if (relational)
            {
                questionCount = paperQuestions.Count;
                placeholderStems = paperQuestions.Count(q =>
                    IsPartA(q) && ListeningPartANotes.IsPlaceholderPrompt(CleanStem(q.Stem)));
            }
            else
            {
                (questionCount, placeholderStems) = CountJsonQuestions(paper.ExtractedTextJson);
            }

            var notesAligned = PartANotesAligned(
                extracts.Where(e => e.Part is not null && e.Part.PaperId == paper.Id).ToList(),
                paperQuestions);

            var audio = assets
                .Where(a => a.PaperId == paper.Id && a.Role == PaperAssetRole.Audio)
                .Select(a => string.IsNullOrWhiteSpace(a.Part) ? "ALL" : a.Part!.Trim().ToUpperInvariant())
                .Distinct(StringComparer.Ordinal)
                .OrderBy(part => part, StringComparer.Ordinal)
                .ToList();

            var blockers = new List<string>();
            if (script is null) blockers.Add("script_asset_missing");
            else if (ListeningScriptRepairService.ReportsMissingSource(text)) blockers.Add("script_source_reports_missing");
            else if (document.Status != ListeningScriptStatus.Verified) blockers.Add("script_" + document.Status);
            if (placeholderStems > 0 && relational && !notesAligned) blockers.Add("part_a_prompts_unavailable");
            if (choiceErrors > 0) blockers.Add("choice_shape");
            if (printedMismatch.Count > 0) blockers.Add("printed_key_variant_missing");
            if (audio.Count == 0) blockers.Add("audio_missing");

            rows.Add(new ListeningPaperIntegrity(
                paper.Id,
                paper.Title,
                paper.Status.ToString(),
                paper.CandidateVisible,
                script?.MediaAsset?.OriginalFilename,
                text?.Length ?? 0,
                state.ToString(),
                document.Status,
                sections,
                document.Issues,
                relational ? "relational" : "json",
                questionCount,
                shortQuestions.Count,
                choiceQuestions.Count,
                alternatives,
                placeholderStems,
                notesAligned,
                choiceErrors,
                printedMismatch,
                audio,
                blockers.Count == 0 ? "ok" : "blocked",
                blockers));
        }

        var totals = new ListeningIntegrityTotals(
            rows.Count,
            rows.Count(r => r.Status == nameof(ContentStatus.Published)),
            rows.Count(r => r.ScriptStatus == ListeningScriptStatus.Verified),
            rows.Count(r => r.ScriptStatus == ListeningScriptStatus.WholeOnly),
            rows.Count(r => r.ScriptStatus == ListeningScriptStatus.NoText),
            rows.Count(r => r.ScriptStatus == ListeningScriptStatus.Unreadable),
            rows.Sum(r => r.QuestionCount),
            rows.Sum(r => r.ShortAnswerCount),
            rows.Sum(r => r.AuthoredAlternatives),
            rows.Sum(r => r.PrintedKeyMismatchQuestions.Count),
            rows.Sum(r => r.PlaceholderPartAStems),
            rows.Sum(r => r.ChoiceShapeErrors),
            rows.Count(r => r.Verdict == "ok"),
            rows.Count(r => r.Verdict != "ok"));

        return new ListeningIntegrityReport(DateTimeOffset.UtcNow, ListeningScriptParser.Version, totals, rows);
    }

    private static bool PartANotesAligned(
        IReadOnlyList<ListeningExtract> extracts,
        IReadOnlyList<ListeningQuestion> questions)
    {
        var aligned = true;
        foreach (var code in new[] { ListeningPartCode.A1, ListeningPartCode.A2 })
        {
            var numbers = questions
                .Where(q => q.Part is not null && q.Part.PartCode == code)
                .Select(q => q.QuestionNumber)
                .OrderBy(number => number)
                .ToList();
            if (numbers.Count == 0) continue;

            var notes = extracts
                .FirstOrDefault(e => e.Part is not null && e.Part.PartCode == code)
                ?.NotesBodyMarkdown;
            if (ListeningPartANotes.BuildGapPrompts(notes, numbers).Count != numbers.Count) aligned = false;
        }

        return aligned;
    }

    private static (int Count, int Placeholders) CountJsonQuestions(string? extractedTextJson)
    {
        if (string.IsNullOrWhiteSpace(extractedTextJson)) return (0, 0);
        try
        {
            using var document = JsonDocument.Parse(extractedTextJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("listeningQuestions", out var array)
                || array.ValueKind != JsonValueKind.Array)
            {
                return (0, 0);
            }

            var count = 0;
            var placeholders = 0;
            foreach (var question in array.EnumerateArray())
            {
                count++;
                var stem = question.ValueKind == JsonValueKind.Object
                    && question.TryGetProperty("stem", out var value)
                    && value.ValueKind == JsonValueKind.String
                        ? value.GetString()
                        : null;
                if (ListeningPartANotes.IsPlaceholderPrompt(CleanStem(stem))) placeholders++;
            }

            return (count, placeholders);
        }
        catch (JsonException)
        {
            return (0, 0);
        }
    }

    // ── Grading self-check ─────────────────────────────────────────────────
    public async Task<ListeningGradingSelfCheckReport> RunGradingSelfCheckAsync(CancellationToken ct)
    {
        var questions = await db.ListeningQuestions.AsNoTracking()
            .Include(q => q.Options)
            .Where(q => db.ContentPapers.Any(p => p.Id == q.PaperId
                && p.SubtestCode == "listening"
                && p.Status != ContentStatus.Archived))
            .OrderBy(q => q.PaperId)
            .ThenBy(q => q.QuestionNumber)
            .ToListAsync(ct);

        var totals = new Dictionary<string, (int Total, int Passed)>(StringComparer.Ordinal);
        var failures = new List<ListeningSelfCheckFailure>();
        var checks = 0;
        var passed = 0;

        void Record(ListeningQuestion question, string check, string input, bool expected, bool actual)
        {
            checks++;
            var ok = expected == actual;
            if (ok) passed++;
            totals.TryGetValue(check, out var current);
            totals[check] = (current.Total + 1, current.Passed + (ok ? 1 : 0));
            if (!ok && failures.Count < MaxFailuresReported)
            {
                failures.Add(new ListeningSelfCheckFailure(
                    question.PaperId,
                    question.QuestionNumber,
                    check,
                    input,
                    expected ? "marked correct" : "marked wrong",
                    actual ? "marked correct" : "marked wrong"));
            }
        }

        bool Marks(ListeningQuestion question, string input)
        {
            var answer = new ListeningAnswer { UserAnswerJson = JsonSerializer.Serialize(input) };
            return ListeningGradingService.Evaluate(question, answer, null, Profile, false, true).IsCorrect;
        }

        foreach (var question in questions)
        {
            ct.ThrowIfCancellationRequested();

            if (IsShortAnswer(question))
            {
                var canonical = ReadString(question.CorrectAnswerJson);
                var authored = new List<string>();
                if (!string.IsNullOrWhiteSpace(canonical)) authored.Add(canonical);
                authored.AddRange(ReadStringArray(question.AcceptedSynonymsJson));
                var known = new HashSet<string>(authored.Select(ListeningAnswerKey.Normalize), StringComparer.Ordinal);

                foreach (var alternative in authored)
                {
                    Record(question, "authored_alternative_marked_correct", alternative, true, Marks(question, alternative));
                }

                if (!string.IsNullOrWhiteSpace(canonical))
                {
                    var padded = "  " + canonical.ToUpperInvariant().Replace(" ", "  ") + "  ";
                    Record(question, "case_and_spacing_variant_marked_correct", padded, true, Marks(question, padded));

                    if (canonical.Length >= 4)
                    {
                        var misspelt = canonical.Remove(canonical.Length / 2, 1);
                        if (!known.Contains(ListeningAnswerKey.Normalize(misspelt)))
                        {
                            Record(question, "misspelling_marked_wrong", misspelt, false, Marks(question, misspelt));
                        }
                    }

                    var longer = canonical + " and more";
                    if (!known.Contains(ListeningAnswerKey.Normalize(longer)))
                    {
                        Record(question, "extra_words_marked_wrong", longer, false, Marks(question, longer));
                    }
                }

                Record(question, "blank_marked_wrong", string.Empty, false, Marks(question, string.Empty));
            }
            else if (question.QuestionType == ListeningQuestionType.MultipleChoice3)
            {
                var correctCount = question.Options.Count(option => option.IsCorrect);
                Record(question, "exactly_one_correct_option", $"{correctCount} correct of {question.Options.Count}", true, correctCount == 1);

                foreach (var option in question.Options.OrderBy(option => option.DisplayOrder))
                {
                    Record(question, "option_key_marks_by_identity", option.OptionKey, option.IsCorrect, Marks(question, option.OptionKey));
                    Record(question, "option_text_resolves_to_same_option", option.Text, option.IsCorrect, Marks(question, option.Text));
                }

                Record(question, "unknown_key_marked_wrong", "Z", false, Marks(question, "Z"));
            }
        }

        var categories = totals
            .OrderBy(entry => entry.Key, StringComparer.Ordinal)
            .Select(entry => new ListeningSelfCheckCategory(entry.Key, entry.Value.Total, entry.Value.Passed))
            .ToList();

        return new ListeningGradingSelfCheckReport(
            DateTimeOffset.UtcNow,
            Profile,
            questions.Select(q => q.PaperId).Distinct(StringComparer.Ordinal).Count(),
            questions.Count,
            checks,
            passed,
            checks - passed,
            categories,
            failures);
    }

    // ── Re-mark ────────────────────────────────────────────────────────────
    public async Task<ListeningRemarkPreview> PreviewRemarkAsync(CancellationToken ct)
    {
        var (candidates, answers, held) = await FindAffectedAsync(ct);
        return new ListeningRemarkPreview(answers, candidates.Count, held, candidates.Take(100).ToList());
    }

    public async Task<ListeningRemarkRunReport> RemarkAffectedAttemptsAsync(
        string actorId,
        int? limit,
        CancellationToken ct)
    {
        var (candidates, _, _) = await FindAffectedAsync(ct);
        if (limit is int max && max > 0) candidates = candidates.Take(max).ToList();

        var results = new List<ListeningRemarkResult>();
        var errors = new List<string>();
        foreach (var candidate in candidates)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                results.Add(await grading.RemarkAuthoredVariantsAsync(candidate.AttemptId, actorId, RemarkReason, ct));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // One attempt that cannot be re-marked (its paper changed since, a concurrent update) is reported,
                // never forced, and never stops the others.
                logger.LogWarning(ex, "Re-mark failed for Listening attempt {AttemptId}.", candidate.AttemptId);
                errors.Add($"{candidate.AttemptId}: {ex.Message}");
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }

        return new ListeningRemarkRunReport(
            candidates.Count,
            results.Count(r => r.Outcome == "remarked"),
            results.Count(r => r.Outcome == "unchanged"),
            results.Count(r => r.Outcome.StartsWith("skipped", StringComparison.Ordinal)),
            errors.Count,
            results,
            errors);
    }

    /// <summary>
    /// Submitted attempts holding at least one answer that was marked wrong although it exactly matches an authored
    /// alternative under the owner-approved short-answer profile.
    /// </summary>
    private async Task<(List<ListeningRemarkCandidate> Candidates, int Answers, int Held)> FindAffectedAsync(
        CancellationToken ct)
    {
        var withAlternatives = await db.ListeningQuestions.AsNoTracking()
            .Where(q => (q.QuestionType == ListeningQuestionType.ShortAnswer
                    || q.QuestionType == ListeningQuestionType.FillInBlank)
                && q.AcceptedSynonymsJson != null
                && q.AcceptedSynonymsJson != string.Empty
                && q.AcceptedSynonymsJson != "[]")
            .ToListAsync(ct);
        var byId = withAlternatives.ToDictionary(q => q.Id, StringComparer.Ordinal);
        var ids = byId.Keys.ToList();
        if (ids.Count == 0) return (new List<ListeningRemarkCandidate>(), 0, 0);

        var wrong = await db.ListeningAnswers.AsNoTracking()
            .Where(a => a.IsCorrect == false && ids.Contains(a.ListeningQuestionId))
            .Select(a => new { a.ListeningAttemptId, a.ListeningQuestionId, a.UserAnswerJson })
            .ToListAsync(ct);

        var hits = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var answerCount = 0;
        foreach (var answer in wrong)
        {
            var question = byId[answer.ListeningQuestionId];
            var probe = new ListeningAnswer { UserAnswerJson = answer.UserAnswerJson };
            if (!ListeningGradingService.Evaluate(question, probe, null, Profile, false, true).IsCorrect) continue;

            answerCount++;
            if (!hits.TryGetValue(answer.ListeningAttemptId, out var numbers))
            {
                numbers = new List<int>();
                hits[answer.ListeningAttemptId] = numbers;
            }

            numbers.Add(question.QuestionNumber);
        }

        var attemptIds = hits.Keys.ToList();
        var attempts = await db.ListeningAttempts.AsNoTracking()
            .Where(a => attemptIds.Contains(a.Id))
            .Select(a => new { a.Id, a.PaperId, a.Status, a.RequiresAdminReview })
            .ToListAsync(ct);
        var paperIds = attempts.Select(a => a.PaperId).Distinct().ToList();
        var titles = await db.ContentPapers.AsNoTracking()
            .Where(p => paperIds.Contains(p.Id))
            .Select(p => new { p.Id, p.Title })
            .ToDictionaryAsync(p => p.Id, p => p.Title, StringComparer.Ordinal, ct);

        var candidates = new List<ListeningRemarkCandidate>();
        var held = 0;
        foreach (var attempt in attempts.OrderBy(a => a.Id, StringComparer.Ordinal))
        {
            if (attempt.Status != ListeningAttemptStatus.Submitted) continue;
            if (attempt.RequiresAdminReview)
            {
                held++;
                continue;
            }

            candidates.Add(new ListeningRemarkCandidate(
                attempt.Id,
                attempt.PaperId,
                titles.GetValueOrDefault(attempt.PaperId) ?? attempt.PaperId,
                hits[attempt.Id].OrderBy(number => number).ToList()));
        }

        return (candidates, answerCount, held);
    }

    // ── Helpers ────────────────────────────────────────────────────────────
    private static bool IsShortAnswer(ListeningQuestion q)
        => q.QuestionType is ListeningQuestionType.ShortAnswer or ListeningQuestionType.FillInBlank;

    private static bool IsPartA(ListeningQuestion q)
        => q.Part is not null && q.Part.PartCode is ListeningPartCode.A1 or ListeningPartCode.A2;

    /// <summary>A stem with the "See PDF" sentinel treated as empty, as the learner projection does.</summary>
    private static string? CleanStem(string? stem)
    {
        var trimmed = (stem ?? string.Empty).Trim();
        if (trimmed.Equals("See PDF", StringComparison.OrdinalIgnoreCase)) return string.Empty;
        return trimmed.Equals(GenericPartAStem, StringComparison.OrdinalIgnoreCase) ? GenericPartAStem : trimmed;
    }

    private static string? ReadString(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.String
                ? document.RootElement.GetString()
                : document.RootElement.ToString();
        }
        catch (JsonException)
        {
            return json;
        }
    }

    private static IEnumerable<string> ReadStringArray(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) yield break;

        List<string>? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<List<string>>(json);
        }
        catch (JsonException)
        {
            yield break;
        }

        if (parsed is null) yield break;
        foreach (var value in parsed)
        {
            if (!string.IsNullOrWhiteSpace(value)) yield return value;
        }
    }
}

/// <summary>
/// One-time re-mark of attempts that lost credit for an authored accepted answer. Idempotent: once an attempt is
/// re-marked it no longer matches, so a second run finds nothing. Disable with
/// the admin tunable <c>listening.authored_variant_remark_enabled</c>; every change is an audit event carrying the score before
/// and after.
/// </summary>
public sealed class ListeningAuthoredVariantRemarkWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<ListeningAuthoredVariantRemarkWorker> logger) : BackgroundService
{
    private const string ActorId = "system:authored-variant-remark";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.WorkerLeftListeningRemarkStartDelaySeconds.Value), stoppingToken);
            // Read after the start-up delay so the admin value (loaded within seconds of start) is the one that applies.
            if (!Tunables.ListeningAuthoredVariantRemarkEnabled.Value) return;
            await RunOnceAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host is stopping; the next start finds the same attempts and continues.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Listening authored-variant re-mark failed.");
        }
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();

        // First complete the accepted answers from each printed key ("Yellow / Jaundiced"), so the re-mark below also credits
        // attempts that typed one of those forms.
        var completed = await ListeningPrintedKeyAlternatives.CompleteAsync(
            scope.ServiceProvider.GetRequiredService<LearnerDbContext>(), ActorId, ct);
        if (completed > 0)
        {
            logger.LogInformation("{Event} questions={Questions}", "listening.key.alternatives_completed", completed);
        }

        var service = scope.ServiceProvider.GetRequiredService<IListeningIntegrityService>();
        var report = await service.RemarkAffectedAttemptsAsync(ActorId, null, ct);
        if (report.Candidates == 0) return;

        logger.LogInformation(
            "{Event} candidates={Candidates} remarked={Remarked} unchanged={Unchanged} skipped={Skipped} failed={Failed}",
            "listening.authored_variant_remark.run",
            report.Candidates,
            report.Remarked,
            report.Unchanged,
            report.Skipped,
            report.Failed);

        // A start that changed nothing (every candidate unchanged or on hold) leaves no audit row, so a restart
        // loop can never fill the audit table.
        if (report.Remarked == 0 && report.Failed == 0) return;

        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = DateTimeOffset.UtcNow,
            ActorId = ActorId,
            ActorName = "ListeningAuthoredVariantRemarkWorker",
            Action = "listening.marking.authored_variant_remark_run",
            ResourceType = "ListeningAttempt",
            ResourceId = null,
            Details = JsonSerializer.Serialize(new
            {
                report.Candidates,
                report.Remarked,
                report.Unchanged,
                report.Skipped,
                report.Failed,
                errors = report.Errors.Take(20),
            }),
        });
        await db.SaveChangesAsync(ct);
    }
}

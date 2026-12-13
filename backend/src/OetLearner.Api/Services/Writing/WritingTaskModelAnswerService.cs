using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai.TypeSafe;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Writing;

public sealed record WritingTaskModelAnswerDto(
    Guid ScenarioId,
    string Status,
    bool IsCandidateVisible,
    string? ModelAnswerText,
    IReadOnlyList<string> GroundedFactReferences,
    string? HoldReason,
    string? RulebookVersion,
    string? ModelUsed,
    DateTimeOffset? GeneratedAt,
    string? ApprovedByUserId,
    DateTimeOffset? ApprovedAt,
    bool IsStale,
    string? Title = null,
    string? Profession = null,
    string? LetterType = null,
    string? ValidatorVersion = null,
    string? RulePackHash = null,
    DateTimeOffset? ValidatedAt = null,
    int RepairCount = 0,
    int? BodyWordCount = null,
    string VerificationStatus = "unverified",
    JsonElement? ValidationReport = null,
    string? PromptVersion = null);

public sealed record WritingModelAnswerFindingDto(
    string RuleId,
    string Severity,
    string Message,
    string? Quote,
    string? FixSuggestion);

/// <summary>
/// The complete Model Answer gate outcome for one letter text (Addendum Rev8
/// §14): body word count, case-note grounding, every deterministic
/// Model-Answer-mode rule, and the independent semantic validator — all under
/// one recorded validator version + rule-pack fingerprint.
/// </summary>
public sealed record WritingModelAnswerValidationReport(
    Guid ScenarioId,
    bool Passed,
    string? HoldReason,
    int BodyWordCount,
    bool WordCountOk,
    IReadOnlyList<string> UnmappedSentences,
    IReadOnlyList<WritingModelAnswerFindingDto> DeterministicFindings,
    bool SemanticChecked,
    bool? SemanticPassed,
    IReadOnlyList<WritingModelAnswerSemanticViolation> SemanticViolations,
    string? SemanticError,
    string ValidatorVersion,
    string RulePackHash,
    string? RulebookVersion,
    string HouseStyleVersion,
    DateTimeOffset CheckedAt,
    // Recipient-aware content selection (owner P0 brief, 3 Nov 2026): who the reader is to the patient and, for a reader
    // who already knows the patient, the sentences that restate known background. A review aid only: it never holds a
    // letter (relevance is judged by the semantic review and the owner's sign-off, R14.4).
    WritingReaderReview? Reader = null,
    // Owner P0 handover (6 Nov 2026): editorial flags on this exact text. They never hold a letter by keyword; each one needs a
    // written disposition before a sign-off can approve the text.
    IReadOnlyList<WritingEditorialFlag>? Editorial = null);

public sealed record WritingModelAnswerRevalidationRequest(
    bool Apply,
    bool IncludeSemantic,
    string? Profession,
    int Offset,
    int Limit,
    bool OnlyUnverified);

public sealed record WritingModelAnswerRevalidationItem(
    Guid ScenarioId,
    string Title,
    string Profession,
    string LetterType,
    string StatusBefore,
    bool VisibleBefore,
    string? ValidatorVersionBefore,
    bool Passed,
    string? HoldReason,
    int BodyWordCount,
    IReadOnlyList<WritingModelAnswerFindingDto> Findings,
    IReadOnlyList<string> UnmappedSentences,
    bool SemanticChecked,
    IReadOnlyList<WritingModelAnswerSemanticViolation> SemanticViolations,
    string? SemanticError);

public sealed record WritingModelAnswerRevalidationResult(
    string ValidatorVersion,
    int TotalRows,
    int Checked,
    int Passed,
    int Failed,
    int Offset,
    int Limit,
    bool Applied,
    bool IncludeSemantic,
    IReadOnlyList<WritingModelAnswerRevalidationItem> Items);

/// <summary>
/// Generates and manages the ONE reusable, pre-generated Writing Model Answer
/// per task (spec: "Model Answer — generate once, save permanently, reuse").
/// Admin-triggered only; never called from the candidate submit path.
/// <para/>
/// Addendum Rev8 (11 Sep 2026) generation workflow, enforced here for EVERY
/// path that can store a candidate-facing answer (generate, background worker,
/// offline import, revalidation): generate → deterministic lint → semantic
/// validation → repair only the failed rules → re-run ALL validators → store
/// only when remaining active-rule violations = 0. The exact validator version
/// and rule-pack fingerprint are recorded; a stored answer is candidate-visible
/// only while it matches the running validator (<see cref="CandidateVisibleVerified"/>).
/// </summary>
public sealed record WritingModelAnswerBatchItemResult(
    Guid ScenarioId,
    string Title,
    string Outcome,
    string? HoldReason);

public sealed record WritingModelAnswerBatchResult(
    int Requested,
    int Generated,
    int Held,
    int Skipped,
    IReadOnlyList<WritingModelAnswerBatchItemResult> Items);

public interface IWritingTaskModelAnswerService
{
    Task<WritingTaskModelAnswerDto?> GetAsync(Guid scenarioId, CancellationToken ct = default);
    Task<(IReadOnlyList<WritingTaskModelAnswerDto> Items, int Total)> ListAsync(string? status, int page, int pageSize, CancellationToken ct = default);
    Task<WritingTaskModelAnswerDto> GenerateAsync(Guid scenarioId, string adminUserId, CancellationToken ct = default);

    /// <summary>
    /// Certifies an offline-drafted Model Answer (the "platform validate" half
    /// of the hybrid generation route: draft outside the platform at no
    /// provider spend, then run it through the SAME full gate as
    /// <see cref="GenerateAsync"/> — word count, grounding, every
    /// deterministic rule and the semantic validator — before it can ever be
    /// marked Ready). Never bypasses any check GenerateAsync applies.
    /// </summary>
    Task<WritingTaskModelAnswerDto> ImportAsync(Guid scenarioId, string letterText, string adminUserId, bool includeSemantic = true, CancellationToken ct = default);

    /// <summary>
    /// Runs the full Model Answer gate on a candidate text WITHOUT storing
    /// anything (the deterministic lint → repair loop used while drafting).
    /// </summary>
    /// <param name="caseNotesOverride">Proposed corrected case notes: the gate reads these instead of the stored ones, and nothing is
    /// saved, so a repair of the extraction can be checked together with its letter before either goes live.</param>
    Task<WritingModelAnswerValidationReport> ValidateAsync(Guid scenarioId, string letterText, bool includeSemantic, string adminUserId, CancellationToken ct = default, IReadOnlyList<WritingScenarioStructuredSentenceDto>? caseNotesOverride = null);

    /// <summary>
    /// Re-runs the CURRENT validator over saved answers (Addendum Rev8 §9.5:
    /// "Revalidate ALL current candidate-facing Model Answers with the
    /// corrected validator. Do not trust old VERIFIED flags"). With
    /// <c>Apply</c>: passing rows are stamped with the current validator
    /// version; failing rows are held and hidden.
    /// </summary>
    Task<WritingModelAnswerRevalidationResult> RevalidateAsync(WritingModelAnswerRevalidationRequest request, string adminUserId, CancellationToken ct = default);

    Task<WritingTaskModelAnswerDto?> ApproveAsync(Guid scenarioId, string adminUserId, CancellationToken ct = default);
    Task<WritingTaskModelAnswerDto?> RejectAsync(Guid scenarioId, string adminUserId, CancellationToken ct = default);

    /// <summary>
    /// Source precedence (owner directive, 9 Oct 2026: CASE NOTES / SOURCE PDF &gt; MODEL ANSWER). Re-checks the saved,
    /// candidate-visible answer against the CURRENT case notes with the deterministic source-fidelity checks of the
    /// Model Answer gate (no AI call). On a conflict the answer is held for admin review and hidden from candidates
    /// (<c>model_answer_source_conflict</c>); candidates are never graded against it either way. Returns true when it
    /// held the answer. Called after the case notes of a task change.
    /// </summary>
    Task<bool> HoldIfSourceConflictAsync(Guid scenarioId, CancellationToken ct = default);

    /// <summary>
    /// Preparation-time backfill across published tasks: generates the ONE
    /// reusable Model Answer for every task that lacks a fresh, verified
    /// approved one. Resumable, idempotent, concurrency-safe and rate-limit
    /// aware (sequential provider calls, small bounded batch). Never called
    /// from the candidate submit path.
    /// </summary>
    Task<WritingModelAnswerBatchResult> GenerateMissingAsync(
        string adminUserId,
        int limit,
        bool includeStale,
        CancellationToken ct = default);

    /// <summary>
    /// Single-task worker step for the background exemplar queue (Option C).
    /// Idempotent: a Ready + fresh + verified answer is returned untouched with
    /// outcome <c>ready-skipped</c> and ZERO provider calls.
    /// </summary>
    Task<WritingModelAnswerWorkItemResult> GenerateIfNeededAsync(
        Guid scenarioId,
        string adminUserId,
        CancellationToken ct = default);

    /// <summary>
    /// Enqueues background generation jobs (Option C) for published tasks
    /// lacking a fresh, verified approved Model Answer.
    /// </summary>
    Task<WritingModelAnswerEnqueueResult> EnqueueMissingAsync(
        string adminUserId,
        int limit,
        CancellationToken ct = default);
}

/// <summary>Outcome of one background exemplar work item.</summary>
public sealed record WritingModelAnswerWorkItemResult(
    Guid ScenarioId,
    string Title,
    string Outcome,
    string? HoldReason);

/// <summary>Outcome of one background enqueue call.</summary>
public sealed record WritingModelAnswerEnqueueResult(
    int Requested,
    int Enqueued,
    int Skipped,
    IReadOnlyList<WritingModelAnswerWorkItemResult> Items);

public sealed class WritingTaskModelAnswerService(
    LearnerDbContext db,
    IAiGatewayService gateway,
    WritingRuleEngine ruleEngine,
    TimeProvider clock,
    ILogger<WritingTaskModelAnswerService> logger,
    IWritingModelAnswerSemanticValidator? semanticValidator = null,
    // Owner exception 2026-10-03: when TypeSafe:Enabled and TypeSafe:WritingModelReviewEnabled are on, the Jev
    // review is the semantic layer INSTEAD of semanticValidator (never both). Both null/off = behaviour unchanged.
    ITypeSafeJudgmentService? judgments = null,
    IOptions<TypeSafeOptions>? typeSafeOptions = null) : IWritingTaskModelAnswerService
{
    /// <summary>
    /// The ONLY predicate that decides whether a saved Model Answer may be shown
    /// to candidates: Ready + admin-approved + verified with zero violations
    /// under the CURRENTLY RUNNING deterministic validator version (Addendum
    /// Rev8 §14 — a stored VERIFIED flag is invalid after a validator/rule-pack
    /// change until that exact saved answer is revalidated).
    /// </summary>
    public static System.Linq.Expressions.Expression<Func<WritingTaskModelAnswer, bool>> CandidateVisibleVerified
        => a => a.Status == WritingAssessmentModelAnswerStatus.Ready
                && a.IsCandidateVisible
                && a.ValidatorVersion == WritingRuleEngine.ValidatorVersion;

    public static bool IsVerifiedForCandidates(WritingTaskModelAnswer? row)
        => row is not null
           && row.Status == WritingAssessmentModelAnswerStatus.Ready
           && row.IsCandidateVisible
           && string.Equals(row.ValidatorVersion, WritingRuleEngine.ValidatorVersion, StringComparison.Ordinal);

    // Must fit AiOperation.PromptVersion, which is [MaxLength(32)] - confirmed
    // via production Npgsql exception (22001: value too long for type
    // character varying(32)) after the longer "writing.model-answer-pregenerate.v1"
    // (35 chars) broke every single pilot generation call.
    private const string PromptVersion = "writing.model-answer-pregen.v2";
    private const string ImportPromptVersion = "writing.model-answer.offline-import.v2";
    // Pinned per owner instruction: Model Answers are candidate-facing exemplar
    // content, generated once per task, so quality is prioritised over the
    // platform's default (cheaper) provider. Provider/Model set explicitly on
    // the request bypass feature-route resolution (AiGatewayService.cs).
    // Now admin tunables (area Writing, keys writing.model_answer_*), defaults unchanged: anthropic / claude-sonnet-5 / high / 64000.
    private static string PinnedProvider => Tunables.WritingModelAnswerProvider.Value;
    private static string PinnedModel => Tunables.WritingModelAnswerModel.Value;
    // Owner instruction: this is one-time content-authoring, not per-candidate
    // grading, so pay for max reasoning quality/effort. claude-sonnet-5 uses
    // adaptive thinking (no manual token budget) - "max" is a valid
    // output_config.effort value, confirmed live against the Anthropic API.
    // P0, re-fixed 14 Sep 2026 (Addendum Two round). Commit b0082f199
    // dropped effort from "max" to "high" and raised MaxCompletionTokens to
    // 64000 after "max" produced a 0% real generation success rate across
    // dozens of PAID attempts: Anthropic adaptive thinking shares ONE
    // max_tokens budget between reasoning and the visible completion, and at
    // "max" the model spent the entire budget on reasoning regardless of its
    // size (the live usage log showed exactly 32000/32000, then exactly
    // 64000/64000, with zero variance) so the JSON answer was never emitted.
    // Commit 31765d735 silently reverted both constants. Anyone restoring
    // "max" must first raise MaxCompletionTokens far beyond the reasoning
    // budget and re-verify empirically against completionTokens in
    // GET /v1/admin/ai/usage. Pinned by WritingRev8ModelAnswerGateTests.
    internal static string ThinkingEffort => Tunables.WritingModelAnswerEffort.Value;
    internal static int MaxCompletionTokens => Tunables.WritingModelAnswerMaxTokens.Value;
    // Addendum Rev8 §14: repair only the failed rules, then re-run ALL
    // validators. One generation + up to three targeted repairs.
    private static int MaxGenerationAttempts => Tunables.WritingLeftModelAnswerMaxAttempts.Value;

    private static readonly JsonSerializerOptions ReportJson = new(JsonSerializerDefaults.Web);

    public async Task<WritingTaskModelAnswerDto?> GetAsync(Guid scenarioId, CancellationToken ct = default)
    {
        var row = await db.WritingTaskModelAnswers.AsNoTracking().FirstOrDefaultAsync(x => x.ScenarioId == scenarioId, ct);
        if (row is null) return null;
        var scenario = await db.WritingScenarios.AsNoTracking().FirstOrDefaultAsync(s => s.Id == scenarioId, ct);
        return ToDto(row, scenario, includeReport: true);
    }

    public async Task<(IReadOnlyList<WritingTaskModelAnswerDto> Items, int Total)> ListAsync(string? status, int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.WritingTaskModelAnswers.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(status) &&
            Enum.TryParse<WritingAssessmentModelAnswerStatus>(status, ignoreCase: true, out var parsed))
        {
            query = query.Where(x => x.Status == parsed);
        }

        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.UpdatedAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var scenarioIds = rows.Select(r => r.ScenarioId).ToList();
        var scenarios = await db.WritingScenarios.AsNoTracking()
            .Where(s => scenarioIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, ct);

        var items = rows.Select(r => ToDto(r, scenarios.GetValueOrDefault(r.ScenarioId), includeReport: true)).ToList();
        return (items, total);
    }

    public async Task<WritingTaskModelAnswerDto> GenerateAsync(Guid scenarioId, string adminUserId, CancellationToken ct = default)
    {
        var scenario = await db.WritingScenarios.AsNoTracking().FirstOrDefaultAsync(s => s.Id == scenarioId, ct)
            ?? throw ApiException.NotFound("writing_scenario_not_found", "Writing task was not found.");

        var sentences = await LoadSentencesAsync(scenarioId, ct);

        var row = await db.WritingTaskModelAnswers.FirstOrDefaultAsync(x => x.ScenarioId == scenarioId, ct);
        var now = clock.GetUtcNow();
        if (row is null)
        {
            row = new WritingTaskModelAnswer { Id = Guid.NewGuid(), ScenarioId = scenarioId, CreatedAt = now };
            db.WritingTaskModelAnswers.Add(row);
        }

        var taskSnapshot = scenario.TaskPromptMarkdown ?? string.Empty;
        var caseNotesText = BuildCaseNotesText(sentences.Select(s => (s.SentenceText, s.RelevanceLabel)));
        row.SourceContentHash = ComputeSourceContentHash(taskSnapshot, caseNotesText);
        row.UpdatedAt = now;

        if (sentences.Count == 0)
        {
            return Hold(row, "model_answer_case_notes_unavailable");
        }

        if (!RulebookProfessionParser.TryParse(scenario.Profession, out var profession))
        {
            return Hold(row, "model_answer_profession_pack_unavailable");
        }

        try
        {
            var prompt = gateway.BuildGroundedPrompt(new AiGroundingContext
            {
                Kind = RuleKind.Writing,
                Profession = profession,
                // Rev8 D14 root cause: the raw "LT-UR" catalogue code never
                // matched letter-type-scoped rulebook rules ("urgent_referral").
                LetterType = WritingLetterTypeTaxonomy.ToLegacyLetterType(scenario.LetterType),
                Task = AiTaskMode.GenerateContent,
            });

            string? letter = null;
            WritingModelAnswerValidationReport? report = null;
            IReadOnlyList<string> factRefs = [];
            string? resolvedModel = null;
            string? rulebookVersion = null;
            var repairs = 0;
            var maxAttempts = MaxGenerationAttempts; // read once so an admin change cannot land mid-loop
            for (var attempt = 0; attempt < maxAttempts; attempt++)
            {
                var userInput = attempt == 0 || letter is null || report is null
                    ? BuildGenerationInput(scenario, profession, taskSnapshot, caseNotesText)
                    : BuildRepairInput(scenario, profession, taskSnapshot, caseNotesText, letter, report);
                var result = await CompleteWithDuplicateRetryAsync(scenarioId, prompt, adminUserId, userInput, ct);
                resolvedModel = string.IsNullOrWhiteSpace(result.ResolvedModel) ? PinnedModel : result.ResolvedModel;
                rulebookVersion = string.IsNullOrWhiteSpace(result.RulebookVersion) ? rulebookVersion : result.RulebookVersion;

                var parsed = Parse(result.Completion);
                if (parsed is null || string.IsNullOrWhiteSpace(parsed.ModelAnswerText))
                {
                    if (letter is null && attempt == maxAttempts - 1)
                    {
                        return Hold(row, "model_answer_unreadable");
                    }
                    continue;
                }

                letter = NormaliseLetterText(parsed.ModelAnswerText);
                factRefs = parsed.GroundedFactReferences ?? [];
                report = await RunGateAsync(scenario, sentences, profession, letter, includeSemantic: true, adminUserId, ct);
                if (report.Passed) break;
                if (IsTransientHold(report.HoldReason)) break;
                repairs = attempt + 1;
            }

            if (letter is null || report is null)
            {
                return Hold(row, "model_answer_unreadable");
            }

            if (!report.Passed)
            {
                logger.LogWarning(
                    "Model-answer generation held for scenario {ScenarioId} after {Repairs} repair(s): {HoldReason}; findings {Findings}",
                    scenarioId, repairs, report.HoldReason,
                    string.Join(" | ", report.DeterministicFindings.Select(f => $"{f.RuleId}: {f.Message}")));
                row.ValidationReportJson = SerializeReport(report, letter);
                return Hold(row, report.HoldReason ?? "model_answer_rule_violations");
            }

            AddTextChangeAudit(row, letter, adminUserId, "generate", now);
            StoreVerified(row, letter, report, now, resolvedModel, rulebookVersion, PromptVersion, repairs);
            row.GroundedFactReferencesJson = JsonSerializer.Serialize(factRefs);
            await db.SaveChangesAsync(ct);
            return ToDto(row, scenario, includeReport: true);
        }
        catch (OetLearner.Api.Services.Ai.AiOperationDuplicateResultUnavailableException dupEx)
        {
            // Residual fallback: CompleteWithDuplicateRetryAsync already
            // bumps the replay discriminator itself, bounded, whenever the
            // blocking predecessor is Completed (see its own doc comment for
            // why that's always safe). This catch only fires once that
            // bounded retry is ALSO exhausted (repeated Completed collisions
            // across several bumped versions — rare) or the predecessor is
            // non-terminal/ambiguous (a genuine concurrent racer, correctly
            // left alone). Either way this must NOT be treated as generic
            // "model_answer_generation_failed" (which IsTransientHold
            // fast-retries at 5s/10s/20s — well inside any replay window,
            // guaranteeing all 3 job retries collide again and the task gets
            // stuck needing a manual kick).
            //
            // Fix: hold with a distinct reason that is deliberately NOT in
            // IsTransientHold, so the job completes (no retry storm) and the
            // row — still not Ready — is naturally picked up by the next
            // EnqueueMissingAsync sweep, by which time the window has elapsed
            // and a fresh attempt proceeds normally.
            logger.LogInformation(dupEx,
                "Model-answer generation for scenario {ScenarioId} collided with a recent AI operation still inside the replay window; will retry cleanly on the next sweep.",
                scenarioId);
            row.ValidationReportJson = JsonSerializer.Serialize(new
            {
                transientDuplicate = true,
                exceptionMessage = Truncate(dupEx.ToString(), 4000),
                checkedAt = now,
            });
            return Hold(row, "model_answer_generation_duplicate_window");
        }
        catch (OetLearner.Api.Services.Ai.AiOperationConflictException conflictEx)
        {
            // CompleteWithDuplicateRetryAsync's bounded slot-conflict retry
            // (see its doc comment) exhausted MaxDuplicateCompletedRetries
            // without finding an unclaimed replay-version slot -- rare
            // (needs that many distinct payloads already occupying
            // consecutive versions for this exact scenario), but a distinct,
            // diagnosable, non-transient hold is still better here than
            // falling into the generic bucket below.
            logger.LogInformation(conflictEx,
                "Model-answer generation for scenario {ScenarioId} exhausted its bounded replay-version retry against occupied slots.",
                scenarioId);
            row.ValidationReportJson = JsonSerializer.Serialize(new
            {
                transientDuplicate = true,
                exceptionMessage = Truncate(conflictEx.ToString(), 4000),
                checkedAt = now,
            });
            return Hold(row, "model_answer_generation_duplicate_window");
        }
        catch (OetLearner.Api.Services.Ai.AiOperationInFlightException inFlightEx)
        {
            // Same exhausted-bounded-retry fallback as the conflict catch
            // above, for the third safe-to-retry exception
            // CompleteWithDuplicateRetryAsync's bump loop handles (see
            // IsSafeToRetryWithNewVersion's doc comment) -- the coordinator's
            // own ~4s poll never saw this slot resolve across every version
            // this attempt tried. Same distinct, diagnosable, non-transient
            // hold as the other two collision fallbacks.
            logger.LogInformation(inFlightEx,
                "Model-answer generation for scenario {ScenarioId} exhausted its bounded replay-version retry against a slot that never resolved.",
                scenarioId);
            row.ValidationReportJson = JsonSerializer.Serialize(new
            {
                transientDuplicate = true,
                exceptionMessage = Truncate(inFlightEx.ToString(), 4000),
                checkedAt = now,
            });
            return Hold(row, "model_answer_generation_duplicate_window");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Model-answer pregeneration failed for scenario {ScenarioId}", scenarioId);
            // Diagnostic fix (12 Sep 2026): this hold reason gave zero visible
            // detail via the admin API (no server log access in this
            // deployment), and EVERY worker-triggered regeneration attempt
            // across many professions/letter types landed on it despite the
            // underlying AI call completing normally per AiOperations, with
            // Lint()/RunGateAsync/Parse()/the semantic validator/tool grants
            // all individually ruled out by direct code review. Persist the
            // real exception type + message (bounded) so the next occurrence
            // is diagnosable from GET .../model-answer alone.
            row.ValidationReportJson = JsonSerializer.Serialize(new
            {
                internalError = true,
                exceptionType = ex.GetType().FullName,
                exceptionMessage = Truncate(ex.ToString(), 4000),
                checkedAt = now,
            });
            return Hold(row, "model_answer_generation_failed");
        }
    }

    public async Task<WritingTaskModelAnswerDto> ImportAsync(Guid scenarioId, string letterText, string adminUserId, bool includeSemantic = true, CancellationToken ct = default)
    {
        var scenario = await db.WritingScenarios.AsNoTracking().FirstOrDefaultAsync(s => s.Id == scenarioId, ct)
            ?? throw ApiException.NotFound("writing_scenario_not_found", "Writing task was not found.");

        var sentences = await LoadSentencesAsync(scenarioId, ct);

        var row = await db.WritingTaskModelAnswers.FirstOrDefaultAsync(x => x.ScenarioId == scenarioId, ct);
        var now = clock.GetUtcNow();
        if (row is null)
        {
            row = new WritingTaskModelAnswer { Id = Guid.NewGuid(), ScenarioId = scenarioId, CreatedAt = now };
            db.WritingTaskModelAnswers.Add(row);
        }

        var taskSnapshot = scenario.TaskPromptMarkdown ?? string.Empty;
        var caseNotesText = BuildCaseNotesText(sentences.Select(s => (s.SentenceText, s.RelevanceLabel)));
        row.SourceContentHash = ComputeSourceContentHash(taskSnapshot, caseNotesText);
        row.UpdatedAt = now;

        if (sentences.Count == 0)
        {
            return Hold(row, "model_answer_case_notes_unavailable");
        }
        if (!RulebookProfessionParser.TryParse(scenario.Profession, out var profession))
        {
            return Hold(row, "model_answer_profession_pack_unavailable");
        }
        if (string.IsNullOrWhiteSpace(letterText))
        {
            return Hold(row, "model_answer_unreadable");
        }

        var letter = NormaliseLetterText(letterText);
        var report = await RunGateAsync(scenario, sentences, profession, letter, includeSemantic, adminUserId, ct);
        if (!report.Passed)
        {
            logger.LogWarning(
                "Imported model-answer held for scenario {ScenarioId}: {HoldReason}; findings {Findings}",
                scenarioId, report.HoldReason,
                string.Join(" | ", report.DeterministicFindings.Select(f => $"{f.RuleId}: {f.Message}")));
            row.ValidationReportJson = SerializeReport(report, letter);
            return Hold(row, report.HoldReason ?? "model_answer_rule_violations");
        }

        AddTextChangeAudit(row, letter, adminUserId, "import", now);
        StoreVerified(row, letter, report, now, "offline-import:claude-code", report.RulebookVersion, ImportPromptVersion, repairCount: 0);
        row.GroundedFactReferencesJson = "[]";
        await db.SaveChangesAsync(ct);
        return ToDto(row, scenario, includeReport: true);
    }

    public async Task<WritingModelAnswerValidationReport> ValidateAsync(Guid scenarioId, string letterText, bool includeSemantic, string adminUserId, CancellationToken ct = default, IReadOnlyList<WritingScenarioStructuredSentenceDto>? caseNotesOverride = null)
    {
        var scenario = await db.WritingScenarios.AsNoTracking().FirstOrDefaultAsync(s => s.Id == scenarioId, ct)
            ?? throw ApiException.NotFound("writing_scenario_not_found", "Writing task was not found.");
        if (!RulebookProfessionParser.TryParse(scenario.Profession, out var profession))
        {
            throw ApiException.Validation("model_answer_profession_pack_unavailable", "The task's profession has no Writing rule pack.");
        }
        var sentences = caseNotesOverride is { Count: > 0 }
            ? caseNotesOverride.OrderBy(s => s.Ordinal).Select(s => new WritingScenarioStructuredSentence
            {
                ScenarioId = scenarioId,
                Ordinal = s.Ordinal,
                SentenceText = s.SentenceText ?? string.Empty,
                RelevanceLabel = string.IsNullOrWhiteSpace(s.Relevance) ? "relevant" : s.Relevance,
            }).ToList()
            : await LoadSentencesAsync(scenarioId, ct);
        return await RunGateAsync(scenario, sentences, profession, NormaliseLetterText(letterText ?? string.Empty), includeSemantic, adminUserId, ct);
    }

    public async Task<WritingModelAnswerRevalidationResult> RevalidateAsync(WritingModelAnswerRevalidationRequest request, string adminUserId, CancellationToken ct = default)
    {
        var limit = Math.Clamp(request.Limit, 1, request.IncludeSemantic ? 10 : 500);
        var offset = Math.Max(0, request.Offset);

        var scenarioQuery = db.WritingScenarios.AsNoTracking().Where(s => s.Status == "published");
        if (!string.IsNullOrWhiteSpace(request.Profession))
        {
            var p = request.Profession.Trim().ToLowerInvariant();
            scenarioQuery = scenarioQuery.Where(s => s.Profession.ToLower() == p);
        }
        var scenarios = await scenarioQuery.ToDictionaryAsync(s => s.Id, ct);
        var ids = scenarios.Keys.ToList();

        var rowQuery = db.WritingTaskModelAnswers.Where(a => ids.Contains(a.ScenarioId));
        if (request.OnlyUnverified)
        {
            rowQuery = rowQuery.Where(a => a.ValidatorVersion != WritingRuleEngine.ValidatorVersion);
        }
        var eligibleRows = (await rowQuery.ToListAsync(ct))
            .Where(a => !string.IsNullOrWhiteSpace(LastDraftFromValidationReport(a.ValidationReportJson))
                || !string.IsNullOrWhiteSpace(a.ModelAnswerText))
            .ToList();
        var total = eligibleRows.Count;
        var rows = eligibleRows
            .OrderBy(a => scenarios[a.ScenarioId].Profession, StringComparer.OrdinalIgnoreCase)
            .ThenBy(a => scenarios[a.ScenarioId].Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(a => a.ScenarioId)
            .Skip(offset)
            .Take(limit)
            .ToList();

        var items = new List<WritingModelAnswerRevalidationItem>();
        var passed = 0;
        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            var scenario = scenarios[row.ScenarioId];
            var statusBefore = row.Status.ToString();
            var visibleBefore = row.IsCandidateVisible;
            var versionBefore = row.ValidatorVersion;
            var sourceText = LastDraftFromValidationReport(row.ValidationReportJson) ?? row.ModelAnswerText;
            WritingModelAnswerValidationReport report;
            if (!RulebookProfessionParser.TryParse(scenario.Profession, out var profession))
            {
                report = FailedReport(row.ScenarioId, "model_answer_profession_pack_unavailable");
            }
            else
            {
                var sentences = await LoadSentencesAsync(row.ScenarioId, ct);
                report = sentences.Count == 0
                    ? FailedReport(row.ScenarioId, "model_answer_case_notes_unavailable")
                    : string.IsNullOrWhiteSpace(sourceText)
                        ? FailedReport(row.ScenarioId, "model_answer_unreadable")
                        : await RunGateAsync(scenario, sentences, profession, sourceText, request.IncludeSemantic, adminUserId, ct);
            }

            if (report.Passed) passed++;
            items.Add(new WritingModelAnswerRevalidationItem(
                row.ScenarioId, scenario.Title, scenario.Profession, scenario.LetterType,
                statusBefore, visibleBefore, versionBefore, report.Passed, report.HoldReason, report.BodyWordCount,
                report.DeterministicFindings, report.UnmappedSentences, report.SemanticChecked,
                report.SemanticViolations, report.SemanticError));

            if (!request.Apply) continue;
            var now = clock.GetUtcNow();
            row.ValidationReportJson = SerializeReport(report, report.Passed ? null : sourceText);
            row.BodyWordCount = report.BodyWordCount;
            row.UpdatedAt = now;
            if (report.Passed)
            {
                row.ModelAnswerText = sourceText;
                row.ValidatorVersion = WritingRuleEngine.ValidatorVersion;
                row.RulePackHash = report.RulePackHash;
                row.ValidatedAt = now;
                if (row.Status == WritingAssessmentModelAnswerStatus.HeldForReview)
                {
                    row.Status = WritingAssessmentModelAnswerStatus.Ready;
                    row.HoldReason = null;
                }
            }
            else if (!report.Passed && !IsTransientHold(report.HoldReason)
                && row.Status != WritingAssessmentModelAnswerStatus.Rejected)
            {
                // Never keep a failing answer candidate-visible (it already
                // is not, by CandidateVisibleVerified — this makes the state
                // explicit for admins and the catalogue gates).
                row.Status = WritingAssessmentModelAnswerStatus.HeldForReview;
                row.IsCandidateVisible = false;
                row.HoldReason = "model_answer_revalidation_failed";
                row.ValidatorVersion = null;
            }
        }

        if (request.Apply) await db.SaveChangesAsync(ct);
        logger.LogInformation(
            "Model-answer revalidation by {AdminUserId}: checked {Checked} (offset {Offset}), passed {Passed}, applied {Applied}, semantic {Semantic}.",
            adminUserId, items.Count, offset, passed, request.Apply, request.IncludeSemantic);
        return new WritingModelAnswerRevalidationResult(
            WritingRuleEngine.ValidatorVersion, total, items.Count, passed, items.Count - passed,
            offset, limit, request.Apply, request.IncludeSemantic, items);
    }

    public async Task<WritingModelAnswerBatchResult> GenerateMissingAsync(
        string adminUserId,
        int limit,
        bool includeStale,
        CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 1, 25);
        var candidateIds = await db.WritingScenarios.AsNoTracking()
            .Where(s => s.Status == "published")
            .OrderBy(s => s.UpdatedAt)
            .Select(s => s.Id)
            .Take(500)
            .ToListAsync(ct);

        var answers = await db.WritingTaskModelAnswers.AsNoTracking()
            .Where(a => candidateIds.Contains(a.ScenarioId))
            .ToDictionaryAsync(a => a.ScenarioId, ct);

        var items = new List<WritingModelAnswerBatchItemResult>();
        var generated = 0;
        var held = 0;
        var skipped = 0;

        foreach (var scenarioId in candidateIds)
        {
            if (items.Count >= limit) break;
            ct.ThrowIfCancellationRequested();

            var scenario = await db.WritingScenarios.AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == scenarioId, ct);
            if (scenario is null)
            {
                skipped++;
                continue;
            }

            answers.TryGetValue(scenarioId, out var existing);
            if (existing is not null
                && existing.Status == WritingAssessmentModelAnswerStatus.Ready)
            {
                // Ready answers are never regenerated blindly: a visible +
                // fresh + verified one is reused forever; a visible + stale
                // one is refreshed only on explicit request; an invisible one
                // is awaiting admin approval — regenerating would discard the
                // pending review and burn another provider call.
                if (!existing.IsCandidateVisible)
                {
                    skipped++;
                    items.Add(new WritingModelAnswerBatchItemResult(scenarioId, scenario.Title, "skipped", "awaiting_approval"));
                    continue;
                }
                var fresh = await IsFreshAsync(scenarioId, scenario.TaskPromptMarkdown ?? string.Empty, existing, ct);
                if (fresh || !includeStale)
                {
                    skipped++;
                    items.Add(new WritingModelAnswerBatchItemResult(
                        scenarioId, scenario.Title, "skipped", fresh ? "already_ready" : "stale_refresh_not_requested"));
                    continue;
                }
            }

            WritingTaskModelAnswerDto outcome;
            try
            {
                outcome = await GenerateAsync(scenarioId, adminUserId, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Model-answer batch generation threw for scenario {ScenarioId}; continuing batch.", scenarioId);
                held++;
                items.Add(new WritingModelAnswerBatchItemResult(scenarioId, scenario.Title, "held", "model_answer_generation_failed"));
                continue;
            }

            if (string.Equals(outcome.Status, WritingAssessmentModelAnswerStatus.Ready.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                generated++;
                items.Add(new WritingModelAnswerBatchItemResult(scenarioId, scenario.Title, "generated", null));
            }
            else
            {
                held++;
                items.Add(new WritingModelAnswerBatchItemResult(scenarioId, scenario.Title, "held", outcome.HoldReason));
            }
        }

        return new WritingModelAnswerBatchResult(items.Count, generated, held, skipped, items);
    }

    /// <summary>
    /// Single-task background worker step (Option C). A Ready + fresh +
    /// verified answer is returned untouched with outcome <c>ready-skipped</c>
    /// and zero provider calls, so queue redelivery or stuck-job recovery
    /// after a restart can never trigger a duplicate paid AI request.
    /// Awaiting-approval answers are likewise left alone. Otherwise generates
    /// exactly once (including its bounded repair loop).
    /// </summary>
    public async Task<WritingModelAnswerWorkItemResult> GenerateIfNeededAsync(
        Guid scenarioId,
        string adminUserId,
        CancellationToken ct = default)
    {
        var scenario = await db.WritingScenarios.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == scenarioId, ct);
        if (scenario is null)
        {
            return new WritingModelAnswerWorkItemResult(scenarioId, "(task removed)", "skipped", "scenario_not_found");
        }

        var existing = await db.WritingTaskModelAnswers.AsNoTracking()
            .FirstOrDefaultAsync(a => a.ScenarioId == scenarioId, ct);
        if (existing is not null && existing.Status == WritingAssessmentModelAnswerStatus.Ready)
        {
            var fresh = await IsFreshAsync(scenarioId, scenario.TaskPromptMarkdown ?? string.Empty, existing, ct);
            if (fresh)
            {
                logger.LogInformation(
                    "Model-answer worker skipped scenario {ScenarioId}: answer already Ready, fresh and verified, no provider call.",
                    scenarioId);
                return new WritingModelAnswerWorkItemResult(scenarioId, scenario.Title, "ready-skipped", "already_ready");
            }

            if (!existing.IsCandidateVisible
                && string.Equals(existing.ValidatorVersion, WritingRuleEngine.ValidatorVersion, StringComparison.Ordinal))
            {
                return new WritingModelAnswerWorkItemResult(scenarioId, scenario.Title, "skipped", "awaiting_approval");
            }
        }

        WritingTaskModelAnswerDto outcome;
        try
        {
            outcome = await GenerateAsync(scenarioId, adminUserId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Model-answer worker threw for scenario {ScenarioId}.", scenarioId);
            return new WritingModelAnswerWorkItemResult(scenarioId, scenario.Title, "held", "model_answer_generation_failed");
        }

        if (string.Equals(outcome.Status, WritingAssessmentModelAnswerStatus.Ready.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            logger.LogInformation(
                "Model-answer worker generated Ready answer for scenario {ScenarioId} ({Title}).",
                scenarioId, scenario.Title);
            return new WritingModelAnswerWorkItemResult(scenarioId, scenario.Title, "generated", null);
        }

        logger.LogWarning(
            "Model-answer worker held scenario {ScenarioId} ({Title}): {HoldReason}.",
            scenarioId, scenario.Title, outcome.HoldReason);
        return new WritingModelAnswerWorkItemResult(scenarioId, scenario.Title, "held", outcome.HoldReason);
    }

    /// <summary>
    /// Returns true for hold reasons that indicate a transient infrastructure
    /// failure (retry with backoff is worthwhile) as opposed to a content or
    /// quality verdict (retrying is pointless without a content change).
    /// </summary>
    internal static bool IsTransientHold(string? holdReason)
        => string.Equals(holdReason, "model_answer_generation_failed", StringComparison.Ordinal)
           || string.Equals(holdReason, "model_answer_semantic_validator_unavailable", StringComparison.Ordinal);

    /// <summary>
    /// Enqueues background generation jobs (Option C) for published tasks
    /// lacking a fresh, verified approved Model Answer. Returns immediately:
    /// the worker grinds through jobs with no HTTP timeout pressure. Skips
    /// tasks with an already queued/processing job (no duplicate workflows)
    /// and Ready + fresh + verified tasks. Resumable: re-run to continue.
    /// </summary>
    public async Task<WritingModelAnswerEnqueueResult> EnqueueMissingAsync(
        string adminUserId,
        int limit,
        CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 1, 100);
        var now = clock.GetUtcNow();
        var candidateIds = await db.WritingScenarios.AsNoTracking()
            .Where(s => s.Status == "published")
            .OrderBy(s => s.UpdatedAt)
            .Select(s => s.Id)
            .Take(500)
            .ToListAsync(ct);
        if (candidateIds.Count == 0)
        {
            return new WritingModelAnswerEnqueueResult(0, 0, 0, []);
        }

        var answers = await db.WritingTaskModelAnswers.AsNoTracking()
            .Where(a => candidateIds.Contains(a.ScenarioId))
            .ToDictionaryAsync(a => a.ScenarioId, ct);
        var busyScenarioIds = await db.BackgroundJobs.AsNoTracking()
            .Where(j => j.Type == JobType.WritingModelAnswerGeneration
                && (j.State == AsyncState.Queued || j.State == AsyncState.Processing))
            .Select(j => j.ResourceId)
            .ToListAsync(ct);
        var busy = busyScenarioIds.Where(x => x is not null).ToHashSet();

        var items = new List<WritingModelAnswerWorkItemResult>();
        var enqueued = 0;
        var skipped = 0;
        foreach (var scenarioId in candidateIds)
        {
            if (enqueued >= limit) break;
            ct.ThrowIfCancellationRequested();

            var key = scenarioId.ToString("D");
            if (busy.Contains(key))
            {
                skipped++;
                continue;
            }

            var scenario = await db.WritingScenarios.AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == scenarioId, ct);
            if (scenario is null)
            {
                skipped++;
                continue;
            }

            if (answers.TryGetValue(scenarioId, out var existing)
                && existing.Status == WritingAssessmentModelAnswerStatus.Ready)
            {
                var fresh = await IsFreshAsync(scenarioId, scenario.TaskPromptMarkdown ?? string.Empty, existing, ct);
                var awaitingApprovalVerified = !existing.IsCandidateVisible
                    && string.Equals(existing.ValidatorVersion, WritingRuleEngine.ValidatorVersion, StringComparison.Ordinal);
                if (fresh || awaitingApprovalVerified)
                {
                    skipped++;
                    continue;
                }
            }

            // Deterministic job id (one per task): concurrent enqueuers
            // collapse onto the same row instead of duplicating paid work.
            //
            // Root-cause fix (12 Sep 2026): the id being fixed per scenario
            // means a PRIOR job for this scenario -- however long ago, and
            // regardless of whether it ended Completed or Failed -- still
            // owns this exact row. The `busy` set above only excludes
            // Queued/Processing rows, so a job that already ran its 3
            // retries to a terminal state fell through to here and hit a
            // primary-key conflict on every future sweep, forever: this
            // scenario could never be re-enqueued again, with no visible
            // error (the DbUpdateException below silently counted it as
            // "skipped", indistinguishable from a legitimately busy job).
            // Reuse and reset that row instead of blindly inserting.
            var jobId = $"jb-wr-model-answer-{scenarioId:N}";
            var job = await db.BackgroundJobs.FirstOrDefaultAsync(j => j.Id == jobId, ct);
            if (job is null)
            {
                job = new BackgroundJobItem { Id = jobId, CreatedAt = now };
                db.BackgroundJobs.Add(job);
            }

            job.Type = JobType.WritingModelAnswerGeneration;
            job.State = AsyncState.Queued;
            job.ResourceId = key;
            job.PayloadJson = JsonSerializer.Serialize(new { scenarioId = key, requestedBy = adminUserId, requestedAt = now });
            job.StatusReasonCode = "queued";
            job.StatusMessage = $"Model Answer generation queued for '{scenario.Title}'.";
            job.AvailableAt = now;
            job.LastTransitionAt = now;
            job.RetryCount = 0;
            job.RetryAfterMs = null;
            job.AttemptId = null;

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                db.Entry(job).State = EntityState.Detached;
                skipped++;
                continue;
            }

            busy.Add(key);
            enqueued++;
            items.Add(new WritingModelAnswerWorkItemResult(scenarioId, scenario.Title, "enqueued", null));
        }

        logger.LogInformation(
            "Model-answer enqueue by {AdminUserId}: {Enqueued} enqueued, {Skipped} skipped.",
            adminUserId, enqueued, skipped);
        return new WritingModelAnswerEnqueueResult(candidateIds.Count, enqueued, skipped, items);
    }

    /// <summary>
    /// Fresh = generated from the CURRENT task + case notes AND verified under
    /// the CURRENT validator version. Either drifting makes the answer stale.
    /// </summary>
    private async Task<bool> IsFreshAsync(
        Guid scenarioId,
        string taskPrompt,
        WritingTaskModelAnswer existing,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(existing.SourceContentHash)) return false;
        if (!string.Equals(existing.ValidatorVersion, WritingRuleEngine.ValidatorVersion, StringComparison.Ordinal)) return false;
        var sentences = await LoadSentencesAsync(scenarioId, ct);
        var current = ComputeSourceContentHash(
            taskPrompt,
            sentences.Select(s => (s.SentenceText, s.RelevanceLabel)));
        return string.Equals(existing.SourceContentHash, current, StringComparison.OrdinalIgnoreCase);
    }

    public async Task<WritingTaskModelAnswerDto?> ApproveAsync(Guid scenarioId, string adminUserId, CancellationToken ct = default)
    {
        var row = await db.WritingTaskModelAnswers.FirstOrDefaultAsync(x => x.ScenarioId == scenarioId, ct);
        if (row is null) return null;
        if (row.Status != WritingAssessmentModelAnswerStatus.Ready)
        {
            throw ApiException.Validation("model_answer_not_ready", "Only a Ready model answer can be approved.");
        }
        if (!string.Equals(row.ValidatorVersion, WritingRuleEngine.ValidatorVersion, StringComparison.Ordinal))
        {
            // Addendum Rev8 §14: never publish an answer that has not passed the
            // CURRENT validator with zero violations.
            throw ApiException.Validation("model_answer_not_verified",
                $"This model answer has not been verified under the current Writing validator ({WritingRuleEngine.ValidatorVersion}). Revalidate or regenerate it first.");
        }

        // Source precedence (9 Oct 2026): the case notes outrank the answer. A confirmed high-risk disagreement
        // (medicine frequency, a completed action, a date, identity ...) blocks publishing until it is corrected.
        var conflicts = await SourceConflictsAsync(scenarioId, row.ModelAnswerText, ct);
        if (conflicts.Count > 0)
        {
            throw ApiException.Validation("model_answer_source_conflict",
                "This model answer disagrees with the case notes, which outrank it, so it cannot be published until it is corrected and re-imported: "
                + string.Join(" | ", conflicts.Take(3).Select(c => c.Message)));
        }

        // Owner P0 handover (6 Nov 2026): a validator pass is not editorial evidence. Publishing needs an independently reviewed,
        // source-grounded sign-off of this exact text and source; a change to either makes the sign-off stale.
        if (Tunables.WritingModelAnswerSignOffRequired.Value)
        {
            var signOff = await WritingModelAnswerSignOffs.StateAsync(db, row, ct);
            if (!WritingModelAnswerSignOffs.AllowsPublishing(signOff))
            {
                throw ApiException.Validation("model_answer_editorial_signoff_required",
                    "This model answer has no current editorial sign-off (state: " + signOff + "). Record a source-grounded, independently reviewed sign-off of this exact text first.");
            }
        }

        row.IsCandidateVisible = true;
        row.ApprovedByUserId = adminUserId;
        row.ApprovedAt = clock.GetUtcNow();
        row.UpdatedAt = clock.GetUtcNow();
        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"aud-{Guid.NewGuid():N}",
            OccurredAt = clock.GetUtcNow(),
            ActorId = adminUserId,
            ActorName = adminUserId,
            Action = "writing.model_answer.approved",
            ResourceType = "WritingTaskModelAnswer",
            ResourceId = scenarioId.ToString("D"),
            Details = JsonSerializer.Serialize(new { answerSha256 = WritingModelAnswerSignOffs.Sha256(row.ModelAnswerText), row.ValidatorVersion }),
        });
        await db.SaveChangesAsync(ct);

        var scenario = await db.WritingScenarios.AsNoTracking().FirstOrDefaultAsync(s => s.Id == scenarioId, ct);
        return ToDto(row, scenario, includeReport: true);
    }

    /// <summary>
    /// The deterministic checks whose finding means a Model Answer disagrees with its source on a fact a reader acts
    /// on: a medicine frequency, an action shown as done that the notes only plan, the letter date, the recipient,
    /// the patient's age/DOB or Re: identity, a requested action the notes never plan, a vital sign re-labelled with a
    /// diagnosis, or a discharge the notes do not support. Style findings are not here: they never hide a published answer.
    /// </summary>
    private static readonly HashSet<string> SourceFidelityChecks = new(StringComparer.Ordinal)
    {
        "medication_frequency_source_mismatch",
        "completed_action_unsupported",
        "letter_date_unsupported",
        "recipient_name_mismatch",
        "age_dob_inconsistent",
        "re_line_identity_unsupported",
        "request_action_unsupported",
        "vital_sign_interpretation_unsupported",
        "discharge_language_unsupported",
    };

    internal const string SourceConflictHoldReason = "model_answer_source_conflict";

    internal static bool IsSourceFidelityCheck(string? checkId)
        => checkId is not null && SourceFidelityChecks.Contains(checkId);

    /// <summary>
    /// The source-fidelity findings of the stored answer against the CURRENT case notes (no AI call). Empty when the
    /// answer agrees, or when it cannot be judged (no rule pack for the profession, no case notes, no text).
    /// </summary>
    private async Task<IReadOnlyList<WritingModelAnswerFindingDto>> SourceConflictsAsync(
        Guid scenarioId, string? answerText, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(answerText)) return [];
        var scenario = await db.WritingScenarios.AsNoTracking().FirstOrDefaultAsync(s => s.Id == scenarioId, ct);
        if (scenario is null || !RulebookProfessionParser.TryParse(scenario.Profession, out var profession)) return [];
        var sentences = await LoadSentencesAsync(scenarioId, ct);
        if (sentences.Count == 0) return [];
        var report = await RunGateAsync(scenario, sentences, profession, answerText, includeSemantic: false, "system:source-precedence", ct);
        return report.DeterministicFindings
            .Where(f => IsSourceFidelityCheck(
                f.RuleId.StartsWith("BUILTIN.", StringComparison.Ordinal)
                    ? f.RuleId["BUILTIN.".Length..]
                    : ruleEngine.CheckIdForRule(profession, f.RuleId)))
            .ToList();
    }

    public async Task<bool> HoldIfSourceConflictAsync(Guid scenarioId, CancellationToken ct = default)
    {
        var row = await db.WritingTaskModelAnswers.FirstOrDefaultAsync(x => x.ScenarioId == scenarioId, ct);
        if (row is null
            || row.Status != WritingAssessmentModelAnswerStatus.Ready
            || !row.IsCandidateVisible)
        {
            return false;
        }

        var conflicts = await SourceConflictsAsync(scenarioId, row.ModelAnswerText, ct);
        if (conflicts.Count == 0) return false;

        row.Status = WritingAssessmentModelAnswerStatus.HeldForReview;
        row.IsCandidateVisible = false;
        row.HoldReason = SourceConflictHoldReason;
        row.ValidatorVersion = null;
        row.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        logger.LogWarning(
            "Model answer for scenario {ScenarioId} held for admin review: it disagrees with the current case notes ({Checks}).",
            scenarioId, string.Join(", ", conflicts.Select(c => c.RuleId)));
        return true;
    }

    public async Task<WritingTaskModelAnswerDto?> RejectAsync(Guid scenarioId, string adminUserId, CancellationToken ct = default)
    {
        var row = await db.WritingTaskModelAnswers.FirstOrDefaultAsync(x => x.ScenarioId == scenarioId, ct);
        if (row is null) return null;

        row.Status = WritingAssessmentModelAnswerStatus.Rejected;
        row.IsCandidateVisible = false;
        row.HoldReason = "rejected_by_admin";
        row.ApprovedByUserId = adminUserId;
        row.ApprovedAt = clock.GetUtcNow();
        row.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);

        var scenario = await db.WritingScenarios.AsNoTracking().FirstOrDefaultAsync(s => s.Id == scenarioId, ct);
        return ToDto(row, scenario, includeReport: true);
    }

    // ---------------------------------------------------------------------
    // The full Model Answer gate (Addendum Rev8 §7, §14)
    // ---------------------------------------------------------------------

    /// <summary>Bounded replay-discriminator bumps a Completed-collision retry
    /// may use before giving up and letting the caller's own catch block hold
    /// the row. Small on purpose: this is a deliberate-retry escape hatch, not
    /// a retry loop — see the method doc comment. Matches
    /// <see cref="OetLearner.Api.Services.Ai.AiOperationReplayPolicy.MaxReplayRoundsCeiling"/>,
    /// the system's own documented hard ceiling for this exact kind of bounded
    /// discriminator walk, rather than inventing a separate number.</summary>
    private static int MaxDuplicateCompletedRetries => Tunables.WritingLeftModelAnswerDuplicateRetries.Value;

    /// <summary>Rounds of rejoining a genuinely in-flight predecessor's own
    /// bounded ~4s wait (see <see cref="AiExecutionCoordinator.ResolveExistingAsync"/>)
    /// before giving up and falling back to <see cref="IsSafeToRetryWithNewVersion"/>'s
    /// version-bump escape hatch. ~90 rounds x ~4s ≈ 6 minutes, comfortably
    /// past this feature's observed ~5-minute real generation time (13 Sep
    /// 2026 live evidence) so the SAME winner has time to actually finish.</summary>
    private static int MaxInFlightWaitRounds => Tunables.WritingLeftModelAnswerInFlightWaitRounds.Value;

    /// <summary>
    /// Root-cause fix (13 Sep 2026): <see cref="WritingTaskModelAnswer"/>
    /// generation never varied <see cref="AiGatewayRequest.ResourceVersion"/>
    /// across separate top-level <see cref="GenerateAsync"/> invocations, so
    /// once a scenario had ANY Completed AI operation for its (fully
    /// deterministic) attempt-0 content, every later admin/job regeneration
    /// attempt — however long after the first one finished — collided with
    /// that same Completed row and got refused
    /// (<see cref="OetLearner.Api.Services.Ai.AiOperationDuplicateResultUnavailableException"/>),
    /// regardless of how much real time had passed. The 12 Sep fix (holding
    /// with "model_answer_generation_duplicate_window" instead of
    /// hammer-retrying) stopped the retry storm but never let the scenario
    /// actually regenerate — it just waited out a replay window that, per
    /// live production evidence, is configured longer than the 5-minute
    /// default this service's comments assumed.
    ///
    /// <para>
    /// <b>Why this is always safe — never a double provider charge.</b> This
    /// exception is thrown only once <see cref="AiExecutionCoordinator"/> has
    /// already resolved the predecessor operation to a TERMINAL state — a
    /// genuinely in-flight/concurrent racer instead throws
    /// <see cref="OetLearner.Api.Services.Ai.AiOperationInFlightException"/>,
    /// which this method now handles with its OWN dedicated wait-and-rejoin
    /// catch (see above) precisely so it never falls into the version-bump
    /// branch below while the predecessor is still genuinely running.
    /// So by the time THIS catch runs, the predecessor's real provider call
    /// has already completed (successfully) — there is no live request left
    /// to duplicate. Retrying with a bumped <c>ResourceVersion</c> therefore
    /// always opens a genuinely NEW, intentional generation attempt, never a
    /// second charge for the SAME logical request. This mirrors exactly what
    /// <see cref="AiOperationReplayPolicy"/> already does automatically for
    /// FailedTerminal/Cancelled predecessors — Completed predecessors are the
    /// one state the coordinator deliberately does NOT auto-bump (it cannot
    /// tell "genuine too-fast retry" from "deliberate later attempt" on its
    /// own), which is exactly the distinction this admin/system caller CAN
    /// make: reaching this catch already proves there is no concurrent
    /// racer, so bumping here can only ever be the latter.
    /// </para>
    ///
    /// <para>
    /// Bounded to <see cref="MaxDuplicateCompletedRetries"/> bumps — a small,
    /// fixed escape hatch, not an open-ended loop — after which the caller's
    /// own <see cref="OetLearner.Api.Services.Ai.AiOperationDuplicateResultUnavailableException"/>
    /// catch takes over and holds the row exactly as before.
    /// </para>
    /// </summary>
    private async Task<AiGatewayResult> CompleteWithDuplicateRetryAsync(
        Guid scenarioId, AiGroundedPrompt prompt, string adminUserId, string userInput, CancellationToken ct)
    {
        int? resourceVersion = null;
        var inFlightWaitRounds = 0;
        var versionBumpRetries = 0;
        while (true)
        {
            try
            {
                return await gateway.CompleteAsync(new AiGatewayRequest
                {
                    Prompt = prompt,
                    Provider = PinnedProvider,
                    Model = PinnedModel,
                    Temperature = Tunables.WritingModelAnswerTemperature.Value,
                    MaxTokens = MaxCompletionTokens,
                    EnableExtendedThinking = true,
                    ThinkingEffort = ThinkingEffort,
                    FeatureCode = AiFeatureCodes.WritingModelAnswerPregenerate,
                    PromptTemplateId = PromptVersion,
                    UserId = adminUserId,
                    AssessmentContext = AiAssessmentContext.Practice,
                    ResourceId = scenarioId.ToString("D"),
                    ResourceType = "writing_task_model_answer",
                    ResourceVersion = resourceVersion,
                    UserInput = userInput,
                }, ct);
            }
            catch (OetLearner.Api.Services.Ai.AiOperationInFlightException ex) when (inFlightWaitRounds < MaxInFlightWaitRounds)
            {
                // Root-cause fix (13 Sep 2026 live incident): this exception means
                // the coordinator's OWN bounded ~4s wait for a genuinely in-flight
                // predecessor just expired -- it does NOT mean the predecessor is
                // orphaned (that assumption, in the version-bump branch below, was
                // wrong and caused a real-money pile-up: every ~4s a still-running
                // real generation was still mid-flight, this retried with a BUMPED
                // version, spawning a brand-new competing paid call, which then did
                // the same to itself, compounding into a swarm of colliding real
                // provider calls with no result ever landing). Retrying with the
                // SAME ResourceVersion instead rejoins that exact predecessor's
                // wait -- no new provider call. Once it reaches a terminal state
                // the coordinator serves its real result back normally (or, for a
                // safe-failure state, this same call transparently opens one new
                // attempt) -- never a duplicate charge.
                inFlightWaitRounds++;
                logger.LogInformation(ex,
                    "Model-answer generation for scenario {ScenarioId} found a still in-flight predecessor; " +
                    "rejoining its wait at replay version {ResourceVersion} ({Round}/{Max}).",
                    scenarioId, resourceVersion, inFlightWaitRounds, MaxInFlightWaitRounds);
            }
            catch (Exception ex) when (versionBumpRetries < MaxDuplicateCompletedRetries && IsSafeToRetryWithNewVersion(ex))
            {
                versionBumpRetries++;
                // Root cause of the 3-bump version proving too small (13 Sep
                // 2026, live evidence): AiOperationReplayPolicy.NextVersion's
                // small sequential sequence (2, 3, 4, ...) is exactly the
                // same low range the COORDINATOR's own internal auto-bump
                // already walks through on every call (its bounded internal
                // walk is up to 5 rounds PER ATTEMPT) -- on a scenario tested
                // hundreds of times today, those low numbers are already
                // heavily claimed, so a small sequential bump keeps landing
                // on more historical collisions instead of a genuinely free
                // slot. A wall-clock-derived version is, in practice, never
                // claimed by anything else: jump the ENTIRE remaining retry
                // budget into that essentially-collision-free range in one
                // step, and only fall back to a plain increment (belt and
                // braces) if that too somehow collides.
                resourceVersion = resourceVersion is null
                    ? unchecked((int)clock.GetUtcNow().ToUnixTimeSeconds())
                    : resourceVersion + 1;
                logger.LogInformation(ex,
                    "Model-answer generation for scenario {ScenarioId} hit a replay-version collision ({ExceptionType}); " +
                    "retrying as a new attempt at replay version {ResourceVersion} ({Retry}/{Max}).",
                    scenarioId, ex.GetType().Name, resourceVersion, versionBumpRetries, MaxDuplicateCompletedRetries);
            }
        }
    }

    /// <summary>
    /// The exceptions <see cref="CompleteWithDuplicateRetryAsync"/> may
    /// safely retry past with a freshly-chosen <c>ResourceVersion</c> --
    /// never a duplicate-charge risk in any of them, because each is only
    /// ever thrown once the coordinator has already resolved (or given up
    /// waiting bounded-ly on) the blocking row, meaning there is no live
    /// request left for a retry to duplicate:
    /// <list type="bullet">
    /// <item><see cref="OetLearner.Api.Services.Ai.AiOperationDuplicateResultUnavailableException"/>
    /// for every state EXCEPT <see cref="OetLearner.Api.Domain.AiOperationState.Indeterminate"/>
    /// (live evidence, 13 Sep 2026: the coordinator's OWN bounded internal
    /// replay walk — up to 5 rounds per attempt, see
    /// <see cref="AiExecutionCoordinator"/> — can exhaust and report a row as
    /// "duplicate" purely because it ran out of rounds, even when that exact
    /// row's own <see cref="AiOperationReplayPolicy.Decide"/> verdict would
    /// have been CreateNewAttempt in isolation — observed live for a
    /// FailedTerminal predecessor, which per policy is always
    /// auto-CreateNewAttempt-eligible. So the reported State here is not
    /// reliable evidence of WHY the coordinator gave up, only that it did —
    /// and by construction that already proves no concurrent racer exists.
    /// The one state that is never safe is Indeterminate: an outcome that
    /// may already have been billed, which <see cref="AiOperationReplayPolicy"/>
    /// itself deliberately never auto-replays under any circumstance, so
    /// this caller must not either.</item>
    /// <item><see cref="OetLearner.Api.Services.Ai.AiOperationConflictException"/> —
    /// a DIFFERENT payload owns this exact slot; trying another version
    /// number is just "find an unclaimed slot", not a replay of any
    /// request.</item>
    /// <item><see cref="OetLearner.Api.Services.Ai.AiOperationInFlightException"/> —
    /// reaches this generic branch ONLY as a last resort, after
    /// <see cref="MaxInFlightWaitRounds"/> rounds of the dedicated wait-and-rejoin
    /// catch above already failed to see the predecessor resolve (~6 minutes
    /// real time). Live evidence (13 Sep 2026) proved the predecessor is
    /// usually still a genuine, actively-running racer, not an orphan — so
    /// this branch only fires for the rare case that really did stay stuck
    /// that long, at which point trying one fresh slot is a reasonable last
    /// resort rather than holding forever.</item>
    /// </list>
    /// </summary>
    private static bool IsSafeToRetryWithNewVersion(Exception ex) => ex switch
    {
        OetLearner.Api.Services.Ai.AiOperationDuplicateResultUnavailableException dupEx =>
            dupEx.State != OetLearner.Api.Domain.AiOperationState.Indeterminate,
        OetLearner.Api.Services.Ai.AiOperationConflictException => true,
        OetLearner.Api.Services.Ai.AiOperationInFlightException => true,
        _ => false,
    };

    // P0 fix (12 Sep 2026): WritingRuleEngine.Lint() itself is now
    // exception-safe (RunDetectorSafely), but the live 224-answer
    // regeneration batch kept failing "model_answer_generation_failed"
    // afterward too - a direct, patient re-test of a task that hit that
    // path reproduced it identically post-fix. The remaining unguarded
    // surface is everything else in the gate that runs against a freshly
    // AI-generated draft none of the hand-written fixtures resemble:
    // WritingModelAnswerWordCounter, WritingModelAnswerGroundingValidator,
    // ExtractPatientAge and WritingCaseNotesMarkerExtractor. Wrap the whole
    // gate, not just Lint(), so any of them failing produces one clear hold
    // reason instead of an opaque, budget-burning "generation_failed" that
    // silently discards every AI call already paid for in this attempt.
    private async Task<WritingModelAnswerValidationReport> RunGateAsync(
        WritingScenario scenario,
        IReadOnlyList<WritingScenarioStructuredSentence> sentences,
        ExamProfession profession,
        string letterText,
        bool includeSemantic,
        string adminUserId,
        CancellationToken ct)
    {
        try
        {
            return await RunGateAsyncCore(scenario, sentences, profession, letterText, includeSemantic, adminUserId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Model-answer validation gate threw for scenario {ScenarioId}", scenario.Id);
            return FailedReport(scenario.Id, "model_answer_internal_validation_error");
        }
    }

    private async Task<WritingModelAnswerValidationReport> RunGateAsyncCore(
        WritingScenario scenario,
        IReadOnlyList<WritingScenarioStructuredSentence> sentences,
        ExamProfession profession,
        string letterText,
        bool includeSemantic,
        string adminUserId,
        CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var words = WritingModelAnswerWordCounter.CountBodyWords(letterText);
        var wordCountOk = words is >= 180 and <= 200;
        var facts = sentences.Select(s => s.SentenceText).ToArray();
        // The Writing Task is source too: a closure can state the very request the task makes, and no case-note line ever will.
        var grounding = WritingModelAnswerGroundingValidator.Validate(letterText, [.. facts, scenario.TaskPromptMarkdown ?? string.Empty]);
        var caseNotesAll = string.Join("\n", facts);

        var patientAge = WritingScenarioSourceExceptions.PatientAge(scenario.Id, caseNotesAll);
        // Owner Clarifications Addendum (14 Sep 2026): the gate validates
        // against the SOURCE, not only the letter — the canonical case notes
        // prove the letter date (letter_date_unsupported) and the exact task
        // proves the recipient spelling (recipient_name_mismatch).
        var lint = WritingRuleEngine.ModelAnswerBlockingFindings(ruleEngine.Lint(new WritingLintInput(
            LetterText: letterText,
            LetterType: scenario.LetterType,
            PatientAge: patientAge,
            PatientIsMinor: patientAge is < 18,
            CaseNotesMarkers: WritingCaseNotesMarkerExtractor.Derive(caseNotesAll),
            CaseNotesText: caseNotesAll,
            TaskText: scenario.TaskPromptMarkdown,
            // Senior Assessor Release Audit (16 Sep 2026): the generator is
            // told to date the letter on scenario.TodayDate, so the gate
            // enforces the same date (letter_date_unsupported, G6a).
            TodayDate: WritingScenarioSourceExceptions.TodayDate(scenario.Id, scenario.TodayDate),
            Profession: profession,
            IsModelAnswer: true,
            // Owner decision (19 Sep 2026): with no day-level date in the source the letter date is
            // omitted (or "Month YYYY" when only a month is given), never invented.
            DateAnchor: WritingScenarioSourceExceptions.DateAnchor(scenario.Id, scenario.TodayDate, caseNotesAll, scenario.TaskPromptMarkdown),
            PatientAgeContradicted: WritingScenarioSourceExceptions.PatientAgeContradicted(scenario.Id))));
        var findings = lint.Select(f => new WritingModelAnswerFindingDto(
            f.RuleId, f.Severity.ToString().ToLowerInvariant(), f.Message, f.Quote, f.FixSuggestion)).ToList();

        var rulePackHash = ruleEngine.RulePackFingerprint(profession);
        var rulebookVersion = ruleEngine.RulebookVersion(profession);
        // WA-08 (owner decision, 13 Dec 2026): body length no longer takes part in the gate.
        var deterministicOk = grounding.IsGrounded && findings.Count == 0;

        WritingModelAnswerSemanticResult? semantic = null;
        if (includeSemantic && deterministicOk)
        {
            var caseNotesForReview = BuildCaseNotesText(sentences.Select(s => (s.SentenceText, s.RelevanceLabel)));
            if (JevWritingModelReview.Enabled(typeSafeOptions?.Value))
            {
                // The Jev review REPLACES the paid validator for this gate; the two never both run.
                semantic = await RunJevReviewAsync(
                    scenario, profession, caseNotesForReview, letterText, adminUserId, ct);
            }
            else if (semanticValidator is not null)
            {
                semantic = await semanticValidator.ValidateAsync(new WritingModelAnswerSemanticRequest(
                    scenario.Id,
                    profession,
                    scenario.LetterType,
                    scenario.TaskPromptMarkdown ?? string.Empty,
                    caseNotesForReview,
                    letterText,
                    rulePackHash,
                    adminUserId), ct);
            }
        }

        // WA-08 (owner decision, 13 Dec 2026): the count is reported (BodyWordCount, WordCountOk), never a hold.
        string? hold = !grounding.IsGrounded ? "model_answer_unmapped_sentence"
            : findings.Count > 0 ? "model_answer_rule_violations"
            : semantic is { Unavailable: true } ? "model_answer_semantic_validator_unavailable"
            : semantic is { Passed: false } ? "model_answer_semantic_violations"
            : null;

        return new WritingModelAnswerValidationReport(
            scenario.Id,
            hold is null,
            hold,
            words,
            wordCountOk,
            grounding.UnmappedSentences,
            findings,
            semantic is not null,
            semantic?.Passed,
            semantic?.Violations ?? [],
            semantic?.Error,
            WritingRuleEngine.ValidatorVersion,
            rulePackHash,
            rulebookVersion,
            WritingRev8HouseStyle.Version,
            now,
            WritingReaderKnowledge.Review(scenario.TaskPromptMarkdown, facts, letterText, scenario.LetterType),
            WritingModelAnswerEditorialCheck.Review(scenario.TaskPromptMarkdown, facts, letterText, scenario.LetterType));
    }

    /// <summary>
    /// The auditable diff the owner's handover asks for: both texts of every change to a stored answer, so one letter can be rolled
    /// back on its own. Nothing is written when the text is unchanged.
    /// </summary>
    private void AddTextChangeAudit(WritingTaskModelAnswer row, string newText, string adminUserId, string source, DateTimeOffset now)
    {
        if (string.Equals(row.ModelAnswerText, newText, StringComparison.Ordinal)) return;
        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"aud-{Guid.NewGuid():N}",
            OccurredAt = now,
            ActorId = adminUserId,
            ActorName = adminUserId,
            Action = "writing.model_answer.text_changed",
            ResourceType = "WritingTaskModelAnswer",
            ResourceId = row.ScenarioId.ToString("D"),
            Details = JsonSerializer.Serialize(new
            {
                source,
                beforeSha256 = WritingModelAnswerSignOffs.Sha256(row.ModelAnswerText),
                afterSha256 = WritingModelAnswerSignOffs.Sha256(newText),
                before = row.ModelAnswerText,
                after = newText,
            }),
        });
    }

    /// <summary>
    /// Jev semantic layer for the Model Answer gate. A violation becomes a normal semantic violation with a
    /// STATIC checklist message (Jev returns no text and never touches the letter). Semantic validation was
    /// requested, so Jev unavailable is an Unavailable semantic result with the reason in SemanticError: the
    /// gate holds the letter (model_answer_semantic_validator_unavailable, transient) exactly like an
    /// unavailable paid validator. It is never a pass and never falls back to the paid validator.
    /// </summary>
    private async Task<WritingModelAnswerSemanticResult> RunJevReviewAsync(
        WritingScenario scenario,
        ExamProfession profession,
        string caseNotes,
        string letterText,
        string adminUserId,
        CancellationToken ct)
    {
        var review = judgments is null
            ? null
            : await JevWritingModelReview.ReviewAsync(
                judgments,
                typeSafeOptions!.Value,
                profession.ToString(),
                WritingLetterTypeTaxonomy.ToLegacyLetterType(scenario.LetterType),
                scenario.TaskPromptMarkdown ?? string.Empty,
                caseNotes,
                letterText,
                adminUserId,
                scenario.Id.ToString("D"),
                ct,
                logger: logger);

        if (review is not { Available: true } available)
        {
            var reason = "jev_review_unavailable:" + (judgments is null ? "jev_not_configured" : review?.Reason ?? "jev_unavailable");
            logger.LogWarning("Jev Model Answer review unavailable for scenario {ScenarioId}: {Reason}", scenario.Id, reason);
            return new WritingModelAnswerSemanticResult(false, true, [], null, null, reason);
        }

        var violations = available.Findings
            .Select(f => new WritingModelAnswerSemanticViolation(f.RuleId, string.Empty, f.Message))
            .ToList();
        return new WritingModelAnswerSemanticResult(violations.Count == 0, false, violations, available.Model, null, null);
    }

    private static WritingModelAnswerValidationReport FailedReport(Guid scenarioId, string holdReason)
        => new(scenarioId, false, holdReason, 0, false, [], [], false, null, [], null,
            WritingRuleEngine.ValidatorVersion, string.Empty, null, WritingRev8HouseStyle.Version, DateTimeOffset.UtcNow);

    private void StoreVerified(
        WritingTaskModelAnswer row,
        string letter,
        WritingModelAnswerValidationReport report,
        DateTimeOffset now,
        string? modelUsed,
        string? rulebookVersion,
        string promptVersion,
        int repairCount)
    {
        row.Status = WritingAssessmentModelAnswerStatus.Ready;
        row.IsCandidateVisible = false; // still needs an explicit admin approve
        row.ModelAnswerText = letter;
        row.HoldReason = null;
        row.RulebookVersion = Truncate(rulebookVersion, 32);
        row.PromptVersion = promptVersion;
        row.ModelUsed = Truncate(modelUsed, 128);
        row.GeneratedAt = now;
        row.ApprovedByUserId = null;
        row.ApprovedAt = null;
        row.ValidatorVersion = WritingRuleEngine.ValidatorVersion;
        row.RulePackHash = report.RulePackHash;
        row.ValidatedAt = now;
        row.ValidationReportJson = SerializeReport(report, null);
        row.RepairCount = repairCount;
        row.BodyWordCount = report.BodyWordCount;
    }

    private static string? Truncate(string? value, int max)
        => value is null ? null : value.Length <= max ? value : value[..max];

    private static string SerializeReport(WritingModelAnswerValidationReport report, string? lastDraft)
        => JsonSerializer.Serialize(new { report, lastDraft }, ReportJson);

    private static string? LastDraftFromValidationReport(string? validationReportJson)
    {
        if (string.IsNullOrWhiteSpace(validationReportJson)) return null;
        try
        {
            using var document = JsonDocument.Parse(validationReportJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!string.Equals(property.Name, "lastDraft", StringComparison.OrdinalIgnoreCase)
                    || property.Value.ValueKind != JsonValueKind.String)
                    continue;
                var draft = property.Value.GetString();
                return string.IsNullOrWhiteSpace(draft) ? null : draft;
            }
        }
        catch (JsonException)
        {
            return null;
        }
        return null;
    }

    /// <summary>
    /// Stored text is normalised to LF line endings with the outer whitespace
    /// trimmed — interior blank lines (the owner's mandatory spacing) are
    /// preserved exactly.
    /// </summary>
    internal static string NormaliseLetterText(string text)
        => (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Trim();

    private async Task<List<WritingScenarioStructuredSentence>> LoadSentencesAsync(Guid scenarioId, CancellationToken ct)
        => await db.WritingScenarioStructuredSentences.AsNoTracking()
            .Where(s => s.ScenarioId == scenarioId)
            .OrderBy(s => s.Ordinal)
            .ToListAsync(ct);

    internal static string DesignationFor(ExamProfession profession) => profession switch
    {
        ExamProfession.Medicine => "Doctor",
        ExamProfession.Nursing => "Nurse",
        ExamProfession.Pharmacy => "Pharmacist",
        ExamProfession.Physiotherapy => "Physiotherapist",
        ExamProfession.Dentistry => "Dentist",
        ExamProfession.Dietetics => "Dietitian",
        ExamProfession.OccupationalTherapy => "Occupational Therapist",
        ExamProfession.Optometry => "Optometrist",
        ExamProfession.Podiatry => "Podiatrist",
        ExamProfession.Radiography => "Radiographer",
        ExamProfession.SpeechPathology => "Speech Pathologist",
        ExamProfession.Veterinary => "Veterinarian",
        _ => "the writer's professional designation",
    };

    private static string BuildGenerationInput(WritingScenario scenario, ExamProfession profession, string taskSnapshot, string caseNotesText)
        => $$"""
            Produce the ONE reusable OET Writing MODEL ANSWER for this task. It is shown to every candidate who
            completes this exact task, so it must be a faithful, high-quality exemplar grounded ONLY in the case
            notes below, and it must comply with EVERY owner rule below with zero exceptions.
            Return ONE JSON object only (no prose before or after it):
            {"modelAnswerText":"...","whyThisWorks":["..."],"groundedFactReferences":["..."]}
            In modelAnswerText use \n for a line break and \n\n for a blank line.

            Profession: {{profession}}
            Letter type: {{WritingLetterTypeTaxonomy.ToLegacyLetterType(scenario.LetterType)}}
            Writer role: {{scenario.WriterRole ?? "(see task)"}}
            Date to use for the letter: {{scenario.TodayDate ?? "(see task)"}}
            Recipient (admin-confirmed, if any): {{scenario.RecipientRawText ?? "(see task)"}}
            Sign off after the closing phrase with exactly: {{DesignationFor(profession)}} (unless the task gives the writer's exact name).

            {{WritingRev8HouseStyle.ModelAnswerCanonicalRules}}

            {{WritingReaderKnowledge.PromptSection(WritingReaderKnowledge.Classify(taskSnapshot, caseNotesText, scenario.LetterType))}}

            Writing task:
            ---
            {{taskSnapshot}}
            ---
            Case notes (relevant and maybe-relevant sentences, in order):
            ---
            {{caseNotesText}}
            ---
            """;

    private static string BuildRepairInput(
        WritingScenario scenario,
        ExamProfession profession,
        string taskSnapshot,
        string caseNotesText,
        string previousDraft,
        WritingModelAnswerValidationReport report)
    {
        var sb = new StringBuilder();
        // WA-08: the body count is information for the reviewer, never a repair instruction.
        foreach (var s in report.UnmappedSentences)
            sb.AppendLine($"- Sentence not traceable to the case notes (rewrite it from case-note facts only or remove it): \"{s}\"");
        foreach (var f in report.DeterministicFindings)
        {
            var at = string.IsNullOrWhiteSpace(f.Quote) ? string.Empty : $" (at: \"{f.Quote}\")";
            sb.AppendLine($"- [{f.RuleId}] {f.Message}{at}");
        }
        foreach (var v in report.SemanticViolations)
        {
            var at = string.IsNullOrWhiteSpace(v.Quote) ? string.Empty : $" (at: \"{v.Quote}\")";
            sb.AppendLine($"- [{v.RuleId}] {v.Message}{at}");
        }
        return $$"""
            Your previous draft of this OET Writing Model Answer FAILED validation. Repair ONLY the violations
            listed below; keep every other sentence, fact, paragraph and the layout unchanged. Then re-check the
            WHOLE letter against every owner rule before answering. Return ONE JSON object only:
            {"modelAnswerText":"...","whyThisWorks":["..."],"groundedFactReferences":["..."]}

            Violations to repair:
            {{sb}}
            Previous draft:
            ---
            {{previousDraft}}
            ---

            {{BuildGenerationInput(scenario, profession, taskSnapshot, caseNotesText)}}
            """;
    }

    private WritingTaskModelAnswerDto Hold(WritingTaskModelAnswer row, string reason)
    {
        row.Status = WritingAssessmentModelAnswerStatus.HeldForReview;
        row.IsCandidateVisible = false;
        row.HoldReason = reason;
        row.ValidatorVersion = null;
        row.UpdatedAt = clock.GetUtcNow();
        db.SaveChanges();
        return ToDto(row, null, includeReport: true);
    }

    private static WritingTaskModelAnswerDto ToDto(WritingTaskModelAnswer row, WritingScenario? scenario, bool includeReport)
    {
        var refs = ParseFactReferences(row.GroundedFactReferencesJson);
        var verifiedCurrent = string.Equals(row.ValidatorVersion, WritingRuleEngine.ValidatorVersion, StringComparison.Ordinal);
        var verification = row.Status switch
        {
            WritingAssessmentModelAnswerStatus.Ready when verifiedCurrent && row.IsCandidateVisible => "verified_published",
            WritingAssessmentModelAnswerStatus.Ready when verifiedCurrent => "verified_awaiting_approval",
            WritingAssessmentModelAnswerStatus.Ready => "unverified_current_rules",
            WritingAssessmentModelAnswerStatus.Rejected => "rejected",
            _ => "held",
        };
        JsonElement? report = null;
        if (includeReport && !string.IsNullOrWhiteSpace(row.ValidationReportJson) && row.ValidationReportJson != "{}")
        {
            try { report = JsonDocument.Parse(row.ValidationReportJson).RootElement.Clone(); }
            catch (JsonException) { report = null; }
        }
        return new WritingTaskModelAnswerDto(
            row.ScenarioId,
            row.Status.ToString(),
            row.IsCandidateVisible,
            row.ModelAnswerText,
            refs,
            row.HoldReason,
            row.RulebookVersion,
            row.ModelUsed,
            row.GeneratedAt,
            row.ApprovedByUserId,
            row.ApprovedAt,
            IsStale: row.Status == WritingAssessmentModelAnswerStatus.Ready && !verifiedCurrent,
            Title: scenario?.Title,
            Profession: scenario?.Profession,
            LetterType: scenario?.LetterType,
            ValidatorVersion: row.ValidatorVersion,
            RulePackHash: row.RulePackHash,
            ValidatedAt: row.ValidatedAt,
            RepairCount: row.RepairCount,
            BodyWordCount: row.BodyWordCount,
            VerificationStatus: verification,
            ValidationReport: report,
            PromptVersion: row.PromptVersion);
    }

    private static IReadOnlyList<string> ParseFactReferences(string json)
    {
        try { return JsonSerializer.Deserialize<List<string>>(json) ?? []; }
        catch (JsonException) { return []; }
    }

    private static string ComputeHash(string value)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value ?? string.Empty))).ToLowerInvariant();

    /// <summary>
    /// Canonical case-note rendering shared by generation and staleness
    /// checks: only <c>relevant</c>/<c>maybe</c> sentences, in order.
    /// </summary>
    internal static string BuildCaseNotesText(IEnumerable<(string Text, string Relevance)> sentences)
        => string.Join("\n", sentences
            .Where(s => s.Relevance is "relevant" or "maybe")
            .Select(s => $"- {s.Text}"));

    /// <summary>
    /// Hash of the exact source content a Model Answer was (or would be)
    /// generated from. Regeneration is justified only when this drifts (or
    /// the validator version changes) — never during normal candidate
    /// submissions.
    /// </summary>
    internal static string ComputeSourceContentHash(
        string taskSnapshot,
        IEnumerable<(string Text, string Relevance)> sentences)
        => ComputeHash($"{taskSnapshot ?? string.Empty}\n---\n{BuildCaseNotesText(sentences)}");

    internal static string ComputeSourceContentHash(string taskSnapshot, string caseNotesText)
        => ComputeHash($"{taskSnapshot ?? string.Empty}\n---\n{caseNotesText ?? string.Empty}");

    private static Draft? Parse(string? completion)
    {
        if (string.IsNullOrWhiteSpace(completion)) return null;
        var start = completion.IndexOf('{');
        var end = completion.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        try
        {
            var draft = JsonSerializer.Deserialize<Draft>(completion[start..(end + 1)], new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
            });
            // Tolerate the grounded system prompt's generic GenerateContent
            // envelope {"content": "..."} (either the letter itself or a
            // nested JSON string carrying modelAnswerText).
            if (draft is { ModelAnswerText: null, Content: { Length: > 0 } content })
            {
                var nested = content.TrimStart().StartsWith('{') ? Parse(content) : null;
                return nested ?? draft with { ModelAnswerText = content };
            }
            return draft;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record Draft(
        string? ModelAnswerText,
        IReadOnlyList<string>? WhyThisWorks,
        IReadOnlyList<string>? GroundedFactReferences,
        string? Content = null);
}

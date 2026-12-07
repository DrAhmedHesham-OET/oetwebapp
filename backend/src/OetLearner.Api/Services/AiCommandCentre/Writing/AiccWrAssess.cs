using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiCommandCentre.Library;
using OetLearner.Api.Services.TunableConfig;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

public static class AiccWrAssess
{
    public const string DocKind = "wr_letter_assessment";
    public const string Queued = "queued";
    public const string Running = "running";
    public const string Completed = "completed";
    public const string Failed = "failed";

    /// <summary>The value of a profession or letter type that the platform should work out from the text.</summary>
    public const string Auto = "auto";

    public static bool IsAuto(string? value) => string.IsNullOrWhiteSpace(value) || string.Equals(value.Trim(), Auto, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Where the letter text came from (uploaded photos, a PDF ...), kept so the report can print the OCR text beside the corrected text.</summary>
public sealed record AiccWrAssessSource(IReadOnlyList<string>? Files, int Pages, string? OcrText, bool OcrEdited);

/// <summary>What is kept about one page that was read for a letter: never the page itself, only its number, the hash and size of the uploaded file, which reader
/// answered, how the read ended, and whether the administrator changed the text afterwards.</summary>
public sealed record AiccWrAssessPageMeta(
    int Page, string? FileName, string? Sha256, long Bytes, string? Source, string? Reason, int Words, int UncertainCount, decimal CostUsd, bool Edited);

/// <summary>What an administrator types, pastes or uploads for one letter test. Profession and letter type may be <c>auto</c>. Without case notes the test is a
/// letter-only assessment. The fields after <c>Source</c> were added on 2 Dec 2026 and are absent on older stored tests.</summary>
public sealed record AiccWrAssessInput(
    string Profession, string LetterType, string TaskText, string CaseNotes, string LetterText, string? TodayDate, string? Label, AiccWrAssessSource? Source = null,
    // The letter text came from a page read, and the administrator ticked "I have checked the transcript against the pages".
    bool Transcribed = false, bool TranscriptConfirmed = false, IReadOnlyList<AiccWrAssessPageMeta>? PageReads = null,
    // The assessment draft the page reads belong to (made in the browser): the correlation id of their ledger rows and of this run's.
    string? DraftId = null,
    // A platform Writing task whose stored task and case notes are used instead of pasted ones. Its Model Answer is never loaded.
    string? LinkedTaskId = null, string? LinkedTaskTitle = null, string? LinkedTaskCode = null, string? WriterRole = null,
    // The administrator answered "This will cost about $X. Continue?" (asked only above the confirmation limit).
    bool ConfirmSpend = false);

/// <summary>What one test was estimated to cost before the click, and what it cost. <c>ActualUsd</c> is null when the cost could not be tied to the run.</summary>
public sealed record AiccWrAssessCost(
    decimal EstimateUsd, string? EstimateBasis = null, decimal? ActualUsd = null, string? ActualBasis = null, decimal PageReadsUsd = 0m,
    IReadOnlyList<string>? LedgerEntryIds = null);

/// <summary>One provider on the route a full assessment ran on, in the saved order (7 Dec 2026): what the funding gate read for it when the run started and what it did.
/// <c>Model</c> is set only for the provider that served the step. Absent on a test stored before 7 Dec 2026.</summary>
public sealed record AiccWrAssessRouteRow(string Step, int Order, string Provider, string Funding, string Outcome, string? Model = null);

public sealed record AiccWrAssessEstimate(decimal Usd, string Basis, int Samples);

/// <summary>The cost an administrator is shown before each paid click of the letter test, and the rules the page needs to apply them. <c>Professions</c> is the
/// list the page offers (<c>aicc.wr.assess_professions</c>).</summary>
public sealed record AiccWrAssessEstimates(
    AiccWrAssessEstimate ReadPage, AiccWrAssessEstimate LetterOnly, AiccWrAssessEstimate Full, bool SecondReaderAsksFirst, decimal ConfirmAboveUsd, int MinWords,
    IReadOnlyList<string>? Professions = null);

/// <summary>One platform Writing task offered by the "Use a platform task" lookup. It carries no task text, no case notes and no Model Answer.</summary>
public sealed record AiccWrAssessTask(string Id, string? Code, string Title, string Profession, string LetterType, string Status);

public sealed record AiccWrAssessRow(string Id, string Status, string Mode, string? Label, string Profession, string LetterType, int? Score, string? Grade, string? Error, DateTimeOffset CreatedAt);

public sealed record AiccWrAssessView(
    string Id, string Status, string Mode, string? Label, AiccWrAssessInput Input, WritingLetterAssessmentResult? Result, AiccWrLetterOnlyResult? LetterOnly,
    AiccWrDetection? Detection, string? Error, string CreatedBy, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, AiccWrAssessCost? Cost = null,
    IReadOnlyList<AiccWrAssessRouteRow>? Route = null);

public sealed record AiccWrAssessFile(byte[] Bytes, string ContentType, string FileName);

public interface IAiccWrAssessService
{
    Task<AiccWrAssessRow> StartAsync(AiccWrAssessInput input, AiccActor actor, CancellationToken ct);
    Task<AiccWrAssessView> GetAsync(string id, CancellationToken ct);
    Task<IReadOnlyList<AiccWrAssessRow>> ListAsync(int take, CancellationToken ct);
    Task DeleteAsync(string id, AiccActor actor, CancellationToken ct);
    Task<AiccWrAssessFile> ReportAsync(string id, string format, CancellationToken ct);

    /// <summary>The letter type and profession the platform would choose for this text. Pure and free: nothing is stored and no model is called.</summary>
    AiccWrDetection Detect(string? taskText, string? caseNotes, string? letterText);

    /// <summary>The estimated cost of one page read, one letter-only assessment and one full assessment, shown before each paid click. Reads the ledger only.</summary>
    Task<AiccWrAssessEstimates> EstimatesAsync(CancellationToken ct);

    /// <summary>Up to ten platform Writing tasks matching an id, a task code or part of a title. Reads only; the Model Answer is never loaded.</summary>
    Task<IReadOnlyList<AiccWrAssessTask>> FindTasksAsync(string? query, CancellationToken ct);
}

/// <summary>
/// The admin letter test: queue it, read it, download its report. A test with case notes is a full assessment: it runs in the ai-worker (<see cref="AiccWrAssessWorker"/>)
/// through <see cref="IWritingSubmissionEvaluationPipeline.AssessLetterAsync"/>, the platform's own grader, so a grading run of several minutes never sits inside a web
/// request. A test without case notes is a letter-only assessment (<see cref="IAiccWrLetterOnlyAssessor"/>): language, organisation and genre are judged, Content is marked
/// unavailable and there is no overall score. Everything is stored as one <see cref="AiccDocument"/>; no candidate table is read or written.
/// </summary>
public sealed class AiccWrAssessService(
    LearnerDbContext db, IAiccTransaction tx, IAiccAuditService audit, IWritingAssessmentPreflightService preflight, IAiccWrLetterOnlyAssessor letterOnly,
    IAiccSpendGuard guard, IAiccModelCaller caller, IAiccWrFullRouteResolver fullRoute, ILogger<AiccWrAssessService> logger) : IAiccWrAssessService
{
    public const string ModeFull = AiccWrLetterTypeDetector.ModeFull;
    public const string ModeLetterOnly = AiccWrLetterTypeDetector.ModeLetterOnly;

    /// <summary>The ledger kind and operation of one full assessment (one row per run).</summary>
    public const string LedgerKindFull = "assessment_full";

    /// <summary>A full assessment runs on the platform's own saved grading order, so its ledger row names that order and not one provider.</summary>
    public const string FullProviderLabel = "writing-grading-order";

    // The brief's "last 20 ledger entries of the same operation".
    private const int HistoryRows = 20;

    private static string Clean(string? value, int max)
    {
        var text = (value ?? string.Empty).Trim();
        return text.Length > max ? text[..max] : text;
    }

    public AiccWrDetection Detect(string? taskText, string? caseNotes, string? letterText)
    {
        // Each field is clipped to the largest letter test, so a huge pasted text cannot make this free check slow.
        var max = Tunables.AiccWrAssessMaxInputChars.Value;
        string? Cut(string? value) => value is not null && value.Length > max ? value[..max] : value;
        return AiccWrLetterTypeDetector.Detect(Cut(taskText), Cut(caseNotes), Cut(letterText), Tunables.AiccWrAssessProfessions.Value);
    }

    public async Task<AiccWrAssessEstimates> EstimatesAsync(CancellationToken ct)
    {
        // A read the provider answered (kept words or not) is a paid read; a call that never answered is not history.
        var reads = await db.AiccLedgerEntries.AsNoTracking()
            .Where(l => l.Kind == "ocr" && l.Status != "error" && l.DetailJson != null && l.DetailJson.Contains("\"operation\":\"" + AiccWrLetterReader.LedgerOperation + "\""))
            .OrderByDescending(l => l.CreatedAt).Take(HistoryRows).Select(l => l.ActualChargeUsd ?? l.EstimatedCostUsd).ToListAsync(ct);
        var letterOnlyCalls = await db.AiccLedgerEntries.AsNoTracking()
            .Where(l => l.Kind == AiccPurposes.Review && l.Status == "ok" && l.DetailJson != null
                && l.DetailJson.Contains("\"operation\":\"" + AiccWrLetterOnlyAssessor.LedgerOperation + "\""))
            .OrderByDescending(l => l.CreatedAt).Take(HistoryRows).Select(l => l.ActualChargeUsd ?? l.EstimatedCostUsd).ToListAsync(ct);
        // A full assessment's own estimate is not history: only runs whose AI usage cost was found count.
        var fullRuns = await db.AiccLedgerEntries.AsNoTracking()
            .Where(l => l.Kind == LedgerKindFull && l.Status == "ok" && l.ActualChargeUsd != null)
            .OrderByDescending(l => l.CreatedAt).Take(HistoryRows).Select(l => l.ActualChargeUsd ?? 0m).ToListAsync(ct);

        return new AiccWrAssessEstimates(
            Estimate(reads, Tunables.AiccWrReadPageEstimateUsd.Value, "page reads"),
            Estimate(letterOnlyCalls, Tunables.AiccWrAssessLetterOnlyEstimateUsd.Value, "letter-only assessment calls"),
            Estimate(fullRuns, Tunables.AiccWrAssessFullEstimateUsd.Value, "full assessments"),
            Tunables.AiccWrReadFallbackRequiresConfirm.Value,
            (decimal)Tunables.AiccSpendConfirmAboveUsd.Value,
            Tunables.AiccWrAssessMinWords.Value,
            Tunables.AiccWrAssessProfessions.Value);
    }

    private static AiccWrAssessEstimate Estimate(IReadOnlyList<decimal> history, double setting, string what)
        => history.Count > 0
            ? new AiccWrAssessEstimate(Math.Round(history.Average(), 4), "the average of the last " + history.Count.ToString(CultureInfo.InvariantCulture) + " " + what + " in the ledger", history.Count)
            : new AiccWrAssessEstimate((decimal)setting, "a setting, used until the ledger holds " + what, 0);

    public async Task<IReadOnlyList<AiccWrAssessTask>> FindTasksAsync(string? query, CancellationToken ct)
    {
        var q = Clean(query, 120);
        if (q.Length == 0) return [];
        var tasks = db.WritingScenarios.AsNoTracking();
        if (Guid.TryParse(q, out var id))
        {
            tasks = tasks.Where(s => s.Id == id);
        }
        else
        {
            var lower = q.ToLowerInvariant();
            tasks = tasks.Where(s => (s.InternalCode != null && s.InternalCode.ToLower().Contains(lower)) || s.Title.ToLower().Contains(lower));
        }

        // Only the fields the list shows are read: the task text, the case notes and the Model Answer stay where they are.
        var rows = await tasks.OrderBy(s => s.Title).Take(10)
            .Select(s => new { s.Id, s.InternalCode, s.Title, s.Profession, s.LetterType, s.Status }).ToListAsync(ct);
        return rows.Select(s => new AiccWrAssessTask(s.Id.ToString("N"), s.InternalCode, s.Title ?? string.Empty, s.Profession ?? string.Empty, s.LetterType ?? string.Empty, s.Status ?? string.Empty)).ToList();
    }

    private sealed record LinkedTask(AiccWrAssessTask Task, string TaskText, string CaseNotes, string? WriterRole, string? TodayDate);

    /// <summary>The stored task and case notes of one platform Writing task, read as the grader reads them (a leaked sample letter is never part of the notes).
    /// The Model Answer is not read.</summary>
    private async Task<LinkedTask> LoadLinkedTaskAsync(string rawId, CancellationToken ct)
    {
        if (!Guid.TryParse(rawId.Trim(), out var taskId))
            throw ApiException.Validation("writing_assess_task_invalid", "That platform task id is not valid. Search for the task and choose it from the list.");
        var s = await db.WritingScenarios.AsNoTracking().Where(x => x.Id == taskId)
                    .Select(x => new { x.Id, x.InternalCode, x.Title, x.Profession, x.LetterType, x.Status, x.TaskPromptMarkdown, x.WriterRole, x.TodayDate })
                    .FirstOrDefaultAsync(ct)
                ?? throw ApiException.NotFound("writing_assess_task_not_found", "That platform Writing task does not exist.");
        var facts = await db.WritingScenarioStructuredSentences.AsNoTracking().Where(x => x.ScenarioId == taskId).OrderBy(x => x.Ordinal).ToListAsync(ct);
        var notes = WritingAssessmentPreflightService.JoinCaseNotes(facts);
        var task = (s.TaskPromptMarkdown ?? string.Empty).Trim();
        if (task.Length == 0 || notes.Length == 0)
            throw ApiException.Conflict("writing_assess_task_incomplete",
                "That platform task has no stored " + (task.Length == 0 ? "writing task" : "case notes") + ", so a letter cannot be assessed against it. Paste the task and the case notes instead.");
        return new LinkedTask(
            new AiccWrAssessTask(s.Id.ToString("N"), s.InternalCode, s.Title ?? string.Empty, s.Profession ?? string.Empty, s.LetterType ?? string.Empty, s.Status ?? string.Empty),
            task, notes, string.IsNullOrWhiteSpace(s.WriterRole) ? null : s.WriterRole.Trim(), string.IsNullOrWhiteSpace(s.TodayDate) ? null : s.TodayDate.Trim());
    }

    public async Task<AiccWrAssessRow> StartAsync(AiccWrAssessInput input, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Assessing a letter needs the Content Editor role.");
        var letter = (input.LetterText ?? string.Empty).Trim();
        var task = (input.TaskText ?? string.Empty).Trim();
        var notes = (input.CaseNotes ?? string.Empty).Trim();
        if (letter.Length == 0) throw ApiException.Validation("writing_assess_letter_required", "Paste or upload the candidate's letter.");

        // A linked platform task supplies the task and the case notes from the server; whatever the browser sent for them is ignored.
        LinkedTask? linked = null;
        var professionInput = input.Profession;
        var letterTypeInput = input.LetterType;
        var todayInput = input.TodayDate;
        if (!string.IsNullOrWhiteSpace(input.LinkedTaskId))
        {
            linked = await LoadLinkedTaskAsync(input.LinkedTaskId, ct);
            task = linked.TaskText;
            notes = linked.CaseNotes;
            professionInput = linked.Task.Profession;
            letterTypeInput = WritingLetterTypeTaxonomy.IsValidCatalogueLetterType(linked.Task.LetterType) ? linked.Task.LetterType : AiccWrAssess.Auto;
            todayInput = linked.TodayDate ?? input.TodayDate;
        }

        var size = task.Length + notes.Length + letter.Length;
        if (size > Tunables.AiccWrAssessMaxInputChars.Value)
            throw ApiException.Validation("writing_assess_too_large", $"The task, case notes and letter together are longer than {Tunables.AiccWrAssessMaxInputChars.Value} characters (a setting).");
        var words = letter.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        if (words > 400) throw ApiException.Validation("writing_submission_too_long", $"The letter has {words} words; OET Writing has a 400-word ceiling.");
        // An empty or near-empty letter is almost always a page that was not read: nothing is queued, called or charged.
        var minWords = Tunables.AiccWrAssessMinWords.Value;
        if (words < minWords)
            throw ApiException.Validation("writing_assess_too_short",
                $"The letter has {words} words; nothing was assessed and nothing was charged. Check the page reads or type the letter. (Letters under {minWords} words are not assessed: a setting.)");

        // A letter read from a page is assessed only after the administrator has checked the transcript against the pages.
        var pageReads = CleanPageReads(input.PageReads);
        var transcribed = input.Transcribed || pageReads.Any(p => p.Source is "vision" or "ocr");
        if (transcribed && !input.TranscriptConfirmed)
            throw ApiException.Validation("writing_assess_transcript_unconfirmed",
                "This letter was read from a page. Check the transcript against the pages and tick \"I have checked the transcript against the pages\" before it is assessed.");

        var allowedProfessions = Tunables.AiccWrAssessProfessions.Value;
        var detection = AiccWrLetterTypeDetector.Detect(task, notes, letter, allowedProfessions);
        var mode = notes.Length == 0 ? ModeLetterOnly : ModeFull;
        if (mode == ModeFull && task.Length == 0)
            throw ApiException.Validation("writing_assess_task_required",
                "Enter the writing task the candidate was given. A full assessment needs it. To assess the letter on its own, leave the case notes empty.");

        var autoProfession = AiccWrAssess.IsAuto(professionInput);
        var autoType = AiccWrAssess.IsAuto(letterTypeInput);
        // A value the administrator chose is checked first, so a free refusal never follows a paid model check.
        var chosenProfession = autoProfession ? null : Clean(professionInput, 64);
        if (chosenProfession is not null && AiccWrContentReader.CanonicalProfession(chosenProfession) is null)
            throw ApiException.Validation("writing_assess_profession_invalid", $"'{chosenProfession}' is not a profession the platform rulebooks know.");
        if (!autoType && !WritingLetterTypeTaxonomy.IsValidCatalogueLetterType(letterTypeInput))
            throw ApiException.Validation("writing_assess_letter_type_invalid", "Choose a letter type: LT-RR, LT-UR, LT-DG, LT-TR, LT-NM or LT-OT, or leave it on Auto.");

        var estimates = await EstimatesAsync(ct);
        var estimate = mode == ModeFull ? estimates.Full : estimates.LetterOnly;
        var what = mode == ModeFull ? "a full letter assessment" : "a letter-only assessment";

        // Auto means "work it out from the text". A low-confidence profession or letter type is never used as it stands (owner brief 5 Dec 2026, W-04: a
        // placeholder LT-OT was graded as LT-OT): one model check confirms it, or the test is refused and the administrator chooses.
        var unclearProfession = autoProfession && detection.Profession.Level is "low" or "none";
        var unclearType = autoType && detection.LetterType.Level == "low";
        if (unclearProfession || unclearType)
        {
            if (!Tunables.AiccWrDetectModelFallback.Value)
                throw AiccWrContextCheck.Unclear(detection, unclearProfession,
                    "The model check is switched off (Tunables: Ask a model when the profession or letter type is unclear).");
            // The cost question comes before the paid check, so the confirmed retry is the only run that pays for it.
            AiccSpend.RequireConfirmation(estimate.Usd, input.ConfirmSpend, what);
            detection = await ConfirmContextAsync(detection, task, letter, unclearProfession, unclearType, allowedProfessions, actor, ct);
        }

        // When nothing in the text names the writer's profession the test is refused, not run on the first profession of the list: the profession picks the
        // rulebook and the criteria (production QA, 3 Dec 2026: a Physiotherapy letter was silently assessed as Medicine).
        if (autoProfession && detection.Profession.Value is null)
            throw ApiException.Validation("writing_assess_profession_unclear",
                "The profession could not be worked out from the text (" + string.Join(" ", detection.Profession.Reasons)
                + ") Choose the profession, so the right rulebook and criteria are used. Nothing was started and nothing was charged.");
        var professionName = chosenProfession ?? detection.Profession.Value!;
        var profession = AiccWrContentReader.CanonicalProfession(professionName)
                         ?? throw ApiException.Validation("writing_assess_profession_invalid", $"'{professionName}' is not a profession the platform rulebooks know.");
        var letterType = autoType ? detection.LetterType.Code : WritingLetterTypeTaxonomy.NormalizeCatalogueLetterType(letterTypeInput);

        var draftId = AiccWrLetterReader.CleanDraftId(input.DraftId);
        var clean = new AiccWrAssessInput(
            profession, letterType, task, notes, letter, string.IsNullOrWhiteSpace(todayInput) ? null : Clean(todayInput, 40),
            string.IsNullOrWhiteSpace(input.Label) ? null : Clean(input.Label, 120), CleanSource(input.Source),
            Transcribed: transcribed, TranscriptConfirmed: transcribed && input.TranscriptConfirmed, PageReads: pageReads.Count == 0 ? null : pageReads, DraftId: draftId,
            LinkedTaskId: linked?.Task.Id, LinkedTaskTitle: linked is null ? null : Clean(linked.Task.Title, 200), LinkedTaskCode: linked?.Task.Code,
            WriterRole: linked?.WriterRole);

        if (mode == ModeFull)
        {
            // The same gate candidate grading applies, so an unsupported profession or an unreleased rule pack is refused now, before a job exists.
            var gate = await preflight.ValidateInputsAsync(Guid.NewGuid(), Guid.Empty, clean.Profession, clean.LetterType, clean.TaskText, clean.CaseNotes, clean.TodayDate, false, ct);
            if (!gate.CanScore)
            {
                var why = gate.MissingInputCodes.Concat(gate.ReleaseBlockCodes).ToList();
                throw ApiException.Conflict("writing_assess_not_gradable", "This task cannot be assessed: " + (why.Count == 0 ? gate.Status.ToString() : string.Join(", ", why)) + ".");
            }

            // A full assessment is a paid grade: it passes the same spend guard as the letter-only path (the model-review switch, the Writing paid-calls
            // switch and the dollar limits), with its estimate, before a job exists.
            await guard.EnsureCanSpendAsync(AiccSkills.Writing, AiccPurposes.Review, estimate.Usd, ct);
            // A-01 (owner brief 5 Dec 2026, corrected after the all-profession QA of the same day): the gate reads the providers the grader will really use, one by one,
            // not a label no provider has. The run is limited to those that pass (verified API credit, or authorised by the owner by that provider's own code); it is
            // paused here, before a job exists, only when none passes.
            if ((await fullRoute.ResolveAsync(ct)).GradeRefusal() is { } refusal) throw ApiException.Conflict("aicc_funding_unverified", refusal);
        }
        else
        {
            // A letter-only assessment is a model call: the owner hears the exact reason now (a switch, a provider, the daily limit), not from a failed background job.
            await letterOnly.PreflightAsync(ct);
        }

        AiccSpend.RequireConfirmation(estimate.Usd, input.ConfirmSpend, what);

        var cost = new AiccWrAssessCost(estimate.Usd, estimate.Basis, PageReadsUsd: await PageReadCostAsync(draftId, ct));
        var now = AiccHash.NowMicros();
        var doc = new AiccDocument
        {
            Id = Guid.NewGuid().ToString("N"), Kind = AiccWrAssess.DocKind, RefId = null, Status = AiccWrAssess.Queued,
            BodyJson = Body(clean, mode, detection, null, null, null, cost),
            CreatedBy = actor.Id, CreatedAt = now, UpdatedAt = now,
        };
        await tx.RunAsync(async () =>
        {
            db.AiccDocuments.Add(doc);
            await audit.AppendAsync(actor, "writing.letter_assessment_requested", AiccWrAssess.DocKind, doc.Id, null,
                new
                {
                    profession, letterType, mode, words, autoProfession = AiccWrAssess.IsAuto(professionInput), autoLetterType = AiccWrAssess.IsAuto(letterTypeInput),
                    sourceFiles = clean.Source?.Files?.Count ?? 0, sourcePages = clean.Source?.Pages ?? 0,
                    transcribed, pageReads = pageReads.Count, draftId, linkedTaskId = clean.LinkedTaskId, estimateUsd = estimate.Usd,
                }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return Row(doc);
    }

    /// <summary>One low-cost model check of an unclear profession or letter type (W-04), on the Writing Factory bundle's model without extended thinking, through the
    /// Command Centre caller (spend guard, allowed providers, one ledger row). Any failure refuses the assessment with the text check's reasons: nothing defaults.</summary>
    private async Task<AiccWrDetection> ConfirmContextAsync(
        AiccWrDetection rules, string task, string letter, bool checkProfession, bool checkType, IReadOnlyList<string> allowed, AiccActor actor, CancellationToken ct)
    {
        AiccWrModelConfig cfg;
        try
        {
            cfg = await letterOnly.PreflightAsync(ct);
        }
        catch (ApiException ex)
        {
            throw AiccWrContextCheck.Unclear(rules, checkProfession, "The model check could not run: " + ex.Message);
        }

        string completion;
        try
        {
            var call = await caller.CallAsync(new AiccModelCallRequest(
                AiccPurposes.Review, AiccAgentTypes.WritingGenerator, AiccSkills.Writing, null, null, null, AiccWrContextCheck.Operation,
                cfg.Provider, cfg.Model, null, AiccWrContextCheck.Prompt(task, letter, allowed), actor.Id, "wr-detect-" + Guid.NewGuid().ToString("N"),
                Operation: AiccWrContextCheck.Operation), ct);
            completion = call.Completion;
        }
        catch (ApiException ex)
        {
            throw AiccWrContextCheck.Unclear(rules, checkProfession, "The model check could not run: " + ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Writing assessment: the detection model check failed.");
            throw AiccWrContextCheck.Unclear(rules, checkProfession, "The model check could not run (the provider did not answer).");
        }

        AiccWrContextCheck.Reply? reply;
        try
        {
            reply = AiccWrContextCheck.Parse(completion, allowed);
        }
        catch (JsonException)
        {
            reply = null;
        }

        return AiccWrContextCheck.Merge(rules, reply, checkProfession, checkType);
    }

    /// <summary>What the ledger recorded for the page reads of one assessment draft. The figure comes from the server's own rows, never from the browser.</summary>
    private async Task<decimal> PageReadCostAsync(string? draftId, CancellationToken ct)
    {
        if (draftId is null) return 0m;
        var needle = "\"correlationId\":\"" + draftId + "\"";
        var costs = await db.AiccLedgerEntries.AsNoTracking()
            .Where(l => l.Kind == "ocr" && l.DetailJson != null && l.DetailJson.Contains(needle))
            .Select(l => l.ActualChargeUsd ?? l.EstimatedCostUsd).ToListAsync(ct);
        return costs.Sum();
    }

    private static AiccWrAssessSource? CleanSource(AiccWrAssessSource? source)
    {
        if (source is null) return null;
        var files = (source.Files ?? []).Select(f => Clean(f, 200)).Where(f => f.Length > 0).Take(100).ToList();
        var ocr = string.IsNullOrWhiteSpace(source.OcrText) ? null : Clean(source.OcrText, 30_000);
        return new AiccWrAssessSource(files, Math.Clamp(source.Pages, 0, 1000), ocr, source.OcrEdited);
    }

    /// <summary>The per-page read records as stored: bounded, trimmed, and with a hash only when it looks like one. The page itself is never sent or kept.</summary>
    private static List<AiccWrAssessPageMeta> CleanPageReads(IReadOnlyList<AiccWrAssessPageMeta>? pages)
    {
        var list = new List<AiccWrAssessPageMeta>();
        foreach (var p in (pages ?? []).Take(100))
        {
            if (p is null) continue;
            var hash = Clean(p.Sha256, 64);
            list.Add(new AiccWrAssessPageMeta(
                Math.Clamp(p.Page, 1, 1000), string.IsNullOrWhiteSpace(p.FileName) ? null : Clean(p.FileName, 200),
                hash.Length == 64 && hash.All(Uri.IsHexDigit) ? hash.ToUpperInvariant() : null,
                Math.Max(0, p.Bytes), string.IsNullOrWhiteSpace(p.Source) ? null : Clean(p.Source, 16).ToLowerInvariant(),
                string.IsNullOrWhiteSpace(p.Reason) ? null : Clean(p.Reason, 40).ToLowerInvariant(),
                Math.Clamp(p.Words, 0, 100_000), Math.Clamp(p.UncertainCount, 0, 10_000), Math.Clamp(p.CostUsd, 0m, 1000m), p.Edited));
        }

        return list;
    }

    /// <summary>The stored body of one test. Written by the service when a test starts and by the worker when it finishes, so the shape is defined once.</summary>
    internal static string Body(
        AiccWrAssessInput input, string mode, AiccWrDetection? detection, object? result, object? letterOnlyResult, string? error, AiccWrAssessCost? cost = null,
        IReadOnlyList<AiccWrAssessRouteRow>? route = null)
        => JsonSupport.Serialize(new { input, mode, detection, result, letterOnly = letterOnlyResult, error, cost, route });

    public async Task<AiccWrAssessView> GetAsync(string id, CancellationToken ct)
        => View(await Load(id, ct));

    public async Task<IReadOnlyList<AiccWrAssessRow>> ListAsync(int take, CancellationToken ct)
    {
        var rows = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccWrAssess.DocKind)
            .OrderByDescending(d => d.CreatedAt).Take(Math.Clamp(take, 1, 100)).ToListAsync(ct);
        return rows.Select(Row).ToList();
    }

    public async Task DeleteAsync(string id, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Deleting a letter test needs the Content Editor role.");
        var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == id && d.Kind == AiccWrAssess.DocKind, ct)
                  ?? throw ApiException.NotFound("writing_assess_not_found", "That letter test does not exist.");
        if (doc.Status == AiccWrAssess.Running) throw ApiException.Conflict("writing_assess_running", "A test that is running cannot be deleted. Wait for it to finish.");
        await tx.RunAsync(async () =>
        {
            db.AiccDocuments.Remove(doc);
            await audit.AppendAsync(actor, "writing.letter_assessment_deleted", AiccWrAssess.DocKind, doc.Id, null, null, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
    }

    /// <summary>Every format is rebuilt from the stored record; no model is called.</summary>
    public async Task<AiccWrAssessFile> ReportAsync(string id, string format, CancellationToken ct)
    {
        var view = View(await Load(id, ct));
        if (view.Result is null && view.LetterOnly is null) throw ApiException.Conflict("writing_assess_not_ready", "The assessment has not finished, so there is no report yet.");
        var profession = view.Result?.Profession ?? view.LetterOnly!.Profession;
        var assessedAt = view.Result?.AssessedAt ?? view.LetterOnly!.AssessedAt;
        var slug = $"writing-assessment-{profession}-{assessedAt.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture)}" + (view.Result is null ? "-letter-only" : string.Empty);
        switch ((format ?? "pdf").ToLowerInvariant())
        {
            case "json":
                return new AiccWrAssessFile(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(view, new JsonSerializerOptions(JsonSupport.Options) { WriteIndented = true })), "application/json", slug + ".json");
            case "docx":
                return new AiccWrAssessFile(AiccLibDocxRenderer.Render(AiccWrAssessReport.Build(view)),
                    "application/vnd.openxmlformats-officedocument.wordprocessingml.document", slug + ".docx");
            case "pdf":
                return new AiccWrAssessFile(AiccLibPdfRenderer.Render(AiccWrAssessReport.Build(view)), "application/pdf", slug + ".pdf");
            default:
                throw ApiException.Validation("writing_assess_format", "Choose pdf, docx or json.");
        }
    }

    private async Task<AiccDocument> Load(string id, CancellationToken ct)
        => await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id && d.Kind == AiccWrAssess.DocKind, ct)
           ?? throw ApiException.NotFound("writing_assess_not_found", "That letter test does not exist.");

    internal static AiccWrAssessRow Row(AiccDocument d)
    {
        var view = TryView(d);
        return new AiccWrAssessRow(d.Id, d.Status ?? string.Empty, view?.Mode ?? ModeFull, view?.Label, view?.Input.Profession ?? string.Empty, view?.Input.LetterType ?? string.Empty,
            view?.Result?.EstimatedScaledScore, view?.Result?.GradeLetter, view?.Error, d.CreatedAt);
    }

    internal static AiccWrAssessView View(AiccDocument d)
        => TryView(d) ?? throw ApiException.Conflict("writing_assess_unreadable", "That letter test cannot be read.");

    private static AiccWrAssessView? TryView(AiccDocument d)
    {
        try
        {
            using var doc = JsonDocument.Parse(d.BodyJson);
            var root = doc.RootElement;
            var input = JsonSerializer.Deserialize<AiccWrAssessInput>(root.GetProperty("input").GetRawText(), JsonSupport.Options);
            if (input is null) return null;
            WritingLetterAssessmentResult? result = null;
            if (root.TryGetProperty("result", out var r) && r.ValueKind == JsonValueKind.Object)
                result = JsonSerializer.Deserialize<WritingLetterAssessmentResult>(r.GetRawText(), JsonSupport.Options);
            AiccWrLetterOnlyResult? only = null;
            if (root.TryGetProperty("letterOnly", out var lo) && lo.ValueKind == JsonValueKind.Object)
                only = JsonSerializer.Deserialize<AiccWrLetterOnlyResult>(lo.GetRawText(), JsonSupport.Options);
            AiccWrDetection? detection = null;
            if (root.TryGetProperty("detection", out var de) && de.ValueKind == JsonValueKind.Object)
                detection = JsonSerializer.Deserialize<AiccWrDetection>(de.GetRawText(), JsonSupport.Options);
            // A test stored before costs were recorded has none.
            AiccWrAssessCost? cost = null;
            if (root.TryGetProperty("cost", out var co) && co.ValueKind == JsonValueKind.Object)
                cost = JsonSerializer.Deserialize<AiccWrAssessCost>(co.GetRawText(), JsonSupport.Options);
            // A test stored before the route was recorded (7 Dec 2026) has none.
            IReadOnlyList<AiccWrAssessRouteRow>? route = null;
            if (root.TryGetProperty("route", out var ro) && ro.ValueKind == JsonValueKind.Array)
                route = JsonSerializer.Deserialize<List<AiccWrAssessRouteRow>>(ro.GetRawText(), JsonSupport.Options);
            // A test stored before letter-only existed has no mode: it was always a full assessment.
            var mode = root.TryGetProperty("mode", out var m) && m.ValueKind == JsonValueKind.String && m.GetString() == ModeLetterOnly ? ModeLetterOnly : ModeFull;
            string? error = root.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            return new AiccWrAssessView(d.Id, d.Status ?? string.Empty, mode, input.Label, input, result, only, detection, error, d.CreatedBy, d.CreatedAt, d.UpdatedAt, cost, route);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }
}

/// <summary>Runs queued letter tests one at a time in the ai-worker. A shutdown puts the running test back on the queue; a failed test is never re-run by itself
/// (every run is a paid grade), the administrator starts it again. Finished tests are deleted after <c>aicc.wr.assess_keep_days</c>.</summary>
public sealed class AiccWrAssessWorker(IServiceScopeFactory scopes, ILogger<AiccWrAssessWorker> logger) : BackgroundService
{
    // Longer than a whole run (grade chain 20 minutes + review pass): only a run a restart cut short is older than this.
    private static readonly TimeSpan OrphanAfter = TimeSpan.FromMinutes(45);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunNextAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Writing letter assessment sweep failed.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Tunables.AiccWrAssessPollSeconds.Value), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task RunNextAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var now = AiccHash.NowMicros();

        await db.AiccDocuments.Where(d => d.Kind == AiccWrAssess.DocKind && d.Status == AiccWrAssess.Running && d.UpdatedAt < now - OrphanAfter)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, AiccWrAssess.Failed).SetProperty(d => d.UpdatedAt, now), ct);
        var keepUntil = now - TimeSpan.FromDays(Tunables.AiccWrAssessKeepDays.Value);
        await db.AiccDocuments.Where(d => d.Kind == AiccWrAssess.DocKind && d.Status != AiccWrAssess.Queued && d.Status != AiccWrAssess.Running && d.UpdatedAt < keepUntil)
            .ExecuteDeleteAsync(ct);

        var next = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccWrAssess.DocKind && d.Status == AiccWrAssess.Queued)
            .OrderBy(d => d.CreatedAt).Select(d => d.Id).FirstOrDefaultAsync(ct);
        if (next is null) return;
        var claimed = await db.AiccDocuments.Where(d => d.Id == next && d.Status == AiccWrAssess.Queued)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, AiccWrAssess.Running).SetProperty(d => d.UpdatedAt, now), ct);
        if (claimed == 0) return;

        var doc = await db.AiccDocuments.AsNoTracking().FirstAsync(d => d.Id == next, ct);
        var view = AiccWrAssessService.View(doc);
        var full = view.Mode != AiccWrAssessService.ModeLetterOnly;
        // The estimate the administrator was shown before the click; a test queued before estimates were stored uses the setting.
        var estimate = view.Cost?.EstimateUsd
                       ?? (decimal)(full ? Tunables.AiccWrAssessFullEstimateUsd.Value : Tunables.AiccWrAssessLetterOnlyEstimateUsd.Value);
        var startedAt = DateTimeOffset.UtcNow;
        var graderEntered = false;
        string status;
        WritingLetterAssessmentResult? result = null;
        AiccWrLetterOnlyResult? letterOnlyResult = null;
        AiccWrFullRoute? route = null;
        string? error = null;
        try
        {
            // Its own scope: the pipeline keeps its own context and a failed step must not leave anything tracked on this one.
            await using var run = scopes.CreateAsyncScope();
            var input = view.Input;
            if (!full)
            {
                var assessor = run.ServiceProvider.GetRequiredService<IAiccWrLetterOnlyAssessor>();
                letterOnlyResult = await assessor.AssessAsync(doc.Id, input, view.Detection?.LetterType, doc.CreatedBy, ct);
            }
            else
            {
                // The same spend guard the letter-only path passes, checked again at the moment the paid grade starts (a switch or a limit may have changed
                // while the test waited in the queue).
                await scope.ServiceProvider.GetRequiredService<IAiccSpendGuard>().EnsureCanSpendAsync(AiccSkills.Writing, AiccPurposes.Review, estimate, ct);
                // A-01 again at the moment the grade starts: funding may have changed while the test waited. The grader is limited to the providers that pass, and the
                // secondary reviewer runs only when its whole order passes (the report says so when it is left out).
                route = await run.ServiceProvider.GetRequiredService<IAiccWrFullRouteResolver>().ResolveAsync(ct);
                if (route.GradeRefusal() is { } refusal) throw ApiException.Conflict("aicc_funding_unverified", refusal);
                var pipeline = run.ServiceProvider.GetRequiredService<IWritingSubmissionEvaluationPipeline>();
                graderEntered = true;
                result = await pipeline.AssessLetterAsync(
                    new WritingLetterAssessmentRequest(
                        input.Profession, input.LetterType, input.TaskText, input.CaseNotes, input.LetterText, input.TodayDate,
                        Transcribed: input.Transcribed, TranscriptConfirmed: input.TranscriptConfirmed, WriterRole: input.WriterRole,
                        AllowedProviders: route.GradeAllowed, SkipSecondaryReview: route.ReviewWouldRun && !route.ReviewRuns, SecondaryReviewSkipNote: route.ReviewSkipNote),
                    doc.CreatedBy, ct);

                // Which rulebook row each finding rests on is worked out here, where the rulebook is at hand.
                var rules = AiccWrRuleIndex.Load(scope.ServiceProvider.GetRequiredService<OetLearner.Api.Services.Rulebook.IRulebookLoader>(), input.Profession);
                result = result with
                {
                    Findings = WithRuleIds(result.Findings, rules),
                    Primary = result.Primary is null ? null : result.Primary with { Findings = WithRuleIds(result.Primary.Findings, rules) },
                };
            }

            status = AiccWrAssess.Completed;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown: back on the queue for the next start.
            await db.AiccDocuments.Where(d => d.Id == next && d.Status == AiccWrAssess.Running)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, AiccWrAssess.Queued).SetProperty(d => d.UpdatedAt, AiccHash.NowMicros()), CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            status = AiccWrAssess.Failed;
            error = ex is ApiException api ? api.Message : $"The assessment could not finish ({ex.GetType().Name}). Run it again.";
            logger.LogWarning(ex, "Writing letter assessment {Id} failed.", next);
        }

        // One ledger row per full assessment that reached the paid grader, so the Command Centre's dollar limits and reports count it.
        string? fullLedgerId = null;
        if (full && graderEntered)
            fullLedgerId = await RecordFullAsync(doc.Id, doc.CreatedBy, view.Input.DraftId, result, status == AiccWrAssess.Completed, error, estimate, startedAt);

        var cost = CostOf(view.Cost, estimate, result, letterOnlyResult, fullLedgerId);
        IReadOnlyList<AiccWrAssessRouteRow>? routeRows = route is null ? null : RouteRows(route, result);
        var body = AiccWrAssessService.Body(view.Input, view.Mode, view.Detection, result, letterOnlyResult, error, cost, routeRows);
        await db.AiccDocuments.Where(d => d.Id == next)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, status).SetProperty(d => d.BodyJson, body).SetProperty(d => d.UpdatedAt, AiccHash.NowMicros()), CancellationToken.None);
    }

    /// <summary>The route the run was limited to (7 Dec 2026): one row per provider of the grading order and, when the review was due, of the reviewer order, each with the funding
    /// the gate read for it and what it did, and the provider and model that really served each step. The owner's 7 Dec brief asks for the provider, model and funding source at each step.</summary>
    private static IReadOnlyList<AiccWrAssessRouteRow> RouteRows(AiccWrFullRoute route, WritingLetterAssessmentResult? result)
    {
        var rows = new List<AiccWrAssessRouteRow>();
        AddRouteRows(rows, "Grade", route.Grade, result?.Versions.GradingProvider, result?.Versions.GradingModel, null);
        if (route.ReviewWouldRun)
        {
            AddRouteRows(rows, "Second review", route.Review, result?.Versions.ReviewProvider, result?.Versions.ReviewModel,
                route.ReviewRuns ? null : "Allowed, but the review did not run: every provider on its order must pass the funding gate");
        }

        return rows;
    }

    private static void AddRouteRows(List<AiccWrAssessRouteRow> rows, string step, IReadOnlyList<AiccRouteHop> hops, string? servedProvider, string? servedModel, string? idleOutcome)
    {
        var wanted = servedProvider?.Trim() ?? string.Empty;
        var served = -1;
        for (var i = 0; i < hops.Count && wanted.Length > 0; i++)
        {
            if (string.Equals(hops[i].Provider, wanted, StringComparison.OrdinalIgnoreCase)) served = i;
        }

        for (var i = 0; i < hops.Count; i++)
        {
            var hop = hops[i];
            var outcome = i == served ? "Served this step"
                : hop.Why is not null ? "Kept out: " + hop.Why
                : served < 0 ? idleOutcome ?? "Allowed, but no answer from it was recorded"
                : i < served ? "Allowed; did not serve (the run moved on to the next provider)"
                : "Allowed; not needed";
            rows.Add(new AiccWrAssessRouteRow(step, i + 1, hop.Provider, hop.Funding, outcome, i == served ? servedModel : null));
        }

        // A provider that served the step without being on the order as read is still shown: the table never hides who answered.
        if (served < 0 && wanted.Length > 0)
            rows.Add(new AiccWrAssessRouteRow(step, hops.Count + 1, wanted, "not on the route as read", "Served this step", servedModel));
    }

    private static IReadOnlyList<WritingLetterAssessmentFinding> WithRuleIds(IReadOnlyList<WritingLetterAssessmentFinding> findings, AiccWrRuleIndex rules)
        => findings.Select(f => f with { RuleId = DisplayRuleId(f, rules) }).ToList();

    /// <summary>The rule a full-assessment finding is shown under: the owner rule the valid-wording guard named, the rulebook row whose checks include the
    /// finding's check, the rulebook row a grader cited (only when the rulebook carries it), else its own rule source or its criterion.</summary>
    private static string DisplayRuleId(WritingLetterAssessmentFinding f, AiccWrRuleIndex rules)
    {
        if (!string.IsNullOrWhiteSpace(f.RuleId)) return f.RuleId;
        var source = (f.RuleSource ?? string.Empty).Trim();
        if (f.Origin == "grader")
        {
            // A grader finding is stored as AI.<criterion> or AI:<rule id>.
            var cited = source.StartsWith("AI:", StringComparison.OrdinalIgnoreCase) ? source[3..] : null;
            return rules.Known(cited) ?? AiccWrRuleIndex.Criterion(f.Criterion);
        }

        var checkId = WritingCandidateSeverityPolicy.Resolve(source).CheckId;
        return rules.ForCheck(checkId) ?? rules.Known(source) ?? (source.Length > 0 ? source : AiccWrRuleIndex.Criterion(f.Criterion));
    }

    /// <summary>What the finished test cost, beside what it was estimated to cost. A full assessment's actual cost is the sum of the AI usage rows that could be
    /// tied to the run; when none could, it is left empty and the report says where the cost is recorded.</summary>
    private static AiccWrAssessCost CostOf(AiccWrAssessCost? stored, decimal estimate, WritingLetterAssessmentResult? result, AiccWrLetterOnlyResult? letterOnly, string? fullLedgerId)
    {
        var start = stored ?? new AiccWrAssessCost(estimate, "a setting");
        if (letterOnly is not null)
        {
            return start with
            {
                ActualUsd = letterOnly.Model.CostUsd,
                ActualBasis = "The cost of this run's model call(s), from their token usage, as recorded in the Command Centre ledger.",
                LedgerEntryIds = letterOnly.Model.LedgerEntryIds,
            };
        }

        var ids = fullLedgerId is null ? null : new[] { fullLedgerId };
        if (result?.ActualCostUsd is { } actual)
        {
            return start with
            {
                ActualUsd = actual,
                ActualBasis = "The sum of the " + result.UsageRowsCounted.ToString(CultureInfo.InvariantCulture) + " AI usage row(s) of this run's grading and review calls.",
                LedgerEntryIds = ids,
            };
        }

        return start with
        {
            ActualUsd = null,
            ActualBasis = result is null
                ? "The run did not finish. Any provider call it made is recorded in AI usage."
                : "The actual cost is recorded in AI usage for this run. It could not be tied to the run automatically, so the estimate is what the ledger holds.",
            LedgerEntryIds = ids,
        };
    }

    private async Task<string?> RecordFullAsync(
        string runId, string actorId, string? draftId, WritingLetterAssessmentResult? result, bool ok, string? error, decimal estimate, DateTimeOffset startedAt)
    {
        try
        {
            // Its own scope, so nothing a failed run left tracked can be saved with the ledger row.
            await using var scope = scopes.CreateAsyncScope();
            var finished = DateTimeOffset.UtcNow;
            var model = result?.Versions.GradingModel;
            var reason = string.IsNullOrWhiteSpace(error) ? null : (error.Length <= 300 ? error : error[..300]);
            // The provider that really served the grade, so the row's billing account and funding read that provider; the label only when the run did not get that far.
            var served = result?.Versions.GradingProvider;
            var entry = await scope.ServiceProvider.GetRequiredService<IAiccLedgerService>().RecordAsync(new AiccLedgerEntry
            {
                Id = Guid.NewGuid().ToString("N"),
                AgentId = AiccAgentTypes.WritingGenerator,
                Kind = AiccWrAssessService.LedgerKindFull,
                Provider = string.IsNullOrWhiteSpace(served) ? AiccWrAssessService.FullProviderLabel : served.Trim(),
                Model = string.IsNullOrWhiteSpace(model) ? null : (model.Length <= 128 ? model : model[..128]),
                LatencyMs = (int)Math.Min(int.MaxValue, (finished - startedAt).TotalMilliseconds),
                Status = ok ? "ok" : "error",
                ErrorCode = ok ? null : "assessment_failed",
                // The estimate the administrator saw before the click. A failed run keeps it too: the grader may already have been paid.
                EstimatedCostUsd = estimate,
                // The summed AI usage cost of the run when its rows could be tied to it; otherwise empty (never the estimate).
                ActualChargeUsd = result?.ActualCostUsd,
                ActorId = actorId,
                CreatedAt = finished,
                DetailJson = new AiccLedgerDetail(
                    Operation: AiccWrAssessService.LedgerKindFull, Role: "full", StartedAt: startedAt, FinishedAt: finished, Outcome: ok ? "ok" : "error",
                    FailureReason: ok ? null : reason, CorrelationId: draftId ?? runId).ToJson(),
            }, CancellationToken.None);
            return entry.Id;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The full letter assessment {Id} could not be written to the Command Centre ledger.", runId);
            return null;
        }
    }
}

/// <summary>The owner's final-audit house rules (WA-05 to WA-13, 1 Dec 2026) that every Writing grading prompt must carry; the report says whether the run's rules
/// included them (owner brief 5 Dec 2026, W-07). Pure.</summary>
public static class AiccWrOwnerRules
{
    public static readonly IReadOnlyList<string> Expected = ["WA-05", "WA-06", "WA-07", "WA-08", "WA-09", "WA-10", "WA-11", "WA-12", "WA-13"];

    /// <summary>The expected rule ids that <paramref name="ruleIds"/> does not contain (all of them when nothing was recorded).</summary>
    public static IReadOnlyList<string> Missing(IReadOnlyList<string>? ruleIds)
    {
        var have = new HashSet<string>((ruleIds ?? []).Select(r => r.Trim()), StringComparer.OrdinalIgnoreCase);
        return Expected.Where(e => !have.Contains(e)).ToList();
    }

    public static string Line(IReadOnlyList<string>? ruleIds)
    {
        var missing = Missing(ruleIds);
        return missing.Count == 0 ? "yes" : "missing " + string.Join(", ", missing);
    }
}

/// <summary>Numbers the corrections inside the letter: each correction is marked [n] right after the words it is about, so the printed report shows the mistakes where
/// they are and the numbered list explains each one. A correction whose position cannot be confirmed against the letter is left unmarked, never marked in the wrong place.</summary>
internal static class AiccWrLetterMarker
{
    public static string Mark(string letter, IReadOnlyList<(int N, int End)> marks)
    {
        var sb = new StringBuilder(letter);
        foreach (var m in marks.OrderByDescending(x => x.End).ThenByDescending(x => x.N))
        {
            if (m.End >= 0 && m.End <= sb.Length) sb.Insert(m.End, $" [{m.N}]");
        }

        return sb.ToString();
    }

    /// <summary>The end of the stored span when the span still holds the quoted words, else null.</summary>
    public static int? ConfirmedEnd(string letter, int? start, int? end, string? quote)
    {
        if (start is not { } s || end is not { } e || s < 0 || e <= s || e > letter.Length) return null;
        if (string.IsNullOrWhiteSpace(quote)) return e;
        var span = Squash(letter.Substring(s, e - s));
        var wanted = Squash(quote);
        return span.Contains(wanted, StringComparison.OrdinalIgnoreCase) || wanted.Contains(span, StringComparison.OrdinalIgnoreCase) ? e : null;
    }

    /// <summary>The end of the first not-yet-used occurrence of the quoted words, or null when the letter does not contain them.</summary>
    public static int? FindEnd(string letter, string? quote, ISet<int> usedStarts)
    {
        if (string.IsNullOrWhiteSpace(quote)) return null;
        var from = 0;
        while (from <= letter.Length - quote.Length)
        {
            var at = letter.IndexOf(quote, from, StringComparison.OrdinalIgnoreCase);
            if (at < 0) return null;
            if (usedStarts.Add(at)) return at + quote.Length;
            from = at + 1;
        }

        return null;
    }

    private static string Squash(string value) => System.Text.RegularExpressions.Regex.Replace(value, @"\s+", " ", System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)).Trim();
}

/// <summary>The correction report as the shared export layer's neutral document, so the PDF and the editable document carry the same text.</summary>
internal static class AiccWrAssessReport
{
    private static AiccLibBlock H1(string text) => new(AiccLibBlockKinds.Heading1, text);
    private static AiccLibBlock H2(string text) => new(AiccLibBlockKinds.Heading2, text);
    private static AiccLibBlock P(string text) => new(AiccLibBlockKinds.Paragraph, text);
    private static AiccLibBlock Li(string text) => new(AiccLibBlockKinds.Bullet, text);
    private static AiccLibBlock Kv(string label, string value) => new(AiccLibBlockKinds.KeyValue, $"{label}: {value}", label.Length + 2);

    /// <summary>One point about the letter, in the shape both reports print. <c>End</c> is where its [n] mark goes in the letter, when that can be confirmed.</summary>
    private sealed record Point(string Heading, string Classification, string? RuleId, string? Quote, string? Correction, string Text, string? Note, int? End);

    public static AiccLibRenderDoc Build(AiccWrAssessView view)
        => view.Result is not null ? BuildFull(view) : BuildLetterOnly(view);

    public static string ClassificationLabel(string? classification) => classification switch
    {
        WritingFindingClassifications.HouseStyle => "House style (not an error)",
        WritingFindingClassifications.AcceptableAlternative => "Acceptable alternative (not an error)",
        WritingFindingClassifications.VerifyTranscription => "Verify against the handwriting",
        _ => "Error",
    };

    /// <summary>The points in three groups, so an error is never mixed with a house preference, an acceptable alternative or a question about the handwriting. The
    /// numbering runs on across the groups, so each [n] in the letter is one point.</summary>
    private static List<(int N, int End)> AddPoints(List<AiccLibBlock> blocks, IReadOnlyList<Point> points)
    {
        var marks = new List<(int N, int End)>();
        var n = 0;

        void Group(string heading, string? lead, string empty, Func<Point, bool> belongs, bool always)
        {
            var group = points.Where(belongs).ToList();
            if (group.Count == 0 && !always) return;
            blocks.Add(H1(heading + " (" + group.Count.ToString(CultureInfo.InvariantCulture) + ")"));
            if (group.Count == 0)
            {
                blocks.Add(P(empty));
                return;
            }

            if (lead is not null) blocks.Add(P(lead));
            foreach (var p in group)
            {
                n++;
                blocks.Add(H2(n.ToString(CultureInfo.InvariantCulture) + ". " + p.Heading));
                blocks.Add(Kv("Rule", string.IsNullOrWhiteSpace(p.RuleId) ? "not recorded" : p.RuleId!));
                blocks.Add(Kv("Classification", ClassificationLabel(p.Classification)));
                if (!string.IsNullOrWhiteSpace(p.Quote)) blocks.Add(Kv("Written", p.Quote!));
                if (!string.IsNullOrWhiteSpace(p.Correction)) blocks.Add(Kv("Suggested", p.Correction!));
                blocks.Add(P(p.Text));
                if (!string.IsNullOrWhiteSpace(p.Note)) blocks.Add(P(p.Note!));
                if (p.End is { } end) marks.Add((n, end));
            }
        }

        Group("Errors", null, "No errors were identified.", p => p.Classification == WritingFindingClassifications.Error, always: true);
        Group("House style and acceptable alternatives",
            "These are not errors. A house-style point is the platform's own preference; an acceptable alternative is correct as written.",
            string.Empty,
            p => p.Classification is WritingFindingClassifications.HouseStyle or WritingFindingClassifications.AcceptableAlternative, always: false);
        Group("Verify against the handwriting",
            "These rest on a word the page read could not settle. Check the handwriting before treating any of them as the candidate's error.",
            string.Empty,
            p => p.Classification == WritingFindingClassifications.VerifyTranscription, always: false);
        return marks;
    }

    private static int CountWords(string? text) => (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    /// <summary>The plain label of a case-note line's coverage status.</summary>
    public static string FactStatusLabel(string? status) => status switch
    {
        "included_accurately" => "Included accurately",
        WritingFactMapService.StatusIncludedAltered => "Included, but altered",
        WritingFactMapService.StatusPartiallyIncluded => "Partly included",
        "missing" => "Missing",
        "not_required" => "Not required",
        "irrelevant" => "Included, but not relevant",
        "invented" => "Not in the case notes",
        _ => string.IsNullOrWhiteSpace(status) ? "Not recorded" : status.Replace('_', ' '),
    };

    private static void AddRuleIds(List<AiccLibBlock> blocks, IReadOnlyList<string>? ruleIds)
    {
        if (ruleIds is null) return;
        blocks.Add(Kv("Rules in the prompt", ruleIds.Count == 0 ? "none recorded" : string.Join(", ", ruleIds)));
        blocks.Add(Kv("WA-05..WA-13 present", AiccWrOwnerRules.Line(ruleIds)));
    }

    private static void AddDetection(List<AiccLibBlock> blocks, AiccWrDetection? d)
    {
        if (d is null) return;
        var inv = CultureInfo.InvariantCulture;
        static string By(string source) => source == AiccWrContextCheck.SourceModel ? "confirmed by a model check" : "found by the text check";
        blocks.Add(Kv("Detected profession", (d.Profession.Value ?? "none") + ", " + d.Profession.Level + " confidence (" + d.Profession.Confidence.ToString("0.##", inv) + "), " + By(d.Profession.Source)));
        blocks.Add(Kv("Detected letter type", d.LetterType.Label + " (" + d.LetterType.Code + "), " + d.LetterType.Level + " confidence (" + d.LetterType.Confidence.ToString("0.##", inv) + "), " + By(d.LetterType.Source)));
    }

    private static string WordGuide(int bodyWords, int guideMin, int guideMax)
        => bodyWords.ToString(CultureInfo.InvariantCulture) + ". The approximate guide is " + guideMin.ToString(CultureInfo.InvariantCulture) + " to "
           + guideMax.ToString(CultureInfo.InvariantCulture) + " words, for information only; length alone never changes a score.";

    private static string PageLine(AiccWrAssessPageMeta p)
    {
        var inv = CultureInfo.InvariantCulture;
        var reader = p.Source switch
        {
            "vision" => "the handwriting reader",
            "ocr" => "OCR",
            "pdf_text" => "the PDF's own text",
            "docx" => "the Word file's own text",
            "text" => "the text file",
            "typed" => "typed by the administrator",
            _ => "not recorded",
        };
        var line = "Page " + p.Page.ToString(inv) + (string.IsNullOrWhiteSpace(p.FileName) ? string.Empty : " (" + p.FileName + ")") + ": " + reader
                   + ", outcome " + (p.Reason ?? "not recorded") + ", " + p.Words.ToString(inv) + " words, " + p.UncertainCount.ToString(inv) + " uncertain mark(s)";
        if (p.Bytes > 0) line += ", " + (p.Bytes / 1024.0).ToString("0.#", inv) + " KB";
        if (!string.IsNullOrWhiteSpace(p.Sha256)) line += ", SHA-256 " + p.Sha256;
        if (p.CostUsd > 0) line += ", about $" + AiccSpend.Usd(p.CostUsd);
        return line + (p.Edited ? ", text corrected by hand afterwards." : ".");
    }

    private static void AddLetterSections(List<AiccLibBlock> blocks, AiccWrAssessView view, string markedLetter)
    {
        blocks.Add(H1("Letter with numbered points"));
        blocks.Add(P("Each [n] marks the words the numbered point above refers to."));
        foreach (var paragraph in markedLetter.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)) blocks.Add(P(paragraph));

        var source = view.Input.Source;
        if (source is { OcrText.Length: > 0 })
        {
            blocks.Add(H1("Text as read from the photos (OCR)"));
            var files = source.Files is { Count: > 0 } ? string.Join(", ", source.Files) : "the uploaded pages";
            blocks.Add(P($"Read from {files} ({source.Pages} page(s)). {(source.OcrEdited ? "The text was corrected by hand before it was assessed, so the letter above can differ from this." : "The text was assessed as read.")}"));
            // What the reader returned beside what was assessed: a large gain means the administrator typed in lines the reader missed (W-05).
            var ocrWords = CountWords(source.OcrText);
            var confirmedWords = CountWords(view.Input.LetterText);
            var delta = confirmedWords - ocrWords;
            blocks.Add(Kv("OCR words", ocrWords.ToString(CultureInfo.InvariantCulture) + " -> confirmed " + confirmedWords.ToString(CultureInfo.InvariantCulture)
                + " (" + (delta >= 0 ? "+" : string.Empty) + delta.ToString(CultureInfo.InvariantCulture) + ")"));
            foreach (var paragraph in source.OcrText.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)) blocks.Add(P(paragraph));
        }

        if (view.Input.PageReads is { Count: > 0 } reads)
        {
            blocks.Add(H1("Pages read"));
            blocks.Add(P(view.Input.TranscriptConfirmed
                ? "The administrator confirmed the transcript against the pages before the assessment. The pages themselves are not stored: only the records below."
                : "The pages themselves are not stored: only the records below."));
            blocks.AddRange(reads.Select(p => Li(PageLine(p))));
        }

        // The cost is the report's footer. A test stored before costs were recorded has none.
        if (view.Cost is { } cost)
        {
            blocks.Add(H1("Cost"));
            blocks.Add(Kv("Estimate shown before the run", "$" + AiccSpend.Usd(cost.EstimateUsd) + (string.IsNullOrWhiteSpace(cost.EstimateBasis) ? string.Empty : " (" + cost.EstimateBasis + ")")));
            blocks.Add(Kv("Actual cost of the assessment", cost.ActualUsd is { } actual ? "$" + AiccSpend.Usd(actual) : "recorded in AI usage for this run"));
            if (!string.IsNullOrWhiteSpace(cost.ActualBasis)) blocks.Add(P(cost.ActualBasis!));
            if (cost.PageReadsUsd > 0) blocks.Add(Kv("Page reads of this letter", "about $" + AiccSpend.Usd(cost.PageReadsUsd) + " (from the ledger)"));
        }
    }

    private static void AddLinkedTask(List<AiccLibBlock> blocks, AiccWrAssessInput input)
    {
        if (string.IsNullOrWhiteSpace(input.LinkedTaskId)) return;
        blocks.Add(Kv("Platform task", (input.LinkedTaskTitle ?? "untitled") + (string.IsNullOrWhiteSpace(input.LinkedTaskCode) ? string.Empty : " (" + input.LinkedTaskCode + ")") + ", id " + input.LinkedTaskId));
        blocks.Add(P("The task and the case notes below are the platform task's stored ones. Its Model Answer was not read."));
        if (!string.IsNullOrWhiteSpace(input.WriterRole)) blocks.Add(Kv("Writer", input.WriterRole!));
    }

    private static AiccLibRenderDoc BuildFull(AiccWrAssessView view)
    {
        var r = view.Result!;
        var inv = CultureInfo.InvariantCulture;
        var blocks = new List<AiccLibBlock>
        {
            new(AiccLibBlockKinds.Title, "Writing Assessment Report"),
            new(AiccLibBlockKinds.Subtitle, $"{r.Profession} - {r.LetterType} - assessed {r.AssessedAt.ToString("d MMMM yyyy, HH:mm 'UTC'", inv)}" + (view.Label is { Length: > 0 } ? $" - {view.Label}" : string.Empty)),
            H1("Result"),
            Kv("Writing Assessment Score", $"{r.EstimatedScaledScore} / 500 (grade {r.GradeLetter})"),
            Kv("Raw total", $"{r.RawTotal} / {r.RawMax}"),
            Kv("350 pass anchor", r.MeetsPassAnchor ? "met" : "not met"),
            P(r.ReviewNote),
            H1("Criteria"),
        };
        foreach (var c in r.Criteria)
        {
            blocks.Add(H2($"{c.Label}: {c.Score} / {c.MaxScore}"));
            if (c.Strength.Length > 0) blocks.Add(Li("Strength: " + c.Strength));
            if (c.Limitation.Length > 0) blocks.Add(Li("Limitation: " + c.Limitation));
            if (c.Improvement.Length > 0) blocks.Add(Li("To improve: " + c.Improvement));
        }

        if (r.Priorities.Count > 0)
        {
            blocks.Add(H1("Areas for improvement"));
            blocks.AddRange(r.Priorities.Select(Li));
        }

        if (r.Strengths.Count > 0)
        {
            blocks.Add(H1("Strengths"));
            blocks.AddRange(r.Strengths.Select(Li));
        }

        var letter = view.Input.LetterText;
        var points = r.Findings.Where(f => !f.IsGroupedDuplicate)
            .Select(f => new Point(
                f.Category + " (" + f.Severity + ") - " + f.Criterion.Replace('_', ' '),
                f.Classification, f.RuleId ?? f.RuleSource, f.Quote, f.Correction, f.Message,
                string.IsNullOrWhiteSpace(f.SourceReference) ? f.Note : ((f.Note is { Length: > 0 } ? f.Note + " " : string.Empty) + "Case-note line: " + f.SourceReference + "."),
                AiccWrLetterMarker.ConfirmedEnd(letter, f.StartOffset, f.EndOffset, f.Quote)))
            .ToList();
        var marks = AddPoints(blocks, points);

        blocks.Add(H1("Case-note coverage"));
        blocks.AddRange(r.Facts.Select(f => Li($"{FactStatusLabel(f.CandidateStatus)}: {f.FactText} ({f.SourceReference})"
            + (f.CandidateStatus is WritingFactMapService.StatusIncludedAltered or WritingFactMapService.StatusPartiallyIncluded && !string.IsNullOrWhiteSpace(f.Explanation) ? " " + f.Explanation : string.Empty))));
        blocks.Add(H1("Word count (information only)"));
        blocks.Add(Kv("Total words", r.Words.TotalWords.ToString(inv)));
        blocks.Add(Kv("Body words", WordGuide(r.Words.BodyWords, r.Words.GuideMin, r.Words.GuideMax)));
        blocks.Add(P(r.Words.Convention));
        blocks.Add(H1("How this was assessed"));
        blocks.Add(Kv("Grading model", r.Versions.GradingModel));
        blocks.Add(Kv("Secondary review", r.ReviewStatus + (r.Versions.ReviewModel is { Length: > 0 } ? $" ({r.Versions.ReviewProvider} / {r.Versions.ReviewModel}, reviewer {r.Versions.ReviewerVersion})" : string.Empty)));
        if (r.Primary is { } primary)
            blocks.Add(Kv("Primary grade before the review", $"{primary.RawTotal} / {r.RawMax} raw, {primary.EstimatedScaledScore} / 500, {primary.Findings.Count} finding(s)"));
        blocks.Add(Kv("Rulebook version", $"{r.Versions.RulebookVersion} ({r.Versions.RulebookRulesApplied} rules applied)"));
        blocks.Add(Kv("Rule pack", r.Versions.RulePackVersion));
        if (!string.IsNullOrWhiteSpace(r.Versions.CanonVersion)) blocks.Add(Kv("Canon version", r.Versions.CanonVersion!));
        if (!string.IsNullOrWhiteSpace(r.Versions.HouseStyleVersion)) blocks.Add(Kv("House style and valid-wording rules", r.Versions.HouseStyleVersion!));
        if (!string.IsNullOrWhiteSpace(r.Versions.RuleProvenanceVersion)) blocks.Add(Kv("Rule provenance register", r.Versions.RuleProvenanceVersion!));
        AddRuleIds(blocks, r.Versions.RuleIds);
        AddDetection(blocks, view.Detection);
        blocks.Add(P(r.Versions.Method));
        blocks.AddRange(r.Notes.Select(Li));
        blocks.Add(H1("Task and case notes"));
        AddLinkedTask(blocks, view.Input);
        blocks.Add(P(view.Input.TaskText));
        var line = 0;
        foreach (var note in view.Input.CaseNotes.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)) blocks.Add(Li($"{++line}. {note}"));
        AddLetterSections(blocks, view, AiccWrLetterMarker.Mark(letter, marks));

        return new AiccLibRenderDoc("Writing Assessment Report", $"{r.Profession} {r.LetterType}", "writing assessment, correction report", blocks);
    }

    private static string StatusLabel(string status) => status switch
    {
        AiccWrLetterOnlyAssessor.StatusAssessed => "assessed",
        AiccWrLetterOnlyAssessor.StatusProvisional => "provisional",
        _ => "Not assessed: no case notes",
    };

    private static AiccLibRenderDoc BuildLetterOnly(AiccWrAssessView view)
    {
        var r = view.LetterOnly!;
        var inv = CultureInfo.InvariantCulture;
        var blocks = new List<AiccLibBlock>
        {
            new(AiccLibBlockKinds.Title, "Writing Letter Assessment (letter only)"),
            new(AiccLibBlockKinds.Subtitle, $"{r.Profession} - {r.LetterType} - assessed {r.AssessedAt.ToString("d MMMM yyyy, HH:mm 'UTC'", inv)}" + (view.Label is { Length: > 0 } ? $" - {view.Label}" : string.Empty)),
            H1("Result"),
            Kv("Assessment", "Letter only: no case notes were supplied"),
            P(r.ScoreStatement),
            H1("What the letter appears to be"),
        };
        if (r.Detection is { } d) blocks.Add(Kv("Letter type", $"{d.Label} ({d.Code}), {d.Level} confidence ({d.Confidence.ToString("0.##", inv)})"));
        else blocks.Add(Kv("Letter type", r.LetterType));
        if (r.IdentifiedPurpose.Length > 0) blocks.Add(Kv("Purpose shown by the letter", r.IdentifiedPurpose));

        blocks.Add(H1("Criteria (quality levels, not scores)"));
        foreach (var c in r.Criteria)
        {
            blocks.Add(H2($"{c.Label}: {StatusLabel(c.Status)}" + (c.Level is { Length: > 0 } ? $", {c.Level}" : string.Empty)));
            if (c.Status == AiccWrLetterOnlyAssessor.StatusUnavailable)
            {
                blocks.Add(Li(c.Note));
                continue;
            }

            if (c.Strength.Length > 0) blocks.Add(Li("Strength: " + c.Strength));
            if (c.Limitation.Length > 0) blocks.Add(Li("Limitation: " + c.Limitation));
            if (c.Improvement.Length > 0) blocks.Add(Li("To improve: " + c.Improvement));
            if (c.Note.Length > 0) blocks.Add(Li("Note: " + c.Note));
        }

        var used = new HashSet<int>();
        var letter = view.Input.LetterText;
        var points = r.Findings
            .Select(f => new Point(
                f.Category + " (" + f.Severity + ")" + (f.Criterion.Length > 0 ? " - " + f.Criterion.Replace('_', ' ') : string.Empty),
                f.Classification, f.RuleId, f.Quote, f.Correction, f.Why, f.Note,
                AiccWrLetterMarker.FindEnd(letter, f.Quote, used)))
            .ToList();
        var marks = AddPoints(blocks, points);

        blocks.Add(H1("Layout checks"));
        // The length of the body is information only (owner rule WA-08), also on a test stored before the row carried that mark.
        blocks.AddRange(r.Layout.Select(c => Li((c.Info || c.Check == "Body length" ? "Information" : c.Ok ? "OK" : "Check") + ": " + c.Check + " - " + c.Detail)));
        if (r.Organisation.Count > 0)
        {
            blocks.Add(H1("Organisation"));
            blocks.AddRange(r.Organisation.Select(Li));
        }

        if (r.Genre.Count > 0)
        {
            blocks.Add(H1("Genre and style"));
            blocks.AddRange(r.Genre.Select(Li));
        }

        blocks.Add(H1("Word count (information only)"));
        blocks.Add(Kv("Total words", r.Words.TotalWords.ToString(inv)));
        blocks.Add(Kv("Body words", WordGuide(r.Words.BodyWords, r.Words.GuideMin, r.Words.GuideMax)));
        blocks.Add(P(r.Words.Convention));
        blocks.Add(H1("How this was assessed"));
        blocks.Add(Kv("Model", $"{r.Model.Provider} / {r.Model.Model}"));
        if (!string.IsNullOrWhiteSpace(r.PromptVersion)) blocks.Add(Kv("Letter-only instructions", r.PromptVersion!));
        if (!string.IsNullOrWhiteSpace(r.HouseStyleVersion)) blocks.Add(Kv("House style and valid-wording rules", r.HouseStyleVersion!));
        if (!string.IsNullOrWhiteSpace(r.RulebookVersion)) blocks.Add(Kv("Rulebook version", r.RulebookVersion!));
        AddRuleIds(blocks, r.RuleIds);
        AddDetection(blocks, view.Detection);
        blocks.AddRange(r.Notes.Select(Li));
        if (!string.IsNullOrWhiteSpace(view.Input.TaskText))
        {
            blocks.Add(H1("Task"));
            blocks.Add(P(view.Input.TaskText));
        }

        AddLetterSections(blocks, view, AiccWrLetterMarker.Mark(letter, marks));

        return new AiccLibRenderDoc("Writing Letter Assessment (letter only)", $"{r.Profession} {r.LetterType}", "writing assessment, letter only, correction report", blocks);
    }
}

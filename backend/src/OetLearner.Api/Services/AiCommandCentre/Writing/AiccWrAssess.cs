using System.Globalization;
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
}

/// <summary>What an administrator types, pastes or imports for one letter test.</summary>
public sealed record AiccWrAssessInput(string Profession, string LetterType, string TaskText, string CaseNotes, string LetterText, string? TodayDate, string? Label);

public sealed record AiccWrAssessRow(string Id, string Status, string? Label, string Profession, string LetterType, int? Score, string? Grade, string? Error, DateTimeOffset CreatedAt);

public sealed record AiccWrAssessView(
    string Id, string Status, string? Label, AiccWrAssessInput Input, WritingLetterAssessmentResult? Result, string? Error,
    string CreatedBy, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed record AiccWrAssessFile(byte[] Bytes, string ContentType, string FileName);

public interface IAiccWrAssessService
{
    Task<AiccWrAssessRow> StartAsync(AiccWrAssessInput input, AiccActor actor, CancellationToken ct);
    Task<AiccWrAssessView> GetAsync(string id, CancellationToken ct);
    Task<IReadOnlyList<AiccWrAssessRow>> ListAsync(int take, CancellationToken ct);
    Task DeleteAsync(string id, AiccActor actor, CancellationToken ct);
    Task<AiccWrAssessFile> ReportAsync(string id, string format, CancellationToken ct);
}

/// <summary>
/// The admin letter test: queue it, read it, download its report. The assessment itself runs in the ai-worker (<see cref="AiccWrAssessWorker"/>)
/// through <see cref="IWritingSubmissionEvaluationPipeline.AssessLetterAsync"/>, so a grading run of several minutes never sits inside a web
/// request. Everything is stored as one <see cref="AiccDocument"/>; no candidate table is read or written.
/// </summary>
public sealed class AiccWrAssessService(
    LearnerDbContext db, IAiccTransaction tx, IAiccAuditService audit, IWritingAssessmentPreflightService preflight) : IAiccWrAssessService
{
    private static string Clean(string? value, int max)
    {
        var text = (value ?? string.Empty).Trim();
        return text.Length > max ? text[..max] : text;
    }

    public async Task<AiccWrAssessRow> StartAsync(AiccWrAssessInput input, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Assessing a letter needs the Content Editor role.");
        var clean = new AiccWrAssessInput(
            Clean(input.Profession, 64), Clean(input.LetterType, 16), (input.TaskText ?? string.Empty).Trim(), (input.CaseNotes ?? string.Empty).Trim(),
            (input.LetterText ?? string.Empty).Trim(), string.IsNullOrWhiteSpace(input.TodayDate) ? null : Clean(input.TodayDate, 40), string.IsNullOrWhiteSpace(input.Label) ? null : Clean(input.Label, 120));
        if (clean.Profession.Length == 0) throw ApiException.Validation("writing_assess_profession_required", "Choose the profession.");
        if (clean.LetterType.Length == 0) throw ApiException.Validation("writing_assess_letter_type_required", "Choose the letter type.");
        if (clean.TaskText.Length == 0) throw ApiException.Validation("writing_assess_task_required", "Enter the writing task the candidate was given.");
        if (clean.CaseNotes.Length == 0) throw ApiException.Validation("writing_assess_notes_required", "Enter the case notes. The assessment is made against them only.");
        if (clean.LetterText.Length == 0) throw ApiException.Validation("writing_assess_letter_required", "Paste or upload the candidate's letter.");
        var size = clean.TaskText.Length + clean.CaseNotes.Length + clean.LetterText.Length;
        if (size > Tunables.AiccWrAssessMaxInputChars.Value)
            throw ApiException.Validation("writing_assess_too_large", $"The task, case notes and letter together are longer than {Tunables.AiccWrAssessMaxInputChars.Value} characters (a setting).");
        var words = clean.LetterText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        if (words > 400) throw ApiException.Validation("writing_submission_too_long", $"The letter has {words} words; OET Writing has a 400-word ceiling.");

        // The same gate candidate grading applies, so an unsupported profession or an unreleased rule pack is refused now, before a job exists.
        var gate = await preflight.ValidateInputsAsync(Guid.NewGuid(), Guid.Empty, clean.Profession, clean.LetterType, clean.TaskText, clean.CaseNotes, clean.TodayDate, false, ct);
        if (!gate.CanScore)
        {
            var why = gate.MissingInputCodes.Concat(gate.ReleaseBlockCodes).ToList();
            throw ApiException.Conflict("writing_assess_not_gradable", "This task cannot be assessed: " + (why.Count == 0 ? gate.Status.ToString() : string.Join(", ", why)) + ".");
        }

        var now = AiccHash.NowMicros();
        var doc = new AiccDocument
        {
            Id = Guid.NewGuid().ToString("N"), Kind = AiccWrAssess.DocKind, RefId = null, Status = AiccWrAssess.Queued,
            BodyJson = JsonSupport.Serialize(new { input = clean, result = (object?)null, error = (string?)null }),
            CreatedBy = actor.Id, CreatedAt = now, UpdatedAt = now,
        };
        await tx.RunAsync(async () =>
        {
            db.AiccDocuments.Add(doc);
            await audit.AppendAsync(actor, "writing.letter_assessment_requested", AiccWrAssess.DocKind, doc.Id, null,
                new { profession = gate.Profession, letterType = gate.LetterType, words }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return Row(doc);
    }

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

    public async Task<AiccWrAssessFile> ReportAsync(string id, string format, CancellationToken ct)
    {
        var view = View(await Load(id, ct));
        if (view.Result is null) throw ApiException.Conflict("writing_assess_not_ready", "The assessment has not finished, so there is no report yet.");
        var slug = $"writing-assessment-{view.Result.Profession}-{view.Result.AssessedAt.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture)}";
        switch ((format ?? "pdf").ToLowerInvariant())
        {
            case "json":
                return new AiccWrAssessFile(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(view, new JsonSerializerOptions(JsonSupport.Options) { WriteIndented = true })), "application/json", slug + ".json");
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
        return new AiccWrAssessRow(d.Id, d.Status ?? string.Empty, view?.Label, view?.Input.Profession ?? string.Empty, view?.Input.LetterType ?? string.Empty,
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
            string? error = root.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            return new AiccWrAssessView(d.Id, d.Status ?? string.Empty, input.Label, input, result, error, d.CreatedBy, d.CreatedAt, d.UpdatedAt);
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
        string status;
        object? result = null;
        string? error = null;
        try
        {
            // Its own scope: the pipeline keeps its own context and a failed step must not leave anything tracked on this one.
            await using var run = scopes.CreateAsyncScope();
            var pipeline = run.ServiceProvider.GetRequiredService<IWritingSubmissionEvaluationPipeline>();
            var input = view.Input;
            result = await pipeline.AssessLetterAsync(
                new WritingLetterAssessmentRequest(input.Profession, input.LetterType, input.TaskText, input.CaseNotes, input.LetterText, input.TodayDate), doc.CreatedBy, ct);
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

        var body = JsonSupport.Serialize(new { input = view.Input, result, error });
        await db.AiccDocuments.Where(d => d.Id == next)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, status).SetProperty(d => d.BodyJson, body).SetProperty(d => d.UpdatedAt, AiccHash.NowMicros()), CancellationToken.None);
    }
}

/// <summary>The correction report as the shared export layer's neutral document, so the PDF and the editable document carry the same text.</summary>
internal static class AiccWrAssessReport
{
    private static AiccLibBlock H1(string text) => new(AiccLibBlockKinds.Heading1, text);
    private static AiccLibBlock H2(string text) => new(AiccLibBlockKinds.Heading2, text);
    private static AiccLibBlock P(string text) => new(AiccLibBlockKinds.Paragraph, text);
    private static AiccLibBlock Li(string text) => new(AiccLibBlockKinds.Bullet, text);
    private static AiccLibBlock Kv(string label, string value) => new(AiccLibBlockKinds.KeyValue, $"{label}: {value}", label.Length + 2);

    public static AiccLibRenderDoc Build(AiccWrAssessView view)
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

        var shown = r.Findings.Where(f => !f.IsGroupedDuplicate).ToList();
        blocks.Add(H1($"Mistakes and suggested corrections ({shown.Count})"));
        if (shown.Count == 0) blocks.Add(P("No mistakes were identified."));
        var n = 0;
        foreach (var f in shown)
        {
            n++;
            blocks.Add(H2($"{n}. {f.Category} ({f.Severity}) - {f.Criterion.Replace('_', ' ')}"));
            if (!string.IsNullOrWhiteSpace(f.Quote)) blocks.Add(Kv("Written", f.Quote!));
            if (!string.IsNullOrWhiteSpace(f.Correction)) blocks.Add(Kv("Suggested", f.Correction!));
            blocks.Add(P(f.Message));
        }

        blocks.Add(H1("Case-note coverage"));
        blocks.AddRange(r.Facts.Select(f => Li($"{f.CandidateStatus}: {f.FactText} ({f.SourceReference})")));
        blocks.Add(H1("Word count"));
        blocks.Add(Kv("Total words", r.Words.TotalWords.ToString(inv)));
        blocks.Add(Kv("Body words", $"{r.Words.BodyWords} (guide {r.Words.GuideMin} to {r.Words.GuideMax}: {(r.Words.BodyWithinGuide ? "within" : "outside")})"));
        blocks.Add(P(r.Words.Convention));
        blocks.Add(H1("How this was assessed"));
        blocks.Add(Kv("Grading model", r.Versions.GradingModel));
        blocks.Add(Kv("Secondary review", r.ReviewStatus + (r.Versions.ReviewModel is { Length: > 0 } ? $" ({r.Versions.ReviewProvider} / {r.Versions.ReviewModel}, reviewer {r.Versions.ReviewerVersion})" : string.Empty)));
        blocks.Add(Kv("Rulebook version", $"{r.Versions.RulebookVersion} ({r.Versions.RulebookRulesApplied} rules applied)"));
        blocks.Add(Kv("Rule pack", r.Versions.RulePackVersion));
        if (!string.IsNullOrWhiteSpace(r.Versions.CanonVersion)) blocks.Add(Kv("Canon version", r.Versions.CanonVersion!));
        blocks.Add(P(r.Versions.Method));
        blocks.AddRange(r.Notes.Select(Li));
        blocks.Add(H1("Task and case notes"));
        blocks.Add(P(view.Input.TaskText));
        var line = 0;
        foreach (var note in view.Input.CaseNotes.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)) blocks.Add(Li($"{++line}. {note}"));
        blocks.Add(H1("Letter assessed"));
        foreach (var paragraph in view.Input.LetterText.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)) blocks.Add(P(paragraph));

        return new AiccLibRenderDoc("Writing Assessment Report", $"{r.Profession} {r.LetterType}", "writing assessment, correction report", blocks);
    }
}

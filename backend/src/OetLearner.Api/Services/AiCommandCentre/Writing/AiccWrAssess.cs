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

/// <summary>What an administrator types, pastes or uploads for one letter test. Profession and letter type may be <c>auto</c>. Without case notes the test is a
/// letter-only assessment.</summary>
public sealed record AiccWrAssessInput(
    string Profession, string LetterType, string TaskText, string CaseNotes, string LetterText, string? TodayDate, string? Label, AiccWrAssessSource? Source = null);

public sealed record AiccWrAssessRow(string Id, string Status, string Mode, string? Label, string Profession, string LetterType, int? Score, string? Grade, string? Error, DateTimeOffset CreatedAt);

public sealed record AiccWrAssessView(
    string Id, string Status, string Mode, string? Label, AiccWrAssessInput Input, WritingLetterAssessmentResult? Result, AiccWrLetterOnlyResult? LetterOnly,
    AiccWrDetection? Detection, string? Error, string CreatedBy, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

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
}

/// <summary>
/// The admin letter test: queue it, read it, download its report. A test with case notes is a full assessment: it runs in the ai-worker (<see cref="AiccWrAssessWorker"/>)
/// through <see cref="IWritingSubmissionEvaluationPipeline.AssessLetterAsync"/>, the platform's own grader, so a grading run of several minutes never sits inside a web
/// request. A test without case notes is a letter-only assessment (<see cref="IAiccWrLetterOnlyAssessor"/>): language, organisation and genre are judged, Content is marked
/// unavailable and there is no overall score. Everything is stored as one <see cref="AiccDocument"/>; no candidate table is read or written.
/// </summary>
public sealed class AiccWrAssessService(
    LearnerDbContext db, IAiccTransaction tx, IAiccAuditService audit, IWritingAssessmentPreflightService preflight, IAiccWrLetterOnlyAssessor letterOnly) : IAiccWrAssessService
{
    public const string ModeFull = AiccWrLetterTypeDetector.ModeFull;
    public const string ModeLetterOnly = AiccWrLetterTypeDetector.ModeLetterOnly;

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
        return AiccWrLetterTypeDetector.Detect(Cut(taskText), Cut(caseNotes), Cut(letterText), Tunables.AiccWrProfessions.Value);
    }

    public async Task<AiccWrAssessRow> StartAsync(AiccWrAssessInput input, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Assessing a letter needs the Content Editor role.");
        var letter = (input.LetterText ?? string.Empty).Trim();
        var task = (input.TaskText ?? string.Empty).Trim();
        var notes = (input.CaseNotes ?? string.Empty).Trim();
        if (letter.Length == 0) throw ApiException.Validation("writing_assess_letter_required", "Paste or upload the candidate's letter.");
        var size = task.Length + notes.Length + letter.Length;
        if (size > Tunables.AiccWrAssessMaxInputChars.Value)
            throw ApiException.Validation("writing_assess_too_large", $"The task, case notes and letter together are longer than {Tunables.AiccWrAssessMaxInputChars.Value} characters (a setting).");
        var words = letter.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        if (words > 400) throw ApiException.Validation("writing_submission_too_long", $"The letter has {words} words; OET Writing has a 400-word ceiling.");

        var detection = AiccWrLetterTypeDetector.Detect(task, notes, letter, Tunables.AiccWrProfessions.Value);
        var mode = notes.Length == 0 ? ModeLetterOnly : ModeFull;
        if (mode == ModeFull && task.Length == 0)
            throw ApiException.Validation("writing_assess_task_required",
                "Enter the writing task the candidate was given. A full assessment needs it. To assess the letter on its own, leave the case notes empty.");

        // Auto means "work it out from the text". The choice is stored with the test, and the detection shows why.
        var professionName = AiccWrAssess.IsAuto(input.Profession)
            ? detection.Profession.Value ?? Tunables.AiccWrProfessions.Value.FirstOrDefault() ?? "Medicine"
            : Clean(input.Profession, 64);
        var profession = AiccWrContentReader.CanonicalProfession(professionName)
                         ?? throw ApiException.Validation("writing_assess_profession_invalid", $"'{professionName}' is not a profession the platform rulebooks know.");
        string letterType;
        if (AiccWrAssess.IsAuto(input.LetterType)) letterType = detection.LetterType.Code;
        else if (WritingLetterTypeTaxonomy.IsValidCatalogueLetterType(input.LetterType)) letterType = WritingLetterTypeTaxonomy.NormalizeCatalogueLetterType(input.LetterType);
        else throw ApiException.Validation("writing_assess_letter_type_invalid", "Choose a letter type: LT-RR, LT-UR, LT-DG, LT-TR, LT-NM or LT-OT, or leave it on Auto.");

        var clean = new AiccWrAssessInput(
            profession, letterType, task, notes, letter, string.IsNullOrWhiteSpace(input.TodayDate) ? null : Clean(input.TodayDate, 40),
            string.IsNullOrWhiteSpace(input.Label) ? null : Clean(input.Label, 120), CleanSource(input.Source));

        if (mode == ModeFull)
        {
            // The same gate candidate grading applies, so an unsupported profession or an unreleased rule pack is refused now, before a job exists.
            var gate = await preflight.ValidateInputsAsync(Guid.NewGuid(), Guid.Empty, clean.Profession, clean.LetterType, clean.TaskText, clean.CaseNotes, clean.TodayDate, false, ct);
            if (!gate.CanScore)
            {
                var why = gate.MissingInputCodes.Concat(gate.ReleaseBlockCodes).ToList();
                throw ApiException.Conflict("writing_assess_not_gradable", "This task cannot be assessed: " + (why.Count == 0 ? gate.Status.ToString() : string.Join(", ", why)) + ".");
            }
        }
        else
        {
            // A letter-only assessment is a model call: the owner hears the exact reason now (a switch, a provider, the daily limit), not from a failed background job.
            await letterOnly.PreflightAsync(ct);
        }

        var now = AiccHash.NowMicros();
        var doc = new AiccDocument
        {
            Id = Guid.NewGuid().ToString("N"), Kind = AiccWrAssess.DocKind, RefId = null, Status = AiccWrAssess.Queued,
            BodyJson = Body(clean, mode, detection, null, null, null),
            CreatedBy = actor.Id, CreatedAt = now, UpdatedAt = now,
        };
        await tx.RunAsync(async () =>
        {
            db.AiccDocuments.Add(doc);
            await audit.AppendAsync(actor, "writing.letter_assessment_requested", AiccWrAssess.DocKind, doc.Id, null,
                new
                {
                    profession, letterType, mode, words, autoProfession = AiccWrAssess.IsAuto(input.Profession), autoLetterType = AiccWrAssess.IsAuto(input.LetterType),
                    sourceFiles = clean.Source?.Files?.Count ?? 0, sourcePages = clean.Source?.Pages ?? 0,
                }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return Row(doc);
    }

    private static AiccWrAssessSource? CleanSource(AiccWrAssessSource? source)
    {
        if (source is null) return null;
        var files = (source.Files ?? []).Select(f => Clean(f, 200)).Where(f => f.Length > 0).Take(100).ToList();
        var ocr = string.IsNullOrWhiteSpace(source.OcrText) ? null : Clean(source.OcrText, 30_000);
        return new AiccWrAssessSource(files, Math.Clamp(source.Pages, 0, 1000), ocr, source.OcrEdited);
    }

    /// <summary>The stored body of one test. Written by the service when a test starts and by the worker when it finishes, so the shape is defined once.</summary>
    internal static string Body(AiccWrAssessInput input, string mode, AiccWrDetection? detection, object? result, object? letterOnlyResult, string? error)
        => JsonSupport.Serialize(new { input, mode, detection, result, letterOnly = letterOnlyResult, error });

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
            // A test stored before letter-only existed has no mode: it was always a full assessment.
            var mode = root.TryGetProperty("mode", out var m) && m.ValueKind == JsonValueKind.String && m.GetString() == ModeLetterOnly ? ModeLetterOnly : ModeFull;
            string? error = root.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            return new AiccWrAssessView(d.Id, d.Status ?? string.Empty, mode, input.Label, input, result, only, detection, error, d.CreatedBy, d.CreatedAt, d.UpdatedAt);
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
        WritingLetterAssessmentResult? result = null;
        AiccWrLetterOnlyResult? letterOnlyResult = null;
        string? error = null;
        try
        {
            // Its own scope: the pipeline keeps its own context and a failed step must not leave anything tracked on this one.
            await using var run = scopes.CreateAsyncScope();
            var input = view.Input;
            if (view.Mode == AiccWrAssessService.ModeLetterOnly)
            {
                var assessor = run.ServiceProvider.GetRequiredService<IAiccWrLetterOnlyAssessor>();
                letterOnlyResult = await assessor.AssessAsync(doc.Id, input, view.Detection?.LetterType, doc.CreatedBy, ct);
            }
            else
            {
                var pipeline = run.ServiceProvider.GetRequiredService<IWritingSubmissionEvaluationPipeline>();
                result = await pipeline.AssessLetterAsync(
                    new WritingLetterAssessmentRequest(input.Profession, input.LetterType, input.TaskText, input.CaseNotes, input.LetterText, input.TodayDate), doc.CreatedBy, ct);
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

        var body = AiccWrAssessService.Body(view.Input, view.Mode, view.Detection, result, letterOnlyResult, error);
        await db.AiccDocuments.Where(d => d.Id == next)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, status).SetProperty(d => d.BodyJson, body).SetProperty(d => d.UpdatedAt, AiccHash.NowMicros()), CancellationToken.None);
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

    public static AiccLibRenderDoc Build(AiccWrAssessView view)
        => view.Result is not null ? BuildFull(view) : BuildLetterOnly(view);

    private static void AddLetterSections(List<AiccLibBlock> blocks, AiccWrAssessView view, string markedLetter)
    {
        blocks.Add(H1("Letter with numbered corrections"));
        blocks.Add(P("Each [n] marks the words the numbered correction above refers to."));
        foreach (var paragraph in markedLetter.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)) blocks.Add(P(paragraph));

        var source = view.Input.Source;
        if (source is { OcrText.Length: > 0 })
        {
            blocks.Add(H1("Text as read from the photos (OCR)"));
            var files = source.Files is { Count: > 0 } ? string.Join(", ", source.Files) : "the uploaded pages";
            blocks.Add(P($"Read from {files} ({source.Pages} page(s)). {(source.OcrEdited ? "The text was corrected by hand before it was assessed, so the letter above can differ from this." : "The text was assessed as read.")}"));
            foreach (var paragraph in source.OcrText.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)) blocks.Add(P(paragraph));
        }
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

        var shown = r.Findings.Where(f => !f.IsGroupedDuplicate).ToList();
        blocks.Add(H1($"Mistakes and suggested corrections ({shown.Count})"));
        if (shown.Count == 0) blocks.Add(P("No mistakes were identified."));
        var n = 0;
        var marks = new List<(int N, int End)>();
        var letter = view.Input.LetterText;
        foreach (var f in shown)
        {
            n++;
            blocks.Add(H2($"{n}. {f.Category} ({f.Severity}) - {f.Criterion.Replace('_', ' ')}"));
            if (!string.IsNullOrWhiteSpace(f.Quote)) blocks.Add(Kv("Written", f.Quote!));
            if (!string.IsNullOrWhiteSpace(f.Correction)) blocks.Add(Kv("Suggested", f.Correction!));
            blocks.Add(P(f.Message));
            if (AiccWrLetterMarker.ConfirmedEnd(letter, f.StartOffset, f.EndOffset, f.Quote) is { } end) marks.Add((n, end));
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
        AddLetterSections(blocks, view, AiccWrLetterMarker.Mark(letter, marks));

        return new AiccLibRenderDoc("Writing Assessment Report", $"{r.Profession} {r.LetterType}", "writing assessment, correction report", blocks);
    }

    private static string StatusLabel(string status) => status switch
    {
        AiccWrLetterOnlyAssessor.StatusAssessed => "assessed",
        AiccWrLetterOnlyAssessor.StatusProvisional => "provisional",
        _ => "not assessed",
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

        blocks.Add(H1("Criteria"));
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

        blocks.Add(H1($"Mistakes and suggested corrections ({r.Findings.Count})"));
        if (r.Findings.Count == 0) blocks.Add(P("No mistakes were identified."));
        var n = 0;
        var marks = new List<(int N, int End)>();
        var used = new HashSet<int>();
        var letter = view.Input.LetterText;
        foreach (var f in r.Findings)
        {
            n++;
            blocks.Add(H2($"{n}. {f.Category} ({f.Severity})"));
            if (!string.IsNullOrWhiteSpace(f.Quote)) blocks.Add(Kv("Written", f.Quote!));
            if (!string.IsNullOrWhiteSpace(f.Correction)) blocks.Add(Kv("Suggested", f.Correction!));
            blocks.Add(P(f.Why));
            if (AiccWrLetterMarker.FindEnd(letter, f.Quote, used) is { } end) marks.Add((n, end));
        }

        blocks.Add(H1("Layout checks"));
        blocks.AddRange(r.Layout.Select(c => Li($"{(c.Ok ? "OK" : "Check")}: {c.Check} - {c.Detail}")));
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

        blocks.Add(H1("Word count"));
        blocks.Add(Kv("Total words", r.Words.TotalWords.ToString(inv)));
        blocks.Add(Kv("Body words", $"{r.Words.BodyWords} (guide {r.Words.GuideMin} to {r.Words.GuideMax}: {(r.Words.BodyWithinGuide ? "within" : "outside")})"));
        blocks.Add(P(r.Words.Convention));
        blocks.Add(H1("How this was assessed"));
        blocks.Add(Kv("Model", $"{r.Model.Provider} / {r.Model.Model}"));
        blocks.AddRange(r.Notes.Select(Li));
        AddLetterSections(blocks, view, AiccWrLetterMarker.Mark(letter, marks));

        return new AiccLibRenderDoc("Writing Letter Assessment (letter only)", $"{r.Profession} {r.LetterType}", "writing assessment, letter only, correction report", blocks);
    }
}

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Writing;

public sealed record WritingScenarioFilter(
    string? Profession,
    string? LetterType,
    string? SubDiscipline,
    int? Difficulty,
    bool? DiagnosticOnly,
    int Take = 20);

public sealed record WritingScenarioStructuredSentenceDto(int Ordinal, string SentenceText, string Relevance, string? Notes);

public sealed record WritingScenarioView(
    Guid Id,
    string Title,
    string LetterType,
    string Profession,
    string? SubDiscipline,
    IReadOnlyList<string> Topics,
    int Difficulty,
    IReadOnlyList<WritingScenarioStructuredSentenceDto> CaseNotesStructured,
    bool IsDiagnostic,
    string Status,
    DateTimeOffset CreatedAt,
    string? StimulusPdfMediaAssetId = null,
    // Candidate-facing task-screen fields (Addendum Rev8 §16): without them
    // the learner page could only show the PDF or "No task prompt available".
    string? TaskPromptMarkdown = null,
    IReadOnlyList<string>? FixedInstructions = null,
    int? ReadingTimeSeconds = null,
    int? WritingTimeSeconds = null,
    int? WordGuideMin = null,
    int? WordGuideMax = null,
    string? WriterRole = null,
    string? TodayDate = null,
    string? SimulationModes = null);

public interface IWritingScenarioService
{
    Task<IReadOnlyList<WritingScenarioView>> ListAsync(string userId, WritingScenarioFilter filter, CancellationToken ct);
    Task<WritingScenarioView?> GetAsync(string userId, Guid id, CancellationToken ct);

    /// <summary>
    /// Pre-charge gate for the learner eligibility endpoint (Addendum Rev8
    /// §16-§17): throws 404 <c>writing_scenario_not_found</c>, 409
    /// <c>writing_task_unavailable</c> (not published) or 409
    /// <c>writing_task_incomplete</c> (cannot render) so no credit is ever
    /// debited for a task the learner cannot open.
    /// </summary>
    Task EnsureCandidateStartableAsync(Guid id, CancellationToken ct, string? userId = null);
    Task<WritingScenarioView?> PickRandomAsync(string userId, WritingScenarioFilter filter, CancellationToken ct);
    Task<WritingScenarioView> CreateAsync(string userId, WritingScenarioView scenario, CancellationToken ct);
    Task<WritingScenarioView> UpdateAsync(string userId, Guid id, WritingScenarioView scenario, CancellationToken ct);
    Task<WritingScenarioView> ApproveAsync(string userId, Guid id, CancellationToken ct);

    // V2 endpoint contract adapters
    Task<WritingScenarioListResponse> ListScenariosAsync(string userId, string? profession, string? letterType, int? difficulty, bool? isDiagnostic, string? search, int page, int pageSize, CancellationToken ct, string? mode = null);
    Task<WritingScenarioResponse?> GetScenarioAsync(string userId, Guid id, CancellationToken ct);
    Task<WritingScenarioResponse?> GetRandomScenarioAsync(string userId, string? profession, string? letterType, CancellationToken ct);
    Task<WritingScenarioListResponse> AdminListScenariosAsync(string adminUserId, string? profession, string? letterType, string? status, string? search, int page, int pageSize, CancellationToken ct);
    Task<WritingScenarioResponse> AdminCreateScenarioAsync(string adminUserId, WritingScenarioUpsertRequest request, CancellationToken ct);
    Task<WritingScenarioResponse?> AdminGetScenarioAsync(string adminUserId, Guid id, CancellationToken ct);
    Task<WritingScenarioResponse?> AdminUpdateScenarioAsync(string adminUserId, Guid id, WritingScenarioUpsertRequest request, CancellationToken ct);
    Task<bool> AdminDeleteScenarioAsync(string adminUserId, Guid id, CancellationToken ct);
    Task<WritingScenarioResponse?> AdminApproveScenarioAsync(string adminUserId, Guid id, CancellationToken ct);
}

public sealed class WritingScenarioService(
    LearnerDbContext db,
    TimeProvider clock,
    OetLearner.Api.Services.AiAssistant.Indexing.IEmbeddingService? embeddingService = null,
    ILogger<WritingScenarioService>? logger = null) : IWritingScenarioService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // NOTE: ListAsync/GetAsync/PickRandomAsync below are the pre-V2 authoring
    // surface — reached only internally by CreateAsync/UpdateAsync/ApproveAsync
    // (admin content authoring; `userId` there is the AUTHOR, not a learner)
    // and by PickRandomAsync itself. They are never exposed to a learner
    // directly, so they deliberately do NOT apply the learner profession lock
    // (handoff item 2) — that would break an admin's own read-after-write. The
    // learner-reachable surface is the V2 adapters below
    // (ListScenariosAsync/GetScenarioAsync/GetRandomScenarioAsync), which do.
    public async Task<IReadOnlyList<WritingScenarioView>> ListAsync(string userId, WritingScenarioFilter filter, CancellationToken ct)
    {
        _ = userId;
        var query = db.WritingScenarios.AsNoTracking().Where(s => s.Status == "published");
        if (!string.IsNullOrWhiteSpace(filter.Profession)) query = query.Where(s => s.Profession.ToLower() == filter.Profession.ToLower());
        if (!string.IsNullOrWhiteSpace(filter.LetterType)) query = query.Where(s => s.LetterType == filter.LetterType);
        if (!string.IsNullOrWhiteSpace(filter.SubDiscipline)) query = query.Where(s => s.SubDiscipline == filter.SubDiscipline);
        if (filter.Difficulty is { } diff) query = query.Where(s => s.Difficulty == diff);
        if (filter.DiagnosticOnly == true) query = query.Where(s => s.IsDiagnostic);
        var rows = await query.OrderBy(s => s.Difficulty).ThenBy(s => s.Title).Take(filter.Take).ToListAsync(ct);
        var sentences = await LoadSentencesAsync(rows.Select(r => r.Id), ct);
        return rows.Select(r => ToView(r, (IReadOnlyList<WritingScenarioStructuredSentence>)(sentences.TryGetValue(r.Id, out var __ss) ? __ss : Array.Empty<WritingScenarioStructuredSentence>()))).ToList();
    }

    public async Task<WritingScenarioView?> GetAsync(string userId, Guid id, CancellationToken ct)
    {
        _ = userId;
        var row = await db.WritingScenarios.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct);
        if (row is null) return null;
        var sentences = await db.WritingScenarioStructuredSentences.AsNoTracking()
            .Where(s => s.ScenarioId == id)
            .OrderBy(s => s.Ordinal)
            .ToListAsync(ct);
        return ToView(row, sentences);
    }

    /// <summary>The caller's own registered profession, normalised (lower-case);
    /// empty when the learner has none set (never leaks another profession's
    /// content as a fallback).</summary>
    private async Task<string> GetLearnerProfessionAsync(string userId, CancellationToken ct)
        => (await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.ActiveProfessionId)
            .FirstOrDefaultAsync(ct) ?? string.Empty).Trim().ToLowerInvariant();

    public async Task<WritingScenarioView?> PickRandomAsync(string userId, WritingScenarioFilter filter, CancellationToken ct)
    {
        var list = await ListAsync(userId, filter, ct);
        if (list.Count == 0) return null;
        var rng = new Random(StableSeed(userId, clock.GetUtcNow().Date));
        return list[rng.Next(list.Count)];
    }

    public async Task<WritingScenarioView> CreateAsync(string userId, WritingScenarioView scenario, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        var now = clock.GetUtcNow();
        var entity = new WritingScenario
        {
            Id = Guid.NewGuid(),
            Title = scenario.Title,
            LetterType = scenario.LetterType,
            Profession = scenario.Profession,
            SubDiscipline = scenario.SubDiscipline,
            TopicsJson = JsonSerializer.Serialize(scenario.Topics ?? Array.Empty<string>(), JsonOptions),
            Difficulty = Math.Clamp(scenario.Difficulty, 1, 5),
            IsDiagnostic = scenario.IsDiagnostic,
            Status = "draft",
            AuthorId = userId,
            CreatedAt = now,
        };
        db.WritingScenarios.Add(entity);
        await PersistSentencesAsync(entity.Id, scenario.CaseNotesStructured, ct);
        WritingServiceHelpers.AddAuditEvent(db, clock, userId, "WritingScenario", entity.Id.ToString("D"), "writing.scenario.created", scenario.Title);
        await db.SaveChangesAsync(ct);
        // Best-effort exemplar embedding (writing.exemplar.embed.v1): the
        // shared IEmbeddingService calls POST /embeddings on the configured
        // provider (UBAG facade when the embedding BaseUrl points at it).
        await RefreshExemplarEmbeddingAsync(entity.Id, CancellationToken.None);
        return await GetAsync(userId, entity.Id, ct) ?? throw new InvalidOperationException("Scenario not found after create.");
    }

    public async Task<WritingScenarioView> UpdateAsync(string userId, Guid id, WritingScenarioView scenario, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        var entity = await db.WritingScenarios.FirstOrDefaultAsync(s => s.Id == id, ct)
            ?? throw ApiException.NotFound("writing_scenario_not_found", "Scenario was not found.");

        entity.Title = scenario.Title;
        entity.LetterType = scenario.LetterType;
        entity.Profession = scenario.Profession;
        entity.SubDiscipline = scenario.SubDiscipline;
        entity.TopicsJson = JsonSerializer.Serialize(scenario.Topics ?? Array.Empty<string>(), JsonOptions);
        entity.Difficulty = Math.Clamp(scenario.Difficulty, 1, 5);
        entity.IsDiagnostic = scenario.IsDiagnostic;
        entity.Version += 1;

        var existing = await db.WritingScenarioStructuredSentences
            .Where(s => s.ScenarioId == id)
            .ToListAsync(ct);
        db.WritingScenarioStructuredSentences.RemoveRange(existing);
        await PersistSentencesAsync(id, scenario.CaseNotesStructured, ct);
        WritingServiceHelpers.AddAuditEvent(db, clock, userId, "WritingScenario", id.ToString("D"), "writing.scenario.updated", scenario.Title);
        await db.SaveChangesAsync(ct);
        await RefreshExemplarEmbeddingAsync(id, CancellationToken.None);
        return (await GetAsync(userId, id, ct))!;
    }

    public async Task<WritingScenarioView> ApproveAsync(string userId, Guid id, CancellationToken ct)
    {
        var entity = await db.WritingScenarios.FirstOrDefaultAsync(s => s.Id == id, ct)
            ?? throw ApiException.NotFound("writing_scenario_not_found", "Scenario was not found.");
        // Legacy approve path enforces the same production-readiness gate as
        // the task authoring publish flow: a scenario must never become
        // candidate-visible when candidate grading cannot serve it. The
        // failure must surface to the admin here, not to the learner later.
        if (!string.IsNullOrWhiteSpace(entity.LetterType))
        {
            entity.LetterType = WritingLetterTypeTaxonomy.NormalizeCatalogueLetterType(entity.LetterType);
        }

        var blocking = await CollectPublishBlockersAsync(entity, ct);
        if (blocking.Count > 0)
        {
            throw ApiException.Validation(
                "writing_scenario_not_publish_ready",
                $"Scenario is not publish-ready: {string.Join(", ", blocking)}.");
        }

        entity.Status = "published";
        entity.ApprovedById = userId;
        entity.PublishedAt = clock.GetUtcNow();
        WritingServiceHelpers.AddAuditEvent(db, clock, userId, "WritingScenario", id.ToString("D"), "writing.scenario.approved", entity.Title);
        await db.SaveChangesAsync(ct);
        return (await GetAsync(userId, id, ct))!;
    }

    /// <summary>
    /// Publication blockers using the same resolvers as candidate grading
    /// (pack resolution, recipient/task interpretation, canonical inputs).
    /// Shared vocabulary with <c>WritingTaskAuthoringService</c> so the two
    /// publish paths can never disagree.
    /// </summary>
    private async Task<List<string>> CollectPublishBlockersAsync(WritingScenario entity, CancellationToken ct)
    {
        var blocking = new List<string>();
        if (string.IsNullOrWhiteSpace(entity.Title)) blocking.Add("title_required");
        if (string.IsNullOrWhiteSpace(entity.Profession)) blocking.Add("profession_required");
        if (string.IsNullOrWhiteSpace(entity.LetterType)) blocking.Add("letter_type_required");
        else if (!WritingLetterTypeTaxonomy.IsValidCatalogueLetterType(entity.LetterType))
            blocking.Add("letter_type_unsupported");
        if (string.IsNullOrWhiteSpace(entity.TaskPromptMarkdown)) blocking.Add("written_task_required");

        var sentences = await db.WritingScenarioStructuredSentences.AsNoTracking()
            .Where(x => x.ScenarioId == entity.Id)
            .OrderBy(x => x.Ordinal)
            .ToListAsync(ct);
        if (sentences.Count == 0) blocking.Add("case_notes_required");

        var rulebookResolvable = !string.IsNullOrWhiteSpace(entity.Profession)
            && RulebookProfessionParser.TryParse(entity.Profession, out _);
        if (!string.IsNullOrWhiteSpace(entity.Profession) && !rulebookResolvable)
            blocking.Add("rulebook_unresolvable");

        if (rulebookResolvable
            && !string.IsNullOrWhiteSpace(entity.LetterType)
            && WritingLetterTypeTaxonomy.IsValidCatalogueLetterType(entity.LetterType))
        {
            var pack = await WritingAssessmentPreflightService.ResolvePackForCatalogueAsync(
                db, entity.Profession, entity.LetterType, ct);
            if (pack is null) blocking.Add("profession_pack_unapproved");
        }

        if (!string.IsNullOrWhiteSpace(entity.TaskPromptMarkdown) && sentences.Count > 0)
        {
            var caseNotesText = string.Join("\n", sentences
                .Select(x => (x.SentenceText ?? string.Empty).Trim())
                .Where(x => x.Length > 0));
            var understanding = WritingTaskUnderstandingService.Understand(
                entity.TaskPromptMarkdown ?? string.Empty,
                caseNotesText,
                WritingLetterTypeTaxonomy.ToPackLetterType(entity.LetterType));
            if (string.Equals(understanding.RecipientCategory, "unknown", StringComparison.Ordinal))
                blocking.Add("recipient_unresolved");
            if (string.IsNullOrWhiteSpace(understanding.DiagnosisOrPlanEvidence))
                blocking.Add("diagnosis_or_request_unresolved");
            if (understanding.ConflictingEvidence)
                blocking.Add("task_classification_conflict");
        }

        // Rev8: "approved" means verified under the CURRENT validator version.
        var hasApprovedModelAnswer = await db.WritingTaskModelAnswers.AsNoTracking()
            .Where(a => a.ScenarioId == entity.Id)
            .AnyAsync(WritingTaskModelAnswerService.CandidateVisibleVerified, ct);
        if (!hasApprovedModelAnswer) blocking.Add("model_answer_not_approved");

        return blocking;
    }

    private async Task<Dictionary<Guid, List<WritingScenarioStructuredSentence>>> LoadSentencesAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.ToList();
        if (list.Count == 0) return new Dictionary<Guid, List<WritingScenarioStructuredSentence>>();
        // Single round-trip, grouped client-side: server-side GroupBy into a
        // dictionary is not translatable by all EF providers (notably the
        // InMemory test provider), while this shape works everywhere.
        var rows = await db.WritingScenarioStructuredSentences.AsNoTracking()
            .Where(s => list.Contains(s.ScenarioId))
            .OrderBy(s => s.Ordinal)
            .ToListAsync(ct);
        return rows
            .GroupBy(s => s.ScenarioId)
            .ToDictionary(g => g.Key, g => g.OrderBy(s => s.Ordinal).ToList());
    }

    private async Task PersistSentencesAsync(Guid scenarioId, IReadOnlyList<WritingScenarioStructuredSentenceDto> sentences, CancellationToken ct)
    {
        if (sentences.Count == 0) return;
        var now = clock.GetUtcNow();
        foreach (var s in sentences)
        {
            db.WritingScenarioStructuredSentences.Add(new WritingScenarioStructuredSentence
            {
                Id = Guid.NewGuid(),
                ScenarioId = scenarioId,
                Ordinal = s.Ordinal,
                SentenceText = s.SentenceText,
                RelevanceLabel = NormalizeRelevance(s.Relevance),
                Notes = s.Notes,
                CreatedAt = now,
            });
        }
        await Task.CompletedTask;
    }

    /// <summary>Best-effort refresh of the scenario's exemplar embedding row
    /// (<c>writing.exemplar.embed.v1</c>). Embeds the title + topics + case
    /// notes through the shared <see cref="IEmbeddingService"/> (which routes
    /// to the UBAG facade when the embedding BaseUrl points at it) and
    /// upserts the single <c>WritingScenarioEmbedding</c> row. Never throws:
    /// a missing/unconfigured embedding service only skips the refresh.</summary>
    private async Task RefreshExemplarEmbeddingAsync(Guid scenarioId, CancellationToken ct)
    {
        if (embeddingService is null) return;
        try
        {
            var scenario = await db.WritingScenarios.AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == scenarioId, ct);
            if (scenario is null) return;
            var sentences = await db.WritingScenarioStructuredSentences.AsNoTracking()
                .Where(s => s.ScenarioId == scenarioId)
                .OrderBy(s => s.Ordinal)
                .ToListAsync(ct);
            var text = BuildExemplarEmbeddingText(scenario, sentences);
            if (string.IsNullOrWhiteSpace(text)) return;

            // A SEMANTIC vector labelled with its model, or nothing: a hash vector would look
            // like an embedding and mean nothing. The embedding repair pass fills a missing row in.
            var label = OetLearner.Api.Services.Companion.CompanionIndexWriter.SemanticLabel(
                await embeddingService.TryGetSemanticModelAsync(ct));
            if (label is null) return;
            using var _purpose = OetLearner.Api.Services.AiAssistant.Indexing.EmbeddingPurpose.Begin(OetLearner.Api.Services.AiAssistant.Indexing.EmbeddingPurpose.WritingScenarioWrite);
            var embedded = await embeddingService.TryEmbedSemanticBatchAsync(new[] { text }, ct);
            if (embedded is null || embedded.Count != 1 || embedded[0] is not { Length: 1536 } vector) return;
            var existing = await db.WritingScenarioEmbeddings
                .FirstOrDefaultAsync(e => e.ScenarioId == scenarioId, ct);
            if (existing is null)
            {
                db.WritingScenarioEmbeddings.Add(new WritingScenarioEmbedding
                {
                    Id = Guid.NewGuid(),
                    ScenarioId = scenarioId,
                    ModelId = label,
                    Dimensions = vector.Length,
                    EmbeddingJson = JsonSerializer.Serialize(vector, JsonOptions),
                    Embedding = new Pgvector.Vector(vector),
                    CreatedAt = clock.GetUtcNow(),
                });
            }
            else
            {
                existing.EmbeddingJson = JsonSerializer.Serialize(vector, JsonOptions);
                existing.Embedding = new Pgvector.Vector(vector);
                existing.ModelId = label;
                existing.Dimensions = vector.Length;
            }
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // A provider timeout (TaskCanceledException) is not a caller cancellation: the scenario
            // row is already saved and this refresh is best-effort.
            logger?.LogDebug(ex, "Exemplar embedding refresh skipped for scenario {ScenarioId}.", scenarioId);
        }
    }

    /// <summary>
    /// The text the exemplar embedding is computed from (title, topics, case-note sentences).
    /// Shared with the embedding repair pass so a re-embed can never drift from a fresh one.
    /// </summary>
    internal static string BuildExemplarEmbeddingText(
        WritingScenario scenario,
        IReadOnlyList<WritingScenarioStructuredSentence> sentences)
    {
        var topics = SafeDeserializeList(scenario.TopicsJson);
        return string.Join("\n", new[]
        {
            scenario.Title,
            string.Join(", ", topics),
        }.Concat(sentences.Select(s => s.SentenceText))
            .Where(part => !string.IsNullOrWhiteSpace(part)));
    }

    private static WritingScenarioView ToView(WritingScenario row, IReadOnlyList<WritingScenarioStructuredSentence> sentences)
    {
        var topics = SafeDeserializeList(row.TopicsJson);
        return new WritingScenarioView(
            row.Id,
            row.Title,
            row.LetterType,
            row.Profession,
            row.SubDiscipline,
            topics,
            row.Difficulty,
            // A letter extracted into the stored notes (a model answer on page 4 of the source PDF) never reaches a candidate.
            WritingCaseNoteAnswerGuard.WithoutLeakedLetter(sentences, s => s.SentenceText)
                .Select(s => new WritingScenarioStructuredSentenceDto(s.Ordinal, s.SentenceText, s.RelevanceLabel, s.Notes)).ToList(),
            row.IsDiagnostic,
            row.Status,
            row.CreatedAt,
            row.StimulusPdfMediaAssetId,
            row.TaskPromptMarkdown,
            // Null/blank entries dropped: the task screen trims every line.
            SafeDeserializeList(row.FixedInstructionsJson).Where(line => !string.IsNullOrWhiteSpace(line)).ToList(),
            row.ReadingTimeSeconds,
            row.WritingTimeSeconds,
            row.WordGuideMin,
            row.WordGuideMax,
            row.WriterRole,
            row.TodayDate,
            row.SimulationModes);
    }

    /// <summary>
    /// The exact learner task-screen projection served by
    /// <c>GET /v1/writing/scenarios/{id}</c>. Shared with
    /// <see cref="WritingTaskLoadIntegrityService"/> so the load-integrity
    /// gate exercises the very code a candidate's page load runs.
    /// </summary>
    internal static WritingScenarioResponse ToLearnerResponse(
        WritingScenario row,
        IReadOnlyList<WritingScenarioStructuredSentence> sentences)
        => WritingV2ResponseMapper.ToResponse(ToView(row, sentences));

    /// <summary>
    /// A task can render for a candidate when it has something to read (the
    /// written prompt or the stimulus PDF) and at least one case-note
    /// sentence. Same rule the eligibility gate enforces before charging.
    /// </summary>
    internal static bool IsCandidateLoadable(string? taskPromptMarkdown, string? stimulusPdfMediaAssetId, int caseNoteSentenceCount)
        => (!string.IsNullOrWhiteSpace(taskPromptMarkdown) || !string.IsNullOrWhiteSpace(stimulusPdfMediaAssetId))
           && caseNoteSentenceCount > 0;

    private static string NormalizeRelevance(string? value)
        => (value ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "relevant" => "relevant",
            "maybe" => "maybe",
            "irrelevant" => "irrelevant",
            "omit" => "irrelevant",
            "essential" => "relevant",
            _ => "relevant",
        };

    private static IReadOnlyList<string> SafeDeserializeList(string json)
    {
        try { return JsonSerializer.Deserialize<List<string>>(json, JsonOptions) ?? []; }
        catch (JsonException) { return []; }
    }

    private static int StableSeed(string userId, DateTime date)
        => (userId ?? string.Empty).GetHashCode(StringComparison.Ordinal) ^ date.GetHashCode();

    // V2 endpoint adapters

    public async Task<WritingScenarioListResponse> ListScenariosAsync(string userId, string? profession, string? letterType, int? difficulty, bool? isDiagnostic, string? search, int page, int pageSize, CancellationToken ct, string? mode = null)
    {
        _ = profession; // CRITICAL SECURITY FIX (22 Sep 2026 handoff, item 2): a client-supplied
        // ?profession= used to be honoured as-is — always the caller's own now.
        // Fail CLOSED: an empty ownProfession (no account profession set yet)
        // must show nothing, never every profession's library.
        var ownProfession = await GetLearnerProfessionAsync(userId, ct);
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.WritingScenarios.AsNoTracking().Where(s => s.Status == "published" && s.Profession.ToLower() == ownProfession);
        // Owner handoff, 19 Dec 2026: show only the tasks offered in the learner's chosen practice format (Computer or Paper). A task created
        // before the mode column existed holds the default "both", so the two original modes keep their existing visibility.
        var chosenMode = (mode ?? string.Empty).Trim().ToLowerInvariant();
        if (chosenMode == "paper")
            query = query.Where(s => s.SimulationModes == "both" || s.SimulationModes == "paper");
        else if (chosenMode == "computer")
            query = query.Where(s => s.SimulationModes == "both" || s.SimulationModes == "computer" || s.SimulationModes == "");
        if (!string.IsNullOrWhiteSpace(letterType)) query = query.Where(s => s.LetterType == letterType);
        if (difficulty is { } diff) query = query.Where(s => s.Difficulty == diff);
        if (isDiagnostic == true) query = query.Where(s => s.IsDiagnostic);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var like = $"%{search}%";
            query = query.Where(s => EF.Functions.ILike(s.Title, like));
        }
        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(s => s.Difficulty).ThenBy(s => s.Title)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var sentences = await LoadSentencesAsync(rows.Select(r => r.Id), ct);
        var items = rows.Select(r => WritingV2ResponseMapper.ToResponse(ToView(r, (IReadOnlyList<WritingScenarioStructuredSentence>)(sentences.TryGetValue(r.Id, out var __ss) ? __ss : Array.Empty<WritingScenarioStructuredSentence>())))).ToList();
        return new WritingScenarioListResponse(items, total);
    }

    public async Task<WritingScenarioResponse?> GetScenarioAsync(string userId, Guid id, CancellationToken ct)
    {
        // Learner route only: a draft/archived task is invisible (404), same
        // as the library list. Admin reads use AdminGetScenarioAsync/GetAsync.
        var row = await db.WritingScenarios.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == id && s.Status == "published", ct);
        if (row is null) return null;
        // CRITICAL SECURITY FIX (22 Sep 2026 handoff, item 2): direct-id reads
        // (the task-screen deep link) had no profession check at all. Fail
        // CLOSED: no account profession set yet also 404s, same as a mismatch.
        var ownProfession = await GetLearnerProfessionAsync(userId, ct);
        if (!string.Equals(row.Profession, ownProfession, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        var sentences = await db.WritingScenarioStructuredSentences.AsNoTracking()
            .Where(s => s.ScenarioId == id)
            .OrderBy(s => s.Ordinal)
            .ToListAsync(ct);
        return ToLearnerResponse(row, sentences);
    }

    public async Task EnsureCandidateStartableAsync(Guid id, CancellationToken ct, string? userId = null)
    {
        var row = await db.WritingScenarios.AsNoTracking()
            .Where(s => s.Id == id)
            .Select(s => new { s.Status, s.TaskPromptMarkdown, s.StimulusPdfMediaAssetId })
            .FirstOrDefaultAsync(ct)
            ?? throw ApiException.NotFound("writing_scenario_not_found", "This writing task was not found.");
        // A draft stays closed to everyone except the accounts an admin names for QA (none by default).
        var qaDraft = row.Status == "draft" && userId is not null
            && Tunables.WritingQaDraftTaskUserIds.Value.Contains(userId, StringComparer.Ordinal);
        if (row.Status != "published" && !qaDraft)
        {
            throw ApiException.Conflict(
                "writing_task_unavailable",
                "This writing task is not available right now. Please choose another task.");
        }

        var sentenceCount = await db.WritingScenarioStructuredSentences.AsNoTracking()
            .CountAsync(s => s.ScenarioId == id, ct);
        if (!IsCandidateLoadable(row.TaskPromptMarkdown, row.StimulusPdfMediaAssetId, sentenceCount))
        {
            // Logged for admins; the candidate only sees controlled copy.
            logger?.LogWarning(
                "Writing scenario {ScenarioId} is published but not candidate-loadable (prompt={HasPrompt}, pdf={HasPdf}, caseNotes={CaseNotes}).",
                id, !string.IsNullOrWhiteSpace(row.TaskPromptMarkdown), !string.IsNullOrWhiteSpace(row.StimulusPdfMediaAssetId), sentenceCount);
            throw ApiException.Conflict(
                "writing_task_incomplete",
                "This writing task is being updated and cannot be opened yet. You have not been charged. Please choose another task.");
        }
    }

    public async Task<WritingScenarioResponse?> GetRandomScenarioAsync(string userId, string? profession, string? letterType, CancellationToken ct)
    {
        _ = profession; // CRITICAL SECURITY FIX (22 Sep 2026 handoff, item 2): a client-supplied
        // ?profession= used to be honoured as-is — always the caller's own now.
        // PickRandomAsync/ListAsync are the shared authoring surface and don't
        // apply this lock themselves (see their own doc comment), so this V2
        // learner endpoint applies it here instead. Fail CLOSED: no account
        // profession set yet returns null, same as a mismatch.
        var ownProfession = await GetLearnerProfessionAsync(userId, ct);
        if (string.IsNullOrWhiteSpace(ownProfession)) return null;
        var view = await PickRandomAsync(userId, new WritingScenarioFilter(ownProfession, letterType, null, null, null, 50), ct);
        return view is null ? null : WritingV2ResponseMapper.ToResponse(view);
    }

    public async Task<WritingScenarioListResponse> AdminListScenariosAsync(string adminUserId, string? profession, string? letterType, string? status, string? search, int page, int pageSize, CancellationToken ct)
    {
        _ = adminUserId;
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.WritingScenarios.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(profession)) query = query.Where(s => s.Profession.ToLower() == profession.ToLower());
        if (!string.IsNullOrWhiteSpace(letterType)) query = query.Where(s => s.LetterType == letterType);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(s => s.Status == status);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var like = $"%{search}%";
            query = query.Where(s => EF.Functions.ILike(s.Title, like));
        }
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(s => s.CreatedAt)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var sentences = await LoadSentencesAsync(rows.Select(r => r.Id), ct);
        var items = rows.Select(r => WritingV2ResponseMapper.ToResponse(ToView(r, (IReadOnlyList<WritingScenarioStructuredSentence>)(sentences.TryGetValue(r.Id, out var __ss) ? __ss : Array.Empty<WritingScenarioStructuredSentence>())))).ToList();
        return new WritingScenarioListResponse(items, total);
    }

    public async Task<WritingScenarioResponse> AdminCreateScenarioAsync(string adminUserId, WritingScenarioUpsertRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var view = ToScenarioView(Guid.Empty, request);
        var saved = await CreateAsync(adminUserId, view, ct);
        return WritingV2ResponseMapper.ToResponse(saved);
    }

    public async Task<WritingScenarioResponse?> AdminGetScenarioAsync(string adminUserId, Guid id, CancellationToken ct)
    {
        var view = await GetAsync(adminUserId, id, ct);
        return view is null ? null : WritingV2ResponseMapper.ToResponse(view);
    }

    public async Task<WritingScenarioResponse?> AdminUpdateScenarioAsync(string adminUserId, Guid id, WritingScenarioUpsertRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var existing = await db.WritingScenarios.AsNoTracking().AnyAsync(s => s.Id == id, ct);
        if (!existing) return null;
        var view = ToScenarioView(id, request);
        var saved = await UpdateAsync(adminUserId, id, view, ct);
        return WritingV2ResponseMapper.ToResponse(saved);
    }

    public async Task<bool> AdminDeleteScenarioAsync(string adminUserId, Guid id, CancellationToken ct)
    {
        var entity = await db.WritingScenarios.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (entity is null) return false;
        db.WritingScenarios.Remove(entity);
        WritingServiceHelpers.AddAuditEvent(db, clock, adminUserId, "WritingScenario", id.ToString("D"), "writing.scenario.deleted", entity.Title);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<WritingScenarioResponse?> AdminApproveScenarioAsync(string adminUserId, Guid id, CancellationToken ct)
    {
        var existing = await db.WritingScenarios.AsNoTracking().AnyAsync(s => s.Id == id, ct);
        if (!existing) return null;
        var saved = await ApproveAsync(adminUserId, id, ct);
        return WritingV2ResponseMapper.ToResponse(saved);
    }

    private static WritingScenarioView ToScenarioView(Guid id, WritingScenarioUpsertRequest req)
        => new(
            Id: id,
            Title: req.Title,
            // Catalogue taxonomy gate (see WritingLetterTypeTaxonomy): retired
            // Response (LT-RP) can never be persisted via this path; legacy or
            // unknown values fall back to Other Letters (LT-OT).
            LetterType: WritingLetterTypeTaxonomy.NormalizeCatalogueLetterTypeOrEmpty(req.LetterType),
            Profession: req.Profession,
            SubDiscipline: req.SubDiscipline,
            Topics: req.Topics ?? Array.Empty<string>(),
            Difficulty: req.Difficulty,
            CaseNotesStructured: (req.CaseNotesStructured ?? Array.Empty<WritingScenarioStructuredSentenceResponse>())
                .Select(s => new WritingScenarioStructuredSentenceDto(s.Index, s.Text, s.Relevance, null))
                .ToList(),
            IsDiagnostic: req.IsDiagnostic ?? false,
            Status: string.IsNullOrWhiteSpace(req.Status) ? "draft" : req.Status!,
            CreatedAt: DateTimeOffset.UtcNow);
}

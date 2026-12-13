using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

/// <summary>Common behaviour of the five generation steps: a refusal from a switch, the provider list or the daily limit is a plain, non-retryable
/// failure (nothing was spent), and a missing rulebook is reported as such. Anything else (a provider outage) is retried by the job service.</summary>
public abstract class AiccWrStepHandlerBase : IAiccStepHandler
{
    public abstract string StepName { get; }

    public async Task<AiccStepResult> ExecuteAsync(AiccStepContext context, CancellationToken ct)
    {
        try
        {
            return await RunAsync(context, ct);
        }
        catch (ApiException ex)
        {
            return new AiccStepResult(false, null, ex.Message, Retryable: ex.Retryable);
        }
        catch (Exception ex) when (ex is RulebookNotFoundException or PromptNotGroundedException)
        {
            return new AiccStepResult(false, null, $"No approved rulebook can ground this Writing generation: {ex.Message}", Retryable: false);
        }
    }

    private protected abstract Task<AiccStepResult> RunAsync(AiccStepContext ctx, CancellationToken ct);

    private protected static AiccWrModelConfig ConfigFor(AiccStepContext ctx, string? section = null)
        => AiccWrStepSupport.ConfigOf(ctx.Bundle, section)
           ?? throw ApiException.Conflict("aicc_bundle_no_model",
               "The pinned bundle does not name a provider and a model. Create a new bundle whose model configuration is {\"provider\":\"...\",\"model\":\"...\",\"reasoningEffort\":\"...\"}.");

    private protected static IReadOnlyList<string> ProblemLines(IEnumerable<AiccValidationIssue> issues)
        => issues.Select(i => $"{i.Anchor}: {AiccWrAnalyser.ToView(i).Explanation}").Take(12).ToList();

    private protected static string? Prop(JsonElement root, string name)
        => root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.Object or JsonValueKind.Array ? v.GetRawText() : null;

    /// <summary>Content assembled from the parts a step has so far, so the same analysis the validator runs can judge a model reply.</summary>
    private protected static string Assemble(AiccWrJobInput input, AiccWrState state, string? taskRaw = null, string? recipientRaw = null, string? notesRaw = null, string? modelAnswerRaw = null)
    {
        var o = new JsonObject
        {
            ["letterType"] = WritingLetterTypeTaxonomy.NormalizeCatalogueLetterType(input.LetterType),
            ["profession"] = input.Profession,
            ["setting"] = input.Setting,
        };
        void Put(string key, string? raw)
        {
            if (!string.IsNullOrWhiteSpace(raw)) o[key] = JsonNode.Parse(raw);
        }

        Put("recipient", recipientRaw ?? state.Raw("recipient"));
        Put("task", taskRaw ?? state.Raw("task"));
        Put("factSkeleton", state.Raw("skeleton"));
        Put("caseNotes", notesRaw ?? state.Raw("caseNotes"));
        Put("modelAnswer", modelAnswerRaw ?? state.Raw("modelAnswer"));
        return o.ToJsonString();
    }
}

// ── wr.skeleton: the fact skeleton (F01, WRITE-CN-01, WRITE-CN-02) ─────────────────────────────────

public sealed class AiccWrSkeletonStep(AiccWrStepSupport support) : AiccWrStepHandlerBase
{
    public override string StepName => AiccWrConstants.StepSkeleton;

    private protected override async Task<AiccStepResult> RunAsync(AiccStepContext ctx, CancellationToken ct)
    {
        var input = AiccWrPrompts.ReadInput(ctx.Job.InputJson);
        var state = AiccWrState.From(ctx);
        var cfg = ConfigFor(ctx);
        var prompt = AiccWrPrompts.Skeleton(input, ctx.Bundle.PromptText);
        var reply = await support.CallJsonAsync(ctx, AiccPurposes.Generation, "wr_skeleton", StepName, cfg, input, prompt, root => Check(root, input), ct);
        state.AddCall(StepName, reply);
        if (reply.Json is null || reply.Problems.Count > 0)
            return new AiccStepResult(false, null,
                "The fact skeleton still has problems after the bounded repair: " + string.Join(" | ", reply.Problems.Take(4)) + " Resume the job to try again.", Retryable: false);
        state.Set("skeleton", reply.Json);
        return new AiccStepResult(true, state.Output());
    }

    private static IReadOnlyList<string> Check(JsonElement root, AiccWrJobInput input)
    {
        var problems = new List<string>();
        foreach (var key in new[] { "patient", "letterDate", "events", "medications", "findings" })
            if (!root.TryGetProperty(key, out _)) problems.Add($"The reply has no '{key}'.");
        if (problems.Count > 0) return problems;

        var wrapped = "{\"factSkeleton\":" + root.GetRawText() + "}";
        var content = AiccWrContentReader.Read(wrapped);
        var issues = AiccWrFactSkeletonValidator.Validate(content.Skeleton, input.LetterType, input.Profession)
            .Where(i => i.Severity is AiccSeverities.Critical or AiccSeverities.High);
        problems.AddRange(ProblemLines(issues));
        return problems;
    }
}

// ── wr.case_notes: numbered case notes with author-intended relevance, plus the task and the recipient ─

public sealed class AiccWrCaseNotesStep(AiccWrStepSupport support, LearnerDbContext db) : AiccWrStepHandlerBase
{
    public override string StepName => AiccWrConstants.StepCaseNotes;

    private protected override async Task<AiccStepResult> RunAsync(AiccStepContext ctx, CancellationToken ct)
    {
        var input = AiccWrPrompts.ReadInput(ctx.Job.InputJson);
        var state = AiccWrState.From(ctx);
        var skeleton = state.Raw("skeleton") ?? throw ApiException.Conflict("aicc_step_state_missing", "The fact skeleton step has not produced a skeleton yet.");
        var cfg = ConfigFor(ctx);
        var references = await LoadReferencesAsync(input, ct);
        var prompt = AiccWrPrompts.CaseNotes(input, skeleton, ctx.Bundle.PromptText, references);
        var reply = await support.CallJsonAsync(ctx, AiccPurposes.Generation, "wr_case_notes", StepName, cfg, input, prompt, root => Check(root, input, state), ct);
        state.AddCall(StepName, reply);
        // Which published tasks were shown as a layout reference is part of the draft's record (the version's private _generation.referenceTaskIds).
        var referenceIds = new JsonArray();
        foreach (var reference in references) referenceIds.Add(reference.Id);
        state.Generation()["referenceTaskIds"] = referenceIds;
        if (reply.Json is null || reply.Problems.Count > 0)
            return new AiccStepResult(false, null,
                "The case notes still have problems after the bounded repair: " + string.Join(" | ", reply.Problems.Take(4)) + " Resume the job to try again.", Retryable: false);

        using var doc = JsonDocument.Parse(reply.Json);
        foreach (var key in new[] { "task", "recipient", "caseNotes" })
            state.Set(key, Prop(doc.RootElement, key)!);
        return new AiccStepResult(true, state.Output());
    }

    /// <summary>Up to <c>aicc.wr.reference_tasks_count</c> published platform Writing tasks of the same profession (the same letter type first), as a
    /// layout reference for the generator: each task's stored case notes and its writing task, cut to <c>aicc.wr.reference_task_max_chars</c>. Never a
    /// model answer: the stored notes pass through the platform's own answer guard, which removes a letter pasted into them. A read only: no model
    /// call, and nothing is shown when the switch is off or no published task of the profession has stored notes.</summary>
    private async Task<IReadOnlyList<AiccWrReferenceTask>> LoadReferencesAsync(AiccWrJobInput input, CancellationToken ct)
    {
        var count = Tunables.AiccWrReferenceTasksCount.Value;
        if (!Tunables.AiccWrReferenceTasksEnabled.Value || count <= 0) return [];
        var profession = AiccWrContentReader.CanonicalProfession(input.Profession);
        if (profession is null) return [];
        var letterType = WritingLetterTypeTaxonomy.NormalizeCatalogueLetterType(input.LetterType);

        var published = await db.WritingScenarios.AsNoTracking()
            .Where(s => s.Status == "published")
            .Select(s => new { s.Id, s.Title, s.Profession, s.LetterType, s.WriterRole, s.TaskPromptMarkdown })
            .ToListAsync(ct);
        // Stored profession names vary in case and spelling, so the rulebook's own parser decides which tasks are this profession.
        var pool = published.Where(s => AiccWrContentReader.CanonicalProfession(s.Profession) == profession).OrderBy(s => s.Id).ToList();
        var sameType = pool.Where(s => WritingLetterTypeTaxonomy.NormalizeCatalogueLetterType(s.LetterType) == letterType).ToList();
        // A batch rotates through the same-type tasks, so its items do not all imitate one layout.
        var start = sameType.Count == 0 ? 0 : (Math.Max(1, input.Index) - 1) % sameType.Count;
        var ordered = sameType.Skip(start).Concat(sameType.Take(start)).Concat(pool.Except(sameType)).Take(count + 3).ToList();

        var maxChars = Tunables.AiccWrReferenceTaskMaxChars.Value;
        var references = new List<AiccWrReferenceTask>();
        foreach (var task in ordered)
        {
            if (references.Count >= count) break;
            var rows = await db.WritingScenarioStructuredSentences.AsNoTracking()
                .Where(x => x.ScenarioId == task.Id)
                .OrderBy(x => x.Ordinal)
                .ToListAsync(ct);
            var lines = WritingCaseNoteAnswerGuard.WithoutLeakedLetter(rows, x => x.SentenceText)
                .Select(x => x.SentenceText.Trim()).Where(x => x.Length > 0).ToList();
            // A task whose notes live only in its PDF has no stored lines to show.
            if (lines.Count < 5) continue;
            var text = "Case notes:\n" + string.Join('\n', lines);
            var writingTask = string.Join(' ', new[] { task.WriterRole, task.TaskPromptMarkdown }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.Trim()));
            if (writingTask.Length > 0) text += "\n\nWriting task:\n" + writingTask;
            references.Add(new AiccWrReferenceTask(task.Id.ToString(), task.Title, task.LetterType, text.Length <= maxChars ? text : text[..maxChars]));
        }

        return references;
    }

    private static IReadOnlyList<string> Check(JsonElement root, AiccWrJobInput input, AiccWrState state)
    {
        var problems = new List<string>();
        var task = Prop(root, "task");
        var recipient = Prop(root, "recipient");
        var notes = Prop(root, "caseNotes");
        if (task is null) problems.Add("The reply has no 'task' object.");
        if (recipient is null) problems.Add("The reply has no 'recipient' object.");
        if (notes is null) problems.Add("The reply has no 'caseNotes' list.");
        if (problems.Count > 0) return problems;

        var analysis = AiccWrAnalyser.Analyse(Assemble(input, state, task, recipient, notes, modelAnswerRaw: ""));
        var relevant = analysis.Issues.Where(i =>
            i.Severity is AiccSeverities.Critical or AiccSeverities.High or AiccSeverities.Medium
            && (i.Anchor.StartsWith("caseNotes", StringComparison.Ordinal) || i.Anchor.StartsWith("task", StringComparison.Ordinal)
                || i.Anchor.StartsWith("recipient", StringComparison.Ordinal)
                || (i.Anchor.StartsWith("factSkeleton", StringComparison.Ordinal) && i.Explanation.Contains("case-note", StringComparison.Ordinal))));
        problems.AddRange(ProblemLines(relevant));
        return problems;
    }
}

// ── wr.model_answer: the model answer with sentence ids, roles and source references ───────────────

public sealed class AiccWrModelAnswerStep(AiccWrStepSupport support, LearnerDbContext db, AiccWrRulebookCheck rulebook) : AiccWrStepHandlerBase
{
    public override string StepName => AiccWrConstants.StepModelAnswer;

    private protected override async Task<AiccStepResult> RunAsync(AiccStepContext ctx, CancellationToken ct)
    {
        var input = AiccWrPrompts.ReadInput(ctx.Job.InputJson);
        var state = AiccWrState.From(ctx);
        if (input.ModelAnswerOnly && state.Raw("caseNotes") is null) await LoadSourceAsync(input, state, ct);

        var task = state.Raw("task") ?? throw ApiException.Conflict("aicc_step_state_missing", "There is no writing task to answer yet.");
        var recipient = state.Raw("recipient") ?? "{}";
        var notes = state.Raw("caseNotes") ?? throw ApiException.Conflict("aicc_step_state_missing", "There are no case notes to answer from yet.");
        var cfg = ConfigFor(ctx);
        var examples = await support.Examples.RetrieveAsync(input.Profession, input.LetterType, Tunables.AiccWrExamplesPerGeneration.Value, ct);
        var prompt = AiccWrPrompts.ModelAnswer(input, task, recipient, notes, examples, ctx.Bundle.PromptText);
        var reply = await support.CallJsonAsync(ctx, AiccPurposes.Generation, "wr_model_answer", StepName, cfg, input, prompt, root => Check(root, input, state), ct);
        state.AddCall(StepName, reply);

        var generation = state.Generation();
        var ids = new JsonArray();
        foreach (var e in examples) ids.Add(e.Id);
        generation["exampleIds"] = ids;

        if (reply.Json is null)
            return new AiccStepResult(false, null, $"The model answer could not be read as JSON after the bounded repair. Resume the job to try again. {reply.Problems.FirstOrDefault()}", Retryable: false);

        using var doc = JsonDocument.Parse(reply.Json);
        var answer = Prop(doc.RootElement, "modelAnswer");
        if (answer is null)
            return new AiccStepResult(false, null, "The reply has no 'modelAnswer' object. Resume the job to try again.", Retryable: false);
        state.Set("modelAnswer", answer);
        if (doc.RootElement.TryGetProperty("whyThisWorks", out var why) && why.ValueKind == JsonValueKind.Array)
            generation["rationale"] = JsonNode.Parse(why.GetRawText());
        // Problems left after the repair are not hidden: the validator reports them on the version, and the studio shows them.
        if (reply.Problems.Count > 0) state.AddNote($"{reply.Problems.Count} model-answer issue(s) remained after the bounded repair; the validator lists them.");
        return new AiccStepResult(true, state.Output());
    }

    /// <summary>A model-answer-only job answers the notes of an existing asset (for example one that was imported): the notes, task and recipient
    /// come from that version, and the new answer becomes a new version of the same asset.</summary>
    private async Task LoadSourceAsync(AiccWrJobInput input, AiccWrState state, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.SourceVersionId))
            throw ApiException.Validation("aicc_source_version_required", "A model-answer-only job needs the version whose case notes it answers.");
        var version = await db.AiccAssetVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == input.SourceVersionId, ct)
                      ?? throw ApiException.NotFound("aicc_version_not_found", "The source version does not exist.");
        using var doc = JsonDocument.Parse(version.ContentJson);
        var root = doc.RootElement;
        var notes = Prop(root, "caseNotes");
        if (notes is null) throw ApiException.Conflict("aicc_source_no_notes", "The source version has no case notes.");
        state.Set("caseNotes", notes);
        state.Set("task", Prop(root, "task") ?? "{}");
        state.Set("recipient", Prop(root, "recipient") ?? "{}");
        if (Prop(root, "factSkeleton") is { } skeleton) state.Set("skeleton", skeleton);
        state.Set("base", version.ContentJson);
    }

    private IReadOnlyList<string> Check(JsonElement root, AiccWrJobInput input, AiccWrState state)
    {
        var answer = Prop(root, "modelAnswer");
        if (answer is null) return ["The reply has no 'modelAnswer' object."];
        var analysis = AiccWrAnalyser.Analyse(Assemble(input, state, modelAnswerRaw: answer));
        // The platform Model Answer rulebook gate joins the repair loop, so the model is told about an engine violation and can fix it inside the bounded repair.
        var relevant = AiccWrRulebookCheck.Merge(analysis.Issues, rulebook.Check(analysis.Content)).Where(i =>
            i.Severity is AiccSeverities.Critical or AiccSeverities.High or AiccSeverities.Medium
            && (i.Anchor.StartsWith("modelAnswer", StringComparison.Ordinal)
                || (i.Anchor.StartsWith("caseNotes", StringComparison.Ordinal) && i.Explanation.Contains("not used by the model answer", StringComparison.Ordinal))));
        var lines = ProblemLines(relevant).ToList();
        // A model cannot count its own words, and the platform gate counts a hyphenated word more strictly than the plain count (a live eczema draft came out at 200
        // by one counter and 201 by the other and was blocked): when either count is outside the band the repair is told both exact counts and what to change.
        if (analysis.Content.ModelAnswer is { Sentences.Count: > 0 } letter && AiccWrWordCount.RepairHint(letter) is { } hint) lines.Add(hint);
        return lines;
    }
}

// ── wr.relevance: the blind reviewer (F02, WRITE-CN-04) ────────────────────────────────────────────

public sealed class AiccWrRelevanceStep(AiccWrStepSupport support, LearnerDbContext db) : AiccWrStepHandlerBase
{
    public override string StepName => AiccWrConstants.StepRelevance;

    private static readonly HashSet<string> SkippableCodes = new(StringComparer.Ordinal)
    {
        "aicc_review_disabled", "aicc_provider_not_allowed", "aicc_daily_cap_reached",
    };

    private protected override async Task<AiccStepResult> RunAsync(AiccStepContext ctx, CancellationToken ct)
    {
        var input = AiccWrPrompts.ReadInput(ctx.Job.InputJson);
        var state = AiccWrState.From(ctx);
        var content = AiccWrContentReader.Read(Assemble(input, state));

        if (!Tunables.AiccWrBlindRelevanceEnabled.Value)
            return Done(state, AiccWrRelevance.Skipped("The blind relevance check is switched off in the Writing Factory settings."));

        // W-01 (owner brief 5 Dec 2026): a model answer for a saved case keeps the case's own completed blind-relevance report instead of paying
        // for the same check on the same notes again. Imported notes that were never checked still get the check.
        if (input.ModelAnswerOnly && !string.IsNullOrWhiteSpace(input.SourceVersionId))
        {
            var saved = await db.AiccDocuments.AsNoTracking()
                .Where(d => d.Kind == AiccWrConstants.DocRelevanceReport && d.RefId == input.SourceVersionId && d.Status == AiccWrRelevance.StatusCompleted)
                .OrderByDescending(d => d.CreatedAt).Select(d => d.BodyJson).FirstOrDefaultAsync(ct);
            if (!string.IsNullOrWhiteSpace(saved))
            {
                state.Set("relevance", saved);
                return new AiccStepResult(true, state.Output());
            }
        }
        // Section headings are layout, not patient facts: the reviewer is never asked to label one.
        var facts = content.Notes.Where(n => !n.IsHeading).ToList();
        if (facts.Count == 0)
            return Done(state, AiccWrRelevance.Skipped("There are no case notes to classify."));

        var cfg = ConfigFor(ctx, "blindRelevance");
        // The reviewer sees the line numbers and the text only: never the author's labels, and never the model answer.
        var blind = JsonSerializer.Serialize(facts.Select(n => new { n = n.N, text = n.Text }));
        var factNumbers = facts.Select(n => n.N).ToHashSet();
        var prompt = AiccWrPrompts.BlindRelevance(state.Raw("task") ?? "{}", state.Raw("recipient") ?? "{}", blind);
        AiccWrReply reply;
        try
        {
            reply = await support.CallJsonAsync(ctx, AiccPurposes.Review, "wr_relevance", StepName, cfg, input, prompt, root => AiccWrRelevance.CheckReply(root, factNumbers), ct);
        }
        catch (ApiException ex) when (SkippableCodes.Contains(ex.ErrorCode))
        {
            // Visible, never silent: the report says why the independent check did not run.
            return Done(state, AiccWrRelevance.Skipped(ex.Message));
        }

        state.AddCall(StepName, reply);
        if (reply.Json is null || reply.Problems.Count > 0)
            return Done(state, AiccWrRelevance.Failed("The blind reviewer's reply could not be used: " + string.Join(" | ", reply.Problems.Take(3)), reply.Provider, reply.Model, reply.LedgerIds));

        var labels = AiccWrRelevance.ReadLabels(reply.Json);
        return Done(state, AiccWrRelevance.Compare(content.Notes, labels, reply.Provider, reply.Model, reply.LedgerIds));
    }

    private static AiccStepResult Done(AiccWrState state, AiccWrRelevanceReport report)
    {
        state.Set("relevance", JsonSupport.Serialize(report));
        return new AiccStepResult(true, state.Output());
    }
}

// ── wr.validate: record the draft as an asset version, store the reports and run the code validators ─

public sealed class AiccWrValidateStep(
    LearnerDbContext db, IAiccTransaction tx, IAiccAuditService audit, IAiccAssetService assets, IAiccReviewService reviews) : AiccWrStepHandlerBase
{
    public override string StepName => AiccWrConstants.StepValidate;

    private sealed record LinkBody(string AssetId, string VersionId, string JobId);

    private protected override async Task<AiccStepResult> RunAsync(AiccStepContext ctx, CancellationToken ct)
    {
        var input = AiccWrPrompts.ReadInput(ctx.Job.InputJson);
        var state = AiccWrState.From(ctx);
        // The job was created and run by a person who held the Content Editor role; the draft is authored under that identity.
        // A draft cannot be approved, staged or published by this actor: those need a Super Admin.
        var actor = new AiccActor(ctx.Job.CreatedBy, "Writing Factory (job " + ctx.Job.Id[..Math.Min(8, ctx.Job.Id.Length)] + ")", AiccActor.RoleContentEditor);

        var link = await db.AiccDocuments.AsNoTracking()
            .FirstOrDefaultAsync(d => d.Kind == AiccWrConstants.DocGenerationResult && d.RefId == ctx.Job.Id, ct);
        string assetId;
        string versionId;
        if (link is not null)
        {
            var existing = JsonSupport.Deserialize<LinkBody?>(link.BodyJson, null);
            if (existing is null) throw ApiException.Conflict("aicc_generation_link_unreadable", "The record of this job's draft could not be read.");
            assetId = existing.AssetId;
            versionId = existing.VersionId;
        }
        else
        {
            var contentJson = BuildContent(ctx, input, state, out var title, out var topic);
            // One transaction: the asset (or the new version) and the record that ties it to this job commit together, so a retried step can never
            // create a second asset for the same job.
            (assetId, versionId) = await tx.RunAsync(async () =>
            {
                string createdAssetId;
                AiccAssetVersionView version;
                if (input.ModelAnswerOnly && !string.IsNullOrWhiteSpace(input.AssetId))
                {
                    createdAssetId = input.AssetId;
                    version = await assets.AddVersionAsync(createdAssetId, contentJson, input.SourceVersionId, ctx.Bundle.Id, ctx.Bundle.RulebookVersion, actor, ct);
                }
                else
                {
                    var detail = await assets.CreateAssetAsync(new AiccCreateAssetRequest(
                        AiccSkills.Writing, input.Profession, AiccWrConstants.AssetType, topic, input.Difficulty, title, contentJson,
                        ctx.Bundle.Id, ctx.Bundle.RulebookVersion, Tunables.AiccWrRequireSecondApproval.Value), actor, ct);
                    createdAssetId = detail.Asset.Id;
                    version = detail.Versions.OrderBy(v => v.VersionNumber).First();
                }

                await RecordAsync(ctx, state, createdAssetId, version.Id, actor, ct);
                return (createdAssetId, version.Id);
            }, ct);
        }

        var status = await db.AiccAssetVersions.AsNoTracking().Where(v => v.Id == versionId).Select(v => v.Status).FirstAsync(ct);
        object? outcome = null;
        if (status == AiccAssetStatuses.Draft)
        {
            var validated = await reviews.ValidateAsync(versionId, actor, ct);
            outcome = new { validated.Status, validated.Issues };
        }

        state.Root["assetId"] = assetId;
        state.Root["versionId"] = versionId;
        state.Root["validation"] = outcome is null ? null : JsonNode.Parse(JsonSupport.Serialize(outcome));
        return new AiccStepResult(true, state.Output(), ResultAssetVersionId: versionId);
    }

    /// <summary>The draft's content. The generator's private notes (example ids, rationale, calls) sit under <c>_generation</c>: a property that
    /// starts with an underscore is never shown to an independent reviewer.</summary>
    private static string BuildContent(AiccStepContext ctx, AiccWrJobInput input, AiccWrState state, out string title, out string? topic)
    {
        var generation = new JsonObject
        {
            ["jobId"] = ctx.Job.Id, ["bundleId"] = ctx.Bundle.Id, ["bundleNumber"] = ctx.Bundle.Number, ["promptVersion"] = ctx.Bundle.PromptVersion,
            ["rulebookVersion"] = ctx.Bundle.RulebookVersion, ["mode"] = input.Mode,
            ["exampleIds"] = state.Generation()["exampleIds"]?.DeepClone() ?? new JsonArray(),
            ["referenceTaskIds"] = state.Generation()["referenceTaskIds"]?.DeepClone() ?? new JsonArray(),
            ["rationale"] = state.Generation()["rationale"]?.DeepClone(),
            ["notes"] = state.Generation()["notes"]?.DeepClone(),
            ["calls"] = state.Generation()["calls"]?.DeepClone(),
            // The rulebook rules every step's grounded prompt carried: the profession's rules for this letter type plus the rules for all letter types.
            ["rules"] = state.Generation()["rules"]?.DeepClone(),
            ["promptLayout"] = AiccWrPrompts.LayoutVersion,
        };

        JsonObject content;
        if (input.ModelAnswerOnly && state.Raw("base") is { } baseRaw && JsonNode.Parse(baseRaw) is JsonObject baseObject)
        {
            content = baseObject;
        }
        else
        {
            content = new JsonObject
            {
                ["letterType"] = WritingLetterTypeTaxonomy.NormalizeCatalogueLetterType(input.LetterType),
                ["profession"] = input.Profession,
                ["setting"] = input.Setting ?? "",
            };
            void Put(string key, string? raw)
            {
                if (!string.IsNullOrWhiteSpace(raw)) content[key] = JsonNode.Parse(raw);
            }

            Put("recipient", state.Raw("recipient"));
            Put("task", state.Raw("task"));
            Put("factSkeleton", state.Raw("skeleton"));
            Put("caseNotes", state.Raw("caseNotes"));
        }

        if (state.Raw("modelAnswer") is { } answerRaw) content["modelAnswer"] = JsonNode.Parse(answerRaw);
        if (state.Raw("relevance") is not null) content["_relevanceSummary"] = RelevanceSummary(state);
        content["_generation"] = generation;

        string? skeletonTitle = null;
        if (state.Raw("skeleton") is { } sk && JsonNode.Parse(sk) is JsonObject so && so["title"] is JsonValue titleValue && titleValue.TryGetValue<string>(out var parsedTitle))
            skeletonTitle = parsedTitle;
        var label = AiccWrPrompts.LetterTypeLabel(input.LetterType);
        title = Clip(!string.IsNullOrWhiteSpace(input.Topic) ? $"{input.Profession} {label}: {input.Topic}"
            : !string.IsNullOrWhiteSpace(skeletonTitle) ? $"{input.Profession} {label}: {skeletonTitle}"
            : $"{input.Profession} {label} (generated)", 250);
        topic = input.Topic ?? input.Speciality ?? skeletonTitle;
        if (topic is { Length: > 250 }) topic = topic[..250];
        return content.ToJsonString();
    }

    private static JsonNode? RelevanceSummary(AiccWrState state)
    {
        if (state.Raw("relevance") is not { } raw || JsonNode.Parse(raw) is not JsonObject r) return null;
        return new JsonObject
        {
            ["status"] = r["status"]?.DeepClone(), ["compared"] = r["compared"]?.DeepClone(), ["agreed"] = r["agreed"]?.DeepClone(),
            ["disagreements"] = (r["disagreements"] as JsonArray)?.Count ?? 0,
        };
    }

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];

    /// <summary>Stores the blind-relevance report against the new version and the job-to-draft link that makes a retried step idempotent.</summary>
    private async Task RecordAsync(AiccStepContext ctx, AiccWrState state, string assetId, string versionId, AiccActor actor, CancellationToken ct)
    {
        await tx.RunAsync(async () =>
        {
            var now = AiccHash.NowMicros();
            if (state.Raw("relevance") is { } relevance)
            {
                var status = JsonNode.Parse(relevance)?["status"]?.GetValue<string>();
                db.AiccDocuments.Add(new AiccDocument
                {
                    Id = Guid.NewGuid().ToString("N"), Kind = AiccWrConstants.DocRelevanceReport, RefId = versionId, Status = status,
                    BodyJson = relevance, CreatedBy = actor.Id, CreatedAt = now, UpdatedAt = now,
                });
            }

            db.AiccDocuments.Add(new AiccDocument
            {
                Id = Guid.NewGuid().ToString("N"), Kind = AiccWrConstants.DocGenerationResult, RefId = ctx.Job.Id, Status = "created",
                BodyJson = JsonSupport.Serialize(new LinkBody(assetId, versionId, ctx.Job.Id)), CreatedBy = actor.Id, CreatedAt = now, UpdatedAt = now,
            });
            await audit.AppendAsync(actor, "writing.generation_recorded", "asset_version", versionId, null,
                new { assetId, versionId, jobId = ctx.Job.Id, bundleId = ctx.Bundle.Id }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
    }
}

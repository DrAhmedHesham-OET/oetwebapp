using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiCommandCentre.Library;
using OetLearner.Api.Services.AiCommandCentre.Writing;
using OetLearner.Api.Services.TunableConfig;
using static OetLearner.Api.Services.AiCommandCentre.ReadingFactory.AiccRdText;

namespace OetLearner.Api.Services.AiCommandCentre.ReadingFactory;

public sealed record AiccRdReadinessItem(string Key, bool Ok, string Message);

public sealed record AiccRdReadiness(bool Ready, IReadOnlyList<AiccRdReadinessItem> Items);

public sealed record AiccRdCommission(string? Topic, string? PaperId, string? Notes, string? Part = null);

public sealed record AiccRdStepView(string Name, string Status, string? ErrorMessage);

public sealed record AiccRdJobView(
    string Id, string Kind, string Status, string? ErrorMessage, string? ResultAssetVersionId, DateTimeOffset CreatedAt,
    IReadOnlyList<AiccRdStepView> Steps, string? Topic, string? BlueprintJson, string? BlueprintStatus, string? Verdict, string Part);

public sealed record AiccRdVersionView(
    string VersionId, string AssetId, int VersionNumber, string Status, string? Verdict,
    IReadOnlyList<AiccRdCheck> Checks, IReadOnlyList<AiccRdRow> Matrix, string ContentJson, IReadOnlyList<AiccRdSignoff> Signoffs);

public sealed record AiccRdSignoffBody(string? Stage, string? Decision, string? Name, string? Note);

public sealed record AiccRdSignoff(string Stage, string Decision, string Name, string? Note, string RecordedBy, DateTimeOffset At);

public sealed record AiccRdExportFile(byte[] Bytes, string ContentType, string FileName);

/// <summary>The workflow of the Reading and Listening factories, one part (A, B or C) at a time: commission, accept the blueprint, watch the steps, read the
/// matrix and download the two files. Admin-only; it publishes and imports nothing into the learner platform.</summary>
public interface IAiccRdService
{
    Task<AiccRdReadiness> ReadinessAsync(string skill, CancellationToken ct);
    Task<string> PlanAsync(string skill, AiccRdCommission commission, AiccActor actor, CancellationToken ct);
    Task<string> AcceptAsync(string skill, string planJobId, string? blueprintJson, AiccActor actor, CancellationToken ct);
    Task<string> CorrectPartCAsync(string skill, string versionId, JsonArray edits, AiccActor actor, CancellationToken ct);
    Task<IReadOnlyList<AiccRdJobView>> JobsAsync(string skill, CancellationToken ct);
    Task<AiccRdVersionView> VersionAsync(string skill, string versionId, CancellationToken ct);
    Task<AiccRdVersionView> SignOffAsync(string skill, string versionId, AiccRdSignoffBody body, AiccActor actor, CancellationToken ct);

    /// <param name="audience">candidate (texts, questions and answer sheet only) or tutor (keys, evidence, solver results and the matrix).</param>
    /// <param name="format">pdf or json.</param>
    Task<AiccRdExportFile> ExportAsync(string skill, string versionId, string audience, string format, AiccActor actor, CancellationToken ct);
}

public sealed class AiccRdService(
    LearnerDbContext db, IAiccTransaction tx, IAiccAuditService audit, IAiccRegistryService registry, IAiccJobService jobs, IAiccAssetService assets,
    IAiccLedgerService ledger, IAiccRdSourceService source) : IAiccRdService
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public async Task<AiccRdReadiness> ReadinessAsync(string skill, CancellationToken ct)
    {
        var factoryName = AiccRd.Name(skill);
        var items = new List<AiccRdReadinessItem>();
        void Add(string key, bool ok, string message) => items.Add(new AiccRdReadinessItem(key, ok, message));

        var list = await source.ListAsync(skill, ct);
        Add("source_pack", list.Missing.Count == 0, list.Missing.Count == 0 ? $"Source pack complete ({list.Files.Count} files)." : "Source pack: upload " + string.Join(", ", list.Missing) + ".");

        var agent = (await registry.GetAgentAsync(AiccRd.Agent(skill), ct)).Agent;
        Add("agent", agent.Activation == AiccActivation.Active, agent.Activation == AiccActivation.Active
            ? $"The {factoryName} factory is active."
            : $"A Super Admin must activate the {factoryName} factory (Agents and bundles tab).");

        var bundle = await registry.ResolveBundleAsync(agent.Id, AiccEnvironments.Staging, ct) ?? await registry.ResolveBundleAsync(agent.Id, AiccEnvironments.Draft, ct);
        var writer = bundle is null ? null : AiccWrStepSupport.ConfigOf(bundle);
        Add("bundle", writer is not null, writer is null
            ? $"Create a {factoryName} factory bundle whose model configuration " + "is {\"provider\":\"...\",\"model\":\"...\",\"reasoningEffort\":\"...\"}."
            : $"Writer: {writer.Provider} / {writer.Model}" + (writer.Effort is null ? "." : $" ({writer.Effort})."));

        Add("generation", Tunables.AiccGenerationEnabled.Value, Tunables.AiccGenerationEnabled.Value ? "Paid generation is on." : "Switch on 'Run paid content generation' (Tunables).");

        if (writer is not null)
        {
            try
            {
                var solver = AiccRdModels.Solver(writer.Provider);
                Add("solver", true, $"No-key solver: {solver.Provider} / {solver.Model}.");
                foreach (var provider in new[] { writer.Provider, solver.Provider })
                {
                    if (!Tunables.AiccReviewAllowedProviders.Value.Any(p => string.Equals(p.Trim(), provider, StringComparison.OrdinalIgnoreCase)))
                    {
                        Add("provider_" + provider, false, $"Add '{provider}' to 'Providers the Command Centre may call' (Tunables).");
                        continue;
                    }

                    try
                    {
                        await ledger.EnsureFundedAsync(provider, ct);
                        Add("provider_" + provider, true, $"'{provider}' is allowed and funded.");
                    }
                    catch (ApiException ex)
                    {
                        Add("provider_" + provider, false, ex.Message);
                    }
                }
            }
            catch (ApiException ex)
            {
                Add("solver", false, ex.Message);
            }
        }

        return new AiccRdReadiness(items.All(i => i.Ok), items);
    }

    public async Task<string> PlanAsync(string skill, AiccRdCommission commission, AiccActor actor, CancellationToken ct)
    {
        RequireEditor(actor, skill);
        var topic = commission.Topic?.Trim();
        if (string.IsNullOrEmpty(topic) || topic.Length > 200)
            throw ApiException.Validation("aicc_rd_topic_invalid", "Give the topic (at most 200 characters).");
        if (commission.Part?.Trim().ToUpperInvariant() is not (null or "" or "A" or "B" or "C"))
            throw ApiException.Validation("aicc_rd_part_invalid", "The part is A, B or C.");
        if ((commission.PaperId?.Trim().Length ?? 0) > 40 || (commission.Notes?.Length ?? 0) > 4000)
            throw ApiException.Validation("aicc_rd_commission_too_long", "The paper id is at most 40 characters and the notes at most 4000.");
        await EnsureReadyAsync(skill, ct);

        var input = new JsonObject
        {
            ["part"] = AiccRdPart.Of(commission.Part, skill).Letter, ["topic"] = topic, ["paperId"] = commission.PaperId?.Trim(), ["notes"] = commission.Notes?.Trim(),
        };
        if (AiccRd.IsListening(skill)) input["skill"] = skill;
        return await StartAsync(skill, AiccRd.IsListening(skill) ? AiccRd.ListeningPlanJob : AiccRd.PlanJob,
            "rd-plan:" + Guid.NewGuid().ToString("N"), input.ToJsonString(), [AiccRd.StepPlan], actor, ct);
    }

    public async Task<string> AcceptAsync(string skill, string planJobId, string? blueprintJson, AiccActor actor, CancellationToken ct)
    {
        RequireEditor(actor, skill);
        await EnsureReadyAsync(skill, ct);
        var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Kind == AiccRd.DocBlueprint && d.RefId == planJobId, ct)
                  ?? throw ApiException.NotFound("aicc_rd_blueprint_not_found", "That job has no blueprint.");
        var body = JsonNode.Parse(doc.BodyJson) as JsonObject
                   ?? throw ApiException.Conflict("aicc_rd_blueprint_unreadable", "The stored blueprint cannot be read.");
        if (!string.IsNullOrWhiteSpace(blueprintJson))
        {
            try
            {
                body["blueprint"] = JsonNode.Parse(blueprintJson);
            }
            catch (JsonException)
            {
                throw ApiException.Validation("aicc_rd_blueprint_invalid", "The edited blueprint is not valid JSON.");
            }
        }

        var part = AiccRdPart.Of(Str(body, "part"), Str(body, "skill"));
        if (part.Skill != skill) throw ApiException.NotFound("aicc_rd_blueprint_not_found", "That job has no blueprint.");
        if (!AiccRdBlueprint.Usable(body["blueprint"], part))
            throw ApiException.Validation("aicc_rd_blueprint_invalid",
                $"The blueprint needs {part.BlueprintKey}.word_range and {part.BlueprintKey}.per_text_range (two numbers each) and {part.BlueprintKey}.item_mix.");

        var request = new JsonObject
        {
            ["planJobId"] = planJobId,
            ["paperId"] = Str(body, "paperId"),
            ["topic"] = Str(body, "topic"),
            ["blueprint"] = body["blueprint"]?.DeepClone(),
            ["sourcePlan"] = body["sourcePlan"]?.DeepClone(),
        };
        // Left out for Part A so that accepting an older blueprint again still finds its writing job.
        if (part.Letter != "A") request["part"] = part.Letter;
        if (part.Listening) request["skill"] = part.Skill;
        var input = request.ToJsonString();
        // Accepting the same blueprint again returns the same writing job (resume it if it failed) and never pays twice by accident.
        var jobId = await StartAsync(skill, part.Listening ? AiccRd.ListeningWriteJob : AiccRd.WriteJob, $"rd-write:{planJobId}:{AiccHash.Sha256Hex(input)[..12]}", input,
            [AiccRd.StepPassages, AiccRd.StepItems, AiccRd.StepSolve, AiccRd.StepLeak, AiccRd.StepValidate], actor, ct);

        await tx.RunAsync(async () =>
        {
            doc.Status = "accepted";
            doc.BodyJson = body.ToJsonString();
            doc.UpdatedAt = DateTimeOffset.UtcNow;
            await audit.AppendAsync(actor, skill + ".blueprint_accepted", "job", planJobId, null, new { writeJobId = jobId }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return jobId;
    }

    public async Task<string> CorrectPartCAsync(string skill, string versionId, JsonArray edits, AiccActor actor, CancellationToken ct)
    {
        static ApiException Fail(string message) => ApiException.Validation("aicc_rd_edit", message);
        static bool Text(JsonObject o, string k) => o[k] is JsonValue v && v.TryGetValue<string>(out var raw) && !string.IsNullOrWhiteSpace(raw);

        RequireEditor(actor, skill);
        await EnsureReadyAsync(skill, ct);
        var draft = await DraftVersionAsync(skill, versionId, ct);
        var paper = ParseObject(draft.ContentJson) ?? throw Fail("The original draft cannot be read.");
        if (skill != AiccSkills.Reading || AiccRdReport.PartOf(paper) != AiccRdPart.C)
            throw Fail("Choose a Reading Part C draft.");
        var items = Objects(paper["items"]);
        if (edits is null || edits.Count == 0 || edits.Count > items.Count) throw Fail("Include one entry for each changed question.");
        var seen = new HashSet<int>();
        string[] fields = ["revised", "evidence", "rationale", "distractors"];
        foreach (var node in edits)
        {
            if (node is not JsonObject e || e.Count != fields.Length + 1 || fields.Any(k => !e.ContainsKey(k)))
                throw Fail("Each edit needs number, revised, evidence, rationale and distractors.");
            var n = Int(e, "number") ?? 0;
            if (!seen.Add(n)) throw Fail($"Question {n} appears twice.");
            if (e["revised"] is not JsonObject revised || revised.Count != 3 || !Text(revised, "stem") ||
                Str(revised, "key") is not ("A" or "B" or "C" or "D") || revised["options"] is not JsonObject options || options.Count != 4)
                throw Fail($"Question {n} needs a stem, options A to D and a key.");
            if (e["evidence"] is not JsonObject evidence || evidence.Count != 2 || !Text(evidence, "quote") ||
                !Text(evidence, "location") || !Text(e, "rationale"))
                throw Fail($"Question {n} needs a quote, its location and a rationale.");
            if (e["distractors"] is not JsonObject distractors || distractors.Count != 3)
                throw Fail($"Explain all three wrong options for question {n}.");
            foreach (var label in new[] { "A", "B", "C", "D" })
                if (label != Str(revised, "key") && (distractors[label] is not JsonObject d || d.Count != 2 ||
                    !Text(d, "attraction") || !Text(d, "failure")))
                    throw Fail($"Explain why option {label} seems plausible and why it fails in question {n}.");
            var item = items.FirstOrDefault(x => Int(x, "number") == n) ?? throw Fail($"Question {n} is missing.");
            foreach (var field in fields) item[field] = e[field]!.DeepClone();
            if (item["gs"] is not JsonObject gs || gs["evidence_record"] is not JsonObject record ||
                record["positions"] is not JsonArray positions || positions.Count != 1 || positions[0] is not JsonObject position)
                throw Fail($"Question {n} needs a single evidence location for this editor.");
            record["original_wording"] = Str(evidence, "quote");
            record["paraphrase"] = Str(revised, "stem");
            record["alternative_key_risk"] = "Revised draft awaiting independent review.";
            position["section"] = Str(evidence, "location");
        }
        foreach (var item in items)
            if (item["gs"] is JsonObject gs)
            {
                gs.Remove("solves");
                gs.Remove("leakage");
                gs.Remove("check");
            }
        if (AiccRdReport.PaperProblems(paper).FirstOrDefault() is { } problem) throw Fail(problem.Detail);
        var sourceInput = await db.AiccJobs.AsNoTracking()
            .Where(j => j.ResultAssetVersionId == versionId && j.Kind == AiccRd.WriteJob)
            .Select(j => j.InputJson).FirstOrDefaultAsync(ct);
        var blueprint = sourceInput is null ? null : ParseObject(sourceInput)?["blueprint"];
        if (!AiccRdBlueprint.Usable(blueprint, AiccRdPart.C))
            throw Fail("Choose the original Part C draft with a complete blueprint.");
        var input = new JsonObject
        {
            ["part"] = "C", ["paperId"] = Str(paper, "paper_id"), ["sourceVersionId"] = versionId,
            ["blueprint"] = blueprint!.DeepClone(),
            ["topic"] = "Revision of " + Str(paper, "title"),
            ["passages"] = paper["texts"]!.DeepClone(), ["items"] = paper["items"]!.DeepClone(),
        }.ToJsonString();
        return await StartAsync(skill, AiccRd.WriteJob, $"rd-correct:{versionId}:{AiccHash.Sha256Hex(input)[..12]}", input,
            [AiccRd.StepSolve, AiccRd.StepLeak, AiccRd.StepValidate], actor, ct);
    }

    public async Task<IReadOnlyList<AiccRdJobView>> JobsAsync(string skill, CancellationToken ct)
    {
        var agentId = AiccRd.Agent(skill);
        var planKind = AiccRd.IsListening(skill) ? AiccRd.ListeningPlanJob : AiccRd.PlanJob;
        var writeKind = AiccRd.IsListening(skill) ? AiccRd.ListeningWriteJob : AiccRd.WriteJob;
        var rows = await db.AiccJobs.AsNoTracking()
            .Where(j => j.AgentId == agentId && (j.Kind == planKind || j.Kind == writeKind))
            .OrderByDescending(j => j.CreatedAt).Take(30).ToListAsync(ct);
        var ids = rows.Select(j => j.Id).ToList();
        var steps = await db.AiccJobSteps.AsNoTracking().Where(s => ids.Contains(s.JobId)).OrderBy(s => s.Ordinal)
            .Select(s => new { s.JobId, s.Name, s.Status, s.ErrorMessage }).ToListAsync(ct);
        var docs = await db.AiccDocuments.AsNoTracking()
            .Where(d => (d.Kind == AiccRd.DocBlueprint || d.Kind == AiccRd.DocResult) && d.RefId != null && ids.Contains(d.RefId)).ToListAsync(ct);

        return rows.Select(j =>
        {
            var blueprint = docs.FirstOrDefault(d => d.Kind == AiccRd.DocBlueprint && d.RefId == j.Id);
            var input = JsonNode.Parse(j.InputJson) as JsonObject;
            return new AiccRdJobView(
                j.Id, j.Kind, j.Status, j.ErrorMessage, j.ResultAssetVersionId, j.CreatedAt,
                steps.Where(s => s.JobId == j.Id).Select(s => new AiccRdStepView(s.Name, s.Status, s.ErrorMessage)).ToList(),
                Str(input, "topic"),
                blueprint is null ? null : (JsonNode.Parse(blueprint.BodyJson) as JsonObject)?["blueprint"]?.ToJsonString(Indented),
                blueprint?.Status,
                docs.FirstOrDefault(d => d.Kind == AiccRd.DocResult && d.RefId == j.Id)?.Status,
                input is null ? "A" : AiccRdStepBase.PartOf(input).Letter);
        }).ToList();
    }

    public async Task<AiccRdVersionView> VersionAsync(string skill, string versionId, CancellationToken ct)
    {
        var content = await DraftVersionAsync(skill, versionId, ct);
        var result = await ResultAsync(versionId, ct);
        var stored = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccRd.DocSignoff && d.RefId == versionId)
            .Select(d => d.BodyJson).FirstOrDefaultAsync(ct);
        var signoffs = JsonSerializer.Deserialize<List<AiccRdSignoff>>(stored ?? "[]") ?? new List<AiccRdSignoff>();
        return new AiccRdVersionView(versionId, content.Version.AssetId, content.Version.VersionNumber, content.Version.Status, result?.Verdict,
            result?.Checks ?? [], result?.Matrix ?? [], content.ContentJson, signoffs);
    }

    // Stages 06, 07 and 09 of the source-defined workflow are people's decisions. Recording one never publishes anything.
    public async Task<AiccRdVersionView> SignOffAsync(string skill, string versionId, AiccRdSignoffBody body, AiccActor actor, CancellationToken ct)
    {
        RequireEditor(actor, skill);
        var stage = body.Stage?.Trim() ?? "";
        var decision = body.Decision?.Trim().ToLowerInvariant() ?? "";
        var name = body.Name?.Trim() ?? "";
        var note = body.Note?.Trim();
        if (stage is not ("06" or "07" or "09") || decision is not ("pass" or "return"))
            throw ApiException.Validation("aicc_rd_signoff_invalid", "Choose stage 06, 07 or 09 and a decision: pass or return.");
        if (name.Length is 0 or > 100 || (note?.Length ?? 0) > 2000)
            throw ApiException.Validation("aicc_rd_signoff_invalid", "Give the reviewer's name (at most 100 characters). The note is at most 2000.");
        if (stage == "09" && !actor.IsSuperAdmin)
            throw ApiException.Forbidden("aicc_forbidden", "Final acceptance needs a Super Admin.");
        var version = await DraftVersionAsync(skill, versionId, ct);
        if (decision == "pass" && stage == "06" && string.IsNullOrWhiteSpace(note))
            throw ApiException.Validation("aicc_rd_signoff_invalid", "Reference the independent difficulty evidence in the stage 06 note.");
        if (decision == "pass" && stage == "09")
        {
            var result = await ResultAsync(versionId, ct);
            if (result is null || result.VersionId != versionId || result.Verdict == AiccRdReport.Fail
                || !result.Checks.Any(c => c.Key == "solver_agreement" && c.Result == AiccRdReport.Pass)
                || !result.Checks.Any(c => c.Key == "leakage_diagnostic" && c.Result == AiccRdReport.Pass))
                throw ApiException.Validation("aicc_rd_signoff_invalid", "Recheck this version and resolve failed checks, disputed answers and answer clues before final acceptance.");
            var paper = JsonNode.Parse(version.ContentJson) as JsonObject;
            if (paper is null || AiccRdReport.PaperProblems(paper).Count != 0)
                throw ApiException.Validation("aicc_rd_signoff_invalid", "Correct the paper validation errors before final acceptance.");
        }

        await tx.RunAsync(async () =>
        {
            var now = DateTimeOffset.UtcNow;
            var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Kind == AiccRd.DocSignoff && d.RefId == versionId, ct);
            if (doc is null)
            {
                doc = new AiccDocument { Id = Guid.NewGuid().ToString("N"), Kind = AiccRd.DocSignoff, RefId = versionId, CreatedBy = actor.Id, CreatedAt = now, BodyJson = "[]" };
                db.AiccDocuments.Add(doc);
            }

            var list = JsonSerializer.Deserialize<List<AiccRdSignoff>>(doc.BodyJson) ?? new List<AiccRdSignoff>();
            if (stage == "09" && decision == "pass" && !AiccRdPaperGate.Reviewed(list, final: false))
                throw ApiException.Validation("aicc_rd_signoff_invalid", "Pass stage 06 with an evidence note, then stage 07 before final acceptance.");
            list.Add(new AiccRdSignoff(stage, decision, name, note, actor.Name, now));
            doc.BodyJson = JsonSerializer.Serialize(list);
            doc.UpdatedAt = now;
            await audit.AppendAsync(actor, skill + ".signoff_recorded", "version", versionId, null, new { stage, decision, name }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return await VersionAsync(skill, versionId, ct);
    }

    public async Task<AiccRdExportFile> ExportAsync(string skill, string versionId, string audience, string format, AiccActor actor, CancellationToken ct)
    {
        if (audience is not ("candidate" or "tutor") || format is not ("pdf" or "json"))
            throw ApiException.Validation("aicc_rd_export_invalid", "Choose the candidate or the tutor file, as pdf or json.");
        var content = await DraftVersionAsync(skill, versionId, ct);
        var paper = JsonNode.Parse(content.ContentJson) as JsonObject
                    ?? throw ApiException.Conflict("aicc_rd_content_unreadable", "That version is not a factory paper.");
        paper["title"] = AiccRdReport.Heading(paper);
        var draft = !AiccLibStatuses.IsExportable(content.Version.Status);

        byte[] bytes;
        if (audience == "candidate")
        {
            // Built field by field, so a key, an evidence quote or a solver note can never travel into the candidate file.
            var candidate = CandidatePaper(paper, draft);
            // Judged on the raw strings (not the escaped JSON), with the title and the paper id that the candidate file also prints.
            if (HasBannedWording(Str(paper, "title") + " " + Str(paper, "paper_id"))
                || AiccRdReport.PaperProblems(paper).Any(p => p.Check == "candidate_wording"))
                throw ApiException.Conflict("aicc_rd_candidate_wording", "The candidate text uses a word candidate files must never contain. Correct the version and export again.");
            bytes = format == "json" ? Encoding.UTF8.GetBytes(candidate.ToJsonString(Indented)) : AiccRdPdf.Candidate(candidate, draft);
        }
        else
        {
            var result = await ResultAsync(versionId, ct);
            if (format == "pdf")
            {
                bytes = AiccRdPdf.Tutor(paper, result, draft);
            }
            else
            {
                var pack = new JsonObject
                {
                    ["status"] = draft ? "DRAFT - NOT APPROVED" : "Approved",
                    ["verdict"] = result?.Verdict ?? AiccRdReport.NotRun,
                    ["checks"] = JsonNode.Parse(JsonSupport.Serialize(result?.Checks ?? [])),
                    ["matrix"] = JsonNode.Parse(JsonSupport.Serialize(result?.Matrix ?? [])),
                    ["paper"] = paper.DeepClone(),
                };
                bytes = Encoding.UTF8.GetBytes(pack.ToJsonString(Indented));
            }
        }

        await tx.RunAsync(async () =>
        {
            await audit.AppendAsync(actor, AiccRd.IsListening(skill) ? "export.listening_factory" : "export.reading_part_a", "asset_version", versionId, null, new { audience, format, draft }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        var name = $"{skill}-part-{AiccRdReport.PartOf(paper).Letter.ToLowerInvariant()}-v{content.Version.VersionNumber}-{(audience == "tutor" ? "tutor-pack" : "question-paper")}{(draft ? "-DRAFT" : "")}.{format}";
        return new AiccRdExportFile(bytes, format == "pdf" ? "application/pdf" : "application/json", name);
    }

    private static JsonObject CandidatePaper(JsonObject paper, bool draft)
    {
        var texts = Objects(paper["texts"]);
        var listening = AiccRdReport.PartOf(paper).Listening;
        var candidate = new JsonObject
        {
            ["paper_id"] = Str(paper, "paper_id"),
            ["title"] = Str(paper, "title"),
            ["status"] = draft ? "DRAFT - NOT APPROVED" : "Approved",
            ["questions"] = new JsonArray(Objects(paper["items"]).OrderBy(i => Int(i, "number"))
                .Select(i =>
                {
                    var options = (i["revised"] as JsonObject)?["options"];
                    var question = new JsonObject
                    {
                        ["number"] = Int(i, "number"),
                        ["type"] = Str(i, "type"),
                        ["stem"] = Str(i["revised"], "stem"),
                        ["options"] = options?.DeepClone(),
                    };
                    // A choice question is printed under its own text. A Reading Part A question never says which text: that is its answer.
                    var under = AiccRdText.TextOf(texts, i);
                    if (options is not null || listening) question["text"] = Str(under, "label");
                    if ((i["revised"] as JsonObject)?["heading"] is { } heading) question["heading"] = heading.DeepClone();
                    if (listening && Str(under, "context") is { Length: > 0 } context) question["context"] = context;
                    return (JsonNode?)question;
                }).ToArray()),
        };
        // The script of a recording is never part of the candidate file.
        if (listening)
        {
            candidate["skill"] = "Listening";
            // Printed exactly as the narrator says them.
            if (Str(paper, "rubric") is { Length: > 0 } rubric) candidate["rubric"] = rubric;
            if (Str(paper, "closing") is { Length: > 0 } closing) candidate["closing"] = closing;
        }
        else
            candidate["texts"] = new JsonArray(texts
                .Select(t => (JsonNode?)new JsonObject { ["label"] = Str(t, "label"), ["title"] = Str(t, "title"), ["body"] = Str(t, "body") }).ToArray());
        return candidate;
    }

    private async Task<AiccVersionContent> DraftVersionAsync(string skill, string versionId, CancellationToken ct)
    {
        var content = await assets.GetVersionAsync(versionId, ct);
        if (!content.HashVerified) throw ApiException.Conflict("aicc_content_tampered", "The version content no longer matches its recorded hash.");
        var assetType = await db.AiccAssets.AsNoTracking().Where(a => a.Id == content.Version.AssetId).Select(a => a.AssetType).FirstOrDefaultAsync(ct);
        if (assetType?.StartsWith(AiccRd.TypePrefix(skill), StringComparison.Ordinal) != true)
            throw ApiException.Validation("aicc_asset_type_invalid", $"That version is not a {AiccRd.Name(skill)} Factory draft.");
        return content;
    }

    /// <summary>The checks and matrix saved when the writing job made this version; a version edited by hand has none.</summary>
    private async Task<AiccRdResult?> ResultAsync(string versionId, CancellationToken ct)
    {
        var jobId = await db.AiccJobs.AsNoTracking()
            .Where(j => j.ResultAssetVersionId == versionId && (j.Kind == AiccRd.WriteJob || j.Kind == AiccRd.ListeningWriteJob))
            .Select(j => j.Id).FirstOrDefaultAsync(ct);
        if (jobId is null) return null;
        var body = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccRd.DocResult && d.RefId == jobId).Select(d => d.BodyJson).FirstOrDefaultAsync(ct);
        return JsonSupport.Deserialize<AiccRdResult?>(body, null);
    }

    private static void RequireEditor(AiccActor actor, string skill)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", $"Starting a {AiccRd.Name(skill)} job needs the Content Editor role.");
    }

    private async Task EnsureReadyAsync(string skill, CancellationToken ct)
    {
        var readiness = await ReadinessAsync(skill, ct);
        if (!readiness.Ready)
            throw ApiException.Conflict("aicc_rd_not_ready", string.Join(" ", readiness.Items.Where(i => !i.Ok).Select(i => i.Message)));
    }

    private async Task<string> StartAsync(string skill, string kind, string key, string input, string[] steps, AiccActor actor, CancellationToken ct)
    {
        var job = await jobs.CreateAsync(new AiccCreateJobRequest(AiccRd.Agent(skill), kind, key, input, steps, null, null, null), actor, ct);
        if (job.Job.Status == AiccJobStatuses.Queued) await jobs.RequestRunAsync(job.Job.Id, actor, ct);
        return job.Job.Id;
    }
}

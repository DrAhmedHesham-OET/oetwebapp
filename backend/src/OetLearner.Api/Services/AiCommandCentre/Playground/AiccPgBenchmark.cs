using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiCommandCentre.Writing;
using OetLearner.Api.Services.TunableConfig;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.AiCommandCentre.Playground;

/// <summary>Small statistics shared by the cost benchmark and the monthly forecast.</summary>
public static class AiccPgStats
{
    /// <summary>The nearest-rank percentile (p from 0 to 1) of the values, or null when there are none.</summary>
    public static T? Percentile<T>(IEnumerable<T> values, double p) where T : struct, IComparable<T>
    {
        var sorted = values.OrderBy(v => v).ToList();
        if (sorted.Count == 0) return null;
        var rank = (int)Math.Ceiling(p * sorted.Count) - 1;
        return sorted[Math.Clamp(rank, 0, sorted.Count - 1)];
    }
}

/// <summary>Names of the cost benchmark (owner quality audit brief, 1 Dec 2026, section 09 "Cost acceptance evidence"). Each benchmark is one
/// <see cref="AiccDocument"/> of kind <see cref="DocKind"/>.</summary>
public static class AiccPgBench
{
    public const string DocKind = "pg_cost_benchmark";

    public const string Queued = "queued";
    public const string Running = "running";
    public const string Completed = "completed";
    public const string Failed = "failed";
    public const string StoppedBudget = "stopped_budget";

    public const string OpLetterOnly = "letter_only";
    public const string OpFull = "full_assessment";
    public const string OpWritingGeneration = "writing_generation";
    public const string OpSpeakingGeneration = "speaking_generation";

    public const string Baseline = "baseline";
    public const string Candidate = "candidate";

    public const string OutcomeOk = "ok";
    public const string OutcomeFailed = "failed";
    public const string OutcomeBudget = "budget";
    public const string OutcomeRefused = "refused";
    public const string OutcomeInterrupted = "interrupted";

    /// <summary>The Speaking Factory's scenario job kind (private in <c>AiccSpScenarioService</c>; the same string).</summary>
    public const string SpeakingScenarioKind = "speaking.scenario";

    /// <summary>A-02: the refusal text when <paramref name="usd"/> is above the approved budget per benchmark (Tunables), else null.</summary>
    public static string? OverApprovedCap(decimal usd)
    {
        var cap = (decimal)Tunables.AiccBenchMaxTotalUsd.Value;
        return usd <= cap ? null
            : "This benchmark would cost about $" + AiccSpend.Usd(usd) + ", above the approved budget of $" + AiccSpend.Usd(cap)
              + " per benchmark (Tunables: Cost benchmark: approved budget per benchmark). Use fewer items or repeats, or raise the budget once the owner approves it.";
    }

    /// <summary>Written into every ledger row of one run, so its calls can be read back. Item and repeat are 1-based. At most 53 characters.</summary>
    public static string CorrelationId(string benchmarkId, string profile, int item, int repeat)
        => "bench:" + benchmarkId + ":" + profile + ":" + item.ToString(CultureInfo.InvariantCulture) + ":" + repeat.ToString(CultureInfo.InvariantCulture);

    public static readonly IReadOnlyList<AiccPgBenchOperation> Operations =
    [
        new(OpLetterOnly, "Letter-only assessment", true,
            "Ids of earlier letter tests (Writing Factory, Assess candidate letter). Their case notes are ignored, so a full test can be used too.",
            "One quality-rating call per run (plus any bounded repair). Both profiles can be compared."),
        new(OpFull, "Full assessment (with case notes)", true,
            "Ids of earlier full letter tests (with case notes).",
            "Runs on the AI Pipelines grading order. The Command Centre's routing override does not apply to it, so only the baseline profile runs and the "
            + "benchmark measures cost and consistency between repeats."),
        new(OpWritingGeneration, "Writing pack generation", true,
            "Ids of earlier Writing Factory generation jobs (case notes and model answer).",
            "Each run is a real generation job on the same input and creates a new draft asset. A draft is never approved, staged or published by this tool."),
        new(OpSpeakingGeneration, "Speaking scenario generation", true,
            "Ids of earlier Speaking Factory scenario jobs.",
            "Each run is a real generation job on the same input and creates a new draft asset. A draft is never approved, staged or published by this tool."),
        new("review", "Independent review", false, "",
            "Not supported yet: a review moves the reviewed version through its states and records its findings on it, and there is no dry-run review to call."),
        new("page_read", "Page read (OCR)", false, "",
            "Not supported: a page read needs the uploaded page, and pages are never stored."),
        new("model_answer", "Model-answer-only generation", false, "",
            "Not supported: each run would add a new version to an existing asset."),
    ];

    public static AiccPgBenchOperation? Find(string? code)
        => Operations.FirstOrDefault(o => string.Equals(o.Code, (code ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase));

    internal static AiccPgBenchBody? Read(AiccDocument d) => JsonSupport.Deserialize<AiccPgBenchBody?>(d.BodyJson, null);

    internal static string Clip(string? value, int max)
    {
        var text = (value ?? string.Empty).Trim();
        return text.Length > max ? text[..max] : text;
    }
}

public sealed record AiccPgBenchOperation(string Code, string Label, bool Supported, string ItemHint, string Note);

public sealed record AiccPgBenchCatalogue(IReadOnlyList<AiccPgBenchOperation> Operations, int MaxItems, int MaxRepeats, IReadOnlyList<string> AllowedProviders);

/// <summary>The candidate profile: another provider and model, the light routing model, or no prompt-cache marker. Empty = no candidate profile.</summary>
public sealed record AiccPgBenchProfileInput(string? Provider = null, string? Model = null, bool LightRouting = false, bool DisablePromptCache = false);

public sealed record AiccPgBenchRequest(
    string Operation, IReadOnlyList<string>? ItemIds, int Repeats = 1, AiccPgBenchProfileInput? Candidate = null, string? Label = null, bool ConfirmSpend = false);

public sealed record AiccPgBenchEstimate(
    string Operation, int Items, int Repeats, int Profiles, int Runs, decimal PerRunUsd, decimal TotalUsd, string Basis, string? BlockMessage, IReadOnlyList<string> Notes);

public sealed record AiccPgBenchProfile(string Name, string Label, string? Provider, string? Model, bool LightRouting, bool DisablePromptCache);

/// <summary>One run: one item, one repeat, one profile. Figures come from the ledger rows the run wrote (read back by job id, ledger id or correlation id);
/// the latency is the run's wall-clock time.</summary>
public sealed record AiccPgBenchRun(
    string Key, string Profile, int Item, int Repeat, string ItemId, string Outcome, string? Error,
    int Calls, decimal CostUsd, long LatencyMs, long InputTokens, long OutputTokens, long CacheReadTokens, long CacheWriteTokens,
    int FailedCalls, int Retries, int Fallbacks, string? JobId, string? VersionId,
    IReadOnlyDictionary<string, string>? Criteria, IReadOnlyList<string>? FindingKeys, IReadOnlyDictionary<string, int>? ValidatorFindings,
    DateTimeOffset StartedAt, DateTimeOffset FinishedAt);

public sealed record AiccPgBenchProfileSummary(
    string Profile, int Runs, int OkRuns, int FailedRuns, int Calls, decimal TotalCostUsd, decimal? RunCostP50Usd, decimal? RunCostP95Usd,
    long? LatencyP50Ms, long? LatencyP95Ms, long InputTokens, long OutputTokens, long CacheReadTokens, long CacheWriteTokens, double? CacheReadSharePct,
    int FailedCalls, int Retries, int Fallbacks, double? RepeatCriterionAgreementPct, double? RepeatFindingOverlapPct,
    IReadOnlyDictionary<string, int>? ValidatorFindingsBySeverity);

public sealed record AiccPgBenchSummary(
    IReadOnlyList<AiccPgBenchProfileSummary> Profiles, double? CrossCriterionAgreementPct, double? CrossFindingOverlapPct, string QualityNote);

/// <summary>The stored body of one benchmark. The worker appends runs as they finish, so a restart continues where it stopped.</summary>
public sealed class AiccPgBenchBody
{
    public string Operation { get; set; } = string.Empty;
    public string? Label { get; set; }
    public List<string> ItemIds { get; set; } = [];
    public int Repeats { get; set; } = 1;
    public List<AiccPgBenchProfile> Profiles { get; set; } = [];
    public decimal EstimatePerRunUsd { get; set; }
    public decimal EstimateTotalUsd { get; set; }
    public string EstimateBasis { get; set; } = string.Empty;
    public string CreatedByName { get; set; } = string.Empty;
    public List<AiccPgBenchRun> Runs { get; set; } = [];
    public string? Error { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
}

public sealed record AiccPgBenchRow(
    string Id, string Status, string Operation, string? Label, int Items, int Repeats, int Profiles, int RunsDone, int RunsPlanned,
    decimal EstimateTotalUsd, decimal CostUsd, string CreatedByName, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed record AiccPgBenchView(
    string Id, string Status, string Operation, string? Label, IReadOnlyList<string> ItemIds, int Repeats, IReadOnlyList<AiccPgBenchProfile> Profiles,
    int RunsPlanned, decimal EstimatePerRunUsd, decimal EstimateTotalUsd, string EstimateBasis, IReadOnlyList<AiccPgBenchRun> Runs, AiccPgBenchSummary Summary,
    string? Error, string CreatedByName, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset? StartedAt, DateTimeOffset? FinishedAt);

public sealed record AiccPgBenchFile(byte[] Bytes, string FileName);

/// <summary>
/// The on-demand cost benchmark (owner quality audit brief, 1 Dec 2026, section 09): a Super Admin picks one operation and stored inputs, a baseline profile
/// (today's routing) and optionally a candidate profile (another model, the light model, or no prompt-cache marker), and the ai-worker runs every item
/// the chosen number of times on each profile. It measures cost, latency, tokens, cache use, failures, retries and fallbacks per profile from the
/// ledger, and agreement between repeats and between profiles. Never scheduled and never run in CI; every run is a real paid call under the
/// Command Centre's switches and dollar limits.
/// </summary>
public interface IAiccPgBenchmarkService
{
    AiccPgBenchCatalogue Catalogue();
    Task<AiccPgBenchEstimate> EstimateAsync(AiccPgBenchRequest request, CancellationToken ct);
    Task<AiccPgBenchRow> StartAsync(AiccPgBenchRequest request, AiccActor actor, CancellationToken ct);
    Task<IReadOnlyList<AiccPgBenchRow>> ListAsync(int take, CancellationToken ct);
    Task<AiccPgBenchView> GetAsync(string id, CancellationToken ct);
    Task<AiccPgBenchFile> CsvAsync(string id, AiccActor actor, CancellationToken ct);
}

public sealed class AiccPgBenchmarkService(
    LearnerDbContext db, IAiccTransaction tx, IAiccAuditService audit, IAiccSpendGuard guard, IAiccWrAssessService assessments,
    IAiccWrLetterOnlyAssessor letterOnly) : IAiccPgBenchmarkService
{
    private sealed record Plan(
        AiccPgBenchOperation Operation, List<string> ItemIds, int Repeats, List<AiccPgBenchProfile> Profiles, decimal PerRunUsd, string Basis,
        string Skill, string Purpose, List<string> Notes)
    {
        public int Runs => ItemIds.Count * Repeats * Profiles.Count;
        public decimal TotalUsd => decimal.Round(PerRunUsd * Runs, 4);
    }

    public AiccPgBenchCatalogue Catalogue()
        => new(AiccPgBench.Operations, Tunables.AiccBenchMaxItems.Value, Tunables.AiccBenchMaxRepeats.Value,
            AiccPgProviders.Allowed().OrderBy(p => p, StringComparer.Ordinal).ToList());

    public async Task<AiccPgBenchEstimate> EstimateAsync(AiccPgBenchRequest request, CancellationToken ct)
    {
        var plan = await PlanAsync(request, ct);
        var block = await guard.BudgetBlockAsync(plan.TotalUsd, ct);
        var capMessage = AiccPgBench.OverApprovedCap(plan.TotalUsd);
        return new AiccPgBenchEstimate(
            plan.Operation.Code, plan.ItemIds.Count, plan.Repeats, plan.Profiles.Count, plan.Runs, plan.PerRunUsd, plan.TotalUsd, plan.Basis,
            capMessage ?? (block is null ? null : block.Message + " The benchmark stops cleanly at the limit; the runs before it are kept."), plan.Notes);
    }

    public async Task<AiccPgBenchRow> StartAsync(AiccPgBenchRequest request, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can run a cost benchmark: every run is a paid call.");
        var plan = await PlanAsync(request, ct);

        // The switches and the dollar limits are checked now for one run, so the owner hears a refusal at once; the worker checks them again before every run.
        if (AiccPgBench.OverApprovedCap(plan.TotalUsd) is { } over) throw ApiException.Conflict("aicc_bench_over_budget", over);
        if (plan.Operation.Code == AiccPgBench.OpLetterOnly) await letterOnly.PreflightAsync(ct);
        await guard.EnsureCanSpendAsync(plan.Skill, plan.Purpose, plan.PerRunUsd, ct);
        AiccSpend.RequireConfirmation(plan.TotalUsd, request.ConfirmSpend,
            "a cost benchmark of " + plan.Runs.ToString(CultureInfo.InvariantCulture) + " paid run(s)");

        var body = new AiccPgBenchBody
        {
            Operation = plan.Operation.Code,
            Label = string.IsNullOrWhiteSpace(request.Label) ? null : AiccPgBench.Clip(request.Label, 120),
            ItemIds = plan.ItemIds,
            Repeats = plan.Repeats,
            Profiles = plan.Profiles,
            EstimatePerRunUsd = plan.PerRunUsd,
            EstimateTotalUsd = plan.TotalUsd,
            EstimateBasis = plan.Basis,
            CreatedByName = AiccPgBench.Clip(actor.Name, 120),
        };
        var now = AiccHash.NowMicros();
        var doc = new AiccDocument
        {
            Id = Guid.NewGuid().ToString("N"), Kind = AiccPgBench.DocKind, RefId = plan.Operation.Code, Status = AiccPgBench.Queued,
            BodyJson = JsonSupport.Serialize(body), CreatedBy = actor.Id, CreatedAt = now, UpdatedAt = now,
        };
        await tx.RunAsync(async () =>
        {
            db.AiccDocuments.Add(doc);
            await audit.AppendAsync(actor, "benchmark.started", AiccPgBench.DocKind, doc.Id, null,
                new
                {
                    operation = plan.Operation.Code, items = plan.ItemIds, repeats = plan.Repeats, profiles = plan.Profiles, runs = plan.Runs,
                    estimatePerRunUsd = plan.PerRunUsd, estimateTotalUsd = plan.TotalUsd,
                }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return Row(doc, body);
    }

    public async Task<IReadOnlyList<AiccPgBenchRow>> ListAsync(int take, CancellationToken ct)
    {
        var docs = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccPgBench.DocKind)
            .OrderByDescending(d => d.CreatedAt).Take(Math.Clamp(take, 1, 100)).ToListAsync(ct);
        return docs.Select(d => Row(d, AiccPgBench.Read(d) ?? new AiccPgBenchBody())).ToList();
    }

    public async Task<AiccPgBenchView> GetAsync(string id, CancellationToken ct)
    {
        var doc = await LoadAsync(id, ct);
        var body = AiccPgBench.Read(doc) ?? throw ApiException.Conflict("aicc_bench_unreadable", "That cost benchmark cannot be read.");
        var error = body.Error;
        if (error is null && doc.Status == AiccPgBench.Failed)
            error = "Stopped: no run finished for " + Tunables.AiccBenchStaleMinutes.Value.ToString(CultureInfo.InvariantCulture)
                    + " minutes, so the worker was probably restarted. The runs before it are kept.";
        return new AiccPgBenchView(
            doc.Id, doc.Status ?? string.Empty, body.Operation, body.Label, body.ItemIds, body.Repeats, body.Profiles,
            body.ItemIds.Count * body.Repeats * body.Profiles.Count, body.EstimatePerRunUsd, body.EstimateTotalUsd, body.EstimateBasis,
            body.Runs, Summarise(body), error, body.CreatedByName, doc.CreatedAt, doc.UpdatedAt, body.StartedAt, body.FinishedAt);
    }

    public async Task<AiccPgBenchFile> CsvAsync(string id, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can export a cost benchmark.");
        var doc = await LoadAsync(id, ct);
        var body = AiccPgBench.Read(doc) ?? throw ApiException.Conflict("aicc_bench_unreadable", "That cost benchmark cannot be read.");
        var inv = CultureInfo.InvariantCulture;
        var profiles = body.Profiles.ToDictionary(p => p.Name, StringComparer.Ordinal);
        var sb = new StringBuilder();
        sb.Append("benchmark_id,operation,profile,provider,model,light_routing,prompt_cache_off,item,item_id,repeat,outcome,calls,cost_usd,latency_ms,")
          .Append("input_tokens,output_tokens,cache_read_tokens,cache_write_tokens,failed_calls,retries,fallbacks,job_id,version_id,started_at,finished_at,error\r\n");
        foreach (var r in body.Runs)
        {
            profiles.TryGetValue(r.Profile, out var p);
            sb.Append(Cell(doc.Id)).Append(',').Append(Cell(body.Operation)).Append(',').Append(Cell(r.Profile)).Append(',')
              .Append(Cell(p?.Provider ?? "current routing")).Append(',').Append(Cell(p?.Model ?? "current routing")).Append(',')
              .Append(p?.LightRouting == true ? "yes" : "no").Append(',').Append(p?.DisablePromptCache == true ? "yes" : "no").Append(',')
              .Append(r.Item.ToString(inv)).Append(',').Append(Cell(r.ItemId)).Append(',').Append(r.Repeat.ToString(inv)).Append(',')
              .Append(Cell(r.Outcome)).Append(',').Append(r.Calls.ToString(inv)).Append(',').Append(r.CostUsd.ToString("0.######", inv)).Append(',')
              .Append(r.LatencyMs.ToString(inv)).Append(',').Append(r.InputTokens.ToString(inv)).Append(',').Append(r.OutputTokens.ToString(inv)).Append(',')
              .Append(r.CacheReadTokens.ToString(inv)).Append(',').Append(r.CacheWriteTokens.ToString(inv)).Append(',').Append(r.FailedCalls.ToString(inv)).Append(',')
              .Append(r.Retries.ToString(inv)).Append(',').Append(r.Fallbacks.ToString(inv)).Append(',').Append(Cell(r.JobId)).Append(',').Append(Cell(r.VersionId)).Append(',')
              .Append(r.StartedAt.ToString("O", inv)).Append(',').Append(r.FinishedAt.ToString("O", inv)).Append(',').Append(Cell(r.Error)).Append("\r\n");
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return new AiccPgBenchFile(bytes, "aicc-cost-benchmark-" + doc.CreatedAt.ToString("yyyyMMdd-HHmm", inv) + "-" + doc.Id[..Math.Min(8, doc.Id.Length)] + ".csv");
    }

    /// <summary>A cell a spreadsheet would read as a formula is written as text (a leading apostrophe); a cell with a comma, quote or line break is quoted.</summary>
    private static string Cell(string? value)
    {
        var text = value ?? string.Empty;
        if (text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r') text = "'" + text;
        return text.IndexOfAny(new[] { '"', ',', '\n', '\r' }) >= 0 ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
    }

    private async Task<AiccDocument> LoadAsync(string id, CancellationToken ct)
        => await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id && d.Kind == AiccPgBench.DocKind, ct)
           ?? throw ApiException.NotFound("aicc_bench_not_found", "That cost benchmark does not exist.");

    private static AiccPgBenchRow Row(AiccDocument d, AiccPgBenchBody body)
        => new(d.Id, d.Status ?? string.Empty, body.Operation, body.Label, body.ItemIds.Count, body.Repeats, body.Profiles.Count, body.Runs.Count,
            body.ItemIds.Count * body.Repeats * body.Profiles.Count, body.EstimateTotalUsd, body.Runs.Sum(r => r.CostUsd), body.CreatedByName, d.CreatedAt, d.UpdatedAt);

    private async Task<Plan> PlanAsync(AiccPgBenchRequest request, CancellationToken ct)
    {
        var op = AiccPgBench.Find(request.Operation)
                 ?? throw ApiException.Validation("aicc_bench_operation", "Choose an operation: " + string.Join(", ", AiccPgBench.Operations.Where(o => o.Supported).Select(o => o.Code)) + ".");
        if (!op.Supported) throw ApiException.Conflict("aicc_bench_unsupported", op.Label + ": " + op.Note);

        var ids = (request.ItemIds ?? []).Select(i => (i ?? string.Empty).Trim()).Where(i => i.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        var maxItems = Tunables.AiccBenchMaxItems.Value;
        if (ids.Count == 0 || ids.Count > maxItems)
            throw ApiException.Validation("aicc_bench_items", $"Give 1 to {maxItems} item ids (Tunables: Cost benchmark: most items).");
        if (ids.Any(i => i.Length > 64)) throw ApiException.Validation("aicc_bench_item_invalid", "An item id is at most 64 characters.");
        var maxRepeats = Tunables.AiccBenchMaxRepeats.Value;
        if (request.Repeats < 1 || request.Repeats > maxRepeats)
            throw ApiException.Validation("aicc_bench_repeats", $"Choose 1 to {maxRepeats} repeats (Tunables: Cost benchmark: most repeats).");

        var notes = new List<string> { op.Note };
        var profiles = new List<AiccPgBenchProfile> { new(AiccPgBench.Baseline, "Baseline (current routing)", null, null, false, false) };
        var c = request.Candidate;
        var provider = (c?.Provider ?? string.Empty).Trim().ToLowerInvariant();
        var model = (c?.Model ?? string.Empty).Trim();
        if (c is not null && (provider.Length > 0 || model.Length > 0 || c.LightRouting || c.DisablePromptCache))
        {
            if (op.Code == AiccPgBench.OpFull)
                throw ApiException.Validation("aicc_bench_full_baseline_only",
                    "A full assessment runs on the AI Pipelines grading order, which the Command Centre's routing override does not change. Run it with the baseline profile only: it measures cost and consistency between repeats.");
            if ((provider.Length == 0) != (model.Length == 0))
                throw ApiException.Validation("aicc_bench_provider_model", "Give the candidate's provider and model together, or neither.");
            if (provider.Length > 0 && !AiccPgProviders.Allowed().Contains(provider))
                throw ApiException.Validation("aicc_provider_not_allowed", $"The provider '{provider}' is not in the allowed list (Tunables: Providers the Command Centre may call).");
            if (model.Length > 128) throw ApiException.Validation("aicc_bench_model_invalid", "A model name is at most 128 characters.");
            var parts = new List<string>();
            if (provider.Length > 0) parts.Add(provider + " / " + model);
            if (c.LightRouting) parts.Add("light routing");
            if (c.DisablePromptCache) parts.Add("prompt cache off");
            profiles.Add(new AiccPgBenchProfile(AiccPgBench.Candidate, "Candidate (" + string.Join(", ", parts) + ")",
                provider.Length > 0 ? provider : null, model.Length > 0 ? model : null, c.LightRouting, c.DisablePromptCache));
            if (c.LightRouting) notes.Add("Light routing uses the light model an administrator set on the Tunables page; when none is set it changes nothing.");
            notes.Add("The estimate uses the baseline's cost; the candidate profile may cost more or less, which is what the benchmark measures.");
        }

        decimal perRun;
        string basis;
        string skill;
        string purpose;
        if (op.Code is AiccPgBench.OpLetterOnly or AiccPgBench.OpFull)
        {
            var docs = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccWrAssess.DocKind && ids.Contains(d.Id)).ToListAsync(ct);
            var missing = ids.Where(i => docs.All(d => d.Id != i)).ToList();
            if (missing.Count > 0) throw ApiException.Validation("aicc_bench_item_missing", "No stored letter test has the id(s): " + string.Join(", ", missing) + ".");
            foreach (var d in docs)
            {
                var view = AiccWrAssessService.View(d);
                if (string.IsNullOrWhiteSpace(view.Input.LetterText))
                    throw ApiException.Validation("aicc_bench_item_empty", $"The letter test {d.Id} has no letter.");
                if (op.Code == AiccPgBench.OpFull && view.Mode != AiccWrAssessService.ModeFull)
                    throw ApiException.Validation("aicc_bench_item_not_full", $"The letter test {d.Id} has no case notes, so it cannot be run as a full assessment.");
            }

            var estimates = await assessments.EstimatesAsync(ct);
            var estimate = op.Code == AiccPgBench.OpFull ? estimates.Full : estimates.LetterOnly;
            perRun = estimate.Usd;
            basis = "One run is estimated at $" + AiccSpend.Usd(perRun) + ": " + estimate.Basis + ".";
            skill = AiccSkills.Writing;
            purpose = AiccPurposes.Review;
            if (op.Code == AiccPgBench.OpFull)
                notes.Add("Each full run also writes one ledger line (kind assessment_full) holding its estimate and, where its AI usage rows can be tied to it, their summed cost.");
        }
        else
        {
            var writing = op.Code == AiccPgBench.OpWritingGeneration;
            var agent = writing ? AiccAgentTypes.WritingGenerator : AiccAgentTypes.SpeakingFactory;
            var kind = writing ? AiccWrConstants.JobKindFull : AiccPgBench.SpeakingScenarioKind;
            var jobs = await db.AiccJobs.AsNoTracking().Where(j => ids.Contains(j.Id))
                .Select(j => new { j.Id, j.AgentId, j.Kind, j.EstimatedCostUsd }).ToListAsync(ct);
            var missing = ids.Where(i => jobs.All(j => j.Id != i)).ToList();
            if (missing.Count > 0) throw ApiException.Validation("aicc_bench_item_missing", "No generation job has the id(s): " + string.Join(", ", missing) + ".");
            var wrong = jobs.Where(j => j.AgentId != agent || j.Kind != kind).Select(j => j.Id).ToList();
            if (wrong.Count > 0)
                throw ApiException.Validation("aicc_bench_item_kind",
                    "These jobs are not " + (writing ? "Writing pack generation jobs (kind " + kind + ")" : "Speaking scenario jobs (kind " + kind + ")") + ": " + string.Join(", ", wrong) + ".");

            var costs = await db.AiccLedgerEntries.AsNoTracking().Where(l => l.JobId != null && ids.Contains(l.JobId))
                .Select(l => new { l.JobId, Usd = l.ActualChargeUsd ?? l.EstimatedCostUsd }).ToListAsync(ct);
            var measured = costs.GroupBy(l => l.JobId!, StringComparer.Ordinal).Select(g => g.Sum(x => x.Usd)).Where(v => v > 0m).ToList();
            if (measured.Count > 0)
            {
                perRun = decimal.Round(measured.Average(), 4);
                basis = "One run is estimated at $" + AiccSpend.Usd(perRun) + ": the average recorded cost of " + measured.Count.ToString(CultureInfo.InvariantCulture) + " of the chosen jobs in the ledger.";
            }
            else
            {
                perRun = decimal.Round(jobs.Count == 0 ? 0m : jobs.Average(j => j.EstimatedCostUsd), 4);
                basis = "One run is estimated at $" + AiccSpend.Usd(perRun) + ": the chosen jobs have no recorded cost, so this is the average of their own estimates.";
            }

            skill = writing ? AiccSkills.Writing : AiccSkills.Speaking;
            purpose = AiccPurposes.Generation;
        }

        return new Plan(op, ids, request.Repeats, profiles, perRun, basis, skill, purpose, notes);
    }

    // ── Summary ────────────────────────────────────────────────────────────

    internal static AiccPgBenchSummary Summarise(AiccPgBenchBody body)
    {
        var summaries = new List<AiccPgBenchProfileSummary>();
        foreach (var profile in body.Profiles)
        {
            var runs = body.Runs.Where(r => r.Profile == profile.Name).ToList();
            var ok = runs.Where(r => r.Outcome == AiccPgBench.OutcomeOk).ToList();
            var input = runs.Sum(r => r.InputTokens);
            var read = runs.Sum(r => r.CacheReadTokens);
            var write = runs.Sum(r => r.CacheWriteTokens);
            var all = input + read + write;
            var pairs = RepeatPairs(ok);
            Dictionary<string, int>? severities = null;
            if (ok.Any(r => r.ValidatorFindings is not null))
            {
                severities = ok.Where(r => r.ValidatorFindings is not null).SelectMany(r => r.ValidatorFindings!)
                    .GroupBy(kv => kv.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Sum(kv => kv.Value), StringComparer.Ordinal);
            }

            summaries.Add(new AiccPgBenchProfileSummary(
                profile.Name, runs.Count, ok.Count, runs.Count(r => r.Outcome == AiccPgBench.OutcomeFailed), runs.Sum(r => r.Calls), runs.Sum(r => r.CostUsd),
                AiccPgStats.Percentile(ok.Select(r => r.CostUsd), 0.5), AiccPgStats.Percentile(ok.Select(r => r.CostUsd), 0.95),
                AiccPgStats.Percentile(ok.Select(r => r.LatencyMs), 0.5), AiccPgStats.Percentile(ok.Select(r => r.LatencyMs), 0.95),
                input, runs.Sum(r => r.OutputTokens), read, write, all == 0 ? (double?)null : Math.Round(read * 100d / all, 1),
                runs.Sum(r => r.FailedCalls), runs.Sum(r => r.Retries), runs.Sum(r => r.Fallbacks),
                Mean(pairs.Select(p => CriterionAgreement(p.A.Criteria, p.B.Criteria))), Mean(pairs.Select(p => FindingOverlap(p.A.FindingKeys, p.B.FindingKeys))),
                severities));
        }

        double? crossCriteria = null;
        double? crossFindings = null;
        if (body.Profiles.Count == 2)
        {
            var baseline = body.Runs.Where(r => r.Profile == AiccPgBench.Baseline && r.Outcome == AiccPgBench.OutcomeOk).ToList();
            var candidate = body.Runs.Where(r => r.Profile == AiccPgBench.Candidate && r.Outcome == AiccPgBench.OutcomeOk).ToList();
            // The same item and the same repeat on both profiles.
            var pairs = baseline.Join(candidate, a => (a.Item, a.Repeat), b => (b.Item, b.Repeat), (a, b) => (A: a, B: b)).ToList();
            crossCriteria = Mean(pairs.Select(p => CriterionAgreement(p.A.Criteria, p.B.Criteria)));
            crossFindings = Mean(pairs.Select(p => FindingOverlap(p.A.FindingKeys, p.B.FindingKeys)));
        }

        return new AiccPgBenchSummary(summaries, crossCriteria, crossFindings, QualityNote(body.Operation));
    }

    private static string QualityNote(string operation) => operation switch
    {
        AiccPgBench.OpFull =>
            "A full assessment runs on the AI Pipelines grading order. The Command Centre's routing override does not apply to it, so there is no candidate profile: "
            + "this benchmark measures its cost and its consistency between repeats only. Criterion agreement = the share of criteria that got the same score. "
            + "Finding overlap = shared findings / all findings (a finding is its rule id plus the quoted words); two runs with no findings count as 100%.",
        AiccPgBench.OpLetterOnly =>
            "Criterion agreement = the share of assessed criteria (Content is never assessed without case notes) that got the same level. "
            + "Finding overlap = shared findings / all findings (a finding is its rule id plus the quoted words); two runs with no findings count as 100%. "
            + "Between repeats compares runs of the same item on one profile; between profiles compares the same item and repeat on both.",
        _ =>
            "Each run is a real generation job and creates a new draft asset (never approved, staged or published by this tool). Quality = the code validator "
            + "findings recorded on each draft, by severity. Agreement between drafts is not measured: two generated packs are not expected to match.",
    };

    private static List<(AiccPgBenchRun A, AiccPgBenchRun B)> RepeatPairs(List<AiccPgBenchRun> ok)
    {
        var pairs = new List<(AiccPgBenchRun A, AiccPgBenchRun B)>();
        foreach (var group in ok.GroupBy(r => r.Item))
        {
            var list = group.OrderBy(r => r.Repeat).ToList();
            for (var i = 0; i < list.Count; i++)
            {
                for (var j = i + 1; j < list.Count; j++) pairs.Add((list[i], list[j]));
            }
        }

        return pairs;
    }

    private static double? CriterionAgreement(IReadOnlyDictionary<string, string>? a, IReadOnlyDictionary<string, string>? b)
    {
        if (a is null || b is null) return null;
        var common = a.Keys.Where(b.ContainsKey).ToList();
        if (common.Count == 0) return null;
        return common.Count(k => string.Equals(a[k], b[k], StringComparison.OrdinalIgnoreCase)) * 100d / common.Count;
    }

    private static double? FindingOverlap(IReadOnlyList<string>? a, IReadOnlyList<string>? b)
    {
        if (a is null || b is null) return null;
        var left = a.ToHashSet(StringComparer.Ordinal);
        var right = b.ToHashSet(StringComparer.Ordinal);
        var union = left.Union(right).Count();
        if (union == 0) return 100d;
        return left.Intersect(right).Count() * 100d / union;
    }

    private static double? Mean(IEnumerable<double?> values)
    {
        var list = values.Where(v => v.HasValue).Select(v => v!.Value).ToList();
        return list.Count == 0 ? (double?)null : Math.Round(list.Average(), 1);
    }
}

/// <summary>
/// Runs queued cost benchmarks one at a time in the ai-worker (never in a web request, never on a schedule of its own: it only picks up what a Super Admin
/// started). Before every run it checks the Command Centre's dollar limits and stops cleanly when one is reached. A shutdown records the run in flight as
/// interrupted and puts the benchmark back on the queue; the next start continues with the runs not yet done (an interrupted run is never re-run: it may
/// already have been paid).
/// </summary>
public sealed class AiccPgBenchmarkWorker(IServiceScopeFactory scopes, ILogger<AiccPgBenchmarkWorker> logger) : BackgroundService
{
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private const int MaxFindingKeys = 200;

    private sealed record RunResult(
        string Outcome, string? Error, string? JobId, string? VersionId, IReadOnlyList<string> LedgerIds,
        Dictionary<string, string>? Criteria, List<string>? FindingKeys, Dictionary<string, int>? Validator);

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
                logger.LogError(ex, "Cost benchmark sweep failed.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Tunables.AiccBenchPollSeconds.Value), stoppingToken);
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

        // A running benchmark with no finished run for this long was cut short by a restart that could not put it back.
        var staleBefore = now - TimeSpan.FromMinutes(Tunables.AiccBenchStaleMinutes.Value);
        await db.AiccDocuments.Where(d => d.Kind == AiccPgBench.DocKind && d.Status == AiccPgBench.Running && d.UpdatedAt < staleBefore)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, AiccPgBench.Failed).SetProperty(d => d.UpdatedAt, now), ct);

        var next = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccPgBench.DocKind && d.Status == AiccPgBench.Queued)
            .OrderBy(d => d.CreatedAt).Select(d => d.Id).FirstOrDefaultAsync(ct);
        if (next is null) return;
        var claimed = await db.AiccDocuments.Where(d => d.Id == next && d.Status == AiccPgBench.Queued)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, AiccPgBench.Running).SetProperty(d => d.UpdatedAt, now), ct);
        if (claimed == 0) return;

        var doc = await db.AiccDocuments.AsNoTracking().FirstAsync(d => d.Id == next, ct);
        var body = AiccPgBench.Read(doc);
        if (body is null)
        {
            await SaveAsync(db, next, AiccPgBench.Failed, null);
            return;
        }

        body.StartedAt ??= DateTimeOffset.UtcNow;
        var done = body.Runs.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        // The person who started it, with the role the start required: generation jobs are created and run under this identity.
        var actor = new AiccActor(doc.CreatedBy, string.IsNullOrWhiteSpace(body.CreatedByName) ? "Cost benchmark" : body.CreatedByName, AiccActor.RoleSuperAdmin);
        var plan = (from repeat in Enumerable.Range(1, Math.Max(1, body.Repeats))
                    from item in Enumerable.Range(1, body.ItemIds.Count)
                    from profile in body.Profiles
                    select (Repeat: repeat, Item: item, Profile: profile)).ToList();

        var status = AiccPgBench.Completed;
        string? error = null;
        try
        {
            foreach (var step in plan)
            {
                var key = AiccPgBench.CorrelationId(doc.Id, step.Profile.Name, step.Item, step.Repeat);
                if (done.Contains(key)) continue;
                ct.ThrowIfCancellationRequested();

                // Stop cleanly when the next run would pass the daily or the monthly dollar limit.
                var block = await scope.ServiceProvider.GetRequiredService<IAiccSpendGuard>().BudgetBlockAsync(body.EstimatePerRunUsd, ct);
                if (block is not null)
                {
                    status = AiccPgBench.StoppedBudget;
                    error = block.Message;
                    break;
                }

                // A-02: the benchmark's own approved budget (spent so far plus the next run's estimate).
                if (AiccPgBench.OverApprovedCap(body.Runs.Sum(r => r.CostUsd) + body.EstimatePerRunUsd) is { } over)
                {
                    status = AiccPgBench.StoppedBudget;
                    error = over;
                    break;
                }

                AiccPgBenchRun run;
                var started = DateTimeOffset.UtcNow;
                try
                {
                    run = await RunOneAsync(body, key, step.Item, step.Repeat, step.Profile, actor, started, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    // Shutdown: the run in flight is recorded as interrupted (it may already have been paid) and the benchmark goes back on the queue.
                    body.Runs.Add(Empty(key, step.Profile.Name, step.Item, step.Repeat, body.ItemIds[step.Item - 1], AiccPgBench.OutcomeInterrupted,
                        "The worker stopped during this run.", started));
                    await SaveAsync(db, next, AiccPgBench.Queued, body);
                    throw;
                }

                body.Runs.Add(run);
                done.Add(key);
                await SaveAsync(db, next, AiccPgBench.Running, body);
                if (run.Outcome == AiccPgBench.OutcomeBudget)
                {
                    status = AiccPgBench.StoppedBudget;
                    error = run.Error;
                    break;
                }

                if (run.Outcome == AiccPgBench.OutcomeRefused)
                {
                    status = AiccPgBench.Failed;
                    error = run.Error;
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await db.AiccDocuments.Where(d => d.Id == next && d.Status == AiccPgBench.Running)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, AiccPgBench.Queued).SetProperty(d => d.UpdatedAt, AiccHash.NowMicros()), CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            status = AiccPgBench.Failed;
            error = ex is ApiException api ? api.Message : $"The benchmark could not finish ({ex.GetType().Name}).";
            logger.LogWarning(ex, "Cost benchmark {Id} failed.", next);
        }

        body.Error = error;
        body.FinishedAt = DateTimeOffset.UtcNow;
        await SaveAsync(db, next, status, body);
        await AuditFinishedAsync(next, status, body);
    }

    private static async Task SaveAsync(LearnerDbContext db, string id, string status, AiccPgBenchBody? body)
    {
        var now = AiccHash.NowMicros();
        if (body is null)
        {
            await db.AiccDocuments.Where(d => d.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, status).SetProperty(d => d.UpdatedAt, now), CancellationToken.None);
            return;
        }

        var json = JsonSupport.Serialize(body);
        await db.AiccDocuments.Where(d => d.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, status).SetProperty(d => d.BodyJson, json).SetProperty(d => d.UpdatedAt, now), CancellationToken.None);
    }

    private async Task AuditFinishedAsync(string id, string status, AiccPgBenchBody body)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var sp = scope.ServiceProvider;
            var auditDb = sp.GetRequiredService<LearnerDbContext>();
            var auditor = sp.GetRequiredService<IAiccAuditService>();
            await sp.GetRequiredService<IAiccTransaction>().RunAsync(async () =>
            {
                await auditor.AppendAsync(AiccActor.System("Cost benchmark"), "benchmark.finished", AiccPgBench.DocKind, id, null,
                    new
                    {
                        status, runs = body.Runs.Count, okRuns = body.Runs.Count(r => r.Outcome == AiccPgBench.OutcomeOk),
                        costUsd = body.Runs.Sum(r => r.CostUsd), error = body.Error,
                    }, null, CancellationToken.None);
                await auditDb.SaveChangesAsync(CancellationToken.None);
            }, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The finish of cost benchmark {Id} could not be audited.", id);
        }
    }

    private static AiccPgBenchRun Empty(string key, string profile, int item, int repeat, string itemId, string outcome, string? error, DateTimeOffset started)
        => new(key, profile, item, repeat, itemId, outcome, error, 0, 0m, (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds, 0, 0, 0, 0, 0, 0, 0,
            null, null, null, null, null, started, DateTimeOffset.UtcNow);

    /// <summary>One run in its own scope, so a failed run leaves nothing tracked behind. The routing profile is in force for every Command Centre model call it makes.</summary>
    private async Task<AiccPgBenchRun> RunOneAsync(
        AiccPgBenchBody body, string cid, int item, int repeat, AiccPgBenchProfile profile, AiccActor actor, DateTimeOffset started, CancellationToken ct)
    {
        var itemId = body.ItemIds[item - 1];
        var watch = Stopwatch.StartNew();
        await using var runScope = scopes.CreateAsyncScope();
        var sp = runScope.ServiceProvider;
        var routing = new AiccRoutingProfile(profile.Name, profile.Provider, profile.Model, profile.DisablePromptCache, profile.LightRouting, cid);

        RunResult result;
        try
        {
            result = body.Operation switch
            {
                AiccPgBench.OpLetterOnly => await LetterOnlyAsync(sp, itemId, cid, routing, actor, ct),
                AiccPgBench.OpFull => await FullAsync(sp, itemId, cid, body.EstimatePerRunUsd, actor, ct),
                AiccPgBench.OpWritingGeneration or AiccPgBench.OpSpeakingGeneration => await GenerationAsync(sp, itemId, cid, body.EstimatePerRunUsd, routing, actor, ct),
                _ => new RunResult(AiccPgBench.OutcomeRefused, "This operation cannot be benchmarked.", null, null, [], null, null, null),
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            result = Failure(ex);
            logger.LogWarning(ex, "Cost benchmark run {Run} failed.", cid);
        }

        watch.Stop();
        var finished = DateTimeOffset.UtcNow;

        // The run's ledger rows: its job's rows, the rows it reported, and every row carrying its correlation id.
        var db = sp.GetRequiredService<LearnerDbContext>();
        var since = started - TimeSpan.FromMinutes(1);
        var needle = "\"correlationId\":\"" + cid + "\"";
        var jobId = result.JobId;
        var ledgerIds = result.LedgerIds.ToList();
        var rows = await db.AiccLedgerEntries.AsNoTracking()
            .Where(l => l.CreatedAt >= since
                        && ((jobId != null && l.JobId == jobId) || ledgerIds.Contains(l.Id) || (l.DetailJson != null && l.DetailJson.Contains(needle))))
            .ToListAsync(CancellationToken.None);
        var details = rows.Select(l => (Row: l, Detail: AiccLedgerDetail.Parse(l.DetailJson))).ToList();
        // Page reads and voice previews count pages and characters; a full assessment's line holds no tokens (they are in the AI usage records).
        var tokenRows = details.Where(d => d.Row.Kind is not ("ocr" or "voice" or "assessment_full")).ToList();

        return new AiccPgBenchRun(
            Key: cid, Profile: profile.Name, Item: item, Repeat: repeat, ItemId: itemId, Outcome: result.Outcome, Error: result.Error,
            Calls: rows.Count, CostUsd: rows.Sum(l => l.ActualChargeUsd ?? l.EstimatedCostUsd), LatencyMs: watch.ElapsedMilliseconds,
            InputTokens: tokenRows.Sum(d => d.Row.InputUnits), OutputTokens: tokenRows.Sum(d => d.Row.OutputUnits),
            CacheReadTokens: tokenRows.Sum(d => d.Row.CachedUnits), CacheWriteTokens: tokenRows.Sum(d => d.Detail.CacheWriteTokens),
            FailedCalls: rows.Count(l => l.Status != "ok"), Retries: rows.Sum(l => l.Retries), Fallbacks: details.Count(d => d.Detail.FallbackServed),
            JobId: result.JobId, VersionId: result.VersionId, Criteria: result.Criteria, FindingKeys: result.FindingKeys, ValidatorFindings: result.Validator,
            StartedAt: started, FinishedAt: finished);
    }

    private static RunResult Failure(Exception ex)
    {
        if (ex is ApiException api)
        {
            // A dollar limit stops the benchmark cleanly; a switch that is off stops it too (every further run would be refused the same way).
            var outcome = api.ErrorCode switch
            {
                "aicc_daily_cap_reached" or "aicc_monthly_cap_reached" => AiccPgBench.OutcomeBudget,
                "aicc_review_disabled" or "aicc_generation_disabled" or "aicc_writing_paid_off" or "aicc_agent_not_active" or "aicc_no_bundle" or "aicc_funding_unverified" => AiccPgBench.OutcomeRefused,
                _ => AiccPgBench.OutcomeFailed,
            };
            return new RunResult(outcome, AiccPgBench.Clip(api.Message, 500), null, null, [], null, null, null);
        }

        return new RunResult(AiccPgBench.OutcomeFailed, $"The run failed ({ex.GetType().Name}).", null, null, [], null, null, null);
    }

    private static async Task<T> WithRoutingAsync<T>(AiccRoutingProfile routing, Func<Task<T>> work)
    {
        using (AiccRoutingOverride.Use(routing))
        {
            return await work();
        }
    }

    private static async Task<AiccWrAssessView> LoadTestAsync(IServiceProvider sp, string itemId, CancellationToken ct)
    {
        var doc = await sp.GetRequiredService<LearnerDbContext>().AiccDocuments.AsNoTracking()
                      .FirstOrDefaultAsync(d => d.Id == itemId && d.Kind == AiccWrAssess.DocKind, ct)
                  ?? throw ApiException.NotFound("aicc_bench_item_missing", "The stored letter test " + itemId + " no longer exists.");
        return AiccWrAssessService.View(doc);
    }

    private static string FindingKey(string? ruleId, string? quote)
        => (string.IsNullOrWhiteSpace(ruleId) ? "(no rule)" : ruleId.Trim()) + "|" + Spaces.Replace((quote ?? string.Empty).Trim().ToLowerInvariant(), " ");

    private static async Task<RunResult> LetterOnlyAsync(IServiceProvider sp, string itemId, string cid, AiccRoutingProfile routing, AiccActor actor, CancellationToken ct)
    {
        var view = await LoadTestAsync(sp, itemId, ct);
        // The case notes are left out (a letter-only run), and no draft id is passed, so the run's calls carry the benchmark's correlation id.
        var input = view.Input with { CaseNotes = string.Empty, DraftId = null, ConfirmSpend = false };
        var assessor = sp.GetRequiredService<IAiccWrLetterOnlyAssessor>();
        var result = await WithRoutingAsync(routing, () => assessor.AssessAsync(cid, input, view.Detection?.LetterType, actor.Id, ct));
        var criteria = result.Criteria.Where(c => c.Status != AiccWrLetterOnlyAssessor.StatusUnavailable)
            .GroupBy(c => c.Code, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Level ?? g.First().Score?.ToString(CultureInfo.InvariantCulture) ?? string.Empty, StringComparer.Ordinal);
        var findings = result.Findings
            .Select(f => FindingKey(string.IsNullOrWhiteSpace(f.RuleId) ? "criterion:" + f.Criterion : f.RuleId, f.Quote))
            .Distinct(StringComparer.Ordinal).Take(MaxFindingKeys).ToList();
        return new RunResult(AiccPgBench.OutcomeOk, null, null, null, result.Model.LedgerEntryIds, criteria, findings, null);
    }

    /// <summary>A full assessment runs on the platform's own grading order (AI Pipelines): the routing override is deliberately not applied. It writes the
    /// same one ledger line the letter test writes, with the benchmark's correlation id, so the dollar limits and the reports count it.</summary>
    private async Task<RunResult> FullAsync(IServiceProvider sp, string itemId, string cid, decimal estimate, AiccActor actor, CancellationToken ct)
    {
        var view = await LoadTestAsync(sp, itemId, ct);
        if (view.Mode != AiccWrAssessService.ModeFull)
            return new RunResult(AiccPgBench.OutcomeFailed, "This letter test has no case notes.", null, null, [], null, null, null);
        // The same funding gate as the Assess candidate letter tool (A-01): the run uses only the providers of the saved grading order that pass it, or stops the benchmark with nothing charged.
        var route = await sp.GetRequiredService<IAiccWrFullRouteResolver>().ResolveAsync(ct);
        if (route.GradeRefusal() is { } refusal) throw ApiException.Conflict("aicc_funding_unverified", refusal);
        await sp.GetRequiredService<IAiccSpendGuard>().EnsureCanSpendAsync(AiccSkills.Writing, AiccPurposes.Review, estimate, ct);

        var input = view.Input;
        var started = DateTimeOffset.UtcNow;
        WritingLetterAssessmentResult? result = null;
        string? failure = null;
        try
        {
            result = await sp.GetRequiredService<IWritingSubmissionEvaluationPipeline>().AssessLetterAsync(
                new WritingLetterAssessmentRequest(
                    input.Profession, input.LetterType, input.TaskText, input.CaseNotes, input.LetterText, input.TodayDate,
                    Transcribed: input.Transcribed, TranscriptConfirmed: input.TranscriptConfirmed, WriterRole: input.WriterRole,
                    AllowedProviders: route.GradeAllowed, SkipSecondaryReview: route.ReviewWouldRun && !route.ReviewRuns, SecondaryReviewSkipNote: route.ReviewSkipNote),
                actor.Id, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            failure = ex is ApiException api ? AiccPgBench.Clip(api.Message, 300) : $"The assessment could not finish ({ex.GetType().Name}).";
        }

        var ledgerId = await RecordFullAsync(cid, actor.Id, result, failure, estimate, started);
        IReadOnlyList<string> ledgerIds = ledgerId is null ? Array.Empty<string>() : new[] { ledgerId };
        if (result is null)
            return new RunResult(AiccPgBench.OutcomeFailed, failure, null, null, ledgerIds, null, null, null);

        var criteria = result.Criteria.GroupBy(c => c.Code, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Score.ToString(CultureInfo.InvariantCulture), StringComparer.Ordinal);
        var findings = result.Findings.Where(f => !f.IsGroupedDuplicate)
            .Select(f => FindingKey(f.RuleId ?? f.RuleSource ?? "criterion:" + f.Criterion, f.Quote))
            .Distinct(StringComparer.Ordinal).Take(MaxFindingKeys).ToList();
        return new RunResult(AiccPgBench.OutcomeOk, null, null, null, ledgerIds, criteria, findings, null);
    }

    private async Task<string?> RecordFullAsync(string cid, string actorId, WritingLetterAssessmentResult? result, string? failure, decimal estimate, DateTimeOffset startedAt)
    {
        try
        {
            await using var ledgerScope = scopes.CreateAsyncScope();
            var finished = DateTimeOffset.UtcNow;
            var ok = failure is null && result is not null;
            var model = result?.Versions.GradingModel;
            // The provider that really served the grade; the label is only the fallback when the run failed before any provider answered.
            var served = result?.Versions.GradingProvider;
            var entry = await ledgerScope.ServiceProvider.GetRequiredService<IAiccLedgerService>().RecordAsync(new AiccLedgerEntry
            {
                Id = Guid.NewGuid().ToString("N"),
                AgentId = AiccAgentTypes.WritingGenerator,
                Kind = AiccWrAssessService.LedgerKindFull,
                Provider = string.IsNullOrWhiteSpace(served) ? AiccWrAssessService.FullProviderLabel : served.Trim(),
                Model = string.IsNullOrWhiteSpace(model) ? null : (model.Length <= 128 ? model : model[..128]),
                LatencyMs = (int)Math.Min(int.MaxValue, (finished - startedAt).TotalMilliseconds),
                Status = ok ? "ok" : "error",
                ErrorCode = ok ? null : "assessment_failed",
                // The estimate stays on a failed run too: the grader may already have been paid.
                EstimatedCostUsd = estimate,
                ActualChargeUsd = result?.ActualCostUsd,
                ActorId = actorId,
                CreatedAt = finished,
                DetailJson = new AiccLedgerDetail(
                    Operation: AiccWrAssessService.LedgerKindFull, Role: "full", StartedAt: startedAt, FinishedAt: finished, Outcome: ok ? "ok" : "error",
                    FailureReason: ok ? null : failure, CorrelationId: cid).ToJson(),
            }, CancellationToken.None);
            return entry.Id;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The full assessment of benchmark run {Run} could not be written to the Command Centre ledger.", cid);
            return null;
        }
    }

    /// <summary>A real generation job on the stored input of an earlier job, created and run under the benchmark starter's identity. It pins the agent's
    /// current bundle (as a new job does) and creates a new draft asset.</summary>
    private static async Task<RunResult> GenerationAsync(
        IServiceProvider sp, string itemId, string cid, decimal estimate, AiccRoutingProfile routing, AiccActor actor, CancellationToken ct)
    {
        var db = sp.GetRequiredService<LearnerDbContext>();
        var source = await db.AiccJobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == itemId, ct)
                     ?? throw ApiException.NotFound("aicc_bench_item_missing", "The generation job " + itemId + " no longer exists.");
        var steps = await db.AiccJobSteps.AsNoTracking().Where(s => s.JobId == itemId).OrderBy(s => s.Ordinal).Select(s => s.Name).ToArrayAsync(ct);
        var jobs = sp.GetRequiredService<IAiccJobService>();
        var created = await jobs.CreateAsync(
            new AiccCreateJobRequest(source.AgentId, source.Kind, cid, source.InputJson, steps.Length == 0 ? null : steps, null, estimate, null), actor, ct);
        var finished = await WithRoutingAsync(routing, () => jobs.RunAsync(created.Job.Id, actor, ct));
        var job = finished.Job;

        Dictionary<string, int>? validator = null;
        if (job.ResultAssetVersionId is { } versionId)
        {
            var counts = await db.AiccFindings.AsNoTracking()
                .Where(f => f.AssetVersionId == versionId && f.ReviewerRole == AiccRoles.CodeValidator)
                .GroupBy(f => f.Severity).Select(g => new { Severity = g.Key, Count = g.Count() }).ToListAsync(CancellationToken.None);
            validator = counts.ToDictionary(c => c.Severity, c => c.Count, StringComparer.Ordinal);
        }

        var outcome = job.Status == AiccJobStatuses.Completed
            ? AiccPgBench.OutcomeOk
            : job.ErrorCode == AiccJobService.BudgetCapReached ? AiccPgBench.OutcomeBudget : AiccPgBench.OutcomeFailed;
        var error = outcome == AiccPgBench.OutcomeOk ? null : AiccPgBench.Clip(job.ErrorMessage ?? ("The job ended " + job.Status + "."), 500);
        return new RunResult(outcome, error, job.Id, job.ResultAssetVersionId, [], null, null, validator);
    }
}

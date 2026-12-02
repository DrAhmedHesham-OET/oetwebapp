using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiPipeline;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre;

/// <summary>
/// Anthropic Message Batches for the Command Centre (owner audit round 2, 2 Dec 2026). A generation job created with "batch" and a review
/// started with "batch" send their calls to the paid Anthropic API row (<c>anthropic</c>) as one-request Message Batches: about half price,
/// answered within 24 hours. Off until an admin switches <c>aicc.batch.enabled</c> on. Every batch id is kept in the generic
/// <see cref="AiccDocument"/> store (kind <see cref="DocumentKind"/>), so a retry or a restarted worker polls the same batch and never pays twice.
/// </summary>
public static class AiccBatch
{
    /// <summary>One document per batched call (its key hashed into the id): the batch id, when it was submitted, and how it ended.</summary>
    public const string DocumentKind = "aicc_batch";

    /// <summary>Marks a job created with "Run as batch" (RefId = the job id).</summary>
    public const string JobFlagKind = "aicc_batch_job";

    public const string Waiting = "waiting";

    public static bool Enabled => Tunables.AiccBatchEnabled.Value;

    public static decimal DiscountPercent => (decimal)Math.Clamp(Tunables.AiccBatchDiscountPercent.Value, 0d, 90d);

    /// <summary>An estimate at the batch price.</summary>
    public static decimal Discount(decimal estimateUsd) => decimal.Round(Math.Max(0m, estimateUsd) * (100m - DiscountPercent) / 100m, 6);

    public static TimeSpan MaxWait => TimeSpan.FromHours(Tunables.AiccBatchMaxWaitHours.Value);

    /// <summary>The time limit of a batched call: the maximum wait plus a margin for the last status check and the results download.</summary>
    public static TimeSpan CallTimeout => MaxWait + TimeSpan.FromMinutes(15);

    /// <summary>Only the paid Anthropic API row offers Message Batches.</summary>
    public static bool IsBatchProvider(string? provider)
        => string.Equals(provider?.Trim(), AiPipelineDefaults.ClaudeApiProvider, StringComparison.OrdinalIgnoreCase);

    /// <summary>The cost-ledger note of a call that was asked to run as a batch but could not.</summary>
    public static string NotBatchedNote(string provider)
        => "Asked to run as a batch, but '" + provider + "' is not the anthropic API row (the only one that offers Message Batches), so this call ran normally at the full price.";

    public static string JobFlagId(string jobId) => jobId.Length <= 54 ? "batchjob_" + jobId : "batchjob_" + AiccHash.Sha256Hex(jobId)[..40];

    public static AiccDocument JobFlag(string jobId, string actorId, DateTimeOffset now) => new()
    {
        Id = JobFlagId(jobId), Kind = JobFlagKind, RefId = jobId, Status = "on", BodyJson = "{}",
        CreatedBy = actorId.Length <= 64 ? actorId : actorId[..64], CreatedAt = now, UpdatedAt = now,
    };

    public static Task<bool> IsJobBatchedAsync(LearnerDbContext db, string jobId, CancellationToken ct)
        => db.AiccDocuments.AsNoTracking().AnyAsync(d => d.Kind == JobFlagKind && d.RefId == jobId, ct);

    /// <summary>For each job or review run in <paramref name="ownerIds"/> that has a batch still waiting: when its oldest waiting batch was submitted.</summary>
    public static async Task<Dictionary<string, DateTimeOffset>> WaitingSinceAsync(LearnerDbContext db, IEnumerable<string> ownerIds, CancellationToken ct)
    {
        var ids = ownerIds.Distinct(StringComparer.Ordinal).ToList();
        var result = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        if (ids.Count == 0) return result;
        var rows = await db.AiccDocuments.AsNoTracking()
            .Where(d => d.Kind == DocumentKind && d.Status == Waiting && d.RefId != null && ids.Contains(d.RefId))
            .Select(d => new { d.RefId, d.BodyJson, d.UpdatedAt })
            .ToListAsync(ct);
        foreach (var row in rows)
        {
            var submitted = ReadBody(row.BodyJson).SubmittedAt ?? row.UpdatedAt;
            if (!result.TryGetValue(row.RefId!, out var earlier) || submitted < earlier) result[row.RefId!] = submitted;
        }

        return result;
    }

    /// <summary>The last time anything batched for this owner moved (submitted, checked, finished). Used so a review run that is waiting on a batch is never reaped as stuck.</summary>
    public static Task<DateTimeOffset?> LastActivityAsync(LearnerDbContext db, string ownerId, CancellationToken ct)
        => db.AiccDocuments.AsNoTracking()
            .Where(d => d.Kind == DocumentKind && d.RefId == ownerId)
            .MaxAsync(d => (DateTimeOffset?)d.UpdatedAt, ct);

    /// <summary>True when the owner has a batch still waiting (its worker may have stopped; a new worker resumes polling it).</summary>
    public static Task<bool> HasWaitingAsync(LearnerDbContext db, string ownerId, CancellationToken ct)
        => db.AiccDocuments.AsNoTracking().AnyAsync(d => d.Kind == DocumentKind && d.RefId == ownerId && d.Status == Waiting, ct);

    internal static AiccBatchBody ReadBody(string? json) => JsonSupport.Deserialize(json, new AiccBatchBody(""));
}

/// <summary>The stored body of one batched call. <paramref name="Generation"/> counts the times the call was (re)started, so the gateway's operation slot is new each time.</summary>
public sealed record AiccBatchBody(
    string Key, int Generation = 0, string? BatchId = null, DateTimeOffset? SubmittedAt = null, string? JobId = null, string? ReviewRunId = null);

/// <summary>
/// The <see cref="IAiBatchTransport"/> of one Command Centre call. Every read and write uses its own database scope, so the caller's tracked
/// changes are never saved by it. While the call waits it refreshes the job's heartbeat (or the review's batch record) and stops waiting, cancelling
/// the batch, once the job or review was stopped.
/// </summary>
public sealed class AiccBatchTransport : IAiBatchTransport
{
    private readonly IServiceScopeFactory scopes;
    private readonly string docId;
    private readonly string? jobId;
    private readonly string? reviewRunId;

    private AiccBatchTransport(IServiceScopeFactory scopes, string key, string? jobId, string? reviewRunId)
    {
        this.scopes = scopes;
        this.jobId = jobId;
        this.reviewRunId = reviewRunId;
        var hash = AiccHash.Sha256Hex(key);
        docId = "batch_" + hash[..40];
        CustomId = "aicc-" + hash[..40];
    }

    public string CustomId { get; }
    public TimeSpan PollInterval => TimeSpan.FromSeconds(Tunables.AiccBatchPollSeconds.Value);
    public TimeSpan MaxWait => AiccBatch.MaxWait;
    public decimal DiscountPercent => AiccBatch.DiscountPercent;

    /// <summary>True once the batch was cancelled because its job or review was stopped.</summary>
    public bool Stopped { get; private set; }

    /// <summary>
    /// Opens the transport of one call. <paramref name="key"/> names the call (for example the job, step and call number). A batch of the same key that is
    /// still waiting is resumed (polled, never sent again); a finished one is forgotten so the call is sent afresh. The returned generation grows by one each
    /// time, and the caller adds it to the gateway's resource version so a restarted call never collides with the operation of an earlier attempt.
    /// </summary>
    public static async Task<(AiccBatchTransport Transport, int Generation)> BeginAsync(
        IServiceScopeFactory scopes, string key, string? jobId, string? reviewRunId, string actorId, CancellationToken ct)
    {
        var transport = new AiccBatchTransport(scopes, key, jobId, reviewRunId);
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var now = AiccHash.NowMicros();
        var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == transport.docId, ct);
        if (doc is null)
        {
            db.AiccDocuments.Add(new AiccDocument
            {
                Id = transport.docId, Kind = AiccBatch.DocumentKind, RefId = jobId ?? reviewRunId, Status = "new",
                BodyJson = JsonSupport.Serialize(new AiccBatchBody(key, 0, null, null, jobId, reviewRunId)),
                CreatedBy = actorId.Length <= 64 ? actorId : actorId[..64], CreatedAt = now, UpdatedAt = now,
            });
            await db.SaveChangesAsync(ct);
            return (transport, 0);
        }

        var body = AiccBatch.ReadBody(doc.BodyJson);
        var resume = doc.Status == AiccBatch.Waiting && !string.IsNullOrWhiteSpace(body.BatchId);
        var next = body with
        {
            Generation = body.Generation + 1,
            BatchId = resume ? body.BatchId : null,
            SubmittedAt = resume ? body.SubmittedAt : null,
        };
        doc.BodyJson = JsonSupport.Serialize(next);
        if (!resume) doc.Status = "new";
        doc.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return (transport, next.Generation);
    }

    public async Task<AiBatchHandle?> LoadAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var doc = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == docId, ct);
        if (doc is null || doc.Status != AiccBatch.Waiting) return null;
        var body = AiccBatch.ReadBody(doc.BodyJson);
        return string.IsNullOrWhiteSpace(body.BatchId) ? null : new AiBatchHandle(body.BatchId, body.SubmittedAt ?? doc.UpdatedAt);
    }

    public async Task SaveAsync(AiBatchHandle handle, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == docId, ct)
                  ?? throw new InvalidOperationException("The batch record of this call is missing.");
        var body = AiccBatch.ReadBody(doc.BodyJson);
        doc.BodyJson = JsonSupport.Serialize(body with { BatchId = handle.BatchId, SubmittedAt = handle.SubmittedAt });
        doc.Status = AiccBatch.Waiting;
        doc.UpdatedAt = AiccHash.NowMicros();
        await db.SaveChangesAsync(ct);
    }

    public async Task<bool> KeepWaitingAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var now = AiccHash.NowMicros();
        var alive = true;
        if (jobId is not null)
        {
            // The heartbeat keeps a running job from being parked as stale while it waits. It never touches the job's Version (its concurrency token).
            alive = await db.AiccJobs.Where(j => j.Id == jobId && j.Status == AiccJobStatuses.Running)
                .ExecuteUpdateAsync(s => s.SetProperty(j => j.UpdatedAt, now), ct) > 0;
        }
        else if (reviewRunId is not null)
        {
            alive = await db.AiccReviewRuns.AsNoTracking().AnyAsync(r => r.Id == reviewRunId && r.Status == "running", ct);
        }

        if (!alive)
        {
            Stopped = true;
            return false;
        }

        await db.AiccDocuments.Where(d => d.Id == docId).ExecuteUpdateAsync(s => s.SetProperty(d => d.UpdatedAt, now), ct);
        return true;
    }

    public async Task FinishAsync(string outcome, CancellationToken ct)
    {
        var status = string.IsNullOrWhiteSpace(outcome) ? "failed" : outcome.Length <= 24 ? outcome : outcome[..24];
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var now = AiccHash.NowMicros();
        await db.AiccDocuments.Where(d => d.Id == docId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, status).SetProperty(d => d.UpdatedAt, now), ct);
    }
}

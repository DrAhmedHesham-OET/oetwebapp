using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Companion;

/// <summary>A remembered learner wording and the intent it resolved to.</summary>
public sealed record SamiCachedWording(
    Guid Id,
    string TextHash,
    string IntentId,
    string Method,
    double Score,
    int Hits,
    string Status);

public interface ISamiWordingCache
{
    /// <summary>The remembered intent for this exact (normalised) wording, or null. Never throws.</summary>
    Task<SamiCachedWording?> TryGetAsync(string message, CancellationToken ct);

    /// <summary>
    /// Remembers that the embedding or model stage resolved <paramref name="message"/> to
    /// <paramref name="intentId"/>. A wording that looks like it carries identifying detail,
    /// or one already rejected, is not stored. Never throws.
    /// </summary>
    Task RememberAsync(string message, string intentId, string method, double score, CancellationToken ct);

    /// <summary>Counts one more learner turn resolved by a remembered wording. Never throws.</summary>
    Task TouchAsync(Guid id, CancellationToken ct);

    /// <summary>
    /// Promotes wordings that keep resolving, unreported, to registry variants. Returns how
    /// many were promoted. Never throws.
    /// </summary>
    Task<int> PromoteEligibleAsync(CancellationToken ct);

    /// <summary>Admin: promote one remembered wording now.</summary>
    Task<bool> PromoteAsync(Guid id, string? adminId, CancellationToken ct);

    /// <summary>Admin: stop using a remembered wording, and retire its registry variant if it was promoted.</summary>
    Task<bool> RejectAsync(Guid id, string? adminId, CancellationToken ct);

    /// <summary>
    /// A learner reported the link on this assistant message as wrong: the wording that
    /// produced it (if the hybrid stages did) is rejected so it cannot serve anyone again.
    /// </summary>
    Task<int> RejectForReportAsync(string threadId, string messageId, CancellationToken ct);
}

/// <summary>
/// "Cache resolved wording → intent" and "add successful new paraphrases to the
/// registry where appropriate" (hybrid matching, 13 Oct 2026).
///
/// <para>
/// A wording that the embedding or model stage resolved is remembered by the hash
/// of its normalised text, so the next learner who words it the same way is served
/// without an embedding call or a model call. After it has resolved several turns
/// and no learner has reported its link as wrong, it is promoted into the registry
/// as an ordinary intent variant, which makes it an exact match from then on.
/// </para>
///
/// <para>
/// A cached wording selects an <i>intent</i>; the resource, entitlement and route
/// are still resolved afresh on every turn, so the cache can never open anything.
/// A wrong-link report rejects the wording at once.
/// </para>
/// </summary>
public sealed class SamiWordingCache(
    LearnerDbContext db,
    IServiceScopeFactory scopes,
    ISamiMappingOverrides mappings,
    ILogger<SamiWordingCache> logger) : ISamiWordingCache
{
    private static TimeSpan MemoryTtl => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.SamiWordingCacheMinutes.Value);
    private static int MemoryLimit => OetLearner.Api.Services.TunableConfig.Tunables.SamiWordingCacheEntries.Value;
    private static int MaxWordingChars => OetLearner.Api.Services.TunableConfig.Tunables.SamiLeftWordingMaxChars.Value;

    private sealed record Hot(SamiCachedWording? Value, DateTimeOffset At);

    private static readonly ConcurrentDictionary<string, Hot> Memory = new(StringComparer.Ordinal);

    public async Task<SamiCachedWording?> TryGetAsync(string message, CancellationToken ct)
    {
        var text = Prepare(message);
        if (text is null) return null;
        var hash = SamiSemanticIndex.HashText(text);

        if (Memory.TryGetValue(hash, out var hot) && DateTimeOffset.UtcNow - hot.At < MemoryTtl)
        {
            return hot.Value;
        }

        try
        {
            var row = await db.SamiResolvedWordings.AsNoTracking()
                .Where(w => w.TextHash == hash)
                .Select(w => new SamiCachedWording(w.Id, w.TextHash, w.IntentId, w.Method, w.Score, w.Hits, w.Status))
                .FirstOrDefaultAsync(ct);
            Remember(hash, row);
            return row;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Sami wording cache could not be read.");
            return null;
        }
    }

    public async Task RememberAsync(string message, string intentId, string method, double score, CancellationToken ct)
    {
        var text = Prepare(message);
        if (text is null || string.IsNullOrWhiteSpace(intentId)) return;
        if (CompanionPiiScreen.ContainsIdentifyingDetail(message)) return;
        var hash = SamiSemanticIndex.HashText(text);

        try
        {
            // Its own scope and context: the learner turn's context holds the thread and the
            // message being answered, and a failed save here (two learners asking the same new
            // wording at once hits the unique index) must not touch that unit of work.
            await using var scope = scopes.CreateAsyncScope();
            var writeDb = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

            var existing = await writeDb.SamiResolvedWordings.FirstOrDefaultAsync(w => w.TextHash == hash, ct);
            var now = DateTimeOffset.UtcNow;
            if (existing is null)
            {
                writeDb.SamiResolvedWordings.Add(new SamiResolvedWording
                {
                    Id = Guid.NewGuid(),
                    TextHash = hash,
                    Text = text,
                    IntentId = intentId,
                    Method = method,
                    Score = Math.Round(score, 4),
                    Hits = 1,
                    Status = SamiResolvedWording.StatusActive,
                    CreatedAt = now,
                    LastUsedAt = now,
                });
            }
            else
            {
                // Rejected stays rejected; a conflicting intent does not overwrite an
                // established mapping (an admin decides between them, not a race).
                if (existing.Status == SamiResolvedWording.StatusRejected) return;
                existing.Hits += 1;
                existing.LastUsedAt = now;
            }

            await writeDb.SaveChangesAsync(ct);
            Memory.TryRemove(hash, out _);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Sami wording could not be remembered.");
        }
    }

    public async Task TouchAsync(Guid id, CancellationToken ct)
    {
        try
        {
            await db.SamiResolvedWordings
                .Where(w => w.Id == id)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(w => w.Hits, w => w.Hits + 1)
                          .SetProperty(w => w.LastUsedAt, DateTimeOffset.UtcNow),
                    ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Sami wording hit could not be counted.");
        }
    }

    public async Task<int> PromoteEligibleAsync(CancellationToken ct)
    {
        try
        {
            var candidates = await db.SamiResolvedWordings
                .Where(w => w.Status == SamiResolvedWording.StatusActive
                    && w.Hits >= SamiSemanticThresholds.PromoteHits
                    && w.Score >= SamiSemanticThresholds.PromoteScore)
                .OrderByDescending(w => w.Hits)
                .Take(25)
                .ToListAsync(ct);

            var promoted = 0;
            foreach (var wording in candidates)
            {
                if (await HasWrongLinkReportAsync(wording.TextHash, ct))
                {
                    wording.Status = SamiResolvedWording.StatusRejected;
                    continue;
                }

                // One account repeating itself is not evidence that other learners word it so.
                if (await DistinctLearnersAsync(wording.TextHash, ct) < SamiSemanticThresholds.PromoteDistinctUsers)
                {
                    continue;
                }

                if (await PromoteRowAsync(wording, adminId: null, ct)) promoted++;
            }

            await db.SaveChangesAsync(ct);
            if (promoted > 0) mappings.Invalidate();
            return promoted;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Sami wording promotion could not run.");
            db.ChangeTracker.Clear();
            return 0;
        }
    }

    public async Task<bool> PromoteAsync(Guid id, string? adminId, CancellationToken ct)
    {
        var wording = await db.SamiResolvedWordings.FirstOrDefaultAsync(w => w.Id == id, ct);
        if (wording is null || wording.Status == SamiResolvedWording.StatusPromoted) return wording is not null;
        if (SamiIntentCatalog.ById(wording.IntentId) is null) return false;

        var ok = await PromoteRowAsync(wording, adminId, ct);
        await db.SaveChangesAsync(ct);
        if (ok) mappings.Invalidate();
        Memory.TryRemove(wording.TextHash, out _);
        return ok;
    }

    public async Task<bool> RejectAsync(Guid id, string? adminId, CancellationToken ct)
    {
        var wording = await db.SamiResolvedWordings.FirstOrDefaultAsync(w => w.Id == id, ct);
        if (wording is null) return false;

        wording.Status = SamiResolvedWording.StatusRejected;

        // A promoted wording lives on as a registry variant: retire that too.
        var variants = await db.SamiMappingOverrides
            .Where(m => m.Kind == SamiMappingOverride.KindIntentVariant
                && m.Key == wording.IntentId
                && m.Value == wording.Text
                && m.Active)
            .ToListAsync(ct);
        foreach (var variant in variants)
        {
            variant.Active = false;
            variant.UpdatedByAdminId = adminId;
            variant.UpdatedAt = DateTimeOffset.UtcNow;
        }

        await db.SaveChangesAsync(ct);
        mappings.Invalidate();
        Memory.TryRemove(wording.TextHash, out _);
        return true;
    }

    public async Task<int> RejectForReportAsync(string threadId, string messageId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(threadId) || string.IsNullOrWhiteSpace(messageId)) return 0;

        try
        {
            // Deterministic answers are recorded against the assistant message; model-answered
            // turns against the learner message that preceded it.
            var ids = new List<string> { messageId };
            var replyAt = await db.AiAssistantMessages.AsNoTracking()
                .Where(m => m.Id == messageId && m.ThreadId == threadId)
                .Select(m => (DateTimeOffset?)m.CreatedAt)
                .FirstOrDefaultAsync(ct);
            if (replyAt is { } repliedAt)
            {
                var userMessageId = await db.AiAssistantMessages.AsNoTracking()
                    .Where(m => m.ThreadId == threadId && m.Role == "user" && m.CreatedAt < repliedAt)
                    .OrderByDescending(m => m.CreatedAt)
                    .Select(m => m.Id)
                    .FirstOrDefaultAsync(ct);
                if (userMessageId is not null) ids.Add(userMessageId);
            }

            var hashes = await db.SamiNavigationEvents.AsNoTracking()
                .Where(e => e.MessageId != null && ids.Contains(e.MessageId)
                    && e.QueryHash != null
                    && (e.MatchMethod == "embedding" || e.MatchMethod == "model"))
                .Select(e => e.QueryHash!)
                .Distinct()
                .ToListAsync(ct);
            if (hashes.Count == 0) return 0;

            var rows = await db.SamiResolvedWordings
                .Where(w => hashes.Contains(w.TextHash) && w.Status != SamiResolvedWording.StatusRejected)
                .ToListAsync(ct);

            foreach (var row in rows)
            {
                row.Status = SamiResolvedWording.StatusRejected;

                var variants = await db.SamiMappingOverrides
                    .Where(m => m.Kind == SamiMappingOverride.KindIntentVariant
                        && m.Key == row.IntentId
                        && m.Value == row.Text
                        && m.Active
                        && m.UpdatedByAdminId == null)
                    .ToListAsync(ct);
                foreach (var variant in variants)
                {
                    variant.Active = false;
                    variant.UpdatedAt = DateTimeOffset.UtcNow;
                }

                Memory.TryRemove(row.TextHash, out _);
            }

            await db.SaveChangesAsync(ct);
            if (rows.Count > 0) mappings.Invalidate();
            return rows.Count;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Sami wording rejection after a report could not be applied.");
            return 0;
        }
    }

    // ─────────────────────────────────────────────────────────────────────────

    private async Task<bool> PromoteRowAsync(SamiResolvedWording wording, string? adminId, CancellationToken ct)
    {
        if (SamiIntentCatalog.ById(wording.IntentId) is null) return false;

        var exists = await db.SamiMappingOverrides.AnyAsync(
            m => m.Kind == SamiMappingOverride.KindIntentVariant
                && m.Key == wording.IntentId
                && m.Value == wording.Text
                && m.Active,
            ct);

        if (!exists)
        {
            var now = DateTimeOffset.UtcNow;
            db.SamiMappingOverrides.Add(new SamiMappingOverride
            {
                Id = Guid.NewGuid(),
                Kind = SamiMappingOverride.KindIntentVariant,
                Key = wording.IntentId,
                Value = wording.Text,
                Note = $"{(adminId is null ? "auto" : "admin")}-promoted: {wording.Method} {wording.Score:0.00}, {wording.Hits} turns",
                Active = true,
                UpdatedByAdminId = adminId,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        wording.Status = SamiResolvedWording.StatusPromoted;
        return true;
    }

    private async Task<int> DistinctLearnersAsync(string textHash, CancellationToken ct) =>
        await db.SamiNavigationEvents.AsNoTracking()
            .Where(e => e.QueryHash == textHash)
            .Select(e => e.UserId)
            .Distinct()
            .CountAsync(ct);

    /// <summary>
    /// A wrong-link report filed within an hour of any turn this wording resolved, in the same
    /// thread, vetoes promotion.
    /// </summary>
    private async Task<bool> HasWrongLinkReportAsync(string textHash, CancellationToken ct)
    {
        var events = await db.SamiNavigationEvents.AsNoTracking()
            .Where(e => e.QueryHash == textHash && e.ThreadId != null)
            .Select(e => new { e.ThreadId, e.MessageId, e.CreatedAt })
            .Take(200)
            .ToListAsync(ct);
        if (events.Count == 0) return false;

        var threadIds = events.Select(e => e.ThreadId!).Distinct().ToList();
        var since = events.Min(e => e.CreatedAt);
        var reports = await db.CompanionMessageFeedbacks.AsNoTracking()
            .Where(f => f.Verdict == "report"
                && f.Comment != null
                && f.Comment.StartsWith("wrong_link")
                && threadIds.Contains(f.ThreadId)
                && f.CreatedAt >= since)
            .Select(f => new { f.ThreadId, f.CreatedAt })
            .ToListAsync(ct);

        foreach (var report in reports)
        {
            if (events.Any(e => e.ThreadId == report.ThreadId
                && report.CreatedAt >= e.CreatedAt
                && report.CreatedAt <= e.CreatedAt.AddHours(1)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The normalised wording this cache keys on, or null when it is not cacheable.</summary>
    private static string? Prepare(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return null;
        var text = SamiText.Normalize(message);
        if (text.Length < 3) return null;
        return text.Length <= MaxWordingChars ? text : null;
    }

    private static void Remember(string hash, SamiCachedWording? value)
    {
        if (Memory.Count >= MemoryLimit)
        {
            var cutoff = DateTimeOffset.UtcNow - MemoryTtl;
            foreach (var pair in Memory)
            {
                if (pair.Value.At < cutoff) Memory.TryRemove(pair.Key, out _);
            }

            if (Memory.Count >= MemoryLimit) Memory.Clear();
        }

        Memory[hash] = new Hot(value, DateTimeOffset.UtcNow);
    }
}

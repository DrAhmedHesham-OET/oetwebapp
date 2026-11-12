using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiCommandCentre;

public sealed record AiccChainVerification(bool Intact, long EntriesChecked, long? FirstBrokenSeq, string? Problem);

/// <summary>Append-only, hash-chained audit log for every Command Centre edit, approval, override, promotion, rollback and publication
/// (AT-G6). The caller adds the entry to its own transaction (<see cref="IAiccTransaction"/>) so the change and its audit row commit
/// together or not at all.</summary>
public interface IAiccAuditService
{
    /// <summary>Stages one audit entry in the current unit of work. The caller must save and must hold <see cref="IAiccTransaction"/>.</summary>
    Task<AiccAuditEntry> AppendAsync(
        AiccActor actor, string action, string entityKind, string entityId,
        object? before, object? after, string? reason, CancellationToken ct);

    Task<AiccChainVerification> VerifyChainAsync(CancellationToken ct);
}

public sealed class AiccAuditService(LearnerDbContext db) : IAiccAuditService
{
    /// <summary>The previous hash of the very first entry.</summary>
    public static readonly string GenesisHash = new('0', 64);

    public async Task<AiccAuditEntry> AppendAsync(
        AiccActor actor, string action, string entityKind, string entityId,
        object? before, object? after, string? reason, CancellationToken ct)
    {
        // Entries staged earlier in this unit of work are not in the database yet, so look at the tracker first. Only entries still
        // waiting to be saved count: ones saved earlier in a long-lived scope are Unchanged and may already be stale.
        var pending = db.ChangeTracker.Entries<AiccAuditEntry>().Where(e => e.State == EntityState.Added)
            .Select(e => e.Entity).OrderByDescending(x => x.Seq).FirstOrDefault();
        var last = pending ?? await db.AiccAuditEntries.AsNoTracking().OrderByDescending(x => x.Seq).FirstOrDefaultAsync(ct);

        var entry = new AiccAuditEntry
        {
            Id = Guid.NewGuid().ToString("N"),
            Seq = (last?.Seq ?? 0) + 1,
            Actor = actor.Id,
            ActorName = actor.Name,
            ActorRole = actor.Role,
            Action = Clip(action, 64),
            EntityKind = Clip(entityKind, 48),
            EntityId = Clip(entityId, 64),
            BeforeJson = before is null ? null : JsonSupport.Serialize(before),
            AfterJson = after is null ? null : JsonSupport.Serialize(after),
            Reason = string.IsNullOrWhiteSpace(reason) ? null : Clip(reason.Trim(), 1000),
            OccurredAt = AiccHash.NowMicros(),
            PrevHash = last?.Hash ?? GenesisHash,
        };
        entry.Hash = ComputeHash(entry);
        db.AiccAuditEntries.Add(entry);
        return entry;
    }

    public async Task<AiccChainVerification> VerifyChainAsync(CancellationToken ct)
    {
        var expectedPrev = GenesisHash;
        long expectedSeq = 1;
        long checkedCount = 0;

        // Stream in sequence order, in pages, so a long log never loads into memory at once.
        const int page = 500;
        long after = 0;
        while (true)
        {
            var batch = await db.AiccAuditEntries.AsNoTracking()
                .Where(x => x.Seq > after)
                .OrderBy(x => x.Seq)
                .Take(page)
                .ToListAsync(ct);
            if (batch.Count == 0) break;

            foreach (var entry in batch)
            {
                if (entry.Seq != expectedSeq)
                    return new AiccChainVerification(false, checkedCount, entry.Seq, $"Sequence gap: expected {expectedSeq}, found {entry.Seq}.");
                if (entry.PrevHash != expectedPrev)
                    return new AiccChainVerification(false, checkedCount, entry.Seq, "The previous-hash link does not match the earlier entry.");
                if (entry.Hash != ComputeHash(entry))
                    return new AiccChainVerification(false, checkedCount, entry.Seq, "The entry content does not match its hash.");

                expectedPrev = entry.Hash;
                expectedSeq++;
                checkedCount++;
                after = entry.Seq;
            }
        }

        return new AiccChainVerification(true, checkedCount, null, null);
    }

    /// <summary>Hash over the previous hash and every content field, so changing or removing any earlier entry breaks every later link.</summary>
    public static string ComputeHash(AiccAuditEntry e)
    {
        var canonical = string.Join('|',
            e.PrevHash, e.Seq.ToString(System.Globalization.CultureInfo.InvariantCulture), e.Actor, e.ActorRole, e.Action,
            e.EntityKind, e.EntityId, AiccHash.Stamp(e.OccurredAt),
            AiccHash.Sha256Hex(e.BeforeJson ?? ""), AiccHash.Sha256Hex(e.AfterJson ?? ""), e.Reason ?? "");
        return AiccHash.Sha256Hex(canonical);
    }

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];
}

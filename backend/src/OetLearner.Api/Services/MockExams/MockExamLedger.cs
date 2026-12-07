using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.MockExams;

/// <summary>
/// The dedicated Mock Exam entitlement ledger (brief sections 01, 03, 13). Independent of practice, free-practice,
/// subscription and AI-package credits. A lot is a grant; a use is one unit held by one sitting:
/// reserved at route selection, consumed when the first timed component starts, released only if nothing timed
/// ever started. Every reservation runs under a per-learner advisory lock so concurrent requests cannot
/// over-allocate, and (SittingId, Kind) is unique so a sitting can never hold two units of one kind.
/// </summary>
public static class MockExamLedger
{
    public sealed record KindBalance(string Kind, int Granted, int InUse, int Available, DateTimeOffset? NextExpiry);

    private static readonly string[] Occupying = MockExamUseStates.Occupying.ToArray();

    /// <summary>Opens a transaction holding the learner's Mock Exam lock (null on non-PostgreSQL test providers).</summary>
    public static async Task<IDbContextTransaction?> BeginUserLockAsync(LearnerDbContext db, string userId, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql() || db.Database.CurrentTransaction is not null) return null;
        var tx = await db.Database.BeginTransactionAsync(ct);
        var key = "mock-exams:user:" + userId;
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0));", ct);
        return tx;
    }

    /// <summary>Opens a transaction holding an arbitrary named Mock Exam lock (mentor calendar, sitting).</summary>
    public static async Task<IDbContextTransaction?> BeginNamedLockAsync(LearnerDbContext db, string name, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql() || db.Database.CurrentTransaction is not null) return null;
        var tx = await db.Database.BeginTransactionAsync(ct);
        var key = "mock-exams:" + name;
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0));", ct);
        return tx;
    }

    /// <summary>Takes one more named lock inside the transaction a Begin*LockAsync call opened (no-op elsewhere).</summary>
    public static async Task AcquireAdditionalLockAsync(LearnerDbContext db, string name, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql() || db.Database.CurrentTransaction is null) return;
        var key = "mock-exams:" + name;
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0));", ct);
    }

    public static async Task<IReadOnlyList<KindBalance>> BalancesAsync(LearnerDbContext db, string userId, DateTimeOffset now, CancellationToken ct)
    {
        var lots = await db.MockExamEntitlementLots.AsNoTracking()
            .Where(l => l.UserId == userId && l.ReversedAt == null)
            .ToListAsync(ct);
        var occupiedByLot = await db.MockExamEntitlementUses.AsNoTracking()
            .Where(u => u.UserId == userId && Occupying.Contains(u.State))
            .GroupBy(u => u.LotId)
            .Select(g => new { LotId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.LotId, x => x.Count, ct);

        var result = new List<KindBalance>();
        foreach (var kind in MockExamEntitlementKinds.All)
        {
            var kindLots = lots.Where(l => l.Kind == kind).ToList();
            var granted = kindLots.Sum(l => l.Quantity);
            var inUse = kindLots.Sum(l => occupiedByLot.TryGetValue(l.Id, out var c) ? c : 0);
            var live = kindLots.Where(l => l.ValidFrom <= now && (l.ExpiresAt is null || l.ExpiresAt > now)).ToList();
            var available = live.Sum(l => Math.Max(0, l.Quantity - (occupiedByLot.TryGetValue(l.Id, out var c) ? c : 0)));
            var nextExpiry = live
                .Where(l => l.ExpiresAt is not null && l.Quantity - (occupiedByLot.TryGetValue(l.Id, out var c) ? c : 0) > 0)
                .Select(l => l.ExpiresAt)
                .OrderBy(x => x)
                .FirstOrDefault();
            result.Add(new KindBalance(kind, granted, inUse, available, nextExpiry));
        }
        return result;
    }

    public static async Task<int> AvailableAsync(LearnerDbContext db, string userId, string kind, DateTimeOffset now, CancellationToken ct)
        => (await BalancesAsync(db, userId, now, ct)).First(b => b.Kind == kind).Available;

    /// <summary>Reserves one unit of <paramref name="kind"/> for the sitting (caller holds the user lock). Idempotent per (sitting, kind).</summary>
    public static async Task<MockExamEntitlementUse> ReserveAsync(
        LearnerDbContext db, string userId, string kind, string sittingId, DateTimeOffset now, CancellationToken ct)
    {
        var existing = await db.MockExamEntitlementUses.FirstOrDefaultAsync(u => u.SittingId == sittingId && u.Kind == kind, ct);
        if (existing is not null)
        {
            if (existing.State == MockExamUseStates.Released)
            {
                throw ApiException.Conflict("mock_exam_use_released", "This Mock's entitlement was already returned.");
            }
            return existing;
        }

        var lots = await db.MockExamEntitlementLots
            .Where(l => l.UserId == userId && l.Kind == kind && l.ReversedAt == null && l.ValidFrom <= now)
            .ToListAsync(ct);
        var ordered = lots
            .Where(l => l.ExpiresAt is null || l.ExpiresAt > now)
            .OrderBy(l => l.ExpiresAt ?? DateTimeOffset.MaxValue)
            .ThenBy(l => l.CreatedAt)
            .ToList();
        foreach (var lot in ordered)
        {
            var occupied = await db.MockExamEntitlementUses.CountAsync(u => u.LotId == lot.Id && Occupying.Contains(u.State), ct);
            if (occupied >= lot.Quantity) continue;
            var use = new MockExamEntitlementUse
            {
                Id = "meu_" + Guid.NewGuid().ToString("N"),
                UserId = userId,
                LotId = lot.Id,
                Kind = kind,
                SittingId = sittingId,
                State = MockExamUseStates.Reserved,
                ReservedAt = now,
            };
            db.MockExamEntitlementUses.Add(use);
            return use;
        }

        throw kind switch
        {
            MockExamEntitlementKinds.WritingPersonal => ApiException.Conflict("mock_exam_writing_upgrade_required",
                "Personal Writing assessment by Dr Ahmed Hesham needs a premium upgrade for this Mock."),
            MockExamEntitlementKinds.SpeakingMentor => ApiException.Conflict("mock_exam_speaking_upgrade_required",
                "Real Speaking Mentor needs a premium upgrade for this Mock."),
            _ => ApiException.Conflict("mock_exam_no_entitlement", "You have no Full Mock available. Buy a Mock Exam package to continue."),
        };
    }

    /// <summary>Marks every reserved unit of the sitting consumed (first timed start). Idempotent.</summary>
    public static async Task ConsumeAsync(LearnerDbContext db, string sittingId, DateTimeOffset now, CancellationToken ct)
    {
        var uses = await db.MockExamEntitlementUses.Where(u => u.SittingId == sittingId && u.State == MockExamUseStates.Reserved).ToListAsync(ct);
        foreach (var use in uses)
        {
            use.State = MockExamUseStates.Consumed;
            use.ConsumedAt = now;
        }
    }

    /// <summary>Returns reserved (never consumed) units, e.g. when the candidate changes routes before starting.</summary>
    public static async Task ReleaseReservedAsync(LearnerDbContext db, string sittingId, string? kind, string reason, DateTimeOffset now, CancellationToken ct)
    {
        var uses = await db.MockExamEntitlementUses
            .Where(u => u.SittingId == sittingId && u.State == MockExamUseStates.Reserved && (kind == null || u.Kind == kind))
            .ToListAsync(ct);
        foreach (var use in uses)
        {
            use.State = MockExamUseStates.Released;
            use.ReleasedAt = now;
            use.Reason = Fit(reason, 300);
        }
    }

    /// <summary>Voluntary forfeiture: the Speaking-mentor unit stays spent (no replacement, no refund).</summary>
    public static async Task ForfeitAsync(LearnerDbContext db, string sittingId, string kind, string reason, DateTimeOffset now, CancellationToken ct)
    {
        var use = await db.MockExamEntitlementUses.FirstOrDefaultAsync(u => u.SittingId == sittingId && u.Kind == kind, ct);
        if (use is null) return;
        use.State = MockExamUseStates.Forfeited;
        use.ConsumedAt ??= now;
        use.Reason = Fit(reason, 300);
    }

    /// <summary>
    /// Platform-failure protection (brief section 13): the compromised sitting's units are marked invalidated (still
    /// occupied, so they cannot be reused) and exactly one replacement lot per kind is granted, idempotent on the
    /// sitting. Never called for transient recovery.
    /// </summary>
    public static async Task<IReadOnlyList<MockExamEntitlementLot>> RestoreForInvalidatedSittingAsync(
        LearnerDbContext db, MockExamSitting sitting, string actorId, string reason, DateTimeOffset now, CancellationToken ct)
    {
        var uses = await db.MockExamEntitlementUses.Where(u => u.SittingId == sitting.Id).ToListAsync(ct);
        var restored = new List<MockExamEntitlementLot>();
        foreach (var use in uses.Where(u => u.State != MockExamUseStates.Released))
        {
            use.State = MockExamUseStates.Invalidated;
            use.Reason = Fit("invalidated: " + reason, 300);
            var sourceReference = $"restore:{sitting.Id}:{use.Kind}";
            var already = await db.MockExamEntitlementLots.AsNoTracking().AnyAsync(l => l.SourceReference == sourceReference, ct);
            if (already) continue;
            var original = await db.MockExamEntitlementLots.AsNoTracking().FirstOrDefaultAsync(l => l.Id == use.LotId, ct);
            var validityDays = original is null ? TunableConfig.Tunables.MockExamsDefaultValidityDays.Value
                : TermsValidityDays(original.TermsJson) ?? TunableConfig.Tunables.MockExamsDefaultValidityDays.Value;
            var lot = new MockExamEntitlementLot
            {
                Id = "mel_" + Guid.NewGuid().ToString("N"),
                UserId = sitting.UserId,
                Kind = use.Kind,
                Quantity = 1,
                Source = "restoration",
                SourceReference = sourceReference,
                ProductCode = original?.ProductCode,
                ProductName = original?.ProductName,
                UnitPricePaid = 0m,
                Currency = original?.Currency,
                TermsJson = original?.TermsJson ?? "{}",
                ValidFrom = now,
                // Never shorter than the original expiry, and always long enough to retake.
                ExpiresAt = Max(original?.ExpiresAt, now.AddDays(validityDays)),
                RestoredForSittingId = sitting.Id,
                CreatedBy = actorId,
                Note = Fit("Replacement after platform failure: " + reason, 500),
                CreatedAt = now,
            };
            db.MockExamEntitlementLots.Add(lot);
            restored.Add(lot);
        }
        return restored;
    }

    /// <summary>Reverses the unused units of the lots an order granted (full refund). Units already reserved or used stay.</summary>
    public static async Task<int> ReverseUnusedForQuoteAsync(LearnerDbContext db, string quoteId, string reference, DateTimeOffset now, CancellationToken ct)
    {
        var lots = await db.MockExamEntitlementLots
            .Where(l => l.QuoteId == quoteId && l.Source == "order" && l.ReversedAt == null)
            .ToListAsync(ct);
        var reversedUnits = 0;
        foreach (var lot in lots)
        {
            var occupied = await db.MockExamEntitlementUses.CountAsync(u => u.LotId == lot.Id && Occupying.Contains(u.State), ct);
            var unused = Math.Max(0, lot.Quantity - occupied);
            if (unused == 0) continue;
            reversedUnits += unused;
            if (occupied == 0)
            {
                lot.ReversedAt = now;
                lot.ReversalReference = Fit(reference, 128);
            }
            else
            {
                lot.Quantity = occupied;
                lot.Note = Fit($"{lot.Note} | {unused} unused unit(s) reversed by refund {reference}".Trim(' ', '|'), 500);
            }
        }
        return reversedUnits;
    }

    public static int? TermsValidityDays(string? termsJson)
    {
        var terms = JsonSupport.Deserialize<Dictionary<string, object?>>(termsJson, new Dictionary<string, object?>());
        if (terms.TryGetValue("validityDays", out var v) && v is not null && int.TryParse(v.ToString(), out var days) && days > 0)
        {
            return days;
        }
        return null;
    }

    private static DateTimeOffset Max(DateTimeOffset? a, DateTimeOffset b) => a is { } x && x > b ? x : b;

    internal static string Fit(string? value, int max)
    {
        var v = (value ?? string.Empty).Trim();
        return v.Length <= max ? v : v[..max];
    }
}

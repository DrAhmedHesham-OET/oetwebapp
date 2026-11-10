using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.FreePractice;

public static class FreePracticeSkills
{
    public const string Listening = "listening";
    public const string Reading = "reading";
    public const string Writing = "writing";
    public const string Speaking = "speaking";
}

/// <summary>What the campaign says about an account right now. Read-only; never reveals a count.</summary>
/// <param name="Eligible">Campaign ON and the account is in the active wave's audience.</param>
/// <param name="UnitAvailable">Eligible and a free attempt can be started now.</param>
/// <param name="CooldownUntil">When free practice returns, for an eligible account that has none left.</param>
public sealed record FreePracticeAvailability(bool Eligible, bool UnitAvailable, DateTimeOffset? CooldownUntil)
{
    public static readonly FreePracticeAvailability None = new(false, false, null);

    /// <summary>Eligible but nothing left: the only state that shows the free-limit message.</summary>
    public bool CoolingDown => Eligible && !UnitAvailable && CooldownUntil is not null;
}

/// <summary>The outcome of one reservation. <see cref="Covered"/>: the attempt is paid for by the campaign (a unit was just spent, or this attempt already held one).</summary>
public sealed record FreePracticeGrant(bool Covered, bool Eligible, DateTimeOffset? CooldownUntil)
{
    public static readonly FreePracticeGrant NotEligible = new(false, false, null);

    public bool CoolingDown => Eligible && !Covered && CooldownUntil is not null;
}

public sealed record FreePracticeSkillCount(string Skill, int Attempts);

/// <summary>Attempts of the current (or latest) wave by what paid for them: PROMO, PAID or PERMANENT_FREE.</summary>
public sealed record FreePracticeFundingCount(string Source, int Attempts);

public sealed record FreePracticeWaveView(
    string Id,
    int Sequence,
    string AudienceMode,
    DateTimeOffset ActivatedAt,
    DateTimeOffset? DeactivatedAt,
    string ActivatedBy,
    string? DeactivatedBy,
    int CohortEnrolled,
    int PromoAttempts,
    int UniqueUsers);

/// <summary>The admin screen: read-only diagnostics plus what the next ON would mean.</summary>
public sealed record FreePracticeAdminStatus(
    bool Enabled,
    string? CurrentWaveId,
    int? CurrentSequence,
    string? CurrentAudienceMode,
    DateTimeOffset? CurrentActivatedAt,
    DateTimeOffset? FirstActivatedAt,
    string NextOnAudience,
    int Allowance,
    int WindowHours,
    IReadOnlyList<FreePracticeSkillCount> AttemptsBySkill,
    IReadOnlyList<FreePracticeFundingCount> AttemptsByFunding,
    int UniquePromoUsers,
    int ReversedAttempts,
    int ActiveCooldowns,
    DateTimeOffset? EarliestCooldownEnd,
    DateTimeOffset? LatestCooldownEnd,
    int TotalEnrolments,
    IReadOnlyList<FreePracticeWaveView> History,
    DateTimeOffset ServerNowUtc);

public interface IFreePracticeService
{
    /// <summary>Read-only. Memoised for the life of the request so a list of papers does not repeat it.</summary>
    Task<FreePracticeAvailability> GetAvailabilityAsync(string userId, CancellationToken ct);

    /// <summary>True when the campaign already paid for this attempt key (a resume, retry or second device). Independent of the switch.</summary>
    Task<bool> IsFundedAsync(string attemptKey, CancellationToken ct);

    /// <summary>
    /// Priority 1 of the routing: spend one promotional unit for this attempt if the account is eligible and has one. Atomic per
    /// account and idempotent on <paramref name="attemptKey"/>: asking again for the same key never spends a second unit.
    /// </summary>
    Task<FreePracticeGrant> TryReserveAsync(string userId, string skill, string mode, string attemptKey, CancellationToken ct);

    /// <summary>Compensation: gives the unit back when the attempt could not be created. A no-op for an unknown or already reversed key.</summary>
    Task ReleaseAsync(string attemptKey, string reason, CancellationToken ct);

    /// <summary>
    /// The attempt funding record for an attempt the campaign did NOT pay for (<see cref="FreePracticeFunding.Paid"/> or
    /// <see cref="FreePracticeFunding.PermanentFree"/>), so a resume continues on its original source and diagnostics can show every
    /// attempt. Written only while a wave is active, never touches an allowance window, never throws.
    /// </summary>
    Task RecordFundingAsync(string userId, string skill, string mode, string attemptKey, string fundingSource, CancellationToken ct);

    Task<FreePracticeAdminStatus> GetAdminStatusAsync(CancellationToken ct);

    /// <summary>
    /// On-demand admin proof: the brief's own examples through the real pure rules, then read-only audits of the live tables.
    /// Writes nothing and calls no provider.
    /// </summary>
    Task<FreePracticeSelfCheckReport> RunSelfCheckAsync(CancellationToken ct);

    /// <summary>The ON/OFF switch. The first-ever ON opens wave 1 (all accounts); every later ON opens a new-accounts-only wave. Idempotent.</summary>
    Task<FreePracticeAdminStatus> SetEnabledAsync(bool enabled, string adminId, string adminName, CancellationToken ct);
}

/// <summary>
/// The one gatekeeper of the Free Practice Campaign (brief of 10 Nov 2026). A separate promotional allowance shared by Listening,
/// Reading, Writing and Speaking, taken BEFORE any paid entitlement and never touching one. All timing is server-side UTC.
///
/// Window rule: the first free attempt opens a window; a partly used window refreshes after one window length from that first
/// attempt; when the allowance is used up a cooldown starts at that last attempt and ends one window length later, overriding any
/// earlier refresh. There is no midnight reset and no top-up on login, refresh or purchase.
///
/// Audience rule (derived, so an old account can never be re-granted): wave 1 covers every learner account; any later wave covers
/// only accounts created at or after that wave's ON.
///
/// Every operation runs in its own scope and transaction under a per-account advisory lock, so two devices can never spend the last unit twice.
/// </summary>
public sealed class FreePracticeService(
    IServiceScopeFactory scopeFactory,
    TimeProvider clock,
    ILogger<FreePracticeService> logger) : IFreePracticeService
{
    private static readonly JsonSerializerOptions AuditJson = new(JsonSerializerDefaults.Web);

    private readonly Dictionary<string, FreePracticeAvailability> memo = new(StringComparer.Ordinal);

    private static int Allowance => Tunables.FreePracticeAllowance.Value;
    private static TimeSpan WindowSpan => TimeSpan.FromHours(Tunables.FreePracticeWindowHours.Value);

    // ── Rules live in FreePracticeRules (pure); these only map stored rows to and from them ──────────

    private static FreePracticeWindowState ToState(FreePracticeWindow window)
        => new(window.WindowStartedAt, window.UsedCount, window.EighthUsedAt, window.CooldownUntil);

    private static void Apply(FreePracticeWindow window, FreePracticeWindowState state)
    {
        window.WindowStartedAt = state.StartedAt;
        window.UsedCount = state.Used;
        window.EighthUsedAt = state.EighthUsedAt;
        window.CooldownUntil = state.CooldownUntil;
    }

    private static bool InAudience(FreePracticeActivationWave wave, DateTimeOffset accountCreatedAt)
        => FreePracticeRules.InAudience(wave.AudienceMode, wave.ActivatedAt, accountCreatedAt);

    private static string Fit(string value, int max) => value.Length <= max ? value : value[..max];

    private static string NewId(string prefix) => $"{prefix}-{Guid.NewGuid():N}";

    // ── Reads ────────────────────────────────────────────────────────────────────

    // Fail-open by design: the campaign is an optional layer beside billing, so a fault in it must never stop a learner from
    // starting practice on the paid path. Any error answers "not covered" and is logged; cancellation still propagates.
    public async Task<FreePracticeAvailability> GetAvailabilityAsync(string userId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId)) return FreePracticeAvailability.None;
        if (memo.TryGetValue(userId, out var cached)) return cached;

        try
        {
            return await ComputeAvailabilityAsync(userId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Free practice availability could not be read for {UserId}; treating the account as not covered.", userId);
            return FreePracticeAvailability.None;
        }
    }

    private async Task<FreePracticeAvailability> ComputeAvailabilityAsync(string userId, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

        var wave = await LoadActiveWaveAsync(db, ct);
        var availability = FreePracticeAvailability.None;
        if (wave is not null)
        {
            var account = await LoadAccountAsync(db, userId, ct);
            if (account is not null && InAudience(wave, account.CreatedAt))
            {
                var window = await db.FreePracticeWindows.AsNoTracking()
                    .FirstOrDefaultAsync(w => w.CampaignId == FreePracticeCampaignIds.Default && w.UserId == userId, ct);
                var view = FreePracticeRules.Evaluate(window is null ? null : ToState(window), clock.GetUtcNow(), Allowance, WindowSpan);
                availability = new FreePracticeAvailability(true, view.BlockedUntil is null, view.BlockedUntil);
            }
        }

        memo[userId] = availability;
        return availability;
    }

    public async Task<bool> IsFundedAsync(string attemptKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(attemptKey)) return false;
        var key = Fit(attemptKey, 200);
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
            return await IsFundedAsync(db, key, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Free practice funding could not be read for attempt {AttemptKey}; treating it as unfunded.", key);
            return false;
        }
    }

    private static Task<bool> IsFundedAsync(LearnerDbContext db, string key, CancellationToken ct)
        => db.FreePracticeUsages.AsNoTracking()
            .AnyAsync(u => u.CampaignId == FreePracticeCampaignIds.Default
                && u.AttemptKey == key
                && u.FundingSource == FreePracticeFunding.Promo
                && u.Outcome == FreePracticeOutcomes.Committed, ct);

    private static async Task<FreePracticeActivationWave?> LoadActiveWaveAsync(LearnerDbContext db, CancellationToken ct)
    {
        var campaign = await db.FreePracticeCampaigns.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == FreePracticeCampaignIds.Default, ct);
        if (campaign is not { Enabled: true, CurrentActivationId: not null }) return null;

        return await db.FreePracticeActivationWaves.AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == campaign.CurrentActivationId, ct);
    }

    private sealed record AccountView(string Role, DateTimeOffset CreatedAt);

    /// <summary>The account's registration time. Only a learner account is ever eligible.</summary>
    private static async Task<AccountView?> LoadAccountAsync(LearnerDbContext db, string userId, CancellationToken ct)
    {
        var account = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new AccountView(u.Role, u.CreatedAt))
            .FirstOrDefaultAsync(ct);
        return account is not null && string.Equals(account.Role, ApplicationUserRoles.Learner, StringComparison.Ordinal)
            ? account
            : null;
    }

    // ── Reservation ──────────────────────────────────────────────────────────────

    private static async Task<IDbContextTransaction?> BeginLockedAsync(LearnerDbContext db, string lockKey, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql()) return null;

        var transaction = await db.Database.BeginTransactionAsync(ct);
        // Serialises every reservation, release and switch change for this key; released with the transaction.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0));", ct);
        return transaction;
    }

    public async Task<FreePracticeGrant> TryReserveAsync(
        string userId, string skill, string mode, string attemptKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(attemptKey)) return FreePracticeGrant.NotEligible;

        try
        {
            return await ReserveCoreAsync(userId, skill, mode, Fit(attemptKey, 200), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fail-open: nothing was committed (the transaction rolls back), so the start simply continues on the paid path.
            logger.LogError(ex, "Free practice reservation failed for {UserId}, attempt {AttemptKey}; falling back to the paid path.", userId, attemptKey);
            return FreePracticeGrant.NotEligible;
        }
    }

    private async Task<FreePracticeGrant> ReserveCoreAsync(
        string userId, string skill, string mode, string key, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

        // Cheap read first: while the campaign is OFF (the default) a start pays for no transaction and no lock. A resume of an
        // attempt the campaign already paid for is still recognised.
        if (await LoadActiveWaveAsync(db, ct) is null)
        {
            return await IsFundedAsync(db, key, ct) ? new FreePracticeGrant(true, true, null) : FreePracticeGrant.NotEligible;
        }

        await using var transaction = await BeginLockedAsync(db, $"free-practice:{userId}", ct);

        var existing = await db.FreePracticeUsages
            .FirstOrDefaultAsync(u => u.CampaignId == FreePracticeCampaignIds.Default && u.AttemptKey == key, ct);

        // Priority 0, resume: an attempt already paid for by the campaign continues on it, whatever the switch says now.
        if (existing is { Outcome: FreePracticeOutcomes.Committed })
        {
            // Already recorded as paid or permanently free: it continues on that source and never spends a unit.
            return existing.FundingSource == FreePracticeFunding.Promo
                ? new FreePracticeGrant(true, true, null)
                : FreePracticeGrant.NotEligible;
        }

        var wave = await LoadActiveWaveAsync(db, ct);
        if (wave is null) return FreePracticeGrant.NotEligible;

        var account = await LoadAccountAsync(db, userId, ct);
        if (account is null || !InAudience(wave, account.CreatedAt)) return FreePracticeGrant.NotEligible;

        var now = clock.GetUtcNow();
        var allowance = Allowance;
        var span = WindowSpan;

        var window = await db.FreePracticeWindows
            .FirstOrDefaultAsync(w => w.CampaignId == FreePracticeCampaignIds.Default && w.UserId == userId, ct);
        var (next, blockedUntil) = FreePracticeRules.ConsumeUnit(window is null ? null : ToState(window), now, allowance, span);
        if (blockedUntil is { } returnAt)
        {
            memo.Remove(userId);
            return new FreePracticeGrant(false, true, returnAt);
        }

        if (window is null)
        {
            window = new FreePracticeWindow
            {
                Id = NewId("fpw"),
                CampaignId = FreePracticeCampaignIds.Default,
                UserId = userId,
            };
            db.FreePracticeWindows.Add(window);
        }

        // The last allowed attempt starts the cooldown at this exact moment; the rule decides, this only stores it.
        Apply(window, next!);
        window.UpdatedAt = now;

        if (existing is null)
        {
            db.FreePracticeUsages.Add(new FreePracticeUsage
            {
                Id = NewId("fpu"),
                CampaignId = FreePracticeCampaignIds.Default,
                WaveId = wave.Id,
                UserId = userId,
                AttemptKey = key,
                Skill = Fit(skill.Trim().ToLowerInvariant(), 16),
                Mode = Fit(mode.Trim().ToLowerInvariant(), 32),
                FundingSource = FreePracticeFunding.Promo,
                Outcome = FreePracticeOutcomes.Committed,
                CreatedAt = now,
            });
        }
        else
        {
            // The same attempt asked again after its unit was given back (a failed create, then a retry).
            existing.Outcome = FreePracticeOutcomes.Committed;
            existing.OutcomeReason = null;
            existing.WaveId = wave.Id;
            existing.CreatedAt = now;
            existing.ReversedAt = null;
        }

        // One permanent enrolment per account (the first-activation cohort already holds every account that existed at wave 1).
        if (!await db.FreePracticeEnrolments.AnyAsync(
                e => e.CampaignId == FreePracticeCampaignIds.Default && e.UserId == userId, ct))
        {
            db.FreePracticeEnrolments.Add(new FreePracticeEnrolment
            {
                Id = NewId("fpe"),
                CampaignId = FreePracticeCampaignIds.Default,
                UserId = userId,
                FirstWaveId = wave.Id,
                EnrolledAt = now,
            });
        }

        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        memo.Remove(userId);
        return new FreePracticeGrant(true, true, null);
    }

    public async Task ReleaseAsync(string attemptKey, string reason, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(attemptKey)) return;
        var key = Fit(attemptKey, 200);

        try
        {
            await ReleaseCoreAsync(key, reason, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Compensation runs inside a failure path: it must never replace the original error. Logged for the admin to reconcile.
            logger.LogError(ex, "Free practice unit for attempt {AttemptKey} could not be given back ({Reason}).", key, reason);
        }
    }

    public async Task RecordFundingAsync(
        string userId, string skill, string mode, string attemptKey, string fundingSource, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(attemptKey)
            || fundingSource == FreePracticeFunding.Promo)
        {
            return;
        }

        try
        {
            var key = Fit(attemptKey, 200);
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

            // Only while a wave is active: while the campaign is OFF this is one cheap read and nothing is written.
            var wave = await LoadActiveWaveAsync(db, ct);
            if (wave is null) return;

            var now = clock.GetUtcNow();
            var existing = await db.FreePracticeUsages
                .FirstOrDefaultAsync(u => u.CampaignId == FreePracticeCampaignIds.Default && u.AttemptKey == key, ct);
            if (existing is null)
            {
                db.FreePracticeUsages.Add(new FreePracticeUsage
                {
                    Id = NewId("fpu"),
                    CampaignId = FreePracticeCampaignIds.Default,
                    WaveId = wave.Id,
                    UserId = userId,
                    AttemptKey = key,
                    Skill = Fit(skill.Trim().ToLowerInvariant(), 16),
                    Mode = Fit(mode.Trim().ToLowerInvariant(), 32),
                    FundingSource = fundingSource,
                    Outcome = FreePracticeOutcomes.Committed,
                    CreatedAt = now,
                });
            }
            else if (existing.Outcome == FreePracticeOutcomes.Reversed)
            {
                // A promotional unit that was given back, then paid for another way: the record follows the attempt.
                existing.FundingSource = fundingSource;
                existing.Outcome = FreePracticeOutcomes.Committed;
                existing.OutcomeReason = null;
                existing.ReversedAt = null;
                existing.WaveId = wave.Id;
                existing.CreatedAt = now;
            }
            else
            {
                return;
            }

            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Free practice funding record ({Source}) for attempt {AttemptKey} could not be written.", fundingSource, attemptKey);
        }
    }

    private async Task ReleaseCoreAsync(string key, string reason, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

        var owner = await db.FreePracticeUsages.AsNoTracking()
            .Where(u => u.CampaignId == FreePracticeCampaignIds.Default && u.AttemptKey == key)
            .Select(u => u.UserId)
            .FirstOrDefaultAsync(ct);
        if (owner is null) return;

        await using var transaction = await BeginLockedAsync(db, $"free-practice:{owner}", ct);
        var usage = await db.FreePracticeUsages
            .FirstOrDefaultAsync(u => u.CampaignId == FreePracticeCampaignIds.Default && u.AttemptKey == key, ct);
        if (usage is null || usage.Outcome != FreePracticeOutcomes.Committed || usage.FundingSource != FreePracticeFunding.Promo) return;

        var now = clock.GetUtcNow();
        var window = await db.FreePracticeWindows
            .FirstOrDefaultAsync(w => w.CampaignId == FreePracticeCampaignIds.Default && w.UserId == owner, ct);

        // Only a unit spent in the window that is still open is given back; an older window is gone.
        if (window is not null)
        {
            var before = ToState(window);
            var after = FreePracticeRules.GiveBackUnit(before, usage.CreatedAt, Allowance);
            if (after != before)
            {
                Apply(window, after);
                window.UpdatedAt = now;
            }
        }

        usage.Outcome = FreePracticeOutcomes.Reversed;
        usage.OutcomeReason = Fit(reason, 200);
        usage.Reversals++;
        usage.ReversedAt = now;

        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        memo.Remove(owner);

        logger.LogInformation(
            "Free practice unit for attempt {AttemptKey} given back: {Reason}.", key, reason);
    }

    // ── Admin ────────────────────────────────────────────────────────────────────

    public async Task<FreePracticeAdminStatus> GetAdminStatusAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        return await BuildStatusAsync(db, ct);
    }

    public async Task<FreePracticeSelfCheckReport> RunSelfCheckAsync(CancellationToken ct)
    {
        var rows = new List<FreePracticeCheckRow>(FreePracticeSelfCheck.RunRules());

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var now = clock.GetUtcNow();
        const string campaignId = FreePracticeCampaignIds.Default;

        var campaign = await db.FreePracticeCampaigns.AsNoTracking().FirstOrDefaultAsync(c => c.Id == campaignId, ct);
        var waves = await db.FreePracticeActivationWaves.AsNoTracking()
            .Where(w => w.CampaignId == campaignId)
            .OrderBy(w => w.SequenceNumber)
            .ToListAsync(ct);

        // 20 - the switch history proves wave identity and audience (read-only audits of the live tables from here on).
        var open = waves.Where(w => w.DeactivatedAt is null).ToList();
        var enabled = campaign is { Enabled: true };
        rows.Add(new FreePracticeCheckRow("D01", "Live: exactly one wave is open while the campaign is ON, none while it is OFF",
            enabled ? open.Count == 1 && open[0].Id == campaign!.CurrentActivationId : open.Count == 0,
            $"enabled={enabled}, open waves={open.Count}."));

        var inOrder = waves.Select(w => w.SequenceNumber).SequenceEqual(Enumerable.Range(1, waves.Count));
        var audiencesRight = waves.Count == 0
            || (waves[0].AudienceMode == FreePracticeAudience.FirstAll
                && waves.Skip(1).All(w => w.AudienceMode == FreePracticeAudience.LaterNewOnly));
        rows.Add(new FreePracticeCheckRow("D02", "Live: waves are numbered 1..n, only the first covers all accounts",
            inOrder && audiencesRight, $"{waves.Count} wave(s) on record."));

        var outOfBounds = await db.FreePracticeWindows.AsNoTracking()
            .CountAsync(w => w.CampaignId == campaignId && (w.UsedCount < 0 || w.UsedCount > 50), ct);
        rows.Add(new FreePracticeCheckRow("D03", "Live: no account window has a used count outside 0 to the largest allowance an admin may set",
            outOfBounds == 0, $"{outOfBounds} window(s) out of bounds."));

        // Every account in an active cooldown rests on exactly as many committed attempts as its window counts.
        var cooling = await (
            from w in db.FreePracticeWindows.AsNoTracking()
            where w.CampaignId == campaignId && w.CooldownUntil != null && w.CooldownUntil > now
            select new
            {
                w.UsedCount,
                Committed = db.FreePracticeUsages.Count(u => u.CampaignId == campaignId
                    && u.UserId == w.UserId
                    && u.Outcome == FreePracticeOutcomes.Committed
                    && u.FundingSource == FreePracticeFunding.Promo
                    && u.CreatedAt >= w.WindowStartedAt),
            }).Take(500).ToListAsync(ct);
        var mismatched = cooling.Count(x => x.Committed != x.UsedCount);
        rows.Add(new FreePracticeCheckRow("D04", "Live: each active cooldown is backed by exactly as many ledger attempts as its window counts",
            mismatched == 0, $"{cooling.Count} active cooldown(s) checked, {mismatched} mismatched."));

        var usersWithoutEnrolment = await db.FreePracticeUsages.AsNoTracking()
            .CountAsync(u => u.CampaignId == campaignId
                && u.FundingSource == FreePracticeFunding.Promo
                && !db.FreePracticeEnrolments.Any(e => e.CampaignId == campaignId && e.UserId == u.UserId), ct);
        rows.Add(new FreePracticeCheckRow("D05", "Live: every account with a promotional attempt has its one enrolment record",
            usersWithoutEnrolment == 0, $"{usersWithoutEnrolment} attempt(s) without an enrolment."));

        var orphanEnrolments = await db.FreePracticeEnrolments.AsNoTracking()
            .CountAsync(e => e.CampaignId == campaignId
                && !db.FreePracticeActivationWaves.Any(w => w.Id == e.FirstWaveId), ct);
        rows.Add(new FreePracticeCheckRow("D06", "Live: every enrolment points at a recorded wave",
            orphanEnrolments == 0, $"{orphanEnrolments} enrolment(s) without a wave."));

        var passed = rows.Count(r => r.Passed);
        return new FreePracticeSelfCheckReport(now, passed, rows.Count - passed, rows);
    }

    private async Task<FreePracticeAdminStatus> BuildStatusAsync(LearnerDbContext db, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var campaign = await db.FreePracticeCampaigns.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == FreePracticeCampaignIds.Default, ct);
        var waves = await db.FreePracticeActivationWaves.AsNoTracking()
            .Where(w => w.CampaignId == FreePracticeCampaignIds.Default)
            .OrderBy(w => w.SequenceNumber)
            .ToListAsync(ct);

        var perWave = await db.FreePracticeUsages.AsNoTracking()
            .Where(u => u.CampaignId == FreePracticeCampaignIds.Default
                && u.FundingSource == FreePracticeFunding.Promo
                && u.Outcome == FreePracticeOutcomes.Committed)
            .GroupBy(u => u.WaveId)
            .Select(g => new { WaveId = g.Key, Attempts = g.Count(), Users = g.Select(x => x.UserId).Distinct().Count() })
            .ToListAsync(ct);

        var enabled = campaign is { Enabled: true };
        var current = enabled ? waves.FirstOrDefault(w => w.Id == campaign!.CurrentActivationId) : null;
        var focus = current ?? waves.LastOrDefault();

        var bySkill = focus is null
            ? new List<FreePracticeSkillCount>()
            : (await db.FreePracticeUsages.AsNoTracking()
                .Where(u => u.CampaignId == FreePracticeCampaignIds.Default
                    && u.WaveId == focus.Id
                    && u.FundingSource == FreePracticeFunding.Promo
                    && u.Outcome == FreePracticeOutcomes.Committed)
                .GroupBy(u => u.Skill)
                .Select(g => new { Skill = g.Key, Attempts = g.Count() })
                .ToListAsync(ct))
                .Select(x => new FreePracticeSkillCount(x.Skill, x.Attempts))
                .OrderBy(x => x.Skill, StringComparer.Ordinal)
                .ToList();

        var byFunding = focus is null
            ? new List<FreePracticeFundingCount>()
            : (await db.FreePracticeUsages.AsNoTracking()
                .Where(u => u.CampaignId == FreePracticeCampaignIds.Default
                    && u.WaveId == focus.Id
                    && u.Outcome == FreePracticeOutcomes.Committed)
                .GroupBy(u => u.FundingSource)
                .Select(g => new { Source = g.Key, Attempts = g.Count() })
                .ToListAsync(ct))
                .Select(x => new FreePracticeFundingCount(x.Source, x.Attempts))
                .OrderBy(x => x.Source, StringComparer.Ordinal)
                .ToList();

        var reversed = await db.FreePracticeUsages.AsNoTracking()
            .CountAsync(u => u.CampaignId == FreePracticeCampaignIds.Default && u.Reversals > 0, ct);
        var cooling = db.FreePracticeWindows.AsNoTracking()
            .Where(w => w.CampaignId == FreePracticeCampaignIds.Default && w.CooldownUntil != null && w.CooldownUntil > now);
        var activeCooldowns = await cooling.CountAsync(ct);
        var earliest = activeCooldowns == 0 ? null : await cooling.MinAsync(w => w.CooldownUntil, ct);
        var latest = activeCooldowns == 0 ? null : await cooling.MaxAsync(w => w.CooldownUntil, ct);
        var enrolments = await db.FreePracticeEnrolments.AsNoTracking()
            .CountAsync(e => e.CampaignId == FreePracticeCampaignIds.Default, ct);

        var history = waves
            .Select(w =>
            {
                var counts = perWave.FirstOrDefault(x => x.WaveId == w.Id);
                return new FreePracticeWaveView(
                    w.Id, w.SequenceNumber, w.AudienceMode, w.ActivatedAt, w.DeactivatedAt, w.ActivatedBy, w.DeactivatedBy,
                    w.CohortEnrolled, counts?.Attempts ?? 0, counts?.Users ?? 0);
            })
            .ToList();

        return new FreePracticeAdminStatus(
            Enabled: enabled,
            CurrentWaveId: current?.Id,
            CurrentSequence: current?.SequenceNumber,
            CurrentAudienceMode: current?.AudienceMode,
            CurrentActivatedAt: current?.ActivatedAt,
            FirstActivatedAt: campaign?.FirstActivatedAt,
            NextOnAudience: FreePracticeRules.AudienceForNextOn(waves.Count, campaign?.FirstActivatedAt is not null),
            Allowance: Allowance,
            WindowHours: Tunables.FreePracticeWindowHours.Value,
            AttemptsBySkill: bySkill,
            AttemptsByFunding: byFunding,
            UniquePromoUsers: focus is null ? 0 : perWave.FirstOrDefault(x => x.WaveId == focus.Id)?.Users ?? 0,
            ReversedAttempts: reversed,
            ActiveCooldowns: activeCooldowns,
            EarliestCooldownEnd: earliest,
            LatestCooldownEnd: latest,
            TotalEnrolments: enrolments,
            History: history,
            ServerNowUtc: now);
    }

    public async Task<FreePracticeAdminStatus> SetEnabledAsync(
        bool enabled, string adminId, string adminName, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        await using var transaction = await BeginLockedAsync(db, "free-practice:campaign", ct);

        var now = clock.GetUtcNow();
        var campaign = await db.FreePracticeCampaigns
            .FirstOrDefaultAsync(c => c.Id == FreePracticeCampaignIds.Default, ct);
        if (campaign is null)
        {
            campaign = new FreePracticeCampaign { Id = FreePracticeCampaignIds.Default, Enabled = false, UpdatedAt = now };
            db.FreePracticeCampaigns.Add(campaign);
        }

        // Idempotent: a second ON (or OFF) changes nothing, so a double click can never open a second wave.
        if (campaign.Enabled == enabled)
        {
            await db.SaveChangesAsync(ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
            return await BuildStatusAsync(db, ct);
        }

        if (enabled)
        {
            var last = await db.FreePracticeActivationWaves
                .Where(w => w.CampaignId == FreePracticeCampaignIds.Default)
                .MaxAsync(w => (int?)w.SequenceNumber, ct) ?? 0;
            var first = last == 0 && campaign.FirstActivatedAt is null;
            var wave = new FreePracticeActivationWave
            {
                Id = NewId("fpwave"),
                CampaignId = FreePracticeCampaignIds.Default,
                SequenceNumber = last + 1,
                ActivatedAt = now,
                AudienceMode = FreePracticeRules.AudienceForNextOn(last, campaign.FirstActivatedAt is not null),
                ActivatedBy = Fit(adminId, 64),
            };
            db.FreePracticeActivationWaves.Add(wave);
            campaign.Enabled = true;
            campaign.FirstActivatedAt ??= now;
            campaign.CurrentActivationId = wave.Id;
            campaign.UpdatedAt = now;
            campaign.UpdatedBy = Fit(adminId, 64);
            await db.SaveChangesAsync(ct);

            // The first-activation cohort migration: runs once, in this transaction, and only for the first-ever ON.
            if (first)
            {
                wave.CohortEnrolled = await EnrolExistingLearnersAsync(db, wave.Id, now, ct);
            }

            AddAudit(db, adminId, adminName, "FreePracticeCampaignActivated", wave.Id, new
            {
                waveId = wave.Id,
                sequence = wave.SequenceNumber,
                audience = wave.AudienceMode,
                activatedAt = now,
                cohortEnrolled = wave.CohortEnrolled,
                allowance = Allowance,
                windowHours = Tunables.FreePracticeWindowHours.Value,
            }, now);
        }
        else
        {
            var wave = campaign.CurrentActivationId is null
                ? null
                : await db.FreePracticeActivationWaves.FirstOrDefaultAsync(w => w.Id == campaign.CurrentActivationId, ct);
            if (wave is not null && wave.DeactivatedAt is null)
            {
                wave.DeactivatedAt = now;
                wave.DeactivatedBy = Fit(adminId, 64);
            }

            campaign.Enabled = false;
            campaign.CurrentActivationId = null;
            campaign.UpdatedAt = now;
            campaign.UpdatedBy = Fit(adminId, 64);

            AddAudit(db, adminId, adminName, "FreePracticeCampaignDeactivated", wave?.Id, new
            {
                waveId = wave?.Id,
                sequence = wave?.SequenceNumber,
                deactivatedAt = now,
            }, now);
        }

        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        memo.Clear();
        return await BuildStatusAsync(db, ct);
    }

    private static async Task<int> EnrolExistingLearnersAsync(
        LearnerDbContext db, string waveId, DateTimeOffset now, CancellationToken ct)
    {
        if (db.Database.IsNpgsql())
        {
            return await db.Database.ExecuteSqlInterpolatedAsync(
                $@"INSERT INTO ""FreePracticeEnrolments"" (""Id"", ""CampaignId"", ""UserId"", ""FirstWaveId"", ""EnrolledAt"")
                   SELECT 'fpe-' || md5(random()::text || clock_timestamp()::text || u.""Id""), {FreePracticeCampaignIds.Default}, u.""Id"", {waveId}, {now}
                   FROM ""Users"" u
                   WHERE u.""Role"" = {ApplicationUserRoles.Learner}
                   ON CONFLICT (""CampaignId"", ""UserId"") DO NOTHING", ct);
        }

        var ids = await db.Users.AsNoTracking()
            .Where(u => u.Role == ApplicationUserRoles.Learner)
            .Select(u => u.Id)
            .ToListAsync(ct);
        foreach (var id in ids)
        {
            db.FreePracticeEnrolments.Add(new FreePracticeEnrolment
            {
                Id = NewId("fpe"),
                CampaignId = FreePracticeCampaignIds.Default,
                UserId = id,
                FirstWaveId = waveId,
                EnrolledAt = now,
            });
        }
        await db.SaveChangesAsync(ct);
        return ids.Count;
    }

    private static void AddAudit(
        LearnerDbContext db, string adminId, string adminName, string action, string? waveId, object details, DateTimeOffset now)
        => db.AuditEvents.Add(new AuditEvent
        {
            Id = $"aud-{Guid.NewGuid():N}",
            OccurredAt = now,
            ActorId = Fit(adminId, 64),
            ActorName = Fit(string.IsNullOrWhiteSpace(adminName) ? "Admin" : adminName, 128),
            Action = action,
            ResourceType = "FreePracticeCampaign",
            ResourceId = waveId is null ? FreePracticeCampaignIds.Default : Fit(waveId, 64),
            Details = JsonSerializer.Serialize(details, AuditJson),
        });
}

/// <summary>Stable attempt keys for starts that have no id of their own yet.</summary>
public static class FreePracticeKeys
{
    /// <summary>
    /// Reading creates a fresh attempt on every start request, so a double click would otherwise spend two units. A start of the same
    /// paper, mode and scope within the same 30 seconds shares one key. Longer apart, it is a genuinely new attempt.
    /// </summary>
    public static string Reading(string userId, string paperId, string mode, string? scopeJson, DateTimeOffset now)
    {
        var scope = string.IsNullOrWhiteSpace(scopeJson)
            ? "-"
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scopeJson)))[..12];
        return $"reading:{userId}:{paperId}:{mode}:{scope}:{now.ToUnixTimeSeconds() / 30}";
    }
}

/// <summary>The one candidate-facing refusal of the campaign. Never mentions credits, counts or quota.</summary>
public static class FreePracticeLimit
{
    public const string ErrorCode = "free_practice_limit";

    /// <summary>The limit card's title. The web client recognises a refusal by it, so the two must stay identical.</summary>
    public const string Title = "Today's free practice limit reached";

    public static ApiException Create(DateTimeOffset returnAt, DateTimeOffset now)
    {
        // The server only knows UTC; the client rebuilds the same sentence in the candidate's own time zone from the two timestamps below.
        var utc = returnAt.UtcDateTime;
        var message =
            $"{Title}. You have reached your free practice limit for today. "
            + $"You can resume free practice on {utc.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)} at {utc.ToString("HH:mm", CultureInfo.InvariantCulture)} UTC.";
        return ApiException.PaymentRequired(
            ErrorCode,
            message,
            [
                new ApiFieldError("returnAt", "free_practice_return_at", utc.ToString("O")),
                new ApiFieldError("serverNow", "free_practice_server_now", now.UtcDateTime.ToString("O")),
            ]);
    }

    /// <summary>"HH:MM:SS" of the time left, rounded up to the second and never negative. Hours may pass 24 only for a window longer than a day.</summary>
    internal static string Countdown(TimeSpan remaining)
    {
        var seconds = Math.Max(0, (long)Math.Ceiling(remaining.TotalSeconds));
        return $"{seconds / 3600:00}:{seconds % 3600 / 60:00}:{seconds % 60:00}";
    }
}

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
/// <param name="Eligible">A campaign is active and the account is in its audience.</param>
/// <param name="UnitAvailable">Eligible and the activity asked about can be started now on the free pool.</param>
/// <param name="CooldownUntil">When free practice returns, for an eligible account that cannot start this activity now.</param>
/// <param name="Partial">Some free practice remains but not enough for this activity: a cheaper one can still start.</param>
/// <param name="Period">The window the refusal is about, for its wording: day, week, month or other (see <c>FreePracticePolicy.Label</c>).</param>
/// <param name="TimeZoneId">The learner's own IANA time zone, in which the refusal states the return time.</param>
public sealed record FreePracticeAvailability(
    bool Eligible, bool UnitAvailable, DateTimeOffset? CooldownUntil, bool Partial = false, string? Period = null, string? TimeZoneId = null)
{
    public static readonly FreePracticeAvailability None = new(false, false, null);

    /// <summary>One-time trial (8 Dec 2026): the trial's own refusal for this activity (under review, redeemed, not enough credits, VPN ...).</summary>
    public ApiException? TrialRefusal { get; init; }

    /// <summary>Eligible but this activity cannot start now: the state that shows the free-limit message (or the trial's own refusal).</summary>
    public bool CoolingDown => (Eligible && !UnitAvailable && CooldownUntil is not null) || TrialRefusal is not null;
}

/// <summary>The outcome of one reservation. <see cref="Covered"/>: the attempt is paid for by the campaign (its units were just spent, or this attempt already held them).</summary>
public sealed record FreePracticeGrant(
    bool Covered, bool Eligible, DateTimeOffset? CooldownUntil, bool Partial = false, string? Period = null, string? TimeZoneId = null)
{
    public static readonly FreePracticeGrant NotEligible = new(false, false, null);

    /// <summary>One-time trial (8 Dec 2026): the trial's own refusal for this start (under review, redeemed, not enough credits, VPN ...).</summary>
    public ApiException? TrialRefusal { get; init; }

    public bool CoolingDown => (Eligible && !Covered && CooldownUntil is not null) || TrialRefusal is not null;
}

public interface IFreePracticeService
{
    /// <summary>Read-only: can the cheapest activity start on the free pool. For flags only; memoised for the life of the request.</summary>
    Task<FreePracticeAvailability> GetAvailabilityAsync(string userId, CancellationToken ct);

    /// <summary>Read-only: can this skill and mode (a Letter, a Card, a two-card exam ...) start on the free pool, at its weighted cost.</summary>
    Task<FreePracticeAvailability> GetAvailabilityAsync(string userId, string skill, string mode, CancellationToken ct);

    /// <summary>As above for one piece of content (a paper, Writing task or Speaking card): the one-time trial pays only for its curated catalogue.</summary>
    Task<FreePracticeAvailability> GetAvailabilityAsync(string userId, string skill, string mode, string? contentId, CancellationToken ct);

    /// <summary>True when a campaign already paid for this attempt key (a resume, retry or second device). Independent of the switch.</summary>
    Task<bool> IsFundedAsync(string attemptKey, CancellationToken ct);

    /// <summary>
    /// Priority 1 of the routing: spend the weighted cost of this activity from the promotional pool if the account is eligible and the
    /// WHOLE cost fits. Atomic per account and idempotent on <paramref name="attemptKey"/>: asking again for the same key never
    /// spends twice. The cost is derived here from the skill and mode, never from a client value.
    /// </summary>
    Task<FreePracticeGrant> TryReserveAsync(string userId, string skill, string mode, string attemptKey, CancellationToken ct);

    /// <summary>As above for one piece of content; while the one-time trial is the free practice mode this reserves its credits instead.</summary>
    Task<FreePracticeGrant> TryReserveAsync(string userId, string skill, string mode, string attemptKey, string? contentId, CancellationToken ct);

    /// <summary>Compensation: gives back exactly the units the attempt was charged when it could not be created. A no-op for an unknown or already reversed key.</summary>
    Task ReleaseAsync(string attemptKey, string reason, CancellationToken ct);

    /// <summary>
    /// The attempt funding record for an attempt the campaign did NOT pay for (<see cref="FreePracticeFunding.Paid"/> or
    /// <see cref="FreePracticeFunding.PermanentFree"/>), so a resume continues on its original source and diagnostics can show every
    /// attempt. Written only while a campaign is active, never touches an allowance window, never throws.
    /// </summary>
    Task RecordFundingAsync(string userId, string skill, string mode, string attemptKey, string fundingSource, CancellationToken ct);

    // ── Admin: campaign manager (brief of 11 Nov 2026) ───────────────────────────────────────────────

    Task<FreePracticeOverview> GetOverviewAsync(CancellationToken ct);
    Task<FreePracticeCampaignDetail> GetCampaignAsync(string campaignId, CancellationToken ct);
    Task<FreePracticeCampaignDetail> CreateCampaignAsync(FreePracticeCampaignCreate request, FreePracticeActor actor, CancellationToken ct);
    Task<FreePracticeCampaignDetail> UpdateCampaignAsync(string campaignId, FreePracticeCampaignEdit request, FreePracticeActor actor, CancellationToken ct);
    Task<FreePracticeActivationPreview> PreviewActivationAsync(string campaignId, bool startNow, CancellationToken ct);
    Task<FreePracticeCampaignDetail> ActivateAsync(string campaignId, FreePracticeActivateRequest request, FreePracticeActor actor, CancellationToken ct);
    Task<FreePracticeCampaignDetail> PauseAsync(string campaignId, bool confirm, FreePracticeActor actor, CancellationToken ct);
    Task<FreePracticeCampaignDetail> ResumeAsync(string campaignId, bool confirm, FreePracticeActor actor, CancellationToken ct);
    Task<FreePracticeCampaignDetail> EndAsync(string campaignId, bool confirm, FreePracticeActor actor, CancellationToken ct);
    Task<FreePracticePolicyPreview> PreviewPolicyAsync(string campaignId, int allowance, string? period, string? cohort, CancellationToken ct);
    Task<FreePracticeCampaignDetail> UpdatePolicyAsync(string campaignId, FreePracticePolicyEdit request, FreePracticeActor actor, CancellationToken ct);
    Task<FreePracticeCampaignDetail> RollbackPolicyAsync(string campaignId, int toVersion, string? reason, bool confirm, FreePracticeActor actor, CancellationToken ct);

    /// <summary>Removes a cohort's own policy: its learners use the campaign default from their next window. The default policy itself cannot be removed.</summary>
    Task<FreePracticeCampaignDetail> RemoveCohortPolicyAsync(string campaignId, FreePracticePolicyRemove request, FreePracticeActor actor, CancellationToken ct);

    /// <summary>Blocks one learner (by email or account id) from this campaign's free allowance only, or updates the note of an existing block.</summary>
    Task<FreePracticeCampaignDetail> AddExclusionAsync(string campaignId, FreePracticeExclusionAdd request, FreePracticeActor actor, CancellationToken ct);

    /// <summary>Lifts a block: the learner can use the campaign again at once. Idempotent.</summary>
    Task<FreePracticeCampaignDetail> RemoveExclusionAsync(string campaignId, string userId, FreePracticeActor actor, CancellationToken ct);
    Task<FreePracticeAccountAudit> GetAccountAuditAsync(string userIdOrEmail, CancellationToken ct);

    /// <summary>Which packages count as paid training, and which learners the rule keeps out of the campaign right now with the reason (read-only).</summary>
    Task<FreePracticePaidTrainingReport> GetPaidTrainingAsync(string? search, int skip, int take, CancellationToken ct);
    Task<FreePracticeLedgerReport> GetLedgerReportAsync(string campaignId, CancellationToken ct);
    Task<string> ExportCsvAsync(string campaignId, CancellationToken ct);

    /// <summary>
    /// On-demand admin proof: the briefs' own examples through the real pure rules, then read-only audits of the live tables.
    /// Writes nothing and calls no provider.
    /// </summary>
    Task<FreePracticeSelfCheckReport> RunSelfCheckAsync(CancellationToken ct);
}

/// <summary>
/// The one gatekeeper of the Free Practice Campaign (briefs of 10 and 11 Nov 2026). A separate promotional pool shared by Listening,
/// Reading, Writing and Speaking, taken BEFORE any paid entitlement and never touching one. All timing is server-side UTC.
///
/// Weighting (11 Nov 2026): an activity costs what it costs on the website (Listening 1, Reading 1, Writing letter 2, Speaking card 2,
/// a two-card exam 4) from a pool of six units per window. The whole cost must fit: a Letter or Card is never funded by the last
/// free unit plus a paid one, and the last unit stays for a one-unit activity.
///
/// Window rule: the first debit opens a window. A policy of a day, a week or a month (brief of 5 Dec 2026) is a rolling window from that
/// first debit: it ends exactly one day, seven days or one calendar month later on the learner's own clock, and a learner who uses the
/// allowance up simply waits for that end. The earlier fixed-length rule (<c>hours</c>, still honoured for windows opened under it)
/// runs one window length from the first debit as well: since 7 Dec 2026 the start is never pushed, so a used-up allowance waits for
/// the end of the window that started at the learner's first use and a refused attempt changes nothing. There is no midnight reset and
/// no top-up on login, refresh or purchase.
/// Every window is stamped with the policy version it started under, so a later edit never re-prices or revokes a window already open.
///
/// Audience rule (derived, so an old account can never be re-granted): the campaign's audience choice and activation timestamp decide
/// who it covers (new registrations only, existing learners only, or both). The same timestamp splits the covered accounts into two
/// cohorts (created before it = existing, at or after = new), and each cohort may have a policy of its own; a cohort without one uses
/// the campaign default. An account an administrator has blocked from the campaign is never covered, whatever its cohort.
///
/// Every operation runs in its own scope and transaction under a per-account advisory lock, so two devices can never spend the same units twice.
/// </summary>
public sealed partial class FreePracticeService(
    IServiceScopeFactory scopeFactory,
    TimeProvider clock,
    ILogger<FreePracticeService> logger,
    IFreeTrialService? freeTrial = null) : IFreePracticeService
{
    private static readonly JsonSerializerOptions AuditJson = new(JsonSerializerDefaults.Web);

    private readonly Dictionary<string, FreePracticeAvailability> memo = new(StringComparer.Ordinal);

    private static int DefaultAllowance => Tunables.FreePracticeAllowance.Value;
    private static string DefaultPeriod
        => FreePracticePeriod.IsAdminChoice(Tunables.FreePracticeWindowPeriod.Value) ? Tunables.FreePracticeWindowPeriod.Value : FreePracticePeriod.Day;

    // ── Rules live in FreePracticeRules (pure); these only map stored rows to and from them ──────────

    private static FreePracticeWindowState ToState(FreePracticeWindow window)
        => new(window.WindowStartedAt, window.UsedCount, window.EighthUsedAt, window.CooldownUntil, window.PolicyVersion);

    private static void Apply(FreePracticeWindow window, FreePracticeWindowState state)
    {
        window.WindowStartedAt = state.StartedAt;
        window.UsedCount = state.Used;
        window.EighthUsedAt = state.ExhaustedAt;
        window.CooldownUntil = state.CooldownUntil;
        window.PolicyVersion = state.PolicyVersion;
    }

    private static bool InAudience(FreePracticeActivationWave wave, DateTimeOffset accountCreatedAt)
        => FreePracticeRules.InAudience(wave.AudienceMode, wave.ActivatedAt, accountCreatedAt);

    private static string Fit(string value, int max) => value.Length <= max ? value : value[..max];

    private static string NewId(string prefix) => $"{prefix}-{Guid.NewGuid():N}";

    private static string NormalizeSkill(string skill) => skill.Trim().ToLowerInvariant();

    private static string AvailabilityKey(string userId, string skill, string mode, string? contentId = null) => $"{userId}|{skill}|{mode}|{contentId}";

    /// <summary>The one-time trial is the free practice mode now (the weekly campaign grants nothing while it is).</summary>
    private bool TrialMode => freeTrial is not null && FreeTrialMode.IsOneTime(clock.GetUtcNow());

    /// <summary>The legacy weekly campaign grants only while the master switch is ON and the owner selected the weekly mode (it stays stopped otherwise; 8 Dec 2026).</summary>
    private bool WeeklyMode => FreeTrialMode.IsWeekly(clock.GetUtcNow());

    private static FreePracticeAvailability FromTrial(FreeTrialDecision decision)
        => !decision.Applies
            ? FreePracticeAvailability.None
            : decision.Covered
                ? new FreePracticeAvailability(true, true, null)
                : new FreePracticeAvailability(true, false, null) { TrialRefusal = decision.Refusal };

    private static FreePracticeGrant GrantFromTrial(FreeTrialDecision decision)
        => !decision.Applies
            ? FreePracticeGrant.NotEligible
            : decision.Covered
                ? new FreePracticeGrant(true, true, null)
                : new FreePracticeGrant(false, true, null) { TrialRefusal = decision.Refusal };

    private void ForgetUser(string userId)
    {
        var prefix = userId + "|";
        foreach (var key in memo.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList()) memo.Remove(key);
    }

    // ── Policy ───────────────────────────────────────────────────────────────────

    private static async Task<Dictionary<int, FreePracticePolicy>> LoadPoliciesAsync(
        LearnerDbContext db, string campaignId, CancellationToken ct)
        => (await db.FreePracticePolicyVersions.AsNoTracking()
                .Where(p => p.CampaignId == campaignId)
                .ToListAsync(ct))
            .ToDictionary(p => p.VersionNumber, FreePracticePolicy.FromRow);

    /// <summary>
    /// The policy new windows of an account of <paramref name="cohort"/> start under: that cohort's own newest policy if an administrator
    /// wrote one, otherwise the campaign default. A campaign whose default version row is somehow missing still works on the canonical weighted rule.
    /// </summary>
    private static FreePracticePolicy CurrentPolicy(
        FreePracticeCampaign campaign, IReadOnlyDictionary<int, FreePracticePolicy> policies, string cohort)
        => FreePracticeRules.PolicyForCohort(policies.Values, cohort)
           ?? (policies.TryGetValue(campaign.CurrentPolicyVersion, out var current)
               ? current
               : FreePracticePolicy.Weighted(
                   Math.Max(campaign.CurrentPolicyVersion, 2), DefaultAllowance,
                   TimeSpan.FromHours(FreePracticePeriod.NominalHours(DefaultPeriod, 24)), DefaultPeriod));

    /// <summary>The policy an open window started under; a window of an unknown version keeps the launch rule it was created under.</summary>
    private static FreePracticePolicy? WindowPolicyFor(FreePracticeWindow? window, IReadOnlyDictionary<int, FreePracticePolicy> policies)
        => window is null
            ? null
            : policies.TryGetValue(window.PolicyVersion, out var found) ? found : FreePracticePolicy.Launch;

    // ── Reads ────────────────────────────────────────────────────────────────────

    private sealed record ActiveContext(FreePracticeCampaign Campaign, FreePracticeActivationWave Wave);

    /// <summary>The Enabled mirror keeps an older API instance's switch honoured during a rolling deploy.</summary>
    internal static bool IsEffectivelyActive(FreePracticeCampaign c)
        => c.State == FreePracticeStates.Active
           || (c.Enabled && c.CurrentActivationId is not null && c.State != FreePracticeStates.Paused && c.State != FreePracticeStates.Ended);

    /// <summary>
    /// The campaign that covers accounts right now (at most one is active). A scheduled campaign whose start has passed is opened here,
    /// and an active one past its scheduled end is closed here, so a schedule needs no clock worker and survives a restart.
    /// </summary>
    private async Task<ActiveContext?> LoadActiveAsync(LearnerDbContext db, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        for (var pass = 0; pass < 2; pass++)
        {
            var rows = await db.FreePracticeCampaigns.AsNoTracking()
                .Where(c => c.State == FreePracticeStates.Active || c.State == FreePracticeStates.Scheduled || c.Enabled)
                .ToListAsync(ct);

            var due = rows.FirstOrDefault(c => c.State == FreePracticeStates.Scheduled && !c.Enabled
                && c.ScheduledStartAt is { } at && at <= now);
            if (due is not null && pass == 0)
            {
                await PromoteDueAsync(due.Id, ct);
                continue;
            }

            var active = rows.FirstOrDefault(IsEffectivelyActive);
            if (active is null) return null;

            if (active.ScheduledEndAt is { } end && end <= now)
            {
                if (pass == 0)
                {
                    await EndDueAsync(active.Id, ct);
                    continue;
                }
                return null;
            }

            if (active.CurrentActivationId is null) return null;
            var wave = await db.FreePracticeActivationWaves.AsNoTracking()
                .FirstOrDefaultAsync(w => w.Id == active.CurrentActivationId, ct);
            return wave is null ? null : new ActiveContext(active, wave);
        }

        return null;
    }

    // Fail-open by design: the campaign is an optional layer beside billing, so a fault in it must never stop a learner from
    // starting practice on the paid path. Any error answers "not covered" and is logged; cancellation still propagates.
    public Task<FreePracticeAvailability> GetAvailabilityAsync(string userId, CancellationToken ct)
        => GetAvailabilityAsync(userId, FreePracticeSkills.Listening, "exam", ct);

    public Task<FreePracticeAvailability> GetAvailabilityAsync(string userId, string skill, string mode, CancellationToken ct)
        => GetAvailabilityAsync(userId, skill, mode, null, ct);

    public async Task<FreePracticeAvailability> GetAvailabilityAsync(string userId, string skill, string mode, string? contentId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId)) return FreePracticeAvailability.None;
        skill = NormalizeSkill(skill);
        mode = mode.Trim().ToLowerInvariant();
        var memoKey = AvailabilityKey(userId, skill, mode, TrialMode ? contentId : null);
        if (memo.TryGetValue(memoKey, out var cached)) return cached;

        try
        {
            if (TrialMode)
            {
                var trial = FromTrial(await freeTrial!.CheckAsync(userId, skill, mode, contentId, ct));
                memo[memoKey] = trial;
                return trial;
            }

            // Master switch OFF (or the owner chose a mode that does not include the weekly pool): nothing is free, the paid path decides alone.
            if (!WeeklyMode)
            {
                memo[memoKey] = FreePracticeAvailability.None;
                return FreePracticeAvailability.None;
            }

            return await ComputeAvailabilityAsync(userId, skill, mode, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Free practice availability could not be read for {UserId}; treating the account as not covered.", userId);
            return FreePracticeAvailability.None;
        }
    }

    private async Task<FreePracticeAvailability> ComputeAvailabilityAsync(string userId, string skill, string mode, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

        var active = await LoadActiveAsync(db, ct);
        var availability = FreePracticeAvailability.None;
        if (active is not null)
        {
            var account = await LoadAccountAsync(db, userId, ct);
            var campaignId = active.Campaign.Id;

            // A blocked account is an ordinary one for the campaign: nothing is free, and its paid access is untouched.
            if (account is not null && InAudience(active.Wave, account.CreatedAt) && !await IsExcludedAsync(db, campaignId, userId, ct))
            {
                var window = await db.FreePracticeWindows.AsNoTracking()
                    .FirstOrDefaultAsync(w => w.CampaignId == campaignId && w.UserId == userId, ct);
                var policies = await LoadPoliciesAsync(db, campaignId, ct);
                var cohort = FreePracticeRules.CohortOf(active.Wave.ActivatedAt, account.CreatedAt);
                var zoneId = ZoneIdOf(account);
                var result = await ConsumeUnlessPaidTrainingAsync(
                    db, userId, window is null ? null : ToState(window), WindowPolicyFor(window, policies),
                    CurrentPolicy(active.Campaign, policies, cohort), clock.GetUtcNow(), skill, mode, FreePracticeZones.Find(zoneId), ct);
                var label = result.Policy?.Label;
                availability = result.Kind switch
                {
                    // Paid training with no window still open: the account is an ordinary one, nothing is free and nothing is promised.
                    FreePracticeConsumeKind.NotCovered => FreePracticeAvailability.None,
                    FreePracticeConsumeKind.Granted => new FreePracticeAvailability(true, true, null),
                    FreePracticeConsumeKind.Exhausted => new FreePracticeAvailability(true, false, result.ReturnAt, Period: label, TimeZoneId: zoneId),
                    FreePracticeConsumeKind.Insufficient => new FreePracticeAvailability(true, false, result.ReturnAt, Partial: true, Period: label, TimeZoneId: zoneId),
                    _ => new FreePracticeAvailability(true, false, null),
                };
            }
        }

        memo[AvailabilityKey(userId, skill, mode)] = availability;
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
            return await IsFundedAsync(db, key, ct) || (freeTrial is not null && await freeTrial.IsFundedAsync(key, ct));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Free practice funding could not be read for attempt {AttemptKey}; treating it as unfunded.", key);
            return false;
        }
    }

    /// <summary>A resume is recognised whichever campaign paid for the attempt, so ending or replacing a campaign never strands an attempt already started.</summary>
    private static async Task<bool> IsFundedAsync(LearnerDbContext db, string key, CancellationToken ct)
    {
        // The unique index is (campaign, attempt key): listing the few campaigns lets the lookup use it instead of scanning the ledger.
        var campaignIds = await db.FreePracticeCampaigns.AsNoTracking().Select(c => c.Id).ToListAsync(ct);
        return await db.FreePracticeUsages.AsNoTracking()
            .AnyAsync(u => campaignIds.Contains(u.CampaignId)
                && u.AttemptKey == key
                && u.FundingSource == FreePracticeFunding.Promo
                && u.Outcome == FreePracticeOutcomes.Committed, ct);
    }

    private sealed record AccountView(string Role, DateTimeOffset CreatedAt, string? TimeZone);

    /// <summary>The account's registration time and own time zone. Only a learner account is ever eligible; staff and anonymous visitors never are.</summary>
    private static async Task<AccountView?> LoadAccountAsync(LearnerDbContext db, string userId, CancellationToken ct)
    {
        var account = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new AccountView(u.Role, u.CreatedAt, u.Timezone))
            .FirstOrDefaultAsync(ct);
        return account is not null && string.Equals(account.Role, ApplicationUserRoles.Learner, StringComparison.Ordinal)
            ? account
            : null;
    }

    /// <summary>The learner's own IANA zone (the one the app shows their times in), UTC when none is stored.</summary>
    private static string ZoneIdOf(AccountView account) => LearnerTimeZone.Canonical(account.TimeZone) ?? LearnerTimeZone.DefaultZone;

    /// <summary>True when an administrator has blocked this account from the campaign (requirement 1 of 5 Dec 2026). The block changes nothing else about the account.</summary>
    private static Task<bool> IsExcludedAsync(LearnerDbContext db, string campaignId, string userId, CancellationToken ct)
        => db.FreePracticeExclusions.AsNoTracking().AnyAsync(e => e.CampaignId == campaignId && e.UserId == userId, ct);

    // ── Reservation ──────────────────────────────────────────────────────────────

    private static async Task<IDbContextTransaction?> BeginLockedAsync(LearnerDbContext db, string lockKey, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql()) return null;

        var transaction = await db.Database.BeginTransactionAsync(ct);
        // Serialises every reservation, release and campaign change for this key; released with the transaction.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0));", ct);
        return transaction;
    }

    public Task<FreePracticeGrant> TryReserveAsync(
        string userId, string skill, string mode, string attemptKey, CancellationToken ct)
        => TryReserveAsync(userId, skill, mode, attemptKey, null, ct);

    public async Task<FreePracticeGrant> TryReserveAsync(
        string userId, string skill, string mode, string attemptKey, string? contentId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(attemptKey)) return FreePracticeGrant.NotEligible;

        try
        {
            if (freeTrial is not null)
            {
                // An attempt the trial already holds resumes on it in any mode; in one-time mode the trial is the only free source.
                var key = Fit(attemptKey, 200);
                if (await freeTrial.IsFundedAsync(key, ct)) return new FreePracticeGrant(true, true, null);
                if (TrialMode)
                {
                    await using var scope = scopeFactory.CreateAsyncScope();
                    var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
                    // A weekly-campaign attempt already paid for keeps its funding (resume), but the weekly pool grants nothing new.
                    if (await IsFundedAsync(db, key, ct)) return new FreePracticeGrant(true, true, null);
                    var grant = GrantFromTrial(await freeTrial.ReserveAsync(userId, NormalizeSkill(skill), mode.Trim().ToLowerInvariant(), key, contentId, ct));
                    ForgetUser(userId);
                    return grant;
                }
            }

            if (!WeeklyMode)
            {
                // Master switch OFF: no new free attempt anywhere. An attempt a campaign already paid for still resumes on its own funding.
                await using var offScope = scopeFactory.CreateAsyncScope();
                var offDb = offScope.ServiceProvider.GetRequiredService<LearnerDbContext>();
                return await IsFundedAsync(offDb, Fit(attemptKey, 200), ct) ? new FreePracticeGrant(true, true, null) : FreePracticeGrant.NotEligible;
            }

            return await ReserveCoreAsync(userId, NormalizeSkill(skill), mode.Trim().ToLowerInvariant(), Fit(attemptKey, 200), ct);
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

        // Cheap read first: while no campaign is active a start pays for no transaction and no lock. A resume of an attempt a
        // campaign already paid for is still recognised.
        var active = await LoadActiveAsync(db, ct);
        if (active is null)
        {
            return await IsFundedAsync(db, key, ct) ? new FreePracticeGrant(true, true, null) : FreePracticeGrant.NotEligible;
        }

        await using var transaction = await BeginLockedAsync(db, $"free-practice:{userId}", ct);

        var campaignId = active.Campaign.Id;
        var existing = await db.FreePracticeUsages
            .FirstOrDefaultAsync(u => u.CampaignId == campaignId && u.AttemptKey == key, ct);

        // Priority 0, resume: an attempt already paid for by a campaign continues on it, whatever the switch says now.
        if (existing is { Outcome: FreePracticeOutcomes.Committed })
        {
            // Already recorded as paid or permanently free: it continues on that source and never spends a unit.
            return existing.FundingSource == FreePracticeFunding.Promo
                ? new FreePracticeGrant(true, true, null)
                : FreePracticeGrant.NotEligible;
        }

        if (existing is null && await IsFundedAsync(db, key, ct))
        {
            // Started under an earlier campaign: it keeps that campaign's funding and is never charged again.
            return new FreePracticeGrant(true, true, null);
        }

        var wave = active.Wave;
        var account = await LoadAccountAsync(db, userId, ct);
        if (account is null || !InAudience(wave, account.CreatedAt)) return FreePracticeGrant.NotEligible;

        // Blocked by an administrator: not covered for NEW usage, and the start continues on the paid path. The resume checks above run
        // first on purpose, so an attempt the campaign already paid for is never stranded by a block added afterwards.
        if (await IsExcludedAsync(db, campaignId, userId, ct)) return FreePracticeGrant.NotEligible;

        var now = clock.GetUtcNow();
        var window = await db.FreePracticeWindows
            .FirstOrDefaultAsync(w => w.CampaignId == campaignId && w.UserId == userId, ct);
        var policies = await LoadPoliciesAsync(db, campaignId, ct);
        var cohort = FreePracticeRules.CohortOf(wave.ActivatedAt, account.CreatedAt);
        var zoneId = ZoneIdOf(account);

        var result = await ConsumeUnlessPaidTrainingAsync(
            db, userId, window is null ? null : ToState(window), WindowPolicyFor(window, policies),
            CurrentPolicy(active.Campaign, policies, cohort), now, skill, mode, FreePracticeZones.Find(zoneId), ct);
        switch (result.Kind)
        {
            case FreePracticeConsumeKind.NotCovered:
                // Paid training and no window still open (5 Dec 2026): no new window, nothing spent, the start continues on the account's own paid access.
                return FreePracticeGrant.NotEligible;
            case FreePracticeConsumeKind.Exhausted:
                ForgetUser(userId);
                return new FreePracticeGrant(false, true, result.ReturnAt, Period: result.Policy?.Label, TimeZoneId: zoneId);
            case FreePracticeConsumeKind.Insufficient:
                // Nothing is spent: the last unit stays for a one-unit activity, and a Letter or Card is never split across wallets.
                ForgetUser(userId);
                return new FreePracticeGrant(false, true, result.ReturnAt, Partial: true, Period: result.Policy?.Label, TimeZoneId: zoneId);
            case FreePracticeConsumeKind.Unfundable:
                return new FreePracticeGrant(false, true, null);
        }

        var next = result.State!;
        if (window is null)
        {
            window = new FreePracticeWindow
            {
                Id = NewId("fpw"),
                CampaignId = campaignId,
                UserId = userId,
            };
            db.FreePracticeWindows.Add(window);
        }

        // The unit that uses the allowance up starts the cooldown at this exact moment; the rule decides, this only stores it.
        Apply(window, next);
        window.UpdatedAt = now;

        if (existing is null)
        {
            db.FreePracticeUsages.Add(new FreePracticeUsage
            {
                Id = NewId("fpu"),
                CampaignId = campaignId,
                WaveId = wave.Id,
                UserId = userId,
                AttemptKey = key,
                Skill = Fit(skill, 16),
                Mode = Fit(mode, 32),
                FundingSource = FreePracticeFunding.Promo,
                Outcome = FreePracticeOutcomes.Committed,
                Units = result.Units,
                PolicyVersion = next.PolicyVersion,
                CreatedAt = now,
            });
        }
        else
        {
            // The same attempt asked again after its units were given back (a failed create, then a retry).
            existing.Outcome = FreePracticeOutcomes.Committed;
            existing.OutcomeReason = null;
            existing.WaveId = wave.Id;
            existing.Units = result.Units;
            existing.PolicyVersion = next.PolicyVersion;
            existing.CreatedAt = now;
            existing.ReversedAt = null;
        }

        // One permanent enrolment per account (the activation cohort already holds every existing account of its audience).
        if (!await db.FreePracticeEnrolments.AnyAsync(e => e.CampaignId == campaignId && e.UserId == userId, ct))
        {
            db.FreePracticeEnrolments.Add(new FreePracticeEnrolment
            {
                Id = NewId("fpe"),
                CampaignId = campaignId,
                UserId = userId,
                FirstWaveId = wave.Id,
                EnrolledAt = now,
            });
        }

        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        ForgetUser(userId);
        return new FreePracticeGrant(true, true, null);
    }

    public async Task ReleaseAsync(string attemptKey, string reason, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(attemptKey)) return;
        var key = Fit(attemptKey, 200);

        try
        {
            // The trial's refund never throws (it logs), so the weekly campaign's own compensation always runs after it.
            if (freeTrial is not null) await freeTrial.RefundAsync(key, reason, ct);
            await ReleaseCoreAsync(key, reason, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Compensation runs inside a failure path: it must never replace the original error. Logged for the admin to reconcile.
            logger.LogError(ex, "Free practice units for attempt {AttemptKey} could not be given back ({Reason}).", key, reason);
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

            // Only while a campaign is active: while none is, this is one cheap read and nothing is written. Never in one-time trial mode.
            if (TrialMode) return;
            var active = await LoadActiveAsync(db, ct);
            if (active is null) return;

            var campaignId = active.Campaign.Id;
            var now = clock.GetUtcNow();
            var existing = await db.FreePracticeUsages
                .FirstOrDefaultAsync(u => u.CampaignId == campaignId && u.AttemptKey == key, ct);
            if (existing is null)
            {
                db.FreePracticeUsages.Add(new FreePracticeUsage
                {
                    Id = NewId("fpu"),
                    CampaignId = campaignId,
                    WaveId = active.Wave.Id,
                    UserId = userId,
                    AttemptKey = key,
                    Skill = Fit(NormalizeSkill(skill), 16),
                    Mode = Fit(mode.Trim().ToLowerInvariant(), 32),
                    FundingSource = fundingSource,
                    Outcome = FreePracticeOutcomes.Committed,
                    Units = 0,
                    PolicyVersion = active.Campaign.CurrentPolicyVersion,
                    CreatedAt = now,
                });
            }
            else if (existing.Outcome == FreePracticeOutcomes.Reversed)
            {
                // Promotional units that were given back, then paid for another way: the record follows the attempt.
                existing.FundingSource = fundingSource;
                existing.Outcome = FreePracticeOutcomes.Committed;
                existing.OutcomeReason = null;
                existing.ReversedAt = null;
                existing.WaveId = active.Wave.Id;
                existing.Units = 0;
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
            .Where(u => u.AttemptKey == key
                && u.FundingSource == FreePracticeFunding.Promo
                && u.Outcome == FreePracticeOutcomes.Committed)
            .OrderByDescending(u => u.CreatedAt)
            .Select(u => new { u.Id, u.UserId, u.CampaignId })
            .FirstOrDefaultAsync(ct);
        if (owner is null) return;

        await using var transaction = await BeginLockedAsync(db, $"free-practice:{owner.UserId}", ct);
        var usage = await db.FreePracticeUsages.FirstOrDefaultAsync(u => u.Id == owner.Id, ct);
        if (usage is null || usage.Outcome != FreePracticeOutcomes.Committed || usage.FundingSource != FreePracticeFunding.Promo) return;

        var now = clock.GetUtcNow();
        var window = await db.FreePracticeWindows
            .FirstOrDefaultAsync(w => w.CampaignId == owner.CampaignId && w.UserId == owner.UserId, ct);

        // Only units spent in the window that is still open are given back, and exactly the amount that was charged.
        if (window is not null)
        {
            var policies = await LoadPoliciesAsync(db, owner.CampaignId, ct);
            var before = ToState(window);
            var after = FreePracticeRules.GiveBack(before, WindowPolicyFor(window, policies)!, usage.CreatedAt, usage.Units);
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
        ForgetUser(owner.UserId);

        logger.LogInformation(
            "Free practice units ({Units}) for attempt {AttemptKey} given back: {Reason}.", usage.Units, key, reason);
    }

    private static void AddAudit(
        LearnerDbContext db, FreePracticeActor actor, string action, string resourceId, object details, DateTimeOffset now)
        => db.AuditEvents.Add(new AuditEvent
        {
            Id = $"aud-{Guid.NewGuid():N}",
            OccurredAt = now,
            ActorId = Fit(actor.Id, 64),
            ActorName = Fit(string.IsNullOrWhiteSpace(actor.Name) ? "Admin" : actor.Name, 128),
            Action = action,
            ResourceType = "FreePracticeCampaign",
            ResourceId = Fit(resourceId, 64),
            Details = JsonSerializer.Serialize(details, AuditJson),
        });
}

/// <summary>Stable attempt keys for starts that have no id of their own yet.</summary>
public static class FreePracticeKeys
{
    /// <summary>
    /// Reading creates a fresh attempt on every start request, so a double click would otherwise spend twice. A start of the same
    /// paper, mode and scope within the same 30 seconds shares one key. Longer apart, it is a genuinely new attempt.
    /// </summary>
    public static string Reading(string userId, string paperId, string mode, string? scopeJson, DateTimeOffset now)
    {
        var scope = string.IsNullOrWhiteSpace(scopeJson)
            ? "-"
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scopeJson)))[..12];
        return $"{ReadingPrefix(userId, paperId)}{mode}:{scope}:{now.ToUnixTimeSeconds() / 30}";
    }

    /// <summary>
    /// The part of a Reading key that names the account and the paper, so a later read can tell whether the campaign paid for an attempt on that
    /// paper at all (the key also carries the mode, the scope hash and a 30-second bucket, which a reader cannot rebuild).
    /// </summary>
    public static string ReadingPrefix(string userId, string paperId) => $"reading:{userId}:{paperId}:";
}

/// <summary>The one candidate-facing refusal of the campaign. Never mentions credits, counts or quota.</summary>
public static class FreePracticeLimit
{
    public const string ErrorCode = "free_practice_limit";

    /// <summary>The limit state's title. The web client recognises a refusal by it, so the two must stay identical.</summary>
    public const string Title = "Keep your momentum going";

    /// <summary>The refusal for an availability that is cooling down: its own window wording and the learner's own time zone (or the one-time trial's own refusal).</summary>
    public static ApiException Create(FreePracticeAvailability limit)
        => limit.TrialRefusal ?? Create(limit.CooldownUntil!.Value, DateTimeOffset.UtcNow, limit.Partial, limit.Period, limit.TimeZoneId);

    /// <summary>The refusal for a reservation that was not covered: its own window wording and the learner's own time zone (or the one-time trial's own refusal).</summary>
    public static ApiException Create(FreePracticeGrant limit)
        => limit.TrialRefusal ?? Create(limit.CooldownUntil!.Value, DateTimeOffset.UtcNow, limit.Partial, limit.Period, limit.TimeZoneId);

    /// <summary>
    /// <paramref name="partial"/>: free practice is not used up, but what is left does not cover this activity. It says so honestly
    /// (a shorter activity can still start) and still gives the true return time. <paramref name="period"/> (day, week, month or
    /// other) decides whether the sentence says "today", "this week" or "this month"; no period reads as a day, the original wording.
    /// The return time is stated on the learner's own clock (<paramref name="timeZoneId"/>, UTC when none) with its UTC offset,
    /// never as a bare UTC time. The web client still rebuilds it in the device's own zone from the timestamps below.
    /// </summary>
    public static ApiException Create(
        DateTimeOffset returnAt, DateTimeOffset now, bool partial = false, string? period = null, string? timeZoneId = null)
    {
        var local = TimeZoneInfo.ConvertTime(returnAt, FreePracticeZones.Find(timeZoneId));
        var when = $"Your free practice will be available again on {local.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)} at {local.ToString("HH:mm", CultureInfo.InvariantCulture)} ({FreePracticeZones.Label(local.Offset)}).";
        var message = partial
            ? $"{Title}. This activity needs more free practice than is left for {Left(period)}, but you can still start a shorter activity now. {when}"
            : $"{Title}. {Used(period)} {when}";
        return ApiException.PaymentRequired(
            ErrorCode,
            message,
            [
                new ApiFieldError("returnAt", "free_practice_return_at", returnAt.UtcDateTime.ToString("O")),
                new ApiFieldError("serverNow", "free_practice_server_now", now.UtcDateTime.ToString("O")),
                new ApiFieldError("partial", "free_practice_partial", partial ? "true" : "false"),
                new ApiFieldError("period", "free_practice_period", Normalise(period)),
                new ApiFieldError("timeZone", "free_practice_time_zone", FreePracticeZones.Find(timeZoneId).Id),
            ]);
    }

    private static string Normalise(string? period) => period switch
    {
        FreePracticePeriod.Week => FreePracticePeriod.Week,
        FreePracticePeriod.Month => FreePracticePeriod.Month,
        "other" => "other",
        _ => FreePracticePeriod.Day,
    };

    /// <summary>"You've used today's free practice allowance." / "...this week's..." / "...this month's...".</summary>
    internal static string Used(string? period) => Normalise(period) switch
    {
        FreePracticePeriod.Week => "You've used this week's free practice allowance.",
        FreePracticePeriod.Month => "You've used this month's free practice allowance.",
        "other" => "You've used your free practice allowance for now.",
        _ => "You've used today's free practice allowance.",
    };

    /// <summary>The time the partial message says is "left": today, this week, this month, or now for an unusual fixed length.</summary>
    internal static string Left(string? period) => Normalise(period) switch
    {
        FreePracticePeriod.Week => "this week",
        FreePracticePeriod.Month => "this month",
        "other" => "now",
        _ => "today",
    };

    /// <summary>
    /// The time left as "HH:MM:SS" under a day, and "N days HH:MM:SS" from a day up ("6 days 23:59:59", never "167:59:59"), rounded up to
    /// the second and never negative.
    /// </summary>
    internal static string Countdown(TimeSpan remaining)
    {
        var seconds = Math.Max(0, (long)Math.Ceiling(remaining.TotalSeconds));
        var days = seconds / 86_400;
        var rest = seconds % 86_400;
        var clockText = $"{rest / 3600:00}:{rest % 3600 / 60:00}:{rest % 60:00}";
        return days == 0 ? clockText : $"{days} {(days == 1 ? "day" : "days")} {clockText}";
    }
}

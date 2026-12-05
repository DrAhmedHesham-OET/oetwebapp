using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.FreePractice;

/// <summary>Analytics event names the learner client sends when the limit state is shown and its package button is pressed.</summary>
public static class FreePracticeEvents
{
    public const string CtaImpression = "free_practice_cta_impression";
    public const string CtaClick = "free_practice_cta_click";
}

// Read-only reporting for the campaign manager (owner brief of 11 Nov 2026, sections 04 and 05 and addendum A3): diagnostics,
// commercial measurements, the per-account support audit, the ledger reconciliation, the sanitised CSV export and the live
// audits of the self-check. Nothing here writes, and nothing here is shown to a candidate.
public sealed partial class FreePracticeService
{
    private const string CampaignAuditResource = "FreePracticeCampaign";

    // ── Detail ───────────────────────────────────────────────────────────────────

    private async Task<FreePracticeCampaignDetail> BuildDetailAsync(LearnerDbContext db, string campaignId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var campaign = await RequireCampaignAsync(db, campaignId, track: false, ct);
        var versions = await db.FreePracticePolicyVersions.AsNoTracking()
            .Where(p => p.CampaignId == campaignId)
            .OrderBy(p => p.VersionNumber)
            .ToListAsync(ct);
        var enrolled = await db.FreePracticeEnrolments.AsNoTracking().CountAsync(e => e.CampaignId == campaignId, ct);
        var windows = await db.FreePracticeWindows.AsNoTracking()
            .Where(w => w.CampaignId == campaignId)
            .Select(w => new WindowRow(w.Id, w.UserId, w.PolicyVersion, w.WindowStartedAt, w.UsedCount, w.CooldownUntil))
            .ToListAsync(ct);

        var versionMap = versions.ToDictionary(v => v.VersionNumber);
        var policyViews = versions
            .Select(v => new FreePracticePolicyView(
                v.VersionNumber, v.Allowance, v.WindowHours, v.Period, v.Cohort, v.RetiredAt is not null, ToRateCard(v),
                v.EffectiveFrom, v.CreatedBy, v.CreatedByName,
                v.CreatedAt, v.Source, v.Reason, v.PreviousVersion,
                SlotCurrent(campaign, versions, v.Cohort)?.VersionNumber == v.VersionNumber,
                windows.Count(w => w.PolicyVersion == v.VersionNumber && WindowEnd(w, versionMap) > now)))
            .OrderByDescending(v => v.Version)
            .ToList();

        var waves = await db.FreePracticeActivationWaves.AsNoTracking()
            .Where(w => w.CampaignId == campaignId)
            .OrderBy(w => w.SequenceNumber)
            .ToListAsync(ct);
        var perWave = await db.FreePracticeUsages.AsNoTracking()
            .Where(u => u.CampaignId == campaignId && u.FundingSource == FreePracticeFunding.Promo && u.Outcome == FreePracticeOutcomes.Committed)
            .GroupBy(u => u.WaveId)
            .Select(g => new { WaveId = g.Key, Attempts = g.Count(), Users = g.Select(x => x.UserId).Distinct().Count() })
            .ToListAsync(ct);
        var waveViews = waves
            .Select(w =>
            {
                var counts = perWave.FirstOrDefault(x => x.WaveId == w.Id);
                return new FreePracticeWaveView(
                    w.Id, w.SequenceNumber, w.AudienceMode, w.ActivatedAt, w.DeactivatedAt, w.ActivatedBy, w.DeactivatedBy,
                    w.CohortEnrolled, counts?.Attempts ?? 0, counts?.Users ?? 0);
            })
            .ToList();

        var waveIds = waves.Select(w => w.Id).ToList();
        var audit = (await db.AuditEvents.AsNoTracking()
                .Where(a => a.ResourceType == CampaignAuditResource && (a.ResourceId == campaignId || waveIds.Contains(a.ResourceId!)))
                .OrderByDescending(a => a.OccurredAt)
                .Take(60)
                .ToListAsync(ct))
            .Select(a => new FreePracticeAuditEntry(
                a.OccurredAt, a.ActorName, a.Action, a.Details is { Length: > 700 } d ? d[..700] + "..." : a.Details))
            .ToList();

        return new FreePracticeCampaignDetail(
            ToSummary(campaign, versionMap, enrolled),
            policyViews,
            waveViews,
            await BuildDiagnosticsAsync(db, campaignId, windows, versionMap, enrolled, now, ct),
            await BuildCommercialAsync(db, campaign, ct),
            audit,
            BuildCohortRule(campaign, waves),
            await LoadExclusionsAsync(db, campaignId, ct),
            now);
    }

    /// <summary>
    /// The one rule that puts a learner in a cohort, shown to the administrator (requirement 3 of 5 Dec 2026): the campaign's activation
    /// timestamp splits accounts into Existing (created before it) and New (created at or after it). Before activation the cut-off is the
    /// scheduled start when there is one, and is only fixed at the moment of activation.
    /// </summary>
    private static FreePracticeCohortRule BuildCohortRule(FreePracticeCampaign campaign, IReadOnlyList<FreePracticeActivationWave> waves)
    {
        var wave = campaign.CurrentActivationId is null
            ? waves.OrderByDescending(w => w.SequenceNumber).FirstOrDefault()
            : waves.FirstOrDefault(w => w.Id == campaign.CurrentActivationId);
        var fixedAt = wave is not null;
        DateTimeOffset? cutOff = wave?.ActivatedAt ?? campaign.ScheduledStartAt;

        var rule = "Each learner belongs to exactly one cohort of this campaign, decided by when their account was created. ";
        rule += cutOff is { } at
            ? $"Created before {at.UtcDateTime:d MMM yyyy HH:mm} UTC ({(fixedAt ? "the moment this campaign was activated" : "the scheduled start")}): Existing learners. Created at or after it: New registrations."
            : "Created before the moment the campaign is activated: Existing learners. Created at or after it: New registrations. The exact time is fixed when the campaign is activated.";
        return new FreePracticeCohortRule(cutOff, fixedAt, rule, FreePracticeRules.CohortsOf(campaign.AudienceChoice));
    }

    private sealed record WindowRow(string Id, string UserId, int PolicyVersion, DateTimeOffset StartedAt, int Used, DateTimeOffset? CooldownUntil);

    /// <summary>
    /// When a window ends: the cooldown if the allowance was used up, otherwise the end of its window (one day, week or month after its first
    /// debit, or one fixed length for the earlier rule). Totals across learners count a day, week or month on a UTC calendar; the learner's own
    /// clock decides their real return time (see <see cref="FreePracticePolicy.EndOf"/>).
    /// </summary>
    private static DateTimeOffset WindowEnd(WindowRow w, IReadOnlyDictionary<int, FreePracticePolicyVersion> versions)
        => w.CooldownUntil
           ?? (versions.TryGetValue(w.PolicyVersion, out var v)
               ? FreePracticeRules.WindowEnd(w.StartedAt, v.Period, TimeSpan.FromHours(v.WindowHours), null)
               : w.StartedAt.AddHours(24));

    private static async Task<FreePracticeDiagnostics> BuildDiagnosticsAsync(
        LearnerDbContext db, string campaignId, IReadOnlyList<WindowRow> windows,
        IReadOnlyDictionary<int, FreePracticePolicyVersion> versions, int enrolled, DateTimeOffset now, CancellationToken ct)
    {
        var promo = db.FreePracticeUsages.AsNoTracking()
            .Where(u => u.CampaignId == campaignId && u.FundingSource == FreePracticeFunding.Promo && u.Outcome == FreePracticeOutcomes.Committed);

        var bySkill = (await promo
                .GroupBy(u => u.Skill)
                .Select(g => new { Skill = g.Key, Attempts = g.Count(), Units = g.Sum(x => x.Units) })
                .ToListAsync(ct))
            .Select(x => new FreePracticeSkillUnits(x.Skill, x.Attempts, x.Units))
            .OrderBy(x => x.Skill, StringComparer.Ordinal)
            .ToList();

        var byFunding = (await db.FreePracticeUsages.AsNoTracking()
                .Where(u => u.CampaignId == campaignId && u.Outcome == FreePracticeOutcomes.Committed)
                .GroupBy(u => u.FundingSource)
                .Select(g => new { Source = g.Key, Attempts = g.Count(), Units = g.Sum(x => x.Units) })
                .ToListAsync(ct))
            .Select(x => new FreePracticeFundingUnits(x.Source, x.Attempts, x.Source == FreePracticeFunding.Promo ? x.Units : 0))
            .OrderBy(x => x.Source, StringComparer.Ordinal)
            .ToList();

        var since = now.AddDays(-31);
        var recent = await promo.Where(u => u.CreatedAt >= since)
            .Select(u => new { u.CreatedAt, u.Skill, u.Units })
            .ToListAsync(ct);
        var byDay = recent
            .GroupBy(r => r.CreatedAt.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new FreePracticeDayUnits(
                g.Key,
                g.Where(x => x.Skill == FreePracticeSkills.Listening).Sum(x => x.Units),
                g.Where(x => x.Skill == FreePracticeSkills.Reading).Sum(x => x.Units),
                g.Where(x => x.Skill == FreePracticeSkills.Writing).Sum(x => x.Units),
                g.Where(x => x.Skill == FreePracticeSkills.Speaking).Sum(x => x.Units),
                g.Count()))
            .ToList();

        var uniqueUsers = await promo.Select(u => u.UserId).Distinct().CountAsync(ct);
        var reversed = await db.FreePracticeUsages.AsNoTracking().CountAsync(u => u.CampaignId == campaignId && u.Reversals > 0, ct);
        var released = await db.FreePracticeUsages.AsNoTracking()
            .Where(u => u.CampaignId == campaignId && u.FundingSource == FreePracticeFunding.Promo && u.Reversals > 0)
            .SumAsync(u => u.Units * u.Reversals, ct);

        var cooling = windows.Where(w => w.CooldownUntil is { } c && c > now).ToList();
        var open = windows.Count(w => WindowEnd(w, versions) > now);

        var last24 = await promo
            .Where(u => (u.Skill == FreePracticeSkills.Writing || u.Skill == FreePracticeSkills.Speaking) && u.CreatedAt >= now.AddHours(-24))
            .SumAsync(u => u.Units, ct);
        var threshold = Tunables.FreePracticeAlertWritingSpeakingUnits.Value;

        return new FreePracticeDiagnostics(
            uniqueUsers, enrolled, reversed, released, cooling.Count,
            cooling.Count == 0 ? null : cooling.Min(w => w.CooldownUntil),
            cooling.Count == 0 ? null : cooling.Max(w => w.CooldownUntil),
            open, bySkill, byFunding, byDay, last24, threshold, threshold > 0 && last24 >= threshold);
    }

    /// <summary>
    /// Package-button impressions and clicks (client events), then, for the accounts that saw the limit state, the checkout starts and
    /// purchases after they first saw it, and an estimate of the AI cost of the accounts that used the campaign. Aggregated only.
    /// A failure here never stops the page: the figures read zero and it is logged.
    /// </summary>
    private async Task<FreePracticeCommercial> BuildCommercialAsync(LearnerDbContext db, FreePracticeCampaign campaign, CancellationToken ct)
    {
        var empty = new FreePracticeCommercial(0, 0, 0, 0, 0, 0, 0, [], 0m, 0m);
        try
        {
            var since = campaign.ActivatedAt ?? campaign.CreatedAt;
            var events = await db.AnalyticsEvents.AsNoTracking()
                .Where(e => (e.EventName == FreePracticeEvents.CtaImpression || e.EventName == FreePracticeEvents.CtaClick) && e.OccurredAt >= since)
                .Select(e => new { e.UserId, e.EventName, e.OccurredAt })
                .Take(50_000)
                .ToListAsync(ct);
            var impressions = events.Where(e => e.EventName == FreePracticeEvents.CtaImpression).ToList();
            var clicks = events.Where(e => e.EventName == FreePracticeEvents.CtaClick).ToList();

            var firstSeen = impressions
                .GroupBy(e => e.UserId)
                .ToDictionary(g => g.Key, g => g.Min(x => x.OccurredAt));
            var repeat = impressions
                .GroupBy(e => e.UserId)
                .Count(g => g.Select(x => x.OccurredAt.UtcDateTime.Date).Distinct().Count() >= 2);

            var checkoutStarts = 0;
            var purchasers = 0;
            var revenue = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            if (firstSeen.Count > 0)
            {
                var ids = firstSeen.Keys.ToList();
                var transactions = await db.PaymentTransactions.AsNoTracking()
                    .Where(t => ids.Contains(t.LearnerUserId) && t.CreatedAt >= since && t.TransactionType != "refund")
                    .Select(t => new { t.LearnerUserId, t.Status, t.Amount, t.Currency, t.CreatedAt })
                    .ToListAsync(ct);
                var after = transactions.Where(t => firstSeen.TryGetValue(t.LearnerUserId, out var seen) && t.CreatedAt >= seen).ToList();
                checkoutStarts = after.Select(t => t.LearnerUserId).Distinct().Count();
                var completed = after.Where(t => t.Status == "completed").ToList();
                purchasers = completed.Select(t => t.LearnerUserId).Distinct().Count();
                foreach (var t in completed)
                {
                    revenue[t.Currency] = revenue.GetValueOrDefault(t.Currency) + t.Amount;
                }
            }

            var promoUsers = await db.FreePracticeUsages.AsNoTracking()
                .Where(u => u.CampaignId == campaign.Id && u.FundingSource == FreePracticeFunding.Promo && u.Outcome == FreePracticeOutcomes.Committed)
                .Select(u => u.UserId)
                .Distinct()
                .Take(20_000)
                .ToListAsync(ct);
            decimal aiCost = 0m, aiCostWs = 0m;
            if (promoUsers.Count > 0)
            {
                var usage = db.AiUsageRecords.AsNoTracking()
                    .Where(r => r.UserId != null && promoUsers.Contains(r.UserId) && r.CreatedAt >= since);
                aiCost = await usage.SumAsync(r => r.CostEstimateUsd, ct);
                aiCostWs = await usage
                    .Where(r => r.FeatureCode.Contains("writing") || r.FeatureCode.Contains("speaking"))
                    .SumAsync(r => r.CostEstimateUsd, ct);
            }

            return new FreePracticeCommercial(
                impressions.Count, firstSeen.Count, repeat, clicks.Count, clicks.Select(c => c.UserId).Distinct().Count(),
                checkoutStarts, purchasers,
                revenue.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => new FreePracticeRevenue(r.Key, r.Value)).ToList(),
                aiCost, aiCostWs);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Free practice commercial figures could not be read for campaign {CampaignId}.", campaign.Id);
            return empty;
        }
    }

    // ── Per-account support audit ────────────────────────────────────────────────

    public async Task<FreePracticeAccountAudit> GetAccountAuditAsync(string userIdOrEmail, CancellationToken ct)
    {
        var query = (userIdOrEmail ?? string.Empty).Trim();
        if (query.Length < 3)
        {
            throw Invalid("free_practice_account_query_invalid", "Enter the learner's account id or email address.", "query");
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

        var lowered = query.ToLowerInvariant();
        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == query || u.Email.ToLower() == lowered)
            .Select(u => new { u.Id, u.Email, u.Role, u.CreatedAt, u.Timezone })
            .FirstOrDefaultAsync(ct)
            ?? throw ApiException.NotFound("free_practice_account_not_found", "No account matches that id or email address.");

        var isLearner = string.Equals(user.Role, ApplicationUserRoles.Learner, StringComparison.Ordinal);
        var zone = FreePracticeZones.Find(LearnerTimeZone.Canonical(user.Timezone));
        var now = clock.GetUtcNow();
        var campaigns = await db.FreePracticeCampaigns.AsNoTracking().OrderByDescending(c => c.CreatedAt).ToListAsync(ct);
        var result = new List<FreePracticeAuditCampaign>();
        var paid = isLearner
            ? await FreePracticePaidTraining.LoadAsync(db, now, [user.Id], ct)
            : Array.Empty<FreePracticePaidTraining.Holding>();

        foreach (var campaign in campaigns)
        {
            var policies = await LoadPoliciesAsync(db, campaign.Id, ct);
            var wave = campaign.CurrentActivationId is null
                ? await db.FreePracticeActivationWaves.AsNoTracking()
                    .Where(w => w.CampaignId == campaign.Id)
                    .OrderByDescending(w => w.SequenceNumber)
                    .FirstOrDefaultAsync(ct)
                : await db.FreePracticeActivationWaves.AsNoTracking().FirstOrDefaultAsync(w => w.Id == campaign.CurrentActivationId, ct);
            var excluded = isLearner && await IsExcludedAsync(db, campaign.Id, user.Id, ct);
            var coverable = isLearner && wave is not null && InAudience(wave, user.CreatedAt) && !excluded;
            var cohort = isLearner && wave is not null ? FreePracticeRules.CohortOf(wave.ActivatedAt, user.CreatedAt) : null;
            var enrolled = await db.FreePracticeEnrolments.AsNoTracking().AnyAsync(e => e.CampaignId == campaign.Id && e.UserId == user.Id, ct);
            var window = await db.FreePracticeWindows.AsNoTracking()
                .FirstOrDefaultAsync(w => w.CampaignId == campaign.Id && w.UserId == user.Id, ct);
            var ledger = (await db.FreePracticeUsages.AsNoTracking()
                    .Where(u => u.CampaignId == campaign.Id && u.UserId == user.Id)
                    .OrderByDescending(u => u.CreatedAt)
                    .Take(100)
                    .ToListAsync(ct))
                .Select(u => new FreePracticeAuditUsage(
                    u.CreatedAt, u.Skill, u.Mode, u.FundingSource, u.Units, u.Outcome, u.OutcomeReason, u.PolicyVersion, u.AttemptKey))
                .ToList();

            if (!coverable && !enrolled && !excluded && window is null && ledger.Count == 0) continue;

            // Paid training (5 Dec 2026): not covered unless a window opened earlier is still running.
            var paidStandsDown = coverable && paid.Count > 0
                && !(window is not null && FreePracticeRules.WindowIsOpen(ToState(window), WindowPolicyFor(window, policies), now, zone));
            var eligible = coverable && !paidStandsDown;

            int? used = null, allowance = null, remaining = null, version = null;
            string? windowPeriod = null;
            DateTimeOffset? started = null, cooldown = null, next = null;
            if (window is not null)
            {
                var windowPolicy = WindowPolicyFor(window, policies)!;
                started = window.WindowStartedAt;
                used = window.UsedCount;
                allowance = windowPolicy.Allowance;
                version = window.PolicyVersion;
                windowPeriod = windowPolicy.Period;
                var end = windowPolicy.EndOf(window.WindowStartedAt, zone);
                var left = Math.Max(0, windowPolicy.Allowance - window.UsedCount);
                remaining = window.CooldownUntil is { } c && c > now ? 0 : now >= end ? windowPolicy.Allowance : left;
                cooldown = window.CooldownUntil is { } cu && cu > now ? cu : null;
                next = cooldown ?? (left == 0 && end > now ? end : null);
            }

            result.Add(new FreePracticeAuditCampaign(
                campaign.Id, campaign.Name, EffectiveState(campaign), eligible, enrolled, excluded, paidStandsDown, cohort, windowPeriod,
                used, allowance, remaining, version, started, cooldown, next, ledger));
        }

        return new FreePracticeAccountAudit(user.Id, user.Email, user.CreatedAt, isLearner, paid.Select(h => h.Reason).ToList(), result);
    }

    // ── Ledger reconciliation ────────────────────────────────────────────────────

    public async Task<FreePracticeLedgerReport> GetLedgerReportAsync(string campaignId, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        await RequireCampaignAsync(db, campaignId, track: false, ct);

        var rows = (await db.FreePracticeUsages.AsNoTracking()
                .Where(u => u.CampaignId == campaignId && u.FundingSource == FreePracticeFunding.Promo && u.Outcome == FreePracticeOutcomes.Committed)
                .GroupBy(u => new { u.Skill, u.PolicyVersion })
                .Select(g => new { g.Key.Skill, g.Key.PolicyVersion, Attempts = g.Count(), Units = g.Sum(x => x.Units) })
                .ToListAsync(ct))
            .Select(x => new FreePracticeLedgerRow(x.Skill, x.PolicyVersion, x.Attempts, x.Units))
            .OrderBy(x => x.PolicyVersion).ThenBy(x => x.Skill, StringComparer.Ordinal)
            .ToList();

        var (checkedCount, mismatches) = await ReconcileWindowsAsync(db, campaignId, int.MaxValue, ct);
        return new FreePracticeLedgerReport(rows, checkedCount, mismatches.Count, mismatches.Take(50).ToList());
    }

    /// <summary>Every window still open must hold exactly as many units as its committed promotional ledger rows since it started.</summary>
    private async Task<(int Checked, List<FreePracticeReconcileMismatch> Mismatches)> ReconcileWindowsAsync(
        LearnerDbContext db, string campaignId, int take, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var versions = await db.FreePracticePolicyVersions.AsNoTracking().Where(p => p.CampaignId == campaignId).ToDictionaryAsync(p => p.VersionNumber, ct);
        var windows = (await db.FreePracticeWindows.AsNoTracking()
                .Where(w => w.CampaignId == campaignId)
                .Select(w => new WindowRow(w.Id, w.UserId, w.PolicyVersion, w.WindowStartedAt, w.UsedCount, w.CooldownUntil))
                .ToListAsync(ct))
            .Where(w => WindowEnd(w, versions) > now)
            .Take(take)
            .ToList();
        if (windows.Count == 0) return (0, []);

        var userIds = windows.Select(w => w.UserId).ToList();
        var earliest = windows.Min(w => w.StartedAt);
        var ledger = await db.FreePracticeUsages.AsNoTracking()
            .Where(u => u.CampaignId == campaignId && userIds.Contains(u.UserId) && u.CreatedAt >= earliest
                && u.FundingSource == FreePracticeFunding.Promo && u.Outcome == FreePracticeOutcomes.Committed)
            .Select(u => new { u.UserId, u.CreatedAt, u.Units })
            .ToListAsync(ct);
        var byUser = ledger.ToLookup(l => l.UserId);

        var mismatches = new List<FreePracticeReconcileMismatch>();
        foreach (var w in windows)
        {
            var units = byUser[w.UserId].Where(l => l.CreatedAt >= w.StartedAt).Sum(l => l.Units);
            if (units != w.Used) mismatches.Add(new FreePracticeReconcileMismatch(w.Id, w.PolicyVersion, w.Used, units));
        }
        return (windows.Count, mismatches);
    }

    // ── Export ───────────────────────────────────────────────────────────────────

    public async Task<string> ExportCsvAsync(string campaignId, CancellationToken ct)
    {
        var detail = await GetCampaignAsync(campaignId, ct);
        var c = detail.Campaign;
        var d = detail.Diagnostics;
        var m = detail.Commercial;
        var inv = CultureInfo.InvariantCulture;
        var paidTraining = await GetPaidTrainingAsync(null, 0, 1, ct);

        var sb = new StringBuilder();
        sb.AppendLine("section,metric,value");
        void Row(string section, string metric, object? value)
            => sb.AppendLine($"{Csv(section)},{Csv(metric)},{Csv(Convert.ToString(value, inv))}");

        Row("campaign", "name", c.Name);
        Row("campaign", "state", c.State);
        Row("campaign", "audience", c.AudienceChoice);
        Row("campaign", "activated_at_utc", c.ActivatedAt?.UtcDateTime.ToString("O", inv));
        Row("campaign", "allowance_units", c.Allowance);
        Row("campaign", "window_period", c.Period);
        Row("campaign", "window_hours", c.WindowHours);
        Row("campaign", "cohort_policies", c.CohortPolicies);
        Row("campaign", "blocked_accounts", detail.Exclusions.Count);
        Row("campaign", "paid_training_accounts", paidTraining.TotalLearners);
        Row("campaign", "policy_version", c.CurrentPolicyVersion);
        Row("campaign", "enrolled_accounts", c.Enrolled);
        Row("usage", "unique_users", d.UniqueUsers);
        Row("usage", "attempts_given_back", d.ReversedAttempts);
        Row("usage", "units_released", d.ReleasedUnits);
        Row("usage", "active_cooldowns", d.ActiveCooldowns);
        Row("usage", "open_windows", d.OpenWindows);
        Row("commercial", "limit_state_impressions", m.Impressions);
        Row("commercial", "limit_state_users", m.ImpressionUsers);
        Row("commercial", "repeat_users_two_or_more_days", m.RepeatUsers);
        Row("commercial", "package_button_clicks", m.Clicks);
        Row("commercial", "package_button_users", m.ClickUsers);
        Row("commercial", "users_with_checkout_after_limit", m.CheckoutStarts);
        Row("commercial", "users_who_purchased_after_limit", m.Purchasers);
        foreach (var r in m.Revenue) Row("commercial", $"revenue_{r.Currency.ToLowerInvariant()}", r.Amount.ToString("0.00", inv));
        Row("commercial", "ai_cost_estimate_usd_all_features", m.AiCostUsd.ToString("0.0000", inv));
        Row("commercial", "ai_cost_estimate_usd_writing_speaking", m.AiCostWritingSpeakingUsd.ToString("0.0000", inv));

        sb.AppendLine();
        sb.AppendLine("skill,attempts,units");
        foreach (var s in d.BySkill) sb.AppendLine($"{Csv(s.Skill)},{s.Attempts},{s.Units}");

        sb.AppendLine();
        sb.AppendLine("funding_source,attempts,units");
        foreach (var f in d.ByFunding) sb.AppendLine($"{Csv(f.Source)},{f.Attempts},{f.Units}");

        sb.AppendLine();
        sb.AppendLine("day_utc,listening_units,reading_units,writing_units,speaking_units,attempts");
        foreach (var day in d.ByDay) sb.AppendLine($"{day.Day},{day.Listening},{day.Reading},{day.Writing},{day.Speaking},{day.Attempts}");
        return sb.ToString();
    }

    /// <summary>One CSV cell. A leading =, +, - or @ is neutralised so a spreadsheet never runs an admin-typed name as a formula.</summary>
    private static string Csv(string? value)
    {
        var text = value ?? string.Empty;
        if (text.Length > 0 && text[0] is '=' or '+' or '-' or '@') text = "'" + text;
        return text.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
    }

    // ── Self-check ───────────────────────────────────────────────────────────────

    public async Task<FreePracticeSelfCheckReport> RunSelfCheckAsync(CancellationToken ct)
    {
        var rows = new List<FreePracticeCheckRow>(FreePracticeSelfCheck.RunRules());

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var now = clock.GetUtcNow();

        var campaigns = await db.FreePracticeCampaigns.AsNoTracking().ToListAsync(ct);
        var waves = await db.FreePracticeActivationWaves.AsNoTracking().ToListAsync(ct);
        var versions = await db.FreePracticePolicyVersions.AsNoTracking().ToListAsync(ct);

        // D01 - at most one campaign is active; an active or paused one owns exactly one open wave; an ended or draft one owns none.
        var activeCount = campaigns.Count(IsEffectivelyActive);
        var waveProblems = campaigns.Count(c =>
        {
            var open = waves.Where(w => w.CampaignId == c.Id && w.DeactivatedAt is null).ToList();
            return EffectiveState(c) switch
            {
                FreePracticeStates.Active or FreePracticeStates.Paused => !(open.Count == 1 && open[0].Id == c.CurrentActivationId),
                _ => open.Count != 0,
            };
        });
        rows.Add(new FreePracticeCheckRow("D01", "Live: at most one campaign is active, and every campaign's open wave matches its state",
            activeCount <= 1 && waveProblems == 0, $"{campaigns.Count} campaign(s), {activeCount} active, {waveProblems} with a wave that does not match."));

        var sequenceProblems = campaigns.Count(c =>
            !waves.Where(w => w.CampaignId == c.Id).Select(w => w.SequenceNumber).OrderBy(n => n).SequenceEqual(
                Enumerable.Range(1, waves.Count(w => w.CampaignId == c.Id))));
        rows.Add(new FreePracticeCheckRow("D02", "Live: every campaign's waves are numbered 1..n",
            sequenceProblems == 0, $"{waves.Count} wave(s) on record, {sequenceProblems} campaign(s) out of order."));

        var windows = await db.FreePracticeWindows.AsNoTracking()
            .Select(w => new { w.CampaignId, w.PolicyVersion, w.UsedCount })
            .ToListAsync(ct);
        var overAllowance = windows.Count(w =>
        {
            var allowance = versions.FirstOrDefault(v => v.CampaignId == w.CampaignId && v.VersionNumber == w.PolicyVersion)?.Allowance;
            return w.UsedCount < 0 || (allowance is { } a && w.UsedCount > a);
        });
        rows.Add(new FreePracticeCheckRow("D03", "Live: no window holds more units than its own policy version allows",
            overAllowance == 0, $"{windows.Count} window(s) checked, {overAllowance} over their allowance."));

        var reconcile = new List<FreePracticeReconcileMismatch>();
        var reconciled = 0;
        foreach (var c in campaigns)
        {
            var (n, bad) = await ReconcileWindowsAsync(db, c.Id, 500, ct);
            reconciled += n;
            reconcile.AddRange(bad);
        }
        rows.Add(new FreePracticeCheckRow("D04", "Live: every open window holds exactly the units of its ledger rows (weighted units, not attempt rows)",
            reconcile.Count == 0, $"{reconciled} open window(s) checked, {reconcile.Count} mismatched."));

        var withoutEnrolment = await db.FreePracticeUsages.AsNoTracking()
            .CountAsync(u => u.FundingSource == FreePracticeFunding.Promo
                && !db.FreePracticeEnrolments.Any(e => e.CampaignId == u.CampaignId && e.UserId == u.UserId), ct);
        rows.Add(new FreePracticeCheckRow("D05", "Live: every account with a promotional attempt has its one enrolment record",
            withoutEnrolment == 0, $"{withoutEnrolment} attempt(s) without an enrolment."));

        var orphanEnrolments = await db.FreePracticeEnrolments.AsNoTracking()
            .CountAsync(e => !db.FreePracticeActivationWaves.Any(w => w.Id == e.FirstWaveId), ct);
        rows.Add(new FreePracticeCheckRow("D06", "Live: every enrolment points at a recorded wave",
            orphanEnrolments == 0, $"{orphanEnrolments} enrolment(s) without a wave."));

        var missingVersions = windows.Count(w => !versions.Any(v => v.CampaignId == w.CampaignId && v.VersionNumber == w.PolicyVersion))
            + campaigns.Count(c => c.CurrentPolicyVersion != 0 && !versions.Any(v => v.CampaignId == c.Id && v.VersionNumber == c.CurrentPolicyVersion));
        rows.Add(new FreePracticeCheckRow("D07", "Live: every window and every campaign points at a recorded policy version",
            missingVersions == 0, $"{missingVersions} dangling policy reference(s)."));

        var badLedger = await db.FreePracticeUsages.AsNoTracking()
            .CountAsync(u => u.FundingSource == FreePracticeFunding.Promo && u.Outcome == FreePracticeOutcomes.Committed && u.Units < 1, ct);
        rows.Add(new FreePracticeCheckRow("D08", "Live: every committed promotional attempt records the units it was charged",
            badLedger == 0, $"{badLedger} committed attempt(s) with no units."));

        // D09 - a cohort's own policy only exists for a cohort its campaign's audience reaches (otherwise it could never apply).
        var strandedPolicies = campaigns.Sum(c => CohortPoliciesInForce(versions.Where(v => v.CampaignId == c.Id))
            .Count(v => !FreePracticeRules.CohortsOf(c.AudienceChoice).Contains(v.Cohort)));
        rows.Add(new FreePracticeCheckRow("D09", "Live: every cohort policy in force belongs to a cohort its campaign's audience reaches",
            strandedPolicies == 0, $"{versions.Count(v => v.Cohort != FreePracticeCohort.Both && v.RetiredAt is null)} cohort policy version(s) in force, {strandedPolicies} stranded."));

        // D10 - every policy row has a known cohort and period, and every campaign's default (the pointer) is a BOTH row.
        var badPolicyRows = versions.Count(v => !FreePracticeCohort.IsValid(v.Cohort)
                || (v.Period != FreePracticePeriod.Hours && !FreePracticePeriod.IsAdminChoice(v.Period)))
            + campaigns.Count(c => versions.FirstOrDefault(v => v.CampaignId == c.Id && v.VersionNumber == c.CurrentPolicyVersion) is { } d
                && d.Cohort != FreePracticeCohort.Both);
        rows.Add(new FreePracticeCheckRow("D10", "Live: every policy row has a known cohort and period, and every campaign default is an all-learners row",
            badPolicyRows == 0, $"{versions.Count} policy version(s) checked, {badPolicyRows} problem(s)."));

        // D11 - every block points at a recorded campaign and an existing learner account.
        var orphanBlocks = await db.FreePracticeExclusions.AsNoTracking()
            .CountAsync(e => !db.FreePracticeCampaigns.Any(c => c.Id == e.CampaignId) || !db.Users.Any(u => u.Id == e.UserId), ct);
        var blocks = await db.FreePracticeExclusions.AsNoTracking().CountAsync(ct);
        rows.Add(new FreePracticeCheckRow("D11", "Live: every blocked account points at a recorded campaign and an existing account",
            orphanBlocks == 0, $"{blocks} block(s) on record, {orphanBlocks} pointing at something that no longer exists."));

        // D12 - the paid-training rule can read every live course package (a subscription whose plan is gone would grant no access and could not be judged).
        var paidScan = await FreePracticePaidTraining.ScanAsync(db, now, null, ct);
        var paidLearners = paidScan.Holdings.Select(h => h.UserId).Distinct(StringComparer.Ordinal).Count();
        rows.Add(new FreePracticeCheckRow("D12", "Live: every live course package resolves to a plan the paid-training rule can judge",
            paidScan.UnresolvedPlans == 0,
            $"{paidLearners} account(s) hold a live paid package ({paidScan.Holdings.Count(h => h.Kind == FreePracticePaidTraining.KindCourse)} course, {paidScan.Holdings.Count(h => h.Kind == FreePracticePaidTraining.KindAddOn)} add-on) and are not covered; {paidScan.UnresolvedPlans} live subscription(s) point at a plan that no longer exists."));

        var passed = rows.Count(r => r.Passed);
        return new FreePracticeSelfCheckReport(now, passed, rows.Count - passed, rows);
    }
}

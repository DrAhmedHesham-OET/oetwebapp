using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.FreePractice;

public sealed record FreeTrialPolicyPreviewRequest(FreeTrialPolicy Policy);
public sealed record FreeTrialPolicySaveRequest(FreeTrialPolicy Policy, string? Preset, string? Reason, bool Confirm);
public sealed record FreeTrialOverrideBulkRequest(
    string Emails, string Action, bool IncludeUnknown, bool ReplaceConflicts, bool GrantNow, string? Note, string? Reason, bool Confirm);
public sealed record FreeTrialAccountActionRequest(string Action, string? Reason, bool Confirm, bool GrantNow);

/// <summary>Which accounts a bulk action reaches. Current and previous paid access are separate filters; the registration dates reuse the policy's date rules.</summary>
public sealed record FreeTrialAudience
{
    /// <summary><c>any</c>, <c>holds</c> (holds a live paid package in scope) or <c>none</c>.</summary>
    public string CurrentAccess { get; init; } = "any";

    /// <summary><c>any</c>, <c>had</c> (paid access that has ended, in scope) or <c>never</c>.</summary>
    public string PreviousAccess { get; init; } = "any";

    /// <summary>Package groups: the product codes the two access filters look at. Empty: any paid product.</summary>
    public List<string> ProductCodes { get; init; } = [];

    public string RegistrationMode { get; init; } = "all";
    public string? RegistrationFrom { get; init; }
    public string? RegistrationTo { get; init; }
    public int RegistrationLastDays { get; init; } = 14;
    public bool InclusiveBoundary { get; init; } = true;
    public string TimeZone { get; init; } = "UTC";

    /// <summary><c>any</c>, <c>none</c> (no wallet yet), <c>granted</c> (has spendable credits) or <c>exhausted</c>.</summary>
    public string Wallet { get; init; } = "any";
}

/// <param name="Action"><c>grant</c> (eligible under the saved policy), <c>allow</c> (allow override, then grant), <c>deny</c>, <c>clear</c> (remove overrides) or <c>adjust</c> (wallets, in steps of 100).</param>
/// <param name="ExpectedMatched">The audience size the preview showed: the action refuses if the audience changed since.</param>
public sealed record FreeTrialBulkRequest(FreeTrialAudience Audience, string Action, int Delta, string? Reason, bool Confirm, int ExpectedMatched);

public sealed partial class FreeTrialAdminService
{
    private static readonly Regex EmailSplit = new(@"[\s,;]+", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex EmailShape = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // ── Control: master switch, mode, dates, allocation ─────────────────────────────────────────────────────

    /// <summary>
    /// The one control the owner uses to start and stop free practice: the master switch, the mode (off / weekly / one-time, never both), the
    /// optional start and stop dates and the welcome allocation. Server-side, audited, applied everywhere within seconds. Starting the one-time
    /// trial needs launch readiness and a typed confirmation; resuming the legacy weekly mode needs its own typed confirmation. Balances, history
    /// and paid access are never touched, and attempts already started finish on the credits they hold.
    /// </summary>
    public async Task<object> SetControlAsync(FreeTrialControlRequest request, FreePracticeActor actor, CancellationToken ct)
    {
        RequireConfirm(request.Confirm);
        var reason = RequireReason(request.Reason);
        var now = clock.GetUtcNow();

        var prevMaster = Tunables.FreeTrialMaster.Value;
        var prevMode = Tunables.FreeTrialMode.Value;
        var prevAllocation = Tunables.FreeTrialAllocation.Value;
        var master = request.Master ?? prevMaster;
        var mode = request.Mode is null ? prevMode : request.Mode.Trim().ToLowerInvariant();
        if (mode is not (FreeTrialMode.Off or FreeTrialMode.Weekly or FreeTrialMode.OneTime))
            throw ApiException.Validation("free_trial_mode_invalid", "The mode is 'off', 'weekly' or 'one_time'.");

        var startsAt = request.StartsAt is null ? Tunables.FreeTrialStartsAt.Value : request.StartsAt.Trim();
        var endsAt = request.EndsAt is null ? Tunables.FreeTrialEndsAt.Value : request.EndsAt.Trim();
        var starts = ParseDate(startsAt, "start");
        var ends = ParseDate(endsAt, "stop");
        if (starts is not null && ends is not null && ends <= starts)
            throw ApiException.Validation("free_trial_dates_invalid", "The stop date must be after the start date.");

        var allocation = request.Allocation ?? prevAllocation;
        if (allocation < 0 || allocation > 10_000 || allocation % FreeTrialMode.CreditStep != 0)
            throw ApiException.Validation("free_trial_allocation_invalid", $"The welcome allocation is a multiple of {FreeTrialMode.CreditStep} credits between 0 and 10000 (0 behaves like the master switch OFF).");

        // The switches that start free credits flowing need a typed confirmation (and, for the one-time trial, launch readiness).
        var startsOneTime = master && mode == FreeTrialMode.OneTime && !(prevMaster && prevMode == FreeTrialMode.OneTime);
        var startsWeekly = master && mode == FreeTrialMode.Weekly && !(prevMaster && prevMode == FreeTrialMode.Weekly);
        var typed = (request.ConfirmText ?? string.Empty).Trim();
        if (startsOneTime)
        {
            var readiness = await GetReadinessAsync(ct, allocation, endsAt);
            if (!readiness.CanActivate)
                throw ApiException.Conflict("free_trial_not_ready", "The one-time trial cannot be switched on yet: " + string.Join(" ", readiness.Checks.Where(c => c.Status == "block").Select(c => c.Label + ": " + c.Detail)));
            if (!string.Equals(typed, "TURN ON FREE TRIAL", StringComparison.OrdinalIgnoreCase))
                throw ApiException.Validation("free_trial_confirm_text", "Type TURN ON FREE TRIAL to switch the one-time trial on.");
            if (allocation <= 0)
                throw ApiException.Validation("free_trial_allocation_invalid", "Set a welcome allocation above 0 before switching the trial on.");
        }
        if (startsWeekly && !string.Equals(typed, "RESUME WEEKLY", StringComparison.OrdinalIgnoreCase))
            throw ApiException.Validation("free_trial_confirm_text", "Type RESUME WEEKLY to switch the legacy weekly free practice back on.");

        // Only what changed is written, so the audit trail shows real changes only.
        if (master != prevMaster) await SetTunableAsync("free_trial.master_enabled", master ? "true" : "false", actor, now, ct);
        if (!string.Equals(mode, prevMode, StringComparison.Ordinal)) await SetTunableAsync("free_trial.mode", mode, actor, now, ct);
        if (!string.Equals(startsAt ?? string.Empty, Tunables.FreeTrialStartsAt.Value ?? string.Empty, StringComparison.Ordinal))
            await SetTunableAsync("free_trial.one_time_starts_at", startsAt, actor, now, ct);
        if (!string.Equals(endsAt ?? string.Empty, Tunables.FreeTrialEndsAt.Value ?? string.Empty, StringComparison.Ordinal))
            await SetTunableAsync("free_trial.one_time_ends_at", endsAt, actor, now, ct);
        if (allocation != prevAllocation) await SetTunableAsync("free_trial.allocation", allocation.ToString(CultureInfo.InvariantCulture), actor, now, ct);
        // The first activation is the default boundary between "existing" and "new" accounts in the policy; later switches never move it.
        if (master && mode == FreeTrialMode.OneTime && string.IsNullOrWhiteSpace(Tunables.FreeTrialActivatedAt.Value))
            await SetTunableAsync("free_trial.one_time_activated_at", now.UtcDateTime.ToString("O", CultureInfo.InvariantCulture), actor, now, ct);

        Audit(actor, "FreeTrialControlChanged", "control", new
        {
            before = new { master = prevMaster, mode = prevMode, allocation = prevAllocation, startsAt = Tunables.FreeTrialStartsAt.Value, endsAt = Tunables.FreeTrialEndsAt.Value },
            after = new { master, mode, allocation, startsAt, endsAt },
            reason,
        });
        FreeTrialService.AddEvent(db, null, "control_changed", $"master:{prevMaster}->{master} mode:{prevMode}->{mode}", null, null, now);
        await db.SaveChangesAsync(ct);
        await tunableStore.RefreshAsync(ct);

        // Never both: when the one-time trial is the mode, an active weekly campaign is paused (its history, cohort and ledger are kept).
        string? pausedCampaign = null;
        if (master && mode == FreeTrialMode.OneTime)
        {
            var active = (await db.FreePracticeCampaigns.AsNoTracking()
                    .Where(c => c.State == FreePracticeStates.Active || c.Enabled).ToListAsync(ct))
                .FirstOrDefault(FreePracticeService.IsEffectivelyActive);
            if (active is not null)
            {
                await freePractice.PauseAsync(active.Id, true, actor, ct);
                pausedCampaign = active.Id;
            }
        }

        return new { master, mode, effectiveMode = FreeTrialMode.Effective(now), startsAt, endsAt, allocation, pausedCampaign };
    }

    private static DateTimeOffset? ParseDate(string? raw, string label)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return DateTimeOffset.TryParse(raw.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var value)
            ? value
            : throw ApiException.Validation("free_trial_date_invalid", $"The {label} time is an ISO date-time in UTC, for example 2027-01-01T00:00:00Z.");
    }

    // ── Launch readiness ───────────────────────────────────────────────────────────────────────────────────

    public sealed record ReadinessCheck(string Key, string Label, string Status, string Detail);

    public sealed record Readiness(bool CanActivate, IReadOnlyList<ReadinessCheck> Checks, DateTimeOffset GeneratedAt);

    /// <summary>Everything that must hold before the one-time trial is switched on. A "block" stops the switch; a "warn" is shown and may be accepted by the owner.</summary>
    /// <param name="allocationOverride">The allocation about to be saved, so a single control call judges the values it carries (null: the saved one).</param>
    /// <param name="endsAtOverride">The stop date about to be saved (null: the saved one; blank: none).</param>
    public async Task<Readiness> GetReadinessAsync(CancellationToken ct, int? allocationOverride = null, string? endsAtOverride = null)
    {
        var now = clock.GetUtcNow();
        var checks = new List<ReadinessCheck>();
        void Add(string key, string label, string status, string detail) => checks.Add(new ReadinessCheck(key, label, status, detail));

        var allocation = allocationOverride ?? Tunables.FreeTrialAllocation.Value;
        Add("allocation", "Welcome allocation", allocation > 0 && allocation % FreeTrialMode.CreditStep == 0 ? "pass" : "block",
            allocation > 0 && allocation % FreeTrialMode.CreditStep == 0
                ? $"{allocation} credits per eligible learner."
                : $"Set a positive multiple of {FreeTrialMode.CreditStep} credits (it is {allocation}).");

        var policy = await FreeTrialPolicyStore.GetCurrentAsync(db, ct);
        Add("policy", "Eligibility policy", policy.Saved ? "pass" : "block",
            policy.Saved ? $"Version {policy.Version} ({policy.Preset}) is saved." : "No policy has been saved. Choose a preset, review the counts and save it.");

        var ends = ParseDate(endsAtOverride ?? Tunables.FreeTrialEndsAt.Value, "stop");
        if (ends is { } stop && stop <= now) Add("dates", "Stop date", "block", "The stop date is already in the past, so nothing would be offered.");

        var rows = await db.FreeTrialContentItems.AsNoTracking().Where(i => i.Active && i.QualityApproved).ToListAsync(ct);
        var usable = await FreeTrialService.FilterPublishedAsync(db, rows, ct);
        // Only the twelve OET professions are judged (closeout 11 Dec 2026): the legacy Professions table also holds Academic English (an IELTS entry) and
        // the "other allied health" umbrella, which have no Writing or Speaking content of their own and are not offered the one-time trial's catalogue.
        var professions = OetLearner.Api.Services.Candidates.CandidateProfileService.OetProfessionIds;
        foreach (var skill in FreeTrialMode.Skills)
        {
            var total = usable.Select(r => new { r.Skill, r.ContentId }).Distinct().Count(r => r.Skill == skill);
            var target = FreeTrialMode.CatalogMax(skill);
            var below = professions.Where(p => usable.Where(r => r.Skill == skill && (r.ProfessionId == "all" || r.ProfessionId == p)).Select(r => r.ContentId).Distinct().Count() < target).ToList();
            if (total == 0)
                Add($"content_{skill}", $"{FreeTrialMode.Label(skill)} content", "block", "No approved, published item is in the Free Practice Centre. Add and approve content first.");
            else if (below.Count > 0)
                Add($"content_{skill}", $"{FreeTrialMode.Label(skill)} content", "warn",
                    $"{total} usable item(s); {below.Count} profession(s) have fewer than the target of {target}: {string.Join(", ", below.Take(8))}{(below.Count > 8 ? "..." : string.Empty)}.");
            else
                Add($"content_{skill}", $"{FreeTrialMode.Label(skill)} content", "pass", $"{total} usable item(s); every profession has at least {target}.");
        }

        Add("verified_email", "Verified email required", Tunables.FreeTrialRequireVerifiedEmail.Value ? "pass" : "warn",
            Tunables.FreeTrialRequireVerifiedEmail.Value ? "On." : "Off: an unverified account can receive credits. Switch it on under Settings.");
        Add("disposable_email", "Disposable email blocked", Tunables.FreeTrialBlockDisposableEmail.Value ? "pass" : "warn",
            Tunables.FreeTrialBlockDisposableEmail.Value ? "On." : "Off: temporary email addresses can receive credits.");
        // Honest about the key (owner directives 9 and 10 Dec 2026): the switch alone proves nothing; with no IP intelligence key no lookup happens and,
        // because the check now fails closed, nobody could claim. So a missing key blocks the switch-on instead of looking protected.
        var ipKey = false; var provider = "off";
        try { var ipSettings = (await runtimeSettings.GetAsync(ct)).IpIntelligence; ipKey = ipSettings.IsConfigured; provider = ipSettings.Provider; }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "The IP intelligence setting could not be read for the free trial readiness check."); }
        var failClosed = Tunables.FreeTrialVpnFailClosed.Value;
        Add("vpn", "VPN, proxy and Tor restriction", !Tunables.FreeTrialVpnRestriction.Value ? "warn" : ipKey ? "pass" : failClosed ? "block" : "warn",
            !Tunables.FreeTrialVpnRestriction.Value
                ? "Off: a VPN does not stop a free start."
                : ipKey
                    ? $"On at the claim and at every free attempt ({provider} key configured). If the lookup cannot run (time-out, quota used up, invalid answer) the start is held back for a retry, never granted unchecked."
                    : failClosed
                        ? "The restriction is on but no IP intelligence key is saved, so every free claim or start would be held back. Save the ProxyCheck key (Admin > Settings > Security) and set the provider to ProxyCheck first."
                        : "The switch is on but the IP intelligence key is MISSING, so no VPN, proxy or Tor check is happening. Do not describe this protection as active until the key is saved (Admin > Settings > Runtime).");
        Add("device", "Same-device protection", Tunables.FreeTrialDeviceReview.Value ? "pass" : "warn",
            Tunables.FreeTrialDeviceReview.Value
                ? "On: a second account on a confirmed device is denied automatically; the original keeps its wallet."
                : "Off: device matches are recorded as evidence only.");

        // Switches, usage limits and spend caps (launch defaults: every switch on, no limit, no cap).
        var paused = new List<string>();
        if (!Tunables.FreeTrialGrantsEnabled.Value) paused.Add("new grants");
        if (!Tunables.FreeTrialRedemptionEnabled.Value) paused.Add("redemption");
        foreach (var skill in FreeTrialMode.Skills.Where(s => !FreeTrialLimits.SkillEnabled(s))) paused.Add(FreeTrialMode.Label(skill));
        Add("switches", "Grant, redemption and skill switches", paused.Count == 0 ? "pass" : "warn",
            paused.Count == 0 ? "New grants, redemption and all four skills are on." : "Paused: " + string.Join(", ", paused) + ". Learners would see a pause message.");
        var zone = FreeTrialLimits.Zone();
        var limitsOn = new[] { FreeTrialLimits.Scope.Daily, FreeTrialLimits.Scope.Monthly }.Where(FreeTrialLimits.UsageLimitsOn).Select(s => s.ToString().ToLowerInvariant()).ToList();
        var capsOn = new[] { FreeTrialLimits.Scope.Daily, FreeTrialLimits.Scope.Monthly }.Where(FreeTrialLimits.CapOn).Select(s => s.ToString().ToLowerInvariant()).ToList();
        Add("limits", "Usage limits and spend caps", "info",
            $"Usage limits: {(limitsOn.Count == 0 ? "OFF" : "ON (" + string.Join(", ", limitsOn) + ")")}. Spend caps: {(capsOn.Count == 0 ? "OFF (no budget limit)" : "ON (" + string.Join(", ", capsOn) + ")")}. Periods and resets follow {zone.Id}. A limit or cap only defers a free start; it never deducts credits or touches paid access.");
        if (!string.Equals(zone.Id, Tunables.FreeTrialCapTimeZone.Value?.Trim(), StringComparison.Ordinal))
            Add("limits_zone", "Limit time zone", "warn", $"'{Tunables.FreeTrialCapTimeZone.Value}' is not available on this server, so limits run on {zone.Id}. Fix the time zone under Trial settings.");

        var weekly = (await db.FreePracticeCampaigns.AsNoTracking().Where(c => c.State == FreePracticeStates.Active || c.Enabled).ToListAsync(ct))
            .FirstOrDefault(FreePracticeService.IsEffectivelyActive);
        Add("weekly", "Weekly free practice", "info",
            weekly is null ? "No weekly campaign is active." : $"'{weekly.Name}' is active. It is stopped while the master switch is off and is paused when the one-time trial is switched on.");
        var turnstile = false;
        try { turnstile = (await runtimeSettings.GetAsync(ct)).Turnstile.IsConfigured; }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "The Turnstile setting could not be read for the free trial readiness check."); }
        var enforced = Tunables.TurnstileEnforced.Value;
        Add("captcha", "CAPTCHA / Turnstile", turnstile && enforced ? "pass" : "block",
            turnstile && enforced
                ? "Cloudflare Turnstile is configured and verified on the server for sign-up, sign-in, contact and the free-trial claim (a missing, invalid, expired or replayed token is refused)."
                : !turnstile
                    ? "Cloudflare Turnstile keys are not saved. Save the site key and secret key (Admin > Settings > Security) before switching the trial on."
                    : "Turnstile keys are saved but server enforcement is switched off (Security > Turnstile enforcement). Switch it on before launch.");

        return new Readiness(!checks.Any(c => c.Status == "block"), checks, now);
    }

    // ── Eligibility policy ─────────────────────────────────────────────────────────────────────────────────

    private async Task<List<string>> NursingFullCodesAsync(CancellationToken ct)
        => await db.BillingPlans.AsNoTracking().Where(p => p.Code.StartsWith("full-nursing")).Select(p => p.Code).ToListAsync(ct);

    public async Task<object> GetPolicyAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var state = await FreeTrialPolicyStore.GetCurrentAsync(db, ct);
        var history = (await db.FreeTrialPolicyVersions.AsNoTracking().OrderByDescending(v => v.Version).Take(20).ToListAsync(ct))
            .Select(v => new
            {
                v.Version, v.Preset, v.Reason, v.CreatedByName, v.CreatedAt,
                counts = string.IsNullOrWhiteSpace(v.CountsJson) ? (JsonElement?)null : JsonSerializer.Deserialize<JsonElement>(v.CountsJson),
            }).ToList();
        var plans = await db.BillingPlans.AsNoTracking().OrderBy(p => p.ProductCategory).ThenBy(p => p.Name)
            .Select(p => new { p.Code, p.Name, Category = p.ProductCategory }).ToListAsync(ct);
        var addOns = await db.BillingAddOns.AsNoTracking().OrderBy(a => a.Name).Select(a => new { a.Code, a.Name, Category = a.AddonKind }).ToListAsync(ct);
        var nursing = await NursingFullCodesAsync(ct);
        var boundary = FreeTrialPolicyRules.NewAccountsBoundary(state.Policy, FreeTrialPolicyStore.ActivatedAt());

        return new
        {
            saved = state.Saved,
            version = state.Version,
            preset = state.Preset,
            savedAt = state.SavedAt,
            policy = state.Policy,
            describe = FreeTrialPolicyRules.Describe(state.Policy, now, boundary),
            history,
            products = plans.Select(p => new { p.Code, p.Name, kind = "plan", p.Category })
                .Concat(addOns.Select(a => new { a.Code, a.Name, kind = "addon", a.Category })).ToList(),
            nursingFullCodes = nursing,
            presets = FreeTrialPolicyPresets.All.Select(p => new { p.Key, p.Label, p.Description, policy = FreeTrialPolicyPresets.Build(p.Key, nursing) }).ToList(),
            activatedAt = Tunables.FreeTrialActivatedAt.Value,
            note = state.Saved ? null : "No policy has been saved yet: the built-in strict default applies, and the trial cannot be switched on until a policy is saved.",
        };
    }

    /// <summary>The counts of every learner account under a policy, exactly as a real claim would judge them. Writes nothing.</summary>
    public async Task<object> PreviewPolicyAsync(FreeTrialPolicy input, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var policy = FreeTrialPolicyRules.Normalize(input);
        var counts = await FreeTrialPreviewer.CountAsync(db, policy, now, ct);
        var known = (await db.BillingPlans.AsNoTracking().Select(p => p.Code).ToListAsync(ct))
            .Concat(await db.BillingAddOns.AsNoTracking().Select(a => a.Code).ToListAsync(ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var warnings = new List<string>();
        if (policy.PaidProducts == "selected" && policy.PaidProductCodes.Count == 0)
            warnings.Add("'Selected products' is chosen but no product is selected, so no paid package excludes anyone.");
        foreach (var code in policy.PaidProductCodes.Concat(policy.PaidExceptionCodes).Where(c => !known.Contains(c)).Distinct())
            warnings.Add($"'{code}' is not a product or add-on code in the catalogue.");
        if (!policy.AllowNew && !policy.AllowExisting) warnings.Add("Existing and new accounts are both switched off.");
        var boundary = FreeTrialPolicyRules.NewAccountsBoundary(policy, FreeTrialPolicyStore.ActivatedAt());
        if (boundary is null && !policy.AllowExisting)
            warnings.Add("The trial has not been activated yet, so every account counts as existing and none would be eligible. Allow existing accounts or set the new-accounts date.");
        return new { policy, counts, describe = FreeTrialPolicyRules.Describe(policy, now, boundary), warnings, timeZone = policy.TimeZone };
    }

    public async Task<object> SavePolicyAsync(FreeTrialPolicySaveRequest request, FreePracticeActor actor, CancellationToken ct)
    {
        RequireConfirm(request.Confirm);
        var reason = RequireReason(request.Reason);
        var now = clock.GetUtcNow();
        var policy = FreeTrialPolicyRules.Normalize(request.Policy);
        var counts = await FreeTrialPreviewer.CountAsync(db, policy, now, ct);
        var preset = (request.Preset ?? "custom").Trim().ToLowerInvariant();
        if (preset is not (FreeTrialPolicyPresets.Strict or FreeTrialPolicyPresets.Proposal or FreeTrialPolicyPresets.Open)) preset = "custom";

        var version = (await db.FreeTrialPolicyVersions.MaxAsync(v => (int?)v.Version, ct) ?? 0) + 1;
        db.FreeTrialPolicyVersions.Add(new FreeTrialPolicyVersion
        {
            Id = FreeTrialService.NewId("ftp"),
            Version = version,
            PolicyJson = JsonSerializer.Serialize(policy, FreeTrialPolicyStore.Json),
            Preset = preset,
            CountsJson = JsonSerializer.Serialize(counts, FreeTrialPolicyStore.Json),
            Reason = reason,
            CreatedBy = FreeTrialService.Fit(actor.Id, 64),
            CreatedByName = FreeTrialService.Fit(actor.Name, 128),
            CreatedAt = now,
        });
        Audit(actor, "FreeTrialPolicySaved", $"v{version}", new { version, preset, reason, policy, counts = new { counts.TotalLearners, counts.Eligible, counts.Excluded, counts.AlreadyGranted } });
        FreeTrialService.AddEvent(db, null, "policy_saved", $"v{version}:{preset}", null, null, now);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            throw ApiException.Conflict("free_trial_policy_conflict", "Another administrator saved a policy at the same moment. Reload this page and save again.");
        }
        return await GetPolicyAsync(ct);
    }

    // ── Overrides ──────────────────────────────────────────────────────────────────────────────────────────

    public async Task<object> ListOverridesAsync(string? action, string? search, int skip, int take, CancellationToken ct)
    {
        take = Math.Clamp(take <= 0 ? 50 : take, 1, 200);
        skip = Math.Max(0, skip);
        var query = db.FreeTrialOverrides.AsNoTracking();
        if (action is FreeTrialOverride.Allow or FreeTrialOverride.Deny) query = query.Where(o => o.Action == action);
        var term = search?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(term)) query = query.Where(o => o.EmailKey.Contains(term) || (o.Note != null && o.Note.ToLower().Contains(term)));
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(o => o.CreatedAt).Skip(skip).Take(take).ToListAsync(ct);
        var ids = rows.Where(r => r.UserId != null).Select(r => r.UserId!).ToList();
        var statuses = await db.FreeTrialAccounts.AsNoTracking().Where(a => ids.Contains(a.UserId))
            .Select(a => new { a.UserId, a.Status, a.Balance }).ToDictionaryAsync(a => a.UserId, StringComparer.Ordinal, ct);
        return new
        {
            total, skip, take,
            items = rows.Select(r => new
            {
                r.Id, email = MaskEmail(r.EmailKey), r.UserId, r.Action, r.Note, r.CreatedByName, r.CreatedAt,
                walletStatus = r.UserId != null && statuses.TryGetValue(r.UserId, out var w) ? w.Status : null,
                walletBalance = r.UserId != null && statuses.TryGetValue(r.UserId, out var w2) ? (int?)w2.Balance : null,
            }),
        };
    }

    private (List<string> Valid, List<string> Invalid) ParseEmails(string? text)
    {
        var parts = EmailSplit.Split(text ?? string.Empty)
            .Select(p => p.Trim().Trim('<', '>', '"', '\'', '(', ')').ToLowerInvariant())
            .Where(p => p.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        var max = Tunables.FreeTrialBulkMax.Value;
        if (parts.Count > max)
            throw ApiException.Validation("free_trial_bulk_too_large", $"At most {max} addresses can be checked at once (it is {parts.Count}). Paste fewer, or raise the bulk limit under Settings.");
        var valid = parts.Where(p => p.Length <= 320 && EmailShape.IsMatch(p)).ToList();
        return (valid, parts.Except(valid).ToList());
    }

    /// <summary>Checks a pasted list of addresses: which match an account, which are unknown, which already have an opposite override. Writes nothing.</summary>
    public async Task<object> PreviewOverridesAsync(string? emails, string action, CancellationToken ct)
    {
        action = RequireOverrideAction(action);
        var (valid, invalid) = ParseEmails(emails);
        var users = await UsersByEmailAsync(valid, ct);
        var existing = (await db.FreeTrialOverrides.AsNoTracking().Where(o => valid.Contains(o.EmailKey)).ToListAsync(ct))
            .ToDictionary(o => o.EmailKey, StringComparer.Ordinal);
        var ids = users.Values.Select(u => u.Id).ToList();
        var wallets = await db.FreeTrialAccounts.AsNoTracking().Where(a => ids.Contains(a.UserId))
            .Select(a => new { a.UserId, a.Status, a.Balance }).ToDictionaryAsync(a => a.UserId, StringComparer.Ordinal, ct);

        var rows = valid.Select(email =>
        {
            var found = users.TryGetValue(email, out var user);
            existing.TryGetValue(email, out var ov);
            wallets.TryGetValue(found ? user.Id : string.Empty, out var wallet);
            var state = !found ? "unknown"
                : ov is not null && ov.Action != action ? "conflict"
                : ov is not null ? "already_set" : "matched";
            return new
            {
                email = MaskEmail(email), key = email, userId = found ? user.Id : null, displayName = found ? user.DisplayName : null,
                state, existing = ov?.Action, walletStatus = wallet?.Status, walletBalance = wallet?.Balance,
            };
        }).ToList();

        return new
        {
            action,
            total = valid.Count + invalid.Count,
            matched = rows.Count(r => r.state == "matched"),
            unknown = rows.Count(r => r.state == "unknown"),
            conflicts = rows.Count(r => r.state == "conflict"),
            alreadySet = rows.Count(r => r.state == "already_set"),
            invalid = invalid.Select(MaskEmail).ToList(),
            rows = rows.Take(500),
            rowsTruncated = rows.Count > 500,
        };
    }

    private static string RequireOverrideAction(string? action)
    {
        var value = (action ?? string.Empty).Trim().ToLowerInvariant();
        return value is FreeTrialOverride.Allow or FreeTrialOverride.Deny
            ? value
            : throw ApiException.Validation("free_trial_override_action", "The action is 'allow' or 'deny'.");
    }

    private async Task<Dictionary<string, (string Id, string DisplayName)>> UsersByEmailAsync(List<string> emails, CancellationToken ct)
    {
        var result = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        foreach (var chunk in emails.Chunk(500))
        {
            var part = chunk.ToList();
            var rows = await db.Users.AsNoTracking().Where(u => u.Role == ApplicationUserRoles.Learner && part.Contains(u.Email.ToLower()))
                .Select(u => new { u.Id, u.DisplayName, u.Email }).ToListAsync(ct);
            foreach (var u in rows) result.TryAdd(u.Email.Trim().ToLowerInvariant(), (u.Id, u.DisplayName));
        }
        return result;
    }

    /// <summary>Writes or changes one override. Returns (changed, conflictSkipped). A deny replaces an allow; an allow never silently replaces a deny.</summary>
    private async Task<(bool Changed, bool Conflict)> UpsertOverrideAsync(
        string emailKey, string? userId, string action, string? note, FreePracticeActor actor, bool replaceConflicts, DateTimeOffset now, CancellationToken ct)
    {
        var existing = await db.FreeTrialOverrides.FirstOrDefaultAsync(o => o.EmailKey == emailKey, ct);
        if (existing is not null)
        {
            if (existing.Action == action)
            {
                existing.UserId ??= userId;
                return (false, false);
            }
            if (existing.Action == FreeTrialOverride.Deny && action == FreeTrialOverride.Allow && !replaceConflicts) return (false, true);
            existing.Action = action;
            existing.UserId = userId ?? existing.UserId;
            existing.Note = note is null ? null : FreeTrialService.Fit(note, 400);
            existing.CreatedBy = FreeTrialService.Fit(actor.Id, 64);
            existing.CreatedByName = FreeTrialService.Fit(actor.Name, 128);
            existing.CreatedAt = now;
        }
        else
        {
            db.FreeTrialOverrides.Add(new FreeTrialOverride
            {
                Id = FreeTrialService.NewId("fto"),
                EmailKey = FreeTrialService.Fit(emailKey, 320),
                UserId = userId,
                Action = action,
                Note = note is null ? null : FreeTrialService.Fit(note, 400),
                CreatedBy = FreeTrialService.Fit(actor.Id, 64),
                CreatedByName = FreeTrialService.Fit(actor.Name, 128),
                CreatedAt = now,
            });
        }
        await MarkForReevaluationAsync(userId, ct);
        return (true, false);
    }

    /// <summary>An override change makes an excluded account re-judged on its next free practice start (a wallet that exists is never touched).</summary>
    private async Task MarkForReevaluationAsync(string? userId, CancellationToken ct)
    {
        if (userId is null) return;
        var row = await db.FreeTrialAccounts.FirstOrDefaultAsync(a => a.UserId == userId && a.Allocated == 0, ct);
        if (row is not null) row.PolicyVersion = -1;
    }

    public async Task<object> ApplyOverridesAsync(FreeTrialOverrideBulkRequest request, FreePracticeActor actor, CancellationToken ct)
    {
        RequireConfirm(request.Confirm);
        var reason = RequireReason(request.Reason);
        var action = RequireOverrideAction(request.Action);
        var (valid, invalid) = ParseEmails(request.Emails);
        if (valid.Count == 0) throw ApiException.Validation("free_trial_override_empty", "Paste at least one valid email address.");
        var now = clock.GetUtcNow();
        var users = await UsersByEmailAsync(valid, ct);

        int applied = 0, unchanged = 0, conflicts = 0, unknownSkipped = 0, granted = 0, grantSkipped = 0;
        foreach (var email in valid)
        {
            users.TryGetValue(email, out var user);
            if (user.Id is null && !request.IncludeUnknown) { unknownSkipped++; continue; }
            var (changed, conflict) = await UpsertOverrideAsync(email, user.Id, action, request.Note, actor, request.ReplaceConflicts, now, ct);
            if (conflict) { conflicts++; continue; }
            if (changed) applied++; else unchanged++;
        }
        Audit(actor, "FreeTrialOverridesApplied", action, new { action, reason, requested = valid.Count, applied, unchanged, conflicts, unknownSkipped, invalid = invalid.Count, request.IncludeUnknown, request.ReplaceConflicts, request.GrantNow });
        FreeTrialService.AddEvent(db, null, "overrides_applied", $"{action}:{applied}", null, null, now);
        await db.SaveChangesAsync(ct);

        if (request.GrantNow && action == FreeTrialOverride.Allow)
        {
            foreach (var email in valid)
            {
                if (!users.TryGetValue(email, out var user)) continue;
                var result = await trial.GrantAsync(db, user.Id, new FreeTrialGrantRequest(FreeTrialGrantSources.Admin, actor), ct);
                db.ChangeTracker.Clear();
                if (result.Granted) granted++; else grantSkipped++;
            }
        }

        return new { action, requested = valid.Count, applied, unchanged, conflicts, unknownSkipped, invalid = invalid.Count, granted, grantSkipped };
    }

    public async Task RemoveOverrideAsync(string id, string? reason, FreePracticeActor actor, CancellationToken ct)
    {
        var why = RequireReason(reason);
        var row = await db.FreeTrialOverrides.FirstOrDefaultAsync(o => o.Id == id, ct)
            ?? throw ApiException.NotFound("free_trial_override_not_found", "That override does not exist.");
        db.FreeTrialOverrides.Remove(row);
        await MarkForReevaluationAsync(row.UserId, ct);
        Audit(actor, "FreeTrialOverrideRemoved", row.Id, new { row.Action, row.UserId, email = MaskEmail(row.EmailKey), reason = why });
        await db.SaveChangesAsync(ct);
    }

    // ── One account ────────────────────────────────────────────────────────────────────────────────────────

    public async Task<FreeTrialAdminEligibility> EligibilityOfAsync(string userId, string? email, DateTimeOffset now, CancellationToken ct)
    {
        var policy = await FreeTrialPolicyStore.GetCurrentAsync(db, ct);
        var facts = (await FreeTrialFactsLoader.LoadAsync(db, now, [userId], ct)).GetValueOrDefault(userId);
        var action = await FreeTrialService.OverrideActionAsync(db, userId, email, ct);
        IReadOnlyList<string> reasons;
        bool eligible;
        if (action == FreeTrialOverride.Deny) { eligible = false; reasons = [FreeTrialReasons.OverrideDeny]; }
        else if (action == FreeTrialOverride.Allow) { eligible = true; reasons = [FreeTrialReasons.OverrideAllow]; }
        else if (facts is null) { eligible = false; reasons = []; }
        else
        {
            var verdict = FreeTrialPolicyRules.Evaluate(policy.Policy, facts, now, FreeTrialPolicyRules.NewAccountsBoundary(policy.Policy, FreeTrialPolicyStore.ActivatedAt()));
            eligible = verdict.Eligible;
            reasons = verdict.Reasons;
        }
        return new FreeTrialAdminEligibility(
            eligible, reasons, reasons.Select(r => FreeTrialReasons.Labels.GetValueOrDefault(r, r)).ToList(),
            facts?.ActivePaidCodes.ToList() ?? [], facts?.PastPaidCodes.ToList() ?? [],
            facts?.WeeklyUsed ?? false, facts?.WeeklyEnrolled ?? false, facts?.SampleUser ?? false, action, policy.Version);
    }

    /// <summary>Enable (allow override, optionally granting now), disable (deny override: balance and history are kept, nothing new starts) or clear one account's override.</summary>
    public async Task<object> SetAccountOverrideAsync(string userIdOrEmail, FreeTrialAccountActionRequest request, FreePracticeActor actor, CancellationToken ct)
    {
        RequireConfirm(request.Confirm);
        var reason = RequireReason(request.Reason);
        var action = (request.Action ?? string.Empty).Trim().ToLowerInvariant();
        if (action is not (FreeTrialOverride.Allow or FreeTrialOverride.Deny or "clear"))
            throw ApiException.Validation("free_trial_override_action", "The action is 'allow', 'deny' or 'clear'.");
        var userId = await ResolveUserIdAsync(userIdOrEmail, ct);
        var email = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Email).FirstAsync(ct);
        var key = FreeTrialPolicyStore.EmailKey(email);
        var now = clock.GetUtcNow();

        if (action == "clear")
        {
            var rows = await db.FreeTrialOverrides.Where(o => o.UserId == userId || o.EmailKey == key).ToListAsync(ct);
            db.FreeTrialOverrides.RemoveRange(rows);
            await MarkForReevaluationAsync(userId, ct);
        }
        else
        {
            await UpsertOverrideAsync(key, userId, action, reason, actor, replaceConflicts: true, now, ct);
        }
        Audit(actor, "FreeTrialAccountOverride", userId, new { userId, action, reason, request.GrantNow });
        FreeTrialService.AddEvent(db, userId, $"override_{action}", reason, null, null, now);
        await db.SaveChangesAsync(ct);

        FreeTrialGrantResult? grant = null;
        if (request.GrantNow && action == FreeTrialOverride.Allow)
        {
            grant = await trial.GrantAsync(db, userId, new FreeTrialGrantRequest(FreeTrialGrantSources.Admin, actor), ct);
            db.ChangeTracker.Clear();
        }
        return new { grant, detail = await GetAccountAsync(userId, ct) };
    }

    /// <summary>Grants the welcome allocation to one account now, through the same engine as the learner's own claim (so every protection and the saved policy apply).</summary>
    public async Task<object> GrantAccountAsync(string userIdOrEmail, FreeTrialReviewAction request, FreePracticeActor actor, CancellationToken ct)
    {
        RequireConfirm(request.Confirm);
        var reason = RequireReason(request.Reason);
        var userId = await ResolveUserIdAsync(userIdOrEmail, ct);
        var result = await trial.GrantAsync(db, userId, new FreeTrialGrantRequest(FreeTrialGrantSources.Admin, actor), ct);
        db.ChangeTracker.Clear();
        Audit(actor, "FreeTrialGranted", userId, new { userId, reason, result.Outcome, result.Granted, result.Reasons });
        await db.SaveChangesAsync(ct);
        return new { grant = result, detail = await GetAccountAsync(userId, ct) };
    }

    /// <summary>Support's correction of a demonstrated false device match on a wallet that was already granted: the account is exempt from the same-device checks (audited).</summary>
    public async Task<FreeTrialAdminAccountDetail> ClearDeviceMatchAsync(string userId, FreeTrialReviewAction request, FreePracticeActor actor, CancellationToken ct)
    {
        RequireConfirm(request.Confirm);
        var reason = RequireReason(request.Reason);
        var now = clock.GetUtcNow();
        var (account, tx) = await LockAccountAsync(userId, ct);
        await using (tx)
        {
            if (account.Status == FreeTrialStatuses.Denied && (account.ReasonCodes ?? string.Empty).Contains(FreeTrialReasons.SharedDevice, StringComparison.Ordinal))
                throw ApiException.Conflict("free_trial_use_approve", "This account was denied at the claim because of a device match. Use Approve to grant it (it also clears the match).");
            account.DeviceCleared = true;
            account.UpdatedAt = now;
            FreeTrialService.AddEvent(db, userId, "device_cleared", reason, null, null, now);
            Audit(actor, "FreeTrialDeviceCleared", userId, new { userId, reason });
            await db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);
        }
        return await GetAccountAsync(userId, ct);
    }

    // ── Bulk audience actions ──────────────────────────────────────────────────────────────────────────────

    private static FreeTrialAudience NormalizeAudience(FreeTrialAudience? audience)
    {
        if (audience is null) throw ApiException.Validation("free_trial_audience_invalid", "Choose who the action reaches.");
        static string Pick(string? value, string[] allowed, string field)
        {
            var v = (value ?? string.Empty).Trim().ToLowerInvariant();
            return allowed.Contains(v, StringComparer.Ordinal) ? v : throw ApiException.Validation("free_trial_audience_invalid", $"{field}: choose one of {string.Join(", ", allowed)}.");
        }

        var window = FreeTrialPolicyRules.Normalize(new FreeTrialPolicy
        {
            RegistrationMode = audience.RegistrationMode,
            RegistrationFrom = audience.RegistrationFrom,
            RegistrationTo = audience.RegistrationTo,
            RegistrationLastDays = audience.RegistrationLastDays,
            InclusiveBoundary = audience.InclusiveBoundary,
            TimeZone = audience.TimeZone,
        });
        return audience with
        {
            CurrentAccess = Pick(audience.CurrentAccess, ["any", "holds", "none"], "Current access"),
            PreviousAccess = Pick(audience.PreviousAccess, ["any", "had", "never"], "Previous access"),
            Wallet = Pick(audience.Wallet, ["any", "none", "granted", "exhausted"], "Wallet"),
            ProductCodes = (audience.ProductCodes ?? []).Select(c => (c ?? string.Empty).Trim().ToLowerInvariant()).Where(c => c.Length > 0).Distinct(StringComparer.Ordinal).ToList(),
            RegistrationMode = window.RegistrationMode,
            RegistrationFrom = window.RegistrationFrom,
            RegistrationTo = window.RegistrationTo,
            RegistrationLastDays = window.RegistrationLastDays,
            TimeZone = window.TimeZone,
        };
    }

    private sealed record Wallet(int Allocated, int Balance, int Reserved);

    private async Task<(List<FreeTrialFacts> Matched, Dictionary<string, Wallet> Wallets)> ResolveAudienceAsync(FreeTrialAudience audience, DateTimeOffset now, CancellationToken ct)
    {
        var facts = await FreeTrialFactsLoader.LoadAsync(db, now, null, ct);
        var wallets = (await db.FreeTrialAccounts.AsNoTracking().Select(a => new { a.UserId, a.Allocated, a.Balance, a.Reserved }).ToListAsync(ct))
            .ToDictionary(a => a.UserId, a => new Wallet(a.Allocated, a.Balance, a.Reserved), StringComparer.Ordinal);
        var window = new FreeTrialPolicy
        {
            RegistrationMode = audience.RegistrationMode, RegistrationFrom = audience.RegistrationFrom, RegistrationTo = audience.RegistrationTo,
            RegistrationLastDays = audience.RegistrationLastDays, InclusiveBoundary = audience.InclusiveBoundary, TimeZone = audience.TimeZone,
        };
        var any = audience.ProductCodes.Count == 0;
        bool InScope(string code) => any || audience.ProductCodes.Contains(code, StringComparer.OrdinalIgnoreCase);

        var matched = new List<FreeTrialFacts>();
        foreach (var f in facts.Values)
        {
            var holds = f.ActivePaidCodes.Any(InScope);
            var had = f.PastPaidCodes.Any(InScope) || (any && f.UnattributedPayment);
            if (audience.CurrentAccess == "holds" && !holds) continue;
            if (audience.CurrentAccess == "none" && holds) continue;
            if (audience.PreviousAccess == "had" && !had) continue;
            if (audience.PreviousAccess == "never" && had) continue;
            if (!FreeTrialPolicyRules.InRegistrationWindow(window, f.RegisteredAt, now)) continue;

            wallets.TryGetValue(f.UserId, out var w);
            var state = w is null || w.Allocated == 0 ? "none" : w.Balance <= 0 && w.Reserved <= 0 ? "exhausted" : "granted";
            if (audience.Wallet != "any" && audience.Wallet != state) continue;
            matched.Add(f);
        }
        return (matched, wallets);
    }

    private static string RequireBulkAction(string? action)
    {
        var value = (action ?? string.Empty).Trim().ToLowerInvariant();
        return value is "grant" or "allow" or "deny" or "clear" or "adjust"
            ? value
            : throw ApiException.Validation("free_trial_bulk_action", "The action is grant, allow, deny, clear or adjust.");
    }

    /// <summary>What a bulk action would do to the audience. Counts only (plus a masked sample); writes nothing.</summary>
    public async Task<object> PreviewBulkAsync(FreeTrialBulkRequest request, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var action = RequireBulkAction(request.Action);
        var audience = NormalizeAudience(request.Audience);
        var (matched, wallets) = await ResolveAudienceAsync(audience, now, ct);
        var max = Tunables.FreeTrialBulkMax.Value;
        var policy = await FreeTrialPolicyStore.GetCurrentAsync(db, ct);
        var boundary = FreeTrialPolicyRules.NewAccountsBoundary(policy.Policy, FreeTrialPolicyStore.ActivatedAt());

        var withWallet = matched.Count(f => wallets.TryGetValue(f.UserId, out var w) && w.Allocated > 0);
        var overrides = await db.FreeTrialOverrides.AsNoTracking().Select(o => new { o.EmailKey, o.UserId, o.Action }).ToListAsync(ct);
        var byEmail = overrides.GroupBy(o => o.EmailKey).ToDictionary(g => g.Key, g => g.Any(o => o.Action == FreeTrialOverride.Deny) ? FreeTrialOverride.Deny : FreeTrialOverride.Allow, StringComparer.Ordinal);

        int eligible = 0, excluded = 0, denied = 0, allowed = 0, adjustable = 0, adjustSkipped = 0;
        var reasons = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var f in matched)
        {
            wallets.TryGetValue(f.UserId, out var w);
            var hasWallet = w is { Allocated: > 0 };
            byEmail.TryGetValue(FreeTrialPolicyStore.EmailKey(f.Email), out var ov);
            if (action == "adjust")
            {
                if (hasWallet && request.Delta != 0 && request.Delta % FreeTrialMode.CreditStep == 0 && (request.Delta > 0 || -request.Delta <= w!.Balance)) adjustable++;
                else adjustSkipped++;
                continue;
            }
            if (hasWallet) continue;
            if (ov == FreeTrialOverride.Deny) { denied++; continue; }
            if (ov == FreeTrialOverride.Allow) { allowed++; eligible++; continue; }
            var verdict = FreeTrialPolicyRules.Evaluate(policy.Policy, f, now, boundary);
            if (verdict.Eligible) eligible++;
            else
            {
                excluded++;
                foreach (var r in verdict.Reasons) reasons[r] = reasons.GetValueOrDefault(r) + 1;
            }
        }

        var sample = matched.Take(10).Select(f => new { f.UserId, email = MaskEmail(f.Email), registeredAt = f.RegisteredAt, hasWallet = wallets.TryGetValue(f.UserId, out var w) && w.Allocated > 0 }).ToList();
        return new
        {
            action,
            matched = matched.Count,
            withWallet,
            withoutWallet = matched.Count - withWallet,
            eligibleForGrant = eligible,
            allowedByOverride = allowed,
            deniedByOverride = denied,
            excludedByPolicy = excluded,
            reasons,
            adjustable,
            adjustSkipped,
            bulkMax = max,
            tooLarge = matched.Count > max,
            sample,
            note = "Grants also pass the protections at the moment of the grant (verified email, disposable mail, same mailbox, linked accounts, device), so the final count may be lower.",
        };
    }

    public async Task<object> ApplyBulkAsync(FreeTrialBulkRequest request, FreePracticeActor actor, CancellationToken ct)
    {
        RequireConfirm(request.Confirm);
        var reason = RequireReason(request.Reason);
        var action = RequireBulkAction(request.Action);
        var audience = NormalizeAudience(request.Audience);
        var now = clock.GetUtcNow();
        var (matched, wallets) = await ResolveAudienceAsync(audience, now, ct);
        if (matched.Count != request.ExpectedMatched)
            throw ApiException.Conflict("free_trial_audience_changed", $"The audience changed since the preview ({request.ExpectedMatched} then, {matched.Count} now). Preview it again before applying.");
        var max = Tunables.FreeTrialBulkMax.Value;
        if (matched.Count > max)
            throw ApiException.Validation("free_trial_bulk_too_large", $"This audience has {matched.Count} accounts and one bulk action may change at most {max}. Narrow the filters or raise the limit under Settings.");
        if (action == "adjust" && (request.Delta == 0 || request.Delta % FreeTrialMode.CreditStep != 0 || Math.Abs(request.Delta) > 10_000))
            throw ApiException.Validation("free_trial_adjust_invalid", $"Enter credits in steps of {FreeTrialMode.CreditStep} (up to 10000).");

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        void Count(string key) => counts[key] = counts.GetValueOrDefault(key) + 1;
        var run = $"bulk-{Guid.NewGuid():N}"[..20];

        foreach (var f in matched)
        {
            try
            {
                wallets.TryGetValue(f.UserId, out var w);
                var hasWallet = w is { Allocated: > 0 };
                var key = FreeTrialPolicyStore.EmailKey(f.Email);
                switch (action)
                {
                    case "grant":
                    {
                        if (hasWallet) { Count("already_granted"); break; }
                        var result = await trial.GrantAsync(db, f.UserId, new FreeTrialGrantRequest(FreeTrialGrantSources.Bulk, actor), ct);
                        Count(result.Outcome);
                        break;
                    }
                    case "allow":
                    {
                        var (_, conflict) = await UpsertOverrideAsync(key, f.UserId, FreeTrialOverride.Allow, reason, actor, replaceConflicts: false, now, ct);
                        if (conflict) { Count("override_conflict"); break; }
                        await db.SaveChangesAsync(ct);
                        if (hasWallet) { Count("already_granted"); break; }
                        var result = await trial.GrantAsync(db, f.UserId, new FreeTrialGrantRequest(FreeTrialGrantSources.Bulk, actor), ct);
                        Count(result.Outcome);
                        break;
                    }
                    case "deny":
                        await UpsertOverrideAsync(key, f.UserId, FreeTrialOverride.Deny, reason, actor, replaceConflicts: true, now, ct);
                        await db.SaveChangesAsync(ct);
                        Count("denied");
                        break;
                    case "clear":
                    {
                        var rows = await db.FreeTrialOverrides.Where(o => o.UserId == f.UserId || o.EmailKey == key).ToListAsync(ct);
                        db.FreeTrialOverrides.RemoveRange(rows);
                        await MarkForReevaluationAsync(f.UserId, ct);
                        await db.SaveChangesAsync(ct);
                        Count(rows.Count == 0 ? "no_override" : "cleared");
                        break;
                    }
                    default: // adjust
                    {
                        if (!hasWallet) { Count("no_wallet"); break; }
                        var (account, tx) = await LockAccountAsync(f.UserId, ct);
                        await using (tx)
                        {
                            var problem = CheckAdjustment(account, request.Delta);
                            if (problem is not null) { Count("skipped_balance"); break; }
                            ApplyAdjustment(db, account, request.Delta, $"{reason} ({run})", actor, now);
                            await db.SaveChangesAsync(ct);
                            if (tx is not null) await tx.CommitAsync(ct);
                            Count("adjusted");
                        }
                        break;
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Free trial bulk {Action} failed for {UserId}.", action, f.UserId);
                Count("failed");
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }

        Audit(actor, "FreeTrialBulkApplied", run, new { run, action, reason, request.Delta, audience, matched = matched.Count, counts });
        FreeTrialService.AddEvent(db, null, "bulk_applied", $"{action}:{matched.Count}", null, null, now);
        await db.SaveChangesAsync(ct);
        return new { run, action, matched = matched.Count, counts };
    }

    // ── Audit trail ────────────────────────────────────────────────────────────────────────────────────────

    private IQueryable<AuditEvent> AuditQuery(string? search, string? action)
    {
        var query = db.AuditEvents.AsNoTracking().Where(e => e.ResourceType == "FreeTrial"
            || (e.ResourceType == "Tunable" && e.ResourceId != null && e.ResourceId.StartsWith("free_trial.")));
        if (!string.IsNullOrWhiteSpace(action) && action != "all") query = query.Where(e => e.Action == action);
        var term = search?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(term))
            query = query.Where(e => e.ActorName.ToLower().Contains(term) || (e.ResourceId != null && e.ResourceId.ToLower().Contains(term))
                || (e.Details != null && e.Details.ToLower().Contains(term)));
        return query;
    }

    /// <summary>Who changed what and when: every control, policy, override, grant, adjustment, bulk action and tunable change of the trial, with before and after.</summary>
    public async Task<object> ListAuditAsync(string? search, string? action, int skip, int take, CancellationToken ct)
    {
        take = Math.Clamp(take <= 0 ? 50 : take, 1, 200);
        skip = Math.Max(0, skip);
        var query = AuditQuery(search, action);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(e => e.OccurredAt).Skip(skip).Take(take).ToListAsync(ct);
        var actions = await db.AuditEvents.AsNoTracking().Where(e => e.ResourceType == "FreeTrial").Select(e => e.Action).Distinct().ToListAsync(ct);
        return new
        {
            total, skip, take,
            actions = actions.OrderBy(a => a).ToList(),
            items = rows.Select(e => new
            {
                e.Id, e.OccurredAt, e.ActorName, e.Action, e.ResourceType, e.ResourceId,
                details = string.IsNullOrWhiteSpace(e.Details) ? (JsonElement?)null : SafeJson(e.Details),
            }),
        };
    }

    private static JsonElement? SafeJson(string text)
    {
        try { return JsonSerializer.Deserialize<JsonElement>(text); }
        catch (JsonException) { return JsonSerializer.SerializeToElement(text); }
    }

    public async Task<string> ExportAuditCsvAsync(string? search, string? action, CancellationToken ct)
    {
        var rows = await AuditQuery(search, action).OrderByDescending(e => e.OccurredAt).Take(20_000).ToListAsync(ct);
        var csv = new StringBuilder();
        csv.AppendLine("occurred_at_utc,actor,action,resource_type,resource_id,details");
        foreach (var e in rows)
        {
            csv.AppendLine(string.Join(",", new[]
            {
                e.OccurredAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture), e.ActorName, e.Action, e.ResourceType, e.ResourceId ?? string.Empty, e.Details ?? string.Empty,
            }.Select(Csv)));
        }
        return csv.ToString();
    }

    // ── Device protection report ───────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// What the device protection did, and what it cannot do. The false-positive rate cannot be measured directly (an innocent shared device looks
    /// the same as a duplicate), so the report gives the corrections support has made: a LOWER bound, because most people never write in.
    /// </summary>
    public async Task<object> GetDeviceProtectionAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var since = now.AddDays(-30);
        var denied = await db.FreeTrialEvents.AsNoTracking().CountAsync(e => e.Kind == "claim_denied" && e.Detail != null && e.Detail.Contains("shared_device"), ct);
        var deniedRecent = await db.FreeTrialEvents.AsNoTracking().CountAsync(e => e.Kind == "claim_denied" && e.Detail != null && e.Detail.Contains("shared_device") && e.CreatedAt >= since, ct);
        var corrected = await db.FreeTrialEvents.AsNoTracking().CountAsync(e => e.Kind == "device_cleared", ct);
        var linkedDevices = await db.FreeTrialDeviceLinks.AsNoTracking().CountAsync(l => l.Claim, ct);
        return new
        {
            enabled = Tunables.FreeTrialDeviceReview.Value,
            claimDevices = linkedDevices,
            deniedAtClaim = denied,
            deniedAtClaimRecent = deniedRecent,
            correctedBySupport = corrected,
            correctionRatePercent = denied == 0 ? 0 : Math.Round(100.0 * corrected / denied, 1),
            limitations = new[]
            {
                "A match needs a confirmed device: the server-issued device cookie or the app's persistent device ID. A shared network address or a browser fingerprint alone is never treated as proof.",
                "A person who clears their cookies and site data, uses a private window, a different browser or a different device is not recognised: the one-time grant is then limited only by the verified email, the mailbox and the admin links.",
                "Family members or colleagues who share one browser or device are recognised as the same device: the second account is denied until support corrects it (Approve).",
                "The correction rate above is a lower bound of false positives (only people who contacted support are counted); a true false-positive rate needs a review of denied accounts that support has not yet been asked to check.",
                "Device identifiers are stored as keyed hashes only and are deleted after the retention period; the admin pages never show them.",
            },
        };
    }
}

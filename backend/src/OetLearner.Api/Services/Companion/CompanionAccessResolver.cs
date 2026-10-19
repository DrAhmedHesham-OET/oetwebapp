using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiManagement;
using OetLearner.Api.Services.Entitlements;

namespace OetLearner.Api.Services.Companion;

/// <summary>
/// THE AI Learning Companion access gate (owner directive: companion access is a
/// deliberate commercial/admin act, never an accident of an old plan). One
/// implementation for every surface that has to answer "may this learner chat to
/// Sami, and why": <c>GET /v1/companion/session</c>, the per-user operator read on
/// <c>/v1/admin/companion/access/users/{userId}</c>, and the chat turn itself
/// (<see cref="AiAssistant.AiAssistantOrchestrator"/>) — so the hub can never
/// serve a turn the session endpoint would deny.
/// </summary>
public interface ICompanionAccessResolver
{
    /// <summary>
    /// Resolves the decision for one learner. The platform master flag
    /// (<c>ai_learning_companion</c>) is deliberately NOT part of this decision:
    /// callers apply it, exactly as the session endpoint always has, so turning the
    /// flag off cannot be confused with an entitlement denial.
    /// </summary>
    Task<CompanionAccessDecision> ResolveAsync(string userId, CancellationToken ct);
}

/// <summary>
/// One resolved companion decision.
///
/// <para>
/// <see cref="Reason"/> is the coarse block/allow code the learner surface already
/// consumes (<c>package_required</c>, <c>kill_switch</c>, <c>ok</c>, …) — unchanged
/// for every pre-existing path, plus <c>manually_disabled</c> and <c>expired</c> for
/// the two per-user denials. <see cref="Source"/> is the provenance the SAMI §9
/// per-user layer adds (see <see cref="CompanionAccessSources"/>); it answers "why
/// this learner is in this state" even when <see cref="Reason"/> reports a platform
/// block such as a kill switch. It is null only when the caller never evaluated the
/// gate (the master flag is off).
/// </para>
///
/// <para>
/// <see cref="PlanCode"/> and <see cref="PlanName"/> are the learner's BILLING
/// package (catalog code and display name) — the "actual package name" the owner's
/// Sami card and paywall show. The AI-quota tier the account sits on ("Free tier",
/// "Companion Plus", …) is an internal gate detail (its account-disable and
/// kill-switch stops below still apply) and is deliberately never surfaced to a
/// Sami surface: owner directive 12 Oct 2026 — Sami no longer speaks in
/// Free/Plus/Pro/Ultimate tiers. Both are null when the learner has no package.
/// </para>
/// </summary>
public sealed record CompanionAccessDecision(
    bool CanChat,
    string Reason,
    string? Source,
    string? PlanCode,
    string? PlanName,
    CompanionFreeTrialInfo? FreeTrial = null);

/// <summary>
/// Resolves companion access from, in order: the per-USER override (this layer),
/// the per-PLAN override, the plan's catalog module list, then the AI quota policy
/// (account disable, kill switch, plan feature allow-list). Mirrors what
/// <c>AiQuotaService.TryReserveAsync</c> would decide without reserving anything —
/// it is a display/gating query and must not consume allowance. Token caps are
/// deliberately not part of it (SAMI §1.2/§9: Sami chat is included, not metered).
/// </summary>
public sealed class CompanionAccessResolver(
    LearnerDbContext db,
    IEffectiveEntitlementResolver entitlements,
    IAiQuotaService quota,
    ICompanionFreeTrialService freeTrial,
    ILogger<CompanionAccessResolver> logger) : ICompanionAccessResolver
{
    /// <summary>
    /// Feature codes whose written rows count as companion memory, and which the
    /// quota plan's allow-list must contain for the companion to be usable. A note
    /// the learner wrote themselves, or one authored by a different AI feature (the
    /// Writing coach, say), is not the companion's.
    /// </summary>
    internal static readonly string[] CompanionFeatureCodes =
    [
        AiFeatureCodes.AiAssistantLearner,
        AiFeatureCodes.CompanionChat,
        AiFeatureCodes.CompanionAction,
    ];

    public async Task<CompanionAccessDecision> ResolveAsync(string userId, CancellationToken ct)
    {
        // ── Plan-wide layer (unchanged) ──────────────────────────────────────
        // AiCompanion is an opt-in module, so a plan that never granted it grants
        // nothing. Grants come from two durable sources: the plan's catalog module
        // list (snapshot) and admin-written PlanModuleOverride rows. Overrides are
        // consulted here — the only AiCompanion enforcement point — and NOT baked
        // into plan rows, because the catalog seeder rewrites
        // DashboardModulesJson from the manifest on every boot and would silently
        // wipe UI-made grants.
        var snapshot = await entitlements.ResolveAsync(userId, ct);
        var planOverride = await ResolveCompanionPlanOverrideAsync(db, snapshot.PlanCode, ct);
        // A Full Course includes Sami by what it is (CompanionPackagePolicy), in addition to
        // the catalog module list. The one thing that beats that is an operator's per-user
        // module deny, exactly as it beats the module list below.
        var userModuleDenied = snapshot.DisabledModules.Any(m =>
            string.Equals(m, ModuleKeys.AiCompanion, StringComparison.OrdinalIgnoreCase));
        var packageGrants = planOverride is not false
            && (planOverride is true
                || snapshot.IsModuleEnabled(ModuleKeys.AiCompanion)
                || (snapshot.HasCompanionEligiblePackage && !userModuleDenied));

        // The BILLING package this learner holds (catalog code + display name) — what the
        // owner's Sami card and paywall show as "Package". The AI-quota tier checked later
        // in this method stays an internal gate detail and is never surfaced (owner
        // directive 12 Oct 2026: no Free/Plus/Pro/Ultimate tier wording on Sami).
        var packageCode = snapshot.PlanCode;
        var packageName = await ResolveBillingPackageNameAsync(db, packageCode, ct);

        // ── Per-user layer (SAMI §9) ─────────────────────────────────────────
        var userOverride = await TryReadUserOverrideAsync(userId, ct);

        // An operator's DISABLE wins over every grant below it, including a
        // plan-wide override and the catalog manifest. Checked first for the same
        // reason the per-user module deny-set is checked first in the snapshot
        // resolver: it is the most specific act, and it must not be swallowed by a
        // broader source that happens to grant the module.
        if (userOverride is { Enabled: false })
        {
            return new CompanionAccessDecision(
                false,
                CompanionAccessReasons.ManuallyDisabled,
                CompanionAccessSources.ManuallyDisabled,
                packageCode,
                packageName);
        }

        // A grant kind is decided by the row, never by the caller: an expired
        // promotional grant stops granting, but it never revokes access the package
        // grants on its own (see the source branches below).
        var enabledRow = userOverride is { Enabled: true } ? userOverride : null;
        var now = DateTimeOffset.UtcNow;
        var overrideLapsed = enabledRow is not null
            && enabledRow.ExpiresAt is { } expiresAt
            && expiresAt <= now;
        var overrideGrants = enabledRow is not null && !overrideLapsed;

        string source;
        if (overrideGrants)
        {
            source = CompanionAccessSources.NormalizeGrantSource(enabledRow!.Source);
        }
        else if (packageGrants)
        {
            // Covers two cases with one honest label: no per-user row at all, and a
            // lapsed per-user grant — expiry can only stop granting, it never revokes
            // what the package grants. From the learner's point of view the package
            // includes Sami; the operator surface still shows the raw row and its
            // expiry, so nothing is hidden from the person who set it.
            source = CompanionAccessSources.PackageIncluded;
        }
        else
        {
            source = overrideLapsed ? CompanionAccessSources.Expired : CompanionAccessSources.None;
        }

        // The Free Sami Trial (D-016): a learner with no grant who has never purchased a paid package is on the
        // introductory 10-message, text-only allowance. A lapsed operator grant keeps its distinct "expired"
        // answer, and a learner who bought a package that does not include Sami stays on package_required.
        CompanionFreeTrialInfo? trial = null;
        if (!packageGrants && !overrideGrants)
        {
            if (!overrideLapsed)
            {
                trial = await TryReadFreeTrialAsync(userId, ct);
            }

            if (trial is null)
            {
                // "expired" is a distinct answer from "nothing ever granted it": the
                // first is a lapsed comp/trial the operator can renew, the second means
                // the learner needs a package that includes the companion.
                var reason = overrideLapsed
                    ? CompanionAccessReasons.Expired
                    : CompanionAccessReasons.PackageRequired;
                return new CompanionAccessDecision(false, reason, source, packageCode, packageName);
            }

            source = CompanionAccessSources.FreeTrial;
        }
        else
        {
            // Full Sami: end the trial restriction for good and remember which package did it (display only).
            trial = await TryMarkConvertedAsync(userId, packageCode, packageName, ct);
        }

        // ── Policy layer (unchanged, and never bypassed by an admin grant) ────
        // An admin grant replaces ONLY the package/module step above. The account
        // disable, the kill switch and the quota plan's feature allow-list below all
        // still apply, in the same order as before.
        AiUserPolicySnapshot policy;
        try
        {
            policy = await quota.GetUserPolicyAsync(userId, ct);
        }
        catch (Exception)
        {
            // Fail closed on an unreadable policy: better a paywall the learner
            // can question than a chat box that errors on every message.
            return new CompanionAccessDecision(false, CompanionAccessReasons.PolicyUnavailable, source, packageCode, packageName, trial);
        }

        if (policy.AiDisabled)
        {
            return new CompanionAccessDecision(false, CompanionAccessReasons.AiDisabled, source, packageCode, packageName, trial);
        }

        // Either scope blocks the companion: its feature codes are in
        // AiCredentialResolver.PlatformOnlyFeatures, so it is never BYOK-funded
        // and PlatformKeysOnly stops it just as surely as AllCalls.
        if (policy.KillSwitchActive)
        {
            return new CompanionAccessDecision(false, CompanionAccessReasons.KillSwitch, source, packageCode, packageName, trial);
        }

        // The AI quota plan's feature allow-list is deliberately NOT consulted here (12 Oct 2026).
        //
        // It used to be: a populated allow-list that lacked every companion code denied the turn with
        // plan_excludes_companion. That made a generic metering list a second, hidden entitlement
        // gate on top of the package/override decision above, and it failed in production for almost
        // every learner: the live "free" quota plan (the plan a learner falls back to whenever their
        // billing plan code has no quota plan of its own) carried an older 8-code list that predates
        // the companion codes, so a learner with an eligible package and no override was told
        // "Your current plan does not include the AI Learning Companion".
        //
        // Sami is included with the package, not metered (SAMI §1.2, below), and the gateway already
        // skips the quota reserve (and with it this allow-list) for these feature codes, so the list
        // protected nothing here. Entitlement is the package, the per-plan override and the per-user
        // override; AI-wide stops remain the account disable and the kill switch checked above.
        // CompanionAccessReasons.PlanExcludesCompanion stays defined for the client union but is no
        // longer produced.

        // SAMI §1.2 / §9 (commit 7988b7596): Sami chat is included with an eligible
        // package, NOT metered. Launch must not depend on a candidate-facing
        // AI-credit or multi-tier wallet, so the monthly/daily token caps do not
        // block or stagger this path, and AiAssistantGateway skips the matching
        // reserve for these feature codes. Reporting a cap here would show a paywall
        // the learner is no longer actually stopped by — the live UAT defect this
        // replaced ("Daily AI credits exhausted on plan pro" after four ordinary
        // turns on an eligible account).
        //
        // Cost control is unchanged and stays invisible: the per-feature kill list
        // and the global emergency kill switch are checked above, per-user rate
        // limiting still applies to the endpoints and the hub, and every call still
        // writes its AiUsageRecord. CompanionAccessReasons.MonthlyCapReached /
        // DailyCapReached stay defined (other callers and the client union reference
        // them) but are deliberately not produced on this path.

        // On the free trial the 11th message is refused; every other path is unchanged. This is a message count in
        // its own table, never a token quota (AGENTS.md "NO AI TOKEN QUOTAS", carve-out D-016).
        if (string.Equals(source, CompanionAccessSources.FreeTrial, StringComparison.Ordinal) && trial is { Remaining: <= 0 })
        {
            return new CompanionAccessDecision(false, CompanionAccessReasons.FreeTrialExhausted, source, packageCode, packageName, trial);
        }

        return new CompanionAccessDecision(true, CompanionAccessReasons.Ok, source, packageCode, packageName, trial);
    }

    /// <summary>The trial for a learner who has never purchased a paid package; null when it does not apply or cannot be read.</summary>
    private async Task<CompanionFreeTrialInfo?> TryReadFreeTrialAsync(string userId, CancellationToken ct)
    {
        try
        {
            if (!await freeTrial.IsEligibleAsync(userId, ct)) return null;
            return await freeTrial.GetAsync(userId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fail closed on a trial we cannot read: the learner sees the ordinary package paywall.
            logger.LogWarning(ex, "Free Sami trial could not be read for {UserId}; treating the learner as not on the trial.", userId);
            return null;
        }
    }

    private async Task<CompanionFreeTrialInfo?> TryMarkConvertedAsync(
        string userId, string? planCode, string? planName, CancellationToken ct)
    {
        try
        {
            return await freeTrial.MarkConvertedAsync(userId, planCode, planName, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Free Sami trial conversion could not be recorded for {UserId}.", userId);
            return null;
        }
    }

    /// <summary>
    /// Display name of the learner's BILLING package, by the snapshot's (normalized) plan
    /// code — the "actual package name" the owner's Sami card and paywall show. Null when
    /// the learner holds no package. Matched case-insensitively like every other
    /// plan-code lookup; the catalog is small so the simple read translates everywhere.
    /// The AI-quota tier name is never consulted: it is internal gate detail (owner
    /// directive 12 Oct 2026).
    /// </summary>
    private static async Task<string?> ResolveBillingPackageNameAsync(LearnerDbContext db, string? planCode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(planCode)) return null;
        var name = await db.BillingPlans
            .AsNoTracking()
            .Where(p => p.Code.ToLower() == planCode.ToLower())
            .Select(p => p.Name)
            .FirstOrDefaultAsync(ct);
        return string.IsNullOrWhiteSpace(name) ? null : name;
    }

    /// <summary>
    /// Admin-written per-plan companion grant for the snapshot's plan code:
    /// true = granted, false = explicitly revoked, null = no override row.
    /// Matched case-insensitively (snapshot codes are normalized lowercase).
    /// The whole table is read because it stays tiny (one row per plan at
    /// most) — no translation-sensitive predicate, works on every provider.
    /// </summary>
    private static async Task<bool?> ResolveCompanionPlanOverrideAsync(
        LearnerDbContext db,
        string? snapshotPlanCode,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(snapshotPlanCode)) return null;
        var rows = await db.PlanModuleOverrides
            .AsNoTracking()
            .Where(o => o.ModuleKey == ModuleKeys.AiCompanion)
            .Select(o => new { o.PlanCode, o.Enabled })
            .ToListAsync(ct);
        return rows
            .FirstOrDefault(o => string.Equals(o.PlanCode, snapshotPlanCode, StringComparison.OrdinalIgnoreCase))
            ?.Enabled;
    }

    /// <summary>
    /// The learner's per-user override row, or null when there is none.
    ///
    /// <para>
    /// FAIL-SAFE DIRECTION ON AN UNREADABLE OVERRIDE — deliberate, and the reason
    /// this read is isolated in its own try/catch instead of being allowed to take
    /// the whole gate down: a technical failure here is treated as <b>"no per-user
    /// override"</b>, so the decision falls back to the package rule.
    /// </para>
    ///
    /// <list type="bullet">
    ///   <item>It cannot WRONGLY REMOVE access: an unreadable row is never read as
    ///   <c>Enabled = false</c>, so a learner whose package already grants the
    ///   companion keeps it. Reading it as a disable would revoke paid access for
    ///   every learner whose row we merely failed to read — and the realistic cause
    ///   of this failure (the table not existing yet during the rolling deploy that
    ///   introduces it, or a transient read error) has nothing to do with that
    ///   learner's entitlement.</item>
    ///   <item>It does not WRONGLY GRANT: an unreadable row is never read as
    ///   <c>Enabled = true</c> either, so the per-user layer can never be the thing
    ///   that lets somebody in on data we could not actually read. Access granted
    ///   here is access the package rule granted on its own.</item>
    /// </list>
    ///
    /// <para>
    /// Residual, accepted risk (stated plainly rather than hidden): while the table
    /// is unreadable, a real <c>Enabled = false</c> row is not honoured for the
    /// duration of the fault. That is the narrower harm of the two, because the
    /// alternative fails in the direction that removes access from paying learners;
    /// the fault is logged at Warning so it is visible, and every other control —
    /// account AI disable, kill switch, quota plan feature allow-list, the master
    /// feature flag — is untouched and still fails closed.
    /// </para>
    /// </summary>
    private async Task<UserOverrideRow?> TryReadUserOverrideAsync(string userId, CancellationToken ct)
    {
        try
        {
            var row = await db.CompanionUserAccesses
                .AsNoTracking()
                .Where(o => o.UserId == userId && o.ModuleKey == ModuleKeys.AiCompanion)
                .Select(o => new { o.Enabled, o.Source, o.ExpiresAt })
                .FirstOrDefaultAsync(ct);

            return row is null
                ? null
                : new UserOverrideRow(row.Enabled, row.Source, row.ExpiresAt);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(
                ex,
                "Per-user companion access override could not be read for {UserId}; falling back to the package rule (the override is ignored in BOTH directions for this request).",
                userId);
            return null;
        }
    }

    /// <summary>Projection of the override row the gate needs — never the whole entity.</summary>
    private sealed record UserOverrideRow(bool Enabled, string? Source, DateTimeOffset? ExpiresAt);
}

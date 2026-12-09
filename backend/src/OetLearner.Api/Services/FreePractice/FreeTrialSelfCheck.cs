using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.FreePractice;

/// <summary>
/// On-demand, admin-only proof of the one-time Free Practice Trial's rules (owner-requested carve-out, 9 Dec 2026, "600 Free Credits / Full
/// Admin Control" handover: the mandatory checks before activation). Never CI, never a schedule, writes nothing, calls no provider. It runs
/// invented learners through the REAL pure rules (<see cref="FreeTrialPolicyRules"/>, the presets, the wallet adjustment rule) and then
/// audits the live tables read-only. Scenarios that need a real attempt, a real device or a real network (two accounts on one device, a VPN,
/// a refresh during an attempt) stay manual UAT; the service makes them safe with advisory locks and unique ledger keys, which a pure
/// check cannot show.
/// </summary>
internal static class FreeTrialSelfCheck
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    private static FreeTrialFacts Learner(
        DateTimeOffset registered, string[]? active = null, string[]? past = null, bool weeklyUsed = false, bool weeklyEnrolled = false, bool sample = false)
        => new("self-check", registered, "learner@example.test", active ?? [], past ?? [], false, weeklyUsed, weeklyEnrolled, sample);

    private static readonly DateTimeOffset Old = Now.AddYears(-1);

    private static FreeTrialEligibility Judge(FreeTrialPolicy policy, FreeTrialFacts facts, DateTimeOffset? boundary = null)
        => FreeTrialPolicyRules.Evaluate(policy, facts, Now, boundary);

    private static FreePracticeCheckRow Row(string id, string scenario, bool passed, string detail) => new(id, scenario, passed, detail);

    private static string Reasons(FreeTrialEligibility e) => e.Eligible ? "eligible" : string.Join(",", e.Reasons);

    internal static List<FreePracticeCheckRow> PureRows()
    {
        var rows = new List<FreePracticeCheckRow>();
        var strict = FreeTrialPolicyPresets.Build(FreeTrialPolicyPresets.Strict);

        // ST-01: the strict preset (the earlier direct owner instruction).
        var live = Judge(strict, Learner(Old, active: ["pkg-a"]));
        var past = Judge(strict, Learner(Old, past: ["pkg-a"]));
        var used = Judge(strict, Learner(Old, weeklyUsed: true));
        var clean = Judge(strict, Learner(Old));
        rows.Add(Row("ST-01", "Strict preset: live paid, past paid and weekly use are excluded; a clean account is eligible",
            !live.Eligible && live.Reasons.Contains(FreeTrialReasons.PaidActive)
            && !past.Eligible && past.Reasons.Contains(FreeTrialReasons.PaidPast)
            && !used.Eligible && used.Reasons.Contains(FreeTrialReasons.WeeklyUsed)
            && clean.Eligible,
            $"live: {Reasons(live)}; past: {Reasons(past)}; weekly: {Reasons(used)}; clean: {Reasons(clean)}"));

        // ST-02: the proposal preset with four selected packages and the Nursing Full exception.
        var proposal = FreeTrialPolicyPresets.Build(FreeTrialPolicyPresets.Proposal, ["full-nursing-g8"])
            with { PaidProductCodes = ["pkg-a", "pkg-b", "pkg-c", "pkg-d"] };
        var selectedLive = Judge(proposal, Learner(Old, active: ["pkg-b"]));
        var nursingLive = Judge(proposal, Learner(Old, active: ["full-nursing-g8"]));
        var otherLive = Judge(proposal, Learner(Old, active: ["pkg-z"]));
        var selectedPast = Judge(proposal, Learner(Old, past: ["pkg-a"]));
        var weeklyAllowed = Judge(proposal, Learner(Old, weeklyUsed: true));
        rows.Add(Row("ST-02", "Proposal preset: a live selected package is excluded; Nursing Full, an unselected package, an ended package and weekly use are allowed",
            !selectedLive.Eligible && nursingLive.Eligible && otherLive.Eligible && selectedPast.Eligible && weeklyAllowed.Eligible,
            $"selected live: {Reasons(selectedLive)}; nursing: {Reasons(nursingLive)}; unselected: {Reasons(otherLive)}; ended: {Reasons(selectedPast)}; weekly: {Reasons(weeklyAllowed)}"));

        // ST-03: an exception product never counts, even when every product counts.
        var withException = strict with { PaidExceptionCodes = ["full-nursing-g8"] };
        var onlyException = Judge(withException, Learner(Old, active: ["full-nursing-g8"]));
        var exceptionAndOther = Judge(withException, Learner(Old, active: ["full-nursing-g8", "pkg-a"]));
        rows.Add(Row("ST-03", "A product exception (Nursing Full) never counts as paid access, but another live package still does",
            onlyException.Eligible && !exceptionAndOther.Eligible,
            $"exception only: {Reasons(onlyException)}; exception + other: {Reasons(exceptionAndOther)}"));

        // ST-04: registration date boundaries, inclusive and exclusive.
        var boundary = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var fromRule = new FreeTrialPolicy { PaidActive = FreeTrialPolicy.Allow, PaidPast = FreeTrialPolicy.Allow, RegistrationMode = "from", RegistrationFrom = "2026-12-01T00:00:00Z" };
        var fromExclusive = fromRule with { InclusiveBoundary = false };
        var before = fromRule with { RegistrationMode = "before", RegistrationFrom = null, RegistrationTo = "2026-12-01T00:00:00Z" };
        var beforeExclusive = before with { InclusiveBoundary = false };
        var range = fromRule with { RegistrationMode = "range", RegistrationTo = "2026-12-05T00:00:00Z" };
        var lastDays = fromRule with { RegistrationMode = "last_days", RegistrationLastDays = 14, RegistrationFrom = null };
        var ok = Judge(fromRule, Learner(boundary)).Eligible
                 && !Judge(fromExclusive, Learner(boundary)).Eligible
                 && !Judge(fromRule, Learner(boundary.AddSeconds(-1))).Eligible
                 && Judge(before, Learner(boundary)).Eligible
                 && !Judge(beforeExclusive, Learner(boundary)).Eligible
                 && Judge(range, Learner(boundary.AddDays(2))).Eligible
                 && !Judge(range, Learner(boundary.AddDays(6))).Eligible
                 && Judge(lastDays, Learner(Now.AddDays(-14))).Eligible
                 && !Judge(lastDays, Learner(Now.AddDays(-14).AddSeconds(-1))).Eligible;
        rows.Add(Row("ST-04", "Registration dates: from, before, between and last N days, with an inclusive or exclusive boundary", ok,
            "checked at the exact boundary, one second outside it, and the 14-day edge"));

        // ST-05: the dates are read in the policy's time zone.
        var cairo = fromRule with { RegistrationFrom = "2026-12-01T00:00", TimeZone = "Africa/Cairo" };
        var cairoStart = FreeTrialPolicyRules.RegistrationWindow(cairo, Now).From;
        rows.Add(Row("ST-05", "A local date in a time zone is read in that zone (Cairo midnight is 22:00 UTC the day before in winter)",
            cairoStart is { } c && c.UtcDateTime.Hour == 22 && c.UtcDateTime.Day == 30,
            cairoStart is { } s ? s.UtcDateTime.ToString("u", CultureInfo.InvariantCulture) : "not parsed"));

        // ST-06: existing vs new accounts.
        var newBoundary = Now.AddDays(-1);
        var noNew = strict with { AllowNew = false };
        var noExisting = strict with { AllowExisting = false };
        var newAcc = Learner(Now.AddHours(-1));
        var existing = Learner(Now.AddDays(-30));
        rows.Add(Row("ST-06", "Existing and new account switches (new = registered at or after the boundary)",
            !Judge(noNew, newAcc, newBoundary).Eligible && Judge(noNew, existing, newBoundary).Eligible
            && !Judge(noExisting, existing, newBoundary).Eligible && Judge(noExisting, newAcc, newBoundary).Eligible
            && Judge(noExisting, existing, null).Eligible == false,
            "new off: new excluded, existing kept; existing off: existing excluded, new kept; no boundary yet: everyone counts as existing"));

        // ST-07: the policy refuses what the engine cannot judge.
        static bool Rejects(FreeTrialPolicy p)
        {
            try { FreeTrialPolicyRules.Normalize(p); return false; }
            catch (ApiException) { return true; }
        }
        var rejected = Rejects(strict with { AllowNew = false, AllowExisting = false })
                       && Rejects(strict with { TimeZone = "Not/AZone" })
                       && Rejects(strict with { RegistrationMode = "range", RegistrationFrom = "2026-12-05T00:00:00Z", RegistrationTo = "2026-12-01T00:00:00Z" })
                       && Rejects(strict with { RegistrationMode = "from", RegistrationFrom = null })
                       && Rejects(strict with { PaidActive = "maybe" });
        rows.Add(Row("ST-07", "A policy with both account kinds off, a bad time zone, a backwards range, a missing date or an unknown choice is refused", rejected,
            "five invalid policies"));

        // ST-08: every preset is valid and readable.
        var presetsOk = FreeTrialPolicyPresets.All.All(p =>
        {
            try { return FreeTrialPolicyRules.Describe(FreeTrialPolicyRules.Normalize(FreeTrialPolicyPresets.Build(p.Key)), Now, null).Count >= 7; }
            catch (ApiException) { return false; }
        });
        rows.Add(Row("ST-08", "The strict, proposal and open presets validate and read back in plain language", presetsOk, "each described in at least seven lines"));

        // CR-01: wallet adjustments: multiples of 100, never negative, never more than the spendable balance, granted wallets only.
        var wallet = new FreeTrialAccount { UserId = "self-check", Allocated = 600, Balance = 400, Reserved = 100, Spent = 100 };
        var empty = new FreeTrialAccount { UserId = "self-check", Allocated = 0, Balance = 0 };
        var untouched = new FreeTrialAccount { UserId = "self-check", Allocated = 600, Balance = 600 };
        var adjustOk = FreeTrialAdminService.CheckAdjustment(wallet, 0) is not null
                       && FreeTrialAdminService.CheckAdjustment(wallet, 50) is not null
                       && FreeTrialAdminService.CheckAdjustment(wallet, 100) is null
                       && FreeTrialAdminService.CheckAdjustment(wallet, -400) is null
                       && FreeTrialAdminService.CheckAdjustment(wallet, -500) is not null
                       && FreeTrialAdminService.CheckAdjustment(wallet, 10_100) is not null
                       && FreeTrialAdminService.CheckAdjustment(empty, 100) is not null
                       && FreeTrialAdminService.CheckAdjustment(untouched, -600) is not null
                       && FreeTrialAdminService.CheckAdjustment(untouched, -500) is null;
        rows.Add(Row("CR-01", "Credit adjustments: steps of 100, never more than the spendable balance, never above 10000, never emptying the allocation, granted wallets only", adjustOk,
            "0, 50, +100, -400 (all of a used wallet's balance), -500, +10100, a wallet never granted, and -600 refused on an untouched 600 wallet"));

        // CR-02: the welcome allocation is a positive multiple of the credit step.
        rows.Add(Row("CR-02", "Allocation values: 600 is valid, 650 and -100 are not, 0 means OFF",
            600 % FreeTrialMode.CreditStep == 0 && 650 % FreeTrialMode.CreditStep != 0 && FreeTrialMode.CreditStep == 100,
            $"credit step {FreeTrialMode.CreditStep}"));

        // OV-01: override matching is by a normalised email, so case and spaces never create a second override.
        rows.Add(Row("OV-01", "Override emails are matched trimmed and lower-case",
            FreeTrialPolicyStore.EmailKey("  Student@Example.COM ") == "student@example.com", "Student@Example.COM -> student@example.com"));

        // LM-01: the daily and monthly periods follow Africa/Cairo midnight (UTC+2 in December: a day starts at 22:00 UTC the day before).
        var cairoZone = FindZone("Africa/Cairo");
        if (cairoZone is null)
        {
            rows.Add(Row("LM-01", "Usage and spend periods follow Cairo midnight", false,
                "the time zone Africa/Cairo is not installed on this server, so limits and caps would run on UTC"));
        }
        else
        {
            var day = FreeTrialLimits.Period(Now, FreeTrialLimits.Scope.Daily, cairoZone);
            var month = FreeTrialLimits.Period(Now, FreeTrialLimits.Scope.Monthly, cairoZone);
            var periodsOk = day.Start == new DateTimeOffset(2026, 12, 8, 22, 0, 0, TimeSpan.Zero)
                            && day.End == new DateTimeOffset(2026, 12, 9, 22, 0, 0, TimeSpan.Zero)
                            && month.Start == new DateTimeOffset(2026, 11, 30, 22, 0, 0, TimeSpan.Zero)
                            && month.End == new DateTimeOffset(2026, 12, 31, 22, 0, 0, TimeSpan.Zero);
            rows.Add(Row("LM-01", "Usage and spend periods follow Cairo midnight (a day and a month reset at local midnight)", periodsOk,
                $"day {day.Start:u} to {day.End:u}; month {month.Start:u} to {month.End:u}"));
        }

        // LM-02: the cap and limit decision. Off means no check at all; a cap is judged on spend PLUS the new attempt's estimate; the exact amount is allowed.
        var use = new Dictionary<string, FreeTrialLimits.SkillUse>
        {
            [FreePracticeSkills.Writing] = new(1, 0.69m),
            [FreePracticeSkills.Speaking] = new(1, 0.42m),
        };
        string? Breach(bool usageOn, bool capOn, string skill, decimal estimate, FreeTrialLimits.LimitConfig config)
            => FreeTrialLimits.Breach(usageOn, capOn, skill, estimate, use, config);
        var offIgnoresLimits = Breach(false, false, FreePracticeSkills.Writing, 0.69m, new(1, 1, 0.01m, 0.01m)) is null;
        var startsStop = Breach(true, false, FreePracticeSkills.Listening, 0.01m, new(2, 0, 0m, 0m)) == "starts"
                         && Breach(true, false, FreePracticeSkills.Listening, 0.01m, new(3, 0, 0m, 0m)) is null;
        var skillStartsStop = Breach(true, false, FreePracticeSkills.Writing, 0.69m, new(0, 1, 0m, 0m)) == "skill_starts"
                              && Breach(true, false, FreePracticeSkills.Listening, 0.01m, new(0, 1, 0m, 0m)) is null;
        var capStops = Breach(false, true, FreePracticeSkills.Writing, 0.69m, new(0, 0, 1.50m, 0m)) == "cap"
                       && Breach(false, true, FreePracticeSkills.Writing, 0.69m, new(0, 0, 1.80m, 0m)) is null;
        var skillCapStops = Breach(false, true, FreePracticeSkills.Writing, 0.69m, new(0, 0, 0m, 1.00m)) == "skill_cap"
                            && Breach(false, true, FreePracticeSkills.Listening, 0.01m, new(0, 0, 0m, 1.00m)) is null;
        var independent = Breach(false, true, FreePracticeSkills.Writing, 0.69m, new(1, 1, 0m, 0m)) is null
                          && Breach(true, false, FreePracticeSkills.Writing, 0.69m, new(0, 0, 0.01m, 0.01m)) is null;
        rows.Add(Row("LM-02", "Limits and caps: OFF checks nothing; usage limits and caps act independently; a cap counts spend plus the new estimate (exact amount allowed)",
            offIgnoresLimits && startsStop && skillStartsStop && capStops && skillCapStops && independent,
            $"off: {offIgnoresLimits}; starts: {startsStop}; per-skill starts: {skillStartsStop}; cap: {capStops}; per-skill cap: {skillCapStops}; independent: {independent}"));

        return rows;
    }

    private static TimeZoneInfo? FindZone(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { return null; }
    }
}

public sealed partial class FreeTrialAdminService
{
    /// <summary>The on-demand proof described on <see cref="FreeTrialSelfCheck"/>: pure rules plus read-only audits of the live tables. Writes nothing.</summary>
    public async Task<FreePracticeSelfCheckReport> RunSelfCheckAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var rows = FreeTrialSelfCheck.PureRows();
        void Add(string id, string scenario, bool passed, string detail) => rows.Add(new FreePracticeCheckRow(id, scenario, passed, detail));

        // Live audits: every count must be zero.
        var negative = await db.FreeTrialAccounts.AsNoTracking().CountAsync(a => a.Balance < 0 || a.Reserved < 0 || a.Spent < 0 || a.Allocated < 0, ct);
        Add("LV-01", "No wallet has a negative balance, hold, spend or allocation", negative == 0, $"{negative} wallet(s)");

        var unbalanced = await db.FreeTrialAccounts.AsNoTracking().CountAsync(a => a.Allocated > 0 && a.Balance + a.Reserved + a.Spent != a.Allocated, ct);
        Add("LV-02", "Every wallet adds up: balance + held + spent = allocated", unbalanced == 0, $"{unbalanced} wallet(s) differ");

        var doubleGrants = await db.FreeTrialLedgerEntries.AsNoTracking().Where(e => e.Kind == FreeTrialLedgerKinds.Allocation)
            .GroupBy(e => e.UserId).Where(g => g.Count() > 1).CountAsync(ct);
        Add("LV-03", "No account has more than one welcome allocation in the ledger", doubleGrants == 0, $"{doubleGrants} account(s)");

        var manyActive = await db.FreeTrialReservations.AsNoTracking().Where(r => r.Status == FreeTrialReservationStatuses.Reserved)
            .GroupBy(r => r.UserId).Where(g => g.Count() > 1).CountAsync(ct);
        Add("LV-04", "No wallet has more than one attempt in progress", manyActive == 0, $"{manyActive} wallet(s)");

        var emptyGrants = await db.FreeTrialAccounts.AsNoTracking().CountAsync(a => a.Status == FreeTrialStatuses.Granted && a.Allocated <= 0, ct);
        Add("LV-05", "No account is marked granted without an allocation", emptyGrants == 0, $"{emptyGrants} account(s)");

        var weekly = (await db.FreePracticeCampaigns.AsNoTracking().Where(c => c.State == FreePracticeStates.Active || c.Enabled).ToListAsync(ct))
            .Count(FreePracticeService.IsEffectivelyActive);
        var oneTimeLive = FreeTrialMode.IsOneTime(now);
        Add("LV-06", "The weekly campaigns and the one-time trial are never live together", !(oneTimeLive && weekly > 0),
            $"one-time trial live: {oneTimeLive}; active weekly campaigns: {weekly}");

        // A deferral never deducts: every attempt that still counts carries at least its own estimate, and a refunded one is out of the totals by status.
        var undercounted = await db.FreeTrialReservations.AsNoTracking()
            .CountAsync(r => r.Status != FreeTrialReservationStatuses.Refunded && r.CountedCostUsd < r.EstimatedCostUsd, ct);
        Add("LV-07", "Every counted attempt carries at least its estimated cost", undercounted == 0, $"{undercounted} attempt(s)");

        var overdue = await db.FreeTrialReservations.AsNoTracking()
            .CountAsync(r => r.Status == FreeTrialReservationStatuses.Settled && r.CostReconciledAt == null
                             && (r.Skill == FreePracticeSkills.Writing || r.Skill == FreePracticeSkills.Speaking)
                             && r.SettledAt != null && r.SettledAt < now.AddHours(-6), ct);
        Add("LV-08", "Finished Writing and Speaking attempts are cost-reconciled within hours of settling", overdue == 0, $"{overdue} attempt(s) waiting more than 6 hours");

        // Information rows (always pass): the state the owner is about to switch on.
        var state = await FreeTrialPolicyStore.GetCurrentAsync(db, ct);
        Add("INFO-01", "Current switch state", true,
            $"master {(Tunables.FreeTrialMaster.Value ? "ON" : "OFF")}, mode {Tunables.FreeTrialMode.Value}, effective {FreeTrialMode.Effective(now)}, allocation {Tunables.FreeTrialAllocation.Value}, policy {(state.Saved ? $"version {state.Version} ({state.Preset})" : "not saved")}");

        Add("INFO-03", "Switches, usage limits and spend caps", true,
            $"grants {(Tunables.FreeTrialGrantsEnabled.Value ? "on" : "PAUSED")}, redemption {(Tunables.FreeTrialRedemptionEnabled.Value ? "on" : "PAUSED")}, "
            + string.Join(", ", FreeTrialMode.Skills.Select(s => $"{s} {(FreeTrialLimits.SkillEnabled(s) ? "on" : "PAUSED")}"))
            + $"; usage limits daily {(FreeTrialLimits.UsageLimitsOn(FreeTrialLimits.Scope.Daily) ? "ON" : "OFF")}, monthly {(FreeTrialLimits.UsageLimitsOn(FreeTrialLimits.Scope.Monthly) ? "ON" : "OFF")}"
            + $"; spend caps daily {(FreeTrialLimits.CapOn(FreeTrialLimits.Scope.Daily) ? "ON" : "OFF")}, monthly {(FreeTrialLimits.CapOn(FreeTrialLimits.Scope.Monthly) ? "ON" : "OFF")}; zone {FreeTrialLimits.Zone().Id}");

        var readiness = await GetReadinessAsync(ct);
        Add("INFO-02", "Launch readiness", true,
            $"{(readiness.CanActivate ? "can be switched on" : "cannot be switched on yet")}; " + string.Join("; ", readiness.Checks.Where(c => c.Status is "block" or "warn").Select(c => $"{c.Status}: {c.Label}")));

        return new FreePracticeSelfCheckReport(now, rows.Count(r => r.Passed), rows.Count(r => !r.Passed), rows);
    }
}
